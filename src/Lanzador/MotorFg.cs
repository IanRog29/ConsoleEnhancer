// MotorFg.cs - 22-11-2026 (1.2.4, agente MOTORFG). La generacion que el motor propio sabe hacer ademas de Smooth Motion y lo que se le pasa.
// (1.2.4 ronda 6, QUITAFG: fuera DLSS FG -DLSS-G de Streamline-, los multiplicadores x3 / x4, la generacion propia del motor y la pieza
// PrismaFg.dll. Queda:)
//  - XeSS FG x2: libxess_fg.dll + libxell.dll de xess\ (de la release oficial de Intel, redistribuibles), con los vectores del motor (src\Motor\Engine\EngineFgXe.cs).
//    Con XeSS FG el motor lleva la cadena de presentacion de XeSS FG; con DLSS de escalador, Streamline solo para DLSS SR (sin sus ganchos de
//    DXGI, fg_dlss_sr=1 en el motor).
//  - FSR 3 FG x2: la cadena de FidelityFX (EngineFgFfx.cs; con DLSS de escalador va por Magpie, Config.FgMagpieOnly).
//  El reparto (SOLOMOTOR, src\Lanzador\SoloMotor.cs: Config.MotorSabeGeneracion) llama a MotorFgSabe; el motor se abre con MotorFgArgs
//  (fg_tipo=xess) y se reabre si cambia su "cadena" (EngineFgChain), como con FSR 3 FG.
//  Si XeSS FG no arranca en el motor (switch2-fgfallo xess), en esta sesion va por Magpie.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        // ini motor_fg_multi=1|0 (de serie 1): XeSS FG en el motor; 0 = como la 1.2.3 (por Magpie). (El nombre es de la 1.2.4, cuando tambien
        // eran los x3 / x4)
        public static volatile bool MotorFgMulti = true;
        // gpu_fabricante del ini (lo copia EngineFgChain; "" = sin detectar: como NVIDIA)
        static volatile string motorFgFab = "";
        public static void MotorFgFabricante(string v) { motorFgFab = (v ?? "").Trim().ToLowerInvariant(); }   // (al leer gpu_fabricante del ini)
        // Lo que el motor dijo que no puede en esta sesion ("xess")
        static readonly HashSet<string> motorFgNo = new HashSet<string>();

        // ¿Sabe el motor hacer esta generacion en este PC? (con XeSS FG y DLSS de escalador el motor va con DLSS SR sin los ganchos de
        // Streamline: tambien vale)
        public static bool MotorFgSabe(string tipo)
        {
            lock (motorFgNo) if (motorFgNo.Contains(tipo ?? "")) return false;
            switch (tipo ?? "")
            {
                case "vfg": return true;   // (1.3.5 ronda 13, INTEGRA: NVIDIA VFG del motor, EngineFgVfgPres.cs; las DLL las mira VfgPuede; switch2-fgfallo vfg lo quita en la sesion)
                case "xess":
                    if (!MotorFgMulti) return false;
                    return Paths.HayLib("libxess_fg.dll") && Paths.HayLib("libxell.dll");   // (1.2.4 ronda 6: en xess\, de la release de Intel)
            }
            return false;
        }

        // La "cadena" con la que se abre el motor (no se cambia en marcha): 0 la de siempre (sin generacion o Smooth Motion, que es del
        // driver), 1 FSR 3 FG, 20 XeSS FG (21 con DLSS de escalador: Streamline solo se carga si el motor se abre con upscaler=dlss; si cambia,
        // el motor se vuelve a abrir -CheckEngineFfx-). (1.2.4: 3 = DLSS FG x3 / x4 con PrismaFg.dll y 30 / 31 / 40 / 41 = XeSS FG x3 / x4, ya no)
        public int EngineFgChain
        {
            get
            {
                motorFgFab = (GpuVendor ?? "").Trim().ToLowerInvariant();
                if (FgOff || HomeNative || Mode120) return 0;
                if (!FgOff && FgTypeNow == "vfg" && VfgPuede()) return FsrMulChainId;   // (1.3.5 ronda 13, INTEGRA: NVIDIA VFG va por la cadena del FSR FG multiple, fg=0 + vfg_mult=N)
                if (EngineFfxWanted) return FsrMultNow > 2 ? FsrMulChainId : 1;   // (1.2.4 ronda 6, FGMULTI: FSR 3 FG x3 / x4, la nuestra de varios instantes; MultiFsr.cs)
                if (SmoothX4Now) return 20 + (Ce.EngineUpscaler(this) == "dlss" ? 1 : 0);   // (1.2.4 ronda 6, SMX4: Smooth Motion x4 = XeSS FG x2 + Smooth Motion, SmoothX4.cs)
                if (FgTypeNow == "xess" && MotorFgSabe("xess") && !MotorGenAMagpie("xess")) return 20 + (Ce.EngineUpscaler(this) == "dlss" ? 1 : 0);   // (1.2.4 ronda 5, XEFGM: salvo si va por Magpie, XefgMotor.cs)
                if (FgTypeNow == "efg" && EfgPuede()) return EfgChainId;   // (1.2.4 ronda 6, ENHANCED: Enhanced FG, su cola de presentacion se crea al abrir el motor; EnhancedFg.cs)
                return 0;
            }
        }
        public static bool ChainXess(int chain) { return chain >= 20 && chain < 30; }   // (1.2.4 ronda 6, FGMULTI: 50 Enhanced FG, 60 FSR 3 FG x3 / x4 no son XeSS FG)

        // Lo que se añade a los argumentos del motor al abrirlo (EngineArgs)
        public string MotorFgArgs(int chain)
        {
            return ChainXess(chain) ? " fg_tipo=xess" : EfgChain(chain) ? " efg_cola=1" : "";   // (1.2.4 ronda 6, ENHANCED: efg=N va en EngineLive)
        }

        // XeSS FG no arranco en el motor (switch2-fgfallo xess): en esta sesion no se le vuelve a pedir (va por Magpie)
        public static void MotorFgNoPuede(string tipo)
        {
            lock (motorFgNo) motorFgNo.Add(tipo ?? "");
        }

        // (29-11, "entre en un juego con VFG en su perfil y no funcionaba") 09:52: el motor abrio VFG, su red fallo a la primera (NvVFX_Run =
        // -1999, error de CUDA; el driver anoto "Graphics SM Global Exception: Multiple Warp Errors") y CUDA quedo inservible en ese motor: se
        // aviso al lanzador (switch2-fgfallo vfg) y el lanzador NO hacia nada con "vfg" (solo con "xess"): el juego seguia a 30 sin generacion y
        // sin decir nada. Ahora, como Enhanced FG tras una caida: va el tipo mas parecido (Smooth Motion en RTX 40 / 50) hasta que VFG se vuelva
        // a elegir (menu / L3 = reintentar), se dice en pantalla (rojo, sale aunque los textos esten en No) y lo elegido NO se toca (el perfil
        // sigue con VFG: VfgPuede no cambia, solo GenPuedeIr). vfg_fallo_aviso=0 = como antes (sin cambiar de tipo ni avisar)
        public static bool VfgFalloAviso = true;
        public static bool VfgCaido { get { return motorGenCaida.Contains(" vfg"); } }
        public static DateTime VfgCaidoAt = DateTime.MinValue;
        public static void VfgReintenta(string desde)
        {
            if (!VfgCaido) return;
            motorGenCaida = motorGenCaida.Replace(" vfg", "");
            Log.Write("NVIDIA VFG: elegida otra vez tras el fallo de las " + VfgCaidoAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " (" + desde + "): se vuelve a intentar");
        }
        public static string VfgCaidoTexto(bool corto)
        {
            string h = VfgCaidoAt != DateTime.MinValue ? VfgCaidoAt.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            if (corto) return Tx.T("no arrancó en la gráfica" + (h.Length > 0 ? " a las " + h : "") + "; elígela otra vez para reintentar", "it failed to start on the GPU" + (h.Length > 0 ? " at " + h : "") + "; pick it again to retry");
            return Tx.T("no arrancó en la gráfica" + (h.Length > 0 ? " a las " + h : "") + " (error de CUDA: suele ser un overclock inestable) · elígela otra vez en esta fila para reintentar",
                        "it failed to start on the GPU" + (h.Length > 0 ? " at " + h : "") + " (CUDA error: usually an unstable overclock) · pick it again in this row to retry");
        }
        // (29-11) el motor se cierra a proposito (codigo 3) cuando CUDA queda inservible con VFG ya funcionando (EngineFgVfgPres.cs,
        // VgSaleParaRecuperar) y lo dice antes (switch2-fgfallo vfgcuda): esa salida no es un cuelgue de la grafica (CaidaSegura no quita DLSS 5)
        public static DateTime VfgCudaSalidaAt = DateTime.MinValue;
    }

    partial class TrayApp
    {
        // MpvReader: {"event":"client-message","args":["switch2-fgfallo","xess"]} del motor (EngineFgXe.cs: XeSS FG pedido y no arrancado)
        bool MotorFgEvento(string line)
        {
            if (!line.Contains("\"args\":[\"switch2-fgfallo\"")) return false;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, "\"switch2-fgfallo\",\"([^\"]*)\"");
            if (!m.Success) return true;
            string tipo = m.Groups[1].Value;
            if (tipo == "vfgcuda") { Config.VfgCudaSalidaAt = DateTime.Now; Log.Write("Motor: CUDA inservible con NVIDIA VFG en marcha: el motor se cierra para abrir otro (no es un cuelgue de la grafica)"); return true; }
            if (tipo == "vfg") { VfgFallo(); return true; }
            if (tipo != "xess") return true;
            PrepareCfg();
            bool eraXess = !cfg.FgOff && cfg.FgTypeNow == "xess";
            Config.MotorFgNoPuede(tipo);
            PrepareCfg();
            // (1.2.4 ronda 6, QUITAFG: sin Magpie, el resto de la sesion otro tipo en el motor -GenPuedeIr mira MotorFgSabe-; se reabre con el)
            Log.Write("Motor: su XeSS FG no ha arrancado en esta grafica: en esta sesion otro tipo de generacion (ahora " + (cfg.FgOff ? "sin generacion" : cfg.FgTypeNow) + ")");
            if (eraXess)
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    // (1.2.4 ronda 7, TEXTOS: y cual va: "XeSS FG no: el motor no ha podido con él en esta sesión · Smooth Motion x2 · 30 → 60 fps";
                    // con la hora del boton para que el relevo lo enseñe)
                    try { System.Threading.Thread.Sleep(300); lastPadAction = DateTime.Now; RestartLs(Tx.T("Generación", "Frame generation"), AvisoConfig().AvisoGen(true)); }
                    catch (Exception ex) { Log.Error("generacion del motor: otro tipo", ex); }
                });
            return true;
        }

        // (29-11) switch2-fgfallo vfg: el motor no ha podido arrancar NVIDIA VFG (3 intentos). Ver Config.VfgFalloAviso
        void VfgFallo()
        {
            if (!Config.VfgFalloAviso) { Log.Write("Motor: NVIDIA VFG no ha arrancado (vfg_fallo_aviso=0: se deja como estaba, sin generacion)"); return; }
            PrepareCfg();
            bool eraVfg = !cfg.FgOff && cfg.FgTypeNow == "vfg";
            if (Config.VfgCaido) return;
            Config.MotorGenCaidaAnota("vfg");
            Config.VfgCaidoAt = DateTime.Now;
            PrepareCfg();
            string va = cfg.FgOff ? Tx.T("sin generación", "no frame generation") : GenLabel(cfg.FgTypeNow, true);
            Log.Write("Motor: NVIDIA VFG no ha arrancado en la grafica (error de CUDA; suele ser un overclock inestable): va " + (cfg.FgOff ? "sin generacion" : cfg.FgTypeNow) +
                      " hasta que se vuelva a elegir en el menu o con L3 (lo elegido en el perfil no cambia)");
            if (!eraVfg) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    System.Threading.Thread.Sleep(300);
                    OsdWarn(Tx.T("NVIDIA VFG no arranca en la gráfica (error de CUDA, suele ser el overclock) · va " + va + " · elígela otra vez para reintentar",
                                 "NVIDIA VFG fails to start on the GPU (CUDA error, usually the overclock) · using " + va + " · pick it again to retry"), "9000");
                    lastPadAction = DateTime.Now;
                    RestartLs(Tx.T("Generación", "Frame generation"), AvisoConfig().AvisoGen(true));
                }
                catch (Exception ex) { Log.Error("generacion del motor: VFG no arranca", ex); }
            });
        }
    }
}
