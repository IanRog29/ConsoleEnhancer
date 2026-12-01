// EngineSierra.cs - 27-11-2026 (1.3.13). C# 5
//
// Enhanced Aliasing (antes "Antidientes de sierra"; clave sierra=0..3: no / suave / medio / fuerte). La consola entrega bordes escalonados que "hierven" al moverse (p. ej.
// Bloodborne a 1080p): un reescalado temporal no lo arregla porque la captura no lleva el desplazamiento de subpixel que necesita. Sobre la
// captura, antes de DLSS 5 / Enhanced RT / el reescalado:
//   1) suaviza A LO LARGO del borde donde hay escalon (tipo FXAA 3.11: mide lo largo que es el escalon y corre cada punto como mucho medio
//      punto a traves del borde; las rayas de un punto -mira, letras finas- no se tocan);
//   2) mezcla con la imagen anterior llevada a su sitio con los vectores de movimiento, sin salirse de lo que hay ahora alrededor (recorte por
//      la media y la desviacion de la vecindad): lo que parpadea de una imagen a otra se queda quieto sin dejar estelas;
//   3) (menos borrosidad) una nitidez tipo CAS solo sobre la salida, nunca sobre la historia.
// Medido (captura 4K reducida a 1080p de un punto -> sierra -> DLSS E -> 4K, contra la imagen 4K, 3 videos, en movimiento, Fuerte):
// nitidez 65 / 42 / 69 % -> 75 / 54 / 78 % de la de la verdad, PSNR +0,84 / +0,55 / +0,22 dB, parpadeo igual (-4 / 0 / 0 %); en el tercero
// (escena oscura) el error en los bordes sube 0,25 dB. Cuesta ~0,1 ms mas que antes a 1440p
using System;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    partial class Settings
    {
        public int Sierra = 0;
        public bool SierraVer = false;   // (pruebas)
        public float SierraNitidez = -1f;   // (29-11) sierra_nitidez=<0..2>: la nitidez de la salida (-1 = la de cada nivel)
        public bool SierraSinVec = false;   // (29-11) sierra_sin_vectores=1: el parpadeo de lo fino se quita en el sitio, sin la historia por vectores
        public int SierraPrueba = 0;     // (29-11, pruebas: sierra_prueba=1 sin historia, 2 sin el escalon)
        public int SierraAfina = 1;      // (29-11) sierra_afina=1: la historia busca su sitio (vectores vecinos, +-1 punto, medio punto); 2 = ademas guarda mas si casa; 0 = como antes
        public bool SierraRejas = true;  // (2.1.2) sierra_rejas=1: en las rayas finas que parpadean, la caja del recorte con la captura anterior (0 = como la 2.1.1)
        public bool SierraMovil = true;  // (2.1.2) sierra_movil=1: la historia se va con la camara rapida (0 = como la 2.1.1)
        public bool SierraRejasGiro = true;  // (2.1.4) sierra_rejas_giro=1: en rayas finas bien casadas algo de historia tambien girando (0 = como la 2.1.3)
        public bool SierraVectores = true;   // (2.1.2) sierra_vectores=1: los vectores del motor tambien sin escalado temporal ni generacion (EngineMotion.cs)
        public bool TextosAviso = true;
    }

    unsafe partial class Engine
    {
        const int TSierra0 = TablesCount - 2;   // (dos juegos: la historia va y viene) t0 captura, t1 historia, t2 vectores; u0 salida, u1 historia nueva
        ID3D12PipelineState psoSierra, psoSierraNit;
        ID3D12Resource sierraOut;
        readonly ID3D12Resource[] sierraH = new ID3D12Resource[2];
        int sierraW, sierraHt, sierraPing;
        bool sierraNueva, sierraRota;
        ID3D12Resource sierraDe;                 // inColor / mvec con los que se hicieron las tablas
        ID3D12Resource sierraMv;
        ID3D12Resource sierraPrev;               // (2.1.2, sierra_rejas) la captura de la imagen anterior (antes de suavizarla)

        public const string SierraShader = @"
cbuffer C : register(b0) { uint W, H, Nivel, Reset; uint Ver, R0, R1, R2; }
Texture2D<float4> In : register(t0);
Texture2D<float4> Hist : register(t1);
Texture2D<float2> Mv : register(t2);
Texture2D<float4> Prev : register(t3);   // (2.1.2, sierra_rejas) la captura de la imagen anterior, sin tocar
RWTexture2D<unorm float4> Out : register(u0);
RWTexture2D<float4> NewH : register(u1);
SamplerState Lin : register(s0);
static const float3 LW = float3(0.299, 0.587, 0.114);
float3 Ld(int2 q) { return In.Load(int3(clamp(q, int2(0, 0), int2(W - 1, H - 1)), 0)).rgb; }
float3 ToYC(float3 c) { return float3(dot(c, float3(0.25, 0.5, 0.25)), dot(c, float3(0.5, 0, -0.5)), dot(c, float3(-0.25, 0.5, -0.25))); }
float3 ToRGB(float3 y) { return float3(y.x + y.y - y.z, y.x + y.z, y.x - y.y - y.z); }
// historia con filtro nitido (Catmull-Rom en 5 tomas): sin el, cada imagen emborrona un poco mas
float3 Nitida(float2 p, float2 sz)
{
    float2 t1 = floor(p - 0.5) + 0.5, f = p - t1;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f)), w1 = 1.0 + f * f * (-2.5 + 1.5 * f), w2 = f * (0.5 + f * (2.0 - 1.5 * f)), w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2, p0 = (t1 - 1.0) / sz, p3 = (t1 + 2.0) / sz, p12 = (t1 + w2 / w12) / sz;
    float k0 = w12.x * w0.y, k1 = w0.x * w12.y, k2 = w12.x * w12.y, k3 = w3.x * w12.y, k4 = w12.x * w3.y;
    float3 r = Hist.SampleLevel(Lin, float2(p12.x, p0.y), 0).rgb * k0 + Hist.SampleLevel(Lin, float2(p0.x, p12.y), 0).rgb * k1 + Hist.SampleLevel(Lin, p12, 0).rgb * k2 +
               Hist.SampleLevel(Lin, float2(p3.x, p12.y), 0).rgb * k3 + Hist.SampleLevel(Lin, float2(p12.x, p3.y), 0).rgb * k4;
    return saturate(r / (k0 + k1 + k2 + k3 + k4));
}
float Lu(float2 uv) { return dot(In.SampleLevel(Lin, uv, 0).rgb, LW); }
// (29-11, sierra_afina) lo que se parece la historia en q (en puntos, con el +0,5) a lo de ahora alrededor de p: cruz de 5 tomas, |luma|
float Coste(float2 q, float l[9])
{
    float2 iz = 1.0 / float2(W, H);
    float hc = dot(Hist.SampleLevel(Lin, q * iz, 0).rgb, LW), hn = dot(Hist.SampleLevel(Lin, (q + float2(0, -1)) * iz, 0).rgb, LW), hs = dot(Hist.SampleLevel(Lin, (q + float2(0, 1)) * iz, 0).rgb, LW);
    float hw = dot(Hist.SampleLevel(Lin, (q + float2(-1, 0)) * iz, 0).rgb, LW), he = dot(Hist.SampleLevel(Lin, (q + float2(1, 0)) * iz, 0).rgb, LW);
    return 2.0 * abs(hc - l[4]) + abs(hn - l[1]) + abs(hs - l[7]) + abs(hw - l[3]) + abs(he - l[5]);
}
// el escalon por la longitud del borde (tipo FXAA 3.11): se busca donde acaba el borde hacia los dos lados y cada punto se corre, como
// mucho medio punto y a traves del borde, solo lo que le toca por su sitio en el escalon; la textura sin borde largo se queda como estaba
float3 Largo(float2 uv, float2 tx, float l[9], float3 c)
{
    float nw = l[0], n = l[1], ne = l[2], w = l[3], m = l[4], e = l[5], sw = l[6], s = l[7], se = l[8];
    float lo = min(min(min(nw, n), min(ne, w)), min(min(m, e), min(sw, min(s, se))));
    float hi = max(max(max(nw, n), max(ne, w)), max(max(m, e), max(sw, max(s, se))));
    float rango = hi - lo;
    if (rango <= max(0.05, hi * 0.11)) return c;
    float eh = abs(nw + sw - 2 * w) + 2 * abs(n + s - 2 * m) + abs(ne + se - 2 * e);
    float ev = abs(nw + ne - 2 * n) + 2 * abs(w + e - 2 * m) + abs(sw + se - 2 * s);
    bool horz = eh >= ev;
    float l1 = horz ? n : w, l2 = horz ? s : e;
    float g1 = abs(l1 - m), g2 = abs(l2 - m);
    float2 nor = horz ? float2(0, tx.y) : float2(tx.x, 0), dir = horz ? float2(tx.x, 0) : float2(0, tx.y);
    if (g1 >= g2) nor = -nor;
    float media = 0.5 * ((g1 >= g2 ? l1 : l2) + m), umbral = 0.25 * max(g1, g2);
    float2 a = uv + nor * 0.5 - dir, b = uv + nor * 0.5 + dir;
    float ea = Lu(a) - media, eb = Lu(b) - media;
    bool fa = abs(ea) >= umbral, fb = abs(eb) >= umbral;
    static const float paso[7] = { 1.0, 1.0, 1.5, 2.0, 2.0, 4.0, 8.0 };
    [loop] for (int i = 0; i < 7; i++)
    {
        if (fa && fb) break;
        if (!fa) { a -= dir * paso[i]; ea = Lu(a) - media; fa = abs(ea) >= umbral; }
        if (!fb) { b += dir * paso[i]; eb = Lu(b) - media; fb = abs(eb) >= umbral; }
    }
    float2 size = float2(W, H);
    float2 pa = (uv - a) * size, pb = (b - uv) * size;
    float da = horz ? pa.x : pa.y, db = horz ? pb.x : pb.y;
    bool bueno = ((da < db ? ea : eb) < 0) != (m - media < 0);
    float corre = bueno ? saturate(0.5 - min(da, db) / max(da + db, 1e-3)) : 0;
    // puntos y rayas de un punto (lo que hierve en las texturas finas); en los letreros -todo el contraste- apenas
    float prom = (2 * (n + s + w + e) + nw + ne + sw + se) / 12.0;
    float sp = saturate(abs(prom - m) / rango); sp = sp * sp * (3 - 2 * sp);
    sp = sp * sp * (Nivel == 1 ? 0.35 : Nivel == 2 ? 0.55 : Nivel == 3 ? 0.75 : 0.95) * (1.0 - 0.7 * smoothstep(0.5, 0.8, rango));
    corre = max(corre * (Nivel == 1 ? 0.75 : 1.0), sp);
    // una raya de un punto (distinta de los dos lados a la vez: el punto de mira, las letras finas) no se corre: se quedaba gris
    float raya = (l1 - m) * (l2 - m) > 0 ? min(g1, g2) / max(max(g1, g2), 1e-4) : 0;
    corre *= 1.0 - smoothstep(0.2, 0.6, raya);
    return In.SampleLevel(Lin, uv + nor * corre, 0).rgb;
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int2 p = int2(id.xy);
    float2 sz = float2(W, H), uv = (p + 0.5) / sz, tx = 1.0 / sz;
    // (29-11: nivel 4, Maximo: para lo fino que parpadea -las vallas de Bloodborne-: mucha mas historia, tambien moviendose)
    float base = Nivel == 1 ? 0.5 : Nivel == 2 ? 0.34 : Nivel == 3 ? 0.22 : 0.12;      // cuanto entra de la imagen nueva
    float caja = Nivel == 1 ? 0.7 : Nivel == 2 ? 0.85 : Nivel == 3 ? 1.0 : 1.25;       // desviaciones que se le permiten a la historia
    float3 c = Ld(p), m1 = 0, m2 = 0, bmin = 1e3, bmax = -1e3;
    float l[9];
    [unroll] for (int j = -1; j <= 1; j++) [unroll] for (int i = -1; i <= 1; i++)
    {
        float3 t = Ld(p + int2(i, j)), y = ToYC(t);
        l[(j + 1) * 3 + i + 1] = dot(t, LW);
        m1 += y; m2 += y * y; bmin = min(bmin, y); bmax = max(bmax, y);
    }
    // 1) el escalon, a lo largo del borde
    float3 s = (R0 & 2) != 0 ? c : Largo(uv, tx, l, c);
    // 2) estable en el tiempo
    float2 v = Mv.Load(int3(p, 0));
    float2 q = p + 0.5 + v;
    float3 r = s;
    // (29-11, sierra_sin_vectores) sin reproyectar: solo donde ESTE punto cambia mucho de una imagen a otra y su vecindad 5x5 (media y contraste)
    // casi no (una raya fina que aparece y desaparece: el parpadeo de las vallas), se suaviza en el sitio (tienda 3x3 + la anterior en el mismo
    // punto); el resto queda tal cual (sin la historia que emborronaba con vectores que no siguen las rayas finas)
    if ((R0 & 8) != 0)
    {
        if (Reset == 0)
        {
            float lp = dot(Hist.Load(int3(p, 0)).rgb, LW);
            float mc = 0, mp = 0, vc = 0, vp = 0;
            [unroll] for (int j2 = -2; j2 <= 2; j2++) [unroll] for (int i2 = -2; i2 <= 2; i2++)
            {
                int2 qq = clamp(p + int2(i2, j2), int2(0, 0), int2(W - 1, H - 1));
                float a0 = dot(In.Load(int3(qq, 0)).rgb, LW), b0 = dot(Hist.Load(int3(qq, 0)).rgb, LW);
                mc += a0; mp += b0; vc += a0 * a0; vp += b0 * b0;
            }
            mc /= 25.0; mp /= 25.0; vc = sqrt(max(vc / 25.0 - mc * mc, 0)); vp = sqrt(max(vp / 25.0 - mp * mp, 0));
            float dc = abs(l[4] - lp), dm = abs(mc - mp) + abs(vc - vp);
            float fino = smoothstep(0.06, 0.16, max(max(l[1], l[7]), max(l[3], l[5])) - min(min(l[1], l[7]), min(l[3], l[5])));
            float flick = saturate((dc - 2.5 * dm - 0.03) * 6.0) * fino;
            float3 tienda = 0.25 * c + 0.125 * (Ld(p + int2(1, 0)) + Ld(p - int2(1, 0)) + Ld(p + int2(0, 1)) + Ld(p - int2(0, 1))) +
                            0.0625 * (Ld(p + int2(1, 1)) + Ld(p - int2(1, 1)) + Ld(p + int2(1, -1)) + Ld(p - int2(1, -1)));
            float fz = Nivel == 1 ? 0.4 : Nivel == 2 ? 0.55 : Nivel == 3 ? 0.7 : 0.85;
            r = lerp(s, lerp(tienda, Hist.Load(int3(p, 0)).rgb, 0.5), flick * fz);
        }
    }
    else if (Reset == 0 && (R0 & 1) == 0 && all(q > 0.5) && all(q < sz - 0.5))
    {
        // (29-11, sierra_afina, 'en las vallas los vectores no siguen las rayas finas') los vectores vienen por bloques y suavizados: en una
        // raya fina caen a un punto o medio de su sitio y la historia la ablanda y la arrastra. Donde hay borde, se busca el sitio de verdad:
        // el vector de aqui o el de un vecino a 2 puntos (el de la raya puede ser el del bloque de al lado), +-1 punto alrededor del mejor
        // y el medio punto con una parabola; lo bien que casa (conf) deja guardar mas historia tambien moviendose
        float conf = 0;
        float lmn0 = min(min(min(l[0], l[1]), min(l[2], l[3])), min(min(l[4], l[5]), min(l[6], min(l[7], l[8]))));
        float lmx0 = max(max(max(l[0], l[1]), max(l[2], l[3])), max(max(l[4], l[5]), max(l[6], max(l[7], l[8]))));
        if ((R0 & 16) != 0 && lmx0 - lmn0 > 0.04)
        {
            float2 bq = q; float bc = Coste(q, l);
            [unroll] for (int t = 0; t < 4; t++)
            {
                int2 o2 = t == 0 ? int2(2, 0) : t == 1 ? int2(-2, 0) : t == 2 ? int2(0, 2) : int2(0, -2);
                float2 qv = p + 0.5 + Mv.Load(int3(clamp(p + o2, int2(0, 0), int2(W - 1, H - 1)), 0));
                if (any(abs(qv - bq) > 0.25)) { float cv = Coste(qv, l); if (cv < bc) { bc = cv; bq = qv; } }
            }
            float cl = Coste(bq - float2(1, 0), l), cr = Coste(bq + float2(1, 0), l), cu = Coste(bq - float2(0, 1), l), cd = Coste(bq + float2(0, 1), l);
            float2 dq = 0;
            if (cl < bc && cl <= cr) { dq.x = -1; } else if (cr < bc) { dq.x = 1; }
            if (cu < bc && cu <= cd) { dq.y = -1; } else if (cd < bc) { dq.y = 1; }
            if (dq.x == 0) { float den = cl - 2 * bc + cr; if (den > 1e-4) dq.x = clamp(0.5 * (cl - cr) / den, -0.5, 0.5); }
            if (dq.y == 0) { float den = cu - 2 * bc + cd; if (den > 1e-4) dq.y = clamp(0.5 * (cu - cd) / den, -0.5, 0.5); }
            float2 nq = bq + dq;
            float nc = any(abs(dq) > 0.01) ? Coste(nq, l) : bc;
            if (nc <= bc) { bq = nq; bc = nc; }
            if (all(bq > 0.5) && all(bq < sz - 0.5)) { q = bq; conf = 1.0 - saturate(bc / (6.0 * (0.3 * (lmx0 - lmn0) + 0.01))); }
        }
        float3 h = ToYC(Nitida(q, sz));
        // (2.1.2, sierra_rejas; 'en Bloodborne no se vea ningun parpadeo en rejas, vallas y barandillas') una raya fina que el juego pinta en una
        // imagen y en la siguiente no (el diente que se enciende y se apaga) no esta en el 3x3 de AHORA cuando falta: la historia, que la llevaba
        // a medias, se recortaba a lo de ahora y la raya volvia a parpadear. Donde lo de alrededor es lo MISMO que en la captura anterior (media y
        // contraste de los 3x3 casi iguales: solo cambia el diente, no hay nada que se mueva por encima ni que se destape), la caja del recorte es
        // la de las DOS capturas: la raya a medias se queda y deja de encenderse y apagarse. Donde cambia de verdad, como antes (sin estelas)
        float rj = 0;
        if ((R0 & 64) != 0)
        {
            int2 qi = clamp(int2(floor(q)), int2(0, 0), int2(W - 1, H - 1));
            float3 pm1 = 0, pm2 = 0, pmin = 1e3, pmax = -1e3;
            [unroll] for (int j3 = -1; j3 <= 1; j3++) [unroll] for (int i3 = -1; i3 <= 1; i3++)
            {
                float3 y3 = ToYC(Prev.Load(int3(clamp(qi + int2(i3, j3), int2(0, 0), int2(W - 1, H - 1)), 0)).rgb);
                pm1 += y3; pm2 += y3 * y3; pmin = min(pmin, y3); pmax = max(pmax, y3);
            }
            float3 cmu = m1 / 9.0, pmu = pm1 / 9.0;
            float csg = sqrt(max(m2.x / 9.0 - cmu.x * cmu.x, 0.0)), psg = sqrt(max(pm2.x / 9.0 - pmu.x * pmu.x, 0.0));
            float igual = 1.0 - smoothstep(0.015, 0.045, abs(cmu.x - pmu.x) + 0.5 * abs(csg - psg) + 0.5 * (abs(cmu.y - pmu.y) + abs(cmu.z - pmu.z)));
            float finoR = smoothstep(0.04, 0.12, lmx0 - lmn0);
            rj = igual * finoR * (Nivel == 1 ? 0.6 : Nivel == 2 ? 0.8 : 1.0);
            m1 = lerp(m1, 0.5 * (m1 + pm1), rj); m2 = lerp(m2, 0.5 * (m2 + pm2), rj);
            bmin = lerp(bmin, min(bmin, pmin), rj); bmax = lerp(bmax, max(bmax, pmax), rj);
        }
        float3 mu = m1 / 9.0, sg = sqrt(max(m2 / 9.0 - mu * mu, 0.0));
        float3 d = h - mu, ext = sg * caja + 0.004;
        float3 u = abs(d) / ext;
        float k = max(u.x, max(u.y, u.z));
        float3 hc = k > 1.0 ? mu + d / k : h;                       // recortada hacia la media...
        hc = clamp(hc, bmin, bmax);                                 // ...y nunca fuera de lo que hay ahora alrededor
        float a = lerp(base, Nivel >= 4 ? 0.45 : 0.75, saturate(length(v) / 12.0));           // en movimiento, mas de lo nuevo (lo viejo recolocado emborrona)
        // (2.1.2, sierra_movil; 'que no aparezca borrosidad al aplicarse, ni en movimiento') medido con video 4K reducido a 1080p de un punto: con la
        // camara rapida la historia era casi todo lo que se perdia (nivel 3: -1,3 dB, nitidez 0,742 -> 0,665 y el parpadeo +24 % frente a sin
        // historia); despacio si aquieta (parpadeo -7 %). Ahora la historia se va del todo de v0 a 4 x v0 px por imagen (v0 = 0,5 / 0,75 / 1 / 1,5
        // segun el nivel): despacio (las rejas que parpadean al andar o girar poco a poco) como antes; deprisa, la imagen nueva sin velo
        if ((R0 & 128) != 0) { float v0 = Nivel == 1 ? 0.5 : Nivel == 2 ? 0.75 : Nivel == 3 ? 1.0 : 1.5; a = max(a, lerp(base, 1.0, smoothstep(v0, 4.0 * v0, length(v)))); }
        // (29-11, el usuario: elimina la borrosidad que introduce en zonas que no necesitan suavizado) la historia solo donde hay
        // contraste de borde en el 3x3 (donde nacen los dientes y el parpadeo); en la textura suave y lo liso, la imagen nueva tal cual
        float lmin = min(min(min(l[0], l[1]), min(l[2], l[3])), min(min(l[4], l[5]), min(l[6], min(l[7], l[8]))));
        float lmax = max(max(max(l[0], l[1]), max(l[2], l[3])), max(max(l[4], l[5]), max(l[6], max(l[7], l[8]))));
        if ((R0 & 4) != 0) a = max(a, saturate((length(v) - 0.45) / 0.75));   // (29-11, sierra_rapido) moviendose deprisa, la historia emborrona y no aquieta
        if ((R0 & 32) != 0) a = lerp(a, max(base, a * 0.6), conf * conf);     // (29-11, sierra_afina=2) historia bien casada: mas, tambien moviendose
        // (2.1.4, sierra_rejas_giro; Bloodborne 30-11 girando ante las rejas: en la salida el parpadeo en los bordes era MAYOR que en la entrada
        // -6,4 frente a 5,9 % y 7,5 frente a 6,7 %- porque con la camara en marcha sierra_movil soltaba toda la historia) en una raya fina cuya
        // historia casa bien (conf de sierra_afina), algo de historia se queda tambien girando: como mucho 0,6 de lo nuevo con conf 1
        if ((R0 & 256) != 0)
        {
            float finoG = smoothstep(0.05, 0.14, lmx0 - lmn0);
            a = min(a, lerp(1.0, Nivel >= 4 ? 0.55 : 0.65, conf * conf * finoG));
        }
        float hace = Nivel >= 4 ? smoothstep(0.025, 0.08, lmax - lmin) : smoothstep(0.05, 0.14, lmax - lmin);
        a = lerp(1.0, a, hace);
        // (1.3.13, 'como un humo gris') una historia que cae lejos de lo de ahora es de otra cosa (algo que se ha destapado, un vector
        // errado): recortada quedaba a medio camino -un velo gris que se arrastra-. Entonces se tira
        a = max(a, saturate((k - 1.1) * 1.2));
        a = max(a, saturate((abs(h.x - ToYC(s).x) - (0.07 + sg.x + 0.08 * rj)) * 6.0));   // (2.1.2: en la raya que parpadea, la historia a medias vale)
        // y con el vector de al lado muy distinto (el borde de algo que se mueve sobre otro fondo), casi todo nuevo
        float2 vx = Mv.Load(int3(clamp(p + int2(4, 0), int2(0, 0), int2(W - 1, H - 1)), 0)) - Mv.Load(int3(clamp(p - int2(4, 0), int2(0, 0), int2(W - 1, H - 1)), 0));
        float2 vy = Mv.Load(int3(clamp(p + int2(0, 4), int2(0, 0), int2(W - 1, H - 1)), 0)) - Mv.Load(int3(clamp(p - int2(0, 4), int2(0, 0), int2(W - 1, H - 1)), 0));
        a = max(a, saturate((max(length(vx), length(vy)) - 2.0) / 6.0));
        r = lerp(ToRGB(hc), s, a);
    }
    r = saturate(r);
    NewH[p] = float4(r, saturate(dot(abs(s - c), LW) * 12.0));     // (alfa: lo que se ha suavizado el escalon aqui; para la nitidez)
    if (Ver != 0) { Out[p] = float4(saturate(abs(r - s) * 6.0), 1); return; }   // (pruebas: sierra_ver=1, lo que cambia la historia, x6)
    Out[p] = float4(r, 1);
}
";

        // La nitidez que quitan la mezcla con las anteriores y el suavizado, devuelta SOLO a la salida (la historia no la lleva: no se
        // acumula). Tipo CAS: sin salirse nunca de lo que hay en los 5 puntos (ni halos ni velos) y apenas donde se ha suavizado un escalon
        public const string SierraNitShader = @"
cbuffer C : register(b0) { uint W, H; float Fuerza; uint R0; uint4 R1; }
Texture2D<float4> Hist : register(t1);
RWTexture2D<unorm float4> Out : register(u0);
float4 Lee(int2 q) { return Hist.Load(int3(clamp(q, int2(0, 0), int2(W - 1, H - 1)), 0)); }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int2 p = int2(id.xy);
    float4 m = Lee(p);
    float3 n = Lee(p + int2(0, -1)).rgb, s = Lee(p + int2(0, 1)).rgb, w = Lee(p + int2(-1, 0)).rgb, e = Lee(p + int2(1, 0)).rgb;
    float3 mn = min(m.rgb, min(min(n, s), min(w, e))), mx = max(m.rgb, max(max(n, s), max(w, e)));
    float amp = sqrt(saturate(min(mn.g, 1.0 - mx.g) / max(mx.g, 0.004)));
    float k = -amp * 0.2 * Fuerza * (1.0 - 0.75 * m.a);
    float3 r = (m.rgb + k * (n + s + w + e)) / (1.0 + 4.0 * k);
    Out[p] = float4(clamp(r, mn, mx), 1);
}
";

        void SierraSuelta()
        {
            if (sierraOut == null) return;
            Bury(sierraOut); Bury(sierraH[0]); Bury(sierraH[1]); Bury(sierraPrev);
            sierraOut = sierraH[0] = sierraH[1] = sierraPrev = null; sierraW = sierraHt = 0; sierraDe = sierraMv = null;
        }

        // (RenderFrame, en la lista del motor, tras los vectores y antes de DLSS 5)
        void RecordSierra(bool newFrame)
        {
            if (s.Sierra <= 0 || sierraRota) { if (s.Sierra <= 0 && sierraOut != null && newFrame) SierraSuelta(); return; }
            if (!newFrame || inColor == null || mvec == null || noSignalScreen) return;
            try
            {
                if (psoSierra == null) psoSierra = Pso(CompileCs("sierra", SierraShader));
                if (psoSierraNit == null) psoSierraNit = Pso(CompileCs("sierranit", SierraNitShader));
                if (sierraOut == null || sierraW != inW || sierraHt != inH || !ReferenceEquals(sierraDe, inColor) || !ReferenceEquals(sierraMv, mvec))
                {
                    SierraSuelta();
                    sierraOut = Tex(ColorFmt, inW, inH, true, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, "antidientes (salida)");
                    sierraH[0] = Tex(DXGI_FORMAT.R16G16B16A16_FLOAT, inW, inH, true, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "antidientes (historia 0)");
                    sierraH[1] = Tex(DXGI_FORMAT.R16G16B16A16_FLOAT, inW, inH, true, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, "antidientes (historia 1)");
                    sierraPrev = Tex(ColorFmt, inW, inH, false, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, "antidientes (captura anterior)");
                    for (int t = 0; t < 2; t++)
                    {
                        SrvTex(TSierra0 + t, 0, inColor, ColorFmt); SrvTex(TSierra0 + t, 1, sierraH[t], DXGI_FORMAT.R16G16B16A16_FLOAT); SrvTex(TSierra0 + t, 2, mvec, DXGI_FORMAT.R16G16_FLOAT);
                        SrvTex(TSierra0 + t, 3, sierraPrev, ColorFmt);   // (2.1.2)
                        UavTex(TSierra0 + t, U0, sierraOut, ColorFmt); UavTex(TSierra0 + t, U0 + 1, sierraH[1 - t], DXGI_FORMAT.R16G16B16A16_FLOAT);
                    }
                    sierraW = inW; sierraHt = inH; sierraDe = inColor; sierraMv = mvec; sierraPing = 0; sierraNueva = true;
                    Log.Write("Enhanced Aliasing: nivel " + s.Sierra + " a " + inW + "x" + inH);
                }
                int p = sierraPing;
                uint* c = stackalloc uint[8];
                c[4] = s.SierraVer ? 1u : 0u; c[5] = (uint)s.SierraPrueba | (s.SierraSinVec ? 8u : 0u) | (s.SierraAfina >= 1 ? 16u : 0u) | (s.SierraAfina >= 2 ? 32u : 0u) | (s.SierraRejas && !sierraNueva ? 64u : 0u) | (s.SierraMovil ? 128u : 0u) | (s.SierraRejasGiro && s.SierraAfina >= 1 ? 256u : 0u); c[6] = c[7] = 0;
                c[0] = (uint)inW; c[1] = (uint)inH; c[2] = (uint)s.Sierra; c[3] = sierraNueva || frameReset ? 1u : 0u;
                BindCompute(psoSierra, TSierra0 + p, c, 8);
                list.Dispatch(Groups(inW, 8), Groups(inH, 8), 1);
                UavBarrier(sierraOut); UavBarrier(sierraH[1 - p]);
                // la nitidez de la salida, desde la historia nueva (la tabla de la otra vuelta: t1 = esa historia, u0 = la salida)
                float nit = s.Sierra == 1 ? 0.25f : s.Sierra >= 4 ? 0.45f : 0.35f;
                if (s.SierraNitidez >= 0) nit = s.SierraNitidez;
                Barrier(sierraH[1 - p], D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                if (!s.SierraVer)
                {
                    c[2] = *(uint*)&nit; c[3] = c[4] = c[5] = c[6] = c[7] = 0;
                    BindCompute(psoSierraNit, TSierra0 + 1 - p, c, 8);
                    list.Dispatch(Groups(inW, 8), Groups(inH, 8), 1);
                    UavBarrier(sierraOut);
                }
                Barrier(sierraOut, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.COPY_SOURCE);
                // (2.1.2, sierra_rejas) la captura de esta imagen, sin tocar, para la siguiente
                Barrier(sierraPrev, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.COPY_DEST);
                Barrier(inColor, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.COPY_SOURCE);
                list.CopyResource(sierraPrev, inColor);
                Barrier(sierraPrev, D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                Barrier(inColor, D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.COPY_DEST);
                list.CopyResource(inColor, sierraOut);
                Barrier(inColor, D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                Barrier(sierraOut, D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
                Barrier(sierraH[p], D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
                sierraPing = 1 - p; sierraNueva = false;
            }
            catch (Exception ex) { sierraRota = true; Log.Write("Enhanced Aliasing: fallo (" + ex.Message + "): sin el"); }
        }
    }
}
