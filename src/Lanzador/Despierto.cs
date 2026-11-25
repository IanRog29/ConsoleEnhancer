// Despierto.cs - 25-11-2026 (1.3.5, ronda 12): en el modo consola el PC no se suspende nunca solo.
//
// El usuario (tras probar la 1.3.4): "en el modo consola donde gasta poco [la espera] el sistema se puede llegar a poner en modo
// suspension: haz que no pueda". Visto en el registro de Windows: Kernel-Power 42 con Reason=7 (suspension por inactividad) tras el
// "Suspender tras" del plan (15 min en Equilibrado y en el Economizador). Lo que habia hasta la 1.3.4:
//  - La espera pedia ES_CONTINUOUS | ES_SYSTEM_REQUIRED una sola vez en su hilo, y la quitaba ANTES de los caminos que vuelven a la app
//    o la relanzan; la app abierta con la consola apagada o sin imagen (sin señal, telon, el menu de la consola quieto sin capturas
//    nuevas, entre la espera y la app) no pedia nada: el motor solo lo pide mientras llegan capturas. Y el plan de la espera era una
//    copia del Economizador con su "Suspender tras" y su "Hibernar tras".
//  - Sin capturadora (o sin poder abrir la sonda) la espera suspendia el PC a proposito (SuspenderYVolver).
// Ahora:
//  - Un hilo propio (no depende del hilo de la UI ni de lo que haga) que cada 20 s vuelve a pedir ES_CONTINUOUS | ES_SYSTEM_REQUIRED y
//    mantiene una peticion de energia "sistema necesario" (PowerCreateRequest, la que ve `powercfg /requests`) mientras Activo() diga que
//    si: en la app, con el modo consola (apagar_pc=1) y un modo que no sea "suspender"; en el proceso de la espera, siempre (salvo
//    espera_suspender_min > 0, que es pedir la suspension). No pide pantalla: la pantalla se apaga igual (la espera la apaga a mano).
//  - El plan de la espera con "Suspender tras", "Hibernar tras" y la suspension hibrida a 0 (Espera.cs, PlanPropio).
//  - Sin capturadora la espera se queda igual (la despiertan los mandos o una tecla) en vez de suspender (Espera.cs, Entrar).
// mantener_despierto=0 en el ini: como hasta la 1.3.4 (no se pide nada aparte).
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConsoleEnhancer
{
    static class CeDespierto
    {
        static Thread hilo;
        static Func<bool> activo;
        static string porQue = "";
        static volatile bool puesto;
        static IntPtr peticion = IntPtr.Zero;
        public static bool Permitido = true;   // mantener_despierto (ini; 1 de serie)

        // Arranca el hilo (una vez por proceso). quien = para el log; cuando = se mira cada 20 s
        public static void Mantener(string quien, Func<bool> cuando)
        {
            try
            {
                string v = Ce.IniLeer("mantener_despierto");
                if (v != null && v.Trim() == "0") Permitido = false;
            }
            catch { }
            if (!Permitido) { Log.Write("Despierto: mantener_despierto=0: Windows decide cuando suspender (como hasta la 1.3.4)"); return; }
            activo = cuando;
            porQue = quien;
            if (hilo != null) return;
            hilo = new Thread(Bucle) { IsBackground = true, Name = "CeDespierto", Priority = ThreadPriority.BelowNormal };
            hilo.Start();
        }

        static void Bucle()
        {
            while (true)
            {
                bool quiere;
                try { quiere = activo == null || activo(); } catch { quiere = true; }
                try { Poner(quiere); } catch (Exception ex) { Log.Error("Despierto", ex); }
                Thread.Sleep(20000);
            }
        }

        static void Poner(bool quiere)
        {
            if (quiere)
            {
                // (cada vez: ES_CONTINUOUS se queda hasta que este hilo lo cambie; volver a pedirlo reinicia tambien el contador de inactividad)
                SetThreadExecutionState(EsContinuous | EsSystemRequired);
                if (peticion == IntPtr.Zero) peticion = Crear();
                if (!puesto) { puesto = true; Log.Write("Despierto: el PC no se suspende por inactividad mientras dure (" + porQue + ")"); }
            }
            else if (puesto)
            {
                SetThreadExecutionState(EsContinuous);
                if (peticion != IntPtr.Zero) { try { PowerClearRequest(peticion, 1); CloseHandle(peticion); } catch { } peticion = IntPtr.Zero; }
                puesto = false;
                Log.Write("Despierto: Windows vuelve a decidir cuando suspender (" + porQue + ")");
            }
        }

        // PowerCreateRequest + PowerSetRequest(PowerRequestSystemRequired). IntPtr.Zero si no se puede (queda SetThreadExecutionState)
        static IntPtr Crear()
        {
            try
            {
                REASON_CONTEXT rc = new REASON_CONTEXT();
                rc.Version = 0;
                rc.Flags = 0x1;    // POWER_REQUEST_CONTEXT_SIMPLE_STRING
                rc.SimpleReasonString = "ConsoleEnhancer: modo consola (el PC hace de consola en reposo)";
                IntPtr h = PowerCreateRequest(ref rc);
                if (h == IntPtr.Zero || h == new IntPtr(-1)) return IntPtr.Zero;
                if (!PowerSetRequest(h, 1)) { CloseHandle(h); return IntPtr.Zero; }   // 1 = PowerRequestSystemRequired
                return h;
            }
            catch { return IntPtr.Zero; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct REASON_CONTEXT
        {
            public uint Version;
            public uint Flags;
            [MarshalAs(UnmanagedType.LPWStr)] public string SimpleReasonString;
        }

        const uint EsContinuous = 0x80000000, EsSystemRequired = 0x1;
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT c);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerSetRequest(IntPtr h, int tipo);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerClearRequest(IntPtr h, int tipo);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
