# Compila ConsoleEnhancer.exe con el motor dentro (src\Lanzador\Empaquetado.cs).
#   scripts\exe_completo.ps1 [-Out <carpeta>]   (2.1.0: sin el puente del mando de la PS5 ni el mando a la Switch 2 por el Bluetooth del PC)
param([string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'bin\completo'))
$ErrorActionPreference = 'Stop'
$R = Split-Path $PSScriptRoot -Parent; Set-Location $R
New-Item -ItemType Directory $Out -Force | Out-Null
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $csc = "$fw\csc.exe"
& $csc /nologo /unsafe /platform:x64 /optimize+ /codepage:65001 /target:winexe "/out:$Out\ConsoleEnhancerEngine.exe" /win32icon:resources\prisma.ico /win32manifest:resources\engine.manifest /resource:resources\prisma.ico,Prisma.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /recurse:src\Motor\*.cs src\Version.cs | Where-Object { $_ -notmatch 'warning CS' }
if ($LASTEXITCODE) { throw "motor: csc $LASTEXITCODE" }
function Compress-Piece([string]$de, [string]$a) {
  $in = [IO.File]::ReadAllBytes($de); $fs = [IO.File]::Create($a); $z = New-Object IO.Compression.GZipStream($fs, [IO.Compression.CompressionMode]::Compress)
  $z.Write($in, 0, $in.Length); $z.Dispose(); $fs.Dispose()
}
Compress-Piece "$Out\ConsoleEnhancerEngine.exe" "$Out\CE.Motor.gz"
# Enhanced RT "Con IA": el motor de la IA y su modelo (scripts\build_prof.ps1 deja las DLL en bin\ia; el modelo, profundidad.onnx, al lado)
$ia = [ordered]@{ 'CE.Ia.Prof.gz' = "$R\bin\ia\CeProf.dll"; 'CE.Ia.Ort.gz' = "$R\bin\ia\onnxruntime.dll"; 'CE.Ia.Dml.gz' = "$R\bin\ia\DirectML.dll"; 'CE.Ia.Modelo.gz' = "$R\bin\ia\profundidad.onnx"; 'CE.Ia.Licencias.gz' = "$R\licencias\ia\LICENCIAS.txt" }
$iaRec = @()
foreach ($k in $ia.Keys) { if (-not (Test-Path $ia[$k])) { throw "falta $($ia[$k])" }; Compress-Piece $ia[$k] "$Out\$k"; $iaRec += "/resource:$Out\$k,$k" }
& $csc /nologo /target:winexe /codepage:65001 /optimize+ @iaRec "/out:$Out\ConsoleEnhancer.exe" /win32icon:resources\prisma.ico /win32manifest:resources\app.manifest /resource:resources\prisma.ico,Prisma.ico "/resource:$Out\CE.Motor.gz,CE.Motor.gz" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Management.dll "/r:$fw\System.Web.Extensions.dll" "/r:$fw\System.IO.Compression.dll" "/r:$fw\System.IO.Compression.FileSystem.dll" "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" /r:System.Security.dll "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd" "/r:$env:WINDIR\System32\WinMetadata\Windows.Devices.winmd" "/r:$env:WINDIR\System32\WinMetadata\Windows.Media.winmd" src\Lanzador\*.cs src\Deteccion\*.cs src\Version.cs | Where-Object { $_ -notmatch 'warning CS' }
if ($LASTEXITCODE) { throw "app: csc $LASTEXITCODE" }
Remove-Item -LiteralPath "$Out\CE.Motor.gz"
foreach ($k in $ia.Keys) { Remove-Item -LiteralPath "$Out\$k" }
Get-Item "$Out\ConsoleEnhancer.exe" | ForEach-Object { "Compilado: $($_.FullName) ($([int]($_.Length/1KB)) KB, motor dentro)" }
