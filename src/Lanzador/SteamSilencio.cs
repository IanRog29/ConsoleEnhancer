// SteamSilencio.cs - 05-12-2026 (2.2.29). El usuario: "sigo escuchando el big picture al darle al boton del centro del mando dentro de
// console enhancer". El boton central le llega SIEMPRE a Big Picture (controller_ui.txt de Steam: "Guide button sent to JS"), aunque su
// menu se cierre al momento (SteamTrasGuia, SteamBigPicture.cs): el sonido de Big Picture sale igual. Su ajuste "el boton Guia enfoca
// Steam" no esta en ningun archivo (no se puede quitar desde aqui).
// Arreglo: con la app abierta, las sesiones de audio de Steam (steam.exe y steamwebhelper.exe: Big Picture suena por steamwebhelper) en
// silencio (el silencio de cada aplicacion del mezclador de volumen de Windows), salvo con Steam delante (el usuario en Big Picture) y no
// justo despues del boton central (ahi Steam se pone delante un momento con su menu). Cada 0,3 s; las sesiones nuevas (Steam crea una al
// sonar por primera vez) se buscan cada 0,6 s. Solo se quita el silencio que puso la app (el que ya tenia el usuario se queda). Si la app
// se cae con Steam en silencio, la marca del ini (steam_silencio=1) lo quita al abrirla otra vez.
// 2.2.30 (05-12) El usuario: "no se escucha el sonido de steam en ningun momento". Log: Windows se apago con la app abierta (20:20:39) y
// Steam en silencio; Windows GUARDA el silencio de cada app (sigue tras reiniciar y en cada sesion nueva de Steam), y despues la app se
// abrio desde Steam con la carpeta v2.2.26 (sin esto), que nunca lo quito. Medido despues, con la app cerrada: steam.exe y
// steamwebhelper.exe con mute=1. Arreglo: (1) al apagarse Windows (SessionEnding) el silencio fuera; (2) al salir, con la marca del ini
// puesta, todas las sesiones de Steam sin silencio aunque la app no tenga ninguna apuntada (Steam reiniciado: las nuevas nacen con el
// silencio guardado); (3) con la marca puesta, una sesion de Steam que ya nace en silencio es la nuestra (heredada), no del usuario; (4) el
// proceso de Big Picture al iniciar sesion (--steam-bigpicture, SteamBigPicture.cs) lo quita si quedo puesto y la app no esta abierta.
// C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConsoleEnhancer
{
    static class SteamSilencio
    {
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(IntPtr a, IntPtr b);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr a, IntPtr b);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(IntPtr a, IntPtr b);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr a);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr a);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute(int mute, ref Guid ctx);
            [PreserveSig] int GetMute(out int mute);
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        const string Clave = "steam_silencio";
        static readonly object sync = new object();
        static readonly Dictionary<string, ISimpleAudioVolume> puestas = new Dictionary<string, ISimpleAudioVolume>();   // (id de sesion -> la que silencio la app)
        static Thread hilo;
        static volatile bool parar;
        static volatile bool marca;   // (2.2.30) la marca del ini puesta por este proceso: un Steam en silencio es el nuestro

        // Al abrir la app (ImagenCe.cs, con la bandeja): lo que quedo de una caida y el vigilante. guia = cuando se pulso el boton central;
        // fuera = la app saliendo
        public static void Empezar(Func<DateTime> guia, Func<bool> fuera)
        {
            lock (sync)
            {
                if (hilo != null) return;
                if (Ce.IniLeer(Clave) == "1")
                {
                    int n = Recorrer(false);
                    Ce.IniPoner(Clave, "0");
                    Log.Write("Steam: quitado el silencio que dejo la app la otra vez (" + n + " sesiones)");
                }
                try { Microsoft.Win32.SystemEvents.SessionEnding += delegate { Parar("Windows se apaga"); }; } catch { }   // (2.2.30)
                hilo = new Thread(delegate () { Vigilar(guia, fuera); });
                hilo.IsBackground = true; hilo.Name = "steam silencio"; hilo.Start();
            }
        }

        static void Vigilar(Func<DateTime> guia, Func<bool> fuera)
        {
            bool antes = false;
            int vuelta = 0;
            while (!parar)
            {
                try
                {
                    if (fuera()) break;
                    bool quiere = Quiere(guia());
                    if (quiere)
                    {
                        if (!antes || (vuelta++ & 1) == 0)
                        {
                            int n;
                            lock (sync) n = parar ? 0 : Recorrer(true);   // (2.2.30: no despues de Parar, p. ej. Windows apagandose)
                            if (n > 0) Log.Write("Steam en silencio con la app abierta (" + n + " sesiones nuevas): el sonido del boton central no sale por Big Picture");
                        }
                    }
                    else if (antes) Devolver("Steam delante");
                    antes = quiere;
                }
                catch (Exception ex) { Log.Error("Silencio de Steam", ex); Thread.Sleep(2000); }
                Thread.Sleep(300);
            }
            Parar("la app sale");
        }

        // En silencio si Steam esta abierto y no esta delante (o lo esta por el boton central, hasta 4 s despues)
        static bool Quiere(DateTime guiaEn)
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            bool steamDelante = false;
            if (pid != 0)
                try { using (Process p = Process.GetProcessById((int)pid)) steamDelante = EsSteam(p.ProcessName); } catch { }
            if (!steamDelante) return true;
            double tras = (DateTime.Now - guiaEn).TotalSeconds;
            return tras >= 0 && tras < 4;
        }

        static bool EsSteam(string nombre)
        {
            string n = nombre.ToLowerInvariant();
            return n == "steam" || n == "steamwebhelper";
        }

        // Al salir (ExitRestore) o con Steam delante: el silencio que puso la app, fuera
        public static void Devolver(string por)
        {
            try
            {
                lock (sync)
                {
                    if (puestas.Count == 0) return;
                    Guid g = Guid.Empty;
                    int n = 0;
                    foreach (ISimpleAudioVolume v in puestas.Values)
                        try { if (v.SetMute(0, ref g) == 0) n++; } catch { }
                    puestas.Clear();
                    marca = false;
                    Ce.IniPoner(Clave, "0");
                    Log.Write("Steam: sin silencio (" + por + ", " + n + " sesiones)");
                }
            }
            catch (Exception ex) { Log.Error("Quitando el silencio de Steam", ex); }
        }

        public static void Parar() { Parar("la app sale"); }

        // (2.2.30) lo de antes y, con la marca del ini puesta (Steam reiniciado con la app abierta, o una caida), todas las de Steam sin silencio
        static void Parar(string por)
        {
            parar = true;
            Devolver(por);
            QuitarSiQuedo(por);
        }

        // (2.2.30) Si la marca del ini sigue puesta: todas las sesiones de Steam sin silencio y la marca fuera. Tambien desde el proceso de Big
        // Picture al iniciar sesion (con la app cerrada): el silencio que Windows guardo de la ultima vez
        public static void QuitarSiQuedo(string por)
        {
            try
            {
                lock (sync)
                {
                    if (Ce.IniLeer(Clave) != "1") return;
                    int n = Recorrer(false);
                    puestas.Clear();
                    marca = false;
                    Ce.IniPoner(Clave, "0");
                    Log.Write("Steam: quitado el silencio que quedaba (" + por + ", " + n + " sesiones)");
                }
            }
            catch (Exception ex) { Log.Error("Quitando el silencio de Steam que quedaba", ex); }
        }

        // silenciar = true: las sesiones de Steam sin silencio y que no tenga ya la app, en silencio (devuelve cuantas). false: todas las de
        // Steam sin silencio (tras una caida). Con el lock puesto
        static int Recorrer(bool silenciar)
        {
            HashSet<uint> pids = new HashSet<uint>();
            foreach (string nom in new[] { "steam", "steamwebhelper" })
                foreach (Process p in Process.GetProcessesByName(nom)) { pids.Add((uint)p.Id); p.Dispose(); }
            if (pids.Count == 0) { if (silenciar) puestas.Clear(); return 0; }   // (Steam cerrado: sus sesiones ya no estan)
            int n = 0;
            Guid g = Guid.Empty;
            IMMDeviceEnumerator en = (IMMDeviceEnumerator)AudioMeter.NuevoEnumerador();
            IMMDeviceCollection devs;
            if (en.EnumAudioEndpoints(0, 1, out devs) != 0) return 0;   // (eRender, DEVICE_STATE_ACTIVE)
            int nd;
            devs.GetCount(out nd);
            Guid iidMgr = typeof(IAudioSessionManager2).GUID;
            for (int d = 0; d < nd; d++)
            {
                IMMDevice dev;
                if (devs.Item(d, out dev) != 0) continue;
                object o;
                if (dev.Activate(ref iidMgr, 23, IntPtr.Zero, out o) != 0) continue;   // (CLSCTX_ALL)
                IAudioSessionEnumerator se;
                if (((IAudioSessionManager2)o).GetSessionEnumerator(out se) != 0) continue;
                int ns;
                se.GetCount(out ns);
                for (int i = 0; i < ns; i++)
                {
                    IAudioSessionControl2 s;
                    if (se.GetSession(i, out s) != 0) continue;
                    uint pid;
                    if (s.GetProcessId(out pid) != 0 || !pids.Contains(pid)) continue;
                    ISimpleAudioVolume v = s as ISimpleAudioVolume;
                    if (v == null) continue;
                    string id = d + "|" + Instancia(s);
                    int mute;
                    if (v.GetMute(out mute) != 0) continue;
                    if (silenciar)
                    {
                        if (puestas.ContainsKey(id)) continue;
                        if (mute != 0)
                        {
                            // (ya en silencio: del usuario; 2.2.30: con nuestra marca puesta, el que Windows guardo del nuestro)
                            if (marca) { puestas[id] = v; Log.Write("Steam: una sesion nueva ya en silencio (el guardado por Windows): se apunta como de la app"); }
                            continue;
                        }
                        if (v.SetMute(1, ref g) != 0) continue;
                        if (!marca) { Ce.IniPoner(Clave, "1"); marca = true; }
                        puestas[id] = v;
                        n++;
                    }
                    else if (mute != 0 && v.SetMute(0, ref g) == 0) n++;
                }
            }
            return n;
        }

        static string Instancia(IAudioSessionControl2 s)
        {
            IntPtr p;
            if (s.GetSessionInstanceIdentifier(out p) != 0 || p == IntPtr.Zero) return "?";
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
    }
}
