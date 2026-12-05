using System;
using System.Diagnostics;
using System.Threading;

namespace ConsoleEnhancer
{
    // 2.2.14 (log 05-12 12:28:17-12:32:50; el usuario: "ahora ni carga la app!!"): al cerrar la app 0,1 s despues de despertar el motor en
    // espera (pid 9592: "Relevo: el motor en espera vale para lo de ahora: se despierta" y Alt+F4), ese motor se mato (Kill) mientras
    // cogia la capturadora y se quedo colgado en su driver: Windows no lo puede cerrar y la capturadora queda cogida. Cada motor de despues
    // (6928, 3764, 10308) se colgo detras al abrirla: sin imagen ("Sin senal de la consola") hasta reiniciar el PC o ~10-25 min. Lo mismo
    // el 05-12 a las 11:52 (2.2.6, cierre por consola apagada: "mpv no termina tras cerrarlo (capturadora colgada)").
    // Ahora un motor que tiene (o esta cogiendo) la capturadora se cierra pidiendoselo (quit: suelta la capturadora el mismo) y solo si
    // no se ha cerrado en CierreSuaveMs se mata. Sin esperar en el hilo de quien lo pide
    partial class TrayApp
    {
        const int CierreSuaveMs = 2500;

        // pedir: manda la orden de cerrarse al motor (por su tuberia); false = no se pudo (sin tuberia): se mata como antes
        void CierraMotorSuave(Process p, string que, Func<bool> pedir)
        {
            if (p == null) return;
            try { if (p.HasExited) return; } catch { return; }
            bool pedido = false;
            try { pedido = pedir != null && pedir(); } catch { }
            if (!pedido)
            {
                try { if (!p.HasExited) p.Kill(); } catch (Exception ex) { Log.Error("Cerrando " + que, ex); }
                return;
            }
            Thread t = new Thread(delegate ()
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    if (p.WaitForExit(CierreSuaveMs)) { Log.Write(que + ": cerrado pidiendoselo en " + sw.ElapsedMilliseconds + " ms (suelta la capturadora el mismo)"); return; }
                    Log.Write(que + ": no se cierra en " + CierreSuaveMs + " ms pidiendoselo: se cierra a la fuerza");
                    p.Kill();
                }
                catch { }
            });
            t.IsBackground = false;   // (que la app no acabe sin haberlo cerrado)
            t.Start();
        }

        // Al motor de la imagen (mpv): la orden por la cola del enlace (MpvLinkLoop la escribe al momento)
        bool PideQuitMotor()
        {
            if (!ipcUp) return false;
            lock (cmdQueue) cmdQueue.Add("{\"command\":[\"quit\",\"0\"]}");
            linkWake.Set();
            return true;
        }
    }
}
