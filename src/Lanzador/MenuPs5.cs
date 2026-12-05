// MenuPs5.cs - El menu de la PS5 a 4K nativo, como el HOME de la Switch 2 (19-11, el usuario: "he puesto ahora mi ps5 en la capturadora,
// en el menu haz que vaya nativamente sin smooth motion ni nada ... copia lo de switch 2 pero con ps5").
//
// Como se reconoce: la PS5 pone su hora arriba a la derecha (pantalla de inicio, centro de control encima de un juego, sus paneles de
// Descargas, Notificaciones...), en blanco sobre la parte de arriba oscurecida y sin nada a su derecha. Visto el 19-11 con la PS5 de
// verdad (copias de la tele 02:42-02:49: "2:42"... "2:49", a 3515-3665 x 85-150 de 3840x2160). Un juego no saca la hora del PC en ese
// sitio: la que lee el OCR tiene que ser la del PC (+-1 min, 12 o 24 h). Sin la hora pero con el menu a la vista antes, el texto de la
// pantalla (OCR) dice si sigue siendo la consola (Ajustes, la biblioteca, la tienda...).
//  - Menu visto en 2 capturas seguidas: a 4K nativo a 60 fps, sin Magpie, sin generacion y SIN Smooth Motion (Config.EngineSmoothMode da
//    0: si el motor lo llevaba se vuelve a abrir una sola vez, ya con lo del menu)
//  - 3 capturas seguidas sin el menu (un juego, negro de cargar): al juego, con los ajustes de toda la consola ("Consola" en
//    games\profiles.txt, lo cambiado con el mando se recuerda ahi); si el juego lleva Smooth Motion, el motor se abre una vez con el
//  - El menu de apagado de la PS5 (centro de control > apagado: "Entrar en modo de reposo", "Apagar la PS5"...), leido en el menu: si
//    sale "No Signal", reposo o apagado, se cierra la app enseguida (PowerMenuSeen). Si no se vio, "No Signal" como jugando: la espera de
//    la PS5 (EsperaSinSenalMinS, 8 s; al arrancar un juego con HDR o 120 Hz cambia de modo de video unos segundos) y se cierra
// Con consola=auto y otra consola puesta, la hora del menu de la PS5 es una pista a su favor (Consolas.VistoMenuPs5). C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleEnhancer
{
    // La hora del menu de la PS5, arriba a la derecha
    static class RelojPs5
    {
        // Donde va (fracciones de la imagen): la hora acaba en x 0,955 (alineada a la derecha) y ocupa y 0,040-0,070
        const double X0 = 0.865, X1 = 0.962, Y0 = 0.022, Y1 = 0.092;
        // A su derecha no hay nada (la Switch tiene ahi la bateria): x 0,965-0,995
        const double D0 = 0.966, D1 = 0.995;

        public static Rectangle Zona(int w, int h)
        {
            return Rectangle.FromLTRB((int)(w * X0), (int)(h * Y0), (int)Math.Ceiling(w * X1), (int)Math.Ceiling(h * Y1));
        }

        // Sin OCR: ¿puede haber ahi una hora clara sobre oscuro? (casi todas las capturas jugando se quedan aqui: 0,1 ms). Relativo al
        // contraste, no a un blanco fijo: sin tocar el mando la PS5 atenua la pantalla (19-11 03:00:23, antes de entrar en reposo por
        // inactividad: la captura del motor, en grises de la Y, fondo 17 y cifras 40; normal, fondo 5 y cifras 205)
        public static bool PuedeSer(Bitmap full, out string porque)
        {
            porque = null;
            int w = full.Width, h = full.Height;
            Rectangle z = Zona(w, h);
            Rectangle d = Rectangle.FromLTRB((int)(w * D0), z.Top, (int)(w * D1), z.Bottom);
            int[] hz = Histo(full, z), hd = Histo(full, d);
            int nz = Total(hz), nd = Total(hd);
            if (nz == 0 || nd == 0) { porque = "sin imagen"; return false; }
            int fondo = Pct(hz, 0.5), arriba = Pct(hz, 0.995), fondoD = Pct(hd, 0.5), arribaD = Pct(hd, 0.995);
            int salto = arriba - fondo;
            if (fondo > 80) { porque = "fondo claro (" + fondo + ")"; return false; }
            if (salto < 14) { porque = "sin texto (fondo " + fondo + ", lo mas claro " + arriba + ")"; return false; }
            // Lo que es texto: por encima de la mitad del salto. Una hora ocupa ~1-25 % de la zona
            int corte = fondo + salto / 2, texto = 0;
            for (int v = corte; v < 256; v++) texto += hz[v];
            double share = (double)texto / nz;
            if (share < 0.006 || share > 0.30) { porque = "texto " + PctTxt(share); return false; }
            // A la derecha, nada: fondo como el de la hora y sin nada que pase de un cuarto del salto
            if (Math.Abs(fondoD - fondo) > 10 || arribaD - fondoD > Math.Max(6, salto / 4))
            { porque = "algo a la derecha de la hora (" + fondoD + "-" + arribaD + ")"; return false; }
            return true;
        }

        static string PctTxt(double v) { return (v * 100).ToString("0.#", CultureInfo.InvariantCulture) + " %"; }

        static int Total(int[] hi) { int n = 0; foreach (int c in hi) n += c; return n; }

        static int Pct(int[] hi, double p)
        {
            int n = Total(hi), want = (int)Math.Ceiling(n * p), acc = 0;
            for (int v = 0; v < 256; v++) { acc += hi[v]; if (acc >= want) return v; }
            return 255;
        }

        static int[] Histo(Bitmap b, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, b.Width, b.Height));
            int[] c = new int[256];
            if (r.Width <= 0 || r.Height <= 0) return c;
            BitmapData d = b.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                byte[] row = new byte[r.Width * 4];
                for (int y = 0; y < r.Height; y++)
                {
                    Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row, 0, row.Length);
                    for (int x = 0; x < r.Width; x++)
                    {
                        int o = x * 4;
                        c[(row[o] * 29 + row[o + 1] * 150 + row[o + 2] * 77) >> 8]++;
                    }
                }
            }
            finally { b.UnlockBits(d); }
            return c;
        }

        // El OCR de la zona: primero tal cual, agrandada (cifras de ~40 px; en la captura ligera de 1280x720 tienen ~20); si eso no es una
        // hora, binarizada (LeerBinaria). Con la pantalla normal basta la primera; atenuada y con la captura del motor, la segunda
        public static string Leer(Bitmap full)
        {
            Rectangle z = Rectangle.Intersect(Zona(full.Width, full.Height), new Rectangle(0, 0, full.Width, full.Height));
            if (z.Width < 8 || z.Height < 8) return null;
            const int Alto = 110;
            int w = Math.Max(1, (int)Math.Round((double)z.Width * Alto / z.Height));
            string t;
            using (Bitmap s = new Bitmap(w, Alto, PixelFormat.Format32bppRgb))
            {
                using (Graphics g = Graphics.FromImage(s))
                using (ImageAttributes ia = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(full, new Rectangle(0, 0, w, Alto), z.X, z.Y, z.Width, z.Height, GraphicsUnit.Pixel, ia);
                }
                t = Ocr.Read(s);
            }
            int hh, mm;
            string hora;
            if (Hora(t, out hh, out mm, out hora, false)) return t;
            string t2 = LeerBinaria(full, z);
            if (Hora(t2, out hh, out mm, out hora, false)) return t2;
            // (1.0.12: solo si ninguna de las dos tiene una hora bien escrita, la que la tenga sin sus dos puntos; antes de eso una lectura
            // basura de la primera, "2541", desplazaba a la buena de la segunda: 3 fallos de consola=auto en la prueba)
            if (Hora(t, out hh, out mm, out hora, true)) return t;
            if (Hora(t2, out hh, out mm, out hora, true)) return t2;
            return string.IsNullOrEmpty(t) ? t2 : t;
        }

        static string LeerBinaria(Bitmap full, Rectangle z)
        {
            // 19-11 03:00: la captura ligera del motor (1 de cada 3 pixeles del 4K, en grises) deja la hora con trazos de 1 pixel y, con la
            // pantalla atenuada, fondo 17 y cifras 40 sobre una trama: el OCR no leia nada. Antes del OCR: texto = lo que pasa del 40 % del
            // salto entre el fondo y lo mas claro, engordado 1 pixel si la zona es pequeña, en negro sobre blanco y agrandado
            int zw = z.Width, zh = z.Height;
            int[] l = new int[zw * zh];
            int[] hi = new int[256];
            BitmapData d = full.LockBits(z, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                byte[] row = new byte[zw * 4];
                for (int y = 0; y < zh; y++)
                {
                    Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row, 0, row.Length);
                    for (int x = 0; x < zw; x++)
                    {
                        int o = x * 4, v = (row[o] * 29 + row[o + 1] * 150 + row[o + 2] * 77) >> 8;
                        l[y * zw + x] = v;
                        hi[v]++;
                    }
                }
            }
            finally { full.UnlockBits(d); }
            int fondo = Pct(hi, 0.5), arriba = Pct(hi, 0.995);
            if (arriba - fondo < 8) return "";
            int corte = fondo + Math.Max(4, (arriba - fondo) * 2 / 5);
            bool[] m = new bool[zw * zh];
            for (int i = 0; i < m.Length; i++) m[i] = l[i] >= corte;
            if (zh < 60) // (la ligera de 1280x720: ~50 px de alto, cifras de ~20 con trazos de 1-2)
            {
                bool[] g2 = new bool[m.Length];
                for (int y = 0; y < zh; y++)
                    for (int x = 0; x < zw; x++)
                        g2[y * zw + x] = m[y * zw + x] || (x + 1 < zw && m[y * zw + x + 1]) || (y + 1 < zh && m[(y + 1) * zw + x]) ||
                                         (x + 1 < zw && y + 1 < zh && m[(y + 1) * zw + x + 1]);
                m = g2;
            }
            int k = Math.Max(1, (int)Math.Round(120.0 / zh));
            using (Bitmap s0 = new Bitmap(zw, zh, PixelFormat.Format32bppRgb))
            {
                BitmapData sd = s0.LockBits(new Rectangle(0, 0, zw, zh), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    byte[] row = new byte[zw * 4];
                    for (int y = 0; y < zh; y++)
                    {
                        for (int x = 0; x < zw; x++)
                        {
                            byte v = m[y * zw + x] ? (byte)0 : (byte)255;
                            row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = v;
                            row[x * 4 + 3] = 255;
                        }
                        Marshal.Copy(row, 0, new IntPtr(sd.Scan0.ToInt64() + (long)y * sd.Stride), row.Length);
                    }
                }
                finally { s0.UnlockBits(sd); }
                using (Bitmap s = new Bitmap(zw * k, zh * k, PixelFormat.Format32bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(s))
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(s0, new Rectangle(0, 0, s.Width, s.Height), 0, 0, zw, zh, GraphicsUnit.Pixel, ia);
                    }
                    return Ocr.Read(s);
                }
            }
        }

        static readonly Regex HoraRx = new Regex(@"^(\d{1,2})[:.](\d{2})(am|pm)?$", RegexOptions.CultureInvariant);
        // (1.0.12) Una hora sin sus dos puntos: "1232" -> "12:32"; "12147" / "9147" -> "12:47" / "9:47" (los dos puntos leidos como 1 o 7).
        // Tambien para la Xbox y la Switch (DetectorMenu.HoraEnTexto)
        public static List<string> HoraVariantes(string s)
        {
            List<string> r = new List<string>();
            string suf = "";
            if (s.EndsWith("am") || s.EndsWith("pm")) { suf = s.Substring(s.Length - 2); s = s.Substring(0, s.Length - 2); }
            foreach (char ch in s) if (!char.IsDigit(ch)) return r;
            if (s.Length == 3 || s.Length == 4) r.Add(s.Substring(0, s.Length - 2) + ":" + s.Substring(s.Length - 2) + suf);
            if (s.Length == 4 || s.Length == 5) r.Add(s.Substring(0, s.Length - 3) + ":" + s.Substring(s.Length - 2) + suf);
            return r;
        }

        // ¿Lo leido es la hora del PC (ahora +-1 min; 24 h o 12 h, con o sin a. m. / p. m.)? hora = lo leido, limpio
        public static bool EsHora(string ocr, DateTime now, out string hora)
        {
            int hh, mm;
            if (!Hora(ocr, out hh, out mm, out hora)) return false;
            for (int d = -1; d <= 1; d++)
            {
                DateTime t = now.AddMinutes(d);
                if (t.Minute != mm) continue;
                int h12 = t.Hour % 12 == 0 ? 12 : t.Hour % 12;
                if (hh == t.Hour || hh == h12 || (hh == 0 && t.Hour == 0)) return true;
            }
            return false;
        }

        // 19-11 (DETECCION): ¿la hora del PC justo de este minuto? (con ella basta una captura para entrar en el menu: DetectorMenu)
        public static bool EsHoraExacta(string ocr, DateTime now)
        {
            int hh, mm;
            string hora;
            if (!Hora(ocr, out hh, out mm, out hora) || mm != now.Minute) return false;
            int h12 = now.Hour % 12 == 0 ? 12 : now.Hour % 12;
            return hh == now.Hour || hh == h12;
        }

        // ¿Lo leido es una hora (cualquiera)? Con lo que el OCR confunde con cifras. 20-11 (CONSOLA): en la pantalla de inicio de la PS5 el
        // avatar (y los iconos de ajustes y buscar) van pegados a la izquierda de la hora, dentro de la zona: el OCR los lee como una letra
        // ("O 14:42", "3C) 2:42") y no casaba (se tomaba por un juego y, con consola=auto, la hora la encontraba el lector de la Xbox). Si
        // lo de delante es corto (un icono, no texto), vale la ultima palabra
        static bool Hora(string ocr, out int hh, out int mm, out string hora) { return Hora(ocr, out hh, out mm, out hora, true); }
        static bool Hora(string ocr, out int hh, out int mm, out string hora, bool sinPuntos)
        {
            if (HoraSola(ocr, out hh, out mm, out hora, sinPuntos)) return true;
            string s = (ocr ?? "").Trim();
            int sp = s.LastIndexOfAny(new char[] { ' ', '\t', '\r', '\n' });
            if (sp <= 0 || s.Substring(0, sp).Trim().Length > 4) return false;
            return HoraSola(s.Substring(sp + 1), out hh, out mm, out hora, sinPuntos);
        }

        static bool HoraSola(string ocr, out int hh, out int mm, out string hora, bool sinPuntos)
        {
            hora = null; hh = mm = -1;
            if (string.IsNullOrEmpty(ocr)) return false;
            string s = ocr.ToLowerInvariant().Replace(" ", "").Replace("\r", "").Replace("\n", "").Replace("\t", "");
            s = s.Replace("a.m.", "am").Replace("p.m.", "pm").Replace("a.m", "am").Replace("p.m", "pm");
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool sufijo = (c == 'a' || c == 'p') && i + 1 < s.Length && s[i + 1] == 'm' && i + 2 == s.Length;
                if (sufijo) { sb.Append(s, i, 2); break; }
                // (lo que el OCR confunde con cifras en una hora)
                switch (c)
                {
                    case 'o': c = '0'; break;
                    case 'i': case 'l': case '|': case '!': c = '1'; break;
                    case 'z': c = '2'; break;
                    case 's': c = '5'; break;
                    case 'b': c = '8'; break;
                    case ';': case ',': c = ':'; break;
                }
                sb.Append(c);
            }
            s = sb.ToString();
            Match m = HoraRx.Match(s);
            // 21-11 (1.0.12, el usuario: "desde el menu de consola tambien deja abrir el menu de ajustes"): el OCR se come a veces los dos
            // puntos ("1232" a las 12:32) o los lee como una cifra ("12147" a las 12:47): no era la hora -> se tomaba el menu por un juego.
            // Solo cifras: con los dos puntos puestos antes de los minutos o en vez de la cifra que hay antes de ellos (EsHora / EsHoraExacta
            // lo comparan con la hora del PC, +-1 minuto: un numero cualquiera no casa)
            if (!m.Success && sinPuntos)
                foreach (string v in HoraVariantes(s))
                {
                    Match mv = HoraRx.Match(v);
                    if (mv.Success && int.Parse(mv.Groups[1].Value, CultureInfo.InvariantCulture) <= 23) { m = mv; break; }
                }
            if (!m.Success) return false;
            hh = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            mm = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (hh > 23 || mm > 59) return false;
            hora = m.Groups[1].Value + ":" + m.Groups[2].Value + (m.Groups[3].Success ? " " + m.Groups[3].Value : "");
            return true;
        }

        // Pantallas de la PS5 sin la hora (OCR de la imagen entera, en minusculas): frases que solo salen en ellas
        static readonly string[] Sistema = {
            "pantalla y vídeo", "pantalla y video", "usuarios y cuentas", "familia y controles parentales", "ahorro de energía",
            "biblioteca de juegos", "tu colección", "playstation store", "playstation plus", "game base", "lista de amigos",
            "descargas/copias", "centro de control", "datos guardados y ajustes de juegos", "juegos/aplicaciones guardados",
            "almacenamiento de la consola", "software del sistema", "accesibilidad", "entrar en modo de reposo", "apagar la ps5",
            "reiniciar la ps5", "elige un usuario", "pulsa el botón ps", "pulsa el boton ps", "screen and video", "users and accounts",
            "game library", "your collection", "control center", "enter rest mode", "turn off ps5", "restart ps5" };

        public static bool EsPantallaSistema(string ocr, out string frase)
        {
            frase = null;
            if (string.IsNullOrEmpty(ocr)) return false;
            string n = Regex.Replace(ocr.ToLowerInvariant().Replace('\r', ' ').Replace('\n', ' '), " +", " ");
            foreach (string t in Sistema) if (n.Contains(t)) { frase = t; return true; }
            return false;
        }

        // El menu de apagado de la PS5 (centro de control > apagado), por su texto
        // 21-11 (1.2.1): sin tildes (el OCR las pone o no) y sin el aviso de "Tu PS5 entrara en modo de reposo en 7 minutos debido a los ajustes
        // de ahorro de energia" (sale en el inicio minutos antes: no es apagarla ahora; con el tomado por el menu de apagado, un "No Signal"
        // de cambiar de modo de video al arrancar un juego en los 20 s siguientes cerraba la app y no salia nunca al juego hasta 4 s despues)
        static readonly Regex AvisoReposoRx = new Regex(@"(entrara en modo de reposo|will enter rest mode|enter rest mode) (en|in) \d+", RegexOptions.CultureInvariant);
        public static bool EsMenuApagado(string ocr, ConsolaPerfil c)
        {
            if (string.IsNullOrEmpty(ocr) || c.TextosApagado == null) return false;
            string n = AvisoReposoRx.Replace(DetectorMenu.Normal(ocr), " ");
            foreach (string t in c.TextosApagado) if (n.Contains(DetectorMenu.Normal(t))) return true;
            return false;
        }

        // ---- Prueba sin consola: --test-ps5=<carpeta de imagenes>;<informe> ----
        // Cada imagen como la captura ligera de la app (1280x720, 1 de cada 3 pixeles a 4K) y entera; la hora "del PC" sale del nombre
        // (fNNNN_HHmmss.jpg, el de grabar la tele) o de la fecha del archivo
        public static int Prueba(string arg)
        {
            string[] p = arg.Split(';');
            string dir = p[0], rep = p.Length > 1 ? p[1] : Path.Combine(dir, "prueba_ps5.txt");
            StringBuilder sb = new StringBuilder();
            int menus = 0, total = 0;
            List<string> files = new List<string>();
            foreach (string ext in new[] { "*.jpg", "*.png" }) files.AddRange(Directory.GetFiles(dir, ext));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string f in files)
            {
                DateTime now = File.GetLastWriteTime(f);
                string bn = Path.GetFileNameWithoutExtension(f);
                Match mt = Regex.Match(bn, @"_(\d{2})(\d{2})(\d{2})$");
                if (!mt.Success) mt = Regex.Match(bn, @"^\d{8}-(\d{2})(\d{2})(\d{2})"); // (games\diag_home: 20261116-110025-928_...)
                if (mt.Success)
                    now = now.Date.AddHours(int.Parse(mt.Groups[1].Value)).AddMinutes(int.Parse(mt.Groups[2].Value)).AddSeconds(int.Parse(mt.Groups[3].Value));
                using (Bitmap src = new Bitmap(f))
                using (Bitmap full = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(full)) g.DrawImage(src, 0, 0, src.Width, src.Height);
                    using (Bitmap light = Ligera(full))
                    {
                        string r1 = Una(light, now), r2 = Una(full, now), r3;
                        using (Bitmap gris = Gris(light)) r3 = Una(gris, now); // (la del motor: la Y, en grises)
                        bool menu = r1.StartsWith("MENU") && r3.StartsWith("MENU");
                        if (menu) menus++;
                        total++;
                        sb.Append(Path.GetFileName(f)).Append('\t').Append(now.ToString("HH:mm:ss")).Append("\tligera ").Append(r1).Append("\tgris ").Append(r3).Append("\tentera ").Append(r2).Append("\r\n");
                    }
                }
            }
            sb.Insert(0, "Menu de la PS5 (la hora arriba a la derecha): " + menus + " de " + total + " imagenes\r\n");
            File.WriteAllText(rep, sb.ToString(), new UTF8Encoding(false));
            return 0;
        }

        static string Una(Bitmap b, DateTime now)
        {
            string porque;
            if (!PuedeSer(b, out porque)) return "no (" + porque + ")";
            string txt = Leer(b), hora;
            bool ok = EsHora(txt, now, out hora);
            // (sin la hora de ahora: ¿seria una hora a otra? asi se ve el riesgo con imagenes de otro dia)
            bool otra = false;
            if (!ok) for (int m = 0; m < 24 * 60 && !otra; m++) { string h2; otra = EsHora(txt, now.Date.AddMinutes(m), out h2); }
            return (ok ? "MENU " : otra ? "no, pero es una hora " : "no ") + "(OCR \"" + (txt ?? "").Replace("\r", " ").Replace("\n", " ") + "\")";
        }

        // Como la del motor con la captura en yuy2: la Y en grises, en rango limitado (16-235)
        static Bitmap Gris(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            BitmapData s = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                byte[] row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(s.Scan0.ToInt64() + (long)y * s.Stride), row, 0, row.Length);
                    for (int x = 0; x < w; x++)
                    {
                        int o = x * 4, v = 16 + ((row[o] * 29 + row[o + 1] * 150 + row[o + 2] * 77) >> 8) * 219 / 255;
                        row[o] = row[o + 1] = row[o + 2] = (byte)v;
                    }
                    Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row.Length);
                }
            }
            finally { src.UnlockBits(s); b.UnlockBits(d); }
            return b;
        }

        // Como la captura ligera del script de mpv: 1 de cada N pixeles hasta ~1280 de ancho
        static Bitmap Ligera(Bitmap full)
        {
            int k = Math.Max(1, full.Width / 1280);
            int w = full.Width / k, h = full.Height / k;
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(full, new Rectangle(0, 0, w, h), 0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
            }
            return b;
        }
    }

    partial class TrayApp
    {
        int ps5MenuHits;                         // capturas seguidas con el menu de la consola (jugando; GrabTick: confirmar enseguida)
        int ps5OutHits;                          // en el menu: capturas seguidas sin el (juego)
        DateTime ps5TextoAt = DateTime.MinValue; // la ultima lectura de la pantalla entera en el menu (apagado, pantallas sin hora)
        readonly PistasMenu pistasMenu = new PistasMenu(); // consola=auto: las pistas de cada captura (20-11, CONSOLA; antes ps5PistaAt)
        DateTime ps5FalloLog = DateTime.MinValue;
        string ps5Hora;                          // la ultima hora leida (log)
        // 19-11 (DETECCION, src\DetectorMenu.cs): la decision menu <-> juego, con histeresis (con homeSync)
        readonly MaquinaMenu menuMaq = new MaquinaMenu();
        VistaMenu ps5UltimaVista = VistaMenu.Juego;
        DateTime ps5DecididoAt = DateTime.MinValue; // cuando se decidio el cambio (log: cuanto tarda en aplicarse)

        string MenuTexto { get { return Consolas.Actual.TieneHome ? "HOME" : "Menú"; } }

        // 20-11 (PS5JUEGO): reconocer CADA JUEGO de la consola (PS5, Xbox) por su nombre en el overlay y recordarle su perfil (src\JuegoConsola.cs)
        readonly ReconocedorJuego recoJuego = new ReconocedorJuego();
        DateTime ps5NombreAt = DateTime.MinValue; // ultima lectura del nombre del juego (cada ~0,8 s en el menu)
        string ps5JuegoLog;                       // ultimo juego reconocido que se escribio en el log
        string ps5LecturaLog;                     // ultima lectura del menu escrita en el log
        // 21-11 (PORTADA, src\JuegoConsola.cs PortadasConsola): tras salir del menu, la portada quieta del juego al arrancar
        DateTime ps5PortadaHasta = DateTime.MinValue;   // hasta cuando se busca (15 s tras salir del menu)
        double[] ps5PortadaPrev;                        // la captura anterior (para ver que esta quieta)
        DateTime ps5PortadaQuietaDesde = DateTime.MinValue;
        bool ps5PortadaFresco;                          // el juego se supo en esa visita al menu (se puede memorizar su portada)
        string ps5PortadaJuego;                         // perfil reconocido por su portada, a poner en MenuPs5Tick
        // 21-11 (quinta vuelta, ICONO): el icono del juego en foco en el inicio de la PS5 (JuegoConsola.IconoFoco), en esta visita al menu
        double[] ps5Foco;                               // el ultimo icono en foco visto
        DateTime ps5FocoAt = DateTime.MinValue;
        bool ps5FocoQuieto;                             // visto igual en dos lecturas seguidas (no a mitad de moverse)
        double[] ps5FocoPrev;
        // (1.2.1: cada lectura de la etiqueta con su icono, su hora y si el foco estaba quieto: JuegoConsola.FocoAlSalir elige el juego que
        // se arranca, su nombre entero y el icono de una captura con la etiqueta entera; antes el nombre mas leido y, a igualdad, el ultimo)
        readonly List<JuegoConsola.LecturaFoco> ps5Lecturas = new List<JuegoConsola.LecturaFoco>();
        bool ps5SalidaPorIcono;                         // la ultima salida al juego se decidio por el icono (manda sobre la portada)
        string ps5PrudenteDicho;                        // 1.2.1: la salida prudente ya dicha en el log (su porque)
        // 21-11 (VUELTA; el usuario: "arregla lo del caso que todavia puede fallar"): con un juego en marcha, en el inicio se mueve el foco
        // a OTRO juego y se vuelve al de antes con el boton PS (sin arrancar el del foco). El icono diria el otro. Entonces se sigue con
        // el que se jugaba y el del icono queda de CANDIDATO: solo si en los segundos siguientes se ve el arranque de un juego (la
        // pantalla negra lisa de cuando la PS5 cierra uno y abre otro, o la portada del candidato) se pasa a el. Volver al juego en
        // marcha es inmediato, sin negro: se queda el de antes
        string ps5Candidato;                            // perfil del icono, pendiente de ver el arranque
        string ps5JuegoAntesMenu;                       // el juego en marcha al abrir el menu
        // 21-11 (PORTADA RAPIDA; el usuario: "sigue fallando a veces"): la portada sale AL INSTANTE al pulsar Jugar (aun en el menu: captura
        // 03:12:13 con la de Rocket League, 3,4 s antes de que se reconociera). Una portada YA CONOCIDA se busca en cada captura (en el menu
        // y hasta 15 s despues) y con 2 capturas seguidas a menos de 7 (la misma: 0-5,1; otras: 14 o mas) decide el juego al momento, antes de
        // que se toque nada: manda sobre el icono y el nombre
        string ps5RapidaPrev;                           // portada de la captura anterior (para pedir 2 seguidas)
        string ps5PortadaVista;                         // portada conocida confirmada (en esta visita al menu o tras salir)
        DateTime ps5PortadaVistaAt = DateTime.MinValue;
        DateTime ps5SalidaAt = DateTime.MinValue;       // cuando se salio del menu al juego
        public const double PortadaSegura = 7.0;   // (la misma portada en el menu, a 4K y con el fundido, y despues: 0-5,1; otras pantallas: 14 o mas)

        void PortadaRapida(Bitmap full, DateTime now, ConsolaPerfil c, bool inMenu)
        {
            if (!RecoJuegosActivo(c)) return;
            if (!inMenu && (now - ps5SalidaAt).TotalSeconds > 15 && !VueltaVigilando) { ps5RapidaPrev = null; return; }
            double[] f = PortadasConsola.Firma(full);
            if (!PortadasConsola.ConDibujo(f)) { ps5RapidaPrev = null; return; }
            double d;
            string p = PortadasConsola.Busca(f, out d);
            if (p == null || d >= PortadaSegura) { ps5RapidaPrev = null; return; }
            if (ps5RapidaPrev != p) { ps5RapidaPrev = p; return; }
            string otro; bool mentira;
            lock (homeSync) mentira = EtiquetaDiceOtro(p, ps5Lecturas.Count > 0 ? ps5Lecturas : ps5UltimaVisita, now, 12, out otro);
            if (mentira)
            {
                // la etiqueta del menu manda: esa portada esta mal guardada y se olvida (se volvera a memorizar bien)
                List<string> fuera = PortadasConsola.QuitaParecidas(f);
                Log.Write("Portada de \"" + p + "\" en pantalla, pero el menu decia \"" + otro + "\": estaba mal guardada y se olvida (" + fuera.Count + ")");
                ps5RapidaPrev = null; ps5PortadaVista = null;
                return;
            }
            if (ps5PortadaVista != p) Log.Write("Portada de \"" + p + "\" en pantalla (distancia " + d.ToString("0.0", CultureInfo.InvariantCulture) + (inMenu ? ", aun en el menu: se arranca ese juego" : "") + ")");
            ps5PortadaVista = p;
            ps5PortadaVistaAt = now;
            // (29-11, el usuario: "detecto Bloodborne como GTA 6") 03:13:56 portada de Bloodborne dentro de la Store y 03:14:30 la vuelta
            // pendiente de la Store comparo una imagen en negro con la de GTA de antes del menu: la portada de otro juego acaba la app de
            // la consola (se ha pulsado Jugar) y la vuelta pendiente ya no vale
            if (inMenu && ps5AppSistema != null && (ps5AppVuelta == null || !GameProfiles.SameGame(ps5AppVuelta, p)))
            {
                Log.Write("Desde \"" + ps5AppSistema + "\": portada de \"" + p + "\": se arranca ese juego (la vuelta a \"" + (ps5AppVuelta ?? "ninguno") + "\" ya no vale)");
                ps5AppSistema = null; ps5AppVuelta = null;
            }
            if (inMenu) return;   // (al salir del menu, MenuPs5Salir la usa)
            // 1.2.2: con la comprobacion de la salida pendiente, la portada conocida la decide (VueltaOArranque)
            if (VueltaVigilando) { VueltaObserva(now, f, false, false, p); return; }   // (1.2.4: y con el del foco provisional)
            ps5PortadaHasta = DateTime.MinValue;   // (ya se sabe: la lenta no hace falta)
            string cur;
            lock (profileSync) cur = curGame;
            if (cur == p || (cur != null && GameProfiles.SameGame(cur, p))) { ps5Candidato = null; return; }
            Log.Write("Portada del juego: \"" + p + "\" al momento: se pone ese juego y sus ajustes (antes \"" + (cur ?? "ninguno") + "\")");
            ps5Candidato = null;
            ps5SalidaPorIcono = true;
            lock (homeSync) { recoJuego.Pon(JuegoConsola.SinTag(p)); ps5PortadaJuego = p; }
        }
        double[] ps5FirmaJuego;                         // la imagen del juego (16x9) de la ultima captura fuera del menu
        double[] ps5FirmaAntesMenu;                     // la de justo antes de abrir el menu (volver al juego = parecida)
        public const double MismaEscena = 18.0;         // por debajo: la misma escena que antes del menu

        // 1.2.05 (el usuario: "me meto al gta despues del rocket y pone que me he metido al rocket al darle a los ajustes"): 17:38:07 se
        // cambio a 1440p/120 y el cambio de motor (sin telon, ~6 s con lsReady=false) dejo la app SIN capturas: justo entonces se abrio el
        // menu de la PS5 y se arranco GTA VI, y la app siguio con Rocket League. Ahora, con el relevo en curso, se sigue capturando SOLO para
        // el menu (AnalyzeGrab -> MenuPs5Captura) y una visita al menu que no se pudo atender (VISITA CIEGA) se resuelve al volver la imagen
        // del juego como la salida del menu: el icono en foco, de candidato hasta ver el arranque (negro, sin señal o su portada)
        DateTime ps5CiegoDesde = DateTime.MinValue;    // menu visto sin poder entrar en el (cambio de motor / captura en curso)
        DateTime ps5CiegoUltimo = DateTime.MinValue;   // la ultima captura del menu en esa visita
        // 2.2.4 (VISITA RAPIDA): el menu visto jugando sin entrar en el; la ultima captura con el menu y desde cuando ya no se ve
        DateTime ps5VistazoUltimo = DateTime.MinValue;
        DateTime ps5VistazoFin = DateTime.MinValue;
        const double VistazoFinS = 1.5;
        // 2.2.4 (VISITA CON HUECO; log 05-12 11:39:44-11:39:50: la etiqueta de Rocket League leida al abrir el menu, luego 2,5 s sin
        // capturas -el motor parado al pasar al menu a 4K- y en ese hueco se eligio y arranco GTA VI; la salida siguio con Rocket League
        // "por su nombre en el menu"). Tras un hueco sin capturas de HuecoMenuS despues de la ultima etiqueta leida, esa etiqueta ya no dice
        // que juego queda en foco: la salida se comprueba como sin foco y a ciegas (VueltaOArranque.Ciega)
        DateTime ps5CapturaAt = DateTime.MinValue;     // la ultima captura mirada (MenuPs5Captura)
        DateTime ps5EtiquetaAt = DateTime.MinValue;    // la ultima etiqueta del juego en foco leida en esta visita
        bool ps5HuecoTrasEtiqueta;
        const double HuecoMenuS = 1.2;
        bool vueltaCiega;                              // (para VueltaEmpieza: la comprobacion que crea, a ciegas)
        bool vueltaFocoDudoso;                         // (2.2.19: y con el foco en el juego en marcha, VueltaOArranque.FocoDudoso)
        double[] ps5FirmaAntesCiego;                   // la imagen del juego de antes de esa visita
        // 1.2.05: al abrir el menu desde un juego, la PS5 pone en foco el juego EN MARCHA (17:37:40 y 17:38:31: GTA VI, el primero leido).
        // Si no es el que cree la app (se arranco otro sin que lo viera), ese manda como "el juego de antes del menu". 1.2.3 (JUEGO): el
        // primer foco de la visita lo lleva FocoVisita (src\JuegoEnMarcha.cs: ps5Visita, PerfilDeFoco, PrimerFocoComoEnMarcha)
        DateTime ps5PrimerMenuAt = DateTime.MinValue;  // la primera captura del menu en esta visita (jugando)

        // (lo que deja a MenuPs5Tick sin entrar en el menu un buen rato; homeBusy no: es la propia entrada/salida del menu)
        bool Ps5AppOcupada { get { return relevo != null || passesBusy || relaunchSize != null || relaunchEngine; } }

        // 1.2.1: lo que se sabe del foco al salir del menu, copiado con homeSync (la decision, que lee y escribe ficheros, va fuera de el)
        sealed class FotoFoco
        {
            public double[] Ultimo;                      // el ultimo icono en foco visto
            public DateTime At = DateTime.MinValue;
            public bool Quieto;
            public List<JuegoConsola.LecturaFoco> Lecturas;
        }

        // (1.3.13; "he pasado de GTA a otro juego y ha cargado el de GTA") las ultimas lecturas de la etiqueta del menu, para no creer a una
        // portada mal memorizada (log del usuario 15:06:24: la etiqueta decia "Bloodborne" y la "portada de GTA VI" era la de Bloodborne)
        List<JuegoConsola.LecturaFoco> ps5UltimaVisita = new List<JuegoConsola.LecturaFoco>();
        // ¿las 3 ultimas lecturas (de hace como mucho esos segundos) dicen todas el mismo juego y no es el de ese perfil?
        static bool EtiquetaDiceOtro(string perfil, List<JuegoConsola.LecturaFoco> l, DateTime now, double segundos, out string otro)
        {
            otro = null;
            if (perfil == null || l == null || l.Count < 3) return false;
            string n = JuegoConsola.SinTag(perfil), ultimo = l[l.Count - 1].Nombre;
            for (int i = l.Count - 1; i >= l.Count - 3; i--)
                if ((now - l[i].At).TotalSeconds > segundos || JuegoConsola.Relacionado(l[i].Nombre, n) || !JuegoConsola.Relacionado(l[i].Nombre, ultimo)) return false;
            otro = ultimo;
            return true;
        }

        // (con homeSync) la foto del foco y se olvida para la siguiente visita
        FotoFoco TomaFoco()
        {
            FotoFoco f = new FotoFoco();
            f.Ultimo = ps5Foco; f.At = ps5FocoAt; f.Quieto = ps5FocoQuieto;
            f.Lecturas = new List<JuegoConsola.LecturaFoco>(ps5Lecturas);
            ps5UltimaVisita = f.Lecturas;
            ps5Foco = ps5FocoPrev = null; ps5FocoQuieto = false; ps5Lecturas.Clear();
            return f;
        }

        // VISITA CIEGA terminada (ya no se ve el menu y la app esta libre): como salir del menu con el icono en foco
        void SalidaCiega(DateTime now, ConsolaPerfil c) { SalidaCiega(now, c, false); }

        // rapida = 2.2.4 (VISITA RAPIDA): el menu visto sin llegar a entrar en el (la app libre), no mientras cambiaba de motor
        void SalidaCiega(DateTime now, ConsolaPerfil c, bool rapida)
        {
            double s = (ps5CiegoUltimo - ps5CiegoDesde).TotalSeconds;
            DateTime ps5CiegoPrimera = ps5CiegoDesde;
            ps5CiegoDesde = DateTime.MinValue;
            if (!RecoJuegosActivo(c)) return;
            string info, pi, cur;
            FotoFoco foto;
            lock (homeSync)
            {
                foto = TomaFoco();
                ps5PrimerMenuAt = DateTime.MinValue;
            }
            ps5Visita.Reinicia();
            pi = PerfilPorIcono(c, now, DateTime.MinValue, foto, out info, 30);
            lock (profileSync) cur = curGame;
            string vis = "Menu de la consola visto " + s.ToString("0.0", CultureInfo.InvariantCulture) +
                         (rapida ? " s sin llegar a entrar en el (visita rapida)" : " s mientras la app cambiaba de motor o de captura");
            if (pi == null) { Log.Write(vis + ": sin icono en foco fiable: sigue \"" + (cur ?? "ninguno") + "\""); return; }
            if (cur != null && (cur == pi || GameProfiles.SameGame(cur, pi))) { Log.Write(vis + ": en foco \"" + pi + "\", el mismo: sigue"); return; }
            if (JuegoConsola.EsAppSistema(pi)) { Log.Write(vis + ": en foco \"" + pi + "\" (app de la consola): sigue \"" + (cur ?? "ninguno") + "\""); return; }
            ps5JuegoAntesMenu = cur;
            // 1.2.2: la comprobacion de la salida (src\VueltaJuego.cs), con las imagenes del juego de antes de esa visita
            ps5AntesMenu = VueltaAntesDe(ps5CiegoPrimera);
            if (ps5AntesMenu.Count == 0 && ps5FirmaAntesCiego != null) ps5AntesMenu.Add(ps5FirmaAntesCiego);
            ps5FirmaAntesMenu = ps5AntesMenu.Count > 0 ? ps5AntesMenu[ps5AntesMenu.Count - 1] : null;
            ps5Candidato = pi;
            ps5Vuelta = new VueltaOArranque(cur, pi, ps5AntesMenu, now);
            ps5VueltaCambios = 0; ps5VueltaCopiaCand = null;
            ps5VueltaCopia = null;
            ps5ArranqueProbable = false;
            ps5SalidaAt = now;
            ps5SalidaPorIcono = false;
            lock (homeSync) { ps5PortadaHasta = now.AddSeconds(25); ps5PortadaPrev = null; ps5PortadaFresco = false; }
            Log.Write(vis + ": en foco \"" + pi + "\" (" + info + "), se jugaba \"" + (cur ?? "ninguno") +
                      "\": se pasa a el si se ve arrancar (negro, sin señal o su portada; " + VueltaOArranque.ObservarS.ToString("0", CultureInfo.InvariantCulture) + " s mirados)");
        }

        void PasaACandidato(string cand, string porque)
        {
            ps5Candidato = null;
            if (cand == ConsolaPerfil.NombrePerfilConsola)
            {
                // (1.3.13, JUEGO) se arranco otro juego sin ver cual (no se leyo el foco al salir del menu): mejor los ajustes generales de
                // la consola que los del juego de antes; la siguiente visita al menu (el juego en foco al abrirlo) dira cual es
                Log.Write("Arranque de otro juego visto (" + porque + "), sin saber cual: los ajustes generales de la consola (\"" + cand +
                          "\"), no los del juego de antes, hasta reconocerlo");
                lock (homeSync) { recoJuego.Reiniciar(); ps5PortadaJuego = cand; }
                ps5SalidaPorIcono = false;
                return;
            }
            Log.Write("Arranque de otro juego visto (" + porque + "): al juego del icono \"" + cand + "\"");
            lock (homeSync) { recoJuego.Pon(JuegoConsola.SinTag(cand)); ps5PortadaJuego = cand; }
            ps5SalidaPorIcono = true;
        }

        // (con homeSync) ic = el icono en foco de esta captura (JuegoConsola.IconoFoco, calculado antes, fuera del lock)
        void FocoObserva(double[] ic, DateTime now, string nombreFuerte)
        {
            if (ic == null) return;
            bool quieto = ps5FocoPrev != null && JuegoConsola.DistHuella(ps5FocoPrev, ic) < JuegoConsola.IconoQuieto;
            ps5FocoPrev = ic;
            if (ps5Foco == null || JuegoConsola.DistHuella(ps5Foco, ic) >= JuegoConsola.MismoIcono) ps5FocoQuieto = false; // otro juego en foco
            ps5Foco = ic;
            ps5FocoAt = now;
            if (quieto || !string.IsNullOrEmpty(nombreFuerte)) ps5FocoQuieto = true;   // (con la etiqueta legible el foco no se esta moviendo)
            if (!string.IsNullOrEmpty(nombreFuerte))
            {
                JuegoConsola.LecturaFoco lf = new JuegoConsola.LecturaFoco();
                lf.Nombre = nombreFuerte; lf.Icono = ic; lf.At = now; lf.Quieto = quieto;
                ps5Lecturas.Add(lf);
                if (ps5Lecturas.Count > 300) ps5Lecturas.RemoveRange(0, ps5Lecturas.Count - 300);   // (horas en el menu: las ultimas)
            }
        }

        static bool NombreProvisional(string perfil) { return JuegoConsola.Provisional(perfil); }

        // 1.2.1: ¿ese nombre es el de un perfil de esta consola que ya existe? (MejorNombre: desempate)
        static Func<string, bool> PerfilExiste(ConsolaPerfil c)
        {
            return delegate (string n) { return GameProfiles.ExisteNombre(JuegoConsola.NombrePerfil(c, n)); };
        }

        // Al salir del menu al juego: el perfil del icono en foco (el que se arranca). Conocido: ese, aunque el nombre no se leyera. Nuevo
        // (y quieto): con el nombre leido con el (o un perfil que ya hubiera con ese nombre); sin nombre, "PS5: Juego N" (se renombra
        // cuando se lea). null: sin icono fiable (se decide como antes: nombre, histeresis, portada)
        // 1.2.1: el juego, su nombre y su icono los elige JuegoConsola.FocoAlSalir (no gana una lectura a medias ni el icono del fundido de
        // arrancarlo); con el nombre leido entero, un perfil con el nombre a medias o provisional se renombra (MejorNombrePerfil). La edad del
        // foco se mide desde la primera captura sin el menu (primeraFuera), no desde la decision: salir tarda 1,2-2,9 s mas. Sin homeSync
        string PerfilPorIcono(ConsolaPerfil c, DateTime now, DateTime primeraFuera, FotoFoco f, out string info, double maxS)
        {
            info = null;
            if (f == null || f.Ultimo == null) return null;
            DateTime refT = primeraFuera != DateTime.MinValue && primeraFuera >= f.At && primeraFuera <= now ? primeraFuera : now;
            if ((refT - f.At).TotalSeconds > maxS) return null;
            int apoyo, enFoco;
            JuegoConsola.LecturaFoco foco = JuegoConsola.FocoAlSalir(f.Lecturas, PerfilExiste(c), out apoyo, out enFoco);
            string nombre = foco != null ? foco.Nombre : null;
            bool fiable = foco == null || foco.Fiable;
            double[] icono = foco != null && foco.Icono != null ? foco.Icono : f.Ultimo;
            double d;
            string p = IconosConsola.Busca(icono, out d);
            if (p == null && icono != f.Ultimo)
            {
                // (el de la ultima lectura, solo si es de un perfil del mismo nombre: puede ser el del fundido de arrancar)
                double d2;
                string p2 = IconosConsola.Busca(f.Ultimo, out d2);
                if (p2 != null && (nombre == null || JuegoConsola.Relacionado(JuegoConsola.SinTag(p2), nombre))) { p = p2; d = d2; }
            }
            string dd = d < 900 ? d.ToString("0.0", CultureInfo.InvariantCulture) : "-";
            string leido = nombre != null ? "; leido \"" + nombre + "\" (" + apoyo + " de " + enFoco + " lecturas del foco" + (fiable ? "" : ", icono sin confirmar") + ")" : "";
            // 1.2.1: el icono conocido es de OTRO juego que el leido (nombres sin relacion): si el icono es el del foco de antes (la etiqueta
            // nueva con el icono aun del juego anterior, Desfasada) o la lectura esta confirmada (el icono guardado era de un fundido), manda
            // el nombre; si no (una sola lectura, quiza con erratas), el icono como siempre
            if (p != null && JuegoConsola.NombreMandaSobreIcono(p, foco))
            {
                leido += "; el icono se parece al de \"" + p + "\" (distancia " + dd + ") pero se lee otro juego" +
                         (foco.Desfasada ? " con el icono aun del foco de antes" : "") + ": manda el nombre";
                p = null;
                d = 999;
                dd = "-";
            }
            if (p != null)
            {
                info = "por su icono, distancia " + dd + leido;
                string nuevo = MejorNombrePerfil(c, p, nombre, apoyo, f.Lecturas);
                if (nuevo != null) { info += "; antes se llamaba \"" + p + "\""; p = nuevo; }
                return p;
            }
            if (!f.Quieto) { info = "icono nuevo pero sin ver quieto (la mas parecida a " + dd + ")"; return null; }
            string perfil;
            if (nombre != null)
            {
                string np = JuegoConsola.NombrePerfil(c, nombre);
                GameProfile gp = GameProfiles.Find(np);
                perfil = gp != null ? gp.Name : np;
                // (1.2.1: el perfil de ese juego con el nombre a medias, "PS5: Rocket" con "Rocket League" leido: se renombra)
                string nuevo = gp != null ? MejorNombrePerfil(c, gp.Name, nombre, apoyo, f.Lecturas) : null;
                if (nuevo != null) { leido += "; antes se llamaba \"" + perfil + "\""; perfil = nuevo; }
            }
            else
            {
                // "PS5: Juego N" libre (ni perfil ni icono con ese nombre)
                perfil = null;
                for (int i = 1; perfil == null; i++)
                {
                    string q = JuegoConsola.NombrePerfil(c, "Juego " + i);
                    if (!IconosConsola.Tiene(q) && !GameProfiles.ExisteNombre(q)) perfil = q;
                }
            }
            // (1.2.1: solo un icono confirmado: el de una etiqueta a medio cambiar o fundiendose se quedaria como el de este juego y, al
            // guardarlo, quitaria el suyo al juego de antes si se parece)
            if (fiable) IconosConsola.Guarda(perfil, icono);
            info = (fiable ? "icono nuevo memorizado" : "icono sin confirmar, no se memoriza") + " (la mas parecida a " + dd + ")" +
                   (nombre == null ? ", sin nombre leido aun" : leido);
            return perfil;
        }

        // 1.2.1: si el nombre leido es mejor que el del perfil (JuegoConsola.MejorNombreQue: provisional, a medias o con erratas), el perfil
        // pasa a llamarse asi, con sus iconos y portadas, el juego en marcha y last_game.txt. El nombre nuevo, o null si no se cambia
        string MejorNombrePerfil(ConsolaPerfil c, string viejo, string nombre, int apoyo, List<JuegoConsola.LecturaFoco> lecturas)
        {
            if (string.IsNullOrEmpty(nombre) || string.IsNullOrEmpty(viejo) || JuegoConsola.TagConsola(viejo) == null) return null;
            string kv = GameNames.Key(JuegoConsola.SinTag(viejo));
            bool viejoLeido = false;
            if (lecturas != null) foreach (JuegoConsola.LecturaFoco x in lecturas) if (GameNames.Key(x.Nombre) == kv) { viejoLeido = true; break; }
            if (!JuegoConsola.MejorNombreQue(viejo, nombre, apoyo, viejoLeido)) return null;
            string nuevo = JuegoConsola.NombrePerfil(c, nombre);
            string porque = JuegoConsola.Provisional(viejo) ? "era provisional" : JuegoConsola.Parcial(JuegoConsola.SinTag(viejo), nombre) ?
                            "era una lectura a medias" : "era una lectura con erratas (" + apoyo + " lecturas del nombre nuevo)";
            if (!GameProfiles.Renombra(viejo, nuevo))
            {
                Log.Write("Perfil \"" + viejo + "\": leido \"" + nombre + "\" (" + porque + "), pero ya hay un perfil \"" + nuevo + "\" o no se ha podido cambiar: se deja");
                return null;
            }
            IconosConsola.Renombra(viejo, nuevo);
            PortadasConsola.Renombra(viejo, nuevo);
            lock (profileSync) { if (curGame == viejo) curGame = nuevo; }
            try { if (LoadText(Paths.LastGameFile) == viejo) SaveText(Paths.LastGameFile, nuevo); } catch { }
            if (ps5JuegoAntesMenu == viejo) ps5JuegoAntesMenu = nuevo;
            Log.Write("Perfil \"" + viejo + "\" -> \"" + nuevo + "\" (el nombre de la etiqueta leido entero; el de antes " + porque + ")");
            return nuevo;
        }

        DateTime ps5PortadaNoLog = DateTime.MinValue;

        void PortadaObserva(Bitmap full, DateTime now, ConsolaPerfil c)
        {
            if (now > ps5PortadaHasta || !RecoJuegosActivo(c)) return;
            // 1.2.2: con la comprobacion de la salida pendiente (el de antes o el del foco) lo quieto lo mira ella (VueltaOArranque: la
            // portada nueva solo se memoriza si se ve arrancar el juego)
            if (VueltaVigilando || ps5PortadaJuego != null) { ps5PortadaPrev = null; ps5PortadaQuietaDesde = DateTime.MinValue; return; }
            double[] f = PortadasConsola.Firma(full);
            if (!PortadasConsola.ConDibujo(f)) { ps5PortadaPrev = null; ps5PortadaQuietaDesde = DateTime.MinValue; return; }
            if (ps5PortadaPrev == null || PortadasConsola.Dist(ps5PortadaPrev, f) > PortadasConsola.Quieta)
            {
                ps5PortadaPrev = f;
                ps5PortadaQuietaDesde = now;
                return;
            }
            if ((now - ps5PortadaQuietaDesde).TotalSeconds < 1.2) return;   // quieta 1,2 s o mas: la portada
            // 1.0.12: una pantalla de la consola quieta (la Store, PS Plus, ajustes: el 21-11 13:06 una pagina de la Store quedo como la
            // "portada" de "PS5: STANDARD" y otra como la de Rocket League) no es una portada: se sigue mirando
            {
                string frase;
                if (DetectorMenu.EsPantallaConsolaImagen(full, c, out frase))
                {
                    ps5PortadaPrev = null; ps5PortadaQuietaDesde = DateTime.MinValue;
                    if ((now - ps5PortadaNoLog).TotalSeconds > 10) { ps5PortadaNoLog = now; Log.Write("Portada del juego: lo quieto es una pantalla de la consola (\"" + frase + "\"): no es una portada"); }
                    return;
                }
            }
            ps5PortadaHasta = DateTime.MinValue;                            // (una por arranque)
            ps5PortadaPrev = null;
            double dist;
            string visto = PortadasConsola.Busca(f, out dist);
            string cur;
            lock (profileSync) cur = curGame;
            string dd = dist < 900 ? dist.ToString("0.0", CultureInfo.InvariantCulture) : "-";
            if (visto != null)
            {
                if (cur != null && (cur == visto || GameProfiles.SameGame(cur, visto)))
                { Log.Write("Portada del juego: \"" + visto + "\" (distancia " + dd + "): ya era ese"); return; }
                // (1.2.2: solo si se arranco un juego: al volver al que estaba en marcha lo quieto es una imagen suya, no su portada)
                string diceOtro;
                if (ps5SalidaPorIcono && ps5ArranqueProbable && cur != null && JuegoConsola.TagConsola(cur) != null && !EtiquetaDiceOtro(cur, ps5UltimaVisita, now, 60, out diceOtro))
                {
                    // El icono manda: esa portada estaba mal asociada (se arranco otro juego con el nombre viejo): pasa a este
                    PortadasConsola.Guarda(cur, f);
                    Log.Write("Portada del juego: estaba con \"" + visto + "\" pero el icono dice \"" + cur + "\": manda el icono, la portada pasa a ese");
                    return;
                }
                Log.Write("Portada del juego: \"" + visto + "\" (distancia " + dd + "): se pone ese juego y sus ajustes (antes \"" + (cur ?? "ninguno") + "\")");
                lock (homeSync) { recoJuego.Pon(JuegoConsola.SinTag(visto)); ps5PortadaJuego = visto; }
                return;
            }
            // 1.2.2: solo si se arranco un juego (no la vuelta al que estaba en marcha: 22-11 04:04:08 se memorizo como "portada" de
            // Bloodborne una imagen quieta del juego al volver a el) y su nombre se supo (el icono en foco o la etiqueta del menu)
            // (1.3.13) y solo si en esa visita al menu se leyo de verdad su nombre (una pantalla de inicio de sesion o la portada de otro juego
            // se memorizaban con el que estaba puesto)
            string dice;
            if (cur != null && ps5ArranqueProbable && (ps5SalidaPorIcono || ps5PortadaFresco) && JuegoConsola.TagConsola(cur) != null &&
                ps5UltimaVisita.Exists(delegate (JuegoConsola.LecturaFoco r) { return JuegoConsola.Relacionado(r.Nombre, JuegoConsola.SinTag(cur)); }) && !EtiquetaDiceOtro(cur, ps5UltimaVisita, now, 60, out dice))
            {
                PortadasConsola.Guarda(cur, f);
                string png = GuardarDiagPs5(full, null);
                Log.Write("Portada del juego: nueva, memorizada para \"" + cur + "\" (la mas parecida a " + dd + ")" + (png != null ? " -> " + png : ""));
                return;
            }
            Log.Write("Portada del juego: no es ninguna conocida (la mas parecida a " + dd + ")" +
                      (!ps5ArranqueProbable ? " y no se arranco ningun juego (vuelta al que estaba en marcha): no es una portada" : " y el juego no se leyo en el menu: no se memoriza"));
        }

        // ¿Reconocer los juegos uno a uno con esta consola? (clave del ini ps5_reconocer_juegos / xbox_reconocer_juegos)
        // 23-11 (SWITCH2): mientras la imagen apunte a otra consola (Consolas.ApuntaAOtra: el HOME de la Switch 2, "Nintendo Switch 2" en
        // pantalla...), nada de reconocer juegos de la puesta: 18:10:20 la portada de "PS5: Grand Theft Auto VI" caso con el HOME de la
        // Switch 2 y se iba a arrancar ese juego
        DateTime recoOtraLog = DateTime.MinValue;
        bool RecoJuegosActivo(ConsolaPerfil c)
        {
            if (!JuegoConsola.Activo(c, cfg)) return false;
            // (23-11, SWITCH2: y la puesta confirmada por la imagen en esta sesion -no solo la ultima vista de console.txt-: Consolas.PuedeCrearJuegos)
            string porque;
            if (Consolas.PuedeCrearJuegos(out porque)) return true;
            DateTime now = DateTime.Now;
            if ((now - recoOtraLog).TotalSeconds >= 30 || now < recoOtraLog)
            {
                recoOtraLog = now;
                Log.Write("Consola: " + porque + ": nada de portadas, iconos ni nombres de juegos de la " + c.Corto + " hasta que se aclare");
            }
            return false;
        }

        // 1.2.1 (SALIDA PRUDENTE): hasta cuando, tras el menu de apagado de la consola (lo de despues es la consola apagandose)
        DateTime PrudenteTrasApagado()
        {
            DateTime pm = powerMenuAt;
            return pm == DateTime.MinValue ? DateTime.MinValue : pm.AddSeconds(PowerMenuSecs);
        }

        static string PctClaros(LecturaMenu l) { return (l.Claros * 100).ToString("0.#", CultureInfo.InvariantCulture) + " %"; }

        int ps5DiagsSesion;
        int ps5DiagsSalida;             // 1.2.0: capturas guardadas al salir del menu (como mucho 3 por sesion)
        static readonly object diagSync = new object();
        static readonly HashSet<string> diagPendientes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // La captura en la que no se leyo la hora (games\debug\ps5, las 8 mas nuevas), para ajustar el lector
        // 21-11 (1.2.1, revision 1.2.03: "captura PS5 en homeSync"): la de la salida del menu se guardaba con homeSync cogido (PNG de 1280x720,
        // ~100-200 ms) y las demas en el hilo de la captura: la entrada en el juego esperaba a que acabara (los "184-305 ms tras decidirlo" del
        // log). Ahora se copia la imagen (~2 ms) y el PNG se escribe en segundo plano; el nombre se sabe ya (para el log). Dos en el mismo
        // segundo ya no se pisan (la segunda lleva "-2")
        internal static string GuardarDiagPs5(Bitmap full, string ocr)
        {
            try
            {
                string dir = Path.Combine(Paths.Datos, @"games\debug\ps5");
                Directory.CreateDirectory(dir);
                string sello = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), tam = "_" + full.Width + "x" + full.Height + ".png";
                string f = null;
                lock (diagSync)
                {
                    for (int n = 1; f == null; n++)
                    {
                        string q = Path.Combine(dir, sello + (n > 1 ? "-" + n : "") + tam);
                        if (!diagPendientes.Contains(q) && (n > 9 || !File.Exists(q))) f = q;
                    }
                    diagPendientes.Add(f);
                }
                Bitmap copia = CopiaProfunda(full);
                string destino = f;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (copia) copia.Save(destino, ImageFormat.Png);
                        FileInfo[] all = new DirectoryInfo(dir).GetFiles("*.png");
                        Array.Sort(all, delegate (FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                        for (int i = 8; i < all.Length; i++) { try { all[i].Delete(); } catch { } }
                    }
                    catch (Exception ex) { Log.Error("Menu de la PS5: guardando la captura", ex); }
                    finally { lock (diagSync) diagPendientes.Remove(destino); }
                });
                return f;
            }
            catch (Exception ex) { Log.Error("Menu de la PS5: guardando la captura", ex); return null; }
        }

        // (1.2.1) una copia de verdad de los pixeles (~2 ms a 1280x720; Bitmap.Clone de GDI+ la deja compartida hasta que se escribe y el
        // original se libera al acabar la captura): la guarda otro hilo
        static Bitmap CopiaProfunda(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            Bitmap c = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            Rectangle r = new Rectangle(0, 0, w, h);
            BitmapData s = src.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            BitmapData d = c.LockBits(r, ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                byte[] row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(s.Scan0.ToInt64() + (long)y * s.Stride), row, 0, row.Length);
                    Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row.Length);
                }
            }
            finally { src.UnlockBits(s); c.UnlockBits(d); }
            return c;
        }

        // AnalyzeGrab, con una consola con menu propio (la PS5; la Xbox SIN PROBAR): ¿es su menu? Clasifica la captura (DetectorMenu) y
        // decide con histeresis (MaquinaMenu); MenuPs5Tick hace el cambio (AnalyzeGrab lo llama enseguida, sin esperar al HomeTick)
        void MenuPs5Captura(Bitmap full, Bitmap small, bool noSignal)
        {
            DateTime now = DateTime.Now;
            // 1.2.3 (JUEGO): pasando al menu (StartHomeSwitch hacia el, CapturaEntrandoMenu) ya cuenta como en el menu: ni visita ciega ni
            // otra entrada (antes no se capturaba nada en ese rato)
            bool inMenu = InHome || (homeBusy && homeSwitchToHome);
            // 2.2.4 (VISITA CON HUECO): un hueco sin capturas despues de leer la etiqueta del juego en foco, con la visita en marcha
            if (ps5CapturaAt != DateTime.MinValue && ps5EtiquetaAt != DateTime.MinValue && !ps5HuecoTrasEtiqueta &&
                (inMenu || ps5PrimerMenuAt != DateTime.MinValue) && (now - ps5CapturaAt).TotalSeconds >= HuecoMenuS)
            {
                ps5HuecoTrasEtiqueta = true;
                Log.Write("Menu de la consola: " + (now - ps5CapturaAt).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) +
                          " s sin capturas tras leer el juego en foco: lo leido antes ya no dice que juego queda en foco (se comprueba al salir)");
            }
            ps5CapturaAt = now;
            ConsolaPerfil c = Consolas.Actual;
            bool ocupada = Ps5AppOcupada;
            if (inMenu) ps5CiegoDesde = DateTime.MinValue;   // (se entro en el menu: la salida normal decide)
            // 1.2.05 (VISITA CIEGA): el menu ya no se ve (desde hace 0,6 s) y la app esta libre: que juego se arranco
            if (!inMenu && ps5CiegoDesde != DateTime.MinValue && !ocupada && (now - ps5CiegoUltimo).TotalSeconds >= 0.6)
            {
                int dec; lock (homeSync) dec = menuMaq.Decision;
                if (dec <= 0) SalidaCiega(now, c);
            }
            // 2.2.4 (VISITA RAPIDA): el menu visto sin entrar en el, con un juego en foco, y ya no se ve desde hace VistazoFinS
            if (inMenu || ps5CiegoDesde != DateTime.MinValue) ps5VistazoFin = DateTime.MinValue;
            else if (ps5VistazoFin != DateTime.MinValue)
            {
                if (ps5VistazoUltimo > ps5VistazoFin) ps5VistazoFin = DateTime.MinValue;   // (el menu otra vez: sigue la visita)
                else if (!ocupada && (now - ps5VistazoUltimo).TotalSeconds >= VistazoFinS)
                {
                    ps5VistazoFin = DateTime.MinValue;
                    ps5CiegoDesde = ps5PrimerMenuAt != DateTime.MinValue ? ps5PrimerMenuAt : ps5VistazoUltimo;
                    ps5CiegoUltimo = ps5VistazoUltimo;
                    ps5FirmaAntesCiego = null;   // (las imagenes de antes de la visita: VueltaAntesDe)
                    SalidaCiega(now, c, true);
                }
            }
            double[] firmaPrevia = ps5FirmaJuego;
            if (!noSignal) PortadaRapida(full, now, c, inMenu);
            if (!noSignal && !inMenu)
            {
                PortadaObserva(full, now, c);
                if (ps5Candidato == null) ps5FirmaJuego = PortadasConsola.Firma(full); // (jugando: la imagen de ahora)
            }
            // (VUELTA) sin señal con la comprobacion de la salida pendiente: la PS5 cambia de modo de video al arrancar otro juego (volver al
            // de antes no). 1.2.2: VueltaOArranque (src\VueltaJuego.cs); en el menu, confirmando la salida, se apunta para ella
            if (noSignal && RecoJuegosActivo(c))
            {
                if (!inMenu) VueltaObserva(now, null, true, false, null);
                else VueltaCapturaEnMenu(now, null, null, true);
            }
            if (noSignal)
            {
                LecturaMenu ns = new LecturaMenu();
                ns.Vista = VistaMenu.SinSenal;
                lock (homeSync) { menuMaq.PrudenteHasta = PrudenteHastaAhora(); menuMaq.Observa(ns, now, inMenu); ps5MenuHits = menuMaq.Hits; ps5OutHits = menuMaq.Outs; }
                return;
            }
            // En el menu: la pantalla entera cada segundo aunque se vea la hora (el menu de apagado); sin la hora, siempre
            bool leer = inMenu && (now - ps5TextoAt).TotalSeconds >= 1.0;
            LecturaMenu l = DetectorMenu.Clasifica(full, now, c, inMenu, leer);
            // (23-11, SWITCH2: su menu de verdad confirma la puesta ya, antes de leer nada de esta captura; PistasMenu lo repite cada 5 s)
            if (l.Vista == VistaMenu.Menu && !Consolas.ConfirmadaPorImagen) Consolas.VistoMenuPropio(c, l.Hora);
            // 1.2.2: la Bienvenida / elegir usuario no es el menu de verdad (con la hora arriba contaba como el: sus particulas oscuras de
            // despues sacaban del menu al perfil de la consola, 22-11 04:07:32)
            if (inMenu) BienvenidaObserva(l, now);
            // 1.2.2: las imagenes del juego (para saber al volver del menu si es el mismo) y la comprobacion de la salida
            if (RecoJuegosActivo(c))
            {
                double[] fa = PortadasConsola.Firma(full);
                if (!inMenu)
                {
                    // (el menu a la vista otra vez no es prueba de nada: lo decide el juego en foco al abrirlo, MenuPs5Entrar)
                    if (l.Vista != VistaMenu.Menu && l.Vista != VistaMenu.MenuTexto) VueltaObserva(now, fa, false, l.Tenue, null);
                    if (l.Vista == VistaMenu.Juego) VueltaRecuerda(now, fa);
                }
                else VueltaCapturaEnMenu(now, fa, l, false);
            }
            if (!inMenu)
            {
                if (l.Vista == VistaMenu.Menu)
                {
                    if (ps5PrimerMenuAt == DateTime.MinValue)
                    {
                        ps5PrimerMenuAt = now;
                        // (1.3.11: cada visita al menu reconoce desde cero: antes seguia el juego leido en la visita anterior, o en otra consola)
                        if (SeguimientoConfig.Activo) lock (homeSync) recoJuego.Reiniciar();
                    }
                    ps5VistazoUltimo = now;
                    if (!ocupada) ps5Visita.Empieza(now);   // (1.2.3: el primer juego en foco de esta visita, src\JuegoEnMarcha.cs)
                    if (ocupada && RecoJuegosActivo(c))
                    {
                        if (ps5CiegoDesde == DateTime.MinValue)
                        {
                            ps5CiegoDesde = now;
                            ps5FirmaAntesCiego = firmaPrevia;
                            Log.Write("Menu de la consola visto mientras la app cambia de motor o de captura: se mira que juego queda en foco");
                        }
                        ps5CiegoUltimo = now;
                    }
                }
                else if ((l.Vista == VistaMenu.Juego || l.Vista == VistaMenu.Plana) && ps5CiegoDesde == DateTime.MinValue)
                {
                    // 2.2.4 (VISITA RAPIDA; el usuario: "he cambiado rapidamente de un juego de PS5 a otro y se seguia pensando que estaba en el
                    // primero"): el menu visto sin llegar a entrar en el (un vistazo de pocos segundos) con la etiqueta de un juego en foco: como
                    // la visita ciega (SalidaCiega): si el juego en foco no es el de ahora, se pasa a el si se ve arrancar (negro, sin señal, su
                    // portada o una imagen distinta de la de antes); si vuelve la imagen de antes, sigue el de ahora
                    // (se decide con el menu sin verse VistazoFinS: una captura suelta del inicio leida como juego no acaba la visita)
                    bool hayFoco;
                    lock (homeSync) hayFoco = ps5PrimerMenuAt != DateTime.MinValue && (ps5Foco != null || ps5Lecturas.Count > 0);
                    if (hayFoco && !ocupada && RecoJuegosActivo(c))
                    {
                        if (ps5VistazoFin == DateTime.MinValue) ps5VistazoFin = now;
                    }
                    else if (l.Vista == VistaMenu.Juego)
                    {
                        ps5VistazoFin = DateTime.MinValue;
                        ps5EtiquetaAt = DateTime.MinValue; ps5HuecoTrasEtiqueta = false;
                        ps5PrimerMenuAt = DateTime.MinValue;
                        ps5Visita.Reinicia();
                    }
                }
            }
            if (l.Pantalla != null)
            {
                ps5TextoAt = now;
                if (inMenu && RecoJuegosActivo(c)) CierreObserva(l.Pantalla, now);   // (1.2.4: el aviso de cerrar el juego en marcha)
                Consolas.VistoTexto(l.Pantalla);
                if (RelojPs5.EsMenuApagado(l.Pantalla, c))
                    lock (homeSync) PowerMenuSeen(now, "el menu de apagado de la consola (\"" + ShortText(l.Pantalla) + "\")");
            }
            // Tras el menu de apagado (o el aviso de reposo), el negro es la consola apagandose: ni menu ni juego (no se abre Magpie para nada)
            if (l.Vista == VistaMenu.Plana && powerMenuAt != DateTime.MinValue && (now - powerMenuAt).TotalSeconds < PowerMenuSecs)
            {
                l.Vista = VistaMenu.Oscura;
                l.Porque += "; tras el menu de apagado";
            }
            // (en el menu sin la hora a la vista: las 3 primeras veces de la sesion, al log con la captura, para ajustar el lector)
            if (l.Vista != VistaMenu.Menu && inMenu && ps5DiagsSesion < 3 && l.Vista != VistaMenu.Plana)
            {
                ps5DiagsSesion++;
                string diag = GuardarDiagPs5(full, null);
                if (l.Vista == VistaMenu.Juego) l.Porque = (l.Porque != null ? l.Porque + "; " : "") + "media " + l.Media + ", " + PctClaros(l) + " clara";
                Log.Write("Menu de la consola: sin la hora arriba (" + (l.Porque ?? "?") + ", " + l.Vista + (l.Frase != null ? ": \"" + l.Frase + "\"" : "") +
                          (l.Estructura != null ? ", estructura: " + l.Estructura : "") +
                          ", captura de " + full.Width + "x" + full.Height + ", " + l.Ms.ToString("0", CultureInfo.InvariantCulture) + " ms)" + (diag != null ? " -> " + diag : ""));
            }
            else if (l.Vista != VistaMenu.Menu && l.ParecioHora && l.Ocr != null && (now - ps5FalloLog).TotalSeconds >= 60)
            {
                ps5FalloLog = now;
                string diag = GuardarDiagPs5(full, l.Ocr);
                Log.Write("Menu de la consola: arriba parece texto, pero no es la hora del PC (OCR \"" + ShortText(l.Ocr) + "\", " +
                          now.ToString("HH:mm", CultureInfo.InvariantCulture) + ", captura de " + full.Width + "x" + full.Height + ")" +
                          (diag != null ? " -> " + diag : ""));
            }
            // Jugando, el menu visto: su miniatura (la imagen de mpv, sin Magpie) para comprobar la copia de la pantalla del telon congelado
            // (PutFrozenCurtain: sin ella pedia la imagen a mpv, 230-380 ms; con ella, la copia de la pantalla, ~125 ms)
            if (l.Vista == VistaMenu.Menu && !inMenu)
            {
                double lit;
                lastHomeThumb = HomeLabel.Thumb(small, out lit);
                lastHomeThumbAt = now;
            }
            // 20-11 (PS5JUEGO): en el menu / centro de control / conmutador (todos llevan la hora: VistaMenu.Menu) se lee el nombre del juego
            // en foco y se reconoce el juego (histeresis: se mantiene el ultimo si ahora no se lee). Cada ~0,8 s, solo si la clave del ini lo
            // enciende; si no se reconoce nada, al salir se usa el perfil unico de la consola ("Consola"), como hasta ahora
            // (1.2.3: buscando el primer juego en foco de la visita, en cada captura)
            bool etiquetaLeida = false;   // (2.2.4: la etiqueta del juego en foco en esta captura: el inicio de la consola, MaquinaMenu.InicioAhora)
            if (l.Vista == VistaMenu.Menu && RecoJuegosActivo(c) && (now - ps5NombreAt).TotalSeconds >= (FocoMenuPorLeer ? 0.15 : 0.35))
            {
                ps5NombreAt = now;
                try
                {
                    string crudo;
                    bool fuerte;
                    string nombre = JuegoConsola.LeeNombre(full, c, out crudo, out fuerte);
                    // (29-11: 03:13:32-36 la lista de amigos de la tarjeta del juego, "Un único jugador | Contint | Actividad | Ver detalles de |
                    // Amigos", daba "Ibra56bg", "Pablopikaza 57", "Buscar jugadores"... como juegos reconocidos: ahi una lectura suelta no es un juego)
                    if (!fuerte && nombre != null && PantallaAmigos(crudo)) nombre = null;
                    // 2.2.2 (log 05-12: "Bicnvonida", "Sc ha", "Nueva captura", "Avisas sabro propiedad intelectual", "BIDDdbornr:1V" leidos como
                    // el juego en foco): lo que seguro no es un juego no cuenta (las apps de la consola si: dicen que se abre una app)
                    if (nombre != null && !JuegoConsola.EsAppSistema(nombre) && JuegoConsola.LecturaBasura(nombre))
                    {
                        if (nombre != ps5BasuraLog) { ps5BasuraLog = nombre; Log.Write("Menu de la consola: \"" + nombre + "\" no es un juego (pantalla, aviso o basura del OCR): no cuenta"); }
                        nombre = null; fuerte = false;
                    }
                    if (fuerte && !string.IsNullOrEmpty(nombre)) { etiquetaLeida = true; ps5EtiquetaAt = now; ps5HuecoTrasEtiqueta = false; }
                    double[] huella = JuegoConsola.Huella(full);
                    string reco;
                    lock (homeSync) reco = recoJuego.Observa(nombre, fuerte, huella, now);
                    // 21-11 (quinta vuelta): en el inicio de la PS5, el icono del juego en foco (lo que manda al entrar)
                    // (el icono solo con la etiqueta del nombre legible en la misma captura: el menu quieto, no a mitad de una animacion)
                    // (1.2.1: el icono se calcula fuera de homeSync: con la Xbox busca la tarjeta en la imagen entera)
                    double[] icFoco = (c.Familia == "playstation" || c.Familia == "xbox") && fuerte ? JuegoConsola.IconoFoco(full, c) : null;
                    if (icFoco != null && JuegoConsola.PareceFundido(icFoco)) icFoco = null;   // (1.2.1: la pantalla fundiendose, no el icono)
                    if (icFoco != null)
                        lock (homeSync) FocoObserva(icFoco, now, nombre);
                    // 1.2.05: el primer juego en foco al abrir el menu desde un juego (el que esta en marcha), si se lee en 1,5 s. 1.2.3 (JUEGO,
                    // src\JuegoEnMarcha.cs): tambien despues (entrando en el menu y ya en el) si el icono en foco es el de las capturas del principio
                    FocoVisitaObserva(full, now, c, fuerte && !string.IsNullOrEmpty(nombre) ? nombre : null, icFoco, l.Hora == "pestañas");
                    // 21-11: cada lectura nueva al log (para ver que lee en el menu)
                    string lect = (nombre ?? "") + (fuerte ? "/f" : "");
                    if (nombre != null && lect != ps5LecturaLog)
                    {
                        ps5LecturaLog = lect;
                        Log.Write("Menu de la consola: leido \"" + nombre + "\"" + (fuerte ? " (la etiqueta del juego en foco: vale a la primera)" : " (suelto: hacen falta 2 lecturas)") +
                                  " (OCR \"" + ShortText(crudo) + "\")");
                    }
                    if (!string.IsNullOrEmpty(reco) && reco != ps5JuegoLog)
                    {
                        ps5JuegoLog = reco;
                        Log.Write("Juego de la " + c.Corto + " reconocido: \"" + reco + "\"" +
                                  (nombre != null ? " (OCR \"" + ShortText(crudo) + "\")" : " (por su huella)"));
                    }
                }
                catch (Exception ex) { Log.Error("Reconociendo el juego de la consola", ex); }
            }
            // Con consola=auto (cada 5 s): su menu visto refuerza la puesta (la PS5; con la Xbox, se mira si es la hora de la PS5 en su sitio);
            // sin el, los menus de las otras consolas (20-11, CONSOLA: PistasMenu, src\DetectorMenu.cs)
            if (!Consolas.Fija) MenuPs5Pista(full, false, l);
            // 1.0.12: dentro de una app de la consola (Remote Play, la galeria...): se acaba al volver a ver su menu (la hora / las pestañas
            // del inicio, o el centro de control); si la imagen es la del juego que se jugaba antes de abrir el menu, se ha vuelto a el
            // 1.0.12 (el usuario: "al entrar a una captura de pantalla sigue confundiendose"): una pantalla de una app de la consola (la galeria,
            // Remote Play, la Store...) dice en que app se esta, aunque no se viera abrirla (13:21: la app se abrio con la galeria ya delante y
            // una captura a pantalla completa, sin texto, se tomo por un juego)
            if (inMenu && l.Vista == VistaMenu.MenuTexto && l.Frase != null)
            {
                string a = JuegoConsola.AppDeFrase(l.Frase);
                if (a != null && a != ps5AppSistema)
                {
                    ps5AppSistema = a;
                    ps5AppVuelta = ps5JuegoAntesMenu != null && !JuegoConsola.EsAppSistema(ps5JuegoAntesMenu) ? ps5JuegoAntesMenu : null;
                    Log.Write("Menu de la consola: dentro de \"" + a + "\" (\"" + l.Frase + "\"): lo que se vea dentro no es un juego hasta volver a su menu");
                }
            }
            if (ps5AppSistema != null)
            {
                if (l.Vista == VistaMenu.Menu || (l.Vista == VistaMenu.MenuTexto && l.Frase == "centro de control"))
                {
                    Log.Write("De vuelta en el menu de la consola desde \"" + ps5AppSistema + "\"");
                    ps5AppSistema = null; ps5AppVuelta = null;
                }
                else if (inMenu && ps5AppVuelta != null && ps5FirmaAntesMenu != null && l.Vista == VistaMenu.Juego && !l.Tenue &&
                         PortadasConsola.ConDibujo(PortadasConsola.Firma(full)) &&
                         PortadasConsola.Dist(PortadasConsola.Firma(full), ps5FirmaAntesMenu) < MismaEscena)
                {
                    string vuelta = ps5AppVuelta;
                    Log.Write("Desde \"" + ps5AppSistema + "\": la imagen es la de \"" + vuelta + "\" de antes del menu: se ha vuelto a ese juego");
                    ps5AppSistema = null; ps5AppVuelta = null;
                    ps5VueltaForzada = vuelta;
                }
            }
            lock (homeSync)
            {
                VistaMenu antes = ps5UltimaVista;
                ps5UltimaVista = l.Vista;
                int d0 = menuMaq.Decision;
                menuMaq.PrudenteHasta = PrudenteHastaAhora();   // (1.2.2: o tras la Bienvenida, hasta ver el menu de verdad)
                menuMaq.Silencio = audioNow == "silent";
                // 2.2.4: el inicio de la PS5 (la etiqueta del juego en foco o sus pestañas) no es un menu rapido: se entra sin esperar 4-20 s
                // 2.2.8 (el usuario: "en xbox series haz lo mismo"): el Inicio de la Xbox con la tarjeta del juego en foco leida (EtiquetaXbox:
                // solo la tarjeta del Inicio da lectura fuerte; la guia, no) tambien
                menuMaq.InicioAhora = l.Vista == VistaMenu.Menu &&
                                      ((c.Familia == "playstation" && (etiquetaLeida || l.Hora == "pestañas")) || (c.Familia == "xbox" && etiquetaLeida));
                bool inicioAntes = menuMaq.InicioEnVisita;
                int d = menuMaq.Observa(l, now, inMenu);
                if (!inMenu && !inicioAntes && menuMaq.InicioEnVisita)
                    Log.Write("Menu de la consola: es el inicio (" + (etiquetaLeida ? "la etiqueta del juego en foco" : "sus pestañas") +
                              "), no un menu rapido encima del juego: se entra en el sin esperar");
                // 1.2.1 (SALIDA PRUDENTE, src\DetectorMenu.cs): sin el menu visto desde que se abrio la app o tras su menu de apagado, lo que
                // no es el menu solo saca con una imagen de juego clara y seguida (una vez por cada motivo, al log)
                if (!inMenu || !menuMaq.Prudente(now)) ps5PrudenteDicho = null;
                else if (d == 0 && l.Vista == VistaMenu.Juego)
                {
                    string pq = menuMaq.PorQuePrudente(now);
                    if (pq != ps5PrudenteDicho)
                    {
                        ps5PrudenteDicho = pq;
                        Log.Write("Menu de la consola: sin la hora y " + pq + ": salida prudente, solo saca del menu una imagen de juego clara y seguida " +
                                  menuMaq.PrudenteS.ToString("0.#", CultureInfo.InvariantCulture) + " s (esta: " + (l.Tenue ? "oscura" : "clara") + ", media " +
                                  l.Media + ", " + PctClaros(l) + " clara)");
                    }
                }
                if (l.Hora != null) ps5Hora = l.Hora;
                if (l.Vista == VistaMenu.Menu || l.Vista == VistaMenu.MenuTexto) homeSeen = now;
                if (!inMenu && l.Vista == VistaMenu.Menu && menuMaq.Hits == 1 && d == 0)
                {
                    Log.Write("Menu de la consola visto (la hora \"" + l.Hora + "\" arriba, la del PC, a un minuto): se confirma con otra captura");
                    AjustesQuitarYa("el menu de la consola a la vista", false);
                }
                if (inMenu && l.Vista == VistaMenu.MenuTexto && antes != VistaMenu.MenuTexto && l.Frase != null)
                    Log.Write("Menu de la consola: sin la hora, pero es una pantalla de la consola (\"" + l.Frase + "\"): se sigue a 4K nativo");
                if (inMenu && l.Vista == VistaMenu.Plana && antes != VistaMenu.Plana)
                    Log.Write("Menu de la consola: imagen en negro (" + l.Porque + "): ni menu ni juego; tras el menu, si sigue " +
                              menuMaq.NegroSalirS.ToString("0.#", CultureInfo.InvariantCulture) + " s, se arranca un juego");
                if (d != 0 && d0 == 0)
                {
                    ps5DecididoAt = now;
                    // 1.2.0: la captura que saca del menu, a games\debug (las 3 primeras de la sesion), para ver si era un juego de verdad
                    string diagSal = null;
                    if (d < 0 && l.Vista == VistaMenu.Juego && ps5DiagsSalida < 3) { ps5DiagsSalida++; diagSal = GuardarDiagPs5(full, null); }
                    Log.Write((d > 0 ? "Menu de la consola: decidido (" : "Fuera del menu de la consola: decidido (") + menuMaq.Porque + "; " +
                              (long)(now - menuMaq.PrimeraAt).TotalMilliseconds + " ms desde la primera captura, esta leida en " +
                              l.Ms.ToString("0", CultureInfo.InvariantCulture) + " ms" +
                              (d < 0 && l.Estructura != null ? "; no es una pantalla de Ajustes de la consola: " + l.Estructura : "") + ")" + (diagSal != null ? " -> " + diagSal : ""));
                }
                ps5MenuHits = menuMaq.Hits;
                ps5OutHits = menuMaq.Outs;
            }
        }

        // AnalyzeGrab, con otra consola puesta y consola=auto: ¿es el menu de la PS5 o de la Xbox? (cada 5 s; no en el HOME de la Switch 2:
        // tambien tiene la hora arriba, con la bateria a la derecha). La PS5: su sitio exacto, prueba propia (Consolas.VistoMenuPs5); la
        // Xbox: la hora del PC en la franja de arriba, fuera del sitio de la de la PS5 y de la del HOME de Nintendo (DetectorMenu.PistaReloj),
        // solo de apoyo (Consolas.VistoMenuXbox). 20-11 (CONSOLA): todo en PistasMenu (src\DetectorMenu.cs), tambien con su menu visto
        // La tarjeta del juego con amigos / jugadores (PS5, en español y en inglés): lo suelto que se lea ahi son nombres de usuarios
        internal static bool PantallaAmigos(string crudo)
        {
            if (string.IsNullOrEmpty(crudo)) return false;
            string s = crudo.ToLowerInvariant();
            int pistas = 0;
            foreach (string p in new[] { "amigos", "jugador", "ver detalles", "actividad", "offline", "friends", "player", "view details", "activit", "buscar jugadores" })
                if (s.Contains(p)) pistas++;
            return pistas >= 2;
        }

        void MenuPs5Pista(Bitmap full, bool switchHome) { MenuPs5Pista(full, switchHome, null); }

        void MenuPs5Pista(Bitmap full, bool switchHome, LecturaMenu l)
        {
            if (switchHome || Consolas.Fija) return;
            try { pistasMenu.Observa(full, DateTime.Now, Consolas.Actual, l, false); }
            catch (Exception ex) { Log.Error("Consola: pistas del menu", ex); }
        }

        // HomeTick con una consola con menu propio (cada 0,5 s y tras cada captura): hace lo que decidio MenuPs5Captura
        void MenuPs5Tick(DateTime now)
        {
            bool enter = false, leave = false;
            lock (homeSync)
            {
                int d = menuMaq.Decision;
                if (homeBusy || passesBusy || relaunchSize != null || relaunchEngine || relevo != null) { }
                else if (!InHome && cfg.HomeNativeEnabled && d > 0) enter = true;
                else if (InHome && d < 0) leave = true;
                else if (d != 0 && (d > 0) == InHome) menuMaq.Decision = 0; // (ya estaba: nada)
            }
            if (enter) MenuPs5Entrar();
            else if (leave) MenuPs5Salir();
            else
            {
                // 21-11 (PORTADA): el juego reconocido por su portada al arrancar: sus ajustes (como al entrar desde el menu)
                string pj = null;
                lock (homeSync)
                    if (ps5PortadaJuego != null && !InHome && !homeBusy && !passesBusy && relaunchSize == null && !relaunchEngine && relevo == null)
                    { pj = ps5PortadaJuego; ps5PortadaJuego = null; }
                if (pj != null)
                {
                    ps5JuegoLog = JuegoConsola.SinTag(pj);
                    enterSure = true;
                    enterConfirmed = true;
                    enterIcon = null;
                    EnterGame(pj);
                }
                else JuegoAplicaCambio();   // (1.3.11: un juego decidido jugando, src\SeguimientoApp.cs)
            }
            ApplyPending();
        }

        string Ps5Tarda()
        {
            DateTime a = ps5DecididoAt;
            return a == DateTime.MinValue ? "" : " (" + (long)(DateTime.Now - a).TotalMilliseconds + " ms tras decidirlo)";
        }

        // Jugando, el menu de la PS5: a 4K nativo, sin Magpie, sin generacion ni Smooth Motion
        void MenuPs5Entrar()
        {
            if (!cfg.HomeNativeEnabled || cfg.HomeNative || homeBusy || passesBusy || relaunchSize != null) return;
            AjustesQuitarYa("al menu de la consola", false);
            DateTime now = DateTime.Now;
            lock (homeSync)
            {
                homeSeen = homeArrivedAt = now;
                noLabel = 0; homeGame = null; labelNoName = false; homeInUse = false; homeDock = true;
                ps5OutHits = ps5MenuHits = 0;
                ps5Foco = ps5FocoPrev = null; ps5FocoQuieto = false; ps5Lecturas.Clear();
                ps5Candidato = null;
                ps5PortadaVista = null; ps5RapidaPrev = null;
                menuMaq.Hecho(now, true);
            }
            JuegoInvalida(MotivoInvalida.MenuConsola, "menu de la consola");   // (1.3.11, src\SeguimientoApp.cs)
            // (VUELTA) el juego que se estaba jugando al abrir el menu, y su imagen. 1.2.2: sus ultimas imagenes de juego (antes la ultima
            // captura fuera del menu, que podia ser ya el menu apareciendo)
            lock (profileSync) ps5JuegoAntesMenu = curGame;
            VueltaAlEntrarMenu(ps5PrimerMenuAt);
            ps5FirmaAntesMenu = ps5AntesMenu != null && ps5AntesMenu.Count > 0 ? ps5AntesMenu[ps5AntesMenu.Count - 1] : null;
            ps5CiegoDesde = DateTime.MinValue;
            // 1.2.05: el primer juego en foco es el que esta en marcha: si no es el que creia la app, manda ese. 1.2.3 (JUEGO): tambien si la
            // app no lo sabia ("Consola": abierta con el juego en marcha), y si se lee ya dentro del menu, al salir (src\JuegoEnMarcha.cs)
            PrimerFocoComoEnMarcha(Consolas.Actual, "al entrar en el");
            ps5VueltaCopia = null;
            ps5PrimerMenuAt = DateTime.MinValue;
            pendingPassesRestart = false;
            bool sm = Config.EngineActive && Config.EngineSmoothRunning > 0;
            Log.Write("Menu de la consola (la hora \"" + ps5Hora + "\" arriba): a 4K nativo a 60 fps, sin Magpie ni generacion" +
                      (sm ? "; el motor lleva Smooth Motion: se vuelve a abrir sin el (el driver solo lo mira al abrirlo)" : ", sin Smooth Motion") +
                      (curGame != null ? " (\"" + curGame + "\" sigue con sus ajustes guardados)" : "") + Ps5Tarda());
            if (sm && cfg.EngineNow)
            {
                // Una sola vez: el motor nuevo se abre ya con la captura de 4K y sin Smooth Motion (Config.EngineSmoothMode = 0 en el menu)
                lock (lsModeSync) cfg.HomeNative = true;
                ReabrirMotorSmooth(0, "Menú", "4K nativo");
                return;
            }
            StartHomeSwitch(true, MenuTexto, "4K nativo");
        }

        // Del menu de la PS5 al juego: los ajustes de toda la consola (su perfil, "Consola")
        // 1.0.12: la app de la consola abierta desde el menu (Remote Play, la galeria, la Store, Netflix...): se sigue como en el menu
        string ps5AppSistema, ps5AppVuelta, ps5VueltaForzada;

        DateTime ps5OtraLog = DateTime.MinValue;
        string ps5BasuraLog;   // (2.2.2) la ultima lectura descartada por basura (para no repetirla en el log)

        void MenuPs5Salir()
        {
            if (!cfg.HomeNative || homeBusy || passesBusy || relaunchSize != null) return;
            // (dentro de una app de la consola: nada de juego hasta volver a su menu o al juego de antes; salvo el negro de arrancar un juego,
            // que sale como siempre: "Jugar" en la biblioteca o en la Store)
            bool salidaNegroApp = false;
            if (ps5AppSistema != null)
            {
                string pq;
                lock (homeSync) pq = menuMaq.Porque ?? "";
                if (!pq.StartsWith("negro")) { lock (homeSync) menuMaq.Reiniciar(); return; }
                Log.Write("Desde \"" + ps5AppSistema + "\": " + pq + ": se arranca un juego");
                salidaNegroApp = true;
                ps5AppSistema = null; ps5AppVuelta = null;
            }
            ConsolaPerfil c = Consolas.Actual;
            // (1.3.13, DETECCION) la imagen apunta a otra consola (su HOME o su menu recien vistos): lo que ya no se ve no es una salida
            // del menu de esta, no se entra en ningun juego suyo. 27-11 21:03: el HOME de la Switch 2 visto y, 1,4 s despues, "al juego
            // PS5: Grand Theft Auto VI". Tras un corte de señal, ademas, lo leido en su menu de antes se olvida
            ConsolaPerfil otra = Consolas.ApuntaAOtra();
            if (otra != null)
            {
                bool corte = Consolas.TrasCorte;
                lock (homeSync)
                {
                    menuMaq.Reiniciar();
                    if (corte) { recoJuego.Reiniciar(); ps5PortadaHasta = DateTime.MinValue; ps5PortadaPrev = null; ps5PortadaJuego = null; }
                }
                if (corte) { ps5JuegoAntesMenu = null; ps5Candidato = null; ps5Vuelta = null; ps5Visita.Reinicia(); }
                if ((DateTime.Now - ps5OtraLog).TotalSeconds >= 10)
                {
                    ps5OtraLog = DateTime.Now;
                    Log.Write("Fuera del menu de la consola, pero la imagen apunta a " + otra.Corto + ": no se entra en ningun juego de la " + c.Corto +
                              (corte ? " (tras un corte de señal: lo leido en su menu se olvida)" : ""));
                }
                return;
            }
            // 20-11 (PS5JUEGO): el perfil del juego reconocido ("PS5: <juego>" / "Xbox Series: <juego>"); si no se reconocio nada (o la clave
            // del ini esta apagada), el perfil unico de toda la consola ("Consola"), como hasta ahora
            string juego;
            bool porUltima = false, fuerteVisita = false, salidaPorNegro;
            DateTime primeraFuera;
            lock (homeSync)
            {
                ps5CiegoDesde = DateTime.MinValue;
                primeraFuera = menuMaq.PrimeraAt;   // (1.2.1: la primera captura sin el menu: la edad del foco se mide desde ahi)
                salidaPorNegro = salidaNegroApp || (menuMaq.Porque ?? "").StartsWith("negro");   // (1.2.2: el negro tras el menu = se arranca un juego)
                menuMaq.Hecho(DateTime.Now, false); ps5OutHits = ps5MenuHits = 0; juego = RecoJuegosActivo(c) ? recoJuego.AlSalir(DateTime.Now, out porUltima) : null;
                fuerteVisita = recoJuego.FuerteEnVisita;
                // 21-11 (PORTADA): 15 s para ver la portada del juego si arranca
                ps5PortadaFresco = recoJuego.ConfirmadoEnVisita;
                ps5PortadaHasta = DateTime.Now.AddSeconds(15);
                ps5PortadaPrev = null;
                ps5PortadaJuego = null;
            }
            // (1.3.11: sin ninguna lectura en esta visita se sigue con el juego de antes del menu si es de ESTA consola -lo de siempre,
            // pero sin arrastrar lo reconocido en otra visita o en otra consola-)
            bool sinLecturas = false;   // (1.3.13: se sigue con el de antes sin haber leido nada en esta visita)
            if (SeguimientoConfig.Activo && string.IsNullOrEmpty(juego) && RecoJuegosActivo(c) && ps5JuegoAntesMenu != null && JuegoConsola.TagConsola(ps5JuegoAntesMenu) == c.Corto)
            {
                juego = JuegoConsola.SinTag(ps5JuegoAntesMenu);
                lock (homeSync) recoJuego.Pon(juego);
                sinLecturas = true;
            }
            string perfil = string.IsNullOrEmpty(juego) ? c.PerfilConsola : JuegoConsola.NombrePerfil(c, juego);
            // 21-11 (quinta vuelta; el usuario: "tiene que ser infalible con cualquier juego"): manda el ICONO del juego en foco en la
            // ultima captura del inicio (el que se arranca), como el icono del HOME de la Switch 2; el nombre solo le pone titulo
            string infoIcono = null;
            ps5SalidaPorIcono = false;
            // 1.2.3 (JUEGO, src\JuegoEnMarcha.cs): el primer juego en foco de la visita (el que esta en marcha), si se supo ya dentro del menu
            PrimerFocoComoEnMarcha(c, "al salir de el");
            ps5Visita.Reinicia();
            if (RecoJuegosActivo(c))
            {
                string pi;
                FotoFoco foto;
                lock (homeSync) foto = TomaFoco();
                pi = PerfilPorIcono(c, DateTime.Now, primeraFuera, foto, out infoIcono, 4);
                RenombraFocosDeLaVisita(c, foto.Lecturas, pi);   // (1.2.2: los otros juegos en foco, con su nombre bueno)
                // 2.2.4 (VISITA CON HUECO): lo leido antes del hueco no es el juego en foco al salir: como sin foco, comprobado a ciegas
                bool ciega = ps5HuecoTrasEtiqueta;
                ps5HuecoTrasEtiqueta = false; ps5EtiquetaAt = DateTime.MinValue;
                if (ciega && pi != null && ps5JuegoAntesMenu != null && (pi == ps5JuegoAntesMenu || GameProfiles.SameGame(pi, ps5JuegoAntesMenu)))
                {
                    Log.Write("Fuera del menu de la consola: el icono en foco \"" + pi + "\" se leyo antes de un hueco sin capturas: no vale como el juego que queda en foco");
                    pi = null; infoIcono = null;
                }
                // 1.2.1: sin icono y sin la etiqueta del inicio leida en esta visita, el nombre reconocido son 2 lecturas iguales de otra
                // cosa (el centro de control: "ácil de usar" de su tarjeta "Fácil de usar"): sin un perfil con ese nombre no se crea uno
                // nuevo ni se cambia el juego en marcha
                if (pi == null && !fuerteVisita && !string.IsNullOrEmpty(juego) && !JuegoConsola.EsAppSistema(juego) &&
                    GameProfiles.Find(JuegoConsola.NombrePerfil(c, juego)) == null)
                {
                    string enM = ps5JuegoAntesMenu != null && JuegoConsola.TagConsola(ps5JuegoAntesMenu) != null ? ps5JuegoAntesMenu : null;
                    Log.Write("Fuera del menu de la consola: \"" + juego + "\" no se leyo en la etiqueta del juego en foco (2 lecturas de otra cosa) y no hay " +
                              "perfil con ese nombre: no se crea; " + (enM != null ? "sigue \"" + enM + "\"" : "el perfil de la consola"));
                    juego = enM != null ? JuegoConsola.SinTag(enM) : null;
                    perfil = enM ?? c.PerfilConsola;
                    lock (homeSync) { if (enM != null) recoJuego.Pon(juego); else recoJuego.Reiniciar(); }
                }
                ps5Candidato = null;
                ps5Vuelta = null;
                ps5SalidaAt = DateTime.Now;
                string enMarcha = ps5JuegoAntesMenu;
                string pv = ps5PortadaVista;
                bool pvFresca = pv != null && (DateTime.Now - ps5PortadaVistaAt).TotalSeconds < 4;
                bool enMarchaJuego = enMarcha != null && JuegoConsola.TagConsola(enMarcha) == c.Corto && !JuegoConsola.EsAppSistema(enMarcha);
                // 2.2.2 (PERFILES; log del usuario 05-12 01:04:24: "Portada de PS5: Bloodbornev en pantalla, aun en el menu: se arranca ese
                // juego", y era la PAGINA de Bloodborne en el inicio -su arte grande- con GTA VI en marcha: a los 50 s el menu decia GTA VI).
                // Con otro juego en marcha, la portada vista en el menu es solo el juego en foco (candidato): la comprobacion de la salida
                // (negro, sin señal, su portada DESPUES de salir) dice si se arranca
                if (pvFresca && enMarchaJuego && pv != enMarcha && !GameProfiles.SameGame(pv, enMarcha) && !VueltaOArranque.SinFocoViejo)
                {
                    if (pi == null || GameProfiles.SameGame(pi, pv)) pi = pv;
                    infoIcono = "la portada de \"" + pv + "\" vista en el menu (su pagina del inicio): candidato, no arranque" + (infoIcono != null ? "; " + infoIcono : "");
                    pvFresca = false;
                }
                // 2.2.2 (log 05-12 01:43:45: "al juego PS5: moto Play (por su nombre en el menu)" con GTA VI en marcha, sin comprobar nada): el
                // nombre leido en el menu de OTRO juego (sin icono) pasa por la misma comprobacion que el icono en foco
                if (pi == null && !pvFresca && enMarchaJuego && !string.IsNullOrEmpty(juego) && perfil != c.PerfilConsola && perfil != enMarcha && !ciega &&
                    !GameProfiles.SameGame(perfil, enMarcha) && !JuegoConsola.EsAppSistema(perfil) && !VueltaOArranque.SinFocoViejo)
                {
                    GameProfile gpl = GameProfiles.Find(perfil);
                    pi = gpl != null ? gpl.Name : perfil;
                    infoIcono = "por su nombre en el menu" + (infoIcono != null ? "; " + infoIcono : "");
                }
                if (pvFresca)
                {
                    // La portada de un juego conocido ya en pantalla al salir: ese se arranca (manda sobre todo)
                    perfil = pv;
                    juego = JuegoConsola.SinTag(pv);
                    lock (homeSync) recoJuego.Pon(juego);
                    infoIcono = "por su portada, ya en pantalla" + (pi != null && pi != pv ? "; el icono decia \"" + pi + "\"" : "");
                    ps5SalidaPorIcono = true;
                    ps5ArranqueProbable = true;
                }
                else if (pi != null && enMarcha != null && JuegoConsola.TagConsola(enMarcha) != null && enMarcha != pi && !GameProfiles.SameGame(enMarcha, pi) &&
                         !JuegoConsola.EsAppSistema(pi))
                {
                    // Otro juego en foco que el que se jugaba: ¿se arranca o se vuelve al de antes? 1.2.2 (src\VueltaJuego.cs): primero con las
                    // capturas que sacaron del menu (la imagen de antes del menu: se ha vuelto; el negro: se arranca); si no dicen nada, se sigue
                    // con el de antes y se mira la imagen (tambien mientras Magpie prepara) hasta ver la prueba, y entonces se cambia
                    string porqueV;
                    string dec = VueltaEmpieza(enMarcha, pi, DateTime.Now, out porqueV);
                    string antesInfo = "se jugaba \"" + enMarcha + "\" y el icono en foco es \"" + pi + "\" (" + infoIcono + ")";
                    if (dec != null && dec != enMarcha && !GameProfiles.SameGame(dec, enMarcha))
                    {
                        perfil = dec;
                        juego = JuegoConsola.SinTag(dec);
                        lock (homeSync) recoJuego.Pon(juego);
                        // (1.2.4: o, provisional, porque nada de lo que saco del menu se parece a lo de antes: se sigue mirando, VueltaJuego.cs)
                        bool prov = VueltaVigilando;
                        infoIcono = antesInfo + ": se arranca \"" + dec + "\" (" + porqueV + ")";
                        ps5SalidaPorIcono = true;
                        ps5ArranqueProbable = !prov;
                    }
                    else if (dec != null)
                    {
                        perfil = enMarcha;
                        juego = JuegoConsola.SinTag(enMarcha);
                        lock (homeSync) recoJuego.Pon(juego);
                        infoIcono = antesInfo + ": se ha vuelto a el (" + porqueV + ")";
                        ps5SalidaPorIcono = false;
                        ps5ArranqueProbable = false;
                    }
                    else
                    {
                        // (ps5Candidato y ps5Vuelta ya puestos por VueltaEmpieza)
                        perfil = enMarcha;
                        juego = JuegoConsola.SinTag(enMarcha);
                        lock (homeSync) recoJuego.Pon(juego);
                        infoIcono = antesInfo + ": sigue el de antes salvo que se vea arrancar el otro (" + porqueV + "; se mira hasta " +
                                    VueltaOArranque.ObservarS.ToString("0", CultureInfo.InvariantCulture) + " s, tambien mientras Magpie prepara)";
                        ps5SalidaPorIcono = false;
                        ps5ArranqueProbable = false;
                    }
                }
                else if (pi != null && enMarchaJuego && (pi == enMarcha || GameProfiles.SameGame(pi, enMarcha)))
                {
                    // 2.2.19 (el usuario, tras arreglarlo en la Switch 2: "asegurate de que en xbox lo haga tambien"): el foco en el juego en marcha
                    // en la ultima captura del menu no dice que se vuelva a el: de la Xbox (o la PS5) al menu, el cursor a otro juego y A antes de
                    // la siguiente captura (0,3-0,5 s) dejaba los ajustes del de antes sin mirar nada (como la Switch 2 hasta la 2.2.10). Ahora se
                    // comprueba como sin foco (SalidaSinFoco): la imagen de antes = se ha vuelto; el negro, "sin señal", el aviso de cerrar el
                    // juego o la portada de otro = se ha arrancado otro: los ajustes generales de la consola (o los de esa portada) hasta saberlo
                    perfil = enMarcha;
                    juego = JuegoConsola.SinTag(enMarcha);
                    lock (homeSync) recoJuego.Pon(juego);
                    ps5SalidaPorIcono = false;
                    ps5ArranqueProbable = false;
                    string infoSf, aSf;
                    bool sfOk;
                    vueltaFocoDudoso = true;
                    try { sfOk = SalidaSinFoco(c, enMarcha, enMarcha, DateTime.Now, out infoSf, out aSf); }
                    finally { vueltaFocoDudoso = false; }
                    if (sfOk)
                    {
                        if (aSf == c.PerfilConsola)
                        {
                            perfil = c.PerfilConsola;
                            juego = null;
                            lock (homeSync) recoJuego.Reiniciar();
                        }
                        else if (aSf != perfil)
                        {
                            perfil = aSf;
                            juego = JuegoConsola.SinTag(aSf);
                            lock (homeSync) recoJuego.Pon(juego);
                            ps5ArranqueProbable = true;
                            ps5SalidaPorIcono = true;
                        }
                        infoIcono = "el foco seguia en el juego en marcha en la ultima captura del menu (" + infoIcono + "), pero el cursor pudo " +
                                    "moverse justo antes de salir: " + infoSf;
                    }
                }
                else if (pi != null)
                {
                    perfil = pi;
                    juego = JuegoConsola.SinTag(pi);
                    lock (homeSync) recoJuego.Pon(juego);
                    ps5SalidaPorIcono = true;
                    // (1.2.2: el foco en el juego en marcha es volver a el, no arrancarlo: lo quieto de despues no es su portada)
                    // (1.2.3: con el juego en marcha sin saber, "Consola" -la app se abrio con el ya en marcha- y sin su primer foco, salir con
                    // el foco en un juego puede ser volver a el: solo el negro dice arranque. 22-11 10:27:17 se guardo como "portada" de GTA VI
                    // una imagen quieta del juego. enMarcha null = la primera salida desde que se abrio la app en el menu: arranque, como antes)
                    ps5ArranqueProbable = salidaPorNegro || enMarcha == null ||
                                          (JuegoConsola.TagConsola(enMarcha) != null && pi != enMarcha && !GameProfiles.SameGame(pi, enMarcha));
                }
                else
                {
                    ps5ArranqueProbable = salidaPorNegro || enMarcha == null ||
                                          (JuegoConsola.TagConsola(enMarcha) != null && perfil != enMarcha && !GameProfiles.SameGame(perfil, enMarcha));
                    // 1.3.13 (JUEGO; 28-11 14:06:45, el usuario: "me he metido al Rocket League despues de salir del GTA y ha cargado el perfil
                    // del GTA"): sin el juego en foco al salir (ni icono ni etiqueta en los ultimos segundos), seguir con el de antes del menu es
                    // solo una suposicion: se comprueba como con otro juego en foco (src\VueltaJuego.cs) y, si se ve arrancar otro, los ajustes
                    // generales de la consola hasta saber cual (la siguiente visita al menu lo dice)
                    string infoSf, aSf;
                    // (2.2.4: tras un hueco sin capturas, el nombre del menu puede ser el de antes del hueco: se comprueba igual, a ciegas)
                    if (ciega && enMarchaJuego && !string.IsNullOrEmpty(juego) && perfil != enMarcha &&
                        (GameProfiles.SameGame(perfil, enMarcha) || JuegoConsola.Relacionado(juego, JuegoConsola.SinTag(enMarcha))))
                    {
                        perfil = enMarcha;
                        juego = JuegoConsola.SinTag(enMarcha);
                    }
                    vueltaCiega = ciega;
                    bool sf;
                    try { sf = SalidaSinFoco(c, enMarcha, perfil, DateTime.Now, out infoSf, out aSf); }
                    finally { vueltaCiega = false; }
                    if (ciega && sf) infoSf = "visita con un hueco sin capturas: " + infoSf;
                    if (sf)
                    {
                        if (aSf == c.PerfilConsola)
                        {
                            perfil = c.PerfilConsola;
                            juego = null;
                            lock (homeSync) recoJuego.Reiniciar();
                            ps5ArranqueProbable = false;
                        }
                        else if (aSf != perfil)
                        {
                            // (la portada conocida de otro juego en las capturas de la salida: ese)
                            perfil = aSf;
                            juego = JuegoConsola.SinTag(aSf);
                            lock (homeSync) recoJuego.Pon(juego);
                            ps5ArranqueProbable = true;
                            ps5SalidaPorIcono = true;
                        }
                        infoIcono = infoSf;
                    }
                }
                // 2.2.2 (PERFILES; el usuario: "tiene que saber siempre que juego esta abierto"): un juego NUEVO (sin perfil guardado) leido una
                // sola vez en esta visita ("Sc ha", "Nueva captura", "BIDDdbornr:1V", "Bicnvonida"... salieron asi) no se crea: hacen falta 2
                // lecturas del mismo nombre. Sin ellas, el juego en marcha (o, si se ve arrancar algo, el perfil de la consola hasta la proxima
                // visita al menu, que lee el juego en marcha)
                if (!ps5SalidaPorIcono && !string.IsNullOrEmpty(juego) && perfil != c.PerfilConsola && JuegoConsola.TagConsola(perfil) == c.Corto &&
                    !JuegoConsola.EsAppSistema(perfil) && GameProfiles.Find(perfil) == null && !VueltaOArranque.SinFocoViejo)
                {
                    int apoyo = 0;
                    if (foto.Lecturas != null)
                        foreach (JuegoConsola.LecturaFoco lf in foto.Lecturas)
                            if (lf != null && !string.IsNullOrEmpty(lf.Nombre) && JuegoConsola.Relacionado(lf.Nombre, juego)) apoyo++;
                    if (apoyo < 2)
                    {
                        string a2 = enMarchaJuego && !ps5ArranqueProbable && !salidaPorNegro ? enMarcha : c.PerfilConsola;
                        Log.Write("Fuera del menu de la consola: \"" + perfil + "\" seria un juego nuevo con " + apoyo + " lectura(s) en esta visita (hacen falta 2): no se crea; " +
                                  (a2 == enMarcha ? "sigue \"" + enMarcha + "\"" : "el perfil de la consola hasta leer el juego en la proxima visita al menu"));
                        perfil = a2;
                        juego = a2 == c.PerfilConsola ? null : JuegoConsola.SinTag(a2);
                        lock (homeSync) { if (juego != null) recoJuego.Pon(juego); else recoJuego.Reiniciar(); }
                        if (a2 == enMarcha) { ps5Candidato = null; ps5Vuelta = null; ps5ArranqueProbable = false; }
                    }
                }
            }
            // 1.0.12: vuelta al juego de antes desde una app de la consola (su imagen otra vez): ese juego
            if (ps5VueltaForzada != null)
            {
                perfil = ps5VueltaForzada;
                juego = JuegoConsola.SinTag(perfil);
                lock (homeSync) recoJuego.Pon(juego);
                ps5Candidato = null;
                ps5Vuelta = null;
                ps5SalidaPorIcono = true;
                ps5ArranqueProbable = false;
                infoIcono = "vuelta desde una app de la consola: su imagen de antes del menu";
                ps5VueltaForzada = null;
            }
            // 1.0.12 (el usuario: "piensa que he entrado a un juego al entrar a remoteplay, galeria, etc."): lo que se abre es una app de la
            // consola, no un juego: ni perfil, ni Magpie, ni generacion; a 4K nativo como en el menu hasta volver a el
            string app = JuegoConsola.EsAppSistema(perfil) ? perfil : JuegoConsola.EsAppSistema(juego) ? juego :
                         (ps5Candidato != null && JuegoConsola.EsAppSistema(ps5Candidato)) ? ps5Candidato : null;
            if (app != null && !salidaNegroApp)
            {
                bool cand = ps5Candidato != null && app == ps5Candidato;
                ps5Vuelta = null;
                ps5AppSistema = JuegoConsola.SinTag(app);
                // (si se jugaba algo, su imagen de antes del menu dice si en realidad se ha vuelto a el con el foco en la app)
                ps5AppVuelta = cand ? perfil : (ps5JuegoAntesMenu != null && !JuegoConsola.EsAppSistema(ps5JuegoAntesMenu) ? ps5JuegoAntesMenu : null);
                ps5Candidato = null;
                lock (homeSync) { menuMaq.Reiniciar(); ps5PortadaHasta = DateTime.MinValue; ps5PortadaPrev = null; }
                Log.Write("Fuera del menu de la consola: \"" + ps5AppSistema + "\" es una app de la consola, no un juego: se sigue como en el menu " +
                          "(4K nativo, sin perfil ni generacion) hasta volver a su menu" + (ps5AppVuelta != null ? " o a \"" + ps5AppVuelta + "\"" : "") + Ps5Tarda());
                return;
            }
            // (2.1.2, PERFILES; log del usuario 30-11 02:43:03, 03:15:28, 03:38:29...: la app abierta con GTA VI o Bloodborne ya en marcha salia
            // del "menu" al perfil unico "Consola" -1080p, DLSS 5 apagado- hasta abrir el menu de la PS5) sin nada leido y sin saber que se
            // jugaba antes (la app recien abierta o tras un corte), el ultimo juego reconocido de esta consola (games\console_last_game.txt),
            // como suposicion: el seguimiento (escenas, portada, la proxima visita al menu) lo cambia si es otro y no se guarda nada en el
            // hasta que la imagen lo confirme. juego_ultimo_supuesto=0 = el perfil unico, como antes
            bool porCache = false;
            if (string.IsNullOrEmpty(juego) && perfil == c.PerfilConsola && ps5JuegoAntesMenu == null && !salidaPorNegro && SeguimientoConfig.UltimoSupuesto && c.MenuPropio)
            {
                string ult = UltimoJuegoDe(c.Clave);
                GameProfile pu = ult != null && JuegoConsola.TagConsola(ult) == c.Corto && !JuegoConsola.EsAppSistema(ult) ? GameProfiles.Find(ult) : null;
                if (pu != null && pu.Name != c.PerfilConsola)
                {
                    perfil = pu.Name;
                    juego = JuegoConsola.SinTag(pu.Name);
                    lock (homeSync) recoJuego.Pon(juego);
                    infoIcono = (infoIcono != null ? infoIcono + "; " : "") + "sin nada leido y sin saber que se jugaba: el ultimo juego reconocido de la " + c.Corto + " (se supone hasta que la imagen lo confirme)";
                    porCache = true;
                }
            }
            if (!string.IsNullOrEmpty(juego)) ps5JuegoLog = juego;
            if (porCache) JuegoSupuesto(perfil);
            // (1.3.13, DETECCION) nada leido en esta visita y se arranca algo (negro tras el menu): "el de antes" es solo una suposicion
            if (sinLecturas && salidaPorNegro && !ps5SalidaPorIcono && !string.IsNullOrEmpty(juego)) JuegoSupuesto(perfil);
            Log.Write("Fuera del menu de la consola: al juego \"" + perfil + "\"" +
                      (ps5SalidaPorIcono ? " (" + infoIcono + ")" : (infoIcono != null ? " [" + infoIcono + "]" : "") +
                      (string.IsNullOrEmpty(juego) ? " (perfil unico de la consola)" : porUltima ? " (por su nombre en el menu)" : " (reconocido)")) + Ps5Tarda());
            enterSure = true;
            enterConfirmed = true;
            enterIcon = null;
            EnterGame(perfil); // (cfg.HomeNative: LeaveHome, que mira MenuPs5SalirConMotor)
        }

        // LeaveHome, antes de StartHomeSwitch: con el menu de la PS5 a 4K y un juego que lleva Smooth Motion, el motor se abre una sola vez
        // con todo lo del juego (si no, cambiaria sin el y se volveria a abrir enseguida para ponerlo: dos cortes). true = hecho
        bool MenuPs5SalirConMotor(string title, string subtitle)
        {
            if (!Consolas.Actual.MenuPropio || !Config.EngineActive) return false;
            bool wasHome = cfg.HomeNative;
            PrepareCfg();
            lock (lsModeSync) cfg.HomeNative = false;
            bool engine = cfg.EngineNow;
            int want = cfg.EngineSmoothMode;
            if (!engine || want == Config.EngineSmoothRunning || Config.EngineSmoothRunning < 0)
            {
                lock (lsModeSync) cfg.HomeNative = wasHome; // (StartHomeSwitch lo cambia como siempre)
                return false;
            }
            Log.Write("Al juego: lleva Smooth Motion (" + (want == 2 ? "sincronizacion cada 2 refrescos" : "modo 60") + ") y el motor del menu no: se abre una vez con todo");
            ReabrirMotorSmooth(want, title, subtitle);
            return true;
        }
    }
}
