#!/usr/bin/env bash
# Uso: exportar.sh <saída.mp4> <pasta dos quadros>. Requer Python 3.13 com bpy 5.3.1 e uharfbuzz, e FFmpeg.
# Leva mais de uma hora sem placa de vídeo. Se for interrompido, rode de novo: os quadros prontos são aproveitados.
set -euo pipefail
aqui=$(cd "$(dirname "$0")" && pwd); saida=$1; quadros=$2
"${PYTHON:-python3}" "$aqui/pista.py" 0-600 "$quadros" 10 1
# Sem quadros B: o primeiro quadro começa em zero e a repetição no OBS não espera reordenação.
ffmpeg -v error -y -framerate 30 -start_number 0 -i "$quadros/%04d.png" -frames:v 600 -an \
  -vf "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p" -c:v libx264 -preset veryslow -profile:v high -crf 11 -x264-params ipratio=1.0 -bf 0 -g 30 \
  -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv -movflags +faststart "$saida"
