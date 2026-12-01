// VfgUpscaling.cs - 26-11-2026 (1.3.11, agente A). "VFG Upscaling": el ampliador de NVIDIA Maxine (Video Effects SDK) como un escalador mas
// del motor (upscaler=vfgsr, src\Motor\Engine\EngineSrVfg.cs), con cualquier generador de imagenes. Las DLL las pone el usuario, como las de
// NVIDIA VFG: NVVideoEffects.dll y NVCVImage.dll (con cudart64_12.dll) y ademas
//   nvVFXVideoSuperRes.dll + nvngx_vsr.dll + nvngxruntime.dll   (Video Super Resolution; el que se prefiere)
//   o nvVFXUpscale.dll                                           (Upscale, sin modelo; solo a 4/3, 1,5, 2, 3 y 4 veces)
// en vfx\ (o las carpetas de vfx_dir / la instalacion de NVIDIA). Sin ellas la opcion no sale; si aun asi falla en marcha, el motor sigue con
// FSR 1 y lo dice en su log. Claves (base.ini / motor_extra): vfgsr_modo=1..4 (calidad de VideoSuperRes, 3), vfgsr_efecto=auto|vsr|upscale,
// vfgsr_fuerza=0..1.
// C# 5
using System;
using System.Collections.Generic;
using System.IO;

namespace ConsoleEnhancer
{
    partial class Config
    {
        public const string VfgSrId = "vfgsr";
        public const string VfgSrNombre = "VFG Upscaling";

        // La primera carpeta con las DLL de base y las de un ampliador ("" = ninguna)
        public static string VfgSrDir()
        {
            try
            {
                List<string> c = new List<string>();
                if (VfgDirIni.Length > 0) foreach (string d in VfgDirIni.Split(';')) if (d.Trim().Length > 0) c.Add(d.Trim());
                c.Add(Path.Combine(Paths.AppDir, "vfx"));
                c.Add(Path.Combine(Paths.AppDir, @"engine\vfx")); c.Add(Path.Combine(Paths.AppDir, "engine"));
                try { c.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vfx")); } catch { }
                try { c.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\vfx")); } catch { }
                string pf = Environment.GetEnvironmentVariable("ProgramFiles");
                if (!string.IsNullOrEmpty(pf)) { c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects\bin")); c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects")); }
                foreach (string d in c)
                {
                    if (!Directory.Exists(d) || !File.Exists(Path.Combine(d, "NVVideoEffects.dll")) || !File.Exists(Path.Combine(d, "NVCVImage.dll"))) continue;
                    if (File.Exists(Path.Combine(d, "nvVFXVideoSuperRes.dll")) && File.Exists(Path.Combine(d, "nvngx_vsr.dll"))) return d;
                    if (File.Exists(Path.Combine(d, "nvVFXUpscale.dll"))) return d;
                }
            }
            catch { }
            return "";
        }

        public static bool VfgSrPuede() { return !Ce.NoNvidia && VfgSrDir().Length > 0; }

        // Detras de lo demas en la linea de ordenes del motor, solo con VFG Upscaling elegido: la carpeta de las DLL si no tiene espacios (con
        // espacios -Program Files- el motor la encuentra por su cuenta)
        public string VfgSrArgs()
        {
            if (ScalerNow != VfgSrId) return "";
            string d = VfgSrDir();
            return d.Length > 0 && d.IndexOf(' ') < 0 ? " vfx_dir=" + d : "";
        }
    }
}
