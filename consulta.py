#!/usr/bin/env python3
"""Resumen de PanelEquipos para el terminal."""

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
import json
from pathlib import Path
import subprocess
import sys
import textwrap
import time

ROOT = Path(__file__).resolve().parent
HEADERS = ("Equipo", "Red", "Claude", "Codex", "AGY", "Tokens hoy", "tmux U/W", "CPU/RAM")
EMPTY = "—"


def cloud_status():
    """Consulta la cuenta de Codex activa en el equipo local sin publicar títulos ni IDs."""
    counts = Counter()
    cursor = None
    deadline = time.monotonic() + 15
    for _ in range(10):
        command = ["codex", "cloud", "list", "--json"]
        if cursor:
            command.extend(["--cursor", cursor])
        try:
            result = subprocess.run(
                command, capture_output=True, check=True,
                timeout=max(0.1, deadline - time.monotonic()),
            )
            response = json.loads(result.stdout)
            tasks = response["tasks"]
            if not isinstance(tasks, list):
                raise ValueError("lista de tareas esperada")
            for task in tasks:
                if not isinstance(task, dict):
                    counts[None] += 1
                    continue
                state = task.get("status", task.get("state"))
                if not isinstance(state, str):
                    state = None
                counts[state] += 1
        except (OSError, ValueError, TypeError, KeyError, subprocess.SubprocessError):
            return "Codex Cloud · sin datos" if not counts else cloud_summary(counts, partial=True)
        next_cursor = response.get("cursor")
        if not isinstance(next_cursor, str) or not next_cursor:
            return cloud_summary(counts)
        if next_cursor == cursor or time.monotonic() >= deadline:
            break
        cursor = next_cursor
    return cloud_summary(counts, partial=True)


def cloud_summary(counts, partial=False):
    total = sum(counts.values())
    start = f"Codex Cloud · {total} tareas visibles"
    states = {
        "pending": "pendientes", "queued": "en cola", "running": "en curso",
        "in_progress": "en curso", "completed": "completadas", "failed": "fallidas",
        "cancelled": "canceladas", "canceled": "canceladas",
    }
    translated = Counter()
    for state, count in counts.items():
        translated[states.get((state or "").lower(), "sin estado disponible")] += count
    detail = " · ".join(f"{count} {state}" for state, count in translated.items())
    suffix = " · consulta parcial" if partial else ""
    return f"{start}{' · ' + detail if detail else ''}{suffix}"


def percent(value):
    return f"{value:.0f}%" if isinstance(value, (int, float)) else EMPTY


# Misma regla que la bandeja (PanelEquipos.Core/Analisis.cs): un dato es
# antiguo si tiene mas de 1 h, venga de donde venga; un reinicio previsto ya
# cumplido no se trata como antiguo, pero tampoco como vigente (pendiente de
# lectura, se muestra «↺»).
STALE_SECONDS = 3600
RESET_DONE = "↺"


def _number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def reset_done(window, now):
    if window.get("reinicio_cumplido") or window.get("reiniciado"):
        return True
    reset = window.get("reset")
    return _number(reset) and reset <= now


def stale(window, now):
    at = window.get("at")
    return not reset_done(window, now) and _number(at) and now - at > STALE_SECONDS


def quota(service, field, now):
    """Cuota que manda: la mayor entre 5 h y semanal; los limites por modelo solo si no hay general."""
    if not isinstance(service, dict):
        return EMPTY
    general = []
    for key, five in (("cinco", True), ("semanal", False)):
        window = service.get(key)
        if isinstance(window, dict) and _number(window.get("pct")):
            general.append((window, five, None))
    models = []
    if field == "claude":
        for model in service.get("modelos") or []:
            if isinstance(model, dict) and _number(model.get("pct")) \
                    and (model["pct"] > 0 or not stale(model, now)):
                models.append((model, False, model.get("nombre") or "modelo"))
    candidates = general if general else models
    if not candidates:
        return EMPTY
    live = [(w, five, name) for w, five, name in candidates if not reset_done(w, now)]
    if not live:
        return RESET_DONE
    window, five, name = max(live, key=lambda c: (c[0]["pct"], c[1]))
    suffix = " 5h" if five else (f" {name}" if name else "")
    value = percent(window["pct"]) + suffix
    return f"~{value}" if stale(window, now) else value


def activity(machine, field, now):
    used = quota(machine.get(field), field, now)
    data = machine.get("sesiones")
    if not data or not machine.get("lectura_actual"):
        return f"{used} · {EMPTY}" if used != EMPTY else EMPTY
    ses = data.get(field, 0) or 0
    act = data.get(field + "_activas", 0) or 0
    agents = data.get(field + "_agentes", 0) or 0
    procs_raw = data.get(field + "_procesos")
    procs = ses if procs_raw is None else (procs_raw or 0)
    current = f"{act}/{ses}"
    if agents:
        current += f"+{agents}"
    if procs != ses:
        current += f" ({procs}p)"
    return f"{used} · {current}" if used != EMPTY else current


def agy_activity(machine):
    agy_meta = machine.get("antigravity") or {}
    data = machine.get("sesiones")
    has_agy = bool(agy_meta.get("instalado")) or (
        isinstance(data, dict) and ((data.get("agy", 0) or 0) > 0 or (data.get("agy_procesos", 0) or 0) > 0)
    )
    if not has_agy:
        return EMPTY
    if not data or not machine.get("lectura_actual"):
        return EMPTY
    ses = data.get("agy", 0) or 0
    act = data.get("agy_activas", 0) or 0
    agents = data.get("agy_agentes", 0) or 0
    procs_raw = data.get("agy_procesos")
    procs = ses if procs_raw is None else (procs_raw or 0)
    act_ok = agy_meta.get("actividad") is not False
    out = f"{act}/{ses}" if act_ok else f"{EMPTY}/{ses}"
    if act_ok and agents:
        out += f"+{agents}"
    if procs != ses:
        out += f" ({procs}p)"
    return out


def tokens_text(value):
    if value is None:
        return EMPTY
    if value >= 1_000_000:
        return f"{value / 1_000_000:.1f} M"
    if value >= 1_000:
        return f"{value / 1000:.1f} k"
    return str(value)


def rows_for(snapshot, now=None):
    now = snapshot["generado"] if now is None else now
    rows = []
    for machine in snapshot["equipos"]:
        resources = machine.get("recursos") or {}
        tailscale = machine.get("tailscale") or {}
        if tailscale.get("propio") or tailscale.get("online") or resources:
            network = "En línea"
        elif tailscale.get("online") is False:
            network = "Fuera"
        else:
            network = "Sin datos"
        tmux = machine.get("tmux") if machine.get("lectura_actual") else None
        ram = resources.get("ram_tot") or 0
        ram_used = 100 * (ram - resources["ram_libre"]) / ram if ram and _number(resources.get("ram_libre")) else None
        cpu_ram = f"{percent(resources.get('cpu'))}/{percent(ram_used)}" if resources else EMPTY
        rows.append((
            machine["nombre"], network,
            activity(machine, "claude", now),
            activity(machine, "codex", now),
            agy_activity(machine),
            tokens_text(machine.get("tokens_codex_hoy") if machine.get("lectura_actual") else None),
            f"{tmux['ubuntu']}/{tmux['windows']}" if tmux is not None else EMPTY,
            cpu_ram,
        ))
    return rows


LEGEND = (
    "Claude/Codex: cuota usada (la mayor entre 5 h y semanal; «5h» si manda la de 5 h) · "
    "trabajando/abiertas (+subagentes, Np procesos si difiere). ~ dato de hace más de 1 h. ↺ reinicio cumplido.",
    "AGY: trabajando/abiertas de Antigravity CLI (sin cuota local; —/N si no se pudo leer la actividad).",
    "Tokens: uso de Codex registrado hoy en cada equipo, incluida caché. U/W: Ubuntu/Windows.",
    "— indica que el dato no está disponible en esta lectura.",
)


def table_lines(headers, rows, gap):
    widths = [max(len(cell) for cell in column) for column in zip(headers, *rows)]
    return [gap.join(cell.ljust(width) for cell, width in zip(row, widths)).rstrip()
            for row in (headers, *rows)]


def terminal(rows, subtitle, cloud, width):
    print(subtitle)
    full = table_lines(HEADERS, rows, "  ")
    if max(map(len, full)) <= width:
        print("\n".join(full))
    else:
        network = {"En línea": "Sí", "Fuera": "No", "Sin datos": "?"}
        compact = [(name, network[red], claude.replace(" · ", " "), codex.replace(" · ", " "), agy, tokens)
                   for name, red, claude, codex, agy, tokens, _, _ in rows]
        primary = table_lines(("Equipo", "Red", "Claude", "Codex", "AGY", "Tokens"), compact, " ")
        if max(map(len, primary)) <= width:
            secondary = table_lines(("Equipo", "tmux U/W", "CPU/RAM"),
                                    [(row[0], row[6], row[7]) for row in rows], " ")
        else:
            primary = table_lines(("Equipo", "Red", "Claude", "Codex", "AGY"),
                                  [row[:5] for row in compact], " ")
            secondary = table_lines(("Equipo", "Tokens", "tmux", "CPU/RAM"),
                                    [(row[0], *row[5:]) for row in rows], " ")
        print("\n".join(primary))
        print()
        print("\n".join(secondary))
    print()
    for line in (cloud, *LEGEND):
        print(textwrap.fill(line, width=width))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ancho", type=int, default=80)
    args = parser.parse_args()
    with ThreadPoolExecutor(max_workers=1) as pool:
        cloud = pool.submit(cloud_status)
        raw = subprocess.check_output(["bash", str(ROOT / "recolector.sh"), "--consulta"], timeout=85)
        snapshot = json.loads(raw)
        rows = rows_for(snapshot)
        if not rows:
            raise ValueError("El recolector no devolvió equipos.")
        subtitle = "Captura del " + datetime.fromtimestamp(snapshot["generado"]).strftime("%d/%m/%Y · %H:%M")
        terminal(rows, subtitle, cloud.result(), max(args.ancho, 32))


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(f"consulta: {error}")
