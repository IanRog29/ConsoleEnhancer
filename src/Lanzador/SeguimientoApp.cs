// SeguimientoApp.cs - 26-11-2026 (1.3.11, agente B). C# 5. SeguimientoJuego (src\SeguimientoJuego.cs) dentro de la app.
//
// Causas del "se queda pillado en el juego anterior" que se ven en el codigo (no se ha podido leer el log del usuario):
//  1. Al cambiar de consola no se olvidaba lo que se sabia de la anterior: el reconocedor de la PS5 / Xbox (recoJuego), el juego de antes
//     del menu, el candidato pendiente, la comprobacion de la salida, la casilla "en uso" y la selecccion del HOME de la Switch 2 seguian.
//  2. El reconocedor guardaba el juego entre visitas al menu: una visita sin lectura fiable devolvia el de la visita anterior (o el de otra
//     consola).
//  3. Sin señal / negro (cambiar de entrada, apagar una consola y encender otra) no invalidaba nada.
//  4. Entrar en un juego cuyo nombre no se confirmaba dejaba puesto el perfil del anterior (EnterGame: "sin perfil" y return).
//  5. Jugando no se volvia a mirar que juego era: una transicion de menu perdida (app ocupada, "se sigue con el de antes salvo que se vea
//     arrancar el otro") duraba hasta la siguiente visita al menu.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace ConsoleEnhancer
{
    // Claves de base.ini: juego_seguimiento=1, juego_escenas=1, juego_umbral=45, juego_umbral_otro=65 (juego_seguimiento=0 = como la 1.3.10)
    static class SeguimientoConfig
    {
        public static bool Activo = true;          // juego_seguimiento: comprobacion continua, invalidaciones y guardado en espera
        public static bool PorEscenas = true;      // juego_escenas: cambiar de juego por el HUD de sus escenas (las portadas valen siempre)
        public static double Umbral = 0.45, UmbralOtro = 0.65;
        // (2.1.2) juego_ultimo_supuesto: con la app abierta ya jugando y nada leido, el ultimo juego reconocido de la consola (MenuPs5.cs)
        public static bool UltimoSupuesto = true;

        public static bool Parse(string key, string val)
        {
            string v = (val ?? "").Trim();
            int n;
            bool num = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
            if (key == "juego_seguimiento") { Activo = v != "0"; return true; }
            if (key == "juego_escenas") { PorEscenas = v != "0"; return true; }
            if (key == "juego_ultimo_supuesto") { UltimoSupuesto = v != "0"; return true; }
            // (2.2.2) salida_sin_foco_vieja=1: salir del menu de la PS5 / Xbox sin el foco vuelve a dudar como la 1.3.13 (negro / imagen distinta
            // = "Consola"); de serie, sin foco se sigue con el juego en marcha (VueltaOArranque.SinFocoViejo)
            if (key == "salida_sin_foco_vieja") { VueltaOArranque.SinFocoViejo = v == "1"; return true; }
            if (key == "juego_umbral") { if (num) Umbral = Math.Max(10, Math.Min(90, n)) / 100.0; return true; }
            if (key == "juego_umbral_otro") { if (num) UmbralOtro = Math.Max(40, Math.Min(99, n)) / 100.0; return true; }
            return false;
        }
    }

    partial class TrayApp
    {
        readonly SeguimientoJuego seguimiento = new SeguimientoJuego();
        readonly object segSync = new object();
        readonly VigiaSenal vigiaSenal = new VigiaSenal();
        BibliotecaEscenas segBib;
        string segVisto;                 // el curGame que el seguimiento conoce
        volatile string segCambio;       // un juego decidido por su portada o sus escenas, a poner desde HomeTick / MenuPs5Tick
        string segCambioPorEscenas;
        GameProfile segPorGuardar;       // lo cambiado con el mando con el juego en duda: se guarda al confirmarlo, se descarta si era otro
        DateTime segBibGuardada = DateTime.MinValue;
        bool segAlSalirPuesto;

        BibliotecaEscenas SegBib
        {
            get
            {
                if (segBib == null) segBib = new BibliotecaEscenas(Path.Combine(Paths.Datos, @"games\game_scenes.txt"));
                if (!segAlSalirPuesto)
                {
                    segAlSalirPuesto = true;
                    AppDomain.CurrentDomain.ProcessExit += delegate { try { SegDescartaPendiente("al cerrar la app"); if (segBib != null) segBib.Guarda(); } catch { } };
                }
                return segBib;
            }
        }

        // ¿Un nombre de perfil que es un juego? (no el perfil unico de la consola ni una app suya)
        static bool EsJuegoSeguible(string name)
        {
            if (string.IsNullOrEmpty(name) || name == ConsolaPerfil.NombrePerfilConsola) return false;
            foreach (ConsolaPerfil c in Consolas.Todas) if (name == c.PerfilConsola) return false;
            return !JuegoConsola.EsAppSistema(name);
        }

        static bool DeEstaConsola(string name, ConsolaPerfil c)
        {
            string tag = JuegoConsola.TagConsola(name);
            return c.TieneHome ? tag == null : tag == c.Corto;
        }

        // Algo hace dudar de que juego se ve: CurrentDetectedGame = null, ActiveGameConfidence = 0 (el perfil puesto no se toca)
        void JuegoInvalida(MotivoInvalida m, string detalle)
        {
            if (!SeguimientoConfig.Activo) return;
            lock (segSync)
            {
                string antes = seguimiento.CurrentDetectedGame;
                seguimiento.Invalida(m);
                if (m == MotivoInvalida.Consola) { segCambio = null; segCambioPorEscenas = null; segVisto = null; }
                if (antes != null) Log.Write("Juego detectado: \"" + antes + "\" -> sin confirmar (" + m + (detalle != null ? ": " + detalle : "") + ")");
            }
        }

        // Otra consola: nada de lo sabido de la anterior vale (ni votos, ni candidatos, ni la casilla en uso, ni el juego de antes del menu)
        void JuegoConsolaCambia(ConsolaPerfil nueva)
        {
            if (!SeguimientoConfig.Activo) return;
            SegDescartaPendiente("al cambiar de consola");
            lock (homeSync)
            {
                recoJuego.Reiniciar();
                homeGame = null; homeIcon = null; homeShape = null; selReads = null; labelNoName = false; homeInUse = false;
                inUseGame = null; inUseIcon = null; ultimaSel = null; ultimaSelIcon = null; sinNombreAntes = null;
                lecturasHome.Clear();
                ps5Foco = ps5FocoPrev = null; ps5FocoQuieto = false; ps5Lecturas.Clear();
                ps5PortadaJuego = null; ps5PortadaVista = null; ps5RapidaPrev = null;
                ps5PortadaHasta = DateTime.MinValue; ps5PortadaPrev = null; ps5CiegoDesde = DateTime.MinValue; ps5PrimerMenuAt = DateTime.MinValue;
            }
            ps5Candidato = null; ps5Vuelta = null; ps5JuegoAntesMenu = null;
            ps5AppSistema = null; ps5AppVuelta = null; ps5VueltaForzada = null; ps5JuegoLog = null; ps5LecturaLog = null;
            ps5Visita.Reinicia();
            JuegoInvalida(MotivoInvalida.Consola, nueva != null ? nueva.Corto : null);
        }

        // (1.3.13, DETECCION) el juego que se va a poner es una suposicion (vuelta del HOME / menu sin haber leido cual)
        volatile string segSupuesto;
        DateTime segSupuestoAt;
        void JuegoSupuesto(string name) { segSupuestoAt = DateTime.Now; segSupuesto = name; }

        // El camino de siempre (menu, HOME, portada) ha puesto o confirmado un juego
        void JuegoConfirmado(string name)
        {
            if (!SeguimientoConfig.Activo) return;
            DateTime now = DateTime.Now;
            string porEscenas;
            string supuesto = segSupuesto;
            segSupuesto = null;
            if (supuesto != null && (now - segSupuestoAt).TotalSeconds < 30 && name != null && EsJuegoSeguible(name) && GameProfiles.SameGame(supuesto, name))
            {
                lock (segSync) { segVisto = name; seguimiento.Supone(name, now); }
                Log.Write("Juego detectado: \"" + name + "\" se supone (no se ha leido cual): sus ajustes puestos, sin guardar en el hasta que la imagen lo confirme");
                return;
            }
            lock (segSync)
            {
                porEscenas = segCambioPorEscenas;
                if (porEscenas == name) segCambioPorEscenas = null;   // (solo esa puesta; la siguiente confirmacion del menu es fuerte)
                segVisto = name;
                if (!EsJuegoSeguible(name)) { seguimiento.Fijar(null, 0, now); }
                else
                {
                    // provisional (se sigue con el de antes a la espera de una prueba, o adivinado al abrir): poca confianza, no aprende
                    double conf = curGameGuess || ps5Candidato != null ? 0.5 : porEscenas == name ? 0.8 : 1.0;
                    seguimiento.Fijar(name, conf, now);
                }
            }
            SegResuelvePendiente(name);
        }

        // ¿El juego puesto esta en duda? (SaveCurProfile y el perfil del puente no escriben en el)
        bool JuegoDudoso(string name)
        {
            lock (segSync) return SeguimientoConfig.Activo && (seguimiento.Estado == EstadoJuego.Dudoso || seguimiento.PorVerificar) &&
                                  seguimiento.Pista == name;
        }

        // (SaveCurProfile, con profileSync) true = apartado: no se guarda todavia
        bool SegAparta(GameProfile ahora)
        {
            if (!JuegoDudoso(ahora.Name)) return false;
            segPorGuardar = ahora;
            Log.Write("Ajustes cambiados con \"" + ahora.Name + "\" en duda (la imagen no parece la suya): se guardan al confirmar que es el");
            return true;
        }

        void SegResuelvePendiente(string confirmado)
        {
            GameProfile p = segPorGuardar;
            if (p == null) return;
            if (confirmado == p.Name) SegGuardaPendiente("confirmado");
            else if (EsJuegoSeguible(confirmado)) { segPorGuardar = null; Log.Write("Ajustes apartados de \"" + p.Name + "\" descartados: el juego era \"" + confirmado + "\""); }
        }

        // (1.3.13, PERFILES) lo apartado con el juego en duda solo se guarda si la imagen confirma que era el. Antes se guardaba igual al
        // cambiar de consola o al cerrar: 27-11 21:22:26, lo elegido jugando a Dragon Quest XI acabo en el perfil de Ocarina of Time
        void SegDescartaPendiente(string porque)
        {
            GameProfile p = segPorGuardar;
            if (p == null) return;
            segPorGuardar = null;
            Log.Write("Ajustes apartados de \"" + p.Name + "\" descartados (" + porque + "): la imagen no ha confirmado que se jugara a el");
        }

        void SegGuardaPendiente(string porque)
        {
            GameProfile p = segPorGuardar;
            if (p == null) return;
            segPorGuardar = null;
            try
            {
                GameProfiles.SaveSettings(GameProfiles.Find(p.Name) ?? p, p);
                Log.Write("Ajustes de \"" + p.Name + "\" guardados (" + porque + "): " + p.Summary());
            }
            catch (Exception ex) { Log.Error("Guardando los ajustes apartados", ex); }
        }

        // La señal que entra en la capturadora cambia (cuando alguien lo sabe: "switch2-senal" del motor)
        void JuegoSenal(int w, int h, double hz)
        {
            MotivoInvalida? m;
            lock (segSync) m = vigiaSenal.Formato(w, h, hz);
            if (m.HasValue) JuegoInvalida(m.Value, w + "x" + h + " a " + hz.ToString("0.#", CultureInfo.InvariantCulture) + " Hz");
        }

        // AnalyzeGrab, con cada captura: negro / sin señal, y jugando la comprobacion de cada 1,5 s
        void JuegoObserva(Bitmap full, Bitmap small, bool noSignal, bool homeALaVista)
        {
            if (!SeguimientoConfig.Activo) return;
            try
            {
                DateTime now = DateTime.Now;
                ConsolaPerfil c = Consolas.Actual;
                double lit = 0;
                if (!noSignal && small != null) HomeLabel.Thumb(small, out lit);
                bool negro = !noSignal && lit < HomeLabel.DarkLit;
                MotivoInvalida? m;
                lock (segSync) m = vigiaSenal.Observa(now, noSignal, negro);
                if (m.HasValue) JuegoInvalida(m.Value, null);
                if (noSignal || negro || homeALaVista || InHome || homeBusy || passesBusy || relaunchSize != null || relaunchEngine) return;
                if (c.MenuPropio && (ps5UltimaVista != VistaMenu.Juego || ps5AppSistema != null)) return;
                if (!c.MenuPropio && c.TieneHome && homeHits > 0) return;
                if (Consolas.ApuntaAOtra() != null) return;   // (1.3.13: otra consola a la vista: ni se compara ni se aprende)
                FirmaEscena.Cuadro cuadro = FirmaEscena.Mide(full, now);
                string portada = null;
                if (c.MenuPropio)
                {
                    double[] f = PortadasConsola.Firma(full);
                    if (PortadasConsola.ConDibujo(f))
                    {
                        double dist;
                        string p = PortadasConsola.Busca(f, out dist);
                        if (p != null && dist < PortadaSegura && DeEstaConsola(p, c)) portada = p;
                    }
                }
                DecisionJuego d;
                string cg;
                lock (profileSync) cg = curGame;
                lock (segSync)
                {
                    seguimiento.UmbralActual = SeguimientoConfig.Umbral;
                    seguimiento.UmbralOtro = SeguimientoConfig.UmbralOtro;
                    seguimiento.CambiarPorEscenas = SeguimientoConfig.PorEscenas;
                    if (cg != segVisto)   // puesto por un camino que no avisa
                    {
                        segVisto = cg;
                        seguimiento.Fijar(EsJuegoSeguible(cg) ? cg : null, curGameGuess ? 0.5 : 0.9, now);
                    }
                    seguimiento.Cuadro(cuadro);
                    if (!seguimiento.Toca(now)) return;
                    List<string> candidatos = new List<string>();
                    foreach (string n in GameProfiles.Nombres()) if (EsJuegoSeguible(n) && DeEstaConsola(n, c)) candidatos.Add(n);
                    d = seguimiento.Comprueba(now, SegBib, candidatos, portada);
                    if ((now - segBibGuardada).TotalSeconds >= 60) { segBibGuardada = now; SegBib.Guarda(); }
                }
                if (d.Accion == AccionJuego.Soltar)
                    Log.Write("Juego detectado: se suelta \"" + d.Juego + "\" (" + d.Porque + "): sus ajustes siguen puestos, sin guardar en el, mientras se busca en todos los juegos de la " + c.Corto);
                else if (d.Accion == AccionJuego.Refijar)
                {
                    Log.Write("Juego detectado: otra vez \"" + d.Juego + "\" (" + d.Porque + ")");
                    SegResuelvePendiente(d.Juego);
                    // (2.1.4, DETECCION) confirmado por la imagen jugando: es el ultimo juego de esta consola (juego_ultimo_supuesto). Antes solo se
                    // apuntaba al entrar con la consola confirmada: quedo "PS5: Rocket agu" tras horas de GTA VI y al abrir la app iba a "Consola"
                    try { if (c != null && !string.IsNullOrEmpty(d.Juego) && GameProfiles.Find(d.Juego) != null) GuardaUltimoDe(c.Clave, d.Juego); } catch { }
                }
                else if (d.Accion == AccionJuego.Cambiar && GameProfiles.Find(d.Juego) != null)
                {
                    Log.Write("Juego detectado jugando: \"" + d.Juego + "\" (" + d.Porque + "), antes \"" + (cg ?? "ninguno") + "\"");
                    segCambioPorEscenas = portada == d.Juego ? null : d.Juego;
                    segCambio = d.Juego;
                    SegResuelvePendiente(d.Juego);
                }
            }
            catch (Exception ex) { Log.Error("Seguimiento del juego", ex); }
        }

        // HomeTick / MenuPs5Tick: pone el juego decidido jugando (con la app libre)
        void JuegoAplicaCambio()
        {
            string j = segCambio;
            if (j == null || InHome || !lsReady || homeBusy || passesBusy || relaunchSize != null || relaunchEngine || relevo != null) return;
            segCambio = null;
            if (curGame != null && GameProfiles.SameGame(curGame, j)) return;
            ps5Candidato = null; ps5Vuelta = null;
            lock (homeSync) { if (Consolas.Actual.MenuPropio) recoJuego.Pon(JuegoConsola.SinTag(j)); }
            ps5JuegoLog = JuegoConsola.SinTag(j);
            enterSure = true;
            enterConfirmed = true;
            enterIcon = null;
            EnterGame(j);
        }

        // (menu de ajustes) el juego tal como se sabe ahora
        string JuegoParaMenu(string name)
        {
            // (1.3.13: no se enseña como el juego que se juega uno que la imagen desmiente)
            return name != null && JuegoDudoso(name) ? Deteccion.Tx.T("Juego sin confirmar (ajustes de ", "Unconfirmed game (settings of ") + name + ")" : name;
        }
    }
}
