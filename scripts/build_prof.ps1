# Compila bin\ia\CeProf.dll (src\CeProf\CeProf.cpp) y deja al lado las DLL que necesita. -Kit = carpeta con directml\ (onnxruntime) y dml\
param([string]$Kit = 'C:\CE_wt13\_ia\nuget')
$ErrorActionPreference = 'Stop'
$R = Split-Path $PSScriptRoot -Parent
$vs = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\2022\*\VC\Auxiliary\Build\vcvars64.bat", "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $vs) { throw 'No esta Visual Studio con C++' }
New-Item -ItemType Directory "$R\bin\ia", "$R\obj\ia" -Force | Out-Null
cmd /c "call `"$($vs.FullName)`" >nul && cl /nologo /LD /EHsc /MT /O2 /W3 /I`"$Kit\directml\include`" /Fo`"$R\obj\ia\\`" `"$R\src\CeProf\CeProf.cpp`" /link /OUT:`"$R\bin\ia\CeProf.dll`" /IMPLIB:`"$R\obj\ia\CeProf.lib`" `"$Kit\directml\onnxruntime.lib`""
if ($LASTEXITCODE) { throw "cl $LASTEXITCODE" }
Copy-Item "$Kit\directml\onnxruntime.dll", "$Kit\dml\DirectML.dll" "$R\bin\ia\" -Force
"Compilado: $R\bin\ia\CeProf.dll"
