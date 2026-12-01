using System;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineSrVec.cs - 23-11-2026 (1.2.4 ronda 6, agente DLSSSR; el usuario: "Los reescalados dlss a partir del 4 dejan mucha borrosidad al
    // mover la camara" y "todos los dlss siguen teniendo borrosidades en sitios al girar la camara y en el suelo sin ni siquiera girar").
    // Vectores propios del escalador temporal (DLSS SR por la etiqueta local de EvaluateDlss; XeSS / FSR 3.1-4 por SrMvec), afinados a
    // fracciones de punto, en mvecSr. Los de siempre (mvec) NO cambian: DLSS 5 y su antiparpadeo, la generacion y su vector de la camara
    // siguen con ellos exactamente igual.
    // CAUSA (medido con la escena zoom: textura de juego 4K, giro, acercamiento y "suelo"; 1440p -> 4K; volcado de cada imagen contra la
    // verdad): la busqueda por bloques de 8x8 (Shaders.cs Search) da 0,5-1 px de error medio donde hay textura (71 % a mas de 0,25 px con la
    // camara lenta): prefiere el 0 si casi casa (mvsesgo / mvruido: 2 niveles por punto de margen; solo un giro de >= 64 px se lo salta), y
    // mvapertura / mvconsenso alisan el campo (en un suelo en perspectiva el movimiento cambia de un sitio a otro). Con esos vectores DLSS SR
    // trae la historia desalineada: borroso y doble. Con los vectores de VERDAD (mvverdad=8) el error de la imagen baja a menos de la mitad
    // en todos los modelos (K 1,32 -> 0,53 niveles, M 1,00 -> 0,61, L 1,01 -> 0,64, E 1,10 -> 0,79) y deja de depender de la velocidad.
    // ARREGLO: por casilla de 8x8 (sr_vec_casilla; con 4x4 sale igual y cuesta 4 veces mas), Lucas-Kanade desde el vector de la busqueda sobre la luma algo desenfocada ([1 2 1] x [1 2 1], FP16: sin
    // el, la interpolacion bilineal de la anterior "tira" de la fraccion hacia el punto entero y el afinado se va 0,3 px), con las muestras
    // de una ventana de 16x16 que llevan ese mismo movimiento (la interfaz quieta y el borde del personaje no cuentan), sr_vec_vueltas
    // vueltas; se queda con el que mejor casa si casa mejor que el de la busqueda (sr_vec_ganancia) y la correccion se suma a los puntos de
    // la casilla con ese movimiento (los otros, tal cual). Simulado en la CPU (lksim, solo traslacion): desde 0 con 0,8 px de verdad ->
    // 0,22 px; desde +-0,4 px -> 0,09; quieto con ruido de +-2 niveles: 0,009 px (con sr_vec_ganancia=0,8; con 0,95, 0,1: hervido).
    // Claves (motor_extra o la linea del motor): sr_vectores=0|1, sr_vec_radio, sr_vec_paso, sr_vec_vueltas, sr_vec_max (px),
    // sr_vec_ganancia, sr_vec_lambda, sr_vec_suelo (niveles: lo que ya casa por debajo no se toca), sr_vec_esm.
    partial class Settings
    {
        public int SrVec = 1;   // (de serie: 1; 0 = DLSS SR / XeSS / FSR con los vectores de la busqueda, como antes)
        public int SrVecRadius = 8, SrVecStep = 2, SrVecIter = 6, SrVecTile = 8;
        public bool SrVec120 = false;   // (sr_vec_120: tambien en el modo 120 -esports, 8 ms por imagen-; de serie no)
        public double SrVecMax = 1.5, SrVecGain = 0.8, SrVecLambda = 5e-6, SrVecFloor = 0;
        // 23-11 (1.2.4 ronda 7, SRBLUR) sr_vec_incert (px, de serie 0,1): la correccion solo si la incertidumbre de Lucas-Kanade (desviacion
        // del vector = raiz(residuo por muestra / (muestras x menor autovalor del tensor de estructura))) no pasa de eso y la correccion es al
        // menos el doble. CAUSA (medido con video real: Dead by Daylight 4K de noche, 1440p + DLSS M): en lo oscuro / de poco detalle con
        // ruido la interpolacion de la anterior a medio punto ya "casa mejor" (promedia el ruido) y la casilla se corria hasta 1,5 px CADA
        // imagen con la camara quieta: DLSS SR remuestreaba su historia sin parar y el suelo se deshacia en una mancha (nitidez 0,83 -> 0,15 en
        // 2 s; con los vectores de la busqueda, 0,80). Con 0,1: 0,80 (arreglado) y lo que los afinados ganaban se queda (BF1 quieto nitidez
        // 0,621 -> 0,641, Battlefront quieto "fantasma" 0,34 -> 0,16; error igual que con los de la ronda 6 en todo). 0 = como la ronda 6.
        // sr_vec_textura (niveles, de serie 0 = no): sin afinar la casilla si su menor autovalor por muestra no llega (arregla lo oscuro con 2,
        // pero quita lo que se gana en lo claro)
        public double SrVecTex = 0, SrVecIncert = 0.1;
        public bool SrVecIncertAll = false;
        public bool SrVecEsm = true;
        // Los filtros de la entrada (Shaders.cs Aa: bordes -FXAA-, tramado y liso; con aa=0 la pasada es una copia y tampoco hay tramado ni
        // liso) con el escalador temporal que reescala y SIN DLSS 5 (con DLSS 5 son su entrada: no cambian). -1 = los de siempre (aa=,
        // dedither=, liso=). De serie sr_aa=0: medido en el suelo de la escena zoom (textura fina de poco contraste) con K QUIETO, error 0,76
        // -> 0,58 niveles y nitidez 0,880 -> 0,914 (liso=0 solo: 0,65 sin mas nitidez; dedither=0 solo: igual): el FXAA de la entrada toma la
        // textura del suelo por bordes y la emborrona antes de DLSS SR, que ya suaviza los bordes el mismo. En movimiento con los vectores
        // afinados, M 0,62 -> 0,41 y K 0,96 -> 0,82. sr_aa=-1 (o 1) = como antes
        public double SrFlat = -1; public int SrAa = 0, SrDedither = -1;
        // XeSS SR / FSR 3.1-4 de escalador con los vectores COMPLETOS de la busqueda, como DLSS SR (antes los ligeros a 1440p: mv_ligero).
        // Medido (escena zoom, 1440p, XeSS): vectores 1,42 px de error con los ligeros (0,72 los completos). sr_completos_xess=0 = como antes
        public bool SrXessFfxFull = true;
        // 23-11 (1.2.4 ronda 7, SRBLUR) sr_aa_dlss5=1 (de serie): lo de sr_aa / sr_tramado / sr_liso tambien con DLSS 5 cuando el escalador
        // reescala (1440p / 1080p + DLSS 5 -> DLSS SR / XeSS / FSR); a 4K nativo DLSS 5 sigue con su entrada de siempre. El usuario juega asi
        // (1440p + DLSS M + DLSS 5 nivel 4) y el arreglo del suelo de la ronda 6 (sin FXAA / liso antes del escalador) no le llegaba: con DLSS 5
        // el FXAA y el liso=6 seguian. Medido con video real (BF1 y Battlefront 4K -> 1440p), contra DLSS 5 a 4K nativo (lo que el usuario ve
        // perfecto): quieto err 2,82 -> 2,65, nitidez 0,80 -> 0,85; en movimiento 1,87 -> 1,84 y 0,76 -> 0,82; el hervido igual (0,16 / 0,31-0,33).
        // sr_aa_dlss5=0 = como antes
        public bool SrAaNr = true;
        // (1.3.11) ce_bordes: 0 = apagado; 1 = con los escaladores sin historia (FSR 1: medido mejor), de serie; 2 = tambien tras DLSS / XeSS / FSR 3-4
        // (con DLSS medido igual o algo peor en video real: alli sigue como estaba)
        public int CeBordes = 1;
        public double CeBordesUmbral = 0.10;      // ce_bordes_umbral: salto de luma (0-1) que cuenta como borde
        public double CeBordesLiso = 0.35;        // ce_bordes_liso: lo mas que pueden variar los puntos de al lado (parte del salto) para ser un escalon limpio
        public int CeBordesLargo = 2;             // ce_bordes_largo: escalones mas cortos (puntos de la entrada) no se rehacen
        public double CeBordesIgual = 0.35;       // ce_bordes_igual: lo que puede variar cada lado a lo largo del escalon (parte del salto)
        public double CeBordesMargen = 0.75;      // ce_bordes_margen: orilla suavizada alrededor de la recta (puntos de salida)
        // 23-11 (1.2.4 ronda 7, SRBLUR) sr_vec_suave=1: la correccion de cada casilla no se suma igual a sus puntos sino interpolada entre
        // los centros de las 4 casillas vecinas (las del mismo movimiento), como los vectores por punto: sin escalones de casilla a casilla
        public bool SrVecSmooth = false;
        // 23-11 (ronda 7, SRBLUR) sr_vec_brillo=1: Lucas-Kanade con un cambio de brillo de la casilla (no lo toma por movimiento)
        public bool SrVecBright = false;
        // 24-11 (1.3.2 ronda 9, SRBLUR) sr_vec_interp=1: el vector de cada punto interpolado entre los centros de las 4 casillas vecinas del
        // mismo movimiento (el vector entero, no solo la correccion como sr_vec_suave): sin escalones de 8x8 en un suelo en perspectiva.
        // sr_vec_rel=X: "el mismo movimiento" = 0,5 px + X x |v| (de serie 0 = 0,5 px, como antes)
        public bool SrVecInterp = false;
        public double SrVecRel = 0;
        // 24-11 (1.3.2 ronda 9, SRBLUR; el usuario: "Dlss m borrosidad suelo" y "Dlss k y j borrosidad al girar la camara").
        // CAUSA (medido con video real: GTA V conduciendo 720p -> 1080p, la misma proporcion que 1440p -> 4K, contra el 1080p original; los
        // UGC 4K -> 1440p -> 4K contra el 4K): DLSS SR mezclaba una historia que no era la de ese punto. Nuestros vectores (la busqueda de
        // 8x8 + el afinado) no explican el suelo en marcha (perspectiva: cada trozo corre a otra velocidad y se agranda) ni los giros de
        // camara y lo que viene justo despues (vectores a 0 o cortos en lo de poco contraste), y DLSS no lo nota: la carretera de GTA V con M
        // quedaba en una pasta lisa (suelo: nitidez 0,54 de la del original, banda media 0,56) cuando el MISMO DLSS M sin historia (un corte de
        // escena cada imagen) la da a 0,70 / 0,85. M y L (los que mas se fian de la historia) lo sufren mas en el suelo (K 0,69, E 0,59, L
        // 0,64); con K, en un giro de Battlefront y lo que sigue, nitidez 0,51-0,65 en las imagenes tras el giro.
        // ARREGLO sr_sin_historia=E (px; 0 = no): con el vector final de cada punto (SrVecApplyShader) se mira si la anterior movida casa con
        // la de ahora: residuo en 3x3 de la luma desenfocada > sr_sin_historia_min (niveles, el ruido) y > E px de desajuste equivalente
        // frente al detalle de ahi (residuo > E^2 x gradiente^2). Donde no casa, el vector va fuera de la imagen (como mvmask_modo=1) y DLSS
        // empieza ese punto de cero en vez de mezclar una historia equivocada; donde casa (lo quieto, el HUD, un paneo limpio) sigue igual.
        // sr_sin_historia_mov=V: solo donde el vector es de V px o mas (0 = tambien con vector 0: lo que se mueve y la busqueda dejo a 0).
        // Solo con DLSS SR (XeSS / FSR sin medir). Mvec (DLSS 5, la generacion) no cambia.
        // DE SERIE sr_sin_historia=0.5, sr_sin_historia_min=1.5, sr_sin_historia_mov=0 (medido imagen a imagen, test_paso=1; notas\SRBLUR.md):
        // carretera de GTA V con M, suelo nitidez 0,56 -> 0,83, banda media 0,56 -> 0,95, error 6,55 -> 3,40; giro de Battlefront con K 0,76 ->
        // 0,85 (error 1,96 -> 1,03, hervido 0,32 -> 0,10), con J 0,78 -> 0,85; BF1 en marcha con M 0,82 -> 0,84 (banda media 0,89 -> 0,95);
        // lo quieto igual (valle nevado: error 2,14 -> 2,15, hervido 0,15 -> 0,16); noche oscura con ruido (Dead by Daylight, quieto) casi
        // igual (nitidez 0,751 -> 0,738). Con sr_sin_historia_mov=0.5 (solo lo que se mueve) el giro se quedaba a medias (lo que sigue al giro
        // tiene el vector a 0) y con sr_sin_historia_min=3 la noche salia peor (0,70: puntos que saltan de con historia a sin ella). Coste:
        // +0,3-0,5 ms a 1440p (la pasada de los vectores por punto). sr_sin_historia=0 = como antes
        public double SrNoHist = 0.5, SrNoHistMin = 1.5, SrNoHistMov = 0;

        bool ApplySrVec(string key, string val)
        {
            switch (key)
            {
                case "sr_vectores": SrVec = I(val); return true;
                case "sr_vec_radio": SrVecRadius = Math.Max(2, Math.Min(16, I(val))); return true;
                case "sr_vec_paso": SrVecStep = Math.Max(1, Math.Min(4, I(val))); return true;
                case "sr_vec_vueltas": SrVecIter = Math.Max(1, Math.Min(10, I(val))); return true;
                case "sr_vec_max": SrVecMax = Math.Max(0.1, Math.Min(4, D(val))); return true;
                case "sr_vec_ganancia": SrVecGain = Math.Max(0.1, Math.Min(1, D(val))); return true;
                case "sr_vec_lambda": SrVecLambda = Math.Max(0, D(val)); return true;
                case "sr_vec_suelo": SrVecFloor = Math.Max(0, D(val)); return true;
                case "sr_vec_textura": SrVecTex = Math.Max(0, D(val)); return true;
                case "sr_vec_incert": SrVecIncert = Math.Max(0, D(val)); return true;
                case "sr_vec_incert_todos": SrVecIncertAll = B(val); return true;
                case "sr_vec_esm": SrVecEsm = B(val); return true;
                case "sr_vec_casilla": SrVecTile = I(val) >= 8 ? 8 : 4; return true;
                case "sr_vec_120": SrVec120 = B(val); return true;
                case "sr_liso": SrFlat = D(val); return true;
                case "sr_aa": SrAa = I(val); return true;
                case "sr_tramado": SrDedither = I(val); return true;
                case "sr_completos_xess": SrXessFfxFull = B(val); return true;
                case "sr_aa_dlss5": SrAaNr = B(val); return true;
                case "ce_bordes": CeBordes = Math.Max(0, Math.Min(2, I(val))); return true;
                case "ce_bordes_umbral": CeBordesUmbral = D(val); return true;
                case "ce_bordes_liso": CeBordesLiso = Math.Max(0, Math.Min(2, D(val))); return true;
                case "ce_bordes_largo": CeBordesLargo = Math.Max(1, Math.Min(16, I(val))); return true;
                case "ce_bordes_igual": CeBordesIgual = Math.Max(0, Math.Min(2, D(val))); return true;
                case "ce_bordes_margen": CeBordesMargen = Math.Max(0, Math.Min(8, D(val))); return true;
                case "sr_vec_suave": SrVecSmooth = B(val); return true;
                case "sr_vec_brillo": SrVecBright = B(val); return true;
                case "sr_vec_interp": SrVecInterp = B(val); return true;
                case "sr_vec_rel": SrVecRel = Math.Max(0, Math.Min(2.5, D(val))); return true;
                case "sr_sin_historia": SrNoHist = Math.Max(0, Math.Min(12.7, D(val))); return true;
                case "sr_sin_historia_min": SrNoHistMin = Math.Max(0, Math.Min(25.5, D(val))); return true;
                case "sr_sin_historia_mov": SrNoHistMov = Math.Max(0, Math.Min(3.75, D(val))); return true;
            }
            return ApplySrBanco(key, val);   // (23-11 ronda 7, SRBLUR: EngineSrBanco.cs)
        }
    }

    unsafe partial class Engine
    {
        // (Engine.cs: TablesCount) TSrVec + juego (2): t0 = luma desenfocada de ahora, t1 = la de la anterior, t2 = mvec, u0 = mvecSr;
        // TSrBlur + juego (2): t0 = luma del nivel 0 de ese juego, u0 = su luma desenfocada
        const int TSrVec = TNr + 9, TSrBlur = TNr + 11;
        ID3D12PipelineState psoSrVec, psoSrBlur;

        // (Engine.cs RenderFrame y EngineCopia.cs: la pasada de bordes / tramado / liso) con el escalador temporal que reescala y sin DLSS 5
        // (23-11 ronda 7) sr_vec_incert solo con DLSS SR: XeSS con los vectores de la busqueda en lo oscuro sale peor que con los afinados
        // de la ronda 6 (DbD oscuro: err 0,70 / 1,00, nitidez 0,66 / 0,58; con sr_vec_incert=0,1 como con los de la busqueda). sr_vec_incert_todos=1:
        // tambien con XeSS / FSR
        float SrVecIncertNow { get { return scalerNow == "dlss" || s.SrVecIncertAll ? (float)s.SrVecIncert : 0f; } }
        bool SrXessFfxFull { get { return s.SrXessFfxFull && (scalerNow == "xess" ? !xessBroken : scalerNow == "ffx" ? !ffxBroken : false); } }
        bool SrFiltroPropio { get { return (!s.Nr || s.SrAaNr) && (inW != outW || inH != outH) && (scalerNow == "dlss" || scalerNow == "xess" || scalerNow == "ffx"); } }
        bool AaNow { get { return !CeNow && (SrFiltroPropio && s.SrAa >= 0 ? s.SrAa > 0 : s.Aa); } }
        bool DeditherNow { get { return SrFiltroPropio && s.SrDedither >= 0 ? s.SrDedither > 0 : s.Dedither; } }
        // (1.3.11) ce_bordes=1: al ampliar, la reconstruccion subpixel de bordes a la salida (Shaders.CeOut), tras el escalador (cualquiera) y
        // antes del enfoque. Con ella el FXAA de la entrada no va (dejaria los escalones en rampas y ademas desenfoca). Con aa=0 (HOME nativo o
        // el usuario), nada de las dos cosas
        bool CeNow { get { return (s.CeBordes >= 2 || (s.CeBordes == 1 && scalerNow == "fsr1")) && s.Aa && !ceRoto && inW > 0 && (inW < outW || inH < outH) && !noSignalScreen; } }
        bool ceRoto, ceDicho;
        ID3D12PipelineState psoCeOut, psoCeLineas;
        const int TCeA = TNr + 13, TCeB = TNr + 14;   // (Engine.cs: TablesCount = ... + 15)
        ID3D12Resource ceTex, ceInRef, ceOutRef;
        int ceW, ceH;
        void RecordCeOut(uint* c)
        {
            if (!CeNow) return;
            if (psoCeOut == null)
            {
                try { long t = Clock.Now; psoCeLineas = Pso(CompileCs("celineas", Shaders.CeLineas)); psoCeOut = Pso(CompileCs("cebordes", Shaders.CeOut)); Log.Write("Reconstruccion de bordes a la salida (ce_bordes=1): shader en " + Clock.SinceMs(t).ToString("0") + " ms"); }
                catch (Exception ex) { ceRoto = true; Log.Write("ce_bordes: " + ex.Message + " (se sigue sin ella)"); return; }
            }
            if (!ceDicho) { ceDicho = true; Log.Write("Bordes: reconstruccion subpixel " + inW + "x" + inH + " -> " + outW + "x" + outH + " tras " + scalerNow + " (ce_bordes_umbral=" + s.CeBordesUmbral.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")"); }
            if (ceTex == null || ceW != inW || ceH != inH || !ReferenceEquals(ceInRef, inColor) || !ReferenceEquals(ceOutRef, outColor))
            {
                WaitIdle();   // (se reescriben sus tablas; solo al cambiar de tamaño o de texturas)
                if (ceTex != null) Bury(ceTex);
                ceTex = Tex(DXGI_FORMAT.R32G32_UINT, inW, inH, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "bordes: rectas");
                ceW = inW; ceH = inH; ceInRef = inColor; ceOutRef = outColor;
                SrvTex(TCeA, 0, inColor, ColorFmt); UavTex(TCeA, U0, ceTex, DXGI_FORMAT.R32G32_UINT);
                SrvTex(TCeB, 0, inColor, ColorFmt); SrvTex(TCeB, 1, ceTex, DXGI_FORMAT.R32G32_UINT); UavTex(TCeB, U0, outColor, ColorFmt);
            }
            UavBarrier(outColor);
            c[0] = (uint)outW; c[1] = (uint)outH; c[2] = (uint)inW; c[3] = (uint)inH;
            c[4] = (uint)Math.Max(20, Math.Min(400, (int)Math.Round(s.CeBordesUmbral * 1000))); c[5] = (uint)Math.Round(s.CeBordesLiso * 100);
            c[6] = (uint)s.CeBordesLargo; c[7] = (uint)Math.Round(s.CeBordesIgual * 100); c[8] = (uint)Math.Round(s.CeBordesMargen * 100);
            Barrier(ceTex, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            BindCompute(psoCeLineas, TCeA, c, 9);
            list.Dispatch(Groups(inW, 16), Groups(inH, 8), 1);
            Barrier(ceTex, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            BindCompute(psoCeOut, TCeB, c, 9);
            list.Dispatch(Groups(outW, 16), Groups(outH, 8), 1);
        }
        double FlatNow { get { return SrFiltroPropio && s.SrFlat >= 0 ? s.SrFlat : s.FlatDenoise; } }
        readonly ID3D12Resource[] srBlur = new ID3D12Resource[2];

        const string SrBlurShader = @"
cbuffer C : register(b0) { uint W, H, P0, P1; uint4 Pad1; uint4 Pad2; uint4 Pad3; }
Texture2D<float> In : register(t0);
RWTexture2D<float> Out : register(u0);
float L(int2 p) { return In.Load(int3(clamp(p, int2(0, 0), int2(W - 1, H - 1)), 0)); }
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int2 p = int2(id.xy);
    float s = 4 * L(p) + 2 * (L(p + int2(1, 0)) + L(p - int2(1, 0)) + L(p + int2(0, 1)) + L(p - int2(0, 1))) +
              L(p + int2(1, 1)) + L(p + int2(-1, 1)) + L(p + int2(1, -1)) + L(p + int2(-1, -1));
    Out[id.xy] = s / 16;
}";

        const string SrVecShader = @"
cbuffer C : register(b0) { uint W, H, TW, TH; float MaxD, Gain, Lambda, Floor; uint Iter, WinR, Step, Esm; uint Tile, P1, P2, P3; }
Texture2D<float> Cur : register(t0);
Texture2D<float> Prev : register(t1);
Texture2D<float2> Mv : register(t2);
RWTexture2D<float2> Out : register(u0);
RWTexture2D<float4> TileOut : register(u1);
SamplerState Lin : register(s0);

float LdC(int2 p) { return Cur.Load(int3(clamp(p, int2(0, 0), int2(W - 1, H - 1)), 0)); }
float2 MvAt(int2 p) { return Mv.Load(int3(clamp(p, int2(0, 0), int2(W - 1, H - 1)), 0)); }
// (24-11 ronda 9: sr_vec_rel) 'el mismo movimiento': 0,5 px y, con sr_vec_rel, ademas una parte del propio vector (un suelo en perspectiva
// cambia de una casilla a la de al lado mas de 0,5 px cuando corre deprisa)
float Same(float2 v) { return 0.5 + ((P1 >> 8) & 255) * 0.01 * (abs(v.x) + abs(v.y)); }

[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= TW || id.y >= TH) return;
    int ts = (int)Tile, th2 = ts / 2;
    int2 t0 = int2(id.xy) * ts;
    float2 v0 = MvAt(t0 + int2(th2, th2));
    float2 best = v0;
    {
        float2 v = v0, inv = 1.0 / float2(W, H);
        float ssd0 = 0, bestSsd = 1e9, lmin0 = 0, nS = 1;
        int r = (int)WinR, st = (int)Step;
        int2 c = t0 + int2(th2, th2);
        uint2 skip = uint2(0, 0);   // (las muestras de otro movimiento, vistas en la primera vuelta: 64 como mucho)
        [loop] for (uint it = 0; it <= Iter; it++)
        {
            float bx = 0, by = 0, e = 0, hxx = 0, hxy = 0, hyy = 0, n = 0, sgx = 0, sgy = 0, sr = 0;
            uint ti = 0;
            [loop] for (int y = -r; y < r; y += st)
                [loop] for (int x = -r; x < r; x += st)
                {
                    uint bit = ti & 31, word = ti >> 5; ti++;
                    int2 q = c + int2(x, y);
                    if (q.x < 1 || q.y < 1 || q.x >= (int)W - 1 || q.y >= (int)H - 1) continue;
                    if (it == 0 || ti > 64)
                    {
                        float2 dq = MvAt(q) - v0;
                        if (abs(dq.x) + abs(dq.y) > Same(v0)) { if (ti <= 64) { if (word == 0) skip.x |= 1u << bit; else skip.y |= 1u << bit; } continue; }   // (otra cosa: otro movimiento)
                    }
                    else if (((word == 0 ? skip.x : skip.y) >> bit) & 1) continue;
                    float cc = LdC(q);
                    float gx = 0.5 * (LdC(q + int2(1, 0)) - LdC(q - int2(1, 0)));
                    float gy = 0.5 * (LdC(q + int2(0, 1)) - LdC(q - int2(0, 1)));
                    float2 uv = (float2(q) + 0.5 + v) * inv;
                    float pp = Prev.SampleLevel(Lin, uv, 0);
                    if (Esm)
                    {
                        // gradiente de las dos (ESM): converge antes cuando la anterior aun esta corrida
                        gx = 0.5 * gx + 0.25 * (Prev.SampleLevel(Lin, uv + float2(inv.x, 0), 0) - Prev.SampleLevel(Lin, uv - float2(inv.x, 0), 0));
                        gy = 0.5 * gy + 0.25 * (Prev.SampleLevel(Lin, uv + float2(0, inv.y), 0) - Prev.SampleLevel(Lin, uv - float2(0, inv.y), 0));
                    }
                    float rr = cc - pp;
                    e += rr * rr; bx += gx * rr; by += gy * rr;
                    hxx += gx * gx; hxy += gx * gy; hyy += gy * gy; n += 1;
                    sgx += gx; sgy += gy; sr += rr;
                }
            if (n < 8) break;
            if (P1 & 2)
            {
                // (23-11 ronda 7: sr_vec_brillo) con un cambio de brillo de la casilla (rr = gx dx + gy dy + b): sin el, en lo de poco detalle un
                // cambio de luz se toma por movimiento (video real oscuro: la casilla se corria 1,5 px cada imagen y DLSS emborronaba)
                float k = 1.0 / n;
                e -= sr * sr * k; bx -= sgx * sr * k; by -= sgy * sr * k;
                hxx -= sgx * sgx * k; hxy -= sgx * sgy * k; hyy -= sgy * sgy * k;
            }
            if (it == 0)
            {
                ssd0 = e;
                if (e <= Floor * n) break;   // (ya casa: lo que queda es ruido o nada)
                // (23-11 ronda 7: sr_vec_textura) sin detalle en las dos direcciones, Lucas-Kanade solo se inventa el movimiento
                float lmin = 0.5 * (hxx + hyy) - sqrt(0.25 * (hxx - hyy) * (hxx - hyy) + hxy * hxy);
                lmin0 = lmin; nS = n;
                if (lmin < asfloat(P2) * n) break;
            }
            if (e < bestSsd) { bestSsd = e; best = v; }
            if (it == Iter) break;
            float l = Lambda * n, a = hxx + l, dd = hyy + l, det = a * dd - hxy * hxy;
            if (det <= 1e-14) break;
            float2 d = float2((dd * bx - hxy * by) / det, (a * by - hxy * bx) / det);
            if (abs(d.x) + abs(d.y) < 0.01) break;   // (ya no se mueve: lo de esta vuelta es lo mejor)
            v += clamp(d, -1.0, 1.0);
            float2 dv = v - v0; float ld = length(dv);
            if (ld > MaxD) v = v0 + dv * (MaxD / ld);
        }
        if (!(bestSsd < Gain * ssd0)) best = v0;
        // (23-11 ronda 7: sr_vec_incert) en lo de poco detalle con ruido (video real oscuro, suelo de poco contraste) la interpolacion de la
        // anterior en un medio punto ya casa mejor (promedia el ruido): la casilla se corria hasta 1,5 px cada imagen y la historia de DLSS se
        // emborronaba sin parar. Solo si el vector es fiable (incertidumbre pequeña) y la correccion la supera con holgura
        if (asfloat(P3) > 0)
        {
            float sd = sqrt((bestSsd / max(nS, 1.0)) / max(lmin0, 1e-20));
            if (sd > asfloat(P3) || length(best - v0) < 2 * sd) best = v0;
        }
    }
    // la correccion a los puntos de la casilla que llevan ese movimiento (los vectores por punto interpolados siguen igual de suaves); los
    // de otro movimiento (la interfaz quieta, el borde del personaje) tal cual
    float2 dv = best - v0;
    if (P1 & 13) { TileOut[id.xy] = float4(dv, v0); return; }   // (sr_vec_suave / sr_vec_interp / sr_sin_historia: la casilla, se reparte en SrVecApplyShader)
    [loop] for (int j2 = 0; j2 < ts; j2++)
        [loop] for (int i2 = 0; i2 < ts; i2++)
        {
            int2 p = t0 + int2(i2, j2);
            if (p.x >= (int)W || p.y >= (int)H) continue;
            float2 m = MvAt(p), dm = m - v0;
            Out[p] = abs(dm.x) + abs(dm.y) <= Same(v0) ? m + dv : m;
        }
}";

        // (sr_vec_suave) la correccion de cada punto: la de las 4 casillas vecinas con el mismo movimiento, con el peso bilineal de su centro.
        // (24-11 ronda 9) sr_vec_interp: el vector entero interpolado; sin ninguno de los dos (con sr_sin_historia), la casilla propia como
        // siempre. sr_sin_historia (P1 & 8): donde ni el vector final explica la imagen (la anterior movida con el no casa: residuo en 3x3 de la
        // luma desenfocada > el suelo de ruido y > E px de desajuste equivalente frente al detalle de ahi), el vector fuera de la imagen: DLSS
        // empieza de cero en ese punto en vez de mezclar una historia que no es la suya (el suelo en marcha se emborronaba)
        const string SrVecApplyShader = @"
cbuffer C : register(b0) { uint W, H, TW, TH; float MaxD, Gain, Lambda, Floor; uint Iter, WinR, Step, Esm; uint Tile, P1, P2, P3; }
Texture2D<float> Cur : register(t0);
Texture2D<float> Prev : register(t1);
Texture2D<float2> Mv : register(t2);
Texture2D<float4> Tiles : register(t3);
RWTexture2D<float2> Out : register(u0);
SamplerState Lin : register(s0);
float LdC(int2 p) { return Cur.Load(int3(clamp(p, int2(0, 0), int2(W - 1, H - 1)), 0)); }
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 m = Mv.Load(int3(id.xy, 0));
    float same = 0.5 + ((P1 >> 8) & 255) * 0.01 * (abs(m.x) + abs(m.y));   // (como Same() de la casilla)
    float2 o = m;
    if (P1 & 5)
    {
        float2 f = (float2(id.xy) + 0.5) / (float)Tile - 0.5;
        int2 t0 = int2(floor(f)); float2 w = f - t0;
        float2 acc = 0; float ws = 0;
        bool full = (P1 & 4) != 0;
        [unroll] for (int j = 0; j < 2; j++)
            [unroll] for (int i = 0; i < 2; i++)
            {
                int2 t = clamp(t0 + int2(i, j), int2(0, 0), int2(TW - 1, TH - 1));
                float4 r = Tiles.Load(int3(t, 0));
                float2 d = m - r.zw;
                if (abs(d.x) + abs(d.y) > same) continue;   // (otro movimiento: la interfaz quieta, el borde del personaje)
                float k = (i ? w.x : 1 - w.x) * (j ? w.y : 1 - w.y) + 1e-4;
                // (24-11 ronda 9, sr_vec_interp) el vector entero de las casillas vecinas del mismo movimiento, no solo su correccion: un
                // campo suave (el suelo en perspectiva) en vez de escalones de 8x8
                acc += (full ? r.zw + r.xy : r.xy) * k; ws += k;
            }
        o = ws > 0 ? (full ? acc / ws : m + acc / ws) : m;
    }
    else
    {
        float4 r = Tiles.Load(int3(min(id.xy / Tile, uint2(TW - 1, TH - 1)), 0));
        float2 d = m - r.zw;
        if (abs(d.x) + abs(d.y) <= same) o = m + r.xy;
    }
    if (P1 & 8)
    {
        float emax = ((P1 >> 16) & 255) * 0.05, fl = ((P1 >> 24) & 255) * 0.1 / 255.0;
        float2 inv = 1.0 / float2(W, H);
        float res = 0, gr = 0;
        float k5[25];
        [unroll] for (int j5 = 0; j5 < 25; j5++) k5[j5] = LdC(int2(id.xy) + int2(j5 % 5 - 2, j5 / 5 - 2));
        [unroll] for (int y = -1; y <= 1; y++)
            [unroll] for (int x = -1; x <= 1; x++)
            {
                int2 q = int2(id.xy) + int2(x, y);
                int i5 = (y + 2) * 5 + x + 2;
                float c = k5[i5];
                float pp = Prev.SampleLevel(Lin, (float2(q) + 0.5 + o) * inv, 0);
                float gx = 0.5 * (k5[i5 + 1] - k5[i5 - 1]), gy = 0.5 * (k5[i5 + 5] - k5[i5 - 5]);
                res += (c - pp) * (c - pp); gr += gx * gx + gy * gy;
            }
        res /= 9; gr /= 9;
        float vmin = ((P1 >> 4) & 15) * 0.25;   // (sr_sin_historia_mov: solo donde se mueve; lo quieto se queda su historia, que quita el ruido)
        if (res > fl * fl && res > emax * emax * gr && abs(o.x) + abs(o.y) >= vmin) o = float2(2.0 * W, 2.0 * H);   // (fuera de la imagen: sin historia aqui)
    }
    Out[id.xy] = o;
}";
        ID3D12PipelineState psoSrApply;
        ID3D12Resource srTiles;

        // CreateMotionResources (EngineMotion.cs), con la piramide, mvec y mvecSr ya hechos (lw[0] x lh[0] = la entrada)
        void SrVecViews()
        {
            for (int st = 0; st < 2; st++)
            {
                if (srBlur[st] != null) Com.Release(ref srBlur[st]);
                srBlur[st] = Tex(DXGI_FORMAT.R16_FLOAT, lw[0], lh[0], true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "luma desenfocada " + st + " (vectores de DLSS SR)");
            }
            if (srTiles != null) Com.Release(ref srTiles);
            srTiles = Tex(DXGI_FORMAT.R16G16B16A16_FLOAT, (lw[0] + 3) / 4, (lh[0] + 3) / 4, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "correccion por casilla (sr_vec_suave)");   // (casillas de 4 o mas)
            for (int st = 0; st < 2; st++)
            {
                int t = TSrVec + st;
                NullViews(t);
                SrvTex(t, 0, srBlur[st], DXGI_FORMAT.R16_FLOAT);
                SrvTex(t, 1, srBlur[1 - st], DXGI_FORMAT.R16_FLOAT);
                SrvTex(t, 2, mvec, DXGI_FORMAT.R16G16_FLOAT);
                UavTex(t, U0, mvecSr, DXGI_FORMAT.R16G16_FLOAT);
                SrvTex(t, 3, srTiles, DXGI_FORMAT.R16G16B16A16_FLOAT);   // (sr_vec_suave: t3 en el reparto, u1 en la casilla)
                UavTex(t, U0 + 1, srTiles, DXGI_FORMAT.R16G16B16A16_FLOAT);
                int b = TSrBlur + st;
                NullViews(b);
                SrvTex(b, 0, luma[st, 0], DXGI_FORMAT.R8_UNORM);
                UavTex(b, U0, srBlur[st], DXGI_FORMAT.R16_FLOAT);
            }
        }

        // RecordMotion (EngineMotion.cs), con mvec ya hecho de esta imagen (en NON_PIXEL_SHADER_RESOURCE) y cur = el juego de luma de ahora.
        // Solo para un escalador temporal que reescala (DLSS SR; XeSS / FSR 3.1-4 leen SrMvec); con mvmask_modo=1 no (usa mvecSr)
        int srFiltroSaid = -1;
        void RecordSrVec(int cur, bool on, uint* c)
        {
            int fs = SrFiltroPropio && (AaNow != s.Aa || DeditherNow != s.Dedither || FlatNow != s.FlatDenoise) ? 1 : 0;
            if (fs != srFiltroSaid)
            {
                srFiltroSaid = fs;
                if (fs == 1) Log.Write("Entrada del escalador (" + scalerNow + (s.Nr ? ", con DLSS 5" : ", sin DLSS 5") + "): " + (AaNow ? "bordes" + (DeditherNow ? ", tramado" : "") + (FlatNow > 0 ? ", liso " + FlatNow.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "") : "sin FXAA, tramado ni liso") + " (sr_aa / sr_tramado / sr_liso; con DLSS 5, sr_aa_dlss5; a 4K nativo, los de siempre)");
            }
            if (s.SrVec <= 0 || !on || srVecValid || s.MvMaskMode == 1 || s.MvFixed || mvecSr == null || srBlur[0] == null || (s.Is120 && !s.SrVec120)) return;
            bool sr = (inW != outW || inH != outH) && (scalerNow == "dlss" || scalerNow == "xess" || scalerNow == "ffx");
            if (!sr) return;
            if (psoSrVec == null)
            {
                long t = Clock.Now;
                psoSrVec = Pso(CompileCs("srvec", SrVecShader));
                psoSrBlur = Pso(CompileCs("srblur", SrBlurShader));
                Log.Write("Vectores de DLSS SR afinados (sr_vectores=" + s.SrVec + (s.SrVecIncert > 0 ? ", solo los fiables: sr_vec_incert=" + s.SrVecIncert.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " px" : "") +
                    (s.SrNoHist > 0 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "; sin historia donde el vector no explica la imagen (sr_sin_historia={0:0.##} px, desde {1:0.#} niveles, si se mueve {2:0.##} px o mas{3})", s.SrNoHist, s.SrNoHistMin, s.SrNoHistMov, scalerNow == "dlss" ? "" : ": solo con DLSS SR, aqui no") : "") +
                    (s.SrVecInterp ? "; vectores interpolados entre casillas (sr_vec_interp)" : "") + "): shaders en " + Clock.SinceMs(t).ToString("0") + " ms");
            }
            int w = lw[0], h = lh[0];
            // la luma desenfocada de las dos imagenes (la de ahora y la anterior: barato, y asi no depende de lo que se hizo antes)
            for (int k = 0; k < 2; k++)
            {
                int st = k == 0 ? cur : 1 - cur;
                Barrier(srBlur[st], D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
                for (int i = 0; i < 16; i++) c[i] = 0;
                c[0] = (uint)w; c[1] = (uint)h;
                BindCompute(psoSrBlur, TSrBlur + st, c, 4);
                list.Dispatch(Groups(w, 16), Groups(h, 8), 1);
                Barrier(srBlur[st], D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            }
            int tile = s.SrVecTile, tw = (w + tile - 1) / tile, th = (h + tile - 1) / tile;
            // (24-11 ronda 9) sr_sin_historia solo con DLSS SR (XeSS / FSR 3.1-4 sin medir con vectores fuera de la imagen)
            bool noHist = s.SrNoHist > 0 && scalerNow == "dlss";
            bool suave = (s.SrVecSmooth || s.SrVecInterp || noHist) && srTiles != null;
            if (suave && psoSrApply == null) psoSrApply = Pso(CompileCs("srvecreparto", SrVecApplyShader));
            Barrier(mvecSr, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            if (suave) Barrier(srTiles, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)w; c[1] = (uint)h; c[2] = (uint)tw; c[3] = (uint)th;
            c[4] = F((float)s.SrVecMax); c[5] = F((float)s.SrVecGain); c[6] = F((float)s.SrVecLambda); c[7] = F((float)(s.SrVecFloor / 255.0 * s.SrVecFloor / 255.0));
            c[8] = (uint)s.SrVecIter; c[9] = (uint)s.SrVecRadius; c[10] = (uint)s.SrVecStep; c[11] = s.SrVecEsm ? 1u : 0u; c[12] = (uint)tile; c[13] = (suave && s.SrVecSmooth ? 1u : 0u) | (s.SrVecBright ? 2u : 0u) | (suave && s.SrVecInterp ? 4u : 0u) | (suave && noHist ? 8u : 0u) | ((uint)Math.Round(s.SrNoHistMov * 4) << 4) | ((uint)Math.Round(s.SrVecRel * 100) << 8) |
                    ((uint)Math.Round(s.SrNoHist * 20) << 16) | ((uint)Math.Round(s.SrNoHistMin * 10) << 24);
            c[14] = F((float)(s.SrVecTex / 255.0 * s.SrVecTex / 255.0)); c[15] = F(SrVecIncertNow);   // (23-11 ronda 7: sr_vec_textura, sr_vec_incert)
            BindCompute(psoSrVec, TSrVec + cur, c, 16);
            list.Dispatch(Groups(tw, 8), Groups(th, 8), 1);
            if (suave)
            {
                Barrier(srTiles, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                BindCompute(psoSrApply, TSrVec + cur, c, 16);
                list.Dispatch(Groups(w, 16), Groups(h, 8), 1);
            }
            Barrier(mvecSr, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            srVecValid = true;
        }
    }
}
