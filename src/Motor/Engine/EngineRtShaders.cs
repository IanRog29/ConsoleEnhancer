// EngineRtShaders.cs - 24-11-2026 (1.3.3, decima ronda, agente RTX). Enhanced RT (experimental): los sombreadores. C# 5
//
// Codigo propio, escrito desde cero para ConsoleEnhancer (GPL-3.0, LICENSE): nada copiado de otras aplicaciones ni de sombreadores ajenos.
// La captura de la consola no trae profundidad ni normales: se ESTIMAN de la propia imagen (relieve por luma: lo que es mas claro que su
// entorno sobresale, lo mas oscuro se hunde; las normales salen del gradiente de ese relieve). Sobre ese campo de alturas se trazan rayos en
// espacio de pantalla (marcha por pasos en varias direcciones, horizonte maximo de cada una): lo que tapa el rayo da la OCLUSION (sombras de
// contacto) y el color de lo que encuentra da la LUZ REBOTADA (iluminacion global de un rebote: lo claro de al lado aclara y tiñe, lo
// oscuro oscurece). Pocas muestras por imagen con ruido que cambia cada imagen y acumulacion temporal reproyectada con vectores de
// movimiento PROPIOS (busqueda por bloques en dos niveles sobre la luma reducida), con rechazo de lo destapado y recorte por la vecindad
// (sin estelas), y un filtro espacial que respeta los bordes. El HUD / texto se protege: lo que no se mueve mientras alrededor si (y los
// bordes muy fuertes) no se toca.
// Todos: cs_5_1 con la raiz comun (Shaders.RootSig: b0 = 16 constantes, t0..t7, u0..u1, s0 lineal con borde fijo).
namespace ConsoleEnhancer.Motor
{
    static class RtShaders
    {
        // 1. Captura (inColor, resolucion de entrada) -> resolucion de trabajo: color en luz lineal (rgb) + luma perceptual (a), y la luma sola
        // c0: ancho y alto de trabajo, factor (1-4) | c1: 1/ancho y 1/alto de la entrada
        public const string Prep = @"
cbuffer C : register(b0) { uint WW, WH, S, P0; float IFW, IFH, P1, P2; uint4 P3; uint4 P4; }
Texture2D<float4> Src : register(t0);
SamplerState L : register(s0);
RWTexture2D<float4> OutC : register(u0);
RWTexture2D<float> OutL : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    float2 c = (float2(id.xy) + 0.5) * S;          // centro del bloque SxS en pixeles de la entrada
    float3 a;
    if (S <= 2) a = Src.SampleLevel(L, c * float2(IFW, IFH), 0).rgb;
    else
    {
        float o = S * 0.25;
        a = 0.25 * (Src.SampleLevel(L, (c + float2(-o, -o)) * float2(IFW, IFH), 0).rgb + Src.SampleLevel(L, (c + float2(o, -o)) * float2(IFW, IFH), 0).rgb +
                    Src.SampleLevel(L, (c + float2(-o, o)) * float2(IFW, IFH), 0).rgb + Src.SampleLevel(L, (c + float2(o, o)) * float2(IFW, IFH), 0).rgb);
    }
    float y = dot(a, float3(0.2126, 0.7152, 0.0722));
    OutC[id.xy] = float4(pow(max(a, 0), 2.2), y);
    OutL[id.xy] = y;
}";

        // 2. Luma de trabajo -> luma gruesa (1/4 por lado: media de 4x4 con 4 tomas bilineales) y (1.3.4) el color grueso (lineal + luma) para
        // la luz rebotada lejana y el reflejo (suave: 1/4 por lado ya es un desenfoque). c0: ancho y alto gruesos | c1: 1/ancho y 1/alto de trabajo
        public const string Down = @"
cbuffer C : register(b0) { uint CW, CH, P0, P1; float IW, IH, P2, P3; uint4 P4; uint4 P5; }
Texture2D<float> Src : register(t0);
Texture2D<float4> SrcC : register(t1);
SamplerState L : register(s0);
RWTexture2D<float> Out : register(u0);
RWTexture2D<float4> OutC : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= CW || id.y >= CH) return;
    float2 c = float2(id.xy) * 4.0 + 2.0;
    float2 i = float2(IW, IH);
    Out[id.xy] = 0.25 * (Src.SampleLevel(L, (c + float2(-1, -1)) * i, 0) + Src.SampleLevel(L, (c + float2(1, -1)) * i, 0) +
                         Src.SampleLevel(L, (c + float2(-1, 1)) * i, 0) + Src.SampleLevel(L, (c + float2(1, 1)) * i, 0));
    OutC[id.xy] = 0.25 * (SrcC.SampleLevel(L, (c + float2(-1, -1)) * i, 0) + SrcC.SampleLevel(L, (c + float2(1, -1)) * i, 0) +
                          SrcC.SampleLevel(L, (c + float2(-1, 1)) * i, 0) + SrcC.SampleLevel(L, (c + float2(1, 1)) * i, 0));
}";

        // 3. El relieve estimado: altura = luma (algo suavizada) - su media ancha (de la gruesa), en -1..1; y la fuerza del borde (para el
        // texto / HUD de mucho contraste); (1.3.4) en zw la direccion hacia lo mas claro a gran escala (de donde viene la luz, para las sombras con
        // direccion). c0: ancho y alto de trabajo | c1: 1/ancho, 1/alto gruesos, radio de la media (px gruesos), ganancia | c2: radio de la luz (px gruesos)
        public const string Height = @"
cbuffer C : register(b0) { uint WW, WH, P0, P1; float ICW, ICH, R, G; float RL, Suave, Sil, P7; uint4 P4; }
Texture2D<float> Lw : register(t0);
Texture2D<float> Lc : register(t1);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
float Ld(int2 p) { return Lw.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
// (1.3.13, rt_siluetas) cuanto es la toma q de la MISMA superficie que el punto de luma r: por encima de ~Sil de diferencia es otra cosa (cielo junto a
// un edificio, texto sobre el fondo) y no entra en la media: sin esto el relieve hacia una rampa a cada lado de la silueta = halo
float Misma(float q, float r) { float d = (q - r) / Sil; return exp(-d * d); }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float c = Ld(p), l = Ld(p + int2(-1, 0)), r = Ld(p + int2(1, 0)), u = Ld(p + int2(0, -1)), d = Ld(p + int2(0, 1));
    // (suavizado de radio ~2: el grano de las texturas -grava, hierba- no es relieve; si no, oscurece un poco TODO lo texturado)
    float sm = 0.25 * c + 0.125 * (l + r + u + d) + 0.0625 * (Ld(p + int2(-2, -2)) + Ld(p + int2(2, -2)) + Ld(p + int2(-2, 2)) + Ld(p + int2(2, 2)))
             + 0.0625 * (Ld(p + int2(-2, 0)) + Ld(p + int2(2, 0)) + Ld(p + int2(0, -2)) + Ld(p + int2(0, 2)));
    float2 uv = (float2(p) + 0.5) * 0.25 * float2(ICW, ICH);
    // (1.3.4) aun mas suave (hacia la luma gruesa, ~4x4 px): con la fuerza de ahora el grano fino daba un moteado sucio en suelos y chapas
    // (25-11: la gruesa sola aun dejaba la grava / piedras sueltas como manchas negras: se desenfoca otra vez, ~1,5 px gruesos = ~6 de trabajo;
    // quedan los relieves grandes -base de muros, bajo coches, matorrales- y no el grano de la textura)
    float2 icw = float2(ICW, ICH) * 1.5;
    float lcb;
    if (Sil > 0)
    {
        float acc = 0.2 * sm, ws = 0.2;
        [unroll] for (int i = 0; i < 5; i++)
        {
            float2 oc = i == 0 ? float2(0, 0) : i == 1 ? float2(icw.x, 0) : i == 2 ? float2(-icw.x, 0) : i == 3 ? float2(0, icw.y) : float2(0, -icw.y);
            float q = Lc.SampleLevel(L, uv + oc, 0), w = (i == 0 ? 0.36 : 0.16) * Misma(q, sm);
            acc += w * q; ws += w;
        }
        lcb = acc / ws;
    }
    else
        lcb = 0.36 * Lc.SampleLevel(L, uv, 0) + 0.16 * (Lc.SampleLevel(L, uv + float2(icw.x, 0), 0) + Lc.SampleLevel(L, uv - float2(icw.x, 0), 0) +
                                                        Lc.SampleLevel(L, uv + float2(0, icw.y), 0) + Lc.SampleLevel(L, uv - float2(0, icw.y), 0));
    sm = lerp(sm, lcb, Suave);
    float m = 0, wsum = 0;
    [unroll] for (int k = 0; k < 8; k++)
    {
        float a = k * 0.785398;
        float2 o = float2(cos(a), sin(a)) * R * float2(ICW, ICH);
        float q1 = Lc.SampleLevel(L, uv + o, 0), q2 = Lc.SampleLevel(L, uv + o * 0.5, 0);
        float w1 = Sil > 0 ? Misma(q1, sm) : 1, w2 = Sil > 0 ? Misma(q2, sm) : 1;
        m += w1 * q1 + w2 * q2;
        wsum += w1 + w2;
    }
    // (con siluetas: el peso 2 va a la luma de aqui; si casi nada de alrededor es la misma superficie, el relieve queda en 0)
    m = (m + 2 * (Sil > 0 ? sm : Lc.SampleLevel(L, uv, 0))) / (wsum + 2);
    // (compresion suave: los saltos muy grandes -siluetas contra el cielo, texto- no dan un relieve enorme que oscurezca su borde)
    float x = (sm - m) * G;
    // (29-11, rt_oscuro; 'en Bloodborne apenas se percibe') en lo oscuro la misma forma da una diferencia de luma pequena: relieve relativo a la
    // luma de alrededor (como el ojo: el contraste, no la diferencia), hasta P7 veces; lo claro (media >= 0,35) como antes
    if (P7 > 1) x *= clamp(0.35 / max(m, 0.02), 1.0, P7);
    float h = x / (1 + abs(x));
    float e = max(max(abs(c - l), abs(c - r)), max(abs(c - u), abs(c - d)));
    // de donde viene la luz: gradiente de la luma gruesa a dos escalas grandes (hacia lo mas claro)
    float2 ic = float2(ICW, ICH);
    float2 gl = 0;
    [unroll] for (int j = 1; j <= 2; j++)
    {
        float rr = RL * j;
        gl += float2(Lc.SampleLevel(L, uv + float2(rr, 0) * ic, 0) - Lc.SampleLevel(L, uv - float2(rr, 0) * ic, 0),
                     Lc.SampleLevel(L, uv + float2(0, rr) * ic, 0) - Lc.SampleLevel(L, uv - float2(0, rr) * ic, 0));
    }
    Out[id.xy] = float4(h, e, gl);
}";

        // 4. Vectores gruesos: un hilo = un bloque de 4x4 px gruesos (16x16 de trabajo). Busqueda completa +-5 alrededor de 0 y +-1 alrededor
        // del vector de la imagen anterior en este bloque y sus 4 vecinos (sigue los paneos rapidos que aceleran). Sale (dx, dy) en px gruesos
        // de ahora -> anterior, y el error. c0: ancho y alto gruesos, bloques x / y | c1: historia valida
        public const string MvCoarse = @"
cbuffer C : register(b0) { uint CW, CH, BW, BH; uint Valid, P0, P1, P2; uint4 P3; uint4 P4; }
Texture2D<float> Cur : register(t0);
Texture2D<float> Prev : register(t1);
Texture2D<float4> MvPrev : register(t2);
RWTexture2D<float4> Out : register(u0);
float Lp(Texture2D<float> t, int2 p) { return t.Load(int3(clamp(p, int2(0, 0), int2(CW - 1, CH - 1)), 0)); }
float Sad(int2 o, int2 v)
{
    float s = 0;
    [unroll] for (int y = 0; y < 4; y++) [unroll] for (int x = 0; x < 4; x++) s += abs(Lp(Cur, o + int2(x, y)) - Lp(Prev, o + int2(x, y) + v));
    return s;
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= BW || id.y >= BH) return;
    if (Valid == 0) { Out[id.xy] = float4(0, 0, 0, 0); return; }
    int2 o = int2(id.xy) * 4;
    float best = Sad(o, int2(0, 0)) - 0.02; int2 bv = int2(0, 0);   // (lo quieto, un poco preferido: HUD y fondos lisos)
    for (int y = -5; y <= 5; y++)
        for (int x = -5; x <= 5; x++)
        {
            float s = Sad(o, int2(x, y)) + 0.004 * (abs(x) + abs(y));
            if (s < best) { best = s; bv = int2(x, y); }
        }
    // (1.3.5) giros rapidos: +-5 gruesos son +-60 px a 4K por imagen y un giro normal a 30/s da 100-130 (Fallout 4): busqueda ancha
    // +-12 (+-144 px a 4K) de 2 en 2 y afinada +-1 alrededor de la mejor
    int2 wv = bv; float wb = best;
    for (int y3 = -12; y3 <= 12; y3 += 2)
        for (int x3 = -12; x3 <= 12; x3 += 2)
        {
            if (abs(x3) <= 5 && abs(y3) <= 5) continue;
            float s = Sad(o, int2(x3, y3)) + 0.004 * (abs(x3) + abs(y3));
            if (s < wb) { wb = s; wv = int2(x3, y3); }
        }
    if (any(wv != bv))
    {
        int2 c0 = wv;
        for (int y4 = -1; y4 <= 1; y4++)
            for (int x4 = -1; x4 <= 1; x4++)
            {
                int2 v = c0 + int2(x4, y4);
                float s = Sad(o, v) + 0.004 * (abs(v.x) + abs(v.y));
                if (s < wb) { wb = s; wv = v; }
            }
        best = wb; bv = wv;
    }
    int2 nb[5] = { int2(0, 0), int2(-1, 0), int2(1, 0), int2(0, -1), int2(0, 1) };
    [unroll] for (int k = 0; k < 5; k++)
    {
        int2 b = clamp(int2(id.xy) + nb[k], int2(0, 0), int2(BW - 1, BH - 1));
        int2 c = int2(round(MvPrev.Load(int3(b, 0)).xy));
        if (abs(c.x) <= 4 && abs(c.y) <= 4) continue;   // (ya en la busqueda completa)
        for (int y2 = -1; y2 <= 1; y2++)
            for (int x2 = -1; x2 <= 1; x2++)
            {
                int2 v = c + int2(x2, y2);
                float s = Sad(o, v) + 0.004 * (abs(x2) + abs(y2)) - 0.01;
                if (s < best) { best = s; bv = v; }
            }
    }
    Out[id.xy] = float4(bv, best / 16.0, 0);
}";

        // 5. Vectores finos: un hilo = un bloque de 8x8 px de trabajo. Candidatos: 0 y los gruesos de su bloque y los 4 vecinos (x4); cada uno
        // +-1 con el error de 16 tomas (una de cada 2x2; los repetidos una vez). Sale (dx, dy) en px de trabajo ahora -> anterior.
        // c0: ancho y alto de trabajo, bloques finos x / y | c1: bloques gruesos x / y, historia valida
        public const string MvFine = @"
cbuffer C : register(b0) { uint WW, WH, FBW, FBH; uint CBW, CBH, Valid, P0; float MSc, P31, P32, P33; uint4 P4; }
Texture2D<float> Cur : register(t0);
Texture2D<float> Prev : register(t1);
Texture2D<float4> MvC : register(t2);
Texture2D<float2> Mvm : register(t3);   // (2.1.3, rt_vectores_motor) los vectores del motor (px de la entrada, ahora -> anterior)
RWTexture2D<float4> Out : register(u0);
float Lp(Texture2D<float> t, int2 p) { return t.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
float Sad2(int2 o, int2 v)
{
    float s = 0;
    [unroll] for (int y = 0; y < 8; y += 2) [unroll] for (int x = 0; x < 8; x += 2) s += abs(Lp(Cur, o + int2(x, y)) - Lp(Prev, o + int2(x, y) + v));
    return s;
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= FBW || id.y >= FBH) return;
    if (Valid == 0) { Out[id.xy] = float4(0, 0, 0, 0); return; }
    int2 o = int2(id.xy) * 8;
    int2 cb = int2(id.xy) / 2;
    int2 cand[7];
    cand[0] = int2(0, 0);
    int2 nb[5] = { int2(0, 0), int2(-1, 0), int2(1, 0), int2(0, -1), int2(0, 1) };
    [unroll] for (int k = 0; k < 5; k++) cand[k + 1] = int2(round(MvC.Load(int3(clamp(cb + nb[k], int2(0, 0), int2(CBW - 1, CBH - 1)), 0)).xy * 4.0));
    // (2.1.3, rt_vectores_motor) el vector del motor en el centro del bloque (los de DLSS SR / la generacion / Enhanced Aliasing: busqueda a la
    // resolucion de entrada, por punto, con consenso), como 7o candidato: gana si casa mejor que los propios (gruesos, a 1/4 de trabajo)
    int nc = 6;
    if ((P0 & 1) != 0)
    {
        uint iw, ih; Mvm.GetDimensions(iw, ih);
        float2 cm = (float2(o) + 4.0) * MSc;
        float2 mvm = Mvm.Load(int3(clamp(int2(cm), int2(0, 0), int2(iw - 1, ih - 1)), 0)) / MSc;
        if (all(isfinite(mvm)) && all(abs(mvm) < 256)) { cand[6] = int2(round(mvm)); nc = 7; }
    }
    float best = 1e9; int2 bv = int2(0, 0);
    [loop] for (int c = 0; c < nc; c++)
    {
        bool rep = false;
        for (int j = 0; j < c; j++) rep = rep || all(cand[j] == cand[c]);
        if (rep) continue;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                int2 v = cand[c] + int2(x, y);
                float s = Sad2(o, v) + 0.003 * (abs(x) + abs(y)) - (c == 0 && x == 0 && y == 0 ? 0.01 : 0.0);
                if (s < best) { best = s; bv = v; }
            }
    }
    // (1.3.5) medio pixel: parabola sobre el error de los vecinos (con vectores enteros la historia se traia con hasta 0,5 px de trabajo
    // -1,5 a 4K- de error cada imagen y el efecto temblaba / se arrastraba en los paneos lentos)
    float s0 = Sad2(o, bv);
    float sxm = Sad2(o, bv - int2(1, 0)), sxp = Sad2(o, bv + int2(1, 0)), sym = Sad2(o, bv - int2(0, 1)), syp = Sad2(o, bv + int2(0, 1));
    float dx = sxm + sxp - 2 * s0, dy = sym + syp - 2 * s0;
    float2 fr = float2(dx > 1e-4 ? clamp(0.5 * (sxm - sxp) / dx, -0.5, 0.5) : 0, dy > 1e-4 ? clamp(0.5 * (sym - syp) / dy, -0.5, 0.5) : 0);
    Out[id.xy] = float4(float2(bv) + fr, best / 16.0, 0);
}";

        // 6. El trazado: por cada punto, Dirs rayos en el plano de la imagen (direccion que gira con un ruido propio por punto y por imagen)
        // que marchan Steps pasos sobre el campo de alturas; en cada rayo, el horizonte mas alto encontrado tapa (OCLUSION de contacto).
        // (1.3.4, "no se nota") Ademas:
        //  - SOMBRA CON DIRECCION: un rayo hacia la luz (lo mas claro a gran escala, con un sesgo hacia arriba: casi toda la luz de un juego
        //    viene de arriba) a ~35 grados de elevacion: si el relieve de ese lado sube mas que el rayo, este punto queda en su sombra (sombras
        //    de contacto que caen hacia un lado, no un oscurecido alrededor). Lo muy claro y liso (cielo, lamparas) no proyecta sombra.
        //  - LUZ REBOTADA LEJANA: Dirs x 2 tomas del color grueso (desenfocado) a 1,2-4 radios, pesadas por si su superficie mira hacia ese
        //    lado (normal estimada) y por la distancia: la luz que llega de alrededor RELATIVA a la de aqui, con su color (rel - 1: 0 en una
        //    zona igual, > 0 junto a algo mas claro -lo ilumina y tiñe-, < 0 junto a algo mas oscuro).
        // Sale rgb = luz rebotada (rel - 1, lineal, con signo), a = oclusion total (contacto + sombra, 0 = nada tapa).
        // c0: ancho y alto de trabajo, imagen, Dirs | c1: Steps, radio (px de trabajo), altura (px de trabajo por unidad de relieve), sesgo
        // c2: inicio (px), fuerza de la sombra, radio de la luz lejana (px de trabajo), sesgo hacia arriba de la luz | c3: 1/ancho y 1/alto gruesos
        public const string Trace = @"
cbuffer C : register(b0) { uint WW, WH, Frame, Dirs; uint Steps; float Rad, Hpx, Bias; float Start, Shd, FarR, Up; float ICW, ICH, Thick, Cont; }
Texture2D<float4> He : register(t0);
Texture2D<float4> Col : register(t1);
Texture2D<float4> CCol : register(t2);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
float Hash(uint2 p, uint f)
{
    uint h = p.x * 1664525u + p.y * 22695477u + f * 2891336453u;
    h ^= h >> 16; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
    return (h & 0xFFFFFF) / 16777216.0;
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    uint nD = Dirs & 255; float Sil = (Dirs >> 8) * 0.001;   // (1.3.13, rt_siluetas, en milesimas)
    float2 isz = 1.0 / float2(WW, WH);
    float2 p = float2(id.xy) + 0.5;
    float yp = Col.Load(int3(id.xy, 0)).a, yp4 = CCol.SampleLevel(L, p * isz, 0).a;
    float4 he = He.Load(int3(id.xy, 0));
    float h0 = he.x * Hpx;
    float3 c0 = Col.Load(int3(id.xy, 0)).rgb;
    float y0 = max(dot(c0, float3(0.2126, 0.7152, 0.0722)), 0.03);
    // normal estimada del relieve (gradiente a 2 px de trabajo)
    float2 gh = float2(He.SampleLevel(L, (p + float2(2, 0)) * isz, 0).x - He.SampleLevel(L, (p - float2(2, 0)) * isz, 0).x,
                       He.SampleLevel(L, (p + float2(0, 2)) * isz, 0).x - He.SampleLevel(L, (p - float2(0, 2)) * isz, 0).x);
    // ruido de baja discrepancia: rejilla 4x4 fija (cuadrado latino para el giro de los rayos, Bayer para el paso)
    // (1.3.5: muchos fallos visuales sobre todo moviendo la camara) FIJO en el tiempo: antes cambiaba cada imagen y lo tenia que
    // promediar la acumulacion, que al mover la camara se tira (destapado / vectores) -> el ruido salia entero y las sombras temblaban.
    // Ahora el patron 4x4 lo quita el paso de limpieza (5x5 periodico) en la misma imagen; con Frame != 0 (rt_estable=0) se vuelve a lo de antes
    uint2 q = id.xy & 3;
    static const float bay[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    float n1 = frac(((q.x * 4 + ((q.y * 3 + q.x) & 3)) + 0.5) / 16.0 + Frame * 0.618034);
    float n2 = Frame == 0 ? (bay[q.y * 4 + q.x] + 0.5) / 16.0 : frac(Hash(id.xy, Frame) + Frame * 0.754878);
    float occ = 0; float3 irr = 0; float wir = 0;
    for (uint k = 0; k < nD; k++)
    {
        float a = (k + n1) * 6.283185 / nD;
        float2 d = float2(cos(a), sin(a));
        float maxS = Bias, o = 0;
        for (uint s = 0; s < Steps; s++)
        {
            float t = (s + n2) / Steps;
            float dist = Start + (Rad - Start) * t * t;   // (no desde el pixel de al lado: lo de al lado es textura, no algo que tape)
            float2 uv = (p + d * dist) * isz;
            if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) break;
            float dz = He.SampleLevel(L, uv, 0).x * Hpx - h0;
            // grosor: un salto de relieve muy grande es otra cosa por delante / detras (silueta contra el cielo), no un relieve que tape
            float fall = saturate((Thick - dz / Hpx) * 2.0);
            float sn = lerp(Bias, dz * rsqrt(dist * dist + dz * dz), fall);
            // (1.3.5, rt_contacto) lo que tapa de lejos pesa menos ((1-t)^2 en vez de 1-t^2): la sombra se queda pegada al contacto y no deja
            // una banda ancha oscura junto a cada borde (halo que se desliza sobre el fondo al moverse la camara: paralaje)
            // (1.3.13) solo tapa lo que es de la misma superficie (o casi): una silueta con mucho salto de luma no oscurece lo de al lado
            // (rt2) y una LUZ no tapa: algo muy claro (lampara, chispa, nube, nieve al sol) y mas claro que este punto dibujaba un cerco
            // oscuro a su alrededor (el relieve sale de la luma: lo mas claro 'sobresale')
            if (sn > maxS)
            {
                float yq = Col.SampleLevel(L, uv, 0).a;
                if (Sil > 0) sn = lerp(Bias, sn, saturate(2.2 - abs(yq - yp) / Sil));
                sn = lerp(sn, min(sn, Bias), smoothstep(0.68, 0.88, yq) * smoothstep(0.04, 0.16, yq - yp));
            }
            if (sn > maxS) { o += (sn - maxS) * lerp(1.0 - t * t, (1.0 - t) * (1.0 - t) * 1.6, Cont); maxS = sn; }
        }
        occ += o;
        // luz que llega de lejos por este lado (color grueso, ya desenfocado), si la superficie mira hacia alli
        float face = saturate(0.55 - dot(gh, d) * 1.5);
        [unroll] for (int j = 0; j < 2; j++)
        {
            float dist = FarR * (0.3 + 0.7 * (j + n2) * 0.5);
            float2 uv = (p + d * dist) * isz;
            if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) continue;
            float4 cc = CCol.SampleLevel(L, uv, 0);
            float w = face * (1.0 - 0.5 * (j + n2) * 0.5);
            if (Sil > 0) { float dl = (cc.a - yp4) / (2.5 * Sil); w *= exp(-dl * dl); }
            irr += w * cc.rgb; wir += w;
        }
    }
    occ = saturate(occ / nD);
    // (la DIFERENCIA con el color de aqui, relativa a su luz: una zona de un solo color no cambia -ni se satura-; junto a algo mas claro
    // sube, junto a algo de otro color se tiñe de el)
    // (contra el color DESENFOCADO de aqui, no el del pixel: si no, es un desenfoque que lava la textura)
    float4 cl = CCol.SampleLevel(L, p * isz, 0);
    float yl = max(cl.a * cl.a, 0.03);   // (luma perceptual -> ~lineal)
    if (Sil > 0) { irr += 0.3 * cl.rgb; wir += 0.3; }   // (1.3.13: con pocas tomas validas la luz rebotada tiende a nada, no a la unica que quede)
    float3 gi = wir > 1e-3 ? clamp((irr / wir - cl.rgb) / max(yl, y0 * 0.5), -0.5, 2.0) : float3(0, 0, 0);
    // la sombra con direccion
    float2 gl = he.zw;
    // (1.3.5) la luz casi siempre de arriba y el gradiente grande solo la inclina (antes x4: la direccion cambiaba con lo que entraba en
    // pantalla al girar y la sombra saltaba de lado)
    float2 ld = float2(0, -Up) + gl * 1.5;
    float lg = length(ld);
    float sh = 0;
    if (Shd > 0 && lg > 1e-3)
    {
        ld /= lg;
        float2 jit = float2(-ld.y, ld.x) * (n1 - 0.5) * 0.35;           // (un poco de penumbra: la luz no es un punto)
        float2 dd = normalize(ld + jit);
        const float tanE = 0.7;
        [unroll] for (int s2 = 0; s2 < 6; s2++)
        {
            float t = (s2 + n2) / 6.0;
            float dist = Start + 2.0 * Rad * t;
            float2 uv = (p + dd * dist) * isz;
            if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) break;
            float4 hs = He.SampleLevel(L, uv, 0);
            float dz = hs.x * Hpx - h0;
            float fall = saturate((Thick - dz / Hpx) * 2.0);
            float ys = CCol.SampleLevel(L, uv, 0).a;
            float sky = 1 - smoothstep(0.78, 0.92, ys) * (1 - smoothstep(0.03, 0.08, hs.y));   // lo muy claro y liso no proyecta
            if (Sil > 0) sky *= saturate(2.2 - abs(ys - yp4) / Sil);   // (1.3.13) ni da sombra con direccion
            float v = saturate((dz - dist * tanE) / (0.45 * Hpx)) * fall * sky * (1.0 - 0.6 * t);   // (1.3.5: umbral mas suave, 0,25 -> 0,45: sin saltos si / no)
            sh = max(sh, v);
        }
    }
    float tot = 1 - (1 - occ) * (1 - Shd * sh);
    Out[id.xy] = float4(gi, saturate(tot));
}";

        // 6b. (1.3.5) Limpieza en la misma imagen: el trazado lleva un patron fijo 4x4 (giro y paso de los rayos); una ventana 5x5 con los
        // bordes a 0,5 pesa cada fase del patron igual (la -2 y la +2 son la misma) y lo quita del todo en lo liso, sin depender de la
        // historia (que al mover la camara se tira). Respeta los bordes del relieve y de la luma (no mezcla la oclusion de un objeto con la
        // del fondo: sin halos). c0: ancho y alto de trabajo | c1: peso del relieve, peso de la luma
        public const string Den = @"
cbuffer C : register(b0) { uint WW, WH, P0, P1; float Kh, Kl, P2, P3; uint4 P4; uint4 P5; }
Texture2D<float4> Noisy : register(t0);
Texture2D<float4> He : register(t1);
Texture2D<float> Lw : register(t2);
RWTexture2D<float4> Out : register(u0);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float h0 = He.Load(int3(p, 0)).x, l0 = Lw.Load(int3(p, 0));
    float4 acc = 0; float ws = 0;
    [unroll] for (int y = -2; y <= 2; y++) [unroll] for (int x = -2; x <= 2; x++)
    {
        int2 q = clamp(p + int2(x, y), int2(0, 0), int2(WW - 1, WH - 1));
        float w = (abs(x) == 2 ? 0.5 : 1.0) * (abs(y) == 2 ? 0.5 : 1.0);
        float lq = Lw.Load(int3(q, 0));
        w *= exp(-abs(He.Load(int3(q, 0)).x - h0) * Kh - abs(lq - l0) * Kl) * (1.0 - smoothstep(0.05, 0.12, abs(lq - l0)));   // (1.3.7) y corte duro por borde de luma: la sombra del personaje no sangra al cielo
        acc += Noisy.Load(int3(q, 0)) * w; ws += w;
    }
    Out[p] = acc / max(ws, 1e-5);
}";

        // (1.3.11) Sobel de la luma de trabajo de ahora (normalizado: un escalon de d da d), para el A-Trous y para tirar la historia en los bordes
        public const string Sobel = @"
cbuffer C : register(b0) { uint WW, WH, P0, P1; uint4 P2; uint4 P3; uint4 P4; }
Texture2D<float> Lw : register(t0);
RWTexture2D<float> Out : register(u0);
float L(int2 p) { return Lw.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float a0 = L(p + int2(-1, -1)), a1 = L(p + int2(0, -1)), a2 = L(p + int2(1, -1)), b0 = L(p + int2(-1, 0)), b2 = L(p + int2(1, 0));
    float d0 = L(p + int2(-1, 1)), d1 = L(p + int2(0, 1)), d2 = L(p + int2(1, 1));
    float gx = (a2 + 2 * b2 + d2) - (a0 + 2 * b0 + d0), gy = (d0 + 2 * d1 + d2) - (a0 + 2 * a1 + a2);
    Out[p] = 0.25 * sqrt(gx * gx + gy * gy);
}";

        // (1.3.11) A-Trous (nucleo B3 5x5 con paso 1 y 2) sobre la oclusion y la luz de ESTA imagen: el peso solo por parecido de luma y croma del
        // color de ahora (sigma_color) y del Sobel; no cruza bordes (la cabeza oscura contra el cielo azul) y no mira imagenes anteriores
        // c0: ancho, alto, paso | c1.x: sigma
        public const string Atrous = @"
cbuffer C : register(b0) { uint WW, WH, Step, P0; float Sigma; float3 P1; uint4 P2; uint4 P3; }
Texture2D<float4> In : register(t0);
Texture2D<float4> Col : register(t1);
Texture2D<float> Sob : register(t2);
RWTexture2D<float4> Out : register(u0);
float3 Yc(int2 q)   // luma y croma (gamma aproximada: raiz)
{
    float4 c = Col.Load(int3(q, 0));
    float3 g = sqrt(max(c.rgb, 0));
    return float3(c.a, g.r - c.a, g.b - c.a);
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    static const float K[3] = { 0.375, 0.25, 0.0625 };
    float3 c0 = Yc(p); float s0 = Sob.Load(int3(p, 0));
    float inv = 1.0 / (2.0 * Sigma * Sigma);
    float4 acc = 0; float ws = 0;
    [unroll] for (int y = -2; y <= 2; y++) [unroll] for (int x = -2; x <= 2; x++)
    {
        int2 q = clamp(p + int2(x, y) * (int)Step, int2(0, 0), int2(WW - 1, WH - 1));
        float3 d = Yc(q) - c0;
        float w = K[abs(x)] * K[abs(y)] * exp(-dot(d, d) * inv - abs(Sob.Load(int3(q, 0)) - s0) * 8.0);
        acc += In.Load(int3(q, 0)) * w; ws += w;
    }
    Out[p] = acc / max(ws, 1e-6);
}";

        // 7. Acumulacion temporal: la historia de la imagen anterior traida con los vectores finos (bilineal), recortada a la media +-1,25
        // desviaciones de la vecindad 3x3 de lo de ahora y tirada donde la luma reproyectada no casa (destapado, corte de escena). El HUD:
        // lo que no cambia en su sitio con movimiento alrededor (y con detalle) sube la mascara; lo que cambia la baja; quieto todo, se queda.
        // c0: ancho y alto de trabajo, bloques finos x / y | c1: historia valida, largo maximo, -, - | c2: 1/ancho, 1/alto de trabajo
        public const string Accum = @"
cbuffer C : register(b0) { uint WW, WH, FBW, FBH; uint Valid; float MaxLen, Clip, P1; uint HistA, HistB; float Lim, Des; float4 Rj; }
Texture2D<float4> Noisy : register(t0);
Texture2D<float4> HistP : register(t1);
Texture2D<float4> Mv : register(t2);
Texture2D<float> Lc : register(t3);
Texture2D<float> Lp : register(t4);
Texture2D<float4> HudP : register(t5);
Texture2D<float4> ColN : register(t6);   // (1.3.7) el color de trabajo de AHORA (lineal): base N
Texture2D<float> SobN : register(t7);    // (1.3.11) Sobel de la luma de ahora
SamplerState L : register(s0);
RWTexture2D<float4> Hist : register(u0);
RWTexture2D<float4> Hud : register(u1);
float LcAt(int2 p) { return Lc.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
// (1.3.7) 'tono' escalar del base: (azul - rojo) / suma, en -1..1. Cielo azul ~ +0,45; cabeza / roca oscura y gris ~ 0; piedra calida < 0. Se guarda en Hud.w
// y asi la imagen anterior lo trae reproyectado sin otra textura
float Tone(float3 c) { return (c.b - c.r) / (c.r + c.g + c.b + 0.02); }
float2 MvAt(float2 px) { return Mv.SampleLevel(L, px / 8.0 / float2(FBW, FBH), 0).xy; }
// (1.3.6, ghosting) El recorte de la historia se hace en YCoCg (la luz rebotada lleva signo y color: el recorte por canal RGB dejaba pasar
// tintes viejos como texturas fantasma flotando) con una caja (AABB) y proyectando HACIA el centro de la caja en vez de recortar cada canal
float3 ToYc(float3 c) { return float3(0.25 * c.r + 0.5 * c.g + 0.25 * c.b, 0.5 * c.r - 0.5 * c.b, -0.25 * c.r + 0.5 * c.g - 0.25 * c.b); }
float3 FromYc(float3 c) { return float3(c.x + c.y - c.z, c.x + c.z, c.x - c.y - c.z); }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float2 pc = float2(p) + 0.5;
    float4 n = Noisy.Load(int3(p, 0));
    float4 m1 = 0, m2 = 0; float lmin = 9, lmax = -9;
    float4 vmin = 9, vmax = -9;   // (1.3.5, SOMBRAS) caja (AABB) de la vecindad 3x3
    float3 y1 = 0, y2 = 0, ymin = 9, ymax = -9;   // (1.3.6) lo mismo del color en YCoCg
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 q = clamp(p + int2(x, y), int2(0, 0), int2(WW - 1, WH - 1));
        float4 v = Noisy.Load(int3(q, 0)); m1 += v; m2 += v * v; vmin = min(vmin, v); vmax = max(vmax, v);
        float3 yc = ToYc(v.rgb); y1 += yc; y2 += yc * yc; ymin = min(ymin, yc); ymax = max(ymax, yc);
        float l = Lc.Load(int3(q, 0)); lmin = min(lmin, l); lmax = max(lmax, l);
    }
    m1 /= 9; m2 /= 9; y1 /= 9; y2 /= 9;
    float4 sd = sqrt(max(m2 - m1 * m1, 0));
    float3 ysd = sqrt(max(y2 - y1 * y1, 0));
    float toneN = Tone(ColN.Load(int3(p, 0)).rgb);
    if ((Valid & 1) == 0) { Hist[p] = n; Hud[p] = float4(0, 1, 0, toneN); return; }
    float2 mv = MvAt(pc);
    float mvMax = length(mv);
    [unroll] for (int k = 0; k < 4; k++)
    {
        float2 o = float2(k & 1 ? 12 : -12, k & 2 ? 12 : -12);
        mvMax = max(mvMax, length(MvAt(pc + o)));
    }
    float lc = LcAt(p), l0 = Lp.Load(int3(p, 0));
    float gr = max(max(abs(lc - LcAt(p + int2(1, 0))), abs(lc - LcAt(p + int2(-1, 0)))), max(abs(lc - LcAt(p + int2(0, 1))), abs(lc - LcAt(p + int2(0, -1)))));
    float4 hp = HudP.Load(int3(p, 0));
    float hud = hp.x;
    if (mvMax > 1.5)
    {
        float d0 = abs(lc - l0);
        // (1.3.13, rt_hud_estricto) antes +0,3 / -0,15: en asfalto, roca o pared con grano en movimiento coincidia lo bastante a menudo como para subir
        // sola (manchas sin efecto que cambiaban de sitio). Un HUD de verdad esta quieto imagen tras imagen: sube despacio y baja deprisa
        bool estricto = (Valid & 0x40000000u) != 0;
        if (d0 < 0.012 && gr > 0.04) hud = min(1, hud + (estricto ? 0.15 : 0.3));
        else if (d0 > (estricto ? 0.022 : 0.03)) hud = max(0, hud - (estricto ? 0.4 : 0.15));
    }
    // (1.3.6, ghosting) desoclusion: los vectores de los 4 vecinos (a 12 px) difieren de el de aqui = borde de algo que se mueve contra el fondo,
    // lo destapado no tiene historia valida; y movimiento rapido: los vectores fallan y la historia arrastra texturas viejas
    float mvDiff = 0;
    [unroll] for (int k5 = 0; k5 < 4; k5++)
        mvDiff = max(mvDiff, length(MvAt(pc + float2(k5 & 1 ? 12 : -12, k5 & 2 ? 12 : -12)) - mv));
    float disoc = saturate((mvDiff - 1.5) / 4.0);
    float fast = saturate((mvMax - 6.0) / 14.0);
    float2 mu = hud > 0.5 ? float2(0, 0) : mv;
    float2 pp = pc + mu;
    bool ok = pp.x >= 0 && pp.y >= 0 && pp.x <= WW && pp.y <= WH;
    float2 uvp = pp / float2(WW, WH);
    float lr = Lp.SampleLevel(L, uvp, 0);
    // (1.3.7) en lo oscuro la luma casa por poco aunque la historia sea de otra cosa (retencion extra = estelas): tolerancia relativa a la luma
    float lcm = max(lc, lr);
    float tolL = lerp(0.008, 0.025, smoothstep(0.0, 0.12, lcm));
    if (lr < lmin - tolL || lr > lmax + tolL) ok = false;   // (1.3.6: 0,04 -> 0,025)
    if (disoc > 0.6 && hud < 0.5) ok = false;   // (1.3.7: 0,85 -> 0,6)
    // (1.3.7, fantasmas) RECHAZO ESTRICTO de desoclusion ANTES de acumular: el base de ahora (N) contra el base anterior reproyectado (N-1 en uv + mv; los
    // vectores van de ahora a la anterior, asi que uv_prev = uv - (movimiento real), con el signo y la escala de los vectores de este motor): si la luma o
    // el tono cambian de golpe (el cielo que se descubre tras la silueta oscura) la superficie es otra y la historia se tira ENTERA (peso 0). Igual con el
    // flujo rapido (giro): alli los vectores fallan y la historia arrastra siluetas. Des = rt_desoc (0 = apagado), Rj = flujo (px de trabajo), tono, luma.
    float chP = HudP.SampleLevel(L, uvp, 0).w;
    if (Des > 0)
    {
        float kD = 1.0 / max(Des, 0.05);
        float dl = abs(lc - lr);
        float thrL = (Rj.z * kD + 0.3 * gr) * lerp(0.6, 1.0, smoothstep(0.0, 0.12, lcm));
        float dch = abs(toneN - chP) * smoothstep(0.02, 0.1, lcm);
        if (dl > thrL || dch > Rj.y * kD) ok = false;
        if (Rj.x > 0 && mvMax > Rj.x * kD) ok = false;
    }
    // (1.3.7) la historia se trae de uv + mv (los vectores van de ahora a la anterior): fuera de [0,1], o en el borde de la imagen donde el
    // movimiento es discontinuo, no hay historia valida
    if (disoc > 0.3 && (pp.x < 1.0 || pp.y < 1.0 || pp.x > WW - 1.0 || pp.y > WH - 1.0)) ok = false;
    // (2.2.0, rt_mov_estable: bit 29 de Valid) el usuario: ""con Enhanced RT, al moverse las sombras parpadean"". La historia se tiraba ENTERA con
    // cualquier movimiento de mas de rt_hist_flujo (1,5 px de trabajo) y se acortaba con la velocidad: moviendo la camara cada imagen salia del
    // trazado de esa imagen sola (ruido nuevo cada vez = parpadeo). Ahora, con la reproyeccion valida (ok: la luma casa, sin desoclusion), la
    // historia sigue pesando en movimiento (la caja YCoCg, apretada con la velocidad, quita las estelas); solo el giro brusco (8 veces el umbral)
    // la tira; el salto de luma tolera el detalle de la textura (medio pixel de reproyeccion en un borde); y donde queda poca historia, lo de
    // ahora entra alisado con su vecindad 3x3 en vez de tal cual
    bool movEst = (Valid & 0x20000000u) != 0;
    float len = ok ? min(HudP.SampleLevel(L, uvp, 0).y + 1, MaxLen) : 1;
    len = lerp(len, 1, saturate(max(disoc * 0.9, fast * (movEst ? 0.35 : 0.8))));
    float spPrev = ok ? HudP.SampleLevel(L, uvp, 0).z : hp.z;
    // (1.3.5, SOMBRAS, rt_salto = P1 > 0) saltos bruscos (la senal HDMI en 2D: cortes, destellos, arranques de giro): la luma reproyectada se aparta
    // de la de ahora, o la velocidad salta contra la suavizada de antes -> la historia casi no pesa (alfa hacia 1), el recorte se aprieta
    // y ademas se limita a la caja (min / max) de la vecindad 3x3
    float jump = 0;
    if (P1 > 0)
    {
        float jl = saturate((abs(lc - lr) - 0.05) / 0.15), jf = saturate((mvMax - spPrev - 3.0) / 6.0);
        jump = saturate(max(jl, jf) * P1);
        len = lerp(len, 1, jump);
    }
    float4 h = HistP.SampleLevel(L, uvp, 0);
    // (1.3.5) lo de ahora ya viene limpio (paso 6b): la vecindad es fiable y el recorte deja poca deriva (sin estelas)
    float ce = Clip * (1 - 0.5 * jump) * (1 - 0.6 * max(disoc, fast));   // (1.3.6: la caja se aprieta con desoclusion o movimiento rapido)
    // AABB en YCoCg = interseccion de la caja de varianza y la de min / max de la vecindad; la historia se proyecta hacia su centro
    float3 bc = y1, be = ce * ysd + 0.02;
    float3 lo = max(bc - be, ymin - 0.03), hi = min(bc + be, ymax + 0.03);
    lo = min(lo, bc); hi = max(hi, bc);
    float3 cc = 0.5 * (lo + hi), ee = 0.5 * (hi - lo) + 1e-5;
    float3 hv = ToYc(h.rgb) - cc;
    float3 ar = abs(hv) / ee;
    float mx = max(ar.x, max(ar.y, ar.z));
    if (mx > 1) hv /= mx;
    h.rgb = FromYc(cc + hv);
    h.a = clamp(h.a, m1.a - ce * sd.a - 0.02, m1.a + ce * sd.a + 0.02);
    if (P1 > 0) h.a = clamp(h.a, vmin.a - 0.02, vmax.a + 0.02);
    // (1.3.7) mezcla temporal: la historia pesa como mucho 0,75 (quieto; antes hasta 1 - 1/8), 0 con desoclusion o sin historia valida y menos
    // en lo oscuro (soft-knee de la luma por debajo de 0,06: sin retencion extra en negros, donde una estela se ve mas)
    float knee = smoothstep(0.0, 0.06, lcm);
    float hMax = f16tof32(HistA), hLuma = f16tof32(HistA >> 16), hFlow = f16tof32(HistB), hSob = f16tof32(HistB >> 16);
    float hw = ok ? min(1.0 - 1.0 / len, hMax) : 0.0;
    hw *= lerp(0.35, 1.0, knee);
    hw *= 1.0 - smoothstep(0.2, 0.6, disoc);
    // (1.3.11) corte instantaneo (0, sin transicion): salto de luma contra la anterior reproyectada, flujo, o borde de la imagen de ahora
    if (!movEst)
    {
        if ((hLuma > 0 && abs(lc - lr) > hLuma) || (hFlow > 0 && mvMax > hFlow) || (hSob > 0 && SobN.Load(int3(p, 0)) > hSob)) hw = 0.0;
    }
    else
    {
        float sob = SobN.Load(int3(p, 0));
        if ((hLuma > 0 && abs(lc - lr) > hLuma + 0.5 * gr) || (hFlow > 0 && mvMax > hFlow * 8.0) || (hSob > 0 && sob > hSob * 1.6)) hw = 0.0;
        else if (ok && disoc < 0.3)
        {
            // en movimiento (por encima del umbral de antes) un suelo de historia que baja con la velocidad y en los bordes fuertes
            float movT = hFlow > 0 ? saturate((mvMax - hFlow) / (hFlow * 6.0)) : 0;
            float suelo = lerp(0.55, 0.3, movT) * (hSob > 0 ? 1.0 - smoothstep(hSob, hSob * 1.6, sob) : 1.0) * lerp(0.35, 1.0, knee);
            if (mvMax > hFlow) hw = max(hw, min(suelo, hMax));
        }
        // poca historia: lo de ahora alisado con su vecindad (menos ruido nuevo cada imagen)
        n = lerp(n, m1, 0.6 * (1.0 - saturate(hw / 0.4)) * (1.0 - saturate(gr / 0.08)));
    }
    float4 r = lerp(n, h, hw);
    // (1.3.6, ronda 13, rt_limite) Limite de cambio por imagen: la historia (sin recortar, ya reproyectada) solo puede moverse Lim hacia lo de ahora. Con el
    // movimiento la historia se tira / se acorta y lo de ahora pasaba entero: cada variacion de la estimacion (bordes que reman medio pixel, la vecindad que
    // cambia) era un parpadeo. Asi los saltos sueltos se alisan en varias imagenes; lo que se mueve con el contenido no pierde nada (ya viene reproyectado)
    // y lo nuevo (destapado, corte: ok = falso, o salto fuerte de luma) entra directo.
    // (1.3.6, ghosting) el limite parte de la historia YA recortada (antes de la sin recortar: dejaba pasar justo la estela que el recorte quitaba) y
    // no se aplica con desoclusion ni movimiento rapido (alli lo de ahora entra directo)
    if (ok && Lim > 0 && jump < 0.5 && disoc < 0.3 && fast < (movEst ? 0.6 : 0.3) && lcm > 0.06)
        r = h + clamp(r - h, -Lim, Lim);
    if (Valid & 0x80000000u) r = clamp(r, vmin, vmax);   // (1.3.11) dentro de la envolvente 3x3 de lo de ahora: nada de N-1 se queda marcado
    Hist[p] = r;
    // (1.3.5) velocidad local SUAVIZADA en el tiempo (reproyectada; ~5 imagenes): con la de cada imagen la bajada del efecto al girar
    // iba y venia con el ruido de los vectores y era ella misma un parpadeo
    float spd = spPrev + (mvMax - spPrev) * (mvMax > spPrev ? 0.5 : 0.12);   // (1.3.6: baja deprisa al empezar a girar, vuelve despacio al parar: sin 'respirar')
    Hud[p] = float4(hud, len, spd, toneN);
}";

        // 8. Filtro espacial que respeta los bordes (3x3 con paso 2-3 segun lo que lleva acumulado): peso por distancia, por parecido del
        // relieve y de la luma. Y aqui mismo (a la resolucion de trabajo, barato) el FACTOR final de la imagen: k = 1 - ao * oclusion + gi *
        // luz rebotada (menos en lo muy oscuro: no aplasta los negros), con el HUD y los bordes muy fuertes protegidos; sale k^(1/2,2) (con
        // gamma pura, (c^2,2 * k)^(1/2,2) = c * k^(1/2,2): la mezcla a 4K es una multiplicacion) y en a la luma de trabajo (para subir de
        // resolucion respetando los bordes). c0: ancho y alto de trabajo, depuracion | c1: fuerza AO, fuerza GI, fuerza total, proteger HUD
        // (1.3.12, GHOSTING) cuanto de cerca queda un borde: el maximo del relieve de alrededor (hasta 18 puntos), en dos pasadas (filas y
        // columnas) y SIN huecos. Antes el filtro miraba 8 direcciones a 5, 11 y 18 puntos: cada borde salia repetido a esas distancias (copias
        // fantasma de los trazos sobre las zonas lisas). c0: ancho, alto, 1 = filas (lee .y del relieve) / 0 = columnas (lee lo de las filas)
        public const string Dilate = @"
cbuffer C : register(b0) { uint WW, WH, Rows, P0; uint4 P1; uint4 P2; uint4 P3; }
Texture2D<float4> A : register(t0);
RWTexture2D<float> Dst : register(u0);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy), mx = int2(WW - 1, WH - 1), dir = Rows != 0 ? int2(1, 0) : int2(0, 1);
    float m = 0;
    [unroll] for (int d = -18; d <= 18; d++)
    {
        float k = abs(d);
        float w = k <= 5 ? 1.0 : k <= 11 ? lerp(1.0, 0.9, (k - 5) / 6.0) : lerp(0.9, 0.7, (k - 11) / 7.0);
        float4 v = A.Load(int3(clamp(p + dir * d, int2(0, 0), mx), 0));
        m = max(m, w * (Rows != 0 ? v.y : v.x));
    }
    Dst[p] = m;
}";

        // (1.3.12, MANCHAS / rt2, 'parece de baja resolucion') el factor es LUZ: no puede llevar el dibujo de la imagen a la resolucion de
        // trabajo (contornos negros escalonados de ~3 px de salida junto a cada borde y salpicado en las texturas). Se promedia (dos pasadas,
        // +-24 puntos, tomas apretadas cerca y separadas lejos): en lo LISO ancho (+-12 de desviacion) y solo con lo liso de luma casi igual;
        // en lo demas corto (rt_difusion puntos) y hasta con saltos de textura (< 0,12): la sombra queda blanda, con la misma fuerza media, y
        // solo respeta las siluetas de verdad (salto > 0,3). c0: ancho, alto, 1 = filas / 0 = columnas | c1.x: rt_difusion
        // t0 = lo que se promedia (rgb el factor, a la luma), t1 = relieve
        public const string Flat = @"
cbuffer C : register(b0) { uint WW, WH, Rows, P0; float Spread, Lo, Hi, P1; uint4 P2; uint4 P3; }
Texture2D<float4> A : register(t0);
Texture2D<float4> He : register(t1);
RWTexture2D<float4> Dst : register(u0);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy), mx = int2(WW - 1, WH - 1), dir = Rows != 0 ? int2(1, 0) : int2(0, 1);
    float4 c = A.Load(int3(p, 0));
    float liso = 1.0 - smoothstep(0.02, 0.06, He.Load(int3(p, 0)).y);
    float kd = Spread > 0 ? 0.5 / (Spread * Spread) : 1e3;
    float3 acc = 0; float ws = 0;
    [unroll] for (int k = -12; k <= 12; k++)
    {
        int d = k + (k * abs(k)) / 12;                 // 0, 1, 2, 3, 5, 7, 9, 11, 13, 15, 18, 21, 24
        float gap = 1.0 + abs(k) / 6.0;                // lo que representa cada toma
        int2 q = clamp(p + dir * d, int2(0, 0), mx);
        float4 v = A.Load(int3(q, 0));
        float dl = abs(v.a - c.a);
        float wl = exp(-d * d / 288.0) * exp(-dl * 22.0) * (1.0 - 0.95 * smoothstep(0.02, 0.06, He.Load(int3(q, 0)).y));
        float wd = exp(-d * d * kd) * (1.0 - smoothstep(Lo, Hi, dl));
        float w = gap * lerp(wd, wl, liso);
        acc += v.rgb * w; ws += w;
    }
    Dst[p] = float4(ws > 1e-4 ? acc / ws : c.rgb, c.a);
}";

        // (28-11, "el enhanced rt hace que zonas donde ya parpadean parpadeen mucho mas") El factor sale de la luma de ESTA imagen: donde la
        // captura ya parpadea (hierba, vallas, texturas finas con dientes) cada destello cambia el relieve y la sombra lo sigue en el mismo
        // sentido y la acumulacion tira la historia (la luma no casa): el factor tiembla, el doble que en lo estable (medido: en proporcion no
        // multiplica el parpadeo de la captura; es su propio temblor, que se suma). Aqui, despues de todo el filtrado: lo que
        // parpadea la entrada en este punto (cambio de la luma frente a la anterior reproyectada, sin contar lo que cambia la media de alrededor:
        // eso es contenido nuevo), recordado unas imagenes (sube deprisa, baja despacio); alli el factor se mezcla con el de la imagen anterior
        // reproyectado (no sigue al destello) y se baja algo el efecto. Con la imagen quieta y estable no cambia nada (peso 0).
        // c0: ancho, alto, FBW, FBH | c1: valida, peso maximo, umbral bajo y alto del parpadeo | c2: velocidad tope (px de trabajo), bajada
        public const string Estab = @"
cbuffer C : register(b0) { uint WW, WH, FBW, FBH; uint Valid; float K, Lo, Hi; float Vmax, Aten, P0, P1; uint4 P3; }
Texture2D<float4> Cur : register(t0);
Texture2D<float4> Prev : register(t1);
Texture2D<float> FlkP : register(t2);
Texture2D<float> Lc : register(t3);
Texture2D<float> Lp : register(t4);
Texture2D<float4> Mv : register(t5);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
RWTexture2D<float> Flk : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy), mx = int2(WW - 1, WH - 1);
    float4 c = Cur.Load(int3(p, 0));
    if (Valid == 0 || (K <= 0 && Aten <= 0)) { Out[p] = c; Flk[p] = 0; return; }
    float2 pc = float2(p) + 0.5;
    float2 mv = Mv.SampleLevel(L, pc / 8.0 / float2(FBW, FBH), 0).xy;
    float2 pp = pc + mv;
    bool ok = pp.x >= 0.5 && pp.y >= 0.5 && pp.x <= WW - 0.5 && pp.y <= WH - 0.5;
    float2 isz = 1.0 / float2(WW, WH), uvp = pp * isz;
    float lc = Lc.Load(int3(p, 0)), lr = Lp.SampleLevel(L, uvp, 0);
    float m = 0, mp = 0, lmin = 9, lmax = -9;
    float3 fmin = 9, fmax = -9;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 q = clamp(p + int2(x, y), int2(0, 0), mx);
        float l = Lc.Load(int3(q, 0)); m += l; lmin = min(lmin, l); lmax = max(lmax, l);
        mp += Lp.SampleLevel(L, (pp + float2(x, y)) * isz, 0);
        float3 f = Cur.Load(int3(q, 0)).rgb; fmin = min(fmin, f); fmax = max(fmax, f);
    }
    m /= 9; mp /= 9;
    // el cambio de este punto que la vecindad explica (la textura sigue ahi y sus puntos cambian); si cambia la media es otra cosa
    float inst = max(abs(lc - lr) - 1.5 * abs(m - mp), 0.0);
    if (lr < lmin - 0.04 || lr > lmax + 0.04) ok = false;
    float fp = ok ? FlkP.SampleLevel(L, uvp, 0) : 0.0;
    float fe = ok ? lerp(fp, inst, inst > fp ? 0.5 : 0.12) : inst;
    Flk[p] = fe;
    float s = smoothstep(Lo, Hi, fe);
    float slow = 1.0 - smoothstep(0.5 * Vmax, Vmax, length(mv));
    float w = ok ? K * s * slow : 0.0;
    float4 h = Prev.SampleLevel(L, uvp, 0);
    h.rgb = clamp(h.rgb, fmin - 0.06, fmax + 0.06);
    float3 r = lerp(c.rgb, h.rgb, w);
    // (el efecto solo se baja donde parpadea de verdad: de alto a 4x alto; medido, con el mismo umbral que la mezcla bajaba el efecto en todo lo que se mueve)
    r = lerp(r, 1.0, Aten * smoothstep(Hi, 4.0 * Hi, fe));
    Out[p] = float4(r, c.a);
}";

        public const string Filter = @"
cbuffer C : register(b0) { uint WW, WH, DbgF; float Tope; float Ao, Gi, Str, HudOn; float Refl, RRange, Tint, Giro; float EdgeK, StepMax; float Borde, GiroV; }   // (1.3.7) EdgeK, StepMax: antes FBW / FBH (sin uso)
Texture2D<float4> Hist : register(t0);
Texture2D<float4> He : register(t1);
Texture2D<float4> Col : register(t2);
Texture2D<float4> Hud : register(t3);
Texture2D<float4> CCol : register(t4);
Texture2D<float4> Mv : register(t5);
Texture2D<float> Dil : register(t6);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
RWTexture2D<float4> OutR : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    uint Dbg = DbgF & 15; bool HaloOn = (DbgF & 256) != 0, Halo2 = (DbgF & 32) != 0;   // (29-11, agente 2002: bit 32 = rt_halo=2)   // (2.1.2: & 15, sin rt_rodilla_media -16- ni los bits 6-7 de rt_oscuro_auto)
    float4 he0 = He.Load(int3(p, 0));
    float4 c0 = Col.Load(int3(p, 0));
    float h0 = he0.x, l0 = c0.a;
    float len = Hud.Load(int3(p, 0)).y;
    // (1.3.7) radio mas corto (antes paso 3 / 2: ~3 px de trabajo que cruzaban siluetas) y edge-stopping muy estricto: pesos de relieve y luma x EdgeK,
    // el borde de Sobel de la luma de aqui los aprieta aun mas, y la luma del PUNTO MEDIO del paso (un borde estrecho entre dos tomas parecidas) cuenta
    int st = max(1, (int)StepMax - (len < 4 ? 0 : 1));
    float sg = 0;
    {
        int2 mx = int2(WW - 1, WH - 1);
        float a0 = Col.Load(int3(clamp(p + int2(-1, -1), int2(0, 0), mx), 0)).a, a1 = Col.Load(int3(clamp(p + int2(0, -1), int2(0, 0), mx), 0)).a, a2 = Col.Load(int3(clamp(p + int2(1, -1), int2(0, 0), mx), 0)).a;
        float b0 = Col.Load(int3(clamp(p + int2(-1, 0), int2(0, 0), mx), 0)).a, b2 = Col.Load(int3(clamp(p + int2(1, 0), int2(0, 0), mx), 0)).a;
        float d0 = Col.Load(int3(clamp(p + int2(-1, 1), int2(0, 0), mx), 0)).a, d1 = Col.Load(int3(clamp(p + int2(0, 1), int2(0, 0), mx), 0)).a, d2 = Col.Load(int3(clamp(p + int2(1, 1), int2(0, 0), mx), 0)).a;
        float gx = (a2 + 2 * b2 + d2) - (a0 + 2 * b0 + d0), gy = (d0 + 2 * d1 + d2) - (a0 + 2 * a1 + a2);
        sg = sqrt(gx * gx + gy * gy);
    }
    float kE = EdgeK * (1.0 + 3.0 * smoothstep(0.05, 0.3, sg));
    float4 acc = 0; float ws = 0; float lsum = 0;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 q = clamp(p + int2(x, y) * st, int2(0, 0), int2(WW - 1, WH - 1));
        float lq = Col.Load(int3(q, 0)).a;
        lsum += lq;
        float lm = Col.Load(int3(clamp(p + int2(x, y) * st / 2, int2(0, 0), int2(WW - 1, WH - 1)), 0)).a;
        float w = exp(-0.5 * (x * x + y * y)) * exp(-abs(He.Load(int3(q, 0)).x - h0) * 6.0 * kE) * exp(-(abs(lq - l0) + abs(lm - l0)) * 10.0 * kE) * (1.0 - smoothstep(0.05, 0.12, max(abs(lq - l0), abs(lm - l0))));
        acc += Hist.Load(int3(q, 0)) * w; ws += w;
    }
    float4 f = acc / max(ws, 1e-4);
    float hud = 0;
    [unroll] for (int k = 0; k < 5; k++)
    {
        int2 o = k == 0 ? int2(0, 0) : int2(k & 1 ? 2 : -2, k & 2 ? 2 : -2);
        hud = max(hud, Hud.Load(int3(clamp(p + o, int2(0, 0), int2(WW - 1, WH - 1)), 0)).x);
    }
    float prot = (1 - HudOn * smoothstep(0.25, 0.6, hud)) * (1 - 0.7 * smoothstep(0.22, 0.45, he0.y));
    // (1.3.5: muchos fallos al mover la camara) Al girar / panear rapido el relieve estimado cambia de una imagen a otra (paralaje, lo que
    // entra en pantalla) y el efecto fuerte se ve temblar y arrastrarse: se baja con la velocidad local suavizada en el tiempo (paso 7, px
    // de trabajo por imagen; 6 = ~18 px a 4K: nada; 30 = ~90 px a 4K, giro normal a 30/s: -Giro). Quieto o andando despacio queda entero.
    if (Giro > 0)
    {
        float vm = 0;
        [unroll] for (int k9 = 0; k9 < 5; k9++)
        {
            float2 o9 = k9 == 0 ? float2(0, 0) : float2(k9 & 1 ? 24 : -24, k9 & 2 ? 24 : -24);
            vm += 0.2 * Hud.SampleLevel(L, (float2(p) + 0.5 + o9) / float2(WW, WH), 0).z;
        }
        prot *= 1 - Giro * smoothstep(GiroV, GiroV * 5.0, vm);   // (1.3.6: GiroV 6 -> 4 px de trabajo: empieza a bajar antes, en los paneos lentos)
    }
    // (1.3.6, ronda 13, rt_borde) Sin profundidad ni normales, el 'relieve' de una zona LISA (el capó rojo de un coche junto a una carretera clara, una
    // pared de un solo color) sale de ser mas oscura o clara que lo que la rodea: salian MANCHAS blandas sobre superficies planas, que se mueven distinto
    // al contenido al girar. Un contacto real es un borde: el efecto solo vale cerca de un borde / de detalle (desvanece a ~13 px de trabajo de el).
    if (Borde > 0)
    {
        float es = he0.y;
        [unroll] for (int kb = 0; kb < 8; kb++)
        {
            float2 db = float2(cos(kb * 0.785398), sin(kb * 0.785398));
            es = max(es, He.Load(int3(clamp(p + int2(round(db * 3.0)), int2(0, 0), int2(WW - 1, WH - 1)), 0)).y);
        }
        float en = Dil.Load(int3(p, 0));   // (1.3.12: continuo, sin copias; paso Dilate)
        // (1.3.13, con rt_siluetas) con suelo: de 'nada' a 'todo' en el umbral se veian parches de carretera / pared con y sin efecto
        bool suave = (DbgF & 512) != 0;
        prot *= lerp(1.0, lerp(suave ? 0.45 : 0.0, 1.0, smoothstep(suave ? 0.012 : 0.025, 0.09, en)), Borde);
        // (texto / iconos / HUD: trazos muy contrastados y finos; aunque la mascara de HUD aun no se haya aprendido -camara quieta- no reciben sombra a su alrededor)
        prot *= 1.0 - 0.7 * Borde * smoothstep(0.25, 0.5, es);
    }
    float yl = dot(c0.rgb, float3(0.2126, 0.7152, 0.0722));        // luma lineal de aqui
    float kneeT = (DbgF >> 24) > 0 ? (DbgF >> 24) * 0.001 : 0.06;   // (29-11, rt_rodilla en milesimas; 0 = 0,06 como antes)
    // (29-11, rt_rodilla_media) la rodilla con la luma media de alrededor (9 tomas), no la de este punto: en lo oscuro el ruido del video hacia
    // que cada punto entrara y saliera de la rodilla de una imagen a otra (el temblor que subia con rt_rodilla 0,02)
    float ykn = (DbgF & 16) != 0 ? pow(saturate(lsum / 9.0), 2.2) : yl;
    // (2.1.2, rt_oscuro_auto 1-3; 'que en juegos oscuros como Bloodborne se note mas') la rodilla y la luz rebotada RELATIVAS a lo que hay
    // alrededor (como el ojo, o la exposicion de la luz indirecta de otros RT de pantalla): la luma media de una zona ancha (9 tomas del color
    // grueso a +-1/8 de la imagen) baja la rodilla en una escena oscura entera (nunca por debajo de 0,004: el negro de verdad sigue sin efecto)
    // y sube la luz rebotada hasta x1,5 / x2 / x2,6 donde todo es oscuro. En una escena con luz normal no cambia nada
    uint oscA = (DbgF >> 6) & 3;
    float giExp = 1.0;
    if (oscA > 0)
    {
        float la = 0;
        float2 uvc = (float2(p) + 0.5) / float2(WW, WH);
        [unroll] for (int ka = 0; ka < 9; ka++)
            la += CCol.SampleLevel(L, uvc + float2((ka % 3) - 1, (ka / 3) - 1) * 0.125, 0).a;
        float laL = pow(saturate(la / 9.0), 2.2);
        float rel = oscA == 1 ? 0.7 : oscA == 2 ? 0.5 : 0.35;
        kneeT = min(kneeT, max(0.004, laL * rel));
        // (la luz rebotada x giExp solo con 2-3: medido en Witcher 3 de noche, con ella el lado claro de los bordes ganaba > 4 niveles -halo-)
        giExp = oscA == 1 ? 1.0 : clamp(0.05 / max(laL, 0.005), 1.0, oscA == 2 ? 1.5 : 2.0);
        // (con la rodilla mas baja, en lo muy oscuro el ruido del video hacia entrar y salir cada punto: la rodilla con la luma media de
        // alrededor, como rt_rodilla_media; medido en Witcher 3 de noche: el temblor relativo 0,32 -> ver CHANGELOG 2.1.2)
        ykn = pow(saturate(lsum / 9.0), 2.2);
    }
    float knee = smoothstep(0.0, kneeT, ykn);                          // (1.3.7) soft-knee de la luminancia por debajo de 0,06
    // (1.3.11, rt_halo; RT139) sin profundidad, junto a una silueta la rampa del relieve estimado oscurece (o levanta) el LADO CLARO y LISO del borde:
    // el halo. lado = lo liso de aqui con algo mucho mas oscuro a <= 16 px de trabajo; sil = algo oscuro rodeado de claro y liso (cielo / neblina):
    // ahi la luz rebotada del cielo lo aclaraba y lo teñia. Lo texturado y lo lejos de bordes fuertes no cambia
    float lado = 0, sil = 0;
    if (HaloOn)
    {
        float mn = l0, sky = 0;
        static const float2 D8[8] = { float2(1, 0), float2(0.7, 0.7), float2(0, 1), float2(-0.7, 0.7), float2(-1, 0), float2(-0.7, -0.7), float2(0, -1), float2(0.7, -0.7) };
        [unroll] for (int k = 0; k < 8; k++)
        {
            [unroll] for (int j = 0; j < 3; j++)
            {
                int2 q = clamp(p + int2(round(D8[k] * (j == 0 ? 4.0 : j == 1 ? 9.0 : 15.0))), int2(0, 0), int2(WW - 1, WH - 1));
                float lq = Col.Load(int3(q, 0)).a;
                mn = min(mn, lq);
                if (lq > l0 + 0.10 && lq > 0.40 && He.Load(int3(q, 0)).y < 0.035) sky += 1.0 / 24.0;
            }
        }
        // (solo cielo / fondo claro de verdad: claro, liso y con mucho contraste; en lo demas el efecto se queda como estaba)
        lado = (1.0 - smoothstep(0.02, 0.05, he0.y)) * smoothstep(0.28, 0.45, l0 - mn) * smoothstep(0.52, 0.66, l0);
        if (Halo2)
        {
            // (29-11, agente 2002, rt_halo=2) medido (GTA V, Fallout 4): el halo que quedaba era OCLUSION en el lado claro y liso de siluetas de contraste
            // medio (cielo con neblina sobre arboles, colinas): fuera del umbral de arriba (0,28 de salto, luma > 0,52). Con salto desde 0,15 y luma
            // desde 0,35, y mirando tambien a 22 puntos
            float mn2 = mn;
            [unroll] for (int k2 = 0; k2 < 8; k2++)
                mn2 = min(mn2, Col.Load(int3(clamp(p + int2(round(D8[k2] * 22.0)), int2(0, 0), int2(WW - 1, WH - 1)), 0)).a);
            lado = max(lado, (1.0 - smoothstep(0.02, 0.05, he0.y)) * smoothstep(0.15, 0.30, l0 - mn2) * smoothstep(0.35, 0.50, l0));
        }
        sil = smoothstep(0.25, 0.5, sky);
    }
    float aoK = Ao * (0.1 + 0.9 * knee);                             // lo muy oscuro: poca oclusion (no aplasta los negros)   // (1.3.7: 0,3 + 0,7 x 0,002-0,04 -> 0,1 + 0,9 x 0-0,06)
    // (25-11) lo muy claro y liso (cielo, nubes, lamparas) no recibe sombra: con la fuerza de la 1.3.4 el cielo salia con manchas oscuras
    aoK *= 1 - smoothstep(0.22, 0.55, yl) * (1 - smoothstep(0.03, 0.09, he0.y));
    aoK *= 1.0 - lado;   // (1.3.11, rt_halo)
    // (1.3.4) la luz rebotada llega con signo (rel - 1). (25-11) Antes entraba entera como luz: levantaba las sombras hasta x2 y la imagen
    // salia lavada y plana (las sombras del juego aclaradas, -16 en los claros, +7 en los medios). Ahora: la LUZ que aporta es poca y
    // acotada (solo en la sombra, hasta +30 %) y lo que se ve es el COLOR que tiñe lo de al lado (sin cambiar su luz); nunca oscurece.
    float3 gi = f.rgb;
    float sombra = 1 - 0.75 * smoothstep(0.1, 0.5, yl);
    float giL = dot(max(gi, 0), float3(0.2126, 0.7152, 0.0722));
    float giS = dot(gi, float3(0.2126, 0.7152, 0.0722));
    float3 giC = clamp(gi - giS, -0.3, 0.3);                        // el tinte (color de lo de al lado respecto al de aqui)   // (1.3.6: +-0,2 -> +-0,3: rebotes de color mas visibles)
    float3 giK = (0.45 * min(giL * giExp, 1.0) * sombra).xxx + giC * Tint * (0.5 + 0.5 * sombra);   // (1.3.6: luz rebotada en sombra 0,3 -> 0,45)   // (2.1.2: x giExp, rt_oscuro_auto)
    giK *= 0.2 + 0.8 * knee;   // (1.3.7) la luz rebotada tampoco levanta los negros
    giK = giK * (1.0 - lado);
    giK = lerp(giK, min(giK, 0.0), sil);   // (1.3.11) silueta contra el cielo: la luz rebotada no la aclara
    float3 k3 = max(1 - aoK * f.a + Gi * giK, 1.0 - Tope);   // (1.3.6: Tope 0,35; antes 0,6: sin bandas muy oscuras junto a siluetas)   // (25-11: nunca mas de un 60 % mas oscuro: sin manchas negras en armas / objetos cercanos)
    // (1.3.6, 'que se note') contraste local: lo que sobresale / esta mas iluminado que su entorno (relieve > 0) gana luz y lo hundido la pierde; los
    // claros fuertes casi no lo reciben (sin quemar) y el factor total sigue acotado por Tope y por 1,3
    // (1.3.13, rt_realce en los bits 17-23 de DbgF, en centesimas) de serie 0: aclaraba cada piedra y oscurecia cada junta segun el relieve
    // estimado por el brillo, a la resolucion de trabajo: manchas claras que se veian como imagen de poca resolucion
    float cl = ((DbgF >> 17) & 127) * 0.01 * he0.x * (1.0 - smoothstep(0.55, 0.9, yl)) * (1.0 - lado);
    k3 *= 1.0 + (cl > 0 ? cl * (1.0 - sil) : cl);
    k3 = clamp(k3, 1.0 - Tope, 1.3);
    // (1.3.13, rt_contorno en los bits 10-16 de DbgF, en centesimas) justo en la silueta (salto grande en este punto o en los de al lado) el factor
    // no oscurece: el punto intermedio del borde salia 'hundido' respecto a su vecino claro y dibujaba un contorno negro alrededor de todo
    float ctk = ((DbgF >> 10) & 127) * 0.01;
    if (ctk > 0)
    {
        float em = he0.y;
        int2 mx2 = int2(WW - 1, WH - 1);
        em = max(em, max(He.Load(int3(clamp(p + int2(1, 0), int2(0, 0), mx2), 0)).y, He.Load(int3(clamp(p - int2(1, 0), int2(0, 0), mx2), 0)).y));
        em = max(em, max(He.Load(int3(clamp(p + int2(0, 1), int2(0, 0), mx2), 0)).y, He.Load(int3(clamp(p - int2(0, 1), int2(0, 0), mx2), 0)).y));
        k3 = lerp(k3, max(k3, 1.0), ctk * smoothstep(0.12, 0.28, em));
    }
    float3 kk = lerp(1, k3, saturate(Str * prot));
    float3 r = pow(kk, 1.0 / 2.2);
    // (1.3.4, nivel Alto) REFLEJO en lo liso de la mitad de abajo (suelo mojado, agua, charcos, suelos pulidos): sin profundidad, el
    // borde de arriba de la zona lisa es donde se apoya lo que se refleja (la linea de contacto); el reflejo es lo de encima de esa linea en
    // espejo (a la misma distancia), mas borroso cuanto mas lejos de ella y con mas fuerza cerca (Fresnel: el suelo se ve rasante cerca del
    // horizonte). Solo en zonas lisas, no muy claras, sin HUD ni bordes fuertes; si la zona lisa no tiene borde arriba cerca, nada.
    float4 rf = 0;
    float2 isz = 1.0 / float2(WW, WH);
    float v = (p.y + 0.5) * isz.y;
    if (Refl > 0 && v > 0.42 && l0 < 0.72 && Dbg == 0)
    {
        float lv = 0, lm = 0;
        [unroll] for (int k2 = 0; k2 < 4; k2++)
        {
            int2 o = k2 == 0 ? int2(3, 0) : k2 == 1 ? int2(-3, 0) : k2 == 2 ? int2(0, 3) : int2(0, -3);
            float lq = Col.Load(int3(clamp(p + o, int2(0, 0), int2(WW - 1, WH - 1)), 0)).a;
            lm += lq; lv += abs(lq - l0);
        }
        float liso = (1 - smoothstep(0.015, 0.05, lv * 0.25)) * (1 - smoothstep(0.03, 0.08, he0.y)) * smoothstep(0.42, 0.55, v);
        if (liso > 0.01)
        {
            float stp = RRange * WH / 20.0;
            float yb = -1;
            [loop] for (int j = 1; j <= 20; j++)
            {
                float2 q = float2(p.x + 0.5, p.y + 0.5 - j * stp);
                if (q.y < 1) break;
                float4 cq = Col.SampleLevel(L, q * isz, 0);
                float eq = He.SampleLevel(L, q * isz, 0).y;
                if (abs(cq.a - l0) > 0.1 || eq > 0.09) { yb = q.y + stp * 0.5; break; }
            }
            if (yb > 0)
            {
                float dd = p.y + 0.5 - yb;                       // distancia a la linea de contacto (px de trabajo)
                float2 qm = float2(p.x + 0.5, yb - dd);
                float dn = saturate(dd / (RRange * WH));
                if (qm.y > 1)
                {
                    float3 cs = Col.SampleLevel(L, qm * isz, 0).rgb;
                    float3 cb = CCol.SampleLevel(L, qm * isz, 0).rgb;
                    float3 rc = lerp(cs, cb, saturate(dn * 1.6));   // (mas borroso lejos de la linea)
                    float hm = Hud.SampleLevel(L, qm * isz, 0).x;
                    float fres = 0.2 + 0.8 * pow(1 - dn, 2);
                    float w = Refl * liso * fres * (1 - smoothstep(0.85, 1.0, dn)) * prot * (1 - smoothstep(0.25, 0.6, hm));
                    rf = float4(rc, saturate(w));
                }
            }
        }
    }
    OutR[p] = rf;
    if (Dbg == 1) r = (1 - f.a).xxx;
    else if (Dbg == 2) r = pow(saturate(0.5 + 0.5 * giK), 1.0 / 2.2);
    else if (Dbg == 3) r = (0.6 * (1 - prot)).xxx;
    Out[p] = float4(r, l0);
}";

        // 9. Mezcla en la imagen (inColor, resolucion de entrada, en su sitio): color x el factor, subido de la resolucion de trabajo con las
        // 4 muestras de alrededor pesadas por su parecido de luma con el pixel (sin halos: el efecto no cruza los bordes de los objetos).
        // c0: ancho y alto de la entrada, depuracion | c1: ancho y alto de trabajo como float, factor
        public const string Comp = @"
cbuffer C : register(b0) { uint FW, FH, Dbg, RefOn; float WWf, WHf, Sf, P1; float ChromaLo, ChromaHi, LiftRoom, SatUp; uint4 P4; }
Texture2D<float4> Filt : register(t0);
Texture2D<float4> Ref : register(t1);
RWTexture2D<unorm float4> Dst : register(u0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= FW || id.y >= FH) return;
    float4 c = Dst[id.xy];
    // (1.3.13, 'parece de poca resolucion') el factor sale de las 9 muestras de alrededor con pesos suaves en el espacio, y la luma solo separa
    // los bordes de verdad (diferencia > 0,12). Antes, 4 muestras elegidas punto a punto por su luma: dentro de una textura cada punto cogia
    // un factor distinto y salian contornos escalonados y manchas (como pintado, a baja resolucion)
    // (rt2) pesos B-spline cuadratica: continuos al cambiar de muestra central (la gaussiana recortada daba un escalon cada punto de trabajo)
    float2 w = (float2(id.xy) + 0.5) / Sf - 0.5;
    int2 b = int2(floor(w + 0.5));
    float2 t = w - b;
    int2 mx = int2(WWf - 1, WHf - 1);
    float ly = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
    float3 acc = 0; float4 accR = 0; float ws = 0;
    [unroll] for (int y = -1; y <= 1; y++)
        [unroll] for (int x = -1; x <= 1; x++)
        {
            int3 q = int3(clamp(b + int2(x, y), int2(0, 0), mx), 0);
            float4 f = Filt.Load(q);
            float2 bs = float2(x == 0 ? 0.75 - t.x * t.x : 0.5 * (0.5 + x * t.x) * (0.5 + x * t.x), y == 0 ? 0.75 - t.y * t.y : 0.5 * (0.5 + y * t.y) * (0.5 + y * t.y));
            float k0 = bs.x * bs.y * (exp(-max(0, abs(f.a - ly) - 0.12) * 12.0) + 2e-3) + 1e-7;
            acc += f.rgb * k0; ws += k0;
            if (RefOn != 0) accR += Ref.Load(q) * k0;
        }
    float3 k = acc / ws;
    if (Dbg == 0)
    {
        // (rt2, 'cuerpos grises') con el color de ESTE punto, a la resolucion de entrada:
        // 1. el tinte del factor (lo que cambia el color: la luz rebotada) solo en lo neutro: en algo con color propio (piel, ropa, toldo) mover
        //    sus canales hacia el color de los vecinos le quitaba el suyo = gris
        float mxc = max(c.r, max(c.g, c.b)), mnc = min(c.r, min(c.g, c.b));
        float neutro = 1.0 - smoothstep(ChromaLo, ChromaHi, (mxc - mnc) / max(mxc, 0.08));
        float kl = dot(k, float3(0.2126, 0.7152, 0.0722));
        k = kl + (k - kl) * neutro;
        // 2. aclarar nunca recorta un canal: con el canal mas alto cerca del blanco, subia solo a los otros dos = lavado, blanquecino
        k = k <= 1.0 ? k : 1.0 + (k - 1.0) * saturate((1.0 - mxc) * LiftRoom);
    }
    float3 r = c.rgb * k;
    if (Dbg == 0 && SatUp > 0)
    {
        // 3. lo que aclara es luz que rebota SOBRE este color: sube tambien un poco su color (subir solo la luma se ve como un velo gris)
        float up = max(dot(k, float3(0.2126, 0.7152, 0.0722)) - 1.0, 0.0);
        float yr = dot(r, float3(0.2126, 0.7152, 0.0722));
        r = yr + (r - yr) * (1.0 + SatUp * up);
    }
    if (RefOn != 0)
    {
        float4 rr = accR / ws;
        if (rr.a > 0.002) r = pow(lerp(pow(saturate(r), 2.2), rr.rgb, rr.a), 1.0 / 2.2);
    }
    if (Dbg == 1 || Dbg == 2) r = k;
    else if (Dbg == 3) r = lerp(c.rgb, float3(1, 0, 0), k.x);
    Dst[id.xy] = float4(saturate(r), c.a);
}";
    }
}
