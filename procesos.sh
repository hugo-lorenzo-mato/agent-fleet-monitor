#!/usr/bin/env bash
# Agent Fleet Monitor - sonda bajo demanda de procesos por equipo y ambito.
# Solo lectura: nunca modifica ni termina procesos, nunca despierta una distro WSL parada.
#
#   procesos.sh <equipo> <ambito: auto|windows|wsl|linux> [distro]
#
# Resuelve el equipo exclusivamente desde equipos.json (como accion.sh).
# Variables opcionales (pruebas): PANEL_EQUIPOS, PANEL_PS_EXE, PANEL_SSH.

set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
EQUIPOS="${PANEL_EQUIPOS:-$DIR/equipos.json}"
PS_EXE="${PANEL_PS_EXE:-/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe}"
SSH_BIN="${PANEL_SSH:-ssh}"
PROCESOS_PS1="$DIR/procesos.ps1"
PROCESOS_PY="$DIR/procesos-linux.py"
SSH_OPTS=(-o BatchMode=yes -o ConnectTimeout=5 -o ServerAliveInterval=4 -o ServerAliveCountMax=2)
LIMITE_LOCAL=16
PS_WATCHDOG_S=13

fallo() {
  jq -n -c --arg e "$1" --arg c "${2:-error}" '{ok: false, codigo: $c, error: $e}'
  exit 1
}

[ $# -ge 2 ] && [ $# -le 3 ] || fallo "uso: procesos.sh <equipo> <auto|windows|wsl|linux> [distro]" "uso"
equipo=$1
ambito=$2
distro_pedida=${3:-}

case "$ambito" in
  auto|windows|wsl|linux) ;;
  *) fallo "ambito no valido: $ambito" "uso" ;;
esac

[ -r "$EQUIPOS" ] || fallo "no se encuentra equipos.json" "config"
IFS=$'\x1f' read -r n_match ssh distro sistema < <(jq -r --arg n "$equipo" '
  (if type == "array" then . else (.equipos // []) end)
  | map(select(.nombre == $n))
  | if length == 1 then
      [1, (.[0].ssh // "null" | tostring), (.[0].distro // "Ubuntu"), (.[0].sistema // "windows")]
    else [length, "", "", ""] end
  | map(tostring) | join("\u001f")' "$EQUIPOS" 2>/dev/null)

[ "${n_match:-0}" = "1" ] || fallo "equipo desconocido o duplicado: $equipo" "equipo"
[ "$ssh" != "null" ] && [ -n "$ssh" ] || fallo "$equipo no tiene acceso por SSH" "sin_acceso"
distro=${distro_pedida:-$distro}
distro=${distro//[^A-Za-z0-9._-]/}
[ -n "$distro" ] || distro=Ubuntu

if [ "$ambito" = "auto" ]; then
  if [ "$sistema" = "linux" ]; then ambito=linux; else ambito=windows; fi
fi

comando_ps() {
  local b64
  b64=$(sed '/^[[:space:]]*#/d; /^[[:space:]]*$/d' "$PROCESOS_PS1" | gzip -9 | base64 -w0)
  printf "\$w=[PowerShell]::Create().AddScript('Start-Sleep -Seconds %d;[Diagnostics.Process]::GetCurrentProcess().Kill()');\$null=\$w.BeginInvoke();\$m=[IO.MemoryStream]::new([Convert]::FromBase64String('%s'));\$g=[IO.Compression.GZipStream]::new(\$m,[IO.Compression.CompressionMode]::Decompress);\$s=[IO.StreamReader]::new(\$g).ReadToEnd();Invoke-Expression \$s;[Console]::Out.Flush();[Diagnostics.Process]::GetCurrentProcess().Kill()" "$PS_WATCHDOG_S" "$b64"
}

resolver_wsl_activa() {
  local lista
  if [ "$ssh" = "local" ]; then
    lista=$((cd /mnt/c 2>/dev/null || true; timeout 5 wsl.exe -l --running -q) </dev/null 2>/dev/null)
  else
    lista=$(timeout 5 "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" 'wsl.exe -l --running -q' </dev/null 2>/dev/null)
  fi
  printf '%s' "$lista" | tr -d '\0\r' | awk -v d="$distro" '
    $0 == d { e = $0 }
    index($0, d) == 1 && !p { p = $0 }
    END { print e ? e : p }'
}

salida=""
if [ "$sistema" = "linux" ] || [ "$ambito" = "linux" ]; then
  [ "$sistema" = "linux" ] || fallo "$equipo es Windows; usa ambito windows o wsl" "ambito"
  if [ "$ssh" = "local" ]; then
    salida=$(timeout "$LIMITE_LOCAL" python3 "$PROCESOS_PY" linux </dev/null 2>/dev/null)
  else
    salida=$(timeout "$LIMITE_LOCAL" "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" 'python3 - linux' <"$PROCESOS_PY" 2>/dev/null)
  fi
elif [ "$ambito" = "windows" ]; then
  if [ "$ssh" = "local" ]; then
    salida=$((cd /mnt/c 2>/dev/null || true; timeout "$LIMITE_LOCAL" "$PS_EXE" -NoProfile -NonInteractive -Command "$(comando_ps)") </dev/null 2>/dev/null)
  else
    salida=$(timeout "$LIMITE_LOCAL" "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" "powershell -NoProfile -NonInteractive -Command \"$(comando_ps)\"" </dev/null 2>/dev/null)
  fi
else
  # ambito=wsl: nunca despertar una distro parada ni mezclar el /proc local con otra distro.
  if [ "$ssh" = "local" ]; then
    actual_wsl=${WSL_DISTRO_NAME:-}
    if [ -n "$actual_wsl" ] && { [ "$actual_wsl" = "$distro" ] || [[ "$actual_wsl" == "$distro"* ]]; }; then
      salida=$(timeout "$LIMITE_LOCAL" python3 "$PROCESOS_PY" wsl "$actual_wsl" </dev/null 2>/dev/null)
    else
      activa=$(resolver_wsl_activa)
      activa=${activa//[^A-Za-z0-9._-]/}
      [ -n "$activa" ] || fallo "La distribucion WSL '$distro' de $equipo esta apagada" "wsl_apagado"
      if [ -n "$actual_wsl" ] && [ "$activa" = "$actual_wsl" ]; then
        salida=$(timeout "$LIMITE_LOCAL" python3 "$PROCESOS_PY" wsl "$activa" </dev/null 2>/dev/null)
      else
        salida=$((cd /mnt/c 2>/dev/null || true; timeout "$LIMITE_LOCAL" wsl.exe -d "$activa" --exec python3 - wsl "$activa") <"$PROCESOS_PY" 2>/dev/null)
      fi
    fi
  else
    activa=$(resolver_wsl_activa)
    activa=${activa//[^A-Za-z0-9._-]/}
    [ -n "$activa" ] || fallo "La distribucion WSL de $equipo esta apagada" "wsl_apagado"
    salida=$(timeout "$LIMITE_LOCAL" "$SSH_BIN" "${SSH_OPTS[@]}" "$ssh" "wsl.exe -d $activa --exec python3 - wsl $activa" <"$PROCESOS_PY" 2>/dev/null)
  fi
fi

linea=$(printf '%s\n' "$salida" | tr -d '\r' | grep -a '^{' | tail -1)
if [ -n "$linea" ] && jq -e 'type == "object" and .ok == true and (.procesos | type) == "array"' >/dev/null 2>&1 <<<"$linea"; then
  jq -c --arg eq "$equipo" '. + {equipo: $eq}' <<<"$linea"
elif [ -n "$linea" ] && jq -e 'type == "object" and .ok == false and (.error | type) == "string"' >/dev/null 2>&1 <<<"$linea"; then
  printf '%s\n' "$linea"
  exit 1
else
  fallo "$equipo no devolvio la lista de procesos a tiempo" "timeout"
fi
