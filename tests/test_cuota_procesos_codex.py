"""Recuento de procesos de Codex en cuota.sh: el binario autónomo vive bajo
~/.codex/packages/app-server-daemon/ y sus `codex exec` deben contarse; el app-server no."""
import pathlib
import subprocess
import unittest

CUOTA = pathlib.Path(__file__).resolve().parent.parent / "cuota.sh"
PS = """codex /home/u/.codex/packages/app-server-daemon/releases/0.177.3/bin/codex app-server daemon pid-update
codex /home/u/.codex/packages/app-server-daemon/releases/0.177.3/bin/codex app-server --listen unix://x
codex /home/u/.codex/packages/app-server-daemon/releases/0.177.3/bin/codex exec --skip-git-repo-check -m gpt-6.3-astra
codex /home/u/.local/bin/codex exec -m gpt-6.2-sol
codex codex-linux-sandbox --launcher-statm-fd=4 --sandbox-policy-cwd /home/u
codex /usr/local/bin/codex-linux-sandbox --launcher-statm-fd=3
codex-code-mode /home/u/.codex/packages/app-server-daemon/releases/0.177.3/bin/codex-code-mode-host
claude /home/u/.local/bin/claude --resume x
"""


class ProcesosCodexTest(unittest.TestCase):
    def test_cuenta_exec_del_binario_autonomo_y_no_el_app_server_ni_sandbox(self):
        linea = next(l for l in CUOTA.read_text(encoding="utf-8").splitlines() if l.startswith("s_codex="))
        guion = f"ps() {{ printf '%s' \"$PS_FALSO\"; }}\n{linea}\necho \"$s_codex\""
        salida = subprocess.run(["bash", "-c", guion], capture_output=True, text=True, check=True,
                                env={"PS_FALSO": PS, "PATH": "/usr/bin:/bin"}).stdout.strip()
        self.assertEqual(salida, "2")

    def test_cx_procs_excluye_sandbox_exec_y_app_server(self):
        texto = CUOTA.read_text(encoding="utf-8")
        self.assertIn("codex-linux-sandbox", texto.split("cx_procs=", 1)[1].split("if [ -n", 1)[0])


if __name__ == "__main__":
    unittest.main()
