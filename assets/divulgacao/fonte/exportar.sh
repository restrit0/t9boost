#!/usr/bin/env bash
# Uso: exportar.sh <saída.mp4> [pasta de trabalho]. Requer Node com Playwright, Python com NumPy e Pillow, e FFmpeg.
set -euo pipefail
aqui=$(cd "$(dirname "$0")" && pwd); saida=$1; tmp=${2:-$(mktemp -d)}; pids=()
for i in 0 1 2 3; do node "$aqui/render.js" $((i*150)) $((i*150+150)) "$tmp/parte$i.raw" & pids+=($!); done
for p in "${pids[@]}"; do wait "$p"; done
# Sem quadros B: o primeiro quadro começa em zero e a repetição no OBS não espera reordenação.
cat "$tmp"/parte{0,1,2,3}.raw | ffmpeg -v error -y -f rawvideo -pix_fmt rgb24 -s 1080x300 -r 30 -i - -an \
  -vf "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p" -c:v libx264 -preset veryslow -profile:v high -tune grain -crf 9 -x264-params ipratio=1.0 -bf 0 -g 30 \
  -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv -movflags +faststart "$saida"
[ -n "${2:-}" ] || rm -rf "$tmp"
