using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFsrMulti.cs - 23-11-2026 (1.2.4 ronda 6, agente FGMULTI). FSR FG x3 / x4 (y x2) LEGAL en el motor, para cualquier grafica.
    // El usuario: "podrias intentar crear un modo smooth motion 3x y 4x, con fsr y xess tambien, y haciendo que vayan muy bien y sin latencia".
    // Lo legal que habia no daba x3 / x4 fuera de RTX 50 / Intel: DLSS FG x3/x4 solo RTX 50, XeSS FG x3/x4 solo Intel (fuera, parche en
    // memoria: lo prohibe su licencia), Smooth Motion x3/x4 = parchear el driver (no), y la API de FSR FG de AMD (amd_fidelityfx_
    // framegeneration_dx12.dll, la que carga EngineFgFfx.cs) solo da UNA inventada, a mitad. Pero el codigo de la generacion de FSR 3.1 es
    // MIT: engine\CeFsrFg.dll (src\CeFsrFg, build_fsrfg.bat) es la interpolacion + flujo optico de AMD (FidelityFX SDK 1.1.4) compilada por
    // nosotros y cambiada para inventar en cualquier instante (parches\fidelityfx-fi-multi.patch): x3 = 1/3 y 2/3, x4 = 1/4, 2/4 y 3/4, todas
    // con el flujo optico y los vectores preparados de ese par (lo que no depende del instante se hace una vez).
    // Como va en el motor: con fsrfg_multi=k (y fg=0: sin DLSS-G / FSR 3 FG / XeSS FG en la cadena), en cada imagen real N, dentro de la
    // lista del motor: CeFg_Prepare con la profundidad y los vectores de la generacion (los mismos que FSR 3 FG / XeSS FG del motor:
    // mvecFg con fg_vectores=3 y depthFg con fg_profundidad) y la copia de la real (con y sin aviso) a uno de DOS juegos de texturas; al
    // presentar, en una COLA DE CALCULO ASINCRONO propia (que espera a la lista del motor en la grafica): CeFg_Generate = flujo optico
    // N-1 -> N y las k-1 inventadas a las texturas de ese juego. Un hilo de presentacion (EngineFsrMultiHilo.cs) espera a que acabe y las
    // presenta cada intervalo real / k y luego la real. Asi la FSR de N+1 (12-15 ms a 4K con x4) va a la vez que se presentan las de N: con
    // una sola cola las copias de las ultimas inventadas de N esperaban detras de ella (medido: 23,9 reales/s con x4). Sin cadena de terceros:
    // el Present es el del motor (VRR / sincronizacion como la generacion propia de la 1.2.4).
    // Claves (motor): fsrfg_multi=0|2|3|4 (de serie 0), fsrfg_multi_vsync=-1|0|1 (auto: con sincronizacion si k x las reales pasan del 90 %
    // del refresco), fsrfg_multi_prof=0|1 (1: la profundidad de la generacion, depthFg, si la hay), fsrfg_multi_dll=<ruta> (pruebas).
    partial class Settings
    {
        public int FsrMulti = 0;
        public int FsrMultiVsync = -1;
        public int FsrMultiDepth = 0;     // (2.2.1 r3: de serie 0, medido: ver FsrFgProf en EngineFgFfx.cs)
        public string FsrMultiDll = "";
        public bool FsrMultiScQueue = true;  // fsrfg_multi_cola_cadena=0|1: la cadena (y las copias a ella) en una cola de presentacion propia
        public int FsrMultiQueue = 1;     // fsrfg_multi_cola=0|1|2: cola de calculo de prioridad normal / alta (de serie) / la de la imagen (sin asincrono)
        public bool FsrMultiStill = true;   // fsrfg_multi_quieto=1|0: lo que no cambia entre las dos reales (la interfaz, el texto) va tal cual
        public float FsrMultiStillThr = 0.045f;  // fsrfg_multi_quieto_umbral: diferencia de color 0-1 (la mayor de 3x3) por debajo de la cual es "quieto"
        public float FsrMultiStillRel = 0.5f;    // fsrfg_multi_quieto_relativo: el cambio frente al contraste de alli (3x3) por debajo del cual es quieto
                                                 // (0 = sin esto). Medido x4 (todo / texto): solo umbral 0,03 1,23 / 7,4; 0,03 + 0,15 1,12 / 9,3;
                                                 // 0,03 + 0,3 1,04 / 7,3; 0,03 + 0,5 1,03 / 7,0; 0,045 + 0,3 1,03 / 5,6; 0,045 + 0,5 1,02 / 5,2 (sin guarda 1,22 / 20,0)
        public int FsrMultiHalf = -1;       // fsrfg_multi_mitad=-1|0|1: la profundidad y los vectores a FSR a la mitad (sus pasadas "de render" a 1/4 de
                                            // pixeles). -1 = con la entrada a 4K (medido: x4 -3 ms de latencia y la misma calidad); con menos, entera
        public bool FsrMultiSteps = true;   // fsrfg_multi_una=1|0: cada inventada en su lista (la 1a se enseña en cuanto esta)
        public float FsrMultiMvX = 1f, FsrMultiMvY = 1f;   // fsrfg_multi_mvx / _mvy (pruebas): factor (con signo) de los vectores que se le pasan a FSR
        public string FsrMultiCsv = "";   // fsrfg_multi_csv=<fichero> (pruebas): cada Present del hilo (real / inventada, llegada de la real, hora del Present)

        bool ApplyFsrMulti(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "fsrfg_multi": { int k = I(val); FsrMulti = k <= 1 ? 0 : Math.Min(4, k); return true; }
                case "fsrfg_multi_vsync": FsrMultiVsync = I(val); return true;
                case "fsrfg_multi_prof": FsrMultiDepth = I(val); return true;
                case "fsrfg_multi_dll": FsrMultiDll = val.Trim(); return true;
                case "fsrfg_multi_mvx": FsrMultiMvX = (float)D(val); return true;
                case "fsrfg_multi_mvy": FsrMultiMvY = (float)D(val); return true;
                case "fsrfg_multi_csv": FsrMultiCsv = val.Trim(); return true;
                case "fsrfg_multi_una": FsrMultiSteps = B(val); return true;
                case "fsrfg_multi_mitad": FsrMultiHalf = I(val); return true;
                case "fsrfg_multi_quieto": FsrMultiStill = B(val); return true;
                case "fsrfg_multi_quieto_umbral": FsrMultiStillThr = (float)Math.Max(0.001, Math.Min(0.5, D(val))); return true;
                case "fsrfg_multi_quieto_relativo": FsrMultiStillRel = (float)Math.Max(0, Math.Min(10, D(val))); return true;
                case "fsrfg_multi_cola": FsrMultiQueue = Math.Max(0, Math.Min(2, I(val))); return true;
                case "fsrfg_multi_cola_cadena": FsrMultiScQueue = B(val); return true;
            }
            return ApplyFsrMultiDump(key, val);   // (pruebas: EngineFsrMultiVolcado.cs)
        }
    }

    unsafe partial class Engine
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CeFgVersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CeFgCreateFn(IntPtr dev, int dispW, int dispH, int maxRW, int maxRH, int fmt, int flags, out IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CeFgPrepareFn(IntPtr ctx, IntPtr list, IntPtr depth, IntPtr mvec, int rw, int rh, float sx, float sy, float dtMs, ulong frameId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CeFgGenerateFn(IntPtr ctx, IntPtr list, IntPtr color, int colorState, int n, IntPtr* outs, int outState, float* times, int reset, ulong frameId, float dtMs, int rw, int rh);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CeFgStepFn(IntPtr ctx, IntPtr list, IntPtr color, int colorState, IntPtr output, int outState, float t, int flags, int reset, ulong frameId, float dtMs, int rw, int rh);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void CeFgDestroyFn(IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)] delegate int CeFgErrFn(System.Text.StringBuilder buf, int len);

        IntPtr fmLib, fmCtx;
        CeFgCreateFn fmCreate; CeFgPrepareFn fmPrepare; CeFgGenerateFn fmGenerate; CeFgStepFn fmStep; CeFgDestroyFn fmDestroy; CeFgErrFn fmErr;
        bool fmBroken, fmSaid, fmLoadTried;
        int fmW, fmH;
        ulong fmFrameId, fmPreparedId;          // fmPreparedId = la imagen real que se preparo en esta RenderFrame (0 = ninguna)
        readonly ulong[] fmPrepCv = new ulong[2];   // por juego de lo preparado (frameId & 1): el calculo que lo lee
        long fmLastRealAt;
        long fmGens, fmFrames;
        bool fmHold;                            // RenderFrame no la ha copiado a la cadena: lo hace el hilo
        bool fmGen;                             // esta imagen lleva inventadas
        bool fmReset;                           // corte / sin preparar: FSR sin inventar (solo guarda la actual como anterior)
        int fmSet;                              // el juego de texturas de esta real (0/1)
        long fmContent, fmjLastContent;
        long fmArrival;                         // la llegada de esta real (para fsrfg_multi_csv)
        // dos juegos: la entrada de FSR (la real sin aviso), la real a enseñar (con aviso si lo hay) y las k-1 inventadas
        readonly ID3D12Resource[] fmSrc = new ID3D12Resource[2], fmReal = new ID3D12Resource[2];
        readonly ID3D12Resource[,] fmOut = new ID3D12Resource[2, 3];
        int fmTexW, fmTexH;
        // la cola de calculo asincrono y lo suyo
        ID3D12CommandQueue fmCq;
        ID3D12Fence fmCFence;
        ulong fmCVal;
        readonly ID3D12CommandAllocator[] fmCAlloc = new ID3D12CommandAllocator[10];
        readonly ulong[] fmCAllocCv = new ulong[10];
        readonly ulong[] fmCvs = new ulong[3];   // (la valla de cada inventada de esta real, en la cola de calculo)
        int fmCAi;
        ID3D12GraphicsCommandList fmCList;
        readonly AutoResetEvent fmCEv = new AutoResetEvent(false);

        bool FmWanted() { return (s.FsrMulti >= 2 || VfgOn) && !s.Fg && !fmBroken; }   // (1.3.5 ronda 13, INTEGRA: VfgOn = NVIDIA VFG por este mismo camino, EngineFgVfgPres.cs)

        // fsrfg_multi_mitad=1: profundidad (la mas cercana de cada 2x2) y vectores (los de esa muestra, en px de la entrada) a la mitad
        const string FmHalfShader = @"
cbuffer C : register(b0) { uint W, H, IW, IH; uint4 P1, P2, P3; }
Texture2D<float> D : register(t0);
Texture2D<float2> M : register(t1);
RWTexture2D<float> OD : register(u0);
RWTexture2D<float2> OM : register(u1);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int2 b = int2(id.xy) * 2;
    float best = 2; float2 mv = 0;
    [unroll] for (int y = 0; y < 2; y++) [unroll] for (int x = 0; x < 2; x++)
    {
        int2 p = min(b + int2(x, y), int2(IW - 1, IH - 1));
        float d = D[p];
        if (d < best) { best = d; mv = M[p]; }
    }
    OD[id.xy] = best; OM[id.xy] = mv;
}";
        ID3D12PipelineState psoFmHalf;
        ID3D12DescriptorHeap fmHalfHeap;
        IntPtr fmHalfHeapPtr;
        D3D12_CPU_DESCRIPTOR_HANDLE fmHalfCpu0;
        D3D12_GPU_DESCRIPTOR_HANDLE fmHalfGpu0;
        const int FmHalfSlots = 4;
        int fmHalfSlot;
        ID3D12Resource[] fmHalfD = new ID3D12Resource[2], fmHalfM = new ID3D12Resource[2];   // (por frameId & 1, como lo preparado)
        int fmHalfW, fmHalfH;

        // En la lista del motor, antes de preparar: las dos a la mitad (juego id & 1). Devuelve false si no se pudo (va a tamaño entero)
        bool FmRecordHalf(ID3D12Resource dp, ID3D12Resource mv, ulong id, out ID3D12Resource hd, out ID3D12Resource hm, out int hw, out int hh)
        {
            hd = hm = null; hw = (inW + 1) / 2; hh = (inH + 1) / 2;
            if (psoFmHalf == null)
            {
                psoFmHalf = Pso(CompileCs("fsrfgmitad", FmHalfShader));
                D3D12_DESCRIPTOR_HEAP_DESC hdsc = new D3D12_DESCRIPTOR_HEAP_DESC();
                hdsc.Type = D3D12_DESCRIPTOR_HEAP_TYPE.CBV_SRV_UAV;
                hdsc.NumDescriptors = (uint)(FmHalfSlots * Shaders.TableSize);
                hdsc.Flags = D3D12_DESCRIPTOR_HEAP_FLAGS.SHADER_VISIBLE;
                object o;
                Guid iid = typeof(ID3D12DescriptorHeap).GUID;
                Hr.Check(dev.CreateDescriptorHeap(ref hdsc, ref iid, out o), "CreateDescriptorHeap (FSR FG, mitad)");
                fmHalfHeap = (ID3D12DescriptorHeap)o;
                fmHalfHeapPtr = Com.BorrowPtr(fmHalfHeap, typeof(ID3D12DescriptorHeap));
                fmHalfHeap.GetCPUDescriptorHandleForHeapStart(out fmHalfCpu0);
                fmHalfHeap.GetGPUDescriptorHandleForHeapStart(out fmHalfGpu0);
            }
            if (fmHalfW != hw || fmHalfH != hh || fmHalfD[0] == null)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (fmHalfD[i] != null) Bury(fmHalfD[i]);
                    if (fmHalfM[i] != null) Bury(fmHalfM[i]);
                    fmHalfD[i] = Tex(DXGI_FORMAT.R32_FLOAT, hw, hh, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "FSR FG: profundidad a la mitad " + i);
                    fmHalfM[i] = Tex(DXGI_FORMAT.R16G16_FLOAT, hw, hh, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "FSR FG: vectores a la mitad " + i);
                }
                fmHalfW = hw; fmHalfH = hh;
            }
            int b = (int)(id & 1);
            hd = fmHalfD[b]; hm = fmHalfM[b];
            // los descriptores en un anillo (los de la imagen anterior pueden estar aun en uso)
            fmHalfSlot = (fmHalfSlot + 1) % FmHalfSlots;
            int baseSlot = fmHalfSlot * Shaders.TableSize;
            D3D12_SHADER_RESOURCE_VIEW_DESC sd = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(DXGI_FORMAT.R32_FLOAT);
            dev.CreateShaderResourceView(dp, &sd, fmHalfCpu0.Offset(baseSlot + 0, inc));
            D3D12_SHADER_RESOURCE_VIEW_DESC md = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(DXGI_FORMAT.R16G16_FLOAT);
            dev.CreateShaderResourceView(mv, &md, fmHalfCpu0.Offset(baseSlot + 1, inc));
            for (int i = 2; i < U0; i++) dev.CreateShaderResourceView(dp, &sd, fmHalfCpu0.Offset(baseSlot + i, inc));
            D3D12_UNORDERED_ACCESS_VIEW_DESC ud = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(DXGI_FORMAT.R32_FLOAT);
            dev.CreateUnorderedAccessView(hd, null, &ud, fmHalfCpu0.Offset(baseSlot + U0, inc));
            D3D12_UNORDERED_ACCESS_VIEW_DESC um = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(DXGI_FORMAT.R16G16_FLOAT);
            dev.CreateUnorderedAccessView(hm, null, &um, fmHalfCpu0.Offset(baseSlot + U0 + 1, inc));
            D3D12_RESOURCE_BARRIER x;
            x = D3D12_RESOURCE_BARRIER.CreateTransition(hd, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS); list.ResourceBarrier(1, ref x);
            x = D3D12_RESOURCE_BARRIER.CreateTransition(hm, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS); list.ResourceBarrier(1, ref x);
            uint* c = stackalloc uint[16];
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)hw; c[1] = (uint)hh; c[2] = (uint)inW; c[3] = (uint)inH;
            list.SetDescriptorHeaps(1, ref fmHalfHeapPtr);
            list.SetComputeRootSignature(rootSig);
            list.SetPipelineState(psoFmHalf);
            list.SetComputeRootDescriptorTable(1, fmHalfGpu0.Offset(baseSlot, inc));
            list.SetComputeRoot32BitConstants(0, 4, c, 0);
            list.Dispatch(Groups(hw, 16), Groups(hh, 8), 1);
            x = D3D12_RESOURCE_BARRIER.CreateTransition(hd, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE); list.ResourceBarrier(1, ref x);
            x = D3D12_RESOURCE_BARRIER.CreateTransition(hm, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE); list.ResourceBarrier(1, ref x);
            return true;
        }
        int fmRW, fmRH;   // el tamaño "de render" que se le pasa a FSR en esta real (la entrada o su mitad)

        // (23-11, medido) LO QUIETO: la interpolacion de FSR reparte los vectores "hacia delante" (cada punto escribe el suyo donde estara en el
        // instante) y lo que se mueve detras de la interfaz quieta (el texto, el minimapa de una consola: no hay imagen sin interfaz) le pisa
        // el vector: el texto salia arrastrado (error 25 de media, 55-61 con la camara rapida, frente a 0,3-0,5 de DLSS-G). Despues de FSR, en
        // cada inventada: donde las dos reales son iguales (la mayor diferencia de 3x3 por debajo del umbral) va la mezcla de las dos en su
        // instante, con un borde suave hasta 2 x el umbral. Lo que se mueve no cambia
        const string FmStillShader = @"
cbuffer C : register(b0) { uint W, H, P0, P1; float T, Thr, Rel, P3; uint4 Q2, Q3; }
Texture2D<float4> Prev : register(t0);
Texture2D<float4> Cur : register(t1);
RWTexture2D<unorm float4> Out : register(u0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float d = 0, lo = 1, hi = 0;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 p = clamp(int2(id.xy) + int2(x, y), int2(0, 0), int2(W - 1, H - 1));
        float3 c = Cur[p].rgb;
        float3 e = abs(Prev[p].rgb - c);
        d = max(d, max(e.r, max(e.g, e.b)));
        float l = dot(c, float3(0.2126, 0.7152, 0.0722));
        lo = min(lo, l); hi = max(hi, l);
    }
    // quieto = cambia poco Y poco para lo que hay alli: con detalle (texto, bordes) un cambio pequeño es quieto; lo liso o de poco contraste
    // que se mueve cambia lo mismo que su contraste (no es quieto: lo hace FSR). Medido: solo con el umbral, el fondo empeoraba (0,89 -> 1,43)
    float w = (1 - smoothstep(Thr, 2 * Thr, d)) * (Rel > 0 ? 1 - smoothstep(Rel, 2 * Rel, d / max(hi - lo, 0.001)) : 1);
    if (w <= 0) return;
    float3 m = lerp(Prev[id.xy].rgb, Cur[id.xy].rgb, T);
    Out[id.xy] = float4(lerp(Out[id.xy].rgb, m, w), 1);
}";
        ID3D12PipelineState psoFmStill;
        ID3D12DescriptorHeap fmStillHeap;
        IntPtr fmStillHeapPtr;
        D3D12_CPU_DESCRIPTOR_HANDLE fmStillCpu0;
        D3D12_GPU_DESCRIPTOR_HANDLE fmStillGpu0;
        const int FmStillSlots = 12;   // (anillo: 3 inventadas x 4 reales en vuelo)
        int fmStillSlot;
        bool fmPrevSrcOk;              // fmSrc del otro juego es la real de justo antes (para lo quieto)

        // En la lista de calculo, con out en UNORDERED_ACCESS tras FSR: lo quieto de prev -> cur en el instante t
        void FmRecordStill(ID3D12GraphicsCommandList cl, ID3D12Resource prev, ID3D12Resource cur, ID3D12Resource output, float t)
        {
            if (psoFmStill == null)
            {
                psoFmStill = Pso(CompileCs("fsrfgquieto", FmStillShader));
                D3D12_DESCRIPTOR_HEAP_DESC hdsc = new D3D12_DESCRIPTOR_HEAP_DESC();
                hdsc.Type = D3D12_DESCRIPTOR_HEAP_TYPE.CBV_SRV_UAV;
                hdsc.NumDescriptors = (uint)(FmStillSlots * Shaders.TableSize);
                hdsc.Flags = D3D12_DESCRIPTOR_HEAP_FLAGS.SHADER_VISIBLE;
                object o;
                Guid iid = typeof(ID3D12DescriptorHeap).GUID;
                Hr.Check(dev.CreateDescriptorHeap(ref hdsc, ref iid, out o), "CreateDescriptorHeap (FSR FG, quieto)");
                fmStillHeap = (ID3D12DescriptorHeap)o;
                fmStillHeapPtr = Com.BorrowPtr(fmStillHeap, typeof(ID3D12DescriptorHeap));
                fmStillHeap.GetCPUDescriptorHandleForHeapStart(out fmStillCpu0);
                fmStillHeap.GetGPUDescriptorHandleForHeapStart(out fmStillGpu0);
            }
            fmStillSlot = (fmStillSlot + 1) % FmStillSlots;
            int baseSlot = fmStillSlot * Shaders.TableSize;
            D3D12_SHADER_RESOURCE_VIEW_DESC sd = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(ColorFmt);
            dev.CreateShaderResourceView(prev, &sd, fmStillCpu0.Offset(baseSlot + 0, inc));
            dev.CreateShaderResourceView(cur, &sd, fmStillCpu0.Offset(baseSlot + 1, inc));
            for (int i = 2; i < U0; i++) dev.CreateShaderResourceView(cur, &sd, fmStillCpu0.Offset(baseSlot + i, inc));
            D3D12_UNORDERED_ACCESS_VIEW_DESC ud = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(ColorFmt);
            dev.CreateUnorderedAccessView(output, null, &ud, fmStillCpu0.Offset(baseSlot + U0, inc));
            dev.CreateUnorderedAccessView(output, null, &ud, fmStillCpu0.Offset(baseSlot + U0 + 1, inc));
            D3D12_RESOURCE_BARRIER x = D3D12_RESOURCE_BARRIER.CreateUav(output);
            cl.ResourceBarrier(1, ref x);
            uint* c = stackalloc uint[16];
            for (int i = 0; i < 16; i++) c[i] = 0;
            c[0] = (uint)outW; c[1] = (uint)outH; c[4] = F(t); c[5] = F(s.FsrMultiStillThr); c[6] = F(s.FsrMultiStillRel);
            cl.SetDescriptorHeaps(1, ref fmStillHeapPtr);
            cl.SetComputeRootSignature(rootSig);
            cl.SetPipelineState(psoFmStill);
            cl.SetComputeRootDescriptorTable(1, fmStillGpu0.Offset(baseSlot, inc));
            cl.SetComputeRoot32BitConstants(0, 8, c, 0);
            cl.Dispatch(Groups(outW, 16), Groups(outH, 8), 1);
        }
        bool fmRepaint;                         // esta imagen es un repintado (sin imagen nueva): solo la real, sin FSR
        bool fmNoFsr;                           // esta imagen va por el hilo sin FSR (repintado, aun sin contexto, generacion apagada)

        // En espera (EngineStandby.cs PresentBlank): con la cola de presentacion propia, la imagen negra a la cadena desde ella
        bool FmScBlank(ID3D12Resource src, uint sync, out int hr)
        {
            hr = 0;
            if (scQueue == null) return false;
            FmhDrain();
            FmhEnsure();
            hr = FmhCopyPresent(src, sync, 0, -1, Clock.Now, 0, fenceValue);
            return true;
        }

        // COLA DE PRESENTACION propia (fsrfg_multi_cola_cadena=1): la cadena se crea con ella y las copias a la cadena y los Present van por
        // ella; asi las inventadas salen a su hora aunque la cola de la imagen este ocupada (DLSS 5, la FSR de la real siguiente...)
        ID3D12CommandQueue scQueue;
        ID3D12Fence fmScFence;
        ulong fmScVal;
        ID3D12CommandQueue ScQ { get { return scQueue ?? queue; } }
        ID3D12CommandQueue FmScQueueFor()
        {
            if (!((s.FsrMulti >= 2 || VfgOn) && !s.Fg && s.FsrMultiScQueue)) return queue;
            if (scQueue == null)
            {
                object o;
                D3D12_COMMAND_QUEUE_DESC qd = new D3D12_COMMAND_QUEUE_DESC();
                qd.Type = D3D12_COMMAND_LIST_TYPE.DIRECT;
                qd.Priority = 100;
                Guid iid = typeof(ID3D12CommandQueue).GUID;
                Hr.Check(dev.CreateCommandQueue(ref qd, ref iid, out o), "CreateCommandQueue (FSR FG, presentacion)");
                scQueue = (ID3D12CommandQueue)o;
                iid = typeof(ID3D12Fence).GUID;
                Hr.Check(dev.CreateFence(0, D3D12_FENCE_FLAGS.NONE, ref iid, out o), "CreateFence (FSR FG, presentacion)");
                fmScFence = (ID3D12Fence)o;
                Log.Write("FSR FG: la cadena con su propia cola de presentacion (prioridad alta)");
            }
            return scQueue;
        }
        // ScPresent (lo que presenta el hilo de pintado): en la cola de presentacion, tras lo que ha grabado la de la imagen
        void FmScWait() { if (scQueue != null) scQueue.Wait(fence, fenceValue); }
        // WaitIdle: que la cola de presentacion tambien acabe
        void FmScIdle()
        {
            if (scQueue == null) return;
            fmScVal++;
            scQueue.Signal(fmScFence, fmScVal);
            if (fmScFence.GetCompletedValue() < fmScVal) { AutoResetEvent ev = fmWaitEvHilo ?? (fmWaitEvHilo = new AutoResetEvent(false)); fmScFence.SetEventOnCompletion(fmScVal, ev.SafeWaitHandle.DangerousGetHandle()); FenceReached(ev, fmScFence, fmScVal, 1000); }
        }
        // para la cadena de vectores del motor (ExtFgOn, EngineFgXe.cs): los mismos vectores y profundidad que FSR 3 FG / XeSS FG
        bool FmVecOn { get { return FmWanted() && !VfgOn; } }   // (VFG no usa vectores)
        int FmK { get { return FmWanted() ? (VfgOn ? VfgK : s.FsrMulti) : 1; } }
        ID3D12Resource FmVec { get { return FgVecPropiosNow ? mvecFg : FgMvec; } }
        ID3D12Resource FmDepth { get { return s.FsrMultiDepth > 0 && s.FgDepth > 0 && depthFg != null && FfxFgVecNow ? depthFg : depth; } }

        string FmErrText()
        {
            if (fmErr == null) return "";
            System.Text.StringBuilder b = new System.Text.StringBuilder(512);
            fmErr(b, 512);
            return b.ToString();
        }

        bool FmLoad()
        {
            if (fmLib != IntPtr.Zero) return true;
            if (fmLoadTried) return false;
            fmLoadTried = true;
            string p = s.FsrMultiDll.Length > 0 ? s.FsrMultiDll : Path.Combine(Program.Dir, "CeFsrFg.dll");
            if (!File.Exists(p)) { Log.Write("FSR FG x" + s.FsrMulti + ": no esta " + p + " (build_fsrfg.bat): sin ella"); return false; }
            fmLib = SrNative.LoadLibraryExW(p, IntPtr.Zero, 0x8);
            if (fmLib == IntPtr.Zero) { Log.Write("FSR FG x" + s.FsrMulti + ": " + p + " no se pudo cargar (error " + Marshal.GetLastWin32Error() + ")"); return false; }
            CeFgVersionFn ver = SrNative.Fn<CeFgVersionFn>(fmLib, "CeFg_Version");
            fmCreate = SrNative.Fn<CeFgCreateFn>(fmLib, "CeFg_Create");
            fmPrepare = SrNative.Fn<CeFgPrepareFn>(fmLib, "CeFg_Prepare");
            fmGenerate = SrNative.Fn<CeFgGenerateFn>(fmLib, "CeFg_Generate");
            fmStep = SrNative.Fn<CeFgStepFn>(fmLib, "CeFg_GenerateStep");   // (una a una: la 1a se enseña en cuanto esta; si no esta, todas juntas)
            fmDestroy = SrNative.Fn<CeFgDestroyFn>(fmLib, "CeFg_Destroy");
            fmErr = SrNative.Fn<CeFgErrFn>(fmLib, "CeFg_LastError");
            if (ver == null || fmCreate == null || fmPrepare == null || fmGenerate == null || fmDestroy == null || ver() != 1)
            { Log.Write("FSR FG x" + s.FsrMulti + ": " + p + " no es la que espera el motor (CeFg_* version 1)"); fmLib = IntPtr.Zero; return false; }
            Log.Write("FSR FG x" + s.FsrMulti + ": " + p + " (generacion de FSR 3.1 de AMD, MIT, compilada por ConsoleEnhancer para varios instantes)");
            return true;
        }

        // La cola de calculo (prioridad normal: la de la imagen y la presentacion es alta) y su lista
        void FmEnsureCompute()
        {
            if (fmCq != null) return;
            object o;
            Guid iid;
            D3D12_COMMAND_LIST_TYPE lt = s.FsrMultiQueue == 2 ? D3D12_COMMAND_LIST_TYPE.DIRECT : D3D12_COMMAND_LIST_TYPE.COMPUTE;
            if (s.FsrMultiQueue == 2) fmCq = queue;   // (pruebas: en la cola de la imagen, sin asincrono)
            else
            {
                D3D12_COMMAND_QUEUE_DESC qd = new D3D12_COMMAND_QUEUE_DESC();
                qd.Type = D3D12_COMMAND_LIST_TYPE.COMPUTE;
                qd.Priority = s.FsrMultiQueue == 1 ? 100 : 0;
                iid = typeof(ID3D12CommandQueue).GUID;
                Hr.Check(dev.CreateCommandQueue(ref qd, ref iid, out o), "CreateCommandQueue (FSR FG, calculo)");
                fmCq = (ID3D12CommandQueue)o;
            }
            iid = typeof(ID3D12CommandAllocator).GUID;
            for (int i = 0; i < fmCAlloc.Length; i++)
            {
                Hr.Check(dev.CreateCommandAllocator(lt, ref iid, out o), "CreateCommandAllocator (FSR FG, calculo)");
                fmCAlloc[i] = (ID3D12CommandAllocator)o;
            }
            iid = typeof(ID3D12GraphicsCommandList).GUID;
            Hr.Check(dev.CreateCommandList(0, lt, fmCAlloc[0], null, ref iid, out o), "CreateCommandList (FSR FG, calculo)");
            fmCList = (ID3D12GraphicsCommandList)o;
            Hr.Check(fmCList.Close(), "Close");
            iid = typeof(ID3D12Fence).GUID;
            Hr.Check(dev.CreateFence(0, D3D12_FENCE_FLAGS.NONE, ref iid, out o), "CreateFence (FSR FG, calculo)");
            fmCFence = (ID3D12Fence)o;
        }

        // Espera (CPU) a que la cola de calculo haya hecho hasta v. (1.3.7) Un evento POR HILO: el hilo de VFG y el de pintado la llamaban a la
        // vez con el mismo AutoResetEvent (fmCEv) y un SetEventOnCompletion pisaba al otro: despertares perdidos = esperas de 1 s con la imagen
        // parada. Devuelve false si no llego (con la causa si la grafica se perdio): quien va a reiniciar un allocator no debe seguir si es false
        [ThreadStatic] static AutoResetEvent fmWaitEvHilo;
        bool FmWaitCompute(ulong v, int ms)
        {
            if (v == 0 || fmCFence == null || fmCFence.GetCompletedValue() >= v) return true;
            if (fmWaitEvHilo == null) fmWaitEvHilo = new AutoResetEvent(false);
            fmCFence.SetEventOnCompletion(v, fmWaitEvHilo.SafeWaitHandle.DangerousGetHandle());
            if (!FenceReached(fmWaitEvHilo, fmCFence, v, ms))
            {
                int dr = DeviceRemovedCode();   // (1.3.6) si la grafica se perdio, la causa
                Log.Write("FSR FG: el calculo no acaba (" + ms + " ms, valla " + v + ", completada " + fmCFence.GetCompletedValue() + ")" + (dr != 0 ? ": dispositivo perdido, GetDeviceRemovedReason = " + Hr.Format(dr) : ""));
                return false;
            }
            return true;
        }

        // El contexto de AMD al tamaño de la salida (se rehace si cambia; la entrada puede ir de 720p a 4K sin rehacer)
        bool FmEnsureCtx()
        {
            if (fmCtx != IntPtr.Zero && fmW == outW && fmH == outH) return true;
            if (!FmLoad()) { fmBroken = true; return false; }
            FmEnsureCompute();
            if (fmCtx != IntPtr.Zero) { FmhDrain(); FmWaitCompute(fmCVal, 2000); WaitIdle(); fmDestroy(fmCtx); fmCtx = IntPtr.Zero; }
            long t0 = Clock.Now;
            IntPtr c;
            int r = fmCreate(Com.BorrowPtr(dev, typeof(ID3D12Device)), outW, outH, outW, outH, (int)ColorFmt, 0, out c);
            if (r != 0 || c == IntPtr.Zero)
            {
                Log.Write("FSR FG x" + s.FsrMulti + ": no se pudo crear (" + r + ": " + FmErrText() + "): sin ella");
                fmBroken = true;
                return false;
            }
            fmCtx = c; fmW = outW; fmH = outH; fmFrameId = 0;
            Log.Write("FSR FG x" + s.FsrMulti + ": contexto de AMD (interpolacion + flujo optico) a " + outW + "x" + outH + " en " + Clock.SinceMs(t0).ToString("0", IC) + " ms, " + (s.FsrMultiQueue == 2 ? "en la cola de la imagen" : "en una cola de calculo asincrono de prioridad " + (s.FsrMultiQueue == 1 ? "alta" : "normal")));
            return true;
        }

        // Los dos juegos de texturas al tamaño de la salida
        void FmEnsureTex(int k)
        {
            if (fmTexW != outW || fmTexH != outH)
            {
                FmhDrain();
                FmWaitCompute(fmCVal, 2000);
                WaitIdle();
                for (int b = 0; b < 2; b++)
                {
                    if (fmSrc[b] != null) Bury(fmSrc[b]);
                    if (fmReal[b] != null) Bury(fmReal[b]);
                    fmSrc[b] = fmReal[b] = null;
                    for (int j = 0; j < 3; j++) { if (fmOut[b, j] != null) Bury(fmOut[b, j]); fmOut[b, j] = null; }
                }
                fmTexW = outW; fmTexH = outH;
            }
            int need = Math.Max(1, Math.Min(3, k - 1));
            for (int b = 0; b < 2; b++)
            {
                if (fmSrc[b] == null) fmSrc[b] = Tex(ColorFmt, outW, outH, false, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "FSR FG: la real (entrada) " + b);
                if (fmReal[b] == null) fmReal[b] = Tex(ColorFmt, outW, outH, false, D3D12_RESOURCE_STATES.COPY_SOURCE, "FSR FG: la real (a enseñar) " + b);
                for (int j = 0; j < need; j++)
                    if (fmOut[b, j] == null) fmOut[b, j] = Tex(ColorFmt, outW, outH, true, D3D12_RESOURCE_STATES.COPY_SOURCE, "FSR FG: inventada " + (j + 1) + " / " + b);
            }
        }

        // RenderFrame, tras XeFgRecord (profundidad y vectores en NON_PIXEL_SHADER_RESOURCE en la lista del motor): lo que FSR prepara de cada
        // imagen real (profundidad y vectores dilatados, la profundidad de la anterior reconstruida) a su juego (frameId & 1)
        void FmRecordPrepare(int slot)
        {
            fmPreparedId = 0;
            if (!VfgOn && vgThread != null) VgRelease("VFG apagada o cambiada de tipo");   // (1.3.6) antes seguia con su memoria y su hilo, y al volver con otro modo empezaba con estado viejo
            if (!FmWanted() || slot < 0 || s.NoPresent) return;
            if (VfgOn)   // (1.3.5 ronda 13, INTEGRA: NVIDIA VFG, sin vectores ni profundidad; EngineFgVfgPres.cs)
            {
                try { if (VgEnsure()) fmPreparedId = fmFrameId + 1; }
                catch (Exception ex) { fmBroken = true; Log.Write("NVIDIA VFG: fallo al preparar (" + ex.Message + "): sin ella"); }
                return;
            }
            ID3D12Resource mv = FmVec, dp = FmDepth;
            if (mv == null || dp == null) return;
            try
            {
                if (!FmEnsureCtx()) return;
                ulong id = fmFrameId + 1;
                FmWaitCompute(fmPrepCv[id & 1], 200);   // (el calculo de hace dos reales aun leia este juego: casi nunca espera)
                double dt = fmLastRealAt == 0 ? 33.4 : Clock.SinceMs(fmLastRealAt);
                fmRW = inW; fmRH = inH;
                float mvs = 1f;
                if (s.FsrMultiHalf > 0 || (s.FsrMultiHalf < 0 && inW >= 3000))
                {
                    ID3D12Resource hd, hm; int hw, hh;
                    if (FmRecordHalf(dp, mv, id, out hd, out hm, out hw, out hh)) { dp = hd; mv = hm; fmRW = hw; fmRH = hh; mvs = 0.5f; }   // (los vectores siguen en px de la entrada: x 0,5)
                }
                int r = fmPrepare(fmCtx, Com.BorrowPtr(list, typeof(ID3D12GraphicsCommandList)), Com.BorrowPtr(dp, typeof(ID3D12Resource)), Com.BorrowPtr(mv, typeof(ID3D12Resource)),
                                  fmRW, fmRH, mvs * s.FsrMultiMvX, mvs * s.FsrMultiMvY, (float)Math.Max(1, Math.Min(100, dt)), id);
                if (r != 0) { Log.Write("FSR FG x" + s.FsrMulti + ": preparar = " + r + " (" + FmErrText() + "): sin ella"); fmBroken = true; return; }
                fmPreparedId = id;
            }
            catch (Exception ex) { fmBroken = true; Log.Write("FSR FG x" + s.FsrMulti + ": fallo al preparar (" + ex.Message + "): sin ella"); }
        }

        // RenderFrame, paso 5 (con 'show' = lo que se enseñaria): true = el hilo de FSR FG la enseña (y no se copia aqui a la cadena). En la
        // lista del motor: la real (sin aviso) como entrada de FSR y la que se enseña (con aviso), al juego libre
        bool FmTakeReal(ID3D12Resource show, int slot)
        {
            fmHold = false; fmGen = false; fmRepaint = false; fmNoFsr = true;
            if (s.NoPresent) return false;
            // Con la cola de presentacion propia TODO lo que se enseña va por el hilo (en ella): escribir la cadena desde la cola de la imagen
            // y presentar en la otra hacia perder la grafica (DXGI_ERROR_ACCESS_DENIED, medido 23-11 en las primeras imagenes, antes de FSR)
            bool fsr = FmWanted() && (VfgOn ? VgReady : fmCtx != IntPtr.Zero) && slot >= 0;
            // (1.3.5 ronda 13) con De-Vignette la imagen final ya hecha es dvTex: tambien de ella salen las inventadas
            bool showFinal = ReferenceEquals(show, final) || (dvShowFinal && ReferenceEquals(show, dvTex));
            ID3D12Resource fsrIn = ReferenceEquals(show, dvTex) && showFinal ? show : final;
            if (scQueue == null && !fsr) return false;
            int k = FmK;
            try
            {
                FmEnsureTex(k);
                int b = (fmSet + 1) % 2;
                // que el hilo de presentacion ya haya mandado las copias de este juego (las de hace dos reales)
                if (!FmhSetFree(b, 250)) { Log.Write("FSR FG: el hilo de presentacion va tarde (250 ms): se espera"); FmhSetFree(b, 1000); }
                fmSet = b;
                // (1.3.13) "mandada" no es "leida": la cola de la imagen no pisa este juego hasta que la de presentacion lo haya copiado
                if (scQueue != null && fmhFence != null && fmhSetFence[b] != 0) queue.Wait(fmhFence, fmhSetFence[b]);
                D3D12_RESOURCE_BARRIER x;
                if (fsr && VfgOn) VgCopyReal(fsrIn, fmFrameId + 1);   // (1.3.5 ronda 13, INTEGRA: la real al buffer que ve CUDA)
                else if (fsr)
                {
                    // (el calculo de la real anterior lee este juego como "la de antes" para lo quieto: que haya acabado; casi nunca espera)
                    FmWaitCompute(fmCVal, 200);
                    x = D3D12_RESOURCE_BARRIER.CreateTransition(fmSrc[b], D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.COPY_DEST); list.ResourceBarrier(1, ref x);
                    list.CopyResource(fmSrc[b], fsrIn);
                    x = D3D12_RESOURCE_BARRIER.CreateTransition(fmSrc[b], D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE); list.ResourceBarrier(1, ref x);
                }
                x = D3D12_RESOURCE_BARRIER.CreateTransition(fmReal[b], D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.COPY_DEST); list.ResourceBarrier(1, ref x);
                list.CopyResource(fmReal[b], show);
                x = D3D12_RESOURCE_BARRIER.CreateTransition(fmReal[b], D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.COPY_SOURCE); list.ResourceBarrier(1, ref x);
            }
            catch (Exception ex) { fmBroken = true; Log.Write("FSR FG x" + k + ": fallo (" + ex.Message + "): se sigue sin ella"); return false; }
            fmHold = true;
            fmRepaint = slot < 0;
            fmNoFsr = !fsr;
            if (!fsr) fmPrevSrcOk = false;
            fmArrival = slot >= 0 ? slotArrival[slot] : Clock.Now;
            fmContent = slot >= 0 ? EfgContentOf(slot) : fmArrival;   // (pruebas: la hora del contenido, para el analizador)
            // inventadas solo con esta imagen preparada, una anterior (la 1a solo se guarda), sin corte y sin aviso encima (las inventadas no
            // lo llevarian: parpadearia)
            fmReset = fmPreparedId == 0 || frameReset || fmFrameId == 0;
            fmGen = fsr && !fmReset && showFinal;
            return true;
        }

        // Run (FmPresent, EngineFsrMultiHilo.cs): en la cola de calculo, tras la lista del motor de esta real (mainFence): el flujo optico y
        // las k-1 inventadas de FSR al juego fmSet (o, sin inventar, solo que FSR guarde la actual como anterior). Devuelve el valor de su valla
        ulong FmSubmitGenerate(int k, ulong mainFence)
        {
            int b = fmSet;
            int n = fmGen ? k - 1 : 1;
            double dt = fmLastRealAt == 0 ? 33.4 : Clock.SinceMs(fmLastRealAt);
            ulong id = fmPreparedId != 0 ? fmPreparedId : fmFrameId + 1;
            bool steps = fmStep != null && s.FsrMultiSteps && n > 1;
            int lists = steps ? n : 1;
            D3D12_RESOURCE_BARRIER x;
            for (int L = 0; L < lists; L++)
            {
                fmCAi = (fmCAi + 1) % fmCAlloc.Length;
                if (!FmWaitCompute(fmCAllocCv[fmCAi], 1000)) throw new Exception("la cola de calculo no libera el allocator (1 s): no se reinicia en uso");   // (1.3.7) antes se reiniciaba aun en uso por la GPU
                Hr.Check(fmCAlloc[fmCAi].Reset(), "Allocator.Reset (FSR FG, calculo)");
                Hr.Check(fmCList.Reset(fmCAlloc[fmCAi], null), "List.Reset (FSR FG, calculo)");
                int j0 = steps ? L : 0, j1 = steps ? L + 1 : n;
                for (int j = j0; j < j1; j++) { x = D3D12_RESOURCE_BARRIER.CreateTransition(fmOut[b, j], D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS); fmCList.ResourceBarrier(1, ref x); }
                IntPtr cl = Com.BorrowPtr(fmCList, typeof(ID3D12GraphicsCommandList)), src = Com.BorrowPtr(fmSrc[b], typeof(ID3D12Resource));
                int r;
                if (steps)
                    r = fmStep(fmCtx, cl, src, (int)D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, Com.BorrowPtr(fmOut[b, L], typeof(ID3D12Resource)), (int)D3D12_RESOURCE_STATES.UNORDERED_ACCESS,
                               (float)(L + 1) / k, (L == 0 ? 1 : 0) | (L == n - 1 ? 2 : 0), fmReset ? 1 : 0, id, (float)Math.Max(1, Math.Min(100, dt)), fmRW > 0 ? fmRW : inW, fmRH > 0 ? fmRH : inH);
                else
                {
                    IntPtr* outs = stackalloc IntPtr[4];
                    float* times = stackalloc float[4];
                    for (int j = 0; j < n; j++) { outs[j] = Com.BorrowPtr(fmOut[b, j], typeof(ID3D12Resource)); times[j] = fmGen ? (float)(j + 1) / k : 0.5f; }
                    r = fmGenerate(fmCtx, cl, src, (int)D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, n, outs, (int)D3D12_RESOURCE_STATES.UNORDERED_ACCESS, times,
                                   fmReset ? 1 : 0, id, (float)Math.Max(1, Math.Min(100, dt)), fmRW > 0 ? fmRW : inW, fmRH > 0 ? fmRH : inH);
                }
                if (r == 0 && fmGen && s.FsrMultiStill && fmPrevSrcOk)
                    for (int j = j0; j < j1; j++) FmRecordStill(fmCList, fmSrc[1 - b], fmSrc[b], fmOut[b, j], (float)(j + 1) / k);
                for (int j = j0; j < j1; j++) { x = D3D12_RESOURCE_BARRIER.CreateTransition(fmOut[b, j], D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.COPY_SOURCE); fmCList.ResourceBarrier(1, ref x); }
                Hr.Check(fmCList.Close(), "Close (FSR FG, calculo)");
                if (r != 0) throw new InvalidOperationException("CeFg_Generate = " + r + " (" + FmErrText() + ")");
                if (L == 0) fmCq.Wait(fence, mainFence);   // (en la grafica: tras la lista del motor de esta real; la CPU no espera)
                IntPtr lp = Com.BorrowPtr(fmCList, typeof(ID3D12CommandList));
                fmCq.ExecuteCommandLists(1, ref lp);
                fmCVal++;
                fmCq.Signal(fmCFence, fmCVal);
                fmCAllocCv[fmCAi] = fmCVal;
                for (int j = j0; j < j1; j++) fmCvs[j] = fmCVal;
            }
            fmFrameId = id;
            fmPrepCv[id & 1] = fmCVal;
            fmPrevSrcOk = true;   // (fmSrc[b] es la real de esta: para lo quieto de la siguiente, que usa el otro juego)
            if (!fmSaid)
            {
                fmSaid = true;
                Log.Write("FSR FG si (x" + k + ", interpolacion de FSR 3.1 en " + (k == 2 ? "1/2" : k == 3 ? "1/3 y 2/3" : "1/4, 2/4 y 3/4") + " con un flujo optico por real, en la cola de calculo" +
                          (steps ? ", una a una" : "") + "; vectores " + (ReferenceEquals(FmVec, mvecFg) ? "de la generacion" : "del motor") + ", profundidad " + (ReferenceEquals(FmDepth, depthFg) ? "de la generacion" : "plana") + ")");
            }
            return fmCVal;
        }

        // (1.2.4 ronda 6) Rota en esta sesion: el lanzador lo sabe una vez (switch2-fsrmulti rota N) y pasa a otro camino. Desde EventTick
        bool fmBrokenSaid;
        void FmFailTick()
        {
            if (fmBrokenSaid || !fmBroken || (s.FsrMulti < 2 && !VfgOn) || mpvIpc == null) return;
            if (VfgOn) { if (mpvIpc.Event("switch2-fgfallo", "vfg") > 0) { fmBrokenSaid = true; Log.Write("NVIDIA VFG: rota, avisado el lanzador"); } return; }   // (1.3.5 ronda 13, INTEGRA)
            if (mpvIpc.Event("switch2-fsrmulti", "rota", s.FsrMulti.ToString(IC)) > 0) { fmBrokenSaid = true; Log.Write("FSR FG multiple: rota, avisado el lanzador"); }
        }

        // En espera (EngineStandby.cs): el contexto de AMD y las texturas fuera (al despertar se rehacen con la 1a real)
        void FmRelease(string why)
        {
            if (vgThread != null) VgRelease(why);   // (1.3.5 ronda 13, INTEGRA: NVIDIA VFG)
            if (fmCtx == IntPtr.Zero && fmSrc[0] == null) return;
            try
            {
                FmhDrain(); FmWaitCompute(fmCVal, 2000); WaitIdle();
                if (fmCtx != IntPtr.Zero) fmDestroy(fmCtx);
                fmCtx = IntPtr.Zero; fmFrameId = 0; fmPreparedId = 0;
                for (int b = 0; b < 2; b++)
                {
                    if (fmSrc[b] != null) Bury(fmSrc[b]);
                    if (fmReal[b] != null) Bury(fmReal[b]);
                    fmSrc[b] = fmReal[b] = null;
                    for (int j = 0; j < 3; j++) { if (fmOut[b, j] != null) Bury(fmOut[b, j]); fmOut[b, j] = null; }
                    if (fmHalfD[b] != null) Bury(fmHalfD[b]);
                    if (fmHalfM[b] != null) Bury(fmHalfM[b]);
                    fmHalfD[b] = fmHalfM[b] = null;
                }
                fmTexW = fmTexH = 0; fmHalfW = fmHalfH = 0;
                Log.Write("FSR FG: soltada (" + why + ")");
            }
            catch (Exception ex) { Log.Write("FSR FG: al soltarla: " + ex.Message); }
        }

        string FmBench() { return VfgOn ? "	vfg=x" + s.VfgMult + " inventadas=" + fmGens + " reales=" + fmFrames + (fmBroken ? " rota" : "") + FmhBench() : s.FsrMulti >= 2 ? "\tfsrfg_multi=x" + s.FsrMulti + " inventadas=" + fmGens + " reales=" + fmFrames + (fmBroken ? " rota" : "") + FmhBench() : ""; }
    }
}
