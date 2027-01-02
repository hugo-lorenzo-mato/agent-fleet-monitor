#!/usr/bin/env bash
# Claude Code - status line, una sola linea:
#
#   proyecto ┃ sesion ┃ correo ┃ Opus 5.5 · high ┃ ctx 25% ┃ ent 94k · caché 3.2M · sal 48k ┃ $3.31 ┃ Semanal 43% · Fable 20% ┃ git:main* #123
#
# Leyenda completa: bash statusline-command.sh --leyenda
#
# Ademas, guarda la cuota EN VIVO que recibe (rate_limits) en
# ~/.cache/claude-cuota.json, para consultarla desde fuera (panel, tablas).
# Hora del dato = ultima actividad de la sesion (mtime de su transcripcion), no
# la de la ejecucion: una sesion parada no hace pasar un dato viejo por nuevo.
#
# Todos los porcentajes son lo CONSUMIDO (0-100). Color: verde <50, amarillo
# 50-69, naranja 70-84, rojo >=85.
#
# Fuentes:
#   - stdin (JSON oficial de statusLine): model, effort, fast_mode,
#     context_window, rate_limits.seven_day, workspace, vim, agent, output_style.
#   - ~/.claude.json: correo de la cuenta (el stdin no lo trae), el limite
#     semanal POR MODELO (limits[].kind=="weekly_scoped") y, como respaldo, el
#     semanal cacheado mientras el stdin aun no lo trae.
#
# Los campos se leen con el separador \x1f (no es espacio en blanco): con
# IFS=tab bash junta tabuladores seguidos y un campo vacio desplazaba al resto.
#
# Segmentos ocultables con STATUSLINE_HIDE (lista separada por comas):
#   project session account model ctx tokens cost quota mode git
# Correo enmascarado (para capturas): STATUSLINE_EMAIL=mask

if [ "${1:-}" = "--leyenda" ]; then
  cat <<'LEYENDA'
Barra de estado de Claude Code: qué significa cada parte

  ~/proyecto            Carpeta de trabajo de la sesión.
  Barra de status…      Nombre de la sesión (solo si tiene). Recortado a 24 caracteres.
  correo                Cuenta con la que está conectado Claude Code.
  Opus 5.5 · high       Modelo y nivel de esfuerzo. "· fast" si el modo rápido está activo.
  ctx 25%               Contexto OCUPADO. 100% = Claude Code compacta la conversación.
  caché … caducada      (Solo si pasa.) La caché del contexto dura 1 hora y ha caducado:
                        el próximo mensaje reenvía todo el contexto sin caché y gasta
                        bastante más límite. Valora abrir una sesión nueva o compactar.
  ent 94k               Tokens de ENTRADA nuevos de la sesión (no salen de la caché).
  caché 3.2M            Tokens de entrada LEÍDOS DE CACHÉ: el contexto que se reenvía en
                        cada mensaje. Es normal que sea la cifra más alta; cuesta ~10
                        veces menos que la entrada nueva.
  sal 48k               Tokens de SALIDA (lo que ha escrito Claude, incluido el thinking).
                        Los tres totales suman la sesión entera, subagentes incluidos.
  $3.31                 Coste de la sesión calculado por Claude Code: cada petición al
                        precio de SU modelo (Opus, Sonnet, Haiku, Fable), subagentes y
                        peticiones internas incluidos. Con suscripción no se cobra: es
                        lo que costaría por API, útil para comparar sesiones y modelos.
  Semanal 43%           Límite semanal de la cuenta CONSUMIDO.
  Fable 20%             Límite semanal propio del modelo Fable CONSUMIDO.
  ~ tras un %           Dato de más de 1 hora: sale de la copia que guarda Claude Code
                        (se renueva al usar /usage). El Semanal se corrige solo en cuanto
                        la sesión recibe una respuesta; el de Fable, con /usage.
  git:main*             Rama. "*" = cambios sin commitear, ↑2 = commits sin subir,
                        ↓1 = commits por bajar.
  #123                  PR de la rama: verde aprobado, rojo piden cambios,
                        gris pendiente o borrador. "!45" = merge request de GitLab.

Colores de los porcentajes (siempre sobre lo consumido):
  verde < 50%   amarillo 50-69%   naranja 70-84%   rojo >= 85%
LEYENDA
  exit 0
fi

input=$(cat)
US=$'\x1f'

# Copia de diagnostico solo bajo peticion explicita (STATUSLINE_DEBUG=1), en privado.
if [ "${STATUSLINE_DEBUG:-}" = "1" ]; then
  (umask 077; mkdir -p "$HOME/.cache" && printf '%s' "$input" > "$HOME/.cache/claude-statusline-last.json") 2>/dev/null
fi

R='\033[0m'
SEP='\033[38;5;242m'
C_DIM='\033[38;5;245m'
C_SESS='\033[38;5;252m'
C_COST='\033[38;5;214m'
C_LBL='\033[38;5;250m'
C_EMAIL='\033[1;38;5;117m'
C_PROJ='\033[1;38;5;45m'
C_MODEL='\033[38;5;75m'
C_BRANCH='\033[38;5;114m'
C_DIRTY='\033[1;38;5;220m'
C_MODE='\033[38;5;177m'
C_GREEN='\033[1;38;5;83m'
C_YELLOW='\033[1;38;5;220m'
C_ORANGE='\033[1;38;5;208m'
C_RED='\033[1;38;5;203m'

hidden() { case ",${STATUSLINE_HIDE:-}," in *",$1,"*) return 0 ;; *) return 1 ;; esac; }
is_num() { case "${1%%.*}" in ''|*[!0-9]*) return 1 ;; *) return 0 ;; esac; }

fmt_tok() {
  local n=${1:-0}
  if   [ "$n" -ge 1000000 ]; then awk -v n="$n" 'BEGIN{printf "%.1fM", n/1000000}'
  elif [ "$n" -ge 1000 ];    then printf '%dk' $(( (n + 500) / 1000 ))
  else printf '%d' "$n"; fi
}

# Color por lo CONSUMIDO: verde <50, amarillo 50-69, naranja 70-84, rojo >=85.
used_color() {
  if   [ "$1" -ge 85 ]; then printf '%s' "$C_RED"
  elif [ "$1" -ge 70 ]; then printf '%s' "$C_ORANGE"
  elif [ "$1" -ge 50 ]; then printf '%s' "$C_YELLOW"
  else printf '%s' "$C_GREEN"; fi
}

# ---------------------------------------------------------------------------
# Lectura del stdin (una pasada de jq)
# ---------------------------------------------------------------------------
IFS="$US" read -r cwd proj_dir model_disp effort fast ctx_pct \
  rl7_pct rl7_reset rl5_pct rl5_reset vim_mode agent_name output_style \
  session_name pc_observed pc_warm pc_expires pr_number pr_state pr_kind transcript session_id cost_usd \
  <<<"$(printf '%s' "$input" | jq -r '
    (.context_window // {}) as $c
    | [ (.workspace.current_dir // .cwd // ""),
        (.workspace.project_dir // .workspace.current_dir // .cwd // ""),
        (.model.display_name // .model.id // ""),
        (.effort.level // ""),
        (.fast_mode // false | tostring),
        ($c.used_percentage // ""),
        (.rate_limits.seven_day.used_percentage // ""),
        (.rate_limits.seven_day.resets_at // ""),
        (.rate_limits.five_hour.used_percentage // ""),
        (.rate_limits.five_hour.resets_at // ""),
        (.vim.mode // ""),
        (.agent.name // ""),
        (.output_style.name // ""),
        (.session_name // ""),
        (.prompt_cache.caching_observed // false),
        (if .prompt_cache.warm == null then true else .prompt_cache.warm end),
        (.prompt_cache.expires_at // ""),
        (.pr.number // ""),
        (.pr.review_state // ""),
        (.pr.kind // ""),
        (.transcript_path // ""),
        (.session_id // ""),
        (.cost.total_cost_usd // "")
      ] | map(tostring) | join("\u001f")' 2>/dev/null)"

# ---------------------------------------------------------------------------
# Lectura de ~/.claude.json: linea 1 = correo y semanal cacheado; siguientes =
# un limite semanal por modelo cada una ("nombre \x1f %usado").
# ---------------------------------------------------------------------------
cfg_json="${CLAUDE_CONFIG_DIR:-$HOME}/.claude.json"
[ -f "$cfg_json" ] || cfg_json="$HOME/.claude.json"

email=""; c7_pct=""; c7_reset=""; cache_ms=""; cache_ok=""
scoped=()
if [ -f "$cfg_json" ]; then
  {
    IFS="$US" read -r email c7_pct c7_reset cache_ms cache_ok
    while IFS= read -r ln; do [ -n "$ln" ] && scoped+=("$ln"); done
  } <<<"$(jq -r '
      (.cachedUsageUtilization // {}) as $u
      # Como Claude Code: la copia solo vale si es de la cuenta actual.
      | (($u.accountUuid // null) as $c | (.oauthAccount.accountUuid // null) as $a
         | ($c == null or $a == null or $c == $a)) as $ok
      | (if $ok then ($u.utilization // {}) else {} end) as $ut
      | ([ (.oauthAccount.emailAddress // ""),
           ($ut.seven_day.utilization // ""),
           ($ut.seven_day.resets_at // ""),
           ($u.fetchedAtMs // ""),
           $ok
         ] | map(tostring) | join("\u001f")),
        ( $ut.limits[]? | select(.kind == "weekly_scoped")
          | [ (.scope.model.display_name // "?"), (.percent // 0), (.resets_at // "") ]
          | map(tostring) | join("\u001f") )' "$cfg_json" 2>/dev/null)"
fi

# Registro de la cuota en vivo (ver cabecera). Solo se escribe si el dato es al
# menos tan reciente como el guardado y ha cambiado algo; escritura atomica.
if [ -n "$rl7_pct$rl5_pct" ]; then
  quota_file="$HOME/.cache/claude-cuota.json"
  observed=$(stat -c %Y "$transcript" 2>/dev/null || date +%s)
  prev_obs=$(jq -r '.observado // 0' "$quota_file" 2>/dev/null || echo 0)
  is_num "$prev_obs" || prev_obs=0
  if [ "$observed" -ge "$prev_obs" ]; then
    new=$(jq -n -c --arg cuenta "$email" --arg sesion "$session_id" --arg host "$(hostname)" \
      --arg p5 "$rl5_pct" --arg r5 "$rl5_reset" --arg p7 "$rl7_pct" --arg r7 "$rl7_reset" \
      --argjson obs "$observed" '
      def win(p; r): if p == "" then null else {usado: (p | tonumber), reinicio: (if r == "" then null else (r | tonumber) end)} end;
      {cuenta: $cuenta, equipo: $host, sesion: $sesion, observado: $obs,
       cinco_horas: win($p5; $r5), semanal: win($p7; $r7)}' 2>/dev/null)
    old=$(jq -c 'del(.escrito)' "$quota_file" 2>/dev/null)
    if [ -n "$new" ] && [ "$new" != "$old" ]; then
      mkdir -p "${quota_file%/*}" 2>/dev/null
      printf '%s' "$new" | jq -c --argjson now "$(date +%s)" '. + {escrito: $now}' >"$quota_file.tmp.$$" 2>/dev/null \
        && mv -f "$quota_file.tmp.$$" "$quota_file"
      rm -f "$quota_file.tmp.$$" 2>/dev/null
    fi
  fi
fi

# Copia de cuota antigua: Claude Code la da por buena solo 1 hora (asi lo usa
# /usage). Pasado ese tiempo se sigue mostrando, pero con "~" detras.
stale_mark=""
if is_num "$cache_ms"; then
  [ $(( $(date +%s) - cache_ms / 1000 )) -gt 3600 ] && stale_mark=$(printf "${C_DIM}~${R}")
fi

# Un dato de la cache cuyo reinicio ya ha pasado vale 0% usado.
used_now() {  # used_now <pct> <reset ISO o epoch>
  local p=${1%%.*} r=$2
  is_num "$p" || return
  case "$r" in *[!0-9]*) r=$(date -d "$r" +%s 2>/dev/null) ;; esac
  if is_num "$r" && [ "$r" -le "$(date +%s)" ]; then p=0; fi
  [ "$p" -gt 100 ] && p=100
  printf '%s' "$p"
}

# ---------------------------------------------------------------------------
# Segmentos
# ---------------------------------------------------------------------------
proj_seg=""
if [ -n "$proj_dir" ]; then
  if [ "$proj_dir" = "$HOME" ]; then proj_name="~"; else proj_name=$(basename "$proj_dir"); fi
  rel=""
  if [ -n "$cwd" ] && [ "$cwd" != "$proj_dir" ]; then
    case "$cwd" in "$proj_dir"/*) rel="/${cwd#"$proj_dir"/}" ;; esac
  fi
  proj_seg=$(printf "${C_PROJ}%s${R}${C_DIM}%s${R}" "$proj_name" "$rel")
fi

# Nombre de la sesion (solo si tiene), recortado a 24 caracteres.
sess_seg=""
if [ -n "$session_name" ]; then
  sn=$session_name
  [ "${#sn}" -gt 24 ] && sn="${sn:0:23}…"
  sess_seg=$(printf "${C_SESS}%s${R}" "$sn")
fi

git_seg=""
if [ -n "$cwd" ] && [ -d "$cwd" ]; then
  branch=$(git --no-optional-locks -C "$cwd" rev-parse --abbrev-ref HEAD 2>/dev/null)
  if [ -n "$branch" ]; then
    ab=""
    read -r behind ahead <<<"$(git --no-optional-locks -C "$cwd" rev-list --left-right --count '@{upstream}...HEAD' 2>/dev/null)"
    [ "${ahead:-0}" -gt 0 ] 2>/dev/null && ab="${ab}↑${ahead}"
    [ "${behind:-0}" -gt 0 ] 2>/dev/null && ab="${ab}↓${behind}"
    git_seg=$(printf "${C_BRANCH}git:%s%s${R}" "$branch" "$ab")
    [ -n "$(git --no-optional-locks -C "$cwd" status --porcelain 2>/dev/null | head -1)" ] \
      && git_seg="${git_seg}$(printf "${C_DIRTY}*${R}")"
    # PR/MR de la rama: verde aprobado, rojo cambios pedidos, gris pendiente o borrador.
    if [ -n "$pr_number" ]; then
      case "$pr_state" in
        approved) pc=$C_GREEN ;; changes_requested) pc=$C_RED ;; *) pc=$C_DIM ;;
      esac
      pm="#"; [ "$pr_kind" = "mr" ] && pm="!"
      git_seg="${git_seg} $(printf "${pc}%s%s${R}" "$pm" "$pr_number")"
    fi
  fi
fi

acct_seg=""
if [ -n "$email" ]; then
  shown=$email
  [ "${STATUSLINE_EMAIL:-full}" = "mask" ] && shown="${email:0:2}***@${email#*@}"
  acct_seg=$(printf "${C_EMAIL}%s${R}" "$shown")
fi

model_seg=""
if [ -n "$model_disp" ]; then
  m=$model_disp
  [ -n "$effort" ] && m="$m · $effort"
  [ "$fast" = "true" ] && m="$m · fast"
  model_seg=$(printf "${C_MODEL}%s${R}" "$m")
fi

# Contexto: % oficial consumido, medido hasta el punto de autocompactacion
# (100% = Claude Code compacta), no hasta el tamano bruto de la ventana.
ctx_seg=""
if is_num "$ctx_pct"; then
  p=${ctx_pct%%.*}
  ctx_seg=$(printf "${C_LBL}ctx ${R}$(used_color "$p")%s%%${R}" "$p")
fi
# Cache caducada: se mira expires_at contra la hora actual (con refreshInterval
# se detecta aunque la sesion este parada); "warm" cubre el resto de casos.
if [ "$pc_observed" = "true" ]; then
  cold=""
  [ "$pc_warm" = "false" ] && cold=1
  is_num "$pc_expires" && [ "${pc_expires%%.*}" -le "$(date +%s)" ] && cold=1
fi
cold_txt=""
[ -n "$cold" ] && cold_txt=$(printf " ${C_YELLOW}caducada${R}")

# Tokens de la sesion (transcripcion + subagentes): entrada nueva (input +
# escritura de cache), entrada leida de cache y salida.
# La transcripcion repite el usage de una misma respuesta en varias lineas (una
# por bloque de contenido): se cuenta cada message.id UNA vez.
# Resultado cacheado por tamano de los ficheros: con refreshInterval la barra
# se ejecuta cada 30 s y casi siempre no ha cambiado nada.
tok_seg=""
if [ -n "$transcript" ] && [ -f "$transcript" ]; then
  tfiles=("$transcript")
  for f in "${transcript%.jsonl}"/subagents/*.jsonl; do [ -e "$f" ] && tfiles+=("$f"); done
  key=$(stat -c '%s' "${tfiles[@]}" 2>/dev/null | tr '\n' ',')
  tcache="${TMPDIR:-/tmp}/claude-statusline-tok-${session_id:-x}"
  tok=""
  if [ -f "$tcache" ]; then
    IFS="$US" read -r ckey ctok <"$tcache"
    [ "$ckey" = "$key" ] && tok=$ctok
  fi
  if [ -z "$tok" ]; then
    tok=$(jq -s -r '
      [ .[]? | select(.type == "assistant") | .message // empty | select(.usage != null) ]
      | unique_by(.id) | map(.usage)
      | [ (map((.input_tokens // 0) + (.cache_creation_input_tokens // 0)) | add // 0),
          (map(.cache_read_input_tokens // 0) | add // 0),
          (map(.output_tokens // 0) | add // 0) ] | map(tostring) | join(" ")' "${tfiles[@]}" 2>/dev/null)
    [ -n "$tok" ] && printf '%s%s%s' "$key" "$US" "$tok" >"$tcache" 2>/dev/null
  fi
  read -r t_in t_cache t_out <<<"$tok"
  if is_num "$t_in" && [ $(( t_in + t_cache + t_out )) -gt 0 ]; then
    tok_seg=$(printf "${C_LBL}ent ${R}${C_SESS}%s${R}${C_DIM} · ${R}${C_LBL}caché ${R}${C_SESS}%s${R}%s${C_DIM} · ${R}${C_LBL}sal ${R}${C_SESS}%s${R}" \
      "$(fmt_tok "$t_in")" "$(fmt_tok "$t_cache")" "$cold_txt" "$(fmt_tok "$t_out")")
  fi
fi
# Coste oficial de la sesion (Claude Code ya aplica el precio de cada modelo).
cost_seg=""
case "$cost_usd" in
  ''|null) ;;
  *) cost_seg=$(printf "${C_COST}%s${R}" "$(awk -v c="$cost_usd" 'BEGIN{printf "$%.2f", c}')") ;;
esac

# Sin datos de tokens, el aviso de cache caducada va tras el contexto.
[ -z "$tok_seg" ] && [ -n "$cold_txt" ] && ctx_seg="${ctx_seg}$(printf " ${C_YELLOW}caché caducada${R}")"

# Limites: % consumido del semanal general y del semanal por modelo.
q_parts=()
w_used=$(used_now "$rl7_pct" "$rl7_reset"); w_mark=""
[ -z "$w_used" ] && { w_used=$(used_now "$c7_pct" "$c7_reset"); w_mark=$stale_mark; }
[ -n "$w_used" ] && q_parts+=("$(printf "${C_LBL}Semanal ${R}$(used_color "$w_used")%s%%${R}%s" "$w_used" "$w_mark")")
for item in "${scoped[@]}"; do
  IFS="$US" read -r s_name s_pct s_reset <<<"$item"
  s_used=$(used_now "$s_pct" "$s_reset")
  [ -n "$s_used" ] && q_parts+=("$(printf "${C_LBL}%s ${R}$(used_color "$s_used")%s%%${R}%s" "$s_name" "$s_used" "$stale_mark")")
done
quota_seg=""
for p in "${q_parts[@]}"; do
  quota_seg="${quota_seg:+$quota_seg$(printf "${C_DIM} · ${R}")}$p"
done

mode_parts=()
[ -n "$vim_mode" ] && mode_parts+=("vim:$vim_mode")
[ -n "$agent_name" ] && mode_parts+=("agente:$agent_name")
case "$output_style" in ''|default|null) ;; *) mode_parts+=("$output_style") ;; esac
mode_seg=""
[ "${#mode_parts[@]}" -gt 0 ] && mode_seg=$(printf "${C_MODE}%s${R}" "${mode_parts[*]}")

# ---------------------------------------------------------------------------
# Ensamblado
# ---------------------------------------------------------------------------
sep=$(printf "${SEP} ┃ ${R}")
line=""
add() { [ -n "$1" ] && line="${line:+$line$sep}$1"; }
hidden project || add "$proj_seg"
hidden session || add "$sess_seg"
hidden account || add "$acct_seg"
hidden model   || add "$model_seg"
hidden ctx     || add "$ctx_seg"
hidden tokens  || add "$tok_seg"
hidden cost    || add "$cost_seg"
hidden quota   || add "$quota_seg"
hidden mode    || add "$mode_seg"
hidden git     || add "$git_seg"
printf '%s' "$line"
