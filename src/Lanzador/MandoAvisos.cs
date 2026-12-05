// MandoAvisos.cs - 05-12-2026 (2.2.36). El usuario: "si al abrir una app sale un aviso o una ventana de aceptar o asi, que con el mando
// se pueda aceptar y decidir". En el vigilante de Big Picture (modo Steam), un hilo mira el mando (XInput) y, SOLO con un aviso delante
// (no a pantalla completa y no de Steam ni de la app), lo convierte en teclas:
//   A = Intro (aceptar el boton elegido) · B = Escape (cancelar/cerrar) · X = Espacio (marcar casillas)
//   cruceta = flechas · stick izquierdo, LB/RB = Tab / Mayus+Tab (pasar de boton en boton)
//   stick derecho = raton · RT = clic
// Aviso = ventana de dialogo de Windows (#32770: MessageBox, TaskDialog, configuradores tipo Unity), ventana con marco de dialogo o
// con dueño (las emergentes de una app), o ventanas de lanzadores (Qt, Electron/CEF, WPF, WinForms) sin pantalla completa.
// Los juegos (SDL, Unity, Unreal... o a pantalla completa) no se tocan: leen el mando ellos.
// Si Steam ya convierte el mando en teclas (su configuracion de escritorio), se ve en un gancho de bajo nivel (teclas inyectadas que no
// son nuestras justo tras pulsar): nos apartamos 60 s para no pulsar dos veces. Apagable con mando_avisos=0 en el ini.
// C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ConsoleEnhancer
{
    static class MandoAvisos
    {
        const uint Marca = 0x43454D41;        // (las teclas de aqui)
        const uint MarcaApp = 0x50434D44;     // (las del resto de la app)
        static Thread hilo, hiloGancho;
        static long ajenoEn;                  // (ticks UTC de la ultima entrada inyectada que no es nuestra)
        static DateTime apartadoHasta = DateTime.MinValue;
        static IntPtr ultimoAviso = IntPtr.Zero;

        public static void Arrancar()
        {
            if (hilo != null) return;
            if (Ce.IniLeer("mando_avisos") == "0") { Log.Write("Mando en avisos: apagado (mando_avisos=0)"); return; }
            hiloGancho = new Thread(Gancho) { IsBackground = true, Name = "mando en avisos (gancho)" };
            hiloGancho.Start();
            hilo = new Thread(Bucle) { IsBackground = true, Name = "mando en avisos" };
            hilo.Start();
        }

        // ------------------------------------------------------------------ que ventana es un aviso
        static readonly string[] Fuera = { "steam", "steamwebhelper", "gameoverlayui", "gameoverlayui64", "consoleenhancer",
            "consoleenhancer settings", "consoleenhancerengine", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "dwm", "lockapp" };

        static bool EsAviso(IntPtr h, out string desc)
        {
            desc = null;
            if (h == IntPtr.Zero || !IsWindowVisible(h)) return false;
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            string proc;
            try { using (Process p = Process.GetProcessById((int)pid)) proc = p.ProcessName.ToLowerInvariant(); } catch { return false; }
            if (Array.IndexOf(Fuera, proc) >= 0) return false;
            StringBuilder sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            string cls = sb.ToString();
            if (proc == "explorer" && cls != "#32770") return false;   // (el escritorio y la barra no; sus dialogos si)
            if (PantallaEntera(h)) return false;
            bool si = cls == "#32770"
                || (GetWindowLong(h, -20) & 0x1) != 0                    // WS_EX_DLGMODALFRAME
                || GetWindow(h, 4) != IntPtr.Zero                        // GW_OWNER: emergente de otra ventana
                || cls.StartsWith("Qt", StringComparison.Ordinal) || cls == "Chrome_WidgetWin_1" || cls == "Chrome_WidgetWin_0"
                || cls.StartsWith("HwndWrapper", StringComparison.Ordinal) || cls.StartsWith("WindowsForms10", StringComparison.Ordinal);
            if (!si) return false;
            StringBuilder t = new StringBuilder(256);
            GetWindowText(h, t, t.Capacity);
            desc = proc + " \"" + t + "\" (" + cls + ")";
            return true;
        }

        static bool PantallaEntera(IntPtr h)
        {
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            System.Drawing.Rectangle m = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            return r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom;
        }

        // ------------------------------------------------------------------ el mando
        const ushort DUp = 0x1, DDown = 0x2, DLeft = 0x4, DRight = 0x8, BLb = 0x100, BRb = 0x200, BA = 0x1000, BB = 0x2000, BX = 0x4000;

        static void Bucle()
        {
            bool xinput = true;
            ushort antes = 0;
            bool rtAntes = false;
            Dictionary<int, DateTime> repite = new Dictionary<int, DateTime>();
            while (true)
            {
                try
                {
                    IntPtr fg = GetForegroundWindow();
                    string desc;
                    if (!xinput || DateTime.Now < apartadoHasta || !EsAviso(fg, out desc))
                    {
                        antes = 0; rtAntes = false; repite.Clear();
                        Thread.Sleep(250);
                        continue;
                    }
                    XState s;
                    bool hay = false;
                    try
                    {
                        for (uint i = 0; i < 4 && !hay; i++) if (XGetState(i, out s) == 0 && (s.Buttons != 0 || Math.Abs((int)s.LX) > 16000 || Math.Abs((int)s.LY) > 16000 || Math.Abs((int)s.RX) > 8000 || Math.Abs((int)s.RY) > 8000 || s.RT > 100)) { hay = true; Atender(s, ref antes, ref rtAntes, repite, fg, desc); }
                    }
                    catch (DllNotFoundException) { xinput = false; Log.Write("Mando en avisos: sin XInput (xinput1_4.dll)"); continue; }
                    catch (EntryPointNotFoundException) { xinput = false; continue; }
                    if (!hay)
                    {
                        if (rtAntes) mouse_event(0x0004, 0, 0, 0, (UIntPtr)Marca);   // (RT suelto: fin del clic)
                        antes = 0; rtAntes = false; repite.Clear();
                    }
                    Thread.Sleep(16);
                }
                catch (Exception ex) { Log.Error("Mando en avisos", ex); Thread.Sleep(1000); }
            }
        }

        static void Atender(XState s, ref ushort antes, ref bool rtAntes, Dictionary<int, DateTime> repite, IntPtr fg, string desc)
        {
            ushort b = s.Buttons;
            ushort nuevos = (ushort)(b & ~antes);
            antes = b;
            if (fg != ultimoAviso)
            {
                ultimoAviso = fg;
                Log.Write("Mando en avisos: " + desc + " delante: A aceptar, B cancelar, X marcar, cruceta/stick para elegir, stick derecho + RT raton");
            }
            // (una pulsacion nueva: si Steam ya la convierte en teclas, nos apartamos)
            if (nuevos != 0)
            {
                long pulsado = DateTime.UtcNow.Ticks;
                Thread.Sleep(120);
                if (Interlocked.Read(ref ajenoEn) > pulsado - TimeSpan.TicksPerMillisecond * 30)
                {
                    apartadoHasta = DateTime.Now.AddSeconds(60);
                    Log.Write("Mando en avisos: Steam (u otro programa) ya convierte el mando en teclas: me aparto 60 s para no pulsar dos veces");
                    return;
                }
            }
            if ((nuevos & BA) != 0) Tecla(0x0D, false);
            if ((nuevos & BB) != 0) Tecla(0x1B, false);
            if ((nuevos & BX) != 0) Tecla(0x20, false);
            if ((nuevos & BRb) != 0) Tecla(0x09, false);
            if ((nuevos & BLb) != 0) Tecla(0x09, true);
            // cruceta: flechas (con repeticion)
            Repetir(1, (b & DUp) != 0, repite, () => Tecla(0x26, false));
            Repetir(2, (b & DDown) != 0, repite, () => Tecla(0x28, false));
            Repetir(3, (b & DLeft) != 0, repite, () => Tecla(0x25, false));
            Repetir(4, (b & DRight) != 0, repite, () => Tecla(0x27, false));
            // stick izquierdo: Tab hacia delante (derecha/abajo) o atras (izquierda/arriba)
            bool adelante = s.LX > 20000 || s.LY < -20000, atras = s.LX < -20000 || s.LY > 20000;
            Repetir(5, adelante, repite, () => Tecla(0x09, false));
            Repetir(6, atras, repite, () => Tecla(0x09, true));
            // stick derecho: raton; RT: clic
            int dx = Eje(s.RX), dy = -Eje(s.RY);
            if (dx != 0 || dy != 0) mouse_event(0x0001, dx, dy, 0, (UIntPtr)Marca);
            bool rt = s.RT > 100;
            if (rt && !rtAntes) mouse_event(0x0002, 0, 0, 0, (UIntPtr)Marca);
            if (!rt && rtAntes) mouse_event(0x0004, 0, 0, 0, (UIntPtr)Marca);
            rtAntes = rt;
        }

        static int Eje(short v)
        {
            int a = Math.Abs((int)v);
            if (a < 8000) return 0;
            double f = (a - 8000) / (32767.0 - 8000);
            int p = (int)Math.Round(f * f * 22) + 1;
            return v < 0 ? -p : p;
        }

        static void Repetir(int clave, bool puesto, Dictionary<int, DateTime> repite, Action hacer)
        {
            DateTime cuando;
            if (!puesto) { repite.Remove(clave); return; }
            if (!repite.TryGetValue(clave, out cuando)) { hacer(); repite[clave] = DateTime.Now.AddMilliseconds(400); return; }
            if (DateTime.Now >= cuando) { hacer(); repite[clave] = DateTime.Now.AddMilliseconds(140); }
        }

        static void Tecla(byte vk, bool mayus)
        {
            if (mayus) keybd_event(0x10, 0, 0, (UIntPtr)Marca);
            keybd_event(vk, 0, 0, (UIntPtr)Marca);
            keybd_event(vk, 0, 2, (UIntPtr)Marca);
            if (mayus) keybd_event(0x10, 0, 2, (UIntPtr)Marca);
        }

        // ------------------------------------------------------------------ el gancho: entradas inyectadas de otros (Steam)
        delegate IntPtr HookProc(int code, IntPtr wp, IntPtr lp);
        static HookProc procTeclado, procRaton;   // (vivos: si el recolector se los lleva, Windows llama a nada)

        static void Gancho()
        {
            try
            {
                procTeclado = (c, wp, lp) =>
                {
                    if (c >= 0)
                    {
                        Kbd k = (Kbd)Marshal.PtrToStructure(lp, typeof(Kbd));
                        uint extra = (uint)k.Extra.ToUInt64();
                        if ((k.Flags & 0x10) != 0 && extra != Marca && extra != MarcaApp) Interlocked.Exchange(ref ajenoEn, DateTime.UtcNow.Ticks);
                    }
                    return CallNextHookEx(IntPtr.Zero, c, wp, lp);
                };
                procRaton = (c, wp, lp) =>
                {
                    if (c >= 0 && (int)wp != 0x0200)   // (moverse no cuenta: solo clics)
                    {
                        Mse m = (Mse)Marshal.PtrToStructure(lp, typeof(Mse));
                        uint extra = (uint)m.Extra.ToUInt64();
                        if ((m.Flags & 0x1) != 0 && extra != Marca && extra != MarcaApp) Interlocked.Exchange(ref ajenoEn, DateTime.UtcNow.Ticks);
                    }
                    return CallNextHookEx(IntPtr.Zero, c, wp, lp);
                };
                IntPtr mod = GetModuleHandle(null);
                IntPtr h1 = SetWindowsHookEx(13, procTeclado, mod, 0), h2 = SetWindowsHookEx(14, procRaton, mod, 0);
                if (h1 == IntPtr.Zero) Log.Write("Mando en avisos: sin gancho del teclado (no se ve si Steam ya convierte el mando)");
                Msg msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch (Exception ex) { Log.Error("Mando en avisos: gancho", ex); }
        }

        // ------------------------------------------------------------------ Win32
        [StructLayout(LayoutKind.Sequential)] struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct Kbd { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Mse { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr H; public uint M; public IntPtr W, L; public uint T; public int X, Y; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint XGetState(uint i, out XState s);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] static extern int GetMessage(out Msg m, IntPtr h, uint a, uint b);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
    }
}
