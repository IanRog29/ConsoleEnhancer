// Fsr4Fast.cs - 2.2.1 (FSR4Fast). C# 5
//
// FSR 4 en AMD RX 6000 / 7000 y en las integradas RDNA 2 / RDNA 3 / 3.5, que AMD no da de serie (o da mas lento): las DLL
// amd_fidelityfx_upscaler_dx12.dll de "FSR 4 shader performance overrides" de zgauthier2000 ("cyboman"),
// https://github.com/zgauthier2000/fsr4-shader-performance-overrides, release dll-2026-11-22 (commit e751c4b98a90979eab0e3b94d54946292d881201).
// Son la DLL de FSR 4.1.1 del AMD FidelityFX SDK 2.3.0 (MIT) con los shaders del modelo INT8 reescritos (GPL-2.0-or-later, linaje
// bbport / shadPS4) y sin la comprobacion que lo limita a unas graficas: binarios de AMD MODIFICADOS, no hechos ni avalados por AMD.
// Solo las variantes "exact" (la imagen de AMD, mas rapida) y "lossy" (aun mas rapida, algo distinta); NUNCA "4.1.2l-*" (llevan pesos
// sacados del driver de AMD) ni las "beta-*". Van en engine\fsr4fast\<arquitectura>\<variante>\ (scripts\empaquetar.ps1, THIRD-PARTY.md).
//
// Aqui: que carpeta toca a cada grafica y la variante elegida (fsr4_variante= del ini o el menu de ajustes: exact | lossy | 0 = sin
// FSR4Fast). RX 9000 sigue con el FSR 4 oficial; NVIDIA e Intel no las usan. El motor la carga con fsr4fast=<carpeta> (EngineSr.cs) y,
// si no crea el contexto, cae a FSR 3.1 de la DLL oficial de AMD.
using System;
using System.IO;

namespace ConsoleEnhancer.Deteccion
{
    public static class Fsr4Fast
    {
        public const string Release = "dll-2026-11-22";
        public const string Repo = "https://github.com/zgauthier2000/fsr4-shader-performance-overrides";
        public const string Dll = "amd_fidelityfx_upscaler_dx12.dll";
        // (2.2.1 r2) en NVIDIA, eligiendo FSR 4 de escalador: la DLL de RX 7000 (probada en una RTX 4060 Ti; Fsr4Rapido.cs)
        public const string ArquitecturaNvidia = "desktop-r3";

        // La variante elegida: "exact" (de serie), "lossy" o "0" (sin FSR4Fast: FSR oficial de AMD)
        static volatile string variante = "exact";
        public static string Variante { get { return variante; } set { variante = Normaliza(value); } }
        public static bool Apagado { get { return variante == "0"; } }

        public static string Normaliza(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            if (v == "lossy" || v == "rapido" || v == "rápido" || v == "fast") return "lossy";
            if (v == "0" || v == "no" || v == "off" || v == "oficial") return "0";
            return "exact";
        }

        // La carpeta de la arquitectura ("" = no es para esta grafica)
        public static string Arquitectura(GpuInfo g)
        {
            if (g == null || g.Fab != Fabricante.Amd) return "";
            if (g.Familia == FamiliaGpu.AmdRdna2) return g.Integrada ? "igpu-r2" : "desktop-r2";
            if (g.Familia == FamiliaGpu.AmdRdna3) return g.Integrada ? "igpu-r3" : "desktop-r3";
            return "";   // (RX 9000: FSR 4 oficial; RX 5000 y anteriores: el modelo INT8 no cabe; NVIDIA / Intel: no)
        }

        public static bool ArquitecturaValida(string arq)
        {
            return arq == "desktop-r2" || arq == "desktop-r3" || arq == "igpu-r2" || arq == "igpu-r3";
        }

        // La carpeta con la DLL de esa arquitectura y variante (baseDir = <app>\engine\fsr4fast)
        public static string Carpeta(string baseDir, string arq, string var)
        {
            if (string.IsNullOrEmpty(baseDir) || !ArquitecturaValida(arq)) return "";
            string v = Normaliza(var);
            if (v == "0") return "";
            return Path.Combine(Path.Combine(baseDir, arq), v);
        }

        // ¿Esta la DLL? (la variante pedida; si no esta, "")
        public static string CarpetaSiEsta(string baseDir, string arq, string var)
        {
            string c = Carpeta(baseDir, arq, var);
            try { return c.Length > 0 && File.Exists(Path.Combine(c, Dll)) ? c : ""; } catch { return ""; }
        }

        public static string NombreVariante(string v)
        {
            v = Normaliza(v);
            return v == "lossy" ? "lossy" : v == "0" ? "oficial" : "exact";
        }
    }
}
