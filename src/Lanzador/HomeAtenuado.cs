using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ConsoleEnhancer
{
    // 2.2.16 (log 05-12 12:43:41-43, con la 2.2.15; el usuario: "SIGUE FALLANDO"): de Ocarina (en uso) al HOME, el cursor a DRAGON QUEST XI
    // y A en menos de 0,5 s. La app ya capturaba al momento (2.2.15), pero la primera captura del HOME a 4K (0,1 s) era con el cursor
    // moviendose (sin el nombre cian) y la siguiente (0,4 s) ya era el HOME atenuado con el aviso de cerrar el suspendido: con el HOME
    // atenuado no se miraba la casilla (su icono oscurecido no casaba con ninguno) y se entro con el perfil general ("Consola").
    // Ahora, con el HOME atenuado, el icono de la casilla seleccionada (debajo del nombre cian, si se ve) se compara con los guardados
    // compensando el oscurecido: el factor k de DimHome (las franjas del HOME multiplicadas por k) y, por perfil, la escala que mejor
    // casa (que tiene que andar cerca de 1/k). Solo si casa claro con UN juego (DimIconMax y DimIconMargen). Si no, como antes
    partial class TrayApp
    {
        const double DimSelS = 1.0;   // la lectura atenuada vale para la captura fuera del HOME que llega con ella
        string dimSel;                // el juego reconocido bajo el HOME atenuado (null = ninguno)
        DateTime dimSelAt = DateTime.MinValue;
        string dimDiag;               // para el log: lo medido en la ultima captura atenuada
        int dimGuardadas;             // capturas atenuadas guardadas en esta sesion (para medir: logs\home_atenuado)

        // AnalyzeGrab: el HOME atenuado (DimHome con factor k) con el nombre cian en box
        void HomeAtenuadoMira(Bitmap small, Rectangle box, double k)
        {
            if (box.Width <= 0 || k <= 0.05) return;
            double[] icon = HomeLabel.Icon(small, box.X + box.Width / 2);
            double d, d2, s;
            string g = GameProfiles.FindByDimIcon(icon, k, out d, out d2, out s);
            System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
            dimDiag = "k " + k.ToString("0.00", ci) + ", escala " + s.ToString("0.00", ci) + ", icono a " + d.ToString("0.0", ci) +
                      (d2 < 900 ? ", el siguiente a " + d2.ToString("0.0", ci) : "");
            if (g != null) { dimSel = g; dimSelAt = DateTime.Now; }
            GuardaAtenuada(small, g);
        }

        // OutGrab: el HOME atenuado. Si debajo se reconocio una casilla distinta de la que se tenia (o ninguna), esa es la seleccionada
        void DimRecuperaIcono(int kind, DateTime now)
        {
            if (kind != KDim || powerTile) return;
            if (dimSel == null || (now - dimSelAt).TotalSeconds > DimSelS)
            {
                if (dimDiag != null && homeGame == null) Log.Write("HOME atenuado: la casilla de debajo sin reconocer (" + dimDiag + ")");
                dimDiag = null;
                return;
            }
            string g = dimSel;
            dimSel = null;
            if (homeGame != null && GameProfiles.SameGame(homeGame, g)) { dimDiag = null; return; }
            string antes = homeGame;
            homeGame = g;
            homeIcon = null;   // (el icono oscurecido no se guarda)
            homeShape = null;
            labelNoName = false;
            homeDock = false;
            homeDockSinNombre = false;
            string running = inUseGame ?? curGame;
            homeInUse = !string.IsNullOrEmpty(running) && GameProfiles.SameGame(g, running);
            ultimaSel = g; ultimaSelIcon = null; ultimaSelAt = now; huecoSel = 0;
            Log.Write("HOME atenuado (el aviso de cerrar el suspendido): debajo, la casilla de \"" + g + "\" (" + dimDiag + ")" +
                      (antes != null ? ", no \"" + antes + "\"" : "") + ": es el juego elegido");
            dimDiag = null;
        }

        void GuardaAtenuada(Bitmap small, string g)
        {
            if (dimGuardadas >= 12) return;
            try
            {
                string dir = Path.Combine(Ce.EngineLogDir, "home_atenuado");
                Directory.CreateDirectory(dir);
                string f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + (g == null ? "sin" : GameNames.Key(g)) + ".png");
                small.Save(f, ImageFormat.Png);
                dimGuardadas++;
            }
            catch { }
        }
    }

    static partial class GameProfiles
    {
        const double DimIconMax = 30, DimIconMargen = 18, DimIconLuz = 40;

        // El juego cuyo icono casa con este icono oscurecido (factor k de las franjas): por perfil, la escala s (por minimos cuadrados) que
        // mejor lo lleva a cada icono guardado, entre 0,6/k y 1,6/k; la diferencia con esa escala. Solo uno claro: el mejor por debajo de
        // DimIconMax y el siguiente (otro juego) a DimIconMargen o mas
        public static string FindByDimIcon(double[] icon, double k, out double best, out double second, out double scale)
        {
            best = second = 999; scale = 0;
            if (icon == null || k <= 0) return null;
            return FindByScaledIcon(icon, 0.6 / k, 1.6 / k, k, out best, out second, out scale);
        }

        // (2.2.18) lo mismo con la escala entre smin y smax (luz: el factor con el que se mira si el icono es casi negro)
        public static string FindByScaledIcon(double[] icon, double smin, double smax, double k, out double best, out double second, out double scale)
        {
            best = second = 999; scale = 0;
            if (icon == null || k <= 0) return null;
            double ii = 0, suma = 0;
            foreach (double v in icon) { ii += v * v; suma += v; }
            // (un icono casi negro -FINAL FANTASY VII, Kingdom Come- no se distingue de otro oscuro: ni se lee ni gana; el oscuro guardado
            // si cuenta como rival. Probado con los iconos guardados del usuario, k 0,2-0,85 y ruido +-10: 0 juegos sin icono tomados por otro)
            if (ii <= 0 || suma / icon.Length / k < DimIconLuz) return null;
            string bestName = null;
            lock (sync)
            {
                Load();
                foreach (GameProfile p in list)
                {
                    double pd = 999, ps = 0;
                    foreach (double[] r in p.Icons)
                    {
                        if (r == null || r.Length != icon.Length) continue;
                        double ir = 0;
                        for (int i = 0; i < icon.Length; i++) ir += icon[i] * r[i];
                        double s = Math.Max(smin, Math.Min(smax, ir / ii));
                        double sum = 0;
                        for (int i = 0; i < icon.Length; i++) sum += Math.Abs(Math.Min(255, icon[i] * s) - r[i]);
                        double d = sum / icon.Length, rl = 0;
                        foreach (double v in r) rl += v;
                        if (rl / r.Length < DimIconLuz) d = Math.Max(d, DimIconMax);
                        if (d < pd) { pd = d; ps = s; }
                    }
                    if (pd < best) { second = best; best = pd; scale = ps; bestName = p.Name; }
                    else if (pd < second) second = pd;
                }
            }
            return best < DimIconMax && second - best >= DimIconMargen ? bestName : null;
        }
    }
}
