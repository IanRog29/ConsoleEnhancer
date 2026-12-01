namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedShaders.cs - 23-11-2026 (1.2.4, sexta ronda, agente ENHANCED). Los sombreadores de "Enhanced FG" (EngineFgEnhanced.cs):
    // codigo propio en HLSL de DirectCompute (cs_5_1, la firma de raiz comun del motor: b0 = 16 constantes, t0-t7, u0-u1, s0 lineal), sin nada de
    // NVIDIA, AMD ni Intel: va en cualquier grafica con D3D12.
    // Coordenadas: "L0" = media resolucion de la salida (W/2 x H/2), donde vive el flujo; los bloques son de 8x8 puntos de cada nivel (16x16 a la
    // salida en L0). Un campo de flujo A->B guarda por bloque de A el desplazamiento d tal que A(p) = B(p + d) (en puntos de su nivel), su coste
    // (diferencia media de luma 0-1) y lo texturado que es el bloque. "C2P" = de la actual a la anterior (en los bloques de la actual), "P2C" = de la
    // anterior a la actual. El movimiento m (de la anterior a la actual) es -C2P o P2C.
    static class EfgShaders
    {
        // ---- RGBA de la salida -> luma a media resolucion (un punto = la media de 2x2, una muestra bilineal en su centro)
        public const string Luma = @"
cbuffer C : register(b0) { uint W0, H0, W, H; uint4 P1; uint4 P2; uint4 P3; }
Texture2D<float4> Src : register(t0);
RWTexture2D<float> Dst : register(u0);
SamplerState Lin : register(s0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W0 || id.y >= H0) return;
    float3 c = Src.SampleLevel(Lin, (float2(id.xy) * 2 + 1) / float2(W, H), 0).rgb;
    Dst[id.xy] = dot(c, float3(0.299, 0.587, 0.114));
}";

        // ---- luma de un nivel -> el siguiente (mitad)
        public const string Down = @"
cbuffer C : register(b0) { uint DW, DH, SW, SH; uint4 P1; uint4 P2; uint4 P3; }
Texture2D<float> Src : register(t0);
RWTexture2D<float> Dst : register(u0);
SamplerState Lin : register(s0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= DW || id.y >= DH) return;
    Dst[id.xy] = Src.SampleLevel(Lin, (float2(id.xy) * 2 + 1) / float2(SW, SH), 0);
}";

        // ---- Flujo de un nivel (de lo grueso a lo fino), por bloques de 8x8 de A buscados en B. Candidatos: en el nivel mas grueso busqueda
        // entera de +-R; en los demas el vector del bloque padre y de sus 4 vecinos (x2), el 0 y el de la pareja anterior (temporal, solo L0);
        // despues +-SR alrededor del mejor (EFG2: efg_busqueda en los niveles gruesos, de serie 1; +-1 en L0) y, en L0, medio y cuarto de punto. Coste = diferencia
        // media + Lambda x lo que se aparta del padre.
        // Flags: 1 = hay padre, 2 = hay temporal, 8 = subpunto. (1.3.2, EFGGIRO) GFlags: 1 = el movimiento global (u1) como candidato
        public const string Flow = @"
cbuffer C : register(b0) { uint LW, LH, BX, BY; uint R, Flags, PBX, PBY; float Lambda, ZeroBias, TmpSign, GScale; uint SR, GFlags, Pad2, Pad3; }
Texture2D<float> A : register(t0);
Texture2D<float> B : register(t1);
Texture2D<float4> Par : register(t2);
Texture2D<float4> Tmp : register(t3);
RWTexture2D<float4> Out : register(u0);
RWTexture2D<float> Glob : register(u1);   // (1.3.2, EFGGIRO) el movimiento global de la camara (EfgGiroShaders.Global), con GFlags
SamplerState Lin : register(s0);
static float a[64];
static float2 inv, o0, pred, bd;
static float best;
float Sad(float2 d)
{
    float s = 0;
    [unroll] for (int y = 0; y < 8; y++)
        [unroll] for (int x = 0; x < 8; x++)
            s += abs(a[y * 8 + x] - B.SampleLevel(Lin, (o0 + float2(x, y) + d) * inv, 0));
    return s * (1.0 / 64);
}
void Try(float2 d)
{
    float c = Sad(d) + Lambda * length(d - pred);
    if (c < best) { best = c; bd = d; }
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= BX || id.y >= BY) return;
    inv = 1.0 / float2(LW, LH);
    int2 p0 = int2(id.xy) * 8;
    o0 = float2(p0) + 0.5;
    float mean = 0;
    [unroll] for (int y = 0; y < 8; y++)
        [unroll] for (int x = 0; x < 8; x++)
        {
            float v = A.Load(int3(min(p0 + int2(x, y), int2(LW - 1, LH - 1)), 0));
            a[y * 8 + x] = v; mean += v;
        }
    mean *= 1.0 / 64;
    float var = 0;
    [unroll] for (int i = 0; i < 64; i++) var += abs(a[i] - mean);
    var *= 1.0 / 64;
    pred = 0; bd = 0;
    if (Flags & 1)
    {
        int2 pb = min(int2(id.xy) / 2, int2(PBX - 1, PBY - 1));
        pred = Par.Load(int3(pb, 0)).xy * 2;
    }
    best = Sad(0) + Lambda * length(pred) - ZeroBias;
    if (Flags & 1)
    {
        int2 pb = min(int2(id.xy) / 2, int2(PBX - 1, PBY - 1));
        Try(pred);
        int2 o[4] = { int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1) };
        [unroll] for (int k = 0; k < 4; k++)
        {
            int2 q = clamp(pb + o[k], int2(0, 0), int2(PBX - 1, PBY - 1));
            Try(Par.Load(int3(q, 0)).xy * 2);
        }
    }
    else
    {
        int r = (int)R;
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                Try(float2(dx, dy));
    }
    if (Flags & 2) Try(Tmp.Load(int3(id.xy, 0)).xy * TmpSign);
    if (GFlags & 1)
    {
        // (1.3.2, EFGGIRO) el movimiento global como candidato: en el nivel mas grueso con +-2 alrededor (llega mas lejos que la busqueda
        // de +-R: los giros rapidos con base 30), en los demas tal cual (el padre puede haberse equivocado)
        float2 g = round(float2(Glob[uint2(0, 0)], Glob[uint2(1, 0)]) * GScale * TmpSign);
        if (Glob[uint2(7, 0)] > 0.5)
        {
            if (Flags & 1) Try(g);
            else
                [loop] for (int gy = -2; gy <= 2; gy++)
                    [loop] for (int gx = -2; gx <= 2; gx++)
                        Try(g + float2(gx, gy));
        }
    }
    float2 c0 = round(bd);
    if (Flags & 1)
    {
        int sr = max(1, (int)SR);
        for (int dy = -sr; dy <= sr; dy++)
            for (int dx = -sr; dx <= sr; dx++)
                if (dx != 0 || dy != 0) Try(c0 + float2(dx, dy));
    }
    if (Flags & 8)
    {
        float2 c1 = bd;
        Try(c1 + float2(0.5, 0)); Try(c1 - float2(0.5, 0)); Try(c1 + float2(0, 0.5)); Try(c1 - float2(0, 0.5));
        float2 c2 = bd;
        Try(c2 + float2(0.25, 0)); Try(c2 - float2(0.25, 0)); Try(c2 + float2(0, 0.25)); Try(c2 - float2(0, 0.25));
    }
    Out[id.xy] = float4(bd, Sad(bd), var);
}";

        // ---- Propagacion en L0: cada bloque se queda con su vector o el de un vecino de 3x3, el que menos cuesta descontando el apoyo (cuantos
        // de los 9 lo llevan): quita los vectores sueltos sin borrar los bordes de lo que se mueve
        public const string Prop = @"
cbuffer C : register(b0) { uint LW, LH, BX, BY; float Beta, Pad0, Pad1, Pad2; uint4 P2; uint4 P3; }
Texture2D<float> A : register(t0);
Texture2D<float> B : register(t1);
Texture2D<float4> Raw : register(t2);
RWTexture2D<float4> Out : register(u0);
SamplerState Lin : register(s0);
static float a[64];
static float2 inv, o0;
float Sad(float2 d)
{
    float s = 0;
    [unroll] for (int y = 0; y < 8; y++)
        [unroll] for (int x = 0; x < 8; x++)
            s += abs(a[y * 8 + x] - B.SampleLevel(Lin, (o0 + float2(x, y) + d) * inv, 0));
    return s * (1.0 / 64);
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= BX || id.y >= BY) return;
    inv = 1.0 / float2(LW, LH);
    int2 p0 = int2(id.xy) * 8;
    o0 = float2(p0) + 0.5;
    [unroll] for (int y = 0; y < 8; y++)
        [unroll] for (int x = 0; x < 8; x++)
            a[y * 8 + x] = A.Load(int3(min(p0 + int2(x, y), int2(LW - 1, LH - 1)), 0));
    float2 c[9];
    float4 own = Raw.Load(int3(id.xy, 0));
    [unroll] for (int i = 0; i < 9; i++)
    {
        int2 q = clamp(int2(id.xy) + int2(i % 3 - 1, i / 3 - 1), int2(0, 0), int2(BX - 1, BY - 1));
        c[i] = Raw.Load(int3(q, 0)).xy;
    }
    float bestC = 1e9, bestS = own.z; float2 bestD = own.xy;
    [unroll] for (int i = 0; i < 9; i++)
    {
        float sup = 0;
        [unroll] for (int j = 0; j < 9; j++) sup += length(c[j] - c[i]) < 0.75 ? 1 : 0;
        float s = i == 4 ? own.z : Sad(c[i]);
        float cc = s - Beta * sup * (1.0 / 9) - (i == 4 ? 0.002 : 0);
        if (cc < bestC) { bestC = cc; bestS = s; bestD = c[i]; }
    }
    Out[id.xy] = float4(bestD, bestS, own.w);
}";

        // ---- Quieto en L0: imagenes seguidas sin cambiar (x) y si tiene borde (y): la interfaz quieta con texto, marcos...
        // (1.3.4 ronda 11, PANEL) con Opts 1 y un paneo plano en esta pareja (Glob[8] > 0): y = 2 donde el 0 casa claramente mejor que el
        // paneo (la interfaz de AHORA, aunque lleve pocas reales quieta: el mapa recien abierto). Ver EngineFgEnhancedPlano.cs
        public const string Still = @"
cbuffer C : register(b0) { uint W0, H0, Valid, Opts; float Thr, Grad, MaxN, HudK; float HudD, HudV, Pq0, Pq1; uint4 P3; }
Texture2D<float> Lc : register(t0);
Texture2D<float> Lp : register(t1);
Texture2D<float2> Old : register(t2);
RWTexture2D<float2> Dst : register(u0);
RWTexture2D<float> Glob : register(u1);
SamplerState Lin : register(s0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W0 || id.y >= H0) return;
    int2 p = int2(id.xy), mx = int2(W0 - 1, H0 - 1);
    float c = Lc.Load(int3(p, 0)), q = Lp.Load(int3(p, 0));
    float g = max(max(abs(Lc.Load(int3(min(p + int2(1, 0), mx), 0)) - c), abs(Lc.Load(int3(max(p - int2(1, 0), 0), 0)) - c)),
                  max(abs(Lc.Load(int3(min(p + int2(0, 1), mx), 0)) - c), abs(Lc.Load(int3(max(p - int2(0, 1), 0), 0)) - c)));
    float n = Valid != 0 ? Old.Load(int3(p, 0)).x : 0;
    n = abs(c - q) <= Thr ? min(n + 1, MaxN) : 0;
    float e = g >= Grad ? 1 : 0;
    if ((Opts & 1) != 0 && e > 0 && Glob[uint2(8, 0)] > 0)
    {
        // el modelo del paneo plano (C2P) en este punto; la diferencia simetrica (las dos a medio camino: el mismo emborronado) contra la del 0
        float2 x = float2(p) + 0.5, u = (x - float2(Glob[uint2(23, 0)], Glob[uint2(24, 0)])) / 512.0;
        float2 d = float2(Glob[uint2(9, 0)], Glob[uint2(10, 0)]) + Glob[uint2(21, 0)] * u + Glob[uint2(22, 0)] * float2(-u.y, u.x);
        if (dot(d, d) >= HudV * HudV)
        {
            float2 inv = 1.0 / float2(W0, H0);
            float z = 0, gs = 0;
            [unroll] for (int k = 0; k < 9; k++)
            {
                int2 o = int2(k % 3 - 1, k / 3 - 1), pp = clamp(p + o, int2(0, 0), mx);
                z += abs(Lc.Load(int3(pp, 0)) - Lp.Load(int3(pp, 0)));
                gs += abs(Lc.SampleLevel(Lin, (x + o - d * 0.5) * inv, 0) - Lp.SampleLevel(Lin, (x + o + d * 0.5) * inv, 0));
            }
            if (z < HudK * gs && (gs - z) * (1.0 / 9) > HudD) e = 2;
        }
    }
    Dst[id.xy] = float2(n, e);
}";

        // ---- Corte de escena (un solo grupo): de los bloques con textura, la parte que no casa ni con su mejor vector
        public const string Cut = @"
cbuffer C : register(b0) { uint BX, BY, P0, P1; float CostThr, VarThr, Pad0, Pad1; uint4 P2; uint4 P3; }
Texture2D<float4> F : register(t0);
RWTexture2D<float> Dst : register(u0);
groupshared uint nt[256], nb[256];
[numthreads(256, 1, 1)]
void main(uint3 tid : SV_GroupThreadID)
{
    uint t = 0, b = 0, n = BX * BY;
    for (uint i = tid.x; i < n; i += 256)
    {
        float4 f = F.Load(int3(i % BX, i / BX, 0));
        if (f.w > VarThr) { t++; if (f.z > CostThr) b++; }
    }
    nt[tid.x] = t; nb[tid.x] = b;
    GroupMemoryBarrierWithGroupSync();
    for (uint s = 128; s > 0; s >>= 1)
    {
        if (tid.x < s) { nt[tid.x] += nt[tid.x + s]; nb[tid.x] += nb[tid.x + s]; }
        GroupMemoryBarrierWithGroupSync();
    }
    if (tid.x == 0) Dst[uint2(0, 0)] = nt[0] > 16 ? (float)nb[0] / nt[0] : 0;
}";

        // ---- Eleccion del movimiento a un cuarto de resolucion para el instante T (0 = anterior, 1 = actual; > 1 = hacia delante desde la actual).
        // Para cada candidato m (de los dos campos alrededor, el 0 y dos proyectados) el punto del instante T esta en la anterior en x - T m y en la
        // actual en x + (1 - T) m: si las dos muestras casan (5 tomas de luma) se ve en las dos (se mezclan por el tiempo); si no, es una oclusion y
        // vale el lado cuyo campo dice lo mismo que m (el "lado bueno"): lo destapado sale de la actual y lo tapado de la anterior. Lo quieto con
        // borde (interfaz) cuenta como algo que tapa: un m que no es 0 no puede coger su muestra de ahi. Sel = (m en L0, peso de la actual, coste)
        public const string Sel = @"
cbuffer C : register(b0) { uint QW, QH, BX, BY; float T, Kappa, Tau, StillN; uint W0, H0, Extrap, Opts; uint BX1, BY1, BX3, BY3; }
Texture2D<float> Lp : register(t0);
Texture2D<float> Lc : register(t1);
Texture2D<float4> Fp : register(t2);
Texture2D<float4> Fc : register(t3);
Texture2D<float2> St : register(t4);
Texture2D<float4> Fp1 : register(t5);   // los de L1 (bloques de 32 puntos de la salida): el fondo entre barrotes finos
Texture2D<float4> Fc1 : register(t6);
Texture2D<float4> Fc3 : register(t7);   // y uno de L3 (128 puntos): casi el de la camara
RWTexture2D<float4> Sel : register(u0);
RWTexture2D<float> Glob : register(u1);  // (1.3.2, EFGGIRO) el movimiento global de la camara (EfgGiroShaders.Global), con Opts 512 / 1024 / 2048
SamplerState Lin : register(s0);
static float2 inv0, invB;
static float bestS, bestW;
static float2 bestM;
static float pw;
static float2 pm;
float Lp1(float2 p) { return Lp.SampleLevel(Lin, p * inv0, 0); }
float Lc1(float2 p) { return Lc.SampleLevel(Lin, p * inv0, 0); }
bool StillAt(float2 p)
{
    float2 s = St.Load(int3(clamp(int2(p), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
    return s.x >= StillN && s.y > 0.5;
}
void Try(float2 x, float2 m)
{
    float2 qp = x - T * m, qc = x + (1 - T) * m;
    float D = abs(Lp1(qp) - Lc1(qc));
    D += abs(Lp1(qp + float2(1.5, 0)) - Lc1(qc + float2(1.5, 0)));
    D += abs(Lp1(qp - float2(1.5, 0)) - Lc1(qc - float2(1.5, 0)));
    D += abs(Lp1(qp + float2(0, 1.5)) - Lc1(qc + float2(0, 1.5)));
    D += abs(Lp1(qp - float2(0, 1.5)) - Lc1(qc - float2(0, 1.5)));
    D *= 0.2;
    float2 mp = Fp.SampleLevel(Lin, qp * invB, 0).xy;
    float2 mc = -Fc.SampleLevel(Lin, qc * invB, 0).xy;
    float Ep = length(mp - m), Ec = length(mc - m);
    bool moving = dot(m, m) > 0.25;
    float2 lim = float2(W0, H0);
    if ((moving && StillAt(qp)) || any(qp < 0) || any(qp > lim)) Ep += 100;
    if ((moving && StillAt(qc)) || any(qc < 0) || any(qc > lim)) Ec += 100;
    float S2 = D + Kappa * 0.25 * min(Ep + Ec, 16) + (Ep >= 100 || Ec >= 100 ? 1 : 0);
    float S1 = Tau + Kappa * min(Extrap != 0 ? Ec : min(Ep, Ec), 16);
    float s, w;
    if (S2 <= S1) { s = S2; w = T; } else { s = S1; w = Ec <= Ep ? 1 : 0; }
    if (Extrap != 0) w = 1;
    s += pw * min(length(m - pm), 16);
    if (s < bestS) { bestS = s; bestM = m; bestW = w; }
}
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    inv0 = 1.0 / float2(W0, H0);
    invB = 1.0 / (8.0 * float2(BX, BY));
    float2 x = float2(id.xy) * 2 + 1;
    int2 b0 = int2(floor((x - 4) / 8));
    bestS = 1e9; bestW = T; bestM = 0;
    // (1.3.2, EFGGIRO) el movimiento global de la camara: candidato (512), liso = donde el bloque no tiene textura se tira hacia el (1024),
    // suave = si nada casa ni por un lado, el global por los dos lados (2048). Solo al interpolar
    bool gOk = Extrap == 0 && (Opts & 3584) != 0 && Glob[uint2(7, 0)] > 0.5;
    float2 gm = gOk ? -float2(Glob[uint2(0, 0)], Glob[uint2(1, 0)]) : float2(0, 0);
    pw = 0; pm = gm;
    if (gOk && (Opts & 1024))
    {
        int2 bq = clamp(int2(floor(x / 8 - 0.5)), int2(0, 0), int2(BX - 1, BY - 1));
        pw = Glob[uint2(4, 0)] * max(0, 1 - Fc.Load(int3(bq, 0)).w / max(Glob[uint2(5, 0)], 1e-4));
    }
    // (1.3.3, EFGMAPA) paneo plano (un mapa / menu que se desplaza entero, EngineFgEnhancedPlano.cs): el global preciso es candidato y los
    // demas pagan por apartarse de el (las lineas rectas no resbalan), salvo en la interfaz quieta. Solo al interpolar
    bool cerca = false;
    if (Extrap == 0 && (Opts & 4096) != 0 && Glob[uint2(8, 0)] > 0)
        [unroll] for (int ci = 0; ci < 9; ci++)
        {
            float2 sq = St.Load(int3(clamp(int2(x + float2(ci % 3 - 1, ci / 3 - 1) * Glob[uint2(15, 0)]), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
            cerca = cerca || (sq.x >= Glob[uint2(16, 0)] && sq.y > 0.5) || sq.y > 1.5;   // (1.3.4, PANEL: o la interfaz de ahora, St.y = 2)
        }
    if (Extrap == 0 && (Opts & 4096) != 0 && Glob[uint2(8, 0)] > 0 && !cerca)
    {
        // (ronda 10d) el modelo en este punto (con zoom: t + s u + r perp(u))
        float2 zu = (x - float2(Glob[uint2(23, 0)], Glob[uint2(24, 0)])) / 512.0;
        float2 pmP = -(float2(Glob[uint2(9, 0)], Glob[uint2(10, 0)]) + Glob[uint2(21, 0)] * zu + Glob[uint2(22, 0)] * float2(-zu.y, zu.x));
        // (1.3.4, PANEL) con efg_plano_dentro (Glob[27] > 0): solo donde uno de los 2x2 bloques de L0 de alrededor va con el paneo (lo
        // animado en su sitio, agua / nubes, no se arrastra con el)
        bool dentro = Glob[uint2(27, 0)] <= 0;
        int2 bd0 = int2(floor((x - 4) / 8));
        [unroll] for (int bi = 0; bi < 4; bi++)
        {
            int2 bd = clamp(bd0 + int2(bi & 1, bi >> 1), int2(0, 0), int2(BX - 1, BY - 1));
            dentro = dentro || length(Fc.Load(int3(bd, 0)).xy + pmP) <= Glob[uint2(27, 0)];
        }
        if (dentro) { pw = Glob[uint2(8, 0)]; pm = pmP; Try(x, pm); }
    }
    if (Opts & 256)
    {
        // (EFGCAL) los 3x3 bloques alrededor (no solo los 2x2 mas cercanos): el vector bueno de un borde a veces es de un bloque mas alla
        int2 cb = int2(floor(x / 8));
        [loop] for (uint i = 0; i < 9; i++)
        {
            int2 b = clamp(cb + int2((int)(i % 3) - 1, (int)(i / 3) - 1), int2(0, 0), int2(BX - 1, BY - 1));
            Try(x, Fp.Load(int3(b, 0)).xy);
            Try(x, -Fc.Load(int3(b, 0)).xy);
        }
    }
    else
    [unroll] for (int i = 0; i < 4; i++)
    {
        int2 b = clamp(b0 + int2(i & 1, i >> 1), int2(0, 0), int2(BX - 1, BY - 1));
        Try(x, Fp.Load(int3(b, 0)).xy);
        Try(x, -Fc.Load(int3(b, 0)).xy);
    }
    Try(x, float2(0, 0));
    if (gOk && (Opts & 512)) Try(x, gm);
    float2 u1 = x / (16.0 * float2(BX1, BY1));
    Try(x, Fp1.SampleLevel(Lin, u1, 0).xy * 2);
    Try(x, -Fc1.SampleLevel(Lin, u1, 0).xy * 2);
    Try(x, -Fc3.SampleLevel(Lin, x / (64.0 * float2(BX3, BY3)), 0).xy * 8);
    float2 m0 = bestM;
    Try(x, Fp.SampleLevel(Lin, (x - T * m0) * invB, 0).xy);
    Try(x, -Fc.SampleLevel(Lin, (x + (1 - T) * m0) * invB, 0).xy);
    int loc = (int)(Opts & 255);
    if (loc > 0)
    {
        // (EFGCAL) busqueda local +-loc puntos de L0 alrededor del elegido: lo fino que se mueve distinto de su bloque (postes, barras)
        float2 c0 = bestM;
        [loop] for (int dy = -loc; dy <= loc; dy++)
            [loop] for (int dx = -loc; dx <= loc; dx++)
                if (dx != 0 || dy != 0) Try(x, c0 + float2(dx, dy));
    }
    if (gOk && (Opts & 2048) && bestS > Glob[uint2(6, 0)]) { bestM = gm; bestW = T; }
    Sel[id.xy] = float4(bestM, bestW, bestS);
}";

        // ---- La inventada a la resolucion de salida: de las 4 elecciones de un cuarto de resolucion que la rodean (y el 0), la que mejor casa en
        // ESTE punto (las dos muestras de color; las de oclusion con su coste), mezcladas por lo bien que casan. Con un corte de escena, la real
        // mas cercana en el tiempo
        public const string Fin = @"
cbuffer C : register(b0) { uint W, H, QW, QH; float T, ZeroPen, StillN, Sigma; uint Extrap, CutCpu, W0, H0; float CutThr, TauF; uint FOpts; float HudCost; }   // (1.3.5, EFG: HudCost con FOpts 8, EngineFgEnhancedHud.cs)
Texture2D<float4> Prev : register(t0);
Texture2D<float4> Cur : register(t1);
Texture2D<float4> Sel : register(t2);
Texture2D<float2> St : register(t3);
Texture2D<float> CutT : register(t4);
Texture2D<float4> CercaFc : register(t6);   // (1.3.4, CERCA, EngineFgEnhancedCerca.cs, con FOpts 4) los vectores de L0 de la actual (C2P) y de la anterior (P2C)
Texture2D<float4> CercaFp : register(t7);
RWTexture2D<unorm float4> Out : register(u0);
RWTexture2D<float> Glob : register(u1);   // (1.3.3, EFGMAPA) la del movimiento global / paneo plano: [13] castigo del 0, con FOpts 2
Texture2D<float4> Fpl : register(t5);     // (1.3.4, PANEL) el campo C2P de L0, para efg_plano_dentro (Glob[27] > 0)
SamplerState Lin : register(s0);
// (1.3.4, PANEL) x en puntos de L0: algun bloque de los 2x2 de alrededor va con el paneo (o efg_plano_dentro=0)
bool PlanoDentro(float2 x)
{
    float R = Glob[uint2(27, 0)];
    if (R <= 0) return true;
    uint bxn, byn; Fpl.GetDimensions(bxn, byn);
    float2 u = (x - float2(Glob[uint2(23, 0)], Glob[uint2(24, 0)])) / 512.0;
    float2 d = float2(Glob[uint2(9, 0)], Glob[uint2(10, 0)]) + Glob[uint2(21, 0)] * u + Glob[uint2(22, 0)] * float2(-u.y, u.x);
    int2 b0 = int2(floor((x - 4) / 8));
    bool r = false;
    [unroll] for (int i = 0; i < 4; i++)
    {
        int2 b = clamp(b0 + int2(i & 1, i >> 1), int2(0, 0), int2(bxn - 1, byn - 1));
        r = r || length(Fpl.Load(int3(b, 0)).xy - d) <= R;
    }
    return r;
}
float Y(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }
// (1.3.5, EFG) la interfaz quieta en el punto p de la salida (St es de L0): quieta con borde, o la interfaz de ahora del paneo plano
bool HudAt(float2 p)
{
    float2 q = St.Load(int3(clamp(int2(p * float2(W0, H0) / float2(W, H)), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
    return (q.x >= StillN && q.y > 0.5) || q.y > 1.5;
}
// (1.3.3, EFGMAPA) aceleracion de un paneo plano (arrancar / frenar el joystick): lo que se mueve va a M T - A T (1 - T) / 2 de la anterior
// (A = la diferencia de movimiento con la pareja anterior); las dos muestras se corren lo mismo. Lo quieto (|M| < 1 punto de salida), no
float2 Acel(float2 M, float2 X)
{
    if (!((FOpts & 2) && Extrap == 0 && Glob[uint2(19, 0)] > 0.5 && dot(M, M) > 1)) return float2(0, 0);
    float2 u = (X * 0.5 - float2(Glob[uint2(23, 0)], Glob[uint2(24, 0)])) / 512.0;   // (ronda 10d: con zoom, la de este punto; X en puntos de la salida)
    return (float2(Glob[uint2(17, 0)], Glob[uint2(18, 0)]) + Glob[uint2(25, 0)] * u + Glob[uint2(26, 0)] * float2(-u.y, u.x)) * (T * (1 - T));
}
// (1.3.1, EFGCAL) Catmull-Rom con 5 muestras bilineales (sin las 4 esquinas, que pesan casi nada): la textura fina no se lava al llevarla
// a medio punto (la bilineal es una media de 2 puntos ahi)
float3 Cr(Texture2D<float4> tx, float2 p, float2 sz)
{
    float2 t1 = floor(p - 0.5) + 0.5, f = p - t1;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f)), w1 = 1.0 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2.0 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2, t12 = (t1 + w2 / w12) / sz, t0 = (t1 - 1) / sz, t3 = (t1 + 2) / sz;
    float3 r = tx.SampleLevel(Lin, float2(t12.x, t0.y), 0).rgb * (w12.x * w0.y) + tx.SampleLevel(Lin, float2(t0.x, t12.y), 0).rgb * (w0.x * w12.y) +
               tx.SampleLevel(Lin, t12, 0).rgb * (w12.x * w12.y) + tx.SampleLevel(Lin, float2(t3.x, t12.y), 0).rgb * (w3.x * w12.y) +
               tx.SampleLevel(Lin, float2(t12.x, t3.y), 0).rgb * (w12.x * w3.y);
    return r / (w12.x * w0.y + w0.x * w12.y + w12.x * w12.y + w3.x * w12.y + w12.x * w3.y);
}
// (1.3.4, CERCA) |v| del bloque de L0 de la anterior (pr) o de la actual en el punto xo de la salida (sc = salida / L0)
float CercaLen(bool pr, float2 xo, float sc)
{
    uint bw, bh; CercaFc.GetDimensions(bw, bh);
    int3 b = int3(clamp(int2(xo / (8 * sc)), int2(0, 0), int2(bw - 1, bh - 1)), 0);
    return length(pr ? CercaFp.Load(b).xy : CercaFc.Load(b).xy);
}
// (1.3.5, SOMBRAS, FOpts 1<<21) el vector de L0 de la anterior (P2C, pr) o de la actual (C2P) en el punto xo de la salida, para la comprobacion
// adelante-atras por punto (solo con los campos de CERCA enlazados: EngineFgEnhancedSombras.cs lo pide solo entonces)
float2 CercaVec(bool pr, float2 xo, float sc)
{
    uint bw, bh; CercaFc.GetDimensions(bw, bh);
    int3 b = int3(clamp(int2(xo / (8 * sc)), int2(0, 0), int2(bw - 1, bh - 1)), 0);
    return pr ? CercaFp.Load(b).xy : CercaFc.Load(b).xy;
}
// (1.3.5, SOMBRAS, FOpts 1<<22) cuanta interfaz quieta hay alrededor de p (0-1; 5 muestras en cruz a +-2 puntos de L0): el borde de la mascara suave
float HudCov(float2 p)
{
    float c = 0;
    float2 o[5] = { float2(0, 0), float2(2, 0), float2(-2, 0), float2(0, 2), float2(0, -2) };
    [unroll] for (int i = 0; i < 5; i++) c += HudAt(p + o[i] * (float)W / W0) ? 0.2 : 0;
    return c;
}
// (28-11, EFG8, FOpts 128 = efg_cal_texto) detalle QUIETO entre las dos reales en ip (el de efg_lat_texto de la baja latencia): mismo color en
// las dos y borde fuerte; las letras de un aviso semitransparente (su fondo se mueve: St no las ve) salian rotas / dobles al interpolar
bool Fijo(int2 ip)
{
    int2 mx = int2(W - 1, H - 1);
    ip = clamp(ip, int2(0, 0), mx);
    float3 c = Cur.Load(int3(ip, 0)).rgb, p = Prev.Load(int3(ip, 0)).rgb;
    float3 d = abs(c - p);
    if (max(d.r, max(d.g, d.b)) > 0.02) return false;
#ifdef CAL_TEXTO2
    // (29-11, agente 2002, efg_cal_texto2) las letras / iconos de un aviso SEMITRANSPARENTE: el fondo del aviso cambia con el juego de debajo, asi
    // que el vecino del borde no es igual en las dos reales (lo que pedia la prueba de abajo) y el titulo del aviso de GTA V salia roto. Aqui:
    // el punto igual en las dos, al menos 2 de sus 4 vecinos tambien (un trazo, no una coincidencia suelta de una textura que se mueve) y un
    // borde fuerte junto a el en las dos reales
    {
        int n = 0; float gc = 0, gp = 0, y0 = Y(c), yp0 = Y(p);
        [unroll] for (int k = 0; k < 4; k++)
        {
            int2 q = clamp(ip + (k == 0 ? int2(1, 0) : k == 1 ? int2(-1, 0) : k == 2 ? int2(0, 1) : int2(0, -1)), int2(0, 0), mx);
            float3 cq = Cur.Load(int3(q, 0)).rgb, pq = Prev.Load(int3(q, 0)).rgb, dq = abs(cq - pq);
            n += max(dq.r, max(dq.g, dq.b)) <= 0.02 ? 1 : 0;
            gc = max(gc, abs(Y(cq) - y0)); gp = max(gp, abs(Y(pq) - yp0));
        }
        return n >= 2 && gc > 0.2 && gp > 0.2;
    }
#endif
    int2 ia = min(ip + int2(1, 0), mx), ib = min(ip + int2(0, 1), mx);
    float3 ca = Cur.Load(int3(ia, 0)).rgb, cb = Cur.Load(int3(ib, 0)).rgb;
    float y = Y(c), ga = abs(Y(ca) - y), gb = abs(Y(cb) - y);
    if (max(ga, gb) <= 0.22) return false;
    float3 pe = Prev.Load(int3(ga >= gb ? ia : ib, 0)).rgb;
    float3 d2 = abs((ga >= gb ? ca : cb) - pe);
    return max(d2.r, max(d2.g, d2.b)) <= 0.02;
}
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int3 P = int3(id.xy, 0);
    if (CutCpu != 0 || CutT.Load(int3(0, 0, 0)) > CutThr)
    {
        Out[id.xy] = float4((Extrap != 0 || T >= 0.5 ? Cur.Load(P) : Prev.Load(P)).rgb, 1);
        return;
    }
    // (28-11, EFG8) lo nuevo del modo calidad solo se compila si se usa (CAL_TEXTO / CAL_GLOBAL / CAL_DSF): sin ellas, aun apagado, costaba
#ifdef CAL_TEXTO
    bool txtOn = (FOpts & 128) && Extrap == 0;
#else
    bool txtOn = false;
#endif
    if (txtOn)
    {
        int2 ip0 = int2(id.xy);
        if (Fijo(ip0) || Fijo(ip0 + int2(2, 0)) || Fijo(ip0 - int2(2, 0)) || Fijo(ip0 + int2(0, 2)) || Fijo(ip0 - int2(0, 2)))
        { Out[id.xy] = float4(lerp(Prev.Load(P).rgb, Cur.Load(P).rgb, T), 1); return; }
    }
    float2 X = float2(id.xy) + 0.5, inv = 1.0 / float2(W, H);
    float2 qf = X * 0.25 - 0.5;
    int2 q0 = int2(floor(qf));
    float2 fr = qf - float2(q0);
    float3 o[5]; float e[5]; float bw[5]; float2 Mk[4]; float Wk[4];
    // (1.3.5, EFG, FOpts 8) una muestra que cae en la interfaz quieta no vale para un punto que no lo es (ver EngineFgEnhancedHud.cs)
    // (1.3.5, EFG, FOpts 16) igual con una muestra fuera de la imagen (lo que entra por el borde en un giro: sin estelas del borde)
    bool hudOn = (FOpts & 8) && Extrap == 0, hudX = hudOn && HudAt(X), fixOn = (FOpts & 24) && Extrap == 0;
    float2 szF = float2(W, H) - 0.5;
    // (1.3.5, SOMBRAS) bits altos de FOpts: 1<<20 limite de |M|, 1<<21 adelante-atras, 1<<22 borde de interfaz suave; bits 24-31: limite = n / 256 del ancho
    bool magOn = (FOpts & 0x100000u) && Extrap == 0, fbOn = (FOpts & 0x200000u) && Extrap == 0, softOn = (FOpts & 0x400000u) && Extrap == 0;
    float magMax = (float)(FOpts >> 24) * (1.0 / 256) * W, scx = (float)W / W0;
    uint hk[4];
    [unroll] for (int i = 0; i < 4; i++)
    {
        int2 q = clamp(q0 + int2(i & 1, i >> 1), int2(0, 0), int2(QW - 1, QH - 1));
        float4 s = Sel.Load(int3(q, 0));
        float2 M = s.xy * 2;
        float2 ac = Acel(M, X);
        float3 cp = Prev.SampleLevel(Lin, (X - T * M + ac) * inv, 0).rgb;
        float3 cc = Cur.SampleLevel(Lin, (X + (1 - T) * M + ac) * inv, 0).rgb;
        bool two = Extrap != 0 ? s.w < TauF * 0.9 : abs(s.z - T) < 0.001;
        e[i] = two ? abs(Y(cp) - Y(cc)) : s.w;
#ifdef CAL_PARCHE
        // (29-11, agente 2002, efg_cal_parche) el parecido de las dos muestras en un parche (el punto y 4 a +-PARCHE_R puntos), no en un
        // punto solo: un punto casa por casualidad con el vector de otra cosa (bloques rotos, rayas dobles con movimiento grande)
        if (two && Extrap == 0)
        {
            float2 xp8 = (X - T * M + ac) * inv, xc8 = (X + (1 - T) * M + ac) * inv;
            float dpp = 0;
            [unroll] for (int k8 = 0; k8 < 4; k8++)
            {
                float2 o8 = (k8 == 0 ? float2(PARCHE_R, 0) : k8 == 1 ? float2(-PARCHE_R, 0) : k8 == 2 ? float2(0, PARCHE_R) : float2(0, -PARCHE_R)) * inv;
                dpp += abs(Y(Prev.SampleLevel(Lin, xp8 + o8, 0).rgb) - Y(Cur.SampleLevel(Lin, xc8 + o8, 0).rgb));
            }
            e[i] = (PARCHE_C * e[i] + dpp) / (PARCHE_C + 4.0);
        }
#endif
        o[i] = lerp(cp, cc, s.z);
        hk[i] = 0;
        if (magOn && dot(M, M) > magMax * magMax) e[i] += 1;   // (1.3.5, SOMBRAS) un vector absurdo (error del flujo): casi sin peso
        // (28-11, EFG8) un vector que se mueve y coge una muestra de un detalle quieto (letras): no vale aqui
        if (txtOn && dot(M, M) > 2.25 && (Fijo(int2(X - T * M)) || Fijo(int2(X + (1 - T) * M)))) e[i] += 1;
        if (fbOn && dot(M, M) > 2.25)
        {
            // (1.3.5, SOMBRAS) adelante-atras: el flujo de la anterior en su muestra debe decir +M y el de la actual en la suya -M (M/2 en L0); si no,
            // el vector es de una desoclusion mal resuelta y paga hasta 0,04 (con 4 puntos de L0 de margen)
            float2 xp = X - T * M, xc = X + (1 - T) * M, h = M * 0.5;
            float fe = 0.5 * (length(CercaVec(true, xp, scx) - h) + length(CercaVec(false, xc, scx) + h));
            e[i] += 0.04 * saturate((fe - 3) * 0.25);
        }
        if (fixOn && dot(M, M) > 2.25)
        {
            float2 pp = X - T * M + ac, pc = X + (1 - T) * M + ac;
            bool hp = false, hc = false;
            if (hudOn && !hudX) { hp = HudAt(pp); hc = HudAt(pc); }
            if (FOpts & 16) { hp = hp || any(pp < 0.5) || any(pp > szF); hc = hc || any(pc < 0.5) || any(pc > szF); }
            hk[i] = (hp ? 1u : 0u) | (hc ? 2u : 0u);
            if (hp && hc) e[i] += 1;
            else if (hp && s.z < 0.999) { o[i] = cc; e[i] = max(e[i], HudCost); }
            else if (hc && s.z > 0.001) { o[i] = cp; e[i] = max(e[i], HudCost); }
            else hk[i] = 0;
        }
        if ((FOpts & 32) && Extrap == 0 && two && hk[i] == 0)
        {
            // (1.3.11, efg_ocl) las dos segun la eleccion, pero en ESTE punto no casan: es una oclusion y no se mezcla media y media; entera la del lado que no
            // esta tapado (el que su campo confirma, con los de CERCA enlazados; si no, la real mas cercana en el tiempo)
            float3 df = abs(cp - cc);
            float ko = smoothstep(0.08, 0.16, max(df.r, max(df.g, df.b)));
            if (ko > 0)
            {
                bool cur = T >= 0.5;
                if (FOpts & 0x200000u)
                {
                    float2 h = M * 0.5;
                    float fp = length(CercaVec(true, X - T * M, scx) - h), fc = length(CercaVec(false, X + (1 - T) * M, scx) + h);
                    if (abs(fp - fc) > 0.75) cur = fc < fp;
                }
                o[i] = lerp(o[i], cur ? cc : cp, ko);
            }
        }
        Mk[i] = M; Wk[i] = s.z;
        bw[i] = ((i & 1) ? fr.x : 1 - fr.x) * ((i >> 1) ? fr.y : 1 - fr.y);
    }
    float3 zp = Prev.Load(P).rgb, zc = Cur.Load(P).rgb;
    float2 st = St.Load(int3(min(int2(id.xy) / 2, int2(W0 - 1, H0 - 1)), 0));
    e[4] = abs(Y(zp) - Y(zc)) + (st.x >= StillN ? 0 : ZeroPen);
    if ((FOpts & 2) && Extrap == 0 && st.x < StillN && Glob[uint2(13, 0)] > 0)
    {
        // (1.3.3, EFGMAPA) en un paneo plano el 0 solo vale en lo quieto: paga de mas, salvo cerca de la interfaz quieta con borde (el texto
        // sobre un panel translucido: sus bordes cambian con el mapa de debajo)
        int2 q0 = int2(id.xy) / 2, mxq = int2(W0 - 1, H0 - 1); int rq = (int)Glob[uint2(15, 0)]; bool cerca = false;
        [unroll] for (int ci = 0; ci < 9; ci++)
        {
            float2 sq = St.Load(int3(clamp(q0 + int2(ci % 3 - 1, ci / 3 - 1) * rq, int2(0, 0), mxq), 0));
            cerca = cerca || (sq.x >= Glob[uint2(16, 0)] && sq.y > 0.5) || sq.y > 1.5;   // (1.3.4, PANEL: o la interfaz de ahora, St.y = 2)
        }
        if (!cerca && PlanoDentro(X * 0.5)) e[4] += Glob[uint2(13, 0)];
    }
    o[4] = Extrap != 0 ? zc : lerp(zp, zc, T);
    if ((FOpts & 64) && Extrap == 0 && st.x < StillN)
    {
        float3 dz = abs(zp - zc);
        o[4] = lerp(o[4], T >= 0.5 ? zc : zp, smoothstep(0.08, 0.16, max(dz.r, max(dz.g, dz.b))));
    }
    bw[4] = 0.5;
    // (28-11, EFG8, FOpts 0x80000 = efg_cal_fin_global) un 6o candidato: el movimiento global de la camara (el de EFGGIRO) por los dos lados.
    // Donde los vectores de alrededor estan mal (movimientos grandes) ganaba un remiendo: bloques rotos. Paga ZeroPen / 2
    float3 og = 0; float eg = 1e9;
#ifdef CAL_GLOBAL
    bool calG = (FOpts & 0x80000u) != 0;
#else
    bool calG = false;
#endif
    if (calG && Extrap == 0 && Glob[uint2(7, 0)] > 0.5)
    {
        float2 Mg = -float2(Glob[uint2(0, 0)], Glob[uint2(1, 0)]) * scx;
        float2 gp = X - T * Mg, gc = X + (1 - T) * Mg;
        float3 cpg = Prev.SampleLevel(Lin, gp * inv, 0).rgb, ccg = Cur.SampleLevel(Lin, gc * inv, 0).rgb;
        eg = abs(Y(cpg) - Y(ccg)) + 0.5 * ZeroPen;
        if ((FOpts & 16) && (any(gp < 0.5) || any(gp > szF) || any(gc < 0.5) || any(gc > szF))) eg += 1;
        if (hudOn && !hudX && (HudAt(gp) || HudAt(gc))) eg += 1;
        if (txtOn && (Fijo(int2(gp)) || Fijo(int2(gc)))) eg += 1;
        og = lerp(cpg, ccg, T);
    }
    float em = min(min(min(e[0], e[1]), min(e[2], e[3])), min(e[4], eg));
    float wk[5];
    [unroll] for (int k0 = 0; k0 < 5; k0++) wk[k0] = (bw[k0] + 0.05) * exp(-(e[k0] - em) / Sigma);
    float wg = eg < 1e8 ? 0.3 * exp(-(eg - em) / Sigma) : 0;
    if ((FOpts & 64) && Extrap == 0)
    {
        // (1.3.11, efg_ocl=2) tampoco entre candidatos: los que no se parecen al que mas pesa no se le suman (dos contenidos distintos = fantasma)
        float wm = wk[0]; float3 om = o[0];
        [unroll] for (int k6 = 1; k6 < 5; k6++) if (wk[k6] > wm) { wm = wk[k6]; om = o[k6]; }
        [unroll] for (int k7 = 0; k7 < 5; k7++)
        {
            float3 dm = abs(o[k7] - om);
            wk[k7] *= 1.0 - smoothstep(0.10, 0.22, max(dm.r, max(dm.g, dm.b)));
        }
    }
    int kb = -1;
    if ((FOpts & 1) && Extrap == 0)
    {
        // (1.3.1, EFGCAL) el candidato que mas pesa, con Catmull-Rom en vez de bilineal (si pesa mas que el 0)
        float wb = wk[4]; float2 Mb = 0; float Wb = 0;
        [unroll] for (int k1 = 0; k1 < 4; k1++) if (wk[k1] > wb && hk[k1] == 0) { wb = wk[k1]; kb = k1; Mb = Mk[k1]; Wb = Wk[k1]; }
        if (kb >= 0)
        {
            float2 sz = float2(W, H);
            float2 acb = Acel(Mb, X);
            float3 ob = lerp(Cr(Prev, X - T * Mb + acb, sz), Cr(Cur, X + (1 - T) * Mb + acb, sz), Wb);
            [unroll] for (int k2 = 0; k2 < 4; k2++) if (k2 == kb) o[k2] = ob;
        }
    }
    float3 acc = og * wg; float ws = wg;
    [unroll] for (int k3 = 0; k3 < 5; k3++) { acc += o[k3] * wk[k3]; ws += wk[k3]; }
    float3 res = saturate(acc / ws);
    // (28-11, EFG8, FOpts bits 8-11 = efg_cal_desenfoque, bits 12-15 = paso x 16) poca confianza (el mejor candidato casa mal): mezcla con un
    // desenfoque corto a lo largo de su vector, de las dos reales con su peso (desenfoque de movimiento en vez de bloques rotos), como
    // efg_lat_desenfoque en la baja latencia
#ifdef CAL_DSF
    uint dsf = (FOpts >> 8) & 15;
#else
    uint dsf = 0;
#endif
    if (dsf != 0 && Extrap == 0)
    {
        float wd = (float)dsf * 0.125 * saturate(em * 10.0);
        float wb2 = wk[4]; int kd = -1;
        [unroll] for (int k4 = 0; k4 < 4; k4++) if (wk[k4] > wb2 && hk[k4] == 0) { wb2 = wk[k4]; kd = k4; }
        if (wd > 0.001 && kd >= 0)
        {
            float2 md = Mk[0]; float wdk = Wk[0];
            [unroll] for (int k5 = 1; k5 < 4; k5++) if (k5 == kd) { md = Mk[k5]; wdk = Wk[k5]; }
            float ml = length(md);
            if (ml > 2)
            {
                float2 stp = md * (min(ml, 48.0) / ml) * ((float)((FOpts >> 12) & 15) * 0.0625);
                float2 bp = X - T * md, bc = X + (1 - T) * md;
                float3 bl = res;
                [unroll] for (int k6 = 1; k6 <= 2; k6++)
                    bl += lerp(Prev.SampleLevel(Lin, (bp + stp * k6) * inv, 0).rgb + Prev.SampleLevel(Lin, (bp - stp * k6) * inv, 0).rgb,
                               Cur.SampleLevel(Lin, (bc + stp * k6) * inv, 0).rgb + Cur.SampleLevel(Lin, (bc - stp * k6) * inv, 0).rgb, wdk);
                res = lerp(res, saturate(bl * 0.2), min(wd, 1.0));
            }
        }
    }
    if ((FOpts & 4) && Extrap == 0)
    {
        // (1.3.4, CERCA) giro imposible: donde la inventada se rompe, la real mas cercana en el tiempo llevada con la camara hasta T (entera y
        // limpia); la interfaz quieta en su sitio y sin traerla a otro (de la otra real); lo que cae fuera de la imagen, la inventada
        float kc = Glob[uint2(28, 0)];
        if (kc > 0.002)
        {
            float sc = (float)W / W0;
            float2 sz = float2(W, H), Gm = -float2(Glob[uint2(0, 0)], Glob[uint2(1, 0)]) * sc;
            float2 pp = X - T * Gm, pc = X + (1 - T) * Gm;
            bool inP = all(pp >= 0) && all(pp < sz), inC = all(pc >= 0) && all(pc < sz);
            bool nearP = T < 0.5, useP = nearP;
            float k = (nearP ? inP : inC) ? kc : 0;
            int2 mxq = int2(W0 - 1, H0 - 1);
            bool hudS = false, hudO = false, hudD = false;
            [unroll] for (int ci = 0; ci < 9; ci++)
            {
                float2 dq = float2(ci % 3 - 1, ci / 3 - 1) * 3;
                hudS = hudS || St.Load(int3(clamp(int2((nearP ? pp : pc) / sc + dq), int2(0, 0), mxq), 0)).x >= StillN;
                hudO = hudO || St.Load(int3(clamp(int2((nearP ? pc : pp) / sc + dq), int2(0, 0), mxq), 0)).x >= StillN;
                hudD = hudD || St.Load(int3(clamp(int2(X / sc + dq), int2(0, 0), mxq), 0)).x >= StillN;
            }
            if (hudS) { if ((nearP ? inC : inP) && !hudO) { useP = !nearP; k = kc; } else k = 0; }
            // lo que va con la pantalla (el arma, la interfaz que se mueve algo): su bloque casi no se mueve aunque la camara si. Aqui, sin mover;
            // lo que se trae, si va con la pantalla, de la otra real (o la inventada): nada de dos armas
            float lk = 0.3 * length(Gm) / sc;
            bool lkD = CercaLen(nearP, X, sc) < lk;
            if (!lkD && CercaLen(useP, useP ? pp : pc, sc) < lk)
            {
                if ((useP ? inC : inP) && CercaLen(!useP, useP ? pc : pp, sc) >= lk) useP = !useP; else k = 0;
            }
            float3 fb = useP ? Cr(Prev, pp, sz) : Cr(Cur, pc, sz);
            if (hudD || lkD) { fb = nearP ? zp : zc; k = kc; }
            res = lerp(res, saturate(fb), k);
        }
    }
    if (softOn)
    {
        // (1.3.5, SOMBRAS) borde de la interfaz quieta sin escalon: un punto de fuera pegado a ella se acerca a la mezcla quieta segun cuanta interfaz
        // tiene alrededor (hasta 0,5); dentro, tal cual
        float cv = HudCov(X);
        if (!HudAt(X) && cv > 0) res = lerp(res, saturate(o[4]), 0.5 * cv);
    }
    Out[id.xy] = float4(res, 1);
}";
    }
}
