// ConsolaDetectada.cs - 26-11-2026 (1.3.7). C# 5
//
// CONTRATO entre el detector (agente 2: lo rellena) y la interfaz (agente 3: lo lee): que consola esta conectada a la capturadora. Una sola
// fuente de verdad, sin duplicar estados en la UI.
//  - Actual: PS5 / Xbox / Switch 2 / Desconocida, ya con histeresis (la fija el detector, ver DetectorConsola).
//  - Cambio: evento al cambiar Actual (se puede lanzar desde cualquier hilo: la UI debe pasarlo a su hilo).
//  - (2.1.0) Fuera los puentes de entrada (PuenteEncendido, HayPuenteActivo, PuentesCambio): Remote Play y la Entrada Anticipada, quitados.
using System;

namespace ConsoleEnhancer
{
    enum TipoConsola { Desconocida = 0, Ps5 = 1, Xbox = 2, Switch2 = 3 }

    static class ConsolaDetectada
    {
        static readonly object cerrojo = new object();
        static TipoConsola actual = TipoConsola.Desconocida;

        public static event Action<TipoConsola> Cambio;

        public static TipoConsola Actual { get { lock (cerrojo) return actual; } }

        public static void Fijar(TipoConsola nueva)
        {
            bool cambio;
            lock (cerrojo) { cambio = nueva != actual; actual = nueva; }
            if (cambio) { Action<TipoConsola> h = Cambio; if (h != null) h(nueva); }
        }
    }
}
