// MenuAjustes.cs - menu de ajustes en pantalla con el boton central del mando (21-11-2026, 1.0.11)
//
// El usuario: "añade un menu que se vean todas las configuraciones que se pueden activar en la app al presionar el boton home de los
// mandos (el del centro), que se puedan aplicar ahi y darle a aplicar y se aplique todo a la vez, y que sea una ui moderna".
//
// Boton central (Xbox / PS / HOME; PadBtn.Guide) con la imagen de la consola delante = abre / cierra el panel. Teclado: Ctrl+O (y la
// bandeja). Dentro:
//   cruceta (o stick izquierdo) arriba / abajo = fila; izquierda / derecha = valor; A (el de abajo) = siguiente valor, o el boton del pie;
//   B (el de la derecha) o el central = cerrar sin cambiar nada. Teclado: flechas, Intro / Espacio, Esc / Retroceso.
// Nada cambia hasta "Aplicar": entonces se pone todo a la vez como un perfil de juego (EnterGame: applying = true, los ajustes solo se
// guardan) y la imagen se reabre UNA vez (cambio de captura > de modo > RestartLs). Lo cambiado se marca con un punto cian.
// La ventana es propia (capa con alfa por pixel, siempre encima, sin activarse ni coger el foco: la generacion de NVIDIA se apaga sin el)
// y con los pixeles reales de la pantalla de la imagen (contexto PER_MONITOR_AWARE_V2 en el hilo al crearla: sin el, Windows la estira).
// Mientras esta abierta, el mando no hace sus acciones de siempre (todo va al panel). OJO: el boton Xbox tambien abre la Game Bar de
// Windows si esta encendida "Abrir la Game Bar con este boton del mando" (Configuracion > Juegos > Game Bar).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    // Una fila del panel: un ajuste con sus valores
    sealed class FilaAjuste
    {
        public string Id, Nombre, Nota = "";
        public string Ayuda;   // (1.1.2) una segunda linea debajo, a todo lo ancho (la fila ocupa dos)
        // (1.3.5 ronda 13) la pestaña de la fila (0 = Ajustes, 1 = Bluetooth), su explicacion larga (la tarjeta "Cómo se hace") y si es una
        // fila de pastillas de accion (A la hace; no es un valor que se elige)
        public int Pagina;
        public string Guia;
        public bool Boton;
        public int Grupo; public bool Cabecera;   // (1.3.12, MenuGrupos.cs) seccion de la pestaña de Ajustes y si esta fila la abre
        public List<string> Vals = new List<string>(), Txts = new List<string>();
        public int Sel, Orig;
        public bool Visible = true, Activa = true, Carrusel;
        // (1.2.2, MULTI) valores que se ven pero no se eligen (gris, con candado): el motivo de cada uno ("" = se puede). Visible puede
        // cambiar en marcha: una fila escondida no cuenta ni se aplica. (1.2.4 ronda 6, QUITAFG: la fila del multiplicador ya no esta)
        public List<string> Bloq = new List<string>();
        public bool Bloqueado(int i) { return i >= 0 && i < Bloq.Count && !string.IsNullOrEmpty(Bloq[i]); }
        public bool Cambiada { get { return Visible && Activa && Sel != Orig; } }
        public string Val { get { return Sel >= 0 && Sel < Vals.Count ? Vals[Sel] : ""; } }
        public void Poner(List<string> vals, List<string> txts, string elegido, string original)
        {
            Vals = vals; Txts = txts;
            Sel = Math.Max(0, vals.IndexOf(elegido));
            Orig = vals.IndexOf(original);   // (-1: lo de ahora no esta en la lista: cualquiera cuenta como cambio)
        }
    }

    // ---------------------------------------------------------------- el modelo de DLSS elegido (1.0.12)
    // El usuario: "añade a las opciones de escalador diferentes dlss". "" = el de siempre (el de la tabla del modo / motor_modelo_*); si no,
    // la letra (E, J, K, L, M) en el motor propio (preset=) y en Magpie (renderPreset: 5, 10, 11, 12, 13). Para todos los juegos, en
    // data\games\dlss_model_choice.txt
    partial class Config
    {
        static string dlssPick;
        static readonly object dlssPickSync = new object();
        static string DlssPickFile { get { return Path.Combine(Paths.Datos, @"games\dlss_model_choice.txt"); } }
        public static readonly string[] DlssPicks = { "M", "L", "K", "J", "E" };

        public static string DlssPick
        {
            get
            {
                string p = dlssPick;
                if (p != null) return p;
                lock (dlssPickSync)
                {
                    if (dlssPick == null)
                    {
                        string v = "";
                        try { if (File.Exists(DlssPickFile)) v = File.ReadAllText(DlssPickFile).Trim().ToUpperInvariant(); } catch { }
                        dlssPick = Array.IndexOf(DlssPicks, v) >= 0 ? v : "";
                        if (dlssPick.Length > 0) Log.Write("DLSS: modelo elegido en el menu de ajustes: " + EngineModelName(dlssPick));
                    }
                    return dlssPick;
                }
            }
            set
            {
                string v = (value ?? "").Trim().ToUpperInvariant();
                if (Array.IndexOf(DlssPicks, v) < 0) v = "";
                lock (dlssPickSync) dlssPick = v;
                try { Guardado.Escribir(DlssPickFile, v); } catch (Exception ex) { Log.Error("Guardando el modelo de DLSS elegido", ex); }
            }
        }

        public static int DlssPickNum(string l)
        {
            switch (l) { case "M": return 13; case "L": return 12; case "K": return 11; case "J": return 10; case "E": return 5; default: return 0; }
        }
    }

    // ---------------------------------------------------------------- la ventana
    sealed class VentanaAjustes : NativeWindow, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Sz { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)] struct BmpInfo { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant; }
        [StructLayout(LayoutKind.Sequential)] struct Rc { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MonInfo { public int Size; public Rc Monitor, Work; public int Flags; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BmpInfo bi, uint usage, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Pt pos, ref Sz size, IntPtr src, ref Pt srcPos, int key, ref Blend b, int flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MonInfo mi);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

        public readonly float U;            // escala: alto de la pantalla / 1080
        readonly int w, h;
        readonly Pt at;
        IntPtr memDc, dib, oldBmp;
        Bitmap surface;
        bool shown;
        byte alpha;

        // h0: la ventana de la imagen (su pantalla); filas: cuantas como mucho (para el alto)
        // (pruebas, AjPruebaPng: otra escala y otro alto de pantalla, y sin ventana real: solo la superficie, para guardarla a PNG)
        public static bool Prueba;
        public static float UPrueba;
        public static int PantallaAltoPrueba;

        public VentanaAjustes(IntPtr imagen, float filas)
        {
            IntPtr prevCtx = IntPtr.Zero;
            try { prevCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }   // PER_MONITOR_AWARE_V2: pixeles reales
            try
            {
                MonInfo mi = new MonInfo(); mi.Size = Marshal.SizeOf(typeof(MonInfo));
                IntPtr mon = imagen != IntPtr.Zero ? MonitorFromWindow(imagen, 2) : MonitorFromPoint(new Pt(), 1);
                Rectangle scr = GetMonitorInfo(mon, ref mi) ? Rectangle.FromLTRB(mi.Monitor.L, mi.Monitor.T, mi.Monitor.R, mi.Monitor.B) : Screen.PrimaryScreen.Bounds;
                if (Prueba && PantallaAltoPrueba > 0) scr = new Rectangle(scr.X, scr.Y, scr.Width, PantallaAltoPrueba);
                U = Prueba && UPrueba > 0 ? UPrueba : Math.Max(0.6f, scr.Height / 1080f);
                Size panel = Panel(U, filas);
                int m = (int)(Margen * U);
                w = panel.Width + 2 * m; h = Math.Min(scr.Height, panel.Height + 2 * m);
                at = new Pt { X = scr.X + (scr.Width - w) / 2, Y = scr.Y + (scr.Height - h) / 2 };
                BmpInfo bi = new BmpInfo { Size = Marshal.SizeOf(typeof(BmpInfo)), Width = w, Height = -h, Planes = 1, BitCount = 32 };
                IntPtr bits, screen = GetDC(IntPtr.Zero);
                try { memDc = CreateCompatibleDC(screen); dib = CreateDIBSection(screen, ref bi, 0, out bits, IntPtr.Zero, 0); }
                finally { ReleaseDC(IntPtr.Zero, screen); }
                if (memDc == IntPtr.Zero || dib == IntPtr.Zero || bits == IntPtr.Zero) { Dispose(); throw new InvalidOperationException("sin superficie para el menu de ajustes"); }
                oldBmp = SelectObject(memDc, dib);
                surface = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
                CreateParams cp = new CreateParams();
                cp.Caption = "ConsoleEnhancer · Ajustes";
                cp.X = at.X; cp.Y = at.Y; cp.Width = w; cp.Height = h;
                cp.Style = unchecked((int)0x80000000);                  // WS_POPUP
                // (2.2.28, el usuario: "haz que se puedan tocar los ajustes de la app con teclado y raton") sin TRANSPARENT (0x20): el raton es del
                // menu (MenuRaton.cs). Sigue sin activarse (NOACTIVATE + MA_NOACTIVATE): el foco se queda en la imagen
                cp.ExStyle = 0x80000 | 0x08000000 | 0x80 | 0x8;   // LAYERED | NOACTIVATE | TOOLWINDOW | TOPMOST
                if (!Prueba) CreateHandle(cp);
            }
            finally { try { if (prevCtx != IntPtr.Zero) SetThreadDpiAwarenessContext(prevCtx); } catch { } }
        }

        // ---- medidas (en "u": pixeles a 1080p) ----
        public const float Margen = 28, Ancho = 1160, Cab = 166, Fila = 60, Pie = 146, ColValor = 660, GuiaAlto = 168;   // (1.3.5: GuiaAlto = la tarjeta "Cómo se hace" de la pestaña Bluetooth)
        static Size Panel(float u, float filas) { return new Size((int)(Ancho * u), (int)((Cab + filas * Fila + 22 + Pie) * u)); }

        public Graphics Lienzo()
        {
            Graphics g = Graphics.FromImage(surface);
            g.CompositingMode = CompositingMode.SourceCopy;
            using (SolidBrush clear = new SolidBrush(Color.FromArgb(0, 0, 0, 0))) g.FillRectangle(clear, 0, 0, w, h);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            return g;
        }
        // (1.3.12) la sombra y el panel, pintados una vez por ventana (a 4K son lo mas caro de cada repintado)
        Bitmap fondo;
        public void Fondo(Graphics g, Action<Graphics> pinta)
        {
            if (fondo == null)
            {
                fondo = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (Graphics f = Graphics.FromImage(fondo))
                {
                    f.SmoothingMode = SmoothingMode.AntiAlias;
                    f.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    pinta(f);
                }
            }
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(fondo, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
        }
        public int Desliz;   // (1.3.12) al abrirse sube unos pixeles mientras aparece: se mueve la ventana, no se repinta
        public int W { get { return w; } }
        public int H { get { return h; } }

        public void Mostrar(byte a)
        {
            if (Handle == IntPtr.Zero || surface == null) return;
            alpha = a;
            GdiFlush();
            Pt dst = at, src = new Pt();
            dst.Y += Desliz;
            Sz size = new Sz { W = w, H = h };
            Blend b = new Blend { Op = 0, Flags = 0, Alpha = a, Format = 1 };
            IntPtr screen = GetDC(IntPtr.Zero);
            try { UpdateLayeredWindow(Handle, screen, ref dst, ref size, memDc, ref src, 0, ref b, 2); }
            finally { ReleaseDC(IntPtr.Zero, screen); }
            if (!shown) { ShowWindow(Handle, 4); shown = true; }   // SW_SHOWNOACTIVATE
            Encima();
        }
        public void Repintar() { Mostrar(alpha); }
        // (1.2.2, pruebas: lo pintado a un PNG, sin depender de una captura de pantalla; el "ajpng" de las pruebas por la tuberia)
        public void GuardarPng(string path) { if (surface == null) return; GdiFlush(); surface.Save(path, ImageFormat.Png); }
        public void Encima() { if (Handle != IntPtr.Zero) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }

        // (2.2.28) el raton: (mensaje, x, y, rueda) con x / y en pixeles de la superficie (los de lo pintado). Lo pone TrayApp (MenuRaton.cs)
        public static Action<int, int, int, int> Raton;
        [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE: MA_NOACTIVATE
            if (m.Msg == 0x20) { SetCursor(LoadCursor(IntPtr.Zero, (IntPtr)32512)); m.Result = (IntPtr)1; return; }   // WM_SETCURSOR: la flecha
            if (m.Msg == 0x200 || m.Msg == 0x201 || m.Msg == 0x203 || m.Msg == 0x204 || m.Msg == 0x20A)
            {
                long lp = m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF), y = (short)((lp >> 16) & 0xFFFF), rueda = 0;
                if (m.Msg == 0x20A)   // WM_MOUSEWHEEL: en coordenadas de pantalla
                {
                    rueda = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    x -= at.X; y -= at.Y + Desliz;
                }
                Action<int, int, int, int> r = Raton;
                if (r != null) { try { r(m.Msg == 0x203 ? 0x201 : m.Msg, x, y, rueda); } catch { } }   // (doble clic = otro clic)
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
            if (surface != null) { surface.Dispose(); surface = null; }
            if (fondo != null) { fondo.Dispose(); fondo = null; }
            if (memDc != IntPtr.Zero) { if (oldBmp != IntPtr.Zero) SelectObject(memDc, oldBmp); DeleteDC(memDc); memDc = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
        }
    }

    // ---------------------------------------------------------------- la parte de TrayApp
    partial class TrayApp
    {
        enum AjOrden { Arriba, Abajo, Izq, Der, Ok, Atras, PestIzq, PestDer, PestAlt, Salir }   // (2.1.0: sin Borrar / Mayus / Guardar, eran del teclado de Remote Play)

        List<FilaAjuste> ajFilas = new List<FilaAjuste>();
        // (1.3.5 ronda 13) pestañas: 0 = Ajustes, PagBt = 1 = Bluetooth (2.1.0: sin la de Remote Play; en el menu de la consola solo la de
        // Bluetooth). Cada una recuerda su fila enfocada
        int ajPagina;
        readonly int[] ajFocoPag = new int[3];   // (2.2.1: + la pestaña Sonido, PagSon)
        string ajPs5Firma = "";
        VentanaAjustes ajVentana;
        volatile bool ajustesAbierto;
        int ajFoco;                           // indice en la navegacion: filas visibles y activas, luego Aplicar (-1) y Cancelar (-2)
        float ajScroll = 0;                   // (1.3.5 ronda 13) desplazamiento vertical de las filas, en pixeles
        int ajPie = -1;                      // -1 = la navegacion esta en las filas; 0 = Aplicar; 1 = Cancelar; 2 = Cerrar la app
        // (2.2.20, el usuario: "Añade en la aplicacion misma en los ajustes de console enhancer un ajuste para cerrar la aplicacion") el tercer boton
        // del pie, junto a Aplicar / Cancelar (2.2.21 lo subio a la cabecera; 2.2.28, el usuario: "pon el boton de cerrar console enhancer donde
        // estaba antes mejor": otra vez en el pie). Tambien el boton Menu / Options / + del mando (o F10), en todas las pestañas. Dos veces: la
        // primera pide confirmarlo (AjSalirS)
        DateTime ajSalirPedido = DateTime.MinValue;
        const double AjSalirS = 4;
        bool AjSalirArmado { get { double d = (DateTime.Now - ajSalirPedido).TotalSeconds; return d >= 0 && d < AjSalirS; } }
        System.Windows.Forms.Timer ajTimer;   // fundido de entrada y "siempre encima" cada 0,5 s
        int ajFundido;
        DateTime ajCerradoEn = DateTime.MinValue;
        // (1.2.4 r7, coordinador; el usuario: "no me detecta el boton home del mando de pc, no reacciona"): el menu se abria con el boton
        // central y se cerraba solo 2-5 ms despues ("cerrar sin aplicar"): la misma pulsacion llegaba tambien como Atras (el receptor del
        // mando tiene ademas un teclado HID que manda su tecla, o el mando la da como B). Atras en los primeros ms tras abrir no cierra
        DateTime ajAbiertoEn = DateTime.MinValue;
        const int AjAtrasTrasAbrirMs = 450;

        // ---- del mando (GamepadLoop, su hilo) ----
        bool ajGuiaAntes;
        uint ajAntes;
        DateTime ajRepDesde = DateTime.MinValue, ajRepUlt = DateTime.MinValue;
        uint ajRepDir;

        // true = el mando es del menu este paso (GamepadLoop no hace nada mas)
        bool AjustesMando(PadSnapshot s)
        {
            Ps5PadTick();   // (ronda 13, MANDOS: los roles de mando y el silencio, un solo sitio; MenuMandos.cs)
            uint bt = s.Buttons;
            bool guia = (bt & PadBtn.Guide) != 0;
            // 22-11 (1.2.2, MENU): cada pulsacion cuenta aunque ya se haya soltado (PadHub.GuidePresses) y, si no se puede abrir aun, se
            // abre en cuanto se pueda o se dice por que no (src\Lanzador\AjustesGuia.cs). Antes: solo si seguia pulsada en esta lectura y
            // con PuedeAbrirAjustes en ese momento; si no, nada (ni en pantalla)
            bool guiaNueva = AjGuiaNueva(s);
            ajGuiaAntes = guia;
            if (guiaNueva)
            {
                guiaEn = DateTime.Now;   // (2.2.20: si Steam abre su menu con el mismo boton, se le cierra; SteamBigPicture.cs)
                if (ajustesAbierto) { OnUi(delegate { AjustesCerrar("boton central"); }); return true; }
                AjGuiaPulsada("boton central");
                ajAntes = bt;
                return true;
            }
            if (!ajustesAbierto)
            {
                ajAntes = bt;
                // (un momento tras cerrar: lo que siga pulsado no hace lo de siempre)
                return (DateTime.Now - ajCerradoEn).TotalMilliseconds < 250;
            }
            // El stick izquierdo como la cruceta
            uint dir = bt & (PadBtn.Up | PadBtn.Down | PadBtn.Left | PadBtn.Right);
            if (s.LY > 16000) dir |= PadBtn.Up; else if (s.LY < -16000) dir |= PadBtn.Down;
            if (s.LX < -16000) dir |= PadBtn.Left; else if (s.LX > 16000) dir |= PadBtn.Right;
            uint pulsado = bt & ~ajAntes;
            ajAntes = bt;
            if ((pulsado & PadBtn.A) != 0) Ajuste(AjOrden.Ok);
            else if ((pulsado & PadBtn.B) != 0) Ajuste(AjOrden.Atras);
            else if ((pulsado & PadBtn.LB) != 0) Ajuste(AjOrden.PestIzq);   // (1.3.5: LB / L1 y RB / R1 cambian de pestaña)
            else if ((pulsado & PadBtn.RB) != 0) Ajuste(AjOrden.PestDer);
            else if ((pulsado & PadBtn.Start) != 0) Ajuste(AjOrden.Salir);   // (2.2.20: «Cerrar la app», el tercer boton del pie)
            if (pulsado != 0 || dir != 0) AjPistasMando();   // (2.2.28: las pistas del pie, con los botones del mando)
            // Direcciones con repeticion al mantener (0,38 s y luego cada 0,11 s)
            uint una = (dir & PadBtn.Up) != 0 ? PadBtn.Up : (dir & PadBtn.Down) != 0 ? PadBtn.Down : (dir & PadBtn.Left) != 0 ? PadBtn.Left : (dir & PadBtn.Right) != 0 ? PadBtn.Right : 0;
            DateTime now = DateTime.Now;
            if (una == 0) ajRepDir = 0;
            else if (una != ajRepDir) { ajRepDir = una; ajRepDesde = now; ajRepUlt = now; AjusteDir(una); }
            else if ((now - ajRepDesde).TotalMilliseconds > 380 && (now - ajRepUlt).TotalMilliseconds > 110) { ajRepUlt = now; AjusteDir(una); }
            return true;
        }

        void AjusteDir(uint d)
        {
            Ajuste(d == PadBtn.Up ? AjOrden.Arriba : d == PadBtn.Down ? AjOrden.Abajo : d == PadBtn.Left ? AjOrden.Izq : AjOrden.Der);
        }

        void Ajuste(AjOrden o) { OnUi(delegate { AjustesOrden(o); }); }

        // ---- teclado (KeyHook, hilo de la interfaz): true = la tecla es del menu ----
        bool AjustesTecla(uint vk)
        {
            if (!ajustesAbierto) return false;
            if (vk == 0x1B && DateTime.Now < escSteamHasta) return false;   // (2.2.20: el Escape que la app manda a Steam, no al menu)
            AjPistasTeclado();   // (2.2.28: las pistas del pie, con las teclas)
            switch (vk)
            {
                case 0x21: AjustesOrden(AjOrden.PestIzq); return true;   // (2.2.28: Re Pag / Av Pag cambian de pestaña, como LB / RB)
                case 0x22: AjustesOrden(AjOrden.PestDer); return true;
                case 0x26: AjustesOrden(AjOrden.Arriba); return true;
                case 0x28: AjustesOrden(AjOrden.Abajo); return true;
                case 0x25: AjustesOrden(AjOrden.Izq); return true;
                case 0x27: AjustesOrden(AjOrden.Der); return true;
                case 0x0D: case 0x20: AjustesOrden(AjOrden.Ok); return true;
                case 0x1B: case 0x08: AjustesOrden(AjOrden.Atras); return true;
                case 0x09: AjustesOrden(AjOrden.PestAlt); return true;
                case 0x79: AjustesOrden(AjOrden.Salir); return true;   // (2.2.20: F10 = «Cerrar la app»)   // (1.3.5: Tab cambia de pestaña)
                default: return false;
            }
        }

        // ¿Se puede abrir? Con la imagen de la consola delante y fuera de cambios. aviso: en el menu de la consola, lo dice
        // (pruebas: CE_AJUSTES_PRUEBA=1 lo abre sin consola, solo para verlo; aplicar sigue pidiendo la imagen)
        static readonly bool AjPrueba = Environment.GetEnvironmentVariable("CE_AJUSTES_PRUEBA") == "1";

        // 22-11 (1.2.2, MENU): lo decide AjustesPuede (src\Lanzador\AjustesGuia.cs): tambien sobre el puente / el telon mientras Magpie prepara;
        // lo pasajero (6 s de imagen nueva, 4 s tras salir del menu de la consola, otra captura...) en cola. aviso: lo dice (log y pantalla)
        bool PuedeAbrirAjustes(bool aviso)
        {
            string no, txt;
            AjPuede r = AjustesPuede(out no, out txt);
            if (r == AjPuede.Si) return true;
            if (aviso && (DateTime.Now - ajNoLog).TotalSeconds > 2) { ajNoLog = DateTime.Now; Log.Write("Menu de ajustes: no se abre: " + no); AjAvisoNo(txt); }
            return false;
        }
        DateTime ajNoLog = DateTime.MinValue;
        DateTime salioMenuEn = DateTime.MinValue;   // (1.0.12) cuando se salio del menu de la consola (LeaveHome / LeaveHomeGrace)

        // ---------------- abrir / cerrar (hilo de la interfaz) ----------------
        void AjustesAbrir(string desde)
        {
            if (ajustesAbierto) return;
            if (!PuedeAbrirAjustes(false)) return;
            try
            {
                ajEnHome = Ps5EnHome();
                ajPagina = ajEnHome ? PagBt : 0;   // (en el menu de la consola solo esta la de Bluetooth; en un juego se abre en Ajustes)
                ajFocoPag[0] = ajFocoPag[1] = 0;
                AjustesModelo();
                ajFirma = AjFirma(ajFilas, curGame);
                IntPtr img = mpvWindow;
                float altas = AjAltas(ajFilas);   // (1.2.2: sin las escondidas)
                ajVentana = new VentanaAjustes(img, altas);
                ajustesAbierto = true;
                ajAbiertoEn = DateTime.Now;
                ajPie = -1; ajFoco = 0; ajScroll = 0;
                ajConTeclado = !desde.StartsWith("boton central", StringComparison.Ordinal);   // (2.2.28: Ctrl+O o la bandeja: pistas de teclado)
                AjRatonPoner();
                AjustesFocoValido(+1);
                ajFundido = 0;
                AjustesPintar(0);
                if (ajTimer == null)
                {
                    ajTimer = new System.Windows.Forms.Timer();
                    ajTimer.Interval = 16;
                    ajTimer.Tick += delegate { AjustesTick(); };
                }
                ajTimer.Interval = 16;
                ajTimer.Start();
                if (AjCambiando()) AjSobreElPuente(); // (22-11, 1.2.2: abierto mientras Magpie prepara, src\Lanzador\AjustesGuia.cs)
                Log.Write("Menu de ajustes abierto (" + desde + ")");
                SonidosMenu.Toca(Snd.Abrir);
                lock (cmdQueue) cmdQueue.Add(JsonCmd("script-message", "switch2-vigila", "0"));   // (1.3.1, FPS: el motor no juzga los fps con el menu encima; EngineEscalera.cs)
                RitmoDiag.Ventanal("el menu de ajustes encima de la imagen");   // (1.2.3 RITMO2: sus tirones no son del camino, Ritmo.cs)
            }
            catch (Exception ex) { Log.Error("Menu de ajustes: abrir", ex); AjustesCerrar(null); }
        }

        void AjustesTick()
        {
            if (!ajustesAbierto || ajVentana == null) { if (ajTimer != null) ajTimer.Stop(); return; }
            if (ajFundido < 8)
            {
                ajFundido++;
                double t = ajFundido / 8.0;
                double e = 1 - Math.Pow(1 - t, 3);
                ajVentana.Desliz = (int)Math.Round((1 - e) * 30 * ajVentana.U);
                ajVentana.Mostrar((byte)Math.Round(255 * e));
                if (ajFundido == 8) ajTimer.Interval = AjCambiando() ? 100 : 500;
                return;
            }
            ajVentana.Encima();
            if (ps5MandosOn && ajPagina == PagBt && Ps5MandosRefresca()) AjustesPintar(-1);   // (ronda 13: la lista de mandos, viva)
            if (btAuriOn && ajPagina == PagBt && BtAuriTick()) AjustesPintar(-1);              // (2.1.1: la de los auriculares; MenuAuriculares.cs)
            // 22-11 (1.2.2): con la imagen cambiando (el puente, el telon, la ventana de Magpie al presentar salen encima) cada 0,1 s
            bool cambiando = AjCambiando();
            ajTimer.Interval = cambiando ? 100 : ajPagina == PagBt && BtGestor.Buscando ? 200 : 500;   // (1.3.13: buscando Bluetooth, la lista y el radar al momento)
            // La imagen se ha ido (consola apagada...) o se ha vuelto al menu de la consola: fuera. 22-11 (1.2.2): mientras Magpie prepara
            // (puente, telon) sigue abierto (AjustesSigue, src\Lanzador\AjustesGuia.cs)
            string porque;
            bool eraCambiando = ajEraCambiando;
            ajEraCambiando = cambiando;
            if (!AjustesSigue(out porque)) AjustesCerrar(porque);
            else if (cambiando) { if ((DateTime.Now - ajPintadoCambiando).TotalMilliseconds > 450) { ajPintadoCambiando = DateTime.Now; AjustesRefrescar(); AjustesPintar(-1); } }
            else
            {
                AjustesRefrescar();
                if (eraCambiando && ajVentana != null) AjustesPintar(-1);   // (sin el "preparando la imagen")
                else if (ajVentana != null && ajPagina == PagBt && Ps5PintaFirma() != ajPs5Firma) AjustesPintar(-1);   // (1.3.5: un mensaje que caduca, "¿Seguro?", lo de Bluetooth)
            }
        }
        DateTime ajPintadoCambiando = DateTime.MinValue;
        bool ajEraCambiando;

        // (1.1.2, el usuario: "si se cambian los ajustes que se vean reflejados en la interfaz del boton home"): con el menu abierto, lo
        // de ahora se vuelve a mirar cada 0,5 s (botones, atajos, bandeja, otro juego, un "Aplicar" que acaba, cambios por fps bajos...):
        // si algo ha cambiado, las filas muestran lo nuevo; lo que el usuario ya habia cambiado en el menu y no ha aplicado se queda
        static string AjFirma(List<FilaAjuste> filas, string juego)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(juego ?? "");
            foreach (FilaAjuste f in filas)
                sb.Append('|').Append(f.Id).Append('=').Append(f.Orig >= 0 && f.Orig < f.Vals.Count ? f.Vals[f.Orig] : "?")
                  .Append(f.Activa ? "" : "-").Append(':').Append(string.Join(",", f.Vals.ToArray())).Append(':').Append(string.Join(",", f.Bloq.ToArray())).Append(f.Boton ? f.Nombre + f.Ayuda + string.Join(",", f.Txts.ToArray()) : "");
            return sb.ToString();
        }
        string ajFirma;
        bool ajRefrescando;

        void AjustesRefrescar()
        {
            if (ajVentana == null || passesBusy || relaunchSize != null || relaunchEngine) return;   // (a medio cambiar: al acabar)
            List<FilaAjuste> viejas = new List<FilaAjuste>(ajFilas);
            FilaAjuste foco = AjFilaFoco();
            string idFoco = foco != null ? foco.Id : null;
            // (1.2.4 ronda 7, INTEGRA7: ajRefrescando = lo elegido sin aplicar en las filas con candado -smx4Quiere, efgQuiere- no vuelve a lo guardado)
            ajRefrescando = true;
            try { AjustesModelo(); }
            catch (Exception ex) { Log.Error("Menu de ajustes: refrescar", ex); ajFilas.Clear(); ajFilas.AddRange(viejas); return; }
            finally { ajRefrescando = false; }
            string firma = AjFirma(ajFilas, curGame);
            if (firma == ajFirma) { ajFilas.Clear(); ajFilas.AddRange(viejas); return; }   // (nada nuevo: sigue todo como estaba)
            // Lo cambiado en el menu sin aplicar se mantiene (si sigue siendo posible)
            // 21-11 (1.2.1, pendiente de la revision: "tipo del menu se pierde en un refresco con el modo cambiado"): la lista de tipos de
            // generacion depende del modo elegido; el modelo nuevo la trae para el modo de AHORA y el tipo elegido para el otro modo no estaba
            // en ella: se perdia. Ahora se pone lo cambiado, se recalcula lo que depende (AjustesDepende) y se vuelve a poner lo que antes no
            // cabia. Y con el modo cambiado, el tipo que se veia aunque no se tocara (es el que se aplicara con ese modo)
            FilaAjuste viejoModo = null;
            foreach (FilaAjuste v in viejas) if (v.Id == "modo") viejoModo = v;
            bool modoCambiado = viejoModo != null && viejoModo.Cambiada;
            List<FilaAjuste> sinSitio = new List<FilaAjuste>();
            foreach (FilaAjuste v in viejas)
            {
                if (!v.Cambiada && !(modoCambiado && v.Id == "tipo")) continue;
                FilaAjuste n = AjFila(v.Id);
                if (n == null) continue;
                int i = n.Vals.IndexOf(v.Val);
                if (i >= 0) n.Sel = i; else sinSitio.Add(v);
            }
            AjustesDepende(false);
            if (sinSitio.Count > 0)
            {
                foreach (FilaAjuste v in sinSitio)
                {
                    FilaAjuste n = AjFila(v.Id);
                    if (n == null) continue;
                    int i = n.Vals.IndexOf(v.Val);
                    if (i >= 0) n.Sel = i;
                }
                AjustesDepende(false);
            }
            ajFirma = firma;   // (la del modelo recien hecho: si no, se volveria a refrescar cada vez)
            Log.Write("Menu de ajustes: actualizado con lo de ahora");
            float altas = AjAltas(ajFilas), altasAntes = AjAltas(viejas);   // (1.2.2: sin las escondidas)
            if (altas != altasAntes)
            {
                // Otro numero de filas: otra ventana del tamaño nuevo, ya opaca
                // (1.2.02: la nueva antes de quitar la vieja: si fallaba, el menu quedaba invisible quedandose el mando)
                VentanaAjustes nueva = new VentanaAjustes(mpvWindow, altas);
                try { ajVentana.Dispose(); } catch { }
                ajVentana = nueva;
            }
            List<FilaAjuste> nav = AjNavegables();
            if (ajPie < 0) { int k = idFoco == null ? -1 : nav.FindIndex(delegate(FilaAjuste f) { return f.Id == idFoco; }); ajFoco = k >= 0 ? k : 0; }
            AjustesFocoValido(+1);
            AjustesPintar(255);
            ajVentana.Encima();
        }

        // (1.1.2, el usuario: "he salido al menu home y ha tardado mucho en quitar el menu de configuracion"): el telon congelado del
        // HOME es una copia de la pantalla, con el menu de ajustes encima si seguia abierto, y se quedaba ~5 s hasta la imagen nueva.
        // Desde cualquier hilo: lo quita en el de la interfaz; espera = hasta 300 ms a que se haya ido (antes de copiar la pantalla)
        void AjustesQuitarYa(string porque, bool espera)
        {
            if (!ajustesAbierto) return;
            OnUi(delegate { AjustesCerrar(porque); });
            if (!espera) return;
            Stopwatch sw = Stopwatch.StartNew();
            while (ajustesAbierto && sw.ElapsedMilliseconds < 300) System.Threading.Thread.Sleep(5);
            System.Threading.Thread.Sleep(20); // (DWM: un refresco para que la ventana deje de verse)
        }

        // (29-11, el usuario: "si no se alcanzan los fps objetivo y redirige a Ajustes, impide salir de Ajustes hasta alcanzar la meta y muestra
        // un aviso en rojo") tras un "nollega" del calculo (PantallaCalculo.cs) el menu se abre con el aviso rojo y no se cierra con el mando /
        // el teclado (Atras, Cancelar, el boton central, Aplicar sin cambios) hasta aplicar ajustes con los que el calculo diga "ok". Si se va
        // la imagen (consola apagada, su menu...) se cierra igual y el bloqueo sigue hasta el siguiente calculo
        volatile bool ajFpsBloqueoSi;
        string ajFpsBloqueoJuego;
        // (solo en el juego donde no se llego: otro juego trae otros ajustes)
        bool ajFpsBloqueo
        {
            get { return ajFpsBloqueoSi && ajFpsBloqueoJuego == curGame; }
            set { ajFpsBloqueoSi = value; ajFpsBloqueoJuego = curGame; }
        }
        static bool AjCierreDelUsuario(string porque)
        {
            return porque == "boton del microfono" || porque == "boton central" || porque == "cancelar" || porque == "cerrar sin aplicar" || porque == "aplicar sin cambios";
        }

        void AjustesCerrar(string porque)
        {
            if (ajFpsBloqueo && ajustesAbierto && AjCierreDelUsuario(porque))
            {
                Log.Write("Menu de ajustes: no se cierra (" + porque + "): no se llega a los fps objetivo; hay que cambiar algun ajuste");
                SonidosMenu.Toca(Snd.Error);
                AjustesPintar(-1);
                return;
            }
            bool era = ajustesAbierto;
            ajustesAbierto = false;
            if (era && (porque == "boton del microfono" || porque == "boton central" || porque == "cancelar" || porque == "cerrar sin aplicar" || porque == "aplicar sin cambios")) SonidosMenu.Toca(Snd.Cerrar);
            ajCerradoEn = DateTime.Now;
            if (ajTimer != null) ajTimer.Stop();
            if (ajVentana != null) { try { ajVentana.Dispose(); } catch { } ajVentana = null; }
            if (era && porque != null) Log.Write("Menu de ajustes cerrado (" + porque + ")");
            if (era) RitmoDiag.Ventanal("el menu de ajustes (al quitarse)");   // (1.2.3 RITMO2, src\Lanzador\Ritmo.cs)
            if (era) lock (cmdQueue) cmdQueue.Add(JsonCmd("script-message", "switch2-vigila", "1"));   // (1.3.1, FPS: EngineEscalera.cs, 2 s de calma)
        }

        // ---------------- el modelo: lo de ahora ----------------
        static readonly string[] AjCapturas = { "1280x720", "1920x1080", "2560x1440", "3840x2160" };

        FilaAjuste AjFila(string id) { foreach (FilaAjuste f in ajFilas) if (f.Id == id) return f; return null; }

        void AjustesModelo()
        {
            PrepareCfg();
            ajFilas.Clear();
            int modo = cfg.ModoFps;
            bool sino;

            FilaAjuste cap = new FilaAjuste { Id = "cap", Nombre = Tx.T("Captura", "Capture") };
            List<string> cv = new List<string>(), ct = new List<string>();
            foreach (string c in AjCapturas)
            {
                bool util = true;
                try { util = Consolas.Actual.CapturaUtil(c); } catch { }
                if (!util && c != cfg.VideoSize) continue;
                cv.Add(c); ct.Add(c == "3840x2160" ? "4K" : SizeName(c));
            }
            cap.Poner(cv, ct, cfg.VideoSize, cfg.VideoSize);

            FilaAjuste mo = new FilaAjuste { Id = "modo", Nombre = Tx.T("Modo", "Mode") };
            mo.Poner(new List<string> { "30", "40", "60", "120" }, new List<string> { "30 fps", "40 fps", "60 fps", "120 fps" }, modo.ToString(), modo.ToString());   // (1.3.2, MODO40)

            FilaAjuste fg = new FilaAjuste { Id = "fg", Nombre = Tx.T("Generación de fotogramas", "Frame generation") };
            sino = fgWanted && cfg.FgAvailable;
            fg.Poner(SiNo(), SiNoTxt(), sino ? "1" : "0", sino ? "1" : "0");
            fg.Visible = cfg.FgAvailable;

            FilaAjuste tipo = new FilaAjuste { Id = "tipo", Nombre = Tx.T("Tipo de generación", "Frame generation type"), Carrusel = true };
            tipo.Visible = cfg.FgAvailable;
            // (1.2.2-1.2.4: aqui iba la fila "Multiplicador" x2 / x3 / x4. 1.2.4 ronda 6, QUITAFG: fuera, todas x2; solo se elige el tipo)

            FilaAjuste d5 = new FilaAjuste { Id = "d5", Nombre = "DLSS 5" };
            d5.Poner(SiNo(), SiNoTxt(), dlss5Shown ? "1" : "0", dlss5Shown ? "1" : "0");
            // (1.1.2) puesta a mano en extras\ con la app abierta: a magpie\ ya (Magpie la carga la proxima vez que se abre)
            // (1.2.02: el modelo se rehace cada 0,5 s con el menu abierto: como mucho cada 10 s, por si la copia falla)
            if (!Integrado.Dlss5Available && Extras.HayDlss5 && ExtrasToca()) { Ce.PrepararExtras(); Integrado.Dlss5Rever(); }
            d5.Visible = Integrado.Dlss5Available;
            // (28-11, "cuando se aplique dlss 5 que aparezca en el menu al lado del boton de dlss 5 que % se ha aplicado") el % que va de verdad
            // (el motor lo dice: FpsBajo.cs D5PctMotor; baja solo si la grafica no llega)
            // (en el nombre: la Nota solo se pinta en las filas apagadas -"no has puesto el % de dlss 5 que esta aplicado al lado de dlss 5"-)
            // (29-11: tambien en el menu de la consola -lo ultimo que se aplico en el juego-; "creo que has quitado que en los ajustes salga el %")
            if (dlss5Shown && !cfg.Dlss5Off && D5PctMotor > 0) d5.Nombre = Tx.T("DLSS 5 · al " + D5PctMotor + " %", "DLSS 5 · at " + D5PctMotor + " %");
            // (1.1.2, el usuario: "si no he instalado el dlss 5 ponga que no esta instalado y que para instalarlo que meta el archivo en
            // donde haya que ponerlo"): con NVIDIA y sin la DLL, la fila dice "No instalado" y donde va. La app no dice de donde sacarla
            FilaAjuste d5no = new FilaAjuste { Id = "d5info", Nombre = "DLSS 5", Activa = false, Nota = Tx.T("No instalado", "Not installed") };
            d5no.Visible = !Integrado.Dlss5Available && (!Ce.NoNvidia || Ce.GpuAmd);   // (2.2.1: tambien en AMD, DLSS 5 en AMD)
            d5no.Ayuda = Tx.T("Para instalarlo, pon tu archivo " + Integrado.Dlss5Dll + " en la carpeta " + Extras.Dir + " y vuelve a abrir este menú " +
                              "(o en la bandeja: «Añadir DLSS 5 (tu propio archivo)…»)",
                              "To install it, put your " + Integrado.Dlss5Dll + " file in the folder " + Extras.Dir + " and open this menu again " +
                              "(or from the tray: “Add DLSS 5 (your own file)…”)");

            // (1.2.02-1.2.4: aqui iba la fila "DLSS FG · No disponible ahora" -faltaba dlssg_sm86-. 1.2.4 ronda 6, QUITAFG: sin DLSS FG, fuera)

            FilaAjuste niv = new FilaAjuste { Id = "nivel", Nombre = Tx.T("Nivel de DLSS 5", "DLSS 5 level") };
            string nv = Math.Max(1, Math.Min(4, dlss5Level)).ToString();
            niv.Poner(new List<string> { "1", "2", "3", "4" }, new List<string> { "1", "2", "3", "4" }, nv, nv);
            niv.Visible = Integrado.Dlss5Available;

            FilaAjuste pas = new FilaAjuste { Id = "pasadas", Nombre = Tx.T("Pasadas de DLSS 5", "DLSS 5 passes") };
            // (28-11) si el motor ha tenido que quitar pasadas (no caben), la fila enseña las que van de verdad (FpsBajo.cs D5PasadasMotor)
            int pasVan = D5PasadasMotor > 0 && D5PasadasMotor < dlss5Passes && !cfg.Dlss5Off ? D5PasadasMotor : dlss5Passes;
            string pv = Math.Max(1, Math.Min(3, pasVan)).ToString();
            pas.Poner(new List<string> { "1", "2", "3" }, new List<string> { "1", "2", "3" }, pv, pv);
            if (pasVan < dlss5Passes) pas.Nombre = Tx.T("Pasadas de DLSS 5 · " + dlss5Passes + " no caben", "DLSS 5 passes · " + dlss5Passes + " don't fit");
            pas.Visible = Integrado.Dlss5Available;

            // (1.0.12, el usuario: "añade a las opciones de escalador diferentes dlss"): con DLSS de escalador, cada modelo (M, L, K, J, E) y
            // "DLSS auto" (el de siempre segun el modo), y el alternativo detras. (1.0.12: sin la fila del filtro de tramado, a peticion)
            FilaAjuste esc = new FilaAjuste { Id = "esc", Nombre = Tx.T("Escalador", "Upscaler") };
            // (29-11, el usuario: "si se pone dlss automatico que salga luego cual se ha puesto al lado de la opcion") el modelo que el motor usa de
            // verdad (FpsBajo.cs ModeloMotor, "switch2-modelo")
            if (Config.DlssPick.Length == 0 && ModeloMotor.Length > 0 && Ce.EngineUpscaler(cfg) == "dlss")
                esc.Nombre = Tx.T("Escalador · va DLSS ", "Upscaler · using DLSS ") + Config.EngineModelName(ModeloMotor);
            List<string> ev = new List<string>(), et = new List<string>();
            // (04-12, EscaladorRtx.cs) en NVIDIA RTX: DLSS / FSR / XeSS, y la calidad de DLSS en su fila
            bool escRtx = EscRtxSi(cfg);
            if (escRtx) { }
            else if (cfg.Scaler == "dlss" && !Ce.NoNvidia)
            {
                ev.Add("dlss:auto"); et.Add(Tx.T("DLSS automático", "DLSS auto"));
                foreach (string l in Config.DlssPicks) { ev.Add("dlss:" + l); et.Add("DLSS " + Config.EngineModelName(l)); }
            }
            else { ev.Add("normal"); et.Add(cfg.ScalerName(cfg.Scaler)); }
            if (cfg.AltScaler != cfg.Scaler && cfg.AltScaler != "fsr" && cfg.AltScaler != "ninguno") { ev.Add("alt"); et.Add(cfg.ScalerName(cfg.AltScaler)); }
            // (1.2.01, el usuario: "añade opcion de fsr 1 o de directamente no usar reescalado por si no quiere el usuario"): para este juego
            if (cfg.Scaler != "fsr") { ev.Add("pick:fsr"); et.Add("FSR 1"); }
            // (23-11, 1.2.4 ronda 6 DLSSSR; el usuario: "añade reescalado xess si puedes tambien al motor"): XeSS SR, por el motor (EngineSr.cs,
            // libxess.dll de dlls_sr= o junto al motor), tambien en NVIDIA; para este juego como FSR 1
            bool xessSr = false;
            // (1.2.4 ronda 6, INTEGRA6: sin Magpie la DLL de Intel esta en xess\, Paths.HayLib; antes se buscaba en magpie\ y sin el no salia)
            try { xessSr = Paths.HayLib("libxess.dll") || (cfg.EnginePath.Length > 0 && File.Exists(Path.Combine(Path.GetDirectoryName(cfg.EnginePath), "libxess.dll"))); } catch { }
            if (cfg.Scaler != "xess" && xessSr) { ev.Add("pick:xess"); et.Add("XeSS"); }
            // (2.2.1 r2, el usuario: "haz que funcione en nvidia") FSR 4 por FSR4Fast tambien en NVIDIA (y en AMD RX 6000 / 7000), para este juego
            if (escRtx) EscRtx(esc, xessSr);
            else
            {
            if (cfg.Scaler != "fsr4" && (Config.Fsr4FastCarpeta().Length > 0 || scalerPick == "fsr4")) { ev.Add("pick:fsr4"); et.Add("FSR 4"); }
            // (1.3.11, VfgUpscaling.cs) VFG Upscaling (NVIDIA Maxine) con las DLL del usuario en vfx\; para este juego como XeSS, con cualquier generador
            if (Config.VfgSrPuede() || scalerPick == Config.VfgSrId) { ev.Add("pick:" + Config.VfgSrId); et.Add(Config.VfgSrNombre); }
            if (cfg.Scaler != "ninguno") { ev.Add("pick:ninguno"); et.Add(Tx.T("Sin reescalado", "No upscaling")); }
            // (1.2.4 ronda 6, INTEGRA6: el alternativo de R3 / un perfil "escalador alternativo" de antes -RTX Video de Magpie- es ahora FSR 1 o sin
            // reescalado, que no salen como "alt": la fila dice lo que hace de verdad el motor, no DLSS)
            string altPick = !dlssScalerOn && scalerPick.Length == 0 && !ev.Contains("alt") && ev.Contains("pick:" + cfg.AltScaler) ? "pick:" + cfg.AltScaler : "";
            string ea = scalerPick.Length > 0 && cfg.Scaler != scalerPick ? "pick:" + scalerPick : altPick.Length > 0 ? altPick :
                        !dlssScalerOn && ev.Contains("alt") ? "alt" : ev[0] == "normal" ? "normal" : "dlss:" + (Config.DlssPick.Length > 0 ? Config.DlssPick : "auto");
            esc.Poner(ev, et, ea, ea);
            esc.Carrusel = ev.Count > 3;
            }
            esc.Visible = esc.Vals.Count > 1;

            // (1.2.3 MOTOR5 tenia aqui la fila "DLSS 5 por: Motor / Magpie"; 1.2.4 SOLOMOTOR: fuera, no se elige: el motor siempre que sepa, SoloMotor.cs)
            FilaAjuste[] efgF = EfgFilas();   // (1.2.4 ronda 6, ENHANCED: multiplicador y baja latencia de Enhanced FG, EnhancedFg.cs)
            ajFilas.AddRange(new[] { cap, mo, fg, tipo, efgF[0], efgF[1], FsrMulFila(), XeFgPerfilFila(), d5, d5no, niv, pas, esc, DlssCalidadFila(), Fsr4Fila(), RtFila(), RtAjusteFila(), SierraFila() });   // (1.3.3 RTX: Enhanced RT, EnhancedRt.cs)   // (1.3.2, FPS: sin la fila x2 / x4 de Smooth Motion -SmoothX4Fila-: x4 quitado)   // (FGMULTI: el multiplicador de FSR 3 FG, MultiFsr.cs; INTEGRA6: el de Smooth Motion, SmoothX4.cs)
            // (1.2.4 ronda 6, coordinador: las filas que enseña AjustesDepende segun el tipo elegido -multiplicadores de FSR 3 FG, Enhanced FG y
            // Smooth Motion, baja latencia de Enhanced FG- nacen escondidas: si se quitaban aqui no salian nunca; el dibujo ya salta las escondidas)
            ajFilas.RemoveAll(delegate(FilaAjuste f) { return !f.Visible && f.Id != "efgmul" && f.Id != "efglat" && f.Id != "fsrmul" && f.Id != "xeperf" && f.Id != "smx4" && f.Id != "rtq" && !(f.Id == "fsr4v" && fsr4vHay) && !(f.Id == "dlssq" && dlssqHay); });
            // (29-11, el usuario: "quita la opcion de quitar el titulo de console enhancer que hay en el menu") fuera la fila; el logo siempre
            // ajFilas.Add(AppFilaInicio());
            // (29-11, el usuario: "quita la opcion en ajustes de quitar y poner textos ya que no hay ya") fuera la fila; los textos siempre en No
            if (Ps5EnHome()) ajFilas.Clear();   // (menu de la consola: los ajustes de juego no valen; solo la pestaña Bluetooth)
            ajFilas.AddRange(DvFilas());   // (De-Vignette; 2.1.0: MenuPestanas.cs)
            ajFilas.AddRange(BtFilas());   // (1.3.7: la pestaña Bluetooth, MenuBluetooth.cs)
            AjOrdenaGrupos();   // (1.3.12, MenuGrupos.cs)
            AjustesDepende(true);
        }

        static DateTime extrasVisto = DateTime.MinValue;
        static bool ExtrasToca()
        {
            if ((DateTime.Now - extrasVisto).TotalSeconds < 10) return false;
            extrasVisto = DateTime.Now;
            return true;
        }

        // (1.2.2, MULTI; desde la 1.2.4 ronda 6 aqui: estaban en Multiplicador.cs) altura del menu en filas (las de dos lineas cuentan dos;
        // las escondidas, nada)
        // (1.3.5 ronda 13: solo las de la pestaña de ahora, con la tarjeta "Cómo se hace" -en filas-)
        float AjAltas(List<FilaAjuste> filas)
        {
            float n = 0;
            AjMarcaCabeceras(filas);
            foreach (FilaAjuste f in filas) if (f.Visible && f.Pagina == ajPagina) n += AjAltoFila(f);
            if (ajPagina == 0 || ajPagina == PagSon) n += (AjGuiaAjustes + 8) / VentanaAjustes.Fila;   // (1.3.12: la explicacion de la fila; 2.2.1: y en Sonido)
            else if (ajPagina >= 1) n += (VentanaAjustes.GuiaAlto + 8) / VentanaAjustes.Fila;   // (1.3.7: tambien la de Bluetooth)
            return ajPagina == PagBt ? 16f : n;   // (1.3.11: la de Bluetooth, de alto fijo: la busqueda añade y quita filas, se desplaza dentro)
        }

        // El alto de una fila en filas (con explicacion debajo: la de un dispositivo
        // Bluetooth, de una linea; las demas, de dos)
        static float AjAltoFila(FilaAjuste f) { return (f.Ayuda != null ? (f.Activa && f.Id.StartsWith("bt", StringComparison.Ordinal) ? 1.5f : 1.75f) : f.Id == "btestado" ? BtAltoTarjeta() : 1f) + (f.Cabecera ? AjCabeceraAlto : 0f); }

        // Tras un cambio en el menu: si cambia la altura (una fila con su explicacion debajo aparece o se va), la ventana nueva, ya opaca
        void AjRedimensionar(float altasAntes)
        {
            float altas = AjAltas(ajFilas);
            if (altas == altasAntes || ajVentana == null) return;
            VentanaAjustes nueva = new VentanaAjustes(mpvWindow, altas);
            try { ajVentana.Dispose(); } catch { }
            ajVentana = nueva;
            AjustesPintar(255);
            ajVentana.Encima();
        }

        // Un candado pequeño a la izquierda de un valor bloqueado (con lineas: la fuente del menu puede no tener el simbolo)
        static void AjCandado(System.Drawing.Graphics g, System.Drawing.RectangleF cr, float u, System.Drawing.Color c)
        {
            float w = 10 * u, h = 8 * u, x = cr.X + 14 * u, yb = cr.Y + cr.Height / 2 - 1 * u;
            using (System.Drawing.SolidBrush b = new System.Drawing.SolidBrush(c))
            using (System.Drawing.Pen p = new System.Drawing.Pen(c, Math.Max(1f, 1.6f * u)))
            {
                g.FillRectangle(b, x, yb, w, h);
                g.DrawArc(p, x + 2 * u, yb - 6 * u, w - 4 * u, 10 * u, 180, 180);
            }
        }

        // El siguiente valor de una fila sin pasar por los bloqueados (d = +1 / -1; vuelta = carrusel)
        static int AjPaso(FilaAjuste f, int d, bool vuelta)
        {
            int n = f.Vals.Count, s = f.Sel;
            for (int i = 0; i < n; i++)
            {
                int k = s + d;
                if (vuelta) k = (k + n) % n;
                else if (k < 0 || k >= n) return f.Sel;
                s = k;
                if (!f.Bloqueado(s)) return s;
            }
            return f.Sel;
        }

        static List<string> SiNo() { return new List<string> { "1", "0" }; }
        static List<string> SiNoTxt() { return new List<string> { Tx.T("Sí", "On"), Tx.T("No", "Off") }; }

        // Lo que depende de otras filas: el 120 segun la captura, los tipos de generacion del modo elegido, filas apagadas
        void AjustesDepende(bool inicio)
        {
            FilaAjuste cap = AjFila("cap"), mo = AjFila("modo"), fg = AjFila("fg"), tipo = AjFila("tipo"), d5 = AjFila("d5");
            string capSel = cap != null ? cap.Val : cfg.VideoSize;
            int modoAhora = cfg.ModoFps;
            if (mo != null)
            {
                string m = mo.Val;
                List<string> v = new List<string> { "30", "40", "60" }, t = new List<string> { "30 fps", "40 fps", "60 fps" };   // (1.3.2, MODO40)
                // (1.2.01: a 4K el 120 no se ofrece aunque se este en el 120: la capturadora no da 4K a 120 y la app se quedaba cargando)
                if (Puede120(capSel) || (modoAhora == 120 && cfg.Captura120Ok(capSel))) { v.Add("120"); t.Add(Tx.T("120 fps", "120 fps")); }
                if (!v.Contains(m)) m = "60";
                mo.Poner(v, t, m, modoAhora.ToString());
                // (1.3.2, MODO40: con el 40, a que va la captura y lo de la consola)
                mo.Nota = mo.Val != "40" ? "" : cfg.Modo40A120(capSel) ? Tx.T("Captura a 120 Hz · la consola a 120 Hz y el modo de 40 del juego", "Capture at 120 Hz · console at 120 Hz and the game's 40 fps mode")
                                                                        : Tx.T("Captura a 60 Hz: los 40 se reparten parejos (mejor 1440p / 1080p)", "Capture at 60 Hz: 40 fps evened out (better 1440p / 1080p)");
            }
            string modoSel = mo != null ? mo.Val : modoAhora.ToString();
            bool a120 = modoSel == "120";
            if (fg != null) { fg.Activa = !a120; fg.Nota = a120 ? Tx.T("No a 120 fps", "Not at 120 fps") : ""; }
            if (tipo != null)
            {
                bool cap30 = modoSel == "30" || modoSel == "40";   // (1.3.2, MODO40: el 40 con los tipos del 30)
                List<string> opts = a120 ? new List<string>() : GenOptionsFor(cap30, capSel);
                string ahora = AjTipoDe(cap30);
                string sel = inicio ? ahora : tipo.Val;
                string pedido = sel;   // (1.2.2: si no esta con esta captura / modo, lo que va en su lugar no es un cambio, AjTipoForzado)
                if (!opts.Contains(sel)) sel = opts.Contains(ahora) ? ahora : opts.Count > 0 ? opts[0] : "";
                List<string> txt = new List<string>();
                foreach (string o in opts) txt.Add(GenLabel(o, false));
                // (el original: lo de ese modo ahora, solo si el modo no cambia: con otro modo lo elegido siempre se pone)
                tipo.Poner(opts, txt, sel, modoSel == modoAhora.ToString() ? ahora : "\u0000");
                if (modoSel != modoAhora.ToString()) tipo.Orig = tipo.Sel;   // (no cuenta como cambio por si solo)
                bool fgSi = fg == null || fg.Val == "1";
                tipo.Activa = !a120 && fgSi && opts.Count > 0;
                tipo.Nota = a120 ? Tx.T("No a 120 fps", "Not at 120 fps") : opts.Count == 0 ? Tx.T("Ninguna en este PC", "None on this PC") :
                            !fgSi ? Tx.T("Con la generación encendida", "With frame generation on") : "";
                AjTipoForzado(tipo, pedido, cap30, capSel);   // (1.2.2: el log del usuario, 22-11 04:01: captura 1080p en el menu = XeSS FG cambiado por DLSS FG y guardado)
            }
            XeFgPerfilDepende(modoSel);   // (1.3.5 ronda 13, XEFG: Calidad de XeFG, XeFgPerfil.cs)
            FsrMulDepende(modoSel);   // (1.2.4 ronda 6, FGMULTI: la fila del multiplicador de FSR 3 FG, MultiFsr.cs)
            EfgDepende(modoSel);   // (1.2.4 ronda 6, ENHANCED: las filas de Enhanced FG, EnhancedFg.cs)
            SmoothX4Depende(modoSel);   // (1.2.4 ronda 6, INTEGRA6: x2 / x4 de Smooth Motion, SmoothX4.cs)
            bool d5si = d5 == null || d5.Val == "1";
            foreach (string id in new[] { "nivel", "pasadas" })
            {
                FilaAjuste f = AjFila(id);
                if (f == null) continue;
                f.Activa = d5si;
                f.Nota = d5si ? "" : Tx.T("Con DLSS 5 encendido", "With DLSS 5 on");
            }
            FilaAjuste esc = AjFila("esc");
            if (esc != null)
            {
                bool k4 = Config.WindowFor(capSel) == "3840x2160";
                esc.Activa = !k4;
                esc.Nota = k4 ? Tx.T("A 4K no se escala", "No upscaling at 4K") : "";
            }
            Fsr4Depende();   // (04-12: la fila de FSR4Fast solo con FSR 4 elegido, Fsr4Rapido.cs)
            DlssCalidadDepende();   // (04-12: "Calidad de DLSS" solo con DLSS elegido en NVIDIA RTX, EscaladorRtx.cs)
            RtDepende();   // (1.3.13: EnhancedRt.cs)
            BtDepende();   // (1.3.7, MenuBluetooth.cs)
        }

        // El tipo de generacion que va (o iria) en el modo de 30 o 60
        string AjTipoDe(bool cap30)
        {
            if (cap30 == cfg.CapMode && !cfg.Mode120 && fgWanted) { try { return GenCurrent(); } catch { } }
            string p = cap30 ? cfg.FgPick30 : cfg.FgPick60;
            if (!string.IsNullOrEmpty(p)) return p;
            string t = cap30 ? cfg.FgType30 : cfg.FgType60;
            return string.IsNullOrEmpty(t) ? cfg.FgType : t;
        }

        int AjCambios() { int n = 0; foreach (FilaAjuste f in ajFilas) if (f.Cambiada) n++; return n; }
        int AjCambiosPag(int p) { int n = 0; foreach (FilaAjuste f in ajFilas) if (f.Cambiada && f.Pagina == p) n++; return n; }

        // ---------------- navegacion (hilo de la interfaz) ----------------
        List<FilaAjuste> AjNavegables() { List<FilaAjuste> l = new List<FilaAjuste>(); foreach (FilaAjuste f in ajFilas) if (f.Visible && f.Activa && (f.Vals.Count > 1 || f.Boton) && f.Pagina == ajPagina) l.Add(f); return l; }

        // (1.3.5 ronda 13) cambiar de pestaña: cada una recuerda su fila; el scroll vuelve arriba y la ventana toma el alto de la nueva
        void AjPestana(int p)
        {
            if (p == ajPagina || p < (ajEnHome ? PagBt : 0) || p > PagSon) return;   // (en el menu de la consola, Bluetooth y Sonido)
            float antes = AjAltas(ajFilas);
            ajFocoPag[ajPagina] = ajFoco;
            ajPagina = p;
            ajFoco = ajFocoPag[p];
            ajScroll = 0;
            AjustesFocoValido(0);
            AjRedimensionar(antes);
        }

        void AjustesFocoValido(int dir)
        {
            List<FilaAjuste> nav = AjNavegables();
            if (nav.Count == 0) { ajPie = 0; return; }
            if (ajFoco >= nav.Count) ajFoco = nav.Count - 1;
            if (ajFoco < 0) ajFoco = 0;
        }

        FilaAjuste AjFilaFoco() { List<FilaAjuste> nav = AjNavegables(); return ajPie < 0 && ajFoco >= 0 && ajFoco < nav.Count ? nav[ajFoco] : null; }

        void AjustesOrden(AjOrden o)
        {
            if (!ajustesAbierto || ajVentana == null) return;
            try
            {
                if (o == AjOrden.Salir) { AjSalir(); return; }   // (2.2.20: en cualquier pantalla del menu)
                if (o == AjOrden.Ok && ajPie < 0) { FilaAjuste fs = AjFilaFoco(); if (fs != null && fs.Id == SalirId) { AjSalir(); return; } }   // (2.2.30: la fila de la pestaña Sonido)
                if (AjSalirArmado) { ajSalirPedido = DateTime.MinValue; AjustesPintar(-1); }   // (otra cosa: ya no se cierra)
                if (ajPagina == PagBt && ps5MandosOn) { Ps5MandosOrden(o); AjustesPintar(-1); return; }   // (ronda 13: la pantalla de Mandos; MenuMandos.cs)
                if (ajPagina == PagBt && btAuriOn) { BtAuriOrden(o); AjustesPintar(-1); return; }         // (2.1.1: la de Auriculares; MenuAuriculares.cs)
                FilaAjuste foco = AjFilaFoco();
                int n = AjNavegables().Count;
                switch (o)
                {
                    case AjOrden.PestIzq: case AjOrden.PestDer: case AjOrden.PestAlt:
                        { int pagAntes = ajPagina; AjPestana(o == AjOrden.PestIzq ? ajPagina - 1 : o == AjOrden.PestDer ? ajPagina + 1 : ajEnHome ? (ajPagina == PagBt ? PagSon : PagBt) : (ajPagina + 1) % (PagSon + 1)); if (ajPagina != pagAntes) SonidosMenu.Toca(Snd.Pestana); }
                        break;
                    case AjOrden.Arriba:
                        if (ajPie >= 0) { ajPie = -1; ajFoco = n - 1; }
                        else if (ajFoco > 0) ajFoco--;
                        else { ajPie = 0; }   // (de la primera al pie: da la vuelta)
                        SonidosMenu.Toca(Snd.Mover);
                        break;
                    case AjOrden.Abajo:
                        if (ajPie >= 0) { ajPie = -1; ajFoco = 0; }
                        else if (ajFoco < n - 1) ajFoco++;
                        else ajPie = 0;
                        SonidosMenu.Toca(Snd.Mover);
                        break;
                    case AjOrden.Izq:
                    case AjOrden.Der:
                        if (ajPie >= 0) { ajPie = (ajPie + 1) % 2; SonidosMenu.Toca(Snd.Mover); break; }   // (2.2.30: dos botones otra vez; «Cerrar la app» en la pestaña Sonido)
                        if (foco == null) break;
                        if (ConOrden(foco, o)) break;   // (1.3.5: las pastillas de accion; MenuBluetooth.cs)
                        int d = o == AjOrden.Der ? 1 : -1;
                        int selAntes = foco.Sel;
                        foco.Sel = AjPaso(foco, d, foco.Carrusel);   // (1.2.2: sin pasar por los bloqueados, Multiplicador.cs)
                        if (foco.Sel != selAntes) SonidosMenu.Toca(Snd.Valor);
                        AjustesTrasCambio(foco);
                        break;
                    case AjOrden.Ok:
                        if (ajPie == 0) { AjustesAplicar(); return; }
                        if (ajPie == 1) { AjustesCerrar("cancelar"); return; }
                        if (foco == null) break;
                        if (ConOrden(foco, o)) break;
                        foco.Sel = AjPaso(foco, 1, true);
                        SonidosMenu.Toca(Snd.Valor);
                        AjustesTrasCambio(foco);
                        break;
                    case AjOrden.Atras:
                        {
                            double trasAbrir = (DateTime.Now - ajAbiertoEn).TotalMilliseconds;
                            if (trasAbrir >= 0 && trasAbrir < AjAtrasTrasAbrirMs)
                            {
                                Log.Write("Menu de ajustes: Atras ignorado (" + ((int)trasAbrir).ToString(System.Globalization.CultureInfo.InvariantCulture) +
                                          " ms tras abrirlo: la misma pulsacion del boton central)");
                                return;
                            }
                        }
                        AjustesCerrar("cerrar sin aplicar");
                        return;
                }
                AjustesPintar(-1);
            }
            catch (Exception ex) { Log.Error("Menu de ajustes", ex); }
        }

        // (2.2.20) el tercer boton del pie, el boton Menu / Options / + del mando (o F10): «Cerrar la app», la primera vez pide confirmarlo
        void AjSalir()
        {
            if (!AjSalirArmado)
            {
                ajSalirPedido = DateTime.Now;
                SonidosMenu.Toca(Snd.Aceptar);
                Log.Write("Menu de ajustes: cerrar la app pedido (el mismo boton otra vez para confirmarlo)");
                // (pasado el plazo, la pastilla vuelve a su texto sola)
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { System.Threading.Thread.Sleep((int)(AjSalirS * 1000) + 50); OnUi(delegate { if (ajustesAbierto) AjustesPintar(-1); }); });
                AjustesPintar(-1);
                return;
            }
            Log.Write("Menu de ajustes: cerrar la app (confirmado)");
            SonidosMenu.Toca(Snd.Cerrar);
            ajSalirPedido = DateTime.MinValue;
            AjustesCerrar("cerrar la app");   // (no es un cierre "del usuario": el bloqueo por fps no lo para)
            QuitRequested();
        }

        void AjustesTrasCambio(FilaAjuste f)
        {
            FilaAjuste antes = f;
            float altasAntes = AjAltas(ajFilas);
            SmoothX4Tocada(f);   // (1.2.4 ronda 7, FGREAL: lo elegido en la fila x2 / x4 de Smooth Motion, SmoothX4.cs)
            EfgTocada(f);   // (1.2.4 ronda 7, INTEGRA7: y en la de Enhanced FG, EnhancedFg.cs)
            ConTocada(f);   // (1.3.7: lo de la pestaña Bluetooth y la pantalla de inicio, al instante; MenuBluetooth.cs)
            AjustesDepende(false);
            // (si una fila deja de ser navegable, el foco sigue en la misma)
            List<FilaAjuste> nav = AjNavegables();
            int i = nav.IndexOf(antes);
            if (i >= 0) ajFoco = i; else AjustesFocoValido(0);
            if (conRehacer) { conRehacer = false; ajFirma = ""; AjustesRefrescar(); }   // (1.3.7: otra consola elegida, el mapa apagado, otro auricular: las filas cambian; MenuBluetooth.cs)
            AjRedimensionar(altasAntes);   // (1.2.2: una fila con su explicacion debajo -el tipo que no puede ir- cambia la altura)
        }

        // ---------------- aplicar (todo a la vez) ----------------
        void AjustesAplicar()
        {
            if (AjCambios() == 0) { AjustesCerrar("aplicar sin cambios"); return; }
            SonidosMenu.Toca(Snd.Aceptar);
            Dictionary<string, string> e;
            HashSet<string> cambiadas;
            List<string> que;
            AjRecoge(out e, out cambiadas, out que);
            if (ajFpsBloqueo)
            {
                bool img = false;
                foreach (string c in cambiadas) if (Array.IndexOf(CalFilas, c) >= 0) { img = true; break; }
                if (!img)
                {
                    // (29-11: sin tocar nada de la imagen no se vuelve a medir: sigue sin llegar)
                    Log.Write("Menu de ajustes: aplicar sin tocar la imagen con los fps sin alcanzar: no se cierra");
                    SonidosMenu.Toca(Snd.Error);
                    AjustesPintar(-1);
                    return;
                }
            }
            AjustesCerrar(null);
            Log.Write("Menu de ajustes: aplicar " + string.Join(", ", que.ToArray()));
            CalPantallaSiToca(e, cambiadas, que);   // (28-11: la pantalla de carga mientras el motor mide; PantallaCalculo.cs)
            if (XeFgPerfilSoloEsto(e, cambiadas)) return;   // (1.3.5 ronda 13, XEFG: solo la calidad de XeFG, en marcha; XeFgPerfil.cs)
            if (TextosSoloEsto(e, cambiadas)) return;   // (1.3.13: AvisosAjustes.cs)
            if (SierraSoloEsto(e, cambiadas)) return;   // (1.3.13: en marcha; AntiSierra.cs)
            if (RtSoloEsto(e, cambiadas)) return;   // (1.3.3 RTX: solo Enhanced RT: en marcha, sin reabrir la imagen; EnhancedRt.cs)
            if (VolSoloEsto(cambiadas)) return;   // (2.2.0: el volumen, en marcha; MenuPestanas.cs)
            if (DvSoloEsto(cambiadas)) return;   // (De-Vignette solo: en marcha; MenuPestanas.cs)
            ThreadPool.QueueUserWorkItem(delegate { try { AjustesPonerTodo(e, cambiadas); } catch (Exception ex) { Log.Error("Menu de ajustes: aplicando", ex); } });
        }

        // Lo que se aplica (e: las filas que cuentan), las filas tocadas (para el aviso: lo que se dice aunque no cambie) y el texto del log
        void AjRecoge(out Dictionary<string, string> e, out HashSet<string> cambiadas, out List<string> que)
        {
            e = new Dictionary<string, string>();
            cambiadas = new HashSet<string>();
            que = new List<string>();
            FilaAjuste fm = AjFila("modo");
            bool modoCambia = fm != null && fm.Cambiada;
            foreach (FilaAjuste f in ajFilas)
            {
                if (!f.Activa || !f.Visible) continue;
                if (f.Id == "tipo" && !f.Cambiada && !modoCambia) continue;   // (sin tocarlo: lo elegido sigue como estaba, tambien "lo del ini")
                // (1.2.02) el escalador solo si se ha tocado: con R3 en un alternativo que el menu no lista (FSR 1 de AMD / Intel / GTX),
                // aplicar otra cosa lo devolvia al normal sin decir nada
                // (04-12, EscaladorRtx.cs) la calidad de DLSS va dentro del escalador ("dlss:M"...): tocar solo la calidad cuenta como el escalador
                if (f.Id == "dlssq") continue;
                if (f.Id == "esc" && !EscRtxCambiada(f)) continue;
                e[f.Id] = f.Id == "esc" ? EscRtxValor(f) : f.Val;
            }
            foreach (FilaAjuste f in ajFilas)
                if (f.Cambiada) { cambiadas.Add(f.Id); que.Add(f.Nombre + " " + (f.Sel < f.Txts.Count ? f.Txts[f.Sel] : f.Val)); }
            { FilaAjuste fe = AjFila("esc"); if (fe != null && fe.Visible && fe.Activa && EscRtxCambiada(fe)) cambiadas.Add("esc"); }
        }

        static string AjVal(Dictionary<string, string> e, string k) { string v; return e.TryGetValue(k, out v) ? v : null; }

        // El modo que va a quedar (120 con una captura que no lo da: 60) y la captura; modoPedido = el del menu
        int AjModoDe(Dictionary<string, string> e, out string capV, out int modoPedido)
        {
            int modoAhora = cfg.ModoFps;
            capV = AjVal(e, "cap") ?? cfg.VideoSize;
            string modoV = AjVal(e, "modo") ?? modoAhora.ToString();
            int modo = int.Parse(modoV);
            modoPedido = modo;
            if (modo == 120 && !cfg.Captura120Ok(capV)) modo = 60;   // (1.2.01: 4K a 120 no lo da la capturadora)
            return modo;
        }

        // Lo elegido, a la config (con applying puesto: solo se guarda; la captura y el modo, despues)
        void AjPonerEstado(Dictionary<string, string> e, int modo)
        {
            string v;
            if ((v = AjVal(e, "nivel")) != null) { int n = int.Parse(v); if (n != dlss5Level) SetLevel(n); }
            if ((v = AjVal(e, "pasadas")) != null)
            {
                int n = int.Parse(v);
                if (n != dlss5Passes) { dlss5Passes = n; SaveText(Paths.Dlss5PassesFile, v); }
            }
            if ((v = AjVal(e, "d5")) != null && (v == "1") != dlss5Shown) SetDlss5State(v == "1");
            if ((v = AjVal(e, "esc")) != null)
            {
                if (v.StartsWith("pick:")) SetScalerChoice(true, v.Substring(5));   // (1.2.01: FSR 1 / sin reescalado)
                else SetScalerChoice(v != "alt");
                if (v.StartsWith("dlss:")) { string l = v.Substring(5); Config.DlssPick = l == "auto" ? "" : l; }
            }
            if ((v = AjVal(e, "fg")) != null)
            {
                bool on = v == "1" && cfg.FgAvailable;
                if (on != fgWanted) { fgWanted = on; SaveText(Paths.FgFile, on ? "1" : "0"); }
            }
            // (1.2.4 ronda 7, TEXTOS: el tipo antes que los multiplicadores: el log de SmoothX4Aplicar -"ahora no: <por que>"- miraba el tipo
            // de antes: "x4 ... ahora no: la generacion del modo 30 no es Smooth Motion" eligiendo Smooth Motion x4 a la vez, 23-11 12:05:54)
            if ((v = AjVal(e, "tipo")) != null && v.Length > 0 && v != "\u0000" && modo != 120)
            {
                if (v == "efg") { FilaAjuste ft = AjFila("tipo"); if (ft == null || ft.Cambiada) Config.EfgReintenta("menu de ajustes"); } if (v == "vfg") { FilaAjuste fv = AjFila("tipo"); if (fv == null || fv.Cambiada) Config.VfgReintenta("menu de ajustes"); }   // (29-11)   // (1.2.4 ronda 7, EFGFIX)
                if (modo == 30 || modo == 40) SetPicks(cfg.FgPick60, v); else SetPicks(v, cfg.FgPick30);   // (1.3.2, MODO40)
            }
            FsrMulAplicar(e);   // (1.2.4 ronda 6, FGMULTI: MultiFsr.cs)
            EfgAplicar(e);   // (1.2.4 ronda 6, ENHANCED: EnhancedFg.cs)
            SmoothX4Aplicar(e);   // (1.2.4 ronda 6, INTEGRA6: SmoothX4.cs)
            XeFgPerfilAplicar(e);   // (1.3.5 ronda 13, XEFG: XeFgPerfil.cs)
            Fsr4Aplicar(e);   // (2.2.1, FSR4Fast: Fsr4Rapido.cs)
            RtAplicar(e);   // (1.3.3 RTX: Enhanced RT, EnhancedRt.cs)
            SierraAplicar(e);   // (1.3.13, AntiSierra.cs)
            TextosAplicar(e);   // (1.3.13, AvisosAjustes.cs)
            DvAplicar();   // (De-Vignette; MenuPestanas.cs)
            VolAplicar();   // (2.2.0: el volumen; MenuPestanas.cs)
            if ((v = AjVal(e, "tram")) != null && (v == "1") != cfg.StrongDitherOn)
            {
                cfg.StrongDitherOn = v == "1";
                SaveText(Paths.StrongDitherFile, v);
            }
        }

        void AjustesPonerTodo(Dictionary<string, string> e, HashSet<string> cambiadas)
        {
            // 22-11 (1.2.2, MENU): con Magpie preparando (el puente o el telon a la vista; sin otra captura ni el 120) se pone ya y Magpie se
            // reabre con lo nuevo sin esperar a que acabe (src\Lanzador\AjustesGuia.cs). Si no, con algo cambiando aun se espera a que acabe
            // (antes 10 s como mucho y luego no se aplicaba: ahora hasta 45 s, con aviso)
            bool enCaliente = AjEnCaliente(e);
            if (enCaliente) Log.Write("Menu de ajustes: la imagen se esta preparando: se aplica ya (en caliente)");
            else if (!AjEsperarParaAplicar()) return;
            // (1.2.4 ronda 7, TEXTOS: el aviso, de lo que va a quedar de verdad -no de lo pedido- frente a lo de antes; src\Lanzador\Avisos.cs)
            AvisoFoto antes = AvisoAhora();
            int modoAhora = cfg.ModoFps;
            string capV;
            int modoPedido;
            int modo = AjModoDe(e, out capV, out modoPedido);
            bool capCambia = capV != cfg.VideoSize, modoCambia = modo != modoAhora;
            lastPadAction = DateTime.Now;   // (el telon / el aviso de lo que reabre lleva el texto, como con un boton)
            lock (profileSync) applying = true;
            try
            {
                AjPonerEstado(e, modo);
                // (con otra captura, el modo solo se guarda: la reapertura de la captura lo coge todo, como los perfiles. 1.2.2: en caliente
                // tambien: lo coge el Magpie que se reabre)
                if ((capCambia || enCaliente) && modoCambia) SetModeN(modo);
            }
            finally { applying = false; }
            ApplyEdgeShader();
            SaveCurProfile();
            string tit, det;
            AjAvisoCalcula(antes, cambiadas, capV, modo, modoPedido, out tit, out det);
            if (enCaliente)
            {
                if (AjReiniciarEnCaliente()) return;
                // (no se pudo en caliente: al acabar lo que estaba cambiando, una reapertura con todo; el modo ya esta puesto)
                if (!AjEsperarParaAplicar()) return;
                RestartLs(tit, det);
                return;
            }
            if (capCambia) RequestCapture(capV, tit, det);
            else if (modoCambia) SetModeN(modo, tit, det, null);
            else RestartLs(tit, det);
        }

        // ---------------- pintar ----------------
        // (las piezas: MenuControles.cs; los colores, el foco y los iconos: MenuEstilo.cs)
        void AjustesPintar(int fundido)
        {
            VentanaAjustes v = ajVentana;
            if (v == null) return;
            float u = v.U;
            Color acc = MenuEstilo.Acento, txt = MenuEstilo.Texto, det = MenuEstilo.Suave, oscuro = MenuEstilo.Tinta;
            using (Graphics g = v.Lienzo())
            using (Font fTit = PrismaUi.TitleFont(37 * u), fSub = PrismaUi.BodyFont(19 * u), fFila = PrismaUi.BodyFont(23 * u),
                        fChip = PrismaUi.BodyFont(19 * u), fChipSel = PrismaUi.TitleFont(19 * u), fNota = PrismaUi.BodyFont(17 * u),
                        fBoton = PrismaUi.TitleFont(22 * u), fPista = PrismaUi.BodyFont(17 * u), fTecla = PrismaUi.TitleFont(15 * u),
                        fDig = PrismaUi.TitleFont(23 * u), fSec = PrismaUi.TitleFont(15 * u))
            {
                ajPs5Firma = Ps5PintaFirma();
                PadKind kPad = PadKind.XInput;
                try { kPad = PadHub.Shared.MainKind; } catch { }
                float m = VentanaAjustes.Margen * u;
                RectangleF panel = new RectangleF(m, m, v.W - 2 * m, v.H - 2 * m);
                ajZonas.Clear(); ajZonaFila = null; ajZonaClip = RectangleF.Empty;   // (2.2.28: los sitios del raton, MenuRaton.cs)
                v.Fondo(g, delegate(Graphics gf) { AjPintaFondo(gf, panel, u); });
                // Cabecera: icono, titulo, juego y cambios
                AjDibujaCabecera(g, panel, u, fTit, fSub, fNota);
                int nc = AjCambios();
                // (1.3.5) las pestañas, debajo del titulo: dos en un juego (LB / RB las cambian), una en el menu de la consola
                Ps5DibujaPestanas(g, panel, u, ajPagina, ajEnHome, new[] { AjCambiosPag(0) > 0, AjCambiosPag(1) > 0, AjCambiosPag(PagSon) > 0 }, fChip, fChipSel, fTecla, acc, txt, det, oscuro, kPad);
                float y = panel.Y + VentanaAjustes.Cab * u;

                // Filas
                FilaAjuste foco = AjFilaFoco();
                float rh = VentanaAjustes.Fila * u, colV = VentanaAjustes.ColValor * u;
                float cardX = panel.X + 24 * u, cardW = panel.Width - 48 * u;
                // (1.3.5 ronda 13) desplazamiento: si las filas no caben entre la cabecera y el pie (el grupo de mando de la PS5 añade muchas),
                // se ve una ventana que sigue a la fila enfocada. Alto de cada fila = el que se pinta mas abajo (aviso 2, con ayuda activa 2, sola 1).
                // (1.3.5) abajo, la tarjeta "Cómo se hace" (se resta del area de las filas)
                bool conGuia = true;   // (1.3.7: la tarjeta "Cómo se hace" tambien en Bluetooth; 1.3.12: y en Ajustes, mas baja)
                float guiaAlto = ajPagina == 0 || ajPagina == PagSon ? AjGuiaAjustes : VentanaAjustes.GuiaAlto;   // (2.2.1: Sonido, como Ajustes)
                AjMarcaCabeceras(ajFilas);
                float baseBot = panel.Bottom - (VentanaAjustes.Pie - 20) * u - 8 * u;
                float areaTop = y, areaBot = baseBot - (conGuia ? (guiaAlto + 8) * u : 0), areaH = Math.Max(rh, areaBot - areaTop);
                float totH = 0, fTop = -1, fBot = -1;
                foreach (FilaAjuste f in ajFilas)
                {
                    if (!f.Visible || f.Pagina != ajPagina) continue;
                    float hf = AjAltoFila(f) * rh;
                    if (f == foco) { fTop = totH; fBot = totH + hf; }
                    totH += hf;
                }
                bool hayScroll = totH > areaH + 1;
                if (!hayScroll) ajScroll = 0;
                else
                {
                    if (fTop >= 0)
                    {
                        float aire = 18 * u;   // (la enfocada, fuera de los fundidos de los bordes)
                        if (fTop - aire < ajScroll) ajScroll = fTop - aire;
                        if (fBot + aire > ajScroll + areaH) ajScroll = fBot + aire - areaH;
                    }
                    else if (ajPie >= 0) ajScroll = totH - areaH;   // el foco esta en Aplicar / Cancelar: se ve el final
                    ajScroll = Math.Max(0, Math.Min(totH - areaH, ajScroll));
                }
                y = areaTop - ajScroll;
                if (hayScroll) g.SetClip(new RectangleF(panel.X + 6 * u, areaTop - 8 * u, panel.Width - 12 * u, areaH + 8 * u));
                bool man = (ps5MandosOn || btAuriOn) && ajPagina == PagBt;   // (la pantalla de Mandos o la de Auriculares tapa las filas y la tarjeta de ayuda)
                // el sitio de cada fila
                List<KeyValuePair<FilaAjuste, RectangleF>> huecos = new List<KeyValuePair<FilaAjuste, RectangleF>>();
                if (!man)
                    foreach (FilaAjuste f in ajFilas)
                    {
                        if (!f.Visible || f.Pagina != ajPagina) continue;   // (1.2.2: la fila del multiplicador, escondida con otros tipos)
                        float hf = AjAltoFila(f) * rh;
                        if (f.Cabecera) { y += AjCabeceraAlto * rh; hf -= AjCabeceraAlto * rh; }
                        huecos.Add(new KeyValuePair<FilaAjuste, RectangleF>(f, new RectangleF(cardX, y, cardW, hf)));
                        y += hf;
                    }
                AjDibujaSecciones(g, huecos, foco, rh, u, fSec);   // (1.3.12)
                ajZonaClip = new RectangleF(panel.X, areaTop, panel.Width, areaBot - areaTop);   // (2.2.28: lo que se ve de las filas)
                if (man) AjZona(new RectangleF(cardX, areaTop, cardW, baseBot - areaTop), ZonaMan, null, 0);
                foreach (KeyValuePair<FilaAjuste, RectangleF> hueco in huecos)
                {
                    FilaAjuste f = hueco.Key;
                    RectangleF h = hueco.Value;
                    AjZona(h, ZonaFila, f, 0);   // (2.2.28) la fila entera; sus valores, encima (AjZonaCelda en cada control)
                    ajZonaFila = f;
                    if (f.Id == "btestado")   // (1.3.7) la tarjeta de estado de Bluetooth
                    {
                        Ps5DibujaEstado(g, new RectangleF(cardX, h.Y + 3 * u, cardW, h.Height - 7 * u), u, fFila, fNota, txt, acc, f.Id);
                        continue;
                    }
                    bool sel = f == foco;
                    if (sel) MenuEstilo.Foco(g, new RectangleF(h.X - 6 * u, h.Y + 2 * u, h.Width + 12 * u, h.Height - 4 * u), 16 * u, u);
                    RectangleF fr = new RectangleF(h.X, h.Y, h.Width, rh);   // (la primera linea: icono, nombre y valor)
                    // el icono de la fila; con un cambio sin aplicar, un punto en su esquina
                    RectangleF ir = new RectangleF(fr.X + 14 * u, fr.Y + (rh - 40 * u) / 2, 40 * u, 40 * u);
                    MenuEstilo.Relleno(g, ir, 11 * u, sel ? acc : MenuEstilo.Blanco(f.Activa ? 19 : 10));
                    MenuEstilo.Icono(g, AjIconoFila(f), RectangleF.Inflate(ir, -8.5f * u, -8.5f * u), sel ? oscuro : f.Activa ? MenuEstilo.Con(det, 235) : MenuEstilo.Con(det, 100));
                    if (f.Cambiada)
                    {
                        using (SolidBrush sb = new SolidBrush(MenuEstilo.PanelAbajo)) g.FillEllipse(sb, ir.Right - 8 * u, ir.Y - 6 * u, 15 * u, 15 * u);
                        using (SolidBrush sb = new SolidBrush(acc)) g.FillEllipse(sb, ir.Right - 5.5f * u, ir.Y - 3.5f * u, 10 * u, 10 * u);
                    }
                    RectangleF vr = new RectangleF(fr.Right - 14 * u - colV, fr.Y, colV, rh);
                    float izqValor = vr.Right;   // donde empieza lo de la derecha: el nombre tiene el resto
                    if (!f.Activa)
                    {
                        float nw = string.IsNullOrEmpty(f.Nota) ? 0 : Math.Min(vr.Width, MenuEstilo.Mide(g, f.Nota, f.Ayuda != null ? fChipSel : fNota) + 8 * u);
                        izqValor = vr.Right - nw;
                        if (f.Ayuda != null && nw > 0)
                        {
                            // (1.1.2) fila de aviso: nombre y nota arriba, la explicacion debajo en dos lineas como mucho
                            RectangleF nr = new RectangleF(vr.Right - nw - 28 * u, fr.Y + (rh - 36 * u) / 2, nw + 28 * u, 36 * u);
                            MenuEstilo.Caja(g, nr, 18 * u, MenuEstilo.Con(MenuEstilo.Ambar, 30), MenuEstilo.Con(MenuEstilo.Ambar, 130), u);
                            MenuEstilo.Escribe(g, f.Nota, fChipSel, MenuEstilo.Ambar, new RectangleF(nr.X - 4 * u, nr.Y, nr.Width + 8 * u, nr.Height - 1 * u), StringAlignment.Center);
                            izqValor = nr.X;
                        }
                        else if (nw > 0)
                        {
                            MenuEstilo.Escribe(g, f.Nota, fNota, MenuEstilo.Con(det, sel ? 255 : 160), new RectangleF(vr.Right - nw, fr.Y, nw + 6 * u, rh - 2 * u), StringAlignment.Far);
                        }
                    }
                    else if (f.Boton) izqValor = Ps5DibujaBoton(g, f, vr, u, sel, fChip, fChipSel, f.Id == SalirId ? AjRojoSalir : acc, txt, det, oscuro,
                                                                f.Id == SalirId && AjSalirArmado ? new List<string> { Tx.T("¿Cerrar? Otra vez", "Close? Again") } : null);   // (1.3.5) pastillas de accion
                    else if (f.Carrusel) izqValor = AjCarrusel(g, f, vr, u, sel, fChip, fChipSel);
                    else if (AjEsSiNo(f)) izqValor = AjInterruptor(g, f, vr, u, sel, fChip, fChipSel);
                    else izqValor = AjSegmentado(g, f, vr, u, sel, fChip, fChipSel);
                    float nx = fr.X + 70 * u;
                    Color lc = !f.Activa && f.Ayuda == null ? MenuEstilo.Con(det, sel ? 220 : 130) : sel ? txt : MenuEstilo.Con(txt, 232);
                    MenuEstilo.EscribeAjustado(g, f.Nombre, sel, 23, 17, lc, new RectangleF(nx, fr.Y, Math.Max(40 * u, izqValor - 14 * u - nx), rh - 2 * u), StringAlignment.Near, u);
                    // (1.1.2 / 1.2.2) la explicacion debajo, a todo lo ancho (la fila ocupa dos): la de un aviso, o la de una fila activa (el
                    // multiplicador: lo que no cabe y por que)
                    if (f.Ayuda != null)
                    {
                        bool hayBloq = f.Id == "tipo" && f.Activa;   // (la del tipo solo sale si lo elegido no puede ir: aviso)
                        for (int i = 0; i < f.Vals.Count; i++) if (f.Activa && f.Bloqueado(i)) hayBloq = true;
                        RectangleF hr = new RectangleF(nx, fr.Bottom - 8 * u, fr.Right - 16 * u - nx, h.Height - rh + 3 * u);
                        if (!BtDibujaLinea(g, f, hr, u, fNota, sel, det))   // (1.3.13: la de un dispositivo Bluetooth: estado en color y cobertura)
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = f.Activa ? StringTrimming.EllipsisCharacter : StringTrimming.EllipsisPath,
                                                                    FormatFlags = h.Height < 1.6f * rh ? StringFormatFlags.NoWrap : StringFormatFlags.LineLimit })   // (sin medias lineas)
                        using (SolidBrush b = new SolidBrush(hayBloq ? MenuEstilo.Con(MenuEstilo.Ambar, 235) : sel ? MenuEstilo.Blanco(215) : det)) g.DrawString(f.Ayuda, fNota, b, hr, sf);
                    }
                }
                ajZonaFila = null; ajZonaClip = RectangleF.Empty;

                if (hayScroll) g.ResetClip();
                if (hayScroll && !man)
                {
                    // lo que sigue fuera de la vista se funde con el panel; barra a la derecha y flechas si hay mas arriba / abajo
                    bool masArriba = ajScroll > 1, masAbajo = ajScroll < totH - areaH - 1;
                    float fh = 22 * u;
                    for (int lado = 0; lado < 2; lado++)
                    {
                        if (lado == 0 ? !masArriba : !masAbajo) continue;
                        RectangleF zr = new RectangleF(panel.X + 14 * u, lado == 0 ? areaTop - 9 * u : areaBot - fh, panel.Width - 28 * u, lado == 0 ? fh + 7 * u : fh + 1 * u);
                        Color pc = AjColorPanel(panel, lado == 0 ? zr.Y : zr.Bottom);
                        using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(zr.X, zr.Y - 1, zr.Width, zr.Height + 2), pc, pc, 90f))
                        {
                            Color nada = MenuEstilo.Con(pc, 0);   // (opaco en el borde de fuera: no asoman letras cortadas)
                            lb.InterpolationColors = lado == 0 ? new ColorBlend { Colors = new[] { pc, pc, nada }, Positions = new[] { 0f, 0.4f, 1f } }
                                                               : new ColorBlend { Colors = new[] { nada, pc, pc }, Positions = new[] { 0f, 0.8f, 1f } };
                            g.FillRectangle(lb, zr);
                        }
                    }
                    float bx0 = panel.Right - 14 * u, tTop = areaTop + 16 * u, tH = areaH - 32 * u;
                    float bh0 = Math.Max(30 * u, tH * areaH / totH), by0 = tTop + (tH - bh0) * (ajScroll / Math.Max(1f, totH - areaH));
                    MenuEstilo.Relleno(g, new RectangleF(bx0, tTop, 5 * u, tH), 2.5f * u, MenuEstilo.Blanco(26));
                    MenuEstilo.Relleno(g, new RectangleF(bx0, by0, 5 * u, bh0), 2.5f * u, MenuEstilo.Con(acc, 220));
                    if (masArriba) MenuEstilo.Punta(g, bx0 + 2.5f * u, areaTop + 5 * u, 5 * u, 2, txt, 2.4f * u);
                    if (masAbajo) MenuEstilo.Punta(g, bx0 + 2.5f * u, areaBot - 5 * u, 5 * u, 3, txt, 2.4f * u);
                }

                // (1.3.5) la tarjeta "Cómo se hace": la guia de la fila enfocada (o, con el foco en Aplicar / Cancelar, lo general)
                if (man && btAuriOn) BtAuriDibuja(g, new RectangleF(cardX, areaTop, cardW, baseBot - areaTop), u, fFila, fChipSel, fNota, fPista, acc, txt, det, oscuro);
                else if (man) Ps5DibujaMandos(g, new RectangleF(cardX, areaTop, cardW, baseBot - areaTop), u, fFila, fChipSel, fNota, fPista, acc, txt, det, oscuro);
                else if (foco != null && foco.Id == SalirId)   // (2.2.30: «Cerrar la app» en la pestaña Sonido)
                    Ps5DibujaGuia(g, new RectangleF(cardX, baseBot - guiaAlto * u, cardW, guiaAlto * u), u,
                                  Tx.T("Cierra Console Enhancer del todo (la imagen, el motor y la app). Púlsalo dos veces: la primera pide confirmarlo. Con el mando, también el botón " + BotonesCe.NombreBoton(kPad, PadBtn.Start) + " dos veces; con el teclado, F10.",
                                       "Closes Console Enhancer completely (the picture, the engine and the app). Press it twice: the first time asks to confirm. On the controller, also the " + BotonesCe.NombreBoton(kPad, PadBtn.Start) + " button twice; on the keyboard, F10."),
                                  fChipSel, AjRojoSalir, txt, Tx.T("Cerrar la app", "Close the app"), null);
                else if (ajPagina == 0 || ajPagina == PagSon)
                    Ps5DibujaGuia(g, new RectangleF(cardX, baseBot - guiaAlto * u, cardW, guiaAlto * u), u, AjExplica(foco), fChipSel, acc, txt, foco != null ? foco.Nombre : Tx.T("Aplicar los cambios", "Apply changes"), foco != null ? MenuEstilo.IconoDe(foco.Id) : null);
                else if (conGuia)
                {
                    string gt = foco != null && !string.IsNullOrEmpty(foco.Guia) ? foco.Guia : ConGuiaBt();
                    Ps5DibujaGuia(g, new RectangleF(cardX, baseBot - VentanaAjustes.GuiaAlto * u, cardW, VentanaAjustes.GuiaAlto * u), u, gt, fChipSel, acc, txt);
                }

                // Pistas: los botones de este mando
                PadKind k = kPad;
                List<string[]> pistas;
                if (man)   // (ronda 13) la pantalla de Mandos (2.1.1: o la de Auriculares)
                {
                    int zona = btAuriOn ? btAuriZona : ps5ManZona;
                    pistas = new List<string[]>
                    {
                        new[] { "↕", Tx.T("lista", "list") },
                        new[] { "↔", Tx.T("opción", "option") },
                        new[] { AjPistaBoton(k, PadBtn.A), zona == 0 ? Tx.T("elegir", "pick") : Tx.T("hacer", "do it") },
                        new[] { AjPistaBoton(k, PadBtn.B), zona == 0 ? Tx.T("cerrar", "close") : Tx.T("volver", "back") },
                    };
                }
                else
                {
                    bool soloA = foco != null && foco.Boton && foco.Vals.Count < 2;
                    pistas = new List<string[]> { new[] { "↕", Tx.T("moverse", "move") } };
                    if (!soloA) pistas.Add(new[] { "↔", foco != null && foco.Boton ? Tx.T("elegir", "pick") : Tx.T("cambiar", "change") });
                    pistas.Add(new[] { AjPistaBoton(k, PadBtn.A), foco != null && foco.Boton ? Tx.T("hacer", "do it") : Tx.T("aceptar", "select") });
                    pistas.Add(new[] { AjPistaBoton(k, PadBtn.B), Tx.T("cerrar", "close") });
                    pistas.Add(new[] { ajConTeclado ? "Tab" : BotonesCe.NombreBoton(k, PadBtn.LB) + "/" + BotonesCe.NombreBoton(k, PadBtn.RB), Tx.T("pestañas", "tabs") });
                }
                AjDibujaPie(g, panel, u, nc, pistas, fBoton, fPista, fTecla);
            }
            if (fundido >= 0) v.Mostrar((byte)fundido); else v.Repintar();
        }
    }
}
