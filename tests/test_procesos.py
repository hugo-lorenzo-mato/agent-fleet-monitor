"""Pruebas del monitor de procesos bajo demanda (procesos.sh, procesos.ps1,
procesos-linux.py) y de las correcciones de statusline y recursos-linux.py."""

import base64
import gzip
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import textwrap
import unittest
from unittest import mock

RAIZ = Path(__file__).resolve().parent.parent


def ejecutable(ruta, contenido):
    ruta.write_text(textwrap.dedent(contenido))
    ruta.chmod(0o755)
    return ruta


class ProcesosTransporteTest(unittest.TestCase):
    def test_comando_ps_bajo_limite_cmd_y_sin_variable_pid(self):
        ps1 = (RAIZ / "procesos.ps1").read_text(encoding="utf-8")
        # $pid es variable automatica de solo lectura en PowerShell.
        self.assertNotRegex(ps1, r"\$pid\b", "procesos.ps1 no debe usar la variable automatica $pid")
        script = f"""
        set -euo pipefail
        PROCESOS_PS1="{RAIZ}/procesos.ps1"
        PS_WATCHDOG_S=13
        eval "$(sed -n '/^comando_ps()/,/^}}/p' "{RAIZ}/procesos.sh")"
        comando_ps
        """
        arranque = subprocess.run(["bash", "-c", script], capture_output=True, text=True, check=True).stdout
        orden = f'powershell -NoProfile -NonInteractive -Command "{arranque}"'
        self.assertLess(len(orden), 8000, f"orden demasiado larga para cmd.exe: {len(orden)}")
        self.assertNotIn("%", arranque)
        self.assertNotIn("!", arranque)
        self.assertNotIn('"', arranque)
        self.assertLess(arranque.find("Start-Sleep"), arranque.find("Invoke-Expression"))
        self.assertTrue(arranque.rstrip().endswith("[Diagnostics.Process]::GetCurrentProcess().Kill()"))
        b64 = re.search(r"FromBase64String\('([A-Za-z0-9+/=]+)'\)", arranque).group(1)
        guion = gzip.decompress(base64.b64decode(b64)).decode("utf-8")
        self.assertIn("Win32_Process", guion)
        self.assertIn("UTF8Encoding", guion)
        self.assertIn("cim_error", guion)


class ProcesosLinuxTest(unittest.TestCase):
    def test_procesos_linux_sobre_proc_real(self):
        res = subprocess.run(["python3", str(RAIZ / "procesos-linux.py"), "wsl", "Ubuntu"],
                             capture_output=True, text=True, timeout=15, check=True)
        datos = json.loads(res.stdout)
        self.assertTrue(datos["ok"])
        self.assertEqual(datos["origen"], "wsl")
        self.assertEqual(datos["distro"], "Ubuntu")
        self.assertGreater(len(datos["procesos"]), 0)
        self.assertGreaterEqual(datos["cpu_logicas"], 1)
        for p in datos["procesos"][:10]:
            self.assertIn("pid", p)
            self.assertIn("inicio", p)
            self.assertIn("nombre", p)
            self.assertNotIn("cmdline", p)

    def test_recursos_linux_nvidia_na_conserva_vram_y_temp(self):
        codigo = (RAIZ / "recursos-linux.py").read_text(encoding="utf-8").split("\ndev = os.stat")[0]
        ambito = {}
        exec(compile(codigo, "recursos-linux.py", "exec"), ambito)
        with mock.patch("subprocess.check_output", side_effect=[
            "GPU-123, RTX 4090, [N/A], 12288, 24576, 52, [N/A], 450\n",
            "GPU Current Temp : 52 C\nGPU Max Operating Temp : 88 C\n",
        ]):
            g = ambito["gpu"]()
        self.assertIsNotNone(g)
        self.assertIsNone(g["pct"])
        self.assertEqual(g["vram_usada"], 12.0)
        self.assertEqual(g["vram_tot"], 24.0)
        self.assertEqual(g["temp"], 52)
        self.assertEqual(g["temp_margen"], 36)
        self.assertIsNone(g["vatios"])
        self.assertEqual(g["vatios_max"], 450)


class ProcesosShTest(unittest.TestCase):
    def setUp(self):
        self.base = Path(tempfile.mkdtemp(prefix="procesos-sh-"))
        self.addCleanup(shutil.rmtree, self.base, True)
        self.falso = self.base / "falso"
        self.falso.mkdir()
        self.equipos_f = self.base / "equipos.json"
        self.equipos_f.write_text(json.dumps([
            {"nombre": "Win", "ssh": "win-host", "distro": "Ubuntu"},
            {"nombre": "Lin", "ssh": "lin-host", "sistema": "linux"},
            {"nombre": "Movil", "ssh": None},
        ]))
        ejecutable(self.falso / "ssh", f"""\
            #!/usr/bin/env bash
            dir="{self.falso}"
            while [ "$1" = "-o" ]; do shift 2; done
            host=$1; shift
            orden="$*"
            echo "$host|$orden" >>"$dir/ssh.log"
            cat >/dev/null
            case "$orden" in
              "wsl.exe -l --running -q") [ -f "$dir/$host.wsl" ] && cat "$dir/$host.wsl" || true ;;
              powershell*) echo '{{"ok":true,"version":1,"origen":"windows","capturado":1,"muestra_ms":500,"cpu_logicas":8,"parcial":false,"procesos":[]}}' ;;
              wsl.exe*)    echo '{{"ok":true,"version":1,"origen":"wsl","distro":"Ubuntu","capturado":1,"muestra_ms":500,"cpu_logicas":8,"parcial":false,"procesos":[]}}' ;;
              python3*)    echo '{{"ok":true,"version":1,"origen":"linux","capturado":1,"muestra_ms":500,"cpu_logicas":16,"parcial":false,"procesos":[]}}' ;;
            esac
            """)

    def ejecutar(self, *args):
        env = {
            "HOME": str(self.base), "PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8",
            "PANEL_EQUIPOS": str(self.equipos_f), "PANEL_SSH": str(self.falso / "ssh"),
        }
        p = subprocess.run(["bash", str(RAIZ / "procesos.sh"), *args], env=env, capture_output=True, text=True, timeout=20)
        return p.returncode, json.loads(p.stdout)

    def test_rechaza_equipo_desconocido_y_sin_acceso(self):
        rc, d = self.ejecutar("NoExiste", "auto")
        self.assertNotEqual(rc, 0)
        self.assertFalse(d["ok"])
        rc2, d2 = self.ejecutar("Movil", "auto")
        self.assertNotEqual(rc2, 0)
        self.assertEqual(d2["codigo"], "sin_acceso")

    def test_wsl_apagado_no_se_despierta(self):
        rc, d = self.ejecutar("Win", "wsl")
        self.assertNotEqual(rc, 0)
        self.assertEqual(d["codigo"], "wsl_apagado")
        log = (self.falso / "ssh.log").read_text()
        self.assertNotIn("wsl.exe -d", log)

    def test_wsl_local_rechaza_distro_inexistente(self):
        eq_local = self.base / "equipos-local.json"
        eq_local.write_text(json.dumps([{"nombre": "Local", "ssh": "local", "distro": "Ubuntu"}]))
        env = {
            "HOME": str(self.base), "PATH": f"{self.falso}:{os.environ['PATH']}", "LC_ALL": "C.UTF-8",
            "PANEL_EQUIPOS": str(eq_local), "WSL_DISTRO_NAME": "Ubuntu",
        }
        ejecutable(self.falso / "wsl.exe", "#!/usr/bin/env bash\nprintf 'Ubuntu\\r\\n'\n")
        p = subprocess.run(["bash", str(RAIZ / "procesos.sh"), "Local", "wsl", "DistroInexistente"],
                           env=env, capture_output=True, text=True, timeout=20)
        self.assertNotEqual(p.returncode, 0)
        d = json.loads(p.stdout)
        self.assertFalse(d["ok"])
        self.assertEqual(d["codigo"], "wsl_apagado")

    def test_propaga_error_explicito_de_sonda_cim(self):
        ejecutable(self.falso / "ssh", """\
            #!/usr/bin/env bash
            cat >/dev/null
            echo '{"ok":false,"codigo":"cim_error","error":"No se pudo leer Win32_Process"}'
            """)
        rc, d = self.ejecutar("Win", "windows")
        self.assertNotEqual(rc, 0)
        self.assertEqual(d["codigo"], "cim_error")

    def test_windows_wsl_activo_y_linux(self):
        rc, d = self.ejecutar("Win", "windows")
        self.assertEqual(rc, 0)
        self.assertEqual((d["equipo"], d["origen"]), ("Win", "windows"))

        (self.falso / "win-host.wsl").write_bytes("Ubuntu\r\n".encode("utf-16-le"))
        rc2, d2 = self.ejecutar("Win", "wsl")
        self.assertEqual(rc2, 0)
        self.assertEqual((d2["equipo"], d2["origen"]), ("Win", "wsl"))

        rc3, d3 = self.ejecutar("Lin", "auto")
        self.assertEqual(rc3, 0)
        self.assertEqual((d3["equipo"], d3["origen"]), ("Lin", "linux"))


class StatuslineFixesTest(unittest.TestCase):
    def test_prompt_cache_warm_false_se_detecta_y_no_escribe_tmp(self):
        home = Path(tempfile.mkdtemp(prefix="sl-"))
        self.addCleanup(shutil.rmtree, home, True)
        tmp = home / "tmp"
        tmp.mkdir()
        payload = json.dumps({
            "context_window": {"used_percentage": 20},
            "prompt_cache": {"caching_observed": True, "warm": False},
        })
        env = {"HOME": str(home), "TMPDIR": str(tmp), "PATH": os.environ["PATH"], "LC_ALL": "C.UTF-8", "STATUSLINE_DEBUG": "0"}
        out = subprocess.run(["bash", str(RAIZ / "statusline" / "statusline-command.sh")],
                             input=payload, env=env, capture_output=True, text=True, check=True).stdout
        self.assertIn("caché caducada", out)
        self.assertFalse((tmp / "claude-statusline-last.json").exists())
        self.assertFalse((home / ".cache" / "claude-statusline-last.json").exists())


if __name__ == "__main__":
    unittest.main()
