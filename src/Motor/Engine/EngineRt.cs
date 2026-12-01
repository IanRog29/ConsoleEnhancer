// EngineRt.cs - 24-11-2026 (1.3.3, decima ronda, agente RTX). Enhanced RT (experimental). C# 5
//
// El usuario: "Crea un shader para la imagen que haga la funcion que hace complete rt de añadir raytracing y haz que funcione bien creando
// vectores para ello, esta opcion aparecera como experimental y se podra activar o desactivar desde el menu de ajustes del mando."
// Enhanced RT: trazado de rayos en espacio de pantalla sobre la captura (oclusion de contacto + luz rebotada de un rebote), escrito desde
// cero (los sombreadores y lo que hacen: EngineRtShaders.cs). Va en las imagenes NUEVAS, sobre inColor (la captura con bordes, tras DLSS 5 /
// la vibrancia y despues de los vectores del motor), antes del reescalado y de la generacion: DLSS SR / XeSS / FSR y Enhanced FG / Smooth
// Motion / FSR FG reciben ya la imagen con el efecto (estable en el tiempo: la generacion no ve parpadeo que inventar). Trabaja a ~720-800
// lineas (rt_escala=0: 4K -> 1280x720, 1440p -> 1280x720, 1080p -> 960x540) con sus propios vectores (dos niveles de busqueda por bloques
// sobre su luma reducida: no depende de que el motor calcule los suyos, que sin DLSS SR / generacion no se calculan).
// Claves (motor; el lanzador manda rt=0|1 con enhanced_rt / el menu del mando):
//   rt=0|1 (de serie 0; tambien enhanced_rt=), rt_fuerza=0..2 (1), rt_ao=0..1.5 (0,9), rt_gi=0..1.5 (0,45), rt_escala=0..4 (0 = auto: 4K / 3, 1440p y 1080p / 2, 720p / 1),
//   rt_rayos=1..8 (4 direcciones), rt_pasos=2..16 (6), rt_radio (0,035 del alto de trabajo), rt_altura (1 = el radio por unidad de relieve),
//   rt_relieve (ganancia luma -> relieve, 2,5), rt_historia (largo maximo de la acumulacion, 12), rt_hud=0|1 (1), rt_depuracion=0..3
//   (1 oclusion, 2 luz rebotada, 3 la mascara de HUD / texto en rojo), rt_sesgo (0,05: horizonte minimo), rt_inicio (1,5 px).
// El log dice cada ~10 s lo que cuesta en la grafica (sus marcas de tiempo propias).
// (1.3.5, ronda 12: "el modo Enhanced RT tiene muchos fallos visuales y sobre todo moviendo la camara") Estable en el tiempo:
//   rt_estable=1 (ruido FIJO 4x4 en el trazado + paso de limpieza 5x5 en la misma imagen, en vez de ruido por imagen que solo quitaba la
//   acumulacion -y esta se tira al girar-), vectores con busqueda ancha (+-144 px a 4K) y medio pixel, recorte de la historia sobre lo
//   limpio, luz de las sombras con direccion casi fija (arriba), rt_giro=0.6 (el efecto baja al girar / panear rapido segun la velocidad
//   local suavizada en el tiempo), rt_historia 12 -> 8, de serie algo menos fuerte (rt_ao 1,3 -> 1,1, rt_gi 0,7 -> 0,6). Pruebas:
//   rt_grosor (1,3), rt_contacto (0; 1 = oclusion pegada al contacto: medido peor en movimiento).
// (1.3.6, ronda 13: "sigue teniendo fallos visuales el Enhanced RT") Causa medida con video real (mosaicos en la ronda 13): sin profundidad, una zona LISA
//   (capó de un coche, pared) mas oscura / clara que su entorno salia como "relieve" -> manchas blandas y con bloques que cambiaban de forma al girar, y
//   el tinte de la luz rebotada las desaturaba. Ahora: rt_borde=1 (el efecto solo cerca de bordes / detalle; trazos muy contrastados -texto, iconos- sin
//   sombra aunque la camara este quieta), rt_tinte 0,5 -> 0,3, rt_giro 0,6 -> 0,75 y desde antes (rt_giro_v 6 -> 4 px de trabajo por imagen),
//   rt_limite=0,015 (la historia solo cambia ese tanto por imagen: salto suelto = alisado, no parpadeo); niveles Bajo 0,6 / Medio 1 / Alto 1,6 (1,35).
//   Volver a la 1.3.5: rt_borde=0 rt_limite=0 rt_tinte=0.5 rt_giro=0.6 rt_giro_v=6.
using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    partial class Settings
    {
        public bool Rt = false;
        // (1.3.13) relieve 2,5 -> 1 y luz rebotada 1,3 -> 0,7 (con mas, bultos y cercos naranjas). Como la 1.3.12: rt_relieve=2.5 rt_gi=1.3 rt_realce=0.16
        public float RtStrength = 1f, RtAo = 2.6f, RtGi = 0.85f, RtRadius = 0.05f, RtHeight = 1f, RtRelief = 1.25f;
        // (29-11, "reduce el parpadeo") la historia 8 -> 12 imagenes: lo que tiembla de una a otra se promedia mas (rt_historia=8 = antes)
        public int RtScale = 0, RtDirs = 4, RtSteps = 6, RtMaxLen = 12, RtDebug = 0;
        public bool RtHud = true;
        // (29-11, 'en Bloodborne apenas se percibe') rt_rodilla: luma lineal por debajo de la que la oclusion se apaga poco a poco (no aplastar los
        // negros). Con 0,06 una escena oscura entera (Bloodborne, el bosque de Witcher 3) quedaba casi sin efecto. Medido (Witcher 3 de noche, 1080p):
        // efecto 0,174 -> 0,204 % (+17 %) con 0,035, temblor / efecto 0,103 -> 0,107 (dentro del ruido de 0,01); con 0,02 +47 % pero temblor 0,126.
        // GTA V / Fallout 4: +3-5 % de efecto, temblor igual, halo igual, mismos ms. 0,06 = como antes
        public float RtRodilla = 0.035f;
        public bool RtRodillaMedia = false;   // (29-11) rt_rodilla_media=1: la rodilla con la luma media de alrededor (menos temblor en lo oscuro)
        // (2.1.2, 'que en juegos oscuros como Bloodborne se note mas') de serie 3 (antes 0). Medido (nivel Alto, video real oscurecido como Bloodborne,
        // test_archivo_oscuro=2.2): efecto GTA V +83 % (0,54 -> 0,99 % de 255) con el temblor relativo igual (0,060 -> 0,058), Fallout 4 +16 %; Witcher 3 de
        // noche sin oscurecer x2 (temblor 0,022 -> 0,063 % de 255); escenas con luz normal +1 a +3,5 %; halo y fantasma iguales. rt_oscuro=0 = como la 2.1.1
        public float RtOscuro = 3f;   // (29-11) rt_oscuro=<1..4>: en lo oscuro el relieve relativo a la luma de alrededor, hasta x n (0 = como antes)
        public bool RtNivelFuerte = true;   // (29-11) rt_nivel_fuerza: los niveles con mas efecto
        // (1.3.12, GHOSTING) rt_post=1 (de serie): al ampliar, el efecto se pinta DESPUES del reescalado, con lo de esta imagen y nada mas. Antes
        // iba sobre la captura y la historia de DLSS / XeSS / FSR arrastraba las sombras y la luz rebotada de las imagenes anteriores
        public bool RtPost = true;
        public float RtClip = 1.25f;
        public float RtSalto = 1f;   // (1.3.5, SOMBRAS) rt_salto: saltos bruscos de luma / flujo: historia casi sin peso + caja de la vecindad (0 = como antes)
        public float RtSmooth = 1f, RtTint = 0.3f;   // rt_tinte: cuanto color del vecino lleva la luz rebotada (0 = solo luz, 1 = todo)   // (1.3.4) rt_suave: cuanto del relieve sale de la luma gruesa (sin grano fino)
        public float RtShadow = 0.8f, RtFar = 0.12f, RtUp = 1f;   // (1.3.4) rt_sombra: la sombra con direccion; rt_lejos: radio de la luz rebotada lejana (del alto de trabajo); rt_arriba: cuanto viene la luz de arriba
        public int RtLevel = 2;
        public bool RtStable = true;
        public float RtLimit = 0.015f;   // (1.3.6, ronda 13) rt_limite: cuanto puede cambiar la historia por imagen (0 = sin limite, como la 1.3.5)
        public float RtGiroV = 4f;   // (1.3.6, ronda 13) rt_giro_v: velocidad (px de trabajo por imagen) desde la que baja el efecto (llega al maximo a x5; la 1.3.5 = 6)
        public float RtTope = 0.6f;   // (1.3.6) rt_tope: oscurecimiento maximo (0,6 en la 1.3.5)
        public float RtBorde = 1f;   // (1.3.6, ronda 13) rt_borde: el efecto solo cerca de bordes / detalle (0 = como la 1.3.5: tambien en zonas lisas)
        public float RtThick = 1.3f, RtTurn = 0f, RtContact = 0f;   // rt_giro: cuanto baja el efecto al girar / panear rapido (0 = nada, 1 = todo)   // (1.3.5) rt_grosor: desde que salto de relieve (en unidades de altura) deja de tapar (silueta delante del fondo, no relieve)   // (1.3.5) rt_estable: ruido fijo en el tiempo + limpieza en la misma imagen (0 = lo de la 1.3.4: ruido por imagen y solo la acumulacion)
        public float RtRefl = 0f, RtReflRange = 0.3f;   // (1.3.4) rt_reflejos: 0 = nunca (de serie: sin profundidad reflejaban el coche sobre si mismo y el HUD en la carretera), > 0 esa fuerza, -1 = solo en el nivel Alto (0,35); rt_reflejos_rango (del alto)   // (1.3.4) rt_nivel=1..3 (Bajo / Medio / Alto): escala las fuerzas (lo que da el menu del mando)
        // (1.3.7, fantasmas) rt_desoc=0..3 (1; 0 = apagado, como la 1.3.6): rechazo estricto de la historia comparando el base de ahora con el anterior reproyectado
        //   (mas alto = mas estricto; umbrales de abajo / rt_desoc); rt_desoc_luma (0,08: salto de luma), rt_desoc_tono (0,15: salto de tono azul-rojo, el cielo tras
        //   una silueta oscura), rt_desoc_flujo (14 px de trabajo por imagen: por encima la historia vale 0; 0 = sin ese corte);
        //   rt_filtro_paso=1..4 (2: radio del filtro espacial, antes 3 / 2), rt_filtro_borde=0.5..6 (2,5: x la parada por borde de luma / relieve, antes 1)
        public float RtDesoc = 0f, RtDesocL = 0.08f, RtDesocC = 0.15f, RtDesocV = 14f, RtFiltEdge = 1f;   // (1.3.9, REAL138) rt_desoc 0 y filtro 3 / 1 de serie: el rechazo estricto no mejoraba el temblor y empeoraba el halo / fantasma sintetico
        public int RtFiltStep = 3;
        public float RtBias = 0.05f, RtStart = 3f;   // rt_sesgo: el horizonte minimo que cuenta; rt_inicio: px de trabajo desde los que marcha el rayo   // rt_recorte: la historia, a la media +- N desviaciones de la vecindad de ahora
        // (1.3.11, "ghosting brutal") sin estelas por construccion: la historia pesa como mucho rt_hist_max (0,30; antes 0,75) y 0 al instante si la
        // luma reproyectada salta mas de rt_hist_luma (0,035), si el flujo pasa de rt_hist_flujo px de la entrada (1,5) o en un borde (Sobel de la
        // luma de ahora > rt_hist_sobel); el ruido se limpia en la MISMA imagen con rt_atrous=1 (A-Trous de 2 pasadas guiado solo por luma, croma
        // y Sobel de ahora, rt_atrous_sigma 0,025); rt_envolvente=1: lo acumulado no sale de la caja 3x3 de lo de ahora; rt_halo=1: el lado claro
        // y liso de un borde fuerte no recibe sombra ni contraste, y una silueta rodeada de cielo no recibe luz rebotada.
        // Volver a la 1.3.9: rt_hist_max=0.75 rt_hist_luma=0 rt_hist_flujo=0 rt_hist_sobel=0 rt_atrous=0 rt_envolvente=0 rt_halo=0
        // (2.1.3, 'reduce su parpadeo') rt_hist_max 0 -> 0,5: con los cortes de arriba (salto de luma, flujo > 1,5 px, borde) la historia solo vale en
        // lo quieto y liso, y con ella el limite de cambio por imagen (rt_limite). Medido (nivel Alto, 1080p): temblor relativo Fallout 4 0,064 -> 0,062
        // (con los vectores del motor 0,060), oscurecido 0,071 -> 0,067 (0,065); GTA V igual; halo igual. rt_hist_max=0 = como la 2.1.2
        public float RtHistMax = 0.65f, RtHistLuma = 0.035f, RtHistFlow = 1.5f, RtHistSobel = 0.06f, RtSigma = 0.025f;
        public bool RtAtrous = true, RtEnvelope = true, RtHalo = true;
        // (29-11, agente 2002, "reduce el halo en los bordes") rt_halo=2 (de serie): el lado claro y liso tambien junto a siluetas de contraste medio
        // (cielo con neblina sobre arboles, colinas; EngineRtShaders.Filter) y rt_halo_ao (1,12: la oclusion de mas que devuelve el efecto medio que
        // eso quita, solo con rt_halo=2). Medido (1080p, nivel 3 / 2, 30 imagenes en movimiento): Fallout 4 halo 1,60 -> 1,20 (puntos > 4: 12,0 ->
        // 6,5 %), nivel 2 1,20 -> 0,93 (6,7 -> 4,1 %), efecto y temblor iguales; GTA V nivel 3 sin rt_halo_ao 1,05 -> 0,47 (7,9 -> 2,5 %). Mismo coste.
        // rt_halo=1 = como antes
        public bool RtHalo2 = true;
        public float RtHaloAo = 1.12f;
        // (1.3.13, "sigue sin ser perfecto": halos oscuros en el cielo junto a edificios, contornos negros, parches sin efecto) rt_siluetas=0..0.6
        // (0,15; 0 = como la 1.3.12): salto de luma a partir del cual lo de al lado es otra superficie: no entra en el relieve, no tapa, no da sombra
        // ni luz rebotada, y la puerta de bordes tiene suelo. rt_hud_estricto=1: la mascara de HUD ya no se enciende sola en texturas en movimiento.
        public float RtSil = 0.15f;
        public bool RtHudStrict = true;
        // (2.2.0) rt_mov_estable=1: la historia sigue pesando al mover la camara con la reproyeccion valida (sin el parpadeo de las sombras en
        // movimiento; EngineRtShaders.cs Accum). 0 = como la 2.1.6
        public bool RtMovEstable = true;
        public float RtLocal = 0f;      // rt_realce=0..0.3: contraste local segun el relieve (0,16 = como la 1.3.12)
        public float RtOutline = 0.8f;   // rt_contorno=0..1: cuanto se quita el oscurecido justo en las siluetas (0 = como la 1.3.12)
        // (rt2, "sitios de baja resolucion y cuerpos grises") rt_difusion=0..12 (5): cuanto se promedia el factor (puntos de trabajo) para que sea
        // luz blanda y no un dibujo a la resolucion de trabajo encima de la imagen (0 = sin promediar fuera de lo liso); rt_color=1: el tinte solo
        // en lo neutro (la piel y la ropa no pierden su color), aclarar no recorta canales y lo aclarado gana algo de color (0 = como antes)
        // (2.1.2, "que en juegos oscuros como Bloodborne se note mas") rt_oscuro_auto=0..3: la rodilla y la luz rebotada relativas a la luma media
        // de una zona ancha (EngineRtShaders.Filter); 0 = como la 2.1.1
        public int RtOscuroAuto = 0;
        // (2.1.3, 'reduce su parpadeo') rt_vectores_motor=1: los vectores del motor (por punto, a la resolucion de entrada; con Enhanced RT
        // encendido se calculan siempre) como candidato de los vectores finos del RT: la historia se trae de donde de verdad estaba (0 = como antes)
        // (medido: sin escalado temporal ni generacion, calcularlos solo para el RT costaba ~2 ms a 1080p para un 2-3 % menos de temblor:
        // 1 = usarlos si ya estan; 2 = calcularlos siempre)
        public int RtVecMotor = 1;
        public float RtSpread = 5f;
        public bool RtKeepColor = true;
        // rt_difusion_ao=1..2 (1,18): al repartir la sombra y quitar los contornos la oscuridad media bajaba ~15-20 %: se compensa en la oclusion
        public float RtSpreadAo = 1.18f;
        // (28-11, "zonas donde ya parpadean parpadean mucho mas") donde la captura ya parpadea, el factor no sigue al destello (EngineRtShaders.Estab):
        // rt_parpadeo=0..0.95 (peso maximo de la imagen anterior alli), rt_parpadeo_bajo / rt_parpadeo_alto (umbral del parpadeo de la luma, 0..1),
        // rt_parpadeo_baja=0..1 (cuanto se baja el efecto donde parpadea de verdad: de alto a 4x alto), rt_parpadeo_vel (px de trabajo por imagen
        // desde los que ya no se mezcla). Medido (nivel 3, 1080p, sin DLSS 5), cambio del efecto de una imagen a la siguiente: GTA V en coche,
        // donde la captura parpadea -12 %, algo -6 %, estable -3 % (el efecto en lo estable -2 %); imagen quieta con dientes que parpadean -19 % /
        // -13 % / igual. El RT no multiplicaba el parpadeo de la captura (sale igual en proporcion): era su propio temblor, el doble donde la
        // captura parpadea. Mas fuerte (-22 % / -38 %, pero el efecto -10 % en lo que se mueve): rt_parpadeo=0.9 rt_parpadeo_bajo=0
        // rt_parpadeo_alto=0.006 rt_parpadeo_vel=40. Volver a como antes del 28-11: rt_parpadeo=0 rt_parpadeo_baja=0
        public float RtFlk = 0.85f, RtFlkLo = 0.002f, RtFlkHi = 0.012f, RtFlkAten = 0.4f, RtFlkVel = 32f;
        static float Fr(string v, float lo, float hi) { return (float)Math.Max(lo, Math.Min(hi, double.Parse(v.Trim().Replace(',', '.'), CultureInfo.InvariantCulture))); }
        bool ApplyRt(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "rt": case "enhanced_rt": Rt = B(val); return true;
                case "rt_fuerza": RtStrength = Fr(val, 0, 2); return true;
                case "rt_rodilla": RtRodilla = Fr(val, 0.005f, 0.25f); return true;   // (29-11)
                case "rt_rodilla_media": RtRodillaMedia = B(val); return true;   // (29-11)
                case "rt_oscuro": RtOscuro = Fr(val, 0, 4); return true;   // (29-11)
                case "rt_oscuro_auto": RtOscuroAuto = (int)Fr(val, 0, 3); return true;   // (2.1.2: EngineRtShaders.Filter)
                case "rt_vectores_motor": RtVecMotor = (int)Fr(val, 0, 2); return true;   // (2.1.3: EngineRtShaders.MvFine, EngineMotion.cs)
                case "rt_nivel_fuerza": RtNivelFuerte = B(val); return true;   // (29-11)
                case "rt_ao": RtAo = Fr(val, 0, 3); return true;
                case "rt_gi": RtGi = Fr(val, 0, 3); return true;
                case "rt_radio": RtRadius = Fr(val, 0.005f, 0.15f); return true;
                case "rt_altura": RtHeight = Fr(val, 0.1f, 4); return true;
                case "rt_relieve": RtRelief = Fr(val, 0.2f, 10); return true;
                case "rt_escala": RtScale = Math.Max(0, Math.Min(4, I(val))); return true;
                case "rt_rayos": RtDirs = Math.Max(1, Math.Min(8, I(val))); return true;
                case "rt_pasos": RtSteps = Math.Max(2, Math.Min(16, I(val))); return true;
                case "rt_historia": RtMaxLen = Math.Max(1, Math.Min(32, I(val))); return true;
                case "rt_hud": RtHud = B(val); return true;
                case "rt_recorte": RtClip = Fr(val, 0.5f, 4); return true;
                case "rt_salto": RtSalto = Fr(val, 0, 2); return true;
                case "rt_sesgo": RtBias = Fr(val, 0, 0.6f); return true;
                case "rt_inicio": RtStart = Fr(val, 1, 6); return true;
                case "rt_tinte": RtTint = Fr(val, 0, 1.5f); return true;
                case "rt_suave": RtSmooth = Fr(val, 0, 1); return true;
                case "rt_sombra": RtShadow = Fr(val, 0, 2); return true;
                case "rt_lejos": RtFar = Fr(val, 0.02f, 0.4f); return true;
                case "rt_arriba": RtUp = Fr(val, 0, 4); return true;
                case "rt_reflejos": RtRefl = Fr(val, -1, 1); return true;
                case "rt_reflejos_rango": RtReflRange = Fr(val, 0.05f, 0.6f); return true;
                case "rt_contacto": RtContact = Fr(val, 0, 1); return true;
                case "rt_limite": RtLimit = Fr(val, 0, 1); return true;
                case "rt_giro_v": RtGiroV = Fr(val, 1, 12); return true;
                case "rt_tope": RtTope = Fr(val, 0.1f, 0.6f); return true;
                case "rt_borde": RtBorde = Fr(val, 0, 1); return true;
                case "rt_giro": RtTurn = Fr(val, 0, 1); return true;
                case "rt_grosor": RtThick = Fr(val, 0.3f, 3); return true;
                case "rt_estable": RtStable = B(val); return true;
                case "rt_desoc": RtDesoc = Fr(val, 0, 3); return true;
                case "rt_desoc_luma": RtDesocL = Fr(val, 0.01f, 0.5f); return true;
                case "rt_desoc_tono": RtDesocC = Fr(val, 0.02f, 1); return true;
                case "rt_desoc_flujo": RtDesocV = Fr(val, 0, 60); return true;
                case "rt_filtro_paso": RtFiltStep = Math.Max(1, Math.Min(4, I(val))); return true;
                case "rt_filtro_borde": RtFiltEdge = Fr(val, 0.5f, 6); return true;
                case "rt_nivel": RtLevel = Math.Max(1, Math.Min(3, I(val))); return true;
                case "rt_hist_max": RtHistMax = Fr(val, 0, 0.97f); return true;
                case "rt_hist_luma": RtHistLuma = Fr(val, 0, 1); return true;
                case "rt_hist_flujo": RtHistFlow = Fr(val, 0, 200); return true;
                case "rt_hist_sobel": RtHistSobel = Fr(val, 0, 2); return true;
                case "rt_atrous": RtAtrous = B(val); return true;
                case "rt_atrous_sigma": RtSigma = Fr(val, 0.005f, 0.3f); return true;
                case "rt_envolvente": RtEnvelope = B(val); return true;
                case "rt_post": RtPost = B(val); return true;
                case "rt_siluetas": RtSil = Fr(val, 0, 0.6f); return true;
                case "rt_hud_estricto": RtHudStrict = B(val); return true;
                case "rt_mov_estable": RtMovEstable = B(val); return true;
                case "rt_contorno": RtOutline = Fr(val, 0, 1); return true;
                case "rt_realce": RtLocal = Fr(val, 0, 0.3f); return true;
                case "rt_difusion": RtSpread = Fr(val, 0, 12); return true;
                case "rt_color": RtKeepColor = B(val); return true;
                case "rt_difusion_ao": RtSpreadAo = Fr(val, 1, 2); return true;
                case "rt_halo": RtHalo = val.Trim() != "0"; RtHalo2 = val.Trim() == "2"; return true;   // (29-11, agente 2002: 2 = mas ancho)
                case "rt_halo_ao": RtHaloAo = Fr(val, 1, 1.5f); return true;   // (29-11, agente 2002)
                case "rt_parpadeo": RtFlk = Fr(val, 0, 0.95f); return true;
                case "rt_parpadeo_bajo": RtFlkLo = Fr(val, 0, 1); return true;
                case "rt_parpadeo_alto": RtFlkHi = Fr(val, 0.001f, 1); return true;
                case "rt_parpadeo_baja": RtFlkAten = Fr(val, 0, 1); return true;
                case "rt_parpadeo_vel": RtFlkVel = Fr(val, 0.5f, 60); return true;
                case "rt_depuracion": RtDebug = Math.Max(0, Math.Min(3, I(val))); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        const int RtTabs = 18, RtMarks = 11;   // (28-11: + tabla 17, el factor estable donde la captura parpadea)
        readonly ID3D12Resource[] rtFs = new ID3D12Resource[2], rtFlk = new ID3D12Resource[2];
        ID3D12PipelineState psoRtEstab;   // por paridad: prep, down, height, mvc, mvf, trace, accum, filter, comp, (1.3.5) den (tabla 9; marca tras el trazado)
        bool rtReady, rtBroken, rtValid, rtOnSaid, rtStableBound, rtAtrousBound;
        ID3D12Resource rtSob;
        ID3D12PipelineState psoRtSobel, psoRtAtrous, psoRtDil, psoRtFlat;
        ID3D12Resource rtFl0, rtFl1;
        ID3D12Resource rtDil0, rtDil1;
        ID3D12Resource rtInRef, rtOutRef, rtMvRef;   // (2.1.3: + los vectores del motor de la tabla 4)
        float rtPostRefl;
        bool RtPostNow { get { return s.RtPost && (inW != outW || inH != outH); } }
        int rtW, rtH, rtCW, rtCH, rtCBW, rtCBH, rtFBW, rtFBH, rtFW, rtFH, rtS, rtCur;
        uint rtFrame;
        ID3D12Resource rtColor, rtHE, rtFMv, rtNoisy, rtFilt, rtCCol, rtRefl, rtDen;
        readonly ID3D12Resource[] rtLum = new ID3D12Resource[2], rtCLum = new ID3D12Resource[2], rtCMv = new ID3D12Resource[2], rtHist = new ID3D12Resource[2], rtHud = new ID3D12Resource[2];
        ID3D12PipelineState psoRtPrep, psoRtDown, psoRtHeight, psoRtMvC, psoRtMvF, psoRtTrace, psoRtAccum, psoRtFilter, psoRtComp, psoRtDen;
        ID3D12DescriptorHeap rtHeap;
        IntPtr rtHeapPtr;
        D3D12_CPU_DESCRIPTOR_HANDLE rtCpu0;
        D3D12_GPU_DESCRIPTOR_HANDLE rtGpu0;
        ID3D12QueryHeap rtQ;
        ID3D12Resource rtTs;
        IntPtr rtTsPtr;
        readonly bool[] rtTsPend = new bool[FramesInFlight];
        double rtMsSum, rtMsMax; int rtMsN; long rtMsAt;
        readonly double[] rtPassSum = new double[RtMarks];

        // (2.1.4, "lagazos": el pintado parado 1405 ms al encender Enhanced RT en GTA VI, 1323 ms de ellos compilando) se compila en otro hilo;
        // mientras, la imagen sigue sin el efecto. rtPsoState: 0 sin pedir, 1 compilando, 2 listos, 3 fallo
        volatile int rtPsoState;
        Exception rtPsoErr;
        bool RtPsosListos()
        {
            if (rtPsoState == 2) return true;
            if (rtPsoState == 3) { Exception e = rtPsoErr ?? new Exception("sombreadores"); rtPsoState = 0; throw e; }
            if (rtPsoState == 1) return false;
            rtPsoState = 1;
            System.Threading.Thread th = new System.Threading.Thread(delegate ()
            {
                try { RtPsos(); rtPsoState = 2; }
                catch (Exception ex) { rtPsoErr = ex; rtPsoState = 3; }
            });
            th.IsBackground = true; th.Name = "Enhanced RT: sombreadores"; th.Start();
            return false;
        }

        void RtPsos()
        {
            if (psoRtPrep != null) return;
            string[] nm = { "rt_prep", "rt_down", "rt_height", "rt_mvc", "rt_mvf", "rt_trace", "rt_accum", "rt_filter", "rt_comp", "rt_den", "rt_sobel", "rt_atrous", "rt_dil", "rt_flat", "rt_estab" };
            string[] src = { RtShaders.Prep, RtShaders.Down, RtShaders.Height, RtShaders.MvCoarse, RtShaders.MvFine, RtShaders.Trace, RtShaders.Accum, RtShaders.Filter, RtShaders.Comp, RtShaders.Den, RtShaders.Sobel, RtShaders.Atrous, RtShaders.Dilate, RtShaders.Flat, RtShaders.Estab };
            byte[][] cs = new byte[nm.Length][];
            long t = Clock.Now;
            System.Threading.Tasks.Parallel.For(0, nm.Length, delegate (int i) { cs[i] = CompileCs(nm[i], src[i]); });
            psoRtPrep = Pso(cs[0]); psoRtDown = Pso(cs[1]); psoRtHeight = Pso(cs[2]); psoRtMvC = Pso(cs[3]); psoRtMvF = Pso(cs[4]);
            psoRtTrace = Pso(cs[5]); psoRtAccum = Pso(cs[6]); psoRtFilter = Pso(cs[7]); psoRtComp = Pso(cs[8]); psoRtDen = Pso(cs[9]); psoRtSobel = Pso(cs[10]); psoRtAtrous = Pso(cs[11]); psoRtDil = Pso(cs[12]); psoRtFlat = Pso(cs[13]); psoRtEstab = Pso(cs[14]);
            Log.Write("Enhanced RT: sombreadores listos (" + Clock.SinceMs(t).ToString("0", CultureInfo.InvariantCulture) + " ms)");
        }

        D3D12_CPU_DESCRIPTOR_HANDLE RtCpu(int par, int tab, int slot) { return rtCpu0.Offset((par * RtTabs + tab) * Shaders.TableSize + slot, inc); }
        void RtSrv(int par, int tab, int slot, ID3D12Resource r, DXGI_FORMAT f)
        {
            D3D12_SHADER_RESOURCE_VIEW_DESC d = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(f);
            dev.CreateShaderResourceView(r, &d, RtCpu(par, tab, slot));
        }
        void RtUav(int par, int tab, int slot, ID3D12Resource r, DXGI_FORMAT f)
        {
            D3D12_UNORDERED_ACCESS_VIEW_DESC d = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(f);
            dev.CreateUnorderedAccessView(r, null, &d, RtCpu(par, tab, U0 + slot));
        }

        void RtFree()
        {
            Bury(rtDil0); Bury(rtDil1); rtDil0 = rtDil1 = null; Bury(rtFl0); Bury(rtFl1); rtFl0 = rtFl1 = null;
            Bury(rtColor); Bury(rtHE); Bury(rtFMv); Bury(rtNoisy); Bury(rtFilt); Bury(rtCCol); Bury(rtRefl); Bury(rtDen); Bury(rtSob);
            rtColor = rtHE = rtFMv = rtNoisy = rtFilt = rtCCol = rtRefl = rtDen = rtSob = null;
            for (int i = 0; i < 2; i++) { Bury(rtLum[i]); Bury(rtCLum[i]); Bury(rtCMv[i]); Bury(rtHist[i]); Bury(rtHud[i]); rtLum[i] = rtCLum[i] = rtCMv[i] = rtHist[i] = rtHud[i] = null; Bury(rtFs[i]); Bury(rtFlk[i]); rtFs[i] = rtFlk[i] = null; }
            rtReady = false; rtValid = false; rtInRef = null; rtOutRef = null; rtLvSeen = -1; rtCfgHash = 0;
        }
        int rtCfgHash;
        int rtLvSeen = -1;   // (1.3.7) el perfil (rt_nivel) con el que se acumulo la historia

        bool RtEnsure()
        {
            // (rt_escala=0, de serie: el trabajo a ~720-800 lineas -4K / 3, 1440p y 1080p / 2-: el efecto es de baja frecuencia y a 4K / 2 costaba
            // ~3,5 ms con Enhanced FG x4 en la grafica)
            int sc = s.RtScale > 0 ? Math.Min(4, s.RtScale) : Math.Max(1, Math.Min(4, (inH + 799) / 800));
            if (rtReady && rtInRef == inColor && rtOutRef == outColor && rtFW == inW && rtFH == inH && rtS == sc && rtStableBound == s.RtStable && rtAtrousBound == s.RtAtrous && rtMvRef == mvec) return true;
            if (!RtPsosListos()) return false;
            // (se reescriben las tablas de su monton: que ninguna imagen anterior siga en la grafica con ellas; pasa al encender o al cambiar de tamaño)
            WaitIdle();
            if (rtReady) RtFree();
            RtPsos();
            const D3D12_RESOURCE_STATES NP = D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE;
            const DXGI_FORMAT H4 = DXGI_FORMAT.R16G16B16A16_FLOAT, H2 = DXGI_FORMAT.R16G16_FLOAT, H1 = DXGI_FORMAT.R16_FLOAT;
            rtS = sc; rtFW = inW; rtFH = inH;
            rtW = Math.Max(16, (inW + sc - 1) / sc); rtH = Math.Max(16, (inH + sc - 1) / sc);
            rtCW = (rtW + 3) / 4; rtCH = (rtH + 3) / 4;
            rtCBW = (rtCW + 3) / 4; rtCBH = (rtCH + 3) / 4;
            rtFBW = (rtW + 7) / 8; rtFBH = (rtH + 7) / 8;
            rtColor = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: color");
            rtHE = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: relieve");
            rtCCol = Tex(H4, rtCW, rtCH, true, NP, "Enhanced RT: color grueso");
            rtRefl = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: reflejo");
            rtFMv = Tex(H4, rtFBW, rtFBH, true, NP, "Enhanced RT: vectores finos");
            rtNoisy = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: trazado");
            rtFilt = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: filtrado");
            rtDen = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: trazado limpio");
            rtSob = Tex(H1, rtW, rtH, true, NP, "Enhanced RT: Sobel");
            rtDil0 = Tex(H1, rtW, rtH, true, NP, "Enhanced RT: bordes cerca, filas");
            rtDil1 = Tex(H1, rtW, rtH, true, NP, "Enhanced RT: bordes cerca");
            rtFl0 = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: liso, filas");
            rtFl1 = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: filtrado final");
            for (int i = 0; i < 2; i++)
            {
                rtLum[i] = Tex(H1, rtW, rtH, true, NP, "Enhanced RT: luma " + i);
                rtCLum[i] = Tex(H1, rtCW, rtCH, true, NP, "Enhanced RT: luma gruesa " + i);
                rtCMv[i] = Tex(H4, rtCBW, rtCBH, true, NP, "Enhanced RT: vectores gruesos " + i);
                rtHist[i] = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: historia " + i);
                rtHud[i] = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: HUD " + i);   // (1.3.5) x HUD, y largo, z velocidad suavizada
                rtFs[i] = Tex(H4, rtW, rtH, true, NP, "Enhanced RT: factor estable " + i);   // (28-11) el factor final donde la captura parpadea
                rtFlk[i] = Tex(H1, rtW, rtH, true, NP, "Enhanced RT: parpadeo de la captura " + i);
            }
            object o;
            Guid iid;
            if (rtHeap == null)
            {
                D3D12_DESCRIPTOR_HEAP_DESC hd = new D3D12_DESCRIPTOR_HEAP_DESC();
                hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE.CBV_SRV_UAV;
                hd.NumDescriptors = (uint)(2 * RtTabs * Shaders.TableSize);
                hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAGS.SHADER_VISIBLE;
                iid = typeof(ID3D12DescriptorHeap).GUID;
                Hr.Check(dev.CreateDescriptorHeap(ref hd, ref iid, out o), "CreateDescriptorHeap (Enhanced RT)");
                rtHeap = (ID3D12DescriptorHeap)o;
                rtHeapPtr = Com.BorrowPtr(rtHeap, typeof(ID3D12DescriptorHeap));
                rtHeap.GetCPUDescriptorHandleForHeapStart(out rtCpu0);
                rtHeap.GetGPUDescriptorHandleForHeapStart(out rtGpu0);
                D3D12_QUERY_HEAP_DESC qhd = new D3D12_QUERY_HEAP_DESC();
                qhd.Type = D3D12_QUERY_HEAP_TYPE.TIMESTAMP;
                qhd.Count = FramesInFlight * RtMarks;
                iid = typeof(ID3D12QueryHeap).GUID;
                Hr.Check(dev.CreateQueryHeap(ref qhd, ref iid, out o), "CreateQueryHeap (Enhanced RT)");
                rtQ = (ID3D12QueryHeap)o;
                rtTs = MakeBuffer(D3D12_HEAP_TYPE.READBACK, 8 * RtMarks * FramesInFlight, D3D12_RESOURCE_STATES.COPY_DEST, "Enhanced RT: tiempos");
                Hr.Check(rtTs.Map(0, null, out rtTsPtr), "Map Enhanced RT tiempos");
            }
            D3D12_SHADER_RESOURCE_VIEW_DESC nsd = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(ColorFmt);
            D3D12_UNORDERED_ACCESS_VIEW_DESC nud = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(ColorFmt);
            for (int t = 0; t < 2 * RtTabs; t++)
            {
                for (int i = 0; i < U0; i++) dev.CreateShaderResourceView(null, &nsd, rtCpu0.Offset(t * Shaders.TableSize + i, inc));
                for (int i = U0; i < Shaders.TableSize; i++) dev.CreateUnorderedAccessView(null, null, &nud, rtCpu0.Offset(t * Shaders.TableSize + i, inc));
            }
            for (int p = 0; p < 2; p++)
            {
                int q = 1 - p;
                RtSrv(p, 0, 0, inColor, ColorFmt); RtUav(p, 0, 0, rtColor, H4); RtUav(p, 0, 1, rtLum[p], H1);
                RtSrv(p, 1, 0, rtLum[p], H1); RtSrv(p, 1, 1, rtColor, H4); RtUav(p, 1, 0, rtCLum[p], H1); RtUav(p, 1, 1, rtCCol, H4);
                RtSrv(p, 2, 0, rtLum[p], H1); RtSrv(p, 2, 1, rtCLum[p], H1); RtUav(p, 2, 0, rtHE, H4);
                RtSrv(p, 3, 0, rtCLum[p], H1); RtSrv(p, 3, 1, rtCLum[q], H1); RtSrv(p, 3, 2, rtCMv[q], H4); RtUav(p, 3, 0, rtCMv[p], H4);
                RtSrv(p, 4, 0, rtLum[p], H1); RtSrv(p, 4, 1, rtLum[q], H1); RtSrv(p, 4, 2, rtCMv[p], H4); RtUav(p, 4, 0, rtFMv, H4);
                if (mvec != null) RtSrv(p, 4, 3, mvec, DXGI_FORMAT.R16G16_FLOAT);   // (2.1.3, rt_vectores_motor)
                RtSrv(p, 5, 0, rtHE, H4); RtSrv(p, 5, 1, rtColor, H4); RtSrv(p, 5, 2, rtCCol, H4); RtUav(p, 5, 0, rtNoisy, H4);
                RtSrv(p, 6, 0, s.RtStable && !s.RtAtrous ? rtDen : rtNoisy, H4); RtSrv(p, 6, 7, rtSob, H1);
                RtSrv(p, 10, 0, rtLum[p], H1); RtUav(p, 10, 0, rtSob, H1);   // (1.3.11) Sobel de la luma de ahora
                RtSrv(p, 11, 0, rtDen, H4); RtSrv(p, 11, 1, rtColor, H4); RtSrv(p, 11, 2, rtSob, H1); RtUav(p, 11, 0, rtNoisy, H4);   // A-Trous 2a pasada
                RtSrv(p, 6, 1, rtHist[q], H4); RtSrv(p, 6, 2, rtFMv, H4); RtSrv(p, 6, 3, rtLum[p], H1);   // (1.3.13: historia, vectores y luma de la acumulacion; se habian quedado dentro del comentario: sin HUD protegido)
                RtSrv(p, 6, 6, rtColor, H4); RtSrv(p, 6, 4, rtLum[q], H1); RtSrv(p, 6, 5, rtHud[q], H4); RtUav(p, 6, 0, rtHist[p], H4); RtUav(p, 6, 1, rtHud[p], H4);
                RtSrv(p, 7, 0, rtHist[p], H4); RtSrv(p, 7, 1, rtHE, H4); RtSrv(p, 7, 2, rtColor, H4); RtSrv(p, 7, 3, rtHud[p], H4); RtSrv(p, 7, 4, rtCCol, H4); RtSrv(p, 7, 5, rtFMv, H4); RtSrv(p, 7, 6, rtDil1, H1); RtUav(p, 7, 0, rtFilt, H4); RtUav(p, 7, 1, rtRefl, H4);
                RtSrv(p, 13, 0, rtHE, H4); RtUav(p, 13, 0, rtDil0, H1); RtSrv(p, 14, 0, rtDil0, H1); RtUav(p, 14, 0, rtDil1, H1);
                RtSrv(p, 15, 0, rtFilt, H4); RtSrv(p, 15, 1, rtHE, H4); RtUav(p, 15, 0, rtFl0, H4); RtSrv(p, 16, 0, rtFl0, H4); RtSrv(p, 16, 1, rtHE, H4); RtSrv(p, 16, 2, rtFilt, H4); RtUav(p, 16, 0, rtFl1, H4);
                if (s.RtAtrous) { RtSrv(p, 9, 0, rtNoisy, H4); RtSrv(p, 9, 1, rtColor, H4); RtSrv(p, 9, 2, rtSob, H1); }
                else { RtSrv(p, 9, 0, rtNoisy, H4); RtSrv(p, 9, 1, rtHE, H4); RtSrv(p, 9, 2, rtLum[p], H1); }
                RtUav(p, 9, 0, rtDen, H4);
                // (28-11) el factor estable (tabla 17: lo filtrado + la anterior donde la captura parpadea) es lo que va a la imagen
                RtSrv(p, 17, 0, rtFl1, H4); RtSrv(p, 17, 1, rtFs[q], H4); RtSrv(p, 17, 2, rtFlk[q], H1); RtSrv(p, 17, 3, rtLum[p], H1); RtSrv(p, 17, 4, rtLum[q], H1); RtSrv(p, 17, 5, rtFMv, H4);
                RtUav(p, 17, 0, rtFs[p], H4); RtUav(p, 17, 1, rtFlk[p], H1);
                RtSrv(p, 8, 0, rtFs[p], H4); RtSrv(p, 8, 1, rtRefl, H4); RtSrv(p, 8, 2, rtHE, H4); RtUav(p, 8, 0, inColor, ColorFmt);
                if (outColor != null && (inW != outW || inH != outH)) { RtSrv(p, 12, 0, rtFs[p], H4); RtSrv(p, 12, 1, rtRefl, H4); RtSrv(p, 12, 2, rtHE, H4); RtUav(p, 12, 0, outColor, ColorFmt); }   // (1.3.12, rt_post)
            }
            rtInRef = inColor; rtOutRef = outColor; rtStableBound = s.RtStable; rtAtrousBound = s.RtAtrous; rtMvRef = mvec;
            rtReady = true; rtValid = false;
            long mb = ((long)rtW * rtH * (8 * 8 + 4 * 2 + 2 * 2 + 8 * 2 + 8 * 2)) >> 20;
            Log.Write("Enhanced RT (experimental): " + inW + "x" + inH + " con trabajo a " + rtW + "x" + rtH + " (~" + mb + " MB de grafica)");
            return true;
        }

        void RtBind(ID3D12PipelineState pso, int tab, uint* c)
        {
            list.SetDescriptorHeaps(1, ref rtHeapPtr);
            list.SetComputeRootSignature(rootSig);
            list.SetPipelineState(pso);
            list.SetComputeRootDescriptorTable(1, rtGpu0.Offset((rtCur * RtTabs + tab) * Shaders.TableSize, inc));
            list.SetComputeRoot32BitConstants(0, 16, c, 0);
        }
        void RtMark(int fi, int k) { list.EndQuery(rtQ, D3D12_QUERY_TYPE.TIMESTAMP, (uint)(fi * RtMarks + k)); }
        void RtW(ID3D12Resource r) { Barrier(r, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS); }
        void RtR(ID3D12Resource r) { Barrier(r, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE); }

        // (rt2) c2 de la mezcla: saturacion desde la que se va quitando el tinte (0,05 -> nada desde 0,18), margen para aclarar y color de lo aclarado
        void RtCompColor(uint* c)
        {
            bool on = s.RtKeepColor;
            c[8] = F(on ? 0.05f : 2f); c[9] = F(on ? 0.18f : 3f); c[10] = F(on ? 2.5f : 100000f); c[11] = F(on ? 0.8f : 0f);
        }

        // En RenderFrame tras RecordDvc (inColor en NON_PIXEL_SHADER_RESOURCE; solo imagenes nuevas)
        void RecordRt(bool newFrame)
        {
            if (!s.Rt || rtBroken)
            {
                if (rtReady) { RtFree(); Log.Write("Enhanced RT: apagado"); }
                rtOnSaid = false;
                return;
            }
            if (!newFrame || inColor == null || inW < 64 || inH < 64) return;
            try { if (!RtEnsure()) return; }
            catch (Exception ex) { rtBroken = true; Log.Write("Enhanced RT no disponible: " + ex.Message + " (se sigue sin el en esta sesion)"); try { RtFree(); } catch { } return; }
            if (!rtOnSaid)
            {
                rtOnSaid = true;
                Log.Write(string.Format(CultureInfo.InvariantCulture, "Enhanced RT encendido: fuerza {0:0.00}, oclusion {1:0.00}, luz rebotada {2:0.00}, {3} rayos x {4} pasos, radio {5:0.000}, HUD {6}",
                    s.RtStrength, s.RtAo, s.RtGi, s.RtDirs, s.RtSteps, s.RtRadius, s.RtHud ? "protegido" : "sin proteger"));
            }
            // (1.3.7) historial limpio al activar Enhanced RT (RtFree lo deja sin validar) y al cambiar de perfil (Bajo / Medio / Alto): la acumulacion
            // del perfil anterior no se mezcla con la del nuevo
            if (rtLvSeen != s.RtLevel) { if (rtLvSeen != -1) rtValid = false; rtLvSeen = s.RtLevel; }
            // (1.3.7) y ante cualquier cambio de ajuste del efecto (fuerza, oclusion, luz, radio, rayos, desoclusion...): la historia acumulada con otros valores no se mezcla
            unchecked
            {
                float[] cf = { s.RtStrength, s.RtAo, s.RtGi, s.RtRadius, s.RtHeight, s.RtRelief, s.RtShadow, s.RtTint, s.RtTope, s.RtBorde, s.RtDesoc, s.RtDesocL, s.RtDesocC, s.RtDesocV, s.RtFiltEdge, s.RtDirs, s.RtSteps, s.RtFiltStep, s.RtHud ? 1 : 0, s.RtHistMax, s.RtHistLuma, s.RtHistFlow, s.RtHistSobel, s.RtSigma, s.RtAtrous ? 1 : 0, s.RtEnvelope ? 1 : 0, s.RtHalo ? (s.RtHalo2 ? 2 + s.RtHaloAo : 1) : 0, s.RtSil, s.RtHudStrict ? 1 : 0, s.RtOutline, s.RtLocal, s.RtSpread, s.RtSpreadAo, s.RtFlk, s.RtFlkLo, s.RtFlkHi, s.RtFlkAten, s.RtFlkVel };
                int hh = 17;
                for (int i = 0; i < cf.Length; i++) hh = hh * 31 + (int)(cf[i] * 1000f);
                if (rtCfgHash != hh) { if (rtCfgHash != 0) rtValid = false; rtCfgHash = hh; }
            }
            int fi = rfFi;
            if (rtTsPend[fi])
            {
                ulong* ts = (ulong*)((byte*)rtTsPtr + fi * 8 * RtMarks);
                if (ts[RtMarks - 1] > ts[0] && tsFreq > 0)
                {
                    double ms = (ts[RtMarks - 1] - ts[0]) * 1000.0 / tsFreq;
                    if (ms < 200)
                    {
                        rtMsSum += ms; rtMsN++; if (ms > rtMsMax) rtMsMax = ms;
                        for (int k = 1; k < RtMarks; k++) rtPassSum[k] += ts[k] > ts[k - 1] ? (ts[k] - ts[k - 1]) * 1000.0 / tsFreq : 0;
                    }
                }
                rtTsPend[fi] = false;
            }
            if (rtMsN > 0 && Clock.SinceMs(rtMsAt) > 10000)
            {
                string[] pn = { "", "reducir", "gruesa", "relieve", "vec_g", "vec_f", "trazado", "limpiar", "acumular", "filtro", "mezcla" };
                string det = "";
                for (int k = 1; k < RtMarks; k++) { det += (k > 1 ? " " : "") + pn[k] + " " + (rtPassSum[k] / rtMsN).ToString("0.00", CultureInfo.InvariantCulture); rtPassSum[k] = 0; }
                Log.Write(string.Format(CultureInfo.InvariantCulture, "Enhanced RT: {0:0.00} ms de grafica por imagen nueva (peor {1:0.00}, {2} imagenes; {3}x{4} -> trabajo {5}x{6}; {7})",
                    rtMsSum / rtMsN, rtMsMax, rtMsN, inW, inH, rtW, rtH, det));
                rtMsSum = 0; rtMsN = 0; rtMsMax = 0; rtMsAt = Clock.Now;
            }
            list.EndQuery(rtQ, D3D12_QUERY_TYPE.TIMESTAMP, (uint)(fi * RtMarks));
            rtCur ^= 1;
            rtFrame++;
            uint* c = stackalloc uint[16];
            uint valid = rtValid ? 1u : 0u;
            // 1. reducir
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = (uint)rtS; c[4] = F(1f / inW); c[5] = F(1f / inH);
            RtW(rtColor); RtW(rtLum[rtCur]);
            RtBind(psoRtPrep, 0, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1);
            RtR(rtColor); RtR(rtLum[rtCur]); RtMark(fi, 1);
            // 2. luma gruesa
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtCW; c[1] = (uint)rtCH; c[4] = F(1f / rtW); c[5] = F(1f / rtH);
            RtW(rtCLum[rtCur]); RtW(rtCCol); RtBind(psoRtDown, 1, c); list.Dispatch(Groups(rtCW, 8), Groups(rtCH, 8), 1); RtR(rtCLum[rtCur]); RtR(rtCCol); RtMark(fi, 2);
            // 3. relieve
            float rad = Math.Max(3f, s.RtRadius * rtH);
            // (29-11, el usuario: "haz el efecto mas notorio ... en Bloodborne apenas se percibe") Bajo 0,9 -> 1,1, Medio 1,6 -> 2,0, Alto 2,3 -> 2,8
            // (lo oscuro sigue con su tope rt_tope y el limite del filtro). rt_nivel_fuerza=0 = como antes
            float lv = !s.RtNivelFuerte ? (s.RtLevel <= 1 ? 0.9f : s.RtLevel >= 3 ? 2.3f : 1.6f) : (s.RtLevel <= 1 ? 1.1f : s.RtLevel >= 3 ? 2.8f : 2.0f);   // (1.3.6, 'que se note mas': Bajo 0,7 -> 0,9, Medio 1,2 -> 1,6, Alto 1,8 -> 2,3; sin quemar: Tope y el limite 1,3 del filtro)   // (1.3.6: Alto 1,35 -> 1,6: Medio queda limpio y mas suave, Alto es el que se nota)   // (1.3.4) Bajo / Medio / Alto
            float refl = s.RtRefl >= 0 ? s.RtRefl * s.RtStrength : (s.RtLevel >= 3 ? 0.35f * s.RtStrength : 0f);
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[4] = F(1f / rtCW); c[5] = F(1f / rtCH); c[6] = F(Math.Max(1.5f, rad * 0.25f)); c[7] = F(s.RtRelief); c[8] = F(Math.Max(3f, 0.06f * rtCH)); c[9] = F(s.RtSmooth); c[10] = F(s.RtSil); c[11] = F(s.RtOscuro);   // (29-11, rt_oscuro)
            RtW(rtHE); RtBind(psoRtHeight, 2, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtHE); RtMark(fi, 3);
            // 4-5. vectores propios (ahora -> anterior)
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtCW; c[1] = (uint)rtCH; c[2] = (uint)rtCBW; c[3] = (uint)rtCBH; c[4] = valid;
            RtW(rtCMv[rtCur]); RtBind(psoRtMvC, 3, c); list.Dispatch(Groups(rtCBW, 8), Groups(rtCBH, 8), 1); RtR(rtCMv[rtCur]); RtMark(fi, 4);
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = (uint)rtFBW; c[3] = (uint)rtFBH; c[4] = (uint)rtCBW; c[5] = (uint)rtCBH; c[6] = valid;
            c[7] = s.RtVecMotor > 0 && mvHechos && mvec != null && rtMvRef == mvec ? 1u : 0u; c[8] = F((float)inW / Math.Max(1, rtW));   // (2.1.3, rt_vectores_motor)
            RtW(rtFMv); RtBind(psoRtMvF, 4, c); list.Dispatch(Groups(rtFBW, 8), Groups(rtFBH, 8), 1); RtR(rtFMv); RtMark(fi, 5);
            // 6. trazado
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = s.RtStable ? 0u : rtFrame; c[3] = (uint)Math.Max(1, s.RtDirs) | ((uint)(s.RtSil * 1000f + 0.5f) << 8);
            c[4] = (uint)Math.Max(2, s.RtSteps); c[5] = F(rad); c[6] = F(rad * s.RtHeight); c[7] = F(s.RtBias); c[8] = F(Math.Min(s.RtStart, rad * 0.5f));
            c[9] = F(s.RtShadow * lv); c[10] = F(Math.Max(6f, s.RtFar * rtH)); c[11] = F(s.RtUp); c[12] = F(1f / rtCW); c[13] = F(1f / rtCH); c[14] = F(s.RtThick); c[15] = F(s.RtContact);
            RtW(rtNoisy); RtBind(psoRtTrace, 5, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtNoisy); RtMark(fi, 6);
            // 6b. (1.3.5) limpieza en la misma imagen (quita el patron fijo 4x4 del trazado)
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH;
            RtW(rtSob); RtBind(psoRtSobel, 10, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtSob);
            if (s.RtAtrous)
            {
                // (1.3.11) dos pasadas A-Trous (paso 1 y 2) en la misma imagen: trazado -> limpio -> trazado (la acumulacion lee la ultima)
                c[2] = 1; c[4] = F(s.RtSigma);
                RtW(rtDen); RtBind(psoRtAtrous, 9, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtDen);
                c[2] = 2;
                RtW(rtNoisy); RtBind(psoRtAtrous, 11, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtNoisy);
            }
            else if (s.RtStable)
            {
                for (int i = 0; i < 16; i++) c[i] = 0;
                c[0] = (uint)rtW; c[1] = (uint)rtH; c[4] = F(6f * s.RtFiltEdge); c[5] = F(10f * s.RtFiltEdge);
                RtW(rtDen); RtBind(psoRtDen, 9, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtDen);
            }
            RtMark(fi, 7);
            // 7. acumulacion
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = (uint)rtFBW; c[3] = (uint)rtFBH; c[4] = valid; c[5] = F(s.RtMaxLen); c[6] = F(s.RtClip); c[7] = F(s.RtSalto);   // (1.3.5, SOMBRAS) rt_salto
            // (1.3.11) c[8] = peso maximo de la historia | salto de luma (medias precisiones); c[9] = flujo (px de trabajo) | Sobel; el bit 31 de
            // c[4] = envolvente. Con rt_hist_max bajo el limite de cambio (rt_limite) no va: acercaba lo de ahora a lo viejo
            c[8] = Half2(s.RtHistMax, s.RtHistLuma); c[9] = Half2(s.RtHistFlow / Math.Max(1f, (float)rtS), s.RtHistSobel); c[10] = F(s.RtHistMax < 0.5f ? 0f : s.RtLimit);
            if (s.RtEnvelope) c[4] |= 0x80000000u;
            if (s.RtHudStrict) c[4] |= 0x40000000u;
            if (s.RtMovEstable) c[4] |= 0x20000000u;   // (2.2.0)
            c[11] = F(s.RtDesoc); c[12] = F(s.RtDesocV); c[13] = F(s.RtDesocC); c[14] = F(s.RtDesocL);   // (1.3.7) rechazo estricto de desoclusion
            RtW(rtHist[rtCur]); RtW(rtHud[rtCur]);
            RtBind(psoRtAccum, 6, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1);
            RtR(rtHist[rtCur]); RtR(rtHud[rtCur]); RtMark(fi, 8);
            // 7b. (1.3.12) bordes cerca, sin huecos
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = 1;
            RtW(rtDil0); RtBind(psoRtDil, 13, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtDil0);
            c[2] = 0;
            RtW(rtDil1); RtBind(psoRtDil, 14, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtDil1);
            // 8. filtro
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = (uint)s.RtDebug | (s.RtRodillaMedia ? 16u : 0u) | (s.RtHalo ? 256u : 0u) | (s.RtHalo && s.RtHalo2 ? 32u : 0u) | (s.RtSil > 0 ? 512u : 0u) | ((uint)(s.RtOutline * 100f + 0.5f) << 10) | ((uint)(s.RtLocal * 100f + 0.5f) << 17) | ((uint)Math.Max(0, Math.Min(255, (int)(s.RtRodilla * 1000f + 0.5f))) << 24) | ((uint)Math.Max(0, Math.Min(3, s.RtOscuroAuto)) << 6); c[3] = F(s.RtTope);   // (29-11, rt_rodilla)
            c[4] = F(s.RtAo * lv * (s.RtSpread > 0 ? s.RtSpreadAo : 1f) * (s.RtHalo && s.RtHalo2 ? s.RtHaloAo : 1f)); c[5] = F(s.RtGi * lv); c[6] = F(s.RtStrength); c[7] = F(s.RtHud ? 1f : 0f);   // (29-11, agente 2002: rt_halo_ao)
            c[8] = F(refl); c[9] = F(s.RtReflRange); c[10] = F(s.RtTint); c[11] = F(s.RtTurn); c[12] = F(s.RtFiltEdge); c[13] = F((float)s.RtFiltStep); c[14] = F(s.RtBorde); c[15] = F(s.RtGiroV);
            RtW(rtFilt); RtW(rtRefl); RtBind(psoRtFilter, 7, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtFilt); RtR(rtRefl);
            // 8b. (1.3.12) lo liso, sin manchas
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = 1; c[4] = F(s.RtSpread); c[5] = F(0.12f); c[6] = F(0.30f);
            RtW(rtFl0); RtBind(psoRtFlat, 15, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtFl0);
            c[2] = 0;
            RtW(rtFl1); RtBind(psoRtFlat, 16, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtFl1);
            // 8c. (28-11) donde la captura ya parpadea, el factor no sigue al destello (rt_parpadeo; 0 y rt_parpadeo_baja=0 = copia, como antes)
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)rtW; c[1] = (uint)rtH; c[2] = (uint)rtFBW; c[3] = (uint)rtFBH; c[4] = valid;
            c[5] = F(s.RtFlk); c[6] = F(s.RtFlkLo); c[7] = F(Math.Max(s.RtFlkLo + 0.001f, s.RtFlkHi)); c[8] = F(s.RtFlkVel); c[9] = F(s.RtFlkAten);
            RtW(rtFs[rtCur]); RtW(rtFlk[rtCur]); RtBind(psoRtEstab, 17, c); list.Dispatch(Groups(rtW, 8), Groups(rtH, 8), 1); RtR(rtFs[rtCur]); RtR(rtFlk[rtCur]); RtMark(fi, 9);
            // 9. a la imagen
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)inW; c[1] = (uint)inH; c[2] = (uint)s.RtDebug; c[3] = refl > 0 ? 1u : 0u;
            c[4] = F(rtW); c[5] = F(rtH); c[6] = F((float)inW / rtW);
            RtCompColor(c);
            rtPostRefl = refl;
            if (!RtPostNow) { RtW(inColor); RtBind(psoRtComp, 8, c); list.Dispatch(Groups(inW, 16), Groups(inH, 8), 1); RtR(inColor); }
            RtMark(fi, 10);
            list.ResolveQueryData(rtQ, D3D12_QUERY_TYPE.TIMESTAMP, (uint)(fi * RtMarks), RtMarks, rtTs, (ulong)(fi * 8 * RtMarks));
            rtTsPend[fi] = true;
            rtValid = true;
        }

        // (1.3.12, rt_post) tras el reescalado (outColor en UNORDERED_ACCESS): la mezcla a la resolucion de salida. Cada vez que el escalador
        // escribe outColor (tambien al repintar la misma imagen: con lo ultimo calculado)
        void RecordRtPost()
        {
            if (!s.Rt || rtBroken || !rtReady || !rtValid || !RtPostNow || rtOutRef != outColor) return;
            uint* c = stackalloc uint[16];
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)outW; c[1] = (uint)outH; c[2] = (uint)s.RtDebug; c[3] = rtPostRefl > 0 ? 1u : 0u;
            c[4] = F(rtW); c[5] = F(rtH); c[6] = F((float)outW / rtW);
            RtCompColor(c);
            UavBarrier(outColor);
            RtBind(psoRtComp, 12, c); list.Dispatch(Groups(outW, 16), Groups(outH, 8), 1);
            UavBarrier(outColor);
            list.SetDescriptorHeaps(1, ref heapPtr);
        }
    }
}
