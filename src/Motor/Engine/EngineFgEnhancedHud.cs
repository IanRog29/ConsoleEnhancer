using System;

namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedHud.cs - 25-11-2026 (1.3.5 ronda 12, EFG). Enhanced FG modo calidad: la interfaz quieta (barras de vida, brujula, iconos
    // de armas, marcadores...) ya no se arrastra con el fondo al mover la camara.
    // Lo visto (motor con video real a base 30, efg_volcado): al girar, una barra fina de la interfaz (la de vida de Fallout 4, los iconos
    // blancos de armas de CS2) salia copiada en estelas a lo largo del giro en las inventadas. Causa: en la inventada (EfgShaders.Fin) cada
    // punto mira los 4 vectores de la eleccion de alrededor; el del fondo, junto a la interfaz, toma sus dos muestras (anterior en x - T M,
    // actual en x + (1 - T) M) y si las dos caen en la interfaz quieta (una barra horizontal con un giro horizontal: siempre) "casan" y gana:
    // la barra se pinta donde no esta. La eleccion (Sel) ya castiga eso a un cuarto de resolucion, pero la inventada no lo miraba punto a punto.
    // Arreglo (FOpts 8, solo al interpolar): un candidato que se mueve (> 1,5 puntos de la salida) y cuya muestra cae en la interfaz quieta
    // (St: quieta con borde, o la interfaz de ahora del paneo plano) mientras este punto no lo es: con las dos en la interfaz no vale (coste +1);
    // con una, se usa solo la otra (lo que la interfaz tapaba en esa real), con un coste fijo efg_hud_fin_coste.
    // Lo mismo con una muestra que cae fuera de la imagen (FOpts 16, efg_borde_fin): lo que entra por el borde en un giro salia en estelas
    // horizontales / verticales (la muestra de fuera repite la ultima columna o fila del borde); ahora, de la real en la que si esta.
    // efg_hud_fin=1 y efg_borde_fin=1 de serie (0 = como la 1.3.4).
    partial class Settings
    {
        public bool EfgHudFin = true, EfgBordeFin = true;
        public float EfgHudFinCost = 0.03f;

        bool ApplyEfgHud(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "efg_hud_fin": EfgHudFin = B(val); return true;
                case "efg_borde_fin": EfgBordeFin = B(val); return true;
                case "efg_hud_fin_coste": EfgHudFinCost = (float)Math.Max(0, Math.Min(1, D(val))); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        uint EfgHudFinOpts() { return (s.EfgHudFin ? 8u : 0u) | (s.EfgBordeFin ? 16u : 0u); }
    }
}
