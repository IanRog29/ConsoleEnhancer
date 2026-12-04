namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedLatShaders.cs - 23-11-2026 (1.3.1, octava ronda, agente EFGLAT). Los sombreadores del modo BAJA LATENCIA de Enhanced FG
    // (extrapolacion hacia delante, EngineFgEnhancedLat.cs). Codigo propio en HLSL de DirectCompute (cs_5_1, la firma de raiz comun del motor).
    // Coordenadas como en EngineFgEnhancedShaders.cs: L0 = media resolucion de la salida, bloques de 8x8 de L0; C2P = de la actual a la anterior.
    static class EfgLatShaders
    {
        // ---- El MODELO GLOBAL del movimiento (casi todo es la camara al girar): mx, my = polinomio de grado 2 en u = (x - W/2) / (W/2),
        // v = (y - H/2) / (W/2) (6 coeficientes cada uno; con Order = 1, afin) ajustado al campo C2P de L0 de la actual (m = -C2P) por minimos
        // cuadrados con pesos: textura del bloque, su coste y, desde la 2a vuelta, lo que se aparta del modelo de la vuelta anterior (Cauchy:
        // 1 / (1 + (r / (C0 + C1 |m|))^2)): lo que se mueve por su cuenta (el personaje, el coche, la interfaz quieta) no cuenta. Un solo grupo de
        // 128 hilos; el hilo 0 resuelve el 6x6 (Gauss con pivote). Gm (4x2): fila 0 = el de esta pareja (x: c0-c5 en [0].xyzw [1].xy, y: c0-c5
        // en [1].zw [2].xyzw; [3] = (valido, peso total, 0, 0)), fila 1 = el de la pareja anterior (la vuelta 0 lo copia antes de empezar).
        public const string Fit = @"
cbuffer C : register(b0) { uint BX, BY, W0, H0; uint Iter, Order, Valid, Pad0; float C0, C1, MinW, Pad1; uint4 P3; }
Texture2D<float4> F : register(t0);
RWTexture2D<float4> Gm : register(u0);
RWTexture2D<float> PG : register(u1);   // (1.3.3, EFGLAT r10) la textura del movimiento global de efg_giro: [8] > 0 = paneo plano (EFGMAPA), [9] [10] = su global preciso (C2P)
groupshared float sh[33 * 128];
static float G[12];
void Basis(float2 p, out float b[6])
{
    float hw = W0 * 0.5;
    float u = (p.x - hw) / hw, v = (p.y - H0 * 0.5) / hw;
    b[0] = 1; b[1] = u; b[2] = v; b[3] = u * u; b[4] = u * v; b[5] = v * v;
}
[numthreads(128, 1, 1)]
void main(uint3 tid : SV_GroupThreadID)
{
    uint t = tid.x;
    uint nb = Order == 1 ? 3 : 6;
    float4 g0 = Gm[uint2(0, 0)], g1 = Gm[uint2(1, 0)], g2 = Gm[uint2(2, 0)], g3 = Gm[uint2(3, 0)];
    G[0] = g0.x; G[1] = g0.y; G[2] = g0.z; G[3] = g0.w; G[4] = g1.x; G[5] = g1.y;
    G[6] = g1.z; G[7] = g1.w; G[8] = g2.x; G[9] = g2.y; G[10] = g2.z; G[11] = g2.w;
    GroupMemoryBarrierWithGroupSync();
    if (Iter == 0)
    {
        if (t == 0) { Gm[uint2(0, 1)] = g0; Gm[uint2(1, 1)] = g1; Gm[uint2(2, 1)] = g2; Gm[uint2(3, 1)] = g3; }
        if (Valid == 0)
        {
            if (t == 0) { Gm[uint2(0, 0)] = 0; Gm[uint2(1, 0)] = 0; Gm[uint2(2, 0)] = 0; Gm[uint2(3, 0)] = 0; }
            return;
        }
    }
    float acc[33];
    [unroll] for (int i = 0; i < 33; i++) acc[i] = 0;
    uint n = BX * BY;
    for (uint q = t; q < n; q += 128)
    {
        uint bx = q % BX, by = q / BX;
        float4 f = F.Load(int3(bx, by, 0));
        float2 p = float2(bx * 8 + 4, by * 8 + 4);
        if (p.x > W0 || p.y > H0) continue;
        float2 m = -f.xy;
        float b[6];
        Basis(p, b);
        float w = (f.w > 0.004 ? 1 : 0.05) * (f.z < 0.06 ? 1 : 0.1);
        if (Iter > 0)
        {
            float2 gm = 0;
            [unroll] for (int k = 0; k < 6; k++) { gm.x += G[k] * b[k]; gm.y += G[6 + k] * b[k]; }
            float r = length(gm - m) / (C0 + C1 * length(gm));
            w *= 1.0 / (1 + r * r);
        }
        int o = 0;
        [unroll] for (int a = 0; a < 6; a++)
            [unroll] for (int c = a; c < 6; c++) { acc[o] += w * b[a] * b[c]; o++; }
        [unroll] for (int a2 = 0; a2 < 6; a2++) { acc[21 + a2] += w * b[a2] * m.x; acc[27 + a2] += w * b[a2] * m.y; }
    }
    [unroll] for (int i2 = 0; i2 < 33; i2++) sh[i2 * 128 + t] = acc[i2];
    GroupMemoryBarrierWithGroupSync();
    for (uint s = 64; s > 0; s >>= 1)
    {
        if (t < s) { [unroll] for (int i3 = 0; i3 < 33; i3++) sh[i3 * 128 + t] += sh[i3 * 128 + t + s]; }
        GroupMemoryBarrierWithGroupSync();
    }
    if (t != 0) return;
    float A[6][8];
    int o2 = 0;
    for (int a3 = 0; a3 < 6; a3++)
        for (int c3 = a3; c3 < 6; c3++) { float v = sh[o2 * 128]; A[a3][c3] = v; A[c3][a3] = v; o2++; }
    for (int a4 = 0; a4 < 6; a4++) { A[a4][6] = sh[(21 + a4) * 128]; A[a4][7] = sh[(27 + a4) * 128]; A[a4][a4] += 1e-3; }
    float wsum = sh[0];
    // fuera de grado: las filas / columnas que no se usan, identidad con 0 a la derecha
    for (uint z = nb; z < 6; z++)
    {
        for (int c4 = 0; c4 < 8; c4++) { A[z][c4] = 0; }
        for (int r4 = 0; r4 < 6; r4++) A[r4][z] = r4 == (int)z ? 1 : A[r4][z] * 0;
        A[z][z] = 1;
    }
    for (int c5 = 0; c5 < 6; c5++)
    {
        int pv = c5;
        for (int r5 = c5 + 1; r5 < 6; r5++) if (abs(A[r5][c5]) > abs(A[pv][c5])) pv = r5;
        if (pv != c5) for (int k5 = 0; k5 < 8; k5++) { float tmp = A[c5][k5]; A[c5][k5] = A[pv][k5]; A[pv][k5] = tmp; }
        float d = A[c5][c5]; if (abs(d) < 1e-9) d = 1e-9;
        for (int r6 = c5 + 1; r6 < 6; r6++)
        {
            float f6 = A[r6][c5] / d;
            for (int k6 = c5; k6 < 8; k6++) A[r6][k6] -= f6 * A[c5][k6];
        }
    }
    float X[6], Y[6];
    for (int c7 = 5; c7 >= 0; c7--)
    {
        float sx = A[c7][6], sy = A[c7][7];
        for (int k7 = c7 + 1; k7 < 6; k7++) { sx -= A[c7][k7] * X[k7]; sy -= A[c7][k7] * Y[k7]; }
        float d7 = A[c7][c7]; if (abs(d7) < 1e-9) d7 = 1e-9;
        X[c7] = sx / d7; Y[c7] = sy / d7;
    }
    bool ok = wsum >= MinW;
    [unroll] for (int k8 = 0; k8 < 6; k8++) { if (!(abs(X[k8]) < 1e4) || !(abs(Y[k8]) < 1e4)) ok = false; }
    // (1.3.3, EFGLAT r10) PANEO PLANO (Pad0 = efg_lat_plano): el global preciso de EFGMAPA en [3].zw (m = -C2P; 0 = no es un paneo plano)
    float2 pl = Pad0 != 0 && PG[uint2(8, 0)] > 0 ? -float2(PG[uint2(9, 0)], PG[uint2(10, 0)]) : float2(0, 0);
    if (!ok) { Gm[uint2(0, 0)] = 0; Gm[uint2(1, 0)] = 0; Gm[uint2(2, 0)] = 0; Gm[uint2(3, 0)] = float4(0, wsum, pl); return; }
    Gm[uint2(0, 0)] = float4(X[0], X[1], X[2], X[3]);
    Gm[uint2(1, 0)] = float4(X[4], X[5], Y[0], Y[1]);
    Gm[uint2(2, 0)] = float4(Y[2], Y[3], Y[4], Y[5]);
    Gm[uint2(3, 0)] = float4(1, wsum, pl);
}";

        // ---- La ELECCION hacia delante (T = 1 + t > 1) a un cuarto de resolucion: la del modo calidad (EfgShaders.Sel) con Extrap fijo (la
        // muestra de la actual en x - t m; la de la anterior en x - T m solo dice si m casa con lo de antes) y:
        //  Flags 1  = el candidato GLOBAL (el modelo de Fit, llevado al punto de donde viene lo que llega a x: m = G(x - t G(x)));
        //  Flags 2  = BORDES: que la muestra se salga de la imagen no la castiga (lo que entra por el borde: gana el movimiento que sigue al de
        //             alrededor y Fin lo estira); antes ganaba el 0 (una franja quieta pegada al borde: bordes dobles);
        //  Flags 16 = DELANTE / DETRAS con el modelo global (lo que va con la camara es el fondo): entre los candidatos que casan, el que mas
        //             se aparta del global gana por ZLam (lo de delante tapa: el personaje, el arma, el coche no se los come el fondo); en los
        //             HUECOS (lo que se destapa: ningun candidato casa), se coge de donde hay fondo (ZHole x lo que la muestra se aparta del
        //             global): antes se estiraba el borde del personaje / del arma sobre lo destapado.
        //  ZP > 0   = LISO: donde lo que llega no tiene textura, hacia el global (o, con Flags 64, hacia el vector grueso de L3 de x);
        //  Flags 32 = LO QUE LLEGA (sustituye al coste de 16 con su misma idea): lo que se ve en x es lo que LLEGA a x desde la actual (la
        //             muestra x - t m se mueve con m: Ec < ZV0 + ZV1 |m|); entre lo que llega gana lo de delante (ZLam) y casar con la anterior
        //             (D x ZD) solo desempata: lo animado (las manos, el arma, el personaje que se mueve) no casa con la anterior y antes perdia
        //             contra la pared lisa de detras, que si casa, y se lo comia. Donde lo que llega no tiene textura no hay "delante" que valga
        //             y se tira hacia el modelo global (ZP): una pared lisa sale entera y en su sitio en vez de un remiendo de vectores
        //             sueltos (lo que se veia al girar la camara en x3 / x4). Los huecos (no llega nada), como en 16.
        // Sel = (m en L0, 1, coste)
        public const string Sel = @"
cbuffer C : register(b0) { uint QW, QH, BX, BY; float T, Kappa, Tau, StillN; uint W0, H0, Flags; float ZD; float ZLam, ZHole; uint MandoPk; float ZP; }
#define ZSat (8.0 * W0 / 1920.0)
Texture2D<float> Lp : register(t0);
Texture2D<float> Lc : register(t1);
Texture2D<float4> Fp : register(t2);
Texture2D<float4> Fc : register(t3);
Texture2D<float2> St : register(t4);
Texture2D<float4> Fp1 : register(t5);
Texture2D<float4> Fc1 : register(t6);
Texture2D<float4> Fc3 : register(t7);
RWTexture2D<float4> Sel : register(u0);
RWTexture2D<float4> Gm : register(u1);
SamplerState Lin : register(s0);
static float2 inv0, invB, gX, pRef;
static float bestS;
static float2 bestM;
static float G[12], Gp[12];
static bool gOk, gpOk, useZ, useN;
static float sc;
static float2 plG;
static bool plOn, plPrev;
#ifndef PlW
#define PlW 0.01
#endif
#ifndef RevThr
#define RevThr 0.04
#endif
float Lp1(float2 p) { return Lp.SampleLevel(Lin, p * inv0, 0); }
float Lc1(float2 p) { return Lc.SampleLevel(Lin, p * inv0, 0); }
bool StillAt(float2 p)
{
    float2 s = St.Load(int3(clamp(int2(p), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
    return s.x >= StillN && s.y > 0.5;
}
float2 EvalG(float2 p, bool prev)
{
    float hw = W0 * 0.5;
    float u = (p.x - hw) / hw, v = (p.y - H0 * 0.5) / hw;
    float b[6] = { 1, u, v, u * u, u * v, v * v };
    float2 m = 0;
    [unroll] for (int k = 0; k < 6; k++)
    {
        m.x += (prev ? Gp[k] : G[k]) * b[k];
        m.y += (prev ? Gp[6 + k] : G[6 + k]) * b[k];
    }
    return m;
}
void LoadG()
{
    float4 a = Gm[uint2(0, 0)], b = Gm[uint2(1, 0)], c = Gm[uint2(2, 0)], d = Gm[uint2(3, 0)];
    G[0] = a.x; G[1] = a.y; G[2] = a.z; G[3] = a.w; G[4] = b.x; G[5] = b.y; G[6] = b.z; G[7] = b.w; G[8] = c.x; G[9] = c.y; G[10] = c.z; G[11] = c.w;
    gOk = d.x > 0.5;
    plG = d.zw; plOn = any(plG != 0);   // (1.3.3, EFGLAT r10) paneo plano
    a = Gm[uint2(0, 1)]; b = Gm[uint2(1, 1)]; c = Gm[uint2(2, 1)]; d = Gm[uint2(3, 1)];
    Gp[0] = a.x; Gp[1] = a.y; Gp[2] = a.z; Gp[3] = a.w; Gp[4] = b.x; Gp[5] = b.y; Gp[6] = b.z; Gp[7] = b.w; Gp[8] = c.x; Gp[9] = c.y; Gp[10] = c.z; Gp[11] = c.w;
    gpOk = d.x > 0.5;
    plPrev = any(d.zw != 0);   // (1.3.3, EFGLAT r10) la pareja anterior era un paneo plano (al frenar del todo la de ahora ya no lo es)
}
float Cost(float2 x, float2 m)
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
    if ((Flags & 128) != 0 && gOk)
    {
        // (1.3.3, EFGLAT r10) DESTAPADO EN LA ACTUAL: si la muestra de la actual no casa con la anterior por su propio vector (lo recien
        // destapado en la actual, lo animado), su movimiento no se sabe: se supone el de la camara en ese sitio (antes contaba como un
        // vector cualquiera y en su sitio ganaba un remiendo del fondo liso de al lado)
        float2 pp = qc - mc;
        float rp = abs(Lc1(qc) - Lp1(pp));
        rp += abs(Lc1(qc + float2(1.5, 0)) - Lp1(pp + float2(1.5, 0)));
        rp += abs(Lc1(qc - float2(1.5, 0)) - Lp1(pp - float2(1.5, 0)));
        rp += abs(Lc1(qc + float2(0, 1.5)) - Lp1(pp + float2(0, 1.5)));
        rp += abs(Lc1(qc - float2(0, 1.5)) - Lp1(pp - float2(0, 1.5)));
        if (rp * 0.2 > RevThr) Ec = min(Ec, length(EvalG(qc, false) - m));
    }
    bool moving = dot(m, m) > 0.25;
    float2 lim = float2(W0, H0);
    bool free = (Flags & 2) != 0;
    if ((moving && StillAt(qp)) || (!free && (any(qp < 0) || any(qp > lim)))) Ep += 100;
    if ((moving && StillAt(qc)) || (!free && (any(qc < 0) || any(qc > lim)))) Ec += 100;
    float r;
    if (useN)
    {
        bool outq = any(qc < 0) || any(qc > lim);
        bool stl = moving && StillAt(qc);
        float ec = length(mc - m);
        bool valid = !stl && (!outq || free) && ec < sc + 0.1 * length(m);
        float tw = saturate((Fc.SampleLevel(Lin, qc * invB, 0).w - 0.004) / 0.01);
        float dg = length(m - gX);
        float rv = ZD * D + Kappa * 0.25 * min(ec, 16) - ZLam * tw * min(dg, ZSat) / ZSat + ZP * (1 - tw) * min(dg, 16);
        float rh = Tau + Kappa * min(ec + (stl || (outq && !free) ? 100 : 0), 16) + ZHole * min(length(mc - EvalG(qc, false)), 16);
        r = valid ? rv : rh;
    }
    else
    {
        float S2 = D + Kappa * 0.25 * min(Ep + Ec, 16) + (Ep >= 100 || Ec >= 100 ? 1 : 0);
        float S1 = Tau + Kappa * min(Ec, 16);
        if (useZ)
        {
            S2 -= ZLam * min(length(m - gX), ZSat) / ZSat;
            S1 += ZHole * min(length(mc - EvalG(qc, false)), 16);
        }
        if (gOk && ZP > 0)
        {
            // LISO: donde lo que llega no tiene textura, hacia el modelo global o (Flags 64) hacia el vector grueso de L3 de ese sitio (sin
            // remiendos de vectores sueltos en una pared lisa)
            float tw0 = saturate((Fc.SampleLevel(Lin, qc * invB, 0).w - 0.004) / 0.01);
            float pr = ZP * (1 - tw0) * min(length(m - pRef), 16);
            S2 += pr; S1 += pr;
        }
        if (plOn && (Flags & 512) != 0 && !StillAt(x))
        {
            // (1.3.3, EFGLAT r10) PANEO PLANO (mapa / menu que se desplaza entero): todo lo que no es la interfaz quieta paga por apartarse
            // del global preciso (sin baldosas sueltas que van y vienen)
            float pp2 = PlW * min(length(m - plG), 16);
            S2 += pp2; S1 += pp2;
        }
        r = min(S1, S2);
    }
    return r;
}
void Try(float2 x, float2 m)
{
    float s = Cost(x, m);
    if (s < bestS) { bestS = s; bestM = m; }
}
// (1.3.7, SOBREPASO) comparar el global de (N-2 -> N-1) -Gp- con el de (N-1 -> N) -G-: si la camara frena bruscamente (< 0,6 de la velocidad
// anterior, a cero con < 0,3) o se invierte, lo que va con ella no se extrapola (se atenua a cero el desplazamiento de esa parte). Lo que se
// mueve por su cuenta (no sigue al global) no se toca. Va en la ultima vuelta, como el stick (Flags 2048)
float2 Brake(float2 x, float2 bm, float t)
{
    if (!gOk || !gpOk) return bm;
    float2 gx0 = EvalG(x, false);
    float2 gc = EvalG(x - t * gx0, false);
    if (length(bm - gc) >= 2 + 0.25 * length(gc)) return bm;
    float2 gp = EvalG(x - t * gx0 - gc, true);
    float ln = length(gc), lp = length(gp);
    if (lp < 3.0 * W0 / 1920.0) return bm;
    float inv = dot(gc, gp) < 0 ? 1 : 0;
    float k = max(inv, saturate((0.6 - ln / lp) / 0.3));
    return bm - gc * k;
}
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    inv0 = 1.0 / float2(W0, H0);
    invB = 1.0 / (8.0 * float2(BX, BY));
    uint2 l1 = (uint2(W0, H0) + 1) / 2, l2 = (l1 + 1) / 2, l3 = (l2 + 1) / 2;
    uint2 b1 = (l1 + 7) / 8, b3 = (l3 + 7) / 8;
    LoadG();
    float2 x = float2(id.xy) * 2 + 1;
    float t = T - 1;
    gX = gOk ? EvalG(x, false) : 0;
    pRef = (Flags & 64) ? -Fc3.SampleLevel(Lin, x / (64.0 * float2(b3)), 0).xy * 8 : gX;
    useZ = gOk && (Flags & 16) != 0;
    useN = gOk && (Flags & 32) != 0;
    sc = W0 / 1920.0;
    int2 b0 = int2(floor((x - 4) / 8));
    bestS = 1e9; bestM = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        int2 b = clamp(b0 + int2(i & 1, i >> 1), int2(0, 0), int2(BX - 1, BY - 1));
        Try(x, Fp.Load(int3(b, 0)).xy);
        Try(x, -Fc.Load(int3(b, 0)).xy);
    }
    Try(x, float2(0, 0));
    if (plOn && (Flags & 512) != 0) Try(x, plG);   // (1.3.3, EFGLAT r10) paneo plano: el global preciso como candidato
    float2 u1 = x / (16.0 * float2(b1));
    Try(x, Fp1.SampleLevel(Lin, u1, 0).xy * 2);
    Try(x, -Fc1.SampleLevel(Lin, u1, 0).xy * 2);
    Try(x, -Fc3.SampleLevel(Lin, x / (64.0 * float2(b3)), 0).xy * 8);
    float2 m0 = bestM;
    Try(x, Fp.SampleLevel(Lin, (x - T * m0) * invB, 0).xy);
    Try(x, -Fc.SampleLevel(Lin, (x + (1 - T) * m0) * invB, 0).xy);
    if (gOk && (Flags & 1)) Try(x, EvalG(x - t * gX, false));
    if ((Flags & 2048) != 0) bestM = Brake(x, bestM, t);
    if (gOk && (Flags & 1024) != 0)
    {
        // (1.3.3, EFGLAT r10) EL STICK DEL MANDO (efg_lat_mando=2, EngineFgEnhancedMando.cs): lo que va con la camara corrige su global con lo
        // que el stick ya ha pedido y la imagen aun no ensena
        float2 gc = EvalG(x - t * gX, false);
        if (length(bestM - gc) < 2 + 0.25 * length(gc)) bestM += float2(f16tof32(MandoPk & 0xFFFF), f16tof32(MandoPk >> 16));
    }
    if ((plOn || plPrev) && gOk && gpOk && (Flags & 256) != 0)
    {
        // (1.3.3, EFGLAT r10) FRENADA en un paneo plano (mapa / menu): si el paneo va mas lento que en la pareja anterior, se supone que sigue
        // frenando (v x v / v_anterior) en lo que va con el global: al soltar el stick la inventada ya no se pasa de largo
        float2 gc = EvalG(x - t * gX, false);
        if (length(bestM - gc) < 2 + 0.25 * length(gc))
        {
            float2 gp = EvalG(x - t * gX - gc, true);
            float ln = length(gc), lp = length(gp);
            if (lp > ln + 1) bestM += gc * (ln / lp - 1);
        }
    }
    Sel[id.xy] = float4(bestM, 1, bestS);
}";

        // ---- (1.3.3, decima ronda, EFGLAT) REF: la eleccion REVISADA con sus vecinos (dos vueltas, a un cuarto de resolucion). La eleccion
        // (Sel) escoge en cada punto el vector que mejor casa ahi; en lo liso todos casan y en el borde de lo de delante casan dos: salian
        // vectores sueltos distintos de los de al lado (remiendos que cambian en cada inventada, "dientes" en el borde del arma). Aqui cada
        // punto vuelve a elegir entre los 9 ganadores de su 3x3 con el MISMO coste de la eleccion en su sitio mas lo que se aparta de los
        // demas (RLam x media de min(|m - m_j|, 4)): un vector suelto solo se queda si casa claramente mejor. Mismo Cost que Sel (mismas
        // tablas: t5 = la eleccion de entrada en vez de Fp1, u0 = la de salida). Medido con video real: notas\EFGLAT.md (ronda 10)
        public static readonly string Ref = "#define RLAM ZD\n#define RCAP 4.0\n" + Sel.Substring(0, Sel.IndexOf("[numthreads(16, 8, 1)]"))
            .Replace("Texture2D<float4> Fp1 : register(t5);", "Texture2D<float4> SelIn : register(t5);") + @"
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    inv0 = 1.0 / float2(W0, H0);
    invB = 1.0 / (8.0 * float2(BX, BY));
    LoadG();
    float2 x = float2(id.xy) * 2 + 1;
    gX = gOk ? EvalG(x, false) : 0;
    pRef = gX;
    useZ = gOk && (Flags & 16) != 0;
    useN = gOk && (Flags & 32) != 0;
    sc = W0 / 1920.0;
    float2 n[9];
    [unroll] for (int i = 0; i < 9; i++)
        n[i] = SelIn.Load(int3(clamp(int2(id.xy) + int2(i % 3 - 1, i / 3 - 1), int2(0, 0), int2(QW - 1, QH - 1)), 0)).xy;
    float bT = 1e9, bS = 0;
    float2 bM = n[4];
    [loop] for (int k = 0; k < 9; k++)
    {
        bool dupv = false;
        for (int j = 0; j < k; j++) if (all(n[j] == n[k])) dupv = true;
        if (dupv) continue;
        float c = Cost(x, n[k]);
        float sm = 0;
        [unroll] for (int j2 = 0; j2 < 9; j2++) sm += min(length(n[k] - n[j2]), RCAP);
        float tot = c + RLAM * sm / 9;
        if (tot < bT) { bT = tot; bS = c; bM = n[k]; }
    }
    if ((Flags & 2048) != 0) bM = Brake(x, bM, T - 1);
    if (gOk && (Flags & 1024) != 0)
    {
        // (1.3.3, EFGLAT r10) el stick del mando, en la ULTIMA vuelta (la revision prefiere los vectores sin corregir: deshacia la correccion)
        float2 gc = EvalG(x - (T - 1) * gX, false);
        if (length(bM - gc) < 2 + 0.25 * length(gc)) bM += float2(f16tof32(MandoPk & 0xFFFF), f16tof32(MandoPk >> 16));
    }
    Sel[id.xy] = float4(bM, 1, bS);
}";

        // ---- La inventada hacia delante a la resolucion de salida: la de EfgShaders.Fin con Extrap fijo (todo de la actual, en x - t M) y, con
        // Border (y Stretch > 1), lo que se sale por el borde se ESTIRA: la franja de Stretch veces lo que se sale coge lo que queda dentro
        // estirado (sin cortes) en vez de repetir la ultima fila de la imagen
        // (2.1.6, efg_lat_salpica) el contorno del personaje hacia delante: cada punto de la actual (a media resolucion) se LLEVA a donde
        // estara en T con su propio vector (x + (T-1) M) y deja alli su vector; si varios caen en el mismo sitio gana el que mejor explica
        // las dos reales (|actual(x) - anterior(x - M)|: lo que se tapa casa peor). Lo que no recibe nada es lo que se destapa. Fin lo usa como
        // un candidato mas (el vector que de verdad llega a ese punto) y, en lo destapado, el fondo en vez de estirar el personaje
        public const string Splat = @"
cbuffer C : register(b0) { uint W, H, QW, QH; float T; uint Fase; float Kerr; uint pad0; }
Texture2D<float4> Prev : register(t0);
Texture2D<float4> Cur : register(t1);
Texture2D<float4> Sel : register(t2);
RWTexture2D<uint> K : register(u0);
SamplerState Lin : register(s0);
float Y(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint w2 = (W + 1) / 2, h2 = (H + 1) / 2;
    if (id.x >= w2 || id.y >= h2) return;
    if (Fase == 0) { K[id.xy] = 0xFFFFFFFF; return; }
    float2 X = float2(id.xy) * 2 + 1.0;
    int2 q = clamp(int2(floor(X * 0.25)), int2(0, 0), int2(QW - 1, QH - 1));
    float2 M = Sel.Load(int3(q, 0)).xy * 2;
    float yc = Y(Cur.SampleLevel(Lin, X / float2(W, H), 0).rgb);
    float yp = Y(Prev.SampleLevel(Lin, (X - M) / float2(W, H), 0).rgb);
    uint eq = min(1023u, (uint)(abs(yc - yp) * Kerr * 1023.0));
    int mx = clamp((int)round(M.x), -1024, 1023), my = clamp((int)round(M.y), -1024, 1023);
    uint key = (eq << 22) | ((uint)(mx + 1024) << 11) | (uint)(my + 1024);
    float2 qt = (X + (T - 1) * M) * 0.5 - 0.5;
    int2 b0 = int2(floor(qt));
    [unroll] for (int dy = 0; dy < 2; dy++)
        [unroll] for (int dx = 0; dx < 2; dx++)
        {
            int2 tt = b0 + int2(dx, dy);
            if (all(tt >= 0) && tt.x < (int)w2 && tt.y < (int)h2) InterlockedMin(K[tt], key);
        }
}";

        public const string Fin = @"
cbuffer C : register(b0) { uint W, H, QW, QH; float T, ZeroPen, StillN, Sigma; uint Border, CutCpu, W0, H0; float CutThr, TauF, Stretch; uint Mode; }
#ifndef RASTRO
#define RASTRO 1
#endif
#ifndef SPLATB
#define SPLATB 0.0
#endif
#ifndef SPLATC
#define SPLATC 3.0
#endif
#ifndef RASTROP
#define RASTROP 0.0
#endif
Texture2D<float4> Prev : register(t0);
Texture2D<float4> Cur : register(t1);
Texture2D<float4> Sel : register(t2);
Texture2D<float2> St : register(t3);
Texture2D<float> CutT : register(t4);
RWTexture2D<unorm float4> Out : register(u0);
RWTexture2D<float4> Gm : register(u1);   // (28-11, EFG8) el modelo global de la eleccion (EfgLatShaders.Fit), para efg_lat_fin_global
#ifdef SPLAT
Texture2D<uint> SplK : register(t5);   // (2.1.6, efg_lat_salpica; la tabla solo tiene u0-u1)
#endif
#ifndef DSFK
#define DSFK 10.0
#endif
#ifndef HUDIG
#define HUDIG 0.02
#endif
#ifndef FUERAK
#define FUERAK 1.0
#endif
#ifndef ACELG
#define ACELG 0
#endif
#ifndef ACELLIM
#define ACELLIM 0.5
#endif
SamplerState Lin : register(s0);
float2 EvG(float2 p, float4 a, float4 b, float4 c)
{
    float hw = W0 * 0.5;
    float u = (p.x - hw) / hw, v = (p.y - H0 * 0.5) / hw;
    return float2(a.x + a.y * u + a.z * v + a.w * u * u + b.x * u * v + b.y * v * v, b.z + b.w * u + c.x * v + c.y * u * u + c.z * u * v + c.w * v * v);
}
float Y(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }
float3 YCC(float3 c) { return float3(0.25 * c.r + 0.5 * c.g + 0.25 * c.b, 0.5 * c.r - 0.5 * c.b, -0.25 * c.r + 0.5 * c.g - 0.25 * c.b); }
float3 YCCinv(float3 y) { return float3(y.x + y.y - y.z, y.x + y.z, y.x - y.y - y.z); }
// (1.3.5, EFGLAT r12) Catmull-Rom con 5 muestras bilineales (la de EfgShaders.Fin del modo calidad): la inventada hacia delante coge la
// actual a medio punto y la bilineal la lavaba (una inventada borrosa entre dos reales nitidas: la textura late al mover la camara)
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
// (1.3.13, EFG5, Mode 128 = efg_lat_texto) detalle QUIETO entre las dos reales en el punto ip de la salida: el mismo color en la anterior y
// en la actual (el punto y su vecino del borde) y un borde fuerte en la actual. Las letras / iconos de la interfaz semitransparente (el aviso
// con fondo oscuro sobre el juego que se mueve) no salen en St (su fondo cambia) y se arrastraban con el fondo: letras dobles y rotas
bool Fijo(int2 ip)
{
    int2 mx = int2(W - 1, H - 1);
    ip = clamp(ip, int2(0, 0), mx);
    float3 c = Cur.Load(int3(ip, 0)).rgb, p = Prev.Load(int3(ip, 0)).rgb;
    float3 d = abs(c - p);
    // (1.3.13, EFG7, Mode 256 = efg_lat_fundido) el aviso que funde: el color cambia algo pero el borde sigue en el mismo sitio, con el mismo
    // signo y casi el mismo salto en las dos reales
    bool fund = (Mode & 256) != 0;
    float dl = fund ? 0.12 : 0.02;
    if (max(d.r, max(d.g, d.b)) > dl) return false;
    int2 ia = min(ip + int2(1, 0), mx), ib = min(ip + int2(0, 1), mx);
    float3 ca = Cur.Load(int3(ia, 0)).rgb, cb = Cur.Load(int3(ib, 0)).rgb;
    float y = Y(c), ga = abs(Y(ca) - y), gb = abs(Y(cb) - y);
    int2 ie = ga >= gb ? ia : ib;
    float3 ce = ga >= gb ? ca : cb;
    float3 pe = Prev.Load(int3(ie, 0)).rgb;
    float3 d2 = abs(ce - pe);
    if (max(ga, gb) <= 0.22) return false;
    if (max(d2.r, max(d2.g, d2.b)) <= 0.02 && max(d.r, max(d.g, d.b)) <= 0.02) return true;
    if (!fund || max(d2.r, max(d2.g, d2.b)) > dl) return false;
    float gc = Y(ce) - y, gp = Y(pe) - Y(p);
    return gc * gp > 0 && abs(gp) > 0.15 && abs(gc - gp) < 0.35 * max(abs(gc), abs(gp));
}
float Str(float X, float s, float Wd)
{
    float over = s - X;
    float r = s;
    if (over > 0) { float band = Stretch * over, e = Wd - X; if (e < band) r = Wd - max(0, e) * (band - over) / band; }
    else if (over < 0) { float o2 = -over, band = Stretch * o2, e = X; if (e < band) r = max(0, e) * (band - o2) / band; }
    return r;
}
// (1.3.13, EFG7, Mode 512 = efg_lat_compartido) los 8x6 vectores de la eleccion y colores de la actual que leen los 16x8 puntos del grupo
// para la gelatina, una vez por grupo en memoria compartida (antes 32 lecturas por punto de la salida; el resultado es el mismo)
groupshared float2 gM[48];
groupshared float3 gY[48];
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 gid : SV_GroupID, uint gi : SV_GroupIndex)
{
    bool lds = (Mode & 32) != 0 && (Mode & 512) != 0;
    int2 gb0 = int2(gid.xy) * int2(4, 2) - 2;
    if (lds)
    {
        if (gi < 48)
        {
            int2 qq = clamp(gb0 + int2(gi % 8, gi / 8), int2(0, 0), int2(QW - 1, QH - 1));
            gM[gi] = Sel.Load(int3(qq, 0)).xy * 2;
            gY[gi] = YCC(Cur.SampleLevel(Lin, (float2(qq) + 0.5) * 4 * (1.0 / float2(W, H)), 0).rgb);
        }
        GroupMemoryBarrierWithGroupSync();
    }
    if (id.x >= W || id.y >= H) return;
    int3 P = int3(id.xy, 0);
    if (CutCpu != 0 || CutT.Load(int3(0, 0, 0)) > CutThr)
    {
        Out[id.xy] = float4(Cur.Load(P).rgb, 1);
        return;
    }
    // (1.3.13, EFG5) detalle quieto en este punto: la actual tal cual (como la interfaz quieta de efg_lat_hud_estricto)
    bool txtOn = (Mode & 128) != 0;
    if (txtOn && Fijo(int2(id.xy))) { Out[id.xy] = float4(Cur.Load(P).rgb, 1); return; }
    // (1.3.13, EFG7, Mode 1024 = efg_lat_texto_halo) junto a una letra quieta (a 2 puntos) tambien la actual: el fondo del aviso entre letras
    // se movia con el juego y arrastraba el borde de las letras (letras rotas / dobles)
    if (txtOn && (Mode & 1024) != 0)
    {
        int2 ip0 = int2(id.xy);
        if (Fijo(ip0 + int2(2, 0)) || Fijo(ip0 - int2(2, 0)) || Fijo(ip0 + int2(0, 2)) || Fijo(ip0 - int2(0, 2)))
        { Out[id.xy] = float4(Cur.Load(P).rgb, 1); return; }
    }
    float2 X = float2(id.xy) + 0.5, inv = 1.0 / float2(W, H);
    float2 qf = X * 0.25 - 0.5;
    int2 q0 = int2(floor(qf));
    float2 fr = qf - float2(q0);
    bool str = (Border & 1) != 0 && Stretch > 1;
    // (29-11, agente 2002, efg_lat_parche: Border bit 2) el parecido de las dos muestras en un parche y no en un punto
    bool parche = (Border & 2) != 0;
    float magMax = (float)(Mode >> 24) * (1.0 / 256) * W;   // (1.3.5, SOMBRAS) Mode bit 4 = limite de |M|; bits 24-31 = n / 256 del ancho; bit 8 = borde de interfaz suave
    float3 o[5]; float e[5]; float bw[5]; float2 scs[4];
    float3 zp = Prev.Load(P).rgb, zc = Cur.Load(P).rgb;
    float2 Mc[4]; bool rej[4];
    bool ghost = (Mode & 16) != 0;
    // (1.3.7, GELATINA) filtro bilateral guiado por los bordes de color de la ACTUAL sobre los vectores: un bloque de 4x4 de la eleccion; cada
    // candidato promedia su 3x3 con peso = parecido del color de la actual (YCoCg) entre el centro de ese texel y ESTE punto de la salida,
    // x parecido del propio vector (lo que no se mueve -el personaje central- no se mezcla con el fondo rapido). Sin esto el vector del fondo
    // se desborda sobre el borde del personaje (efecto gelatina)
    float2 Mj[16]; float cw[16];
    // (2.2.1 r3, efg_lat_acel = ACEL) LA ACELERACION de la camara: lo que va con ella se extrapolaba con la velocidad de la ultima pareja tal
    // cual. Con el global de las dos ultimas (Gm fila 1: N-2 -> N-1, fila 0: N-1 -> N) y aceleracion constante, el desplazamiento hasta t es
    // t G + (0,5 t + 0,5 t^2) (G - Gp): la muestra de la actual se coge Da mas atras. El parecido con la anterior (coste / rechazo) se mira
    // SIN esto (en la eleccion se probo y el vector acelerado casaba peor con el pasado y perdia siempre). Aceleracion limitada a la mitad de
    // la velocidad (+1) contra el ruido; si se invierte, nada (eso es Brake)
    float2 Da = 0, Gac = 0; bool acOk = false;
#ifdef ACEL
    {
        float4 ga = Gm[uint2(0, 0)], gb = Gm[uint2(1, 0)], gq = Gm[uint2(2, 0)], gd = Gm[uint2(3, 0)];
        float4 pa = Gm[uint2(0, 1)], pb = Gm[uint2(1, 1)], pq = Gm[uint2(2, 1)], pd = Gm[uint2(3, 1)];
        if (gd.x > 0.5 && pd.x > 0.5 && T > 1.001)
        {
            float sxa = (float)W / W0, ta = T - 1;
            float2 xa = X / sxa;
            float2 g0 = EvG(xa, ga, gb, gq);
            float2 gc = EvG(xa - ta * g0, ga, gb, gq);
            float2 gp = EvG(xa - ta * g0 - gc, pa, pb, pq);
            if (dot(gc, gp) > 0)
            {
                float2 a = gc - gp;
                float la = length(a), lim = ACELLIM * length(gc) + 1;
                if (la > lim) a *= lim / la;
                Da = ACEL * a * (0.5 * ta + 0.5 * ta * ta) * sxa; Gac = gc * sxa; acOk = true;
            }
        }
    }
#endif
    if ((Mode & 32) != 0)
    {
        float3 y0 = YCC(zc);
        [unroll] for (int jj = 0; jj < 16; jj++)
        {
            float3 yj;
            if (lds)
            {
                int2 lq = q0 + int2(jj & 3, jj >> 2) - 1 - gb0;
                int li = clamp(lq.y, 0, 5) * 8 + clamp(lq.x, 0, 7);
                Mj[jj] = gM[li]; yj = gY[li];
            }
            else
            {
                int2 qq = clamp(q0 + int2(jj & 3, jj >> 2) - 1, int2(0, 0), int2(QW - 1, QH - 1));
                Mj[jj] = Sel.Load(int3(qq, 0)).xy * 2;
                yj = YCC(Cur.SampleLevel(Lin, (float2(qq) + 0.5) * 4 * inv, 0).rgb);
            }
            float3 dd = yj - y0;
            cw[jj] = exp(-dot(dd, dd) * 90.0) + 0.002;
        }
    }
    [unroll] for (int i = 0; i < 4; i++)
    {
        int2 q = clamp(q0 + int2(i & 1, i >> 1), int2(0, 0), int2(QW - 1, QH - 1));
        float4 s = Sel.Load(int3(q, 0));
        float2 M = s.xy * 2;
        if ((Mode & 32) != 0)
        {
            int bx = (i & 1) + 1, by = (i >> 1) + 1;
            float sm = 4.0 + 0.25 * length(M), sw = 0; float2 sv = 0;
            [unroll] for (int ky = -1; ky <= 1; ky++)
                [unroll] for (int kx = -1; kx <= 1; kx++)
                {
                    int jj2 = (by + ky) * 4 + (bx + kx);
                    float2 dm = Mj[jj2] - M;
                    float wj = cw[jj2] * exp(-dot(dm, dm) / (2 * sm * sm));
                    sw += wj; sv += wj * Mj[jj2];
                }
            M = sv / max(sw, 1e-5);
        }
        Mc[i] = M;
        float magPen = ((Mode & 4) && dot(M, M) > magMax * magMax) ? 1 : 0;   // (1.3.5, SOMBRAS) vector absurdo: casi sin peso
#ifdef GIROK
        // (2.1.3, efg_lat_giro_freno, prueba) con un vector muy grande (giro rapido) se extrapola menos de lo que toca
        float Tm = 1.0 + (T - 1.0) * (1.0 - GIROK * smoothstep(24.0 * W / 1920.0, 96.0 * W / 1920.0, length(M)));
#else
        float Tm = T;
#endif
        float2 sc = X + (1 - Tm) * M;
        if (str) { sc.x = Str(X.x, sc.x, W); sc.y = Str(X.y, sc.y, H); }
        float3 cp = Prev.SampleLevel(Lin, (X - Tm * M) * inv, 0).rgb;
        float3 cc = Cur.SampleLevel(Lin, sc * inv, 0).rgb;
        bool two = s.w < TauF * 0.9;
        // (1.3.7, FANTASMAS) en lo oscuro la diferencia de luminancia es pequena aunque el vector sea falso: se amplifica (x1..x4)
        float dkg = ghost ? clamp(0.3 / (0.08 + max(Y(cp), Y(cc))), 1.0, 4.0) : 1.0;
        e[i] = (Mode & 1) ? s.w : two ? abs(Y(cp) - Y(cc)) * dkg : s.w;
        if (parche && two && (Mode & 1) == 0)
        {
            float dpp = 0;
            [unroll] for (int k8 = 0; k8 < 4; k8++)
            {
                float2 o8 = k8 == 0 ? float2(1.5, 0) : k8 == 1 ? float2(-1.5, 0) : k8 == 2 ? float2(0, 1.5) : float2(0, -1.5);
                dpp += abs(Y(Prev.SampleLevel(Lin, (X - Tm * M + o8) * inv, 0).rgb) - Y(Cur.SampleLevel(Lin, (sc + o8) * inv, 0).rgb));
            }
            e[i] = (2.0 * e[i] + dpp * dkg) / 6.0;
        }
        e[i] += magPen;
        // rechazo estricto en YCoCg: si la muestra de la actual (en x + (1-T) M) no se parece a la de la anterior (en x - T M) -destapado o
        // diferencia alta de luminancia (relativa: mas estricta en lo oscuro) / croma- ese vector no se usa. El color de la anterior nunca
        // entra en la salida
        rej[i] = false;
        if (ghost)
        {
            float3 ya = YCC(cp), yb = YCC(cc);
            float dyl = abs(ya.x - yb.x) / (0.06 + max(ya.x, yb.x));
            float dch = length(ya.yz - yb.yz);
            rej[i] = (dyl > 0.35 || dch > 0.12);
            if (rej[i]) e[i] += 100;
        }
        // (2.1.6, Border bit 16 = efg_lat_rastro; el error alrededor del personaje en GTA VI) hacia delante el punto X de la inventada se pinta
        // con la actual en sc = X - (T-1) M, pero M es el vector del bloque de X, no el de sc: junto al personaje quieto con el fondo pasando
        // por detras, X cae en el fondo y su vector es el del personaje (o al reves) y se arrastra / rompe el contorno. Aqui el vector del bloque
        // de ORIGEN (sc), con su prueba hacia atras (anterior en X - T M2, actual en X + (1-T) M2): si explica mejor las dos reales, se queda
        // ese (sin mezclar). RASTRO veces: 1 o 2 vueltas
        if ((Border & 16) != 0 && (Mode & 1) == 0 && two)
        {
            [unroll] for (int it = 0; it < RASTRO; it++)
            {
                int2 qs = clamp(int2(floor(sc * 0.25)), int2(0, 0), int2(QW - 1, QH - 1));
                float2 M2 = Sel.Load(int3(qs, 0)).xy * 2;
                if (dot(M2 - M, M2 - M) > 2.0)
                {
                    float2 sc2 = X + (1 - Tm) * M2;
                    if (str) { sc2.x = Str(X.x, sc2.x, W); sc2.y = Str(X.y, sc2.y, H); }
                    float3 cp2 = Prev.SampleLevel(Lin, (X - Tm * M2) * inv, 0).rgb;
                    float3 cc2 = Cur.SampleLevel(Lin, sc2 * inv, 0).rgb;
                    float dk2 = ghost ? clamp(0.3 / (0.08 + max(Y(cp2), Y(cc2))), 1.0, 4.0) : 1.0;
                    float e2 = abs(Y(cp2) - Y(cc2)) * dk2 + RASTROP;
                    bool rj2 = false;
                    if (ghost)
                    {
                        float3 ya2 = YCC(cp2), yb2 = YCC(cc2);
                        rj2 = abs(ya2.x - yb2.x) / (0.06 + max(ya2.x, yb2.x)) > 0.35 || length(ya2.yz - yb2.yz) > 0.12;
                        if (rj2) e2 += 100;
                    }
                    if (e2 < e[i]) { e[i] = e2; rej[i] = rj2; M = M2; sc = sc2; cc = cc2; cp = cp2; Mc[i] = M2; }
                }
            }
        }
        // (1.3.13, EFG5) un vector que se mueve y coge su muestra de un detalle quieto (letras de la interfaz) no vale aqui: si no, la letra
        // se pinta donde no esta (gana el 0, la actual en este punto)
        // (30-11, agente 2003, Border bit 4 = efg_lat_fuera) la muestra de la anterior (x - T M) cae fuera de la imagen: lo que entra por el
        // borde no se puede comprobar (la anterior pegada al borde no casa nunca y se rechazaba, o casaba por suerte: remiendos junto al borde).
        // Coste fijo de FUERAK x ZeroPen (efg_lat_fuera_k, de serie 1), sin rechazo: los candidatos de alrededor se mezclan y gana el movimiento que sigue al de alrededor
        if ((Border & 4) != 0)
        {
            float2 pq = X - T * M;
            if (any(pq < -0.5) || any(pq > float2(W, H) + 0.5)) { e[i] = FUERAK * ZeroPen + magPen; rej[i] = false; }
        }
        if (txtOn && dot(M, M) > 2.25 && Fijo(int2(sc))) e[i] += 100;
        o[i] = cc; scs[i] = sc;
#ifdef ACEL
        if (acOk && length(Mc[i] - Gac) < 2 + 0.25 * length(Gac)) { scs[i] = sc - Da; o[i] = Cur.SampleLevel(Lin, scs[i] * inv, 0).rgb; }
#endif
        bw[i] = ((i & 1) ? fr.x : 1 - fr.x) * ((i >> 1) ? fr.y : 1 - fr.y);
    }
#ifdef SPLAT
    // (2.1.6, efg_lat_salpica) el vector que de verdad llega aqui (llevado desde la actual): un candidato mas, en el sitio del peor; nada
    // llega = destapado (SPLAT 2: el relleno del fondo de siempre, sin estirar el personaje)
    bool hueco = false, forz = false;
    if ((Mode & 1) == 0 && T > 1.001 && (Border & 32) != 0)
    {
        int2 hp = clamp(int2(X * 0.5), int2(0, 0), int2((W + 1) / 2 - 1, (H + 1) / 2 - 1));
        uint kk = SplK.Load(int3(hp, 0));
        if (kk != 0xFFFFFFFF)
        {
            float2 Ms = float2((float)((int)((kk >> 11) & 2047) - 1024), (float)((int)(kk & 2047) - 1024));
            float2 scS = X + (1 - T) * Ms;
            if (str) { scS.x = Str(X.x, scS.x, W); scS.y = Str(X.y, scS.y, H); }
            float3 cpS = Prev.SampleLevel(Lin, (X - T * Ms) * inv, 0).rgb, ccS = Cur.SampleLevel(Lin, scS * inv, 0).rgb;
            float dkS = ghost ? clamp(0.3 / (0.08 + max(Y(cpS), Y(ccS))), 1.0, 4.0) : 1.0;
            float eS = abs(Y(cpS) - Y(ccS)) * dkS - SPLATB;
            bool rjS = false;
            if (ghost)
            {
                float3 yaS = YCC(cpS), ybS = YCC(ccS);
                rjS = abs(yaS.x - ybS.x) / (0.06 + max(yaS.x, ybS.x)) > 0.35 || length(yaS.yz - ybS.yz) > 0.12;
                if (rjS) eS += 100;
            }
            int wi = 0; float we = e[0];
            [unroll] for (int s1 = 1; s1 < 4; s1++) if (e[s1] > we) { we = e[s1]; wi = s1; }
            float spS = 0;
            [unroll] for (int a3 = 0; a3 < 4; a3++) [unroll] for (int b3 = a3 + 1; b3 < 4; b3++) spS = max(spS, length(Mc[a3] - Mc[b3]));
            if (SPLAT == 3 || (SPLAT >= 4 && spS > SPLATC))
            {
                // SPLAT 3: solo lo llevado (un avance de verdad hacia delante, con el que tapa delante): los otros candidatos fuera
                [unroll] for (int s3 = 0; s3 < 4; s3++) e[s3] += 100;
                we = 1e9; forz = true;
            }
            if (eS < we)
            {
                [unroll] for (int s2 = 0; s2 < 4; s2++) if (s2 == wi) { e[s2] = eS; o[s2] = ccS; scs[s2] = scS; Mc[s2] = Ms; rej[s2] = rjS; bw[s2] = max(bw[s2], 0.25); }
            }
        }
        else hueco = SPLAT >= 2;
    }
#endif
    float2 st = St.Load(int3(min(int2(id.xy) / 2, int2(W0 - 1, H0 - 1)), 0));
    // (1.3.7, HUD ESTRICTO, Mode bit 64 = efg_lat_hud_estricto) interfaz quieta (minimapa, marcadores, subtitulos): sin extrapolar, la actual tal cual
    // (30-11, agente 2003, Border bit 8 = efg_lat_hud_igual) y solo si el punto es IGUAL en las dos reales: lo que St da por quieto y se
    // mueve un poco (el arma en primera persona que se balancea, lo oscuro / liso) se extrapola con el juego en vez de quedarse en la actual
    float3 dz = abs(zp - zc);
    bool hudIg = (Border & 8) == 0 || max(dz.r, max(dz.g, dz.b)) < HUDIG;
    if ((Mode & 64) != 0 && st.x >= StillN && st.y > 0.5 && hudIg) { Out[id.xy] = float4(zc, 1); return; }
    float dk4 = ghost ? clamp(0.3 / (0.08 + max(Y(zp), Y(zc))), 1.0, 4.0) : 1.0;
    e[4] = abs(Y(zp) - Y(zc)) * dk4 + (st.x >= StillN ? 0 : ZeroPen);
    o[4] = zc;
    bw[4] = 0.5;
#ifdef SPLAT
    if (forz) e[4] += 100;
#endif
    // (28-11, EFG8, Mode 2048 = efg_lat_fin_global) un 6o candidato: el MODELO GLOBAL de la camara en este punto (Gm, el de la eleccion). Donde
    // los vectores de alrededor estan mal (movimientos grandes, cambio brusco de la camara) ganaba el 0 o un remiendo: manchas de la actual sin
    // mover con borde dentado (bloques rotos). Paga ZeroPen / 2 (los locales ganan si casan igual); si los 4 locales se rechazan y el global
    // no, el relleno es el global en vez del de la mediana
    // (solo se compila con efg_lat_fin_global=1, FINGLOBAL: apagado, el codigo de mas costaba ~10 % mas de inventadas tarde con DLSS 5)
    float3 og = zc; float eg = 1e9; bool gRej = true;
#ifdef FINGLOBAL
    if ((Mode & 2048) != 0)
    {
        float4 ga = Gm[uint2(0, 0)], gb2 = Gm[uint2(1, 0)], gc2 = Gm[uint2(2, 0)], gd = Gm[uint2(3, 0)];
        if (gd.x > 0.5)
        {
            float sxg = (float)W / W0;
            float2 x0 = X / sxg;
            float2 g0 = EvG(x0, ga, gb2, gc2);
            float2 Mg = EvG(x0 - (T - 1) * g0, ga, gb2, gc2) * sxg;
            float2 scg = X + (1 - T) * Mg;
#ifdef ACEL
            float2 scg0 = scg;   // (2.2.1 r3: el parecido sin la aceleracion; la muestra con ella)
#endif
            if (str) { scg.x = Str(X.x, scg.x, W); scg.y = Str(X.y, scg.y, H); }
            float3 cpg = Prev.SampleLevel(Lin, (X - T * Mg) * inv, 0).rgb, ccg = Cur.SampleLevel(Lin, scg * inv, 0).rgb;
            float dkgg = ghost ? clamp(0.3 / (0.08 + max(Y(cpg), Y(ccg))), 1.0, 4.0) : 1.0;
            eg = abs(Y(cpg) - Y(ccg)) * dkgg + 0.5 * ZeroPen;
            gRej = false;
            if (ghost)
            {
                float3 ya = YCC(cpg), yb = YCC(ccg);
                gRej = abs(ya.x - yb.x) / (0.06 + max(ya.x, yb.x)) > 0.35 || length(ya.yz - yb.yz) > 0.12;
                if (gRej) eg += 100;
            }
            if (txtOn && dot(Mg, Mg) > 2.25 && Fijo(int2(scg))) { eg += 100; gRej = true; }
            og = ccg;
#ifdef ACEL
            if (acOk && ACELG) og = Cur.SampleLevel(Lin, (scg0 - Da) * inv, 0).rgb;
#endif
        }
    }
#endif
    float em = min(min(min(e[0], e[1]), min(e[2], e[3])), min(e[4], eg));
    float wk[5];
    float sg = ghost ? Sigma * 0.5 : Sigma;   // ganador casi unico: sin doble imagen entre candidatos
#ifdef DURO
    // (2.1.6, efg_lat_duro) en un contorno (los 4 vectores de alrededor muy distintos: personaje / fondo) la eleccion casi sin mezcla: el
    // vector del objeto o el del fondo, no los dos a medias (la aureola / el doble del contorno)
    {
        float sp = 0;
        [unroll] for (int a1 = 0; a1 < 4; a1++) [unroll] for (int b1 = a1 + 1; b1 < 4; b1++) sp = max(sp, length(Mc[a1] - Mc[b1]));
        sg *= lerp(1.0, DURO, saturate((sp - 3.0) / 6.0));
    }
#endif
    [unroll] for (int k0 = 0; k0 < 5; k0++) wk[k0] = (bw[k0] + 0.05) * exp(-(e[k0] - em) / sg);
    float wg = eg < 1e8 ? 0.3 * exp(-(eg - em) / sg) : 0;
    if (Mode & 2)
    {
        // (1.3.5, EFGLAT r12) efg_lat_nitido: el candidato que mas pesa con Catmull-Rom (si pesa mas que el 0, que ya va sin mover)
        float wb = wk[4]; int kb = -1;
        [unroll] for (int k1 = 0; k1 < 4; k1++) if (wk[k1] > wb) { wb = wk[k1]; kb = k1; }
        if (kb >= 0)
        {
            float2 sb = scs[0];
            [unroll] for (int k2 = 1; k2 < 4; k2++) if (k2 == kb) sb = scs[k2];
            float3 ob = saturate(Cr(Cur, sb, float2(W, H)));
            [unroll] for (int k3 = 0; k3 < 4; k3++) if (k3 == kb) o[k3] = ob;
        }
    }
    float3 acc = og * wg; float ws = wg;
    [unroll] for (int k = 0; k < 5; k++) { acc += o[k] * wk[k]; ws += wk[k]; }
    float3 res = saturate(acc / ws);
    if (ghost && rej[0] && rej[1] && rej[2] && rej[3] && !gRej) res = saturate(og);   // (28-11, EFG8) el global casa: el relleno es el
#ifdef SPLAT
    else if (ghost && ((rej[0] && rej[1] && rej[2] && rej[3]) || hueco))
#else
    else if (ghost && rej[0] && rej[1] && rej[2] && rej[3])
#endif
    {
        // (1.3.7, FANTASMAS) DESOCLUIDO: ningun vector casa. Se copia el pixel del fondo vecino (el candidato de la mediana vectorial de los
        // 4 vectores: el que menos se aparta de los demas, que es el del fondo y no el del objeto que tapaba), de la actual y sin mezclar
        int vm = 0; float vb = 1e9;
        [unroll] for (int a = 0; a < 4; a++)
        {
            float sd = 0;
            [unroll] for (int b = 0; b < 4; b++) sd += length(Mc[a] - Mc[b]);
            if (sd < vb) { vb = sd; vm = a; }
        }
        float3 fill = o[0];
        [unroll] for (int c = 1; c < 4; c++) if (c == vm) fill = o[c];
        // y dentro de la caja YCoCg 3x3 de la actual en ese punto (nada que no exista en la imagen: sin halos oscuros ni cielo manchado)
        float2 sv = scs[0];
        [unroll] for (int c2 = 1; c2 < 4; c2++) if (c2 == vm) sv = scs[c2];
        float3 lo = 9, hi = -9;
        [unroll] for (int n = 0; n < 5; n++)
        {
            float2 of2 = n == 0 ? float2(0, 0) : n == 1 ? float2(1, 0) : n == 2 ? float2(-1, 0) : n == 3 ? float2(0, 1) : float2(0, -1);
            float3 nc = YCC(Cur.SampleLevel(Lin, (sv + of2) * inv, 0).rgb);
            lo = min(lo, nc); hi = max(hi, nc);
        }
#ifdef HUECOP
        // (2.1.6, efg_lat_hueco_anterior) lo que el personaje destapa: el fondo de la ANTERIOR reproyectado con el vector del fondo (alli aun no
        // lo tapaba si el fondo se mueve respecto al personaje), dentro de la caja del fondo de la actual; si se sale mucho, como antes
        {
            float2 Mv = Mc[0];
            [unroll] for (int c3 = 1; c3 < 4; c3++) if (c3 == vm) Mv = Mc[c3];
            float3 fp = YCC(Prev.SampleLevel(Lin, (X - T * Mv) * inv, 0).rgb);
            float3 fpc = clamp(fp, lo, hi);
            if (length(fp - fpc) < 0.08) fill = YCCinv(fp);
        }
#endif
        float3 fy = clamp(YCC(fill), lo, hi);
        res = saturate(YCCinv(fy));
    }
    // (1.3.13, EFG7, Mode bits 16-19 = efg_lat_desenfoque) poca confianza (el mejor candidato casa mal): mezcla con un desenfoque corto a lo
    // largo de su vector (desenfoque de movimiento en vez de bloques rotos)
    uint dsf = (Mode >> 16) & 15;
    if (dsf != 0)
    {
        float wd = (float)dsf * 0.125 * saturate((em - (float)((Mode >> 20) & 15) * 0.005) * DSFK);   // (28-11, EFG8: DSFK, 10 = como antes)
        float wb2 = wk[4]; int kd = -1;
        [unroll] for (int k4 = 0; k4 < 4; k4++) if (wk[k4] > wb2) { wb2 = wk[k4]; kd = k4; }
        if (wd > 0.001 && kd >= 0)
        {
            float2 md = Mc[0], sd = scs[0];
            [unroll] for (int k5 = 1; k5 < 4; k5++) if (k5 == kd) { md = Mc[k5]; sd = scs[k5]; }
            float ml = length(md);
            if (ml > 2)
            {
                float2 stp = md * (min(ml, 48.0) / ml) * ((float)((Mode >> 12) & 15) * 0.0625);
                float3 bl = res;
                [unroll] for (int k6 = 1; k6 <= 2; k6++)
                    bl += Cur.SampleLevel(Lin, (sd + stp * k6) * inv, 0).rgb + Cur.SampleLevel(Lin, (sd - stp * k6) * inv, 0).rgb;
                res = lerp(res, saturate(bl * 0.2), min(wd, 1.0));
            }
        }
    }
    if (Mode & 8)
    {
        // (1.3.5, SOMBRAS) borde de la interfaz quieta sin escalon (como en EfgShaders.Fin): fuera pegado a ella, hasta medio camino hacia la quieta
        float sx = (float)W / W0, cv = 0;
        float2 of[5] = { float2(0, 0), float2(2, 0), float2(-2, 0), float2(0, 2), float2(0, -2) };
        bool hSelf = false;
        [unroll] for (int ci = 0; ci < 5; ci++)
        {
            float2 hq = St.Load(int3(clamp(int2((X + of[ci] * sx) / sx), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
            bool h = hq.x >= StillN && hq.y > 0.5;
            if (ci == 0) hSelf = h;
            cv += h ? 0.2 : 0;
        }
        if (!hSelf && cv > 0) res = lerp(res, saturate(zc), 0.5 * cv);
    }
    Out[id.xy] = float4(res, 1);
}";
    }
}
