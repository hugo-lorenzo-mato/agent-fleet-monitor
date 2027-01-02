<div align="center">

<img src="docs/icon.png" alt="Agent Fleet Monitor" width="128">

# Agent Fleet Monitor

**Claude and Codex quotas, agent sessions and machine health across all your computers, at a glance from the Windows taskbar.**

**English** · [Español](README.es.md)

![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)
![WSL2](https://img.shields.io/badge/WSL2-Ubuntu-E95420?logo=ubuntu&logoColor=white)
![Tailscale optional](https://img.shields.io/badge/Tailscale-optional-242424?logo=tailscale&logoColor=white)
![Bash · PowerShell · C#](https://img.shields.io/badge/Bash%20%C2%B7%20PowerShell%20%C2%B7%20C%23-555)
[![License: MIT](https://img.shields.io/badge/license-MIT-3FB950)](LICENSE)

<img src="docs/capturas/01-tira-resumen.png" alt="Summary strip" width="560">

</div>

---

## Contents

- [What it is](#what-it-is)
- [When does it make sense?](#when-does-it-make-sense)
- [Features](#features)
- [Screenshots](#screenshots)
- [Architecture](#architecture)
- [Requirements](#requirements)
- [Installation](#installation)
- [Configuration](#configuration)
- [Usage](#usage)
- [Where each figure comes from](#where-each-figure-comes-from)
- [Repository layout](#repository-layout)
- [Development](#development)
- [Security and privacy](#security-and-privacy)
- [Troubleshooting](#troubleshooting)
- [License](#license)

## What it is

If you work with Claude Code and Codex on several computers, each one has its own account, its own quota and its own open sessions. **Agent Fleet Monitor** brings all of that into a single Windows tray utility (`PanelEquipos.exe`). Every 60 s it reads all your machines and shows:

- how much of each quota you have used, and when it resets;
- how many sessions and subagents are working on each machine;
- whether any machine is short on CPU, RAM, GPU, disk or network;
- how each machine is connected and which exit node it uses.

Nothing is installed on the other machines: the probes travel over SSH on every read.

> The user interface is in Spanish. Code identifiers and comments are also in Spanish.

## When does it make sense?

**Hard requirement:** Windows 10 or 11 with WSL2, and Claude Code or Codex used **inside Ubuntu (WSL)**. The probes read `~/.claude` and `~/.codex` from that Ubuntu. If you run the agents on native Windows or macOS, the monitor will not find their data. A remote machine running native Linux also works (see the table).

| Your setup | Applies? | What you get |
|---|---|---|
| A single machine, no Tailscale | Yes, with reduced scope | Claude and Codex quotas always visible, working sessions and subagents, machine resources and an alert at 85 %. Worth it if you run several sessions or agents at once. |
| Several Windows machines on the same LAN, with SSH | Yes | All of the above per machine, in one view. A machine that does not answer shows "No responde" (not responding), but you cannot tell whether it is off or SSH is failing. |
| Several machines in a Tailscale tailnet | **The intended use** | Plus: online or offline and since when, direct or relayed connection, exit node, and SSH access from any network without opening ports. |
| Machines without SSH in the tailnet (phone, tablet) | Status only | Whether they are online and how. |
| Remote machines running native Linux | Yes, with `"sistema": "linux"` | Resources, accounts, quotas and sessions, straight over SSH. |
| Remote machines running macOS | No | The probes read `/proc` or PowerShell. |
| Claude Code or Codex outside WSL | No | Their data is not where `cuota.sh` looks for it. |

**What Tailscale adds:** knowing whether a machine is on even when it does not answer, when it was last seen, how it is connected and which exit node it uses. Without Tailscale, the monitor shows whatever answers over SSH and nothing else.

## Features

| | |
|---|---|
| **Quotas per machine** | Percentage **used** (0–100 %) for both Claude and Codex, explicitly labelled (`usado` / `% usado`), with aligned progress bars per window (`5h`, `7d` with a weekly pacing tick mark, and per-model limits), remaining quota (`queda X%`) next to the reset time, and detailed tooltips with plan and burn-rate info. Per-model limits (e.g. Fable) never hide the general account quota in the taskbar or tray icon. Accounts shared between machines are merged and marked "también en X" (also on X). |
| **Sessions, processes and Antigravity (AGY)** | Fleet-wide active count (`N trab. · Mp` / `Nt`) in the taskbar, strip and card header; discreet `Np` process count next to each machine name; per-service breakdown of interactive sessions, non-interactive workers (`claude -p`, `codex exec`, `agy -p`), `+N` working subagents and real OS process counts (never inflated when several sessions share one process); native Antigravity CLI tracking (`Antigravity` in the detail card, `AGY` in compact views). |
| **On-demand Process Inspector** | Click any hardware tile (`CPU`, `RAM`, `GPU`, `E/S`, `RED`) or choose **Ver procesos…** (right-click or machine detail view) to open a standalone, dark-themed, **read-only** window listing processes sortable by **CPU, RAM, VRAM, GPU, I/O and established TCP connections**, with instant search and 5 s auto-refresh. On Windows hosts it provides separate **Windows / WSL2** tabs (never mixing denominators or falsely attributing `vmmemWSL`), with zero overhead on the 60 s background loop. |
| **Forgotten sessions** | Claude, Codex or Antigravity sessions that have been waiting with no activity for more than 24 h: "1 olvidada · 2 d" (1 forgotten · 2 d) next to the sessions and an Info alert. |
| **Quota forecast** | From the app's own reading history it estimates the pace of each account's weekly window (hidden when the reading is stale). If at that pace it runs out before the reset, the card says so next to the reset: "a este ritmo, se agota jue 18:00" and the tooltip shows the hourly burn rate (`+%/h`). |
| **Resources** | CPU (load, threads and model), RAM, GPU (load, VRAM micro-bar and temperature), disk (by **free** space in binary 1024 units, with its total), system-disk I/O (`L` read / `E` write) and network (down, up and link maximum). Hover over a cell for the component, limits, 2 h min/max and the recent Top-3 processes (< 30 s) when available. CPU (`HP BIOS`, `ASUS ATKACPI`, `k10temp Tdie/Tctl`, Intel `coretemp`) and disk temperatures only from reliable sources. Alerts highlight the actual causing value (e.g. VRAM or temperature rather than a healthy `0%`), and sparklines follow configured thresholds, plot both RX and TX on a shared scale, and never bridge missing gaps. |
| **Tailscale (optional)** | Online or not, direct or relayed connection, exit node and last seen. |
| **Machine measuring (optional)** | A `pgrep -f` pattern per machine: while a process matches it, "midiendo" (measuring) shows on the strip and the card. |
| **Mission to-dos (optional)** | Reads a Markdown file with `## N. Title` sections and shows the unanswered ones as Info, with their count on the card. |
| **Per-machine actions** | Right-click a machine on the card: close its hung PowerShell processes (with confirmation), copy `ssh <alias>` or the command to attach to its tmux. |
| **Always at hand** | Tray icon with the highest fresh quota (orange or red when there is an unsilenced Attention or Critical alert), a summary integrated inside the Windows 11 taskbar (Capsules, Compact table or Minimal; DPI-aware, hides in fullscreen), a movable floating strip (Classic v1 table or Capsules) and a tabbed detail card opening on **Con agentes** by default. |
| **Alerts** | A single source of truth for the taskbar, the strip, the card (**Avisos** tab with "N avisos · M equipos", one row per cause), the icon and the notifications. Info · Attention · Critical severities; thresholds are configurable. Any alert can be silenced for 1 h, 8 h or 24 h: meanwhile it counts nowhere and the tab shows it dimmed with "silenciado hasta …" (silenced until …). |
| **Preferences…** | Native window with Barra · Tira flotante · Ficha · Contenido · Avisos tabs and a live preview drawn by the app's own renderers. |
| **Unobtrusive** | Never steals focus, stays out of Alt+Tab and never covers the system flyouts. |
| **Adaptive** | Up to four sizes per surface; Auto/1/2/3 columns, wheel and keyboard scrolling, and a maximum taskbar width with "+N equipos". When not every machine fits, the taskbar keeps machines with alerts or failing SSH first. The card shrinks to fit the screen, but never down to the next smaller size: if it still does not fit, it scrolls. |

## Screenshots

> Generated by the app itself from real data, **anonymised**: machines, email addresses, exit node and relay are fictitious.

**Taskbar capsules**: one capsule per active agent machine inside the 48 px Windows 11 taskbar (plus resource alert capsules when any machine reaches 70 %).

<img src="docs/capturas/01-tira-resumen.png" alt="Summary strip" width="560">

**Tray icon**: the highest quota across all machines, in its band colour.

<img src="docs/capturas/02-icono-bandeja.png" alt="Icon states" width="560">

**Detail card** ("Grande" size, the default): sparklines in every metric card, "midiendo", forgotten sessions, quota forecast and, at the bottom, the mission to-dos.

<img src="docs/capturas/10-ficha-novedades.png" alt="Detail card" width="680">

**Menu** (right-click on the icon, the strip or the card): refresh now, pinned card, taskbar summary, floating strip, preferences, start with Windows and exit.

<img src="docs/capturas/07-menu.png" alt="Menu" width="370">

<details>
<summary><b>More screenshots</b>: Normal size, pinned card and "Muy grande" in two columns</summary>

<br>

**Normal**

<img src="docs/capturas/03-ficha-normal.png" alt="Detail card, Normal size" width="560">

**Pinned card**: stays open and always visible; drag it around and close it with ✕.

<img src="docs/capturas/06-ficha-fija.png" alt="Pinned card" width="560">

**Muy grande** (extra large): if it does not fit vertically, machines are split into columns (here on a 3440×1392 screen).

<img src="docs/capturas/05-ficha-muy-grande-2-columnas.png" alt="Extra-large card in two columns">

**Floating strip · Classic table (v1)**

<img src="docs/capturas/08-tira-tabla-clasica.png" alt="Floating strip, classic table" width="560">

**Avisos tab**: one row per active cause (click to open the machine) and a collapsible Info section.

<img src="docs/capturas/09-avisos.png" alt="Avisos tab" width="560">

**Silencing and to-dos**: an alert silenced for 8 h, forgotten sessions and the mission to-dos expanded.

<img src="docs/capturas/11-avisos-silenciar.png" alt="Silenced alerts and to-dos" width="560">

**Context menus** of a machine and of an alert (right-click on the card).

<img src="docs/capturas/12-menu-equipo.png" alt="Machine menu" width="300"> <img src="docs/capturas/13-menu-aviso.png" alt="Alert menu" width="260">

</details>

## Architecture

The `.exe` is the only native Windows part. Every 60 s it asks the Ubuntu (WSL) on the same machine for data; from there, the Windows (PowerShell) and Ubuntu (Bash) probes of every machine run in parallel.

```mermaid
flowchart LR
    subgraph W["Main machine · Windows"]
        EXE["PanelEquipos.exe<br/>C# · WinForms<br/>icon · strip · card"]
        PSL["recursos.ps1<br/>PowerShell"]
        TS["tailscale.exe<br/>(optional)"]
    end

    subgraph U["Main machine · Ubuntu (WSL)"]
        REC["recolector.sh"]
        CUL["cuota.sh"]
        SL["statusline-command.sh<br/>run by Claude Code"]
        ACC["accion.sh<br/>on request"]
        DATA[("~/.claude · ~/.codex")]
    end

    subgraph R["Other machines (SSH)"]
        PSR["recursos.ps1<br/>on their Windows"]
        CUR["cuota.sh<br/>on their Ubuntu, if running"]
    end

    EXE -- "every 60 s · wsl.exe" --> REC
    REC -- "one JSON document" --> EXE
    REC --> TS
    REC --> PSL
    REC --> CUL --> DATA
    SL -- "live quota" --> DATA
    REC -- "SSH · stdin" --> PSR
    REC -- "SSH · wsl.exe bash -s" --> CUR
    EXE -. "right-click · wsl.exe" .-> ACC
    ACC -. "SSH · stdin" .-> PSR
```

| Component | Language | Runs on | Why there |
|---|---|---|---|
| `app/` → `PanelEquipos.exe` | C# (.NET 8, WinForms) | Windows on the main machine | The icon, strip and card are Windows windows. |
| `recolector.sh` | Bash | Ubuntu on the main machine | The SSH keys and aliases live there. It runs every probe in parallel and merges quotas per account. |
| `recursos.ps1` | PowerShell | Windows on each machine | CPU, RAM, GPU, disk, I/O, network, temperatures and exit node are read from Windows. |
| `recursos-linux.py` | Python | Machines running native Linux | Same as `recursos.ps1`, read from `/proc` and `/sys` without privileges. |
| `colgados.ps1` | PowerShell | Windows on each machine | Shared filter for hung PowerShell processes: the probe uses it to count them and `accion.sh` to close them, so both see the same processes. |
| `accion.sh` | Bash | Ubuntu on the main machine | Actions requested from the card (currently `accion.sh cerrar-colgados <machine> <maximum> <access>`). Same route as the probe: SSH or, on the local machine, Windows PowerShell. |
| `cuota.sh` | Bash | Ubuntu on each machine | Claude Code and Codex keep accounts, quotas and sessions in `~/.claude` and `~/.codex`. |
| `statusline/statusline-command.sh` | Bash | Ubuntu, inside Claude Code | Minimal status line. Besides drawing itself, it saves the live quota for the monitor. |

## Requirements

**Main machine** (where the monitor is shown):
- Windows 10 or 11 with WSL2 and a distribution (`Ubuntu` by default; change it in Preferences › Avisos) with `jq` installed.
- Claude Code or Codex installed in that Ubuntu.
- Optional: Tailscale for Windows.
- To build: the .NET 8 SDK inside WSL. Running it does not need .NET.

**Other machines** (optional, to see their resources and quotas):
- Windows OpenSSH Server, reachable with key authentication (no password) over Tailscale or the LAN.
- An alias in `~/.ssh/config` on the main machine's Ubuntu.
- For quotas: WSL (`Ubuntu` by default, or the `distro` field) with `jq`, and Claude Code or Codex in it.
- For the GPU: `nvidia-smi` (other GPUs fall back to the slower Windows counters).
- On native Linux, instead of Windows and WSL: an SSH server, `python3` and `jq`.

Machines without SSH (a phone, for instance) only make sense with Tailscale: they show their status in the tailnet.

## Installation

```bash
# 0. Install the .NET 8 SDK in WSL if not already installed
curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0

# 1. Clone into the path where the .exe looks for it (fixed)
git clone git@github.com:hugo-lorenzo-mato/agent-fleet-monitor.git ~/.local/share/panel-equipos
# (or via HTTPS: git clone https://github.com/hugo-lorenzo-mato/agent-fleet-monitor.git ~/.local/share/panel-equipos)
cd ~/.local/share/panel-equipos

# 2. Declare your machines (see Configuration)
cp equipos.example.json equipos.json && nano equipos.json

# 3. Check that the collector reaches every machine
bash recolector.sh | jq '.equipos[] | {nombre, acceso, online: .tailscale.online}'

# 4. Build and install
cd app && ~/.dotnet/dotnet publish -c Release -o out
mkdir -p "/mnt/c/Users/<windows-user>/AppData/Local/PanelEquipos"
cp out/PanelEquipos.exe "/mnt/c/Users/<windows-user>/AppData/Local/PanelEquipos/"
```

Then open `%LOCALAPPDATA%\PanelEquipos\PanelEquipos.exe` (you can also launch it from WSL with `powershell.exe -NoProfile -NonInteractive -Command 'Start-Process "$env:LOCALAPPDATA\PanelEquipos\PanelEquipos.exe"' < /dev/null`, or create a Windows Start Menu shortcut named **Agent Fleet Monitor** — the application icon `app/agent-fleet-monitor.ico` is embedded in the `.exe`) and enable "Iniciar con Windows" (start with Windows) in its menu.

**Claude Code status line** (optional, on each machine; makes Claude's quota arrive live):

```bash
cp statusline/statusline-command.sh ~/.claude/statusline-command.sh
# in ~/.claude/settings.json:
#   "statusLine": { "type": "command", "command": "bash ~/.claude/statusline-command.sh" }
```

## Configuration

`equipos.json` (not versioned) lists the machines in display order:

```json
[
  { "nombre": "Portátil",  "tailscale": "portatil",  "ssh": "local" },
  { "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa" },
  { "nombre": "Móvil",     "tailscale": "movil",     "ssh": null }
]
```

| Field | Meaning |
|---|---|
| `nombre` | Name shown in the monitor. |
| `tailscale` | The machine's Tailscale `HostName` or the first label of its DNS name (`tailscale status`). Ignored without Tailscale. |
| `ssh` | `"local"` for the main machine, an alias from `~/.ssh/config` for the others (standard Windows OpenSSH session, without `RemoteCommand` or `RequestTTY force`), or `null` if there is no access. |
| `distro` | Optional. WSL distribution on that machine where `cuota.sh` runs (default `Ubuntu`). If it is not running, the probe uses the first running distribution whose name starts the same (for example `Ubuntu-Recovered`). |
| `midiendo` | Optional. A `pgrep -f` pattern looked up in that machine's Ubuntu. While it matches a process, the strip and the card show "midiendo" (measuring) on that machine. No pattern, nothing shown. |
| `pendientes` | Optional. Path (`~/` allowed) of a Markdown file in that machine's Ubuntu holding a mission's to-dos. `{"archivo": "<path>"}` also works. |
| `temp_zona` | Optional. Windows ACPI thermal zone (for example `THRM`) that has been checked by hand as that machine's CPU temperature. Used only when there is no vendor sensor. See [Temperatures](#temperatures). |
| `sistema` | Optional. `"linux"` if the remote machine runs native Linux: it is read over SSH without PowerShell or WSL. Defaults to `"windows"`. |

Example with the two new optional fields:

```json
{ "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa",
  "midiendo": "python3 .*benchmark", "pendientes": "~/proyecto/PENDIENTES.md" }
```

`equipos.json` may also be an object with the list in `equipos` and the to-dos at the top level, naming the machine that holds the file:

```json
{
  "equipos": [ { "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa" } ],
  "pendientes": { "equipo": "Sobremesa", "archivo": "~/proyecto/PENDIENTES.md" }
}
```

**Mission to-dos.** Every `## N. Title` section of the file is a to-do unless its title contains "(Hecho", "(Retirado", "(Cerrado", "(Resuelto" or "(Respondido" (case-insensitive), the title starts with those words in capitals ("RESUELTO el 13-12 …"), or its first paragraph starts with `**RESPONDIDO` or `**RESUELTO`. To-dos appear in the Avisos tab as Info "§N Title" and their count at the bottom of the card.

**Without Tailscale** (LAN only) the collector still probes over SSH: a machine counts as online if it answers. With Tailscale, a machine reported offline is not probed and its last known data is shown.

Preferences are changed in **Preferencias…** (tray menu) and saved atomically to `%LOCALAPPDATA%\PanelEquipos\ajustes.json` (schema v2; a v1 file is migrated automatically and a damaged one is moved aside as `ajustes.json.corrupto`). Silenced alerts are kept there too. The quota history for the forecast is a separate file, `historial-cuotas.json` in the same folder (bounded: at most one reading every 5 min and 400 per account).

### Temperatures

The CPU cell shows the processor temperature ("63° · 20 hilos") and the Disk cell the temperature of the `C:` disk ("41° 376/934 GB libres"). They appear only when the source is reliable; otherwise the cell carries no temperature (never a made-up value). It is the **chip** temperature, not the case: an idle laptop CPU at 60–75 °C is normal even when the machine feels cool.

| Source | Where | Notes |
|---|---|---|
| HP BIOS "CPU Temperature" sensor (`root/HP/InstrumentedBIOS`) | HP laptops | No administrator needed. |
| ASUS `ATKACPI` interface (the one Armoury Crate uses; read-only DSTS query) | ASUS laptops | About 90 ms per read. |
| ACPI thermal zone named in `temp_zona` | Any machine, marked by hand | Many boards expose zones with fixed values (27.9 or 29.9 °C) that measure nothing, so they are never used unmarked. To check a zone, load the CPU for a few seconds and see whether it rises and falls with it. |
| SMART of the physical `C:` disk | Machines with an elevated probe (administrator over SSH) | Intel RAID volumes report 0 and are not shown. |

Desktops without a sensor reachable from Windows show no CPU temperature: it would need a third-party driver, which the panel does not install. The CPU alert needs two consecutive reads because the processor heats and cools within seconds; the cell is coloured only while that alert is active.

### Maximums

Cells carry the machine's maximum when the system reports it; otherwise nothing is made up. Hover over a cell for the component and the detail.

| Metric | Maximum | What it means |
|---|---|---|
| Network | `máx 119M` (1 Gbps) | Link speed, in bytes per second. On Wi-Fi it is the rate negotiated at that moment: it varies with the signal and real transfers reach considerably less. |
| Disk | `490/934 GB libres` | Total space. |
| I/O | 100 % | It is the time the disk is busy, not its speed. The tooltip adds the limit of the **connection** (e.g. "PCIe 4.0 x4 · hasta 7,9 GB/s"); what the disk delivers depends on the model and is lower. |
| GPU | Tooltip | Degrees left to its maximum operating temperature and watts out of the card's cap (NVIDIA only; some laptop cards do not report the cap). |

No maximum: processor temperature (there is no reliable way to read each model's limit; it alerts by threshold) and the connection of an Intel RAID volume, which hides its disks.

**Default alert rules** (all configurable):

| Cause | Attention | Critical |
|---|---|---|
| Fresh quota | ≥ 85 % | ≥ 95 % |
| Quota older than 1 h with reset pending | ≥ 85 % ("puede seguir alta · hace X min"); below that, Info | — |
| RAM / VRAM | ≥ 85 % | ≥ 95 % |
| CPU, GPU, disk I/O | ≥ 85 % over 2 consecutive reads | — |
| GPU temperature | ≥ 80 °C | ≥ 87 °C |
| CPU temperature | ≥ 90 °C over 2 consecutive reads | ≥ 97 °C |
| Disk temperature | ≥ 60 °C | ≥ 70 °C |
| Disk | < 20 % free | < 10 % free or < 15 GB |
| Hung PowerShell (session 0, > 10 min, parent gone) | ≥ 20 | ≥ 100 |
| Machine offline, Ubuntu stopped, stale data | Info (optionally Attention) | — |
| Claude or Codex session waiting with no activity > 24 h | Info | — |
| Mission to-do, to-do file not found | Info | — |

A silenced alert (1 h, 8 h or 24 h) does not count on the taskbar, the strip, the badge, the icon or the notifications until it expires.

## Usage

| Action | Result |
|---|---|
| Hover over the icon or the strip | Opens the detail card. |
| Click the icon or the strip | Pins the card; close it with ✕. |
| Drag the strip or the pinned card | Moves it; the position is remembered. |
| Right-click | Menu: Actualizar ahora · Ficha fija en pantalla · Resumen en la barra de Windows · Tira flotante movible · Preferencias… · Iniciar con Windows · Salir. |
| Right-click a machine on the card | Ver procesos… · Cerrar N PowerShell colgados… (Windows only, asks for confirmation) · Copiar «ssh &lt;alias&gt;» · Copy tmux attach command (`ssh -t <alias> wsl.exe -d <distro> tmux attach` on Windows; `ssh -t <alias> tmux attach` on native Linux). |
| Click machine name or a metric tile (`CPU`, `RAM`, `GPU`, `E/S`, `RED`) | Machine name opens the machine detail view; metric tiles open the **Process Inspector** pre-sorted by that resource (`DISCO` does not open processes). |
| Right-click an alert, or "silenciar" on its row | Silence for 1 h · 8 h · 24 h, or remove the silence. |
| Esc / F5 | In the single-machine view, `Esc` navigates back; on a pinned card it closes the card; `F5` refreshes now. Wheel, arrows, Page Up/Down, Home and End scroll it. |

**Reading the figures**

- Percentages always show what has been **used**. Colours: green < 50 %, yellow 50–69 %, orange 70–84 % and red ≥ 85 %.
- A dimmed `~90 %` is more than 1 h old, because that machine has not used Claude since.
- `×2` means two open sessions: white if any is working, grey if all are waiting. `+3` means three subagents working right now.
- System: `OK`, or the most severe resource alert (for example `RAM 90 %`).
- `⚠ hace X min` in the header, taskbar and strip: the monitor's data has not been refreshed for more than 4 min.
- `↺`: that quota window has already reset since the last read.
- "1 olvidada · 2 d" next to the sessions: one session waiting with no activity for 2 days.
- "a este ritmo, se agota jue 18:00" next to the reset: at the pace of the last 24 h of readings, the weekly window reaches 100 % before it resets. Not shown if it does not run out earlier or with too little data (fewer than 4 readings over 3 h).
- `CPU 23%` with `20 hilos` below: the percentage is over the machine's total threads (logical processors). The model goes in small print in the card header when it fits whole; hover over the cell for the full name, cores and threads.
- `DISCO 47%` with `490/934 GB libres` below: used percentage, then free space out of the total (binary 1024 convention for GB and TB, consistent with Windows and Linux). In narrow cells the total is shortened (`142/446G libres`) or left to the tooltip.
- `E/S 5%` with `L 307K E 2,4M` below: busy-time percentage of the physical system disk (`C:` or `/`; labelled global in the tooltip when falling back to `_Total`) plus **L** (read) and **E** (write) rates.
- `RED ↓138K` with `↑74K · máx 80M` below: download, upload and link maximum, all in bytes per second (see [Maximums](#maximums)).
- The thin line at the bottom of each metric card (CPU, RAM, GPU, disk, I/O and network) is its last 2 h (broken cleanly across missing-data gaps). Percentages use a 0–100 scale coloured by your configured thresholds; GPU adds a VRAM micro-bar above its sparkline; network draws both download (blue) and upload (violet) on a shared scale.
- **Process Inspector**: on Windows, RAM uses `WorkingSetPrivate` (falling back to `WorkingSetSize`, noted in the footer), VRAM/GPU come from WDDM counters (`GPUProcessMemory`/`GPUEngine`), I/O is **total process I/O** (files, network and devices) and TCP shows established connection counts (not throughput). On Linux and WSL2 it reads `/proc/<pid>/stat`, `status`, `io` (user-owned processes without root), `nvidia-smi` / DRM `fdinfo` and `ss`. Windows `vmmemWSL` memory includes Linux cache and kernel overhead and is inspected separately in the WSL2 tab without summing scopes.
- "midiendo": a process on that machine matches its `midiendo` pattern.
- Offline machines are hidden from the strip; the card lists them as "Desconectado · visto hace X" (offline · last seen X ago) with Tailscale, or "No responde" without it.

## Where each figure comes from

| Figure | Source |
|---|---|
| Live Claude quota | The status line saves it to `~/.cache/claude-cuota.json` on every response. |
| Fallback Claude quota | `cachedUsageUtilization` in `~/.claude.json`, kept up to date by Claude Code; read only. |
| Claude sessions | `~/.claude/sessions/<pid>.json`, checked against `/proc` to discard dead processes. |
| Claude subagents | `~/.claude/projects/*/<session>/subagents/`: working = not finished and active in the last 30 min. |
| Codex account and quota | The email and plan from `~/.codex/auth.json` (the token is never copied) and `rate_limits` from the latest `rollout-*.jsonl`. |
| Codex sessions and subagents | `codex` processes via `/proc/<pid>/comm` and NUL-delimited `cmdline` (excluding `app-server` and `codex-linux-sandbox` from session count while reporting total processes and `exec` workers); working = open rollout FDs in `/proc/<pid>/fd` whose last turn started and has not finished. |
| Antigravity (AGY) sessions | `agy` processes via `/proc/<pid>/fd` (`presence/*.lock` and `conversations/*.db*`) cross-referenced read-only against `~/.gemini/antigravity-cli/conversation_summaries.db` (never reads titles or conversation content, and never creates `-wal`/`-shm` files). |
| Resources | Windows CIM counters (language-independent) and `nvidia-smi`. On native Linux, `/proc` and `/sys`. |
| Network maximum | Link speed: `Win32_PerfFormattedData_Tcpip_NetworkInterface` on Windows, `/sys/class/net` on native Linux (wired only). |
| Disk model and connection | `MSFT_Disk` and the PCIe properties of its controller on Windows; `/sys/block` on native Linux, down to the physical disks behind software RAID or LVM. |
| GPU limits | `nvidia-smi`: degrees left to the maximum operating temperature and the card's power cap. |
| CPU model, cores and threads | `Win32_Processor` on Windows and `/proc/cpuinfo` on native Linux. They are the machine's own, not what `.wslconfig` assigns to WSL. |
| Temperatures | CPU: HP BIOS sensor, ASUS ATKACPI interface or the ACPI zone in `temp_zona`. Disk: SMART of the `C:` disk. |
| Network | `tailscale.exe status --json`, if installed. Without it, a machine counts as online if it answered in this read. |
| Forgotten sessions | Claude: a live session that is not `busy`; its last activity is the latest of process start, `statusUpdatedAt` and the last write to its transcript. Codex: interactive processes (neither `exec` nor `app-server`), each with the interactive rollouts of its folder created after it started; when in doubt it is not flagged. |
| Quota forecast | `historial-cuotas.json`: weekly readings per account; least-squares slope over the last 24 h. |
| Sparklines | Readings from the last 2 hours, in memory (lost when the app closes). |
| Measuring | `pgrep -f "<pattern>"` in the machine's Ubuntu; only with a current reading. |
| Mission to-dos | `cuota.sh` reads the Markdown file from the `pendientes` field in its machine's Ubuntu (titles and the start of the first paragraph). |
| tmux sessions | `tmux list-sessions` in the machine's Ubuntu. |

## Repository layout

```text
agent-fleet-monitor/
├── README.md · README.es.md     documentation (English · Spanish)
├── LICENSE                      MIT
├── equipos.example.json         template for equipos.json (the real one is not versioned)
├── recolector.sh                runs the probes and returns one JSON document
├── cuota.sh                     Ubuntu probe: accounts, quotas (5 h & 7 d), sessions and subagents
├── recursos.ps1                 Windows probe: resources, GPU, temperatures, network and exit node
├── recursos-linux.py            native Linux probe: the same, from /proc and /sys
├── procesos.sh                  on-demand process inspector orchestrator (read-only)
├── procesos.ps1                 Windows process probe (Win32_Process + WDDM GPU + TCP)
├── procesos-linux.py            Linux / WSL2 process probe (/proc + nvidia-smi/fdinfo + ss)
├── colgados.ps1                 shared filter for hung PowerShell processes (probe and accion.sh)
├── accion.sh                    actions from the card: close hung PowerShell processes
├── consulta.py                  optional terminal summary CLI (`python3 consulta.py`)
├── obsidian.sh                  copies the code into an Obsidian vault (optional)
├── statusline/
│   └── statusline-command.sh    Claude Code status line
├── docs/
│   ├── icon.png                 application icon
│   └── capturas/                README screenshots (anonymised)
├── tests/                       probe and accion.sh tests with simulated ssh/powershell/tailscale
└── app/                         PanelEquipos.exe (.NET 8, WinForms)
    ├── agent-fleet-monitor.ico  embedded Windows application icon
    ├── Program.cs               single instance and capture modes
    ├── Formato.cs               UI colours, fonts and wording
    ├── Capturas.cs              generates the anonymised docs/capturas
    ├── Revision.cs              --revision: every layout variant at the real screen scale
    ├── PanelEquipos.Core/       Windows-free net8.0: model, clock, thresholds, analysis, alerts, preferences, processes
    ├── PanelEquipos.Core.Tests/ xUnit tests for the core
    ├── Render/                  canvas, taskbar/strip styles (Capsules, Classic table, Compact table, Minimal) and card renderer
    ├── Ventanas/                base window, Resumen (taskbar and strip), Ficha, InspectorProcesosForm, TemaOscuro and PreferenciasForm
    └── Bandeja/                 orchestrator, menu, collector client, process client, icon and notifications
```

## Development

```bash
# Build (from WSL; produces a single self-contained win-x64 .exe)
~/.dotnet/dotnet publish app/PanelEquipos.csproj -c Release -o app/out

# Tests
bash -n cuota.sh recolector.sh accion.sh obsidian.sh && python3 -m py_compile consulta.py recursos-linux.py
python3 -m unittest discover -s tests -v
~/.dotnet/dotnet test app/PanelEquipos.Core.Tests

# Review the layout without touching the running app
bash recolector.sh > estado.json
PanelEquipos.exe --captura estado.json ficha.png resumen.png 1.25 3440 1392   # zoom and screen size

# Every variant (taskbar strip, floating strip and card in each style, layout, size and tab)
# at the real screen scale and with your settings. Not anonymised: local use only.
PanelEquipos.exe --revision estado.json folder

# Regenerate the README screenshots (anonymised)
PanelEquipos.exe --capturas estado.json docs/capturas
```

To replace the installed `.exe`, close it first; Windows takes a few seconds to release the file.

## Security and privacy

- **No credentials.** The probes read the email, plan and quota; they never copy, print or store tokens. Only `~/.claude.json` and `~/.codex/auth.json` are read.
- **No details of your network in the repository.** `equipos.json` and the Obsidian path (`.obsidian-dir`) are local and listed in `.gitignore`, along with keys, `.env`, `auth.json` and state JSON files.
- **Anonymised screenshots.** `--capturas` replaces machines, emails, exit node and relay before drawing, and masks the emails on top of that.
- **Read only, except for one explicit action.** The monitor changes nothing on the machines it queries. The single exception is "Cerrar PowerShell colgados" in a machine's menu: it asks for confirmation and closes at most the N confirmed, oldest first. It only touches processes that match the `colgados.ps1` filter and also carry the probe's command line (`-NoProfile -NonInteractive -EncodedCommand`) under a consistent parent `cmd.exe`: each chosen `powershell.exe`, its `conhost.exe` and its `cmd.exe` only when it has no other children. If the machine's access in `equipos.json` changed since the reading, it does nothing. Each process is opened by its id, checked through that same handle to still be the same (name and start time) and closed with it. SSH runs in `BatchMode`: no passwords, no prompts.
- **To-dos and patterns stay local.** The `pendientes` path and the `midiendo` pattern live in `equipos.json`; screenshots replace the mission titles with generic text.

Before every `push`:

```bash
git diff --cached | grep -n -E 'gh[pousr]_|github_pat_|sk-|eyJ[A-Za-z0-9_-]{15,}\.|PRIVATE KEY|tskey-' || echo clean
```

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| A machine shows "No responde" or "conectado" without data | No SSH (`ssh: null`) or SSH fails. Try `ssh <alias> hostname` from the main machine's Ubuntu. |
| "Ubuntu apagado" and dimmed quotas | WSL is stopped on that machine. The monitor never starts it remotely; the last known data is shown. |
| The Claude quota goes stale | That machine has not used Claude for over 1 h, or it lacks the status line. |
| The GPU is slow or missing | Without `nvidia-smi`, the Windows counters are used and take about 10 s. |
| A machine shows no CPU or disk temperature | It has no reliable source: see [Temperatures](#temperatures). Disk temperature needs an administrator, so the main machine (unelevated probe) does not show it. |
| A second copy will not start | By design: only one instance can run. |
| Your distribution is not called `Ubuntu` | Set it in Preferences › Avisos (main machine) and in the `distro` field of `equipos.json` (other machines). |
| "midiendo" never shows | The pattern is matched with `pgrep -f` in that machine's Ubuntu, not in its Windows, and only counts with a current reading (Ubuntu running). |
| "Cerrar colgados" leaves processes behind | The notification says how many could not be closed. On the other machines an administrator's SSH session is elevated; on the main machine the PowerShell started from WSL is not: close them from an elevated PowerShell. |
| No quota forecast | It needs at least 4 readings over 3 h since the last reset, with the app running; the history lives in `historial-cuotas.json`. |

## License

[MIT](LICENSE). You may use, modify and redistribute it, including commercially, as long as you keep the copyright notice. It comes with no warranty.
