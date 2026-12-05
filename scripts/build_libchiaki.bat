@echo off
rem Compila el "kit" de libchiaki (chiaki-ng, AGPL-3.0 con excepcion de OpenSSL) que enlaza build_puente.bat: obj\chiaki\include + obj\chiaki\lib\*.lib.
rem Solo la libreria: sin GUI, Qt, SDL, FFmpeg ni audio (Opus), sin Remote Play por internet (RUDP/UPnP en la lib, pero sin usarse). Todo estatico (/MT).
rem Necesita: Visual Studio 2022 / Build Tools con C++, git, python 3 y acceso a internet (github.com, cmake.org). Descarga a CHIAKI_WORK (por defecto
rem obj\chiaki-work, ~3 GB mientras compila; se puede borrar despues): cmake portable, vcpkg (SOLO OpenSSL y libevent, solo Release), protoc + el modulo
rem python protobuf (para nanopb) y chiaki-ng (version fijada abajo, con parches\chiaki-ng-msvc.patch: MSVC no admite arrays de tamano variable ni los
rem enlaces simbolicos sin privilegios; el parche esta en el repositorio para cumplir con la AGPL).
setlocal EnableDelayedExpansion
cd /d "%~dp0.."
set "ROOT=%CD%"
if "%CHIAKI_WORK%"=="" set "CHIAKI_WORK=%ROOT%\obj\chiaki-work"
set "W=%CHIAKI_WORK%"
set "KIT=%ROOT%\obj\chiaki"
set "CHIAKI_COMMIT=43728af2e639fecb8a7af1cd68c29820a40de973"
set "CMAKE_VER=3.30.5"
set "PROTOC_VER=28.3"
set "VCPKG_DISABLE_METRICS=1"
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VCVARS=%%i\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%VCVARS%" (echo *** No esta Visual Studio con C++ *** & exit /b 1)
call "%VCVARS%" >nul
where git >nul 2>&1 || (echo *** Falta git *** & exit /b 1)
where python >nul 2>&1 || (echo *** Falta python 3 *** & exit /b 1)
for /f "usebackq delims=" %%p in (`python -c "import sys;print(sys.executable)"`) do set "PY=%%p"
if not exist "%W%" mkdir "%W%"

rem --- cmake portable (si no hay uno en el PATH)
where cmake >nul 2>&1
if errorlevel 1 (
  if not exist "%W%\cmake-%CMAKE_VER%-windows-x86_64\bin\cmake.exe" (
    echo Bajando cmake %CMAKE_VER%...
    curl -sL -o "%W%\cmake.zip" https://github.com/Kitware/CMake/releases/download/v%CMAKE_VER%/cmake-%CMAKE_VER%-windows-x86_64.zip || exit /b 1
    tar -xf "%W%\cmake.zip" -C "%W%" || exit /b 1
  )
  set "PATH=%W%\cmake-%CMAKE_VER%-windows-x86_64\bin;!PATH!"
)

rem --- protoc y modulo python protobuf (version a juego)
if not exist "%W%\protoc\bin\protoc.exe" (
  echo Bajando protoc %PROTOC_VER%...
  curl -sL -o "%W%\protoc.zip" https://github.com/protocolbuffers/protobuf/releases/download/v%PROTOC_VER%/protoc-%PROTOC_VER%-win64.zip || exit /b 1
  mkdir "%W%\protoc" & tar -xf "%W%\protoc.zip" -C "%W%\protoc" || exit /b 1
)
if not exist "%W%\pylib\google" "%PY%" -m pip install --quiet --target "%W%\pylib" protobuf==5.%PROTOC_VER% || exit /b 1
set "PATH=%W%\protoc\bin;!PATH!"
set "PYTHONPATH=%W%\pylib"

rem --- chiaki-ng (version fija) + parche
if not exist "%W%\chiaki-ng\.git" (
  echo Bajando chiaki-ng...
  git clone --recurse-submodules --shallow-submodules --depth 1 https://github.com/streetpea/chiaki-ng "%W%\chiaki-ng" || exit /b 1
  git -C "%W%\chiaki-ng" fetch --depth 1 origin %CHIAKI_COMMIT% && git -C "%W%\chiaki-ng" checkout %CHIAKI_COMMIT% && git -C "%W%\chiaki-ng" submodule update --init --recursive --depth 1
  git -C "%W%\chiaki-ng" apply --ignore-whitespace "%ROOT%\parches\chiaki-ng-msvc.patch" || (echo *** No aplica parches\chiaki-ng-msvc.patch *** & exit /b 1)
)

rem --- vcpkg: OpenSSL y libevent estaticos, solo Release
if not exist "%W%\triplets" mkdir "%W%\triplets"
(
  echo set^(VCPKG_TARGET_ARCHITECTURE x64^)
  echo set^(VCPKG_CRT_LINKAGE static^)
  echo set^(VCPKG_LIBRARY_LINKAGE static^)
  echo set^(VCPKG_BUILD_TYPE release^)
) > "%W%\triplets\x64-windows-static-rel.cmake"
set "V=%W%\vcpkg\installed\x64-windows-static-rel"
if not exist "%V%\lib\libcrypto.lib" (
  if not exist "%W%\vcpkg\.git" git clone --depth 1 https://github.com/microsoft/vcpkg "%W%\vcpkg" || exit /b 1
  if not exist "%W%\vcpkg\vcpkg.exe" call "%W%\vcpkg\bootstrap-vcpkg.bat" -disableMetrics || exit /b 1
  "%W%\vcpkg\vcpkg.exe" install openssl libevent --overlay-triplets="%W%\triplets" --triplet x64-windows-static-rel --host-triplet x64-windows-static-rel || exit /b 1
)

rem --- chiaki-lib
cmake -S "%W%\chiaki-ng" -B "%W%\build" -G "Visual Studio 17 2022" -A x64 -DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded ^
 -DCMAKE_PREFIX_PATH="%V%" -DOPENSSL_ROOT_DIR="%V%" -DOPENSSL_USE_STATIC_LIBS=ON -DPROTOC="%W%\protoc\bin\protoc.exe" -DPython_EXECUTABLE="%PY%" -DPYTHON_EXECUTABLE="%PY%" ^
 -DCHIAKI_ENABLE_GUI=OFF -DCHIAKI_ENABLE_CLI=OFF -DCHIAKI_ENABLE_TESTS=OFF -DCHIAKI_ENABLE_SETSU=OFF -DCHIAKI_ENABLE_STEAMDECK_NATIVE=OFF ^
 -DCHIAKI_ENABLE_FFMPEG_DECODER=OFF -DCHIAKI_ENABLE_PI_DECODER=OFF -DCHIAKI_ENABLE_RUDP=OFF -DCHIAKI_ENABLE_SPEEX=OFF -DCHIAKI_LIB_ENABLE_OPUS=OFF ^
 -DCHIAKI_ENABLE_STEAM_SHORTCUT=OFF -DCHIAKI_LIB_JSONC_EXTERNAL_PROJECT=ON -DCHIAKI_LIB_MINIUPNPC_EXTERNAL_PROJECT=ON || exit /b 1
cmake --build "%W%\build" --config Release --target chiaki-lib -- /m /v:m || exit /b 1

rem --- el kit
if exist "%KIT%" rmdir /s /q "%KIT%"
mkdir "%KIT%\include\chiaki" "%KIT%\lib"
xcopy /e /i /y /q "%W%\chiaki-ng\lib\include\chiaki" "%KIT%\include\chiaki" >nul
copy /y "%W%\build\lib\include\chiaki\config.h" "%KIT%\include\chiaki\" >nul
copy /y "%W%\build\lib\Release\chiaki.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\third-party\curl\lib\Release\libcurl.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\third-party\nanopb\Release\protobuf-nanopb.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\third-party\Release\gf_complete.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\third-party\Release\jerasure.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\_deps\json-c-build\Release\json-c.lib" "%KIT%\lib\" >nul
copy /y "%W%\build\_deps\miniupnpc-build\Release\libminiupnpc.lib" "%KIT%\lib\" >nul
for %%f in (event event_core event_extra libcrypto) do copy /y "%V%\lib\%%f.lib" "%KIT%\lib\" >nul
echo Kit de libchiaki listo en %KIT% ^(ahora: build_puente.bat^). Puedes borrar %W%.
endlocal
