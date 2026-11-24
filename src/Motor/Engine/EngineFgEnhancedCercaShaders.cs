namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedCercaShaders.cs - 24-11-2026 (1.3.4, ronda 11, agente CERCA). Los sombreadores del GIRO IMPOSIBLE de Enhanced FG
    // (EngineFgEnhancedCerca.cs). Codigo propio en HLSL (cs_5_1, la firma de raiz comun del motor). Escriben en la textura del movimiento
    // global de EFGGIRO (efgGiroG, R32_FLOAT de 32x1): [28] la fuerza de la caida de esta inventada (0 = nada), [29] la parte de los puntos
    // de la eleccion que no casan, [30] la mediana de |v| de L0 / ancho de L0, [31] 1 = la pareja puede ser un giro imposible.
    // [0]-[27] son de EFGGIRO / EFGMAPA.
    static class EfgCercaShaders
    {
        // ---- Un grupo, por pareja (con el flujo): la mediana de la longitud de los vectores de L0 (C2P, tras el apoyo y el paneo plano;
        // histograma de 64 cajas de 0,4 % del ancho). [31] = 1 si la caida esta encendida, el global de EFGGIRO vale ([7]) y no es un paneo
        // plano ([8], ese tiene su camino)
        public const string Det = @"
cbuffer C : register(b0) { uint BX, BY, W0, On; uint4 P1; uint4 P2; uint4 P3; }
Texture2D<float4> F : register(t0);
RWTexture2D<float> G : register(u0);
groupshared uint hist[64];
[numthreads(256, 1, 1)]
void main(uint3 t : SV_GroupThreadID)
{
    uint tid = t.x, n = BX * BY;
    if (tid < 64) hist[tid] = 0;
    GroupMemoryBarrierWithGroupSync();
    float bin = 1.0 / (W0 * 0.004);
    for (uint i = tid; i < n; i += 256)
    {
        float4 f = F.Load(int3(i % BX, i / BX, 0));
        InterlockedAdd(hist[min(63u, (uint)(length(f.xy) * bin))], 1u);
    }
    GroupMemoryBarrierWithGroupSync();
    if (tid == 0)
    {
        uint acc = 0, mitad = n / 2; float v50 = 0.256;
        [loop] for (uint j = 0; j < 64; j++) { acc += hist[j]; if (acc > mitad) { v50 = (j + 0.5) * 0.004; break; } }
        G[uint2(30, 0)] = v50;
        G[uint2(31, 0)] = (On != 0 && G[uint2(7, 0)] > 0.5 && !(G[uint2(8, 0)] > 0)) ? 1 : 0;
        G[uint2(28, 0)] = 0;
    }
}";

        // ---- Un grupo, por inventada (tras la eleccion): la parte de los puntos de la eleccion (un cuarto de la salida, uno de cada 2x2)
        // cuyo mejor candidato no casa (coste > CostThr). Giro imposible = esa parte (rampa FA-FB) Y la mediana del movimiento (VA-VB)
        public const string Sel = @"
cbuffer C : register(b0) { uint QW, QH, P0, P1; float CostThr, FA, FB, VA; float VB, P2a, P2b, P2c; uint4 P3; }
Texture2D<float4> S : register(t0);
RWTexture2D<float> G : register(u0);
groupshared uint nb[256], nt[256];
[numthreads(256, 1, 1)]
void main(uint3 t : SV_GroupThreadID)
{
    uint tid = t.x, hw = (QW + 1) / 2, hh = (QH + 1) / 2, n = hw * hh, b = 0, a = 0;
    for (uint i = tid; i < n; i += 256)
    {
        a++;
        if (S.Load(int3((i % hw) * 2, (i / hw) * 2, 0)).w > CostThr) b++;
    }
    nb[tid] = b; nt[tid] = a;
    GroupMemoryBarrierWithGroupSync();
    for (uint s = 128; s > 0; s >>= 1)
    {
        if (tid < s) { nb[tid] += nb[tid + s]; nt[tid] += nt[tid + s]; }
        GroupMemoryBarrierWithGroupSync();
    }
    if (tid == 0)
    {
        float fr = (float)nb[0] / max(nt[0], 1u);
        float k = saturate((fr - FA) / max(FB - FA, 1e-4)) * saturate((G[uint2(30, 0)] - VA) / max(VB - VA, 1e-4));
        G[uint2(29, 0)] = fr;
        G[uint2(28, 0)] = G[uint2(31, 0)] > 0.5 ? k : 0;
    }
}";
    }
}
