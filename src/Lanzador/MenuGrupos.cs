// MenuGrupos.cs - 26-11-2026 (1.3.12). La pestaña de Ajustes, ordenada y explicada: las filas por secciones (Fluidez / Imagen), la
// explicacion de la fila enfocada en la tarjeta de abajo y un resumen de lo elegido bajo el titulo. Solo presentacion: ningun ajuste cambia.
// C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class TrayApp
    {
        public const float AjCabeceraAlto = 0.66f;   // (en filas) el titulo de cada seccion
        public const float AjGuiaAjustes = 128;      // (en "u") la tarjeta de explicacion de la pestaña de Ajustes

        // 0 = Fluidez, 1 = Imagen. Lo que no se conozca se queda con la seccion de la fila anterior
        static int AjGrupo(string id, int anterior)
        {
            switch (id)
            {
                case "modo": case "fg": case "tipo": case "efgmul": case "efglat": case "fsrmul": case "smx4": case "xeperf": return 0;
                case "cap": case "esc": case "dlssq": case "fsr4v": case "d5": case "d5info": case "nivel": case "pasadas": case "rt": case "rtq": case "sierra": case "de_vignette": return 1;
                case "pantalla_inicio": case "textos": case "vol": return 2;   // (1.3.13: lo de la app, al final; "textos al aplicar ajustes" tambien, a peticion 28-11)
                default: return anterior;
            }
        }

        static string AjGrupoNombre(int g) { return g == 0 ? Tx.T("FLUIDEZ", "SMOOTHNESS") : g == 1 ? Tx.T("IMAGEN", "PICTURE") : g == GrupoBtMandos ? Tx.T("MANDOS", "CONTROLLERS") : g == GrupoBtAuri ? Tx.T("AURICULARES", "HEADPHONES") : Tx.T("APLICACIÓN", "APP"); }
        // (1.3.13) las secciones de la pestaña Bluetooth (Grupo de sus filas, MenuBluetooth.cs)
        const int GrupoBtDisp = 10, GrupoBtMandos = 11, GrupoBtAuri = 12;   // (2.1.1: la de los auriculares)

        // Tras montar el modelo: las filas de la pestaña de Ajustes por secciones, sin mover el orden dentro de cada una (las demas, detras)
        void AjOrdenaGrupos()
        {
            List<FilaAjuste> fluidez = new List<FilaAjuste>(), imagen = new List<FilaAjuste>(), app = new List<FilaAjuste>(), resto = new List<FilaAjuste>();
            int g = 0;
            foreach (FilaAjuste f in ajFilas)
            {
                if (f.Pagina != 0) { resto.Add(f); continue; }
                int a = AjGrupo(f.Id, g);
                f.Grupo = a;
                if (a == 2) { app.Add(f); continue; }   // (la de la app no arrastra a las que la sigan)
                g = a;
                (g == 0 ? fluidez : imagen).Add(f);
            }
            ajFilas.Clear();
            ajFilas.AddRange(fluidez); ajFilas.AddRange(imagen); ajFilas.AddRange(app); ajFilas.AddRange(resto);
        }

        // Que fila abre cada seccion (segun lo que se ve ahora)
        static void AjMarcaCabeceras(List<FilaAjuste> filas)
        {
            int antes = -1;
            foreach (FilaAjuste f in filas)
            {
                f.Cabecera = false;
                if (!f.Visible || (f.Pagina != 0 && f.Pagina != PagBt)) continue;
                // (1.3.13) en Bluetooth, un titulo solo para la seccion de los mandos (los dispositivos van bajo su tarjeta de estado)
                f.Cabecera = f.Grupo != antes && (f.Pagina == 0 || f.Grupo >= GrupoBtMandos);
                antes = f.Grupo;
            }
        }

        // Los fondos de las filas (una tarjeta por seccion en Ajustes; en las demas pestañas, una por cada tramo entre las tarjetas de
        // estado y los avisos), los titulos de seccion y las rayas entre filas. huecos: cada fila con su sitio, ya desplazado
        void AjDibujaSecciones(Graphics g, List<KeyValuePair<FilaAjuste, RectangleF>> huecos, FilaAjuste foco, float rh, float u, Font f)
        {
            for (int i = 0; i < huecos.Count; i++)
            {
                FilaAjuste fi = huecos[i].Key;
                if (AjFilaAparte(fi)) continue;
                RectangleF primero = huecos[i].Value, ultimo = primero;
                if (fi.Cabecera)
                {
                    float alto = AjCabeceraAlto * rh, cy = primero.Y - alto / 2 + 1 * u;
                    MenuEstilo.Icono(g, fi.Grupo == 0 ? "cuadros" : fi.Grupo == 1 ? "captura" : fi.Grupo == GrupoBtMandos ? "mando" : fi.Grupo == GrupoBtAuri ? "auriculares" : "ajustes", new RectangleF(primero.X + 6 * u, cy - 10 * u, 20 * u, 20 * u), MenuEstilo.Acento);
                    float x = MenuEstilo.Rotulo(g, AjGrupoNombre(fi.Grupo), f, MenuEstilo.Acento, primero.X + 36 * u, cy - f.Height / 2f, 1.8f * u);
                    using (Pen p = new Pen(MenuEstilo.Blanco(30), MenuEstilo.Raya(1f, u))) g.DrawLine(p, x + 12 * u, cy, primero.Right - 6 * u, cy);
                }
                int j = i;
                while (j + 1 < huecos.Count && !AjFilaAparte(huecos[j + 1].Key) && !huecos[j + 1].Key.Cabecera) j++;
                ultimo = huecos[j].Value;
                AjCaja(g, RectangleF.FromLTRB(primero.Left, primero.Top + 1 * u, primero.Right, ultimo.Bottom - 2 * u), u);
                for (int k = i + 1; k <= j; k++)
                {
                    if (huecos[k].Key == foco || huecos[k - 1].Key == foco) continue;
                    RectangleF h = huecos[k].Value;
                    using (Pen p = new Pen(MenuEstilo.Blanco(19), MenuEstilo.Raya(1f, u))) g.DrawLine(p, h.X + 70 * u, h.Y, h.Right - 14 * u, h.Y);
                }
                i = j;
            }
        }

        // Las filas que se dibujan como tarjeta propia (el estado de la pestaña Bluetooth)
        static bool AjFilaAparte(FilaAjuste f) { return f.Id == "btestado"; }

        static void AjCaja(Graphics g, RectangleF r, float u)
        {
            if (r.Height <= 1) return;
            MenuEstilo.Caja(g, r, 16 * u, MenuEstilo.Blanco(11), MenuEstilo.Blanco(22), u);
        }

        // "1080p → DLSS automático · Enhanced FG · 60 fps": lo elegido, bajo el titulo
        string AjResumen()
        {
            List<string> p = new List<string>();
            string cap = AjTexto("cap"), esc = AjTexto("esc");
            if (cap.Length > 0) p.Add(esc.Length > 0 ? cap + " → " + esc : cap);
            FilaAjuste fg = AjFila("fg");
            if (fg != null && fg.Visible) p.Add(fg.Val == "1" ? AjTexto("tipo") : Tx.T("sin generación", "no frame generation"));
            string modo = AjTexto("modo");
            if (modo.Length > 0) p.Add(modo);
            return string.Join("  ·  ", p.ToArray());
        }

        string AjTexto(string id)
        {
            FilaAjuste f = AjFila(id);
            return f != null && f.Visible && f.Sel >= 0 && f.Sel < f.Txts.Count ? f.Txts[f.Sel] : "";
        }

        // (28-11, "lo que te he pedido es que en la app se entienda para que sirven las cosas") cada fila dice PARA QUE SIRVE, cuando
        // ponerla y lo que cuesta, en llano (cabe en la tarjeta: ~3 lineas). Las filas sin texto propio usan su Guia (la de su pestaña)
        static string AjExplica(FilaAjuste f)
        {
            if (f == null) return Tx.T("Revisa los cambios y pulsa Aplicar. Con Cancelar no se toca nada.", "Check your changes and press Apply. Cancel changes nothing.");
            switch (f.Id)
            {
                case "cap": return Tx.T("Para qué sirve: elegir con qué resolución llega la imagen de la consola. Pon la misma que saca la consola (4K si tu capturadora puede). Más resolución = imagen más fina, pero más trabajo para la gráfica.",
                                        "What it's for: the resolution the console picture arrives at. Use the same as the console outputs (4K if your capture card can). Higher = sharper picture, but more work for the GPU.");
                case "modo": return Tx.T("Para qué sirve: decirle a la app a cuántos fotogramas va el juego. Pon el mismo que el juego: 30 (calidad), 40 (equilibrado, consola a 120 Hz), 60 (rendimiento) o 120 (competitivo, sin generación).",
                                         "What it's for: telling the app how many frames the game runs at. Match the game: 30 (quality), 40 (balanced, console at 120 Hz), 60 (performance) or 120 (competitive, no frame generation).");
                case "fg": return Tx.T("Para qué sirve: que el juego se vea más fluido. La app crea imágenes nuevas entre las de la consola (un juego a 30 se ve a 60 o más). A cambio añade algo de retraso. Necesita una tele de 100 Hz o más.",
                                       "What it's for: making the game look smoother. The app creates new frames between the console's (a 30 fps game looks like 60 or more). It adds some delay in exchange. Needs a 100 Hz or faster TV.");
                case "tipo": return Tx.T("Qué programa crea las imágenes nuevas. Smooth Motion: el del driver de NVIDIA, estable. Enhanced FG: el de la app, hasta x4 (experimental). NVIDIA VFG: red neuronal de NVIDIA, gasta más gráfica (experimental).",
                                         "Which program creates the new frames. Smooth Motion: NVIDIA's driver one, stable. Enhanced FG: the app's own, up to x4 (experimental). NVIDIA VFG: NVIDIA's neural network, heavier on the GPU (experimental).");
                case "efgmul": case "fsrmul": case "smx4": return Tx.T("Cuántas imágenes se ven por cada una del juego: x2 = el doble (30 → 60), x4 = cuatro veces (30 → 120). Más = más fluido pero más gráfica y algo más de retraso. Si va a tirones, baja un paso.",
                                                                     "How many frames you see per game frame: x2 = double (30 → 60), x4 = four times (30 → 120). Higher = smoother but more GPU and a bit more delay. If it stutters, go one step down.");
                case "efglat": return Tx.T("Calidad (recomendado): crea cada imagen mezclando dos reales, se ve mejor. Latencia baja: la adivina hacia delante desde la última real; menos retraso pero más fallos al moverse. Con juegos a 30 fps, mejor Calidad.",
                                           "Quality (recommended): builds each frame from two real ones, looks better. Low latency: predicts it forward from the last real one; less delay but more glitches in motion. For 30 fps games, Quality is better.");
                case "fsr4v": return Tx.T("FSR 4 en tu AMD RX 6000 / 7000 o integrada, con FSR4Fast (DLL de AMD modificada por zgauthier2000, no oficial). Exacto: la imagen de AMD, más rápido. Rápido: aún más rápido, algo distinto. Oficial: el FSR de AMD (3.1).",
                                          "FSR 4 on your AMD RX 6000 / 7000 or integrated GPU, via FSR4Fast (AMD DLL modified by zgauthier2000, unofficial). Exact: AMD's picture, faster. Fast: faster still, slightly different. Official: AMD's FSR (3.1).");
                case "xeperf": return Tx.T("Para el generador XeSS: Calidad se ve mejor; Rendimiento gasta menos gráfica. Si va a tirones, pon Rendimiento.",
                                           "For the XeSS generator: Quality looks better; Performance uses less GPU. If it stutters, choose Performance.");
                case "d5": return Tx.T("Para qué sirve: más detalle. Un filtro de NVIDIA redibuja la imagen de la consola antes de ampliarla (texturas y bordes más definidos). Es lo que más gráfica gasta: si va a tirones, bájale el nivel o las pasadas.",
                                       "What it's for: more detail. An NVIDIA filter redraws the console picture before upscaling (sharper textures and edges). It is the most GPU-hungry option: if it stutters, lower its level or passes.");
                case "d5info": return Tx.T("DLSS 5 redibuja la imagen con más detalle, pero no viene con la app: necesita tu propio archivo. Añádelo desde el icono de la bandeja > «Añadir DLSS 5 (tu propio archivo)…». NVIDIA RTX; en AMD RX 9000 / 6000 (RX 7000 a prueba), experimental, con el runtime Mochi de DLSSNR-AMD (mochizuki0323) / AMDNR (3zwr1) y el trabajo de lmxxf (Kien).",
                                           "DLSS 5 redraws the picture with more detail, but it doesn't come with the app: it needs your own file. Add it from the tray icon > \"Add DLSS 5 (your own file)…\". NVIDIA RTX; on AMD RX 9000 / 6000 (RX 7000 on trial), experimental, with the DLSSNR-AMD Mochi runtime (mochizuki0323) / AMDNR (3zwr1) and lmxxf's (Kien) work.");
                case "nivel": return Tx.T("Cuánto cambia DLSS 5 la imagen. Bajo: retoque suave, parecido al original. Alto: mucho más detalle, pero puede inventar cosas que no estaban. Empieza por uno medio.",
                                          "How much DLSS 5 changes the picture. Low: a gentle touch, close to the original. High: much more detail, but it may invent things that weren't there. Start in the middle.");
                case "pasadas": return Tx.T("Cuántas veces se aplica DLSS 5 seguidas. 1 suele bastar. Cada pasada más da algo más de detalle pero gasta otra vez lo mismo de gráfica. Si la gráfica no llega, la app quita pasadas sola.",
                                            "How many times DLSS 5 runs in a row. 1 is usually enough. Each extra pass adds a bit more detail but costs the same GPU again. If the GPU can't keep up, the app removes passes by itself.");
                case "esc": return Tx.T("Para qué sirve: ampliar la imagen de la consola hasta la resolución de la tele sin que se vea borrosa. DLSS (NVIDIA) es el mejor; XeSS, FSR y FSR 1 son las alternativas. «Sin reescalado»: tal cual llega.",
                                        "What it's for: enlarging the console picture to the TV's resolution without blur. DLSS (NVIDIA) is the best; XeSS, FSR and FSR 1 are the alternatives. \"No upscaling\": exactly as it arrives.");
                case "dlssq": return Tx.T("Calidad: DLSS M (4.5), la mejor imagen. Equilibrado: DLSS K (4), algo más ligero. Rendimiento: DLSS E (3), el que menos gráfica gasta. Si va a tirones, baja un escalón.",
                                          "Quality: DLSS M (4.5), the best picture. Balanced: DLSS K (4), a bit lighter. Performance: DLSS E (3), the lightest on the GPU. If it stutters, go one step down.");
                case "sierra": return Tx.T("Para qué sirve: quitar los dientes de sierra en los bordes y el parpadeo de las texturas finas (vallas, hierba, cables). Solo actúa en los bordes: lo demás queda nítido. Fuerte: para lo que más parpadea. Vale para todos los juegos.",
                                           "What it's for: removing jagged edges and shimmering on fine textures (fences, grass, wires). It only works on edges: the rest stays sharp. Strong: for the worst shimmering. Applies to all games.");
                case "rt": if (!Config.RtCompletoVer) return Tx.T("Para qué sirve: dar más profundidad a la imagen. Añade sombras suaves en las esquinas y bajo los objetos, y luz rebotada con el color de lo que hay cerca. Gasta poca gráfica. Experimental.",
                                                              "What it's for: giving the picture more depth. Adds soft shadows in corners and under objects, and bounced light with the colour of what is nearby. Light on the GPU. Experimental.");
                    return Tx.T("Añade sombras y luz rebotada calculadas sobre la imagen. Básico: ligero. Completo: sombras que siguen la forma de las cosas y reflejos suaves en el suelo, usando bastante más gráfica. Experimental.", "Adds shadows and bounced light computed from the picture. Basic: light. Full: shadows that follow the shape of things and soft floor reflections, using much more GPU. Experimental.");
                case "rtq": if (!Config.RtCompletoVer) return Tx.T("Cuánto se notan las sombras y la luz de Enhanced RT: baja (sutil), media o alta (muy marcada).",
                                                               "How strong Enhanced RT's shadows and light are: low (subtle), medium or high (very marked).");
                    return Tx.T("Con el básico, cuánto se nota. Con el completo, a qué resolución se calcula: 50 % es la recomendada; 100 % es más fina y pide mucha más gráfica. El motor mira lo que cabe en tu equipo: usa el 100 % si hay hueco y baja si no llega.", "With Basic, how strong it is. With Full, the calculation resolution: 50% is recommended; 100% is sharper and needs far more GPU. The engine checks what your PC can take: it uses 100% when there is headroom and drops if it cannot keep up.");
                case "de_vignette": return Tx.T("Para qué sirve: algunos juegos oscurecen las esquinas de la pantalla a propósito (viñeta). Esto las aclara para que veas toda la imagen igual de bien.",
                                                "What it's for: some games darken the screen corners on purpose (vignette). This brightens them so the whole picture looks equally clear.");
                case "vol": return Tx.T("El volumen del sonido de la consola que sale por el PC (0 % = silencio, 100 % = tal cual llega, hasta 150 %). Se aplica al momento y se guarda para la próxima vez.",
                                        "The volume of the console sound played by the PC (0% = mute, 100% = as it arrives, up to 150%). Applied right away and remembered for next time.");
                case "textos": return Tx.T("Los avisos que salen en la tele al cambiar algo (por ejemplo «Enhanced FG x2 · 30 → 60 fps»). Con «No» no sale ninguno, salvo los errores importantes en rojo. Se aplica al momento.",
                                           "The notices shown on the TV when you change something (for example \"Enhanced FG x2 · 30 → 60 fps\"). With \"Off\" none appear, except important errors in red. Applied right away.");
                case "pantalla_inicio": return Tx.T("La pantalla de carga con el logo y el nombre grande de ConsoleEnhancer al abrirse. «No»: en su lugar, fondo negro limpio con solo una barra fina de progreso. Se guarda al momento, sin Aplicar.", "The loading screen with the big ConsoleEnhancer logo and name when it opens. \"Off\": a clean black screen with just a thin progress bar instead. Saved right away, no Apply needed.");
                default:
                    if (!string.IsNullOrEmpty(f.Guia)) return f.Guia;
                    return Tx.T("Cambia el valor con izquierda y derecha.", "Change the value with left and right.");
            }
        }
    }
}
