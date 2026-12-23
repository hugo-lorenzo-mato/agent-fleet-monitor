"""Pruebas de las mejoras de las sondas: sesiones olvidadas, equipo midiendo,
pendientes de la mision, tmux, configuracion de equipos.json como objeto,
filtro comun de PowerShell colgados y accion.sh.

No tocan la red: SSH, PowerShell y ps se sustituyen por ejecutables falsos.
"""

import datetime as dt
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import textwrap
import time
import unittest

import test_sondas
from test_sondas import RECURSOS, ejecutable, ubuntu

RAIZ = Path(__file__).resolve().parent.parent
POWERSHELL = Path("/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe")


class CuotaBase(unittest.TestCase):
    def setUp(self):
        self.home = Path(tempfile.mkdtemp(prefix="cuota-mejoras-"))
        self.addCleanup(shutil.rmtree, self.home, True)
        self.bin = self.home / "bin"
        self.bin.mkdir()

    def ejecutar(self, **extra):
        env = {"HOME": str(self.home), "PATH": f"{self.bin}:{os.environ['PATH']}", "LC_ALL": "C.UTF-8"}
        env.update(extra)
        salida = subprocess.run(["bash", str(RAIZ / "cuota.sh")], env=env, capture_output=True,
                                text=True, timeout=60, check=True).stdout
        return json.loads(salida)

    def proceso(self, cwd=None):
        """Un proceso real (sleep) que hace de sesion viva."""
        p = subprocess.Popen(["sleep", "120"], cwd=cwd)
        self.addCleanup(p.kill)
        return p


class SesionesOlvidadas(CuotaBase):
    def sesion_claude(self, pid, estado, hace_estado, hace_transcripcion=None, sid="s1"):
        campos = Path(f"/proc/{pid}/stat").read_text().rsplit(") ", 1)[1].split()
        sesiones = self.home / ".claude" / "sessions"
        sesiones.mkdir(parents=True, exist_ok=True)
        (sesiones / f"{pid}.json").write_text(json.dumps({
            "pid": pid, "procStart": campos[19], "status": estado, "sessionId": sid,
            "statusUpdatedAt": int((time.time() - hace_estado) * 1000)}))
        if hace_transcripcion is not None:
            carpeta = self.home / ".claude" / "projects" / "p"
            carpeta.mkdir(parents=True, exist_ok=True)
            t = carpeta / f"{sid}.jsonl"
            t.write_text("{}\n")
            marca = time.time() - hace_transcripcion
            os.utime(t, (marca, marca))

    def test_claude_en_espera_sin_actividad_cuenta_como_olvidada(self):
        p = self.proceso()
        self.sesion_claude(p.pid, "idle", hace_estado=7200, hace_transcripcion=7200)
        time.sleep(2.2)
        ses = self.ejecutar(PANEL_OLVIDO_S="1")["sesiones"]
        self.assertEqual(ses["claude_olvidadas"], 1)
        # Antiguedad: desde el arranque del proceso (lo mas reciente de los tres).
        self.assertGreaterEqual(ses["claude_olvidada_s"], 2)
        self.assertLess(ses["claude_olvidada_s"], 60)

    def test_claude_trabajando_o_con_actividad_reciente_no_esta_olvidada(self):
        p, q = self.proceso(), self.proceso()
        time.sleep(2.2)
        self.sesion_claude(p.pid, "busy", hace_estado=7200, hace_transcripcion=7200)
        self.sesion_claude(q.pid, "idle", hace_estado=7200, hace_transcripcion=0, sid="s2")
        ses = self.ejecutar(PANEL_OLVIDO_S="1")["sesiones"]
        self.assertEqual(ses["claude"], 2)
        self.assertEqual(ses["claude_olvidadas"], 0)
        self.assertEqual(ses["claude_olvidada_s"], 0)

    def test_claude_shell_reciente_es_activa_y_olvidada_no(self):
        p_rec, p_olv, p_wait = self.proceso(), self.proceso(), self.proceso()
        time.sleep(2.2)
        self.sesion_claude(p_rec.pid, "shell", hace_estado=0, hace_transcripcion=0, sid="s_rec")
        self.sesion_claude(p_olv.pid, "shell", hace_estado=7200, hace_transcripcion=7200, sid="s_olv")
        self.sesion_claude(p_wait.pid, "waiting", hace_estado=0, hace_transcripcion=0, sid="s_wait")
        ses = self.ejecutar(PANEL_OLVIDO_S="1")["sesiones"]
        self.assertEqual(ses["claude"], 3)
        self.assertEqual(ses["claude_activas"], 1, "solo la sesion shell reciente cuenta como activa")
        self.assertEqual(ses["claude_olvidadas"], 1, "la sesion shell sin actividad se marca olvidada")

    def proc_falso(self, *entradas):
        """Crea un /proc simulado con procesos codex y un ps falso para etimes."""
        proc_dir = self.home / "proc-falso"
        if proc_dir.exists():
            shutil.rmtree(proc_dir)
        proc_dir.mkdir()
        casos = []
        for pid, etimes, cwd, argv in entradas:
            d = proc_dir / str(pid)
            (d / "fd").mkdir(parents=True)
            (d / "comm").write_text("codex\n")
            (d / "cmdline").write_bytes(b"\0".join(a.encode() for a in argv) + b"\0")
            (d / "cwd").symlink_to(cwd)
            casos.append(f"  {pid}) echo {etimes} ;;")
        cuerpo = "\n".join(casos)
        ejecutable(self.bin / "ps", f"""\
            #!/usr/bin/env bash
            if [ "$1" = "-o" ] && [ "$2" = "etimes=" ] && [ "$3" = "-p" ]; then
              case "$4" in
            {cuerpo}
              esac
              exit 0
            fi
            exec /bin/ps "$@"
            """)
        return str(proc_dir)

    def ps_falso(self, pid, etimes, cwd):
        return self.proc_falso((pid, etimes, cwd, ["/opt/codex", "--yolo"]))

    def rollout(self, carpeta, hace_creado, hace_modificado, origen="codex-tui", con_marca=True):
        creado = dt.datetime.fromtimestamp(time.time() - hace_creado)
        nombre = f"rollout-{creado:%Y-%m-%dT%H-%M-%S}-0000.jsonl"
        destino = self.home / ".codex" / "sessions" / "2026" / "12" / "14"
        destino.mkdir(parents=True, exist_ok=True)
        r = destino / nombre
        utc = dt.datetime.fromtimestamp(time.time() - hace_creado, dt.timezone.utc)
        cabecera = {"timestamp": f"{utc:%Y-%m-%dT%H:%M:%S}.123Z", "type": "session_meta",
                    "payload": {"cwd": str(carpeta), "originator": origen}}
        if not con_marca:
            del cabecera["timestamp"]
        r.write_text(json.dumps(cabecera) + "\n")
        marca = time.time() - hace_modificado
        os.utime(r, (marca, marca))

    def test_codex_interactivo_sin_actividad_un_dia_esta_olvidado(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.ps_falso(9001, 200000, carpeta)
        self.rollout(carpeta, hace_creado=150000, hace_modificado=100000)
        ses = self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]
        self.assertEqual(ses["codex_olvidadas"], 1)
        self.assertAlmostEqual(ses["codex_olvidada_s"], 100000, delta=120)

    def test_codex_sin_marca_en_la_cabecera_usa_la_hora_del_nombre(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.ps_falso(9002, 200000, carpeta)
        self.rollout(carpeta, hace_creado=150000, hace_modificado=100000, con_marca=False)
        self.assertEqual(self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]["codex_olvidadas"], 1)

    def test_rollout_de_un_proceso_mas_nuevo_no_cuenta_para_el_viejo(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.proc_falso(
            (9003, 200000, carpeta, ["/opt/codex"]),
            (9004, 3600, carpeta, ["/opt/codex"]),
        )
        self.rollout(carpeta, hace_creado=150000, hace_modificado=100000)   # del viejo, quieto
        self.rollout(carpeta, hace_creado=1800, hace_modificado=30)          # del nuevo, activo
        ses = self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]
        self.assertEqual(ses["codex_olvidadas"], 1)
        self.assertAlmostEqual(ses["codex_olvidada_s"], 100000, delta=120)

    def test_codex_con_rollout_reciente_o_ajeno_no_se_marca_por_error(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.ps_falso(9005, 200000, carpeta)
        self.rollout(carpeta, hace_creado=150000, hace_modificado=60)
        ses = self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]
        self.assertEqual(ses["codex_olvidadas"], 0)

    def test_codex_procesos_casi_simultaneos_no_se_marcan(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.proc_falso(
            (9006, 200060, carpeta, ["/opt/codex"]),
            (9007, 200000, carpeta, ["/opt/codex"]),
        )
        # Cada uno crea su rollout al arrancar; los dos siguen activos.
        self.rollout(carpeta, hace_creado=200050, hace_modificado=20)
        self.rollout(carpeta, hace_creado=199990, hace_modificado=25)
        self.assertEqual(self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]["codex_olvidadas"], 0)

    def test_claude_status_updated_at_como_texto_no_quita_la_sesion(self):
        p = self.proceso()
        campos = Path(f"/proc/{p.pid}/stat").read_text().rsplit(") ", 1)[1].split()
        sesiones = self.home / ".claude" / "sessions"
        sesiones.mkdir(parents=True)
        (sesiones / f"{p.pid}.json").write_text(json.dumps(
            {"pid": p.pid, "procStart": campos[19], "status": "busy", "sessionId": "s", "statusUpdatedAt": "1797000000000"}))
        ses = self.ejecutar()["sesiones"]
        self.assertEqual((ses["claude"], ses["claude_activas"]), (1, 1))

    def test_codex_exec_no_cuenta_como_actividad_de_la_interfaz(self):
        carpeta = self.home / "trabajo"
        carpeta.mkdir()
        proc_dir = self.proc_falso(
            (9008, 200000, carpeta, ["/opt/codex", "--yolo"]),
            (9009, 200000, carpeta, ["codex-linux-sandbox", "--launcher-statm-fd=4"]),
            (9010, 200000, carpeta, ["/opt/codex", "exec", "tarea"]),
        )
        self.rollout(carpeta, hace_creado=150000, hace_modificado=100000)
        self.rollout(carpeta, hace_creado=30, hace_modificado=10, origen="codex_exec")
        self.assertEqual(self.ejecutar(PANEL_PROC=proc_dir)["sesiones"]["codex_olvidadas"], 1)


class MidiendoPendientesTmux(CuotaBase):
    def test_midiendo_casa_con_pgrep(self):
        p = subprocess.Popen(["sleep", "4321"])
        self.addCleanup(p.kill)
        self.assertIs(self.ejecutar(PANEL_MIDIENDO="sleep 4321")["midiendo"], True)
        self.assertIs(self.ejecutar(PANEL_MIDIENDO="sleep 98765")["midiendo"], False)
        self.assertIsNone(self.ejecutar()["midiendo"])

    def test_pendientes_secciones_y_primer_parrafo(self):
        md = self.home / "mision.md"
        md.write_bytes(textwrap.dedent("""\
            # Necesita al usuario

            ## 0. Disco lleno

            **Qué pasa.** Falta espacio.

            ## 1. (Hecho a las 18:33) Despliegue
            Texto.
            ## Notas sin numero
            Nada.
            ## 12. Sin parrafo
            ## 13. Con\tdetalle
            **RESUELTO a la 01:45: A.**
            """).replace("\n", "\r\n").encode())
        pend = self.ejecutar(PANEL_PENDIENTES="~/mision.md")["pendientes"]
        self.assertTrue(pend["existe"])
        self.assertEqual(pend["archivo"], "mision.md")
        secciones = {s["n"]: s for s in pend["secciones"]}
        self.assertEqual(sorted(secciones), [0, 1, 12, 13])
        self.assertEqual(secciones[0]["titulo"], "Disco lleno")
        self.assertEqual(secciones[0]["inicio"], "**Qué pasa.** Falta espacio.")
        self.assertEqual(secciones[1]["titulo"], "(Hecho a las 18:33) Despliegue")
        self.assertEqual(secciones[12]["inicio"], "")
        self.assertEqual(secciones[13]["titulo"], "Con detalle")
        self.assertTrue(secciones[13]["inicio"].startswith("**RESUELTO"))

    def test_pendientes_ignora_codigo_y_comentarios(self):
        md = self.home / "m.md"
        md.write_text("## 1. Real\n<!-- nota\nde varias lineas -->\n**RESUELTO: A.**\n```\n## 2. Ejemplo en codigo\n```\n## 3. Otra\nTexto\n")
        pend = self.ejecutar(PANEL_PENDIENTES=str(md))["pendientes"]
        self.assertEqual([(x["n"], x["inicio"]) for x in pend["secciones"]], [(1, "**RESUELTO: A.**"), (3, "Texto")])

    def test_pendientes_grandes_no_rompen_la_lectura(self):
        md = self.home / "grande.md"
        titulo = "Título con acentos y símbolos ¿¡ñ€ " * 20
        md.write_text("".join(f"## {i}. {titulo}\n\n{'Párrafo largo ' * 50}\n\n" for i in range(700)))
        datos = self.ejecutar(PANEL_PENDIENTES=str(md))
        pend = datos["pendientes"]
        self.assertEqual(pend["total"], 700)
        self.assertEqual(len(pend["secciones"]), 500)
        self.assertEqual(pend["secciones"][-1]["n"], 699, "se conservan las ultimas, que suelen ser las abiertas")
        self.assertIsNotNone(datos["claude"])

    def test_pendientes_fichero_inexistente(self):
        pend = self.ejecutar(PANEL_PENDIENTES="/no/existe/PENDIENTES.md")["pendientes"]
        self.assertFalse(pend["existe"])
        self.assertEqual(pend["secciones"], [])

    def test_tmux_siempre_presente(self):
        datos = self.ejecutar(TMUX_TMPDIR=str(self.home))
        self.assertEqual(datos["tmux"], {"ubuntu": 0, "windows": 0})


class RecolectorMejoras(unittest.TestCase):
    # Mismo andamiaje que test_sondas.Recolector, sin heredar (ni repetir) sus pruebas.
    con_tailscale = test_sondas.Recolector.con_tailscale
    poner = test_sondas.Recolector.poner
    ejecutar = test_sondas.Recolector.ejecutar
    ssh_log = test_sondas.Recolector.ssh_log

    def setUp(self):
        test_sondas.Recolector.setUp(self)
        # El ssh falso guarda tambien la entrada de cuota.sh y el guion de PowerShell enteros.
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
                           printf '%s' "$b64" | base64 -d | gunzip >"$dir/$host.ps-guion" 2>/dev/null
                           [ -f "$dir/$host.res" ] && cat "$dir/$host.res" || exit 255 ;;
              wsl.exe*)    printf '%s\\n' "$entrada" | grep '^PANEL_' >"$dir/$host.wsl-vars"
                           [ -f "$dir/$host.ubu" ] && cat "$dir/$host.ubu" || exit 255 ;;
            esac
            """)
        ejecutable(self.falso / "cuota", f"""\
            #!/usr/bin/env bash
            printf '%s\\n%s\\n' "${{PANEL_MIDIENDO-}}" "${{PANEL_PENDIENTES-}}" >"{self.falso}/local.vars"
            cat "{self.falso}/local.ubu" 2>/dev/null
            """)

    def equipos(self, lista):
        ruta = self.base / "equipos.json"
        ruta.write_text(json.dumps(lista, ensure_ascii=False))
        return ruta

    def test_objeto_con_pendientes_de_nivel_superior_y_midiendo(self):
        self.poner("local", RECURSOS, dict(ubuntu(), midiendo=True, tmux={"ubuntu": 2, "windows": 0}))
        self.poner("remoto", RECURSOS, dict(ubuntu(), pendientes={"archivo": "P.md", "existe": True, "secciones": []}))
        eqs, _ = self.ejecutar({
            "equipos": [
                {"nombre": "Principal", "tailscale": "", "ssh": "local", "midiendo": "bench --run 'a b'"},
                {"nombre": "Remoto", "tailscale": "", "ssh": "remoto", "midiendo": "it's \"x\" $HOME"},
            ],
            "pendientes": {"equipo": "Remoto", "archivo": "~/mis docs/P.md"},
        })
        self.assertEqual((self.falso / "local.vars").read_text().splitlines(), ["bench --run 'a b'", ""])
        variables = (self.falso / "remoto.wsl-vars").read_text()
        # Las variables viajan por stdin con comillas de bash: se evaluan igual que se escribieron.
        valores = subprocess.run(["bash", "-c", variables + '\nprintf "%s\\n%s" "$PANEL_MIDIENDO" "$PANEL_PENDIENTES"'],
                                 capture_output=True, text=True, check=True).stdout.splitlines()
        self.assertEqual(valores, ["it's \"x\" $HOME", "~/mis docs/P.md"])
        self.assertTrue(eqs["Principal"]["midiendo"])
        self.assertEqual(eqs["Principal"]["tmux"]["ubuntu"], 2)
        self.assertEqual(eqs["Remoto"]["pendientes"]["archivo"], "P.md")

    def test_pendientes_por_equipo_y_lista_clasica_sin_campos_nuevos(self):
        self.poner("remoto", RECURSOS, ubuntu())
        self.ejecutar([{"nombre": "Remoto", "tailscale": "", "ssh": "remoto", "pendientes": {"archivo": "/srv/P.md"}}])
        self.assertIn("PANEL_PENDIENTES=/srv/P.md", (self.falso / "remoto.wsl-vars").read_text())
        (self.falso / "remoto.wsl-vars").unlink()
        eqs, _ = self.ejecutar([{"nombre": "Remoto", "tailscale": "", "ssh": "remoto"}])
        self.assertEqual((self.falso / "remoto.wsl-vars").read_text().strip(), "")
        self.assertIsNone(eqs["Remoto"]["midiendo"])
        self.assertIsNone(eqs["Remoto"]["pendientes"])

    def test_pendientes_en_cache_sin_configuracion_no_se_muestran(self):
        self.con_tailscale({"Self": {"HostName": "principal"},
                            "Peer": {"k": {"HostName": "portatil", "Online": False}}})
        cache = dict(ubuntu(leido=1), pendientes={"archivo": "P.md", "existe": True, "secciones": [{"n": 1, "titulo": "x"}]})
        (self.estado / "ubuntu-Portatil.json").write_text(json.dumps(cache))
        eqs, _ = self.ejecutar([{"nombre": "Portatil", "tailscale": "portatil", "ssh": "portatil"}])
        self.assertIsNone(eqs["Portatil"]["pendientes"])
        eqs, _ = self.ejecutar([{"nombre": "Portatil", "tailscale": "portatil", "ssh": "portatil", "pendientes": "~/P.md"}])
        self.assertEqual(eqs["Portatil"]["pendientes"]["archivo"], "P.md")

    def test_midiendo_de_una_lectura_en_cache_no_se_muestra(self):
        self.con_tailscale({"Self": {"HostName": "principal"},
                            "Peer": {"k": {"HostName": "portatil", "Online": False}}})
        (self.estado / "ubuntu-Portatil.json").write_text(json.dumps(dict(ubuntu(leido=1), midiendo=True)))
        eqs, _ = self.ejecutar([{"nombre": "Portatil", "tailscale": "portatil", "ssh": "portatil", "midiendo": "x"}])
        self.assertIsNone(eqs["Portatil"]["midiendo"])

    def test_la_sonda_lleva_el_filtro_comun_de_colgados(self):
        self.poner("remoto", RECURSOS, ubuntu())
        self.ejecutar([{"nombre": "Remoto", "tailscale": "", "ssh": "remoto"}])
        guion = (self.falso / "remoto.ps-guion").read_text()
        self.assertTrue(guion.startswith("$Distro = 'Ubuntu'\n"))
        self.assertLess(guion.index("function Get-Colgados"), guion.index("Get-Colgados -Procesos"))


@unittest.skipUnless(POWERSHELL.exists(), "sin PowerShell de Windows")
class FiltroColgados(unittest.TestCase):
    """El filtro de colgados.ps1 con procesos sinteticos en Windows PowerShell."""

    def ejecutar(self, prueba):
        import base64
        arranque = "$s=[Console]::In.ReadToEnd(); Invoke-Expression $s"
        codificado = base64.b64encode(arranque.encode("utf-16-le")).decode()
        comun = textwrap.dedent("""\
            $t = (Get-Date).AddHours(-1); $t2 = (Get-Date).AddHours(-2); $n = Get-Date
            $sonda = 'powershell -NoProfile -NonInteractive -EncodedCommand JABXAD0='
            function P($id,$pp,$name,$s,$c,$cl='') { [pscustomobject]@{ProcessId=$id;ParentProcessId=$pp;Name=$name;SessionId=$s;CreationDate=$c;CommandLine=$cl} }
            $procs = @( (P 10 1 'sshd.exe' 0 $t2),
              (P 100 999 'cmd.exe' 0 $t), (P 101 100 'powershell.exe' 0 $t $sonda), (P 102 100 'conhost.exe' 0 $t),
              (P 103 101 'conhost.exe' 0 $t), (P 104 101 'notepad.exe' 0 $t),
              (P 200 10 'cmd.exe' 0 $t), (P 201 200 'powershell.exe' 0 $t $sonda), (P 202 200 'conhost.exe' 0 $t),
              (P 300 998 'cmd.exe' 0 $n), (P 301 300 'powershell.exe' 0 $n $sonda),
              (P 400 997 'cmd.exe' 1 $t), (P 401 400 'powershell.exe' 1 $t $sonda),
              (P 500 996 'cmd.exe' 0 $t), (P 501 500 'pwsh.exe' 0 $t $sonda),
              (P 600 995 'explorer.exe' 0 $t), (P 601 600 'powershell.exe' 0 $t $sonda),
              (P 700 994 'cmd.exe' 0 $t), (P 701 700 'powershell.exe' 0 $t 'powershell -File tarea.ps1'),
              (P 800 993 'cmd.exe' 0 $t2), (P 801 800 'powershell.exe' 0 $t2 $sonda), (P 802 800 'python.exe' 0 $t2),
              (P 900 992 'cmd.exe' 0 $n), (P 901 900 'powershell.exe' 0 $t $sonda) )
            $lim = (Get-Date).AddMinutes(-10)
            function Ids($a) { (@($a.procesos | ForEach-Object { $_.ProcessId }) | Sort-Object) -join ',' }
            """)
        guion = (RAIZ / "colgados.ps1").read_text(encoding="utf-8") + "\n" + comun + prueba
        salida = subprocess.run([str(POWERSHELL), "-NoProfile", "-NonInteractive", "-EncodedCommand", codificado],
                                input=guion.encode("utf-8"), capture_output=True, timeout=60,
                                cwd="/mnt/c").stdout.decode("utf-8", "replace")
        return [l.strip() for l in salida.splitlines() if l.startswith("R ")]

    def test_recuento_de_la_sonda(self):
        # 101, 701, 801 y 901 casan con el filtro de la sonda (901: su cmd es posterior, PID reutilizado).
        self.assertEqual(self.ejecutar('"R " + @(Get-Colgados -Procesos $procs -Limite $lim).Count'), ["R 4"])

    def test_cierre_solo_con_firma_de_sonda_y_arbol_inequivoco(self):
        r = self.ejecutar('$a = Get-ArbolColgados -Procesos $procs -Limite $lim; "R $($a.colgados) $($a.elegidos) $($a.omitidos) " + (Ids $a)')
        # 701 sin firma y 901 con cmd posterior se omiten; el cmd 800 tiene otro hijo (python) y se queda.
        self.assertEqual(r, ["R 4 2 2 100,101,102,103,801"])

    def test_cierre_respeta_el_maximo_confirmado_empezando_por_el_mas_antiguo(self):
        r = self.ejecutar('$a = Get-ArbolColgados -Procesos $procs -Limite $lim -Maximo 1; "R $($a.elegidos) " + (Ids $a)')
        self.assertEqual(r, ["R 1 801"])


class Accion(unittest.TestCase):
    def setUp(self):
        self.base = Path(tempfile.mkdtemp(prefix="accion-"))
        self.addCleanup(shutil.rmtree, self.base, True)
        (self.base / "equipos.json").write_text(json.dumps({"equipos": [
            {"nombre": "Principal", "ssh": "local"}, {"nombre": "Otro PC", "ssh": "otro"}, {"nombre": "Móvil", "ssh": None}]}))
        self.log = self.base / "log"
        ejecutable(self.base / "ssh", f"""\
            #!/usr/bin/env bash
            while [ "$1" = "-o" ]; do shift 2; done
            echo "$1|$2" >>"{self.log}"
            b64=$(printf '%s' "$2" | sed -n "s/.*FromBase64String('\\([A-Za-z0-9+\\/=]*\\)').*/\\1/p")
            printf '%s' "$b64" | base64 -d | gunzip >"{self.base}/guion" 2>/dev/null
            echo '{{"ok":true,"colgados":3,"cerrados":7,"fallidos":0}}'
            """)
        ejecutable(self.base / "powershell", f"""\
            #!/usr/bin/env bash
            b64=$(printf '%s' "$*" | sed -n "s/.*FromBase64String('\\([A-Za-z0-9+\\/=]*\\)').*/\\1/p")
            printf '%s' "$b64" | base64 -d | gunzip >"{self.base}/guion-local" 2>/dev/null
            printf '#< CLIXML\\r\\n{{"ok":true,"colgados":0,"cerrados":0,"fallidos":0}}\\r\\n'
            """)

    def ejecutar(self, *args):
        env = {"PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8", "PANEL_EQUIPOS": str(self.base / "equipos.json"),
               "PANEL_SSH": str(self.base / "ssh"), "PANEL_PS_EXE": str(self.base / "powershell")}
        r = subprocess.run(["bash", str(RAIZ / "accion.sh"), *args], env=env, capture_output=True, text=True, timeout=30)
        return r.returncode, json.loads(r.stdout)

    def test_remoto_por_ssh_con_el_filtro_comun(self):
        rc, datos = self.ejecutar("cerrar-colgados", "Otro PC", "3", "otro")
        self.assertEqual(rc, 0)
        self.assertEqual(datos["cerrados"], 7)
        self.assertTrue(self.log.read_text().startswith("otro|powershell -NoProfile -NonInteractive -Command "))
        guion = (self.base / "guion").read_text()
        self.assertIn("function Get-ArbolColgados", guion)
        self.assertTrue(guion.startswith("$Maximo = 3\n"))
        self.assertEqual(guion.count(".Kill()"), 1, "solo se cierran los procesos del arbol de colgados")
        self.assertNotIn("Stop-Process", guion)

    def test_local_por_powershell(self):
        rc, datos = self.ejecutar("cerrar-colgados", "Principal", "1", "local")
        self.assertEqual((rc, datos["ok"]), (0, True))
        self.assertIn("Get-ArbolColgados", (self.base / "guion-local").read_text())

    def test_errores(self):
        self.assertEqual(self.ejecutar("cerrar-colgados", "Móvil", "1", "null")[1]["ok"], False)
        self.assertIn("desconocido", self.ejecutar("cerrar-colgados", "Nadie", "1", "x")[1]["error"])
        self.assertIn("ha cambiado", self.ejecutar("cerrar-colgados", "Otro PC", "1", "otro-alias")[1]["error"])
        self.assertIn("maximo", self.ejecutar("cerrar-colgados", "Otro PC", "0", "otro")[1]["error"])
        self.assertIn("maximo", self.ejecutar("cerrar-colgados", "Otro PC", "1;rm", "otro")[1]["error"])
        self.assertEqual(self.ejecutar("borrar-todo", "Otro PC", "1", "otro")[0], 1)
        self.assertEqual(self.ejecutar("cerrar-colgados", "Otro PC")[0], 1)
        self.assertFalse(self.log.exists(), "un error no llega a conectar")

    def test_el_vigilante_vence_antes_que_el_limite_local(self):
        texto = (RAIZ / "accion.sh").read_text(encoding="utf-8")
        segundos = int(re.search(r"^PS_WATCHDOG_S=(\d+)", texto, re.M).group(1))
        limite = int(re.search(r"^LIMITE_LOCAL=(\d+)", texto, re.M).group(1))
        self.assertLess(segundos, limite)
        rc, _ = self.ejecutar("cerrar-colgados", "Otro PC", "3", "otro")
        self.assertEqual(rc, 0)
        orden = self.log.read_text().strip().split("|", 1)[1]
        self.assertLess(orden.find("Start-Sleep"), orden.find("Invoke-Expression"))
        self.assertNotIn("Console]::In", orden)
        self.assertLess(len(orden), 8000)


if __name__ == "__main__":
    unittest.main()
