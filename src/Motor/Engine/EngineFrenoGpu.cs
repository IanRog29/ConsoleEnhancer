using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFrenoGpu.cs - 2.2.1 (04-12-2026, GPU REINICIADA). El usuario: "la GPU se reinicia al aplicar ajustes" (ya sin el overclock de
    // Afterburner). En sus registros (engine*.log 01-12 a 04-12) y en el visor de eventos (nvlddmkm 153 = el driver reiniciado por Windows,
    // TDR; 03-12 20:50:23 ademas Xid 13) cada reinicio viene igual, en los 2-6 s siguientes a aplicar ajustes / despertar:
    //  1) DLSS 5 rehecho con mucho trabajo (2 pasadas al 100 % para medir lo que cabe, "se vuelve a medir lo que cabe" con lo pedido);
    //  2) a la vez NVIDIA VFG arrancando su red en CUDA en la misma grafica ("NVIDIA VFG: efecto listo" 0,3-1 s despues de crear DLSS 5);
    //  3) la memoria de la grafica pasada de su presupuesto (Streamline: "eWarnOutOfVRAM", "Allocated 4333 MB ... budget 4232 MB"): Windows
    //     mueve memoria de la grafica a la RAM y cada imagen tarda cientos de ms (el guardian vio "p95 1134 ms" a los 5 s);
    //  4) "el pintado lleva 704 ms parado ... valla de la GPU N de N+2" y, al pasar una lista de la grafica de 2 s, el reinicio.
    // El guardian de DLSS 5 frenaba a los 5 s (tarde). Aqui:
    //  - freno_gpu_ms (250): una imagen con mas grafica que eso, o el vigilante de la grafica viendo el pintado parado con la GPU atrasada,
    //    bajan DLSS 5 AL MOMENTO a su suelo y 1 pasada (solo esta sesion, sin aprenderlo) y durante 60 s no se sube nada (ni el calculo, ni
    //    adapta, ni la vuelta a la escala buena).
    //  - vram_guardia: cada segundo la memoria de la grafica de este proceso frente a su presupuesto (DXGI QueryVideoMemoryInfo). Por encima
    //    del 90 %: no se sube DLSS 5 ni arranca VFG; por encima del 96 % dos segundos seguidos: el freno de arriba.
    //  - vfg_tras_dlss5_ms (2500): VFG no arranca su red en CUDA hasta 2,5 s despues de crear DLSS 5 (ni con la memoria justa; como mucho se
    //    espera 10 s y luego arranca igual).
    unsafe partial class Engine
    {
        volatile string gpuFrenoPor;          // pedido desde el vigilante (otro hilo) o desde la propia imagen
        double gpuFrenoMs;                    // (2.2.1 r2) lo largo que fue lo que pidio el freno
        bool gpuFrenoSesion;                  // (2.2.1 r2) hubo freno en esta sesion: no se guarda una escala mas baja que la aprendida
        long gpuFrenoAt;                      // el ultimo freno
        long vramMiradaAt; int vramLlenaSeg;
        volatile bool vramJusta;
        ulong vramUso, vramPresu;
        long vgEsperaDesde;

        // Con el freno puesto (60 s) no se sube nada de DLSS 5
        bool GpuFrenada { get { return gpuFrenoAt != 0 && Clock.SinceMs(gpuFrenoAt) < 60000; } }
        bool VramJusta { get { return s.VramGuardia && vramJusta; } }

        // Desde el vigilante de la grafica (EngineCuelgue.cs) o la imagen
        void GpuFrenoPide(string por, double ms)
        {
            if (s.FrenoGpuMs <= 0) return;
            if (gpuFrenoPor == null) { gpuFrenoMs = ms; gpuFrenoPor = por; }
        }

        // Hilo de pintado, en cada imagen (Engine.cs, con el tiempo de grafica de la imagen anterior en esta ranura)
        void GpuFrenoImagen(double gpuMs)
        {
            if (s.FrenoGpuMs > 0 && gpuMs > s.FrenoGpuMs) GpuFrenoPide(string.Format(CultureInfo.InvariantCulture, "una imagen con {0:0} ms de grafica (freno_gpu_ms={1})", gpuMs, s.FrenoGpuMs), gpuMs);
            if (Clock.SinceMs(vramMiradaAt) >= 1000) { vramMiradaAt = Clock.Now; VramMira(); }
            string por = gpuFrenoPor;
            if (por == null) return;
            gpuFrenoPor = null;
            GpuFrenoAplica(por);
        }

        void GpuFrenoAplica(string por)
        {
            // (como mucho uno cada 5 s: tras bajar, DLSS 5 se rehace y su primera imagen tambien es larga)
            if (gpuFrenoAt != 0 && Clock.SinceMs(gpuFrenoAt) < 5000) return;
            // (2.2.1 r2, log del usuario 04-12 12:03:12 / 12:05:27: "4K VFG x2 a 30 fps, DLSS 5 al 25 % solo") crear DLSS 5 hace larga la
            // primera imagen (crear 205-330 ms en el propio hilo: "pintado parado 702 ms", "una imagen con 477 ms") y el freno saltaba SIEMPRE
            // al crearlo, bajando a su suelo lo aprendido (60 %). Eso es normal, no el camino al reinicio (lista de la grafica de 2 s): en los
            // 3 s tras crear DLSS 5 solo frena lo que pase de freno_gpu_arranque_ms (1500).
            // (04-12, log del usuario 13:36:20: "crear 1442 ms" la primera vez y "una imagen con 1601 ms": frenaba al 33 % y 60 s sin subir) el
            // margen es lo que tardo crearlo + 250 ms si pasa de 1500, nunca por encima de 1900 (a los 2 s Windows reinicia el driver)
            int margenArr = (int)Math.Min(1900, Math.Max(s.FrenoGpuArranqueMs, nrCreateMs + 250));
            if (s.Nr && nrCreatedAt != 0 && Clock.SinceMs(nrCreatedAt) < 3000 && gpuFrenoMs > 0 && gpuFrenoMs < margenArr)
            {
                Log.Write("Freno de la grafica: no (" + por + ", DLSS 5 recien creado: su primera imagen es larga; solo frena por encima de " + margenArr + " ms)");
                return;
            }
            if (inStandby || !s.Nr || nrW <= 0) { gpuFrenoAt = Clock.Now; Log.Write("Freno de la grafica (" + por + "): sin DLSS 5 que bajar; 60 s sin subir nada"); return; }
            int suelo = NrSuelo;
            int pctVa = nrW >= inW ? 100 : (int)Math.Round(100.0 * nrW / Math.Max(1, inW));
            gpuFrenoAt = Clock.Now; gpuFrenoSesion = true;
            if (pctVa <= suelo && nrPasses <= 1 && s.NrPasses <= 1) { Log.Write("Freno de la grafica (" + por + "): DLSS 5 ya esta en su suelo (1 pasada al " + pctVa + " %); 60 s sin subir nada"); return; }
            int pasAntes = s.NrPasses, pctAntes = s.NrPct;
            if (s.Adapta) { s.NrPct = Math.Min(s.NrPct, suelo); s.NrPasses = 1; adCambioAt = Clock.Now; }
            else { string k = CapKey; nrPctCap[k] = suelo; nrPassCap[k] = 1; }
            nrOver = nrOverHard = 0; nrLowerAt = Clock.Now;
            Log.Write(string.Format(CultureInfo.InvariantCulture, "Freno de la grafica ({0}): DLSS 5 {1} pasada(s) al {2} % -> 1 al {3} % al momento, para que Windows no reinicie el driver " +
                "(solo esta sesion, no se aprende; 60 s sin subir nada){4}", por, pasAntes, pctAntes, suelo,
                vramPresu > 0 ? string.Format(CultureInfo.InvariantCulture, "; memoria de la grafica {0} de {1} MB", vramUso >> 20, vramPresu >> 20) : ""));
        }

        // Cada segundo: la memoria de la grafica de este proceso frente a su presupuesto
        void VramMira()
        {
            if (!s.VramGuardia) { vramJusta = false; return; }
            try
            {
                IDXGIAdapter3 a3 = dxgiAdapter as IDXGIAdapter3;
                if (a3 == null) return;
                DXGI_QUERY_VIDEO_MEMORY_INFO loc;
                if (a3.QueryVideoMemoryInfo(0, DXGI_MEMORY_SEGMENT_GROUP.LOCAL, out loc) < 0 || loc.Budget == 0) return;
                vramUso = loc.CurrentUsage; vramPresu = loc.Budget;
                double f = loc.CurrentUsage / (double)loc.Budget;
                bool antes = vramJusta;
                vramJusta = f > 0.90;
                if (vramJusta && !antes) Log.Write(string.Format(CultureInfo.InvariantCulture, "Memoria de la grafica justa: {0} de {1} MB del presupuesto de este proceso: no se sube DLSS 5 ni arranca VFG", loc.CurrentUsage >> 20, loc.Budget >> 20));
                else if (!vramJusta && antes) Log.Write(string.Format(CultureInfo.InvariantCulture, "Memoria de la grafica holgada otra vez: {0} de {1} MB", loc.CurrentUsage >> 20, loc.Budget >> 20));
                vramLlenaSeg = f > 0.96 ? vramLlenaSeg + 1 : 0;
                if (vramLlenaSeg >= 2) { vramLlenaSeg = 0; GpuFrenoPide(string.Format(CultureInfo.InvariantCulture, "memoria de la grafica llena: {0} de {1} MB", loc.CurrentUsage >> 20, loc.Budget >> 20), 0); }
            }
            catch { }
        }

        // (EngineFgVfgPres.cs VgEnsure) VFG puede arrancar su red en CUDA ahora?
        bool VgPuedeArrancar()
        {
            bool d5Reciente = s.Nr && nrCreatedAt != 0 && s.VfgTrasD5Ms > 0 && Clock.SinceMs(nrCreatedAt) < s.VfgTrasD5Ms;
            bool espera = d5Reciente || VramJusta || (gpuFrenoAt != 0 && Clock.SinceMs(gpuFrenoAt) < 3000);
            if (!espera) { vgEsperaDesde = 0; return true; }
            if (vgEsperaDesde == 0)
            {
                vgEsperaDesde = Clock.Now;
                Log.Write("NVIDIA VFG: espera para arrancar (" + (d5Reciente ? "DLSS 5 recien creado" : VramJusta ? "memoria de la grafica justa" : "freno de la grafica") + "): CUDA y DLSS 5 no se ponen a la vez");
            }
            if (Clock.SinceMs(vgEsperaDesde) > 10000) { vgEsperaDesde = 0; Log.Write("NVIDIA VFG: 10 s esperando: arranca igual"); return true; }
            return false;
        }
    }
}
