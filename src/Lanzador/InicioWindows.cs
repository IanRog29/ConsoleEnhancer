// InicioWindows.cs - iniciar con Windows y apagar el PC al apagar la consola (19-11-2026, agente CE). Lo mismo que hace Prisma con
// inicio\PrismaInicio.exe + la tarea "Prisma - inicio" y apagar_pc=1, pero dentro del propio exe y con un aviso que se puede cancelar.
//
//  - iniciar_con_windows=1: (1.2.08) acceso directo ConsoleEnhancer.lnk en la carpeta Inicio del usuario -> ConsoleEnhancer.exe --inicio
//    (antes la tarea programada "ConsoleEnhancer - inicio": Microsoft Defender la tomo por persistencia de malware y cerro la app; se
//    quita sola). Si no se puede crear el acceso directo, la clave Run de HKCU. Lo ponen el menu de la bandeja, el ultimo paso del
//    asistente, el panel de ajustes y la linea de comandos: --iniciar-con-windows=1|0 (pone o quita y sale; codigo 0 = hecho).
//    1.2.3 (DEFENDER): al arrancar, la app ya NO se pone sola en el inicio (Sincronizar): con iniciar_con_windows=1 y el inicio de otra
//    copia (o ninguno) PREGUNTA, y solo al abrirla a mano; con 0 quita el suyo (el de otra copia no se toca). La tarea vieja se mira y se
//    quita con la API del Programador de tareas (COM, dentro del proceso), ya no con schtasks.exe
//  - --inicio: telon negro al instante (encima de todo, sin cursor), abre la app (otro proceso con los mismos argumentos, p. ej.
//    --datos=) con prioridad por encima de lo normal mientras arranca, y quita el negro al ver su pantalla de carga, cualquier ventana
//    suya (el asistente, un aviso), si se cierra o a los 30 s. Log: logs\inicio.log. Si la app ya esta abierta no hace nada
//  - apagar_pc=1 (la clave de Prisma): solo con el cierre por consola apagada (Alt+F4 o Salir no apagan). apagar_pc_aviso_s (15 de
//    serie): antes, una pantalla con la cuenta atras; cualquier boton del mando, tecla, clic o movimiento del raton lo cancela.
//    0 = sin aviso, como Prisma. shutdown /s /hybrid /f /t 0 (con /hybrid solo si el inicio rapido de Windows esta activo)
//  - Pruebas sin apagar nada: --prueba-apagado[=<s>[;fuera]] (la cuenta atras de verdad y al acabar solo el log "SIMULADO"; ;fuera =
//    la ventana fuera de la pantalla), --ui-preview=apagado;<carpeta> (imagenes del aviso sin mostrarlo), --inicio --inicio-prueba
//    (el telon fuera de la pantalla)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ConsoleEnhancer
{
    partial class Config
    {
        // iniciar_con_windows: -1 = la clave no esta en el ini (no se toca la tarea), 0 / 1
        public int StartWithWindows = -1;
        // apagar_pc_aviso_s: segundos de la cuenta atras antes de apagar el PC (0 = sin aviso, como Prisma)
        public int ShutdownWarnSecs = 15;

        bool CeParseInicio(string key, string val)
        {
            switch (key)
            {
                case "iniciar_con_windows": StartWithWindows = val.Trim() == "1" ? 1 : 0; return true;
                case "apagar_pc_aviso_s":
                    {
                        int s;
                        if (int.TryParse(val.Trim(), out s)) ShutdownWarnSecs = Math.Max(0, Math.Min(120, s));
                        CeInicio.AvisoApagadoS = ShutdownWarnSecs;
                        return true;
                    }
            }
            return false;
        }
    }

    static partial class Program
    {
        // 19-11 (Prisma): consola apagada -> PC apagado. En ConsoleEnhancer, antes, el aviso con la cuenta atras (apagar_pc_aviso_s)
        static void ApagarPc()
        {
            // 1.0.14: en modo espera sin cuenta atras (como una consola: se apaga y ya); la consola, un mando o una tecla lo devuelven
            int s = CeSuspension.Modo == "espera" ? 0 : CeInicio.AvisoApagadoS;
            if (CeLinux.EnWine) s = Math.Max(s, 15); // (04-12, Linux: siempre el aviso que se puede cancelar; src\Lanzador\Linux.cs)
            if (s > 0)
            {
                Log.Write("Consola apagada: aviso de " + s + " s antes de " + (CeSuspension.Modo == "espera" ? "dejar en espera" : CeSuspension.Modo == "suspender" ? "suspender" : "apagar") + " el PC (apagar_pc=1)");
                string porque;
                CeCubierta.Pausa(true); // (1.2.1: el aviso encima de la cubierta negra; la cubierta no se le vuelve a poner delante)
                bool seguir = AvisoApagado.Mostrar(s, false, false, out porque);
                CeCubierta.Pausa(false);
                if (!seguir)
                {
                    Log.Write("Apagado del PC cancelado (" + porque + ")");
                    Escritorio.Cancelado(); // (el PC sigue encendido: el escritorio normal, si estaba en negro)
                    CeEspera.AlCerrarApp(false); // (1.2.1: fuera la cubierta negra y la barra de tareas otra vez visible)
                    return;
                }
            }
            // (04-12) en Wine lo hace el script de Linux al cerrarse la app (systemctl suspend / poweroff)
            if (CeLinux.EnWine) { CeLinux.PedirApagado(CeSuspension.Modo); return; }
            // 1.0.14 (src\Suspension.cs): suspender y, al despertar con el mando o el teclado, volver a abrir la app; si no puede, apagar
            if (CeSuspension.NoApaga && CeSuspension.Dormir()) return;
            CeInicio.ApagarPcYa(false);
            CeEspera.TrasApagar(); // (1.2.1: la cubierta negra hasta que Windows cierre la sesion)
        }
    }

    static partial class CeInicio
    {
        public const string TaskName = "ConsoleEnhancer - inicio";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "ConsoleEnhancer";
        public static volatile int AvisoApagadoS = 15;

        static string Exe { get { return Path.GetFullPath(System.Reflection.Assembly.GetEntryAssembly().Location); } }

        // Lo que mira Program.Main al principio de cada argumento: int.MinValue = no es mio, seguir
        public static int Argumento(string arg, string[] args)
        {
            { int su = CeSuspension.Argumento(arg); if (su != int.MinValue) return su; } // (1.0.14: src\Suspension.cs)
            if (arg == "--ajustes") return PanelAjustes.Run();
            if (arg.StartsWith("--ajustes-preview=")) return PanelAjustes.Preview(arg.Substring(18));   // (1.2.0: "ConsoleEnhancer Settings.exe", src\Lanzador\Panel.cs)
            if (arg == "--inicio") return Lanzar(args);
            // (1.2.3) prueba sin tocar nada: lo que preguntaria Sincronizar con iniciar_con_windows=1 en esta copia, solo al log
            if (arg == "--prueba-inicio-pregunta") { Preguntar(null, true); return 0; }
            if (arg.StartsWith("--iniciar-con-windows="))
            {
                bool on = arg.Substring(22).Trim() == "1";
                string det;
                bool ok = Poner(on, out det);
                Log.Write("--iniciar-con-windows=" + (on ? "1" : "0") + ": " + det);
                return ok ? 0 : 1;
            }
            if (arg == "--prueba-apagado" || arg.StartsWith("--prueba-apagado="))
            {
                int s = 5;
                bool fuera = false;
                if (arg.Length > 17)
                {
                    string[] p = arg.Substring(17).Split(';');
                    int v;
                    if (int.TryParse(p[0], out v)) s = Math.Max(1, Math.Min(120, v));
                    fuera = p.Length > 1 && p[1] == "fuera";
                }
                Log.Write("Prueba del aviso de apagado (" + s + " s" + (fuera ? ", fuera de la pantalla" : "") + "): no se apaga nada");
                string porque;
                bool apagar = AvisoApagado.Mostrar(s, true, fuera, out porque);
                if (apagar) ApagarPcYa(true); else Log.Write("Prueba del aviso de apagado: cancelado (" + porque + ")");
                return apagar ? 0 : 2;
            }
            if (arg.StartsWith("--ui-preview=apagado"))
            {
                string[] pv = arg.Substring(13).Split(new char[] { ';' }, 2);
                AvisoApagado.Preview(pv.Length > 1 ? pv[1] : Path.Combine(Paths.Datos, "apagado"));
                return 0;
            }
            return int.MinValue;
        }

        // ------------------------------------------------------------------ apagar el PC
        public static void ApagarPcYa(bool simulado)
        {
            bool hybrid = false;
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0);
                hybrid = v is int && (int)v == 1;
            }
            catch { }
            string sd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe");
            string a = "/s " + (hybrid ? "/hybrid " : "") + "/f /t 0";
            if (simulado) { Log.Write("SIMULADO: apagaria el PC con " + sd + " " + a + " (no se ejecuta)"); return; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(sd, a);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Log.Write("Consola apagada: apagando el PC (apagar_pc=1" + (hybrid ? ", con el inicio rapido" : "") + ")");
                Process.Start(psi);
            }
            catch (Exception ex) { Log.Error("No se pudo apagar el PC", ex); }
        }

        // ------------------------------------------------------------------ el arranque con Windows
        // 1.2.08: un acceso directo en la carpeta Inicio del usuario (lo que usan los programas normales; sale en el Administrador de
        // tareas > Aplicaciones de arranque). Antes era la tarea programada "ConsoleEnhancer - inicio": el 21-11 Microsoft Defender
        // (Behavior:Win32/Persistence.A!ml) mato la app y la puso en cuarentena al crearla desde una carpeta de Descargas recien
        // descomprimida. La tarea vieja se quita sola (Sincronizar / Poner)
        static string Lnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "ConsoleEnhancer.lnk"); } }

        static object Com(object o, string miembro, System.Reflection.BindingFlags f, params object[] a)
        {
            return o.GetType().InvokeMember(miembro, f, null, o, a);
        }

        static string LeerLnk()
        {
            if (!File.Exists(Lnk)) return null;
            object sh = null, l = null;
            try
            {
                sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                l = Com(sh, "CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, Lnk);
                return Com(l, "TargetPath", System.Reflection.BindingFlags.GetProperty) as string ?? "";
            }
            catch { return ""; }
            finally { if (l != null) Marshal.ReleaseComObject(l); if (sh != null) Marshal.ReleaseComObject(sh); }
        }

        static void CrearLnk()
        {
            object sh = null, l = null;
            try
            {
                sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                l = Com(sh, "CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, Lnk);
                System.Reflection.BindingFlags set = System.Reflection.BindingFlags.SetProperty;
                Com(l, "TargetPath", set, Exe);
                Com(l, "Arguments", set, Argumentos());
                Com(l, "WorkingDirectory", set, Path.GetDirectoryName(Exe));
                Com(l, "Description", set, "ConsoleEnhancer (" + Argumentos() + ")");
                Com(l, "IconLocation", set, Exe + ",0");
                Com(l, "Save", System.Reflection.BindingFlags.InvokeMethod);
            }
            finally { if (l != null) Marshal.ReleaseComObject(l); if (sh != null) Marshal.ReleaseComObject(sh); }
        }

        public static string Describir(string modo)
        {
            if (modo == "linux") return "inicio de la sesion de Linux (consoleenhancer-wine.sh)";
            return modo == "acceso" ? "acceso directo en la carpeta Inicio" : modo == "tarea" ? "tarea \"" + TaskName + "\"" : modo == "run" ? "clave Run" : "nada";
        }

        // Lo que arranca al iniciar sesion: "acceso", "tarea" (la de antes de la 1.2.08), "run" o null; exe = a que exe apunta
        public static string Estado(out string exe)
        {
            if (CeLinux.EnWine) { exe = Exe; return CeLinux.InicioPuesto() ? "linux" : null; }   // (04-12: src\Lanzador\Linux.cs)
            exe = LeerLnk();
            if (exe != null) return "acceso";
            string err;
            string t = TareaVieja(false, out err);
            if (t != null) { exe = t; return "tarea"; }
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    string v = k != null ? k.GetValue(RunValue) as string : null;
                    if (!string.IsNullOrEmpty(v))
                    {
                        Match m = Regex.Match(v, @"^\s*""([^""]+)""");
                        exe = m.Success ? m.Groups[1].Value : v.Split(' ')[0];
                        return "run";
                    }
                }
            }
            catch { }
            return null;
        }

        public static bool EsEsteExe(string exe)
        {
            try { return !string.IsNullOrEmpty(exe) && string.Equals(Path.GetFullPath(exe), Exe, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Pone o quita el arranque con Windows (esta copia de la app). det = lo que ha pasado (para el log y los avisos)
        public static bool Poner(bool on, out string det)
        {
            if (CeLinux.EnWine) return CeLinux.PonerInicio(on, out det);   // (04-12: en Wine, el inicio de la sesion de Linux)
            if (!on)
            {
                bool ok = true;
                List<string> hecho = new List<string>();
                if (File.Exists(Lnk))
                {
                    try { File.Delete(Lnk); hecho.Add("acceso directo quitado"); }
                    catch (Exception ex) { ok = false; hecho.Add("no se pudo quitar el acceso directo: " + ex.Message); }
                }
                if (!QuitarTarea(hecho)) ok = false;
                if (QuitarRun()) hecho.Add("quitada la entrada de Run");
                det = hecho.Count > 0 ? string.Join(", ", hecho.ToArray()) : "no estaba";
                return ok;
            }
            try
            {
                List<string> antes = new List<string>();
                QuitarTarea(antes);   // (la de antes de la 1.2.08)
                CrearLnk();
                QuitarRun();
                det = (antes.Count > 0 ? string.Join(", ", antes.ToArray()) + "; " : "") + "acceso directo en la carpeta Inicio (" + Lnk + ") -> " + Exe + " " + Argumentos();
                return true;
            }
            catch (Exception ex)
            {
                // Sin acceso directo (sin WScript.Shell, carpeta Inicio bloqueada...): la clave Run del usuario (no pide nada)
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                        k.SetValue(RunValue, "\"" + Exe + "\" " + Argumentos());
                    det = "sin acceso directo (" + ex.Message + "): clave Run de HKCU -> " + Exe + " " + Argumentos();
                    return true;
                }
                catch (Exception ex2) { det = "fallo: " + ex.Message + " / " + ex2.Message; return false; }
            }
        }

        // La tarea programada de antes de la 1.2.08, si esta (solo la nuestra por su nombre)
        static bool QuitarTarea(List<string> hecho)
        {
            string err;
            if (TareaVieja(true, out err) == null) return true;   // (no esta, o no se puede mirar: como antes con schtasks /Query)
            if (err == null) { hecho.Add("tarea programada vieja quitada"); return true; }
            hecho.Add("no se pudo quitar la tarea programada: " + err);
            return false;
        }

        // (1.2.3, DEFENDER) La tarea "ConsoleEnhancer - inicio" (solo la crearon las versiones hasta la 1.2.07) por la API del Programador
        // de tareas: el objeto COM "Schedule.Service" dentro de este proceso. Hasta la 1.2.2 era schtasks.exe /Query cada vez que se abria
        // el menu de la bandeja o la app sin el acceso directo: un programa nuevo lanzando schtasks.exe es de lo que mas miran los antivirus.
        // Devuelve el exe al que apunta ("" si no se lee) o null si no esta; borrar = ademas la quita (err = el fallo, o null)
        static string TareaVieja(bool borrar, out string err)
        {
            err = null;
            object svc = null, carpeta = null, tarea = null;
            try
            {
                Type tipo = Type.GetTypeFromProgID("Schedule.Service");
                if (tipo == null) return null;
                svc = Activator.CreateInstance(tipo);
                Com(svc, "Connect", System.Reflection.BindingFlags.InvokeMethod);
                carpeta = Com(svc, "GetFolder", System.Reflection.BindingFlags.InvokeMethod, "\\");
                try { tarea = Com(carpeta, "GetTask", System.Reflection.BindingFlags.InvokeMethod, TaskName); }
                catch { return null; }   // (no esta)
                string exe = "";
                try
                {
                    string xml = Com(tarea, "Xml", System.Reflection.BindingFlags.GetProperty) as string ?? "";
                    Match m = Regex.Match(xml, @"<Command>\s*""?([^""<]+?)""?\s*</Command>");
                    if (m.Success) exe = m.Groups[1].Value.Trim();
                }
                catch { }
                if (borrar)
                    try { Com(carpeta, "DeleteTask", System.Reflection.BindingFlags.InvokeMethod, TaskName, 0); }
                    catch (Exception ex) { err = (ex.InnerException ?? ex).Message; }
                return exe;
            }
            catch (Exception ex) { err = (ex.InnerException ?? ex).Message; return null; }
            finally
            {
                if (tarea != null) Marshal.ReleaseComObject(tarea);
                if (carpeta != null) Marshal.ReleaseComObject(carpeta);
                if (svc != null) Marshal.ReleaseComObject(svc);
            }
        }

        static bool QuitarRun()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null || k.GetValue(RunValue) == null) return false;
                    k.DeleteValue(RunValue, false);
                    return true;
                }
            }
            catch { return false; }
        }

        public static string ArgumentosInicio() { return Argumentos(); }

        // --inicio y, si la app se abrio con --datos=, el mismo (asi la tarea abre los mismos datos)
        static string Argumentos()
        {
            string a = "--inicio";
            foreach (string s in Environment.GetCommandLineArgs())
                if (s.StartsWith("--datos=", StringComparison.OrdinalIgnoreCase)) a += " \"" + s + "\"";
            return a;
        }

        // Al arrancar la app (Main, antes de abrir la imagen): el inicio con Windows segun el ini (solo si la clave esta).
        // 1.2.3 (DEFENDER): la app ya NO se pone sola en el inicio. Hasta la 1.2.2, una copia nueva (cada version portable va en su carpeta)
        // que heredaba iniciar_con_windows=1 de la anterior cambiaba el acceso directo a si misma nada mas abrirse: un exe recien bajado y sin
        // firmar que se pone en el inicio de Windows es justo lo que vigila Microsoft Defender (21-11 18:49, la 1.2.09 a los 23 s de abrirse:
        // Trojan:Win32/Bearfoos.A!ml, exe y acceso directo en cuarentena; 18:31, la tarea de la 1.2.07: Behavior:Win32/Persistence.A!ml).
        // Ahora, si lo que arranca con Windows no es esta copia, se PREGUNTA (Preguntar) y solo al abrirla a mano (sin argumentos: no al
        // volver de la espera, ni desde el telon, ni en las pruebas); si no, solo se apunta en el log. Con iniciar_con_windows=0 quita el
        // suyo sin preguntar, como antes (quitar no le preocupa a nadie)
        public static void Sincronizar(Config cfg)
        {
            int want = cfg.StartWithWindows;
            ThreadPool.QueueUserWorkItem(delegate { CeBorrado.LimpiarRestos(); });   // (lo que dejo en %TEMP% una desinstalacion)
            if (want < 0) return;
            if (CeLinux.EnWine)
            {
                // (04-12) en Linux no hay Defender que vigile el inicio: lo del ini, tal cual (el script lo aplica)
                string det;
                if (CeLinux.InicioPuesto() != (want == 1)) { CeLinux.PonerInicio(want == 1, out det); Log.Write("Iniciar con la sesion de Linux (iniciar_con_windows=" + want + "): " + det); }
                return;
            }
            if (want == 1 && AMano())
            {
                // (rapido: lo normal es que el acceso directo sea de esta copia y no haya nada que preguntar)
                string lnk = LeerLnk();
                if (lnk == null || !EsEsteExe(lnk))
                {
                    try { Preguntar(cfg, false); } catch (Exception ex) { Log.Error("Iniciar con Windows: la pregunta", ex); }
                    return;
                }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string exe;
                    string modo = Estado(out exe);
                    bool mio = modo != null && EsEsteExe(exe);
                    string det;
                    if (want == 1 && mio && modo != "tarea") Log.Write("Iniciar con Windows: " + Describir(modo) + " -> " + exe);
                    else if (want == 1)
                        Log.Write("Iniciar con Windows (iniciar_con_windows=1): " + (modo == null ? "no hay nada" : Describir(modo) + " -> " + exe) +
                                  "; esta copia no se pone sola: se pregunta al abrirla a mano (o bandeja > Iniciar con Windows)");
                    else if (want == 0 && mio)
                    {
                        Poner(false, out det);
                        Log.Write("Iniciar con Windows (iniciar_con_windows=0): " + det);
                    }
                    else if (want == 0 && modo != null)
                        Log.Write("Iniciar con Windows: hay " + Describir(modo) + " de otra copia (" + exe + "); no se toca");
                }
                catch (Exception ex) { Log.Error("Iniciar con Windows", ex); }
            });
        }

        // Abierta a mano (doble clic, el menu Inicio, el panel de ajustes): sin argumentos
        static bool AMano() { return Environment.GetCommandLineArgs().Length <= 1 && Environment.UserInteractive; }

        // (1.2.3) iniciar_con_windows=1 y lo que arranca con Windows no es esta copia (es otra carpeta, o no hay nada: p. ej. lo quito Microsoft
        // Defender o se borro la copia de antes). Si = esta copia (acceso directo en la carpeta Inicio). No = iniciar_con_windows=0; lo de otra
        // copia no se toca, salvo nuestro ConsoleEnhancer.lnk si apunta a un exe que ya no existe. simulado (--prueba-inicio-pregunta): solo
        // el log, sin preguntar ni cambiar nada
        static void Preguntar(Config cfg, bool simulado)
        {
            string exe, det;
            string modo = Estado(out exe);
            bool mio = modo != null && EsEsteExe(exe);
            if (mio && modo != "tarea") { Log.Write("Iniciar con Windows: " + Describir(modo) + " -> " + exe); return; }
            bool otra = modo != null && !mio && !string.IsNullOrEmpty(exe) && File.Exists(exe);
            Log.Write("Iniciar con Windows (iniciar_con_windows=1): " + (modo == null ? "no hay nada" : Describir(modo) + " -> " + exe) + "; se pregunta si esta copia (" + Exe + ")");
            string amenaza, aviso = "";
            DateTime t = CeDefender.UltimaDeteccion(out amenaza);
            if (t != DateTime.MinValue && (DateTime.Now - t).TotalDays < 30)
                aviso = string.Format(Deteccion.Tx.T("\n\nOjo: Microsoft Defender cerró o puso en cuarentena ConsoleEnhancer el {0}. Si vuelve a pasar al ponerlo en el inicio, di que no, o añade antes la carpeta de la app a sus exclusiones (bandeja > Microsoft Defender).",
                                                     "\n\nNote: Microsoft Defender closed or quarantined ConsoleEnhancer on {0}. If it happens again when it is added to the startup, answer No, or first add the app folder to its exclusions (tray > Microsoft Defender)."),
                                      t.ToString("dd-MM HH:mm"));
            string txt = (otra
                ? string.Format(Deteccion.Tx.T("Iniciar con Windows\n\nAhora se abre al iniciar Windows otra copia de ConsoleEnhancer:\n   {0}\n\n¿Abrir esta en su lugar?\n   {1}",
                                               "Start with Windows\n\nAnother copy of ConsoleEnhancer opens when Windows starts:\n   {0}\n\nOpen this one instead?\n   {1}"), exe, Exe)
                : string.Format(Deteccion.Tx.T("Iniciar con Windows\n\nEn tus ajustes está «Iniciar con Windows», pero ahora no se abre ninguna copia de ConsoleEnhancer al iniciar Windows (la de antes ya no está o se quitó).\n\n¿Abrir esta copia al iniciar Windows?\n   {0}",
                                               "Start with Windows\n\n\"Start with Windows\" is on in your settings, but no copy of ConsoleEnhancer opens when Windows starts right now (the previous one is gone or was removed).\n\nOpen this copy when Windows starts?\n   {0}"), Exe)) +
                Deteccion.Tx.T("\n\nSí = esta copia se abrirá al iniciar Windows (un acceso directo en la carpeta Inicio, como los programas normales).\nNo = no se abre con Windows. Se puede cambiar cuando quieras: bandeja > «Iniciar con Windows».",
                               "\n\nYes = this copy opens when Windows starts (a shortcut in the Startup folder, like normal programs).\nNo = it does not open with Windows. You can change it any time: tray > \"Start with Windows\".") + aviso;
            if (simulado) { Log.Write("PRUEBA (no se pregunta ni se cambia nada): la pregunta seria:\r\n" + txt); return; }
            try { Application.EnableVisualStyles(); } catch { }   // (aun no hay ventanas: Main lo vuelve a llamar despues, sin efecto)
            if (MessageBox.Show(txt, "ConsoleEnhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                bool ok = Poner(true, out det);
                Log.Write("Iniciar con Windows: el usuario dice que si (esta copia): " + det);
                if (!ok) MessageBox.Show(Idioma.T("No se pudo cambiar el inicio con Windows:") + "\n" + det, "ConsoleEnhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Ce.IniPoner("iniciar_con_windows", "0");
            cfg.StartWithWindows = 0;
            List<string> hecho = new List<string>();
            if (modo == "acceso" && !mio && (string.IsNullOrEmpty(exe) || !File.Exists(exe)))
            {
                try { File.Delete(Lnk); hecho.Add("quitado el acceso directo a " + exe + " (ya no existe)"); }
                catch (Exception ex) { hecho.Add("no se pudo quitar el acceso directo a " + exe + ": " + ex.Message); }
            }
            if (mio && modo == "tarea") QuitarTarea(hecho);
            Log.Write("Iniciar con Windows: el usuario dice que no (iniciar_con_windows=0)" + (hecho.Count > 0 ? "; " + string.Join(", ", hecho.ToArray()) : ""));
        }

        // ------------------------------------------------------------------ --inicio: el telon y la app
        static string logInicio;
        static readonly Stopwatch reloj = new Stopwatch();

        static void LogI(string t)
        {
            try { File.AppendAllText(logInicio, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + t + "\r\n", Encoding.UTF8); }
            catch { }
        }

        static int Lanzar(string[] args)
        {
            reloj.Start();
            bool prueba = Array.IndexOf(args, "--inicio-prueba") >= 0;
            bool tras = Array.IndexOf(args, "--tras-suspension") >= 0;
            bool appPrueba = false;
            foreach (string a in args) if (a.StartsWith("--prueba-app=")) appPrueba = true;
            // (2.2.22) El usuario: "con el modo steam big activo ... haz que solo se abra el big picture". Con "Steam Big Picture al iniciar"
            // puesto, el inicio de Windows es solo Big Picture (SteamBigPicture.cs; la app se abre desde Steam). Al despertar (tras) si
            if (!tras && !prueba && !appPrueba && SteamBp.Puesto)
            {
                try
                {
                    logInicio = Path.Combine(Paths.Datos, @"logs\inicio.log");
                    LogI("===== Inicio de sesion con Steam Big Picture al iniciar: la app no se abre (solo Big Picture) =====");
                }
                catch { }
                return 0;
            }
            Application.EnableVisualStyles();
            List<Telon> telones = null;
            long negro = -1;
            // 21-11 (1.2.1): tras la espera o la suspension, el telon LO PRIMERO (antes esperaba aqui a que la app de antes soltara el mutex,
            // con la pantalla ya encendida y nada delante: se veia el escritorio). La espera tiene su cubierta negra puesta hasta que esto
            // avisa (ConsoleEnhancer_TelonArriba); el telon, en todas las pantallas y sin cursor
            if (tras)
            {
                telones = PonerTelones(prueba);
                negro = reloj.ElapsedMilliseconds;
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting(CeEspera.EventoTelon, out ev)) { ev.Set(); ev.Dispose(); }
            }
            // 1.0.14: al despertar de la suspension, la app que suspendio el PC aun tiene el mutex unos instantes: esperar a que lo suelte
            if (tras && !appPrueba)
                for (int i = 0; i < 100; i++)
                {
                    Mutex w;
                    if (!Mutex.TryOpenExisting("Local\\ConsoleEnhancer_SingleInstance", out w)) break;
                    w.Dispose();
                    Thread.Sleep(100);
                }
            // Ya abierta (o arrancando): nada
            Mutex o;
            if (!appPrueba && Mutex.TryOpenExisting("Local\\ConsoleEnhancer_SingleInstance", out o))
            {
                o.Dispose();
                if (telones != null) foreach (Telon tl in telones) tl.Close();
                return 0;
            }

            // El negro lo primero (antes de leer nada del disco)
            if (telones == null) { telones = PonerTelones(prueba); negro = reloj.ElapsedMilliseconds; }
            Telon telon = telones[0];

            logInicio = Path.Combine(Paths.Datos, @"logs\inicio.log");
            try { FileInfo f = new FileInfo(logInicio); if (f.Exists && f.Length > 256 * 1024) f.Delete(); } catch { }
            LogI("===== Abriendo ConsoleEnhancer al iniciar sesion =====" + (tras ? " (al despertar)" : "") + (prueba ? " (prueba: el telon fuera de la pantalla)" : ""));
            LogI("Negro en pantalla (" + negro + " ms" + (telones.Count > 1 ? ", " + telones.Count + " pantallas" : "") + ", sin cursor)");
            if (tras) CeBarra.Adoptar("--inicio al despertar (pid " + Process.GetCurrentProcess().Id + ")"); // (1.2.1: la barra sigue oculta hasta la imagen)

            StringBuilder resto = new StringBuilder();
            foreach (string a in args)
            {
                if (a == "--inicio" || a == "--inicio-prueba" || a == "--tras-suspension") continue;
                if (resto.Length > 0) resto.Append(' ');
                resto.Append(a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a);
            }
            Process p;
            try
            {
                p = CeCubierta.Lanzar(Exe, resto.ToString(), false); // (1.2.1: sin el cursor de "iniciando" encima del telon)
                if (p == null) throw new InvalidOperationException("la app no ha arrancado");
                try { AllowSetForegroundWindow(p.Id); } catch { }
                try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
                LogI("Lanzada la app (pid " + p.Id + (resto.Length > 0 ? ", " + resto : "") + ", " + reloj.ElapsedMilliseconds + " ms)");
            }
            catch (Exception ex)
            {
                LogI("Error al abrir la app: " + ex.Message);
                foreach (Telon tl in telones) tl.Close();
                return 2;
            }

            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 50;
            DateTime fin = DateTime.UtcNow.AddSeconds(30);
            DateTime grande = DateTime.MinValue, otra = DateTime.MinValue;
            bool reocultar = tras && CeBarra.Oculta;
            t.Tick += delegate
            {
                // (1.2.1) el Explorador vuelve a mostrar la barra sola cuando se va la ventana a pantalla completa de delante (medido: 0,11 s
                // despues): la de la espera se cierra al ver este telon, que no coge el primer plano -> otra vez oculta mientras esta
                if (reocultar) try { CeBarra.Reocultar(); } catch { }
                string porque = null;
                int v = 0;
                try { p.Refresh(); if (p.HasExited) porque = "la app se ha cerrado (codigo " + p.ExitCode + ")"; else v = Ventanas(p.Id); }
                catch (Exception ex) { porque = "error mirando la app: " + ex.Message; }
                if (porque == null)
                {
                    // (1.2.1: Ventanas ya solo cuenta la pantalla de carga casi opaca; 200 ms asi y fuera el negro)
                    if (v == 2) { if (grande == DateTime.MinValue) grande = DateTime.UtcNow; else if ((DateTime.UtcNow - grande).TotalMilliseconds >= 200) porque = "pantalla de carga vista"; }
                    else grande = DateTime.MinValue;
                    if (v == 1) { if (otra == DateTime.MinValue) otra = DateTime.UtcNow; else if ((DateTime.UtcNow - otra).TotalMilliseconds >= 400) porque = "ventana de la app (asistente o aviso)"; }
                    else otra = DateTime.MinValue;
                    if (porque == null && DateTime.UtcNow > fin) porque = "30 s sin ver la app";
                }
                if (porque == null) return;
                t.Stop();
                LogI("Quitado el negro: " + porque + " (" + reloj.ElapsedMilliseconds + " ms)");
                for (int i = telones.Count - 1; i >= 0; i--) telones[i].Close();
            };
            t.Start();
            Application.Run(telon);

            // Prioridad de vuelta a normal cuando ya ha arrancado del todo
            Thread.Sleep(5000);
            try
            {
                p.Refresh();
                if (!p.HasExited && p.PriorityClass == ProcessPriorityClass.AboveNormal) p.PriorityClass = ProcessPriorityClass.Normal;
            }
            catch { }
            return 0;
        }

        // (1.2.1) Uno por pantalla (el de la principal el primero); en la prueba, uno fuera de la pantalla
        internal static List<Telon> PonerTelones(bool prueba)
        {
            List<Telon> l = new List<Telon>();
            l.Add(new Telon(prueba, Screen.PrimaryScreen.Bounds));
            if (!prueba) foreach (Screen sc in Screen.AllScreens) if (!sc.Primary) l.Add(new Telon(false, sc.Bounds));
            foreach (Telon tl in l) { tl.Show(); tl.Refresh(); }
            // (sin cursor ya: hasta Application.Run este hilo no atiende los WM_SETCURSOR y se veia un instante el cursor de "ocupado")
            if (!prueba) { SetCursor(IntPtr.Zero); Application.DoEvents(); }
            return l;
        }

        internal sealed class Telon : Form
        {
            readonly bool prueba;
            public Telon(bool prueba, Rectangle s)
            {
                this.prueba = prueba;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = prueba ? new Rectangle(-12000, -12000, s.Width / 4, s.Height / 4) : s;
                BackColor = Color.Black;
                TopMost = !prueba;
                ShowInTaskbar = false;
                Text = "ConsoleEnhancer";
            }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                if (!prueba) Cursor.Hide();
            }
            // (1.2.1) sin cursor tambien sin moverlo (Cursor.Hide solo vale para las ventanas de este hilo cuando llega un WM_SETCURSOR)
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0020 && !prueba) { SetCursor(IntPtr.Zero); m.Result = (IntPtr)1; return; }
                base.WndProc(ref m);
            }
            // Sin quitarle el foco a nadie: la app se pone delante sola
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                    return cp;
                }
            }
        }

        // 0 = nada que ver, 1 = una ventana normal de la app en la pantalla (asistente, aviso), 2 = una que la ocupa (la pantalla de carga)
        static int Ventanas(int pid)
        {
            Rectangle pant = Screen.PrimaryScreen.Bounds;
            long area = (long)pant.Width * pant.Height;
            int r = 0;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint wp;
                GetWindowThreadProcessId(h, out wp);
                if (wp != (uint)pid || !IsWindowVisible(h)) return true;
                RECT rc;
                if (!GetWindowRect(h, out rc)) return true;
                Rectangle w = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                Rectangle en = Rectangle.Intersect(w, pant);
                if ((long)en.Width * en.Height >= area * 8 / 10)
                {
                    // 21-11 (1.2.1): la pantalla de carga entra con un fundido desde transparente (Opacity 0) y su primer dibujo a 4K tarda:
                    // "visible" no es "a la vista". Medido en una prueba: el telon quitado con ella aun transparente -> el escritorio y el
                    // cursor ~0,3 s. Solo cuenta casi opaca (WS_EX_LAYERED con alfa >= 240)
                    uint key, fl; byte alfa;
                    if ((GetWindowLong(h, -20) & 0x80000) != 0 && GetLayeredWindowAttributes(h, out key, out alfa, out fl) && (fl & 2) != 0 && alfa < 240) return true;
                    r = 2; return false;
                }
                if (en.Width >= 200 && en.Height >= 120) r = 1;
                return true;
            }, IntPtr.Zero);
            return r;
        }

        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    }

    // ------------------------------------------------------------------ el aviso antes de apagar el PC
    // Pantalla entera, oscura como los avisos de la app: "La consola se ha apagado" y la cuenta atras. Cancela cualquier cosa que haga
    // el usuario: un boton del mando (PadHub: XInput, HID, winmm), una tecla o el raton (GetLastInputInfo: vale aunque la ventana no
    // tenga el foco). Los primeros 600 ms no cuentan (lo que aun estuviera pulsado al apagar la consola)
    sealed class AvisoApagado : Form
    {
        readonly int total;
        readonly bool simulado;
        readonly Stopwatch reloj = new Stopwatch();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        bool apagar, cancelado;
        string porque = "";
        uint ultimaEntrada;
        uint botonesAntes;
        bool mandos;
        double vistaS = -1;   // (solo la vista previa: los segundos que se dibujan)

        public static bool Mostrar(int segundos, bool simulado, bool fuera, out string porque)
        {
            porque = "";
            try
            {
                Application.EnableVisualStyles();
                using (AvisoApagado a = new AvisoApagado(segundos, simulado))
                {
                    if (fuera) { a.Bounds = new Rectangle(-12000, -12000, 1280, 720); a.TopMost = false; }
                    Application.Run(a);
                    porque = a.porque;
                    return a.apagar;
                }
            }
            catch (Exception ex)
            {
                // Sin aviso que enseñar no se apaga a ciegas
                Log.Error("Aviso de apagado", ex);
                porque = "error del aviso";
                return false;
            }
        }

        AvisoApagado(int segundos, bool simulado)
        {
            total = Math.Max(1, segundos);
            this.simulado = simulado;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            BackColor = PrismaUi.PanelBottom;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Text = PrismaUi.AppName;
            DoubleBuffered = true;
            try { Icon = PrismaUi.FormIcon; } catch { }
            // 1.0.13: sin KeyDown/MouseDown del formulario (tambien saltan con lo inyectado): lo miran los ganchos de abajo
            timer.Interval = 50;
            timer.Tick += delegate { Paso(); };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ultimaEntrada = UltimaEntrada();
            PonerGanchos();
            try { PadHub.Shared.Start(); PadSnapshot s; PadHub.Shared.Poll(out s); botonesAntes = s.Buttons; mandos = true; }
            catch (Exception ex) { Log.Error("Aviso de apagado: mandos", ex); }
            reloj.Start();
            timer.Start();
            try { Activate(); } catch { }
        }

        // 21-11 (1.2.1): sin cursor encima del aviso (con la consola apagada no se ve nada de Windows; moverlo sigue cancelando: lo ve el
        // gancho del raton)
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0020) { SetCursor(IntPtr.Zero); m.Result = (IntPtr)1; return; } // WM_SETCURSOR
            base.WndProc(ref m);
        }
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);

        void Paso()
        {
            if (cancelado)
            {
                if (reloj.ElapsedMilliseconds >= 1500) Close();
                return;
            }
            double t = reloj.Elapsed.TotalSeconds;
            if (!ganchos)
            {
                // (sin ganchos: como antes, GetLastInputInfo, que tambien cuenta lo inyectado)
                uint e = UltimaEntrada();
                if (t < 0.6) ultimaEntrada = e;
                else if (e != ultimaEntrada) { Cancelar("teclado o raton"); return; }
            }
            if (mandos)
            {
                try
                {
                    PadSnapshot s;
                    PadHub.Shared.Poll(out s);
                    uint nuevos = s.Buttons & ~botonesAntes;
                    botonesAntes = s.Buttons;
                    if (t >= 0.6 && nuevos != 0) { Cancelar("mando"); return; }
                }
                catch { mandos = false; }
            }
            if (t >= total)
            {
                apagar = true;
                porque = "cuenta atras terminada" + (simulado ? " (prueba)" : "");
                timer.Stop();
                Close();
                return;
            }
            Invalidate();
        }

        // 21-11 (1.0.13): con GetLastInputInfo el aviso se cancelaba solo a los 2 s sin tocar nada: cuenta tambien la entrada inyectada
        // (Joyxoff, mapeadores del mando, Steam Input, la propia app). Ahora ganchos de bajo nivel: solo una tecla o un clic de verdad
        // (sin LLKHF_INJECTED / LLMHF_INJECTED) o mover el raton de verdad mas de MoverPx desde donde estaba
        const int MoverPx = 40;
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        HookProc kbdProc, mouseProc;
        IntPtr hKbd, hMouse;
        bool ganchos;
        bool hayRaton;
        Point ratonInicio;
        int inyectadas;

        void PonerGanchos()
        {
            try
            {
                kbdProc = TeclaLL;
                mouseProc = RatonLL;
                IntPtr mod = GetModuleHandle(null);
                hKbd = SetWindowsHookEx(13, kbdProc, mod, 0);   // WH_KEYBOARD_LL
                hMouse = SetWindowsHookEx(14, mouseProc, mod, 0); // WH_MOUSE_LL
                ganchos = hKbd != IntPtr.Zero && hMouse != IntPtr.Zero;
                if (!ganchos) { QuitarGanchos(); Log.Write("Aviso de apagado: sin ganchos de teclado/raton (se mira GetLastInputInfo)"); }
            }
            catch (Exception ex) { ganchos = false; Log.Error("Aviso de apagado: ganchos", ex); }
        }

        void QuitarGanchos()
        {
            if (hKbd != IntPtr.Zero) { UnhookWindowsHookEx(hKbd); hKbd = IntPtr.Zero; }
            if (hMouse != IntPtr.Zero) { UnhookWindowsHookEx(hMouse); hMouse = IntPtr.Zero; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            QuitarGanchos();
            if (inyectadas > 0) Log.Write("Aviso de apagado: " + inyectadas + " entradas inyectadas (de otro programa) no cuentan para cancelar");
            base.OnFormClosed(e);
        }

        bool Cuenta { get { return !cancelado && !apagar && reloj.Elapsed.TotalSeconds >= 0.6; } }

        IntPtr TeclaLL(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = (int)wParam;
                if (msg == 0x100 || msg == 0x104) // WM_KEYDOWN, WM_SYSKEYDOWN
                {
                    int flags = Marshal.ReadInt32(lParam, 8);
                    if ((flags & 0x10) != 0) inyectadas++;             // LLKHF_INJECTED
                    else if (Cuenta) Cancelar("tecla");
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        IntPtr RatonLL(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                int msg = (int)wParam;
                int x = Marshal.ReadInt32(lParam, 0), y = Marshal.ReadInt32(lParam, 4);
                int flags = Marshal.ReadInt32(lParam, 12);
                bool iny = (flags & 0x01) != 0;                          // LLMHF_INJECTED
                if (iny) { if (msg != 0x200) inyectadas++; }
                else if (msg == 0x200)                                   // WM_MOUSEMOVE
                {
                    if (!hayRaton || !Cuenta) { ratonInicio = new Point(x, y); hayRaton = true; }
                    else if (Math.Abs(x - ratonInicio.X) + Math.Abs(y - ratonInicio.Y) > MoverPx) Cancelar("raton movido");
                }
                else if (msg == 0x201 || msg == 0x204 || msg == 0x207 || msg == 0x20B || msg == 0x20A) { if (Cuenta) Cancelar("clic"); }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

        void Cancelar(string como)
        {
            if (cancelado || apagar || vistaS >= 0) return;
            cancelado = true;
            porque = como;
            reloj.Restart();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Dibujar(e.Graphics, ClientRectangle, vistaS >= 0 ? vistaS : reloj.Elapsed.TotalSeconds);
        }

        void Dibujar(Graphics g, Rectangle r, double t)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (LinearGradientBrush bg = new LinearGradientBrush(r, PrismaUi.PanelTop, PrismaUi.PanelBottom, 90f)) g.FillRectangle(bg, r);
            float u = r.Height / 1080f;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            int quedan = Math.Max(0, (int)Math.Ceiling(total - t));
            string modo = CeSuspension.Modo;
            string titulo = cancelado ? Idioma.T(modo == "apagar" ? "Apagado del PC cancelado" : "Suspensión del PC cancelada") : Idioma.T("La consola se ha apagado");
            string grande = cancelado ? "" : quedan.ToString();
            string linea = cancelado ? Idioma.T("El PC sigue encendido. Puedes volver a abrir ConsoleEnhancer cuando quieras.")
                                     : Idioma.T(modo == "espera" ? "El PC se quedará en espera en unos segundos (la consola, un mando o una tecla lo vuelven a encender)"
                                                        : modo == "suspender" ? "El PC se suspenderá en unos segundos (un mando o una tecla lo vuelven a encender)" : "El PC se apagará en unos segundos") + (simulado ? " (" + Idioma.T("prueba: no se apaga") + ")" : "");
            string ayuda = cancelado ? "" : Idioma.T("Pulsa cualquier botón del mando o una tecla, o mueve el ratón, para cancelar");
            using (StringFormat c = new StringFormat())
            using (Font ft = PrismaUi.TitleFont(54 * u))
            using (Font fn = PrismaUi.TitleFont(150 * u))
            using (Font fb = PrismaUi.BodyFont(30 * u))
            using (SolidBrush bt = new SolidBrush(PrismaUi.TitleColor))
            using (SolidBrush bd = new SolidBrush(PrismaUi.DetailColor))
            using (SolidBrush ba = new SolidBrush(cancelado ? PrismaUi.Accent : PrismaUi.Warn))
            {
                c.Alignment = StringAlignment.Center;
                c.LineAlignment = StringAlignment.Center;
                g.DrawString(titulo, ft, bt, new RectangleF(r.X, cy - 300 * u, r.Width, 90 * u), c);
                if (grande.Length > 0) g.DrawString(grande, fn, ba, new RectangleF(r.X, cy - 190 * u, r.Width, 220 * u), c);
                g.DrawString(linea, fb, bt, new RectangleF(r.X + 60 * u, cy + 50 * u, r.Width - 120 * u, 60 * u), c);
                if (ayuda.Length > 0) g.DrawString(ayuda, fb, bd, new RectangleF(r.X + 60 * u, cy + 120 * u, r.Width - 120 * u, 60 * u), c);
            }
            if (!cancelado)
            {
                // lo que queda: una barra que se vacia hacia el centro
                RectangleF pista = new RectangleF(cx - 420 * u, cy + 220 * u, 840 * u, 6 * u);
                float queda = (float)Math.Max(0, Math.Min(1, 1 - t / total));
                using (GraphicsPath tp = PrismaUi.RoundRect(pista, pista.Height / 2))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(34, 255, 255, 255))) g.FillPath(tb, tp);
                RectangleF lleno = new RectangleF(cx - pista.Width * queda / 2, pista.Y, pista.Width * queda, pista.Height);
                if (lleno.Width >= pista.Height)
                    using (GraphicsPath lp = PrismaUi.RoundRect(lleno, pista.Height / 2))
                    using (SolidBrush lb = new SolidBrush(PrismaUi.Warn)) g.FillPath(lb, lp);
            }
        }

        // --ui-preview=apagado;<carpeta>: la cuenta atras al empezar, a 3 s del final y cancelada, en es y en
        public static void Preview(string carpeta)
        {
            Directory.CreateDirectory(carpeta);
            foreach (string lang in new[] { "es", "en" })
            {
                Idioma.Poner(lang);
                foreach (int caso in new[] { 0, 1, 2 })
                    using (AvisoApagado a = new AvisoApagado(15, caso == 1))
                    using (Bitmap b = new Bitmap(1920, 1080))
                    {
                        a.vistaS = caso == 0 ? 0.2 : 12.4;
                        a.cancelado = caso == 2;
                        using (Graphics g = Graphics.FromImage(b)) a.Dibujar(g, new Rectangle(0, 0, 1920, 1080), a.vistaS);
                        b.Save(Path.Combine(carpeta, "apagado_" + lang + "_" + (caso == 0 ? "inicio" : caso == 1 ? "final_prueba" : "cancelado") + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        static uint UltimaEntrada()
        {
            LASTINPUTINFO i = new LASTINPUTINFO();
            i.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            return GetLastInputInfo(ref i) ? i.dwTime : 0;
        }
    }

    // ------------------------------------------------------------------ menu de la bandeja
    partial class TrayApp
    {
        ToolStripMenuItem ceInicioItem, ceApagarItem, ceEscritorioItem, ceSuspenderItem;

        // (una linea en el constructor del menu, tras "Asistente de configuracion")
        void MenuCe(ContextMenuStrip menu)
        {
            ceInicioItem = new ToolStripMenuItem(Idioma.T("Iniciar con Windows"), null, delegate { CambiarInicio(); });
            ceEscritorioItem = new ToolStripMenuItem(Idioma.T("Escritorio negro con la app abierta"), null, delegate { CambiarEscritorio(); });
            ceApagarItem = new ToolStripMenuItem(Idioma.T("Apagar el PC al apagar la consola"), null, delegate { CambiarApagar(); });
            menu.Items.Add(ceInicioItem);
            menu.Items.Add(ceEscritorioItem);
            menu.Items.Add(ceApagarItem);
            // 1.0.14: suspender en vez de apagar; un mando o un teclado lo encienden y vuelve la app (src\Suspension.cs)
            ceSuspenderItem = new ToolStripMenuItem(Idioma.T("Al apagar la consola, el PC"));
            ToolStripMenuItem mEsp = new ToolStripMenuItem(Idioma.T("En espera (la consola, un mando o una tecla lo encienden)"), null, delegate { CambiarModo("espera"); });
            ToolStripMenuItem mSus = new ToolStripMenuItem(Idioma.T("Suspendido (solo un teclado lo enciende; gasta casi nada)"), null, delegate { CambiarModo("suspender"); });
            ToolStripMenuItem mApa = new ToolStripMenuItem(Idioma.T("Apagado"), null, delegate { CambiarModo("apagar"); });   // (2.2.44: vuelve)
            ToolStripMenuItem mQue = new ToolStripMenuItem(Deteccion.Tx.T("¿Cómo funciona cada uno y cuánto gasta?", "How does each one work and how much power?"), null, delegate
            {
                MessageBox.Show(CeEspera.Explicacion(), PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            ceSuspenderItem.DropDownItems.Add(mEsp); ceSuspenderItem.DropDownItems.Add(mSus); ceSuspenderItem.DropDownItems.Add(mApa);
            ceSuspenderItem.DropDownItems.Add(new ToolStripSeparator()); ceSuspenderItem.DropDownItems.Add(mQue);
            menu.Items.Add(ceSuspenderItem);
            MethodInvoker marcar = delegate
            {
                mEsp.Checked = cfg.ShutdownMode == "espera"; mSus.Checked = cfg.ShutdownMode == "suspender"; mApa.Checked = cfg.ShutdownMode == "apagar";
                ceSuspenderItem.Enabled = cfg.ShutdownPc;
            };
            marcar();
            menu.Opening += delegate { marcar(); };
            ceApagarItem.Checked = cfg.ShutdownPc;
            ceEscritorioItem.Checked = cfg.BlackDesktop;
            menu.Opening += delegate { ceApagarItem.Checked = cfg.ShutdownPc; ceEscritorioItem.Checked = cfg.BlackDesktop; MirarInicio(); };
            MirarInicio();
            MenuDefender(menu); // (1.2.08: src\Lanzador\DefenderAviso.cs)
            MenuUsoYDesinstalar(menu); // (1.1.1: como una consola / como un PC normal, y desinstalar; src\Lanzador\Desinstalar.cs)
            MenuCeImagen(menu); // (20-11: Imagen > RTX HDR, Auto HDR, VRR, botones, escalas; src\ImagenCe.cs)
        }

        // 19-11 (ESCRITORIO de Prisma): el escritorio de Windows negro mientras la app esta abierta (con el telon del arranque no se ve Windows
        // al encender); el normal al cerrarla a mano. Se aplica ya
        void CambiarEscritorio()
        {
            bool on = !cfg.BlackDesktop;
            cfg.BlackDesktop = on;
            ceEscritorioItem.Checked = on;
            Ce.IniPoner("escritorio_negro", on ? "1" : "0");
            Log.Write("Escritorio negro con la app abierta " + (on ? "activado" : "desactivado") + " desde la bandeja");
            ThreadPool.QueueUserWorkItem(delegate { try { Escritorio.Cambiar(on); } catch (Exception ex) { Log.Error("Escritorio", ex); } });
        }

        void MirarInicio()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string exe;
                string modo = CeInicio.Estado(out exe);
                bool mio = modo != null && CeInicio.EsEsteExe(exe);
                try { ui.BeginInvoke((MethodInvoker)delegate { ceInicioItem.Checked = mio; }); } catch { }
            });
        }

        void CambiarInicio()
        {
            bool on = !ceInicioItem.Checked;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string det;
                bool ok = CeInicio.Poner(on, out det);
                Log.Write("Iniciar con Windows " + (on ? "activado" : "desactivado") + " desde la bandeja: " + det);
                if (ok) Ce.IniPoner("iniciar_con_windows", on ? "1" : "0");
                cfg.StartWithWindows = on ? 1 : 0;
                MirarInicio();
                if (!ok)
                    try
                    {
                        ui.BeginInvoke((MethodInvoker)delegate
                        {
                            MessageBox.Show(Idioma.T("No se pudo cambiar el inicio con Windows:") + "\n" + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                    }
                    catch { }
            });
        }

        void CambiarApagar()
        {
            bool on = !cfg.ShutdownPc;
            if (on)
            {
                int s = cfg.ShutdownWarnSecs;
                string txt = Idioma.T(cfg.ShutdownMode == "espera" ? "Al apagar la consola, ConsoleEnhancer se cerrará y dejará el PC en espera; al encender la consola, un mando o una tecla vuelve a abrirse." :
                                       cfg.ShutdownMode == "suspender" ? "Al apagar la consola, ConsoleEnhancer se cerrará y suspenderá el PC; un mando o una tecla lo encienden y vuelve a abrirse." : "Al apagar la consola, ConsoleEnhancer se cerrará y apagará el PC.") + "\n\n" +
                             (s > 0 ? string.Format(Idioma.T("Antes sale un aviso de {0} s: cualquier botón del mando, tecla o el ratón lo cancela."), s)
                                    : Idioma.T("Sin aviso (apagar_pc_aviso_s=0): se apaga en cuanto se cierra.")) + "\n" +
                             Idioma.T("Cerrar la app a mano (Salir, Alt+F4) no apaga el PC. Guarda lo que tengas abierto en el PC: el apagado cierra los programas.") + "\n\n" +
                             Idioma.T("¿Activarlo?");
                if (MessageBox.Show(txt, PrismaUi.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            }
            cfg.ShutdownPc = on;
            ceApagarItem.Checked = on;
            Ce.IniPoner("apagar_pc", on ? "1" : "0");
            Log.Write("Apagar el PC al apagar la consola " + (on ? "activado" : "desactivado") + " desde la bandeja");
            if (on && cfg.ShutdownMode == "suspender") ThreadPool.QueueUserWorkItem(delegate { CeSuspension.PedirArmar(false); });
        }

        // 1.0.14: abierta al salir de la espera (--desde-espera): si la consola no se ve en espera_volver_sin_consola_s, se cierra como
        // con la consola apagada (el aviso que se cancela y otra vez la espera)
        System.Threading.Timer esperaReloj;
        void VolverAEsperaSinConsola()
        {
            BarraAlVolverLaImagen(); // (1.2.1)
            if (!CeEspera.DesdeEspera || !cfg.ShutdownPc || cfg.ShutdownMode == "apagar" || CeEspera.VolverSinConsolaS <= 0) return;
            int s = CeEspera.VolverSinConsolaS;
            Log.Write("Abierta desde la espera: si en " + s + " s no se ve la consola, vuelve a la espera");
            esperaReloj = new System.Threading.Timer(delegate
            {
                try
                {
                    if (consoleSeen || userExit || PowerOffClock != null) { esperaReloj.Dispose(); return; }
                    if (mpv == null) return; // (aun abriendo la imagen: en 10 s otra vez)
                    esperaReloj.Dispose();
                    Log.Write("Abierta desde la espera y la consola sigue apagada tras " + s + " s: otra vez en espera");
                    PowerOffNow("sin-consola-tras-espera", null);
                }
                catch (Exception ex) { Log.Error("Volver a la espera", ex); }
            }, null, s * 1000, 10000);
        }

        // 21-11 (1.2.1): abierta desde la espera con la barra de tareas oculta (src\Lanzador\EsperaCubierta.cs): vuelve cuando la imagen de
        // la consola esta delante (vista por mpv / el motor y sin la pantalla de carga ni el telon de la app), 1 s seguido. Sin la consola
        // (despierta con una tecla), sigue oculta: al cerrar la app se muestra (Main, CeEspera.AlCerrarApp) y si vuelve a la espera, sigue
        System.Windows.Forms.Timer barraReloj;
        void BarraAlVolverLaImagen()
        {
            if (!CeBarra.Oculta) return;
            int seguidas = 0;
            barraReloj = new System.Windows.Forms.Timer();
            barraReloj.Interval = 250;
            barraReloj.Tick += delegate
            {
                try
                {
                    if (!CeBarra.Oculta || userExit || PowerOffClock != null) { barraReloj.Stop(); return; }
                    CeBarra.Reocultar(); // (el Explorador la vuelve a mostrar sola si cambia la ventana a pantalla completa de delante)
                    bool delante = consoleSeen && splash == null && curtain == null;
                    seguidas = delante ? seguidas + 1 : 0;
                    if (seguidas < 4) return;
                    barraReloj.Stop();
                    CeBarra.Mostrar("la imagen de la consola ya esta delante");
                }
                catch (Exception ex) { Log.Error("Barra de tareas al volver la imagen", ex); }
            };
            barraReloj.Start();
        }

        // 1.0.14: apagar_pc_modo=espera|suspender|apagar. Con suspender se arman los mandos y teclados (UAC). Antes, lo que hace y gasta
        void CambiarModo(string modo)
        {
            if (modo != cfg.ShutdownMode &&
                MessageBox.Show(CeEspera.Explicacion() + "\n\n" + Deteccion.Tx.T("¿Usar «", "Use \"") + CeEspera.Nombre(modo) + Deteccion.Tx.T("»?", "\"?"),
                                PrismaUi.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            cfg.ShutdownMode = modo;
            CeSuspension.Modo = modo;
            Ce.IniPoner("apagar_pc_modo", modo);
            Log.Write("Al apagar la consola: apagar_pc_modo=" + modo + " (desde la bandeja)");
            if (modo == "suspender") ThreadPool.QueueUserWorkItem(delegate { CeSuspension.PedirArmar(true); });
        }
    }

    // ------------------------------------------------------------------ leer y cambiar una clave del ini
    static partial class Ce
    {
        // El valor que vale de una clave (la ultima linea); null si no esta
        public static string IniLeer(string key)
        {
            string r = null;
            try
            {
                string[] todas = Guardado.LeerLineas(Paths.IniFile, null);   // (1.3.13: con reintentos y, vacio o cortado, su .copia; Guardado.cs)
                if (todas == null) return null;
                foreach (string raw in todas)
                {
                    string l = raw.Trim();
                    if (l.Length == 0 || l[0] == '#' || l[0] == ';') continue;
                    int i = l.IndexOf('=');
                    if (i > 0 && l.Substring(0, i).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) r = l.Substring(i + 1).Trim();
                }
            }
            catch { }
            return r;
        }

        // Cambia la ultima linea de la clave (la que vale) o la pone al final; el resto del ini igual
        public static void IniPoner(string key, string val)
        {
            try
            {
                lock (typeof(Ce))
                {
                    // (1.3.13, Guardado.cs) antes: sin poder leerlo (o vacio de un corte) se escribia un ini con SOLO esta clave encima
                    Guardado.Recuperar(Paths.IniFile);
                    string[] todas = Guardado.LeerLineas(Paths.IniFile, null);
                    if (todas == null && Guardado.Ocupado(Paths.IniFile)) { Log.Write("Ini: no se puede leer " + Paths.IniFile + ": " + key + " no se guarda (para no dejarlo solo con esa clave)"); return; }
                    List<string> ls = todas != null ? new List<string>(todas) : new List<string>();
                    while (ls.Count > 0 && ls[ls.Count - 1].Length == 0) ls.RemoveAt(ls.Count - 1);   // (el ultimo salto de linea leido como linea vacia)
                    int last = -1;
                    for (int n = 0; n < ls.Count; n++)
                    {
                        string l = ls[n].Trim();
                        if (l.Length == 0 || l[0] == '#' || l[0] == ';') continue;
                        int i = l.IndexOf('=');
                        if (i > 0 && l.Substring(0, i).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) last = n;
                    }
                    if (last >= 0) ls[last] = key + "=" + val; else ls.Add(key + "=" + val);
                    Guardado.Escribir(Paths.IniFile, string.Join("\r\n", ls.ToArray()) + "\r\n", new UTF8Encoding(false), true);   // (1.3.13: entero o nada)
                }
            }
            catch (Exception ex) { Log.Error("Guardando " + key + " en " + Paths.IniFile, ex); }
        }
    }
}
