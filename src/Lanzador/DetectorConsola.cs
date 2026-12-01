// DetectorConsola.cs - 26-11-2026 (1.3.7). C# 5
//
// Quien dice a ConsolaDetectada (el contrato con la interfaz) que consola hay conectada a la capturadora: PS5, Xbox o Switch 2.
// La IDENTIFICACION ya la hace Consolas.cs (puntos por lo que se ve: la hora del menu de cada consola arriba, las frases de sus pantallas,
// el HOME de la Switch 2, la senal de video -tamaño, Hz, HDR- y la cadencia; con confirmacion por pruebas propias de cada consola y
// "dobla al segundo" para cambiar). Aqui no se repite nada de eso: se LEE (Consolas.Actual) y se le añade lo que faltaba para el contrato:
//  - Traduccion de la familia (ConsolaPerfil) a TipoConsola: solo PS5, las Xbox (Series / One) y la Switch 2; la PS4, la Switch 1 y "otra"
//    son Desconocida.
//  - HISTERESIS temporal: una consola distinta de la puesta tiene que verse ConfirmaTicks lecturas seguidas (1 por segundo) antes de cambiar;
//    Desconocida, mas aun (DesconocidaTicks): una identificacion buena no la pisa un parpadeo (el negro entre juegos, el cambio de entrada).
//  - La eleccion MANUAL del usuario (consola= distinto de auto, Consolas.Fija) manda sobre la automatica: se pone al momento y la
//    automatica no la cambia (Consolas ya no cambia la elegida; aqui ademas no se aplica ninguna espera).
//  - Se suscribe a Consolas.Cambiada (cambio de consola: lectura enseguida, sin esperar al segundo) y a un temporizador de 1 s.
// Iniciar() lo llama Consolas.Iniciar (al abrir la app) y Consolas.Configurar (la eleccion manual / auto), asi no hay que tocar a nadie mas.
using System;
using System.Threading;

namespace ConsoleEnhancer
{
    static class DetectorConsola
    {
        public const int ConfirmaTicks = 3;       // lecturas seguidas (1 s) de otra consola conocida para cambiar
        public const int DesconocidaTicks = 10;   // y de "ninguna conocida" para soltar una identificada

        static readonly object cerrojo = new object();
        static Timer reloj;
        static bool suscrito;
        static TipoConsola candidata = TipoConsola.Desconocida;
        static int vistas;

        // La traduccion de una consola de Consolas.cs al contrato (null = Desconocida)
        public static TipoConsola Traduce(ConsolaPerfil c)
        {
            if (c == null) return TipoConsola.Desconocida;
            string k = (c.Clave ?? "").ToLowerInvariant();
            if (k == "ps5") return TipoConsola.Ps5;
            if (k == "switch2") return TipoConsola.Switch2;
            if (k.StartsWith("xbox") || string.Equals(c.Familia, "xbox", StringComparison.OrdinalIgnoreCase)) return TipoConsola.Xbox;
            return TipoConsola.Desconocida;
        }

        public static void Iniciar()
        {
            lock (cerrojo)
            {
                if (!suscrito)
                {
                    suscrito = true;
                    Consolas.Cambiada += delegate (ConsolaPerfil antes, ConsolaPerfil nueva, string why) { Lee(true); };
                    reloj = new Timer(delegate (object o) { Lee(false); }, null, 1000, 1000);
                }
            }
            Lee(true);
        }

        // Un cambio de la eleccion manual / auto (Consolas.Configurar): se lee ya, si el detector ya esta en marcha
        public static void Reevalua() { if (suscrito) Lee(true); }

        // Una lectura. rapida = un cambio avisado por Consolas (ya confirmado alli: una sola lectura basta para otra consola conocida)
        static void Lee(bool rapida)
        {
            try
            {
                TipoConsola leida = Traduce(Consolas.Actual);
                bool manual = Consolas.Fija;
                TipoConsola ahora = ConsolaDetectada.Actual;
                lock (cerrojo)
                {
                    if (leida == ahora) { candidata = leida; vistas = 0; return; }
                    if (manual) { candidata = leida; vistas = 0; }   // lo que el usuario eligio manda, sin esperas
                    else
                    {
                        if (leida != candidata) { candidata = leida; vistas = 0; }
                        vistas++;
                        int hacen = leida == TipoConsola.Desconocida && ahora != TipoConsola.Desconocida ? DesconocidaTicks : (rapida && leida != TipoConsola.Desconocida ? 1 : ConfirmaTicks);
                        if (vistas < hacen) return;
                        vistas = 0;
                    }
                }
                Log.Write("Consola detectada: " + leida + " (antes " + ahora + (manual ? "; elegida a mano" : "") + ")");
                ConsolaDetectada.Fijar(leida);
            }
            catch (Exception ex) { Log.Error("DetectorConsola", ex); }
        }
    }
}
