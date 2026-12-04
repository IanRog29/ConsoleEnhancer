// Linux.cs - 04-12-2026 (2.2.1): la app en Linux con Wine / Proton (linux\consoleenhancer-wine.sh). El usuario: "añade la mayor parte de
// funciones posibles". Lo que en Windows hace el propio Windows y en Wine no existe lo hace el script de Linux, y la app se lo pide por
// una carpeta "puente" (CE_LINUX_PUENTE, la pone el script; en Linux ~/.local/share/consoleenhancer/puente):
//   - "inicio": 1 / 0. Abrirse al iniciar (bandeja / asistente "Iniciar con Windows"): el script lo escribe al abrir (lo que hay en
//     ~/.config/autostart) y lo aplica cuando la app lo cambia. En Wine NO se crea el acceso directo de la carpeta Inicio ni la clave Run:
//     el arranque del prefijo de Wine (wineboot) los abriria por su cuenta.
//   - "apagar": suspender / apagar. Consola apagada con apagar_pc=1: tras el aviso (en Wine siempre, aunque sea la espera, para poder
//     cancelarlo) la app lo escribe y se cierra; el script suspende (systemctl suspend, y al despertar vuelve a abrir la app) o apaga.
//     La "espera ligera" de Windows (pantalla apagada esperando a la consola) no se puede hacer desde Wine: en Linux es suspender.
// Sin el script (Wine a mano) nada de esto: se apunta en el log. En Windows EnWine es false y no cambia nada. C# 5.
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ConsoleEnhancer
{
    static class CeLinux
    {
        // La version de Wine (ntdll exporta wine_get_version; en Windows no existe): null en Windows
        public static readonly string Wine = LeerWine();
        public static bool EnWine { get { return Wine != null; } }

        // La carpeta puente del script (null sin el script)
        public static string Puente
        {
            get
            {
                if (!EnWine) return null;
                try
                {
                    string p = Environment.GetEnvironmentVariable("CE_LINUX_PUENTE");
                    return !string.IsNullOrEmpty(p) && Directory.Exists(p) ? p : null;
                }
                catch { return null; }
            }
        }

        static string Leer(string nombre)
        {
            string p = Puente;
            if (p == null) return null;
            try { string f = Path.Combine(p, nombre); return File.Exists(f) ? File.ReadAllText(f).Trim() : null; }
            catch { return null; }
        }

        static bool Escribir(string nombre, string valor)
        {
            string p = Puente;
            if (p == null) return false;
            try { File.WriteAllText(Path.Combine(p, nombre), valor + "\n"); return true; }
            catch (Exception ex) { Log.Write("Linux: no se pudo escribir " + nombre + " en el puente (" + ex.Message + ")"); return false; }
        }

        // ------------------------------------------------------------ abrirse al iniciar la sesion de Linux
        public static bool InicioPuesto() { return Leer("inicio") == "1"; }

        public static bool PonerInicio(bool on, out string det)
        {
            if (Escribir("inicio", on ? "1" : "0"))
            {
                det = on ? "al iniciar la sesion de Linux (~/.config/autostart, lo pone el script)" : "quitado del inicio de la sesion de Linux";
                return true;
            }
            det = "en Wine sin consoleenhancer-wine.sh: no se puede poner en el inicio de Linux";
            return false;
        }

        // ------------------------------------------------------------ consola apagada: suspender o apagar Linux (lo hace el script)
        public static void PedirApagado(string modo)
        {
            string m = modo == "apagar" ? "apagar" : "suspender";
            if (Escribir("apagar", m)) Log.Write("Linux: consola apagada -> " + m + " (lo hace consoleenhancer-wine.sh al cerrarse la app)");
            else Log.Write("Linux: consola apagada, pero sin consoleenhancer-wine.sh no se puede " + m + " el PC: la app solo se cierra");
        }

        static string LeerWine()
        {
            try
            {
                IntPtr p = GetProcAddress(GetModuleHandleW("ntdll.dll"), "wine_get_version");
                if (p == IntPtr.Zero) return null;
                WineVer f = (WineVer)Marshal.GetDelegateForFunctionPointer(p, typeof(WineVer));
                string v = Marshal.PtrToStringAnsi(f());
                return string.IsNullOrEmpty(v) ? "?" : v;
            }
            catch { return null; }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr WineVer();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);
    }
}
