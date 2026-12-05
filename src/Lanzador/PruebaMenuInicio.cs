using System;
using System.IO;
using System.Text;

namespace ConsoleEnhancer
{
    // 2.2.4 (el usuario: "he cambiado rapidamente de un juego de PS5 a otro y se seguia pensando que estaba en el primero"): la entrada al
    // menu jugando (MaquinaMenu.Observa) con la hora a la vista. Un menu rapido encima del juego (centro de control) sigue pidiendo 4 s quieto
    // o 20 s con el juego moviendose; el inicio de la PS5 (la etiqueta del juego en foco o sus pestañas: InicioAhora) entra enseguida,
    // aunque el fondo animado de la hub del juego se mueva. Sin imagenes: lecturas hechas a mano. --test-menu-inicio=<informe>
    static class PruebaMenuInicio
    {
        static LecturaMenu Menu(bool movida, bool fuerte)
        {
            LecturaMenu l = new LecturaMenu();
            l.Vista = VistaMenu.Menu; l.Hora = "11:25"; l.Fuerte = fuerte; l.Cambia = movida ? 0.6 : 0.05;
            return l;
        }

        static LecturaMenu Juego()
        {
            LecturaMenu l = new LecturaMenu();
            l.Vista = VistaMenu.Juego; l.Cambia = 0.6;
            return l;
        }

        // Capturas cada 0,25 s jugando; inicio(i) = InicioAhora en la captura i. Devuelve a los cuantos segundos entra (-1: nunca en "total")
        static double Entra(bool movida, bool fuerte, Func<int, bool> inicio, double total, Func<int, bool> juego)
        {
            MaquinaMenu m = new MaquinaMenu();
            DateTime t0 = new DateTime(2026, 12, 5, 11, 25, 0);
            for (int i = 0; i * 0.25 <= total; i++)
            {
                DateTime t = t0.AddSeconds(i * 0.25);
                bool j = juego != null && juego(i);
                m.InicioAhora = !j && inicio(i);
                int d = m.Observa(j ? Juego() : Menu(movida, fuerte), t, false);
                if (d > 0) return i * 0.25;
            }
            return -1;
        }

        // Una imagen dibujada (0: degradado en horizontal con bandas; 1: tablero) y su firma de portada
        static double[] FirmaDe(int tipo)
        {
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(640, 360, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                for (int y = 0; y < b.Height; y++)
                    for (int x = 0; x < b.Width; x++)
                    {
                        int v = tipo == 0 ? (x * 255 / b.Width + ((y / 60) % 2) * 40) % 256 : (((x / 80) + (y / 90)) % 2 == 0 ? 230 : 30);
                        b.SetPixel(x, y, System.Drawing.Color.FromArgb(v, (v * 7) % 256, 255 - v));
                    }
                return PortadasConsola.Firma(b);
            }
        }

        // La comprobacion de la salida sin foco (VueltaOArranque con la consola de candidato): 20 capturas en 6 s y el plazo vencido
        static string Salida(bool ciega, double[] antes, double[] despues)
        {
            DateTime t0 = new DateTime(2026, 12, 5, 11, 39, 50);
            VueltaOArranque v = new VueltaOArranque("PS5: Rocket League", ConsolaPerfil.NombrePerfilConsola, new System.Collections.Generic.List<double[]> { antes }, t0);
            v.Ciega = ciega;
            v.EnSalida = true;
            v.DudaAlSalir(t0);
            v.EnSalida = false;
            for (int i = 1; i <= 20 && (v.Decision == null || v.Provisional); i++) v.Observa(t0.AddSeconds(i * 0.3), despues, false, false, null, false);
            if (v.Decision == null || v.Provisional) v.Vence(t0.AddSeconds(200));
            return v.Decision;
        }

        // (2.2.19) la salida comprobada sin hueco con el foco en el juego en marcha (MenuPs5Salir -> SalidaSinFoco): despues, negro / sin señal /
        // una pantalla de la consola (el aviso de cerrar el juego) en cada captura
        static string SalidaCon(double[] antes, double[] despues, bool sinSenal, bool tenue, bool pantalla)
        {
            return SalidaSeq(antes, delegate (int i) { return despues; }, delegate (int i) { return sinSenal; }, tenue, pantalla);
        }

        // (2.2.19) captura i (1-20, cada 0,3 s): su firma y si es "sin señal"
        static string SalidaSeq(double[] antes, Func<int, double[]> firma, Func<int, bool> sinSenal, bool tenue, bool pantalla)
        {
            DateTime t0 = new DateTime(2026, 12, 5, 13, 0, 0);
            VueltaOArranque v = new VueltaOArranque("Xbox Series: Forza Horizon 5", ConsolaPerfil.NombrePerfilConsola, new System.Collections.Generic.List<double[]> { antes }, t0);
            v.FocoDudoso = true;
            v.EnSalida = true;
            v.DudaAlSalir(t0);
            v.EnSalida = false;
            for (int i = 1; i <= 20 && (v.Decision == null || v.Provisional); i++) v.Observa(t0.AddSeconds(i * 0.3), firma(i), sinSenal(i), tenue, null, pantalla);
            if (v.Decision == null || v.Provisional) v.Vence(t0.AddSeconds(200));
            return v.Decision;
        }

        public static int Run(string informe)
        {
            StringBuilder sb = new StringBuilder();
            int fallos = 0;
            Action<string, double, double, double> mira = delegate (string que, double got, double min, double max)
            {
                bool ok = min < 0 ? got < 0 : got >= min && got <= max;
                if (!ok) fallos++;
                sb.Append(ok ? "  OK    " : "  FALLO ").Append(que).Append(": ").Append(got < 0 ? "no entra" : "entra a los " + got.ToString("0.00") + " s").Append("\r\n");
            };
            Func<int, bool> nunca = delegate (int i) { return false; };
            Func<int, bool> primera = delegate (int i) { return i == 0; };
            Func<int, bool> tercera = delegate (int i) { return i == 2; };
            mira("centro de control con el juego moviendose detras, 15 s: no es el inicio", Entra(true, true, nunca, 15, null), -1, -1);
            mira("centro de control quieto (juego en pausa), 3 s: no", Entra(false, true, nunca, 3, null), -1, -1);
            mira("centro de control quieto, 6 s: entra pasados los 4 s", Entra(false, true, nunca, 6, null), 4, 4.5);
            mira("inicio de la PS5 con la hub animada, etiqueta leida en la primera captura: entra enseguida", Entra(true, true, primera, 5, null), 0, 0.5);
            mira("inicio con la hub animada, etiqueta en la tercera captura: entra con ella", Entra(true, false, tercera, 5, null), 0.5, 0.75);
            mira("inicio quieto, hora fuerte y etiqueta: una captura basta", Entra(false, true, primera, 5, null), 0, 0);
            // (la visita se corta con una imagen de juego: lo del inicio no pasa a la siguiente visita)
            mira("etiqueta en la primera visita, juego, luego centro de control moviendose 10 s: no",
                 Entra(true, true, primera, 10, delegate (int i) { return i == 1; }), -1, -1);
            // (2.2.4, VISITA CON HUECO) la salida sin foco: de serie (2.2.2) una imagen distinta no cambia el juego; a ciegas (un hueco sin
            // capturas tras la ultima etiqueta), si: se ha arrancado otro (los ajustes generales hasta saber cual). La imagen de antes: sigue
            Action<string, string, string> igual = delegate (string que, string got, string quiero)
            {
                bool ok = got == quiero;
                if (!ok) fallos++;
                sb.Append(ok ? "  OK    " : "  FALLO ").Append(que).Append(": ").Append(got ?? "(nada)").Append(ok ? "" : " (se esperaba " + (quiero ?? "(nada)") + ")").Append("\r\n");
            };
            double[] antes = FirmaDe(0), otra = FirmaDe(1);
            igual("sin foco, de serie, otra imagen al salir: sigue el de antes", Salida(false, antes, otra), "PS5: Rocket League");
            igual("sin foco tras un hueco, otra imagen al salir: otro juego (la consola)", Salida(true, antes, otra), ConsolaPerfil.NombrePerfilConsola);
            igual("sin foco tras un hueco, la misma imagen de antes: sigue el de antes", Salida(true, antes, antes), "PS5: Rocket League");
            // (2.2.19, Xbox y PS5) el foco en el juego en marcha en la ultima captura del menu, sin hueco, y A en otro juego enseguida
            double[] negro = new double[antes.Length];
            igual("2.2.19 foco en el de antes, la misma imagen al salir: se ha vuelto a el", SalidaCon(antes, antes, false, false, false), "Xbox Series: Forza Horizon 5");
            igual("2.2.19 foco en el de antes, negro al salir (cargando otro): la consola", SalidaCon(antes, negro, false, true, false), ConsolaPerfil.NombrePerfilConsola);
            igual("2.2.19 foco en el de antes, sin señal al salir (cambio de modo de otro): la consola", SalidaCon(antes, negro, true, false, false), ConsolaPerfil.NombrePerfilConsola);
            igual("2.2.19 foco en el de antes, otra imagen al salir (la pantalla de arranque de otro): la consola", SalidaCon(antes, otra, false, false, false), ConsolaPerfil.NombrePerfilConsola);
            igual("2.2.19 foco en el de antes, negro 2 s (el HDMI al volver) y la imagen de antes: se ha vuelto a el",
                  SalidaSeq(antes, delegate (int i) { return i <= 7 ? negro : antes; }, delegate (int i) { return false; }, false, false), "Xbox Series: Forza Horizon 5");
            igual("2.2.19 foco en el de antes, sin señal 2 s y la imagen de antes: se ha vuelto a el",
                  SalidaSeq(antes, delegate (int i) { return i <= 7 ? negro : antes; }, delegate (int i) { return i <= 7; }, false, false), "Xbox Series: Forza Horizon 5");
            // (2.2.6) capturas de verdad: --test-menu-inicio=<informe>;<carpeta>. Las que se llaman *_inicio.png son el inicio de la PS5
            // (tienen que dar Menu en el menu: al abrir la app se empieza en el); las demas, al informe
            string[] pa = informe.Split(';');
            informe = pa[0];
            if (pa.Length > 1 && Directory.Exists(pa[1]))
                foreach (string f in Directory.GetFiles(pa[1], "*.png"))
                {
                    LecturaMenu l;
                    using (System.Drawing.Bitmap src = new System.Drawing.Bitmap(f))
                    using (System.Drawing.Bitmap full = new System.Drawing.Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                    {
                        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(full)) g.DrawImage(src, 0, 0, src.Width, src.Height);
                        DetectorMenu.OlvidaZonas();
                        l = DetectorMenu.Clasifica(full, File.GetLastWriteTime(f), Consolas.Ps5, true, true);
                    }
                    string n = Path.GetFileName(f);
                    bool inicio = n.EndsWith("_inicio.png");
                    bool ok = !inicio || l.Vista == VistaMenu.Menu;
                    if (!ok) fallos++;
                    sb.Append(inicio ? (ok ? "  OK    " : "  FALLO ") : "  (info) ").Append(n).Append(": ").Append(l.Vista).Append(l.Hora != null ? " (" + l.Hora + ")" : "")
                      .Append(l.Frase != null ? " \"" + l.Frase + "\"" : "").Append("\r\n");
                }
            Console.WriteLine(sb.ToString());
            string res = "Fallos: " + fallos + "\r\n" + sb.ToString();
            try { File.WriteAllText(informe, res, new UTF8Encoding(true)); } catch { }
            return fallos;
        }
    }
}
