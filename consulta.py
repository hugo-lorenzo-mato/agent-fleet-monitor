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
HEADERS = ("Equipo", "Red", "Claude", "Codex", "Tokens hoy", "tmux U/W", "CPU/RAM")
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


def quota(service, field, now):
    if not service:
        return EMPTY
    windows = [service.get("semanal") or {}]
    if field == "claude":
        windows.extend(service.get("modelos") or [])
    window = max(windows, key=lambda x: -1 if x.get("pct") is None else x["pct"])
    value = percent(window.get("pct"))
    stale = (
        window.get("at") is not None
        and now - window["at"] > 3600
        and (window.get("fuente") == "copia" or "nombre" in window)
        and not window.get("reiniciado")
    )
    return f"~{value}" if stale else value


def activity(machine, field, now):
    used = quota(machine.get(field), field, now)
    data = machine.get("sesiones")
    if not data or not machine["lectura_actual"]:
        return f"{used} · {EMPTY}" if used != EMPTY else EMPTY
    current = f"{data[field + '_activas']}/{data[field]}"
    agents = data[field + "_agentes"]
    if agents:
        current += f"+{agents}"
    return f"{used} · {current}" if used != EMPTY else current


def tokens_text(value):
    if value is None:
        return EMPTY
    if value >= 1_000_000:
        return f"{value / 1_000_000:.1f} M"
    if value >= 1_000:
        return f"{value / 1000:.1f} k"
    return str(value)


def rows_for(snapshot):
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
        tmux = machine.get("tmux") if machine["lectura_actual"] else None
        ram = resources.get("ram_tot") or 0
        ram_used = 100 * (ram - resources["ram_libre"]) / ram if ram and resources.get("ram_libre") is not None else None
        cpu_ram = f"{percent(resources.get('cpu'))}/{percent(ram_used)}" if resources else EMPTY
        rows.append((
            machine["nombre"], network,
            activity(machine, "claude", snapshot["generado"]),
            activity(machine, "codex", snapshot["generado"]),
            tokens_text(machine.get("tokens_codex_hoy") if machine["lectura_actual"] else None),
            f"{tmux['ubuntu']}/{tmux['windows']}" if tmux is not None else EMPTY,
            cpu_ram,
        ))
    return rows


LEGEND = (
    "Claude/Codex: cuota usada · trabajando/abiertas (+subagentes). ~ cuota antigua.",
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
        compact = [(name, network[red], claude.replace(" · ", " "), codex.replace(" · ", " "), tokens)
                   for name, red, claude, codex, tokens, _, _ in rows]
        primary = table_lines(("Equipo", "Red", "Claude", "Codex", "Tokens"), compact, " ")
        if max(map(len, primary)) <= width:
            secondary = table_lines(("Equipo", "tmux U/W", "CPU/RAM"),
                                    [(row[0], row[5], row[6]) for row in rows], " ")
        else:
            primary = table_lines(("Equipo", "Red", "Claude", "Codex"),
                                  [row[:4] for row in compact], " ")
            secondary = table_lines(("Equipo", "Tokens", "tmux", "CPU/RAM"),
                                    [(row[0], *row[4:]) for row in rows], " ")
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
