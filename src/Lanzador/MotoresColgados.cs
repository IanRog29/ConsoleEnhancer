using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ConsoleEnhancer
{
    // 2.2.6 (log 05-12 11:52: "se ha cerrado sola la app"): al cerrar la 2.2.5 quedaron dos motores (ConsoleEnhancerEngine.exe) colgados
    // en el driver de la capturadora: no se pueden matar (Windows ya no los lista, pero no acaban) y la tienen cogida. Con ellos, la app
    // nueva no abria el audio, la capturadora daba "No Signal" y a los 8 s la app lo tomo por la consola apagada y se cerro. Antes de
    // lanzar el primer motor: los motores de antes de abrir la app se cierran; si alguno no se deja, la capturadora esta bloqueada hasta
    // reiniciar el PC: se avisa y "No Signal" ya no cierra la app (no es la consola apagada)
    partial class TrayApp
    {
        static bool motoresRevisados;
        internal static int MotoresColgados;   // motores de antes que no se han podido cerrar (la capturadora cogida)
        bool colgadosNoSignalDicho;

        void RevisaMotoresViejos()
        {
            if (motoresRevisados) return;
            motoresRevisados = true;
            try
            {
                DateTime yo = Process.GetCurrentProcess().StartTime;
                List<Process> viejos = new List<Process>();
                foreach (Process p in Process.GetProcessesByName("ConsoleEnhancerEngine"))
                {
                    try { if (p.StartTime < yo) viejos.Add(p); else p.Dispose(); }
                    catch { p.Dispose(); }
                }
                if (viejos.Count == 0) return;
                int colgados = 0;
                List<string> pids = new List<string>();
                foreach (Process p in viejos)
                {
                    try
                    {
                        pids.Add(p.Id.ToString());
                        if (!p.HasExited) { p.Kill(); }
                        if (!p.WaitForExit(2000)) colgados++;
                    }
                    catch { try { if (!p.HasExited) colgados++; } catch { } }
                    finally { p.Dispose(); }
                }
                MotoresColgados = colgados;
                Log.Write("Motores de antes de abrir la app: " + viejos.Count + " (pid " + string.Join(", ", pids.ToArray()) + "), " +
                          (colgados == 0 ? "cerrados" : colgados + " no se dejan cerrar (colgados en el driver de la capturadora): la capturadora " +
                           "puede no dar imagen ni sonido hasta reiniciar el PC; mientras, \"No Signal\" no cierra la app"));
                if (colgados > 0)
                    // (2.2.7: aviso rojo, sale aunque los textos de la app esten en No: 11:56:04 se quedo en el log)
                    try { OsdWarn("Reinicia el PC: la capturadora sigue cogida por un motor anterior que no se cierra", "20000"); } catch { }
            }
            catch (Exception ex) { Log.Error("Revisando motores de antes", ex); }
        }

        // 2.2.7 (log 05-12 11:56:29: con el aviso de la app puesto, el MOTOR dio "No Signal" por consola apagada -su espera de 8 s-, se
        // cerro con el codigo de apagado y la app detras): con motores colgados, la espera de "No Signal" del motor es de un dia
        static int NosigHoldMs(int ms) { return MotoresColgados > 0 ? 86400000 : ms; }

        // (PowerOff: con la capturadora cogida por un motor colgado, "No Signal" no es la consola apagada)
        bool NoSignalPorColgados(string reason)
        {
            if (MotoresColgados <= 0) return false;
            if (!colgadosNoSignalDicho)
                Log.Write("Pantalla No Signal (" + reason + "), pero hay " + MotoresColgados + " motor(es) de antes colgados con la capturadora: no se cierra la app (reinicia el PC)");
            colgadosNoSignalDicho = true;
            return true;
        }
    }
}
