using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleEnhancer.Motor
{
    // EngineFgVfx.cs - 25-11-2026 (1.3.5, agente FG). NVIDIA Video Frame Generation (VFG, la red neuronal de generacion de fotogramas del
    // Video Effects SDK de NVIDIA) para RTX, con 2x, 3x y 4x (el SDK da 2..8: cada real genera N-1 intermedias entre la anterior y la actual).
    //
    // Sin cabeceras ni librerias de enlace del SDK: todo se carga por LoadLibrary / GetProcAddress (nvVideoEffects.dll y nvCVImage.dll del
    // usuario; la licencia del SDK no deja repartir esas DLL con la app: las pone el usuario, como las de DLSS 5). Sin ellas el tipo no se
    // ofrece. Los nombres de los parametros son los que publica el propio efecto (documentacion embebida en nvVFXVideoFrameGeneration.dll):
    //   selector "VideoFrameGeneration"; InputWidth / InputHeight (antes de Load), Mode (0 bajo, 1 medio, 2 alto), FrameMultiplier (0 = por
    //   Timestep; 2..8), FrameIndex (1..M-1), Timestep (0..1 exclusivo), ShotChange, AutomaticShotChangeDetectionEnabled, CudaStream,
    //   SrcImage0 (la anterior), SrcImage1 (la actual), DstImage0 (la inventada): NvCVImage RGBA / BGRA de 8 bits o RGB10A2 en memoria CUDA.
    //
    // Como va con el motor (D3D12): las imagenes viven en BUFFERS lineales de D3D12 compartidos e importados a CUDA (memoria externa: cero
    // copias por la CPU); las vallas de D3D12 se importan como semaforos externos de CUDA: la cola de D3D12 senala "la copia de la real a su
    // buffer esta hecha", CUDA espera, ejecuta el efecto en su flujo y senala "las inventadas estan", y la cola de D3D12 espera esa valla
    // antes de copiar cada inventada a la textura que se presenta.
    //
    // Esta primera parte (VfxApi / VfxFx / VfxBridge) no depende del motor: se prueba aparte (VFX_TEST). Pruebas: vfx=1 en el motor (ver
    // C:\CE_wt13\notas\INTEGRACION_2.md para los enganches).
    static unsafe class VfxApi
    {
        // ---- los nombres del efecto (lo que da el propio SDK) ----
        public const string FxCode = "VideoFrameGeneration";
        public const string PWidth = "InputWidth", PHeight = "InputHeight", PMode = "Mode", PMult = "FrameMultiplier", PIndex = "FrameIndex",
            PStep = "Timestep", PShot = "ShotChange", PAutoShot = "AutomaticShotChangeDetectionEnabled", PStream = "CudaStream",
            PSrc0 = "SrcImage0", PSrc1 = "SrcImage1", PDst = "DstImage0";

        // ---- enumeraciones de nvCVImage.h (se comprueban al cargar con NvCVImage_ToD3DFormat: Init) ----
        public const int NVCV_RGBA = 6, NVCV_BGRA = 7;
        public const int NVCV_U8 = 1;
        public const uint NVCV_CHUNKY = 0, NVCV_GPU = 1;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string path, IntPtr h, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr m, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DCreate([MarshalAs(UnmanagedType.LPStr)] string code, out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DDestroy(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetU32(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] string p, uint v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetF32(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] string p, float v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetImage(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] string p, IntPtr img);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetStream(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] string p, IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetString(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] string p, [MarshalAs(UnmanagedType.LPStr)] string v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DLoad(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DRun(IntPtr h, int async);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DGetVersion(out uint v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DImgInit(IntPtr img, uint w, uint h, int pitch, IntPtr pixels, int fmt, int type, uint layout, uint mem);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DImgToD3D(int fmt, int type, uint layout, out int dxgi);

        static DCreate fCreate; static DDestroy fDestroy; static DSetU32 fSetU32; static DSetF32 fSetF32; static DSetImage fSetImage;
        static DSetStream fSetStream; static DSetString fSetString; static DLoad fLoad; static DRun fRun; static DGetVersion fVersion;
        static DImgInit fImgInit; static DImgToD3D fToD3D;
        static IntPtr libCore, libImg;
        static bool tried, loaded;
        static string loadedDir = "", why = "";
        public static string LastWhy { get { return why; } }
        public static string Dir { get { return loadedDir; } }
        public static bool Loaded { get { return loaded; } }

        // Las carpetas donde puede estar el SDK (extra: la del usuario, vfx_dir=; separadas por ';'), en orden: lo del usuario, <app>\vfx,
        // <app>\..\vfx y las de la instalacion de NVIDIA (...\NVIDIA Video Effects\bin y el SDK con "features")
        public static List<string> Candidates(string extra, string appDir)
        {
            List<string> c = new List<string>();
            if (!string.IsNullOrEmpty(extra)) foreach (string d in extra.Split(';')) if (d.Trim().Length > 0) c.Add(d.Trim());
            if (!string.IsNullOrEmpty(appDir))
            {
                c.Add(Path.Combine(appDir, "vfx"));
                try { c.Add(Path.GetFullPath(Path.Combine(appDir, @"..\vfx"))); } catch { }
                c.Add(appDir);
            }
            string pf = Environment.GetEnvironmentVariable("ProgramFiles");
            if (!string.IsNullOrEmpty(pf))
            {
                c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects\bin"));
                c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects"));
            }
            try { c.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\vfx")); } catch { }   // (1.3.11: donde tambien mira el lanzador)
            string env = Environment.GetEnvironmentVariable("NVVFX_SDK_PATH");
            if (!string.IsNullOrEmpty(env)) { c.Add(Path.Combine(env, "bin")); c.Add(env); }
            return c;
        }

        // La DLL del efecto: junto a las de base o, en la instalacion del SDK, en features\nvvfxvideoframegeneration\bin
        static string FindFx(string dir)
        {
            string p = Path.Combine(dir, "nvVFXVideoFrameGeneration.dll");
            if (File.Exists(p)) return p;
            p = Path.Combine(dir, @"features\nvvfxvideoframegeneration\bin\nvVFXVideoFrameGeneration.dll");
            if (File.Exists(p)) return p;
            try { p = Path.GetFullPath(Path.Combine(dir, @"..\features\nvvfxvideoframegeneration\bin\nvVFXVideoFrameGeneration.dll")); if (File.Exists(p)) return p; } catch { }
            return null;
        }

        // Sin cargar nada: ¿esta el SDK (las DLL de base y la del efecto) en alguna de las carpetas? dir = la primera que lo tiene
        public static bool Detect(string extra, string appDir, out string dir, out string missing)
        {
            dir = ""; missing = "NVVideoEffects.dll";
            foreach (string d in Candidates(extra, appDir))
            {
                try
                {
                    if (!Directory.Exists(d)) continue;
                    bool core = File.Exists(Path.Combine(d, "NVVideoEffects.dll")), img = File.Exists(Path.Combine(d, "NVCVImage.dll")), fx = FindFx(d) != null;
                    if (core && img && fx) { dir = d; missing = ""; return true; }
                    if (core) missing = !img ? "NVCVImage.dll" : "nvVFXVideoFrameGeneration.dll";
                }
                catch { }
            }
            return false;
        }

        static T Fn<T>(IntPtr lib, string name) where T : class
        {
            IntPtr p = GetProcAddress(lib, name);
            if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        // (1.3.11) NVCVImage.dll y NVVideoEffects.dll de dir (una vez en el proceso; las comparten la generacion y VFG Upscaling): enlaza las
        // funciones y comprueba las enumeraciones. false (y why) si no cargan
        static bool coreOk;
        static bool LoadCore(string dir)
        {
            if (coreOk) return true;
            // (las dependencias -cudart, nvngxruntime, el efecto- se buscan junto a la DLL cargada: 0x8)
            libImg = LoadLibraryExW(Path.Combine(dir, "NVCVImage.dll"), IntPtr.Zero, 0x8);
            if (libImg == IntPtr.Zero) { why = "NVCVImage.dll no carga (error " + Marshal.GetLastWin32Error() + ")"; return false; }
            libCore = LoadLibraryExW(Path.Combine(dir, "NVVideoEffects.dll"), IntPtr.Zero, 0x8);
            if (libCore == IntPtr.Zero) { why = "NVVideoEffects.dll no carga (error " + Marshal.GetLastWin32Error() + ")"; return false; }
            fCreate = Fn<DCreate>(libCore, "NvVFX_CreateEffect"); fDestroy = Fn<DDestroy>(libCore, "NvVFX_DestroyEffect");
            fSetU32 = Fn<DSetU32>(libCore, "NvVFX_SetU32"); fSetF32 = Fn<DSetF32>(libCore, "NvVFX_SetF32");
            fSetImage = Fn<DSetImage>(libCore, "NvVFX_SetImage"); fSetStream = Fn<DSetStream>(libCore, "NvVFX_SetCudaStream");
            fSetString = Fn<DSetString>(libCore, "NvVFX_SetString"); fLoad = Fn<DLoad>(libCore, "NvVFX_Load"); fRun = Fn<DRun>(libCore, "NvVFX_Run");
            fVersion = Fn<DGetVersion>(libCore, "NvVFX_GetVersion");
            fImgInit = Fn<DImgInit>(libImg, "NvCVImage_Init"); fToD3D = Fn<DImgToD3D>(libImg, "NvCVImage_ToD3DFormat");
            // las enumeraciones: RGBA de 8 bits chunky tiene que ser R8G8B8A8_UNORM (28) y BGRA B8G8R8A8_UNORM (87)
            int d1, d2;
            if (fToD3D(NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, out d1) != 0 || d1 != 28 || fToD3D(NVCV_BGRA, NVCV_U8, NVCV_CHUNKY, out d2) != 0 || d2 != 87)
            { why = "las enumeraciones de nvCVImage no son las esperadas (SDK de otra version)"; return false; }
            loadedDir = dir; coreOk = true;
            uint v; fVersion(out v);
            Log.Write("NVIDIA Video Effects: SDK cargado de " + dir + " (version " + ((v >> 24) & 255) + "." + ((v >> 16) & 255) + "." + ((v >> 8) & 255) + "." + (v & 255) + ")");
            return true;
        }

        // Carga las DLL (una vez). Devuelve false (y LastWhy dice por que) si faltan o no cargan
        public static bool Load(string extra, string appDir)
        {
            lock (typeof(VfxApi))
            {
                if (tried) return loaded;
                tried = true;
                string dir, miss;
                if (!Detect(extra, appDir, out dir, out miss)) { why = "falta " + miss + " (el SDK de NVIDIA Video Effects; carpeta vfx\\ de la app)"; return false; }
                try
                {
                    string fx = FindFx(dir);
                    if (!LoadCore(dir)) return false;
                    // (la del efecto la abre NVVideoEffects.dll por su cuenta: junto a ella o en features\; si esta en otra parte, ya cargada
                    // por nombre basta)
                    if (!File.Exists(Path.Combine(loadedDir, "nvVFXVideoFrameGeneration.dll")))
                        if (LoadLibraryExW(fx, IntPtr.Zero, 0x8) == IntPtr.Zero) { why = "nvVFXVideoFrameGeneration.dll no carga (error " + Marshal.GetLastWin32Error() + ")"; return false; }
                    loaded = true;
                    return true;
                }
                catch (Exception ex) { why = "no se pudo enlazar el SDK: " + ex.Message; return false; }
            }
        }

        // ---------------------------------------------------------------------------------------- VFG Upscaling (1.3.11)
        // El ampliador de NVIDIA Maxine: "VideoSuperRes" (nvVFXVideoSuperRes.dll + el modelo nvngx_vsr.dll; QualityLevel y Strength) o, si no
        // esta, "Upscale" (nvVFXUpscale.dll, sin modelo; solo 4/3, 1,5, 2, 3 y 4 veces). Los selectores y parametros, los de las propias DLL
        public const string FxVsr = "VideoSuperRes", FxUps = "Upscale";

        // La primera carpeta con las DLL de base y las de un ampliador; efecto = "vsr" | "upscale" | "auto"
        public static bool DetectSr(string extra, string appDir, string efecto, out string dir, out string fx, out string missing)
        {
            dir = ""; fx = ""; missing = "NVVideoEffects.dll";
            for (int pass = 0; pass < 2; pass++)
            {
                string want = pass == 0 ? FxVsr : FxUps;
                if (efecto == "vsr" && pass == 1) break;
                if (efecto == "upscale" && pass == 0) continue;
                foreach (string d in Candidates(extra, appDir))
                {
                    try
                    {
                        if (!Directory.Exists(d) || !File.Exists(Path.Combine(d, "NVVideoEffects.dll")) || !File.Exists(Path.Combine(d, "NVCVImage.dll"))) continue;
                        if (want == FxVsr)
                        {
                            if (!File.Exists(Path.Combine(d, "nvVFXVideoSuperRes.dll"))) { missing = "nvVFXVideoSuperRes.dll"; continue; }
                            if (!File.Exists(Path.Combine(d, "nvngx_vsr.dll"))) { missing = "nvngx_vsr.dll (el modelo)"; continue; }
                        }
                        else if (!File.Exists(Path.Combine(d, "nvVFXUpscale.dll"))) { missing = missing == "NVVideoEffects.dll" ? "nvVFXUpscale.dll" : missing; continue; }
                        dir = d; fx = want; missing = ""; return true;
                    }
                    catch { }
                }
            }
            return false;
        }

        public static bool LoadSr(string extra, string appDir, string efecto, out string fx, out string err)
        {
            lock (typeof(VfxApi))
            {
                fx = ""; err = "";
                try
                {
                    string dir, miss;
                    if (!DetectSr(extra, appDir, efecto, out dir, out fx, out miss)) { err = "falta " + miss + " (carpeta vfx\\ de la app o vfx_dir)"; return false; }
                    if (!LoadCore(dir)) { err = why; return false; }
                    string dll = fx == FxVsr ? "nvVFXVideoSuperRes.dll" : "nvVFXUpscale.dll";
                    // (siempre por su ruta antes de crear el efecto: asi sus dependencias se buscan junto a ella y un fallo de carga se dice)
                    string ruta = File.Exists(Path.Combine(loadedDir, dll)) ? Path.Combine(loadedDir, dll) : Path.Combine(dir, dll);
                    if (LoadLibraryExW(ruta, IntPtr.Zero, 0x8) == IntPtr.Zero) { err = dll + " no carga (error " + Marshal.GetLastWin32Error() + ")"; return false; }
                    return true;
                }
                catch (Exception ex) { err = "no se pudo enlazar el SDK: " + ex.Message; return false; }
            }
        }

        // Un ampliador cargado para una pareja de tamaños: imagenes RGBA de 8 bits en memoria de CUDA. El contexto de CUDA activo en el hilo
        public sealed class Sr : IDisposable
        {
            IntPtr h, imgS, imgD;
            public string Error = "";
            public static Sr Create(string fx, int inW, int inH, int outW, int outH, int quality, float strength, IntPtr stream, ulong src, int srcPitch, ulong dst, int dstPitch, out string err)
            {
                err = "";
                Sr r = new Sr();
                int st = fCreate(fx, out r.h);
                if (st != 0) { err = "NvVFX_CreateEffect(" + fx + ") = " + st; return null; }
                r.imgS = Marshal.AllocHGlobal(128); r.imgD = Marshal.AllocHGlobal(128);
                for (int i = 0; i < 128; i += 8) { Marshal.WriteInt64(r.imgS, i, 0); Marshal.WriteInt64(r.imgD, i, 0); }
                bool ok = r.Ck(fSetStream(r.h, PStream, stream), "SetCudaStream") &&
                          r.Ck(fImgInit(r.imgS, (uint)inW, (uint)inH, srcPitch, new IntPtr((long)src), NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, NVCV_GPU), "Init src") &&
                          r.Ck(fImgInit(r.imgD, (uint)outW, (uint)outH, dstPitch, new IntPtr((long)dst), NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, NVCV_GPU), "Init dst") &&
                          r.Ck(fSetImage(r.h, PSrc0, r.imgS), "SetImage src") && r.Ck(fSetImage(r.h, PDst, r.imgD), "SetImage dst");
                if (ok && fx == FxVsr) ok = r.Ck(fSetU32(r.h, "QualityLevel", (uint)quality), "SetU32 QualityLevel");
                if (ok) ok = r.Ck(fSetF32(r.h, "Strength", strength), "SetF32 Strength");
                if (ok) ok = r.Ck(fLoad(r.h), "Load");
                if (!ok) { err = r.Error; r.Dispose(); return null; }
                return r;
            }
            bool Ck(int st, string what) { if (st != 0) Error = what + " = " + st; return st == 0; }
            public bool Run() { return Ck(fRun(h, 1), "Run"); }
            public void Dispose()
            {
                if (h != IntPtr.Zero) { try { fDestroy(h); } catch { } h = IntPtr.Zero; }
                if (imgS != IntPtr.Zero) { Marshal.FreeHGlobal(imgS); Marshal.FreeHGlobal(imgD); imgS = imgD = IntPtr.Zero; }
            }
        }

        // ---------------------------------------------------------------------------------------- el movimiento del modo medio (2.2.24)
        // El modo medio de VFG calcula el movimiento a 540 lineas y lo aplica a la imagen entera. El propio efecto lee la variable de entorno
        // FGX_LARGE_FLOW_RESOLUTION (sin documentar; esta en nvVFXVideoFrameGeneration.dll del SDK 1.3.0): medido el 05-12-2026 en una
        // RTX 4060 Ti con 24 trios de juego reales (de las imagenes 0 y 2, la 1): a 360, 4K 4,3 -> 3,0 ms por inventada (0,69 veces) con
        // -0,06 dB / -0,005 SSIM a 1080p60 y -0,17 dB / -0,007 SSIM a 4K30; a 300 ya pierde mas. Al bajo y al alto no les afecta.
        // La lee la biblioteca de C del efecto (su copia del entorno): Environment.SetEnvironmentVariable no le llega, _putenv_s de
        // ucrtbase si (comprobado). Si el usuario la pone fuera, se respeta. vfg_flujo=540: lo de NVIDIA; 0: no se toca nada.
        public static volatile int Flujo = 360;
        static int flujoPuesto = -1;
        [DllImport("ucrtbase.dll", EntryPoint = "_putenv_s", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        static extern int PutEnvS(string nombre, string valor);
        const string VarFlujo = "FGX_LARGE_FLOW_RESOLUTION";
        static bool flujoDeFuera = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(VarFlujo));

        static void PonFlujo()
        {
            int f = Flujo;
            if (f == flujoPuesto) return;
            flujoPuesto = f;
            if (flujoDeFuera) { Log.Write("NVIDIA VFG: " + VarFlujo + "=" + Environment.GetEnvironmentVariable(VarFlujo) + " puesta fuera (se respeta; vfg_flujo no se usa)"); return; }
            if (f <= 0) { try { PutEnvS(VarFlujo, ""); } catch { } return; }   // (vacia = quitada: lo de NVIDIA)
            try
            {
                int r = PutEnvS(VarFlujo, f.ToString());
                Log.Write("NVIDIA VFG: el modo medio calcula el movimiento a " + f + " lineas" + (f == 540 ? " (lo de NVIDIA)" : "") + (r != 0 ? " (NO SE PUDO PONER: " + r + ")" : ""));
            }
            catch (Exception ex) { Log.Write("NVIDIA VFG: no se pudo poner el movimiento a " + f + " lineas (" + ex.Message + ")"); }
        }

        // ---------------------------------------------------------------------------------------- el efecto
        // Un VideoFrameGeneration cargado para una resolucion, un modo y un multiplicador. Todo el trabajo en el hilo que lo crea con el
        // contexto de CUDA activo (VfxCuda.MakeCurrent).
        public sealed class Fx : IDisposable
        {
            IntPtr h;
            IntPtr img0, img1, imgD;      // NvCVImage (128 bytes cada uno: el struct real mide 64)
            public int W, H, Mult, Mode;
            public IntPtr Stream;
            public string Error = "";

            static int Ck(int st, string what, Fx fx)
            {
                if (st != 0 && fx != null) fx.Error = what + " = " + st;
                return st;
            }

            // La imagen i (0 anterior, 1 actual, 2 destino) apunta a un puntero CUDA (RGBA 8 bits; pitch en bytes)
            public static Fx Create(int w, int h, int mult, int mode, IntPtr stream, out string err)
            {
                err = "";
                if (!loaded) { err = why; return null; }
                PonFlujo();
                Fx f = new Fx(); f.W = w; f.H = h; f.Mult = mult; f.Mode = mode; f.Stream = stream;
                int st = fCreate(FxCode, out f.h);
                if (st != 0) { err = "NvVFX_CreateEffect = " + st; return null; }
                f.img0 = Marshal.AllocHGlobal(128); f.img1 = Marshal.AllocHGlobal(128); f.imgD = Marshal.AllocHGlobal(128);
                for (int i = 0; i < 128; i += 8) { Marshal.WriteInt64(f.img0, i, 0); Marshal.WriteInt64(f.img1, i, 0); Marshal.WriteInt64(f.imgD, i, 0); }
                if (Ck(fSetStream(f.h, PStream, stream), "SetCudaStream", f) != 0 ||
                    Ck(fSetU32(f.h, PWidth, (uint)w), "SetU32 InputWidth", f) != 0 ||
                    Ck(fSetU32(f.h, PHeight, (uint)h), "SetU32 InputHeight", f) != 0 ||
                    Ck(fSetU32(f.h, PMode, (uint)mode), "SetU32 Mode", f) != 0 ||
                    Ck(fSetU32(f.h, PAutoShot, 0u), "SetU32 AutoShot", f) != 0 ||
                    Ck(fLoad(f.h), "Load", f) != 0 ||
                    Ck(fSetU32(f.h, PMult, (uint)mult), "SetU32 FrameMultiplier", f) != 0)
                { err = f.Error; f.Dispose(); return null; }
                return f;
            }

            // Las tres imagenes (las posiciones CUDA cambian si el motor las turna: Bind antes de cada Run)
            public bool Bind(ulong prev, ulong cur, ulong dst, int pitch)
            {
                // (1.3.7) formato y pitch alineados ANTES de dar las imagenes al efecto: RGBA chunky de 8 bits, fila >= W*4 y multiplo de 256, punteros
                // de CUDA alineados a 256 (los buffers compartidos lo estan). Un valor mal puesto hacia que NvVFX_Run fallara sin decir por que
                if (pitch < W * 4 || (pitch & 255) != 0 || ((prev | cur | dst) & 255) != 0 || prev == 0 || cur == 0 || dst == 0)
                { Error = "imagen sin alinear (pitch " + pitch + ", W " + W + ")"; return false; }
                if (Ck(fImgInit(img0, (uint)W, (uint)H, pitch, new IntPtr((long)prev), NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, NVCV_GPU), "Init prev", this) != 0) return false;
                if (Ck(fImgInit(img1, (uint)W, (uint)H, pitch, new IntPtr((long)cur), NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, NVCV_GPU), "Init cur", this) != 0) return false;
                if (Ck(fImgInit(imgD, (uint)W, (uint)H, pitch, new IntPtr((long)dst), NVCV_RGBA, NVCV_U8, NVCV_CHUNKY, NVCV_GPU), "Init dst", this) != 0) return false;
                return Ck(fSetImage(h, PSrc0, img0), "SetImage prev", this) == 0 && Ck(fSetImage(h, PSrc1, img1), "SetImage cur", this) == 0 &&
                       Ck(fSetImage(h, PDst, imgD), "SetImage dst", this) == 0;
            }

            // La intermedia numero index (1..Mult-1) entre la anterior y la actual (asincrono en el flujo de CUDA)
            public bool Run(int index, bool shotChange)
            {
                if (Ck(fSetU32(h, PShot, shotChange ? 1u : 0u), "SetU32 ShotChange", this) != 0) return false;
                if (Ck(fSetU32(h, PIndex, (uint)index), "SetU32 FrameIndex", this) != 0) return false;
                return Ck(fRun(h, 1), "Run", this) == 0;
            }

            public void Dispose()
            {
                if (h != IntPtr.Zero) { try { fDestroy(h); } catch { } h = IntPtr.Zero; }
                if (img0 != IntPtr.Zero) { Marshal.FreeHGlobal(img0); Marshal.FreeHGlobal(img1); Marshal.FreeHGlobal(imgD); img0 = img1 = imgD = IntPtr.Zero; }
            }
        }
    }

    // Un buffer lineal de D3D12 (memoria de la grafica) visible tambien como puntero de CUDA
    sealed unsafe class VfxShared : IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        public ConsoleEnhancer.Motor.Native.ID3D12Resource Res;
        public ulong Ptr;
        public long Size;
        IntPtr ext, handle;

        public static VfxShared Create(ConsoleEnhancer.Motor.Native.ID3D12Device dev, long size, string name, out string err)
        {
            err = "";
            VfxShared b = new VfxShared(); b.Size = size;
            try
            {
                ConsoleEnhancer.Motor.Native.D3D12_HEAP_PROPERTIES hp = new ConsoleEnhancer.Motor.Native.D3D12_HEAP_PROPERTIES(ConsoleEnhancer.Motor.Native.D3D12_HEAP_TYPE.DEFAULT);
                ConsoleEnhancer.Motor.Native.D3D12_RESOURCE_DESC rd = ConsoleEnhancer.Motor.Native.D3D12_RESOURCE_DESC.Buffer((ulong)size);
                Guid iid = typeof(ConsoleEnhancer.Motor.Native.ID3D12Resource).GUID; object o;
                int hr = dev.CreateCommittedResource(ref hp, ConsoleEnhancer.Motor.Native.D3D12_HEAP_FLAGS.SHARED, ref rd, ConsoleEnhancer.Motor.Native.D3D12_RESOURCE_STATES.COMMON, null, ref iid, out o);
                if (hr < 0) { err = "CreateCommittedResource 0x" + hr.ToString("X8"); return null; }
                b.Res = (ConsoleEnhancer.Motor.Native.ID3D12Resource)o; b.Res.SetName(name);
                hr = dev.CreateSharedHandle((ConsoleEnhancer.Motor.Native.ID3D12DeviceChild)(object)b.Res, IntPtr.Zero, 0x10000000 /*GENERIC_ALL*/, null, out b.handle);
                if (hr < 0) { err = "CreateSharedHandle 0x" + hr.ToString("X8"); b.Dispose(); return null; }
                VfxCuda.ExtMemDesc d = new VfxCuda.ExtMemDesc(); d.type = VfxCuda.EXTMEM_D3D12_RESOURCE; d.handle = b.handle; d.size = (ulong)size; d.flags = VfxCuda.EXTMEM_DEDICATED;
                int st = VfxCuda.cuImportExternalMemory(out b.ext, ref d);
                if (st != 0) { err = "cuImportExternalMemory " + st; b.Dispose(); return null; }
                VfxCuda.ExtMemBufDesc bd = new VfxCuda.ExtMemBufDesc(); bd.offset = 0; bd.size = (ulong)size;
                st = VfxCuda.cuExternalMemoryGetMappedBuffer(out b.Ptr, b.ext, ref bd);
                if (st != 0) { err = "cuExternalMemoryGetMappedBuffer " + st; b.Dispose(); return null; }
                return b;
            }
            catch (Exception ex) { err = ex.Message; b.Dispose(); return null; }
        }

        public void Dispose()
        {
            if (ext != IntPtr.Zero) { VfxCuda.cuDestroyExternalMemory(ext); ext = IntPtr.Zero; }   // (libera el puntero mapeado)
            if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; }
            if (Res != null) { try { Marshal.ReleaseComObject(Res); } catch { } Res = null; }
        }
    }

    // Una valla de D3D12 compartida con CUDA (semaforo externo): D3D12 y CUDA se esperan por el valor, sin pasar por la CPU
    sealed unsafe class VfxFence : IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        public ConsoleEnhancer.Motor.Native.ID3D12Fence Fence;
        IntPtr handle, sem;
        public static VfxFence Create(ConsoleEnhancer.Motor.Native.ID3D12Device dev, out string err)
        {
            err = ""; VfxFence f = new VfxFence();
            try
            {
                Guid iid = typeof(ConsoleEnhancer.Motor.Native.ID3D12Fence).GUID; object o;
                int hr = dev.CreateFence(0, ConsoleEnhancer.Motor.Native.D3D12_FENCE_FLAGS.SHARED, ref iid, out o);
                if (hr < 0) { err = "CreateFence 0x" + hr.ToString("X8"); return null; }
                f.Fence = (ConsoleEnhancer.Motor.Native.ID3D12Fence)o;
                hr = dev.CreateSharedHandle((ConsoleEnhancer.Motor.Native.ID3D12DeviceChild)(object)f.Fence, IntPtr.Zero, 0x10000000, null, out f.handle);
                if (hr < 0) { err = "CreateSharedHandle(valla) 0x" + hr.ToString("X8"); f.Dispose(); return null; }
                VfxCuda.ExtSemDesc d = new VfxCuda.ExtSemDesc(); d.type = VfxCuda.EXTSEM_D3D12_FENCE; d.handle = f.handle;
                int st = VfxCuda.cuImportExternalSemaphore(out f.sem, ref d);
                if (st != 0) { err = "cuImportExternalSemaphore " + st; f.Dispose(); return null; }
                return f;
            }
            catch (Exception ex) { err = ex.Message; f.Dispose(); return null; }
        }
        // (los parametros de senalar / esperar: el valor de la valla es lo primero del struct; el resto a cero)
        public int CudaSignal(IntPtr stream, ulong value)
        {
            byte* p = stackalloc byte[256]; for (int i = 0; i < 256; i++) p[i] = 0; *(ulong*)p = value;
            IntPtr s = sem; return VfxCuda.cuSignalExternalSemaphoresAsync(&s, p, 1, stream);
        }
        public int CudaWait(IntPtr stream, ulong value)
        {
            byte* p = stackalloc byte[256]; for (int i = 0; i < 256; i++) p[i] = 0; *(ulong*)p = value;
            IntPtr s = sem; return VfxCuda.cuWaitExternalSemaphoresAsync(&s, p, 1, stream);
        }
        public void Dispose()
        {
            if (sem != IntPtr.Zero) { VfxCuda.cuDestroyExternalSemaphore(sem); sem = IntPtr.Zero; }
            if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; }
            if (Fence != null) { try { Marshal.ReleaseComObject(Fence); } catch { } Fence = null; }
        }
    }

    // CUDA (la API de controlador, nvcuda.dll: la trae el driver de NVIDIA) para la memoria y la sincronizacion con D3D12
    static unsafe class VfxCuda
    {
        [DllImport("nvcuda.dll")] public static extern int cuInit(uint flags);
        [DllImport("nvcuda.dll")] public static extern int cuDeviceGetCount(out int n);
        [DllImport("nvcuda.dll")] public static extern int cuDeviceGet(out int dev, int ordinal);
        [DllImport("nvcuda.dll")] public static extern int cuDeviceGetLuid(byte* luid, out uint mask, int dev);
        [DllImport("nvcuda.dll")] public static extern int cuDeviceGetName(byte* name, int len, int dev);
        [DllImport("nvcuda.dll")] public static extern int cuDevicePrimaryCtxRetain(out IntPtr ctx, int dev);
        [DllImport("nvcuda.dll")] public static extern int cuDevicePrimaryCtxRelease_v2(int dev);
        [DllImport("nvcuda.dll")] public static extern int cuCtxSetCurrent(IntPtr ctx);
        [DllImport("nvcuda.dll")] public static extern int cuCtxSynchronize();
        [DllImport("nvcuda.dll")] public static extern int cuStreamCreateWithPriority(out IntPtr stream, uint flags, int priority);
        [DllImport("nvcuda.dll")] public static extern int cuStreamSynchronize(IntPtr stream);
        [DllImport("nvcuda.dll")] public static extern int cuStreamDestroy_v2(IntPtr stream);
        [DllImport("nvcuda.dll")] public static extern int cuMemAlloc_v2(out ulong p, UIntPtr bytes);
        [DllImport("nvcuda.dll")] public static extern int cuMemFree_v2(ulong p);
        [DllImport("nvcuda.dll")] public static extern int cuMemcpyHtoD_v2(ulong dst, IntPtr src, UIntPtr bytes);
        [DllImport("nvcuda.dll")] public static extern int cuMemcpyDtoH_v2(IntPtr dst, ulong src, UIntPtr bytes);
        [DllImport("nvcuda.dll")] public static extern int cuMemsetD32_v2(ulong p, uint v, UIntPtr n);
        [DllImport("nvcuda.dll")] public static extern int cuImportExternalMemory(out IntPtr ext, ref ExtMemDesc d);
        [DllImport("nvcuda.dll")] public static extern int cuExternalMemoryGetMappedBuffer(out ulong p, IntPtr ext, ref ExtMemBufDesc d);
        [DllImport("nvcuda.dll")] public static extern int cuDestroyExternalMemory(IntPtr ext);
        [DllImport("nvcuda.dll")] public static extern int cuImportExternalSemaphore(out IntPtr sem, ref ExtSemDesc d);
        [DllImport("nvcuda.dll")] public static extern int cuSignalExternalSemaphoresAsync(IntPtr* sems, void* pars, uint n, IntPtr stream);
        [DllImport("nvcuda.dll")] public static extern int cuWaitExternalSemaphoresAsync(IntPtr* sems, void* pars, uint n, IntPtr stream);
        [DllImport("nvcuda.dll")] public static extern int cuDestroyExternalSemaphore(IntPtr sem);

        // CUDA_EXTERNAL_MEMORY_HANDLE_DESC (104 bytes: tipo, union de 16 bytes -handle, nombre-, tamaño, flags, reservado[16])
        [StructLayout(LayoutKind.Sequential)]
        public struct ExtMemDesc { public int type; public IntPtr handle; public IntPtr name; public ulong size; public uint flags; public uint r0, r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11, r12, r13, r14, r15; }
        // CUDA_EXTERNAL_MEMORY_BUFFER_DESC
        [StructLayout(LayoutKind.Sequential)]
        public struct ExtMemBufDesc { public ulong offset, size; public uint flags; public uint r0, r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11, r12, r13, r14, r15; }
        // CUDA_EXTERNAL_SEMAPHORE_HANDLE_DESC
        [StructLayout(LayoutKind.Sequential)]
        public struct ExtSemDesc { public int type; public IntPtr handle; public IntPtr name; public uint flags; public uint r0, r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11, r12, r13, r14, r15; }

        public const int EXTMEM_D3D12_RESOURCE = 5, EXTMEM_D3D12_HEAP = 4, EXTSEM_D3D12_FENCE = 4;
        public const uint EXTMEM_DEDICATED = 1;

        // El dispositivo de CUDA que es el adaptador de D3D12 (por su LUID; -1 si ninguno) y su contexto principal (el que usa el runtime
        // de CUDA de nvVideoEffects.dll) activo en el hilo
        public static int FindDevice(long luid)
        {
            int n; if (cuInit(0) != 0 || cuDeviceGetCount(out n) != 0) return -1;
            for (int i = 0; i < n; i++)
            {
                int dev; if (cuDeviceGet(out dev, i) != 0) continue;
                byte* l = stackalloc byte[8]; uint mask;
                if (cuDeviceGetLuid(l, out mask, dev) != 0) continue;
                if (*(long*)l == luid) return dev;
            }
            return -1;
        }
        static IntPtr ctx; static int ctxDev = -1;
        public static bool MakeCurrent(int dev)
        {
            if (ctx == IntPtr.Zero || ctxDev != dev)
            {
                if (cuDevicePrimaryCtxRetain(out ctx, dev) != 0) return false;
                ctxDev = dev;
            }
            return cuCtxSetCurrent(ctx) == 0;
        }
        public static string Name(int dev) { byte* b = stackalloc byte[128]; if (cuDeviceGetName(b, 128, dev) != 0) return "?"; return Marshal.PtrToStringAnsi(new IntPtr(b)); }
    }
}
