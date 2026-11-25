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
cbuffer C : register(b0) { uint WW, WH, P0, P1; float ICW, ICH, R, G; float RL, Suave, P6, P7; uint4 P4; }
Texture2D<float> Lw : register(t0);
Texture2D<float> Lc : register(t1);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
float Ld(int2 p) { return Lw.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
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
    float lcb = 0.36 * Lc.SampleLevel(L, uv, 0) + 0.16 * (Lc.SampleLevel(L, uv + float2(icw.x, 0), 0) + Lc.SampleLevel(L, uv - float2(icw.x, 0), 0) +
                                                        Lc.SampleLevel(L, uv + float2(0, icw.y), 0) + Lc.SampleLevel(L, uv - float2(0, icw.y), 0));
    sm = lerp(sm, lcb, Suave);
    float m = 0, wsum = 0;
    [unroll] for (int k = 0; k < 8; k++)
    {
        float a = k * 0.785398;
        float2 o = float2(cos(a), sin(a)) * R * float2(ICW, ICH);
        m += Lc.SampleLevel(L, uv + o, 0) + Lc.SampleLevel(L, uv + o * 0.5, 0);
        wsum += 2;
    }
    m = (m + 2 * Lc.SampleLevel(L, uv, 0)) / (wsum + 2);
    // (compresion suave: los saltos muy grandes -siluetas contra el cielo, texto- no dan un relieve enorme que oscurezca su borde)
    float x = (sm - m) * G;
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
cbuffer C : register(b0) { uint WW, WH, FBW, FBH; uint CBW, CBH, Valid, P0; uint4 P3; uint4 P4; }
Texture2D<float> Cur : register(t0);
Texture2D<float> Prev : register(t1);
Texture2D<float4> MvC : register(t2);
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
    int2 cand[6];
    cand[0] = int2(0, 0);
    int2 nb[5] = { int2(0, 0), int2(-1, 0), int2(1, 0), int2(0, -1), int2(0, 1) };
    [unroll] for (int k = 0; k < 5; k++) cand[k + 1] = int2(round(MvC.Load(int3(clamp(cb + nb[k], int2(0, 0), int2(CBW - 1, CBH - 1)), 0)).xy * 4.0));
    float best = 1e9; int2 bv = int2(0, 0);
    [loop] for (int c = 0; c < 6; c++)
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
    float2 isz = 1.0 / float2(WW, WH);
    float2 p = float2(id.xy) + 0.5;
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
    for (uint k = 0; k < Dirs; k++)
    {
        float a = (k + n1) * 6.283185 / Dirs;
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
            irr += w * cc.rgb; wir += w;
        }
    }
    occ = saturate(occ / Dirs);
    // (la DIFERENCIA con el color de aqui, relativa a su luz: una zona de un solo color no cambia -ni se satura-; junto a algo mas claro
    // sube, junto a algo de otro color se tiñe de el)
    // (contra el color DESENFOCADO de aqui, no el del pixel: si no, es un desenfoque que lava la textura)
    float4 cl = CCol.SampleLevel(L, p * isz, 0);
    float yl = max(cl.a * cl.a, 0.03);   // (luma perceptual -> ~lineal)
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
        w *= exp(-abs(He.Load(int3(q, 0)).x - h0) * Kh - abs(Lw.Load(int3(q, 0)) - l0) * Kl);
        acc += Noisy.Load(int3(q, 0)) * w; ws += w;
    }
    Out[p] = acc / max(ws, 1e-5);
}";

        // 7. Acumulacion temporal: la historia de la imagen anterior traida con los vectores finos (bilineal), recortada a la media +-1,25
        // desviaciones de la vecindad 3x3 de lo de ahora y tirada donde la luma reproyectada no casa (destapado, corte de escena). El HUD:
        // lo que no cambia en su sitio con movimiento alrededor (y con detalle) sube la mascara; lo que cambia la baja; quieto todo, se queda.
        // c0: ancho y alto de trabajo, bloques finos x / y | c1: historia valida, largo maximo, -, - | c2: 1/ancho, 1/alto de trabajo
        public const string Accum = @"
cbuffer C : register(b0) { uint WW, WH, FBW, FBH; uint Valid; float MaxLen, Clip, P1; float IW, IH, P2, P3; uint4 P4; }
Texture2D<float4> Noisy : register(t0);
Texture2D<float4> HistP : register(t1);
Texture2D<float4> Mv : register(t2);
Texture2D<float> Lc : register(t3);
Texture2D<float> Lp : register(t4);
Texture2D<float4> HudP : register(t5);
SamplerState L : register(s0);
RWTexture2D<float4> Hist : register(u0);
RWTexture2D<float4> Hud : register(u1);
float LcAt(int2 p) { return Lc.Load(int3(clamp(p, int2(0, 0), int2(WW - 1, WH - 1)), 0)); }
float2 MvAt(float2 px) { return Mv.SampleLevel(L, px / 8.0 / float2(FBW, FBH), 0).xy; }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float2 pc = float2(p) + 0.5;
    float4 n = Noisy.Load(int3(p, 0));
    float4 m1 = 0, m2 = 0; float lmin = 9, lmax = -9;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 q = clamp(p + int2(x, y), int2(0, 0), int2(WW - 1, WH - 1));
        float4 v = Noisy.Load(int3(q, 0)); m1 += v; m2 += v * v;
        float l = Lc.Load(int3(q, 0)); lmin = min(lmin, l); lmax = max(lmax, l);
    }
    m1 /= 9; m2 /= 9;
    float4 sd = sqrt(max(m2 - m1 * m1, 0));
    if (Valid == 0) { Hist[p] = n; Hud[p] = float4(0, 1, 0, 0); return; }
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
        if (d0 < 0.012 && gr > 0.04) hud = min(1, hud + 0.3);
        else if (d0 > 0.03) hud = max(0, hud - 0.15);
    }
    float2 mu = hud > 0.5 ? float2(0, 0) : mv;
    float2 pp = pc + mu;
    bool ok = pp.x >= 0 && pp.y >= 0 && pp.x <= WW && pp.y <= WH;
    float2 uvp = pp / float2(WW, WH);
    float lr = Lp.SampleLevel(L, uvp, 0);
    if (lr < lmin - 0.04 || lr > lmax + 0.04) ok = false;
    float len = ok ? min(HudP.SampleLevel(L, uvp, 0).y + 1, MaxLen) : 1;
    float4 h = HistP.SampleLevel(L, uvp, 0);
    // (1.3.5) lo de ahora ya viene limpio (paso 6b): la vecindad es fiable y el recorte deja poca deriva (sin estelas)
    h = clamp(h, m1 - Clip * sd - 0.02, m1 + Clip * sd + 0.02);
    float4 r = ok ? lerp(h, n, 1.0 / len) : n;
    Hist[p] = r;
    // (1.3.5) velocidad local SUAVIZADA en el tiempo (reproyectada; ~5 imagenes): con la de cada imagen la bajada del efecto al girar
    // iba y venia con el ruido de los vectores y era ella misma un parpadeo
    float spPrev = ok ? HudP.SampleLevel(L, uvp, 0).z : hp.z;
    float spd = spPrev + (mvMax - spPrev) * 0.2;
    Hud[p] = float4(hud, len, spd, 0);
}";

        // 8. Filtro espacial que respeta los bordes (3x3 con paso 2-3 segun lo que lleva acumulado): peso por distancia, por parecido del
        // relieve y de la luma. Y aqui mismo (a la resolucion de trabajo, barato) el FACTOR final de la imagen: k = 1 - ao * oclusion + gi *
        // luz rebotada (menos en lo muy oscuro: no aplasta los negros), con el HUD y los bordes muy fuertes protegidos; sale k^(1/2,2) (con
        // gamma pura, (c^2,2 * k)^(1/2,2) = c * k^(1/2,2): la mezcla a 4K es una multiplicacion) y en a la luma de trabajo (para subir de
        // resolucion respetando los bordes). c0: ancho y alto de trabajo, depuracion | c1: fuerza AO, fuerza GI, fuerza total, proteger HUD
        public const string Filter = @"
cbuffer C : register(b0) { uint WW, WH, Dbg, P0; float Ao, Gi, Str, HudOn; float Refl, RRange, Tint, Giro; uint FBW, FBH, P7, P8; }
Texture2D<float4> Hist : register(t0);
Texture2D<float4> He : register(t1);
Texture2D<float4> Col : register(t2);
Texture2D<float4> Hud : register(t3);
Texture2D<float4> CCol : register(t4);
Texture2D<float4> Mv : register(t5);
SamplerState L : register(s0);
RWTexture2D<float4> Out : register(u0);
RWTexture2D<float4> OutR : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= WW || id.y >= WH) return;
    int2 p = int2(id.xy);
    float4 he0 = He.Load(int3(p, 0));
    float4 c0 = Col.Load(int3(p, 0));
    float h0 = he0.x, l0 = c0.a;
    float len = Hud.Load(int3(p, 0)).y;
    int st = len < 4 ? 3 : 2;
    float4 acc = 0; float ws = 0;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 q = clamp(p + int2(x, y) * st, int2(0, 0), int2(WW - 1, WH - 1));
        float w = exp(-0.5 * (x * x + y * y)) * exp(-abs(He.Load(int3(q, 0)).x - h0) * 6.0) * exp(-abs(Col.Load(int3(q, 0)).a - l0) * 10.0);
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
        prot *= 1 - Giro * smoothstep(6.0, 30.0, vm);
    }
    float yl = dot(c0.rgb, float3(0.2126, 0.7152, 0.0722));        // luma lineal de aqui
    float aoK = Ao * (0.3 + 0.7 * smoothstep(0.002, 0.04, yl));      // lo muy oscuro: poca oclusion (no aplasta los negros)
    // (25-11) lo muy claro y liso (cielo, nubes, lamparas) no recibe sombra: con la fuerza de la 1.3.4 el cielo salia con manchas oscuras
    aoK *= 1 - smoothstep(0.22, 0.55, yl) * (1 - smoothstep(0.03, 0.09, he0.y));
    // (1.3.4) la luz rebotada llega con signo (rel - 1). (25-11) Antes entraba entera como luz: levantaba las sombras hasta x2 y la imagen
    // salia lavada y plana (las sombras del juego aclaradas, -16 en los claros, +7 en los medios). Ahora: la LUZ que aporta es poca y
    // acotada (solo en la sombra, hasta +30 %) y lo que se ve es el COLOR que tiñe lo de al lado (sin cambiar su luz); nunca oscurece.
    float3 gi = f.rgb;
    float sombra = 1 - 0.75 * smoothstep(0.1, 0.5, yl);
    float giL = dot(max(gi, 0), float3(0.2126, 0.7152, 0.0722));
    float giS = dot(gi, float3(0.2126, 0.7152, 0.0722));
    float3 giC = clamp(gi - giS, -0.2, 0.2);                        // el tinte (color de lo de al lado respecto al de aqui)
    float3 giK = (0.3 * min(giL, 1.0) * sombra).xxx + giC * Tint * (0.5 + 0.5 * sombra);
    float3 k3 = max(1 - aoK * f.a + Gi * giK, 0.4);   // (25-11: nunca mas de un 60 % mas oscuro: sin manchas negras en armas / objetos cercanos)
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
cbuffer C : register(b0) { uint FW, FH, Dbg, RefOn; float WWf, WHf, Sf, P1; uint4 P3; uint4 P4; }
Texture2D<float4> Filt : register(t0);
Texture2D<float4> Ref : register(t1);
RWTexture2D<unorm float4> Dst : register(u0);
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= FW || id.y >= FH) return;
    float4 c = Dst[id.xy];
    float2 w = (float2(id.xy) + 0.5) / Sf - 0.5;
    int2 b = int2(floor(w));
    float2 t = w - b;
    int2 mx = int2(WWf - 1, WHf - 1);
    float ly = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
    float4 s00 = Filt.Load(int3(clamp(b, int2(0, 0), mx), 0)), s10 = Filt.Load(int3(clamp(b + int2(1, 0), int2(0, 0), mx), 0));
    float4 s01 = Filt.Load(int3(clamp(b + int2(0, 1), int2(0, 0), mx), 0)), s11 = Filt.Load(int3(clamp(b + int2(1, 1), int2(0, 0), mx), 0));
    float w00 = (1 - t.x) * (1 - t.y) * exp(-abs(s00.a - ly) * 14.0) + 1e-4;
    float w10 = t.x * (1 - t.y) * exp(-abs(s10.a - ly) * 14.0) + 1e-4;
    float w01 = (1 - t.x) * t.y * exp(-abs(s01.a - ly) * 14.0) + 1e-4;
    float w11 = t.x * t.y * exp(-abs(s11.a - ly) * 14.0) + 1e-4;
    float3 k = (s00.rgb * w00 + s10.rgb * w10 + s01.rgb * w01 + s11.rgb * w11) / (w00 + w10 + w01 + w11);
    float3 r = c.rgb * k;
    if (RefOn != 0)
    {
        // (el reflejo, en luz lineal; subido con los mismos pesos)
        float4 r00 = Ref.Load(int3(clamp(b, int2(0, 0), mx), 0)), r10 = Ref.Load(int3(clamp(b + int2(1, 0), int2(0, 0), mx), 0));
        float4 r01 = Ref.Load(int3(clamp(b + int2(0, 1), int2(0, 0), mx), 0)), r11 = Ref.Load(int3(clamp(b + int2(1, 1), int2(0, 0), mx), 0));
        float4 rr = (r00 * w00 + r10 * w10 + r01 * w01 + r11 * w11) / (w00 + w10 + w01 + w11);
        if (rr.a > 0.002) r = pow(lerp(pow(saturate(r), 2.2), rr.rgb, rr.a), 1.0 / 2.2);
    }
    if (Dbg == 1 || Dbg == 2) r = k;
    else if (Dbg == 3) r = lerp(c.rgb, float3(1, 0, 0), k.x);
    Dst[id.xy] = float4(saturate(r), c.a);
}";
    }
}
