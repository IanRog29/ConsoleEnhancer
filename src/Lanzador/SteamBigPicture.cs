// SteamBigPicture.cs - 05-12-2026 (2.2.20). El usuario: "que se inicie Steam Big Picture al iniciar al Pc e integralo todo a la perfeccion en
// ese modo".
//  - Inicio: la opcion del panel de ajustes (Panel.cs) pone en HKCU\...\Run el valor "ConsoleEnhancer Big Picture" = "<la app>"
//    --steam-bigpicture (ini steam_bigpicture=1). Esa llamada abre Steam en Big Picture (steam://open/bigpicture: si Steam ya esta abierto,
//    solo cambia de modo) y se va. Si la app se abre tambien con Windows y ya tiene la imagen de la consola delante, Big Picture no se la
//    quita: al ponerse delante se le pide a la app que vuelva a poner la imagen (el evento Local\ConsoleEnhancer_Delante). La ruta se
//    corrige sola al abrir una version nueva desde otra carpeta (AlAbrirApp).
//  - Abrirla desde Big Picture con la app ya abierta: antes salia un cuadro de "ya esta en marcha" (con el mando no se podia cerrar); ahora
//    la segunda se lo dice a la primera (la imagen delante, o un aviso si no hay imagen) y, si la ha abierto Steam, espera a que la primera
//    se cierre (asi Steam la ve "en juego" mientras tanto y vuelve a su pantalla al acabar).
//  - Fondo negro con Big Picture (steam_bp_negro): el mismo proceso del inicio se queda vigilando la ventana de Big Picture (cada 1 s) y pone
//    el escritorio negro de Escritorio.cs mientras exista; al cerrarse, el normal. Con la app abierta y su escritorio negro, no lo toca.
//  - El boton central del mando abre a la vez el menu de la app y el de Steam (su ajuste "el boton Guia enfoca Steam", que no esta en
//    ningun archivo): si Steam se pone delante hasta 3 s despues de pulsarlo, se le manda un Escape (cierra su menu) y la imagen vuelve.
//  - Al salir (Salir de la bandeja o "Cerrar ConsoleEnhancer" del menu del mando, MenuAjustes.cs) se vuelve a Big Picture si esta abierto.
// C# 5
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ConsoleEnhancer
{
    static class SteamBp
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "ConsoleEnhancer Big Picture";
        public const string EventoDelante = "Local\\ConsoleEnhancer_Delante";
        const string MutexApp = "Local\\ConsoleEnhancer_SingleInstance";

        // (la app, no el exe del panel de ajustes, que es otro)
        static string Exe { get { return Path.GetFullPath(SteamAcceso.RutaExe); } }
        static string Orden { get { return "\"" + Exe + "\" --steam-bigpicture"; } }

        // ------------------------------------------------------------------ el inicio con Windows
        // Dos opciones del panel, un solo valor en Run (si hay alguna): steam_bigpicture (abrir Big Picture) y steam_bp_negro (2.2.20, el
        // usuario: "que en el modo steam big picture el fondo sea negro mientras este abierto": el escritorio negro de Escritorio.cs mientras
        // la ventana de Big Picture exista, vigilado por este mismo proceso)
        public static bool Puesto { get { return Ce.IniLeer("steam_bigpicture") == "1" && InicioAhora() != null; } }
        public static bool NegroPuesto { get { return Ce.IniLeer("steam_bp_negro") == "1" && InicioAhora() != null; } }

        static string RunAhora()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { object o = k != null ? k.GetValue(RunValue) : null; return o as string; } }
            catch { return null; }
        }

        // (2.2.26) El usuario: "sigue viendose el escritorio de fondo al iniciar el pc unos segundos". Lo de Run lo lanza el Explorador
        // UNO DETRAS DE OTRO cuando ya se ve el escritorio: aqui iban antes Joyxoff (2,3 s) y el servicio de AVerMedia (2,5 s), y el telon
        // salia ~7 s despues del escritorio (Shell-Core 9707/9708 del 05-12 18:46). Una tarea programada "al iniciar sesion" la arranca el
        // Programador de tareas en cuanto se inicia la sesion, a la vez que el Explorador. Sin administrador (comprobado); si no se puede,
        // Run como antes. Lo que queda puesto: la tarea o Run, nunca los dos
        const string Tarea = "ConsoleEnhancer Big Picture";

        // La orden de la tarea ("<exe>" <argumentos>) o null si no hay
        static string TareaAhora() { return TareaAhora(Tarea); }
        static string TareaAhora(string nombre)
        {
            try
            {
                string xml = Schtasks("/query /tn \"" + nombre + "\" /xml");
                if (xml == null) return null;
                string cmd = EntreEtiquetas(xml, "Command"), args = EntreEtiquetas(xml, "Arguments");
                if (cmd == null) return null;
                cmd = System.Net.WebUtility.HtmlDecode(cmd.Trim().Trim('"'));
                return "\"" + cmd + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + System.Net.WebUtility.HtmlDecode(args.Trim()));
            }
            catch { return null; }
        }

        static string InicioAhora() { string t = TareaAhora(); return t ?? RunAhora(); }

        static string EntreEtiquetas(string xml, string tag)
        {
            int a = xml.IndexOf("<" + tag + ">", StringComparison.Ordinal);
            if (a < 0) return null;
            a += tag.Length + 2;
            int b = xml.IndexOf("</" + tag + ">", a, StringComparison.Ordinal);
            return b < 0 ? null : xml.Substring(a, b - a);
        }

        // schtasks.exe: la salida, o null si sale con error
        static string Schtasks(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return null; }
                return p.ExitCode == 0 ? o : null;
            }
        }

        static bool PonTarea(out string error) { return PonTarea(Tarea, out error); }
        static bool PonTarea(string nombre, out string error)
        {
            error = null;
            string usuario = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>ConsoleEnhancer: Steam Big Picture al iniciar sesion (y el telon negro)</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + Xml(usuario) + "</UserId></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + Xml(usuario) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + Xml(Exe) + "</Command><Arguments>--steam-bigpicture</Arguments>" +
                "<WorkingDirectory>" + Xml(Path.GetDirectoryName(Exe)) + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>\r\n";
            string f = Path.Combine(Path.GetTempPath(), "consoleenhancer_tarea_bp.xml");
            try
            {
                File.WriteAllText(f, xml, Encoding.Unicode);
                if (Schtasks("/create /tn \"" + nombre + "\" /xml \"" + f + "\" /f") != null) return true;
                error = "schtasks no la creo";
                return false;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { try { File.Delete(f); } catch { } }
        }

        static string Xml(string s) { return System.Security.SecurityElement.Escape(s); }

        static void QuitaTarea() { QuitaTarea(Tarea); }
        static void QuitaTarea(string nombre) { try { if (TareaAhora(nombre) != null) Schtasks("/delete /tn \"" + nombre + "\" /f"); } catch { } }

        // --prueba-tarea-bp: la tarea con otro nombre (no toca el inicio de verdad): crearla, leer su orden, la de antes otra vez, borrarla
        public static int PruebaTarea()
        {
            const string n = "ConsoleEnhancer Big Picture (prueba)";
            int fallos = 0;
            System.Action<string, bool> mira = delegate (string que, bool ok) { if (!ok) fallos++; Log.Write("Prueba tarea BP: " + (ok ? "OK " : "FALLO ") + que); };
            string err;
            Stopwatch sw = Stopwatch.StartNew();
            bool creada = PonTarea(n, out err);
            mira("creada sin administrador (" + sw.ElapsedMilliseconds + " ms" + (err != null ? ", " + err : "") + ")", creada);
            string leida = TareaAhora(n);
            mira("su orden = la de la app (" + leida + " / " + Orden + ")", leida == Orden);
            mira("otra vez encima (/f)", PonTarea(n, out err));
            QuitaTarea(n);
            mira("borrada", TareaAhora(n) == null);
            mira("una que no existe = null", TareaAhora("ConsoleEnhancer no existe 123") == null);
            Log.Write("Prueba tarea BP: " + (fallos == 0 ? "todo bien" : fallos + " fallos"));
            return fallos == 0 ? 0 : 1;
        }

        static void ActualizaRun(out string det)
        {
            bool alguna = Ce.IniLeer("steam_bigpicture") == "1" || Ce.IniLeer("steam_bp_negro") == "1";
            string errTarea = null;
            bool tarea = alguna && PonTarea(out errTarea);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (tarea) { k.DeleteValue(RunValue, false); det = "inicio puesto (tarea al iniciar sesion): " + Orden; }
                else if (alguna) { k.SetValue(RunValue, Orden); det = "inicio puesto (Run, sin la tarea: " + errTarea + "): " + Orden; }
                else { k.DeleteValue(RunValue, false); det = "inicio quitado"; }
            }
            if (!tarea) QuitaTarea();
            // (2.2.24) Windows retrasa a proposito lo de Run (aqui 25 s tras encender: el escritorio a la vista antes del telon). Sin ese
            // retraso con el modo puesto; al quitarlo, el de Windows (sin los valores)
            try
            {
                using (RegistryKey s = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize"))
                {
                    if (alguna) { s.SetValue("StartupDelayInMSec", 0, RegistryValueKind.DWord); s.SetValue("WaitForIdleState", 0, RegistryValueKind.DWord); det += "; sin el retraso de inicio de Windows"; }
                    else { s.DeleteValue("StartupDelayInMSec", false); s.DeleteValue("WaitForIdleState", false); }
                }
            }
            catch (Exception ex) { det += "; retraso de inicio sin tocar (" + ex.Message + ")"; }
        }

        public static bool Poner(bool on, out string det)
        {
            try { Ce.IniPoner("steam_bigpicture", on ? "1" : "0"); ActualizaRun(out det); return true; }
            catch (Exception ex) { det = ex.Message; return false; }
        }

        // El fondo negro con Big Picture: ademas, el vigilante en marcha ya (o parado), sin esperar a reiniciar
        public static bool PonerNegro(bool on, out string det)
        {
            try
            {
                Ce.IniPoner("steam_bp_negro", on ? "1" : "0");
                ActualizaRun(out det);
                if (on)
                {
                    if (!VigilanteEnMarcha()) Process.Start(new ProcessStartInfo(Exe, "--steam-bigpicture=vigilar") { UseShellExecute = false, WorkingDirectory = Paths.AppDir });
                    det += "; vigilante en marcha";
                }
                else
                {
                    EventWaitHandle ev;
                    if (EventWaitHandle.TryOpenExisting(EventoFin, out ev)) using (ev) ev.Set();
                    det += "; vigilante parado";
                }
                return true;
            }
            catch (Exception ex) { det = ex.Message; return false; }
        }

        const string MutexVigila = "Local\\ConsoleEnhancer_BigPictureVigila", EventoFin = "Local\\ConsoleEnhancer_BigPictureFin";
        static bool VigilanteEnMarcha() { Mutex m; if (!Mutex.TryOpenExisting(MutexVigila, out m)) return false; m.Dispose(); return true; }

        // Al abrir la app: con alguna opcion puesta, que el inicio apunte a esta copia (una version nueva en otra carpeta)
        public static void AlAbrirApp()
        {
            try
            {
                if (Ce.IniLeer("steam_bigpicture") != "1" && Ce.IniLeer("steam_bp_negro") != "1") return;
                string ahora = TareaAhora();
                // (2.2.26) con la tarea apuntando aqui, nada; si aun esta en Run (version anterior), se pasa a la tarea
                if (ahora == Orden && RunAhora() == null) return;
                if (ahora == null) ahora = RunAhora();
                string det;
                ActualizaRun(out det);
                Log.Write("Steam Big Picture al iniciar Windows: " + (ahora == null ? "no estaba (vuelto a poner)" : ahora == Orden ? "estaba en Run (pasado a la tarea)" : "apuntaba a otra carpeta (corregido)") + ": " + det);
            }
            catch (Exception ex) { Log.Error("Steam Big Picture: al abrir", ex); }
        }

        // (2.2.32) El usuario: "al iniciar el pc se ve el escritorio unos segundos". Medido el 05-12 21:34: el Programador de tareas lanzo
        // el proceso a las 21:34:48,0 (antes que el Explorador, 48,7) pero el telon salio a las 54,6: 6,6 s en el arranque de la app (la
        // carpeta de datos y su migracion, Config, los manejadores de fallos... con el disco ocupado del inicio) antes de llegar a Lanzar.
        // Ahora es lo primero de Main, sin tocar Paths / Log / Config: el ini de los ajustes del PC leido a mano (con portable.txt o
        // --datos= no se adivina: como antes, en Lanzar)
        static TelonBp telonTemprano;
        static double msTelon;
        public static void TelonTemprano(string[] args)
        {
            try
            {
                bool es = false;
                foreach (string a in args)
                {
                    if (a == "--steam-bigpicture") es = true;
                    else if (a.StartsWith("--datos=", StringComparison.OrdinalIgnoreCase)) return;
                }
                if (!es || AppAbierta() || VigilanteEnMarcha()) return;
                if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.txt"))) return;
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CE_PC_DIR"))) return;
                string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\settings\consoleenhancer.ini");
                if (!File.Exists(ini)) return;
                bool bp = false, negro = false;
                foreach (string raw in File.ReadAllLines(ini))
                {
                    string l = raw.Trim();
                    int i = l.IndexOf('=');
                    if (i <= 0 || l[0] == '#' || l[0] == ';') continue;
                    string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim();
                    if (k.Equals("steam_bigpicture", StringComparison.OrdinalIgnoreCase)) bp = v == "1";
                    else if (k.Equals("steam_bp_negro", StringComparison.OrdinalIgnoreCase)) negro = v == "1";
                }
                if (!bp || !negro) return;
                telonTemprano = TelonBp.Poner();
                try { msTelon = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; } catch { }
            }
            catch { }
        }

        // ------------------------------------------------------------------ --steam-bigpicture[=vigilar] (el inicio de Windows; =vigilar: el panel)
        public static int Lanzar(string modo)
        {
            // (2.2.26) la tarea y un Run que quedara de antes a la vez: el segundo no hace nada
            if (modo != "vigilar" && VigilanteEnMarcha()) { Log.Write("--steam-bigpicture: ya hay otro en marcha (tarea y Run a la vez?): este no hace nada"); return 0; }
            // (2.2.30) el silencio de Steam que la app dejo puesto (Windows lo guarda: Windows apagado con la app abierta), fuera
            try { if (!AppAbierta()) SteamSilencio.QuitarSiQuedo("--steam-bigpicture, la app cerrada"); } catch { }
            bool abrir = modo != "vigilar" && Ce.IniLeer("steam_bigpicture") == "1";
            bool negro = Ce.IniLeer("steam_bp_negro") == "1";
            // (2.2.22) El usuario: "si tengo la opcion de que de fondo este negro que sea todo negro al iniciarse el pc y no se vea nada del
            // escritorio ni barra de tareas (hasta que cerremos el big picture)": el telon negro del inicio (InicioWindows.cs) lo primero,
            // encima de todo y sin cursor, hasta que Big Picture esta delante; debajo, el escritorio negro sin barra (abajo)
            TelonBp telon = telonTemprano;
            telonTemprano = null;
            if (telon != null) Log.Write("Big Picture: el telon se puso al arrancar el proceso (" + (int)msTelon + " ms desde que Windows lo lanzo)");
            if (!(abrir && negro && !AppAbierta())) { if (telon != null) telon.Quitar("no hacia falta (sin Big Picture negro o con la app abierta)"); telon = null; }
            else if (telon == null) telon = TelonBp.Poner();
            if (abrir)
            {
                SteamAcceso.Estado s = SteamAcceso.Mira();
                if (s.SteamExe == null || !File.Exists(s.SteamExe)) { Log.Write("--steam-bigpicture: Steam no esta instalado"); abrir = false; }
                else
                    try
                    {
                        // (2.2.24) El usuario: al encender el PC "se ha puesto todo negro y no se veia nada y no podia hacer nada": con Steam
                        // cerrado, steam://open/bigpicture lo arranca en modo normal (la orden se pierde mientras arranca) y el telon esperaba
                        // 2 min a Big Picture. Cerrado: -gamepadui (arranca ya en Big Picture); abierto: la orden de cambiar de modo
                        steamExe = s.SteamExe;
                        bool corriendo = SteamCorriendo();
                        if (!corriendo) SteamAcceso.AntesDeAbrirSteam();   // (2.2.31: el modo reposo y el orden de la biblioteca, con Steam cerrado)
                        Process.Start(new ProcessStartInfo(s.SteamExe, corriendo ? "steam://open/bigpicture" : "-gamepadui") { UseShellExecute = false });
                        Log.Write("--steam-bigpicture: Steam abierto en Big Picture (" + (corriendo ? "ya estaba abierto: steam://open/bigpicture" : "estaba cerrado: -gamepadui") + ")");
                    }
                    catch (Exception ex) { Log.Error("--steam-bigpicture", ex); abrir = false; }
            }
            if (!abrir && telon != null) { telon.Quitar("Steam no se ha podido abrir"); telon = null; }
            if (!abrir && !negro) return 0;
            bool creado;
            using (Mutex vm = new Mutex(true, MutexVigila, out creado))
            using (EventWaitHandle fin = new EventWaitHandle(false, EventResetMode.AutoReset, EventoFin))
            {
                if (!creado) negro = false;   // (ya hay otro vigilante)
                if (creado) SteamOrden.Arrancar();   // (2.2.34: Modo reposo y ConsoleEnhancer a la izquierda en el inicio; SteamOrden.cs)
                if (creado) MandoAvisos.Arrancar();   // (2.2.36: el mando acepta/cancela los avisos de las apps; MandoAvisos.cs)
                if (negro) Log.Write("Big Picture: vigilando para el fondo negro");
                bool negroPuesto = false;
                DateTime bpVisto = DateTime.MinValue;
                Thread negroIni = null;
                if (negro)
                {
                    // (2.2.22) Windows apagandose / cerrando sesion (Steam se cierra antes que esto): el escritorio se queda negro, para que
                    // el siguiente arranque tampoco ensene el fondo ni los iconos antes del telon
                    try { SystemEvents.SessionEnding += delegate { windowsCerrando = true; Log.Write("Big Picture: Windows se apaga o cierra sesion: el escritorio se queda negro"); }; }
                    catch (Exception ex) { Log.Error("Big Picture: sin aviso del apagado de Windows", ex); }
                }
                if (negro && abrir)
                {
                    // (2.2.22) al iniciar: el escritorio negro y la barra oculta ya (en otro hilo: espera al Explorador), sin esperar a la
                    // ventana de Big Picture (hasta 2 min para que salga: Steam puede tardar en arrancar o actualizarse)
                    negroIni = new Thread(delegate() { Escritorio.NegroDesde("inicio con Steam Big Picture", true); });
                    negroIni.IsBackground = true;
                    negroIni.SetApartmentState(ApartmentState.STA);
                    negroIni.Start();
                    negroPuesto = true;
                    bpVisto = DateTime.Now.AddSeconds(120);
                }
                // Si la app tiene la imagen de la consola delante, Big Picture al abrirse no se queda encima: los primeros 90 s
                Stopwatch sw = Stopwatch.StartNew();
                int avisos = 0;
                IntPtr antes = IntPtr.Zero;
                int vuelta = 0;
                int bpDelante = 0, bpVisible = 0;
                long ultimo = -1000;
                while (true)
                {
                    if (fin.WaitOne(telon != null ? 100 : 500)) { Log.Write("Big Picture: vigilante parado desde el panel"); break; }
                    if (telon != null) TelonMira(ref telon, ref bpDelante, ref bpVisible, sw);
                    if (sw.ElapsedMilliseconds - ultimo < 450) continue;   // (lo de abajo, cada 0,5 s)
                    ultimo = sw.ElapsedMilliseconds;
                    bool mirarFg = abrir && sw.Elapsed.TotalSeconds < 90 && avisos < 3;
                    if (!abrir && !negro && telon == null) break;   // (2.2.26: con Big Picture al iniciar, sigue: Big Picture delante al salir de un juego)
                    if (windowsCerrando) continue;
                    IntPtr bp = Ventana();
                    if (mirarFg)
                    {
                        IntPtr fg = GetForegroundWindow();
                        if (bp != IntPtr.Zero && fg == bp && fg != antes)
                        {
                            antes = fg;
                            if (AppAbierta() && Avisa()) { avisos++; Log.Write("--steam-bigpicture: Big Picture se ha puesto delante con la app abierta: aviso para la imagen"); }
                        }
                        else if (fg != bp) antes = IntPtr.Zero;
                    }
                    // (2.2.26) El usuario: "al salirme de un juego no me detectaba el mando steam". Al cerrarse un juego de Steam (o la app)
                    // Windows puede dejar el foco en el escritorio y Big Picture detras, sin recibir el mando: los 10 s siguientes, si lo de
                    // delante es el escritorio o la barra, Big Picture delante (una vez). Con el escritorio de verdad elegido despues, nada
                    uint juego = SteamJuego();
                    bool app = AppAbierta();
                    if ((juegoAntes != 0 && juego == 0) || (appAntes && !app))
                    {
                        delanteHasta = sw.ElapsedMilliseconds + 10000;
                        porqueDelante = juegoAntes != 0 && juego == 0 ? "juego de Steam cerrado (" + juegoAntes + ")" : "app cerrada";
                    }
                    juegoAntes = juego; appAntes = app;
                    string focoQue = null;
                    if (bp != IntPtr.Zero && sw.ElapsedMilliseconds < delanteHasta && juego == 0 && !app && !IsIconic(bp) && FocoSinDueno(bp, out focoQue))
                    {
                        delanteHasta = 0;
                        PonerDelante(bp, "Big Picture delante: " + porqueDelante + " y el foco en " + focoQue);
                    }
                    else if (bp != IntPtr.Zero && sw.ElapsedMilliseconds < delanteHasta && juego == 0 && !app && focoQue != null && focoQue != focoDicho)
                    {
                        // (2.3.1) diagnostico: el 06-12 01:30:07, cerrada la app, el foco paso a una ventana que no era de Steam al pulsar la
                        // Guia y Steam dejo de hacer caso al mando ("tengo que dar botones pa volver a ver steam")
                        focoDicho = focoQue;
                        Log.Write("Big Picture sin el foco tras " + porqueDelante + ": delante " + focoQue + " (no se toca)");
                    }
                    MiraVentana(bp, juego);
                    // (2.2.27) El usuario: "al abrir apps sigue apareciendo la barra de tareas". El escritorio negro solo la ponia en ocultacion
                    // automatica (asoma sola al abrirse una ventana) y con Contenido destacado (Spotlight) ni eso. Con Big Picture abierto y el
                    // fondo negro: oculta de verdad (CeBarra, con su marca y su guarda: si este proceso muere, vuelve), repasada cada 0,5 s
                    if (negro && negroPuesto && !(negroIni != null && negroIni.IsAlive))
                    {
                        if (!CeBarra.Oculta) { CeBarra.Ocultar("Steam Big Picture abierto"); barraMia = CeBarra.DeEsteProceso; }
                        else CeBarra.Reocultar();
                    }
                    if (!negro || (++vuelta % 2) != 0) continue;   // (el fondo, cada segundo)
                    if (negroIni != null && negroIni.IsAlive) continue;   // (aun poniendo el negro del inicio)
                    if (bp != IntPtr.Zero) bpVisto = DateTime.Now;
                    // (2.2.26) jugando a un juego de Steam abierto desde Big Picture su ventana no se ve: no es "cerrado" (el 05-12 18:48
                    // se devolvia el escritorio normal y la barra de tareas en mitad de Kingdom Come)
                    else if (juego != 0 && bpVisto != DateTime.MinValue && negroPuesto) bpVisto = DateTime.Now;
                    bool hayBp = (DateTime.Now - bpVisto).TotalSeconds < 3;   // (3 s sin ventana: cerrado, no un parpadeo)
                    // con la app abierta y su escritorio negro, el escritorio es de la app
                    bool deLaApp = AppAbierta() && Ce.IniLeer("escritorio_negro") == "1";
                    if (hayBp && !deLaApp && Escritorio.EstadoGuardado != "negro")
                    {
                        Escritorio.NegroDesde("Steam Big Picture abierto", true);
                        negroPuesto = true;
                    }
                    else if (!hayBp && negroPuesto && !deLaApp)
                    {
                        Escritorio.NegroDesde("Steam Big Picture cerrado", false);
                        negroPuesto = false;
                        BarraFuera("Steam Big Picture cerrado");
                    }
                }
                if (telon != null) telon.Quitar("vigilante parado");
                if (negroPuesto && !windowsCerrando && !(AppAbierta() && Ce.IniLeer("escritorio_negro") == "1")) Escritorio.NegroDesde("fondo negro con Big Picture quitado", false);
                if (!windowsCerrando) BarraFuera("vigilante de Big Picture parado");
            }
            return 0;
        }

        static bool barraMia;                   // (2.2.27) la barra de tareas la oculto este vigilante
        static void BarraFuera(string porque)
        {
            if (!barraMia) return;
            barraMia = false;
            try { if (CeBarra.DeEsteProceso) CeBarra.Mostrar(porque); } catch (Exception ex) { Log.Error("Big Picture: la barra de tareas", ex); }
        }

        static volatile bool windowsCerrando;
        static string steamExe;
        static uint juegoAntes;                 // (2.2.26) el juego de Steam en marcha la vuelta anterior (RunningAppID)
        static bool appAntes;
        static long delanteHasta;               // (2.2.26) hasta cuando (ms del vigilante) se pone Big Picture delante si el foco cae al escritorio
        static string porqueDelante = "";
        static bool bpAntesVisto;
        static int bpAvisos;

        // (2.2.26) El juego de Steam en marcha (su appid; 0 = ninguno). Steam lo apunta en HKCU\Software\Valve\Steam\RunningAppID
        public static uint SteamJuegoEnMarcha() { return SteamJuego(); }   // (2.2.34: SteamOrden.cs)
        static uint SteamJuego()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    object o = k != null ? k.GetValue("RunningAppID") : null;
                    if (o is int) return unchecked((uint)(int)o);
                    return 0;
                }
            }
            catch { return 0; }
        }

        // (2.2.26) Delante el escritorio, la barra de tareas o nada (nadie lo ha elegido: lo que queda al cerrarse un juego)
        static bool EscritorioDelante()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return true;
            StringBuilder c = new StringBuilder(64);
            GetClassName(fg, c, c.Capacity);
            string n = c.ToString();
            return n == "Progman" || n == "WorkerW" || n == "Shell_TrayWnd" || n == "Shell_SecondaryTrayWnd";
        }

        // (2.3.1) ¿Big Picture ha perdido el foco sin que nadie lo eligiera? El escritorio o la barra (como EscritorioDelante) o una ventana
        // de los propios procesos de ConsoleEnhancer (su cubierta negra, el telon, la guarda de la barra: restos del cierre de la app).
        // que = lo de delante (null: Big Picture o Steam, todo bien)
        static string focoDicho;
        static bool FocoSinDueno(IntPtr bp, out string que)
        {
            que = null;
            IntPtr fg = GetForegroundWindow();
            if (fg == bp) return false;
            if (EscritorioDelante()) { que = "el escritorio"; return true; }
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            string proc;
            try { using (Process p = Process.GetProcessById((int)pid)) proc = p.ProcessName.ToLowerInvariant(); } catch { return false; }
            if (proc == "steam" || proc == "steamwebhelper" || proc == "gameoverlayui" || proc == "gameoverlayui64") return false;
            StringBuilder c = new StringBuilder(64);
            GetClassName(fg, c, c.Capacity);
            StringBuilder t = new StringBuilder(128);
            GetWindowText(fg, t, t.Capacity);
            que = proc + " \"" + t + "\" (" + c + ")";
            return proc == "consoleenhancer" || proc == "consoleenhancerengine";
        }

        // (2.2.26) Diagnostico: cuando Big Picture deja de verse o vuelve (el 05-12 dejo de encontrarse tras Kingdom Come y no se supo por que)
        static void MiraVentana(IntPtr bp, uint juego)
        {
            bool visto = bp != IntPtr.Zero;
            if (visto == bpAntesVisto || bpAvisos >= 40) { bpAntesVisto = visto; return; }
            bpAntesVisto = visto;
            bpAvisos++;
            if (visto)
            {
                StringBuilder t = new StringBuilder(128);
                GetWindowText(bp, t, t.Capacity);
                Log.Write("Big Picture: ventana a la vista (\"" + t + "\")" + (juego != 0 ? " con el juego " + juego + " en marcha" : ""));
            }
            else Log.Write("Big Picture: su ventana no se ve" + (juego != 0 ? " (juego de Steam " + juego + " en marcha)" : "") + "; ventanas de Steam: " + VentanasSteam());
        }

        static string VentanasSteam()
        {
            StringBuilder r = new StringBuilder();
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    string n;
                    try { using (Process p = Process.GetProcessById((int)pid)) n = p.ProcessName.ToLowerInvariant(); } catch { return true; }
                    if (n != "steamwebhelper" && n != "steam") return true;
                    StringBuilder t = new StringBuilder(128);
                    GetWindowText(h, t, t.Capacity);
                    if (t.Length == 0) return true;
                    if (r.Length > 0) r.Append(", ");
                    r.Append("\"" + t + "\"" + (IsIconic(h) ? " (minimizada)" : ""));
                    return r.Length < 400;
                }, IntPtr.Zero);
            }
            catch { }
            return r.Length > 0 ? r.ToString() : "ninguna";
        }
        static int normalVista, reintentos;     // (2.2.24) la ventana normal de Steam a la vista (vueltas de 0,1 s); ordenes repetidas
        static uint entradaTelon;               // (2.2.24) la ultima pulsacion de teclado/raton al poner el telon

        static bool SteamCorriendo()
        {
            Process[] ps = Process.GetProcessesByName("steam");
            bool r = ps.Length > 0;
            foreach (Process p in ps) p.Dispose();
            return r;
        }

        // (2.2.24) La ventana normal de Steam ("Steam", de steamwebhelper) a la vista: Steam ya arrancado, pero no en Big Picture
        static bool SteamNormalVisible()
        {
            bool r = false;
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h) || IsIconic(h)) return true;
                    StringBuilder sb = new StringBuilder(64);
                    GetWindowText(h, sb, sb.Capacity);
                    if (sb.ToString() != "Steam") return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    try { using (Process p = Process.GetProcessById((int)pid)) if (p.ProcessName.ToLowerInvariant() != "steamwebhelper") return true; }
                    catch { return true; }
                    r = true;
                    return false;
                }, IntPtr.Zero);
            }
            catch { }
            return r;
        }

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        static uint UltimaEntrada()
        {
            LASTINPUTINFO i = new LASTINPUTINFO();
            i.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            return GetLastInputInfo(ref i) ? i.dwTime : 0;
        }

        // (2.2.22) El telon del inicio fuera cuando Big Picture esta delante (0,3 s seguidos) o a la vista 2 s, si se abre la app (tiene el
        // suyo). (2.2.24) Y nunca atrapa: con la ventana normal de Steam a la vista se repite la orden de Big Picture (cada 5 s, 3 veces) y,
        // si sigue sin salir, fuera; tambien con teclado o raton (pasados 3 s) y como mucho a los 45 s
        static void TelonMira(ref TelonBp telon, ref int bpDelante, ref int bpVisible, Stopwatch sw)
        {
            IntPtr bp = Ventana();
            bool visible = bp != IntPtr.Zero && !IsIconic(bp);
            bpVisible = visible ? bpVisible + 1 : 0;
            bpDelante = visible && GetForegroundWindow() == bp ? bpDelante + 1 : 0;
            if (entradaTelon == 0) entradaTelon = UltimaEntrada();
            normalVista = !visible && SteamNormalVisible() ? normalVista + 1 : 0;
            if (normalVista > 0 && normalVista % 50 == 0 && reintentos < 3 && steamExe != null)
            {
                reintentos++;
                try { Process.Start(new ProcessStartInfo(steamExe, "steam://open/bigpicture") { UseShellExecute = false }); } catch { }
                Log.Write("Big Picture: Steam abierto en modo normal: se repite la orden de Big Picture (" + reintentos + ")");
            }
            string porque = null;
            if (bpDelante >= 3) porque = "Big Picture delante";
            else if (bpVisible >= 20) porque = "Big Picture a la vista 2 s (sin el primer plano)";
            else if (AppAbierta()) porque = "la app abierta";
            else if (reintentos >= 3 && normalVista >= 50) porque = "Steam sigue en modo normal tras repetir la orden 3 veces";
            else if (sw.Elapsed.TotalSeconds > 3 && UltimaEntrada() != entradaTelon) porque = "teclado o raton";
            else if (sw.Elapsed.TotalSeconds > 45) porque = "45 s sin Big Picture";
            if (porque == null) return;
            telon.Quitar(porque + " (" + sw.ElapsedMilliseconds + " ms desde abrir Steam)");
            telon = null;
        }

        // (2.2.22) Los telones negros de --inicio (InicioWindows.cs, uno por pantalla, sin cursor) en su propio hilo, reafirmados encima de
        // todo cada 0,1 s: la barra de tareas que crea el Explorador despues tambien es "siempre encima" y se pondria delante
        sealed class TelonBp
        {
            readonly ManualResetEvent listo = new ManualResetEvent(false);
            volatile bool quitar;

            public static TelonBp Poner()
            {
                TelonBp t = new TelonBp();
                Thread th = new Thread(t.Hilo);
                th.IsBackground = true;
                th.SetApartmentState(ApartmentState.STA);
                th.Name = "Telon Big Picture";
                th.Start();
                t.listo.WaitOne(5000);
                return t;
            }

            void Hilo()
            {
                try
                {
                    System.Collections.Generic.List<CeInicio.Telon> ts = CeInicio.PonerTelones(false);
                    listo.Set();   // (2.2.32: antes del log, que es lo que tarda en el arranque: la carpeta de datos)
                    Log.Write("Big Picture: telon negro del inicio puesto (" + ts.Count + " pantalla" + (ts.Count > 1 ? "s" : "") + ")");
                    System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer();
                    tm.Interval = 100;
                    tm.Tick += delegate
                    {
                        if (quitar) { tm.Stop(); for (int i = ts.Count - 1; i >= 0; i--) ts[i].Close(); return; }
                        foreach (CeInicio.Telon x in ts) SetWindowPos(x.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // HWND_TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
                    };
                    tm.Start();
                    System.Windows.Forms.Application.Run(ts[0]);
                }
                catch (Exception ex) { Log.Error("Big Picture: el telon negro del inicio", ex); listo.Set(); }
            }

            public void Quitar(string porque)
            {
                if (quitar) return;
                Log.Write("Big Picture: fuera el telon negro del inicio: " + porque);
                quitar = true;
            }
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        public static bool AppAbierta()
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(MutexApp, out m)) return false;
            m.Dispose();
            return true;
        }

        // Le pide a la app abierta que ponga su imagen delante. false: no hay app que escuche
        public static bool Avisa()
        {
            try
            {
                EventWaitHandle ev;
                if (!EventWaitHandle.TryOpenExisting(EventoDelante, out ev)) return false;
                using (ev) ev.Set();
                return true;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ la segunda instancia
        // ¿La ha abierto Steam? (Steam les pone estas variables a los juegos que abre, tambien a los ajenos)
        public static bool DesdeSteam
        {
            get
            {
                return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamClientLaunch")) ||
                       !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"));
            }
        }

        // Program.Main con la app ya abierta. true = resuelto (sin cuadro de aviso)
        public static bool OtraInstancia()
        {
            bool avisada = Avisa();
            Log.Write("Ya hay otra instancia en marcha: " + (avisada ? "se le pide que se ponga delante" : "no escucha (version vieja?)") + (DesdeSteam ? " (abierta desde Steam: se espera a que se cierre)" : ""));
            if (!avisada) return false;
            if (DesdeSteam)
                while (AppAbierta()) Thread.Sleep(1000);   // (Steam la ve "en juego" hasta que la de verdad se cierre)
            return true;
        }

        // ------------------------------------------------------------------ la ventana de Big Picture y la vuelta al salir
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        // La ventana de Big Picture (de steamwebhelper / steam, con "Big Picture" en el titulo: "Steam Big Picture Mode")
        // (2.2.26) Si ninguna lleva "Big Picture" en el titulo (el 05-12, tras salir de Kingdom Come, la app no volvio a encontrarla), la de
        // steamwebhelper que ocupa una pantalla entera: Big Picture es a pantalla completa y la ventana normal de Steam no (maximizada
        // se sale unos pixeles o deja la barra)
        public static IntPtr Ventana()
        {
            IntPtr r = IntPtr.Zero, entera = IntPtr.Zero;
            try
            {
                EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(h, sb, sb.Capacity);
                    bool titulo = sb.ToString().IndexOf("Big Picture", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!titulo && entera != IntPtr.Zero) return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    string n;
                    try { using (Process p = Process.GetProcessById((int)pid)) n = p.ProcessName.ToLowerInvariant(); }
                    catch { return true; }
                    if (n != "steamwebhelper" && n != "steam") return true;
                    if (titulo) { r = h; return false; }
                    if (n == "steamwebhelper" && !IsIconic(h) && PantallaEntera(h)) entera = h;
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return r != IntPtr.Zero ? r : entera;
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        static bool PantallaEntera(IntPtr h)
        {
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            System.Drawing.Rectangle m = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            return r.L == m.Left && r.T == m.Top && r.R == m.Right && r.B == m.Bottom;
        }

        // Big Picture delante (restaurada si estaba minimizada). Tambien desde otro proceso sin el foco: tras una pulsacion se puede (la
        // regla de Windows), con la marca de la app, como en el resto
        static bool PonerDelante(IntPtr h, string log)
        {
            if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (GetForegroundWindow() != h)
            {
                keybd_event(0x12, 0, 0, (UIntPtr)0x50434D44u);
                SetForegroundWindow(h);
                keybd_event(0x12, 0, 2, (UIntPtr)0x50434D44u);
            }
            bool ok = GetForegroundWindow() == h;
            Log.Write(log + (ok ? "" : " (Windows no lo dejo)"));
            return ok;
        }

        // Al salir de la app: Big Picture delante (si esta abierto), para seguir con el mando sin pasar por el escritorio
        public static void AlCerrarApp()
        {
            try
            {
                IntPtr h = Ventana();
                if (h == IntPtr.Zero)
                {
                    if (DesdeSteam || Ce.IniLeer("steam_bigpicture") == "1") Log.Write("Al salir: Steam Big Picture no se ve (ventanas de Steam: " + VentanasSteam() + ")");
                    return;
                }
                PonerDelante(h, "Al salir: Steam Big Picture delante");
            }
            catch (Exception ex) { Log.Error("Al salir: Big Picture", ex); }
        }

        // (2.2.33) modo Steam: modo_steam=1 en el ini (sin la clave, el de antes: Big Picture al iniciar puesto = modo Steam), como Panel
        public static bool ModoSteam
        {
            get
            {
                string m = Ce.IniLeer("modo_steam");
                if (m == "1") return true;
                if (m == "0") return false;
                return Puesto;
            }
        }

        // (2.2.33) La consola apagada con la app abierta desde Steam (o en el modo Steam con Big Picture abierto): se cierra la app y se
        // vuelve a Big Picture; el PC no se apaga ni va a la espera
        public static bool VolverASteamAlApagar()
        {
            try { return DesdeSteam || (ModoSteam && Ventana() != IntPtr.Zero); }
            catch { return DesdeSteam; }
        }

        // (2.2.33) Big Picture delante desde cualquier proceso (la espera del modo reposo): si su ventana no esta, con Steam abierto se le
        // pide (steam://open/bigpicture) y se espera hasta 8 s
        public static bool VolverABigPicture(string log)
        {
            try
            {
                IntPtr h = Ventana();
                if (h == IntPtr.Zero)
                {
                    Process[] ps = Process.GetProcessesByName("steam");
                    bool corriendo = ps.Length > 0;
                    foreach (Process p in ps) p.Dispose();
                    if (!corriendo) { Log.Write(log + ": Steam no esta abierto"); return false; }
                    try { Process.Start(new ProcessStartInfo("steam://open/bigpicture") { UseShellExecute = true }); } catch { }
                    Stopwatch sw = Stopwatch.StartNew();
                    while (h == IntPtr.Zero && sw.ElapsedMilliseconds < 8000) { Thread.Sleep(200); h = Ventana(); }
                    if (h == IntPtr.Zero) { Log.Write(log + ": Big Picture no sale (ventanas de Steam: " + VentanasSteam() + ")"); return false; }
                }
                return PonerDelante(h, log);
            }
            catch (Exception ex) { Log.Error("Volver a Big Picture", ex); return false; }
        }

        // (2.2.36) Tras la espera del modo reposo la pantalla se quedo negra con Big Picture "delante" (log: "Windows no lo dejo") y Steam no
        // salia. Se mira lo que se ve de verdad: Big Picture sin el foco -> minimizar/restaurar y otra vez; la pantalla negra (Big Picture
        // sin pintar tras apagar la pantalla) -> se cierra y se vuelve a abrir. Dos vueltas como mucho
        public static void ComprobarQueSeVe(string quien)
        {
            try
            {
                for (int vuelta = 0; vuelta < 2; vuelta++)
                {
                    Thread.Sleep(2500);
                    IntPtr h = Ventana();
                    if (h == IntPtr.Zero)
                    {
                        if (!VolverABigPicture(quien + ": Big Picture no estaba, pedido otra vez")) return;
                        continue;
                    }
                    if (GetForegroundWindow() != h)
                    {
                        ShowWindow(h, 6);   // SW_MINIMIZE
                        Thread.Sleep(300);
                        ShowWindow(h, 9);   // SW_RESTORE
                        PonerDelante(h, quien + ": Big Picture sin el foco: minimizado, restaurado y delante");
                        Thread.Sleep(1200);
                    }
                    int claros;
                    if (!PantallaNegra(h, out claros)) { Log.Write(quien + ": Big Picture se ve (" + claros + " puntos con imagen)"); return; }
                    Log.Write(quien + ": la pantalla sigue negra con Big Picture abierto: se cierra y se vuelve a abrir");
                    try { Process.Start(new ProcessStartInfo("steam://close/bigpicture") { UseShellExecute = true }); } catch { }
                    Stopwatch sw = Stopwatch.StartNew();
                    while (Ventana() != IntPtr.Zero && sw.ElapsedMilliseconds < 6000) Thread.Sleep(200);
                    Thread.Sleep(1000);
                    VolverABigPicture(quien + ": Big Picture abierto otra vez");
                }
            }
            catch (Exception ex) { Log.Error(quien + ": comprobar Big Picture", ex); }
        }

        // La pantalla de la ventana, en 48x27 puntos: negra si ninguno pasa de 20 (Big Picture siempre tiene portadas y letras)
        static bool PantallaNegra(IntPtr h, out int claros)
        {
            claros = -1;
            System.Drawing.Rectangle m = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(m.Width, m.Height))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
                    g.CopyFromScreen(m.Left, m.Top, 0, 0, m.Size);
                claros = 0;
                for (int y = 0; y < 27; y++)
                    for (int x = 0; x < 48; x++)
                    {
                        System.Drawing.Color c = b.GetPixel((x * 2 + 1) * m.Width / 96, (y * 2 + 1) * m.Height / 54);
                        if (Math.Max(c.R, Math.Max(c.G, c.B)) > 20) claros++;
                    }
            }
            return claros == 0;
        }
    }

    // La app abierta: el aviso de la segunda instancia (o de --steam-bigpicture)
    partial class TrayApp
    {
        bool delantePuesto, sinVolverBp;
        DateTime guiaEn = DateTime.MinValue, escSteamHasta = DateTime.MinValue;   // (el boton central; el Escape mandado a Steam)

        // ForegroundLost (otro hilo): Steam se ha puesto delante de la imagen hasta 3 s despues del boton central = el menu de Steam abierto por
        // el mismo boton que abre el de la app. Escape a Steam (lo cierra) y la imagen otra vez delante. true = era eso
        bool SteamTrasGuia(IntPtr h, IntPtr img, uint pid)
        {
            double tras = (DateTime.Now - guiaEn).TotalSeconds;
            if (tras < 0 || tras > 3) return false;
            string n;
            try { using (Process q = Process.GetProcessById((int)pid)) n = q.ProcessName.ToLowerInvariant(); } catch { return false; }
            if (n != "steam" && n != "steamwebhelper") return false;
            Thread.Sleep(120);   // (que acabe de abrir su menu: un Escape antes no lo cerraria)
            bool esc = false;
            if (GetForegroundWindow() == h)
            {
                escSteamHasta = DateTime.Now.AddMilliseconds(600);   // (el gancho del teclado no se lo da al menu de la app: AjustesTecla)
                keybd_event(0x1B, 0, 0, FillerMark);
                keybd_event(0x1B, 0, KEYEVENTF_KEYUP, FillerMark);
                esc = true;
                Thread.Sleep(80);
            }
            ForceForeground(img);
            Log.Write("Boton central: Steam se habia puesto delante (" + n + ", a los " + ((int)(tras * 1000)).ToString() + " ms)" + (esc ? ": Escape para cerrar su menu" : "") +
                      " y la imagen otra vez delante" + (GetForegroundWindow() == img ? "" : " (Windows no lo dejo)"));
            return true;
        }

        void EscuchaDelante()
        {
            if (delantePuesto) return;
            delantePuesto = true;
            Thread t = new Thread(delegate ()
            {
                try
                {
                    using (EventWaitHandle ev = new EventWaitHandle(false, EventResetMode.AutoReset, SteamBp.EventoDelante))
                        while (true)
                        {
                            ev.WaitOne();
                            if (userExit) return;
                            OnUi(TraerDelante);
                        }
                }
                catch (Exception ex) { Log.Error("Aviso de delante", ex); }
            });
            t.IsBackground = true; t.Name = "delante"; t.Start();
        }

        void TraerDelante()
        {
            try
            {
                Process m = mpv;
                IntPtr h = IntPtr.Zero;
                if (m != null && !m.HasExited) { m.Refresh(); h = m.MainWindowHandle; }
                if (h != IntPtr.Zero)
                {
                    if (BpIsIconic(h)) BpShowWindow(h, 9);
                    ForceForeground(h);
                    Log.Write("Delante: la imagen de la consola (pedido por otra instancia o por Big Picture)");
                }
                else
                {
                    Log.Write("Delante: pedido sin imagen (consola apagada o sin señal): aviso");
                    Tip(Deteccion.Tx.T("ConsoleEnhancer ya está abierto: la imagen sale en cuanto la consola dé señal.",
                                       "ConsoleEnhancer is already open: the picture shows as soon as the console has a signal."));
                }
            }
            catch (Exception ex) { Log.Error("Delante", ex); }
        }

        [DllImport("user32.dll", EntryPoint = "IsIconic")] static extern bool BpIsIconic(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "ShowWindow")] static extern bool BpShowWindow(IntPtr h, int cmd);
    }

    // (2.2.20) --pie-preview=<carpeta>: el pie del menu del mando con «Cerrar la app» (normal, enfocado y pidiendo confirmarlo; 2.2.28: otra vez en el pie)
    partial class TrayApp
    {
        public static int PiePreview(string dir)
        {
            Directory.CreateDirectory(dir);
            TrayApp t = new TrayApp(new Config(), true);
            float u = 1f;
            string[] nombres = { "pie_cerrar", "pie_cerrar_foco", "pie_cerrar_confirma" };   // (2.2.28: otra vez en el pie)
            for (int i = 0; i < nombres.Length; i++)
            {
                t.ajSalirPedido = i == 2 ? DateTime.Now : DateTime.MinValue;
                t.ajPie = i == 0 ? -1 : 2;
                using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(1160, 260))
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
                using (System.Drawing.Font fBoton = PrismaUi.TitleFont(22 * u), fPista = PrismaUi.BodyFont(17 * u), fTecla = PrismaUi.TitleFont(15 * u), fChip = PrismaUi.BodyFont(17 * u),
                                           fTit = PrismaUi.TitleFont(37 * u), fSub = PrismaUi.BodyFont(19 * u))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(System.Drawing.Color.FromArgb(255, 22, 25, 33));
                    using (System.Drawing.SolidBrush br = new System.Drawing.SolidBrush(MenuEstilo.Texto)) g.DrawString(Deteccion.Tx.T("Ajustes", "Settings"), fTit, br, 100, 17);
                    System.Drawing.RectangleF panel = new System.Drawing.RectangleF(0, 60, 1160, 200);
                    System.Collections.Generic.List<string[]> pistas = new System.Collections.Generic.List<string[]> { new[] { "A", "hacer" }, new[] { "B", "cerrar" } };
                    t.AjDibujaPie(g, panel, u, 0, pistas, fBoton, fPista, fTecla);
                    b.Save(Path.Combine(dir, nombres[i] + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return 0;
        }
    }
}
