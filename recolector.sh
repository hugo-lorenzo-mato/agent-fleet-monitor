#!/usr/bin/env bash
# Agent Fleet Monitor - recolector. Se ejecuta en el Ubuntu principal (lo lanza
# la utilidad de la bandeja de Windows cada 60 s) y escribe en stdout UN JSON con
# el estado de todos los equipos de equipos.json:
#   - Tailscale (vista de este equipo): conectado, IP, conexion directa / rele.
#   - Windows de cada equipo (recursos.ps1): CPU, RAM, GPU, disco, red, nodo de salida,
#     si su Ubuntu esta en marcha.
#   - Ubuntu de cada equipo (cuota.sh), SOLO si ya esta en marcha (no se
#     despierta WSL): cuentas, cuotas y sesiones de Claude y Codex.
# Las cuotas se unen por CUENTA: cada equipo muestra el dato mas reciente de
# su cuenta, venga de el o de otro equipo que la comparta.
# Si un Ubuntu esta apagado se reutiliza su ultima lectura (con su hora).

set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
STATE="$HOME/.cache/panel-equipos"
mkdir -p "$STATE"
TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
NOW=$(date +%s)
TS_EXE="/mnt/c/Program Files/Tailscale/tailscale.exe"
PS_EXE="/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"
SSH_OPTS=(-o BatchMode=yes -o ConnectTimeout=8 -o ServerAliveInterval=5 -o ServerAliveCountMax=2)
# La sonda va por stdin: como -EncodedCommand superaria el limite de ~8 KB de
# la linea de ordenes de Windows. Solo se codifica este arranque minimo.
PS_BOOT=$(printf '%s' '$s=[Console]::In.ReadToEnd(); Invoke-Expression $s' | iconv -t UTF-16LE | base64 -w0)

# 1) Tailscale, visto desde este equipo. Cada equipo se busca por HostName o
#    por el nombre DNS del tailnet (en Android el HostName es el modelo).
(cd /mnt/c && timeout 15 "$TS_EXE" status --json 2>/dev/null) >"$TMP/ts.json" || echo '{}' >"$TMP/ts.json"
jq empty "$TMP/ts.json" 2>/dev/null || echo '{}' >"$TMP/ts.json"

# 2) Cada equipo en paralelo.
consulta=
[ "${1:-}" != --consulta ] || consulta=--consulta
sonda() {  # sonda <nombre> <ssh|local>
  local n=$1 h=$2 f="$TMP/$1" copia
  if [ "$h" = "local" ]; then
    (cd /mnt/c && timeout 30 "$PS_EXE" -NoProfile -NonInteractive -EncodedCommand "$PS_BOOT" <"$DIR/recursos.ps1" 2>/dev/null) | tr -d '\r' | grep '^{' | tail -1 >"$f.res"
    timeout 30 bash "$DIR/cuota.sh" "$consulta" >"$f.ubu" 2>/dev/null
  else
    timeout 35 ssh "${SSH_OPTS[@]}" "$h" "powershell -NoProfile -NonInteractive -EncodedCommand $PS_BOOT" <"$DIR/recursos.ps1" 2>/dev/null \
      | tr -d '\r' | grep '^{' | tail -1 >"$f.res"
    if [ "$(jq -r '.ubuntu' "$f.res" 2>/dev/null)" = "true" ]; then
      timeout 35 ssh "${SSH_OPTS[@]}" "$h" "wsl.exe -d Ubuntu --exec bash -s -- $consulta" <"$DIR/cuota.sh" 2>/dev/null \
        | tr -d '\r' | grep '^{' | tail -1 >"$f.ubu"
    fi
  fi
  # Ultima lectura de Ubuntu buena: se guarda; si no hay nueva, se reutiliza.
  local safe=${n//[^A-Za-z0-9_-]/_}
  if [ -s "$f.ubu" ] && jq empty "$f.ubu" 2>/dev/null; then
    touch "$f.fresco"
    if copia=$(mktemp "$STATE/ubuntu-$safe.XXXXXXXX"); then
      cp "$f.ubu" "$copia" && mv -f "$copia" "$STATE/ubuntu-$safe.json"
      rm -f "$copia"
    fi
  elif [ -s "$STATE/ubuntu-$safe.json" ]; then
    cp "$STATE/ubuntu-$safe.json" "$f.ubu"
  fi
  jq empty "$f.res" 2>/dev/null || : >"$f.res"
}

pids=()
while IFS=$'\t' read -r nombre tsname ssh; do
  [ "$ssh" = "null" ] && continue
  # Solo se intenta si Tailscale lo ve conectado (o es este equipo).
  online=$(jq -r --arg t "$tsname" '
    if ((.Self.HostName // "") == $t or ((.Self.DNSName // "") | split(".")[0]) == $t) then "true"
    else ([.Peer[]? | select(.HostName == $t or ((.DNSName // "") | split(".")[0]) == $t) | .Online] | first // false | tostring) end' "$TMP/ts.json")
  [ "$online" = "true" ] || [ "$ssh" = "local" ] || continue
  sonda "$nombre" "$ssh" & pids+=($!)
done < <(jq -r '.[] | [.nombre, .tailscale, (.ssh // "null")] | @tsv' "$DIR/equipos.json")
for p in "${pids[@]}"; do wait "$p"; done

# Tras hablar con los equipos, Tailscale ya sabe si la conexion es directa o
# por rele: se vuelve a leer para ese detalle.
(cd /mnt/c && timeout 15 "$TS_EXE" status --json 2>/dev/null) >"$TMP/ts2.json"
jq empty "$TMP/ts2.json" 2>/dev/null && [ -s "$TMP/ts2.json" ] && mv "$TMP/ts2.json" "$TMP/ts.json"

# 3) Union: un objeto por equipo + cuotas resueltas por cuenta.
{
  printf '{"now":%s,"equipos":[' "$NOW"
  first=1
  while IFS=$'\t' read -r nombre tsname ssh; do
    f="$TMP/$nombre"
    res=$(cat "$f.res" 2>/dev/null); [ -n "$res" ] || res=null
    ubu=$(cat "$f.ubu" 2>/dev/null); [ -n "$ubu" ] || ubu=null
    fresco=false; [ ! -f "$f.fresco" ] || fresco=true
    [ -z "$first" ] && printf ','; first=""
    jq -n -c --arg n "$nombre" --arg t "$tsname" --arg s "$ssh" \
      --argjson res "$res" --argjson ubu "$ubu" --argjson fresco "$fresco" --slurpfile ts "$TMP/ts.json" '
      ($ts[0] // {}) as $T
      | (if (($T.Self.HostName // "") == $t or (($T.Self.DNSName // "") | split(".")[0]) == $t) then ($T.Self + {propio: true})
         else ([$T.Peer[]? | select(.HostName == $t or ((.DNSName // "") | split(".")[0]) == $t)] | first // null) end) as $p
      | {nombre: $n, acceso: (if $s == "null" then "sin acceso" elif $s == "local" then "local" else "ssh" end),
         ssh_alias: (if $s == "null" or $s == "local" then null else $s end),
         tailscale: (if $p == null then null else
           {online: ($p.online // $p.Online // false), propio: ($p.propio // false),
            ip: ($p.TailscaleIPs[0] // null), direccion: ($p.CurAddr // ""), rele: ($p.Relay // ""),
            visto: ($p.LastSeen // null)} end),
         recursos: $res, ubuntu: $ubu, fresco: $fresco}'
  done < <(jq -r '.[] | [.nombre, .tailscale, (.ssh // "null")] | @tsv' "$DIR/equipos.json")
  printf ']}'
} | jq -c '
  .now as $now
  | def iso: if . == null then null elif type == "number" then .
             else (sub("\\.[0-9]+"; "") | sub("\\+00:00$"; "Z") | try fromdateiso8601 catch null) end;
    def resolve: if . == null then null
                 elif (.reset != null and .reset <= $now) then . + {pct: 0, reset: null, reiniciado: true}
                 else . end;
    def freshest: map(select(. != null and .pct != null and .at != null)) | max_by(.at) // null;
    .equipos as $E
  # Candidatos de Claude por cuenta (vivo de la barra y copia de /usage).
  | ([ $E[] | .ubuntu // empty | .claude as $c | select($c.email != null)
       | {email: $c.email,
          semanal: [ (if ($c.vivo.cuenta // null) == $c.email and $c.vivo.semanal != null
                      then {pct: $c.vivo.semanal.usado, reset: $c.vivo.semanal.reinicio, at: $c.vivo.observado, fuente: "vivo"} else null end),
                     (if ($c.copia.ok // false) and $c.copia.semanal != null
                      then {pct: $c.copia.semanal.pct, reset: ($c.copia.semanal.reset | iso), at: $c.copia.at, fuente: "copia"} else null end) ],
          cinco:   [ (if ($c.vivo.cuenta // null) == $c.email and $c.vivo.cinco_horas != null
                      then {pct: $c.vivo.cinco_horas.usado, reset: $c.vivo.cinco_horas.reinicio, at: $c.vivo.observado, fuente: "vivo"} else null end),
                     (if ($c.copia.ok // false) and $c.copia.cinco != null
                      then {pct: $c.copia.cinco.pct, reset: ($c.copia.cinco.reset | iso), at: $c.copia.at, fuente: "copia"} else null end) ],
          modelos: (if ($c.copia.ok // false) then [ $c.copia.modelos[]? | {nombre, pct, reset: (.reset | iso), at: $c.copia.at} ] else [] end)} ]
     | group_by(.email)
     | map({key: .[0].email, value: {
         semanal: ([.[].semanal[]] | freshest | resolve),
         cinco:   ([.[].cinco[]] | freshest | resolve),
         modelos: ([.[].modelos[]] | group_by(.nombre) | map(freshest | resolve))}})
     | from_entries) as $CL
  # Codex por cuenta (semanal y 5 h).
  | ([ $E[] | .ubuntu // empty | .codex as $x | select($x.email != null and $x.cuota != null)
       | {email: $x.email,
          semanal: ($x.cuota | del(.cinco) + {fuente: "registro"}),
          cinco: (if $x.cuota.cinco != null then ($x.cuota.cinco + {fuente: "registro"}) else null end)} ]
     | group_by(.email)
     | map({key: .[0].email, value: {
         semanal: ([.[].semanal] | freshest | resolve),
         cinco:   ([.[].cinco]   | freshest | resolve)}})
     | from_entries) as $CX
  | {generado: $now,
     equipos: [ $E[] | . as $e
       | {nombre, acceso, ssh_alias, tailscale, recursos,
          ubuntu_activo: .recursos.ubuntu,
          lectura: (.ubuntu.leido // null),
          lectura_actual: .fresco,
          tokens_codex_hoy: .ubuntu.tokens_codex_hoy,
          tmux: .ubuntu.tmux,
          sesiones: (.ubuntu.sesiones // null),
          claude: (if .ubuntu.claude.email == null then null else
                   {email: .ubuntu.claude.email, plan: .ubuntu.claude.plan} + ($CL[.ubuntu.claude.email] // {}) end),
          codex:  (if .ubuntu.codex.email == null then null else
                   {email: .ubuntu.codex.email, plan: .ubuntu.codex.plan} + ($CX[.ubuntu.codex.email] // {semanal: null, cinco: null}) end)} ]}'
