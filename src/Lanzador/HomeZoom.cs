using System;
using System.Drawing;

namespace ConsoleEnhancer
{
    // 2.2.11 (log 05-12 12:16:55-12:17:22; el usuario: "abro un juego segun abro la app y se piensa que sigo en el menu"): recien abierta la
    // app, DRAGON QUEST XI seleccionado (en uso, sin saberlo aun la app) y A: la Switch 2 amplia su casilla hasta el juego. Esa animacion es
    // el HOME sin el nombre cian (con la hora arriba a la derecha) ~1 s: 3 capturas y "HOME: ningun juego seleccionado" -el cursor en la
    // barra de abajo- y lo que se abre desde la barra (eShop, ajustes) no es un juego: 20 s de juego creyendo que seguia en el HOME.
    //  - el HOME sin nombre que CAMBIA de una captura a otra no es el cursor en la barra de abajo (eso es el HOME quieto): es la casilla
    //    ampliandose (se esta entrando en el juego seleccionado) o una animacion; no cuenta para "ningun juego seleccionado";
    //  - y si aun asi se ha dado por la barra de abajo y fuera del HOME llega imagen de juego seguida (DockJuegoCapturas, >= 3 s), es un juego:
    //    se entra como sin identificar (el perfil general de la consola hasta reconocerlo)
    partial class TrayApp
    {
        double[] homeSinNombreThumb;
        DateTime homeSinNombreAt = DateTime.MinValue;
        bool homeZoomDicho, dockJuegoDicho;
        bool homeDockSinNombre;   // homeDock por 3 capturas del HOME sin nombre (no por una casilla de la consola ni "Ver más")
        const int DockJuegoCapturasExtra = 5;

        // Captura del HOME sin el nombre de ningun juego: ¿cambia respecto a la anterior asi (de hace menos de 1,5 s)?
        bool HomeSinNombreSeMueve(double[] t, DateTime now)
        {
            if (t == null) return false;
            double[] antes = homeSinNombreThumb;
            bool reciente = homeSinNombreAt != DateTime.MinValue && (now - homeSinNombreAt).TotalSeconds < 1.5;
            homeSinNombreThumb = t;
            homeSinNombreAt = now;
            if (t == null || antes == null || !reciente) return false;
            double d = HomeLabel.Diff(t, antes);
            if (d < HomeLabel.MoveMin) return false;
            if (!homeZoomDicho)
            {
                homeZoomDicho = true;
                Log.Write("HOME: sin el nombre y la imagen cambiando (" + d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) +
                          "): la casilla ampliandose al entrar en " + (homeGame != null ? "\"" + homeGame + "\"" : "el juego") +
                          " o una animacion, no el cursor en la barra de abajo: sigue seleccionado");
            }
            return true;
        }

        // DecideHomeNative con el cursor dado por la barra de abajo: imagen de juego seguida fuera del HOME = se ha entrado en un juego
        bool DockConJuego(DateTime now)
        {
            // (solo con la barra de abajo SUPUESTA por no ver el nombre -no una casilla de la consola, el Album, "Ver más"- y sin ninguna pantalla
            // de la consola en esta salida -elegir usuario, avisos-: lo de la barra de abajo de verdad, eShop o ajustes, no entra)
            if (!homeDock || !homeDockSinNombre || pickerSeen || pickerBefore || consoleSeenOut || outSince == DateTime.MinValue || noLabel < 1) return false;
            if (gameHits < cfg.EnterGrabs + DockJuegoCapturasExtra || (now - outSince).TotalSeconds < 3) return false;
            if (!dockJuegoDicho)
            {
                dockJuegoDicho = true;
                Log.Write("Fuera del HOME con el cursor dado por la barra de abajo, pero " + gameHits + " capturas seguidas de imagen de juego (" +
                          Ms(Math.Round((now - outSince).TotalSeconds, 1)) + " s): es un juego, no el eShop ni los ajustes");
            }
            return true;
        }

        // 2.2.12 (log 05-12 12:23:57-12:24:19, "otra vez el mismo fallo"): con otro juego suspendido, A en DRAGON QUEST XI: el nombre cian
        // desaparece ~1-3 s con el HOME QUIETO (no se amplia: la consola prepara el aviso) y luego el HOME atenuado con el aviso de cerrar el
        // suspendido. Esas capturas quietas daban "ningun juego seleccionado" y se entraba 16,8 s despues como sin identificar. La barra de
        // abajo no lleva al HOME atenuado (salvo su boton de apagado, que lee DimRead): si lo primero fuera del HOME es el HOME atenuado y la
        // barra se supuso por no ver el nombre poco despues de leer una casilla (<= DockSelS), esa casilla sigue seleccionada
        const double DockSelS = 5;
        void DockRecuperaSel(int kind, DateTime now)
        {
            if (kind != KDim || !homeDock || !homeDockSinNombre || powerTile) return;
            string sel = ultimaSel;
            if (string.IsNullOrEmpty(sel) || ultimaSelAt == DateTime.MinValue || (now - ultimaSelAt).TotalSeconds > DockSelS) return;
            homeGame = sel;
            homeIcon = ultimaSelIcon;
            homeDock = false;
            homeDockSinNombre = false;
            string running = inUseGame ?? curGame;
            homeInUse = !string.IsNullOrEmpty(running) && GameProfiles.SameGame(sel, running);
            Log.Write("Fuera del HOME: el HOME atenuado (el aviso de cerrar el suspendido) " + Ms(Math.Round((now - ultimaSelAt).TotalSeconds, 1)) +
                      " s despues de leer \"" + sel + "\": no era el cursor en la barra de abajo (al pulsar A el nombre desaparece): sigue seleccionado");
        }

        // Al ver el HOME de nuevo (EnterHomeNative / HuecoHomeOlvida): los avisos otra vez
        void HomeZoomOlvida()
        {
            homeSinNombreThumb = null;
            homeSinNombreAt = DateTime.MinValue;
            homeZoomDicho = dockJuegoDicho = false;
        }
    }
}
