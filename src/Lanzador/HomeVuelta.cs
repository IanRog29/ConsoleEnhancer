using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ConsoleEnhancer
{
    // 2.2.17 (log 05-12 12:49:17-18, con la 2.2.16; el usuario: "SIGUE PASANDO AL CAMBIAR RAPIDO"): de DRAGON QUEST XI al HOME, el cursor a
    // Ocarina y A en ~0,5 s. El HOME sin atenuar estuvo a la vista 17,34-17,85: la captura de jugando que lo detecto y una del HOME a 4K;
    // luego atenuado, y las capturas atenuadas (logs\home_atenuado) no enseñan que casilla esta elegida (ni el nombre cian ni el recuadro:
    // el reconocimiento de la 2.2.16 no tiene con que). Ahora:
    //  - la captura de jugando que detecta el HOME tambien lee su casilla por el icono (sin OCR). Si es otro juego que el que estaba en
    //    marcha (el cursor ya se ha movido), es la seleccion al entrar en el HOME. Si es el de antes, nada (el HOME se abre en el)
    //  - los primeros HomeRapidoS del HOME de vuelta, una captura cada 0,1 s (antes 0,2: el cursor puede estar en la casilla elegida
    //    menos de 0,2 s antes de pulsar A)
    //  - para medir: las capturas de esos primeros segundos (y la de la deteccion) en logs\home_vuelta (como mucho 30 por sesion)
    partial class TrayApp
    {
        const double HomeRapidoS = 4, HomeRapidoEvery = 0.1, DetSelS = 1.5;
        string detSel;                          // la casilla leida en la captura de jugando que vio el HOME
        DateTime detSelAt = DateTime.MinValue;
        int vueltaGuardadas;

        // AnalyzeGrab, jugando, con el nombre cian y las franjas del HOME
        void DeteccionCasilla(double[] icono)
        {
            if (icono == null) return;
            GameProfile g = GameProfiles.FindByIcon(icono);
            if (g == null) return;
            detSel = g.Name;
            detSelAt = DateTime.Now;
        }

        // EnterHomeNative (con homeSync), tras poner la visita a cero
        void DeteccionSiembra()
        {
            string g = detSel;
            DateTime at = detSelAt;
            detSel = null;
            if (g == null || (DateTime.Now - at).TotalSeconds > DetSelS) return;
            if (!string.IsNullOrEmpty(curGame) && GameProfiles.SameGame(g, curGame))
            {
                Log.Write("HOME: al verlo jugando, el cursor en \"" + g + "\" (el juego de antes)");
                return;
            }
            homeGame = g;
            homeIcon = null;
            homeDock = false;
            labelNoName = false;
            ultimaSel = g; ultimaSelIcon = null; ultimaSelAt = DateTime.Now; huecoSel = 0;
            Log.Write("HOME: seleccionado \"" + g + "\" (visto ya en la captura de jugando que detecto el HOME: el cursor se movio enseguida)");
        }

        double HomeRapido(DateTime now, double every)
        {
            return homeListoAt != DateTime.MinValue && (now - homeListoAt).TotalSeconds < HomeRapidoS ? Math.Min(every, HomeRapidoEvery) : every;
        }

        // AnalyzeGrab: las capturas de los primeros segundos de vuelta en el HOME (y la de jugando que lo detecta), para ver que se ve
        void GuardaVuelta(Bitmap small, bool detecta, string leido)
        {
            if (vueltaGuardadas >= 50 || small == null) return;
            if (!detecta && (homeListoAt == DateTime.MinValue || (DateTime.Now - homeListoAt).TotalSeconds > 4.5)) return;
            try
            {
                string dir = Path.Combine(Ce.EngineLogDir, "home_vuelta");
                Directory.CreateDirectory(dir);
                string f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + (detecta ? "_detecta" : "") + "_" +
                                        (string.IsNullOrEmpty(leido) ? "sin" : GameNames.Key(leido)) + ".png");
                small.Save(f, ImageFormat.Png);
                vueltaGuardadas++;
            }
            catch { }
        }
    }
}
