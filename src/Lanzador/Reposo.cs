// Reposo.cs - 05-12-2026 (2.2.31). El usuario: "hay alguna forma de el modo reposo de la consola enhancer meterlo en el big picture?"
//
// El menu de apagado de Big Picture es de Steam (su "Suspender" es la suspension de Windows, la que no despierta con la consola). En la
// biblioteca va un segundo acceso, «Modo reposo» (SteamAcceso.cs): ConsoleEnhancer.exe --reposo. Hace la espera ligera de Espera.cs ya,
// como al apagar la consola: pantalla apagada, la sonda mirando la capturadora, y la consola, un mando o una tecla lo despiertan (y se
// abre la app; si no se enciende la consola, a los 90 s otra vez en reposo).
//
// La espera va en su proceso de siempre (--espera), pero SUELTO de este: Steam tiene por "en juego" lo que abre y lo que eso abre. Con el
// padre cambiado al Explorador (PROC_THREAD_ATTRIBUTE_PARENT_PROCESS: tampoco hereda el job de Steam) este proceso termina en cuanto la
// espera tiene su cubierta puesta y Big Picture no se queda con «Modo reposo» en marcha toda la noche (ni con la app, que abre la espera al
// despertar). Si no se puede, como la app (CeCubierta.Lanzar) y, sin proceso nuevo, en este. C# 5
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ConsoleEnhancer
{
    static class CeReposo
    {
        static string Exe { get { return System.IO.Path.GetFullPath(System.Reflection.Assembly.GetEntryAssembly().Location); } }

        // --reposo
        public static int Entrar()
        {
            Log.Write("Modo reposo pedido" + (SteamBp.DesdeSteam ? " desde Steam (el acceso «Modo reposo»)" : "") + (SteamBp.AppAbierta() ? "; la app esta abierta" : ""));
            // (las variables que pone Steam a lo que abre, fuera: la espera y la app que abre al despertar no son "abiertas desde Steam")
            try
            {
                foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables())
                {
                    string k = v.Key as string;
                    if (k != null && k.StartsWith("Steam", StringComparison.OrdinalIgnoreCase) && !k.Equals("SteamPath", StringComparison.OrdinalIgnoreCase))
                        Environment.SetEnvironmentVariable(k, null);
                }
            }
            catch { }
            Process p = null;
            try
            {
                using (EventWaitHandle lista = new EventWaitHandle(false, EventResetMode.ManualReset, CeEspera.EventoLista))
                {
                    lista.Reset();
                    Stopwatch sw = Stopwatch.StartNew();
                    string args = "--espera --desde-reposo" + CeEspera.ArgsDatos();
                    bool suelto = true;
                    p = LanzarSuelto(Exe, args);
                    if (p == null) { suelto = false; p = CeCubierta.Lanzar(Exe, args, false); }
                    if (p == null) throw new InvalidOperationException("el proceso de la espera no ha arrancado");
                    if (lista.WaitOne(8000))
                    {
                        Log.Write("Modo reposo: la espera en su proceso (pid " + p.Id + (suelto ? ", suelto de Steam" : ", hijo de este: Steam lo vera en marcha") +
                                  ", lista en " + sw.ElapsedMilliseconds + " ms); este se cierra");
                        return 0;
                    }
                    Log.Write("Modo reposo: el proceso de la espera (pid " + p.Id + ") no ha contestado en 8 s: se queda en este");
                    try { if (!p.HasExited) p.Kill(); } catch { }
                }
            }
            catch (Exception ex) { Log.Error("Modo reposo: no se pudo abrir el proceso de la espera (se queda en este)", ex); }
            finally { if (p != null) try { p.Dispose(); } catch { } }
            CeEspera.ConsolaEncendidaNoCuenta = true;
            return CeEspera.Proceso(new string[0]);
        }

        // ------------------------------------------------------------------ un proceso con el Explorador de padre
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
        [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        static Process LanzarSuelto(string exe, string args)
        {
            IntPtr padre = IntPtr.Zero, lista = IntPtr.Zero, valor = IntPtr.Zero;
            try
            {
                int pid;
                IntPtr shell = GetShellWindow();
                if (shell == IntPtr.Zero || GetWindowThreadProcessId(shell, out pid) == 0 || pid == 0) { Log.Write("Modo reposo: sin el Explorador para soltarlo de Steam"); return null; }
                padre = OpenProcess(0x0080, false, pid);   // PROCESS_CREATE_PROCESS
                if (padre == IntPtr.Zero) { Log.Write("Modo reposo: el Explorador no se deja (" + Marshal.GetLastWin32Error() + ")"); return null; }
                IntPtr tam = IntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref tam);
                lista = Marshal.AllocHGlobal(tam);
                if (!InitializeProcThreadAttributeList(lista, 1, 0, ref tam)) { Marshal.FreeHGlobal(lista); lista = IntPtr.Zero; return null; }
                valor = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(valor, padre);
                if (!UpdateProcThreadAttribute(lista, 0, (IntPtr)0x00020000, valor, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))   // PROC_THREAD_ATTRIBUTE_PARENT_PROCESS
                { Log.Write("Modo reposo: sin cambiar el padre (" + Marshal.GetLastWin32Error() + ")"); return null; }
                STARTUPINFOEX si = new STARTUPINFOEX();
                si.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
                si.StartupInfo.dwFlags = 0x80;   // STARTF_FORCEOFFFEEDBACK (sin el cursor de "iniciando")
                si.lpAttributeList = lista;
                PROCESS_INFORMATION pi;
                StringBuilder cmd = new StringBuilder("\"" + exe + "\" " + args);
                if (!CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 | 0x00000400, IntPtr.Zero, System.IO.Path.GetDirectoryName(exe), ref si, out pi))   // EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT
                { Log.Write("Modo reposo: CreateProcess con el Explorador de padre (" + Marshal.GetLastWin32Error() + ")"); return null; }
                CloseHandle(pi.hThread);
                try
                {
                    Process r = Process.GetProcessById(pi.dwProcessId);
                    IntPtr h = r.Handle;
                    return r;
                }
                catch { return null; }
                finally { CloseHandle(pi.hProcess); }
            }
            catch (Exception ex) { Log.Error("Modo reposo: proceso suelto", ex); return null; }
            finally
            {
                if (lista != IntPtr.Zero) { DeleteProcThreadAttributeList(lista); Marshal.FreeHGlobal(lista); }
                if (valor != IntPtr.Zero) Marshal.FreeHGlobal(valor);
                if (padre != IntPtr.Zero) CloseHandle(padre);
            }
        }
    }
}
