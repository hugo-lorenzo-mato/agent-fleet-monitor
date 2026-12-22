"""Recuento y actividad de procesos de Codex en cuota.sh sobre /proc (PANEL_PROC):
una sola pasada con argumentos separados por NUL y rollouts abiertos en /proc/<pid>/fd.
Cubre los casos A-G de la revision adversarial, codex-linux-sandbox y subagentes."""

import datetime as dt
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import tempfile
import time
import unittest

RAIZ = Path(__file__).resolve().parent.parent
CUOTA = RAIZ / "cuota.sh"


class ProcesosCodexTest(unittest.TestCase):
    def setUp(self):
        self.home = Path(tempfile.mkdtemp(prefix="cuota-codex-"))
        self.addCleanup(shutil.rmtree, self.home, True)
        self.proc = self.home / "proc"
        self.proc.mkdir()

    def rollout(self, nombre, meta, ultimo_evento="task_started", hace_s=0):
        carpeta = self.home / ".codex" / "sessions" / "2026" / "12" / "22"
        carpeta.mkdir(parents=True, exist_ok=True)
        ruta = carpeta / nombre
        lineas = [
            json.dumps({"type": "session_meta", "payload": meta}, separators=(",", ":")),
            json.dumps({"type": "event_msg", "payload": {"type": ultimo_evento}}, separators=(",", ":")),
        ]
        ruta.write_text("\n".join(lineas) + "\n")
        if hace_s:
            t = time.time() - hace_s
            os.utime(ruta, (t, t))
        return ruta

    def proc_codex(self, pid, argv, comm="codex", fds=(), cwd=None):
        d = self.proc / str(pid)
        (d / "fd").mkdir(parents=True)
        (d / "comm").write_text(comm + "\n")
        (d / "cmdline").write_bytes(b"\0".join(a.encode() for a in argv) + b"\0")
        if cwd is not None:
            (d / "cwd").symlink_to(cwd)
        for i, destino in enumerate(fds, start=3):
            (d / "fd" / str(i)).symlink_to(destino)

    def ejecutar_completo(self, extra_env=None):
        env = {
            "HOME": str(self.home),
            "PATH": os.environ["PATH"],
            "LC_ALL": "C.UTF-8",
            "PANEL_PROC": str(self.proc),
        }
        if extra_env:
            env.update(extra_env)
        salida = subprocess.run(["bash", str(CUOTA)], env=env, capture_output=True,
                                text=True, timeout=60, check=True).stdout
        return json.loads(salida)

    def ejecutar(self):
        return self.ejecutar_completo()["sesiones"]

    def test_cuenta_exec_del_binario_autonomo_y_no_app_server_ni_sandbox(self):
        self.proc_codex(101, ["/home/u/.codex/packages/app-server-daemon/releases/0.179/bin/codex", "app-server", "--listen", "unix://x"])
        self.proc_codex(102, ["/home/u/.codex/packages/app-server-daemon/releases/0.179/bin/codex", "app-server", "daemon", "pid-update"])
        self.proc_codex(103, ["/home/u/.codex/packages/app-server-daemon/current/bin/codex", "exec", "-m", "gpt-6.3-astra"])
        self.proc_codex(104, ["/home/u/.local/bin/codex", "exec", "-m", "gpt-6.2-sol"])
        self.proc_codex(105, ["codex-linux-sandbox", "--launcher-statm-fd=4"])
        self.proc_codex(106, ["/usr/local/bin/codex-linux-sandbox", "--launcher-statm-fd=3"])
        self.proc_codex(107, ["/home/u/.codex/bin/codex-code-mode-host"], comm="codex-code-mode")
        ses = self.ejecutar()
        self.assertEqual(ses["codex"], 2)

    def test_caso_A_exec_con_app_server_en_el_prompt(self):
        r = self.rollout("rollout-a.jsonl", {"originator": "codex_exec", "source": "exec"})
        self.proc_codex(201, ["/usr/bin/codex", "exec", "--ephemeral", "revisa app-server y su daemon"], fds=[r])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (1, 1))

    def test_caso_B_tui_con_exec_en_el_prompt(self):
        r = self.rollout("rollout-b.jsonl", {"originator": "codex-tui", "source": "cli"})
        self.proc_codex(202, ["/usr/bin/codex", "--dangerously-bypass-approvals-and-sandbox", "ejecuta exec ahora"])
        self.proc_codex(203, ["/usr/bin/codex", "app-server", "--listen", "unix://x"], fds=[r])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (1, 1))

    def test_caso_C_solo_app_server_con_dos_hilos_trabajando(self):
        r1 = self.rollout("rollout-c1.jsonl", {"originator": "codex-tui", "source": "vscode"})
        r2 = self.rollout("rollout-c2.jsonl", {"originator": "codex-tui", "source": "vscode"})
        self.proc_codex(204, ["/usr/bin/codex", "app-server", "--listen", "unix://x"], fds=[r1, r2])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (2, 2))

    def test_caso_D_exec_vivo_y_tres_subagentes_huerfanos_en_disco(self):
        r_vivo = self.rollout("rollout-d-main.jsonl", {"originator": "codex_exec", "source": "exec"})
        for i in range(3):
            self.rollout(f"rollout-d-sub{i}.jsonl", {"originator": "codex_exec", "source": {"subagent": {"thread_spawn": {}}}})
        self.proc_codex(205, ["/usr/bin/codex", "exec", "tarea"], fds=[r_vivo])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"], ses["codex_agentes"]), (1, 1, 0))

    def test_caso_E_exec_terminado_y_huerfano_en_disco(self):
        r_fin = self.rollout("rollout-e-fin.jsonl", {"originator": "codex_exec", "source": "exec"}, ultimo_evento="task_complete")
        self.rollout("rollout-e-huerf.jsonl", {"originator": "codex_exec", "source": "exec"}, ultimo_evento="task_started")
        self.proc_codex(206, ["/usr/bin/codex", "exec", "tarea"], fds=[r_fin])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (1, 0))

    def test_caso_F_exec_con_herramienta_de_40_min_sin_escribir(self):
        r_largo = self.rollout("rollout-f.jsonl", {"originator": "codex_exec", "source": "exec"}, hace_s=40 * 60)
        self.proc_codex(207, ["/usr/bin/codex", "exec", "compilar"], fds=[r_largo])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (1, 1))

    def test_caso_G_tui_en_espera_y_huerfano_de_origen_desconocido(self):
        self.rollout("rollout-g-huerf.jsonl", {"cwd": "/tmp"})
        self.proc_codex(208, ["/usr/bin/codex", "--resume", "abc"])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"]), (1, 0))

    def test_subagente_abierto_en_app_server_cuenta_una_sola_vez(self):
        r_sub = self.rollout("rollout-sub.jsonl", {"originator": "codex-tui", "source": {"subagent": {"thread_spawn": {}}}})
        self.proc_codex(209, ["/usr/bin/codex", "--resume", "abc"])
        self.proc_codex(210, ["/usr/bin/codex", "app-server"], fds=[r_sub, r_sub])
        ses = self.ejecutar()
        self.assertEqual((ses["codex"], ses["codex_activas"], ses["codex_agentes"]), (1, 0, 1))

    def test_desglose_procesos_y_workers_claude_y_codex(self):
        # Claude: 1 interactiva + 1 worker (-p); la interactiva lleva --append-system-prompt -p (no es worker).
        self.proc_codex(301, ["claude", "--resume", "abc", "--append-system-prompt", "-p"], comm="claude")
        self.proc_codex(302, ["claude", "-p", "--model", "claude-opus-5-6"], comm="claude")
        # Codex: 1 TUI + 2 exec + 1 app-server + 1 codex-linux-sandbox -> 3 sesiones, 2 exec, 5 procesos.
        self.proc_codex(303, ["/usr/bin/codex", "--dangerously-bypass-approvals-and-sandbox"])
        self.proc_codex(304, ["/usr/bin/codex", "exec", "tarea 1"])
        self.proc_codex(305, ["/usr/bin/codex", "exec", "tarea 2"])
        self.proc_codex(306, ["/usr/bin/codex", "app-server", "--listen", "unix://x"])
        self.proc_codex(307, ["codex-linux-sandbox", "--launcher-statm-fd=3"])
        ses = self.ejecutar()
        self.assertEqual(ses["claude_procesos"], 2)
        self.assertEqual(ses["claude_workers"], 1)
        self.assertEqual(ses["codex"], 3)
        self.assertEqual(ses["codex_workers"], 2)
        self.assertEqual(ses["codex_procesos"], 5)

    def test_antigravity_sesiones_activas_subagentes_y_huerfanos(self):
        agy_dir = self.home / ".gemini" / "antigravity-cli"
        (agy_dir / "presence").mkdir(parents=True)
        (agy_dir / "conversations").mkdir(parents=True)
        lock_run = agy_dir / "presence" / "conv-run.lock"
        db_idle = agy_dir / "conversations" / "conv-idle.db"
        lock_run.write_text("")
        db_idle.write_text("")

        now_iso = dt.datetime.now(dt.timezone.utc).isoformat()
        con = sqlite3.connect(agy_dir / "conversation_summaries.db")
        con.execute("""CREATE TABLE conversation_summaries (
            conversation_id TEXT PRIMARY KEY,
            status TEXT NOT NULL DEFAULT "",
            not_fully_idle NUMERIC NOT NULL DEFAULT 0,
            killed NUMERIC NOT NULL DEFAULT 0,
            parent_conversation_id TEXT NOT NULL DEFAULT "",
            last_modified_time TEXT NOT NULL DEFAULT ""
        )""")
        con.executemany(
            "INSERT INTO conversation_summaries VALUES (?, ?, ?, ?, ?, ?)",
            [
                ("conv-run", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "", now_iso),
                ("conv-idle", "CASCADE_RUN_STATUS_IDLE", 0, 0, "", now_iso),
                ("conv-sub-activo", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "conv-run", now_iso),
                ("conv-sub-muerto", "CASCADE_RUN_STATUS_RUNNING", 1, 1, "conv-run", now_iso),
                ("conv-sub-idle", "CASCADE_RUN_STATUS_IDLE", 0, 0, "conv-run", now_iso),
                # Huerfano sin proceso agy vivo: no debe contar ni como activo ni como subagente.
                ("conv-huerf", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "", now_iso),
                ("conv-sub-huerf", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "conv-huerf", now_iso),
            ],
        )
        con.commit()
        con.close()

        self.proc_codex(401, ["agy", "--dangerously-skip-permissions"], comm="agy", fds=[lock_run])
        self.proc_codex(402, ["agy", "-p", "analiza"], comm="agy", fds=[db_idle])
        res = self.ejecutar_completo({"PANEL_AGY_DIR": str(agy_dir)})
        self.assertEqual(res["antigravity"], {"instalado": True})
        ses = res["sesiones"]
        self.assertEqual(ses["agy"], 2)
        self.assertEqual(ses["agy_activas"], 1)
        self.assertEqual(ses["agy_agentes"], 1)
        self.assertEqual(ses["agy_procesos"], 2)
        self.assertEqual(ses["agy_workers"], 1)


if __name__ == "__main__":
    unittest.main()
