using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFgVfgPres.cs - 25-11-2026 (1.3.5 ronda 13, INTEGRA). EL PRESENTADOR de NVIDIA VFG (EngineFgVfx.cs: el SDK Video Effects del
    // usuario, cargado en dinamico). Va por el camino de FSR FG x2 / x3 / x4 (EngineFsrMulti.cs / EngineFsrMultiHilo.cs: fg=0, cola de
    // presentacion propia, hilo de presentacion, dos juegos de texturas) y solo cambia QUIEN inventa:
    //   - RenderFrame / FmTakeReal: la real (sin vectores ni profundidad: VFG no los usa) se copia a un BUFFER lineal de D3D12 compartido con
    //     CUDA (vgIn, 3 por turnos);
    //   - FmPresent / VgSubmit: la cola de la imagen senala la valla vgFin (la copia esta hecha) y un trabajo va al hilo de VFG;
    //   - hilo de VFG (el contexto de CUDA es suyo): CudaWait(vgFin), por cada inventada Fx.Bind / Fx.Run al buffer vgOut y CudaSignal(vgFout);
    //     la cola de calculo espera esa valla, copia el buffer a la textura fmOut y senala fmCFence: el hilo de presentacion (FmhLoop) las
    //     presenta igual que las de FSR.
    // Claves: vfg_mult = 0 / 2 / 3 / 4 (0 = apagado), vfg_modo = 0 / 1 / 2 (bajo / medio / alto; 1), vfx_dir = carpetas del SDK (';'),
    // vfg_flujo = lineas a las que el modo medio calcula el movimiento (2.2.24: 360 de serie; 540 = lo de NVIDIA; 0 = no se toca; EngineFgVfx.cs).
    // Si algo falla (SDK, CUDA, memoria): fmBroken (el motor sigue sin generacion) y el lanzador oye "switch2-fgfallo vfg".
    partial class Settings
    {
        public int VfgMult = 0;
#if CE_PROPIO
        // (2.2.28, solo la copia propia del usuario -"Console Enhancer propio", compilada con /define:CE_PROPIO-: el modo bajo de VFG de serie
        // (4K: 2,1 ms por inventada frente a 3,0 del medio con vfg_flujo=360). La version publicada sigue en el medio. vfg_modo= en motor_extra manda)
        public int VfgMode = 0;
#else
        public int VfgMode = 1;
#endif
        public string VfxDir = "";
        // (1.3.7) vfg_dedup (1 de serie): una captura repetida (mismo contenido que la anterior que paso: copia forzada para la cadencia) nunca
        // llega a NvVFX_Run ni al historial: sus inventadas son la propia real (nunca el par (N, N)). 0 = como la 1.3.6
        // vfg_descarta_cola=N (0 de serie desde la 1.3.9; 0 = nunca): si al empezar un trabajo hay N o mas detras (la cola supera un ciclo de captura), ese
        // trabajo atrasado no ejecuta la red: sus inventadas son la real (los fotogramas atrasados se descartan y VFG alcanza el ritmo)
        public bool VfgDedup = true;
        // (1.3.11) vfg_ritmo=1 (de serie): FIFO [inventadas 1..k-1, real] con reloj QPC cada T_captura / k (la cadencia medida) y un margen del
        // 12 % de una real sobre "justo a tiempo", para que las inventadas no salgan apretadas. 0 = el de la 1.3.10
        public bool VfgRitmo = true;
        public int VfgPruebaFalloS = 0;
        public bool NrSerie = false;   // (1.3.13, dlss5_serie=1: EngineFgVfgPres.cs VgSerie) DLSS 5 no empieza mientras la red de VFG aun calcula
        public int VfgDescartaCola = 0;   // (1.3.9) de serie 0: descartar un trabajo atrasado mostraba la real N antes de tiempo (salto de ritmo = temblor) y no se pudo medir que ayudara

        bool ApplyVfg(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "vfg_dedup": VfgDedup = B(val); return true;
                case "vfg_ritmo": VfgRitmo = B(val); return true;
                case "dlss5_serie": NrSerie = val.Trim() == "1"; return true;
                case "prueba_vfg_fallo_s": VfgPruebaFalloS = Math.Max(0, I(val)); return true;   // (SOLO PRUEBAS: CUDA "inservible" a los N s)
                case "vfg_descarta_cola": VfgDescartaCola = Math.Max(0, Math.Min(4, I(val))); return true;
                case "vfg_mult": { int k = I(val); VfgMult = k <= 1 ? 0 : Math.Min(4, k); return true; }
                case "vfg_modo": VfgMode = Math.Max(0, Math.Min(2, I(val))); return true;
                case "vfx_dir": VfxDir = val.Trim(); return true;
                case "vfg_flujo": VfxApi.Flujo = Math.Max(0, Math.Min(2160, I(val))); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        struct VgJob { public ulong Id; public int B, K, N; public ulong Cv0, Cv1, Cv2; public bool Rep; }
        readonly bool[] vgRep = new bool[VgSlots];   // (1.3.7, DEDUP) la real de cada buffer de entrada repite la anterior
        long vgSkippedLate, vgSkippedRep, vgSkippedStale;
        long vgLastCapSeq = -1;   // (1.3.11) la captura (id unico) de la ultima real copiada: la misma nunca pasa dos veces por la red

        // (1.3.13, TEMBLOR) el multiplicador que cabe en la tele: k x las reales no puede pasar del refresco. Con x4 y el modo 60 (el menu de la
        // consola, un juego a 60) salian 240 imagenes por segundo en una tele de 120: presentadas apretadas, a pasos desiguales (hasta 249 de
        // cada 300 grupos en el registro del usuario). Menos de 2 = sin VFG
        long vkHzAt; double vkHz; int vkDicho = -1;
        int VfgK
        {
            get
            {
                if (s.VfgMult < 2) return 0;
                if (vkHzAt == 0 || Clock.SinceMs(vkHzAt) > 2000) { vkHz = DisplayHz(); vkHzAt = Clock.Now; }
                double real = (s.FpsNum > 0 ? s.FpsNum / (double)Math.Max(1, s.FpsDen) : 59.94) * ModoFactor;
                int k = s.VfgMult;
                if (vkHz > 20 && real > 1) k = Math.Min(k, (int)Math.Floor(vkHz * 1.02 / real));
                if (k != vkDicho) { vkDicho = k; if (k < s.VfgMult) Log.Write("NVIDIA VFG: x" + s.VfgMult + " no cabe en la tele (" + vkHz.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " Hz, " + real.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " reales/s): " + (k >= 2 ? "se usa x" + k : "sin ella en este modo")); }
                return k >= 2 ? k : 0;
            }
        }
        bool VfgOn { get { return VfgK >= 2; } }

        Thread vgThread;
        readonly object vgLock = new object();
        readonly Queue<VgJob> vgJobs = new Queue<VgJob>();
        readonly AutoResetEvent vgEv = new AutoResetEvent(false);
        volatile bool vgQuit;
        volatile int vgState;                 // 0 arrancando, 1 listo, 2 fallo
        string vgWhy = "";
        int vgW, vgH, vgK, vgMode, vgInW, vgInH;
        long vgPitch;
        // (1.3.7) 4 buffers de entrada (antes 3): el trabajo de la real N lee N y N-1; con 3 la real N+2 se copiaba encima de la N-1 si el hilo de VFG
        // iba dos reales atrasado (mezcla de imagenes de otro instante = la "doble imagen")
        const int VgSlots = 4;
        long vgStartAt;                       // (1.3.7) cuando arranco el hilo (si sigue "arrancando" mucho, se reintenta)
        int vgRunFails;                       // (1.3.7) fallos seguidos del efecto
        VfxShared[] vgIn = new VfxShared[VgSlots];
        VfxShared[,] vgOut = new VfxShared[2, 3];
        ulong vgLastDone;                     // (1.3.7) ultimo trabajo hecho por CUDA
        VfxFence vgFin, vgFout;
        bool vgSaid, vgBrokenSaid;
        long vgJobsDone;
        Thread vgZombie;                      // (1.3.6) hilo anterior que no acabo en su plazo
        int vgFails; long vgRetryAt;          // (1.3.6) reintentos del arranque
        // (1.3.13; "me ha dejado de funcionar el vfg al de un rato") tras un NvVFX_Run = -1999 el contexto de CUDA del proceso queda inservible
        // (no se puede crear ni un flujo): solo un motor nuevo lo recupera. Con VFG ya funcionando, el motor se cierra para que se abra otro
        long vgTrabajosTotal, vgPrimero; string vgCudaPor;
        // (1.3.13, prueba contra el cierre dentro de DLSS 5, que va con calculo de CUDA dentro de la lista: los 7 cierres, con CUDA a la vez)
        // la lista del motor espera en la grafica a lo ultimo que CUDA tiene ya mandado (nunca a algo sin mandar: no puede quedarse colgada)
        long vgMandado;
        void VgSerie()
        {
            if (!s.NrSerie || !s.Nr || vgState != 1) return;
            VfxFence f = vgFout; long v = Interlocked.Read(ref vgMandado);
            if (f != null && v > 0) queue.Wait(f.Fence, (ulong)v);
        }
        bool VgPrueba { get { return s.VfgPruebaFalloS > 0 && vgPrimero != 0 && Clock.SinceMs(vgPrimero) > s.VfgPruebaFalloS * 1000.0; } }
        bool vgSaliendo;
        void VgSaleParaRecuperar()
        {
            if (vgSaliendo || vgTrabajosTotal < 150) return;   // (nunca llego a ir: otro motor tampoco; se avisa como siempre)
            vgSaliendo = true;
            try { mpvIpc.Event("switch2-fgfallo", "vfgcuda"); } catch { }   // (29-11: al lanzador, que esta salida no es un cuelgue -no quita DLSS 5-)
            Log.Write("NVIDIA VFG: CUDA ha quedado inservible (" + vgCudaPor + ") despues de " + vgTrabajosTotal + " trabajos: el motor se cierra (codigo 3) para que se abra otro y VFG vuelva");
            ThreadPool.QueueUserWorkItem(delegate
            {
                ExitCode = 3; Program.CloseWindow(); frameEvent.Set();
                Thread.Sleep(4000); TerminateProcess(GetCurrentProcess(), 3);
            });
        }

        bool VgReady { get { return vgThread != null && vgState == 1 && vgW == outW && vgH == outH; } }

        // (paint thread) true = listo para esta salida; si aun arranca, false (la real pasa sin inventar); si fallo, fmBroken
        bool VgEnsure()
        {
            int k = VfgK;
            // (1.3.6) un hilo anterior que no acabo en su plazo sigue dueño de la memoria y de las vallas: hasta que acabe no se crea otro
            // (antes su "finally" soltaba lo del nuevo: el efecto se quedaba sin imagen, "2x no se aplica")
            if (vgZombie != null) { if (vgZombie.IsAlive) return false; vgZombie = null; }
            if (vgThread != null)
            {
                if (vgState == 2)
                {
                    // (1.3.6) un fallo al cambiar de modo (la memoria del multiplicador anterior aun sin soltar) ya no deja VFG rota: se reintenta
                    // hasta 3 veces con espera creciente; solo entonces fmBroken
                    vgFails++;
                    string why = vgWhy;
                    VgRelease("fallo");
                    if (vgFails >= 3) { fmBroken = true; Log.Write("NVIDIA VFG x" + k + ": no arranca (" + why + "): sin ella"); return false; }
                    vgRetryAt = Clock.Now + (long)(vgFails * 1500 / Clock.TickMs);
                    Log.Write("NVIDIA VFG x" + k + ": no arranca (" + why + "): se reintenta (" + vgFails + "/3)");
                    return false;
                }
                // (1.3.11) tambien al cambiar la resolucion de la entrada / captura: el historial (la anterior) empieza de cero
                if (vgW == outW && vgH == outH && vgK == k && vgMode == s.VfgMode && vgInW == inW && vgInH == inH)
                {
                    if (vgState == 1) vgFails = 0;
                    // (1.3.7) un arranque que no acaba (el hilo atascado en CUDA / la memoria compartida) dejaba VFG "arrancando" para siempre: la
                    // real pasaba sin inventar sin que nada lo dijera ("2x no se aplica"). A los 10 s se da por fallido y entra en los reintentos
                    if (vgState == 0 && vgStartAt != 0 && Clock.SinceMs(vgStartAt) > 10000) { vgWhy = "el arranque no acaba (10 s)"; vgState = 2; }
                    return vgState == 1;
                }
                VgRelease("cambio de salida / entrada / multiplicador");
            }
            if (vgRetryAt != 0) { if (Clock.Now < vgRetryAt) return false; vgRetryAt = 0; }
            if (!VgPuedeArrancar()) return false;   // (2.2.1, GPU REINICIADA: no a la vez que DLSS 5 ni con la memoria justa; EngineFrenoGpu.cs)
            if (!VfxApi.Load(s.VfxDir, Program.Dir)) { fmBroken = true; Log.Write("NVIDIA VFG x" + k + ": " + VfxApi.LastWhy + ": sin ella"); return false; }
            try { FmEnsureCompute(); }
            catch (Exception ex) { fmBroken = true; Log.Write("NVIDIA VFG: la cola de calculo: " + ex.Message); return false; }
            FmhEnsure();
            vgW = outW; vgH = outH; vgK = k; vgMode = s.VfgMode; vgState = 0; vgQuit = false; vgWhy = "";
            vgInW = inW; vgInH = inH;
            vgPitch = ((long)outW * 4 + 255) & ~255L;
            lock (vgLock) vgJobs.Clear();
            vgStartAt = Clock.Now; vgRunFails = 0; vgLastDone = 0; Interlocked.Exchange(ref vgMandado, 0);   // (1.3.7) estado limpio en cada activacion (2x, 3x, 4x)
            VgResetState();   // (1.3.9) y el de la deduplicacion / el ritmo: la 1a vez y la n-esima, igual
            vgThread = new Thread(VgLoop);
            vgThread.IsBackground = true;
            vgThread.Name = "NVIDIA VFG";
            vgThread.Priority = ThreadPriority.AboveNormal;
            vgThread.Start();
            return false;
        }

        // (1.3.9) TODO lo que VFG y su deduplicacion arrastran entre activaciones. La secuencia de captura (seq) empieza de cero al reabrir la
        // fuente (despertar de la espera): las parejas (seq, repetida) de la sesion anterior seguian en el anillo y una captura nueva con el mismo
        // numero heredaba su marca (una real buena tratada como repetida = su inventada era la real, o al reves: ritmo roto = temblor)
        void VgResetState()
        {
            lock (efgCSeq) { for (int i = 0; i < efgCSeq.Length; i++) { efgCSeq[i] = -1; efgCAt[i] = 0; efgCRep[i] = false; } efgCI = 0; }
            efgLastPassedId = 0;
            for (int i = 0; i < vgRep.Length; i++) vgRep[i] = false;
            vgSkippedLate = vgSkippedRep = vgSkippedStale = 0; vgJobsDone = 0;
            vgLastCapSeq = -1;
            fmhPrevReal = 0; fmhPrevArr = 0; fmhCad = 0; fmhLag = 0;
            fmjLastContent = 0;
        }

        D3D12_PLACED_SUBRESOURCE_FOOTPRINT VgFoot()
        {
            D3D12_PLACED_SUBRESOURCE_FOOTPRINT fp = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT();
            fp.Footprint.Format = ColorFmt;
            fp.Footprint.Width = (uint)vgW; fp.Footprint.Height = (uint)vgH; fp.Footprint.Depth = 1; fp.Footprint.RowPitch = (uint)vgPitch;
            return fp;
        }

        // (RenderFrame, en la lista del motor) la real a su buffer (id % 3)
        void VgCopyReal(ID3D12Resource src, ulong id)
        {
            // (1.3.7, DEDUP; curSeq = la captura de esta real) (1.3.11) y filtro estricto por id de captura: la misma captura copiada otra vez cuenta
            // como repetida aunque la deduplicacion no la marcara: NvVFX_Run nunca la recibe dos veces
            vgRep[id % VgSlots] = s.VfgDedup && (EfgIsRepeatSeq(curSeq) || curSeq == vgLastCapSeq);
            vgLastCapSeq = curSeq;
            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(vgIn[id % VgSlots].Res, VgFoot());
            D3D12_TEXTURE_COPY_LOCATION s0 = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(src, 0);
            list.CopyTextureRegion(ref dst, 0, 0, 0, ref s0, null);
        }

        // (FmPresent, tras mandar la lista del motor de esta real) senala la copia y manda el trabajo al hilo de VFG. Devuelve el valor de
        // fmCFence de la ultima inventada
        ulong VgSubmit(int k)
        {
            ulong id = fmFrameId + 1;
            queue.Signal(vgFin.Fence, id);
            int n = fmGen ? k - 1 : 0;
            VgJob j = new VgJob(); j.Id = id; j.B = fmSet; j.K = k; j.N = n; j.Rep = vgRep[id % VgSlots];
            for (int i = 0; i < n; i++)
            {
                fmCVal++; fmCvs[i] = fmCVal;
                if (i == 0) j.Cv0 = fmCVal; else if (i == 1) j.Cv1 = fmCVal; else j.Cv2 = fmCVal;
            }
            fmFrameId = id;
            if (n > 0)
            {
                lock (vgLock) vgJobs.Enqueue(j);
                vgEv.Set();
            }
            if (!vgSaid)
            {
                vgSaid = true;
                Log.Write("NVIDIA VFG si (x" + k + ", modo " + (s.VfgMode == 0 ? "bajo" : s.VfgMode == 1 ? "medio" : "alto") + ", " + vgW + "x" + vgH + ", SDK de " + VfxApi.Dir + "; la red neuronal de NVIDIA en CUDA, sin vectores)");
            }
            return fmCVal;
        }

        void VgFail(string why)
        {
            vgWhy = why; vgState = 2;
            Log.Write("NVIDIA VFG: " + why);
        }

        // El hilo de VFG: todo lo de CUDA aqui (el contexto es del hilo)
        void VgLoop()
        {
            IntPtr stream = IntPtr.Zero;
            VfxApi.Fx fx = null;
            int cdev = -1;
            try
            {
                cdev = VfxCuda.FindDevice(gpu != null && gpu.Found ? gpu.Luid : 0);
                if (cdev < 0) { VgFail("CUDA no ve la grafica del motor (no es NVIDIA?)"); return; }
                if (!VfxCuda.MakeCurrent(cdev)) { VgFail("no se pudo activar el contexto de CUDA"); return; }
                if (VgPrueba || VfxCuda.cuStreamCreateWithPriority(out stream, 1, 0) != 0) { vgCudaPor = "no se pudo crear el flujo de CUDA"; VgFail(vgCudaPor); VgSaleParaRecuperar(); return; }
                string err;
                vgFin = VfxFence.Create(dev, out err); if (vgFin == null) { VgFail("valla de entrada: " + err); return; }
                vgFout = VfxFence.Create(dev, out err); if (vgFout == null) { VgFail("valla de salida: " + err); return; }
                long size = vgPitch * vgH;
                // (1.3.7) formato y pitch: RGBA de 8 bits (R8G8B8A8, el de ColorFmt) con el pitch alineado a 256 (el del footprint de D3D12 y el que
                // se le da a NvCVImage_Init): se comprueba aqui, antes de crear el efecto, en vez de dejar que NvVFX_Run falle sin explicacion
                if (ColorFmt != DXGI_FORMAT.R8G8B8A8_UNORM || (vgPitch & 255) != 0 || vgPitch < (long)vgW * 4) { VgFail("formato / pitch no alineados (" + ColorFmt + ", pitch " + vgPitch + ")"); return; }
                for (int i = 0; i < VgSlots; i++) { vgIn[i] = VfxShared.Create(dev, size, "VFG: real " + i, out err); if (vgIn[i] == null) { VgFail("memoria (entrada): " + err); return; } }
                int need = Math.Max(1, Math.Min(3, vgK - 1));
                for (int b = 0; b < 2; b++) for (int j = 0; j < need; j++) { vgOut[b, j] = VfxShared.Create(dev, size, "VFG: inventada " + b + "/" + j, out err); if (vgOut[b, j] == null) { VgFail("memoria (salida): " + err); return; } }
                lock (CalculoTurno) fx = VfxApi.Fx.Create(vgW, vgH, vgK, vgMode, stream, out err);
                if (fx == null) { VgFail("no se pudo crear el efecto: " + err); return; }
                Log.Write("NVIDIA VFG: efecto listo (x" + vgK + ", " + vgW + "x" + vgH + ", " + VfxCuda.Name(cdev) + ", memoria " + ((size * (VgSlots + 2 * need)) >> 20) + " MB)");
                vgState = 1;
                while (!vgQuit && !Program.Quit)
                {
                    VgJob job; bool have; int behind = 0;
                    lock (vgLock) { have = vgJobs.Count > 0; job = have ? vgJobs.Dequeue() : new VgJob(); behind = vgJobs.Count; }
                    if (!have) { vgEv.WaitOne(200); continue; }
                    // (1.3.7) sin red neuronal: una repetida (DEDUP: nunca el par (N, N) al efecto ni a su historial) o un trabajo atrasado (hay
                    // vfg_descarta_cola o mas detras: la cola supera un ciclo de captura). Sus inventadas son la propia real (sin fantasmas
                    // de un instante viejo); la valla de entrada igual se espera (la copia de la real tiene que estar hecha)
                    bool useReal = job.Rep || (s.VfgDescartaCola > 0 && behind >= s.VfgDescartaCola);
                    if (useReal) { if (job.Rep) vgSkippedRep++; else vgSkippedLate++; }
                    // (1.3.11) tan atrasado que el buffer de la anterior (o el suyo) lo puede estar pisando ya una real nueva: sin la red (mezclaria
                    // imagenes de otro instante)
                    if (!useReal && fmFrameId >= job.Id + VgSlots - 2) { useReal = true; vgSkippedStale++; if (vgSkippedStale % 100 == 1) Log.Write("NVIDIA VFG: " + vgSkippedStale + " trabajos tan atrasados que su anterior ya se pisaba: sin inventar"); }
                    // (1.3.7) la primera real tras (re)iniciar no tiene anterior (su buffer esta sin escribir: VFG mezclaba la imagen con negro / basura):
                    // su "anterior" es ella misma (las inventadas salen iguales a la real, sin parpadeo; shotChange = true)
                    bool sinPrev = job.Id <= 1;
                    ulong cur = vgIn[job.Id % VgSlots].Ptr, prev = sinPrev ? cur : vgIn[(job.Id + VgSlots - 1) % VgSlots].Ptr;
                    // (1.3.13) con el Enhanced RT completo, por turnos: su IA (DirectML) calculando a la vez que CUDA tumbaba VFG (NvVFX_Run = -1999).
                    // El turno dura hasta que la grafica acaba lo de VFG; al soltarlo se avisa a la IA de que hay hueco
                    bool turno = s.RtIa && !useReal;
                    // si la IA tiene el turno mucho rato (arrancando: ~1 s) no se la espera, que la imagen se quedaba parada: ese rato, sin inventar
                    // En ese caso ni una llamada a CUDA (ni la espera de la valla: la copia la espera D3D12): CUDA y DirectML a la vez tumban VFG
                    bool sinCuda = false;
                    if (turno && !Monitor.TryEnter(CalculoTurno, 60)) { turno = false; useReal = true; sinCuda = true; }
                    bool ok;
                    try
                    {
                        ok = sinCuda || vgFin.CudaWait(stream, job.Id) == 0;
                        for (int j = 1; j <= job.N && ok && !useReal; j++)
                        {
                            ok = !VgPrueba && fx.Bind(prev, cur, vgOut[job.B, j - 1].Ptr, (int)vgPitch) && fx.Run(j, sinPrev) && vgFout.CudaSignal(stream, job.Id * 4 + (ulong)j) == 0;
                            if (ok) Interlocked.Exchange(ref vgMandado, (long)(job.Id * 4 + (ulong)j));
                            if (!ok) { vgCudaPor = "NvVFX_Run: " + (VgPrueba ? "PRUEBA" : fx.Error); Log.Write("NVIDIA VFG: " + vgCudaPor); }
                        }
                        if (turno && ok) VfxCuda.cuStreamSynchronize(stream);
                    }
                    finally { if (turno) { Monitor.Exit(CalculoTurno); CalculoHueco.Set(); } }
                    vgLastDone = job.Id;
                    if (ok) { vgRunFails = 0; vgTrabajosTotal++; if (vgPrimero == 0) vgPrimero = Clock.Now; }
                    // la cola de calculo: tras CUDA, cada inventada a su textura y su valla (el hilo de presentacion las espera)
                    for (int j = 1; j <= job.N; j++)
                    {
                        ulong cv = j == 1 ? job.Cv0 : j == 2 ? job.Cv1 : job.Cv2;
                        fmCAi = (fmCAi + 1) % fmCAlloc.Length;
                        if (!FmWaitCompute(fmCAllocCv[fmCAi], 3000)) { VgFail("la cola de calculo no libera el allocator (3 s)"); return; }   // (1.3.7) no se reinicia un allocator en uso por la GPU
                        Hr.Check(fmCAlloc[fmCAi].Reset(), "Allocator.Reset (VFG)");
                        Hr.Check(fmCList.Reset(fmCAlloc[fmCAi], null), "List.Reset (VFG)");
                        if (ok)
                        {
                            VfxShared srcB = useReal ? vgIn[job.Id % VgSlots] : vgOut[job.B, j - 1];
                            ID3D12Resource o = fmOut[job.B, j - 1];
                            D3D12_RESOURCE_BARRIER x = D3D12_RESOURCE_BARRIER.CreateTransition(o, D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.COPY_DEST); fmCList.ResourceBarrier(1, ref x);
                            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(o, 0);
                            D3D12_TEXTURE_COPY_LOCATION src = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(srcB.Res, VgFoot());
                            fmCList.CopyTextureRegion(ref dst, 0, 0, 0, ref src, null);
                            x = D3D12_RESOURCE_BARRIER.CreateTransition(o, D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.COPY_SOURCE); fmCList.ResourceBarrier(1, ref x);
                        }
                        Hr.Check(fmCList.Close(), "Close (VFG)");
                        if (ok) { if (useReal) fmCq.Wait(vgFin.Fence, job.Id); else fmCq.Wait(vgFout.Fence, job.Id * 4 + (ulong)j); }   // (la real: tras su copia a vgIn)
                        IntPtr lp = Com.BorrowPtr(fmCList, typeof(ID3D12CommandList));
                        fmCq.ExecuteCommandLists(1, ref lp);
                        fmCq.Signal(fmCFence, cv);
                        fmCAllocCv[fmCAi] = cv;
                    }
                    vgJobsDone++;
                    // (1.3.7) un fallo suelto del efecto ya no apaga la generacion para siempre: se rehace el efecto (VgEnsure: vgState 2 = hasta 3
                    // reintentos con espera) y solo entonces, si sigue, fmBroken. Esta real ya salio con su inventada vieja (la valla se senalo)
                    if (!ok) { vgRunFails++; if (vgRunFails >= 3) { fmBroken = true; vgBrokenSaid = false; } else { vgWhy = "NvVFX_Run: " + fx.Error; vgState = 2; } }
                }
            }
            catch (Exception ex) { VgFail("fallo: " + ex.Message); }
            finally
            {
                // (todo lo de CUDA se suelta aqui, en su hilo, con la grafica ya sin usarlo: VgRelease espero antes a la grafica)
                try { if (fx != null) fx.Dispose(); } catch { }
                try { if (stream != IntPtr.Zero) { VfxCuda.cuStreamSynchronize(stream); VfxCuda.cuStreamDestroy_v2(stream); } } catch { }
                try { if (vgFin != null) vgFin.Dispose(); if (vgFout != null) vgFout.Dispose(); } catch { }
                vgFin = vgFout = null;
                for (int i = 0; i < VgSlots; i++) { try { if (vgIn[i] != null) vgIn[i].Dispose(); } catch { } vgIn[i] = null; }
                for (int b = 0; b < 2; b++) for (int j = 0; j < 3; j++) { try { if (vgOut[b, j] != null) vgOut[b, j].Dispose(); } catch { } vgOut[b, j] = null; }
            }
        }

        // Para el hilo y suelta lo de VFG (cambio de salida o de multiplicador, espera, cierre)
        void VgRelease(string why)
        {
            Thread t = vgThread;
            if (t == null) return;
            Interlocked.Exchange(ref vgMandado, 0);
            try
            {
                FmhDrain(); FmWaitCompute(fmCVal, 2000); WaitIdle();
                vgQuit = true; vgEv.Set();
                if (!t.Join(5000)) { vgZombie = t; Log.Write("NVIDIA VFG: el hilo no acaba (5 s): no se crea otro hasta que acabe"); }
            }
            catch (Exception ex) { Log.Write("NVIDIA VFG: al soltarla: " + ex.Message); }
            vgThread = null; vgState = 0; vgSaid = false; fmFrameId = 0; fmPreparedId = 0;
            VgResetState();   // (1.3.6 / 1.3.9) la cadencia y la deduplicacion empiezan de cero con el nuevo multiplicador
            Log.Write("NVIDIA VFG: soltada (" + why + ")");
        }
    }
}
