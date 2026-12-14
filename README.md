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

**Hard requirement:** Windows 10 or 11 with WSL2, and Claude Code or Codex used **inside Ubuntu (WSL)**. The probes read `~/.claude` and `~/.codex` from that Ubuntu. If you run the agents on native Windows, macOS or Linux, the monitor will not find their data.

| Your setup | Applies? | What you get |
|---|---|---|
| A single machine, no Tailscale | Yes, with reduced scope | Claude and Codex quotas always visible, working sessions and subagents, machine resources and an alert at 85 %. Worth it if you run several sessions or agents at once. |
| Several Windows machines on the same LAN, with SSH | Yes | All of the above per machine, in one view. A machine that does not answer shows "No responde" (not responding), but you cannot tell whether it is off or SSH is failing. |
| Several machines in a Tailscale tailnet | **The intended use** | Plus: online or offline and since when, direct or relayed connection, exit node, and SSH access from any network without opening ports. |
| Machines without SSH in the tailnet (phone, tablet) | Status only | Whether they are online and how. |
| Remote machines running Linux or macOS | No | The remote probes need Windows (PowerShell) with WSL. |
| Claude Code or Codex outside WSL | No | Their data is not where `cuota.sh` looks for it. |

**What Tailscale adds:** knowing whether a machine is on even when it does not answer, when it was last seen, how it is connected and which exit node it uses. Without Tailscale, the monitor shows whatever answers over SSH and nothing else.

## Features

| | |
|---|---|
| **Quotas per machine** | Claude's 5-hour, weekly and per-model limits; Codex's weekly limit. Accounts shared between machines are merged and marked "también en X" (also on X). |
| **Sessions and subagents** | `×N` open sessions (white if any is working) and `+N` subagents working. Idle subagents are not counted. |
| **Resources** | CPU, RAM, GPU (load, VRAM and temperature), disk (by **free** space), I/O and network. Alerts only with a reason: RAM/VRAM ≥ 85 %, sustained load ≥ 85 % over two consecutive reads, GPU ≥ 80 °C, disk < 20 % free, 20 or more hung PowerShell processes left by cut probes. |
| **Tailscale (optional)** | Online or not, direct or relayed connection, exit node and last seen. |
| **Always at hand** | Tray icon with the highest fresh quota, a summary integrated inside the Windows 11 taskbar (Capsules, Compact table or Minimal; DPI-aware, hides in fullscreen), a movable floating strip (Classic v1 table or Capsules) and a tabbed detail card opening on **Con agentes** by default. |
| **Alerts** | A single source of truth for the taskbar, the strip, the card (**Avisos** tab with "N avisos · M equipos", one row per cause), the icon and the notifications. Info · Attention · Critical severities; thresholds are configurable. |
| **Preferences…** | Native window with Barra · Tira flotante · Ficha · Contenido · Avisos tabs and a live preview drawn by the app's own renderers. |
| **Unobtrusive** | Never steals focus, stays out of Alt+Tab and never covers the system flyouts. |
| **Adaptive** | Up to four sizes per surface; Auto/1/2/3 columns, wheel and keyboard scrolling, and a maximum taskbar width with "+N equipos". |

## Screenshots

> Generated by the app itself from real data, **anonymised**: machines, email addresses, exit node and relay are fictitious.

**Taskbar capsules**: one capsule per active agent machine inside the 48 px Windows 11 taskbar (plus resource alert capsules when any machine reaches 70 %).

<img src="docs/capturas/01-tira-resumen.png" alt="Summary strip" width="560">

**Tray icon**: the highest quota across all machines, in its band colour.

<img src="docs/capturas/02-icono-bandeja.png" alt="Icon states" width="560">

**Detail card** ("Grande" size, the default):

<img src="docs/capturas/04-ficha-grande.png" alt="Detail card" width="680">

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
```

| Component | Language | Runs on | Why there |
|---|---|---|---|
| `app/` → `PanelEquipos.exe` | C# (.NET 8, WinForms) | Windows on the main machine | The icon, strip and card are Windows windows. |
| `recolector.sh` | Bash | Ubuntu on the main machine | The SSH keys and aliases live there. It runs every probe in parallel and merges quotas per account. |
| `recursos.ps1` | PowerShell | Windows on each machine | CPU, RAM, GPU, disk, I/O, network and exit node are read from Windows. |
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

Machines without SSH (a phone, for instance) only make sense with Tailscale: they show their status in the tailnet.

## Installation

```bash
# 1. Clone into the path where the .exe looks for it (fixed)
git clone git@github.com:<user>/agent-fleet-monitor.git ~/.local/share/panel-equipos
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

Then open `%LOCALAPPDATA%\PanelEquipos\PanelEquipos.exe` (or create a Windows Start Menu shortcut named **Agent Fleet Monitor** — the application icon `app/agent-fleet-monitor.ico` is embedded in the `.exe`) and enable "Iniciar con Windows" (start with Windows) in its menu.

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
| `ssh` | `"local"` for the main machine, an alias from `~/.ssh/config` for the others, or `null` if there is no access. |
| `distro` | Optional. WSL distribution on that machine where `cuota.sh` runs (default `Ubuntu`). If it is not running, the probe uses the first running distribution whose name starts the same (for example `Ubuntu-Recovered`). |

**Without Tailscale** (LAN only) the collector still probes over SSH: a machine counts as online if it answers. With Tailscale, a machine reported offline is not probed and its last known data is shown.

Preferences are changed in **Preferencias…** (tray menu) and saved atomically to `%LOCALAPPDATA%\PanelEquipos\ajustes.json` (schema v2; a v1 file is migrated automatically and a damaged one is moved aside as `ajustes.json.corrupto`).

**Default alert rules** (all configurable):

| Cause | Attention | Critical |
|---|---|---|
| Fresh quota | ≥ 85 % | ≥ 95 % |
| Quota older than 1 h with reset pending | ≥ 85 % ("puede seguir alta · hace X min"); below that, Info | — |
| RAM / VRAM | ≥ 85 % | ≥ 95 % |
| CPU, GPU, disk I/O | ≥ 85 % over 2 consecutive reads | — |
| GPU temperature | ≥ 80 °C | ≥ 87 °C |
| Disk | < 20 % free | < 10 % free or < 15 GB |
| Hung PowerShell (session 0, > 10 min, parent gone) | ≥ 20 | ≥ 100 |
| Machine offline, Ubuntu stopped, stale data | Info (optionally Attention) | — |

## Usage

| Action | Result |
|---|---|
| Hover over the icon or the strip | Opens the detail card. |
| Click the icon or the strip | Pins the card; close it with ✕. |
| Drag the strip or the pinned card | Moves it; the position is remembered. |
| Right-click | Menu: Actualizar ahora · Ficha fija en pantalla · Resumen en la barra de Windows · Tira flotante movible · Preferencias… · Iniciar con Windows · Salir. |
| Esc (pinned card) | Closes the card. Wheel, arrows, Page Up/Down, Home and End scroll it. |

**Reading the figures**

- Percentages always show what has been **used**. Colours: green < 50 %, yellow 50–69 %, orange 70–84 % and red ≥ 85 %.
- A dimmed `~90 %` is more than 1 h old, because that machine has not used Claude since.
- `×2` means two open sessions: white if any is working, grey if all are waiting. `+3` means three subagents working right now.
- System: `OK`, or the most severe resource alert (for example `RAM 90 %`).
- `⚠ hace X min` in the header, taskbar and strip: the monitor's data has not been refreshed for more than 4 min.
- `↺`: that quota window has already reset since the last read.
- Offline machines are hidden from the strip; the card lists them as "Desconectado · visto hace X" (offline · last seen X ago) with Tailscale, or "No responde" without it.

## Where each figure comes from

| Figure | Source |
|---|---|
| Live Claude quota | The status line saves it to `~/.cache/claude-cuota.json` on every response. |
| Fallback Claude quota | `cachedUsageUtilization` in `~/.claude.json`, kept up to date by Claude Code; read only. |
| Claude sessions | `~/.claude/sessions/<pid>.json`, checked against `/proc` to discard dead processes. |
| Claude subagents | `~/.claude/projects/*/<session>/subagents/`: working = not finished and active in the last 30 min. |
| Codex account and quota | The email and plan from `~/.codex/auth.json` (the token is never copied) and `rate_limits` from the latest `rollout-*.jsonl`. |
| Codex sessions and subagents | `codex` processes; working = their last turn started and has not finished. |
| Resources | Windows CIM counters (language-independent) and `nvidia-smi`. |
| Network | `tailscale.exe status --json`, if installed. Without it, a machine counts as online if it answered in this read. |

## Repository layout

```text
agent-fleet-monitor/
├── README.md · README.es.md     documentation (English · Spanish)
├── LICENSE                      MIT
├── equipos.example.json         template for equipos.json (the real one is not versioned)
├── recolector.sh                runs the probes and returns one JSON document
├── cuota.sh                     Ubuntu probe: accounts, quotas (5 h & 7 d), sessions and subagents
├── recursos.ps1                 Windows probe: resources, GPU, network and exit node
├── consulta.py                  optional terminal summary CLI (`python3 consulta.py`)
├── obsidian.sh                  copies the code into an Obsidian vault (optional)
├── statusline/
│   └── statusline-command.sh    Claude Code status line
├── docs/
│   ├── icon.png                 application icon
│   └── capturas/                README screenshots (anonymised)
├── tests/test_sondas.py         probe tests with simulated ssh/powershell/tailscale
└── app/                         PanelEquipos.exe (.NET 8, WinForms)
    ├── agent-fleet-monitor.ico  embedded Windows application icon
    ├── Program.cs               single instance and capture modes
    ├── Formato.cs               UI colours, fonts and wording
    ├── Capturas.cs              generates the anonymised docs/capturas
    ├── PanelEquipos.Core/       Windows-free net8.0: model, clock, thresholds, analysis, alerts, preferences
    ├── PanelEquipos.Core.Tests/ xUnit tests for the core
    ├── Render/                  canvas, taskbar/strip styles (Capsules, Classic table, Compact table, Minimal) and card renderer
    ├── Ventanas/                base window, Resumen (taskbar and strip), Ficha and PreferenciasForm
    └── Bandeja/                 orchestrator, menu, collector client, icon and notifications
```

## Development

```bash
# Build (from WSL; produces a single self-contained win-x64 .exe)
~/.dotnet/dotnet publish app/PanelEquipos.csproj -c Release -o app/out

# Tests
bash -n cuota.sh recolector.sh obsidian.sh && python3 -m py_compile consulta.py
python3 -m unittest discover -s tests -v
~/.dotnet/dotnet test app/PanelEquipos.Core.Tests

# Review the layout without touching the running app
bash recolector.sh > estado.json
PanelEquipos.exe --captura estado.json ficha.png resumen.png 1.25 3440 1392   # zoom and screen size

# Regenerate the README screenshots (anonymised)
PanelEquipos.exe --capturas estado.json docs/capturas
```

To replace the installed `.exe`, close it first; Windows takes a few seconds to release the file.

## Security and privacy

- **No credentials.** The probes read the email, plan and quota; they never copy, print or store tokens. Only `~/.claude.json` and `~/.codex/auth.json` are read.
- **No details of your network in the repository.** `equipos.json` and the Obsidian path (`.obsidian-dir`) are local and listed in `.gitignore`, along with keys, `.env`, `auth.json` and state JSON files.
- **Anonymised screenshots.** `--capturas` replaces machines, emails, exit node and relay before drawing, and masks the emails on top of that.
- **Read only.** The monitor changes nothing on the machines it queries. SSH runs in `BatchMode`: no passwords, no prompts.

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
| A second copy will not start | By design: only one instance can run. |
| Your distribution is not called `Ubuntu` | Set it in Preferences › Avisos (main machine) and in the `distro` field of `equipos.json` (other machines). |

## License

[MIT](LICENSE). You may use, modify and redistribute it, including commercially, as long as you keep the copyright notice. It comes with no warranty.
