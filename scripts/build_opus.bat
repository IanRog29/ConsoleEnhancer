@echo off
rem (2.2.43, RPINTEGRADO) libopus 1.5.2 estatica (/MT) en obj\opus para CePuentePs5.exe (el sonido de Remote Play). BSD-3-Clause (licencias\opus).
rem Baja el codigo de su release oficial y comprueba el SHA-256; necesita Visual Studio 2022 (Build Tools) con C++ y su CMake.
setlocal
cd /d "%~dp0.."
set "VS=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools"
if not exist "%VS%" set "VS=%ProgramFiles%\Microsoft Visual Studio\2022\Community"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul
set "CM=%VS%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
if not exist obj\opus_dl mkdir obj\opus_dl
if not exist obj\opus_dl\opus-1.5.2.tar.gz curl -sSL -o obj\opus_dl\opus-1.5.2.tar.gz https://github.com/xiph/opus/releases/download/v1.5.2/opus-1.5.2.tar.gz || exit /b 1
powershell -NoProfile -Command "if ((Get-FileHash obj\opus_dl\opus-1.5.2.tar.gz -Algorithm SHA256).Hash -ne '65C1D2F78B9F2FB20082C38CBE47C951AD5839345876E46941612EE87F9A7CE1') { exit 1 }" || (echo *** SHA-256 de opus distinto *** & exit /b 1)
tar -xzf obj\opus_dl\opus-1.5.2.tar.gz -C obj || exit /b 1
"%CM%" -S obj\opus-1.5.2 -B obj\opus-build -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded -DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DOPUS_BUILD_PROGRAMS=OFF -DOPUS_BUILD_TESTING=OFF -DCMAKE_INSTALL_PREFIX="%CD%\obj\opus" || exit /b 1
"%CM%" --build obj\opus-build || exit /b 1
"%CM%" --install obj\opus-build || exit /b 1
echo Listo: obj\opus\lib\opus.lib
endlocal
