# Notice for the DLLs in this archive

Every `amd_fidelityfx_upscaler_dx12.dll` in this archive (folders `exact`, `lossy`, `4.1.2l-exact`, `4.1.2l-lossy`) is a modified
version of AMD's FSR 4.1.1 upscaler DLL. They are not AMD's originals and are not provided or
endorsed by AMD.

- **Source file:** `amd_fidelityfx_upscaler_dx12.dll`, version 4.1.1.2740, exactly as published in
  AMD FidelityFX SDK 2.3.0 under `Kits/FidelityFX/signedbin/`
  (<https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK>, commit
  `60f4ea81909200d8542eca14dccb2628b763a9a3`; git blob
  `199de3a500a1d153b7e73fa5ca0adbd2a4ac1229`).
- **Modification:** compute shaders of the FSR 4.1.1 INT8 model replaced by rewritten ones, the
  check that limits this model to some graphics cards lifted, and the version name changed. AMD's
  signature does not survive this and is removed. The tools that do it, and how to reproduce the
  files: <https://github.com/zgauthier2000/fsr4-shader-performance-overrides> (`dll/`,
  `windows/dxil/`, `research/frame-skip/`).
- **`exact`** produces the same picture as AMD's own software: in the RX 7000 and RDNA 3 built-in graphics archives
  AMD's FSR 4.1.1 file's, in the RX 6000 and RDNA 2 built-in graphics archives that of AMD's FSR 4.1.2 for RX 6000
  (reproduced with this project's own shaders; no AMD driver code in it). **`lossy` does not**: read `lossy/WARNING.txt`.
  In the RX 7000 and RX 6000 archives, `exact`'s pass 11 is AMD's own, the one of its FSR 4.1.2 RX 6000 model, taken from the
  game DLL of AMD's FSR SDK 2.4.0 (`Kits/FidelityFX/signedbin/amd_fidelityfx_upscaler_dx12.dll`, version 4.1.2.4555, tag `v2.4.0`) with
  only its resource slots and thread-group size changed to the 4.1.1 DLL's. In the RDNA 2 built-in graphics archive (Steam Deck and similar), `exact`'s prepass is AMD's own as well:
  the prepass of its FSR 4.1.2 RX 6000 model (all 90 versions), from the same SDK 2.4.0 game DLL, with only its resource slots changed to the
  4.1.1 DLL's. The SDK 2.4.0 license lists that file among those under the license below as well.
- **`4.1.2l-exact` and `4.1.2l-lossy`** carry the network, weights and shaders of AMD's
  FSR 4.1.2 Lite, taken from AMD's Radeon Software driver (Adrenalin 26.10.1, `amdxcffx64.dll`, file version
  2.4.0.4370), in place of the 4.1.1 model in the same DLL. `4.1.2l-exact` also carries AMD's own five border-clear shaders of FSR 4.1.2 Lite,
  taken from the game DLL of AMD's FSR SDK 2.4.0 named above (MIT, license below), with only their resource slots and size rows changed to the 4.1.1
  DLL's, and launches Lite's first two passes as that SDK DLL does. `4.1.2l-lossy` launches them the same way, with border clears of this project's own
  (no SDK shaders). In the RX 7000 archive, `4.1.2l-lossy` also carries added code that chooses, when the game creates its shaders, one of two builds of
  its last pass (both made by this project): on Windows the one built for Windows drivers, with a second, 32-wide copy used on the frames that skip the network;
  under Wine / Proton the other one. Both gave the same picture on this project's test rig. `4.1.2l-exact` produces the same picture as that Lite network;
  **`4.1.2l-lossy` does not** (retrained weights, frame skip): read `4.1.2l-lossy/WARNING.txt`.

AMD's SDK license (`docs/license.md` in the repository above) lists
`Kits\FidelityFX\signedbin\amd_fidelityfx_upscaler_dx12.dll` among the files that are subject to
the following license, reproduced here as it requires:

> Copyright (C) Advanced Micro Devices, Inc.
> 
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the “Software”), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
> 
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
> 
> THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

The modifications are made by scripts adapted from bbport
(<https://github.com/deadinside28/bloodborne_pc>, GPL-2.0-or-later). The `.dxil` files are therefore
distributed under the GNU General Public License, version 2 or later (see `LICENSE` in the
repository root), together with AMD's notice above. The scripts are the source of the
modifications.

## `fsr4_overrides.addon64`

Built from `addon/fsr4_overrides.cpp` (GPL-2.0-or-later) by `build_addon.sh`, with:

- ReShade's add-on API headers, copyright Patrick Mours, BSD-3-Clause
  (<https://github.com/crosire/reshade>);
- the llvm-mingw toolchain's runtime libraries, linked statically: libc++, libunwind and
  compiler-rt (Apache-2.0 with LLVM exceptions) and the mingw-w64 runtime (Zope Public License 2.1
  and public domain) (<https://github.com/mstorsjo/llvm-mingw>).
