#!/usr/bin/env bash
# Agent Fleet Monitor - recolector. Se ejecuta en el Ubuntu principal (lo lanza
# la utilidad de la bandeja de Windows cada 60 s) y escribe en stdout UN JSON con
# el estado de todos los equipos de equipos.json:
#   - Tailscale (vista de este equipo), si esta instalado: conectado, IP,
#     conexion directa / rele. Es OPCIONAL: sin Tailscale se intenta el SSH de
#     cada equipo igualmente (uso por LAN).
#   - Linux nativo (recursos-linux.py) en los equipos con "sistema": "linux".
#   - Windows de cada equipo (recursos.ps1): CPU, RAM, GPU, disco, red, temperaturas, nodo de
#     salida, si su distro de WSL esta en marcha.
#   - Ubuntu de cada equipo (cuota.sh), SOLO si ya esta en marcha (no se
#     despierta WSL): cuentas, cuotas y sesiones de Claude y Codex.
# Las cuotas se unen por CUENTA (correo sin distinguir mayusculas): cada equipo
# muestra el dato mas reciente de su cuenta, venga de el o de otro equipo que
# la comparta. Si un Ubuntu esta apagado o el equipo esta desconectado se
# reutiliza su ultima lectura (con su hora), para que no pierda sus cuentas.
#
# Presupuesto de tiempo: todo el recolector termina en < 70 s (los clientes
# cortan a 85 s en consulta.py y a 90 s en la bandeja).
#
# Variables opcionales (pruebas o instalaciones distintas):
#   PANEL_EQUIPOS, PANEL_STATE, PANEL_TS_EXE, PANEL_PS_EXE, PANEL_SSH,
#   PANEL_CUOTA_SH, PANEL_PRESUPUESTO (segundos para las sondas, por defecto 55).

set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
EQUIPOS="${PANEL_EQUIPOS:-$DIR/equipos.json}"
STATE="${PANEL_STATE:-$HOME/.cache/panel-equipos}"
TS_EXE="${PANEL_TS_EXE:-/mnt/c/Program Files/Tailscale/tailscale.exe}"
PS_EXE="${PANEL_PS_EXE:-/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe}"
SSH_BIN="${PANEL_SSH:-ssh}"
CUOTA_SH="${PANEL_CUOTA_SH:-$DIR/cuota.sh}"
RECURSOS_PS1="$DIR/recursos.ps1"
COLGADOS_PS1="$DIR/colgados.ps1"
mkdir -p "$STATE"
TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
NOW=$(date +%s)
LIMITE=$((NOW + ${PANEL_PRESUPUESTO:-55}))
SSH_OPTS=(-o BatchMode=yes -o ConnectTimeout=6 -o ServerAliveInterval=5 -o ServerAliveCountMax=3)
# La sonda de Windows viaja comprimida (gzip + base64) dentro de -Command con
# stdin vacio (</dev/null): cabe bajo el limite de 8191 caracteres de cmd.exe
# y evita el bloqueo del pipe stdin (~4 KB) de OpenSSH para Windows 9.5p2
# (que colgaba ~50 % de sondas remotas y la fuga del 13-14/12/2026).
# Un vigilante en otro runspace mata el proceso a los 22 s (antes del timeout local
# de 25 s) pase lo que pase, y al terminar se cierra directo con Kill().
PS_WATCHDOG_S=22

consulta=
[ "${1:-}" != --consulta ] || consulta=--consulta

# Segundos que se pueden gastar en un paso: como mucho $1 y nunca pasado el limite global.
restante() {
  local r=$((LIMITE - $(date +%s)))
  [ "$r" -gt "$1" ] && r=$1
  [ "$r" -lt 1 ] && r=1
  echo "$r"
}

# Un fichero de sonda solo vale si es UN objeto JSON con contenido ({} o null no).
objeto_valido() {
  [ -s "$1" ] && jq -e 'type == "object" and length > 0' "$1" >/dev/null 2>&1
}

# Desde /mnt/c para que los .exe de Windows no se quejen de la ruta UNC.
en_windows() { (cd /mnt/c 2>/dev/null || true; "$@"); }

leer_tailscale() {  # leer_tailscale <destino> <segundos>
  if [ -e "$TS_EXE" ]; then
    en_windows timeout "$2" "$TS_EXE" status --json >"$1" 2>/dev/null || :
  fi
  objeto_valido "$1" || echo '{}' >"$1"
}

# 1) Tailscale, visto desde este equipo. Cada equipo se busca por HostName o
#    por el nombre DNS del tailnet (en Android el HostName es el modelo).
leer_tailscale "$TMP/ts.json" 8

# Lista de equipos: un registro por linea con separador \x1f (no colapsa campos
# vacios, al contrario que IFS=$'\t'). Campos: indice, nombre, tailscale, ssh, distro,
# midiendo (patron de pgrep -f), pendientes (ruta del Markdown en su Ubuntu), temp_zona
# (zona termica ACPI comprobada a mano como temperatura del procesador de ese equipo) y
# sistema («linux» si el equipo remoto es Linux nativo; por defecto, windows).
# equipos.json es una lista de equipos o un objeto {"equipos": [...], "pendientes": {...}};
# los pendientes de nivel superior dicen en que equipo esta el fichero.
jq -r '(if type == "array" then {equipos: .} else . end) as $c
       | ($c.pendientes // null) as $pg
       | $c.equipos[]
       | . as $q
       | [.nombre, (.tailscale // ""), (.ssh // "null"), (.distro // "Ubuntu"), (.midiendo // ""),
          ((.pendientes // null) | if type == "object" then (.archivo // "") elif type == "string" then .
           elif ($pg | type) == "object" and ($pg.equipo // null) == $q.nombre then ($pg.archivo // "") else "" end),
          (.temp_zona // ""), (.sistema // "windows")]
       | map(tostring | gsub("[\u001f\n\r]"; " ")) | join("\u001f")' "$EQUIPOS" \
  | awk '{ printf "%d%c%s\n", NR, 31, $0 }' >"$TMP/lista"

# Estado de Tailscale de un equipo: propio, online, offline o desconocido
# (sin Tailscale o sin ese peer: entonces se intenta igualmente por SSH).
estado_tailscale() {
  [ -n "$1" ] || { echo desconocido; return; }
  jq -r --arg t "$1" '
    def es: (.HostName // "") == $t or (((.DNSName // "") | split(".")[0]) == $t);
    if (.Self // {} | es) then "propio"
    else ([.Peer // {} | .[]? | select(es)] | first) as $p
      | if $p == null then "desconocido" elif ($p.Online // false) then "online" else "offline" end
    end' "$TMP/ts.json" 2>/dev/null || echo desconocido
}

hash_equipo() {
  printf '%s' "$1" | sha256sum | cut -c1-12
}

guardar_o_restaurar() {  # <prefijo tmp> <nombre saneado> <nombre real> <slug unico: 1|0>
  local f=$1 safe=$2 nombre=$3 unico=$4 h copia dir="$STATE/v2"
  h=$(hash_equipo "$nombre")
  local cache="$dir/ubuntu-$safe-$h.json" antiguo="$STATE/ubuntu-$safe.json"
  mkdir -p "$dir"
  if objeto_valido "$f.ubu"; then
    touch "$f.fresco"
    if copia=$(mktemp "$dir/ubuntu-$safe-$h.XXXXXXXX"); then
      cp "$f.ubu" "$copia" && mv -f "$copia" "$cache"
      rm -f "$copia"
    fi
  elif objeto_valido "$cache"; then
    cp "$cache" "$f.ubu"
  elif [ "$unico" = "1" ] && objeto_valido "$antiguo"; then
    # Migracion segura desde la cache v1 solo si el slug no colisiona con otro equipo.
    cp "$antiguo" "$f.ubu"
    if copia=$(mktemp "$dir/ubuntu-$safe-$h.XXXXXXXX"); then
      cp -p "$antiguo" "$copia" && mv -f "$copia" "$cache"
      rm -f "$copia"
    fi
  else
    : >"$f.ubu"
  fi
}

# Sonda de Windows comprimida en gzip + base64 sin comentarios ni lineas en blanco
# (sin caracteres especiales para cmd.exe: ni %, ni !, ni comillas dobles).
comando_ps() {
  local b64
  b64=$( (printf "\$Distro = '%s'\n\$ZonaTemp = '%s'\n" "$1" "${2:-}"; cat "$COLGADOS_PS1" "$RECURSOS_PS1") \
    | sed '/^[[:space:]]*#/d; /^[[:space:]]*$/d' | gzip -9 | base64 -w0 )
  printf "\$w=[PowerShell]::Create().AddScript('Start-Sleep -Seconds %d;[Diagnostics.Process]::GetCurrentProcess().Kill()');\$null=\$w.BeginInvoke();\$m=[IO.MemoryStream]::new([Convert]::FromBase64String('%s'));\$g=[IO.Compression.GZipStream]::new(\$m,[IO.Compression.CompressionMode]::Decompress);\$s=[IO.StreamReader]::new(\$g).ReadToEnd();Invoke-Expression \$s;[Console]::Out.Flush();[Diagnostics.Process]::GetCurrentProcess().Kill()" "$PS_WATCHDOG_S" "$b64"
}

# cuota.sh remoto (bash -s) con su configuracion como variables previas: viajan por stdin,
# asi un patron o una ruta con espacios o comillas no pasa por la linea de ordenes de Windows.
script_cuota() {  # <midiendo> <pendientes>
  [ -z "$1" ] || printf 'PANEL_MIDIENDO=%q\n' "$1"
  [ -z "$2" ] || printf 'PANEL_PENDIENTES=%q\n' "$2"
  cat "$CUOTA_SH"
}

# 2) Cada equipo en paralelo.
sonda() {  # sonda <prefijo tmp> <ssh|local> <distro> <midiendo> <pendientes> <zona termica> <sistema>
  local f=$1 h=$2 distro=$3 mide=$4 pend=$5 zona=$6 sistema=$7
  touch "$f.intentado"
  # Linux nativo. Leer recursos y sesiones por SSH directamente, sin PowerShell ni WSL.
  # Si falla la sonda de recursos se intenta cuota.sh igualmente (como el respaldo de Windows).
  if [ "$sistema" = linux ] && [ "$h" != local ]; then
    timeout "$(restante 12)" "$SSH_BIN" "${SSH_OPTS[@]}" "$h" 'python3 -' <"$DIR/recursos-linux.py" 2>/dev/null \
      | grep '^{' | tail -1 >"$f.res"
    script_cuota "$mide" "$pend" | timeout "$(restante 25)" "$SSH_BIN" "${SSH_OPTS[@]}" "$h" "bash -s -- $consulta" 2>/dev/null \
      | grep '^{' | tail -1 >"$f.ubu"
  elif [ "$h" = "local" ]; then
    en_windows timeout "$(restante 25)" "$PS_EXE" -NoProfile -NonInteractive -Command "$(comando_ps "$distro" "$zona")" </dev/null 2>/dev/null \
      | tr -d '\r' | grep '^{' | tail -1 >"$f.res"
    PANEL_MIDIENDO=$mide PANEL_PENDIENTES=$pend \
      timeout "$(restante 25)" bash "$CUOTA_SH" ${consulta:+"$consulta"} 2>/dev/null | grep '^{' | tail -1 >"$f.ubu"
  else
    timeout "$(restante 25)" "$SSH_BIN" "${SSH_OPTS[@]}" "$h" "powershell -NoProfile -NonInteractive -Command \"$(comando_ps "$distro" "$zona")\"" </dev/null 2>/dev/null \
      | tr -d '\r' | grep '^{' | tail -1 >"$f.res"
    local activa=""
    if objeto_valido "$f.res"; then
      if [ "$(jq -r '.ubuntu' "$f.res" 2>/dev/null)" = "true" ]; then
        # La sonda dice que distro esta en marcha (puede ser una variante de la configurada).
        activa=$(jq -r '.distro_activa // empty' "$f.res" 2>/dev/null)
        [ -n "$activa" ] || activa=$distro
      fi
    else
      # PowerShell fallo o agoto el tiempo: consultamos por SSH sin PowerShell si WSL ya esta
      # en marcha (wsl.exe -l --running -q nunca despierta una distro parada).
      activa=$(timeout "$(restante 6)" "$SSH_BIN" "${SSH_OPTS[@]}" "$h" 'wsl.exe -l --running -q' </dev/null 2>/dev/null \
        | tr -d '\0\r' | awk -v d="$distro" '$0 == d { e = $0 } index($0, d) == 1 && !p { p = $0 } END { print e ? e : p }')
    fi
    activa=${activa//[^A-Za-z0-9._-]/}
    if [ -n "$activa" ]; then
      script_cuota "$mide" "$pend" | timeout "$(restante 25)" "$SSH_BIN" "${SSH_OPTS[@]}" "$h" "wsl.exe -d $activa --exec bash -s -- $consulta" 2>/dev/null \
        | tr -d '\r' | grep '^{' | tail -1 >"$f.ubu"
    fi
  fi
  objeto_valido "$f.res" || : >"$f.res"
}

declare -A _slug_count=()
while IFS=$'\x1f' read -r _ nombre _ _ _ _ _ _ _; do
  s=${nombre//[^A-Za-z0-9_-]/_}
  _slug_count[$s]=$(( ${_slug_count[$s]:-0} + 1 ))
done <"$TMP/lista"

pids=()
while IFS=$'\x1f' read -r i nombre tsname ssh distro mide pend zona sistema; do
  safe=${nombre//[^A-Za-z0-9_-]/_}
  unico=0; [ "${_slug_count[$safe]:-0}" -eq 1 ] && unico=1
  distro=${distro//[^A-Za-z0-9._-]/}
  zona=${zona//[^A-Za-z0-9_]/}
  [ -n "$distro" ] || distro=Ubuntu
  f="$TMP/$i"
  : >"$f.res"; : >"$f.ubu"
  if [ "$ssh" = "null" ]; then
    continue  # sin acceso: solo red
  fi
  red=$(estado_tailscale "$tsname")
  if [ "$red" = "offline" ] && [ "$ssh" != "local" ]; then
    # Desconectado segun Tailscale: no se intenta, pero conserva su ultima lectura.
    guardar_o_restaurar "$f" "$safe" "$nombre" "$unico"
    continue
  fi
  { sonda "$f" "$ssh" "$distro" "$mide" "$pend" "$zona" "$sistema"; guardar_o_restaurar "$f" "$safe" "$nombre" "$unico"; } & pids+=($!)
done <"$TMP/lista"
for p in "${pids[@]}"; do wait "$p"; done

# Tras hablar con los equipos, Tailscale ya sabe si la conexion es directa o
# por rele: se vuelve a leer para ese detalle (solo si queda tiempo).
if [ $((LIMITE + 8 - $(date +%s))) -ge 5 ]; then
  leer_tailscale "$TMP/ts2.json" "$(restante 5)"
  [ "$(jq 'length' "$TMP/ts2.json" 2>/dev/null)" != "0" ] && mv "$TMP/ts2.json" "$TMP/ts.json"
fi

# 3) Union: un objeto por equipo + cuotas resueltas por cuenta.
{
  printf '{"now":%s,"equipos":[' "$NOW"
  first=1
  while IFS=$'\x1f' read -r i nombre tsname ssh distro _ pend _ sistema; do
    f="$TMP/$i"
    # Por fichero y no como argumento: la lectura de Ubuntu puede ser grande (pendientes).
    [ -s "$f.res" ] || echo null >"$f.res"
    [ -s "$f.ubu" ] || echo null >"$f.ubu"
    fresco=false; [ ! -f "$f.fresco" ] || fresco=true
    if [ "$(head -c 1 "$f.res")" = "{" ]; then sonda=ok
    elif [ -f "$f.intentado" ]; then sonda=fallo
    else sonda=omitida; fi
    [ -z "$first" ] && printf ','; first=""
    jq -n -c --arg n "$nombre" --arg t "$tsname" --arg s "$ssh" --arg d "${distro:-Ubuntu}" --arg sonda "$sonda" --arg sis "${sistema:-windows}" \
      --slurpfile resl "$f.res" --slurpfile ubul "$f.ubu" --argjson fresco "$fresco" --slurpfile ts "$TMP/ts.json" \
      --arg pend "$pend" '
      ($resl[0] // null) as $res | (($ubul[0] // null) | if type == "object" and $pend == "" then del(.pendientes) else . end) as $ubu
      | ($ts[0] // {}) as $T
      | def es: $t != "" and ((.HostName // "") == $t or (((.DNSName // "") | split(".")[0]) == $t));
        (if ($T.Self // {} | es) then ($T.Self + {propio: true})
         else ([$T.Peer // {} | .[]? | select(es)] | first // null) end) as $p
      | {nombre: $n, acceso: (if $s == "null" then "sin acceso" elif $s == "local" then "local" else "ssh" end),
         ssh_alias: (if $s == "null" or $s == "local" then null else $s end),
         sistema: $sis,
         distro: $d, sonda: $sonda,
         tailscale: (if $p == null then null else
           {online: ($p.online // $p.Online // false), propio: ($p.propio // false),
            ip: ($p.TailscaleIPs[0] // null), direccion: ($p.CurAddr // ""), rele: ($p.Relay // ""),
            visto: ($p.LastSeen // null)} end),
         recursos: $res, ubuntu: $ubu, fresco: $fresco}'
  done <"$TMP/lista"
  printf ']}'
} | jq -c '
  .now as $now
  # Fecha ISO (Z, +02:00, -05:00, con o sin fraccion) o epoch (s o ms) -> epoch en s.
  | def iso:
      if . == null then null
      elif type == "number" then (if . > 100000000000 then (. / 1000 | floor) else . end)
      elif type == "string" then
        ((capture("^(?<b>[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(\\.[0-9]+)?(?<z>Z|[+-][0-9]{2}:?[0-9]{2})?$")) // null) as $m
        | if $m == null then null else
            (($m.b + "Z") | fromdateiso8601) as $t
            | ($m.z // "Z") as $z
            | if $z == "Z" then $t else
                ($z[1:] | gsub(":"; "")) as $hm
                | (($hm[0:2] | tonumber) * 3600 + ($hm[2:4] | tonumber) * 60) as $off
                | if ($z | startswith("-")) then $t + $off else $t - $off end
              end
          end
      else null end;
    # Reinicio previsto ya pasado: se CONSERVAN el porcentaje y la fecha originales
    # y se marca; el cliente decide como mostrarlo (pendiente de lectura nueva).
    def resolve: if . == null then null
                 elif (.reset != null and .reset <= $now) then . + {reinicio_cumplido: true}
                 else . end;
    # La lectura mas reciente; se descartan horas en el futuro (relojes desfasados).
    def freshest: map(select(. != null and .pct != null and .at != null and .at <= $now + 300)) | max_by(.at) // null;
    def correo: if type == "string" then (gsub("^\\s+|\\s+$"; "") | if length > 0 then ascii_downcase else null end) else null end;
    .equipos as $E
  # Candidatos de Claude por cuenta (vivo de la barra y copia de /usage).
  | ([ $E[] | .ubuntu // empty | .claude as $c | select(($c.email | correo) != null)
       | ($c.email | correo) as $mail
       | (($c.vivo.cuenta // null | correo) == $mail) as $vivoOk
       | {email: $mail,
          semanal: [ (if $vivoOk and $c.vivo.semanal != null
                      then {pct: $c.vivo.semanal.usado, reset: ($c.vivo.semanal.reinicio | iso), at: ($c.vivo.observado | iso), fuente: "vivo"} else null end),
                     (if ($c.copia.ok // false) and $c.copia.semanal != null
                      then {pct: $c.copia.semanal.pct, reset: ($c.copia.semanal.reset | iso), at: ($c.copia.at | iso), fuente: "copia"} else null end) ],
          cinco:   [ (if $vivoOk and $c.vivo.cinco_horas != null
                      then {pct: $c.vivo.cinco_horas.usado, reset: ($c.vivo.cinco_horas.reinicio | iso), at: ($c.vivo.observado | iso), fuente: "vivo"} else null end),
                     (if ($c.copia.ok // false) and $c.copia.cinco != null
                      then {pct: $c.copia.cinco.pct, reset: ($c.copia.cinco.reset | iso), at: ($c.copia.at | iso), fuente: "copia"} else null end) ],
          modelos: (if ($c.copia.ok // false) then [ $c.copia.modelos[]? | {nombre, pct, reset: (.reset | iso), at: ($c.copia.at | iso)} ] else [] end)} ]
     | group_by(.email)
     | map({key: .[0].email, value: {
         semanal: ([.[].semanal[]] | freshest | resolve),
         cinco:   ([.[].cinco[]] | freshest | resolve),
         modelos: ([.[].modelos[]] | group_by(.nombre) | map(freshest | resolve) | map(select(. != null)))}})
     | from_entries) as $CL
  # Codex por cuenta (semanal y 5 h). La semanal solo si su ventana dura mas de
  # 5 h (cachés antiguas podian traer la de 5 h duplicada como semanal).
  # Si un equipo tiene cuota local pero sin correo (auth.json sin id_token), se
  # conserva normalizada y sin fusionar con otros equipos.
  | def cx_semanal($c):
      if ($c | type) == "object" and (($c.ventana_min // 10080) == 10080) and $c.pct != null
      then ($c | del(.cinco, .alcanzado, .plan) | .reset |= iso | .at |= iso) + {fuente: "registro"}
      else null end;
    def cx_cinco($c):
      if ($c.cinco | type) == "object"
      then ($c.cinco | .reset |= iso | .at |= iso) + {fuente: "registro"}
      else null end;
    ([ $E[] | .ubuntu // empty | .codex as $x | select(($x.email | correo) != null and ($x.cuota | type) == "object")
       | {email: ($x.email | correo),
          semanal: cx_semanal($x.cuota),
          cinco: cx_cinco($x.cuota)} ]
     | group_by(.email)
     | map({key: .[0].email, value: {
         semanal: ([.[].semanal] | freshest | resolve),
         cinco:   ([.[].cinco]   | freshest | resolve)}})
     | from_entries) as $CX
  | {generado: $now,
     equipos: [ $E[] | . as $e
       | {nombre, acceso, ssh_alias, sistema, distro, sonda, tailscale, recursos,
          ubuntu_activo: (if (.recursos | type) == "object" and (.recursos | has("ubuntu")) then .recursos.ubuntu else null end),
          lectura: (.ubuntu.leido // null),
          lectura_actual: .fresco,
          tokens_codex_hoy: (.ubuntu.tokens_codex_hoy // null),
          tmux: (.ubuntu.tmux // null),
          midiendo: (if .fresco then .ubuntu.midiendo else null end),
          pendientes: (.ubuntu.pendientes // null),
          sesiones: (.ubuntu.sesiones // null),
          antigravity: (.ubuntu.antigravity // null),
          claude: (if (.ubuntu.claude.email | correo) == null then null else
                   {email: (.ubuntu.claude.email | gsub("^\\s+|\\s+$"; "")), plan: .ubuntu.claude.plan} + ($CL[.ubuntu.claude.email | correo] // {}) end),
          codex:  (if (.ubuntu.codex.email | correo) != null then
                   {email: (.ubuntu.codex.email | gsub("^\\s+|\\s+$"; "")), plan: .ubuntu.codex.plan} + ($CX[.ubuntu.codex.email | correo] // {semanal: null, cinco: null})
                   elif (.ubuntu.codex.cuota | type) == "object" then
                   {email: null, plan: (.ubuntu.codex.plan // null),
                    semanal: ([cx_semanal(.ubuntu.codex.cuota)] | freshest | resolve),
                    cinco:   ([cx_cinco(.ubuntu.codex.cuota)]   | freshest | resolve)}
                   else null end)} ]}'
