#!/usr/bin/env bash
# ConsoleEnhancer en Linux con Wine / Proton (2.2.1, EXPERIMENTAL: sin probar en un Linux de verdad).
#
# Uso:  ./consoleenhancer-wine.sh               -> prepara el prefijo la primera vez y abre ConsoleEnhancer
#       ./consoleenhancer-wine.sh --preparar    -> solo prepara el prefijo
#       ./consoleenhancer-wine.sh --ajustes     -> abre el panel de ajustes
#       ./consoleenhancer-wine.sh --diagnostico -> escribe ~/consoleenhancer-diagnostico.txt (que hay y que falta) para mandarlo
#       ./consoleenhancer-wine.sh --borrar      -> borra el prefijo de ConsoleEnhancer, sus accesos del menu y del inicio (y nada mas)
#       ./consoleenhancer-wine.sh --sin-menu    -> quita los accesos del menu de aplicaciones (vuelven al abrir, salvo con CE_MENU=0)
# Como una app normal: la primera vez pone "ConsoleEnhancer" y "ConsoleEnhancer Settings" en el menu de aplicaciones de tu escritorio
# (~/.local/share/applications). Lo que en Windows hace Windows lo hace este script (la app se lo pide; src\Lanzador\Linux.cs):
#   - bandeja / asistente "Iniciar con Windows" -> se abre al iniciar tu sesion de Linux (~/.config/autostart)
#   - "Al apagar la consola, apagar el PC" -> tras el aviso que se puede cancelar: suspender (y al despertar se vuelve a abrir) o apagar
#   - mientras esta abierta, la pantalla no se apaga ni el PC se suspende solo por no tocar nada (systemd-inhibit)
# Variables:
#   CE_WINE=/ruta/a/wine   de serie el wine del sistema; con Proton: la ruta a "files/bin/wine" de Proton
#   CE_PREFIX=...          de serie ~/.local/share/consoleenhancer/prefix
#   CE_NVAPI=0             no preparar lo de NVIDIA aunque haya una NVIDIA (de serie: si hay driver de NVIDIA, se prepara)
#   CE_VFG=1               NVIDIA VFG: anade nvidia-libs (CUDA y NVML para Wine). Mas experimental todavia
#   CE_MENU=0              no poner los accesos del menu de aplicaciones
#   CE_APAGAR=0            no suspender ni apagar Linux aunque la app lo pida (la app solo se cierra)
#   CE_FUENTE=auto|<nombre> el sonido de la capturadora con pw-loopback (PipeWire) a la salida por defecto, por si Wine no lo da a la
#                          app: auto = la primera fuente con "usb|hdmi|capture|hunter|video" en el nombre; o el nombre de
#                          'pactl list short sources'. Pon entonces "sin sonido" en la app para no oirlo dos veces
#   CE_LAT_MS=60           la cola de ese sonido (subela si se entrecorta: 80-120 en capturadoras USB)
#   CE_SMOOTH=1            NVIDIA Smooth Motion x2 del driver de Linux (RTX 40 / 50, driver 575 o mas nuevo): no lo pone la app,
#                          lo pone el driver en la imagen de Vulkan. No lo juntes con Enhanced FG / FSR FG / VFG en la app
#
# Que hace y que NO hace (para quien lo use sin conocer el programa):
#   - Todo va dentro de su propio prefijo de Wine (CE_PREFIX) y de ~/.local/share/consoleenhancer. No usa sudo, no toca el sistema
#     ni otros prefijos de Wine / Steam.
#   - Descarga solo versiones fijas y comprueba su SHA-256 antes de usarlas: dxvk-nvapi v0.9.3 y (con CE_VFG=1) nvidia-libs v1.0.5,
#     de sus paginas de GitHub. Si una comprobacion falla, no se instala y el programa sigue sin eso.
#   - Lo de NVIDIA es lo mismo que hace Proton para los juegos con DLSS: dxvk-nvapi (NVAPI sobre Vulkan) y el NGX para Wine que trae el
#     propio driver de NVIDIA (nvngx.dll / _nvngx.dll en .../nvidia/wine), con su clave de registro.
set -euo pipefail

VERSION_PREP=2   # sube cuando cambie lo que se prepara: los prefijos de antes se completan solos

AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP="$AQUI/ConsoleEnhancer"
WINE="${CE_WINE:-wine}"
DATOS="$HOME/.local/share/consoleenhancer"
export WINEPREFIX="${CE_PREFIX:-$DATOS/prefix}"
export WINEARCH=win64
export WINEDEBUG="${WINEDEBUG:--all}"
DEPS="$DATOS/deps"
PUENTE="$DATOS/puente"   # lo que la app le pide al script (src\Lanzador\Linux.cs)
MENU_DIR="$HOME/.local/share/applications"
AUTO_F="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/consoleenhancer.desktop"
ICONO="$DATOS/consoleenhancer.png"
SYS32="$WINEPREFIX/drive_c/windows/system32"

NVAPI_VER="v0.9.3"
NVAPI_URL="https://github.com/jp7677/dxvk-nvapi/releases/download/$NVAPI_VER/dxvk-nvapi-$NVAPI_VER.tar.gz"
NVAPI_SHA="284033c38e463ba31d40466d650d0c411df6f64bbf8ed3d19c9ca0cadf31dfd3"
NVLIBS_VER="v1.0.5"
NVLIBS_URL="https://github.com/SveSop/nvidia-libs/releases/download/$NVLIBS_VER/nvidia-libs-$NVLIBS_VER.tar.xz"
NVLIBS_SHA="17d4fdfc59bdad4e8425fbd75df1f2828b8e7d6f1ef6434881be47447f78f8de"

# Abierto desde el menu no hay terminal: lo importante, tambien como notificacion del escritorio
notificar() { if [ ! -t 2 ] && command -v notify-send >/dev/null 2>&1; then notify-send -a ConsoleEnhancer "ConsoleEnhancer" "$*" >/dev/null 2>&1 || true; fi; }
falta() { echo "Falta '$1': $2" >&2; notificar "Falta '$1': $2"; exit 1; }
aviso() { echo "Aviso: $*" >&2; }

hay_nvidia() { [ -r /proc/driver/nvidia/version ]; }
nvidia_quiere() { [ "${CE_NVAPI:-auto}" != "0" ] && hay_nvidia; }

# La carpeta "nvidia/wine" del driver de NVIDIA (nvngx.dll y _nvngx.dll para Wine). Como Proton: junto a libGLX_nvidia.so.0
ngx_dir() {
  local d c
  if command -v ldconfig >/dev/null 2>&1; then
    d="$(ldconfig -p 2>/dev/null | awk '/libGLX_nvidia\.so\.0 .*x86-64/ {print $NF; exit}')"
    if [ -n "$d" ]; then
      d="$(dirname "$(readlink -f "$d")")"
      [ -f "$d/nvidia/wine/nvngx.dll" ] && { echo "$d/nvidia/wine"; return 0; }
    fi
  fi
  for c in /usr/lib/nvidia/wine /usr/lib64/nvidia/wine /usr/lib/x86_64-linux-gnu/nvidia/wine \
           /usr/lib/x86_64-linux-gnu/nvidia/current/wine /usr/lib64/nvidia/current/wine /run/host/usr/lib/nvidia/wine; do
    [ -f "$c/nvngx.dll" ] && { echo "$c"; return 0; }
  done
  return 1
}

# Baja $1 a $DEPS/$2 y comprueba el SHA-256 $3. 0 = bien
bajar() {
  local url="$1" f="$DEPS/$2" sha="$3"
  mkdir -p "$DEPS"
  if [ ! -f "$f" ] || ! echo "$sha  $f" | sha256sum -c --quiet - >/dev/null 2>&1; then
    command -v curl >/dev/null 2>&1 || { aviso "sin curl no se puede bajar $2"; return 1; }
    echo "   bajando $2"
    curl -fsSL --retry 2 -o "$f.part" "$url" || { rm -f "$f.part"; aviso "no se pudo bajar $url"; return 1; }
    mv -f "$f.part" "$f"
  fi
  if ! echo "$sha  $f" | sha256sum -c --quiet - >/dev/null 2>&1; then
    rm -f "$f"; aviso "$2 no coincide con su SHA-256: no se usa"; return 1
  fi
  return 0
}

override_nativo() { "$WINE" reg add 'HKCU\Software\Wine\DllOverrides' /v "$1" /d native /f >/dev/null 2>&1 || aviso "no se pudo poner $1 como nativa"; }

preparar_nvidia() {
  echo "== NVIDIA: lo que hace Proton para DLSS (dxvk-nvapi + NGX del driver)"
  local ok=1 t
  # 1) dxvk-nvapi: nvapi64.dll / nvofapi64.dll (NVAPI sobre Vulkan; lo que usan DLSS, DLSS 5 y Streamline para ver la grafica)
  if bajar "$NVAPI_URL" "dxvk-nvapi-$NVAPI_VER.tar.gz" "$NVAPI_SHA"; then
    t="$(mktemp -d)"
    tar -xzf "$DEPS/dxvk-nvapi-$NVAPI_VER.tar.gz" -C "$t" ./x64/nvapi64.dll ./x64/nvofapi64.dll
    cp -f "$t/x64/nvapi64.dll" "$t/x64/nvofapi64.dll" "$SYS32/"
    rm -rf "$t"
    override_nativo nvapi64; override_nativo nvofapi64
    echo "   dxvk-nvapi $NVAPI_VER puesto"
  else ok=0; fi
  # 2) el NGX para Wine del driver de NVIDIA (sin el, DLSS no carga)
  local n
  if n="$(ngx_dir)"; then
    cp -f "$n/nvngx.dll" "$SYS32/nvngx.dll"
    [ -f "$n/_nvngx.dll" ] && cp -f "$n/_nvngx.dll" "$SYS32/_nvngx.dll"
    "$WINE" reg add 'HKLM\SOFTWARE\NVIDIA Corporation\Global\NGXCore' /v FullPath /t REG_SZ /d 'C:\Windows\System32' /f >/dev/null 2>&1 ||
      aviso "no se pudo poner la clave NGXCore"
    echo "   NGX del driver puesto (de $n)"
  else
    aviso "no se encuentra nvidia/wine/nvngx.dll del driver de NVIDIA: sin DLSS. Hace falta el driver propietario de NVIDIA (no nouveau);"
    aviso "algunas distribuciones lo separan en otro paquete (busca 'nvngx' en tu gestor de paquetes)"
    ok=0
  fi
  # 3) (CE_VFG=1) nvidia-libs: CUDA (nvcuda) y NVML para Wine, para NVIDIA VFG. Como su setup_nvlibs.sh, sin sus preguntas
  if [ "${CE_VFG:-0}" = "1" ]; then
    if bajar "$NVLIBS_URL" "nvidia-libs-$NVLIBS_VER.tar.xz" "$NVLIBS_SHA"; then
      tar -xJf "$DEPS/nvidia-libs-$NVLIBS_VER.tar.xz" -C "$DEPS"
      local L="$DEPS/nvidia-libs-$NVLIBS_VER/x64" d
      for d in nvcuda nvcuvid nvencodeapi64 nvoptix; do
        ln -sf "$L/$d.dll" "$SYS32/$d.dll"; override_nativo "$d"
      done
      echo "   nvidia-libs $NVLIBS_VER puesto (CUDA para Wine)"
    else ok=0; fi
  fi
  [ $ok = 1 ] || notificar "Lo de NVIDIA (DLSS) ha quedado a medias: abre igual. Detalles: ./consoleenhancer-wine.sh --diagnostico"
  if [ $ok = 1 ]; then echo "== NVIDIA listo"; rm -f "$WINEPREFIX/.consoleenhancer-nvidia-parcial"; return 0; fi
  aviso "lo de NVIDIA ha quedado a medias (arriba dice que falta); ConsoleEnhancer abre igual, sin DLSS. Se vuelve a intentar al abrir"
  touch "$WINEPREFIX/.consoleenhancer-nvidia-parcial"
  return 0
}

preparar() {
  command -v winetricks >/dev/null 2>&1 || falta winetricks "instalalo con el gestor de paquetes de tu distribucion"
  mkdir -p "$WINEPREFIX"
  echo "== Prefijo de Wine en $WINEPREFIX (la primera vez tarda: baja .NET Framework 4.8)"
  notificar "Preparando Wine para ConsoleEnhancer (la primera vez tarda varios minutos)"
  "$WINE" wineboot -u
  if [ ! -f "$WINEPREFIX/.consoleenhancer-base" ]; then
    # .NET Framework 4.8 (la app y el motor son C#), d3dcompiler_47 (shaders), vkd3d (vkd3d-proton: D3D12), dxvk (su dxgi), fuentes
    winetricks -q dotnet48 d3dcompiler_47 vkd3d dxvk corefonts
    winetricks -q sound=pulse || true
    touch "$WINEPREFIX/.consoleenhancer-base"
  fi
  if nvidia_quiere; then preparar_nvidia; fi
  echo "$VERSION_PREP" > "$WINEPREFIX/.consoleenhancer-listo"
  echo "== Prefijo listo"
}

# --- como una app de escritorio -------------------------------------------------------------------------------------
# (una carpeta con " ` $ o \ en el nombre no se pone en el menu: el escape de los .desktop no es igual en todos los escritorios)
ruta_rara() { case "$AQUI" in *'"'*|*'`'*|*'$'*|*'\'*) return 0 ;; esac; return 1; }

escribir_desktop() {   # $1 fichero  $2 nombre  $3 argumento del script ("" o --ajustes)  $4 comentario  $5 extra
  local f="$1" t
  mkdir -p "$(dirname "$f")"
  t="$(mktemp "$f.XXXXXX")"
  {
    echo "[Desktop Entry]"
    echo "Type=Application"
    echo "Name=$2"
    echo "Comment=$4"
    echo "Exec=\"$AQUI/consoleenhancer-wine.sh\"${3:+ $3}"
    echo "Path=$AQUI"
    [ -f "$ICONO" ] && echo "Icon=$ICONO"
    echo "Terminal=false"
    echo "Categories=Game;Video;"
    echo "StartupWMClass=consoleenhancer.exe"
    [ -n "${5:-}" ] && echo "$5"
  } > "$t"
  chmod 644 "$t"; mv -f "$t" "$f"
}

poner_menu() {
  [ "${CE_MENU:-1}" = "0" ] && return 0
  if ruta_rara; then aviso "la carpeta de ConsoleEnhancer tiene comillas, \$ o barras invertidas en el nombre: sin accesos en el menu"; return 0; fi
  mkdir -p "$DATOS"
  # (el icono va junto al script en el zip; si no, el de la app: resources/prisma_512.png, la misma imagen)
  if [ -f "$AQUI/consoleenhancer.png" ]; then cp -f "$AQUI/consoleenhancer.png" "$ICONO" 2>/dev/null
  elif [ -f "$APP/resources/prisma_512.png" ]; then cp -f "$APP/resources/prisma_512.png" "$ICONO" 2>/dev/null; fi
  # (se reescriben si la carpeta del script se ha movido)
  if ! grep -qxF "Path=$AQUI" "$MENU_DIR/consoleenhancer.desktop" 2>/dev/null; then
    escribir_desktop "$MENU_DIR/consoleenhancer.desktop" "ConsoleEnhancer" "" "La consola en el PC (experimental en Linux)" ||
      { aviso "no se pudo poner ConsoleEnhancer en el menu de aplicaciones"; return 0; }
    escribir_desktop "$MENU_DIR/consoleenhancer-ajustes.desktop" "ConsoleEnhancer Settings" "--ajustes" "Ajustes de ConsoleEnhancer" || true
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$MENU_DIR" >/dev/null 2>&1
    echo "ConsoleEnhancer puesto en el menu de aplicaciones ($MENU_DIR)"
  fi
  # el inicio de sesion, si ya estaba, apuntando a donde esta ahora el script
  if [ -f "$AUTO_F" ] && ! grep -qxF "Path=$AQUI" "$AUTO_F"; then aplicar_inicio 1; fi
  return 0
}

quitar_menu() { rm -f "$MENU_DIR/consoleenhancer.desktop" "$MENU_DIR/consoleenhancer-ajustes.desktop"; }

# $1 = 1 / 0: abrirse al iniciar la sesion de Linux (lo pide la app: bandeja > Iniciar con Windows)
aplicar_inicio() {
  if [ "$1" = "1" ]; then
    escribir_desktop "$AUTO_F" "ConsoleEnhancer" "--inicio" "ConsoleEnhancer al iniciar la sesion" "X-GNOME-Autostart-enabled=true" &&
      echo "ConsoleEnhancer se abrira al iniciar tu sesion de Linux ($AUTO_F)"
  elif [ -f "$AUTO_F" ]; then
    rm -f "$AUTO_F" && echo "ConsoleEnhancer ya no se abre al iniciar tu sesion de Linux"
  fi
}

# Mientras la app esta abierta: lo que pide por el puente
vigilar_puente() {   # $1 = pid de wine
  local antes v
  antes="$(cat "$PUENTE/inicio" 2>/dev/null || true)"
  while kill -0 "$1" 2>/dev/null; do
    sleep 2
    v="$(cat "$PUENTE/inicio" 2>/dev/null || true)"
    if [ -n "$v" ] && [ "$v" != "$antes" ]; then
      case "$v" in 1|0) aplicar_inicio "$v" ;; esac
      antes="$v"
    fi
  done
}

# El sonido de la capturadora con pw-loopback (CE_FUENTE=auto|nombre). Echo el pid o nada
sonido_loopback() {
  [ -n "${CE_FUENTE:-}" ] || return 0
  command -v pw-loopback >/dev/null 2>&1 || { aviso "CE_FUENTE: falta pw-loopback (PipeWire)"; return 0; }
  local f="$CE_FUENTE"
  if [ "$f" = "auto" ]; then
    command -v pactl >/dev/null 2>&1 || { aviso "CE_FUENTE=auto: falta pactl"; return 0; }
    f="$(pactl list short sources 2>/dev/null | awk '{print $2}' | grep -iv monitor | grep -iE 'usb|hdmi|capture|hunter|video' | head -n1 || true)"
    [ -n "$f" ] || { aviso "CE_FUENTE=auto: no se encuentra la fuente de la capturadora (pon CE_FUENTE=<nombre de 'pactl list short sources'>)"; return 0; }
  fi
  echo "Sonido de la capturadora: $f -> salida por defecto (pw-loopback, ${CE_LAT_MS:-60} ms)" >&2
  pw-loopback --capture-props="node.target=$f" --latency="${CE_LAT_MS:-60}ms" >/dev/null 2>&1 &
  echo $!
}

# Abre la app (o los ajustes) y espera a que se cierre, con la pantalla sin apagarse mientras tanto. $? = el de wine
abrir_app() {
  local exe="$1"; shift
  local inh=() pid r
  if command -v systemd-inhibit >/dev/null 2>&1; then
    inh=(systemd-inhibit --what=idle --who=ConsoleEnhancer --why="ConsoleEnhancer abierta (la consola en pantalla)" --mode=block)
  fi
  ${inh[@]+"${inh[@]}"} "$WINE" "$exe" "$@" &
  pid=$!
  vigilar_puente "$pid" &
  local vig=$!
  r=0; wait "$pid" || r=$?
  kill "$vig" 2>/dev/null; wait "$vig" 2>/dev/null
  return $r
}

diagnostico() {
  set +e   # (aunque algo falle, el informe sale entero)
  local o="$HOME/consoleenhancer-diagnostico.txt" n L
  {
    echo "ConsoleEnhancer 2.2.1 Linux - diagnostico $(date '+%Y-%m-%d %H:%M')"
    echo "(no lleva claves ni contrasenas; si lleva rutas con tu nombre de usuario: borralas si quieres antes de mandarlo)"
    echo; echo "== Sistema"
    grep -m1 PRETTY_NAME /etc/os-release 2>/dev/null || true
    uname -r
    echo "Sesion: ${XDG_SESSION_TYPE:-?}"
    echo; echo "== NVIDIA"
    if hay_nvidia; then head -1 /proc/driver/nvidia/version; else echo "sin driver propietario de NVIDIA (/proc/driver/nvidia/version)"; fi
    command -v nvidia-smi >/dev/null 2>&1 && nvidia-smi --query-gpu=name,driver_version,memory.total --format=csv,noheader 2>/dev/null || true
    if n="$(ngx_dir)"; then echo "NGX para Wine: $n"; ls -l "$n" 2>/dev/null; else echo "NGX para Wine: NO encontrado"; fi
    echo; echo "== Vulkan"
    if command -v vulkaninfo >/dev/null 2>&1; then
      vulkaninfo --summary 2>/dev/null | grep -E "deviceName|driverName|apiVersion" | head -6 || true
      for e in VK_NVX_binary_import VK_NVX_image_view_handle VK_KHR_ray_query VK_NV_low_latency2; do
        if vulkaninfo 2>/dev/null | grep -q "$e"; then echo "$e: si"; else echo "$e: NO"; fi
      done
      # Smooth Motion: la capa de Vulkan del driver (NVPRESENT)
      if vulkaninfo 2>/dev/null | grep -qi "VK_LAYER_NV_present"; then echo "Capa de Smooth Motion (VK_LAYER_NV_present): si"; else echo "Capa de Smooth Motion (VK_LAYER_NV_present): NO"; fi
    else echo "sin vulkaninfo (paquete vulkan-tools)"; fi
    echo "CE_SMOOTH=${CE_SMOOTH:-0} CE_VFG=${CE_VFG:-0} CE_NVAPI=${CE_NVAPI:-1} CE_APAGAR=${CE_APAGAR:-1} CE_FUENTE=${CE_FUENTE:-} CE_MENU=${CE_MENU:-1}"
    echo; echo "== Como app de escritorio"
    for f in "$MENU_DIR/consoleenhancer.desktop" "$AUTO_F"; do if [ -f "$f" ]; then echo "$f: si"; else echo "$f: NO"; fi; done
    echo "puente: $(ls "$PUENTE" 2>/dev/null | tr '\n' ' ')"
    command -v systemd-inhibit >/dev/null 2>&1 && echo "systemd-inhibit: si" || echo "systemd-inhibit: NO"
    if command -v pactl >/dev/null 2>&1; then echo "Fuentes de sonido:"; pactl list short sources 2>/dev/null | awk '{print "  "$2}'; fi
    echo; echo "== Wine"
    "$WINE" --version 2>/dev/null || echo "sin $WINE"
    echo "Prefijo: $WINEPREFIX (preparado: $(cat "$WINEPREFIX/.consoleenhancer-listo" 2>/dev/null || echo no))"
    for f in nvapi64.dll nvofapi64.dll nvngx.dll _nvngx.dll nvcuda.dll d3d12.dll dxgi.dll; do
      if [ -e "$SYS32/$f" ]; then echo "system32/$f: si"; else echo "system32/$f: NO"; fi
    done
    "$WINE" reg query 'HKLM\SOFTWARE\NVIDIA Corporation\Global\NGXCore' /v FullPath 2>/dev/null | tr -d '\r' | grep -i fullpath || echo "clave NGXCore: NO"
    echo; echo "== Capturadoras (V4L2)"
    if command -v v4l2-ctl >/dev/null 2>&1; then v4l2-ctl --list-devices 2>/dev/null || true; else ls /dev/video* 2>/dev/null || echo "ninguna /dev/video*"; fi
    L="$WINEPREFIX/drive_c/users/${USER:-$(id -un)}/AppData/Local/ConsoleEnhancer/settings/logs"
    echo; echo "== Registro del motor (lo de DLSS / NGX / Streamline / DLSS 5 / generacion)"
    if ls "$L"/*.log >/dev/null 2>&1; then
      echo; echo "== Registro de la app (Linux / Wine / inicio / apagado)"
      grep -h -i -E "linux|wine|iniciar con|consola apagada|apagado" "$L"/ConsoleEnhancer*.log "$L"/app*.log 2>/dev/null | tail -30
    fi
    if [ -f "$L/engine.log" ]; then
      grep -i -E "wine|dlss|ngx|streamline|nvapi|prismanr|dlss 5|generacion|vfg|fsr|xess|error|fallo" "$L/engine.log" | tail -80
    else echo "sin engine.log todavia (abre ConsoleEnhancer una vez)"; fi
    if [ -f "$L/sl.log" ]; then echo; echo "== sl.log (Streamline)"; tail -40 "$L/sl.log"; fi
  } > "$o" 2>&1
  echo "Escrito: $o"
}

case "${1:-}" in
  --diagnostico) diagnostico; exit 0 ;;
  --borrar)
    echo "Se borra $WINEPREFIX, $DEPS y los accesos de ConsoleEnhancer del menu y del inicio de sesion. Nada mas."; read -r -p "Escribe SI para seguir: " r
    if [ "$r" = "SI" ]; then
      rm -rf -- "$WINEPREFIX" "$DEPS" "$PUENTE"; rm -f "$ICONO" "$AUTO_F"; quitar_menu; echo "Borrado."
    else echo "No se ha borrado nada."; fi
    exit 0 ;;
  --sin-menu) quitar_menu; echo "Quitado del menu de aplicaciones (vuelve al abrir el script; para que no: CE_MENU=0)"; exit 0 ;;
esac

command -v "$WINE" >/dev/null 2>&1 || falta "$WINE" "instala Wine 9 o mas nuevo (wine-staging recomendado) o usa CE_WINE con el wine de Proton"
[ -f "$APP/ConsoleEnhancer.exe" ] || falta "ConsoleEnhancer/ConsoleEnhancer.exe" "descomprime el zip entero (la carpeta ConsoleEnhancer va al lado de este script)"

# D3D12 por vkd3d-proton (con DXR para Enhanced RT)
export VKD3D_CONFIG="${VKD3D_CONFIG:-dxr}"
if nvidia_quiere; then
  # NVAPI encendido y DXVK sin esconder la NVIDIA (si no, DXGI dice "AMD" y no hay DLSS)
  export DXVK_ENABLE_NVAPI=1 PROTON_ENABLE_NVAPI=1
  export DXVK_CONFIG="${DXVK_CONFIG:-dxgi.hideNvidiaGpu = False}"
  if [ "${CE_VFG:-0}" = "1" ] && [ -d "$DEPS/nvidia-libs-$NVLIBS_VER/x64/wine" ]; then
    export WINEDLLPATH="$DEPS/nvidia-libs-$NVLIBS_VER/x64/wine${WINEDLLPATH:+:$WINEDLLPATH}"   # (NVML para Wine)
  fi
  # Smooth Motion en Linux es una capa de Vulkan del driver (NVPRESENT); vkd3d-proton presenta por Vulkan, asi que le llega
  if [ "${CE_SMOOTH:-0}" = "1" ]; then
    export NVPRESENT_ENABLE_SMOOTH_MOTION=1
    echo "Smooth Motion del driver encendido (CE_SMOOTH=1): apaga la generacion de fotogramas en la app para no tener dos." >&2
  fi
fi

if [ "${1:-}" = "--preparar" ]; then preparar; exit 0; fi
if [ "$(cat "$WINEPREFIX/.consoleenhancer-listo" 2>/dev/null || echo 0)" != "$VERSION_PREP" ]; then preparar
elif [ -f "$WINEPREFIX/.consoleenhancer-nvidia-parcial" ] && nvidia_quiere; then preparar_nvidia   # (p. ej. ya se ha instalado el NGX del driver)
fi

# La capturadora: Wine ve las de V4L2 (/dev/video*) como capturadoras de DirectShow (qcap)
if ! ls /dev/video* >/dev/null 2>&1; then
  aviso "no hay /dev/video*: Linux no ve ninguna capturadora (UVC). Mira 'v4l2-ctl --list-devices'."
fi

poner_menu

# El puente con la app: el estado del inicio de sesion y nada pedido todavia
mkdir -p "$PUENTE"
if [ -f "$AUTO_F" ]; then echo 1 > "$PUENTE/inicio"; else echo 0 > "$PUENTE/inicio"; fi
rm -f "$PUENTE/apagar"
export CE_LINUX_PUENTE="Z:${PUENTE//\//\\}"   # (Wine: Z: es la raiz de Linux)

cd "$APP"
if [ "${1:-}" = "--ajustes" ]; then
  abrir_app "ConsoleEnhancer Settings.exe" || true
  exit 0
fi

LOOP_PID="$(sonido_loopback)"
[ -n "$LOOP_PID" ] && trap 'kill "$LOOP_PID" 2>/dev/null' EXIT

while :; do
  r=0; abrir_app ConsoleEnhancer.exe "$@" || r=$?
  modo=""
  # solo si la app lo acaba de pedir (consola apagada, tras su aviso), no un fichero viejo
  if [ -f "$PUENTE/apagar" ] && [ -n "$(find "$PUENTE/apagar" -mmin -3 2>/dev/null)" ]; then modo="$(tr -d '\r\n ' < "$PUENTE/apagar")"; fi
  rm -f "$PUENTE/apagar"
  [ -z "$modo" ] && exit $r
  if [ "${CE_APAGAR:-1}" = "0" ]; then echo "La app pide $modo el PC, pero CE_APAGAR=0: no se hace nada"; exit 0; fi
  case "$modo" in
    suspender)
      echo "Consola apagada: suspendiendo el PC (al despertar se vuelve a abrir ConsoleEnhancer)"
      if systemctl suspend; then
        sleep 8   # (systemctl vuelve antes de dormir: que de tiempo a dormirse y a despertar)
        set --   # (al volver, abierta como a mano)
        continue
      fi
      aviso "no se pudo suspender (systemctl suspend): el PC sigue encendido"; notificar "No se pudo suspender el PC"; exit 0 ;;
    apagar)
      echo "Consola apagada: apagando el PC"
      systemctl poweroff || aviso "no se pudo apagar (systemctl poweroff)"; exit 0 ;;
    *) exit $r ;;
  esac
done
