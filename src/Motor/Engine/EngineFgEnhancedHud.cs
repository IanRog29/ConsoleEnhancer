using System;
using ConsoleEnhancer.Motor.Native;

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
        // (1.3.11) efg_ocl (0 de serie, medido peor contra la verdad): 1 = donde las dos no casan, entera la no tapada (EfgShaders.Fin FOpts 32);
        // 2 = ademas sin sumar candidatos distintos al que mas pesa (FOpts 64)
        public int EfgOcl = 0;
        public float EfgHudFinCost = 0.03f;
        // (1.3.5, SOMBRAS) giros rapidos / bordes de personajes: limite de |vector| (fraccion del ancho entre dos reales), comprobacion
        // adelante-atras por punto (solo con los campos de efg_cerca) y borde de la interfaz quieta suave. 0 = como antes
        public bool EfgMagLim = true, EfgFb = true, EfgHudSuave = true;
        public float EfgMagMax = 0.30f;
        // (1.3.7) efg_lat_hud_estricto (1 de serie): en BAJA LATENCIA la interfaz quieta (St: quieta con borde) bloquea la extrapolacion: se
        // copia la actual tal cual. 0 = como antes (solo el candidato 0 barato y el borde suave)
        public bool EfgLatHudEstricto = true;
        // (1.3.13, EFG5) efg_lat_texto (1 de serie): en BAJA LATENCIA, el detalle que no cambia entre las dos reales (mismo color, con borde;
        // las letras de un aviso semitransparente, que St no ve porque su fondo se mueve) se copia de la actual y ningun vector que se mueve
        // coge su muestra de ahi. 0 = como antes
        public bool EfgLatTexto = true;
        // (1.3.13, EFG7) efg_lat_desenfoque: donde ningun candidato casa bien (coste minimo alto: lo que entra por el borde, movimientos
        // grandes) la inventada se mezcla con un desenfoque corto a lo largo del vector elegido (se ve como desenfoque de movimiento y no como
        // bloques rotos). 0 = como antes; n = fuerza (0-1,875). Medido (x2 desde 30 en baja latencia contra la real de un video a 60):
        // GTA V 24,66 -> 24,91 dB y rotos 8,77 -> 7,98 %; Fallout 4 24,22 -> 24,34-24,36 / 13,14 -> 12,84-12,90 %; Witcher 3 igual o +0,1.
        // Umbral 0,03 / 0,015 / 0 = +0,05 / +0,09 / +0,21 dB en GTA V; paso 0,0625 / 0,25 / 0,375 = -0,1 / igual / igual: de serie 1,875, 0, 0,125
        public float EfgLatDesenfoque = 1.875f;
        public float EfgLatDesenfoqueUmbral = 0f;   // efg_lat_desenfoque_umbral: el coste minimo desde el que empieza (0-0,075)
        public float EfgLatDesenfoqueLargo = 0.125f;   // efg_lat_desenfoque_largo: el paso de las 4 muestras, en vectores (0,0625-0,9375)
        // (1.3.13, EFG7) efg_lat_fundido=1: el detalle de efg_lat_texto tambien cuando funde (aviso que aparece / se va: el color cambia pero el
        // borde sigue en el mismo sitio y con el mismo signo en las dos reales). 0 = solo el detalle que no cambia. Medido: igual o +0,01-0,03 dB
        public bool EfgLatFundido = true;
        // (1.3.13, EFG7) efg_lat_texto_halo=1 (de serie): a 2 puntos de una letra quieta tambien la actual (el fondo del aviso entre letras;
        // sin esto el aviso de GTA V salia con renglones dobles al girar). Medido: igual (GTA V +0,01, Fallout 4 igual, Witcher 3 -0,04 / ruido). 0 = no
        public bool EfgLatTextoHalo = true;
        // (1.3.13, EFG7) efg_lat_compartido=1 (de serie): la gelatina de la inventada lee los vectores / colores de su grupo una vez, en
        // memoria compartida (mismo resultado, menos lecturas). Medido x2 / 60 1440p: sin DLSS 5 la inventada 4,46 -> 3,12 ms; con DLSS 5
        // (grafica saturada) inventadas tarde 1234 / 1261 -> 663 / 765. 0 = como antes
        public bool EfgLatCompartido = true;
        // (28-11, EFG8) lo mismo en el modo CALIDAD (EfgShaders.Fin): efg_cal_texto=1 el detalle quieto entre las dos reales (letras de avisos
        // semitransparentes) sale de la mezcla quieta y ningun vector que se mueve coge su muestra de ahi; efg_cal_desenfoque=n (0-1,875)
        // donde el mejor candidato casa mal, desenfoque corto a lo largo de su vector de las dos reales; efg_cal_desenfoque_largo = el paso.
        // Medido (x2 desde 30 contra la real de un video a 60, 2 pasadas): desenfoque 1,875 GTA V 26,61 / 26,68 -> 26,78 / 26,75 dB y rotos
        // 5,71 / 5,60 -> 5,28 / 5,29 %; Fallout 4 26,97 -> 27,17 dB y rotos 5,57 -> 5,01 %. Paso 0,25: peor (27,03). Texto: igual o +0,03-0,04
        // dB (Fallout 4 rotos 5,57 -> 5,42 %), para las letras de los avisos. Las dos juntas (29-11): GTA V 26,62 -> 26,82, Fallout 4 26,94 ->
        // 27,14, Witcher 3 32,90 -> 33,04 dB. PERO cuestan: x3 / 40 1440p con DLSS 5 la inventada ~2,7 -> 3,8-3,9 ms y saltadas ~50-90 ->
        // ~250 (texto solo 3,9-4,5 ms / ~265; desenfoque solo 3,0 ms / ~170). De serie APAGADAS (0 / 0); para usarlas: efg_cal_texto=1
        // efg_cal_desenfoque=1.875 (solo se compilan si estan encendidas: EfgFinSrc)
        public bool EfgCalTexto = false;
        public float EfgCalDesenfoque = 0f, EfgCalDesenfoqueLargo = 0.125f;
        // (29-11) sin DLSS 5 la grafica va holgada y el desenfoque sale gratis (x3 / 40 1440p sin DLSS 5: inventada 3,9-4,2 -> 4,2 ms, tarde
        // 147-212 -> 166, saltadas 3-4 -> 10 de ~530; con el texto tambien, 6,0 ms: ese no). efg_cal_desenfoque_sin_dlss5=n: el que va sin
        // DLSS 5 cuando efg_cal_desenfoque=0 (con su sombreador aparte; con DLSS 5, nada: como antes). 0 = como antes tambien sin DLSS 5
        public float EfgCalDesenfoqueSinD5 = 1.875f;
        // (29-11, "sigue mejorando la calidad: bloques rotos, rayas dobles") efg_cal_eleccion=1: en el modo calidad y sin DLSS 5 (la grafica va
        // holgada), la eleccion mira los 3x3 bloques de alrededor y +-1 punto alrededor del elegido (efg_sel_vecinos / efg_sel_local) y el flujo
        // busca +-2 en los niveles gruesos (efg_busqueda). Medido (x2 desde 30 contra la real de un video a 60, 1080p): GTA V 24,54 -> 24,66 dB y
        // rotos 7,17 -> 6,81 %; Witcher 3 33,77 -> 33,82 dB, rotos 0,337 -> 0,325 %; Fallout 4 27,38 -> 27,41 dB, rotos 4,99 -> 5,02 %. Coste
        // (x3 / 40, salida 1440p, sin DLSS 5): inventada 1,84 -> 2,07 ms, flujo igual, tarde 1 -> 2 y saltadas 3-4 -> 2-3 de ~580 (ruido).
        // Con DLSS 5 o en baja latencia, nada (como antes). 0 = como antes
        public bool EfgCalEleccion = true;
        // (29-11, agente 2002) efg_cal_parche=1: en la inventada sin DLSS 5 (modo calidad) cada candidato se juzga por el parecido de sus dos
        // muestras en un parche (el punto y 4 a +-efg_cal_parche_radio puntos, el centro pesa efg_cal_parche_centro), no en un punto. 0 = como antes
        // (29-11, agente 2002) efg_cal_texto2=1: en la inventada sin DLSS 5 (modo calidad) las letras e iconos quietos de un aviso SEMITRANSPARENTE
        // (su fondo cambia con el juego de debajo) no se arrastran con el fondo. 0 = como antes
        // (29-11, agente 2002) efg_cal_sigma: en la inventada del modo calidad (con y sin DLSS 5) los candidatos se mezclan con esta blandura en
        // vez de efg_sigma (0,012): con la de antes ganaba casi siempre uno solo aunque otro casara casi igual y el corte entre vecinos que
        // eligen distinto se veia como bloque roto. Medido (x2 desde 30 contra la real de un video a 60, 1080p, sin DLSS 5): 0,035 GTA V 24,56
        // -> 24,60 dB y rotos 7,08 -> 7,02 % (en la otra tanda de imagenes 24,66 -> 24,70 / 6,81 -> 6,75 %), Fallout 4 27,42 -> 27,46 dB y
        // rotos 4,97 -> 4,89 % (en el borde 3,94 -> 3,87 %), Witcher 3 33,82 -> 33,87 dB; 0,018 / 0,025 a medias, 0,05 / 0,07 igual o algo peor
        // en GTA V. Mismo coste (es una constante). En baja latencia no (medido igual o peor). 0 = como antes (efg_sigma)
        public float EfgCalSigma = 0.035f;
        public bool EfgCalTexto2 = false;   // (medido: GTA V +0,01 dB, Fallout 4 igual, Witcher 3 +0,04; el titulo del aviso de GTA V sale algo mejor pero no entero: de serie apagado)
        public int EfgCalParche = 0;   // (medido sin mejora: GTA V -0,04 dB, Fallout 4 +0,04, Witcher 3 -0,07; de serie apagado)
        public float EfgCalParcheR = 1.5f, EfgCalParcheC = 2f;
        // (29-11, agente 2002) efg_lat_parche: lo mismo en la BAJA LATENCIA (el punto y 4 a +-1,5 puntos). 1 = sin DLSS 5, 2 = siempre, 0 = como antes
        public int EfgLatParche = 0;   // (medido sin mejora: GTA V -0,01 a -0,05 dB, Fallout 4 igual, Witcher 3 0 a +0,07)
        // (28-11, EFG8) efg_cal_fin_global=1: en la inventada, el movimiento global de la camara (EFGGIRO) como 6o candidato. De serie 0:
        // medido peor (Fallout 4 con el desenfoque 27,17 -> 27,12 dB)
        public bool EfgCalFinGlobal = false;

        bool ApplyEfgHud(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "efg_mag_lim": EfgMagLim = B(val); return true;
                case "efg_mag_max": EfgMagMax = (float)Math.Max(0.05, Math.Min(0.95, D(val))); return true;
                case "efg_lat_hud_estricto": EfgLatHudEstricto = B(val); return true;
                case "efg_lat_texto": EfgLatTexto = B(val); return true;   // (1.3.13, EFG5)
                case "efg_lat_desenfoque": EfgLatDesenfoque = (float)Math.Max(0, Math.Min(1.875, D(val))); return true;   // (1.3.13, EFG7)
                case "efg_lat_desenfoque_umbral": EfgLatDesenfoqueUmbral = (float)Math.Max(0, Math.Min(0.075, D(val))); return true;   // (1.3.13, EFG7)
                case "efg_lat_desenfoque_largo": EfgLatDesenfoqueLargo = (float)Math.Max(0.0625, Math.Min(0.9375, D(val))); return true;   // (1.3.13, EFG7)
                case "efg_lat_fundido": EfgLatFundido = B(val); return true;   // (1.3.13, EFG7)
                case "efg_lat_texto_halo": EfgLatTextoHalo = B(val); return true;   // (1.3.13, EFG7)
                case "efg_lat_compartido": EfgLatCompartido = B(val); return true;   // (1.3.13, EFG7)
                case "efg_cal_fin_global": EfgCalFinGlobal = B(val); return true;   // (28-11, EFG8)
                case "efg_cal_texto":EfgCalTexto = B(val); return true;   // (28-11, EFG8)
                case "efg_cal_sigma": EfgCalSigma = (float)Math.Max(0, Math.Min(0.2, D(val))); return true;   // (29-11, agente 2002)
                case "efg_cal_texto2": EfgCalTexto2 = B(val); return true;   // (29-11, agente 2002)
                case "efg_cal_desenfoque": EfgCalDesenfoque = (float)Math.Max(0, Math.Min(1.875, D(val))); return true;   // (28-11, EFG8)
                case "efg_cal_desenfoque_sin_dlss5": EfgCalDesenfoqueSinD5 = (float)Math.Max(0, Math.Min(1.875, D(val))); return true;   // (29-11)
                case "efg_cal_eleccion": EfgCalEleccion = B(val); return true;   // (29-11)
                case "efg_lat_parche": EfgLatParche = Math.Max(0, Math.Min(2, I(val))); return true;   // (29-11, agente 2002)
                case "efg_cal_parche": EfgCalParche = Math.Max(0, Math.Min(1, I(val))); return true;   // (29-11, agente 2002)
                case "efg_cal_parche_radio": EfgCalParcheR = (float)Math.Max(0.5, Math.Min(4, D(val))); return true;
                case "efg_cal_parche_centro": EfgCalParcheC = (float)Math.Max(0, Math.Min(8, D(val))); return true;
                case "efg_cal_desenfoque_largo": EfgCalDesenfoqueLargo = (float)Math.Max(0.0625, Math.Min(0.9375, D(val))); return true;   // (28-11, EFG8)
                case "efg_fb": EfgFb = B(val); return true;
                case "efg_hud_suave": EfgHudSuave = B(val); return true;
                case "efg_hud_fin": EfgHudFin = B(val); return true;
                case "efg_borde_fin": EfgBordeFin = B(val); return true;
                case "efg_ocl": EfgOcl = Math.Max(0, Math.Min(2, I(val))); return true;
                case "efg_hud_fin_coste": EfgHudFinCost = (float)Math.Max(0, Math.Min(1, D(val))); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        // Para la baja latencia (EfgShaders de EngineFgEnhancedLatShaders.cs, Mode): bit 4 = limite de |M| (bits 24-31), bit 8 = borde suave.
        // Enganche: EngineFgEnhancedLat.cs linea 313, k[15] = ... | EfgLatSombrasMode()
        uint EfgLatSombrasMode()
        {
            uint o = 0;
            if (s.EfgMagLim) o |= 4u | ((uint)Math.Max(12, Math.Min(255, (int)(s.EfgMagMax * 256f))) << 24);
            if (s.EfgHudSuave) o |= 8u;
            if (s.EfgLatFantasma) o |= 16u;   // (1.3.7) sin fantasmas (rechazo YCoCg, desocluidos con el fondo vecino)
            if (s.EfgLatGelatina) o |= 32u;   // (1.3.7) vectores con filtro bilateral guiado por el color de la actual
            if (s.EfgLatHudEstricto) o |= 64u;   // (1.3.7) la interfaz quieta se copia de la actual sin extrapolar
            if (s.EfgLatTexto) o |= 128u;   // (1.3.13, EFG5) el detalle quieto entre las dos reales (letras de avisos semitransparentes) tampoco
            if (s.EfgLatTexto && s.EfgLatFundido) o |= 256u;   // (1.3.13, EFG7) tambien el que funde
            if (s.EfgLatTexto && s.EfgLatTextoHalo) o |= 1024u;   // (1.3.13, EFG7) y a 2 puntos de ellas
            if (s.EfgLatCompartido) o |= 512u;   // (1.3.13, EFG7) la gelatina con memoria compartida
            o |= (uint)Math.Max(0, Math.Min(15, (int)Math.Round(s.EfgLatDesenfoque * 8f))) << 16;   // (1.3.13, EFG7) bits 16-19
            o |= (uint)Math.Max(0, Math.Min(15, (int)Math.Round(s.EfgLatDesenfoqueUmbral * 200f))) << 20;   // (1.3.13, EFG7) bits 20-23 = umbral / 0,005
            o |= (uint)Math.Max(1, Math.Min(15, (int)Math.Round(s.EfgLatDesenfoqueLargo * 16f))) << 12;   // (1.3.13, EFG7) bits 12-15 = paso x 16
            return o;
        }

        uint EfgHudFinOpts()
        {
            uint o = (s.EfgHudFin ? 8u : 0u) | (s.EfgBordeFin ? 16u : 0u);
            if (s.EfgMagLim) o |= 0x100000u | ((uint)Math.Max(12, Math.Min(255, (int)(s.EfgMagMax * 256f))) << 24);
            if (s.EfgFb && EfgCercaOn()) o |= 0x200000u;   // t6 / t7 solo estan enlazadas con los campos de CERCA
            if (s.EfgHudSuave) o |= 0x400000u;
            if (s.EfgCalTexto || (s.EfgCalTexto2 && EfgDsfSinD5Ahora)) o |= 128u;   // (28-11, EFG8; 29-11 agente 2002: efg_cal_texto2 sin DLSS 5)
            if (s.EfgCalFinGlobal) o |= 0x80000u;   // (28-11, EFG8)
            o |= (uint)Math.Max(0, Math.Min(15, (int)Math.Round(EfgDsfAhora() * 8f))) << 8;   // (28-11, EFG8) bits 8-11 (29-11: EfgDsfAhora)
            o |= (uint)Math.Max(1, Math.Min(15, (int)Math.Round(s.EfgCalDesenfoqueLargo * 16f))) << 12;   // (28-11, EFG8) bits 12-15
            return o;
        }

        // (28-11, EFG8) EfgShaders.Fin con solo lo nuevo que esta encendido (aun apagado por FOpts, compilado costaba: x3 / 40 con DLSS 5
        // la inventada 2,6 -> 4,3 ms y 3-4 veces mas saltadas)
        string EfgFinSrc() { return EfgFinSrc(s.EfgCalDesenfoque > 0); }
        string EfgFinSrc(bool dsf)
        {
            string d = (s.EfgCalTexto ? "#define CAL_TEXTO 1\n" : "") + (s.EfgCalFinGlobal ? "#define CAL_GLOBAL 1\n" : "") + (dsf ? "#define CAL_DSF 1\n" : "");
            // (29-11, agente 2002) efg_cal_parche: el parecido en un parche, solo en la inventada sin DLSS 5 (la del desenfoque, grafica holgada)
            // (29-11, agente 2002) efg_cal_texto2: las letras de avisos semitransparentes, solo en la inventada sin DLSS 5
            if (dsf && s.EfgCalTexto2) d += (s.EfgCalTexto ? "" : "#define CAL_TEXTO 1\n") + "#define CAL_TEXTO2 1\n";
            if (dsf && s.EfgCalParche > 0) d += "#define CAL_PARCHE 1\n#define PARCHE_R " + s.EfgCalParcheR.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture) + "\n#define PARCHE_C " + s.EfgCalParcheC.ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture) + "\n";
            return d + EfgShaders.Fin;
        }
        // (29-11) la inventada aparte con el desenfoque, para sin DLSS 5 (EfgPsos la crea si hace falta)
        bool EfgDsfAparte { get { return s.EfgCalDesenfoque <= 0 && s.EfgCalDesenfoqueSinD5 > 0; } }
        bool EfgDsfSinD5Ahora { get { return EfgDsfAparte && !s.Nr && psoEfgFinDsf != null; } }
        // el desenfoque de esta inventada: el pedido; si no, sin DLSS 5, efg_cal_desenfoque_sin_dlss5
        float EfgDsfAhora() { return s.EfgCalDesenfoque > 0 ? s.EfgCalDesenfoque : EfgDsfSinD5Ahora ? s.EfgCalDesenfoqueSinD5 : 0f; }
        ID3D12PipelineState EfgFinPso() { return EfgDsfSinD5Ahora ? psoEfgFinDsf : psoEfgFin; }
        // (29-11, efg_cal_eleccion) la eleccion y el flujo mas finos: solo en el modo calidad y sin DLSS 5
        // (29-11, agente 2002) efg_lat_parche
        bool EfgLatParcheAhora { get { return s.EfgLatParche >= 2 || (s.EfgLatParche == 1 && !s.Nr); } }
        bool EfgCalElecAhora { get { return s.EfgCalEleccion && !s.Nr && s.EfgMode == 0; } }
        uint EfgSelBusca() { int loc = Math.Max(0, Math.Min(3, s.EfgSelLocal)); bool vec = s.EfgSelVecinos; if (EfgCalElecAhora) { loc = Math.Max(loc, 1); vec = true; } return (uint)loc | (vec ? 256u : 0u); }
        uint EfgFlujoBusca() { return (uint)(EfgCalElecAhora ? Math.Max(2, s.EfgSearch) : s.EfgSearch); }
    }
}
