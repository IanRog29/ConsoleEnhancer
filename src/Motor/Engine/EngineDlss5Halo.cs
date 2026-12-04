using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineDlss5Halo.cs - 30-11-2026 (2.1.2). El halo de DLSS 5. C# 5
    //
    // El usuario: "el efecto halo (aureolas claras / oscuras alrededor de bordes con contraste, personajes contra el cielo o luces) sigue
    // viendose con DLSS 5". Medido (2.1.2, _agente_212\tools\halo.exe: en las zonas lisas junto a un borde fuerte, cuanto cambia el brillo
    // respecto al mismo liso a 28 px del borde) con tres videos 4K y GTA V 1080p, DLSS 5 al 60 % y al 100 %, sin y con el limitador NrHalo:
    //  - no es el enfoque: con captura 4K el CAS va a 0 y con DLSS SR transformer tambien (motor_nitidez_transformer=0);
    //  - el limitador NrHalo (1.3.6) solo mira 1,5 texeles: quita la linea fina pegada al borde (sobre 2,28 -> 1,67) pero no la aureola, que
    //    tiene 10-30 px: es DLSS 5 mismo, que aclara (y algo oscurece) lo liso junto al borde (tono / estructura del modelo: con tono 1,0 la
    //    aureola baja un 11 %, con estructura 0,7 un 10 %, sin antiparpadeo un 4 %); con la entrada reducida (60 %) la aureola crece un 30 %
    //    (0,74 -> 0,96 niveles de media, p99 3 -> 4) porque la correccion se amplia;
    // Arreglo (dlss5_quitahalo=0..1, de serie 0,85): la correccion de DLSS 5 (salida - entrada, a su tamaño) se parte en lo de cada zona
    // (media ancha de la correccion, de bloques con luma parecida y SIN bordes: lo que DLSS 5 cambia el tono de ese lado del borde) y lo
    // fino. Solo en lo LISO de la entrada (3x3 casi sin cambio) y CERCA de un borde fuerte (dos bloques) lo fino se quita en esa fuerza: el
    // tono del lado se queda, la aureola no. Lo que tiene textura (el detalle que añade DLSS 5) y el propio borde (su suavizado) no se tocan.
    // Medido (prototipo con los mismos volcados): aureola -55 a -67 % en los 4K (p99 4 -> 1,6), -22 % en GTA V 1080p; detalle 0 a -1 %,
    // bordes iguales. Tres pasadas en la grafica: bloques (1/7 del tamaño de DLSS 5), media del lado, y la correccion en su sitio.
    // dlss5_quitahalo=0 = como la 2.1.1.
    partial class Settings
    {
        public float NrHaloFix = 0.85f;     // dlss5_quitahalo: cuanto de lo fino se quita en lo liso junto a los bordes (0 = nada, como antes)
        public int NrHaloBlock = 0;         // dlss5_quitahalo_bloque: px de DLSS 5 por bloque (0 = auto: ~12 px de una imagen 4K)
        public float NrHaloFlat0 = 0.01f, NrHaloFlat1 = 0.03f;   // dlss5_quitahalo_liso=a,b: rango 3x3 de luma (0-1) de "liso" a "con textura"

        // (2.1.2, PERFILES) dlss5_reevaluar_ms: tras un cambio de combinacion (perfil de juego, generacion, RT...) y ese tiempo sin mas cambios,
        // el calculo de lo que cabe, callado (EngineDlss5.cs CalEmpiezaCallado, EngineAdapta.cs). 0 = como la 2.1.1 (fijo jugando)
        public int NrReevalMs = 2500;
        // (2.1.3, ESCALA) dlss5_vuelta: jugando, lo bajado por debajo de lo calculado vuelve solo con 15 s de grafica holgada (EngineAdapta.cs AdaptaVuelta)
        public bool NrVuelta = true;
        // (2.2.1) dlss5_cal_mediana: el calculo de lo que cabe con la mediana (sin calentamiento ni segundos de reloj bajo); 0 = el peor (2.2.0)
        public bool NrCalMediana = true;
        // (2.2.1) dlss5_monotono: la escala aprendida con mas pasadas nunca por encima de la de menos pasadas (ni con Enhanced RT por encima de sin el)
        public bool NrMonotono = true;
        // (2.2.1, GPU REINICIADA) freno_gpu_ms: una imagen con mas grafica que esto (o el pintado parado con la GPU atrasada) baja DLSS 5 al
        // momento a su suelo y 1 pasada, antes de que Windows reinicie el driver (TDR a los 2 s). 0 = sin freno
        public int FrenoGpuMs = 250;
        public int FrenoGpuArranqueMs = 1500;   // (2.2.1 r2, EngineFrenoGpu.cs: en los 3 s tras crear DLSS 5)
        // (2.2.1) vram_guardia: con la memoria de la grafica casi llena (DXGI: uso > 96 % del presupuesto) no se sube DLSS 5 ni se arranca VFG y,
        // si sigue llena, se frena como arriba. 0 = como la 2.2.0
        public bool VramGuardia = true;
        // (2.2.1) vfg_tras_dlss5_ms: NVIDIA VFG (CUDA) no arranca hasta este tiempo despues de crear DLSS 5 (los dos a la vez: el reinicio del driver)
        public int VfgTrasD5Ms = 2500;

        bool ApplyNrHalo(string key, string val)
        {
            switch (key)
            {
                case "dlss5_vuelta": NrVuelta = val.Trim() != "0"; return true;
                case "dlss5_cal_mediana": NrCalMediana = val.Trim() != "0"; return true;      // (2.2.1, EngineDlss5.cs CalTick)
                case "dlss5_monotono": NrMonotono = val.Trim() != "0"; return true;          // (2.2.1, EngineAdaptaMonotono.cs)
                case "freno_gpu_ms": { int n; if (int.TryParse(val.Trim(), out n)) FrenoGpuMs = Math.Max(0, Math.Min(1500, n)); return true; }   // (2.2.1, EngineFrenoGpu.cs)
                case "freno_gpu_arranque_ms": { int n; if (int.TryParse(val.Trim(), out n)) FrenoGpuArranqueMs = Math.Max(250, Math.Min(1900, n)); return true; }
                case "vram_guardia": VramGuardia = val.Trim() != "0"; return true;           // (2.2.1, EngineFrenoGpu.cs)
                case "vfg_tras_dlss5_ms": { int n; if (int.TryParse(val.Trim(), out n)) VfgTrasD5Ms = Math.Max(0, Math.Min(10000, n)); return true; }   // (2.2.1)
                case "dlss5_reevaluar_ms": { int n; if (int.TryParse(val.Trim(), out n)) NrReevalMs = Math.Max(0, Math.Min(60000, n)); return true; }
                case "dlss5_quitahalo": { double d; if (double.TryParse(val.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) NrHaloFix = (float)Math.Max(0, Math.Min(1, d)); return true; }
                case "dlss5_quitahalo_bloque": { int n; if (int.TryParse(val.Trim(), out n)) NrHaloBlock = Math.Max(0, Math.Min(24, n)); return true; }
                case "dlss5_quitahalo_liso":
                    {
                        string[] p = val.Split(',');
                        double a, b;
                        if (p.Length >= 2 && double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b) && b > a)
                        { NrHaloFlat0 = (float)Math.Max(0, a); NrHaloFlat1 = (float)Math.Min(1, b); }
                        return true;
                    }
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        const int TNrH0 = TNr + 15, TNrH1 = TNr + 16, TNrH2 = TNr + 17;   // (Engine.cs: TablesCount = ... + 50; las de RtIa / Sierra van detras)

        // Bloques: media de la correccion (rgb) y de la luma de la entrada, y el rango de luma del bloque (borde dentro)
        const string NrHqShader = @"
cbuffer C : register(b0) { uint W, H, QW, QH; uint Bk, P1, P2, P3; float K, F0, F1, Q3; uint4 Pad2; }
Texture2D<float4> I : register(t0);
Texture2D<float4> B : register(t1);
RWTexture2D<float4> Q : register(u0);
RWTexture2D<float> E : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    float3 Lw = float3(0.2126, 0.7152, 0.0722);
    uint2 o = id.xy * Bk;
    float3 sd = 0; float sl = 0, lo = 9, hi = -9, n = 0;
    for (uint y = 0; y < Bk; y++)
        for (uint x = 0; x < Bk; x++)
        {
            uint2 p = min(o + uint2(x, y), uint2(W - 1, H - 1));
            float3 c = I.Load(int3(p, 0)).rgb;
            float l = dot(c, Lw);
            sd += B.Load(int3(p, 0)).rgb - c; sl += l; n += 1;
            lo = min(lo, l); hi = max(hi, l);
        }
    Q[id.xy] = float4(sd / n, sl / n);
    E[id.xy] = hi - lo;
}";
        // La correccion de cada zona: media 9x9 bloques de luma parecida y sin borde; y si hay un borde fuerte a dos bloques (prox)
        const string NrHlShader = @"
cbuffer C : register(b0) { uint W, H, QW, QH; uint Bk, P1, P2, P3; float K, F0, F1, Q3; uint4 Pad2; }
Texture2D<float4> Q : register(t0);
Texture2D<float> E : register(t1);
RWTexture2D<float4> L : register(u0);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    float li = Q.Load(int3(id.xy, 0)).w;
    int2 mx = int2(QW, QH) - 1;
    float3 acc = 0; float ws = 0, prox = 0;
    [loop] for (int y = -4; y <= 4; y++)
        [unroll] for (int x = -4; x <= 4; x++)
        {
            int2 p = clamp(int2(id.xy) + int2(x, y), int2(0, 0), mx);
            float4 q = Q.Load(int3(p, 0));
            float e = smoothstep(0.06, 0.16, E.Load(int3(p, 0)));
            float dl = q.w - li;
            float w = exp(-dl * dl * 312.5) * (1.0 - e) + 0.001;
            acc += w * q.rgb; ws += w;
            if (abs(x) <= 2 && abs(y) <= 2) prox = max(prox, e);
        }
    L[id.xy] = float4(acc / ws, prox);
}";
        // En su sitio, sobre la salida de DLSS 5 (o del antiparpadeo): en lo liso cerca de un borde, lo fino de la correccion fuera
        const string NrHfShader = @"
cbuffer C : register(b0) { uint W, H, QW, QH; uint Bk, P1, P2, P3; float K, F0, F1, Q3; uint4 Pad2; }
Texture2D<float4> I : register(t0);
Texture2D<float4> Q : register(t1);
Texture2D<float4> L : register(t2);
RWTexture2D<unorm float4> Bo : register(u0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float3 Lw = float3(0.2126, 0.7152, 0.0722);
    int2 p = int2(id.xy), mxp = int2(W, H) - 1;
    float3 c = I.Load(int3(p, 0)).rgb;
    float l = dot(c, Lw), lo = l, hi = l;
    [unroll] for (int y = -1; y <= 1; y++)
        [unroll] for (int x = -1; x <= 1; x++)
        {
            float v = dot(I.Load(int3(clamp(p + int2(x, y), int2(0, 0), mxp), 0)).rgb, Lw);
            lo = min(lo, v); hi = max(hi, v);
        }
    float flat = 1.0 - smoothstep(F0, F1, hi - lo);
    if (flat <= 0.001) return;
    float2 f = (float2(p) + 0.5) / (float)Bk - 0.5;
    int2 b = int2(floor(f)); float2 t = f - float2(b);
    int2 mq = int2(QW, QH) - 1;
    float3 acc = 0; float ap = 0, ws = 0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        int2 q = clamp(b + int2(k & 1, k >> 1), int2(0, 0), mq);
        float wb = ((k & 1) ? t.x : 1.0 - t.x) * ((k >> 1) ? t.y : 1.0 - t.y);
        float dl = Q.Load(int3(q, 0)).w - l;
        float w = wb * (exp(-dl * dl * 312.5) + 0.02);
        float4 lq = L.Load(int3(q, 0));
        acc += w * lq.rgb; ap += w * lq.a; ws += w;
    }
    float z = saturate(ap / max(ws, 1e-6) * flat * K);
    if (z <= 0.002) return;
    float3 dlo = acc / max(ws, 1e-6);
    float3 d = Bo[p].rgb - c;
    Bo[p] = float4(saturate(c + dlo + (d - dlo) * (1.0 - z)), 1);
}";
        ID3D12PipelineState psoNrHq, psoNrHl, psoNrHf;
        ID3D12Resource nrHq, nrHe, nrHl;   // bloques (correccion media + luma), su rango de luma, la correccion de la zona + prox
        int nrHb, nrHqW, nrHqH;            // como se creo (bloque en px de DLSS 5; 0 = apagado)
        ID3D12Resource nrHTarget;          // la textura que se corrige (la salida de la ultima pasada o la del antiparpadeo)
        bool nrHBroken;
        double nrHMs; int nrHN;

        bool NrHaloQuiere { get { return s.NrHaloFix > 0 && !nrHBroken; } }

        // El bloque en px de DLSS 5: ~12 px de una imagen 4K (1/320 del ancho de la entrada), a la escala de DLSS 5
        int NrHaloBloque(int w)
        {
            if (s.NrHaloBlock > 0) return s.NrHaloBlock;
            double full = Math.Max(4, Math.Min(12, Math.Round(inW / 320.0)));
            return (int)Math.Max(3, Math.Round(full * w / Math.Max(1, inW)));
        }

        // RecordDlss5, al (re)crear: src = la entrada de DLSS 5 (reducida o inColor), target = lo que lee la mezcla (afOut o la ultima salida)
        void NrHaloCrear(ID3D12Resource src, ID3D12Resource target, int w, int h)
        {
            NrHaloSoltar();
            if (!NrHaloQuiere) return;
            try
            {
                int bk = NrHaloBloque(w);
                int qw = (w + bk - 1) / bk, qh = (h + bk - 1) / bk;
                if (psoNrHq == null) psoNrHq = Pso(CompileCs("nrhalo_q", NrHqShader));
                if (psoNrHl == null) psoNrHl = Pso(CompileCs("nrhalo_l", NrHlShader));
                if (psoNrHf == null) psoNrHf = Pso(CompileCs("nrhalo_f", NrHfShader));
                nrHq = Tex(DXGI_FORMAT.R16G16B16A16_FLOAT, qw, qh, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "DLSS 5 quitahalo (bloques)");
                nrHe = Tex(DXGI_FORMAT.R16_FLOAT, qw, qh, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "DLSS 5 quitahalo (rango)");
                nrHl = Tex(DXGI_FORMAT.R16G16B16A16_FLOAT, qw, qh, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "DLSS 5 quitahalo (zonas)");
                SrvTex(TNrH0, 0, src, ColorFmt); SrvTex(TNrH0, 1, target, ColorFmt);
                UavTex(TNrH0, U0, nrHq, DXGI_FORMAT.R16G16B16A16_FLOAT); UavTex(TNrH0, U0 + 1, nrHe, DXGI_FORMAT.R16_FLOAT);
                SrvTex(TNrH1, 0, nrHq, DXGI_FORMAT.R16G16B16A16_FLOAT); SrvTex(TNrH1, 1, nrHe, DXGI_FORMAT.R16_FLOAT);
                UavTex(TNrH1, U0, nrHl, DXGI_FORMAT.R16G16B16A16_FLOAT);
                SrvTex(TNrH2, 0, src, ColorFmt); SrvTex(TNrH2, 1, nrHq, DXGI_FORMAT.R16G16B16A16_FLOAT); SrvTex(TNrH2, 2, nrHl, DXGI_FORMAT.R16G16B16A16_FLOAT);
                UavTex(TNrH2, U0, target, ColorFmt);
                nrHb = bk; nrHqW = qw; nrHqH = qh; nrHTarget = target;
                Log.Write(string.Format(IC, "DLSS 5: quitahalo {0:0.##} (bloques de {1} px, {2}x{3})", s.NrHaloFix, bk, qw, qh));
            }
            catch (Exception ex)
            {
                nrHBroken = true; NrHaloSoltar();
                Log.Write("DLSS 5: quitahalo no disponible (" + ex.Message + "): sin el");
            }
        }

        void NrHaloSoltar()
        {
            foreach (ID3D12Resource r in new[] { nrHq, nrHe, nrHl }) if (r != null) Bury(r);
            nrHq = nrHe = nrHl = null; nrHb = 0; nrHTarget = null;
        }

        // RecordDlss5, tras el antiparpadeo y antes de la mezcla: target en NON_PIXEL_SHADER_RESOURCE (y ahi se queda)
        void NrHaloPasar(ID3D12Resource target)
        {
            if (nrHb <= 0 || !ReferenceEquals(target, nrHTarget) || psoNrHf == null) return;
            uint* c = stackalloc uint[12];
            c[0] = (uint)nrW; c[1] = (uint)nrH; c[2] = (uint)nrHqW; c[3] = (uint)nrHqH;
            c[4] = (uint)nrHb; c[5] = 0; c[6] = 0; c[7] = 0;
            c[8] = F(s.NrHaloFix); c[9] = F(s.NrHaloFlat0); c[10] = F(s.NrHaloFlat1); c[11] = 0;
            Barrier(nrHq, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            Barrier(nrHe, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            BindCompute(psoNrHq, TNrH0, c, 12);
            list.Dispatch(Groups(nrHqW, 8), Groups(nrHqH, 8), 1);
            Barrier(nrHq, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            Barrier(nrHe, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            Barrier(nrHl, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            BindCompute(psoNrHl, TNrH1, c, 12);
            list.Dispatch(Groups(nrHqW, 8), Groups(nrHqH, 8), 1);
            Barrier(nrHl, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            Barrier(target, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            BindCompute(psoNrHf, TNrH2, c, 12);
            list.Dispatch(Groups(nrW, 16), Groups(nrH, 8), 1);
            UavBarrier(target);
            Barrier(target, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
        }
    }
}
