"""La sonda remota de Windows no puede quedarse viva si se cuelga o si el cliente corta antes del
fin de entrada (fuga del 13-14/12/2026: cientos de powershell.exe en la sesión 0 de cada equipo)."""
import base64
import pathlib
import re
import subprocess
import unittest

RECOLECTOR = pathlib.Path(__file__).resolve().parent.parent / "recolector.sh"
TIMEOUT_LOCAL = 25  # segundos de `timeout` del lado del HP en la sonda remota


class SondaRemotaTest(unittest.TestCase):
    def setUp(self):
        linea = next(l for l in RECOLECTOR.read_text(encoding="utf-8").splitlines() if l.startswith("PS_BOOT="))
        codificado = subprocess.run(
            ["bash", "-c", linea + '\nprintf %s "$PS_BOOT"'], capture_output=True, text=True, check=True
        ).stdout
        self.arranque = base64.b64decode(codificado).decode("utf-16-le")

    def test_el_vigilante_arranca_antes_de_leer_la_entrada(self):
        vigilante = self.arranque.find("Start-Sleep")
        lectura = self.arranque.find("ReadToEnd")
        self.assertGreaterEqual(vigilante, 0, "falta el vigilante que mata el proceso")
        self.assertLess(vigilante, lectura, "el vigilante debe estar activo antes de bloquearse leyendo stdin")

    def test_el_vigilante_vence_antes_que_el_timeout_local(self):
        segundos = int(re.search(r"Start-Sleep -Seconds (\d+)", self.arranque).group(1))
        self.assertLess(segundos, TIMEOUT_LOCAL)

    def test_el_proceso_termina_con_kill(self):
        self.assertTrue(self.arranque.rstrip().endswith("[Diagnostics.Process]::GetCurrentProcess().Kill()"))
        self.assertNotIn("[Environment]::Exit", self.arranque)


if __name__ == "__main__":
    unittest.main()
