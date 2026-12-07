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
if [ -f ~/.codex/auth.json ]; then
  codex_cuenta=$(jq -c '.tokens.id_token // empty | split(".")[1] | gsub("-";"+") | gsub("_";"/")
      | . + ("=" * ((4 - length % 4) % 4)) | @base64d | fromjson
      | {email: (.email // null), plan: (.["https://api.openai.com/auth"].chatgpt_plan_type // null)}' \
      ~/.codex/auth.json 2>/dev/null)
  [ -z "$codex_cuenta" ] && codex_cuenta=null
fi

# Ultima cuota de Codex: registro de las sesiones de los ultimos 8 dias.
# Se inspeccionan hasta 20 rollouts recientes para no perderla si hay subagentes
# sin eventos rate_limits, y se extraen tanto la ventana semanal (7 d) como 5 h.
codex_rl=null
if [ -d ~/.codex/sessions ]; then
  mapfile -t files < <(find ~/.codex/sessions -name 'rollout-*.jsonl' -mmin -11520 -printf '%T@ %p\n' 2>/dev/null \
                       | sort -rn | head -20 | cut -d' ' -f2-)
  if [ "${#files[@]}" -gt 0 ]; then
    codex_rl=$(grep -h '"rate_limits"' "${files[@]}" 2>/dev/null \
      | jq -c 'select(.payload.rate_limits != null) | {ts: .timestamp, rl: .payload.rate_limits}' 2>/dev/null \
      | jq -s -c 'map(select((.rl.limit_id // "codex") == "codex")) | max_by(.ts) // null
          | if . == null then null else
            (.ts | sub("\\.[0-9]+Z$"; "Z") | fromdateiso8601) as $at
            | ([.rl.primary, .rl.secondary] | map(select(. != null))) as $ws
            | (($ws | map(select(.window_minutes == 10080)) | .[0]) // ($ws | map(select(.window_minutes != 300)) | .[0]) // $ws[0]) as $sem
            | ($ws | map(select(.window_minutes == 300)) | .[0] // null) as $c5
            | {at: $at,
               pct: ($sem.used_percent // null), reset: ($sem.resets_at // null),
               ventana_min: ($sem.window_minutes // null),
               cinco: (if $c5 == null then null else {at: $at, pct: ($c5.used_percent // null), reset: ($c5.resets_at // null), ventana_min: ($c5.window_minutes // null)} end),
               alcanzado: (.rl.rate_limit_reached_type // null), plan: (.rl.plan_type // null)} end' 2>/dev/null)
    [ -z "$codex_rl" ] && codex_rl=null
  fi
fi

# Sesiones y subagentes VIVOS.
# Claude: ~/.claude/sessions/<pid>.json (pid, procStart, sessionId, status
# busy|idle). Cuenta solo si el proceso sigue vivo y es el mismo (procStart =
# campo 22 de /proc/<pid>/stat). Un subagente TRABAJA si su meta.json no tiene
# finished:true (al acabar cada turno pasa a true aunque siga vivo, "en espera").
s_claude=0; c_act=0; c_ag=0
for f in "$HOME"/.claude/sessions/*.json; do
  [ -r "$f" ] || continue
  IFS=$'\t' read -r pid pst st sid < <(jq -r '[.pid, .procStart, .status, .sessionId] | map(tostring) | @tsv' "$f" 2>/dev/null) || continue
  [ -r "/proc/$pid/stat" ] || continue
  [ "$(sed 's/.*) //' "/proc/$pid/stat" | awk '{print $20}')" = "$pst" ] || continue
  s_claude=$((s_claude + 1)); [ "$st" = "busy" ] && c_act=$((c_act + 1))
  for d in "$HOME"/.claude/projects/*/"$sid"/subagents; do
    [ -d "$d" ] || continue
    for m in "$d"/*.meta.json; do
      [ -r "$m" ] || continue
      grep -q '"finished":true' "$m" && continue
      j="${m%.meta.json}.jsonl"
      [ -n "$(find "$j" -mmin -30 2>/dev/null)" ] && c_ag=$((c_ag + 1))
    done
  done
done
# Codex: procesos de la CLI (sin el app-server). Un hilo TRABAJA si su ultimo
# evento de turno es task_started; los subagentes son rollouts con
# source.subagent en su primera linea.
s_codex=$(ps -eo comm=,args= 2>/dev/null | awk '$1 == "codex" && $0 !~ /app-server/' | wc -l)
x_act=0; x_ag=0
if [ "$s_codex" -gt 0 ]; then
  while IFS= read -r -d '' f; do
    [ "$(tac "$f" 2>/dev/null | grep -m1 -oE '"type":"(task_started|task_complete|turn_aborted)"')" = '"type":"task_started"' ] || continue
    if head -1 "$f" | grep -q '"subagent"'; then x_ag=$((x_ag + 1)); else x_act=$((x_act + 1)); fi
  done < <(find "$HOME/.codex/sessions" -name 'rollout-*.jsonl' -mmin -30 -print0 2>/dev/null)
fi

tokens_codex=null
tmux_counts=null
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
tmux_win=0
if [ -n "${PANEL_TMUX_ALT_SOCKET:-}" ]; then
  tmux_win=$(tmux -L "$PANEL_TMUX_ALT_SOCKET" list-sessions -F '#{session_id}' 2>/dev/null | wc -l)
fi
tmux_counts=$(jq -n -c \
  --arg ubuntu "$(tmux list-sessions -F '#{session_id}' 2>/dev/null | wc -l)" \
  --arg windows "$tmux_win" \
  '{ubuntu: ($ubuntu | tonumber), windows: ($windows | tonumber)}')
fi

jq -n -c --argjson now "$now" --argjson cfg "$claude_cfg" --argjson vivo "$claude_vivo" \
  --argjson cx "$codex_cuenta" --argjson rl "$codex_rl" \
  --argjson sc "$s_claude" --argjson sx "$s_codex" \
  --argjson ca "$c_act" --argjson cg "$c_ag" --argjson xa "$x_act" --argjson xg "$x_ag" \
  --argjson tokens "${tokens_codex:-null}" --argjson tmux "$tmux_counts" '
  {leido: $now,
   claude: ($cfg + {vivo: $vivo}),
   codex: {email: ($cx.email // null), plan: ($cx.plan // $rl.plan // null), cuota: $rl},
   tokens_codex_hoy: $tokens, tmux: $tmux,
   sesiones: {claude: $sc, claude_activas: $ca, claude_agentes: $cg,
              codex: $sx, codex_activas: $xa, codex_agentes: $xg}}'
