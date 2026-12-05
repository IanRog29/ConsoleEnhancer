// SteamArte.cs - 05-12-2026 (2.2.20; el usuario: "que la aplicacion se añada a steam (que tenga icono y fondo y todo eso en steam y se vea bien)")
//
// Las imagenes de la biblioteca de Steam para el acceso de ConsoleEnhancer (SteamAcceso.cs), dibujadas aqui con la marca de la app (el prisma
// de prisma.ico: el rayo blanco que entra, el rojo y el cian que salen, sobre el fondo oscuro de PrismaUi). Steam las lee de
// <Steam>\userdata\<cuenta>\config\grid\<appid sin signo><sufijo>.png, como las que pone uno a mano con "Gestionar > Personalizar":
//  - "p"      600x900   la portada (la cuadricula de la biblioteca y Big Picture)
//  - ""       920x430   la horizontal (recientes, la cabecera pequeña)
//  - "_hero"  3840x1240 el fondo grande de la pagina del juego (sin texto: el logo va encima)
//  - "_logo"  1280x360  el logo con fondo transparente (encima del fondo; su sitio en <appid>.json)
//  - "_icon"  256x256   el icono
// Prueba: --steam-arte=<carpeta> las escribe ahi para verlas. C# 5
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace ConsoleEnhancer
{
    static class SteamArte
    {
        static readonly Color Fondo1 = Color.FromArgb(24, 27, 36), Fondo2 = Color.FromArgb(8, 9, 13);
        static readonly Color Rojo = Color.FromArgb(255, 60, 85), Cian = Color.FromArgb(0, 200, 235);

        public static readonly string[] Sufijos = { "p", "", "_hero", "_logo", "_icon" };

        public static Bitmap Dibuja(string sufijo) { return Dibuja(sufijo, false); }

        // (2.2.31) reposo: las del acceso «Modo reposo» (SteamAcceso.cs): la luna en vez del prisma
        public static Bitmap Dibuja(string sufijo, bool reposo)
        {
            if (reposo)
                switch (sufijo)
                {
                    case "p": return PortadaR();
                    case "": return HorizontalR();
                    case "_hero": return HeroR();
                    case "_logo": return LogoR();
                    case "_icon": return IconoR();
                    default: return null;
                }
            switch (sufijo)
            {
                case "p": return Portada();
                case "": return Horizontal();
                case "_hero": return Hero();
                case "_logo": return Logo();
                case "_icon": return Icono();
            }
            return null;
        }

        // ---------------------------------------------------------------- piezas
        static Graphics G(Bitmap b)
        {
            Graphics g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.CompositingQuality = CompositingQuality.HighQuality;
            return g;
        }

        // Fondo oscuro con un brillo suave detras del prisma (cx, cy) y viñeta en los bordes
        static void PintaFondo(Graphics g, int w, int h, float cx, float cy, float r)
        {
            using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, w, h), Fondo1, Fondo2, 90f)) g.FillRectangle(lb, 0, 0, w, h);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.FromArgb(70, 60, 80, 120);
                    pb.SurroundColors = new[] { Color.FromArgb(0, 60, 80, 120) };
                    g.FillEllipse(pb, cx - r, cy - r, 2 * r, 2 * r);
                }
            }
            // viñeta
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddRectangle(new RectangleF(-w * 0.25f, -h * 0.25f, w * 1.5f, h * 1.5f));
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                    pb.SurroundColors = new[] { Color.FromArgb(150, 0, 0, 0) };
                    pb.FocusScales = new PointF(0.55f, 0.45f);
                    g.FillRectangle(pb, 0, 0, w, h);
                }
            }
        }

        // Un rayo: de a a b, con su ancho al principio (wa) y al final (wb), en color c, con resplandor
        // Un rayo: de a a b, con su ancho al principio (wa) y al final (wb), en color c; k ensancha (el resplandor)
        static void Rayo(Graphics g, PointF a, PointF b, float wa, float wb, Color c, int alfa, float k, float fin = 0.75f)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, l = (float)Math.Sqrt(dx * dx + dy * dy);
            if (l < 1) return;
            float nx = -dy / l, ny = dx / l;
            PointF[] pts =
            {
                new PointF(a.X + nx * wa * k / 2, a.Y + ny * wa * k / 2), new PointF(b.X + nx * wb * k / 2, b.Y + ny * wb * k / 2),
                new PointF(b.X - nx * wb * k / 2, b.Y - ny * wb * k / 2), new PointF(a.X - nx * wa * k / 2, a.Y - ny * wa * k / 2)
            };
            // (TileFlipXY: sin el, el degradado se repetia en mosaico fuera de a-b y salian cuadros)
            using (LinearGradientBrush lb = new LinearGradientBrush(a, b, Color.FromArgb(alfa, c), Color.FromArgb((int)(alfa * fin), c)) { WrapMode = WrapMode.TileFlipXY })
                g.FillPolygon(lb, pts);
        }

        static void Rayos(Graphics g, float cx, float cy, float s, float li, float ld, float k, float ka)
        {
            float h = s * 0.866f;
            PointF ent = new PointF(cx - s * 0.2f, cy - h * 0.05f), sal = new PointF(cx + s * 0.2f, cy);
            float ang = -8f * (float)Math.PI / 180f;   // el blanco baja un poco hacia el prisma
            PointF ini = new PointF(ent.X - li, ent.Y + li * (float)Math.Tan(ang));
            Rayo(g, ini, ent, s * 0.035f, s * 0.05f, Color.White, (int)(235 * ka), k);
            Rayo(g, ent, sal, s * 0.05f, s * 0.07f, Color.FromArgb(220, 225, 235), (int)(120 * ka), k);   // dentro, tenue
            Rayo(g, sal, new PointF(sal.X + ld, sal.Y + ld * 0.06f), s * 0.07f, s * 0.22f, Rojo, (int)(245 * ka), k, 0f);   // (se desvanecen hacia el final)
            Rayo(g, new PointF(sal.X, sal.Y + s * 0.03f), new PointF(sal.X + ld, sal.Y + ld * 0.34f), s * 0.07f, s * 0.26f, Cian, (int)(245 * ka), k, 0f);
        }

        // El prisma: centro (cx, cy), lado s, en una imagen de w x h. Entra un rayo blanco por la izquierda (largo li) y salen rojo y cian por la
        // derecha (largo ld). El resplandor: los rayos anchos en una imagen 12 veces mas pequeña, ampliada (queda desenfocado y suave)
        static void Prisma(Graphics g, int w, int h0, float cx, float cy, float s, float li, float ld)
        {
            const int red = 4;
            using (Bitmap bl = new Bitmap(Math.Max(1, w / red), Math.Max(1, h0 / red), PixelFormat.Format32bppPArgb))
            {
                using (Graphics gb = G(bl))
                {
                    gb.Clear(Color.Transparent);
                    gb.ScaleTransform(1f / red, 1f / red);
                    Rayos(gb, cx, cy, s, li, ld, 2.2f, 0.6f);
                }
                Desenfoca(bl, Math.Max(2, (int)(s * 0.05f / red)));
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);   // (sin borde oscuro al ampliar)
                    g.DrawImage(bl, new Rectangle(0, 0, w, h0), 0, 0, bl.Width, bl.Height, GraphicsUnit.Pixel, ia);
                }
            }
            Rayos(g, cx, cy, s, li, ld, 1f, 1f);
            float h = s * 0.866f;
            PointF top = new PointF(cx, cy - h * 0.62f), izq = new PointF(cx - s / 2, cy + h * 0.38f), der = new PointF(cx + s / 2, cy + h * 0.38f);
            // el cuerpo: cristal oscuro con brillo y el borde blanco
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new[] { top, der, izq });
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(cx - s / 2, top.Y - 1, s, h + 2), Color.FromArgb(235, 70, 74, 84), Color.FromArgb(235, 28, 30, 36), 90f))
                    g.FillPath(lb, p);
                using (Pen pen = new Pen(Color.FromArgb(50, 255, 255, 255), s * 0.09f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);   // resplandor
                using (Pen pen = new Pen(Color.White, s * 0.045f) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            }
        }

        // Desenfoque de caja en tres pasadas (casi gaussiano), en horizontal y en vertical, sobre ARGB premultiplicado
        static void Desenfoca(Bitmap b, int r)
        {
            int w = b.Width, h = b.Height;
            BitmapData bd = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            int[] px = new int[w * h];
            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
            int[] tmp = new int[px.Length];
            for (int pasada = 0; pasada < 3; pasada++)
            {
                Caja(px, tmp, w, h, r, true);
                Caja(tmp, px, w, h, r, false);
            }
            System.Runtime.InteropServices.Marshal.Copy(px, 0, bd.Scan0, px.Length);
            b.UnlockBits(bd);
        }

        static void Caja(int[] src, int[] dst, int w, int h, int r, bool horiz)
        {
            int n = horiz ? w : h, lineas = horiz ? h : w, paso = horiz ? 1 : w, d = 2 * r + 1;
            for (int l = 0; l < lineas; l++)
            {
                int ini = horiz ? l * w : l;
                int sa = 0, sr = 0, sg = 0, sb = 0;
                for (int i = -r; i <= r; i++)
                {
                    int v = src[ini + Math.Min(n - 1, Math.Max(0, i)) * paso];
                    sa += (v >> 24) & 255; sr += (v >> 16) & 255; sg += (v >> 8) & 255; sb += v & 255;
                }
                for (int i = 0; i < n; i++)
                {
                    dst[ini + i * paso] = ((sa / d) << 24) | ((sr / d) << 16) | ((sg / d) << 8) | (sb / d);
                    int vo = src[ini + Math.Max(0, i - r) * paso], vi = src[ini + Math.Min(n - 1, i + r + 1) * paso];
                    sa += ((vi >> 24) & 255) - ((vo >> 24) & 255); sr += ((vi >> 16) & 255) - ((vo >> 16) & 255);
                    sg += ((vi >> 8) & 255) - ((vo >> 8) & 255); sb += (vi & 255) - (vo & 255);
                }
            }
        }

        static Font Titulo(float px) { return PrismaUi.TitleFont(px); }

        // "Console" en blanco y "Enhancer" en cian, centrado en x (o a la izquierda si izquierda) con la altura de letra px
        static void Nombre(Graphics g, float x, float y, float px, bool izquierda, bool sombra)
        {
            using (Font f = Titulo(px))
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                float w1 = g.MeasureString("Console", f, 10000, sf).Width, w2 = g.MeasureString("Enhancer", f, 10000, sf).Width;
                float x0 = izquierda ? x : x - (w1 + w2) / 2;
                if (sombra)
                    // (sombra suave: varias pasadas tenues alrededor, no una copia gris desplazada)
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(22, 0, 0, 0)))
                        for (int dy = -2; dy <= 3; dy++)
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                float ox = dx * px * 0.012f, oy = dy * px * 0.012f + px * 0.02f;
                                g.DrawString("Console", f, sb, x0 + ox, y + oy, sf);
                                g.DrawString("Enhancer", f, sb, x0 + w1 + ox, y + oy, sf);
                            }
                using (SolidBrush b1 = new SolidBrush(PrismaUi.TitleColor)) g.DrawString("Console", f, b1, x0, y, sf);
                using (SolidBrush b2 = new SolidBrush(Cian)) g.DrawString("Enhancer", f, b2, x0 + w1, y, sf);
            }
        }

        static float AnchoNombre(Graphics g, float px)
        {
            using (Font f = Titulo(px))
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                return g.MeasureString("ConsoleEnhancer", f, 10000, sf).Width;
        }

        static void Lema(Graphics g, string t, float cx, float y, float px, bool izquierda)
        {
            using (Font f = PrismaUi.BodyFont(px))
            using (SolidBrush b = new SolidBrush(PrismaUi.DetailColor))
            using (StringFormat sf = new StringFormat { Alignment = izquierda ? StringAlignment.Near : StringAlignment.Center })
                g.DrawString(t, f, b, izquierda ? new RectangleF(cx, y, 4000, px * 2) : new RectangleF(cx - 2000, y, 4000, px * 2), sf);
        }

        static string LemaTexto { get { return Deteccion.Tx.T("Tu consola, a otro nivel", "Your console, next level"); } }

        // ---------------------------------------------------------------- las imagenes
        static Bitmap Portada()
        {
            Bitmap b = new Bitmap(600, 900, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 600, 900, 300, 340, 420);
                Prisma(g, 600, 900, 270, 350, 250, 330, 420);
                float px = 76;
                while (AnchoNombre(g, px) > 540 && px > 30) px -= 2;
                Nombre(g, 300, 640, px, false, true);
                Lema(g, LemaTexto, 300, 640 + px * 1.25f, 28, false);
                using (Pen p = new Pen(Color.FromArgb(60, Cian), 3)) g.DrawLine(p, 230, 625, 370, 625);
            }
            return b;
        }

        static Bitmap Horizontal()
        {
            Bitmap b = new Bitmap(920, 430, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 920, 430, 230, 215, 320);
                Prisma(g, 920, 430, 220, 220, 190, 260, 165);
                float px = 70;
                while (AnchoNombre(g, px) > 470 && px > 30) px -= 2;
                Nombre(g, 410, 165, px, true, true);
                Lema(g, LemaTexto, 412, 165 + px * 1.2f, 26, true);
            }
            return b;
        }

        static Bitmap Hero()
        {
            Bitmap b = new Bitmap(3840, 1240, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 3840, 1240, 2500, 560, 1300);
                // el prisma a la derecha, con los rayos hasta el borde (el logo de Steam va abajo a la izquierda)
                Prisma(g, 3840, 1240, 2450, 560, 620, 2600, 1500);
                // un suelo de luz debajo
                using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 900, 3840, 340), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0), 90f))
                    g.FillRectangle(lb, 0, 900, 3840, 340);
            }
            return b;
        }

        static Bitmap Logo()
        {
            Bitmap b = new Bitmap(1280, 360, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                g.Clear(Color.Transparent);
                float px = 150;
                while (AnchoNombre(g, px) > 1240 && px > 40) px -= 4;
                float w = AnchoNombre(g, px);
                Nombre(g, (1280 - w) / 2, (360 - px * 1.3f) / 2, px, true, true);
            }
            return b;
        }

        static Bitmap Icono()
        {
            Bitmap b = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                g.Clear(Color.Transparent);
                using (Image im = IcoMayor())
                    if (im != null) g.DrawImage(im, 0, 0, 256, 256);
            }
            return b;
        }

        // La imagen mas grande de prisma.ico. La de 256 va en PNG dentro del .ico y Icon.ToBitmap no la lee (excepcion): se saca a mano
        static Image IcoMayor()
        {
            byte[] d;
            using (Stream s = typeof(SteamArte).Assembly.GetManifestResourceStream("Prisma.ico"))
            {
                if (s == null) return null;
                using (MemoryStream ms = new MemoryStream()) { s.CopyTo(ms); d = ms.ToArray(); }
            }
            int n = BitConverter.ToUInt16(d, 4), mejor = -1, ancho = 0;
            for (int i = 0; i < n; i++)
            {
                int w = d[6 + i * 16]; if (w == 0) w = 256;
                if (w > ancho) { ancho = w; mejor = i; }
            }
            if (mejor < 0) return null;
            int tam = BitConverter.ToInt32(d, 6 + mejor * 16 + 8), off = BitConverter.ToInt32(d, 6 + mejor * 16 + 12);
            if (tam > 8 && d[off] == 0x89 && d[off + 1] == 0x50)   // PNG
                return Image.FromStream(new MemoryStream(d, off, tam));
            using (MemoryStream ms = new MemoryStream(d))
            using (Icon ic = new Icon(ms, ancho, ancho))
                return ic.ToBitmap();
        }

        // ---------------------------------------------------------------- 2.2.31: el modo reposo (una luna creciente con su brillo)
        static string ReposoTexto { get { return Deteccion.Tx.T("Modo reposo", "Sleep mode"); } }

        // El creciente: el circulo (cx, cy, r) menos otro igual desplazado arriba a la derecha; con arcos (FillRegion no suaviza el borde)
        static GraphicsPath Creciente(float cx, float cy, float r)
        {
            float ox = r * 0.62f, oy = -r * 0.38f, d = (float)Math.Sqrt(ox * ox + oy * oy);
            float t0 = (float)(Math.Atan2(oy, ox) * 180 / Math.PI), a = (float)(Math.Acos(d / (2 * r)) * 180 / Math.PI);
            GraphicsPath p = new GraphicsPath();
            p.AddArc(cx - r, cy - r, 2 * r, 2 * r, t0 + a, 360 - 2 * a);
            p.AddArc(cx + ox - r, cy + oy - r, 2 * r, 2 * r, t0 + 180 + a, -2 * a);
            p.CloseFigure();
            return p;
        }

        static void Destello(Graphics g, float x, float y, float r, int alfa)
        {
            float k = r * 0.22f;
            PointF[] pts =
            {
                new PointF(x, y - r), new PointF(x + k, y - k), new PointF(x + r, y), new PointF(x + k, y + k),
                new PointF(x, y + r), new PointF(x - k, y + k), new PointF(x - r, y), new PointF(x - k, y - k)
            };
            using (SolidBrush b = new SolidBrush(Color.FromArgb(alfa, 235, 245, 255))) g.FillPolygon(b, pts);
        }

        static void Luna(Graphics g, int w, int h0, float cx, float cy, float r)
        {
            const int red = 4;
            using (Bitmap bl = new Bitmap(Math.Max(1, w / red), Math.Max(1, h0 / red), PixelFormat.Format32bppPArgb))
            {
                using (Graphics gb = G(bl))
                {
                    gb.Clear(Color.Transparent);
                    gb.ScaleTransform(1f / red, 1f / red);
                    using (GraphicsPath p = Creciente(cx, cy, r * 1.08f))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(170, Cian))) gb.FillPath(b, p);
                }
                Desenfoca(bl, Math.Max(2, (int)(r * 0.22f / red)));
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(bl, new Rectangle(0, 0, w, h0), 0, 0, bl.Width, bl.Height, GraphicsUnit.Pixel, ia);
                }
            }
            using (GraphicsPath p = Creciente(cx, cy, r))
            {
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(cx - r, cy - r, 2 * r, 2 * r), Color.FromArgb(255, 250, 252, 255), Color.FromArgb(255, 150, 210, 240), 60f))
                    g.FillPath(lb, p);
                using (Pen pen = new Pen(Color.FromArgb(90, 255, 255, 255), Math.Max(1f, r * 0.025f)) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
            }
            Destello(g, cx + r * 0.95f, cy - r * 0.55f, r * 0.16f, 240);
            Destello(g, cx + r * 1.45f, cy + r * 0.05f, r * 0.10f, 200);
            Destello(g, cx + r * 0.55f, cy - r * 1.15f, r * 0.08f, 170);
        }

        // Un titulo de un color con la misma sombra suave que el nombre de la app
        static void TituloR(Graphics g, string t, float x, float y, float px, bool izquierda)
        {
            using (Font f = Titulo(px))
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                float w = g.MeasureString(t, f, 10000, sf).Width;
                float x0 = izquierda ? x : x - w / 2;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(22, 0, 0, 0)))
                    for (int dy = -2; dy <= 3; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            g.DrawString(t, f, sb, x0 + dx * px * 0.012f, y + dy * px * 0.012f + px * 0.02f, sf);
                using (SolidBrush b = new SolidBrush(PrismaUi.TitleColor)) g.DrawString(t, f, b, x0, y, sf);
            }
        }

        static float AnchoR(Graphics g, string t, float px)
        {
            using (Font f = Titulo(px))
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
                return g.MeasureString(t, f, 10000, sf).Width;
        }

        static Bitmap PortadaR()
        {
            Bitmap b = new Bitmap(600, 900, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 600, 900, 300, 330, 420);
                Luna(g, 600, 900, 285, 340, 150);
                float px = 80;
                while (AnchoR(g, ReposoTexto, px) > 520 && px > 30) px -= 2;
                TituloR(g, ReposoTexto, 300, 620, px, false);
                Lema(g, "ConsoleEnhancer", 300, 620 + px * 1.25f, 28, false);
                using (Pen p = new Pen(Color.FromArgb(60, Cian), 3)) g.DrawLine(p, 230, 605, 370, 605);
            }
            return b;
        }

        static Bitmap HorizontalR()
        {
            Bitmap b = new Bitmap(920, 430, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 920, 430, 220, 215, 320);
                Luna(g, 920, 430, 200, 225, 120);
                float px = 76;
                while (AnchoR(g, ReposoTexto, px) > 470 && px > 30) px -= 2;
                TituloR(g, ReposoTexto, 410, 160, px, true);
                Lema(g, "ConsoleEnhancer", 412, 160 + px * 1.2f, 26, true);
            }
            return b;
        }

        static Bitmap HeroR()
        {
            Bitmap b = new Bitmap(3840, 1240, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                PintaFondo(g, 3840, 1240, 2600, 560, 1300);
                Luna(g, 3840, 1240, 2600, 560, 360);
                using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 900, 3840, 340), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0), 90f))
                    g.FillRectangle(lb, 0, 900, 3840, 340);
            }
            return b;
        }

        static Bitmap LogoR()
        {
            Bitmap b = new Bitmap(1280, 360, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                g.Clear(Color.Transparent);
                float px = 160;
                while (AnchoR(g, ReposoTexto, px) > 1240 && px > 40) px -= 4;
                TituloR(g, ReposoTexto, 640, (360 - px * 1.3f) / 2, px, false);
            }
            return b;
        }

        static Bitmap IconoR()
        {
            Bitmap b = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            using (Graphics g = G(b))
            {
                g.Clear(Color.Transparent);
                using (GraphicsPath p = new GraphicsPath())
                {
                    float r = 48;
                    p.AddArc(4, 4, r, r, 180, 90); p.AddArc(252 - r, 4, r, r, 270, 90); p.AddArc(252 - r, 252 - r, r, r, 0, 90); p.AddArc(4, 252 - r, r, r, 90, 90);
                    p.CloseFigure();
                    using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, 256, 256), Fondo1, Fondo2, 90f)) g.FillPath(lb, p);
                    g.SetClip(p);
                    Luna(g, 256, 256, 118, 136, 78);
                    g.ResetClip();
                }
            }
            return b;
        }

        // --steam-arte=<carpeta>
        public static int Prueba(string dir)
        {
            Directory.CreateDirectory(dir);
            foreach (string s in Sufijos)
            {
                using (Bitmap b = Dibuja(s)) b.Save(Path.Combine(dir, "ce" + (s.Length == 0 ? "_horizontal" : s) + ".png"), ImageFormat.Png);
                using (Bitmap b = Dibuja(s, true)) b.Save(Path.Combine(dir, "reposo" + (s.Length == 0 ? "_horizontal" : s) + ".png"), ImageFormat.Png);
            }
            return 0;
        }
    }
}
