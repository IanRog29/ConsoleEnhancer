# descargar_fsr4fast.ps1 - (2.2.1, FSR4Fast) baja de la release oficial dll-2026-11-22 de zgauthier2000/fsr4-shader-performance-overrides
# los 4 zip (rx6000 / rx7000 / igpu rdna2 / igpu rdna3, con el SHA-256 que publica GitHub, el de resources\fsr4fast\SOURCE.txt) y deja en
# terceros\fsr4fast\<arquitectura>\<exact|lossy>\amd_fidelityfx_upscaler_dx12.dll SOLO las 8 DLL que reparte ConsoleEnhancer, sin
# modificar: cada una se reconoce por su SHA-256 (la misma lista que scripts\empaquetar.ps1), no por su ruta dentro del zip. Nunca las
# 4.1.2l-* (pesos sacados del driver de AMD) ni las beta-*: no estan en la lista. Lo usa GitHub Actions al montar el zip de una version.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\descargar_fsr4fast.ps1 [-Raiz <repo>]
param([string]$Raiz = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # (05-12) con la barra de progreso Invoke-WebRequest de PowerShell 5.1 baja los 400 MB muchisimo mas lento
Add-Type -AssemblyName System.IO.Compression.FileSystem
$base = 'https://github.com/zgauthier2000/fsr4-shader-performance-overrides/releases/download/dll-2026-11-22'
$zips = [ordered]@{
    'desktop-r2' = @('fsr4.1.2-cyboman-rx6000-2026-11-22.zip', '2d81d93647e5c78c04401cf1437bd706e2c634ac72ed051817571c5c98be7d15')
    'desktop-r3' = @('fsr4.1.2-cyboman-rx7000-2026-11-22.zip', '734ad03724776cd79e324e97bee8b55bd645a79f8f79e57b580d6a5bb3f8e826')
    'igpu-r2'    = @('fsr4.1.2-igpu-cyboman-rdna2-2026-11-22.zip', '882e92490c46a37f4a63b60897f794b2016020e69d9a41a35ca8cf1238bf917a')
    'igpu-r3'    = @('fsr4.1.2-igpu-cyboman-rdna3-2026-11-22.zip', 'd56a5c473b33ad7197beb52a09ee6a664abe6d84c29044068564c27962912e7d')
}
$dlls = @{
    'desktop-r2\exact' = '08dfca86c15bb1d4e8d12740e68df6f054f12434f0d9d254a76387b86a621ea0'; 'desktop-r2\lossy' = '8d462f462efd681aa26b51d6d1217864d907679fa4e6ff4e9381aecdae2ad4fb'
    'desktop-r3\exact' = 'bc0d8dafcebc44f89b98febcd45442f02231f9a5d68f3265b364a04efb96b067'; 'desktop-r3\lossy' = '46786d7d55eae02888d8b999774de5c0a504ce643a492037ce22dc5b72ef5e15'
    'igpu-r2\exact' = 'd30397318cbd0652dc4737b6be79242a5ae7eac3995870b28cf75cfc7cb4c4b1'; 'igpu-r2\lossy' = 'd376cebf14d055f906ea3b17296fa7d59d52e2fc8626c488e63fd4197aa06433'
    'igpu-r3\exact' = 'd4502c7fce211f87d0121df13372c1970d3339ec541497e22251b2a20f82fdf4'; 'igpu-r3\lossy' = '4f96e82fa3334f958b7f9cd2aec36c056c1b51664ebb80593e3326680db966dd'
}
$dst = "$Raiz\terceros\fsr4fast"
$cache = "$Raiz\terceros\_descargas"
New-Item -ItemType Directory -Force $cache | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$sha = [Security.Cryptography.SHA256]::Create()
foreach ($arq in $zips.Keys) {
    $nombre, $zsha = $zips[$arq]
    $zip = "$cache\$nombre"
    if (-not (Test-Path $zip) -or (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower() -ne $zsha) {
        Write-Output "Bajando $base/$nombre"
        Invoke-WebRequest -Uri "$base/$nombre" -OutFile "$zip.parcial" -UseBasicParsing
        Move-Item -Force "$zip.parcial" $zip
    }
    $h = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
    if ($h -ne $zsha) { throw "$nombre no es el de la release dll-2026-11-22 (SHA-256 $h, se esperaba $zsha)" }
    $buscadas = @{}
    foreach ($v in @('exact', 'lossy')) { $buscadas[$dlls["$arq\$v"]] = $v }
    $hechas = @{}
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($e in $z.Entries) {
            if ($e.Name -ne 'amd_fidelityfx_upscaler_dx12.dll') { continue }
            $ms = New-Object IO.MemoryStream
            $s = $e.Open(); try { $s.CopyTo($ms) } finally { $s.Dispose() }
            $bytes = $ms.ToArray()
            $eh = ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLower()
            if (-not $buscadas.ContainsKey($eh)) { continue }
            $v = $buscadas[$eh]
            New-Item -ItemType Directory -Force "$dst\$arq\$v" | Out-Null
            [IO.File]::WriteAllBytes("$dst\$arq\$v\amd_fidelityfx_upscaler_dx12.dll", $bytes)
            $hechas[$v] = $e.FullName
        }
    } finally { $z.Dispose() }
    foreach ($v in @('exact', 'lossy')) {
        if (-not $hechas.ContainsKey($v)) { throw "$nombre no trae la DLL $arq\$v con el SHA-256 $($dlls["$arq\$v"])" }
        Write-Output "  $arq\$v <- $($hechas[$v])"
    }
}
Write-Output "FSR4Fast: las 8 DLL en $dst"
