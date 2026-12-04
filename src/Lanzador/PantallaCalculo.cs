// PantallaCalculo.cs - 28-11-2026 (2.0). C# 5
//
// El usuario: "haz que al darle a aplicar ajustes tenga unos segundos de pantalla para calcularlo" y "haz una pantalla de carga al
// aplicarlos, cuando se entre a un juego y se aplique el perfil automaticamente dejalo como estaba".
// Al pulsar Aplicar en el menu de ajustes con algo de imagen cambiado:
//  - el lanzador pide al motor que vuelva a medir desde lo pedido (adapta_recalcula=<n> nuevo, Switch2Magpie.cs EngineLive);
//  - sale la pantalla de carga (PantallaCarga) con "Cargando los ajustes" y lo que se ha cambiado, sin quitarle el foco a la imagen: el
//    juego sigue detras y el motor mide lo que gasta de verdad;
//  - el motor, al acabar, manda "switch2-d5cal" "fin" <pct> <pasadas> <ok|nollega> y la pantalla se va (como mucho a los 25 s); con
//    "nollega" se vuelve a abrir el menu de ajustes.
// Al entrar en un juego y ponerse su perfil solo, nada de esto: lo aprendido de esa combinacion, como antes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    // (29-11, el usuario: "la pantalla de carga hazla mas guapa y el texto que aparece tambien ... pon que esta cargando los ajustes")
    // Fondo oscuro con un brillo del color de la app, el icono, "Cargando los ajustes", lo cambiado debajo y una barra con un brillo que
    // corre. Sin quitar el foco a la imagen del motor (si lo quitaba, el motor dejaba de medir los fps: 29-11 00:38:54 "pierde el primer
    // plano: lo coge ConsoleEnhancer" y a los 20 s un "no se llega" falso)
    sealed class PantallaCarga : Form
    {
        readonly Timer anim = new Timer { Interval = 33 };
        readonly DateTime inicio = DateTime.Now;
        string detalle = "";
        double objetivo, mostrado;
        DateTime cierreDesde = DateTime.MinValue;
        Bitmap icono, fondo;
        string aviso;   // (29-11) al acabar: lo que no ha cabido ("2 pasadas de DLSS 5 no caben: va con 1"); la pantalla lo enseña y se va
        public void PonAviso(string s) { aviso = s; objetivo = 1; }

        public PantallaCarga()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            ShowInTaskbar = false;
            BackColor = MenuEstilo.PanelAbajo;
            Text = PrismaUi.AppName;
            Opacity = 0;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            try { Icon ic = PrismaUi.AppIcon(256); if (ic != null) icono = ic.ToBitmap(); } catch { }
            fondo = FondoBorroso();   // (antes de enseñarse: la imagen del juego de justo antes)
            Random rnd = new Random();
            for (int k = 0; k < motas.Length; k++) { motas[k].X = (float)rnd.NextDouble(); motas[k].Y = (float)rnd.NextDouble(); motas[k].R = 1f + (float)rnd.NextDouble() * 2.6f; motas[k].V = 0.006f + (float)rnd.NextDouble() * 0.02f; motas[k].F = (float)(rnd.NextDouble() * 6.28); }
            anim.Tick += delegate { Paso(); };
            anim.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST
                return cp;
            }
        }

        public void PonDetalle(string s) { detalle = s ?? ""; chips = new List<string>(); foreach (string x in detalle.Split(new[] { " · " }, StringSplitOptions.RemoveEmptyEntries)) chips.Add(x.Trim()); }
        List<string> chips = new List<string>();
        struct Mota { public float X, Y, R, V, F; }
        readonly Mota[] motas = new Mota[70];
        public void PonProgreso(double p) { if (p > objetivo) objetivo = Math.Min(1, p); }
        public void Cierra() { if (cierreDesde == DateTime.MinValue) { cierreDesde = DateTime.Now; objetivo = 1; } }
        DateTime llenoAt = DateTime.MinValue;

        // (29-11, el usuario: "oculta el puntero del raton mientras se muestra la pantalla de carga") sin puntero encima de la pantalla de
        // carga (WM_SETCURSOR: le llega aunque no tenga el foco) y escondido mientras este abierta
        bool cursorOculto;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0020) { SetCursor(IntPtr.Zero); m.Result = (IntPtr)1; return; }   // WM_SETCURSOR
            base.WndProc(ref m);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr h);
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { if (!cursorOculto) { Cursor.Hide(); cursorOculto = true; } SetCursor(IntPtr.Zero); } catch { }
        }

        void Paso()
        {
            // (29-11, el usuario: "haz que suba al 100 % rapido en cuanto se haya aplicado") aplicado: la barra corre al 100 % (~0,2 s), se ve
            // llena un momento y luego se va (antes se iba a mitad de camino)
            mostrado += (objetivo - mostrado) * (objetivo >= 1 ? 0.4 : 0.12);
            if (objetivo >= 1 && mostrado > 0.995) mostrado = 1;
            double op = Math.Min(1, (DateTime.Now - inicio).TotalMilliseconds / 250.0);
            if (cierreDesde != DateTime.MinValue)
            {
                // (llenandose: como mucho 0,6 s; lleno: se ve 0,2 s y se va en 0,3 s)
                if (mostrado >= 1 || (DateTime.Now - cierreDesde).TotalMilliseconds > 600) { if (llenoAt == DateTime.MinValue) { llenoAt = DateTime.Now; mostrado = 1; } }
                if (llenoAt != DateTime.MinValue)
                {
                    double sale = ((DateTime.Now - llenoAt).TotalMilliseconds - 200) / 300.0;
                    if (sale > 0) op = Math.Min(op, 1 - sale);
                    if (sale >= 1) { anim.Stop(); Close(); return; }
                }
            }
            try { Opacity = Math.Max(0, Math.Min(1, op)); } catch { }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float W = ClientSize.Width, H = ClientSize.Height, u = H / 1080f;
            double t = (DateTime.Now - inicio).TotalSeconds;
            Color acc = PrismaUi.Accent, vio = Color.FromArgb(255, 132, 92, 255);
            // (29-11, "mejora la pantalla de carga que es bastante triste") de fondo, la imagen del juego de justo antes, borrosa, con un zoom
            // lento; encima un velo oscuro y dos luces de color (cian y violeta) que se mueven despacio
            g.FillRectangle(Brushes.Black, 0, 0, W, H);
            if (fondo != null)
            {
                float z = 1.04f + 0.04f * (float)Math.Min(1, t / 12.0);
                float fw = W * z, fh = H * z;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(fondo, new RectangleF((W - fw) / 2, (H - fh) / 2, fw, fh));
                using (SolidBrush velo = new SolidBrush(Color.FromArgb(150, 6, 9, 16))) g.FillRectangle(velo, 0, 0, W, H);
            }
            else using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 0, W, H + 1), Color.FromArgb(255, 14, 20, 32), Color.FromArgb(255, 5, 7, 12), 90f)) g.FillRectangle(b, 0, 0, W, H);
            Luz(g, W * (0.30f + 0.08f * (float)Math.Sin(t * 0.35)), H * (0.42f + 0.06f * (float)Math.Cos(t * 0.5)), 700 * u, MenuEstilo.Con(acc, 70));
            Luz(g, W * (0.70f + 0.08f * (float)Math.Cos(t * 0.3)), H * (0.58f + 0.07f * (float)Math.Sin(t * 0.45)), 650 * u, MenuEstilo.Con(vio, 60));
            // bordes oscuros para que el centro destaque
            using (GraphicsPath vg = new GraphicsPath())
            {
                vg.AddEllipse(-W * 0.25f, -H * 0.35f, W * 1.5f, H * 1.7f);
                using (PathGradientBrush pb = new PathGradientBrush(vg)) { pb.CenterColor = Color.FromArgb(0, 0, 0, 0); pb.SurroundColors = new[] { Color.FromArgb(200, 0, 0, 0) }; pb.FocusScales = new PointF(0.55f, 0.55f); g.FillPath(pb, vg); }
            }
            // motas de luz que suben
            for (int k = 0; k < motas.Length; k++)
            {
                float y = (float)((motas[k].Y - t * motas[k].V) % 1.0); if (y < 0) y += 1;
                float x = motas[k].X + 0.01f * (float)Math.Sin(t * 0.7 + motas[k].F);
                int a = (int)(50 + 60 * (0.5 + 0.5 * Math.Sin(t * 1.5 + motas[k].F)));
                float r = motas[k].R * u;
                using (SolidBrush sb = new SolidBrush(MenuEstilo.Con(k % 3 == 0 ? Color.White : k % 3 == 1 ? acc : vio, a))) g.FillEllipse(sb, x * W - r, y * H - r, r * 2, r * 2);
            }
            // la tarjeta de cristal del centro
            float cx = W / 2, cy = H / 2;
            RectangleF card = new RectangleF(cx - 470 * u, cy - 250 * u, 940 * u, 500 * u);
            MenuEstilo.Caja(g, card, 36 * u, Color.FromArgb(150, 12, 16, 26), MenuEstilo.Blanco(36), u);
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(card.X, card.Y, card.Width, 4 * u), acc, vio, 0f))
                g.FillRectangle(lb, card.X + 60 * u, card.Y, card.Width - 120 * u, 3 * u);
            // anillo que gira con degradado cian-violeta alrededor del icono
            float iy = card.Y + 120 * u;
            RectangleF anillo = new RectangleF(cx - 74 * u, iy - 74 * u, 148 * u, 148 * u);
            using (Pen pista = new Pen(MenuEstilo.Blanco(20), 6 * u)) g.DrawEllipse(pista, anillo);
            bool listo = aviso != null;
            float ang = (float)((t * 240) % 360);
            for (int k = 0; k < 40; k++)
            {
                double f = (k + 1) / 40.0;
                Color c = Color.FromArgb((int)(255 * f), (int)(vio.R + (acc.R - vio.R) * f), (int)(vio.G + (acc.G - vio.G) * f), (int)(vio.B + (acc.B - vio.B) * f));
                using (Pen pa = new Pen(listo ? MenuEstilo.Ambar : c, 6 * u)) { pa.StartCap = LineCap.Round; pa.EndCap = LineCap.Round; g.DrawArc(pa, anillo, listo ? k * 9 : ang + k * 5, listo ? 9 : 6); }
            }
            RectangleF ir = new RectangleF(cx - 48 * u, iy - 48 * u, 96 * u, 96 * u);
            if (icono != null) g.DrawImage(icono, ir);
            else
                using (GraphicsPath pr = new GraphicsPath())
                {
                    pr.AddPolygon(new[] { new PointF(cx, iy - 38 * u), new PointF(cx + 42 * u, iy + 32 * u), new PointF(cx - 42 * u, iy + 32 * u) });
                    using (LinearGradientBrush lb = new LinearGradientBrush(ir, acc, vio, 45f)) g.FillPath(lb, pr);
                }
            // titulo
            float ty = iy + 96 * u;
            using (Font ft = PrismaUi.TitleFont(54 * u))
            {
                string tit = listo ? Tx.T("Ajustes cargados", "Settings loaded") : Tx.T("Cargando los ajustes", "Loading settings");
                float tw = MenuEstilo.Mide(g, tit, ft);
                MenuEstilo.Escribe(g, tit, ft, MenuEstilo.Texto, new RectangleF(cx - tw / 2, ty, tw + 80 * u, 74 * u), StringAlignment.Near);
                if (!listo)
                    MenuEstilo.Escribe(g, new string('.', (int)(t * 2.5) % 4), ft, acc, new RectangleF(cx + tw / 2 - 4 * u, ty, 80 * u, 74 * u), StringAlignment.Near);
            }
            // lo cambiado, en pastillas
            float yChip = ty + 88 * u;
            if (chips.Count > 0)
                using (Font fc = PrismaUi.BodyFont(22 * u))
                {
                    float gap = 12 * u, padX = 20 * u, hC = 42 * u, total = -gap;
                    List<float> anchos = new List<float>();
                    foreach (string c in chips) { float w = MenuEstilo.Mide(g, c, fc) + padX * 2; anchos.Add(w); total += w + gap; }
                    float x0 = cx - Math.Min(total, card.Width - 60 * u) / 2;
                    for (int k = 0; k < chips.Count; k++)
                    {
                        if (x0 + anchos[k] > card.Right - 30 * u) break;
                        RectangleF cr = new RectangleF(x0, yChip, anchos[k], hC);
                        MenuEstilo.Caja(g, cr, hC / 2, MenuEstilo.Con(acc, 30), MenuEstilo.Con(acc, 120), u);
                        MenuEstilo.Escribe(g, chips[k], fc, MenuEstilo.Texto, cr, StringAlignment.Center);
                        x0 += anchos[k] + gap;
                    }
                }
            // la barra o, al acabar, el aviso de lo que no ha cabido
            float yb = card.Bottom - 74 * u;
            if (listo)
            {
                using (Font fa = PrismaUi.BodyFont(24 * u))
                {
                    float aw = Math.Min(card.Width - 80 * u, MenuEstilo.Mide(g, aviso, fa) + 70 * u);
                    RectangleF ar = new RectangleF(cx - aw / 2, yb - 22 * u, aw, 50 * u);
                    MenuEstilo.Caja(g, ar, 25 * u, MenuEstilo.Con(MenuEstilo.Ambar, 34), MenuEstilo.Con(MenuEstilo.Ambar, 150), u);
                    MenuEstilo.Escribe(g, aviso, fa, MenuEstilo.Ambar, ar, StringAlignment.Center);
                }
            }
            else
            {
                RectangleF barra = new RectangleF(cx - 300 * u, yb, 600 * u, 10 * u);
                MenuEstilo.Relleno(g, barra, 5 * u, MenuEstilo.Blanco(26));
                float ancho = Math.Max(10 * u, (float)(barra.Width * Math.Max(0.03, mostrado)));
                RectangleF lleno = new RectangleF(barra.X, barra.Y, ancho, barra.Height);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(lleno.X - 1, lleno.Y, Math.Max(2, lleno.Width + 2), lleno.Height), vio, acc, 0f))
                using (GraphicsPath gr = Redondo(lleno, 5 * u))
                {
                    g.FillPath(lb, gr);
                    float bx = lleno.X + (float)((t * 0.7) % 1.0) * lleno.Width;
                    using (GraphicsPath gb = new GraphicsPath())
                    {
                        gb.AddEllipse(new RectangleF(bx - 46 * u, lleno.Y - 6 * u, 92 * u, lleno.Height + 12 * u));
                        using (PathGradientBrush pb = new PathGradientBrush(gb)) { pb.CenterColor = MenuEstilo.Blanco(170); pb.SurroundColors = new[] { MenuEstilo.Blanco(0) }; g.SetClip(gr); g.FillPath(pb, gb); g.ResetClip(); }
                    }
                }
                Luz(g, lleno.Right, lleno.Y + lleno.Height / 2, 34 * u, MenuEstilo.Con(acc, 140));
                using (Font fpct = PrismaUi.BodyFont(20 * u))
                    MenuEstilo.Escribe(g, ((int)Math.Round(mostrado * 100)).ToString(CultureInfo.InvariantCulture) + " %", fpct, MenuEstilo.Suave,
                                       new RectangleF(barra.Right + 16 * u, barra.Y - 13 * u, 100 * u, 36 * u), StringAlignment.Near);
            }
        }

        static void Luz(Graphics g, float x, float y, float r, Color c)
        {
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(x - r, y - r, r * 2, r * 2);
                using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = c; pb.SurroundColors = new[] { Color.FromArgb(0, c.R, c.G, c.B) }; g.FillPath(pb, gp); }
            }
        }

        static GraphicsPath Redondo(RectangleF r, float rad)
        {
            GraphicsPath gr = new GraphicsPath();
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2);
            gr.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90); gr.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
            gr.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90); gr.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90); gr.CloseFigure();
            return gr;
        }

        // La imagen de la pantalla de justo antes, pequeña y ampliada (borrosa). Negra o sin poder leerla: sin fondo
        static Bitmap FondoBorroso()
        {
            try
            {
                Rectangle sb = Screen.PrimaryScreen.Bounds;
                using (Bitmap full = new Bitmap(sb.Width, sb.Height))
                {
                    using (Graphics gg = Graphics.FromImage(full)) gg.CopyFromScreen(sb.Location, Point.Empty, sb.Size);
                    Bitmap mini = new Bitmap(Math.Max(8, sb.Width / 24), Math.Max(8, sb.Height / 24));
                    using (Graphics gm = Graphics.FromImage(mini)) { gm.InterpolationMode = InterpolationMode.HighQualityBilinear; gm.DrawImage(full, 0, 0, mini.Width, mini.Height); }
                    long suma = 0;
                    for (int y = 0; y < mini.Height; y += 2) for (int x = 0; x < mini.Width; x += 2) { Color c = mini.GetPixel(x, y); suma += c.R + c.G + c.B; }
                    if (suma / Math.Max(1, (mini.Width / 2) * (mini.Height / 2)) < 30) { mini.Dispose(); return null; }
                    Bitmap med = new Bitmap(mini.Width * 3, mini.Height * 3);
                    using (Graphics g2 = Graphics.FromImage(med)) { g2.InterpolationMode = InterpolationMode.HighQualityBicubic; g2.DrawImage(mini, 0, 0, med.Width, med.Height); }
                    mini.Dispose();
                    return med;
                }
            }
            catch { return null; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            anim.Stop(); anim.Dispose();
            try { if (cursorOculto) { Cursor.Show(); cursorOculto = false; } } catch { }
            if (icono != null) icono.Dispose();
            if (fondo != null) fondo.Dispose();
            base.OnFormClosed(e);
        }
    }

    partial class TrayApp
    {
        // Las filas del menu que cambian lo que gasta la grafica
        static readonly string[] CalFilas = { "cap", "modo", "fg", "tipo", "efgmul", "fsrmul", "smx4", "efglat", "d5", "nivel", "pasadas", "esc", "dlssq", "fsr4v", "rt", "rtq", "sierra", "xeperf" };
        const double CalMaxSecs = 48;   // (2.2.0: el motor mide 12 s como poco y hasta 40 s; antes 25)

        PantallaCarga calPantalla;
        DateTime calAbierta;
        Timer calTimer;
        volatile bool calFin;
        DateTime calCerrarEn = DateTime.MinValue;   // (29-11) con un aviso en la pantalla de carga, se queda hasta entonces
        string calDetalle = "";

        // Desde AjustesAplicar (hilo de la interfaz), antes de aplicar
        void CalPantallaSiToca(Dictionary<string, string> e, HashSet<string> cambiadas, List<string> que)
        {
            try
            {
                bool img = false;
                foreach (string c in cambiadas) if (Array.IndexOf(CalFilas, c) >= 0) { img = true; break; }
                if (!img) return;   // (con o sin DLSS 5: el motor mide tambien si se llega a los fps)
                calDetalle = que != null ? string.Join(" · ", que.ToArray()) : "";
                RecalculaPide();
                CalPantallaAbre();
            }
            catch (Exception ex) { Log.Error("Pantalla de carga", ex); }
        }

        void CalPantallaAbre()
        {
            CalPantallaCierra();
            calFin = false; calCerrarEn = DateTime.MinValue;
            calAbierta = DateTime.Now;
            calPantalla = new PantallaCarga();
            calPantalla.PonDetalle(calDetalle);
            calPantalla.Show();
            Config.CalSilencioHasta = DateTime.MaxValue;   // (29-11: sin avisos de aplicar mientras carga)
            Log.Write("Pantalla de carga: abierta (" + calDetalle + ")");
            calTimer = new Timer { Interval = 250 };
            calTimer.Tick += delegate
            {
                double t = (DateTime.Now - calAbierta).TotalSeconds;
                if (calPantalla == null) { calTimer.Stop(); return; }
                calPantalla.PonProgreso(Math.Min(0.95, 1 - Math.Exp(-t / 9.0)));   // (2.2.0: la medida dura 12-40 s)
                if ((calFin && DateTime.Now >= calCerrarEn) || t > CalMaxSecs)
                {
                    Log.Write("Pantalla de carga: cerrada a los " + t.ToString("0.0", CultureInfo.InvariantCulture) + " s" + (calFin ? "" : " (tiempo maximo)"));
                    CalPantallaCierra();
                }
            };
            calTimer.Start();
        }

        void CalPantallaCierra()
        {
            if (calTimer != null) { calTimer.Stop(); calTimer.Dispose(); calTimer = null; }
            if (calPantalla != null) { PantallaCarga f = calPantalla; calPantalla = null; try { f.Cierra(); } catch { } Config.CalSilencioHasta = DateTime.Now.AddSeconds(5); }
        }

        // MpvReader: {"event":"client-message","args":["switch2-d5cal","fin","<pct>","<pasadas>","<ok|nollega>"]}
        bool D5CalEvento(string line)
        {
            if (!line.Contains("\"args\":[\"switch2-d5cal\"")) return false;
            if (readerMpv != null && readerMpv != mpv) return true;
            Match m = Regex.Match(line, "\"switch2-d5cal\",\"fin\"(?:,\"([0-9]+)\",\"([0-9]+)\")?(?:,\"([a-z]+)\")?");
            if (m.Success)
            {
                bool noLlega = m.Groups[3].Success && m.Groups[3].Value == "nollega";
                // (29-11, el usuario: "si no cabe se avisa en la pantalla de carga y ya") las pasadas que no han cabido, en la pantalla de carga
                int pasVan;
                if (!noLlega && m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out pasVan) && pasVan >= 1 && pasVan < dlss5Passes && dlss5Shown && !cfg.Dlss5Off)
                {
                    string av = Tx.T(dlss5Passes + " pasadas de DLSS 5 no caben con estos ajustes: va con " + pasVan, dlss5Passes + " DLSS 5 passes don't fit with these settings: using " + pasVan);
                    calCerrarEn = DateTime.Now.AddSeconds(3);
                    OnUi(delegate { if (calPantalla != null) calPantalla.PonAviso(av); });
                    Log.Write("Pantalla de carga: " + av);
                }
                calFin = true;
                ajFpsBloqueo = noLlega;   // (29-11: el menu no se cierra hasta que se llegue; MenuAjustes.cs)
                Log.Write("Calculo tras aplicar: acabado" + (m.Groups[1].Success ? " (DLSS 5 al " + m.Groups[1].Value + " %, " + m.Groups[2].Value + " pasada(s))" : "") +
                          (noLlega ? ": no se llega a los fps: se vuelve a abrir el menu de ajustes" : ""));
                // (28-11, el usuario: "si no llega a los fps puestos como objetivo y hay que cambiar manualmente algun ajuste si o si, que te vuelva
                // a abrir directamente el menu de ajustes otra vez, asi hasta que funcione bien")
                if (noLlega)
                    OnUi(delegate
                    {
                        CalPantallaCierra();
                        // (29-11: el aviso rojo va en el propio menu, que no se cierra hasta llegar)
                        AjustesPedir(Tx.T("no se llega a los fps", "target fps not reached"));
                    });
            }
            return true;
        }
    }
}
