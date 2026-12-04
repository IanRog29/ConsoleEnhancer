# empaquetar.ps1 - monta la carpeta portable de ConsoleEnhancer (dist\ConsoleEnhancer y, con -Zip, el zip para GitHub Releases)
#
# Lista BLANCA. Va: el lanzador, el motor y sus DLL de NVIDIA Streamline / DLSS / Reflex (redistribuibles dentro de una aplicacion,
# con sus licencias), scripts\components.json, idiomas, recursos, licencias y avisos.
# (2.2.1) Y FSR4Fast: las 8 DLL exact / lossy de zgauthier2000 (DLL de FSR 4 de AMD modificadas, GPL-2.0-or-later + MIT) en
# engine\fsr4fast, sin firma, comprobadas por su SHA-256, con su licencia y su fuente correspondiente (resources\fsr4fast). Nunca las 4.1.2l / beta.
# NO va (y se comprueba al final):
#  - Intel XeSS ni AMD FSR: no los reparte ConsoleEnhancer. La app los baja la primera vez que se abre de sus releases oficiales
#    (con su SHA-256: scripts\components.json, src\Lanzador\Componentes.cs). (1.2.4, SINMPV: mpv ya no se usa ni se baja: la imagen,
#    las capturas y el sonido los hace el motor)
#    (1.2.4 ronda 6: sin Magpie; las DLL de XeSS y FSR que traia salen ahora de los SDK oficiales de Intel y AMD)
#  - nvngx_dlssnr.dll ("DLSS 5": DLL de NVIDIA modificada, sin firma), runtimes\dlssg_sm86 (autofirmado) ni ninguna otra DLL de NVIDIA que
#    no sea de las redistribuibles. (1.2.4) SI va la pieza propia del motor engine\PrismaNr.dll (build_prismanr.bat): carga el archivo
#    que pone el usuario saltandose la comprobacion de NGX (ver README). (1.2.4 ronda 6: sin DLSS FG, ni PrismaFg.dll ni las DLL de DLSS-G)
#  - el ini, logs, data\, games\ ni nada del PC donde se monta; (1.3.1) ni portable.txt: los ajustes van en %LOCALAPPDATA%\ConsoleEnhancer\settings
# Antes: build.bat y build_motor.bat (o preparar.bat). Streamline sale de terceros\streamline (scripts\descargar_dependencias.ps1;
# si falta, se baja, salvo con -SinDescargar).
#
# Uso: powershell -ExecutionPolicy Bypass -File scripts\empaquetar.ps1 [-Zip] [-Version v1.0.0] [-Web https://github.com/<usuario>/ConsoleEnhancer]
#        [-Destino <carpeta>] [-Forzar] [-SinDescargar] [-Streamline <carpeta>]
#  -Zip       ademas dist\ConsoleEnhancer-<Version>.zip (o ConsoleEnhancer.zip) y su .sha256
#  -Version   la version que se escribe en README.txt y en el nombre del zip (la etiqueta de git en GitHub Actions)
#  -Web       la pagina del proyecto (codigo fuente) que se escribe en README.txt y licenses\README.txt
# Datos personales: ademas del usuario y el nombre de este PC, busca las lineas de scripts\privado.txt si existe (no va a git).
param(
    [string]$Raiz = (Split-Path -Parent $PSScriptRoot),
    [string]$Destino = '',
    [string]$Streamline = '',
    [string]$Version = '',
    [string]$Web = 'https://github.com/IanRog29/ConsoleEnhancer',
    [switch]$Forzar,
    [switch]$Zip,
    [switch]$SinDescargar
)
$ErrorActionPreference = 'Stop'
$sw = [Diagnostics.Stopwatch]::StartNew()
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
function Full([string]$p) { return [IO.Path]::GetFullPath($p).TrimEnd('\') }
$Raiz = Full $Raiz
if (-not $Destino) { $Destino = "$Raiz\dist\ConsoleEnhancer" }
$Destino = Full $Destino
$porDefecto = -not $Streamline
if (-not $Streamline) { $Streamline = "$Raiz\terceros\streamline" }
foreach ($o in @($Raiz, $Streamline)) { if ($Destino -ieq (Full $o) -or $Destino.StartsWith((Full $o) + '\', [StringComparison]::OrdinalIgnoreCase)) { if ($Destino.StartsWith("$Raiz\dist\", [StringComparison]::OrdinalIgnoreCase)) { continue }; throw "El destino no puede estar dentro de $o (salvo $Raiz\dist)" } }
$tabla = (Get-Content -LiteralPath "$Raiz\scripts\components.json" -Raw -Encoding UTF8 | ConvertFrom-Json).componentes
$sl = $tabla | Where-Object { $_.nombre -eq 'streamline' }

# ---- Streamline: si falta, se baja (version fija, con su SHA-256) ----
if (-not (Test-Path "$Streamline\bin\x64\sl.interposer.dll")) {
    if ($SinDescargar -or -not $porDefecto) { throw "Falta Streamline en $Streamline (scripts\descargar_dependencias.ps1 -Solo streamline)" }
    Write-Output 'Falta Streamline: scripts\descargar_dependencias.ps1 -Solo streamline'
    & "$PSScriptRoot\descargar_dependencias.ps1" -Raiz $Raiz -Solo streamline
}
foreach ($need in @("$Raiz\bin\ConsoleEnhancer.exe", "$Raiz\bin\engine\ConsoleEnhancerEngine.exe")) { if (-not (Test-Path $need)) { throw "Falta $need (compila con build.bat y build_motor.bat, o preparar.bat)" } }
# (1.2.4) las piezas propias del motor (C++, Visual Studio; PrismaNr con las cabeceras de NGX de scripts\descargar_cabeceras_ngx.ps1)
$propias = @('PrismaNr.dll', 'CeFsrFg.dll', 'PrismaNrAmd.dll')   # (1.2.4 ronda 6, FGMULTI: + CeFsrFg.dll, la FSR FG x3 / x4: codigo MIT de AMD compilado aqui, build_fsrfg.bat) (2.2.1: + PrismaNrAmd.dll, DLSS 5 en AMD, build_prismanramd.bat)
foreach ($d in $propias) { if (-not (Test-Path "$Raiz\bin\engine\$d")) { throw "Falta $Raiz\bin\engine\$d (scripts\descargar_cabeceras_ngx.ps1, build_prismanr.bat, build_fsrfg.bat y build_prismanramd.bat)" } }
# (2.2.1, DLSS 5 en AMD) el runtime Mochi (MochizukiNrRuntime.dll + dlssnr-amd\shaders y rdna2\shaders, MIT, sin modificar: del componente
# AMDNR-Mochi de la release de AMDNR en GitHub; scripts\descargar_dlss5_amd.ps1 lo deja en terceros\dlss5_amd) y la herramienta de modelo
# (bin\engine\amd\dlssnr_extract_model.exe, build_prismanramd.bat). Sin pesos de NVIDIA: el modelo se hace en el PC del usuario
$amdRt = "$Raiz\terceros\dlss5_amd"
foreach ($need in @("$amdRt\MochizukiNrRuntime.dll", "$amdRt\dlssnr-amd\shaders", "$Raiz\bin\engine\amd\dlssnr_extract_model.exe")) { if (-not (Test-Path $need)) { throw "Falta $need (scripts\descargar_dlss5_amd.ps1 y build_prismanramd.bat)" } }
# (2.2.1, FSR4Fast) FSR 4 para AMD RX 6000 / 7000 e integradas RDNA 2 / 3: las 8 DLL exact / lossy de zgauthier2000
# (https://github.com/zgauthier2000/fsr4-shader-performance-overrides, release dll-2026-11-22; DLL de AMD modificadas, GPL-2.0-or-later +
# MIT) en terceros\fsr4fast\<arquitectura>\<variante>, sacadas de los zip de esa release (resources\fsr4fast\SOURCE.txt). Van con su SHA-256
# fijo; NUNCA las 4.1.2l-* (pesos sacados del driver de AMD) ni las beta-*
$f4 = "$Raiz\terceros\fsr4fast"
$f4Sha = @{
    'desktop-r2\exact' = '08dfca86c15bb1d4e8d12740e68df6f054f12434f0d9d254a76387b86a621ea0'; 'desktop-r2\lossy' = '8d462f462efd681aa26b51d6d1217864d907679fa4e6ff4e9381aecdae2ad4fb'
    'desktop-r3\exact' = 'bc0d8dafcebc44f89b98febcd45442f02231f9a5d68f3265b364a04efb96b067'; 'desktop-r3\lossy' = '46786d7d55eae02888d8b999774de5c0a504ce643a492037ce22dc5b72ef5e15'
    'igpu-r2\exact' = 'd30397318cbd0652dc4737b6be79242a5ae7eac3995870b28cf75cfc7cb4c4b1'; 'igpu-r2\lossy' = 'd376cebf14d055f906ea3b17296fa7d59d52e2fc8626c488e63fd4197aa06433'
    'igpu-r3\exact' = 'd4502c7fce211f87d0121df13372c1970d3339ec541497e22251b2a20f82fdf4'; 'igpu-r3\lossy' = '4f96e82fa3334f958b7f9cd2aec36c056c1b51664ebb80593e3326680db966dd'
}
foreach ($k in $f4Sha.Keys) {
    $dll = "$f4\$k\amd_fidelityfx_upscaler_dx12.dll"
    if (-not (Test-Path $dll)) { throw "Falta $dll (los zip de la release dll-2026-11-22 de zgauthier2000/fsr4-shader-performance-overrides; ver resources\fsr4fast\SOURCE.txt)" }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $dll).Hash.ToLowerInvariant() -ne $f4Sha[$k]) { throw "$dll no es la de la release dll-2026-11-22 (SHA-256 distinto)" }
}
foreach ($need in @('LICENSE-GPL-2.0.txt', 'NOTICE.md', 'WHICH-SHOULD-I-CHOOSE.txt', 'WARNING.txt', 'SOURCE.txt')) { if (-not (Test-Path "$Raiz\resources\fsr4fast\$need")) { throw "Falta $Raiz\resources\fsr4fast\$need" } }
# (1.2.3, DEFENDER) la version que llevan los exe en sus propiedades (src\Version.cs) = la del paquete: que no salga una version con los
# exe de otra, ni sin version
$verCs = [regex]::Match((Get-Content -LiteralPath "$Raiz\src\Version.cs" -Raw -Encoding UTF8), 'const string Texto = "([^"]+)"').Groups[1].Value
if (-not $verCs) { throw "No se lee CeVersion.Texto en $Raiz\src\Version.cs" }
foreach ($e in @("$Raiz\bin\ConsoleEnhancer.exe", "$Raiz\bin\ConsoleEnhancer Settings.exe", "$Raiz\bin\engine\ConsoleEnhancerEngine.exe")) {
    $pv = [Diagnostics.FileVersionInfo]::GetVersionInfo($e).ProductVersion
    if ($pv -ne $verCs) { throw "$e lleva la version '$pv' y src\Version.cs dice $verCs`: vuelve a compilar (build.bat y build_motor.bat)" }
}
if ($Version -and $Version.TrimStart('v') -ne $verCs) { throw "El paquete es la $Version y src\Version.cs dice $verCs`: pon CeVersion.Texto = `"$($Version.TrimStart('v'))`" en src\Version.cs, compila otra vez y vuelve a montarlo" }
if (Test-Path $Destino) {
    if (@(Get-ChildItem -LiteralPath $Destino -Force).Count -gt 0) {
        if ($Forzar -and (Test-Path "$Destino\ConsoleEnhancer.exe") -and (Test-Path "$Destino\licenses")) { Remove-Item -LiteralPath $Destino -Recurse -Force }
        else { throw "$Destino ya tiene cosas (con -Forzar se rehace, solo si es un paquete de antes)" }
    }
}
New-Item -ItemType Directory -Force $Destino | Out-Null
$script:n = 0; $script:bytes = 0
function Poner([string]$from, [string]$to) {
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Copy-Item -LiteralPath $from -Destination $to -Force
    $script:n++; $script:bytes += (Get-Item -LiteralPath $from).Length
}
function Texto([string]$to, [string[]]$lineas) {
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    [IO.File]::WriteAllText($to, (($lineas -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($true)))
    $script:n++
}
$verTxt = if ($Version) { $Version } else { '(sin version)' }
$webTxt = if ($Web) { $Web } else { 'la pagina de GitHub del proyecto / the project''s GitHub page' }

# ---- la app ----
Poner "$Raiz\bin\ConsoleEnhancer.exe" "$Destino\ConsoleEnhancer.exe"
# (20-11, CIERRES de Prisma) legacyUnhandledExceptionPolicy: un fallo en un hilo secundario va al log y no cierra la app
Poner "$Raiz\resources\ConsoleEnhancer.exe.config" "$Destino\ConsoleEnhancer.exe.config"
# (1.3.1, AJUSTES) sin portable.txt: los ajustes van en la carpeta del PC (%LOCALAPPDATA%\ConsoleEnhancer\settings), la misma para todas
# las versiones (src\Lanzador\AjustesPc.cs). Hasta la 1.3 el zip lo traia y cada version guardaba los suyos en su data\. Portable: el
# usuario crea un portable.txt (vacio) junto al exe
# (23-11, 1.2.4 SINMPV: sin los lua ni los glsl de mpv: la imagen, las capturas y el sonido los hace el motor)
foreach ($f in @('components.json')) { Poner "$Raiz\scripts\$f" "$Destino\scripts\$f" }
Poner "$Raiz\resources\base.ini" "$Destino\resources\base.ini"
# (1.2.0) el panel de ajustes (sustituye a "Inicio y apagado.bat"): como se usa el PC, apagado, DLSS 5, componentes, desinstalar
Poner "$Raiz\bin\ConsoleEnhancer Settings.exe" "$Destino\ConsoleEnhancer Settings.exe"
Get-ChildItem "$Raiz\languages" -File -Filter *.txt | ForEach-Object { Poner $_.FullName "$Destino\languages\$($_.Name)" }

# ---- el motor y las DLL de produccion de Streamline (firmadas por NVIDIA) ----
Poner "$Raiz\bin\engine\ConsoleEnhancerEngine.exe" "$Destino\engine\ConsoleEnhancerEngine.exe"
foreach ($d in $propias) { Poner "$Raiz\bin\engine\$d" "$Destino\engine\$d" }   # (1.2.4: PrismaNr.dll, codigo propio)
# (2.1.0) sin el auxiliar del mando de la PS5 (puente\, libchiaki): Remote Play quitado
# (1.2.4 ronda 6, QUITAFG: sin sl.dlss_g.dll ni nvngx_dlssg.dll: la app ya no tiene DLSS Frame Generation)
foreach ($d in @('sl.interposer.dll', 'sl.common.dll', 'sl.dlss.dll', 'sl.reflex.dll', 'sl.pcl.dll', 'nvngx_dlss.dll', 'sl.deepdvc.dll', 'nvngx_deepdvc.dll')) {
    Poner "$Streamline\bin\x64\$d" "$Destino\engine\$d"
}
# (2.2.1, DLSS 5 en AMD) engine\amd\: el runtime Mochi sin modificar, sus shaders y la herramienta de modelo (ver arriba y THIRD-PARTY.md)
Poner "$amdRt\MochizukiNrRuntime.dll" "$Destino\engine\amd\MochizukiNrRuntime.dll"
Poner "$Raiz\bin\engine\amd\dlssnr_extract_model.exe" "$Destino\engine\amd\dlssnr_extract_model.exe"
foreach ($f in Get-ChildItem -LiteralPath "$amdRt\dlssnr-amd" -Recurse -File) {
    if ($f.Extension -eq '.bin' -or $f.FullName -like '*\wilsjo2\*' -or $f.FullName -like '*\frame-reuse\*') { continue }   # (ni modelos ni lo que no usa este runtime)
    Poner $f.FullName ("$Destino\engine\amd\dlssnr-amd\" + $f.FullName.Substring("$amdRt\dlssnr-amd\".Length))
}
# (2.2.1, FSR4Fast) engine\fsr4fast\<arquitectura>\<exact|lossy>\amd_fidelityfx_upscaler_dx12.dll (sin cambios), el aviso de lossy junto a ella
# y los textos de licencia y procedencia al lado (y en licenses\amd\, abajo)
foreach ($k in ($f4Sha.Keys | Sort-Object)) {
    Poner "$f4\$k\amd_fidelityfx_upscaler_dx12.dll" "$Destino\engine\fsr4fast\$k\amd_fidelityfx_upscaler_dx12.dll"
    if ($k -like '*\lossy') { Poner "$Raiz\resources\fsr4fast\WARNING.txt" "$Destino\engine\fsr4fast\$k\WARNING.txt" }
}
foreach ($f in @('LICENSE-GPL-2.0.txt', 'NOTICE.md', 'WHICH-SHOULD-I-CHOOSE.txt', 'SOURCE.txt')) { Poner "$Raiz\resources\fsr4fast\$f" "$Destino\engine\fsr4fast\$f" }

# ---- licencias y avisos ----
$lic = "$Destino\licenses"
Poner "$Raiz\LICENSE" "$lic\ConsoleEnhancer-LICENSE.txt"
Poner "$Raiz\LICENSE-EXCEPTION.txt" "$lic\ConsoleEnhancer-LICENSE-EXCEPTION.txt"
Poner "$Raiz\THIRD-PARTY.md" "$lic\THIRD-PARTY.md"
# (2.2.1, DLSS 5 en AMD) las licencias MIT de lmxxf (Kien), DLSSNR-AMD (mochizuki0323), DLSSNR-AMD-Magpie (mcw1988), RenoDX y FSR 1, y el aviso de AMDNR (3zwr1)
Get-ChildItem "$Raiz\src\PrismaNrAmd\licencias" -File | ForEach-Object { Poner $_.FullName "$lic\amd\$($_.Name)" }
# (2.2.1, FSR4Fast) GPL-2.0-or-later, el aviso de AMD (MIT) y de las DLL modificadas, cual elegir, el aviso de lossy y la fuente correspondiente
Poner "$Raiz\resources\fsr4fast\LICENSE-GPL-2.0.txt" "$lic\amd\FSR4Fast-LICENSE-GPL-2.0.txt"
Poner "$Raiz\resources\fsr4fast\NOTICE.md" "$lic\amd\FSR4Fast-NOTICE.md"
Poner "$Raiz\resources\fsr4fast\WHICH-SHOULD-I-CHOOSE.txt" "$lic\amd\FSR4Fast-WHICH-SHOULD-I-CHOOSE.txt"
Poner "$Raiz\resources\fsr4fast\WARNING.txt" "$lic\amd\FSR4Fast-WARNING-lossy.txt"
Poner "$Raiz\resources\fsr4fast\SOURCE.txt" "$lic\amd\FSR4Fast-SOURCE.txt"
# (1.2.4 ronda 6, FGMULTI) engine\CeFsrFg.dll lleva codigo de AMD FidelityFX SDK 1.1.4 (MIT): su aviso de copyright y su licencia
Texto "$lic\AMD-FidelityFX-SDK-1.1.4-LICENSE.txt" @(
    'engine\CeFsrFg.dll: AMD FidelityFX SDK v1.1.4 (frame interpolation + optical flow, DX12 backend), modified by ConsoleEnhancer',
    '(parches\fidelityfx-fi-multi.patch: frames at any time between two real frames). https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK',
    '', 'Copyright (C) 2024 Advanced Micro Devices, Inc.', '',
    'Permission is hereby granted, free of charge, to any person obtaining a copy',
    'of this software and associated documentation files(the "Software"), to deal',
    'in the Software without restriction, including without limitation the rights',
    'to use, copy, modify, merge, publish, distribute, sublicense, and /or sell',
    'copies of the Software, and to permit persons to whom the Software is',
    'furnished to do so, subject to the following conditions :', '',
    'The above copyright notice and this permission notice shall be included in',
    'all copies or substantial portions of the Software.', '',
    'THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR',
    'IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,',
    'FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE',
    'AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER',
    'LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,',
    'OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN',
    'THE SOFTWARE.')
foreach ($f in @('license.txt', '3rd-party-licenses.md', 'nvngx_dlss.license.txt', 'reflex.license.txt')) {
    if (-not (Test-Path "$Streamline\$f")) { throw "Falta la licencia $Streamline\$f (scripts\descargar_dependencias.ps1 -Solo streamline -Forzar)" }
    Poner "$Streamline\$f" "$lic\streamline\$f"
}
Texto "$lic\NVIDIA-NOTICE.txt" @(
    'Componentes de NVIDIA en engine\ / NVIDIA components in engine\',
    '',
    'engine\nvngx_dlss.dll (NVIDIA DLSS Super Resolution) y engine\nvngx_deepdvc.dll (NVIDIA RTX Dynamic Vibrance) son de NVIDIA Corporation',
    'y NO estan bajo la GPL de ConsoleEnhancer: se reparten sin cambios segun la NVIDIA RTX SDKs License (streamline\nvngx_dlss.license.txt).',
    'engine\sl.*.dll son NVIDIA Streamline (MIT, streamline\license.txt); sl.reflex.dll y sl.pcl.dll llevan NVIDIA Reflex (streamline\reflex.license.txt).',
    'Al usarlas aceptas tambien estas condiciones de NVIDIA: solo se usan como parte de ConsoleEnhancer; no se pueden vender, alquilar,',
    'sublicenciar ni repartir sueltas; no se puede hacer ingenieria inversa, descompilarlas o desensamblarlas, ni quitar sus avisos; no se',
    'puede eludir ninguna limitacion tecnica, cifrado o mecanismo de seguridad o autenticacion; NVIDIA las da TAL CUAL, sin garantia de',
    'ningun tipo, y no responde de ningun dano; estan sujetas a las leyes de exportacion de los EE. UU.; NVIDIA conserva todos sus derechos.',
    'DLSS solo funciona con graficas NVIDIA GeForce RTX. ConsoleEnhancer no esta patrocinado ni respaldado por NVIDIA.',
    '',
    'engine\nvngx_dlss.dll (NVIDIA DLSS Super Resolution) and engine\nvngx_deepdvc.dll (NVIDIA RTX Dynamic Vibrance) belong to NVIDIA',
    'Corporation and are NOT covered by ConsoleEnhancer''s GPL: they are redistributed unmodified under the NVIDIA RTX SDKs License',
    '(streamline\nvngx_dlss.license.txt). engine\sl.*.dll are NVIDIA Streamline (MIT, streamline\license.txt); sl.reflex.dll and sl.pcl.dll',
    'contain NVIDIA Reflex (streamline\reflex.license.txt). By using them you also accept these NVIDIA terms: they may only be used as part of',
    'ConsoleEnhancer; they may not be sold, rented, sublicensed or distributed on their own; you may not reverse engineer, decompile or',
    'disassemble them, or remove their notices; you may not bypass, disable or circumvent any technical limitation, encryption, security or',
    'authentication mechanism; NVIDIA provides them AS IS, without warranty of any kind, and is not liable for any damages; they are subject',
    'to U.S. export laws; NVIDIA reserves all rights. DLSS only works on NVIDIA GeForce RTX GPUs. ConsoleEnhancer is not sponsored or',
    'endorsed by NVIDIA.')
$ver = @('# Versiones de los componentes de terceros / third-party component versions (scripts\components.json)', '')
foreach ($c in $tabla) {
    $donde = if ($c.al_abrir) { 'NO va en el paquete: la app lo baja la primera vez de / NOT in the package: downloaded on first start from' } else { 'en el paquete / in the package:' }
    $ver += "$($c.nombre) $($c.version) - $donde"
    $ver += "  $($c.url)"
    $ver += "  sha256 $($c.sha256)"
    $ver += "  licencia / license: $($c.licencia)"
    $ver += "  codigo fuente / source: $($c.fuente)"
}
Texto "$lic\VERSIONS.txt" $ver
$xeC = $tabla | Where-Object { $_.nombre -eq 'xess' }; $fsC = $tabla | Where-Object { $_.nombre -eq 'fsr' }
Texto "$lic\README.txt" @(
    "ConsoleEnhancer $verTxt - licencias y componentes de terceros / licenses and third-party components (detalle: THIRD-PARTY.md)",
    '',
    " - ConsoleEnhancer: GPL-3.0 (ConsoleEnhancer-LICENSE.txt) con un permiso adicional de la seccion 7 para usarlo con las librerias de",
    "   NVIDIA, AMD, Intel y Microsoft (ConsoleEnhancer-LICENSE-EXCEPTION.txt). Codigo fuente: $webTxt",
    '   Incluye: FSR 1 EASU/RCAS y CAS (AMD FidelityFX, MIT), FXAA 3.11 (NVIDIA, BSD-3-Clause) y un filtro derivado de Magpie (GPL-3.0):',
    '   avisos completos en THIRD-PARTY.md.',
    " - NVIDIA Streamline $($sl.version) (engine\sl.*.dll): MIT (streamline\license.txt, 3rd-party-licenses.md).",
    ' - NVIDIA DLSS Super Resolution, RTX Dynamic Vibrance (engine\nvngx_dlss.dll, nvngx_deepdvc.dll): NVIDIA RTX SDKs License',
    '   (streamline\nvngx_dlss.license.txt) y NVIDIA-NOTICE.txt.',
    ' - NVIDIA Reflex (engine\sl.reflex.dll, sl.pcl.dll): streamline\reflex.license.txt.',
    ' - engine\PrismaNr.dll: codigo propio de ConsoleEnhancer (GPL-3.0); carga el archivo que pone el usuario sin la',
    '   comprobacion de NGX de NVIDIA (ver THIRD-PARTY.md) / own code; it loads the user-added file without NVIDIA''s NGX check.',
    ' - engine\CeFsrFg.dll (FSR 3 FG x3 / x4): AMD FidelityFX SDK 1.1.4, MIT, cambiado por ConsoleEnhancer / modified by ConsoleEnhancer',
    '   (AMD-FidelityFX-SDK-1.1.4-LICENSE.txt; el cambio esta en el codigo fuente: parches\fidelityfx-fi-multi.patch).',
    ' - DLSS 5 en AMD / on AMD (experimental): engine\PrismaNrAmd.dll (codigo propio, GPL-3.0) + engine\amd\MochizukiNrRuntime.dll y',
    '   engine\amd\dlssnr-amd\ (runtime Mochi de DLSSNR-AMD, mochizuki0323, MIT, en la version de AMDNR de 3zwr1, sin modificar; RenoDX MIT; FSR 1 MIT)',
    '   y engine\amd\dlssnr_extract_model.exe (herramientas de modelo de mochizuki0323, MIT). Basado en el trabajo de lmxxf (Kien, MIT).',
    '   Licencias: amd\. Sin pesos de NVIDIA: el modelo se hace en tu PC con tu nvngx_dlssnr.dll / no NVIDIA weights: the model is made on your PC.',
    ' - FSR4Fast (engine\fsr4fast\, FSR 4 en AMD RX 6000 / 7000 e integradas RDNA 2 / 3): DLL de FSR 4.1.1 de AMD (SDK 2.3.0, MIT) MODIFICADAS por',
    '   zgauthier2000 (fsr4-shader-performance-overrides, release dll-2026-11-22) con shaders INT8 reescritos, GPL-2.0-or-later; no son de AMD ni',
    '   las avala AMD / AMD DLLs modified by zgauthier2000, not provided or endorsed by AMD. Solo exact y lossy (sin las 4.1.2l). Licencias y fuente',
    '   correspondiente / licences and corresponding source: amd\FSR4Fast-*.',
    ' - NVIDIA VFG (opcional): NVVideoEffects.dll, NVCVImage.dll, nvVFXVideoFrameGeneration.dll, cudart64_12.dll y nvngxruntime.dll NO van en el paquete: las pone',
    '   el usuario en vfx\ y siguen el EULA del SDK de NVIDIA Video Effects / not shipped: the user adds them under NVIDIA''s SDK EULA.',
    '',
    'Bajados por la app la primera vez (NO van en el paquete; cada uno con su licencia, dentro de su carpeta):',
    "Downloaded by the app on first start (NOT in the package; each one keeps its license inside its folder):",
    " - Intel XeSS SDK $($xeC.version) (xess\): $($xeC.licencia). $($xeC.fuente)",
    " - AMD FSR SDK $($fsC.version) (fsr\): $($fsC.licencia). $($fsC.fuente)",
    '',
    'Marcas (NVIDIA, DLSS, Reflex, GeForce RTX, AMD, FSR, FidelityFX, Intel, XeSS, Nintendo, Sony, PlayStation, Microsoft, Xbox...): de sus',
    'duenos; aqui solo describen compatibilidad. ConsoleEnhancer no esta afiliado a ninguno. / Trademarks belong to their owners.',
    'No incluido / not included: nvngx_dlssnr.dll (ver extras\README.txt). Si va / included: engine\PrismaNr.dll, engine\CeFsrFg.dll.')
Texto "$Destino\extras\README.txt" @(
    'Extras NO OFICIALES (no vienen con ConsoleEnhancer y la app funciona entera sin ellos). Solo si ya los tienes:',
    ' - nvngx_dlssnr.dll ("DLSS 5"): DLL de NVIDIA modificada por la comunidad, SIN FIRMA, sin licencia.',
    '   Lo facil: icono de la bandeja > "Anadir DLSS 5 (tu propio archivo)..." (o el boton del ultimo paso del asistente): elige tu',
    '   archivo, la app comprueba que es una DLL de 64 bits, avisa y la copia aqui. "Quitar DLSS 5" la borra. Bajo tu responsabilidad.',
    'Anadir DLSS 5 la busca en ESTE PC si ya la tienes (Descargas, Escritorio, otras carpetas de la app...; solo local) y eliges tu.',
    'Con ella, engine\PrismaNr.dll (codigo propio de la app) la carga sin la comprobacion de NGX de NVIDIA.',
    'ConsoleEnhancer no reparte, no baja ni recomienda nvngx_dlssnr.dll: NVIDIA no la ha publicado asi y su uso puede ir',
    'contra sus condiciones. Si no sabes de donde salen, no los uses.',
    '',
    'UNOFFICIAL extra (not shipped; the app works fully without it): nvngx_dlssnr.dll (community-modified, unsigned NVIDIA DLL).',
    'If you already have it, use tray icon > "Add DLSS 5 (your own file)..." (it checks the file and copies it here) or put it here by',
    'hand (Add DLSS 5 also finds it on THIS PC if you already have it; local only); used at your own risk. With it, the app''s own',
    'engine\PrismaNr.dll loads it without NVIDIA''s NGX check. ConsoleEnhancer does not distribute, download or recommend nvngx_dlssnr.dll.')
Texto "$Destino\README.txt" @(
    "ConsoleEnhancer $verTxt - your console through a capture card, enhanced on your PC / tu consola por la capturadora, mejorada en el PC",
    '',
    'GETTING STARTED: open ConsoleEnhancer.exe. The first time it downloads Intel XeSS and AMD FSR (free components the app uses) from',
    'their official pages (about 330 MB, once; offline: put their zips in a downloads\ folder next to the exe). Then a wizard detects your capture device,',
    'GPU and display, tests picture and sound and picks the best chain for your PC. Run it again from the tray menu, where you can also make',
    'it start with Windows and choose what the PC does when the console is turned off.',
    'SETTINGS AND UNINSTALL: "ConsoleEnhancer Settings.exe" (next to it): how the PC is used, start with Windows, what the PC does',
    'when the console is turned off, DLSS 5 (your own file, in extras\), download the components again, logs and uninstall.',
    'Unzip it into one of your own folders, not Program Files.',
    'YOUR SETTINGS (settings, game profiles, console, language...) are kept on this PC in %LOCALAPPDATA%\ConsoleEnhancer\settings, the same',
    'for every version: a new version unzipped anywhere uses them as they are (logs in its logs\ folder). Start from scratch: close the app',
    'and delete that folder. Keep them next to the exe instead (portable): create an empty portable.txt here.',
    "Help, issues and source code: $webTxt. Licenses: licenses\README.txt. No warranty (GPL-3.0).",
    'DLSS 5: not included and never downloaded. Legal DLSS 5 does not exist today outside NVIDIA''s own games on RTX 50;',
    'whatever you add yourself is yours and at your own risk (extras\README.txt). The app works fully without it. The engine''s own',
    'engine\PrismaNr.dll loads the file you add without NVIDIA''s NGX check, which NVIDIA''s terms do not allow.',
    'ConsoleEnhancer is free and complete. If you find it useful and want to support it (optional): https://ko-fi.com/ianrog29',
    '',
    '--- ESPANOL ---',
    '',
    'EMPEZAR: abre ConsoleEnhancer.exe.',
    ' 1. La primera vez baja Intel XeSS y AMD FSR (componentes libres que usa la app) de sus paginas oficiales: unos 330 MB, una vez.',
    '    Sin internet: pon sus zip (los enlaces salen en esa ventana y en licenses\VERSIONS.txt) en una carpeta downloads\ aqui al lado.',
    ' 2. Luego sale el asistente: detecta la capturadora, la grafica y la pantalla, prueba la imagen y el sonido y elige la mejor cadena',
    '    (DLSS / FSR 1, generacion de fotogramas segun la grafica). Otra vez: menu de la bandeja > Asistente de configuracion.',
    ' 3. En el ultimo paso (o en el menu de la bandeja): abrirse al iniciar Windows y apagar el PC al apagar la consola (con un aviso de',
    '    15 s que se cancela con el mando, una tecla o el raton).',
    'AJUSTES Y DESINSTALAR: "ConsoleEnhancer Settings.exe" (aqui al lado): como se usa el PC, abrirse con Windows, que hace el PC',
    '    al apagar la consola, DLSS 5 (tu propio archivo, en extras\), volver a bajar los componentes, registros y desinstalar.',
    'Descomprime en una carpeta tuya (Documentos, Escritorio, D:\Juegos...), no en Archivos de programa.',
    'TUS AJUSTES (ajustes, perfiles de juegos, consola, idioma...) se guardan en este PC en %LOCALAPPDATA%\ConsoleEnhancer\settings, la misma',
    '    para todas las versiones: una nueva descomprimida donde sea los usa tal cual. Log: settings\logs\consoleenhancer.log y engine.log.',
    '    Empezar de cero: cierra la app y borra esa carpeta. Guardarlos junto al exe (portable): crea aqui un portable.txt vacio.',
    'Requisitos: Windows 10 2004 o posterior (64 bits), .NET Framework 4.8, grafica con Direct3D 12, una capturadora.',
    "Ayuda, problemas y codigo fuente: $webTxt",
    'Licencias: licenses\README.txt. Extras no oficiales: extras\README.txt. Sin garantia (GPL-3.0).',
    'DLSS 5: no viene ni se baja nunca. DLSS 5 legal hoy no existe fuera de los juegos de NVIDIA en RTX 50; lo que',
    'anadas tu es tuyo y bajo tu responsabilidad (extras\README.txt). La app funciona entera sin el. La pieza propia del motor',
    'engine\PrismaNr.dll carga el archivo que pones tu sin la comprobacion de NGX de NVIDIA, cosa que sus terminos no permiten.',
    'ConsoleEnhancer es gratis y completo. Si te es util y quieres apoyarlo (opcional): https://ko-fi.com/ianrog29')

# ---- comprobaciones ----
$noVan = @('nvngx_dlssnr.dll', 'DLSSNR-DLL-Options.zip', 'NGX_OTA_Switch.bat', 'switch2.ini', 'consoleenhancer.ini', 'hardware.txt', 'mpv.exe', 'Magpie.exe', 'PrismaNrTest.exe',
            'portable.txt',   # (1.3.1, AJUSTES: sin el, los ajustes en la carpeta del PC)
            'libxess.dll', 'libxess_fg.dll', 'libxell.dll', 'amd_fidelityfx_loader_dx12.dll',   # (1.2.4 ronda 6: XeSS / FSR los baja la app)
            'PrismaFg.dll', 'sl.dlss_g.dll', 'nvngx_dlssg.dll',   # (1.2.4 ronda 6: sin DLSS FG)
            'NVVideoEffects.dll', 'NVCVImage.dll', 'nvVFXVideoFrameGeneration.dll', 'cudart64_12.dll', 'nvngxruntime.dll')   # (1.3.5 ronda 13: NVIDIA VFG, las DLL del SDK las pone el usuario en vfx)
$malos = @(Get-ChildItem -LiteralPath $Destino -Recurse -File -Force | Where-Object { $_.Name -in $noVan -or $_.FullName -like '*dlssg_sm86*' -or $_.FullName -like '*\games\*' -or $_.FullName -like '*\data\*' -or $_.FullName -like "$Destino\magpie\*" -or $_.Extension -in @('.log', '.pdb', '.obj', '.zip') -or ($_.FullName -like "$Destino\engine\amd\*" -and $_.Extension -in @('.bin', '.delta', '.pak', '.nrp')) })   # (2.2.1: ni modelos ni datos sacados de los pesos de NVIDIA en engine\amd)
if ($malos.Count -gt 0) { throw ("En el paquete hay lo que no debe: " + (($malos | ForEach-Object { $_.FullName }) -join ', ')) }
# (2.2.1, FSR4Fast) en engine\fsr4fast solo las 8 DLL exact / lossy con su SHA-256 (ni 4.1.2l-* con pesos del driver de AMD, ni beta-*)
foreach ($f in Get-ChildItem -LiteralPath "$Destino\engine\fsr4fast" -Recurse -File) {
    $rel = $f.FullName.Substring("$Destino\engine\fsr4fast\".Length)
    if ($rel -match '4\.1\.2l|beta') { throw "FSR4Fast: $rel no debe ir (4.1.2l / beta)" }
    if ($f.Extension -eq '.dll') {
        $k = Split-Path $rel -Parent
        if (-not $f4Sha.ContainsKey($k) -or (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant() -ne $f4Sha[$k]) { throw "FSR4Fast: $rel no es una de las 8 DLL de dll-2026-11-22" }
    }
}
# Solo DLL firmadas por NVIDIA, salvo la propia del motor (las nuestras: los exe y PrismaNr.dll en engine\)
foreach ($f in Get-ChildItem -LiteralPath $Destino -Recurse -File | Where-Object { $_.Extension -eq '.dll' -and -not ($propias -contains $_.Name -and $_.DirectoryName -eq "$Destino\engine") -and -not ($_.Name -eq 'MochizukiNrRuntime.dll' -and $_.DirectoryName -eq "$Destino\engine\amd") -and -not ($_.Name -eq 'amd_fidelityfx_upscaler_dx12.dll' -and $_.DirectoryName -like "$Destino\engine\fsr4fast\*") }) {   # (2.2.1: FSR4Fast, sin firma: comprobadas por su SHA-256 abajo)   # (2.2.1: el runtime Mochi va firmado por AMDNR, MIT)
    $s = Get-AuthenticodeSignature -LiteralPath $f.FullName
    if ($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notmatch 'NVIDIA') { throw "DLL sin la firma valida de NVIDIA: $($f.FullName) ($($s.Status))" }
}
# Nada de este PC: el usuario de Windows, el nombre del equipo, la carpeta de usuario y scripts\privado.txt, en los exe propios y en los textos
$personal = @($env:USERNAME, $env:COMPUTERNAME, $env:USERPROFILE)
if (Test-Path "$Raiz\scripts\privado.txt") { $personal += @(Get-Content -LiteralPath "$Raiz\scripts\privado.txt" -Encoding UTF8 | Where-Object { $_ -and -not $_.StartsWith('#') } | ForEach-Object { $_.Trim() }) }
$personal = @($personal | Where-Object { $_ -and $_.Length -ge 3 } | Select-Object -Unique)
$mirar = @("$Destino\ConsoleEnhancer.exe", "$Destino\engine\ConsoleEnhancerEngine.exe", "$Destino\engine\PrismaNr.dll", "$Destino\engine\CeFsrFg.dll") + @(Get-ChildItem -LiteralPath $Destino -Recurse -File | Where-Object { $_.Extension -in @('.txt', '.ini', '.lua', '.glsl', '.conf', '.config', '.md', '.json') -and $_.FullName -notlike "$lic\streamline\*" } | ForEach-Object { $_.FullName })
$avisos = 0
foreach ($e in $mirar) {
    $b = [IO.File]::ReadAllBytes($e)
    $u = [Text.Encoding]::Unicode.GetString($b); $a = [Text.Encoding]::UTF8.GetString($b)
    foreach ($p in $personal) {
        if ($u.IndexOf($p, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $a.IndexOf($p, [StringComparison]::OrdinalIgnoreCase) -ge 0) { Write-Output ("AVISO: un dato de este PC dentro de " + $e.Substring($Destino.Length + 1)); $avisos++ }
    }
}
$firmas = @{}
foreach ($f in Get-ChildItem -LiteralPath $Destino -Recurse -File | Where-Object { $_.Extension -in @('.dll', '.exe') }) {
    $s = Get-AuthenticodeSignature -LiteralPath $f.FullName
    $quien = if ($s.SignerCertificate) { ($s.SignerCertificate.Subject -split ',')[0] -replace '^CN=', '' } else { 'sin firma' }
    $k = "$($s.Status) / $quien"; if (-not $firmas.ContainsKey($k)) { $firmas[$k] = New-Object Collections.Generic.List[string] }; $firmas[$k].Add($f.Name)
}
Write-Output ("Paquete: $Destino - $script:n ficheros, {0:N0} MB, {1:N1} s" -f ($script:bytes / 1MB), $sw.Elapsed.TotalSeconds)
foreach ($d in Get-ChildItem -LiteralPath $Destino -Directory) { $s = (Get-ChildItem -LiteralPath $d.FullName -Recurse -File | Measure-Object Length -Sum).Sum; Write-Output ("  {0,-10} {1,8:N1} MB" -f $d.Name, ($s / 1MB)) }
foreach ($k in ($firmas.Keys | Sort-Object)) { Write-Output ("  firma {0}: {1}" -f $k, (($firmas[$k] | Sort-Object) -join ', ')) }
if ($avisos -gt 0) { throw "$avisos datos de este PC en el paquete (arriba): quitalos antes de publicarlo" }
Write-Output 'Comprobado: nada no redistribuible, ni mpv ni XeSS / FSR (estos los baja la app), solo DLL firmadas por NVIDIA (y las propias del motor) y ningun dato de este PC'
if ($Zip) {
    $z = "$(Split-Path $Destino)\ConsoleEnhancer$(if ($Version) { '-' + $Version }).zip"
    if (Test-Path $z) { Remove-Item -LiteralPath $z -Force }
    # (a mano y no con ZipFile.CreateFromDirectory: el .NET de PowerShell 5.1 escribe las rutas con '\', y el formato zip pide '/')
    $fs = [IO.File]::Open($z, [IO.FileMode]::CreateNew)
    try {
        $za = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($f in Get-ChildItem -LiteralPath $Destino -Recurse -File | Sort-Object FullName) {
                $nombre = $f.FullName.Substring($Destino.Length + 1).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $f.FullName, $nombre, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $za.Dispose() }
    } finally { $fs.Dispose() }
    $h = (Get-FileHash -Algorithm SHA256 -LiteralPath $z).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$z.sha256", "$h  $(Split-Path $z -Leaf)`n", (New-Object Text.UTF8Encoding($false)))
    Write-Output ("Zip: $z {0:N0} MB, sha256 $h" -f ((Get-Item $z).Length / 1MB))
    # (1.2.3, DEFENDER) el SHA-256 de cada fichero del paquete, al lado del zip (el CI lo sube a la Release): para comprobar una copia
    # o mandar un falso positivo a Microsoft / a un antivirus con los ficheros exactos
    $lista = "$(Split-Path $z)\$([IO.Path]::GetFileNameWithoutExtension($z)).files.sha256"
    $lineas = foreach ($f in Get-ChildItem -LiteralPath $Destino -Recurse -File | Sort-Object FullName) {
        (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant() + '  ' + $f.FullName.Substring($Destino.Length + 1).Replace('\', '/')
    }
    [IO.File]::WriteAllText($lista, (($lineas -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
    Write-Output "SHA-256 de cada fichero: $lista"
}
