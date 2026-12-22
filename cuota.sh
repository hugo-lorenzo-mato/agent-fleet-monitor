#!/usr/bin/env bash
# Panel de equipos - sonda de Ubuntu (WSL). Se ejecuta DENTRO de cada equipo,
# en local o por SSH (bash -s), y escribe un JSON en stdout:
#   claude: cuenta, cuota en vivo guardada por la barra, copia de /usage
#   codex : cuenta y ultima cuota registrada en sus sesiones
#   sesiones abiertas de cada uno, cuantas trabajan y subagentes trabajando
# Solo lectura. No muestra ningun token: del de Codex se extraen correo y plan.

now=$(date +%s)

claude_cfg=$(jq -c '
  (.oauthAccount // {}) as $a | (.cachedUsageUtilization // null) as $u
  | {email: ($a.emailAddress // null),
     plan: ($a.planDisplayName // $a.organizationRateLimitTier // null),
     copia: (if $u == null then null else
       { at: ((($u.fetchedAtMs // 0) / 1000) | floor),
         ok: (($u.accountUuid // null) == null or ($a.accountUuid // null) == null or $u.accountUuid == $a.accountUuid),
         cinco: ($u.utilization.five_hour // null | if . == null then null else {pct: .utilization, reset: .resets_at} end),
         semanal: ($u.utilization.seven_day // null | if . == null then null else {pct: .utilization, reset: .resets_at} end),
         modelos: [ $u.utilization.limits[]? | select(.kind == "weekly_scoped")
                    | {nombre: (.scope.model.display_name // "?"), pct: (.percent // 0), reset: .resets_at} ] } end)}
' ~/.claude.json 2>/dev/null)
[ -z "$claude_cfg" ] && claude_cfg='{"email":null,"plan":null,"copia":null}'

claude_vivo=$(jq -c . ~/.cache/claude-cuota.json 2>/dev/null)
[ -z "$claude_vivo" ] && claude_vivo=null

codex_cuenta=null
codex_acc_id=""
codex_plan=""
if [ -f ~/.codex/auth.json ]; then
  IFS=$'\x1f' read -r codex_cuenta codex_acc_id codex_plan < <(jq -r '
      (try ((.tokens.id_token // "") | split(".")[1] | gsub("-";"+") | gsub("_";"/")
            | . + ("=" * ((4 - length % 4) % 4)) | @base64d | fromjson) catch {}) as $jwt
      | {email: ($jwt.email // null), plan: ($jwt["https://api.openai.com/auth"].chatgpt_plan_type // null)} as $c
      | [(if $c.email == null and $c.plan == null then "null" else ($c | tojson) end),
         (.tokens.account_id // ""),
         ($c.plan // "")] | join("\u001f")' \
      ~/.codex/auth.json 2>/dev/null)
  [ -z "$codex_cuenta" ] && codex_cuenta=null
fi

# Ultima cuota de Codex: registro de las sesiones de los ultimos 8 dias.
# Se inspeccionan hasta 20 rollouts recientes de la CUENTA ACTIVA para no
# perderla si hay subagentes sin eventos rate_limits ni mezclar cuotas al
# cambiar de cuenta:
#   1) Antes de cortar a 20 ficheros se filtra por creator_account_id en la
#      cabecera del rollout (si la cabecera lo trae y auth.json tiene account_id).
#   2) Dentro de los eventos rate_limits se filtra tambien por plan_type (si
#      auth.json informa plan y el evento trae plan_type), porque una sesion
#      reanudada tras cambiar de cuenta puede mezclar eventos de dos planes.
#   3) Cada ventana se elige POR SEPARADO y por fecha parseada: la semanal solo
#      si dura 7 d (10080 min, o > 300), la de 5 h solo si dura 300 min. Si la
#      de 5 h ya se reinicio y hay un evento posterior (p. ej. un plan sin
#      ventana de 5 h), se descarta para no arrastrar un «5h ↺» fantasma.
# Las lineas se leen una a una (fromjson?) para que una escritura a medias no
# invalide el resto del registro.
codex_rl=null
if [ -d ~/.codex/sessions ]; then
  files=()
  while IFS= read -r f; do
    [ -n "$f" ] || continue
    if [ -n "$codex_acc_id" ]; then
      cab=
      IFS= read -r -n 4096 cab <"$f" || [ -n "$cab" ] || continue
      if [[ "$cab" == *'"creator_account_id"'* ]]; then
        [[ "$cab" == *"\"creator_account_id\":\"$codex_acc_id\""* || "$cab" == *"\"creator_account_id\": \"$codex_acc_id\""* ]] || continue
      fi
    fi
    files+=("$f")
    [ "${#files[@]}" -ge 20 ] && break
  done < <(find ~/.codex/sessions -name 'rollout-*.jsonl' -mmin -11520 -printf '%T@ %p\n' 2>/dev/null \
           | sort -rn | cut -d' ' -f2-)
  if [ "${#files[@]}" -gt 0 ]; then
    codex_rl=$(grep -h '"rate_limits"' "${files[@]}" 2>/dev/null \
      | jq -R -c 'fromjson? | select(type == "object" and (.payload.rate_limits? | type) == "object")
                  | {ts: .timestamp, rl: .payload.rate_limits}' 2>/dev/null \
      | jq -s -c --arg plan "$codex_plan" --argjson now "$now" '
          def iso:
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
          def fraccion: (capture("\\.(?<f>[0-9]+)") // null) as $c | if $c == null then 0 else ("0." + $c.f | tonumber) end;
          def ventana($e): if $e == null then null else
            {at: $e.at, pct: ($e.w.used_percent // null), reset: ($e.w.resets_at // null | iso), ventana_min: ($e.w.window_minutes // null)} end;
          ($plan | ascii_downcase) as $pl
          | map(select((.rl.limit_id // "codex") == "codex")
                | select($pl == "" or .rl.plan_type == null or ((.rl.plan_type | tostring | ascii_downcase) == $pl))
                | . + {at: (.ts | iso)} | select(.at != null)
                | . + {ord: (.at + (if (.ts | type) == "string" then (.ts | fraccion) else 0 end))}) as $ev
          | [ $ev[] | . as $e | ([$e.rl.primary, $e.rl.secondary][] | select(type == "object")) | {at: $e.at, ord: $e.ord, w: .} ] as $ws
          | ($ws | map(select((.w.window_minutes // 0) == 10080 or (.w.window_minutes // 0) > 300)) | max_by(.ord)) as $sem
          | ($ws | map(select((.w.window_minutes // 0) == 300)) | max_by(.ord)) as $c5_raw
          | ($ev | max_by(.ord)) as $ult
          | (if $c5_raw != null and $ult != null and $c5_raw.ord < $ult.ord
                and (($c5_raw.w.resets_at // null | iso) as $r | $r != null and $r <= $now)
             then null else $c5_raw end) as $c5
          | if $sem == null and $c5 == null then null else
              (ventana($sem) // {at: null, pct: null, reset: null, ventana_min: null})
              + {cinco: ventana($c5),
                 alcanzado: ($ult.rl.rate_limit_reached_type // null), plan: ($ult.rl.plan_type // null)} end' 2>/dev/null)
    [ -z "$codex_rl" ] && codex_rl=null
  fi
fi

# Sesiones y subagentes VIVOS.
# Claude: ~/.claude/sessions/<pid>.json (pid, procStart, sessionId, status
# busy|idle). Cuenta solo si el proceso sigue vivo y es el mismo (procStart =
# campo 22 de /proc/<pid>/stat). Un subagente TRABAJA si su meta.json no tiene
# finished:true (al acabar cada turno pasa a true aunque siga vivo, "en espera").
# Olvidada: sesion viva que no trabaja y lleva mas de OLVIDO segundos sin actividad. Su ultima
# actividad es la mas reciente entre el arranque del proceso, el ultimo cambio de estado y la
# ultima escritura de su transcripcion. Solo se mira en procesos con mas de OLVIDO segundos.
OLVIDO=${PANEL_OLVIDO_S:-86400}
s_claude=0; c_act=0; c_ag=0; c_olv=0; c_olv_s=0
for f in "$HOME"/.claude/sessions/*.json; do
  [ -r "$f" ] || continue
  IFS=$'\t' read -r pid pst st sid stu < <(jq -r '[.pid, .procStart, .status, .sessionId, ((.statusUpdatedAt | tonumber? // 0) / 1000 | floor)] | map(tostring) | @tsv' "$f" 2>/dev/null) || continue
  [ -r "/proc/$pid/stat" ] || continue
  [ "$(sed 's/.*) //' "/proc/$pid/stat" | awk '{print $20}')" = "$pst" ] || continue
  s_claude=$((s_claude + 1)); [ "$st" = "busy" ] && c_act=$((c_act + 1))
  if [ "$st" != "busy" ]; then
    et=$(ps -o etimes= -p "$pid" 2>/dev/null | tr -dc '0-9')
    if [ "${et:-0}" -gt "$OLVIDO" ]; then
      ult=$((now - et))
      [[ "$stu" =~ ^[0-9]+$ ]] && [ "$stu" -gt "$ult" ] && ult=$stu
      tr=$(find "$HOME"/.claude/projects -maxdepth 2 -name "$sid.jsonl" -printf '%T@\n' 2>/dev/null | sort -rn | head -1)
      tr=${tr%.*}
      [[ "$tr" =~ ^[0-9]+$ ]] && [ "$tr" -gt "$ult" ] && ult=$tr
      if [ $((now - ult)) -gt "$OLVIDO" ]; then
        c_olv=$((c_olv + 1)); [ $((now - ult)) -gt "$c_olv_s" ] && c_olv_s=$((now - ult))
      fi
    fi
  fi
  for d in "$HOME"/.claude/projects/*/"$sid"/subagents; do
    [ -d "$d" ] || continue
    for m in "$d"/*.meta.json; do
      [ -r "$m" ] || continue
      jq -e '.finished == true' "$m" >/dev/null 2>&1 && continue
      j="${m%.meta.json}.jsonl"
      [ -n "$(find "$j" -mmin -30 2>/dev/null)" ] && c_ag=$((c_ag + 1))
    done
  done
done
# Codex: procesos de la CLI (sin el app-server ni los hijos de sandbox). Un hilo
# TRABAJA si su ultimo evento de turno es task_started; los subagentes son rollouts
# con source.subagent en su primera linea.
# El app-server se reconoce por su subcomando, no por la ruta: el binario autonomo de Codex vive en
# ~/.codex/packages/app-server-daemon/... y su `codex exec` tambien debe contarse.
# Los procesos hijo `codex-linux-sandbox` comparten comm=codex pero no son sesiones.
s_codex=$(ps -eo comm=,args= 2>/dev/null | awk '$1 == "codex" { if ($2 ~ /(^|\/)codex-linux-sandbox$/) next; for (i = 3; i <= NF; i++) if ($i == "app-server") next; n++ } END { print n + 0 }')
x_act=0; x_ag=0
if [ "$s_codex" -gt 0 ]; then
  s_codex_exec=$(ps -eo comm=,args= 2>/dev/null | awk '$1 == "codex" { if ($2 ~ /(^|\/)codex-linux-sandbox$/) next; ex=0; for (i = 3; i <= NF; i++) { if ($i == "app-server") next; if ($i == "exec") ex=1 } if (ex) n++ } END { print n + 0 }')
  s_codex_tui=$((s_codex - s_codex_exec)); [ "$s_codex_tui" -lt 0 ] && s_codex_tui=0
  x_act_exec=0; x_act_tui=0; x_act_otro=0
  while IFS= read -r -d '' f; do
    [ "$(tac "$f" 2>/dev/null | grep -m1 -oE '"type":"(task_started|task_complete|turn_aborted)"')" = '"type":"task_started"' ] || continue
    cab=; IFS= read -r -n 4096 cab <"$f" || [ -n "$cab" ] || continue
    tipo_orig=otro
    if [[ "$cab" == *'"originator":"codex_exec"'* || "$cab" == *'"originator": "codex_exec"'* || "$cab" == *'"source":"exec"'* || "$cab" == *'"source": "exec"'* ]]; then
      tipo_orig=exec
    elif [[ "$cab" == *'"originator":"codex-tui"'* || "$cab" == *'"originator": "codex-tui"'* || "$cab" == *'"originator":"codex_cli_rs"'* || "$cab" == *'"originator": "codex_cli_rs"'* ]]; then
      tipo_orig=tui
    fi
    if [[ "$cab" == *'"subagent"'* ]]; then
      case "$tipo_orig" in
        exec) [ "$s_codex_exec" -gt 0 ] && x_ag=$((x_ag + 1)) ;;
        tui)  [ "$s_codex_tui" -gt 0 ] && x_ag=$((x_ag + 1)) ;;
        *)    x_ag=$((x_ag + 1)) ;;
      esac
    else
      case "$tipo_orig" in
        exec) [ "$s_codex_exec" -gt 0 ] && x_act_exec=$((x_act_exec + 1)) ;;
        tui)  [ "$s_codex_tui" -gt 0 ] && x_act_tui=$((x_act_tui + 1)) ;;
        *)    x_act_otro=$((x_act_otro + 1)) ;;
      esac
    fi
  done < <(find "$HOME/.codex/sessions" -name 'rollout-*.jsonl' -mmin -30 -print0 2>/dev/null)
  [ "$x_act_exec" -gt "$s_codex_exec" ] && x_act_exec=$s_codex_exec
  [ "$x_act_tui" -gt "$s_codex_tui" ] && x_act_tui=$s_codex_tui
  x_act=$((x_act_exec + x_act_tui + x_act_otro))
  [ "$x_act" -gt "$s_codex" ] && x_act=$s_codex
fi

# Codex olvidadas. La interfaz interactiva no deja abierto su rollout, asi que cada proceso
# interactivo (ni app-server ni exec) se empareja con los rollouts interactivos de su misma
# carpeta: un rollout es del proceso de esa carpeta que arranco justo antes de crearlo. Los que
# no tienen dueno (sesiones reanudadas) o son ambiguos (otro proceso de la carpeta arranco a
# menos de 2 min de su creacion) cuentan como actividad de todos los procesos de esa carpeta:
# ante la duda, no se marca. Solo se calcula si algun proceso lleva mas de OLVIDO s, y solo con
# los 400 rollouts modificados mas recientes (y 8 s como mucho para encontrarlos).
x_olv=0; x_olv_s=0
cx_procs=$(ps -eo pid=,etimes=,comm=,args= 2>/dev/null | awk '
  $3 == "codex" { if ($4 ~ /(^|\/)codex-linux-sandbox$/) next; for (i = 5; i <= NF; i++) if ($i == "app-server" || $i == "exec") next; print $1, $2 }')
if [ -n "$cx_procs" ] && awk -v o="$OLVIDO" '$2 > o { f = 1 } END { exit !f }' <<<"$cx_procs"; then
  procs_json=$(while read -r p e; do
      c=$(readlink "/proc/$p/cwd" 2>/dev/null) || continue
      jq -n -c --argjson pid "$p" --argjson inicio "$((now - e))" --arg cwd "$c" '{pid: $pid, inicio: $inicio, cwd: $cwd}'
    done <<<"$cx_procs" | jq -s -c .)
  desde=$(jq -r --argjson o "$OLVIDO" --argjson now "$now" '[.[] | select($now - .inicio > $o) | .inicio] | min // empty' <<<"$procs_json")
  if [ -n "$desde" ]; then
    # Creacion de cada rollout: la marca UTC de su primera linea o, si falta, la hora local de su
    # nombre (con el desfase actual para pasarla a epoch).
    z=$(date +%z); off=$(( (10#${z:1:2} * 3600 + 10#${z:3:2} * 60) * (${z:0:1}1) ))
    read -r x_olv x_olv_s < <(
      timeout 8 find "$HOME/.codex/sessions" -name 'rollout-*.jsonl' -newermt "@$((desde - 60))" -printf '%T@ %p\0' 2>/dev/null \
      | sort -z -rn | head -z -n 400 \
      | while IFS= read -r -d '' linea; do
          ruta=${linea#* }; cab=
          IFS= read -r -n 4096 cab <"$ruta" || [ -n "$cab" ] || continue
          printf '%s\t%s\t%s\n' "${linea%% *}" "${ruta##*/}" "${cab//$'\t'/ }"
        done \
      | jq -R -s -r --argjson procs "$procs_json" --argjson now "$now" --argjson o "$OLVIDO" \
          --argjson off "$off" '
        def campo($k): (capture("\"" + $k + "\":\\s*\"(?<v>[^\"]*)\"") // {v: null}).v;
        [ split("\n")[] | select(length > 0) | split("\t") | select(length >= 3)
          | {m: (.[0] | tonumber? // 0 | floor), cwd: (.[2] | campo("cwd")), origen: (.[2] | campo("originator") // ""),
             ts: (((.[2] | campo("timestamp") // "") | capture("^(?<t>[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(\\.[0-9]+)?Z$") // null
                   | if . == null then null else (.t | strptime("%Y-%m-%dT%H:%M:%S") | mktime) end)
                  // ((.[1] | capture("rollout-(?<t>[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}-[0-9]{2}-[0-9]{2})") // null)
                      | if . == null then null else (.t | strptime("%Y-%m-%dT%H-%M-%S") | mktime) - $off end))}
          | select(.cwd != null and (.origen | test("exec") | not)) ] as $rs
        | [ $procs[] | select(($now - .inicio) > $o) | . as $p
            | [ $procs[] | select(.cwd == $p.cwd) ] as $misma
            | ([ $rs[] | select(.cwd == $p.cwd) | . as $r
                 | (if $r.ts == null then null else ([ $misma[] | select(.inicio <= $r.ts) ] | max_by(.inicio)) end) as $dueno
                 | ($r.ts != null and any($misma[]; ((.inicio - $r.ts) | fabs) < 120 and .pid != ($dueno.pid // -1))) as $ambiguo
                 | select((($dueno == null or $ambiguo) and $r.m >= $p.inicio) or ($dueno.pid == $p.pid)) | .m ] + [$p.inicio] | max) as $ult
            | $now - $ult | select(. > $o) ]
        | "\(length) \(max // 0)"' 2>/dev/null)
  fi
fi
x_olv=${x_olv:-0}; x_olv_s=${x_olv_s:-0}

# Sesiones de tmux en Ubuntu (y, opcionalmente, en un socket alternativo).
tmux_win=0
if [ -n "${PANEL_TMUX_ALT_SOCKET:-}" ]; then
  tmux_win=$(tmux -L "$PANEL_TMUX_ALT_SOCKET" list-sessions -F '#{session_id}' 2>/dev/null | wc -l)
fi
tmux_counts=$(jq -n -c \
  --arg ubuntu "$(tmux list-sessions -F '#{session_id}' 2>/dev/null | wc -l)" \
  --arg windows "$tmux_win" \
  '{ubuntu: ($ubuntu | tonumber), windows: ($windows | tonumber)}')

# Equipo midiendo: hay un proceso que casa con el patron configurado (pgrep -f).
midiendo=null
if [ -n "${PANEL_MIDIENDO:-}" ]; then
  if pgrep -f -- "$PANEL_MIDIENDO" >/dev/null 2>&1; then midiendo=true; else midiendo=false; fi
fi

# Pendientes de la mision: secciones «## N. Titulo» de un Markdown, con el principio de su
# primer parrafo. La app decide cuales siguen pendientes (Pendientes.EsPendiente).
pendientes=null
if [ -n "${PANEL_PENDIENTES:-}" ]; then
  pendientes=
  ruta=$PANEL_PENDIENTES
  case $ruta in "~/"*) ruta="$HOME/${ruta#\~/}" ;; esac
  if [ -r "$ruta" ] && [ -f "$ruta" ]; then
    pendientes=$(awk '
      { sub(/\r$/, "") }
      /^[ \t]*(```|~~~)/ { codigo = !codigo; next }
      codigo { next }
      /^[ \t]*<!--/ { comentario = 1 }
      comentario { if ($0 ~ /-->/) comentario = 0; next }
      /^#{1,2} / {
        if (n != "") { print n "\t" t "\t" substr(ini, 1, 200); n = "" }
        if ($0 ~ /^## [0-9]+\./) {
          s = $0; sub(/^## /, "", s); n = s; sub(/\..*$/, "", n)
          t = s; sub(/^[0-9]+\.[ \t]*/, "", t); gsub(/\t/, " ", t); ini = ""
        }
        next
      }
      n != "" && ini == "" && $0 ~ /[^ \t]/ { ini = $0; gsub(/\t/, " ", ini) }
      END { if (n != "") print n "\t" t "\t" substr(ini, 1, 200) }' "$ruta" 2>/dev/null \
      | jq -R -s -c --arg a "${ruta##*/}" --argjson m "$(stat -c %Y "$ruta" 2>/dev/null || echo null)" '
          ([split("\n")[] | select(length > 0) | split("\t")
                        | {n: (.[0] | tonumber? // null), titulo: ((.[1] // "")[0:160]), inicio: ((.[2] // "")[0:40])}
                        | select(.n != null)]) as $todas
          | {total: ($todas | length), secciones: ($todas | .[-500:])} | . + {archivo: $a, existe: true, modificado: $m}' 2>/dev/null)
  fi
  [ -n "$pendientes" ] || pendientes=$(jq -n -c --arg a "${ruta##*/}" '{archivo: $a, existe: false, modificado: null, secciones: []}')
fi

tokens_codex=null
if [ "${1:-}" = --consulta ]; then
# Cuenta los incrementos de cada registro de Codex desde la medianoche local.
# Se omiten las copias de eventos que puedan aparecer al bifurcar una sesión.
tokens_codex=$(python3 - "${CODEX_HOME:-$HOME/.codex}/sessions" 2>/dev/null <<'PY'
import datetime as dt
import json
import os
from pathlib import Path
import sys

midnight = dt.datetime.combine(dt.date.today(), dt.time()).timestamp()
count = 0
seen = set()
observed = False
for folder, _, names in os.walk(sys.argv[1]):
    for name in names:
        if not (name.startswith("rollout-") and name.endswith(".jsonl")):
            continue
        path = Path(folder, name)
        try:
            if path.stat().st_mtime < midnight:
                continue
            with path.open("rb") as log:
                previous = 0
                for line in log:
                    if b'"total_token_usage"' not in line:
                        continue
                    try:
                        event = json.loads(line)
                        if event["payload"]["type"] != "token_count":
                            continue
                        total = event["payload"]["info"]["total_token_usage"]["total_tokens"]
                        stamp = dt.datetime.fromisoformat(event["timestamp"]).timestamp()
                    except (KeyError, ValueError, TypeError):
                        continue
                    if not isinstance(total, int) or total < 0:
                        continue
                    if total == previous:
                        continue
                    delta = total - previous if total > previous else total
                    previous = total
                    if stamp >= midnight and (stamp, total) not in seen:
                        count += delta
                        seen.add((stamp, total))
                        observed = True
        except OSError:
            continue
print(count if observed else "null")
PY
)
fi

jq -n -c --argjson now "$now" --argjson cfg "$claude_cfg" --argjson vivo "$claude_vivo" \
  --argjson cx "$codex_cuenta" --argjson rl "$codex_rl" \
  --argjson sc "$s_claude" --argjson sx "$s_codex" \
  --argjson ca "$c_act" --argjson cg "$c_ag" --argjson xa "$x_act" --argjson xg "$x_ag" \
  --argjson tokens "${tokens_codex:-null}" --argjson tmux "$tmux_counts" \
  --argjson co "$c_olv" --argjson cos "$c_olv_s" --argjson xo "$x_olv" --argjson xos "$x_olv_s" \
  --argjson mid "$midiendo" --slurpfile pend <(printf '%s\n' "$pendientes") '
  {leido: $now,
   claude: ($cfg + {vivo: $vivo}),
   codex: {email: ($cx.email // null), plan: ($cx.plan // $rl.plan // null), cuota: $rl},
   tokens_codex_hoy: $tokens, tmux: $tmux, midiendo: $mid, pendientes: ($pend[0] // null),
   sesiones: {claude: $sc, claude_activas: $ca, claude_agentes: $cg,
              codex: $sx, codex_activas: $xa, codex_agentes: $xg,
              claude_olvidadas: $co, claude_olvidada_s: $cos, codex_olvidadas: $xo, codex_olvidada_s: $xos}}'
