@echo off
rem Compila bin\engine\PrismaNrAmd.dll ("DLSS 5" en graficas AMD: maneja MochizukiNrRuntime.dll, el runtime Mochi de DLSSNR-AMD de
rem mochizuki0323 -MIT- en la version de AMDNR de 3zwr1) y bin\engine\amd\dlssnr_extract_model.exe (las herramientas de modelo de
rem mochizuki0323, MIT: hacen el modelo en el PC del usuario a partir de SU nvngx_dlssnr.dll; con un cambio de ConsoleEnhancer, ver la
rem cabecera del .cpp). Necesita Visual Studio 2022 (o sus Build Tools) con C++. No hace falta ningun SDK de NVIDIA ni de AMD.
rem El runtime (MochizukiNrRuntime.dll y dlssnr-amd\shaders) no se compila aqui: es el binario oficial sin modificar del componente
rem AMDNR-Mochi (scripts\descargar_dlss5_amd.ps1 lo baja de su release de GitHub a terceros\dlss5_amd\). Ver THIRD-PARTY.md.
setlocal
cd /d "%~dp0"
set VCVARS=
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" for /f "usebackq tokens=*" %%i in (`call "%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VCVARS=%%i\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" set "VCVARS=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" (echo *** No esta Visual Studio con C++ *** & exit /b 1)
call "%VCVARS%" >nul
if "%PNA_OUT%"=="" set "PNA_OUT=%~dp0bin\engine"
if not exist "%PNA_OUT%\amd" mkdir "%PNA_OUT%\amd"
if not exist obj\prismanramd mkdir obj\prismanramd
cl /nologo /O2 /EHsc /std:c++17 /MT /LD /utf-8 src\PrismaNrAmd\PrismaNrAmd.cpp /Fe:"%PNA_OUT%\PrismaNrAmd.dll" /Fo:obj\prismanramd\ /link /NOLOGO /IMPLIB:obj\prismanramd\PrismaNrAmd.lib kernel32.lib d3d12.lib
if errorlevel 1 (echo *** ERROR PrismaNrAmd.dll *** & exit /b 1)
cl /nologo /O2 /EHsc /std:c++17 /MT /utf-8 /DUNICODE /D_UNICODE src\PrismaNrAmd\dlssnr-amd-tools\dlssnr_extract_model.cpp /Fe:"%PNA_OUT%\amd\dlssnr_extract_model.exe" /Fo:obj\prismanramd\ /link /NOLOGO /SUBSYSTEM:CONSOLE
if errorlevel 1 (echo *** ERROR dlssnr_extract_model.exe *** & exit /b 1)
echo Compilado: %PNA_OUT%\PrismaNrAmd.dll y %PNA_OUT%\amd\dlssnr_extract_model.exe
endlocal
