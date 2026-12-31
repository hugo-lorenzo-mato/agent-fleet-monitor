#!/usr/bin/env bash
# Copia el codigo del panel de equipos y de la status line a la boveda de
# Obsidian (assets/scripts/panel-equipos). Ejecutar tras cada cambio.
# Tambien deja en statusline/ del repositorio la copia de la status line en uso
# (~/.claude/statusline-command.sh), para que el commit la incluya.
set -euo pipefail
SRC="$HOME/.local/share/panel-equipos"
# Carpeta de destino: variable PANEL_OBSIDIAN_DIR o fichero local .obsidian-dir
# (fuera del repositorio, porque la ruta es personal).
DST="${PANEL_OBSIDIAN_DIR:-$(cat "$SRC/.obsidian-dir" 2>/dev/null || true)}"
[ -n "$DST" ] || { echo "Falta la carpeta de destino: PANEL_OBSIDIAN_DIR o $SRC/.obsidian-dir" >&2; exit 1; }
mkdir -p "$DST/app" "$SRC/statusline"
cp "$HOME/.claude/statusline-command.sh" "$SRC/statusline/statusline-command.sh"
cp "$SRC/statusline/statusline-command.sh" "$DST/statusline-command.sh"
for f in recolector.sh cuota.sh recursos.ps1 recursos-linux.py colgados.ps1 accion.sh consulta.py equipos.json equipos.example.json obsidian.sh README.md README.es.md LICENSE; do [ -e "$SRC/$f" ] && cp "$SRC/$f" "$DST/$f"; done
# app/ completo (PanelEquipos.Core, PanelEquipos.Core.Tests, Render, Ventanas,
# Bandeja...) salvo artefactos de compilacion; y las pruebas de las sondas.
# Se sincroniza borrando antes el destino para no dejar ficheros huerfanos.
copiar_arbol() {
  local origen="$1" destino="$2"
  rm -rf "$destino"
  mkdir -p "$destino"
  ( cd "$origen" && find . -type d \( -name bin -o -name obj -o -name out -o -name __pycache__ -o -name TestResults \) -prune -o \
      -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.ico' -o -name '*.py' -o -name '*.json' \) -print0 ) |
    while IFS= read -r -d '' f; do
      mkdir -p "$destino/$(dirname "$f")"
      cp "$origen/$f" "$destino/$f"
    done
}
copiar_arbol "$SRC/app" "$DST/app"
[ -d "$SRC/tests" ] && copiar_arbol "$SRC/tests" "$DST/tests"
mkdir -p "$DST/capturas" && cp "$SRC"/docs/capturas/*.png "$DST/capturas/"
[ -e "$SRC/docs/icon.png" ] && cp "$SRC/docs/icon.png" "$DST/icon.png"
( cd "$DST" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS )
echo "Copiado a $DST ($(find "$DST" -type f | wc -l) ficheros)"
