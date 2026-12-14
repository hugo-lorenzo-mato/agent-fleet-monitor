#!/usr/bin/env bash
# Agent Fleet Monitor - acciones sobre un equipo que pide el usuario desde la
# ficha (menu contextual del equipo, siempre con confirmacion). Se ejecuta en el
# Ubuntu principal, como el recolector, y escribe UN JSON en stdout.
#
#   accion.sh cerrar-colgados <equipo>
#       Cierra los powershell.exe colgados de la sesion 0 de ese equipo (mas de
#       10 min y su cmd.exe padre sin padre vivo), ese cmd.exe y sus conhost.exe.
#       Usa el mismo filtro que la sonda (colgados.ps1) y la misma via: SSH con
#       la sesion del usuario (elevada en OpenSSH de Windows) o, en el equipo
#       local, el PowerShell de Windows. Nunca toca otros procesos: antes de
#       cerrar cada uno comprueba que sigue siendo el mismo (nombre y arranque).
#       Salida: {"ok":true,"colgados":N,"cerrados":M,"fallidos":K}
#               {"ok":false,"error":"..."}
#
# Variables opcionales (pruebas): PANEL_EQUIPOS, PANEL_PS_EXE, PANEL_SSH.

set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
EQUIPOS="${PANEL_EQUIPOS:-$DIR/equipos.json}"
PS_EXE="${PANEL_PS_EXE:-/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe}"
SSH_BIN="${PANEL_SSH:-ssh}"
SSH_OPTS=(-o BatchMode=yes -o ConnectTimeout=6 -o ServerAliveInterval=5 -o ServerAliveCountMax=2)
LIMITE_LOCAL=60

# Arranque minimo, como el de la sonda: lee el guion de stdin y un vigilante en otro runspace
# mata el proceso a los 50 s pase lo que pase (antes del limite local de 60 s), para no dejar
# un powershell colgado mas por culpa de la propia accion.
PS_BOOT=$(printf '%s' '$w=[PowerShell]::Create().AddScript('"'"'Start-Sleep -Seconds 50; [Diagnostics.Process]::GetCurrentProcess().Kill()'"'"'); $null=$w.BeginInvoke(); $s=[Console]::In.ReadToEnd(); Invoke-Expression $s; [Console]::Out.Flush(); [Diagnostics.Process]::GetCurrentProcess().Kill()' | iconv -t UTF-16LE | base64 -w0)

fallo() { jq -n -c --arg e "$1" '{ok: false, error: $e}'; exit 1; }

[ $# -eq 2 ] && [ "$1" = "cerrar-colgados" ] || fallo "uso: accion.sh cerrar-colgados <equipo>"
[ -r "$EQUIPOS" ] || fallo "no se encuentra equipos.json"
ssh=$(jq -r --arg n "$2" '(if type == "array" then . else (.equipos // []) end)
        | map(select(.nombre == $n)) | if length == 1 then (.[0].ssh // "null" | tostring) else "" end' "$EQUIPOS" 2>/dev/null)
[ -n "$ssh" ] || fallo "equipo desconocido: $2"
[ "$ssh" != "null" ] || fallo "$2 no tiene acceso por SSH"

guion() {
  cat "$DIR/colgados.ps1"
  cat <<'PS'
$ErrorActionPreference = 'SilentlyContinue'
$limite = (Get-Date).AddMinutes(-10)
$procs = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, SessionId, CreationDate -ErrorAction Stop)
$a = Get-ArbolColgados -Procesos $procs -Limite $limite
$cerrados = 0; $fallidos = 0
# Primero los powershell.exe, luego sus conhost.exe y al final los cmd.exe.
$orden = @{ 'powershell.exe' = 0; 'conhost.exe' = 1; 'cmd.exe' = 2 }
foreach ($q in @($a.procesos | Sort-Object { $orden[$_.Name] })) {
  $p = Get-Process -Id ([int]$q.ProcessId) -ErrorAction SilentlyContinue
  # Mismo proceso: el identificador no se ha reutilizado (nombre y hora de arranque).
  if (-not $p -or ($p.ProcessName + '.exe') -ne $q.Name -or
      [math]::Abs(($p.StartTime - $q.CreationDate).TotalSeconds) -gt 2) { continue }
  try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; $cerrados++ } catch { $fallidos++ }
}
[pscustomobject]@{ ok = $true; colgados = [int]$a.colgados; cerrados = [int]$cerrados; fallidos = [int]$fallidos } | ConvertTo-Json -Compress
PS
}

if [ "$ssh" = "local" ]; then
  salida=$(guion | (cd /mnt/c 2>/dev/null || true; timeout "$LIMITE_LOCAL" "$PS_EXE" -NoProfile -NonInteractive -EncodedCommand "$PS_BOOT") 2>/dev/null)
else
  salida=$(guion | timeout "$LIMITE_LOCAL" "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" "powershell -NoProfile -NonInteractive -EncodedCommand $PS_BOOT" 2>/dev/null)
fi
linea=$(printf '%s\n' "$salida" | tr -d '\r' | grep '^{' | tail -1)
if [ -n "$linea" ] && jq -e 'type == "object" and .ok == true' >/dev/null 2>&1 <<<"$linea"; then
  printf '%s\n' "$linea"
else
  fallo "$2 no respondio a tiempo"
fi
