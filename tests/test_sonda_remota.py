"""La sonda remota de Windows no puede quedarse viva si se cuelga ni bloquearse en el pipe stdin
de OpenSSH para Windows (9.5p2): viaja comprimida en gzip + base64 dentro de -Command con stdin
vacio (</dev/null), cabe bajo el limite de 8191 caracteres de cmd.exe, activa el vigilante antes
de ejecutar nada y termina con Process.Kill()."""
import base64
import gzip
import pathlib
import re
import subprocess
import unittest

RAIZ = pathlib.Path(__file__).resolve().parent.parent
RECOLECTOR = RAIZ / "recolector.sh"
TIMEOUT_LOCAL = 25  # segundos de `timeout` del lado del HP en la sonda remota


class SondaRemotaTest(unittest.TestCase):
    def setUp(self):
        script = f"""
        set -euo pipefail
        COLGADOS_PS1="{RAIZ}/colgados.ps1"
        RECURSOS_PS1="{RAIZ}/recursos.ps1"
        eval "$(sed -n '/^PS_WATCHDOG_S=/p; /^comando_ps()/,/^}}/p' "{RECOLECTOR}")"
        comando_ps Ubuntu THRM
        """
        self.arranque = subprocess.run(["bash", "-c", script], capture_output=True, text=True, check=True).stdout

    def test_sin_stdin_y_bajo_limite_de_cmd(self):
        # La orden completa incluyendo «powershell -NoProfile -NonInteractive -Command "..."» debe
        # quedar holgadamente por debajo del limite de 8191 caracteres de cmd.exe y sin % ni !.
        orden = f'powershell -NoProfile -NonInteractive -Command "{self.arranque}"'
        self.assertLess(len(orden), 8000, f"orden demasiado larga para cmd.exe: {len(orden)}")
        self.assertNotIn("Console]::In", self.arranque, "no debe depender del pipe stdin de OpenSSH")
        self.assertNotIn("%", self.arranque)
        self.assertNotIn("!", self.arranque)
        self.assertNotIn('"', self.arranque)

    def test_el_vigilante_arranca_antes_de_ejecutar(self):
        vigilante = self.arranque.find("Start-Sleep")
        ejecucion = self.arranque.find("Invoke-Expression")
        self.assertGreaterEqual(vigilante, 0, "falta el vigilante que mata el proceso")
        self.assertGreaterEqual(ejecucion, 0)
        self.assertLess(vigilante, ejecucion, "el vigilante debe activarse antes de ejecutar la sonda")

    def test_el_vigilante_vence_antes_que_el_timeout_local(self):
        segundos = int(re.search(r"Start-Sleep -Seconds (\d+)", self.arranque).group(1))
        self.assertLess(segundos, TIMEOUT_LOCAL)

    def test_el_proceso_termina_con_kill_y_descomprime_la_sonda(self):
        self.assertTrue(self.arranque.rstrip().endswith("[Diagnostics.Process]::GetCurrentProcess().Kill()"))
        self.assertNotIn("[Environment]::Exit", self.arranque)
        b64 = re.search(r"FromBase64String\('([A-Za-z0-9+/=]+)'\)", self.arranque).group(1)
        guion = gzip.decompress(base64.b64decode(b64)).decode("utf-8")
        self.assertIn("$Distro = 'Ubuntu'", guion)
        self.assertIn("$ZonaTemp = 'THRM'", guion)
        self.assertIn("function Get-Colgados", guion)
        self.assertIn("Win32_PerfFormattedData_PerfOS_Processor", guion)


if __name__ == "__main__":
    unittest.main()
