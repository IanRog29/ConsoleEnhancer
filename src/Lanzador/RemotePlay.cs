// RemotePlay.cs - (06-12-2026, 2.2.40, REMOTEPLAY) Modo Remote Play: la imagen de la PS5 o la Xbox por la ventana de su app de Remote Play
// en vez de por la capturadora. El usuario: "un modo de remoteplay como hace veyra, con las mismas funciones que la ps5 y xbox en el modo
// de capturadora". Eligio (06-12) coger la ventana de la app oficial: el motor la captura (src\Motor\Engine\WindowSource.cs,
// fuente=ventana) y todo lo de despues es lo mismo que con la capturadora (reescalado, generacion, deteccion de juego y HOME, perfiles).
// La app de Remote Play lleva el mando y el sonido; ConsoleEnhancer no habla el protocolo de Remote Play ni ve la cuenta. C# 5.
//  - remoteplay=no | ps5 | xbox (panel de ajustes, «Fuente de imagen»). Con ps5 / xbox: consola fija (ps5 / xboxseries), sin el sonido
//    de la capturadora, motor encima (topmost=1) y sin dar la consola por apagada por la imagen (power=0).
//  - Las ventanas: PS5 = PS Remote Play (RemotePlay.exe) o chiaki-ng; Xbox = la app de Xbox (XboxPcApp.exe) o xbox.com en Edge.
//    remoteplay_ventana=<lista> las cambia (proceso sin .exe o titulo:<texto>, separadas por ;).
//  - Al abrir el motor, si no hay ninguna de esas ventanas, se abre la app: PS Remote Play o chiaki-ng si estan instalados; en Xbox,
//    xbox.com/play en una ventana de Edge propia (perfil aparte, sin pausar el video cuando la tapa el motor).
// Remote Play siempre va con mas retraso que la capturadora (la consola codifica y manda la imagen por la red).
// (2.2.43, RPINTEGRADO) "veyra no incluye el remote integrado en su app?" -> "dale": remoteplay=ps5 es ahora el Remote Play INTEGRADO de la
// PS5 (sin otra app): CePuentePs5.exe (libchiaki) abre la sesion con imagen (1080p / 60, H.264) y sonido, el motor coge la imagen de su
// memoria compartida (fuente=puente, src\Motor\Engine\PuenteSource.cs) y el puente reproduce el sonido y manda el mando (PuentePs5.cs).
// Se empareja una vez desde el panel (IP, ID de cuenta de PSN y el PIN de la PS5). remoteplay=ps5app = la ventana de PS Remote Play /
// chiaki-ng como en la 2.2.40.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    static class RemotePlay
    {
        static volatile string modo = "";
        public static volatile string VentanaIni = "";
        public static string Modo { get { return modo; } }
        public static bool On { get { return modo.Length > 0; } }
        public static bool Integrado { get { return modo == "ps5"; } }   // (2.2.43: el Remote Play de la PS5 dentro de la app)
        public static int VolumenPct() { return Math.Min(100, VolumenConsola.Pct); }   // (el puente: 0-100)
        // (2.2.42) el tamaño del stream (PS Remote Play y Xbox: 1080p como mucho): la ventana de la app se pone a esto y la app lo trata
        // como el tamaño de la captura (Config.VideoSize). remoteplay_tam=1280x720 si la conexion solo da 720p
        public static volatile string Tam = "1920x1080";

        public const string Ps5Ventanas = "RemotePlay;chiaki;chiaki-ng";
        public const string XboxVentanas = "XboxPcApp;titulo:xbox";

        public static string Normaliza(string val)
        {
            string v = (val ?? "").Trim().ToLowerInvariant();
            return v == "ps5" || v == "playstation" ? "ps5" : v == "ps5app" ? "ps5app" : v == "xbox" || v == "xboxseries" ? "xbox" : "";
        }

        public static void Poner(string val)
        {
            string antes = modo;
            modo = Normaliza(val);
            if (modo == antes) return;
            if (modo.Length > 0) Consolas.Configurar(modo == "xbox" ? "xboxseries" : "ps5");
            else Consolas.Configurar(Ce.IniLeer("consola") ?? "auto");
            if (antes == "ps5" && modo != "ps5") { try { PuentePs5.Detener(); } catch { } }
            Log.Write("Remote Play: " + (modo == "ps5" ? "ps5 integrado (CePuentePs5: imagen, sonido y mando)" : modo.Length > 0 ? modo + " (la imagen por la ventana de su app, no por la capturadora)" : "no (capturadora)"));
        }

        public static string Ventanas
        {
            get
            {
                if (VentanaIni.Length > 0) return VentanaIni;
                return modo == "ps5app" ? Ps5Ventanas : modo == "xbox" ? XboxVentanas : "";
            }
        }

        public static void ArgsMotor(List<string> a)
        {
            if (!On) return;
            if (Integrado)
            {
                a.Add("fuente=puente");   // (2.2.43: la imagen del puente, PuenteSource.cs)
                a.Add("power=0");
                try { if (!PuentePs5.Corriendo) PuentePs5.Iniciar(); } catch (Exception ex) { Log.Error("Remote Play integrado: arrancando el puente", ex); }
                return;
            }
            a.Add("fuente=ventana");
            a.Add("ventana=" + Ventanas);
            a.Add("ventana_tam=" + Tam);   // (2.2.42: la ventana a los pixeles del stream, sin que la app lo agrande)
            a.Add("topmost=1");   // (la app de Remote Play tiene el foco para el mando; el motor se ve encima)
            a.Add("power=0");     // (una imagen negra de la app no es la consola apagada)
            try { AbrirSiFalta(); } catch (Exception ex) { Log.Error("Remote Play: abriendo la app", ex); }
        }

        // ------------------------------------------------------------------ ¿esta abierta la ventana?
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);

        public static bool HayVentana(string spec)
        {
            List<string> procs = new List<string>(), titles = new List<string>();
            foreach (string p in (spec ?? "").Split(';'))
            {
                string t = p.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("titulo:", StringComparison.OrdinalIgnoreCase)) titles.Add(t.Substring(7).Trim().ToLowerInvariant());
                else procs.Add((t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t.Substring(0, t.Length - 4) : t).ToLowerInvariant());
            }
            int me = Process.GetCurrentProcess().Id;
            bool hay = false;
            Dictionary<uint, string> names = new Dictionary<uint, string>();
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pid == (uint)me) return true;
                string pn;
                if (!names.TryGetValue(pid, out pn)) { try { pn = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); } catch { pn = ""; } names[pid] = pn; }
                if (pn == "consoleenhancerengine") return true;
                if (procs.Contains(pn)) { hay = true; return false; }
                if (titles.Count > 0)
                {
                    StringBuilder sb = new StringBuilder(256); GetWindowText(h, sb, 256);
                    string tl = sb.ToString().ToLowerInvariant();
                    foreach (string t in titles) if (tl.Contains(t)) { hay = true; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return hay;
        }

        // ------------------------------------------------------------------ abrir la app
        static DateTime ultimaVez = DateTime.MinValue;

        public static string Ps5App()
        {
            List<string> c = new List<string>();
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
                if (!string.IsNullOrEmpty(pf)) { c.Add(Path.Combine(pf, @"Sony\PS Remote Play\RemotePlay.exe")); c.Add(Path.Combine(pf, @"chiaki-ng\chiaki.exe")); }
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            c.Add(Path.Combine(la, @"Programs\chiaki-ng\chiaki.exe"));
            foreach (string p in c) if (File.Exists(p)) return p;
            return null;
        }

        static string Edge()
        {
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                string p = Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        public static void AbrirSiFalta()
        {
            if (!On || (DateTime.Now - ultimaVez).TotalSeconds < 20) return;   // (los relevos del motor: no abrirla dos veces)
            if (HayVentana(Ventanas)) return;
            ultimaVez = DateTime.Now;
            if (modo == "ps5app")
            {
                string app = Ps5App();
                if (app == null) { Log.Write("Remote Play PS5: no hay ninguna ventana de " + Ventanas + " ni esta instalado PS Remote Play / chiaki-ng: abrela a mano"); return; }
                Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app) });
                Log.Write("Remote Play PS5: abierto " + app);
            }
            else
            {
                string edge = Edge();
                if (edge == null) { Log.Write("Remote Play Xbox: no hay ninguna ventana de " + Ventanas + " ni Edge: abre la app de Xbox a mano"); return; }
                // (perfil propio: es otra instancia de Edge y valen las opciones; sin pausar el video tapado por el motor)
                string perfil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\edge_xbox");
                Directory.CreateDirectory(perfil);
                string args = "--app=https://www.xbox.com/play --user-data-dir=\"" + perfil + "\" --start-maximized --no-first-run " +
                              "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding";
                Process.Start(new ProcessStartInfo(edge, args) { UseShellExecute = false });
                Log.Write("Remote Play Xbox: abierto xbox.com/play en Edge (perfil " + perfil + ")");
            }
        }
    }
}
