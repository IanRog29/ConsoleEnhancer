# descargar_dlss5_amd.ps1 - (2.2.1, DLSS 5 en AMD) baja el runtime Mochi de su release oficial y deja en terceros\dlss5_amd\ SOLO lo que
# reparte ConsoleEnhancer (lista blanca), sin modificar:
#   - MochizukiNrRuntime.dll: el runtime Mochi de DLSSNR-AMD (mochizuki0323, MIT) en la version de AMDNR (3zwr1), componente
#     AMDNR-Mochi 0.1.0 de la release Alpha0.3.5.8.30 de https://github.com/3zwr1/AMD-NR---OptiScaler (SHA-256 del zip comprobado)
#   - dlssnr-amd\shaders\ y dlssnr-amd\rdna2\shaders\: los shaders de la red (SPIR-V / HLSL, sin pesos), con RenoDX (MIT) y FSR 1 (MIT)
#   - Licenses\: sus licencias MIT
# NO se copia nada sacado de los pesos de NVIDIA (los CC_*_OPTIMIZED\ con sus .delta / .bin), ni los registros ACO (dlssnr-amd\aco), ni el
# extractor de AMDNR (ConsoleEnhancer compila el de mochizuki0323 desde su codigo MIT: build_prismanramd.bat), ni lo que este runtime no usa
# (wilsjo2, frame-reuse). El modelo lo hace cada usuario en su PC desde su propia nvngx_dlssnr.dll.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\descargar_dlss5_amd.ps1 [-Raiz <repo>]
param([string]$Raiz = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$url = 'https://github.com/3zwr1/AMD-NR---OptiScaler/releases/download/Alpha0.3.5.8.30/AMDNR-Mochi-0.1.0-component.zip'
$sha = 'dc6ed1a38ec9e8a3f7cdd03f5fa7654c4d79ba211c5551a8e5a72c8dd67997a9'
$dllSha = 'e179867c52e18178ecd4b8fb0e7412ad5ee55eb282681646a839aa638c437b15'
$dst = "$Raiz\terceros\dlss5_amd"
$zip = "$Raiz\terceros\_descargas\AMDNR-Mochi-0.1.0-component.zip"
New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
if (-not (Test-Path $zip) -or (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower() -ne $sha) {
    Write-Output "Bajando $url"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile "$zip.parcial" -UseBasicParsing
    Move-Item -Force "$zip.parcial" $zip
}
$h = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
if ($h -ne $sha) { throw "El zip no es el esperado (SHA-256 $h)" }
if (Test-Path $dst) { Remove-Item -LiteralPath $dst -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::OpenRead($zip)
$n = 0
try {
    foreach ($e in $z.Entries) {
        $p = $e.FullName
        if ($p.EndsWith('/')) { continue }
        $va = ($p -eq 'MochizukiNrRuntime.dll') -or $p.StartsWith('Licenses/') -or $p.StartsWith('dlssnr-amd/rdna2/') -or
              ($p.StartsWith('dlssnr-amd/shaders/') -and $p -notlike '*/wilsjo2/*' -and $p -notlike '*/frame-reuse/*')
        if (-not $va -or $p.EndsWith('.bin') -or $p.EndsWith('.delta')) { continue }
        $out = Join-Path $dst ($p.Replace('/', '\'))
        New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
        $n++
    }
}
finally { $z.Dispose() }
$hd = (Get-FileHash "$dst\MochizukiNrRuntime.dll" -Algorithm SHA256).Hash.ToLower()
if ($hd -ne $dllSha) { throw "MochizukiNrRuntime.dll no es la esperada (SHA-256 $hd)" }
Write-Output "Listo: $n ficheros en $dst (MochizukiNrRuntime.dll $hd)"
