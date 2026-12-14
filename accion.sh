#!/usr/bin/env bash
# Agent Fleet Monitor - acciones sobre un equipo que pide el usuario desde la
# ficha (menu contextual del equipo, siempre con confirmacion). Se ejecuta en el
# Ubuntu principal, como el recolector, y escribe UN JSON en stdout.
#
#   accion.sh cerrar-colgados <equipo> <maximo> <ssh>
#       Cierra como mucho <maximo> powershell.exe colgados de la sesion 0 de ese
#       equipo (mas de 10 min y su cmd.exe padre sin padre vivo), los mas
#       antiguos primero, con sus conhost.exe y su cmd.exe. <maximo> es el numero
#       que el usuario confirmo y <ssh> el acceso que vio («local» o el alias):
#       si equipos.json dice otra cosa, no se hace nada. Usa el filtro de la
#       sonda (colgados.ps1) y ademas exige que cada uno sea una sonda del monitor
#       (Get-ArbolColgados). Misma via que la sonda: SSH con la sesion del usuario
#       (elevada en OpenSSH de Windows) o, en el equipo local, el PowerShell de
#       Windows. Nunca toca otros procesos: cada uno se abre por su identificador,
#       se comprueba con ese mismo handle que sigue siendo el mismo (nombre y hora
#       de arranque) y se cierra con el.
#       Salida: {"ok":true,"colgados":N,"elegidos":E,"omitidos":O,"cerrados":M,"fallidos":K}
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

[ $# -eq 4 ] && [ "$1" = "cerrar-colgados" ] || fallo "uso: accion.sh cerrar-colgados <equipo> <maximo> <ssh>"
[[ "$3" =~ ^[1-9][0-9]{0,4}$ ]] || fallo "maximo no valido: $3"
[ -r "$EQUIPOS" ] || fallo "no se encuentra equipos.json"
ssh=$(jq -r --arg n "$2" '(if type == "array" then . else (.equipos // []) end)
        | map(select(.nombre == $n)) | if length == 1 then (.[0].ssh // "null" | tostring) else "" end' "$EQUIPOS" 2>/dev/null)
[ -n "$ssh" ] || fallo "equipo desconocido: $2"
[ "$ssh" != "null" ] || fallo "$2 no tiene acceso por SSH"
[ "$ssh" = "$4" ] || fallo "la configuracion de $2 ha cambiado; vuelve a intentarlo"

guion() {
  printf '$Maximo = %d\n' "$3"
  cat "$DIR/colgados.ps1"
  cat <<'PS'
$ErrorActionPreference = 'SilentlyContinue'
$limite = (Get-Date).AddMinutes(-10)
$procs = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, SessionId, CreationDate, CommandLine -ErrorAction Stop)
$a = Get-ArbolColgados -Procesos $procs -Limite $limite -Maximo $Maximo
$cerrados = 0; $fallidos = 0
# Primero los powershell.exe, luego sus conhost.exe y al final los cmd.exe.
$orden = @{ 'powershell.exe' = 0; 'conhost.exe' = 1; 'cmd.exe' = 2 }
foreach ($q in @($a.procesos | Sort-Object { $orden[$_.Name] })) {
  $p = $null
  try {
    $p = [Diagnostics.Process]::GetProcessById([int]$q.ProcessId)
    $null = $p.Handle   # abre el handle y lo retiene: la comprobacion y el cierre van sobre el mismo proceso
    # Mismo proceso: el identificador no se ha reutilizado (nombre y hora de arranque).
    if (($p.ProcessName + '.exe') -ne $q.Name -or [math]::Abs(($p.StartTime - $q.CreationDate).TotalSeconds) -gt 1) { continue }
    $p.Kill(); $cerrados++
  } catch { if ($p) { $fallidos++ } }
  finally { if ($p) { $p.Dispose() } }
}
[pscustomobject]@{ ok = $true; colgados = [int]$a.colgados; elegidos = [int]$a.elegidos; omitidos = [int]$a.omitidos
                   cerrados = [int]$cerrados; fallidos = [int]$fallidos } | ConvertTo-Json -Compress
PS
}

if [ "$ssh" = "local" ]; then
  salida=$(guion "$@" | (cd /mnt/c 2>/dev/null || true; timeout "$LIMITE_LOCAL" "$PS_EXE" -NoProfile -NonInteractive -EncodedCommand "$PS_BOOT") 2>/dev/null)
else
  salida=$(guion "$@" | timeout "$LIMITE_LOCAL" "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" "powershell -NoProfile -NonInteractive -EncodedCommand $PS_BOOT" 2>/dev/null)
fi
linea=$(printf '%s\n' "$salida" | tr -d '\r' | grep '^{' | tail -1)
if [ -n "$linea" ] && jq -e 'type == "object" and .ok == true' >/dev/null 2>&1 <<<"$linea"; then
  printf '%s\n' "$linea"
else
  fallo "$2 no respondio a tiempo"
fi
