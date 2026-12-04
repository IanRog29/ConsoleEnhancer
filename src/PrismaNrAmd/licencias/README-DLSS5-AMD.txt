ConsoleEnhancer - DLSS 5 on AMD graphics cards / DLSS 5 en graficas AMD (experimental, 2.2.1)
==========================================================================================

DLSS 5 on AMD exists thanks to lmxxf (Kien), mochizuki0323 (DLSSNR-AMD, "Mochi") and 3zwr1 (AMDNR).
DLSS 5 en AMD es posible gracias a lmxxf (Kien), mochizuki0323 (DLSSNR-AMD, "Mochi") y 3zwr1 (AMDNR).

What ships with ConsoleEnhancer, where it comes from and its licence / Que va en ConsoleEnhancer, de donde sale y su licencia:

 - engine\amd\MochizukiNrRuntime.dll (unmodified / sin modificar)
     The Mochi runtime: the DLSS-NR network reimplemented by mochizuki0323's DLSSNR-AMD (MIT, Copyright (c) 2026 mochizuki0323;
     LICENSE-DLSSNR-AMD-mochizuki0323.txt), as built by AMDNR (3zwr1) in its "AMDNR-Mochi 0.1.0" component,
     release Alpha0.3.5.8.30 of https://github.com/3zwr1/AMD-NR---OptiScaler
     (AMDNR-Mochi-0.1.0-component.zip, SHA-256 dc6ed1a38ec9e8a3f7cdd03f5fa7654c4d79ba211c5551a8e5a72c8dd67997a9;
     MochizukiNrRuntime.dll SHA-256 e179867c52e18178ecd4b8fb0e7412ad5ee55eb282681646a839aa638c437b15, signed by AMDNR).
     That component ships only MIT notices (mochizuki0323, RenoDX, AMD FidelityFX FSR 1), included here.
     AMDNR by 3zwr1 - https://github.com/3zwr1/AMD-NR---OptiScaler
     DLSSNR-AMD (mochizuki0323): its original repository is no longer public; a copy of its MIT source is at
     https://github.com/Overclockers/DLSSNR-AMD. AMDNR's sources: https://github.com/3zwr1/AMD-NR---OptiScaler (if any part of this
     build is AMDNR's GPL-3.0 code, GPL-3.0 is ConsoleEnhancer's own licence and its source is requested there).
 - engine\amd\dlssnr-amd\shaders\ and engine\amd\dlssnr-amd\rdna2\shaders\ (unmodified): the network's shaders (SPIR-V / HLSL, no
     weights) from the same component; RenoDX shaders (MIT, Carlos Lopez Jr. and contributors: LICENSE-RenoDX.txt); FSR 1 (MIT, AMD:
     LICENSE-AMD-FidelityFX-FSR1.txt).
 - engine\amd\dlssnr_extract_model.exe: mochizuki0323's model tools (windows/package/model-tools/dlssnr_extract_model.cpp, MIT),
     compiled by ConsoleEnhancer with one change (it also accepts a nvngx_dlssnr.dll whose bytes differ from the two tested ones when
     every weight entry still matches the tested model's SHA-256). Source: src\PrismaNrAmd\dlssnr-amd-tools\ in ConsoleEnhancer.
 - engine\PrismaNrAmd.dll: ConsoleEnhancer's own code (GPL-3.0). It calls the runtime through the versioned C ABI of lmxxf's runtime
     ("LmxxfNrGetApi"; https://github.com/lmxxf/dlss5-on-amd-9070xt-porting, MIT, Copyright (c) 2026 Kien: LICENSE-lmxxf-Kien.txt), with
     the struct layout as written in DLSSNR-AMD-Magpie (https://github.com/mcw1988/DLSSNR-AMD-Magpie, MIT, Copyright (c) 2026 mcw1988:
     LICENSE-DLSSNR-AMD-Magpie-mcw1988.txt).
 - lmxxf (Kien) ported the DLSS 5 network to AMD first (RDNA 4, HIP); Mochi and AMDNR build on that work. lmxxf's own HIP runtime is
     NOT shipped: its packages carry NVIDIA's weights.

NOT shipped / NO va: no NVIDIA DLL, no NVIDIA weights and nothing made from them (no model, no .delta / optimized packs, no ACO
records), no AMDNR binary other than the unmodified MochizukiNrRuntime.dll, nothing from Daniel Blanco's runtime.
The model (dlssnr-amd\CC_SMALL_FP8.bin, CC_SILVER_AARDWOLD.bin) is made on the user's own PC from the user's own nvngx_dlssnr.dll
(310.9.16 or 310.8.0) and never leaves it.
Not affiliated with NVIDIA or AMD. DLSS is a trademark of NVIDIA Corporation.
