#!/usr/bin/env bash
# ConsoleEnhancer "nativo" para Linux (2.2.1): SOLO ver y oir la consola por la capturadora con poca latencia, sin Wine.
# NO es la app: sin DLSS / DLSS 5, sin generacion de imagenes, sin Enhanced RT, sin perfiles por juego ni deteccion de consola.
# Imagen: mpv leyendo la capturadora por V4L2 (opciones de baja latencia; reescalado de mpv, o un shader GLSL tuyo con CE_SHADER).
# Sonido: el de la capturadora (ALSA / PipeWire) a la salida por defecto con pw-loopback (PipeWire) o, sin el, con el propio mpv.
# Uso:  ./consoleenhancer-nativo.sh                      -> la primera capturadora (/dev/video0) a 1920x1080 a 60
#       CE_DISP=/dev/video2 CE_TAM=3840x2160 CE_FPS=60 ./consoleenhancer-nativo.sh
#       CE_FORMATO=nv12|yuyv422|mjpeg   CE_SHADER=/ruta/al/shader.glsl   CE_AUDIO=alsa:hw:2,0 (sin PipeWire)
#       CE_LAT_MS=60 (cola del sonido en ms: subela si se entrecorta; capturadoras USB a rafagas como la BlueAVS Hunter4K Pro: 80-120)
set -euo pipefail

DISP="${CE_DISP:-/dev/video0}"
TAM="${CE_TAM:-1920x1080}"
FPS="${CE_FPS:-60}"
FORMATO="${CE_FORMATO:-}"
LAT="${CE_LAT_MS:-60}"

command -v mpv >/dev/null 2>&1 || { echo "Falta mpv (paquete mpv de tu distribucion)" >&2; exit 1; }
[ -e "$DISP" ] || { echo "No esta $DISP. Capturadoras: 'v4l2-ctl --list-devices' (paquete v4l-utils)" >&2; exit 1; }

W="${TAM%x*}"; H="${TAM#*x}"
LAVF="video_size=${W}x${H},framerate=${FPS}"
[ -n "$FORMATO" ] && LAVF="$LAVF,input_format=$FORMATO"

# Sonido: la fuente de la capturadora en PipeWire (su nombre suele llevar "USB" / el del aparato) a la salida por defecto
PIDLOOP=""
if [ -z "${CE_AUDIO:-}" ] && command -v pw-loopback >/dev/null 2>&1 && command -v pactl >/dev/null 2>&1; then
  FUENTE="${CE_FUENTE:-$(pactl list short sources | awk '{print $2}' | grep -iv monitor | grep -iE 'usb|hdmi|capture|hunter|video' | head -n1 || true)}"
  if [ -n "$FUENTE" ]; then
    echo "Sonido: $FUENTE -> salida por defecto (pw-loopback, ${LAT} ms)"
    pw-loopback --capture-props="node.target=$FUENTE" --latency="${LAT}ms" >/dev/null 2>&1 &
    PIDLOOP=$!
    trap '[ -n "$PIDLOOP" ] && kill "$PIDLOOP" 2>/dev/null || true' EXIT
  else
    echo "Sonido: no se ha encontrado la fuente de la capturadora en PipeWire (pon CE_FUENTE=<nombre de 'pactl list short sources'>)" >&2
  fi
fi

ARGS=(--profile=low-latency --untimed --no-cache --demuxer-lavf-o="$LAVF" --vo=gpu-next --hwdec=no
      --video-sync=display-resample --fullscreen --osd-level=0 --title=ConsoleEnhancer --scale=ewa_lanczossharp)
[ -n "${CE_SHADER:-}" ] && ARGS+=(--glsl-shaders="$CE_SHADER")
if [ -n "${CE_AUDIO:-}" ]; then
  ARGS+=(--audio-file="av://${CE_AUDIO%%:*}:${CE_AUDIO#*:}" --audio-buffer="$(awk "BEGIN{print $LAT/1000}")")
else
  ARGS+=(--no-audio)
fi
exec mpv "${ARGS[@]}" "av://v4l2:$DISP"
