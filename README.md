<p align="center">
  <img src="resources/prisma_512.png" alt="ConsoleEnhancer" width="128">
</p>

<h1 align="center">ConsoleEnhancer</h1>

<p align="center">
  <b>Your console through your PC: one app that sets everything up for you, game by game.</b><br>
  PS5 · Switch 2 · Xbox — via a capture card, on Windows 10 / 11
</p>

<p align="center">
  <a href="https://github.com/IanRog29/ConsoleEnhancer/releases/latest"><img src="https://img.shields.io/github/v/release/IanRog29/ConsoleEnhancer?label=download&sort=semver" alt="Download"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-blue.svg" alt="License: GPL-3.0"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(64--bit)-0078D6.svg" alt="Windows 10/11">
  <a href="https://ko-fi.com/ianrog29"><img src="https://img.shields.io/badge/Ko--fi-support-FF5E5B?logo=ko-fi&logoColor=white" alt="Ko-fi"></a>
</p>

<p align="center">
  <a href="https://github.com/IanRog29/ConsoleEnhancer/releases/latest"><img src="https://img.shields.io/badge/Download-ConsoleEnhancer%202.3-2EA44F?style=for-the-badge&logo=windows&logoColor=white" alt="Download"></a>
  <a href="https://ko-fi.com/ianrog29"><img src="https://img.shields.io/badge/Ko--fi-Support%20this%20project-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Support on Ko-fi"></a>
</p>

<p align="center"><a href="#english">English</a> · <a href="#español">Español</a></p>

---

<a id="english"></a>

## What it is

```
Console ──HDMI──► Capture card ──► PC with ConsoleEnhancer ──HDMI──► TV
```

ConsoleEnhancer shows your console on the TV through your PC. Its main point is **comfort**: you turn the console on and play. The app
recognises the console and the game, loads that game's settings and handles upscaling, frame generation and the rest for you. On top of
that, your graphics card can make the picture sharper and smoother.

## What you get

| | |
|---|---|
| 🎮 **Couch-friendly** | Everything from the controller. The app opens when the console turns on and closes when it turns off; the PC can then rest. |
| 🕹️ **Steam mode** (new in 2.2) | Optional: the PC starts straight into Steam Big Picture behind a black screen (no desktop) and ConsoleEnhancer is one more game in your library, with its own artwork. Turn the console off and you are back in Big Picture. |
| 🧠 **Remembers each game** | It recognises the console and the game you open and loads its profile automatically (PS5 and Switch 2 well tested; Xbox less tested). |
| ⚙️ **No fiddling** | A wizard picks the best setup for your PC, and the app keeps adjusting quality so the game stays smooth. |
| 🔍 **Upscaling** | NVIDIA DLSS Super Resolution (models M, L, K, J, E or automatic), Intel XeSS, AMD FSR 4 / FSR 3.1 (official AMD FSR SDK 2.4.0; FSR 4 on RX 6000 / 7000 and RDNA 2 / 3 iGPUs via FSR4Fast), AMD FSR 1, NVIDIA VFG Upscaling (with NVIDIA's SDK files) or no upscaling. |
| 🪚 **Anti-aliasing** | Enhanced Aliasing (smooths jagged edges and shimmering on fences, grass and thin lines; several levels), FXAA and a dither filter. |
| 🌟 **DLSS 5** (optional) | Extra detail with your own `nvngx_dlssnr.dll` (not included, unofficial; see below). |
| 🎞️ **Frame generation** | NVIDIA Smooth Motion (RTX 40/50), the app's own Enhanced FG (any GPU, x2-x4, quality or low-latency mode), NVIDIA VFG (RTX, with NVIDIA's SDK files), AMD FSR 3 FG and Intel XeSS FG (experimental). |
| ✨ **Extras** | Experimental Enhanced RT lighting, De-Vignette, HDR, VRR, console volume, Bluetooth controllers and headphones. |

**Honest limits**
- Frame generation guesses the in-between frames. With a **60 fps** base it looks good; from a **30 fps** base Enhanced FG shows clear
  visual errors (around characters, the HUD and fast turns). Use it as an option, not as magic.
- Enhanced RT is experimental: it adds shading from the 2D picture, it isn't real ray tracing and won't suit every game.
- Everything adds some delay and needs a capable GPU. Best results: an NVIDIA GeForce RTX.

## Requirements

- Windows 10 (2004 or later) or 11, 64-bit.
- A graphics card with Direct3D 12 (NVIDIA, AMD or Intel).
- A capture card (USB or PCIe) with the console connected.
- A TV or monitor (100 Hz or more for 120 fps frame generation).

## Install and use

1. Download **`ConsoleEnhancer-2.3-windows.zip`** from **[Releases](https://github.com/IanRog29/ConsoleEnhancer/releases/latest)**. Free; if it helps
   you, you can support it on **[Ko-fi](https://ko-fi.com/ianrog29)** ☕.
2. Unzip it into one of your folders (not *Program Files*) and open **`ConsoleEnhancer.exe`**. If Windows warns you: **More info > Run
   anyway** (the exe has no paid certificate).
3. The first time it downloads Intel XeSS and AMD FSR (~330 MB) and a wizard sets everything up.
4. Turn the console on and play. Press the controller's **centre button** (Xbox / PS / HOME) or `Ctrl`+`O` for the settings menu.

Settings and game profiles live in `%LOCALAPPDATA%\ConsoleEnhancer\settings` and carry over to new versions. App options and uninstall:
`ConsoleEnhancer Settings.exe` or the tray icon.

### Linux (experimental)

**`ConsoleEnhancer-2.3-linux.zip`** runs the Windows app with Wine / Proton (`consoleenhancer-wine.sh`: no sudo, its own prefix, menu
entries) or, without Wine, a plain native viewer of the capture card (`consoleenhancer-nativo.sh`, mpv). It has **not been tested on a real
Linux PC**: capture, sound and the NVIDIA features (DLSS, VFG) may not work. `./consoleenhancer-wine.sh --diagnostico` writes a report of
what is there and what is missing. Details in `LEEME-LINUX.txt` inside the zip.

## DLSS 5 (optional)

Not an official NVIDIA feature and **not included**: the app never downloads it. If you already have your own `nvngx_dlssnr.dll`, add it
from the tray icon > **Add DLSS 5**, at your own risk. The app's `engine\PrismaNr.dll` loads it without NVIDIA's NGX check, which
NVIDIA's terms do not allow. Everything else works without it.

**On AMD (experimental, since 2.1):** RX 9000 and desktop RX 6000 (RX 7000 on trial) run the DLSS 5 network with the Mochi runtime;
the model is made on your PC from your own `nvngx_dlssnr.dll` (310.9.16 or 310.8.0) and no NVIDIA file ships. **DLSS 5 on AMD thanks to
[lmxxf (Kien)](https://github.com/lmxxf/dlss5-on-amd-9070xt-porting), mochizuki0323
([DLSSNR-AMD](https://github.com/Overclockers/DLSSNR-AMD)) and [3zwr1 (AMDNR)](https://github.com/3zwr1/AMD-NR---OptiScaler)**, all MIT
(details in THIRD-PARTY.md).

**FSR 4 on AMD RX 6000 / 7000 and integrated RDNA 2 / 3 / 3.5 (experimental, since 2.1):** with **FSR4Fast by
[zgauthier2000](https://github.com/zgauthier2000/fsr4-shader-performance-overrides)** (release `dll-2026-11-22`): AMD's FSR 4 upscaler
DLL modified with rewritten INT8 shaders (GPL-2.0-or-later; AMD's base DLL is MIT). These are **modified AMD binaries, not provided or
endorsed by AMD**. The app picks the build for your GPU (desktop RDNA 2 / RDNA 3, integrated RDNA 2 / RDNA 3) and uses **Exact** (AMD's
picture, faster) by default; **Fast** (lossy: faster, slightly different picture) and **AMD official** are in Settings > "FSR 4 on this
AMD". If it fails, the app goes back to AMD's official FSR. RX 9000 keeps AMD's official FSR 4; NVIDIA and Intel never use it. The
4.1.2 Lite builds (weights taken from AMD's driver) and beta builds are not included. Licences and source: `licenses\amd\FSR4Fast-*`.

## Support

ConsoleEnhancer is free, with no ads or paid version. If it is useful to you, a coffee on Ko-fi helps keep it going:

<a href="https://ko-fi.com/ianrog29"><img src="https://img.shields.io/badge/Ko--fi-Support%20this%20project-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Support on Ko-fi"></a>

## More

- Help and bug reports: [Issues](https://github.com/IanRog29/ConsoleEnhancer/issues) (logs: `%LOCALAPPDATA%\ConsoleEnhancer\settings\logs`).
- Changes: [CHANGELOG.md](CHANGELOG.md) · Developers: run `preparar.bat` ([CONTRIBUTING.md](CONTRIBUTING.md)).
- Legal: GPL-3.0, no warranty, with an extra permission for the NVIDIA / AMD / Intel / Microsoft libraries
  ([LICENSE-EXCEPTION.txt](LICENSE-EXCEPTION.txt), [THIRD-PARTY.md](THIRD-PARTY.md)). It doesn't record, stream or remove HDCP. Brand
  names belong to their owners; not affiliated with any of them. By **IanRog29** and contributors.

---

<a id="español"></a>

## Qué es

```
Consola ──HDMI──► Capturadora ──► PC con ConsoleEnhancer ──HDMI──► Tele
```

ConsoleEnhancer muestra tu consola en la tele a través del PC. Lo principal es la **comodidad**: enciendes la consola y juegas. La app
reconoce la consola y el juego, carga los ajustes de ese juego y se ocupa del reescalado, la generación de fotogramas y lo demás. Además,
tu gráfica puede hacer la imagen más nítida y más fluida.

## Qué te da

| | |
|---|---|
| 🎮 **Desde el sofá** | Todo con el mando. La app se abre al encender la consola y se cierra al apagarla; el PC puede quedarse en reposo. |
| 🕹️ **Modo Steam** (nuevo en la 2.2) | Opcional: el PC arranca directamente en Steam Big Picture tras una pantalla negra (sin escritorio) y ConsoleEnhancer es un juego más de tu biblioteca, con sus propias imágenes. Apagas la consola y vuelves a Big Picture. |
| 🧠 **Recuerda cada juego** | Reconoce la consola y el juego que abres y carga su perfil solo (PS5 y Switch 2 muy probadas; Xbox menos probada). |
| ⚙️ **Sin trastear** | Un asistente elige lo mejor para tu PC y la app sigue ajustando la calidad para que el juego vaya fluido. |
| 🔍 **Reescalado** | NVIDIA DLSS Super Resolution (modelos M, L, K, J, E o automático), Intel XeSS, AMD FSR 4 / FSR 3.1 (AMD FSR SDK 2.4.0 oficial; FSR 4 en RX 6000 / 7000 e integradas RDNA 2 / 3 con FSR4Fast), AMD FSR 1, NVIDIA VFG Upscaling (con los archivos del SDK de NVIDIA) o sin reescalado. |
| 🪚 **Antialiasing** | Enhanced Aliasing (suaviza dientes de sierra y el parpadeo de vallas, hierba y líneas finas; varios niveles), FXAA y un filtro de tramado. |
| 🌟 **DLSS 5** (opcional) | Más detalle con tu propio `nvngx_dlssnr.dll` (no incluido, no oficial; ver abajo). |
| 🎞️ **Generación de fotogramas** | NVIDIA Smooth Motion (RTX 40/50), Enhanced FG propia de la app (cualquier gráfica, x2-x4, modo calidad o baja latencia), NVIDIA VFG (RTX, con los archivos del SDK de NVIDIA), AMD FSR 3 FG e Intel XeSS FG (experimentales). |
| ✨ **Extras** | Iluminación Enhanced RT experimental, De-Vignette, HDR, VRR, volumen de la consola, mandos y auriculares Bluetooth. |

**Límites, con sinceridad**
- La generación de fotogramas se inventa las imágenes intermedias. Con una base de **60 fps** se ve bien; desde **30 fps** Enhanced FG
  tiene errores visibles (alrededor de los personajes, el HUD y los giros rápidos). Es una opción, no magia.
- Enhanced RT es experimental: añade sombreado a partir de la imagen 2D, no es trazado de rayos real y no queda bien en todos los juegos.
- Todo añade algo de retraso y pide una gráfica capaz. Lo mejor: una NVIDIA GeForce RTX.

## Requisitos

- Windows 10 (2004 o posterior) u 11, de 64 bits.
- Una gráfica con Direct3D 12 (NVIDIA, AMD o Intel).
- Una capturadora (USB o PCIe) con la consola conectada.
- Una tele o monitor (100 Hz o más para generar a 120 fps).

## Instalar y usar

1. Descarga **`ConsoleEnhancer-2.3-windows.zip`** de **[Releases](https://github.com/IanRog29/ConsoleEnhancer/releases/latest)**. Es gratis; si te
   ayuda, puedes apoyarlo en **[Ko-fi](https://ko-fi.com/ianrog29)** ☕.
2. Descomprímelo en una carpeta tuya (no en *Archivos de programa*) y abre **`ConsoleEnhancer.exe`**. Si Windows avisa: **Más
   información > Ejecutar de todas formas** (el exe no lleva un certificado de pago).
3. La primera vez baja Intel XeSS y AMD FSR (~330 MB) y un asistente lo deja todo listo.
4. Enciende la consola y juega. El **botón central** del mando (Xbox / PS / HOME) o `Ctrl`+`O` abre el menú de ajustes.

Los ajustes y perfiles de juegos se guardan en `%LOCALAPPDATA%\ConsoleEnhancer\settings` y pasan a las versiones nuevas. Opciones de la
app y desinstalar: `ConsoleEnhancer Settings.exe` o el icono de la bandeja.

### Linux (experimental)

**`ConsoleEnhancer-2.3-linux.zip`** abre la app de Windows con Wine / Proton (`consoleenhancer-wine.sh`: sin sudo, con su propio prefijo y
accesos en el menú) o, sin Wine, un visor nativo sencillo de la capturadora (`consoleenhancer-nativo.sh`, mpv). **No se ha probado en un
Linux de verdad**: la capturadora, el sonido y lo de NVIDIA (DLSS, VFG) pueden no funcionar. `./consoleenhancer-wine.sh --diagnostico`
escribe un informe de lo que hay y lo que falta. Más en `LEEME-LINUX.txt` dentro del zip.

## DLSS 5 (opcional)

No es una función oficial de NVIDIA y **no viene incluido**: la app nunca lo descarga. Si ya tienes tu propio `nvngx_dlssnr.dll`,
añádelo desde el icono de la bandeja > **Añadir DLSS 5**, bajo tu responsabilidad. `engine\PrismaNr.dll` de la app lo carga sin la
comprobación NGX de NVIDIA, cosa que sus términos no permiten. Todo lo demás funciona sin él.

**En AMD (experimental, desde la 2.1):** las RX 9000 y las RX 6000 de sobremesa (las RX 7000, a prueba) hacen la red de DLSS 5 con el
runtime Mochi; el modelo se hace en tu PC desde tu propia `nvngx_dlssnr.dll` (310.9.16 o 310.8.0) y no va ningún archivo de NVIDIA.
**DLSS 5 en AMD gracias a [lmxxf (Kien)](https://github.com/lmxxf/dlss5-on-amd-9070xt-porting), mochizuki0323
([DLSSNR-AMD](https://github.com/Overclockers/DLSSNR-AMD)) y [3zwr1 (AMDNR)](https://github.com/3zwr1/AMD-NR---OptiScaler)**, todo MIT
(detalle en THIRD-PARTY.md).

**FSR 4 en AMD RX 6000 / 7000 e integradas RDNA 2 / 3 / 3.5 (experimental, desde la 2.1):** con **FSR4Fast de
[zgauthier2000](https://github.com/zgauthier2000/fsr4-shader-performance-overrides)** (release `dll-2026-11-22`): la DLL de FSR 4 de
AMD modificada con shaders INT8 reescritos (GPL-2.0-or-later; la DLL base de AMD es MIT). Son **binarios de AMD modificados, que AMD no
proporciona ni avala**. La app elige la de tu gráfica (sobremesa RDNA 2 / RDNA 3, integrada RDNA 2 / RDNA 3) y usa **Exacto** (la imagen
de AMD, más rápido) de serie; **Rápido** (lossy: más rápido, imagen algo distinta) y **Oficial de AMD** están en Ajustes > «FSR 4 en esta
AMD». Si falla, vuelve al FSR oficial de AMD. Las RX 9000 siguen con el FSR 4 oficial; NVIDIA e Intel no lo usan nunca. No van las
versiones 4.1.2 Lite (pesos sacados del driver de AMD) ni las beta. Licencias y fuente: `licenses\amd\FSR4Fast-*`.

## Apoya el proyecto

ConsoleEnhancer es gratis, sin anuncios ni versión de pago. Si te es útil, un café en Ko-fi ayuda a seguir con él:

<a href="https://ko-fi.com/ianrog29"><img src="https://img.shields.io/badge/Ko--fi-Support%20this%20project-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white" alt="Support on Ko-fi"></a>

## Más

- Ayuda y fallos: [Issues](https://github.com/IanRog29/ConsoleEnhancer/issues) (registros: `%LOCALAPPDATA%\ConsoleEnhancer\settings\logs`).
- Cambios: [CHANGELOG.md](CHANGELOG.md) · Desarrolladores: ejecuta `preparar.bat` ([CONTRIBUTING.md](CONTRIBUTING.md)).
- Legal: GPL-3.0, sin garantía, con un permiso adicional para las librerías de NVIDIA / AMD / Intel / Microsoft
  ([LICENSE-EXCEPTION.txt](LICENSE-EXCEPTION.txt), [THIRD-PARTY.md](THIRD-PARTY.md)). No graba, no emite y no quita el HDCP. Las marcas
  son de sus dueños; sin afiliación con ninguno. Por **IanRog29** y colaboradores.
