@echo off
rem Compila bin\puente\CePuentePs5.exe: el PUENTE de mando a la PS5 (src\CePuente\CePuentePs5.cpp, 1.3.5 ronda 13).
rem  - Con el "kit" de libchiaki en obj\chiaki (include\ + lib\*.lib; lo deja scripts\build_libchiaki.bat) o en la carpeta que diga CHIAKI_KIT:
rem    sesion de Remote Play y "emparejar" (define CE_CON_CHIAKI). libchiaki es AGPL-3.0 (con excepcion de OpenSSL): solo se enlaza en este exe;
rem    ver THIRD-PARTY.md y LICENSE-EXCEPTION.txt. Todo va enlazado estaticamente (/MT): no hay DLL de libchiaki, de OpenSSL ni de libcurl al lado.
rem  - Sin kit: version SIN red (sin libchiaki): lee el mando (XInput / HID DualSense / DualShock 4), publica el stick derecho en memoria
rem    compartida para el motor (Timewarp, baja latencia), guarda credenciales con DPAPI; "emparejar" y la sesion con la PS5 dicen que falta libchiaki.
rem Necesita Visual Studio 2022 (o sus Build Tools) con C++. El kit se compila una vez: scripts\build_libchiaki.bat (cmake, git, python 3; descarga vcpkg
rem solo para OpenSSL y libevent; no hace falta GUI, Qt, FFmpeg, SDL ni audio: solo la libreria).
setlocal EnableDelayedExpansion
cd /d "%~dp0"
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VCVARS=%%i\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" (echo *** No esta Visual Studio con C++ *** & exit /b 1)
call "%VCVARS%" >nul
if not exist bin\puente mkdir bin\puente
if not exist obj mkdir obj
if "%CHIAKI_KIT%"=="" set "CHIAKI_KIT=%~dp0obj\chiaki"
set "DEFS="
set "INC="
set "LIBS="
if exist "%CHIAKI_KIT%\lib\chiaki.lib" (
  set "DEFS=/DCE_CON_CHIAKI"
  set "INC=/I"%CHIAKI_KIT%\include""
  set "LIBS="%CHIAKI_KIT%\lib\chiaki.lib" "%CHIAKI_KIT%\lib\protobuf-nanopb.lib" "%CHIAKI_KIT%\lib\jerasure.lib" "%CHIAKI_KIT%\lib\gf_complete.lib" "%CHIAKI_KIT%\lib\libcurl.lib" "%CHIAKI_KIT%\lib\json-c.lib" "%CHIAKI_KIT%\lib\libminiupnpc.lib" "%CHIAKI_KIT%\lib\event.lib" "%CHIAKI_KIT%\lib\event_core.lib" "%CHIAKI_KIT%\lib\event_extra.lib" "%CHIAKI_KIT%\lib\libcrypto.lib" ws2_32.lib wsock32.lib bcrypt.lib iphlpapi.lib crypt32.lib advapi32.lib user32.lib secur32.lib wldap32.lib normaliz.lib"
  echo Con libchiaki: %CHIAKI_KIT%
) else (
  echo Sin libchiaki: version solo del mando ^(compila el kit con scripts\build_libchiaki.bat^)
)
rem (2.2.43, RPINTEGRADO) la imagen y el sonido de la PS5 (src\CePuente\PuenteAv.cpp): Media Foundation de Windows (H.264) y libopus (BSD) estatica
rem en obj\opus (la compila una vez scriptsuild_opus.bat: opus 1.5.2 de github.com/xiph/opus con su SHA-256)
if not exist "%~dp0obj\opus\lib\opus.lib" (echo *** Falta obj\opus\lib\opus.lib: scriptsuild_opus.bat *** & exit /b 1)
cl /nologo /O2 /EHsc /MT /W3 /utf-8 !DEFS! !INC! /I"%~dp0obj\opus\include\opus" /Fo:obj\ /Fe:bin\puente\CePuentePs5.exe src\CePuente\CePuentePs5.cpp src\CePuente\PuenteAv.cpp /link /SUBSYSTEM:CONSOLE !LIBS! "%~dp0obj\opus\lib\opus.lib" mfplat.lib mfuuid.lib wmcodecdspuuid.lib ole32.lib
if errorlevel 1 (echo *** ERROR de compilacion *** & exit /b 1)
echo Compilado: %~dp0bin\puente\CePuentePs5.exe
endlocal
