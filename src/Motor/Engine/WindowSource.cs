// WindowSource.cs - (06-12-2026, 2.2.40, REMOTEPLAY) fuente=ventana: la imagen de la ventana de una app de Remote Play (PS Remote Play,
// chiaki-ng, la app de Xbox o xbox.com en Edge) como si fuera la capturadora. El usuario: "un modo de remoteplay como hace veyra, con las
// mismas funciones que la ps5 y xbox en el modo de capturadora". La app oficial lleva el mando y el sonido; el motor solo coge su imagen.
//  - Windows Graphics Capture (Windows 10 2004+) de la ventana: sigue llegando aunque la tape la ventana del motor (no si esta
//    minimizada: se restaura). Sin las proyecciones de WinRT (C# 5, .NET Framework): todo por las tablas COM a mano.
//  - Se recorta el area de cliente (sin marco ni barra de titulo) y, con ventana_16_9=1 (de serie), el 16:9 centrado (las bandas negras
//    que pone la app si la ventana no es 16:9). Se entrega en BGRX de 32 bits, una imagen por cada imagen nueva de la ventana.
//  - ventana=<lista con ;>: nombre del proceso sin .exe (RemotePlay, chiaki, XboxPcApp, msedge...) o "titulo:<texto>"; de lo que
//    coincida, la ventana visible mas grande. Si se cierra, se vuelve a buscar cada 0,5 s.
//  - ventana_foco=1 (de serie): si el foco lo tiene la ventana del motor, se le pasa a la de la app (el mando de la app de Remote Play
//    solo va con su ventana delante; el motor se queda encima con topmost=1).
// Prueba sin consola: ConsoleEnhancerEngine.exe --test-ventana=<lista> [segundos] (imagenes, tamaño, ritmo y una BMP en datos\).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ConsoleEnhancer.Motor
{
    partial class Settings
    {
        public string Fuente = "";          // fuente=ventana (vacio: la capturadora)
        public string Ventana = "";         // ventana=RemotePlay;chiaki;XboxPcApp | titulo:<texto>
        public bool Ventana169 = true;      // ventana_16_9=0: toda el area de cliente
        public bool VentanaFoco = true;     // ventana_foco=0: no pasar el foco a la app
        // (2.2.42) ventana_tam=1920x1080: el area de cliente de la app a ese tamaño (los pixeles del stream, sin que la app lo agrande a su
        // ventana: el reescalado y los perfiles trabajan con la imagen de verdad). "" = la ventana como este
        public int VentanaW, VentanaH;
        public bool IsWindowSource { get { return Fuente == "ventana"; } }
        public bool IsPuenteSource { get { return Fuente == "puente"; } }   // (2.2.43, RPINTEGRADO: PuenteSource.cs)

        bool ApplyVentana(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "fuente": Fuente = val.Trim().ToLowerInvariant(); return true;
                case "ventana": Ventana = val.Trim().Trim('"'); return true;
                case "ventana_16_9": Ventana169 = B(val); return true;
                case "ventana_foco": VentanaFoco = B(val); return true;
                case "ventana_tam":
                {
                    string[] p = val.Trim().ToLowerInvariant().Split('x');
                    int w, h;
                    if (p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h) && w >= 320 && h >= 180) { VentanaW = w; VentanaH = h; }
                    else { VentanaW = VentanaH = 0; }
                    return true;
                }
            }
            return false;
        }
    }

    unsafe sealed class WindowSource : IFrameSource
    {
        public event FrameHandler Frame;
        readonly string spec;
        readonly bool crop169, focus;
        string name;
        public string Name { get { return name; } }
        Thread th;
        volatile bool stop;
        long seq;
        public volatile int Frames;           // (las entregadas: para la prueba)
        public volatile int LastW, LastH;
        public volatile string Target = "";   // (la ventana cogida: proceso y titulo)
        public Action<IntPtr, int, int, int> Peek;   // (la prueba: una copia de la imagen)

        public int TamW, TamH;   // (2.2.42) ventana_tam
        int tamIntentos;
        public WindowSource(Settings s) : this(s.Ventana, s.Ventana169, s.VentanaFoco) { TamW = s.VentanaW; TamH = s.VentanaH; }

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);

        // (2.2.42) El area de cliente a TamW x TamH: sin maximizar y con el marco que tenga. Como mucho 4 intentos por ventana (si la app
        // no deja -pantalla completa propia, tamaño fijo-, se queda como este y la imagen se entrega igual)
        void AjustaTam(IntPtr hwnd)
        {
            if (TamW <= 0 || TamH <= 0 || tamIntentos >= 4) return;
            RECT cr; if (!GetClientRect(hwnd, out cr)) return;
            int cw = cr.R - cr.L, ch = cr.B - cr.T;
            if (cw == TamW && ch == TamH) { tamIntentos = 0; return; }
            tamIntentos++;
            if (IsZoomed(hwnd)) { ShowWindow(hwnd, 9); Thread.Sleep(150); if (!GetClientRect(hwnd, out cr)) return; cw = cr.R - cr.L; ch = cr.B - cr.T; }
            RECT wr; if (!GetWindowRect(hwnd, out wr)) return;
            int w = (wr.R - wr.L) + (TamW - cw), h = (wr.B - wr.T) + (TamH - ch);
            bool ok = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, w, h, 0x0002 | 0x0004 | 0x0010);   // (NOMOVE | NOZORDER | NOACTIVATE)
            Log.Write("Fuente ventana: area de cliente " + cw + "x" + ch + " -> " + TamW + "x" + TamH + (ok ? "" : " (no deja: error " + Marshal.GetLastWin32Error() + ")") + ", intento " + tamIntentos);
        }
        public WindowSource(string spec, bool crop169, bool focus)
        {
            this.spec = spec ?? ""; this.crop169 = crop169; this.focus = focus;
            name = "ventana de Remote Play (" + this.spec + ")";
        }

        public void Start()
        {
            th = new Thread(Run) { IsBackground = true, Name = "Fuente ventana" };
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
        }

        public void Dispose()
        {
            stop = true;
            try { if (th != null && !th.Join(2000)) Log.Write("Fuente ventana: el hilo no acaba"); } catch { }
        }

        // ------------------------------------------------------------------------------------------------ Win32
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        // ------------------------------------------------------------------------------------------------ WinRT / D3D11 a mano
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr f);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int fl, out IntPtr ctx);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr insp);

        static readonly Guid IID_Interop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        static readonly Guid IID_Item = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        static readonly Guid IID_PoolStatics2 = new Guid("589B103F-6BBC-5DF5-A991-02E28B3B66D5");
        static readonly Guid IID_Session2 = new Guid("2C39AE40-7D2E-5044-804E-8B6799D4CF9E");
        static readonly Guid IID_Session3 = new Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
        static readonly Guid IID_Closable = new Guid("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");
        static readonly Guid IID_DxgiAccess = new Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
        static readonly Guid IID_D3DDevice = new Guid("A37624AB-8D5F-4650-9D3E-9EAE3D9BC670");
        static readonly Guid IID_DxgiDevice = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        static readonly Guid IID_Tex2D = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
        const int FmtBgra = 87;   // DirectXPixelFormat.B8G8R8A8UIntNormalized = DXGI_FORMAT_B8G8R8A8_UNORM

        [StructLayout(LayoutKind.Sequential)] struct SizeInt32 { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct TexDesc { public uint Width, Height, Mip, Array; public int Format; public uint SCount, SQuality; public int Usage; public uint Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public uint L, T, F, R, B, K; }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public uint Pitch, Depth; }

        delegate int FnCreateForWindow(IntPtr self, IntPtr hwnd, ref Guid iid, out IntPtr r);
        delegate int FnGetSize(IntPtr self, out SizeInt32 s);
        delegate int FnCreateFreeThreaded(IntPtr self, IntPtr dev, int fmt, int n, SizeInt32 size, out IntPtr pool);
        delegate int FnRecreate(IntPtr self, IntPtr dev, int fmt, int n, SizeInt32 size);
        delegate int FnOut(IntPtr self, out IntPtr r);
        delegate int FnIn(IntPtr self, IntPtr a, out IntPtr r);
        delegate int FnVoid(IntPtr self);
        delegate int FnPutBool(IntPtr self, byte v);
        delegate int FnGetIface(IntPtr self, ref Guid iid, out IntPtr r);
        delegate void FnTexDesc(IntPtr self, out TexDesc d);
        delegate int FnCreateTex(IntPtr self, ref TexDesc d, IntPtr init, out IntPtr tex);
        delegate void FnCopyRegion(IntPtr self, IntPtr dst, uint dsub, uint x, uint y, uint z, IntPtr src, uint ssub, ref Box b);
        delegate int FnMap(IntPtr self, IntPtr res, uint sub, int type, uint flags, out Mapped m);
        delegate void FnUnmap(IntPtr self, IntPtr res, uint sub);

        static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vt = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T)) as T;
        }
        static IntPtr QI(IntPtr o, Guid g) { IntPtr r; return o != IntPtr.Zero && Marshal.QueryInterface(o, ref g, out r) >= 0 ? r : IntPtr.Zero; }
        static void Rel(ref IntPtr p) { if (p != IntPtr.Zero) { try { Marshal.Release(p); } catch { } p = IntPtr.Zero; } }
        static void Chk(int hr, string que) { if (hr < 0) throw new Exception(que + ": 0x" + hr.ToString("X8")); }
        static IntPtr Factory(string cls, Guid iid)
        {
            IntPtr h; Chk(WindowsCreateString(cls, cls.Length, out h), "WindowsCreateString");
            try { IntPtr f; Chk(RoGetActivationFactory(h, ref iid, out f), "RoGetActivationFactory " + cls); return f; }
            finally { WindowsDeleteString(h); }
        }

        // ------------------------------------------------------------------------------------------------ la ventana
        static readonly int myPid = Process.GetCurrentProcess().Id;

        public static IntPtr Find(string spec, out string desc)
        {
            desc = "";
            List<string> procs = new List<string>(), titles = new List<string>();
            foreach (string p in (spec ?? "").Split(';'))
            {
                string t = p.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("titulo:", StringComparison.OrdinalIgnoreCase)) titles.Add(t.Substring(7).Trim().ToLowerInvariant());
                else procs.Add(t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t.Substring(0, t.Length - 4).ToLowerInvariant() : t.ToLowerInvariant());
            }
            IntPtr best = IntPtr.Zero; long bestArea = 0; string bestDesc = "";
            Dictionary<uint, string> names = new Dictionary<uint, string>();
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;   // (GW_OWNER: sin las ventanas de dialogo)
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pid == (uint)myPid) return true;
                string pn;
                if (!names.TryGetValue(pid, out pn)) { try { pn = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); } catch { pn = ""; } names[pid] = pn; }
                StringBuilder sb = new StringBuilder(256); GetWindowText(h, sb, 256);
                string title = sb.ToString();
                bool ok = procs.Contains(pn);
                if (!ok) foreach (string t in titles) if (title.ToLowerInvariant().Contains(t)) { ok = true; break; }
                if (!ok) return true;
                RECT r; GetClientRect(h, out r);
                long area = Math.Max(1L, (long)(r.R - r.L) * (r.B - r.T));   // (minimizada: 0x0, pero vale)
                if (area > bestArea) { bestArea = area; best = h; bestDesc = pn + ".exe \"" + title + "\""; }
                return true;
            }, IntPtr.Zero);
            desc = bestDesc;
            return best;
        }

        // El area a entregar dentro de la imagen de la ventana (la imagen = los limites visibles de la ventana, DWMWA_EXTENDED_FRAME_BOUNDS)
        Box Area(IntPtr hwnd, int cw, int ch)
        {
            Box b = new Box { L = 0, T = 0, R = (uint)cw, B = (uint)ch, F = 0, K = 1 };
            RECT fr, cr; POINT o = new POINT();
            if (DwmGetWindowAttribute(hwnd, 9, out fr, Marshal.SizeOf(typeof(RECT))) == 0 && GetClientRect(hwnd, out cr) && ClientToScreen(hwnd, ref o))
            {
                int x = o.X - fr.L, y = o.Y - fr.T, w = cr.R - cr.L, h = cr.B - cr.T;
                x = Math.Max(0, Math.Min(cw - 2, x)); y = Math.Max(0, Math.Min(ch - 2, y));
                w = Math.Max(2, Math.Min(cw - x, w)); h = Math.Max(2, Math.Min(ch - y, h));
                b.L = (uint)x; b.T = (uint)y; b.R = (uint)(x + w); b.B = (uint)(y + h);
            }
            if (crop169)
            {
                int w = (int)(b.R - b.L), h = (int)(b.B - b.T);
                if (w * 9 > h * 16 + 16) { int nw = h * 16 / 9; b.L += (uint)((w - nw) / 2); b.R = b.L + (uint)nw; }
                else if (h * 16 > w * 9 + 16) { int nh = w * 9 / 16; b.T += (uint)((h - nh) / 2); b.B = b.T + (uint)nh; }
            }
            // (pares: el motor y los escaladores, mejor con tamaños pares)
            b.R = b.L + ((b.R - b.L) & ~1u); b.B = b.T + ((b.B - b.T) & ~1u);
            return b;
        }

        // ------------------------------------------------------------------------------------------------ el hilo
        void Run()
        {
            timeBeginPeriod(1);
            try
            {
                long lastLog = 0;
                while (!stop)
                {
                    string desc;
                    IntPtr hwnd = Find(spec, out desc);
                    if (hwnd == IntPtr.Zero)
                    {
                        if (Clock.SinceMs(lastLog) > 10000) { Log.Write("Fuente ventana: no hay ninguna ventana de " + spec + " (abre la app de Remote Play)"); lastLog = Clock.Now; }
                        Thread.Sleep(500);
                        continue;
                    }
                    Target = desc;
                    Log.Write("Fuente ventana: " + desc);
                    try { Capture(hwnd); }
                    catch (Exception ex) { Log.Error("Fuente ventana (" + desc + ")", ex); Thread.Sleep(1000); }
                }
            }
            finally { timeEndPeriod(1); }
        }

        void Capture(IntPtr hwnd)
        {
            IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero, dxgi = IntPtr.Zero, insp = IntPtr.Zero, rtDev = IntPtr.Zero, interop = IntPtr.Zero, item = IntPtr.Zero;
            IntPtr statics = IntPtr.Zero, pool = IntPtr.Zero, session = IntPtr.Zero, staging = IntPtr.Zero;
            try
            {
                if (IsIconic(hwnd)) { ShowWindow(hwnd, 9); Thread.Sleep(300); }   // (SW_RESTORE: minimizada no da imagenes)
                tamIntentos = 0; AjustaTam(hwnd); if (TamW > 0) Thread.Sleep(200);   // (2.2.42: antes de crear la captura, ya a su tamaño)
                int fl;
                Chk(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out fl, out ctx), "D3D11CreateDevice");
                dxgi = QI(dev, IID_DxgiDevice);
                Chk(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out insp), "CreateDirect3D11DeviceFromDXGIDevice");
                rtDev = QI(insp, IID_D3DDevice);
                if (rtDev == IntPtr.Zero) throw new Exception("sin IDirect3DDevice");
                interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", IID_Interop);
                Guid gi = IID_Item;
                Chk(Fn<FnCreateForWindow>(interop, 3)(interop, hwnd, ref gi, out item), "CreateForWindow");
                SizeInt32 size; Chk(Fn<FnGetSize>(item, 7)(item, out size), "GraphicsCaptureItem.Size");
                statics = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", IID_PoolStatics2);
                Chk(Fn<FnCreateFreeThreaded>(statics, 6)(statics, rtDev, FmtBgra, 2, size, out pool), "CreateFreeThreaded");
                Chk(Fn<FnIn>(pool, 10)(pool, item, out session), "CreateCaptureSession");
                IntPtr s2 = QI(session, IID_Session2);
                if (s2 != IntPtr.Zero) { try { Fn<FnPutBool>(s2, 7)(s2, 0); } catch { } Rel(ref s2); }   // sin el cursor
                IntPtr s3 = QI(session, IID_Session3);
                if (s3 != IntPtr.Zero) { try { Fn<FnPutBool>(s3, 7)(s3, 0); } catch { } Rel(ref s3); }   // sin el borde amarillo (si Windows deja)
                Chk(Fn<FnVoid>(session, 6)(session), "StartCapture");
                Log.Write("Fuente ventana: captura en marcha (" + size.W + "x" + size.H + ")");

                FnOut tryNext = Fn<FnOut>(pool, 7);
                FnCreateTex createTex = Fn<FnCreateTex>(dev, 5);
                FnCopyRegion copy = Fn<FnCopyRegion>(ctx, 46);
                FnMap map = Fn<FnMap>(ctx, 14);
                FnUnmap unmap = Fn<FnUnmap>(ctx, 15);
                int stW = 0, stH = 0;
                long lastFrame = Clock.Now, lastFocus = 0;
                while (!stop)
                {
                    if (!IsWindow(hwnd)) { Log.Write("Fuente ventana: la ventana se ha cerrado"); return; }
                    if (Clock.SinceMs(lastFocus) > 1000)
                    {
                        lastFocus = Clock.Now;
                        AjustaTam(hwnd);   // (2.2.42: si la app la maximiza o la cambia)
                        if (focus) {
                        IntPtr fg = GetForegroundWindow(); uint fpid = 0;
                        if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fpid);
                        if (fg != hwnd && fpid == (uint)myPid) SetForegroundWindow(hwnd);   // (solo si lo tiene el motor: el menu del lanzador no se toca)
                        }
                    }
                    IntPtr frame;
                    if (tryNext(pool, out frame) < 0 || frame == IntPtr.Zero)
                    {
                        if (IsIconic(hwnd) && Clock.SinceMs(lastFrame) > 1000) { ShowWindow(hwnd, 9); lastFrame = Clock.Now; }
                        Thread.Sleep(1);
                        continue;
                    }
                    long arrival = Clock.Now;
                    lastFrame = arrival;
                    IntPtr surf = IntPtr.Zero, acc = IntPtr.Zero, tex = IntPtr.Zero;
                    try
                    {
                        SizeInt32 cs; Chk(Fn<FnGetSize>(frame, 8)(frame, out cs), "ContentSize");
                        if (cs.W != size.W || cs.H != size.H)
                        {
                            // la ventana cambio de tamaño: el pool, al nuevo (esta imagen todavia es del de antes)
                            size = cs;
                            Fn<FnRecreate>(pool, 6)(pool, rtDev, FmtBgra, 2, size);
                            continue;
                        }
                        Chk(Fn<FnOut>(frame, 6)(frame, out surf), "Surface");
                        acc = QI(surf, IID_DxgiAccess);
                        Guid gt = IID_Tex2D;
                        Chk(Fn<FnGetIface>(acc, 3)(acc, ref gt, out tex), "GetInterface");
                        Box b = Area(hwnd, cs.W, cs.H);
                        int w = (int)(b.R - b.L), h = (int)(b.B - b.T);
                        if (w < 16 || h < 16) continue;
                        if (w != stW || h != stH)
                        {
                            Rel(ref staging);
                            TexDesc d = new TexDesc { Width = (uint)w, Height = (uint)h, Mip = 1, Array = 1, Format = FmtBgra, SCount = 1, SQuality = 0, Usage = 3, Bind = 0, Cpu = 0x20000, Misc = 0 };
                            Chk(createTex(dev, ref d, IntPtr.Zero, out staging), "CreateTexture2D");
                            stW = w; stH = h;
                            Log.Write("Fuente ventana: imagen " + w + "x" + h + " (ventana " + cs.W + "x" + cs.H + ")");
                        }
                        copy(ctx, staging, 0, 0, 0, 0, tex, 0, ref b);
                        Mapped m;
                        Chk(map(ctx, staging, 0, 1, 0, out m), "Map");
                        try
                        {
                            LastW = w; LastH = h;
                            if (Peek != null) Peek(m.Data, (int)m.Pitch, w, h);
                            FrameHandler f = Frame;
                            if (f != null) f(m.Data, (int)m.Pitch, w, h, Shaders.FmtBgrx32, arrival, ++seq);
                            Frames++;
                        }
                        finally { unmap(ctx, staging, 0); }
                    }
                    finally { Rel(ref tex); Rel(ref acc); Rel(ref surf); IntPtr fc = QI(frame, IID_Closable); if (fc != IntPtr.Zero) { try { Fn<FnVoid>(fc, 6)(fc); } catch { } Rel(ref fc); } Rel(ref frame); }
                }
            }
            finally
            {
                foreach (IntPtr c in new[] { session, pool })
                    if (c != IntPtr.Zero) { IntPtr cl = QI(c, IID_Closable); if (cl != IntPtr.Zero) { try { Fn<FnVoid>(cl, 6)(cl); } catch { } Rel(ref cl); } }
                Rel(ref staging); Rel(ref session); Rel(ref pool); Rel(ref statics); Rel(ref item); Rel(ref interop);
                Rel(ref rtDev); Rel(ref insp); Rel(ref dxgi); Rel(ref ctx); Rel(ref dev);
            }
        }

        // ------------------------------------------------------------------------------------------------ --test-ventana=<lista> [s]
        public static int Prueba(string spec, double secs, int tw, int th)
        {
            string desc;
            IntPtr h = Find(spec, out desc);
            Console.WriteLine("ventana: " + (h == IntPtr.Zero ? "NINGUNA para " + spec : desc));
            if (h == IntPtr.Zero) return 2;
            WindowSource ws = new WindowSource(spec, true, false);
            ws.TamW = tw; ws.TamH = th;
            string bmp = Path.Combine(Program.DataDir, "test_ventana.bmp");
            bool saved = false;
            ws.Peek = delegate (IntPtr data, int pitch, int w, int hh)
            {
                if (saved || ws.Frames < 5) return;
                saved = true;
                try { SaveBmp(bmp, data, pitch, w, hh); } catch (Exception ex) { Console.WriteLine("bmp: " + ex.Message); }
            };
            long t0 = Clock.Now;
            ws.Start();
            Thread.Sleep((int)(secs * 1000));
            ws.Dispose();
            double s = Clock.SinceMs(t0) / 1000.0;
            Console.WriteLine("imagenes: " + ws.Frames + " en " + s.ToString("0.0", CultureInfo.InvariantCulture) + " s (" + (ws.Frames / s).ToString("0.0", CultureInfo.InvariantCulture) + "/s), tamaño " + ws.LastW + "x" + ws.LastH + (saved ? ", " + bmp : ""));
            return ws.Frames > 0 ? 0 : 1;
        }

        static void SaveBmp(string path, IntPtr data, int pitch, int w, int h)
        {
            using (BinaryWriter bw = new BinaryWriter(File.Create(path)))
            {
                int row = w * 4;
                bw.Write((ushort)0x4D42); bw.Write(54 + row * h); bw.Write(0); bw.Write(54);
                bw.Write(40); bw.Write(w); bw.Write(-h); bw.Write((ushort)1); bw.Write((ushort)32); bw.Write(0); bw.Write(row * h); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
                byte[] buf = new byte[row];
                for (int y = 0; y < h; y++) { Marshal.Copy(data + y * pitch, buf, 0, row); for (int i = 3; i < row; i += 4) buf[i] = 255; bw.Write(buf); }
            }
        }
    }
}
