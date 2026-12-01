# ConsoleEnhancer

[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/IanRog29/ConsoleEnhancer?label=download&sort=semver)](https://github.com/IanRog29/ConsoleEnhancer/releases)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%2F%2011%20(64--bit)-0078D6.svg)](#requirements)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-support%20the%20project-FF5E5B?logo=ko-fi&logoColor=white)](https://ko-fi.com/ianrog29)

English · [Español](#español)

**Play your console through your PC and make it look and feel better.** ConsoleEnhancer takes the picture of your PS5, Switch 2 or
Xbox from a capture card, improves it with your graphics card and sends it to your TV, with as little delay as possible.

```
Console ──HDMI──► Capture card ──► PC with ConsoleEnhancer ──HDMI──► TV
```

## Why use it

- **Sharper picture**: upscaling to 4K with NVIDIA DLSS, Intel XeSS or AMD FSR, plus anti-aliasing for jagged edges.
- **Smoother motion**: frame generation turns 30 fps into 60 and 60 into 120 (Enhanced FG, NVIDIA Smooth Motion, FSR 3 FG and more).
- **Extra effects** (optional, experimental): Enhanced RT adds soft shadows and bounced light; "DLSS 5" adds detail if you have the file.
- **Made for the couch**: everything is done with your controller. Turn the console on and the app opens by itself; turn it off and the
  app closes and the PC can rest.
- **Settings per game**: it recognises the game you open (PS5 and Switch 2) and loads its own settings.
- **It adapts to your PC**: it measures what your graphics card can do and adjusts quality so the game stays smooth.
- **Free and open source** (GPL-3.0). No ads, no paid version, nothing sent anywhere.

## Requirements

- Windows 10 (2004 or later) or Windows 11, 64-bit.
- A graphics card with Direct3D 12 (NVIDIA, AMD or Intel). Best results: NVIDIA GeForce RTX.
- A capture card (USB or PCIe) with your console connected to it.
- A TV or monitor. For 120 fps frame generation: a 100 Hz or faster screen.

## Install

1. Download the latest **`ConsoleEnhancer-vX.Y.Z.zip`** from **[Releases](https://github.com/IanRog29/ConsoleEnhancer/releases)**
   (not the green "Code" button, that is the source code).
2. Unzip it into one of your folders (Documents, Desktop, `D:\Games`...), not *Program Files*.
3. Open **`ConsoleEnhancer.exe`**. If Windows says *"Windows protected your PC"*: **More info > Run anyway** (the exe is not signed
   with a paid certificate).
4. The first time it downloads Intel XeSS and AMD FSR from their official pages (about 205 MB, once). Then a wizard detects your
   capture card, console and screen, tests picture and sound and picks the best settings for your PC.

Your settings and game profiles are kept in `%LOCALAPPDATA%\ConsoleEnhancer\settings`, so a new version keeps them.

## How to use it

- **Turn on the console**: the picture appears on the TV through the app.
- **Open the settings menu**: press the controller's centre button (Xbox / PS / HOME) or `Ctrl`+`O`. There you choose capture
  resolution, fps mode (30 / 40 / 60 / 120), frame generation, upscaler, DLSS 5, Enhanced RT, anti-aliasing and the console volume.
  Move with the D-pad, change values with left / right, **Apply** to save. After applying, a short loading screen measures what fits
  on your PC.
- **Each game remembers its settings** automatically.
- **App options** (start with Windows, what the PC does when the console turns off, uninstall): open `ConsoleEnhancer Settings.exe`
  or right-click the tray icon.

## DLSS 5 (optional)

"DLSS 5" is not an official NVIDIA feature and is **not included**: the app never downloads it or says where to get it. If you already
have your own `nvngx_dlssnr.dll`, add it from the tray icon > **Add DLSS 5 (your own file)**, at your own risk. Everything else works
without it. The app's own `engine\PrismaNr.dll` loads that file without NVIDIA's NGX check, which NVIDIA's terms do not allow.

## Help and support

- Problems or ideas: [Issues](https://github.com/IanRog29/ConsoleEnhancer/issues). The logs are in
  `%LOCALAPPDATA%\ConsoleEnhancer\settings\logs`.
- What changed in each version: [CHANGELOG.md](CHANGELOG.md).
- If you like it, you can support it on [Ko-fi](https://ko-fi.com/ianrog29) (optional).

## Legal

ConsoleEnhancer is free software under the **GPL-3.0** ([`LICENSE`](LICENSE)), without any warranty, with an extra permission to use
the NVIDIA, AMD, Intel and Microsoft libraries ([`LICENSE-EXCEPTION.txt`](LICENSE-EXCEPTION.txt)). Third-party components and their
licenses: [`THIRD-PARTY.md`](THIRD-PARTY.md) and `licenses\` in the zip. The zip includes NVIDIA Streamline / DLSS / Reflex DLLs,
unmodified and signed by NVIDIA, and `engine\CeFsrFg.dll` (AMD FidelityFX SDK frame interpolation, MIT). It does not include
`nvngx_dlssnr.dll` or any modified NVIDIA file. It does not record, stream or remove HDCP. NVIDIA, DLSS, AMD, FSR, Intel, XeSS,
Nintendo, PlayStation, Xbox and Windows are trademarks of their owners; ConsoleEnhancer is not affiliated with any of them.
Created by **IanRog29** and contributors.

## For developers

Built with the C# compiler that ships with Windows (.NET Framework 4.8, C# 5): run **`preparar.bat`** to download the dependencies,
build everything and run the tests (`preparar.bat paquete` also makes the release zip). Details: [CONTRIBUTING.md](CONTRIBUTING.md),
[DISENO.md](DISENO.md), `build.bat`, `build_motor.bat` and `scripts\empaquetar.ps1`.

---

<a id="español"></a>

# Español

**Juega a tu consola a través del PC y que se vea y se mueva mejor.** ConsoleEnhancer coge la imagen de tu PS5, Switch 2 o Xbox por una
capturadora, la mejora con tu gráfica y la manda a la tele con el menor retraso posible.

```
Consola ──HDMI──► Capturadora ──► PC con ConsoleEnhancer ──HDMI──► Tele
```

## Para qué sirve

- **Imagen más nítida**: sube la imagen a 4K con NVIDIA DLSS, Intel XeSS o AMD FSR, y quita los dientes de sierra.
- **Más fluidez**: la generación de fotogramas pasa de 30 a 60 fps y de 60 a 120 (Enhanced FG, NVIDIA Smooth Motion, FSR 3 FG y más).
- **Efectos extra** (opcionales, experimentales): Enhanced RT añade sombras suaves y luz rebotada; «DLSS 5» añade detalle si tienes el
  archivo.
- **Pensada para el sofá**: todo con el mando. Enciendes la consola y la app se abre sola; la apagas y la app se cierra y el PC descansa.
- **Ajustes por juego**: reconoce el juego que abres (PS5 y Switch 2) y pone sus ajustes.
- **Se adapta a tu PC**: mide lo que da tu gráfica y ajusta la calidad para que el juego vaya fluido.
- **Gratis y de código abierto** (GPL-3.0). Sin anuncios, sin versión de pago, no envía nada a ningún sitio.

## Requisitos

- Windows 10 (2004 o posterior) o Windows 11, de 64 bits.
- Una gráfica con Direct3D 12 (NVIDIA, AMD o Intel). Lo mejor: NVIDIA GeForce RTX.
- Una capturadora (USB o PCIe) con la consola conectada.
- Una tele o monitor. Para generar a 120 fps: una pantalla de 100 Hz o más.

## Instalar

1. Descarga el último **`ConsoleEnhancer-vX.Y.Z.zip`** de **[Releases](https://github.com/IanRog29/ConsoleEnhancer/releases)** (no el
   botón verde «Code», que es el código fuente).
2. Descomprímelo en una carpeta tuya (Documentos, Escritorio, `D:\Juegos`...), no en *Archivos de programa*.
3. Abre **`ConsoleEnhancer.exe`**. Si Windows dice *«Windows protegió su PC»*: **Más información > Ejecutar de todas formas** (el exe no
   lleva un certificado de pago).
4. La primera vez baja Intel XeSS y AMD FSR de sus páginas oficiales (unos 205 MB, una vez). Luego un asistente detecta la capturadora,
   la consola y la pantalla, prueba la imagen y el sonido y elige lo mejor para tu PC.

Tus ajustes y perfiles de juegos se guardan en `%LOCALAPPDATA%\ConsoleEnhancer\settings`: una versión nueva los conserva.

## Cómo se usa

- **Enciende la consola**: la imagen sale en la tele a través de la app.
- **Abre el menú de ajustes**: botón central del mando (Xbox / PS / HOME) o `Ctrl`+`O`. Ahí eliges la resolución de captura, el modo
  de fps (30 / 40 / 60 / 120), la generación de fotogramas, el escalador, DLSS 5, Enhanced RT, el antialiasing y el volumen de la
  consola. Muévete con la cruceta, cambia valores con izquierda / derecha y pulsa **Aplicar**. Tras aplicar, una pantalla de carga corta
  mide lo que cabe en tu PC.
- **Cada juego recuerda sus ajustes** solo.
- **Opciones de la app** (abrirse con Windows, qué hace el PC al apagar la consola, desinstalar): abre `ConsoleEnhancer Settings.exe` o
  el menú del icono de la bandeja.

## DLSS 5 (opcional)

«DLSS 5» no es una función oficial de NVIDIA y **no viene incluido**: la app nunca lo descarga ni dice de dónde sacarlo. Si ya tienes tu
propio `nvngx_dlssnr.dll`, añádelo desde el icono de la bandeja > **Añadir DLSS 5 (tu propio archivo)**, bajo tu responsabilidad. Todo
lo demás funciona sin él. La pieza propia de la app `engine\PrismaNr.dll` carga ese archivo sin la comprobación NGX de NVIDIA, cosa que
sus términos no permiten.

## Ayuda y apoyo

- Problemas o ideas: [Issues](https://github.com/IanRog29/ConsoleEnhancer/issues). Los registros están en
  `%LOCALAPPDATA%\ConsoleEnhancer\settings\logs`.
- Qué cambia en cada versión: [CHANGELOG.md](CHANGELOG.md).
- Si te gusta, puedes apoyarlo en [Ko-fi](https://ko-fi.com/ianrog29) (opcional).

## Aviso legal

ConsoleEnhancer es software libre bajo la **GPL-3.0** ([`LICENSE`](LICENSE)), sin ninguna garantía, con un permiso adicional para usar
las librerías de NVIDIA, AMD, Intel y Microsoft ([`LICENSE-EXCEPTION.txt`](LICENSE-EXCEPTION.txt)). Componentes de terceros y sus
licencias: [`THIRD-PARTY.md`](THIRD-PARTY.md) y `licenses\` en el zip. El zip lleva las DLL de NVIDIA Streamline / DLSS / Reflex, sin
cambios y firmadas por NVIDIA, y `engine\CeFsrFg.dll` (la interpolación de AMD FidelityFX SDK, MIT). No lleva `nvngx_dlssnr.dll` ni
ningún archivo de NVIDIA modificado. No graba, no emite y no quita el HDCP. NVIDIA, DLSS, AMD, FSR, Intel, XeSS, Nintendo,
PlayStation, Xbox y Windows son marcas de sus dueños; ConsoleEnhancer no está afiliado a ninguno. Creado por **IanRog29** y sus
colaboradores.

## Para desarrolladores

Se compila con el compilador de C# que trae Windows (.NET Framework 4.8, C# 5): ejecuta **`preparar.bat`** para bajar las dependencias,
compilarlo todo y pasar las pruebas (`preparar.bat paquete` también monta el zip). Detalles: [CONTRIBUTING.md](CONTRIBUTING.md),
[DISENO.md](DISENO.md), `build.bat`, `build_motor.bat` y `scripts\empaquetar.ps1`.
