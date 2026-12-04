using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // 2.2.1 (04-12-2026, DLSS 5 EN AMD): en una grafica AMD, "DLSS 5" (la red DLSS-NR de NVIDIA) no puede ir por PrismaNr.dll (NGX solo
    // funciona en NVIDIA). Va por engine\PrismaNrAmd.dll (C++ propio, src\PrismaNrAmd), que maneja engine\amd\MochizukiNrRuntime.dll: el
    // runtime Mochi (DLSSNR-AMD de mochizuki0323, MIT) en la version del componente AMDNR-Mochi 0.1.0 de AMDNR (3zwr1), sin modificar, con
    // la ABI del runtime de lmxxf (Kien, MIT). Ver THIRD-PARTY.md y licencias\amd\.
    //  - El modelo NO se reparte: se hace en este PC desde la nvngx_dlssnr.dll del usuario (la misma de "Anadir DLSS 5", 310.9.16) con
    //    engine\amd\dlssnr_extract_model.exe (las herramientas de modelo de mochizuki0323, MIT, compiladas aqui), en otro proceso y una sola
    //    vez: engine\amd\dlssnr-amd\CC_SMALL_FP8.bin (modelo nuevo) y CC_SILVER_AARDWOLD.bin (el 310.8), los nombres que busca el runtime.
    //    Mientras se hace (unos segundos) la imagen va sin DLSS 5.
    //  - Arquitecturas (lo decide el runtime): RDNA 4 (RX 9000, matrices FP8 por Vulkan), RDNA 2 de sobremesa (RX 6000: ruta D3D12 SM 6.4).
    //    RDNA 3 (RX 7000) en el runtime necesita registros ACO que no se reparten aqui: se prueba la ruta RDNA 2 (AMDNR_MOCHI_FORCE_RDNA2=1,
    //    dlss5_amd_rdna3=0 = no); si el runtime no puede, DLSS 5 se apaga en esta sesion y sigue el reescalado FSR de siempre (NrFail).
    //  - Diferencias con NVIDIA: las 1-3 pasadas las hace el runtime en una sola llamada (cada una con su fuerza, MochizukiNrControls),
    //    asi que el motor crea una sola salida; la lista del motor se manda a la grafica antes (AmdFlush: el runtime espera en la cola a lo
    //    de antes) y se sigue en la misma lista, como tras la creacion inmediata (D5qFlush) pero sin esperar a la grafica.
    //  - La escala aprendida (EngineAdapta.cs) lleva "|nra" en la clave: sus propias filas (el coste de la red en AMD no es el de NVIDIA)
    static class PrismaNrAmd
    {
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall)] public static extern IntPtr PNA_LastError();
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        public static extern int PNA_Init(IntPtr device, IntPtr queue, string root, int flags);
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int PNA_Run(IntPtr color, IntPtr output, IntPtr mvec, IntPtr depth, uint w, uint h, float mvScaleX, float mvScaleY,
            int style, float intensity, float tone, float structure, float skin, int autoMask, int passes, float[] passK, int reset, int renodx);
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall)] public static extern int PNA_Status(StringBuilder buf, int chars);
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall)] public static extern void PNA_ResetHistory();
        [DllImport("PrismaNrAmd.dll", CallingConvention = CallingConvention.StdCall)] public static extern void PNA_Shutdown();
        public static string LastError() { try { return Marshal.PtrToStringAnsi(PNA_LastError()) ?? ""; } catch { return ""; } }
        public static string Status() { try { StringBuilder b = new StringBuilder(512); PNA_Status(b, b.Capacity); return b.ToString(); } catch { return ""; } }
    }

    unsafe partial class Engine
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        bool nrAmd;                 // DLSS 5 por PrismaNrAmd.dll (se decide al iniciarlo)
        int nrAmdModel;             // el modelo en engine\amd\dlssnr-amd: 0 sin mirar, 1 listo, 2 haciendose, -1 no se pudo
        Process nrAmdProc;
        long nrAmdWaitSaid;
        int nrAmdNotReady;

        bool GpuAmd { get { return gpu.VendorId == 0x1002 || gpu.VendorId == 0x1022; } }
        // ¿DLSS 5 por el runtime de AMD? (antes de iniciarlo tambien: lo usa la clave de la escala)
        bool NrAmdQuiere { get { return s.NrAmd && GpuAmd; } }
        // Las salidas que crea el motor (en AMD una: las pasadas van dentro del runtime)
        int NrOutN { get { return nrAmd ? 1 : Math.Max(1, nrPasses); } }

        static string NrAmdRoot { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "amd"); } }
        static string NrAmdModelDir { get { return Path.Combine(NrAmdRoot, "dlssnr-amd"); } }

        // Arquitectura por el id de la grafica (como src\Deteccion\Gpu.cs): 4, 3, 2, 1 (RDNA 1 o anterior) o 0 (no se sabe)
        int AmdRdna
        {
            get
            {
                uint d = gpu.DeviceId;
                if (d >= 0x7550 && d < 0x7600) return 4;
                if ((d >= 0x7440 && d < 0x7500) || d == 0x15BF || d == 0x15C8 || d == 0x1900 || d == 0x1901 || d == 0x150E || d == 0x1586 || d == 0x1114) return 3;
                if (d >= 0x73A0 && d < 0x7440) return 2;
                if ((d >= 0x7310 && d < 0x73A0) || (d >= 0x6700 && d < 0x7000) || (d >= 0x6800 && d < 0x6900)) return 1;
                return 0;
            }
        }

        // PNR_Init / PNA_Init (RecordDlss5 y CambioIniciaDlss5). true = iniciado; false = no (con NrFail ya dicho) o aun no (el modelo)
        bool NrIniciar(string donde)
        {
            if (nrInited) return true;
            if (!NrAmdQuiere)
            {
                if (!File.Exists(Path.Combine(s.NrDir, "nvngx_dlssnr.dll"))) { NrFail("no esta nvngx_dlssnr.dll en " + s.NrDir); return false; }
                try { if (PrismaNr.PNR_Init(Com.BorrowPtr(dev, typeof(ID3D12Device)), s.NrDir) == 0) { NrFail("PNR_Init: " + PrismaNr.LastError()); return false; } }
                catch (Exception ex) { NrFail("PrismaNr.dll: " + ex.Message); return false; }
                nrInited = true; nrAmd = false;
                Log.Write("DLSS 5 (DLSSNR) iniciado desde " + s.NrDir + donde);
                return true;
            }
            // AMD
            int arq = AmdRdna;
            if (arq == 1) { NrFail("DLSS 5 en AMD pide RDNA 2 o posterior (RX 6000 / 7000 / 9000); esta grafica es " + gpu.Name); return false; }
            if (arq == 3 && !s.NrAmdRdna3) { NrFail("DLSS 5 en AMD: RDNA 3 apagado (dlss5_amd_rdna3=0)"); return false; }
            if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PrismaNrAmd.dll")) || !File.Exists(Path.Combine(NrAmdRoot, "MochizukiNrRuntime.dll")))
            { NrFail("faltan engine\\PrismaNrAmd.dll o engine\\amd\\MochizukiNrRuntime.dll (DLSS 5 en AMD)"); return false; }
            int m = NrAmdModelo();
            if (m < 0) return false;          // (NrFail ya dicho)
            if (m != 1) return false;         // (haciendose: esta imagen sin DLSS 5)
            try
            {
                long t = Clock.Now;
                int flags = arq == 3 ? 1 : 0;
                if (PrismaNrAmd.PNA_Init(Com.BorrowPtr(dev, typeof(ID3D12Device)), Com.BorrowPtr(queue, typeof(ID3D12CommandQueue)), NrAmdRoot, flags) == 0)
                { NrFail("PNA_Init (AMD): " + PrismaNrAmd.LastError()); return false; }
                nrInited = true; nrAmd = true; nrAmdNotReady = 0;
                Log.Write("DLSS 5 en AMD (red DLSS-NR por el runtime Mochi de DLSSNR-AMD / AMDNR, " + gpu.Name + ", RDNA " + (arq > 0 ? arq.ToString() : "?") +
                          (flags != 0 ? ", por la ruta RDNA 2 del runtime" : "") + ") iniciado desde " + NrAmdRoot + donde +
                          string.Format(IC, " ({0:0} ms)", Clock.SinceMs(t)) + "; estado: " + PrismaNrAmd.Status());
                return true;
            }
            catch (Exception ex) { NrFail("PrismaNrAmd.dll: " + ex.Message); return false; }
        }

        // El modelo para el runtime en engine\amd\dlssnr-amd (de la nvngx_dlssnr.dll del usuario, en este PC, en otro proceso). 1 = listo
        int NrAmdModelo()
        {
            if (nrAmdModel == 1 || nrAmdModel < 0) return nrAmdModel;
            string small = Path.Combine(NrAmdModelDir, "CC_SMALL_FP8.bin");
            if (nrAmdModel == 0 && File.Exists(small)) return nrAmdModel = 1;
            if (nrAmdModel == 2)
            {
                if (nrAmdProc != null && !nrAmdProc.HasExited)
                {
                    if (nrAmdWaitSaid == 0 || Clock.Ms(nrAmdWaitSaid, Clock.Now) > 5000) { nrAmdWaitSaid = Clock.Now; Log.Write("DLSS 5 en AMD: haciendo el modelo en este PC (la imagen va sin DLSS 5 mientras)"); }
                    return 2;
                }
                int code = -1;
                try { code = nrAmdProc.ExitCode; } catch { }
                try { nrAmdProc.Dispose(); } catch { }
                nrAmdProc = null;
                string a = Path.Combine(NrAmdModelDir, "dlssnr-small.bin"), b = Path.Combine(NrAmdModelDir, "dlssnr.bin");
                if (code != 0 || !File.Exists(a))
                {
                    nrAmdModel = -1;
                    NrFail("no se pudo hacer el modelo de DLSS 5 para AMD desde " + Path.Combine(s.NrDir, "nvngx_dlssnr.dll") + " (codigo " + code +
                           "; hace falta la nvngx_dlssnr.dll 310.9.16 o 310.8.0: ver engine\\amd\\modelo.log)");
                    return -1;
                }
                try
                {
                    NrAmdNombre(a, small);
                    if (File.Exists(b)) NrAmdNombre(b, Path.Combine(NrAmdModelDir, "CC_SILVER_AARDWOLD.bin"));
                }
                catch (Exception ex) { nrAmdModel = -1; NrFail("DLSS 5 en AMD: el modelo hecho no se pudo poner (" + ex.Message + ")"); return -1; }
                Log.Write("DLSS 5 en AMD: modelo hecho en este PC (" + (new FileInfo(a).Length >> 20) + " MB, de la DLL del usuario; no sale de este PC)");
                return nrAmdModel = 1;
            }
            // Hacerlo
            string dll = Path.Combine(s.NrDir, "nvngx_dlssnr.dll"), exe = Path.Combine(NrAmdRoot, "dlssnr_extract_model.exe");
            if (!File.Exists(dll)) { nrAmdModel = -1; NrFail("no esta nvngx_dlssnr.dll en " + s.NrDir + " (DLSS 5 en AMD hace su modelo con ella)"); return -1; }
            if (!File.Exists(exe)) { nrAmdModel = -1; NrFail("falta engine\\amd\\dlssnr_extract_model.exe (DLSS 5 en AMD)"); return -1; }
            try
            {
                Directory.CreateDirectory(NrAmdModelDir);
                ProcessStartInfo psi = new ProcessStartInfo(exe, "\"" + dll + "\" \"" + NrAmdModelDir + "\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                Process p = new Process(); p.StartInfo = psi;
                string logf = Path.Combine(NrAmdRoot, "modelo.log");
                StringBuilder sb = new StringBuilder();
                DataReceivedEventHandler h = delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.EnableRaisingEvents = true;
                p.Exited += delegate { try { lock (sb) File.WriteAllText(logf, sb.ToString()); } catch { } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                nrAmdProc = p; nrAmdModel = 2; nrAmdWaitSaid = Clock.Now;
                Log.Write("DLSS 5 en AMD: haciendo el modelo en este PC desde la DLL del usuario (" + dll + "; solo se leen sus pesos, no se carga) con " + exe);
                return 2;
            }
            catch (Exception ex) { nrAmdModel = -1; NrFail("DLSS 5 en AMD: no se pudo hacer el modelo (" + ex.Message + ")"); return -1; }
        }

        // a -> b con un enlace duro (mismo disco, sin otra copia); si no se puede, copia
        static void NrAmdNombre(string a, string b)
        {
            if (File.Exists(b)) File.Delete(b);
            if (!CreateHardLink(b, a, IntPtr.Zero)) File.Copy(a, b, true);
        }

        // Lo grabado por el motor, a la grafica (el runtime de AMD espera en la cola a lo que hay antes); se sigue en la misma lista
        void AmdFlush()
        {
            Hr.Check(list.Close(), "Close (DLSS 5 AMD)");
            IntPtr lp = Com.BorrowPtr(list, typeof(ID3D12CommandList));
            CopyWait();
            queue.ExecuteCommandLists(1, ref lp);
            Hr.Check(list.Reset(alloc[rfFi], null), "List.Reset (DLSS 5 AMD)");
        }

        // Las 1-3 pasadas de esta imagen por el runtime de AMD: src (NON_PIXEL_SHADER_RESOURCE) -> nrOuts[0] (UNORDERED_ACCESS).
        // 1 = hecho; 2 = el runtime aun no esta (haciendo la red: esta imagen sin DLSS 5); 0 = fallo
        int AmdRun(ID3D12Resource srcIn, ID3D12Resource mvIn, ID3D12Resource dpIn, bool reset)
        {
            AmdFlush();
            float[] k = new float[] { 1f, 1f, 1f };
            if (nrPasses > 1) for (int i = 0; i < 3; i++) k[i] = s.NrPassStrength[i];
            int r = PrismaNrAmd.PNA_Run(Com.BorrowPtr(srcIn, typeof(ID3D12Resource)), Com.BorrowPtr(nrOuts[0], typeof(ID3D12Resource)),
                Com.BorrowPtr(mvIn, typeof(ID3D12Resource)), Com.BorrowPtr(dpIn, typeof(ID3D12Resource)), (uint)nrW, (uint)nrH, 1f, 1f,
                s.NrStyle, Math.Min(2f, s.NrIntensity), Math.Min(2f, s.NrTone), Math.Min(2f, s.NrStructure), Math.Min(2f, s.NrSkin),
                s.NrMask ? 1 : 0, nrPasses, k, reset ? 1 : 0, s.NrAmdRenoDx ? 1 : 0);
            if (r == 2)
            {
                // (la primera vez la red se hace en el runtime: de segundos a minutos; se dice cada 5 s)
                if (nrAmdNotReady++ % 300 == 0) Log.Write("DLSS 5 en AMD: el runtime aun no esta listo (" + PrismaNrAmd.Status() + "): esta imagen sin DLSS 5");
            }
            else if (r == 1 && nrAmdNotReady > 0)
            {
                Log.Write("DLSS 5 en AMD: listo tras " + nrAmdNotReady + " imagen(es) sin el (" + PrismaNrAmd.Status() + ")");
                nrAmdNotReady = 0;
            }
            return r;
        }

        void ReleaseDlss5Amd()
        {
            try { PrismaNrAmd.PNA_Shutdown(); } catch { }
            nrInited = false;
        }

        void DisposeDlss5Amd()
        {
            try { if (nrAmdProc != null && !nrAmdProc.HasExited) nrAmdProc.Kill(); } catch { }
        }
    }
}
