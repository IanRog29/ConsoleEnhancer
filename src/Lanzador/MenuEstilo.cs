// MenuEstilo.cs - 27-11-2026 (1.3.12). El aspecto del menu en pantalla: colores, foco, tarjetas, iconos de lineas y teclas del mando.
// Lo usan MenuAjustes.cs, MenuControles.cs, MenuPestanas.cs, MenuMandos.cs y MenuBluetooth.cs. Solo dibujo: ningun ajuste ni la
// navegacion dependen de nada de aqui. Medidas en "u" (pixeles a 1080p).
// C# 5
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ConsoleEnhancer
{
    static class MenuEstilo
    {
        public static readonly Color Acento = PrismaUi.Accent;
        public static readonly Color Texto = Color.FromArgb(246, 248, 252);
        public static readonly Color Suave = Color.FromArgb(174, 184, 202);
        public static readonly Color Tinta = Color.FromArgb(255, 4, 18, 26);       // letra sobre el acento o sobre blanco
        public static readonly Color Ambar = Color.FromArgb(255, 244, 180, 76);
        public static readonly Color Verde = Color.FromArgb(255, 84, 214, 124);
        public static readonly Color FocoFondo = Color.FromArgb(255, 38, 55, 82);
        public static readonly Color PanelArriba = Color.FromArgb(255, 27, 32, 45);
        public static readonly Color PanelAbajo = Color.FromArgb(255, 12, 14, 21);

        public static Color Blanco(int a) { return Color.FromArgb(a, 255, 255, 255); }
        public static Color Con(Color c, int a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        public static float Raya(float px, float u) { return Math.Max(1f, px * u); }

        // ---------------- formas ----------------
        public static void Relleno(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = PrismaUi.RoundRect(r, rad))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Degradado(Graphics g, RectangleF r, float rad, Color arriba, Color abajo)
        {
            using (GraphicsPath p = PrismaUi.RoundRect(r, rad))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), arriba, abajo, 90f))
                g.FillPath(b, p);
        }

        public static void Borde(Graphics g, RectangleF r, float rad, Color c, float ancho)
        {
            using (GraphicsPath p = PrismaUi.RoundRect(r, rad))
            using (Pen pn = new Pen(c, ancho)) g.DrawPath(pn, p);
        }

        public static void Caja(Graphics g, RectangleF r, float rad, Color fondo, Color borde, float u)
        {
            Relleno(g, r, rad, fondo);
            Borde(g, r, rad, borde, Raya(1.1f, u));
        }

        // Halo del acento alrededor de lo enfocado (tres contornos que se abren: barato)
        public static void Halo(Graphics g, RectangleF r, float rad, float u)
        {
            for (int i = 3; i >= 1; i--)
                Borde(g, RectangleF.Inflate(r, i * 2.2f * u, i * 2.2f * u), rad + i * 2.2f * u, Con(Acento, i == 1 ? 96 : i == 2 ? 48 : 20), Raya(2.6f, u));
        }

        // La fila (o la casilla) enfocada: halo, fondo claro y borde blanco. Se ve desde el sofa
        public static void Foco(Graphics g, RectangleF r, float rad, float u)
        {
            Halo(g, r, rad, u);
            Degradado(g, r, rad, Color.FromArgb(255, 44, 64, 96), FocoFondo);
            Borde(g, r, rad, Blanco(240), Raya(2.4f, u));
        }

        // El anillo de un boton enfocado (por fuera de el)
        public static void Anillo(Graphics g, RectangleF r, float rad, float u)
        {
            RectangleF a = RectangleF.Inflate(r, 5 * u, 5 * u);
            Halo(g, a, rad + 5 * u, u);
            Borde(g, a, rad + 5 * u, Blanco(245), Raya(3f, u));
        }

        // ---------------- letra ----------------
        public static StringFormat Formato(StringAlignment h, StringAlignment v, bool unaLinea)
        {
            StringFormat sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter };
            if (unaLinea) sf.FormatFlags = StringFormatFlags.NoWrap;
            return sf;
        }

        public static void Escribe(Graphics g, string t, Font f, Color c, RectangleF r, StringAlignment h)
        {
            using (StringFormat sf = Formato(h, StringAlignment.Center, true))
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, f, b, r, sf);
        }

        public static float Mide(Graphics g, string t, Font f)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap })
                return g.MeasureString(t, f, 4000, sf).Width;
        }

        // Una linea que, si no cabe, baja la letra (hasta 'minimo') antes de cortar con puntos
        public static void EscribeAjustado(Graphics g, string t, bool titulo, float px, float minimo, Color c, RectangleF r, StringAlignment h, float u)
        {
            float tam = px * u;
            Font f = titulo ? PrismaUi.TitleFont(tam) : PrismaUi.BodyFont(tam);
            try
            {
                while (tam > minimo * u && g.MeasureString(t, f).Width > r.Width)
                {
                    tam -= 0.5f * u;
                    Font n = titulo ? PrismaUi.TitleFont(tam) : PrismaUi.BodyFont(tam);
                    f.Dispose(); f = n;
                }
                Escribe(g, t, f, c, r, h);
            }
            finally { f.Dispose(); }
        }

        // Rotulo en mayusculas con las letras separadas; devuelve donde acaba
        public static float Rotulo(Graphics g, string t, Font f, Color c, float x, float y, float espacio)
        {
            using (SolidBrush b = new SolidBrush(c))
                foreach (char ch in t)
                {
                    string s = ch.ToString();
                    g.DrawString(s, f, b, x, y, StringFormat.GenericTypographic);
                    x += (ch == ' ' ? f.Size * 0.3f : g.MeasureString(s, f, 400, StringFormat.GenericTypographic).Width) + espacio;
                }
            return x;
        }

        // ---------------- simbolos ----------------
        // dir: 0 izquierda, 1 derecha, 2 arriba, 3 abajo
        public static void Punta(Graphics g, float cx, float cy, float s, int dir, Color c, float ancho)
        {
            PointF[] p;
            if (dir == 0) p = new[] { new PointF(cx + s * 0.5f, cy - s), new PointF(cx - s * 0.5f, cy), new PointF(cx + s * 0.5f, cy + s) };
            else if (dir == 1) p = new[] { new PointF(cx - s * 0.5f, cy - s), new PointF(cx + s * 0.5f, cy), new PointF(cx - s * 0.5f, cy + s) };
            else if (dir == 2) p = new[] { new PointF(cx - s, cy + s * 0.5f), new PointF(cx, cy - s * 0.5f), new PointF(cx + s, cy + s * 0.5f) };
            else p = new[] { new PointF(cx - s, cy - s * 0.5f), new PointF(cx, cy + s * 0.5f), new PointF(cx + s, cy - s * 0.5f) };
            using (Pen pn = new Pen(c, ancho) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(pn, p);
        }

        public static void Marca(Graphics g, float cx, float cy, float s, Color c, float ancho)
        {
            using (Pen pn = new Pen(c, ancho) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pn, new[] { new PointF(cx - s, cy), new PointF(cx - s * 0.3f, cy + s * 0.7f), new PointF(cx + s, cy - s * 0.65f) });
        }

        // Un boton del mando en las pistas del pie: redondo si es una letra o un simbolo, pastilla si es mas largo; las flechas, con puntas
        public static float AnchoTecla(Graphics g, string t, Font f, float u)
        {
            if (EsFlechas(t)) return (t.IndexOf('↕') >= 0 && t.IndexOf('↔') >= 0 ? 58 : 30) * u;
            return t.Length <= 1 ? 30 * u : Math.Max(40 * u, g.MeasureString(t, f).Width + 18 * u);
        }
        static bool EsFlechas(string t) { return t.IndexOf('↕') >= 0 || t.IndexOf('↔') >= 0; }

        public static void Tecla(Graphics g, RectangleF r, string t, Font f, float u)
        {
            bool flechas = EsFlechas(t), redonda = flechas ? r.Width <= r.Height + 1 : t.Length <= 1;
            RectangleF k = redonda ? r : new RectangleF(r.X, r.Y + 1 * u, r.Width, r.Height - 2 * u);
            Relleno(g, k, redonda ? k.Height / 2 : 10 * u, Blanco(232));
            if (!flechas)
            {
                Escribe(g, t, f, Tinta, new RectangleF(k.X - 6 * u, k.Y, k.Width + 12 * u, k.Height - 1 * u), StringAlignment.Center);
                return;
            }
            bool v = t.IndexOf('↕') >= 0, h = t.IndexOf('↔') >= 0;
            float cy = k.Y + k.Height / 2, cx = k.X + k.Width / 2, s = 4.2f * u, w = 2.4f * u;
            if (v)
            {
                float x = h ? cx - 13 * u : cx;
                Punta(g, x, cy - 5.5f * u, s, 2, Tinta, w); Punta(g, x, cy + 5.5f * u, s, 3, Tinta, w);
            }
            if (h)
            {
                float x = v ? cx + 11 * u : cx;
                Punta(g, x - 5.5f * u, cy, s, 0, Tinta, w); Punta(g, x + 5.5f * u, cy, s, 1, Tinta, w);
            }
        }

        // ---------------- iconos (dibujados en una rejilla de 24 x 24) ----------------
        public static string IconoDe(string id)
        {
            switch (id ?? "")
            {
                case "cap": return "captura";
                case "modo": return "velocidad";
                case "fg": return "cuadros";
                case "tipo": return "capas";
                case "efgmul": case "fsrmul": case "smx4": return "doble";
                case "efglat": return "rayo";
                case "d5": case "d5info": return "brillo";
                case "nivel": return "barras";
                case "pasadas": return "vueltas";
                case "esc": case "dlssq": return "ampliar";
                case "rt": case "rtq": return "sol";
                case "sierra": return "sol";
                case "de_vignette": return "vineta";
                case "vol": return "altavoz";
                case "btmandos": case "atajos_mando": return "mando";
                case "btauri": return "auriculares";
                case "btpin": return "candado";
                case "btbuscar": return "lupa";
            }
            if (id.StartsWith("xbox", StringComparison.Ordinal)) return "mando";
            if (id.StartsWith("bts:", StringComparison.Ordinal)) return "altavoz";
            if (id.StartsWith("bt", StringComparison.Ordinal)) return "bluetooth";
            if (id.StartsWith("s2", StringComparison.Ordinal)) return "rayo";
            return "ajustes";
        }

        // El icono 'nombre' dentro del cuadrado r, de un color
        public static void Icono(Graphics g, string nombre, RectangleF r, Color c)
        {
            GraphicsState estado = g.Save();
            try
            {
                float k = Math.Min(r.Width, r.Height) / 24f;
                g.TranslateTransform(r.X + (r.Width - 24 * k) / 2, r.Y + (r.Height - 24 * k) / 2);
                g.ScaleTransform(k, k);
                using (Pen p = new Pen(c, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (SolidBrush b = new SolidBrush(c))
                    switch (nombre)
                    {
                        case "captura":
                            Redondo(g, p, 3, 5, 18, 14, 3.5f); g.FillEllipse(b, 8.8f, 8.8f, 6.4f, 6.4f);
                            break;
                        case "velocidad":
                            g.DrawArc(p, 3, 5, 18, 18, 150, 240); g.DrawLine(p, 12, 14, 16.5f, 9.5f); g.FillEllipse(b, 10.2f, 12.2f, 3.6f, 3.6f);
                            break;
                        case "cuadros":
                            g.DrawLines(p, new[] { new PointF(8, 7), new PointF(8, 4), new PointF(21, 4), new PointF(21, 16), new PointF(17.5f, 16) });
                            using (GraphicsPath gp = PrismaUi.RoundRect(new RectangleF(3, 8, 13, 12), 3)) { g.FillPath(b, gp); g.DrawPath(p, gp); }
                            break;
                        case "capas":
                            g.FillPolygon(b, new[] { new PointF(12, 3), new PointF(21, 8), new PointF(12, 13), new PointF(3, 8) });
                            g.DrawLines(p, new[] { new PointF(3.5f, 12.5f), new PointF(12, 17), new PointF(20.5f, 12.5f) });
                            g.DrawLines(p, new[] { new PointF(3.5f, 16.5f), new PointF(12, 21), new PointF(20.5f, 16.5f) });
                            break;
                        case "doble":
                            g.DrawLines(p, new[] { new PointF(5, 6), new PointF(11, 12), new PointF(5, 18) });
                            g.DrawLines(p, new[] { new PointF(13, 6), new PointF(19, 12), new PointF(13, 18) });
                            break;
                        case "rayo":
                            g.FillPolygon(b, new[] { new PointF(14, 2), new PointF(5, 14), new PointF(11, 14), new PointF(10, 22), new PointF(19, 10), new PointF(13, 10) });
                            break;
                        case "brillo":
                            Estrella(g, b, 10, 13.5f, 8.5f); Estrella(g, b, 18.5f, 5.5f, 4.2f);
                            break;
                        case "barras":
                            g.FillRectangle(b, 4, 14, 4, 6); g.FillRectangle(b, 10, 9, 4, 11); g.FillRectangle(b, 16, 4, 4, 16);
                            break;
                        case "vueltas":
                            g.DrawArc(p, 4, 4, 16, 16, 200, 150); g.DrawArc(p, 4, 4, 16, 16, 20, 150);
                            g.FillPolygon(b, new[] { new PointF(16.5f, 8), new PointF(22.5f, 8.5f), new PointF(20, 13) });
                            g.FillPolygon(b, new[] { new PointF(7.5f, 16), new PointF(1.5f, 15.5f), new PointF(4, 11) });
                            break;
                        case "ampliar":
                            g.DrawLines(p, new[] { new PointF(3.5f, 9), new PointF(3.5f, 4), new PointF(9, 4) });
                            g.DrawLines(p, new[] { new PointF(15, 4), new PointF(20.5f, 4), new PointF(20.5f, 9) });
                            g.DrawLines(p, new[] { new PointF(20.5f, 15), new PointF(20.5f, 20), new PointF(15, 20) });
                            g.DrawLines(p, new[] { new PointF(9, 20), new PointF(3.5f, 20), new PointF(3.5f, 15) });
                            g.FillRectangle(b, 9, 9.5f, 6, 5);
                            break;
                        case "sol":
                            g.FillEllipse(b, 8, 8, 8, 8);
                            for (int i = 0; i < 8; i++)
                            {
                                double a = i * Math.PI / 4;
                                g.DrawLine(p, 12 + (float)Math.Cos(a) * 7.2f, 12 + (float)Math.Sin(a) * 7.2f, 12 + (float)Math.Cos(a) * 9.6f, 12 + (float)Math.Sin(a) * 9.6f);
                            }
                            break;
                        case "vineta":
                            Redondo(g, p, 3, 4, 18, 16, 3); g.DrawEllipse(p, 7, 7.5f, 10, 9);
                            break;
                        case "mando":
                            Redondo(g, p, 2, 6.5f, 20, 11.5f, 5.7f); g.DrawLine(p, 6, 12.2f, 10.4f, 12.2f); g.DrawLine(p, 8.2f, 10, 8.2f, 14.4f);
                            g.FillEllipse(b, 14, 12, 2.6f, 2.6f); g.FillEllipse(b, 16.6f, 9.4f, 2.6f, 2.6f);
                            break;
                        case "antena":
                            g.FillEllipse(b, 9.6f, 9.6f, 4.8f, 4.8f);
                            foreach (float rr in new[] { 6f, 10f }) { g.DrawArc(p, 12 - rr, 12 - rr, 2 * rr, 2 * rr, -42, 84); g.DrawArc(p, 12 - rr, 12 - rr, 2 * rr, 2 * rr, 138, 84); }
                            break;
                        case "encender":
                            g.DrawArc(p, 4, 5, 16, 16, -58, 296); g.DrawLine(p, 12, 3, 12, 11);
                            break;
                        case "arrancar":
                            g.DrawEllipse(p, 3, 3, 18, 18); g.FillPolygon(b, new[] { new PointF(10, 8), new PointF(16.5f, 12), new PointF(10, 16) });
                            break;
                        case "pulso":
                            g.DrawLines(p, new[] { new PointF(2, 12), new PointF(6.5f, 12), new PointF(9.5f, 5), new PointF(14, 19), new PointF(17, 12), new PointF(22, 12) });
                            break;
                        case "red":
                            g.DrawEllipse(p, 3, 3, 18, 18); g.DrawEllipse(p, 8, 3, 8, 18); g.DrawLine(p, 3.5f, 12, 20.5f, 12);
                            break;
                        case "persona":
                            g.DrawEllipse(p, 8, 3.5f, 8, 8); g.DrawArc(p, 4, 14, 16, 14, 180, 180);
                            break;
                        case "candado":
                            Redondo(g, p, 5, 10.5f, 14, 10, 2.5f); g.DrawArc(p, 8, 3.5f, 8, 9, 180, 180); g.DrawLine(p, 8, 8, 8, 10.5f); g.DrawLine(p, 16, 8, 16, 10.5f); g.FillEllipse(b, 10.4f, 13.6f, 3.2f, 3.2f);
                            break;
                        case "reloj":
                            g.DrawEllipse(p, 3, 3, 18, 18); g.DrawLines(p, new[] { new PointF(12, 7), new PointF(12, 12), new PointF(16, 14.5f) });
                            break;
                        case "teclado":
                            Redondo(g, p, 2, 6, 20, 12, 3);
                            for (int i = 0; i < 4; i++) g.FillRectangle(b, 5.5f + i * 3.7f, 9, 2, 2);
                            g.FillRectangle(b, 7.5f, 13.5f, 9, 2);
                            break;
                        case "lupa":
                            g.DrawEllipse(p, 4, 4, 12, 12); g.DrawLine(p, 14.5f, 14.5f, 20, 20);
                            break;
                        case "altavoz":
                            g.FillPolygon(b, new[] { new PointF(3, 9), new PointF(7, 9), new PointF(12.5f, 4.5f), new PointF(12.5f, 19.5f), new PointF(7, 15), new PointF(3, 15) });
                            g.DrawArc(p, 10, 8, 8, 8, -50, 100); g.DrawArc(p, 8.5f, 4.5f, 13.5f, 15, -50, 100);
                            break;
                        case "bluetooth":
                            g.DrawLines(p, new[] { new PointF(6.5f, 7.5f), new PointF(17.5f, 16.5f), new PointF(12, 21.5f), new PointF(12, 2.5f), new PointF(17.5f, 7.5f), new PointF(6.5f, 16.5f) });
                            break;
                        // (1.3.13) los tipos de dispositivo Bluetooth
                        case "auriculares":
                            g.DrawArc(p, 4, 4, 16, 16, 180, 180); g.DrawLine(p, 4, 12, 4, 15); g.DrawLine(p, 20, 12, 20, 15);
                            Redondo(g, p, 3, 13, 5, 7, 2); Redondo(g, p, 16, 13, 5, 7, 2);
                            break;
                        case "raton":
                            Redondo(g, p, 6.5f, 3, 11, 18, 5.5f); g.DrawLine(p, 12, 6.5f, 12, 9.5f);
                            break;
                        case "movil":
                            Redondo(g, p, 6.5f, 2.5f, 11, 19, 2.5f); g.FillRectangle(b, 10.5f, 17.2f, 3, 1.6f);
                            break;
                        case "ordenador":
                            Redondo(g, p, 3, 4, 18, 12, 2); g.DrawLine(p, 12, 16, 12, 19.5f); g.DrawLine(p, 8, 20, 16, 20);
                            break;
                        case "info":
                            g.DrawEllipse(p, 3, 3, 18, 18); g.FillEllipse(b, 10.6f, 6.6f, 2.8f, 2.8f); g.FillRectangle(b, 10.8f, 11, 2.4f, 6.5f);
                            break;
                        default:   // ajustes: tres guias con su tirador
                            for (int i = 0; i < 3; i++)
                            {
                                float yy = 6 + i * 6, xx = i == 0 ? 15 : i == 1 ? 8 : 13;
                                g.DrawLine(p, 3.5f, yy, 20.5f, yy); g.FillEllipse(b, xx - 2.7f, yy - 2.7f, 5.4f, 5.4f);
                            }
                            break;
                    }
            }
            finally { g.Restore(estado); }
        }

        static void Redondo(Graphics g, Pen p, float x, float y, float w, float h, float rad)
        {
            using (GraphicsPath gp = PrismaUi.RoundRect(new RectangleF(x, y, w, h), rad)) g.DrawPath(p, gp);
        }

        static void Estrella(Graphics g, Brush b, float cx, float cy, float r)
        {
            float m = r * 0.26f;
            g.FillPolygon(b, new[] { new PointF(cx, cy - r), new PointF(cx + m, cy - m), new PointF(cx + r, cy), new PointF(cx + m, cy + m),
                                     new PointF(cx, cy + r), new PointF(cx - m, cy + m), new PointF(cx - r, cy), new PointF(cx - m, cy - m) });
        }
    }
}
