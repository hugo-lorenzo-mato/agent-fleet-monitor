"""Pruebas de las sondas: cuota.sh (jq de Codex y subagentes de Claude),
recolector.sh (LAN sin Tailscale, campos vacios, cache de desconectados,
reinicio cumplido) y consulta.py (ventana de 5 h, antiguedad y null guard).

No tocan Windows ni la red: Tailscale, PowerShell y SSH se sustituyen por
ejecutables falsos y HOME apunta a una carpeta temporal.
Ejecutar: python3 -m unittest discover -s tests -v
"""

import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import textwrap
import time
import unittest
from unittest import mock

RAIZ = Path(__file__).resolve().parent.parent
AHORA = int(time.time())


def cargar_consulta():
    spec = importlib.util.spec_from_file_location("consulta", RAIZ / "consulta.py")
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def ejecutable(ruta, contenido):
    ruta.write_text(textwrap.dedent(contenido))
    ruta.chmod(0o755)
    return ruta


def iso(epoch, desfase_horas=0):
    """Fecha ISO con desfase (+02:00, -05:00) para el mismo instante."""
    import datetime as dt
    zona = dt.timezone(dt.timedelta(hours=desfase_horas))
    return dt.datetime.fromtimestamp(epoch, zona).isoformat()


# ---------------------------------------------------------------------------
# cuota.sh
# ---------------------------------------------------------------------------
class CuotaSh(unittest.TestCase):
    def setUp(self):
        self.home = Path(tempfile.mkdtemp(prefix="cuota-"))
        self.addCleanup(shutil.rmtree, self.home, True)

    def ejecutar(self):
        env = {"HOME": str(self.home), "PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8"}
        salida = subprocess.run(["bash", str(RAIZ / "cuota.sh")], env=env, capture_output=True,
                                text=True, timeout=60, check=True).stdout
        return json.loads(salida)

    def rollout(self, lineas, nombre="rollout-a.jsonl"):
        carpeta = self.home / ".codex" / "sessions" / "2026" / "12" / "07"
        carpeta.mkdir(parents=True, exist_ok=True)
        (carpeta / nombre).write_text("\n".join(lineas) + "\n")

    @staticmethod
    def evento(ts, *ventanas, plan=None, resets_at=None):
        rl = {}
        for clave, (pct, minutos) in zip(("primary", "secondary"), ventanas):
            r = resets_at if resets_at is not None else AHORA + 3600
            rl[clave] = {"used_percent": pct, "window_minutes": minutos, "resets_at": r}
        if plan is not None:
            rl["plan_type"] = plan
        return json.dumps({"timestamp": ts, "payload": {"rate_limits": rl}})

    def poner_auth_codex(self, email="yo@example.com", plan="promax", account_id="acc-A"):
        import base64
        payload = {"email": email, "https://api.openai.com/auth": {"chatgpt_plan_type": plan}}
        b64 = base64.urlsafe_b64encode(json.dumps(payload).encode()).decode().rstrip("=")
        carpeta = self.home / ".codex"
        carpeta.mkdir(parents=True, exist_ok=True)
        (carpeta / "auth.json").write_text(json.dumps({
            "tokens": {"id_token": f"hdr.{b64}.sig", "account_id": account_id}
        }))

    def test_codex_solo_cinco_horas_no_se_copia_como_semanal(self):
        self.rollout([self.evento("2026-12-07T12:00:00Z", (91, 300))])
        cuota = self.ejecutar()["codex"]["cuota"]
        self.assertIsNone(cuota["pct"], "la ventana de 5 h no debe aparecer como semanal")
        self.assertEqual(cuota["cinco"]["pct"], 91)

    def test_codex_cada_ventana_por_fecha_parseada(self):
        # La de .900 es posterior aunque, como texto, «12:00:00Z» > «12:00:00.900Z».
        self.rollout([
            self.evento("2026-12-07T12:00:00.900Z", (91, 300)),
            self.evento("2026-12-07T12:00:00Z", (40, 300), (70, 10080)),
            self.evento("2026-12-07T13:00:00+02:00", (12, 300)),  # 11:00 Z: mas antiguo
            '{"timestamp":"2026-12-07T12:00:0',  # linea a medias: no rompe nada
        ])
        cuota = self.ejecutar()["codex"]["cuota"]
        self.assertEqual(cuota["pct"], 70)
        self.assertEqual(cuota["ventana_min"], 10080)
        self.assertEqual(cuota["cinco"]["pct"], 91)

    def test_subagentes_claude_finished_con_espacios(self):
        pid = os.getpid()
        campos = Path(f"/proc/{pid}/stat").read_text().rsplit(") ", 1)[1].split()
        inicio = campos[19]
        sesiones = self.home / ".claude" / "sessions"
        sesiones.mkdir(parents=True)
        (sesiones / f"{pid}.json").write_text(json.dumps(
            {"pid": pid, "procStart": inicio, "status": "busy", "sessionId": "s1"}))
        sub = self.home / ".claude" / "projects" / "p" / "s1" / "subagents"
        sub.mkdir(parents=True)
        (sub / "a.meta.json").write_text('{"finished": true}')   # con espacio: termino
        (sub / "a.jsonl").write_text("{}\n")
        (sub / "b.meta.json").write_text('{"finished": false}')  # sigue trabajando
        (sub / "b.jsonl").write_text("{}\n")
        sesiones_leidas = self.ejecutar()["sesiones"]
        self.assertEqual(sesiones_leidas["claude"], 1)
        self.assertEqual(sesiones_leidas["claude_activas"], 1)
        self.assertEqual(sesiones_leidas["claude_agentes"], 1)

    def test_codex_filtra_por_cuenta_antes_de_cortar_a_20(self):
        self.poner_auth_codex(email="a@example.com", plan="promax", account_id="acc-A")
        # 1 rollout propio antiguo + 22 rollouts mas recientes de otra cuenta.
        self.rollout([
            json.dumps({"type": "session_meta", "payload": {"creator_account_id": "acc-A"}}),
            self.evento(iso(AHORA - 600), (12, 10080), plan="promax"),
        ], nombre="rollout-propio.jsonl")
        propio = self.home / ".codex" / "sessions" / "2026" / "12" / "07" / "rollout-propio.jsonl"
        os.utime(propio, (AHORA - 600, AHORA - 600))
        for i in range(22):
            nombre = f"rollout-ajeno-{i:02d}.jsonl"
            self.rollout([
                json.dumps({"type": "session_meta", "payload": {"creator_account_id": "acc-B"}}),
                self.evento(iso(AHORA - 60 + i), (88, 10080), plan="promax"),
            ], nombre=nombre)
        cuota = self.ejecutar()["codex"]["cuota"]
        self.assertIsNotNone(cuota)
        self.assertEqual(cuota["pct"], 12)

    def test_codex_rollout_mixto_filtra_por_plan_y_descarta_5h_caducada(self):
        self.poner_auth_codex(email="a@example.com", plan="promax", account_id="acc-A")
        self.rollout([
            json.dumps({"type": "session_meta", "payload": {"creator_account_id": "acc-A"}}),
            # Evento anterior de otro plan: debe ignorarse.
            self.evento(iso(AHORA - 10), (66, 10080), plan="pro"),
            # Ventana de 5 h caducada anterior al evento mas reciente de promax.
            self.evento(iso(AHORA - 7200), (98, 300), plan="promax", resets_at=AHORA - 3600),
            # Evento mas reciente de promax (sin secondary 5h).
            self.evento(iso(AHORA - 30), (3, 10080), plan="promax"),
        ], nombre="rollout-mixto.jsonl")
        cuota = self.ejecutar()["codex"]["cuota"]
        self.assertEqual(cuota["pct"], 3)
        self.assertEqual(cuota["plan"], "promax")
        self.assertIsNone(cuota["cinco"], "una 5h caducada anterior al ultimo evento no debe arrastrarse")

    def test_recursos_ps1_no_sobrescribe_dk(self):
        import re
        texto = (RAIZ / "recursos.ps1").read_text(encoding="utf-8")
        asignaciones = re.findall(r"^\s*\$dk\s*=", texto, flags=re.MULTILINE)
        self.assertEqual(len(asignaciones), 1, "recursos.ps1 no debe reutilizar la variable $dk")
        self.assertIn("$discoLee = [long]$dk.DiskReadBytesPersec", texto)
        self.assertIn("$discoEsc = [long]$dk.DiskWriteBytesPersec", texto)

    def test_recursos_ps1_informa_del_procesador(self):
        texto = (RAIZ / "recursos.ps1").read_text(encoding="utf-8")
        # Sin -Property, Win32_Processor calcula LoadPercentage y tarda 1 s mas en cada sonda.
        self.assertIn("Get-CimInstance Win32_Processor -Property Name, NumberOfCores, NumberOfLogicalProcessors", texto)
        for campo in ("cpu_nombre", "cpu_nucleos", "cpu_hilos"):
            self.assertRegex(texto, rf"(?m)^  {campo}\s*=")

    def test_recursos_ps1_informa_de_los_maximos(self):
        texto = (RAIZ / "recursos.ps1").read_text(encoding="utf-8")
        for campo in ("red_bw", "disco_info"):
            self.assertRegex(texto, rf"(?m)^  {campo}\s*=")
        for campo in ("temp_margen", "vatios", "vatios_max"):
            self.assertRegex(texto, rf"[;{{] {campo} = ")
        # enforced.power.limit cambia solo en los portatiles: no sirve de maximo.
        self.assertIn("power.draw,power.max_limit --format", texto)
        # Consultar Win32_PnPEntity sin -ClientOnly recorre todos los dispositivos: 2-4 s por sonda.
        self.assertNotRegex(texto, r"Get-CimInstance[^\n]*Win32_PnPEntity")

    def sonda_linux(self):
        """Funciones de recursos-linux.py sin ejecutar la lectura."""
        codigo = (RAIZ / "recursos-linux.py").read_text(encoding="utf-8").split("\ndev = os.stat")[0]
        ambito = {}
        exec(compile(codigo, "recursos-linux.py", "exec"), ambito)
        return ambito

    def disco_falso(self, raiz, nombre, modelo, enlace=None):
        controladora = raiz / "pci" / nombre
        (controladora / "pcie").mkdir(parents=True)
        (controladora / "model").write_text(modelo + "   \n")
        (controladora / "device").symlink_to("pcie")
        if enlace:
            (controladora / "pcie/current_link_speed").write_text(enlace[0] + "\n")
            (controladora / "pcie/current_link_width").write_text(enlace[1] + "\n")
        disco = raiz / "block" / nombre
        (disco / f"{nombre}p1").mkdir(parents=True)
        (disco / f"{nombre}p1/partition").write_text("1\n")
        (disco / "device").symlink_to(controladora)
        return disco / f"{nombre}p1"

    def test_recursos_linux_conexion_del_disco(self):
        info = self.sonda_linux()["info_disco"]
        with tempfile.TemporaryDirectory() as t:
            raiz = Path(t)
            a = self.disco_falso(raiz, "nvme0n1", "SSD", ("32.0 GT/s PCIe", "4"))
            b = self.disco_falso(raiz, "nvme1n1", "SSD", ("16.0 GT/s PCIe", "4"))
            self.assertEqual(info(a), dict(nombre="SSD", bus="nvme", gen=5, carriles=4, unidades=1))
            md = raiz / "block/md0"
            (md / "md0p1").mkdir(parents=True)
            (md / "md0p1/partition").write_text("1\n")
            (md / "slaves").mkdir()
            for p in (a, b):
                (md / "slaves" / p.name).symlink_to(p)
            # RAID por software: los dos discos y la conexion mas lenta.
            self.assertEqual(info(md / "md0p1"), dict(nombre="2 × SSD", bus="nvme", gen=4, carriles=4, unidades=2))
            c = self.disco_falso(raiz, "nvme2n1", "Otro", ("Unknown", "0"))
            self.assertEqual(info(c), dict(nombre="Otro", bus="nvme", gen=None, carriles=None, unidades=1))
            self.assertIsNone(info(raiz / "block/no-existe"))

    def test_recursos_linux_margen_de_la_gpu(self):
        margen = self.sonda_linux()["margen_gpu"]
        casos = (("GPU Current Temp : 42 C\nGPU T.Limit Temp : 45 C\nGPU Max Operating T.Limit Temp : 0 C", 45),
                 ("GPU Current Temp : 59 C\nGPU Max Operating Temp : 87 C", 28),
                 ("GPU Current Temp : 25 C\nGPU Max Operating Temp : N/A", None))
        for texto, esperado in casos:
            with mock.patch("subprocess.check_output", return_value=texto):
                self.assertEqual(margen(59 if esperado == 28 else 42), esperado)

    def test_recursos_linux_en_este_equipo(self):
        salida = subprocess.run(["python3", str(RAIZ / "recursos-linux.py")], capture_output=True,
                                text=True, timeout=30, check=True).stdout
        datos = json.loads(salida)
        self.assertEqual(datos["cpu_hilos"], len(os.sched_getaffinity(0)))
        self.assertTrue(0 < datos["cpu_nucleos"] <= datos["cpu_hilos"])
        self.assertTrue(datos["cpu_nombre"])
        self.assertTrue(0 <= datos["cpu"] <= 100)


# ---------------------------------------------------------------------------
# recolector.sh
# ---------------------------------------------------------------------------
RECURSOS = {"cpu": 12, "ram_tot": 32.0, "ram_libre": 20.0, "disco_tot": 1000, "disco_libre": 500,
            "encendido_s": 3600, "disco_activo": 3, "gpu": None, "salida": None, "ubuntu": True}


def ubuntu(correo_claude="persona@example.com", semanal=None, cinco=None, codex=None, leido=AHORA):
    return {
        "leido": leido,
        "claude": {"email": correo_claude, "plan": "Max", "vivo": None,
                   "copia": {"at": leido - 60, "ok": True, "semanal": semanal, "cinco": cinco, "modelos": []}},
        "codex": {"email": "codex@example.com", "plan": "plus", "cuota": codex},
        "sesiones": {"claude": 1, "claude_activas": 1, "claude_agentes": 0,
                     "codex": 0, "codex_activas": 0, "codex_agentes": 0},
    }


class Recolector(unittest.TestCase):
    def setUp(self):
        self.base = Path(tempfile.mkdtemp(prefix="recolector-"))
        self.addCleanup(shutil.rmtree, self.base, True)
        self.falso = self.base / "falso"
        self.falso.mkdir()
        self.estado = self.base / "estado"
        self.estado.mkdir()
        self.home = self.base / "home"
        self.home.mkdir()
        # SSH falso: <host>.res para la sonda de Windows, <host>.ubu para WSL.
        ejecutable(self.falso / "ssh", f"""\
            #!/usr/bin/env bash
            dir="{self.falso}"
            while [ "$1" = "-o" ]; do shift 2; done
            host=$1; shift
            orden="$*"
            echo "$host|$orden" >>"$dir/ssh.log"
            entrada=$(cat)
            case "$orden" in
              powershell*) b64=$(printf '%s' "$orden" | sed -n "s/.*FromBase64String('\\([A-Za-z0-9+\\/=]*\\)').*/\\1/p")
                           guion=$(printf '%s' "$b64" | base64 -d | gunzip 2>/dev/null)
                           printf '%s\\n' "$guion" | head -1 >"$dir/$host.ps-cabecera"
                           printf '%s\\n' "$guion" | sed -n 2p >"$dir/$host.ps-zona"
                           [ -f "$dir/$host.res" ] && cat "$dir/$host.res" || exit 255 ;;
              "wsl.exe -l --running -q")
                           [ -f "$dir/$host.wsl" ] && cat "$dir/$host.wsl" || exit 0 ;;
              wsl.exe*)    [ -f "$dir/$host.ubu" ] && cat "$dir/$host.ubu" || exit 255 ;;
              "python3 -") printf '%s' "$entrada" >"$dir/$host.py"
                           [ -f "$dir/$host.res" ] && cat "$dir/$host.res" || exit 255 ;;
              "bash -s"*)  [ -f "$dir/$host.ubu" ] && cat "$dir/$host.ubu" || exit 255 ;;
            esac
            """)
        ejecutable(self.falso / "powershell", f"""\
            #!/usr/bin/env bash
            cat >/dev/null
            cat "{self.falso}/local.res" 2>/dev/null
            """)
        ejecutable(self.falso / "cuota", f"""\
            #!/usr/bin/env bash
            cat "{self.falso}/local.ubu" 2>/dev/null
            """)
        self.ts_exe = self.base / "no-existe-tailscale.exe"

    def con_tailscale(self, estado):
        self.ts_exe = ejecutable(self.falso / "tailscale", f"""\
            #!/usr/bin/env bash
            cat <<'JSON'
            {json.dumps(estado)}
            JSON
            """)

    def equipos(self, lista):
        ruta = self.base / "equipos.json"
        ruta.write_text(json.dumps(lista, ensure_ascii=False))
        return ruta

    def poner(self, host, res=None, ubu=None):
        if res is not None:
            (self.falso / f"{host}.res").write_text(res if isinstance(res, str) else json.dumps(res))
        if ubu is not None:
            (self.falso / f"{host}.ubu").write_text(json.dumps(ubu))

    def ejecutar(self, equipos):
        env = {
            "HOME": str(self.home), "PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8",
            "PANEL_EQUIPOS": str(self.equipos(equipos)), "PANEL_STATE": str(self.estado),
            "PANEL_TS_EXE": str(self.ts_exe), "PANEL_PS_EXE": str(self.falso / "powershell"),
            "PANEL_SSH": str(self.falso / "ssh"), "PANEL_CUOTA_SH": str(self.falso / "cuota"),
            "PANEL_PRESUPUESTO": "20",
        }
        inicio = time.monotonic()
        salida = subprocess.run(["bash", str(RAIZ / "recolector.sh")], env=env, capture_output=True,
                                text=True, timeout=80, check=True).stdout
        self.assertLess(time.monotonic() - inicio, 70)
        datos = json.loads(salida)
        return {q["nombre"]: q for q in datos["equipos"]}, datos

    def ssh_log(self):
        log = self.falso / "ssh.log"
        return log.read_text() if log.exists() else ""

    def test_lan_sin_tailscale_intenta_ssh(self):
        self.poner("sobremesa", RECURSOS, ubuntu())
        eqs, _ = self.ejecutar([{"nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa"}])
        q = eqs["Sobremesa"]
        self.assertEqual(q["sonda"], "ok")
        self.assertIsNone(q["tailscale"])
        self.assertEqual(q["recursos"]["cpu"], 12)
        self.assertEqual(q["claude"]["email"], "persona@example.com")
        self.assertTrue(q["lectura_actual"])

    def test_tailscale_sin_peers_tambien_intenta_ssh(self):
        self.con_tailscale({})
        self.poner("sobremesa", RECURSOS, ubuntu())
        eqs, _ = self.ejecutar([{"nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa"}])
        self.assertEqual(eqs["Sobremesa"]["sonda"], "ok")

    def test_campo_tailscale_vacio_no_desplaza_ssh_y_nombre_con_barra(self):
        self.poner("remoto", RECURSOS, ubuntu())
        eqs, _ = self.ejecutar([{"nombre": "Equipo/Dos", "tailscale": "", "ssh": "remoto"}])
        q = eqs["Equipo/Dos"]
        self.assertEqual(q["ssh_alias"], "remoto")
        self.assertEqual(q["acceso"], "ssh")
        self.assertEqual(q["sonda"], "ok")
        self.assertIn("remoto|powershell", self.ssh_log())

    def test_desconectado_conserva_cache_y_no_se_intenta(self):
        self.con_tailscale({"Self": {"HostName": "principal"},
                            "Peer": {"k": {"HostName": "portatil", "Online": False, "TailscaleIPs": ["100.64.0.9"]}}})
        cache = ubuntu(leido=AHORA - 7200, semanal={"pct": 40, "reset": AHORA + 86400})
        (self.estado / "ubuntu-Portatil.json").write_text(json.dumps(cache))
        eqs, _ = self.ejecutar([{"nombre": "Portatil", "tailscale": "portatil", "ssh": "portatil"}])
        q = eqs["Portatil"]
        self.assertEqual(q["sonda"], "omitida")
        self.assertIsNone(q["recursos"])
        self.assertFalse(q["lectura_actual"])
        self.assertFalse(q["tailscale"]["online"])
        self.assertEqual(q["claude"]["email"], "persona@example.com")
        self.assertEqual(q["claude"]["semanal"]["pct"], 40)
        self.assertEqual(q["lectura"], AHORA - 7200)
        self.assertEqual(self.ssh_log(), "")

    def test_reinicio_cumplido_conserva_dato_y_admite_desfases(self):
        pasado = AHORA - 7200
        futuro = AHORA + 5 * 3600
        self.poner("sobremesa", RECURSOS, ubuntu(semanal={"pct": 92, "reset": iso(pasado, 2)},
                                                 cinco={"pct": 30, "reset": iso(futuro, -5)}))
        eqs, _ = self.ejecutar([{"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa"}])
        semanal = eqs["Sobremesa"]["claude"]["semanal"]
        self.assertEqual(semanal["pct"], 92, "no se fabrica un 0 %")
        self.assertEqual(semanal["reset"], pasado)
        self.assertTrue(semanal["reinicio_cumplido"])
        cinco = eqs["Sobremesa"]["claude"]["cinco"]
        self.assertEqual(cinco["reset"], futuro)
        self.assertNotIn("reinicio_cumplido", cinco)

    def test_sonda_vacia_no_pasa_por_sana(self):
        self.poner("sobremesa", "{}")
        eqs, _ = self.ejecutar([{"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa"}])
        self.assertIsNone(eqs["Sobremesa"]["recursos"])
        self.assertEqual(eqs["Sobremesa"]["sonda"], "fallo")

    def test_correos_se_agrupan_sin_distinguir_mayusculas(self):
        self.poner("uno", RECURSOS, ubuntu(correo_claude="Persona@Example.com",
                                           semanal={"pct": 10, "reset": AHORA + 86400}, leido=AHORA - 600))
        self.poner("dos", RECURSOS, ubuntu(correo_claude="persona@example.com",
                                           semanal={"pct": 55, "reset": AHORA + 86400}, leido=AHORA))
        eqs, _ = self.ejecutar([{"nombre": "Uno", "tailscale": "", "ssh": "uno"},
                                {"nombre": "Dos", "tailscale": "", "ssh": "dos"}])
        self.assertEqual(eqs["Uno"]["claude"]["semanal"]["pct"], 55)
        self.assertEqual(eqs["Dos"]["claude"]["semanal"]["pct"], 55)

    def test_distro_configurable(self):
        self.poner("sobremesa", RECURSOS, ubuntu())
        self.ejecutar([{"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa", "distro": "Ubuntu-24.04"}])
        self.assertIn("wsl.exe -d Ubuntu-24.04 ", self.ssh_log())
        cabecera = (self.falso / "sobremesa.ps-cabecera").read_text().strip()
        self.assertEqual(cabecera, "$Distro = 'Ubuntu-24.04'")

    def test_linux_nativo_sin_powershell_ni_wsl(self):
        self.poner("torre", res=dict(RECURSOS, cpu_nombre="CPU de prueba", cpu_nucleos=64, cpu_hilos=128),
                   ubu=ubuntu("torre@example.com"))
        eqs, _ = self.ejecutar([{"nombre": "Torre", "ssh": "torre", "sistema": "linux"}])
        q = eqs["Torre"]
        self.assertEqual((q["sonda"], q["recursos"]["cpu_hilos"], q["recursos"]["cpu_nombre"]), ("ok", 128, "CPU de prueba"))
        self.assertEqual(q["claude"]["email"], "torre@example.com")
        self.assertTrue(q["lectura_actual"])
        self.assertEqual((self.falso / "torre.py").read_text(), (RAIZ / "recursos-linux.py").read_text().rstrip("\n"))
        self.assertNotIn("powershell", self.ssh_log())
        self.assertNotIn("wsl.exe", self.ssh_log())

    def test_zona_termica_configurable_y_saneada(self):
        self.poner("sobremesa", RECURSOS, ubuntu())
        self.poner("portatil", RECURSOS, ubuntu())
        self.ejecutar([
            {"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa", "temp_zona": "THRM'; rm -rf /"},
            {"nombre": "Portatil", "tailscale": "", "ssh": "portatil", "pendientes": "~/P.md"},
        ])
        self.assertEqual((self.falso / "sobremesa.ps-zona").read_text().strip(), "$ZonaTemp = 'THRMrmrf'")
        # Sin temp_zona la variable va vacia y el campo nuevo no desplaza a los pendientes.
        self.assertEqual((self.falso / "portatil.ps-zona").read_text().strip(), "$ZonaTemp = ''")
        self.assertEqual((self.falso / "portatil.ps-cabecera").read_text().strip(), "$Distro = 'Ubuntu'")

    def test_cuota_se_lee_en_la_distro_activa_que_informa_la_sonda(self):
        self.poner("sobremesa", dict(RECURSOS, distro_activa="Ubuntu-Recuperado"), ubuntu())
        self.ejecutar([{"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa"}])
        self.assertIn("wsl.exe -d Ubuntu-Recuperado ", self.ssh_log())

    def test_cache_antigua_de_codex_con_cinco_horas_como_semanal(self):
        codex = {"at": AHORA - 60, "pct": 91, "reset": AHORA + 3600, "ventana_min": 300,
                 "cinco": {"at": AHORA - 60, "pct": 91, "reset": AHORA + 3600, "ventana_min": 300}}
        self.poner("sobremesa", RECURSOS, ubuntu(codex=codex))
        eqs, _ = self.ejecutar([{"nombre": "Sobremesa", "tailscale": "", "ssh": "sobremesa"}])
        self.assertIsNone(eqs["Sobremesa"]["codex"]["semanal"])
        self.assertEqual(eqs["Sobremesa"]["codex"]["cinco"]["pct"], 91)

    def test_equipo_local(self):
        self.poner("local", RECURSOS, ubuntu())
        eqs, _ = self.ejecutar([{"nombre": "Principal", "tailscale": "", "ssh": "local"},
                                {"nombre": "Movil", "tailscale": "movil", "ssh": None}])
        self.assertEqual(eqs["Principal"]["acceso"], "local")
        self.assertEqual(eqs["Principal"]["sonda"], "ok")
        self.assertEqual(eqs["Movil"]["acceso"], "sin acceso")
        self.assertEqual(eqs["Movil"]["sonda"], "omitida")

    def test_codex_sin_correo_conserva_cuota_local_sin_fusionar(self):
        ubu = ubuntu(codex={"at": AHORA - 60, "pct": 65, "reset": AHORA + 86400, "ventana_min": 10080, "cinco": None, "plan": "pro"})
        ubu["codex"]["email"] = None
        ubu["codex"]["plan"] = "pro"
        self.poner("asus", RECURSOS, ubu)
        eqs, _ = self.ejecutar([{"nombre": "Asus", "tailscale": "", "ssh": "asus"}])
        cx = eqs["Asus"]["codex"]
        self.assertIsNotNone(cx)
        self.assertIsNone(cx["email"])
        self.assertEqual(cx["plan"], "pro")
        self.assertEqual(cx["semanal"]["pct"], 65)

    def test_fallback_sin_powershell_lee_cuota_si_wsl_esta_en_marcha(self):
        # PowerShell falla (sin .res), pero wsl.exe -l --running -q devuelve Ubuntu-Recuperado en UTF-16LE.
        self.poner("asus", ubu=ubuntu())
        (self.falso / "asus.wsl").write_bytes("Debian\r\nUbuntu-Recuperado\r\n".encode("utf-16-le"))
        eqs, _ = self.ejecutar([{"nombre": "Asus", "tailscale": "", "ssh": "asus"}])
        q = eqs["Asus"]
        self.assertEqual(q["sonda"], "fallo")
        self.assertIsNone(q["recursos"])
        self.assertTrue(q["lectura_actual"], "con el respaldo sin PowerShell la lectura de WSL sigue siendo actual")
        self.assertEqual(q["sesiones"]["claude_activas"], 1)
        self.assertIn("asus|wsl.exe -d Ubuntu-Recuperado ", self.ssh_log())

    def test_fallback_sin_powershell_no_despierta_wsl_si_lista_vacia(self):
        self.poner("asus", ubu=ubuntu())
        (self.falso / "asus.wsl").write_bytes(b"")
        eqs, _ = self.ejecutar([{"nombre": "Asus", "tailscale": "", "ssh": "asus"}])
        self.assertFalse(eqs["Asus"]["lectura_actual"])
        self.assertNotIn("wsl.exe -d", self.ssh_log(), "nunca debe despertar WSL si no figura en marcha")

    def test_ubuntu_apagado_no_lanza_fallback(self):
        self.poner("asus", dict(RECURSOS, ubuntu=False), ubuntu())
        (self.falso / "asus.wsl").write_bytes("Ubuntu\r\n".encode("utf-16-le"))
        eqs, _ = self.ejecutar([{"nombre": "Asus", "tailscale": "", "ssh": "asus"}])
        self.assertIs(eqs["Asus"]["ubuntu_activo"], False, "ubuntu_activo=false no debe perderse como null")
        self.assertFalse(eqs["Asus"]["lectura_actual"])
        self.assertNotIn("wsl.exe -l", self.ssh_log())
        self.assertNotIn("wsl.exe -d", self.ssh_log())

    def test_linux_propaga_sistema_y_lee_cuota_aunque_fallen_recursos(self):
        self.poner("torre", ubu=ubuntu("torre@example.com"))
        eqs, _ = self.ejecutar([{"nombre": "Torre", "ssh": "torre", "sistema": "linux"}])
        q = eqs["Torre"]
        self.assertEqual(q["sistema"], "linux")
        self.assertEqual(q["sonda"], "fallo")
        self.assertTrue(q["lectura_actual"])
        self.assertEqual(q["claude"]["email"], "torre@example.com")

    def test_cache_no_colisiona_entre_nombres_con_mismo_slug(self):
        self.poner("a", RECURSOS, ubuntu(correo_claude="uno@example.com"))
        self.poner("b", RECURSOS, ubuntu(correo_claude="dos@example.com"))
        equipos = [
            {"nombre": "HP/1", "tailscale": "a", "ssh": "a"},
            {"nombre": "HP_1", "tailscale": "b", "ssh": "b"},
        ]
        self.ejecutar(equipos)
        self.con_tailscale({"Self": {"HostName": "p"}, "Peer": {
            "1": {"HostName": "a", "Online": False},
            "2": {"HostName": "b", "Online": False},
        }})
        eqs, _ = self.ejecutar(equipos)
        self.assertEqual(eqs["HP/1"]["claude"]["email"], "uno@example.com")
        self.assertEqual(eqs["HP_1"]["claude"]["email"], "dos@example.com")

    def test_correos_vacios_no_se_fusionan_entre_equipos(self):
        u1 = ubuntu(codex={"at": AHORA - 120, "pct": 20, "reset": AHORA + 86400, "ventana_min": 10080, "cinco": None})
        u2 = ubuntu(codex={"at": AHORA - 30, "pct": 99, "reset": AHORA + 86400, "ventana_min": 10080, "cinco": None})
        u1["codex"]["email"] = "   "
        u2["codex"]["email"] = ""
        self.poner("uno", RECURSOS, u1)
        self.poner("dos", RECURSOS, u2)
        eqs, _ = self.ejecutar([{"nombre": "Uno", "ssh": "uno"}, {"nombre": "Dos", "ssh": "dos"}])
        self.assertEqual(eqs["Uno"]["codex"]["semanal"]["pct"], 20)
        self.assertEqual(eqs["Dos"]["codex"]["semanal"]["pct"], 99)

    def test_codex_ventana_24h_no_sobrescribe_semanal(self):
        # En cuota.sh: una ventana posterior de 1440 min no debe pisar la semanal de 10080 min.
        home = Path(tempfile.mkdtemp(prefix="cuota-24h-"))
        self.addCleanup(shutil.rmtree, home, True)
        carpeta = home / ".codex" / "sessions" / "2026" / "12" / "07"
        carpeta.mkdir(parents=True)
        (carpeta / "rollout-a.jsonl").write_text("\n".join([
            CuotaSh.evento("2026-12-07T12:00:00Z", (11, 10080)),
            CuotaSh.evento("2026-12-07T12:05:00Z", (83, 1440)),
        ]) + "\n")
        env = {"HOME": str(home), "PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8"}
        datos = json.loads(subprocess.run(["bash", str(RAIZ / "cuota.sh")], env=env, capture_output=True, text=True, check=True).stdout)
        self.assertEqual(datos["codex"]["cuota"]["pct"], 11)
        self.assertEqual(datos["codex"]["cuota"]["ventana_min"], 10080)

    def test_antigravity_y_procesos_pasan_en_la_salida(self):
        ubu = ubuntu()
        ubu["antigravity"] = {"instalado": True}
        ubu["sesiones"].update({
            "claude_procesos": 4, "claude_workers": 1,
            "codex": 3, "codex_activas": 2, "codex_procesos": 5, "codex_workers": 2,
            "agy": 2, "agy_activas": 1, "agy_agentes": 0, "agy_procesos": 2, "agy_workers": 0,
        })
        self.poner("local", RECURSOS, ubu)
        eqs, _ = self.ejecutar([{"nombre": "Principal", "tailscale": "", "ssh": "local"}])
        q = eqs["Principal"]
        self.assertEqual(q["antigravity"], {"instalado": True})
        self.assertEqual(q["sesiones"]["codex_procesos"], 5)
        self.assertEqual(q["sesiones"]["agy_activas"], 1)


# ---------------------------------------------------------------------------
# consulta.py
# ---------------------------------------------------------------------------
class Consulta(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.c = cargar_consulta()

    def test_cinco_horas_manda_si_es_mayor(self):
        servicio = {"semanal": {"pct": 20, "at": AHORA}, "cinco": {"pct": 91, "at": AHORA}}
        self.assertEqual(self.c.quota(servicio, "claude", AHORA), "91% 5h")
        self.assertEqual(self.c.quota(servicio, "codex", AHORA), "91% 5h")

    def test_antiguedad_igual_en_todas_las_fuentes(self):
        servicio = {"semanal": {"pct": 91, "at": AHORA - 79 * 60, "fuente": "registro"}, "cinco": None}
        self.assertEqual(self.c.quota(servicio, "codex", AHORA), "~91%")

    def test_reinicio_cumplido(self):
        servicio = {"semanal": {"pct": 95, "at": AHORA - 7200, "reset": AHORA - 60, "reinicio_cumplido": True}}
        self.assertEqual(self.c.quota(servicio, "claude", AHORA), "↺")
        mixto = {"semanal": {"pct": 95, "at": AHORA, "reset": AHORA - 60}, "cinco": {"pct": 30, "at": AHORA}}
        self.assertEqual(self.c.quota(mixto, "claude", AHORA), "30% 5h")

    def test_modelo_no_tapa_cuota_general_y_se_nombra_si_va_solo(self):
        con_general = {
            "semanal": {"pct": 78, "at": AHORA},
            "modelos": [{"nombre": "Fable", "pct": 100, "at": AHORA - 7200}],
        }
        self.assertEqual(self.c.quota(con_general, "claude", AHORA), "78%")
        solo_modelo = {
            "semanal": None,
            "modelos": [{"nombre": "Fable", "pct": 100, "at": AHORA}],
        }
        self.assertEqual(self.c.quota(solo_modelo, "claude", AHORA), "100% Fable")

    def test_cloud_status_tolera_tareas_null(self):
        respuesta = mock.Mock(stdout=json.dumps({"tasks": [None, {"status": "completed"}], "cursor": None}))
        with mock.patch.object(self.c.subprocess, "run", return_value=respuesta):
            texto = self.c.cloud_status()
        self.assertIn("2 tareas visibles", texto)
        self.assertIn("1 completadas", texto)

    def test_filas_toleran_campos_ausentes(self):
        snapshot = {"generado": AHORA, "equipos": [{"nombre": "Movil", "recursos": None, "tailscale": None}]}
        filas = self.c.rows_for(snapshot)
        self.assertEqual(filas[0][0], "Movil")

    def test_agy_y_procesos_en_consulta(self):
        snapshot = {
            "generado": AHORA,
            "equipos": [{
                "nombre": "HP", "lectura_actual": True, "recursos": None, "tailscale": {"propio": True},
                "antigravity": {"instalado": True},
                "codex": {"semanal": {"pct": 40, "at": AHORA}},
                "sesiones": {
                    "claude": 1, "claude_activas": 1, "claude_agentes": 0, "claude_procesos": 1,
                    "codex": 3, "codex_activas": 2, "codex_agentes": 1, "codex_procesos": 5,
                    "agy": 2, "agy_activas": 1, "agy_agentes": 0, "agy_procesos": 2,
                },
            }],
        }
        fila = self.c.rows_for(snapshot)[0]
        self.assertIn("2/3+1 (5p)", fila[3])
        self.assertEqual(fila[4], "1/2")
        # Actividad desconocida en AGY se muestra como —/N, nunca como 0/N.
        snapshot["equipos"][0]["antigravity"]["actividad"] = False
        fila2 = self.c.rows_for(snapshot)[0]
        self.assertEqual(fila2[4], "—/2")


if __name__ == "__main__":
    unittest.main()
