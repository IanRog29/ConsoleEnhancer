using System;
using System.Collections.Generic;
using System.Drawing;

namespace ConsoleEnhancer
{
    // 2.2.18 (logs 05-12 12:49:17 y 12:54:00, con la 2.2.16; el usuario: "salgo de un juego abro otro rapido y pasa"): de un juego al HOME, el
    // cursor a otro y A en ~0,5 s: la casilla elegida no sale en ninguna captura con su nombre, y el HOME atenuado no la marca. Pero las capturas
    // guardadas (logs\home_atenuado) enseñan dos cosas: en el HOME (atenuado o no) los iconos de TODAS las casillas se reconocen (a 2-8 de su
    // icono guardado, el siguiente juego a mas de 30), y cuando la casilla elegida empieza a ampliarse para arrancar, la franja de debajo de la
    // fila (y 230-250 en 640x360, fondo liso: 19 de luz) se aclara SOLO bajo ella (33-38, x 170-338: la casilla de DRAGON QUEST XI, centro 254).
    // Asi que la casilla que arranca se ve por esa franja, y su juego, por el icono de encima
    partial class TrayApp
    {
        const int ArrY0 = 230, ArrY1 = 250;       // la franja de debajo de la fila de casillas (640x360)
        const double ArrSobre = 8;                // luz por encima del fondo de la franja
        const int ArrAnchoMin = 90, ArrAnchoMax = 230;
        string arrSel;                            // el juego de la casilla que arranca (null = ninguno)
        DateTime arrSelAt = DateTime.MinValue;
        string arrDiag;

        // AnalyzeGrab: en el HOME, una captura sin el nombre cian (atenuada o no)
        void HomeArranqueMira(Bitmap small)
        {
            string diag;
            int cx = ArranqueCx(small, out diag);
            if (cx < 0) return;
            double[] icon = HomeLabel.Icon(small, cx);
            double d, d2, s2;
            string g2 = GameProfiles.FindByScaledIcon(icon, 0.8, 4.0, 0.6, out d, out d2, out s2);
            System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
            arrDiag = diag + ", icono a " + d.ToString("0.0", ci) + (d2 < 900 ? ", el siguiente a " + d2.ToString("0.0", ci) : "");
            if (g2 == null) { Log.Write("HOME: una casilla arrancando sin reconocer su icono (" + arrDiag + ")"); return; }
            arrSel = g2;
            arrSelAt = DateTime.Now;
        }

        // --test-arranque=<carpeta>: cada PNG de 640x360 de la carpeta (logs\home_atenuado, logs\home_vuelta): la casilla que arranca y su juego
        internal static string PruebaArranque(string dir)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            // (los perfiles de la carpeta de datos de esas capturas: <datos>\logs\home_atenuado -> <datos>\games, solo para leerlos)
            string juegos = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, @"..\..\games"));
            bool otros = System.IO.File.Exists(System.IO.Path.Combine(juegos, "game_icons.txt"));
            if (otros) { GameProfiles.PruebaDir(juegos); sb.Append("Perfiles de ").Append(juegos).Append("\r\n"); }
            try
            {
            foreach (string f in System.IO.Directory.GetFiles(dir, "*.png"))
            {
                using (Bitmap b = new Bitmap(f))
                using (Bitmap small = new Bitmap(b))
                {
                    string diag;
                    int cx = ArranqueCx(small, out diag);
                    string g = null; double d = 0, d2 = 0, s2;
                    if (cx >= 0) g = GameProfiles.FindByScaledIcon(HomeLabel.Icon(small, cx), 0.8, 4.0, 0.6, out d, out d2, out s2);
                    sb.Append(System.IO.Path.GetFileName(f)).Append(": ").Append(cx < 0 ? "nada (" + diag + ")" : "x " + cx + " -> " + (g ?? "?") +
                              " (" + diag + ", icono a " + Math.Round(d, 1) + ", siguiente " + Math.Round(d2, 1) + ")").Append("\r\n");
                }
            }
            }
            finally { if (otros) GameProfiles.FinPrueba(); }
            return sb.ToString();
        }

        // El centro de la casilla que se amplia para arrancar, o -1
        static int ArranqueCx(Bitmap small, out string diag)
        {
            diag = "";
            if (small == null || small.Width != 640 || small.Height != 360) { diag = "no es de 640x360"; return -1; }
            int stride;
            byte[] px = HomeLabel.Pixels(small, out stride);
            int W = 640;
            double[] col = new double[W];
            double[] azul = new double[W];
            for (int x = 0; x < W; x++)
            {
                double s = 0, bz = 0;
                for (int y = ArrY0; y < ArrY1; y++)
                {
                    int o = y * stride + x * 4;
                    int b = px[o], g = px[o + 1], r = px[o + 2];
                    s += (r + g + b) / 3.0;
                    if (b > r + 40 && g > r + 20) bz++;   // (cian: el "Cambiar de usuario" de la casilla en uso, no es el arranque)
                }
                col[x] = s / (ArrY1 - ArrY0);
                azul[x] = bz / (ArrY1 - ArrY0);
            }
            double[] orden = (double[])col.Clone();
            Array.Sort(orden);
            double fondo = orden[W / 2];
            // el tramo seguido mas largo por encima del fondo (huecos de hasta 4 columnas)
            int mejorA = -1, mejorB = -1, a = -1, ultimo = -10, fuera = 0;
            for (int x = 0; x < W; x++)
            {
                if (col[x] - fondo <= ArrSobre) continue;
                if (x - ultimo > 5) a = x;
                ultimo = x;
                if (mejorA < 0 || ultimo - a > mejorB - mejorA) { mejorA = a; mejorB = ultimo; }
            }
            if (mejorA < 0) { diag = "franja lisa"; return -1; }
            int ancho = mejorB - mejorA + 1;
            diag = "franja de debajo clara en x " + mejorA + "-" + mejorB + " (" + Math.Round(fondo) + " de fondo)";
            if (ancho < ArrAnchoMin || ancho > ArrAnchoMax) { diag += ": ancho " + ancho; return -1; }
            int dentro = 0; double cian = 0;
            for (int x = 0; x < W; x++)
            {
                bool caliente = col[x] - fondo > ArrSobre;
                if (x >= mejorA && x <= mejorB) { if (caliente) dentro++; cian += azul[x]; }
                else if (caliente) fuera++;
            }
            if (dentro < ancho * 0.7 || fuera > 12 || cian / ancho > 0.05) { diag += ": dentro " + dentro + ", fuera " + fuera + ", cian " + Math.Round(cian / ancho, 2); return -1; }
            // (y hasta abajo de la franja: medido 29 contra 19 de fondo en y 245-250; el recuadro de la casilla seleccionada no baja tanto)
            double abajo = 0, abajoFondo = 0; int na = 0, nf = 0;
            for (int x = 0; x < W; x += 2)
                for (int y = 243; y < ArrY1; y++)
                {
                    int o = y * stride + x * 4;
                    double l = (px[o] + px[o + 1] + px[o + 2]) / 3.0;
                    if (x >= mejorA && x <= mejorB) { abajo += l; na++; } else { abajoFondo += l; nf++; }
                }
            if (na == 0 || nf == 0 || abajo / na - abajoFondo / nf < 5) { diag += ": abajo solo " + Math.Round(abajo / Math.Max(1, na) - abajoFondo / Math.Max(1, nf), 1); return -1; }
            return (mejorA + mejorB) / 2;
        }

        // DecideHomeNative y OutGrab (con homeSync): la casilla que arranca es la elegida
        void HomeArranqueAplica(DateTime now)
        {
            string g = arrSel;
            if (g == null) return;
            arrSel = null;
            if ((now - arrSelAt).TotalSeconds > 3) return;
            if (homeGame != null && GameProfiles.SameGame(homeGame, g)) return;
            string antes = homeGame;
            homeGame = g;
            homeIcon = null;
            homeShape = null;
            labelNoName = false;
            homeDock = false;
            homeDockSinNombre = false;
            string running = inUseGame ?? curGame;
            homeInUse = !string.IsNullOrEmpty(running) && GameProfiles.SameGame(g, running);
            ultimaSel = g; ultimaSelIcon = null; ultimaSelAt = now; huecoSel = 0;
            Log.Write("HOME: la casilla de \"" + g + "\" se amplia para arrancar (" + arrDiag + ")" +
                      (antes != null ? ", no \"" + antes + "\"" : "") + ": es el juego elegido");
        }
    }
}
