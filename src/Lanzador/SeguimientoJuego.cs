// SeguimientoJuego.cs - 26-11-2026 (1.3.11, agente B). C# 5. Parte PURA (sin la app: la prueba PruebaSeguimientoJuego la usa sola).
//
// "El detector se queda pillado en el juego anterior" (Ocarina of Time -> FC 26, Switch 2 -> PS5). La app solo cambiaba de juego en las
// transiciones de menu (HOME de la Switch 2, menu de la PS5 / Xbox): si una se perdia, o el nombre nuevo no se confirmaba, o cambiaba la
// consola, seguia el de antes sin que nada lo desmintiera. Aqui esta el estado de "que juego se VE" (distinto del perfil que esta puesto):
//  - CurrentDetectedGame / ActiveGameConfidence: null / 0 en cuanto hay un motivo para dudar (Invalida): otra consola, el menu / HOME /
//    Ajustes de la consola, sin señal, negro de mas de 500 ms o un cambio de la señal de la capturadora.
//  - Comprobacion continua cada 1,5 s jugando (Comprueba): la imagen contra lo que se sabe de cada juego (escenas aprendidas y portadas).
//    3 comprobaciones seguidas por debajo del umbral = se suelta ("Dudoso") y se busca en todos los juegos de esa consola.
//  - Para no parpadear de perfil: solo se cambia a OTRO juego con pruebas positivas y seguidas (su portada 2 veces; sus escenas 3 veces
//    con margen), y no mas de una vez cada MinEntreCambiosS.
//
// Que dice la imagen (medido el 26-11, 2 ms por imagen a 1280x720): el COLOR no sirve para distinguir juegos (capturas reales de Ocarina
// of Time, EA FC y GTA: dentro del mismo juego p50 0,25, entre juegos p50 0,21). Los BORDES QUIETOS del HUD si: en video real de 4 juegos
// con HUD medible (momentos que no estaban aprendidos) 0,59-0,87 con el suyo y 0,00-0,41 con otro; en las capturas de Ocarina / FC
// 0,91-0,98 y 0,31-0,34. Por eso solo el HUD desmiente o elige un juego; una imagen sin HUD medible no cuenta.
// Limites: las escenas se APRENDEN jugando (un juego que la app no ha visto con su HUD no se reconoce por la imagen; con su portada de
// arranque si); con un HUD muy pequeño no se mide (GTA V conduciendo: 0 de 8 ventanas; Fallout 4: 2 de 8); la muestra son clips de
// ~20 s: no cubre dos zonas lejanas del mismo juego.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleEnhancer
{
    // La firma de una imagen del juego: reparto del color por tono (sin lo casi negro, que todos los juegos tienen) y, con varias imagenes seguidas, los bordes que no se mueven (el HUD)
    sealed class FirmaEscena
    {
        public const int GW = 160, GH = 90, Bins = 56;     // 12 tonos x 2 saturaciones x 2 brillos + 8 grises
        public const int MinHud = 60;               // bordes quietos minimos para que el HUD cuente
        public byte[] Color = new byte[Bins];       // reparto del color, suma ~255
        public byte[] Hud;                          // mascara GW x GH en bits (null = sin HUD medible)
        public int HudN;

        // La luma en rejilla y el color de una imagen. Solo lee 2 puntos por celda: ~0,5 ms con una de 1280x720
        public sealed class Cuadro
        {
            public byte[] Luma = new byte[GW * GH];
            public byte[] Color = new byte[Bins];
            public double ConLuz;                    // parte de la rejilla con luma > 24
            public DateTime At;
        }

        public static Cuadro Mide(Bitmap b, DateTime at)
        {
            Cuadro c = new Cuadro { At = at };
            int w = b.Width, h = b.Height;
            if (w < GW || h < GH) return c;
            BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                int[] histo = new int[Bins];
                int[] fila = new int[w];
                int luz = 0, n = 0;
                for (int gy = 0; gy < GH; gy++)
                {
                    int y = (int)((gy + 0.5) * h / GH);
                    Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), fila, 0, w);
                    for (int gx = 0; gx < GW; gx++)
                    {
                        int suma = 0;
                        for (int k = 0; k < 2; k++)
                        {
                            int x = (int)((gx + 0.3 + 0.4 * k) * w / GW);
                            int p = fila[x];
                            int r = (p >> 16) & 255, g = (p >> 8) & 255, bl = p & 255;
                            suma += (r * 77 + g * 150 + bl * 29) >> 8;
                            int bin = Tono(r, g, bl);
                            if (bin >= 0) { histo[bin]++; n++; }
                        }
                        c.Luma[gy * GW + gx] = (byte)(suma / 2);
                        if (suma / 2 > 24) luz++;
                    }
                }
                for (int i = 0; i < Bins; i++) c.Color[i] = (byte)Math.Round(255.0 * histo[i] / Math.Max(1, n));
                c.ConLuz = (double)luz / (GW * GH);
            }
            finally { b.UnlockBits(d); }
            return c;
        }

        // El cajon de un color: -1 casi negro; con saturacion, por tono; si no, por gris
        static int Tono(int r, int g, int b)
        {
            int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            if (mx < 28) return -1;
            int s = d * 255 / mx;
            if (s < 56 || d < 10) return 48 + Math.Min(7, (mx - 28) * 8 / 228);
            double h = mx == r ? (double)(g - b) / d : mx == g ? 2 + (double)(b - r) / d : 4 + (double)(r - g) / d;
            if (h < 0) h += 6;
            return Math.Min(11, (int)(h * 2)) * 4 + (s >= 150 ? 2 : 0) + (mx >= 110 ? 1 : 0);
        }

        // La firma de una ventana de cuadros (el color: la media; el HUD: borde en TODOS con la misma luma, y solo si el resto se mueve)
        public static FirmaEscena De(IList<Cuadro> v)
        {
            if (v == null || v.Count == 0) return null;
            FirmaEscena f = new FirmaEscena();
            for (int i = 0; i < Bins; i++) { int s = 0; foreach (Cuadro c in v) s += c.Color[i]; f.Color[i] = (byte)(s / v.Count); }
            if (v.Count < 2) return f;
            int movidos = 0, nv = v.Count;
            byte[][] luma = new byte[nv][];
            for (int k = 0; k < nv; k++) luma[k] = v[k].Luma;
            byte[] m = new byte[(GW * GH + 7) / 8];
            int n = 0;
            for (int y = 1; y < GH - 1; y++)
                for (int x = 1; x < GW - 1; x++)
                {
                    int i = y * GW + x;
                    bool quieto = true, borde = true;
                    for (int k = 0; k < nv; k++)
                    {
                        byte[] l = luma[k];
                        if (Math.Abs(l[i] - luma[0][i]) > 10) { quieto = false; break; }
                        if (Math.Abs(l[i + 1] - l[i - 1]) + Math.Abs(l[i + GW] - l[i - GW]) < 40) borde = false;
                    }
                    if (!quieto) movidos++;
                    else if (borde) { m[i >> 3] |= (byte)(1 << (i & 7)); n++; }
                }
            // (con la imagen quieta todo son "bordes quietos": no es el HUD)
            if (movidos > (GW * GH) / 5 && n >= MinHud) { f.Hud = m; f.HudN = n; }
            return f;
        }

        // 0 (nada que ver) .. 1 (igual)
        public static double Parecido(FirmaEscena a, FirmaEscena b)
        {
            if (a == null || b == null) return 0;
            int com = 0, ta = 0, tb = 0;
            for (int i = 0; i < Bins; i++) { com += Math.Min(a.Color[i], b.Color[i]); ta += a.Color[i]; tb += b.Color[i]; }
            double color = com / (double)Math.Max(1, Math.Max(ta, tb));
            double hud = Hudes(a, b);
            // el HUD es lo propio de cada juego: con HUD en las dos manda el; sin HUD, el color (que solo, se parece entre juegos)
            return hud < 0 ? color : 0.35 * color + 0.65 * hud;
        }

        // Parecido de los dos HUD (-1: alguna no lo tiene)
        public static double Hudes(FirmaEscena a, FirmaEscena b)
        {
            if (a == null || b == null || a.Hud == null || b.Hud == null) return -1;
            return Math.Min(1.0, 0.5 * (Cubre(a.Puntos, b.Hud) + Cubre(b.Puntos, a.Hud)));
        }

        // Los bordes del HUD como lista de celdas (comparar cuesta lo que pesa el HUD, ~300 celdas, no las 14400 de la rejilla)
        int[] puntos;
        int[] Puntos
        {
            get
            {
                int[] p = puntos;
                if (p != null) return p;
                List<int> l = new List<int>();
                for (int i = GW; i < GW * (GH - 1); i++) if (Bit(Hud, i)) l.Add(i);
                return puntos = l.ToArray();
            }
        }

        // Parte de los bordes de a que estan en b (con una celda de holgura)
        static double Cubre(int[] a, byte[] b)
        {
            int si = 0;
            foreach (int i in a)
                if (Bit(b, i) || Bit(b, i - 1) || Bit(b, i + 1) || Bit(b, i - GW) || Bit(b, i + GW)) si++;
            return a.Length == 0 ? 0 : (double)si / a.Length;
        }
        static bool Bit(byte[] m, int i) { return (m[i >> 3] & (1 << (i & 7))) != 0; }

        public string Texto { get { return Convert.ToBase64String(Color) + "," + (Hud == null ? "" : Convert.ToBase64String(Hud)); } }
        public static FirmaEscena Parse(string s)
        {
            try
            {
                string[] p = (s ?? "").Split(',');
                FirmaEscena f = new FirmaEscena();
                f.Color = Convert.FromBase64String(p[0]);
                if (f.Color.Length != Bins) return null;
                if (p.Length > 1 && p[1].Length > 0)
                {
                    f.Hud = Convert.FromBase64String(p[1]);
                    if (f.Hud.Length != (GW * GH + 7) / 8) return null;
                    for (int i = 0; i < GW * GH; i++) if (Bit(f.Hud, i)) f.HudN++;
                }
                return f;
            }
            catch (FormatException) { return null; }
        }
    }

    // Las escenas aprendidas de cada juego (games\game_scenes.txt: "juego|firma"). Hasta MaxPorJuego, fuera la mas vieja
    sealed class BibliotecaEscenas
    {
        public const int MaxPorJuego = 24, MaxJuegos = 80;
        readonly Dictionary<string, List<FirmaEscena>> d = new Dictionary<string, List<FirmaEscena>>(StringComparer.Ordinal);
        readonly List<string> orden = new List<string>();   // por antiguedad de uso
        readonly string file;
        bool sucia;

        public BibliotecaEscenas(string fichero)
        {
            file = fichero;
            if (file == null || !File.Exists(file)) return;
            try
            {
                foreach (string l in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int i = l.IndexOf('|');
                    if (i <= 0 || l[0] == '#') continue;
                    FirmaEscena f = FirmaEscena.Parse(l.Substring(i + 1));
                    if (f != null) Lista(l.Substring(0, i)).Add(f);
                }
            }
            catch (IOException) { }
        }

        List<FirmaEscena> Lista(string j)
        {
            List<FirmaEscena> l;
            if (!d.TryGetValue(j, out l)) { l = new List<FirmaEscena>(); d[j] = l; }
            orden.Remove(j); orden.Add(j);
            return l;
        }

        public IEnumerable<string> Juegos { get { return new List<string>(d.Keys); } }
        public int Cuantas(string j) { List<FirmaEscena> l; return j != null && d.TryGetValue(j, out l) ? l.Count : 0; }

        // El mejor parecido del HUD de f con las escenas de j (-1: f no tiene HUD o no hay ninguna suya)
        public double Mejor(string j, FirmaEscena f)
        {
            List<FirmaEscena> l;
            if (j == null || f == null || f.Hud == null || !d.TryGetValue(j, out l)) return -1;
            double m = -1;
            foreach (FirmaEscena g in l) m = Math.Max(m, FirmaEscena.Hudes(f, g));
            return m;
        }

        public void Aprende(string j, FirmaEscena f)
        {
            if (string.IsNullOrEmpty(j) || f == null || f.Hud == null || j.IndexOf('|') >= 0) return;
            List<FirmaEscena> l = Lista(j);
            l.Add(f);
            while (l.Count > MaxPorJuego) l.RemoveAt(0);
            while (orden.Count > MaxJuegos) { d.Remove(orden[0]); orden.RemoveAt(0); }
            sucia = true;
        }

        public void Olvida(string j) { if (j != null && d.Remove(j)) { orden.Remove(j); sucia = true; } }

        public void Guarda()
        {
            if (file == null || !sucia) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                StringBuilder sb = new StringBuilder("# escenas de cada juego (reconocimiento continuo): juego|color,hud\r\n");
                foreach (string j in orden) foreach (FirmaEscena f in d[j]) sb.Append(j).Append('|').Append(f.Texto).Append("\r\n");
                File.WriteAllText(file + ".tmp", sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(file + ".tmp", file, null); else File.Move(file + ".tmp", file);
                sucia = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    enum MotivoInvalida { Consola, MenuConsola, SinSenal, Negro, CambioSenal, NombreSinConfirmar }
    enum EstadoJuego { Nada, Fijado, SinConfirmar, Dudoso }
    enum AccionJuego { Nada, Soltar, Refijar, Cambiar }

    sealed class DecisionJuego
    {
        public AccionJuego Accion;
        public string Juego;          // (Cambiar / Refijar: cual)
        public string Porque = "";
    }

    sealed class SeguimientoJuego
    {
        public const double VentanaS = 1.5;          // una comprobacion cada 1,5 s
        public const int FallosParaSoltar = 3;       // seguidas por debajo del umbral
        public const int AciertosParaCambiar = 3;    // seguidas del mismo OTRO juego
        public const int AciertosParaRefijar = 2;
        public const int PortadasParaCambiar = 2;
        public const int SinReferenciasChecks = 3;   // sin escenas con que comparar: se vuelve a dar por bueno (sin nada que lo desmienta)
        public const double AprenderLibreS = 120;    // tras una confirmacion fuerte (menu / portada), sin interrupciones: se aprende todo
        public const double MinEntreCambiosS = 15;
        public const double NegroInvalidaMs = 500;
        // umbrales de FirmaEscena.Parecido (base.ini juego_umbral / juego_umbral_otro)
        public double UmbralActual = 0.45, UmbralOtro = 0.65, Margen = 0.25;
        public int EscenasMinimas = 3;               // un juego con menos escenas no sirve ni para desmentir ni para elegirlo
        public bool CambiarPorEscenas = true;

        public string CurrentDetectedGame { get; private set; }
        public double ActiveGameConfidence { get; private set; }
        public string Pista { get; private set; }    // el ultimo juego confirmado (el perfil puesto): con el se compara tras invalidar
        public EstadoJuego Estado { get; private set; }
        public MotivoInvalida UltimoMotivo { get; private set; }
        public int Fallos { get { return fallos; } }

        int fallos, aciertosMismo, aciertosOtro, portadas, sinRef, fallosVerificar;
        string otro, portada;
        // (1.3.13, DETECCION) el juego puesto por suposicion (se ha vuelto del menu sin leer cual): hasta que la imagen lo confirme no
        // aprende sus escenas ni se guarda nada en el; si no se parece a las suyas, se suelta
        public bool PorVerificar { get; private set; }
        DateTime ultima = DateTime.MinValue, fuerteAt = DateTime.MinValue, cambioAt = DateTime.MinValue, aprendeAt = DateTime.MinValue;
        readonly List<FirmaEscena.Cuadro> cuadros = new List<FirmaEscena.Cuadro>();

        void Cuenta0() { fallos = aciertosMismo = aciertosOtro = portadas = sinRef = fallosVerificar = 0; otro = portada = null; }

        // (1.3.13) El juego puesto es una suposicion: sin confirmar (poca confianza) hasta verlo en la imagen
        public void Supone(string juego, DateTime now)
        {
            if (string.IsNullOrEmpty(juego)) { Fijar(null, 0, now); return; }
            CurrentDetectedGame = null; ActiveGameConfidence = 0; Pista = juego; Estado = EstadoJuego.SinConfirmar;
            fuerteAt = DateTime.MinValue; PorVerificar = true; UltimoMotivo = MotivoInvalida.MenuConsola;
            Cuenta0();
            cuadros.Clear();
        }

        // La app sabe el juego por su camino de siempre (menu / HOME / portada). confianza >= 0,9 = prueba fuerte (se aprenden sus escenas)
        public void Fijar(string juego, double confianza, DateTime now)
        {
            if (string.IsNullOrEmpty(juego)) { CurrentDetectedGame = null; ActiveGameConfidence = 0; Pista = null; Estado = EstadoJuego.Nada; PorVerificar = false; Cuenta0(); cuadros.Clear(); return; }
            bool mismo = Pista == juego && Estado == EstadoJuego.Fijado;
            CurrentDetectedGame = juego; Pista = juego; Estado = EstadoJuego.Fijado; PorVerificar = false;
            ActiveGameConfidence = Math.Max(0, Math.Min(1, confianza));
            if (confianza >= 0.9) fuerteAt = now;
            else if (!mismo) fuerteAt = DateTime.MinValue;
            Cuenta0();
            if (!mismo) cuadros.Clear();
        }

        // Motivo para dudar: ningun juego detectado hasta volver a comprobarlo. El perfil puesto NO se toca (Pista); con otra consola, ni eso
        public void Invalida(MotivoInvalida m)
        {
            UltimoMotivo = m;
            CurrentDetectedGame = null;
            ActiveGameConfidence = 0;
            fuerteAt = DateTime.MinValue;
            cuadros.Clear();
            Cuenta0();
            if (m == MotivoInvalida.Consola || m == MotivoInvalida.NombreSinConfirmar) { Pista = null; Estado = EstadoJuego.Nada; PorVerificar = false; return; }
            Estado = Pista == null ? EstadoJuego.Nada : Estado == EstadoJuego.Dudoso ? EstadoJuego.Dudoso : EstadoJuego.SinConfirmar;
        }

        // ¿Toca ya mirar esta imagen? (se guardan los cuadros de la ventana aunque aun no toque decidir)
        public bool Toca(DateTime now) { return (now - ultima).TotalSeconds >= VentanaS - 0.05 || now < ultima; }

        // Un cuadro de la partida (ni menu, ni negro, ni sin señal)
        public void Cuadro(FirmaEscena.Cuadro c)
        {
            cuadros.RemoveAll(delegate (FirmaEscena.Cuadro x) { return (c.At - x.At).TotalSeconds > 4.0 || x.At > c.At; });
            cuadros.Add(c);
            while (cuadros.Count > 4) cuadros.RemoveAt(0);
        }

        // La comprobacion de cada 1,5 s. candidatos = los juegos de la consola puesta (toda la base de datos de esa consola);
        // portadaDe = el juego cuya portada se ve ahora (o null)
        public DecisionJuego Comprueba(DateTime now, BibliotecaEscenas bib, IEnumerable<string> candidatos, string portadaDe)
        {
            DecisionJuego d = new DecisionJuego();
            if (!Toca(now) || cuadros.Count == 0) return d;
            ultima = now;
            FirmaEscena f = FirmaEscena.De(cuadros);
            string actual = Pista;

            // 1) la portada de otro juego (pantalla completa de arranque): la prueba mas fiable
            if (portadaDe != null && portadaDe != actual)
            {
                if (portada == portadaDe) portadas++; else { portada = portadaDe; portadas = 1; }
                if (portadas >= PortadasParaCambiar && (now - cambioAt).TotalSeconds >= MinEntreCambiosS) return Cambia(d, portadaDe, 1.0, "su portada en pantalla " + portadas + " veces", now);
                return d;
            }
            portada = null; portadas = 0;

            double sAct = actual != null && bib.Cuantas(actual) >= EscenasMinimas ? bib.Mejor(actual, f) : -1;
            // 2) el mejor OTRO juego de la consola
            string mejor = null;
            double sOtro = 0;
            if (candidatos != null)
                foreach (string j in candidatos)
                {
                    if (j == null || j == actual || bib.Cuantas(j) < EscenasMinimas) continue;
                    double s = bib.Mejor(j, f);
                    if (s > sOtro) { sOtro = s; mejor = j; }
                }
            bool otroClaro = mejor != null && sOtro >= UmbralOtro && sOtro - Math.Max(0, sAct) >= Margen;
            if (otroClaro) { if (otro == mejor) aciertosOtro++; else { otro = mejor; aciertosOtro = 1; } }
            else if (f.Hud != null) { otro = null; aciertosOtro = 0; }

            if (Estado == EstadoJuego.Fijado)
            {
                bool libre = fuerteAt != DateTime.MinValue && (now - fuerteAt).TotalSeconds <= AprenderLibreS;
                if (sAct >= 0 && !libre)   // (sin HUD en la imagen, sAct = -1: ni suma ni borra)
                {
                    if (sAct < UmbralActual) { fallos++; ActiveGameConfidence = Math.Max(0, Math.Min(ActiveGameConfidence, sAct)); }
                    else { fallos = 0; ActiveGameConfidence = Math.Max(0.5, Math.Min(1, sAct)); }
                }
                // se aprende: recien confirmado todo lo que sea nuevo; despues solo variaciones de lo que ya se parece
                if (ActiveGameConfidence >= 0.5 && actual != null && f.Hud != null && (now - aprendeAt).TotalSeconds >= 6 && !otroClaro)
                {
                    double ya = bib.Mejor(actual, f);
                    bool falta = bib.Cuantas(actual) < EscenasMinimas;
                    if ((libre && (falta || ya < 0.85)) || (!libre && fuerteAt != DateTime.MinValue && ya >= UmbralActual && ya < 0.85)) { bib.Aprende(actual, f); aprendeAt = now; }
                }
                if (fallos >= FallosParaSoltar)
                {
                    CurrentDetectedGame = null; ActiveGameConfidence = 0; Estado = EstadoJuego.Dudoso; fuerteAt = DateTime.MinValue;
                    fallos = 0; aciertosMismo = 0;
                    d.Accion = AccionJuego.Soltar; d.Juego = actual;
                    d.Porque = FallosParaSoltar + " comprobaciones seguidas sin parecerse a \"" + actual + "\" (" + N(sAct) + " < " + N(UmbralActual) + ")";
                }
                return d;
            }

            // Sin confirmar / dudoso: se busca en toda la base de datos
            if (CambiarPorEscenas && otroClaro && aciertosOtro >= AciertosParaCambiar && (now - cambioAt).TotalSeconds >= MinEntreCambiosS)
                return Cambia(d, mejor, sOtro, "el HUD de sus escenas " + aciertosOtro + " veces seguidas (" + N(sOtro) + "; el de antes " + N(sAct) + ")", now);
            if (actual == null) return d;
            if (sAct >= UmbralActual && !otroClaro)
            {
                if (++aciertosMismo >= AciertosParaRefijar)
                {
                    Fijar(actual, Math.Max(0.5, sAct), now);
                    d.Accion = AccionJuego.Refijar; d.Juego = actual; d.Porque = "vuelve a parecerse (" + N(sAct) + ")";
                }
            }
            else if (sAct >= 0 || otroClaro) aciertosMismo = 0;
            // (1.3.13) una suposicion que la imagen desmiente: se suelta como un juego confirmado
            if (PorVerificar && Estado == EstadoJuego.SinConfirmar && sAct >= 0)
            {
                if (sAct >= UmbralActual) fallosVerificar = 0;
                else if (++fallosVerificar >= FallosParaSoltar)
                {
                    Estado = EstadoJuego.Dudoso; fallosVerificar = 0;
                    d.Accion = AccionJuego.Soltar; d.Juego = actual;
                    d.Porque = "se suponia y " + FallosParaSoltar + " comprobaciones no se parecen a el (" + N(sAct) + " < " + N(UmbralActual) + ")";
                    return d;
                }
            }
            // sin nada con que compararlo (un juego sin escenas aun): tras un negro o un menu vuelve a valer, con poca confianza
            if (Estado == EstadoJuego.SinConfirmar && sAct < 0 && !otroClaro && (!PorVerificar || bib.Cuantas(actual) < EscenasMinimas) &&
                ++sinRef >= SinReferenciasChecks)
            {
                bool supuesto = PorVerificar;   // (1.3.13: de una suposicion nunca se aprende como de una confirmacion)
                Fijar(actual, 0.5, now);
                fuerteAt = !supuesto && UltimoMotivo == MotivoInvalida.MenuConsola ? now : DateTime.MinValue;
                d.Accion = AccionJuego.Refijar; d.Juego = actual; d.Porque = "sin escenas suyas con que desmentirlo";
            }
            return d;
        }

        DecisionJuego Cambia(DecisionJuego d, string juego, double confianza, string porque, DateTime now)
        {
            d.Accion = AccionJuego.Cambiar; d.Juego = juego; d.Porque = porque;
            cambioAt = now;
            Fijar(juego, Math.Min(0.85, confianza), now);
            return d;
        }

        static string N(double v) { return v < 0 ? "sin escenas" : v.ToString("0.00", CultureInfo.InvariantCulture); }
    }

    // Negro seguido de mas de 500 ms o sin señal: una vez por cada vez (para invalidar sin repetir)
    sealed class VigiaSenal
    {
        DateTime negroDesde = DateTime.MinValue;
        bool negroDicho, sinSenalDicha;
        string formato;

        // null = nada nuevo
        public MotivoInvalida? Observa(DateTime now, bool sinSenal, bool negro)
        {
            if (sinSenal)
            {
                negroDesde = DateTime.MinValue; negroDicho = false;
                if (sinSenalDicha) return null;
                sinSenalDicha = true;
                return MotivoInvalida.SinSenal;
            }
            sinSenalDicha = false;
            if (!negro) { negroDesde = DateTime.MinValue; negroDicho = false; return null; }
            if (negroDesde == DateTime.MinValue || now < negroDesde) { negroDesde = now; return null; }
            if (negroDicho || (now - negroDesde).TotalMilliseconds <= SeguimientoJuego.NegroInvalidaMs) return null;
            negroDicho = true;
            return MotivoInvalida.Negro;
        }

        // La señal que entra en la capturadora (resolucion y Hz), cuando se sabe. La primera vez solo se apunta
        public MotivoInvalida? Formato(int w, int h, double hz)
        {
            string f = w + "x" + h + "@" + Math.Round(hz);
            string antes = formato;
            formato = f;
            return antes != null && antes != f ? (MotivoInvalida?)MotivoInvalida.CambioSenal : null;
        }
    }
}
