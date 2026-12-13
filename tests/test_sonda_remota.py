"""La sonda remota de Windows no puede quedarse viva si se cuelga (fuga del 13-12-2026:
cientos de powershell.exe huérfanos en la sesión 0 de cada equipo sondeado)."""
import pathlib
import re
import unittest

RECOLECTOR = pathlib.Path(__file__).resolve().parent.parent / "recolector.sh"


class SondaRemotaTest(unittest.TestCase):
    def setUp(self):
        texto = RECOLECTOR.read_text(encoding="utf-8")
        m = re.search(r"^PS_BOOT=\$\(printf '%s' '(.*)' \| iconv", texto, re.M)
        self.assertIsNotNone(m, "no encuentro el arranque PS_BOOT")
        self.arranque = m.group(1)

    def test_la_sonda_tiene_plazo_propio(self):
        plazo = re.search(r"WaitOne\((\d+)\)", self.arranque)
        self.assertIsNotNone(plazo, "la sonda debe esperar con plazo, no con Invoke-Expression directo")
        self.assertLess(int(plazo.group(1)), 25000, "el plazo remoto debe vencer antes que el timeout local de 25 s")

    def test_el_proceso_termina_siempre(self):
        self.assertTrue(self.arranque.rstrip().endswith("[Environment]::Exit(0)"))


if __name__ == "__main__":
    unittest.main()
