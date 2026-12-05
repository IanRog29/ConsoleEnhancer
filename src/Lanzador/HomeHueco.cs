using System;
using System.Diagnostics;

namespace ConsoleEnhancer
{
    // 2.2.8 (log 05-12 12:02-12:03; el usuario: "en switch me pasa lo mismo que pasaba en ps5"): al volver al HOME de la Switch 2 desde
    // DRAGON QUEST XI, la app paso el HOME a 4K y cambio de motor (la cadena de generacion 60 -> 0: un motor nuevo detras, ~5 s) y luego
    // 3 s de margen (el motor que se va, a la espera). En esos ~7 s no se leyo ni una captura del HOME: se eligio otro juego sin verlo y
    // se entro "sin identificar, con los ajustes de ahora" (los de DRAGON QUEST XI). Ahora:
    //  - en el HOME, con el motor cambiandose detras (relevo, o el margen de 3 s del que pasa a la espera), se sigue capturando;
    //  - lo que deje el HOME sin leer mas de HuecoHomeS se apunta y, si se entra sin haber visto la casilla, el perfil general de la
    //    consola en vez de los ajustes del juego de antes (como la PS5 / Xbox tras un hueco: MenuPs5.cs, VISITA CON HUECO)
    partial class TrayApp
    {
        const double HuecoHomeS = 1.5;
        DateTime homeUltimaCaptura = DateTime.MinValue;
        double homeHuecoS;          // el hueco mas largo sin capturas en esta visita al HOME (0 = ninguno)
        string homeHuecoPor;        // por que no se capturaba

        // En el HOME de la Switch 2 con un relevo de motor en curso o el margen del motor que pasa a la espera: el HOME ya es el de 4K
        // (homeBusy acabado) y la captura es la misma; lo que cambia es el motor detras
        bool HomeEnCambioDeMotor
        {
            get
            {
                if (!InHome || !Consolas.Actual.TieneHome || homeBusy || homeSwitching || relaunchSize != null) return false;
                if (relevo != null) return true;
                Stopwatch sw = standbyAskedSw;
                return sw != null && sw.Elapsed.TotalSeconds < 3.5;
            }
        }

        // 2.2.15 (log 05-12 12:38:47-50, con la 2.2.14: de DQ XI al HOME, cursor a otro juego y A en ~1,9 s): el HOME a 4K estaba listo a
        // los 0,2 s, pero tras el cambio de captura habia 1 s de margen "para que vuelva el ritmo" sin capturas y luego una cada 0,5 s: la
        // primera llego con la casilla ya ampliandose. Ahora, los primeros HomeProntoS del HOME de vuelta, sin ese margen y cada
        // HomeProntoEvery (el ritmo da igual en el HOME: no se juega)
        const double HomeProntoS = 4, HomeProntoEvery = 0.2;
        DateTime homeListoAt = DateTime.MinValue;   // el HOME a 4K listo (StartHomeSwitch)

        bool HomePronto(DateTime now)
        {
            return InHome && Consolas.Actual.TieneHome && !homeBusy && !homeSwitching && relaunchSize == null &&
                   homeListoAt != DateTime.MinValue && (now - homeListoAt).TotalSeconds < HomeProntoS;
        }

        // RequestGrab: una captura pedida en el HOME
        void HuecoHomeMira(DateTime now)
        {
            if (!InHome || !Consolas.Actual.TieneHome) { homeUltimaCaptura = DateTime.MinValue; return; }
            if (homeUltimaCaptura != DateTime.MinValue)
            {
                double s = (now - homeUltimaCaptura).TotalSeconds;
                if (s > HuecoHomeS && s > homeHuecoS)
                {
                    homeHuecoS = Math.Round(s, 1);
                    Log.Write("HOME: " + homeHuecoS.ToString(System.Globalization.CultureInfo.InvariantCulture) + " s sin leerlo (" + (homeHuecoPor ?? "?") +
                              "): si se entra en un juego sin ver su casilla, no se supone el de antes");
                }
            }
            homeUltimaCaptura = now;
        }

        // GrabTick: en el HOME no se puede capturar ahora (por que, para el log del hueco)
        void HuecoHomeBloqueado(DateTime now, string por)
        {
            if (!InHome || !Consolas.Actual.TieneHome) return;
            homeHuecoPor = por;
            if (homeUltimaCaptura == DateTime.MinValue) homeUltimaCaptura = now;
        }

        // Al ver el HOME y al entrar en un juego
        void HuecoHomeOlvida()
        {
            homeUltimaCaptura = DateTime.Now;
            homeHuecoS = 0;
            homeHuecoPor = null;
            HomeZoomOlvida();   // (2.2.11, HomeZoom.cs)
        }
    }
}
