using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedLatImp.cs - 25-11-2026 (1.3.5, ronda 12, agente EFGLAT). La EXTRAPOLACION IMPOSIBLE de Enhanced FG baja latencia. Ver
    // notas\EFGLAT.md (ronda 12). El usuario tras la 1.3.4: "el modo Enhanced FG tiene muchisimos fallos visuales al mover la camara, al menos
    // con 30 fps de base, tanto el baja latencia como el normal". Medido con video real (simulador, la imagen de verdad del instante inventado):
    // en los giros rapidos la eleccion hacia delante se queda sin vectores que casen en buena parte de la imagen y la inventada sale A TROZOS
    // (carteles deshechos, manchas negras, el fondo en remiendos); las peores por el error medio, en cambio, suelen ser imagenes limpias y algo
    // corridas (el giro cambia despues de la ultima real). Lo roto se ve; lo corrido casi no.
    // Arreglo (como CERCA en el modo calidad, pero hacia delante): si muchos puntos de la eleccion no casan (coste > efg_lat_imposible_coste en
    // mas de efg_lat_imposible_parte) Y el movimiento mediano es grande (efg_lat_imposible_mov, en partes del ancho), lo que va con la camara se
    // lleva entero con el MODELO GLOBAL de la baja latencia (el de Fit, grado 2): una imagen limpia, algo corrida donde lo cercano va distinto.
    //  - lo que va con la pantalla (el arma, las manos, la interfaz quieta: su vector < 0,3 del de la camara) se queda con su eleccion;
    //  - si lo que el global trae de la actual es eso (el arma, la interfaz), no se duplica: ese sitio se queda con el fondo de ahi sin mover
    //    (algo atrasado pero limpio) en vez del arma doble o del remiendo de antes.
    // Tres pasadas pequenas despues de la eleccion revisada: Est (un grupo: la parte que no casa y la mediana de |m| -> fuerza en Gm[0, 2]),
    // Fix (Sel -> Sel2 con la marca "va con la pantalla" en .z) y Apl (Sel2 -> Sel). Usan las tablas de la revision (EngineFgEnhancedLat.cs).
    // Volver a la 1.3.4: efg_lat_imposible=0.
    partial class Settings
    {
        public bool EfgLatImp = true;
        public float EfgLatImp0 = 0.18f, EfgLatImp1 = 0.20f, EfgLatImpV0 = 0.03f, EfgLatImpV1 = 0.04f, EfgLatImpC = 0.06f, EfgLatImpK = 0.3f;

        bool ApplyEfgLatImp(string key, string val)
        {
            switch (key)
            {
                case "efg_lat_imposible": EfgLatImp = B(val); return true;
                case "efg_lat_imposible_parte": { float a, b; if (Pair(val, out a, out b)) { EfgLatImp0 = Math.Max(0, Math.Min(1, a)); EfgLatImp1 = Math.Max(EfgLatImp0 + 0.001f, Math.Min(1.001f, b)); } return true; }
                case "efg_lat_imposible_mov": { float a, b; if (Pair(val, out a, out b)) { EfgLatImpV0 = Math.Max(0, Math.Min(0.5f, a)); EfgLatImpV1 = Math.Max(EfgLatImpV0 + 0.001f, Math.Min(0.5f, b)); } return true; }
                case "efg_lat_imposible_coste": EfgLatImpC = (float)Math.Max(0.001, Math.Min(1, D(val))); return true;
                case "efg_lat_imposible_pantalla": EfgLatImpK = (float)Math.Max(0, Math.Min(1, D(val))); return true;
            }
            return false;
        }
        static bool Pair(string val, out float a, out float b)
        {
            a = b = 0;
            string[] p = val.Split(',');
            if (p.Length != 2) return false;
            double x, y;
            if (!double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return false;
            a = (float)x; b = (float)y;
            return true;
        }
    }

    static class EfgLatImpShaders
    {
        // la cabecera de la eleccion (cbuffer, LoadG, EvalG, StillAt) con t5 = la eleccion de entrada, como la revision; los campos del cbuffer
        // con otro nombre: Kappa = la parte del global que aun "va con la pantalla", Tau = el coste que no casa, ZD / ZLam = la rampa de la parte
        // que no casa, ZHole / ZP = la de la mediana de |m| / ancho, MandoPk = el radio de la comprobacion de lo que se trae
        static string Head()
        {
            string s = EfgLatShaders.Sel;
            return "#define LIMK Kappa\n#define LIMC Tau\n#define LIM0 ZD\n#define LIM1 ZLam\n#define LIMV0 ZHole\n#define LIMV1 ZP\n" +
                   s.Substring(0, s.IndexOf("[numthreads(16, 8, 1)]")).Replace("Texture2D<float4> Fp1 : register(t5);", "Texture2D<float4> SelIn : register(t5);");
        }

        // ---- Est: un grupo de 256; cada 2x2 de la eleccion: la parte que no casa y, para 8 umbrales entre LIMV0 y LIMV1 (x el ancho de L0),
        // cuantos superan cada uno (la mediana esta por encima del umbral si lo supera mas de la mitad). Fuerza = rampa(parte) x rampa(mediana)
        public static readonly string Est = Head() + @"
groupshared uint shc[10 * 256];
[numthreads(256, 1, 1)]
void main(uint3 tid : SV_GroupThreadID)
{
    uint t = tid.x;
    uint c[10];
    [unroll] for (int i = 0; i < 10; i++) c[i] = 0;
    uint sx = (QW + 1) / 2, sy = (QH + 1) / 2, n = sx * sy;
    float v0 = LIMV0 * W0, v1 = LIMV1 * W0;
    for (uint q = t; q < n; q += 256)
    {
        int2 p = int2(q % sx, q / sx) * 2;
        float4 s = SelIn.Load(int3(p, 0));
        c[0]++;
        if (s.w > LIMC) c[1]++;
        float L = length(s.xy);
        [unroll] for (int k = 0; k < 8; k++) if (L > v0 + (k + 0.5) * (v1 - v0) / 8) c[2 + k]++;
    }
    [unroll] for (int i2 = 0; i2 < 10; i2++) shc[i2 * 256 + t] = c[i2];
    GroupMemoryBarrierWithGroupSync();
    for (uint h = 128; h > 0; h >>= 1)
    {
        if (t < h) { [unroll] for (int i3 = 0; i3 < 10; i3++) shc[i3 * 256 + t] += shc[i3 * 256 + t + h]; }
        GroupMemoryBarrierWithGroupSync();
    }
    if (t != 0) return;
    float tot = max(1.0, (float)shc[0]);
    float fb = shc[256] / tot;
    float kv = 0;
    [unroll] for (int k2 = 0; k2 < 8; k2++) kv += shc[(2 + k2) * 256] * 2 > shc[0] ? 0.125 : 0;
    float ka = saturate((fb - LIM0) / max(1e-4, LIM1 - LIM0));
    bool ok = Gm[uint2(3, 0)].x > 0.5;
    Gm[uint2(0, 2)] = float4(ok ? ka * kv : 0, fb, kv, 0);
}";

        // ---- Fix: Sel -> Sel2 con .z = 1 en lo que va con la pantalla (el arma, las manos, la interfaz quieta)
        public static readonly string Fix = Head() + @"
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    LoadG();
    float2 x = float2(id.xy) * 2 + 1;
    float4 s = SelIn.Load(int3(id.xy, 0));
    float2 g = gOk ? EvalG(x, false) : 0;
    float m2 = dot(s.xy, s.xy);
    // (la interfaz quieta con borde: el punto o uno de al lado, aunque su vector no sea 0 -medido en el motor: el HUD salia doble-)
    bool fix = m2 < LIMK * LIMK * dot(g, g) || StillAt(x) || StillAt(x + float2(2, 0)) || StillAt(x - float2(2, 0)) || StillAt(x + float2(0, 2)) || StillAt(x - float2(0, 2));
    Sel[id.xy] = float4(s.xy, fix ? 1 : 0, s.w);
}";

        // ---- Apl: Sel2 -> Sel; con fuerza al > 0 lo que va con la camara pasa al global (llevado al punto de donde viene lo que llega, como el
        // candidato global de la eleccion); si lo que se trae es lo que va con la pantalla, el fondo de ahi sin mover (no se duplica)
        public static readonly string Apl = Head() + @"
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= QW || id.y >= QH) return;
    LoadG();
    float al = Gm[uint2(0, 2)].x;
    float4 s = SelIn.Load(int3(id.xy, 0));
    float2 m = s.xy;
    float w = s.w;
    if (al > 0 && gOk && s.z < 0.5)
    {
        float2 x = float2(id.xy) * 2 + 1;
        float t = T - 1;
        float2 g = EvalG(x, false);
        float2 g2 = EvalG(x - t * g, false);
        float2 sp = x + (1 - T) * g2;
        int2 q = int2(floor(sp * 0.5));
        int D = (int)MandoPk;
        bool fs = false;
        [loop] for (int dy = -D; dy <= D; dy++)
            [loop] for (int dx = -D; dx <= D; dx++)
                if (SelIn.Load(int3(clamp(q + int2(dx, dy), int2(0, 0), int2(QW - 1, QH - 1)), 0)).z > 0.5) fs = true;
        [loop] for (int ey = -D; ey <= D; ey++)
            [loop] for (int ex = -D; ex <= D; ex++)
                if (StillAt(sp + 2 * float2(ex, ey))) fs = true;
        if (fs) g2 = 0;
        m += al * (g2 - m);
        w *= 1 - al;
    }
    Sel[id.xy] = float4(m, 1, w);
}";
    }

    unsafe partial class Engine
    {
        ID3D12PipelineState psoEfgLatEst, psoEfgLatFix, psoEfgLatApl;
        static readonly string[] EfgLatImpNames = { "efg_lat_imp_est", "efg_lat_imp_fix", "efg_lat_imp_apl" };
        static string[] EfgLatImpSources() { return new string[] { EfgLatImpShaders.Est, EfgLatImpShaders.Fix, EfgLatImpShaders.Apl }; }

        // EfgLatPsos: los mios (si falla, sin la extrapolacion imposible; lo demas de la baja latencia sigue)
        void EfgLatImpPsos()
        {
            if (psoEfgLatApl != null || !s.EfgLatImp) return;
            try
            {
                string[] src = EfgLatImpSources();
                byte[][] cs = new byte[3][];
                System.Threading.Tasks.Parallel.For(0, 3, delegate (int i) { cs[i] = CompileCs(EfgLatImpNames[i], src[i]); });
                psoEfgLatEst = Pso(cs[0]); psoEfgLatFix = Pso(cs[1]); psoEfgLatApl = Pso(cs[2]);
            }
            catch (Exception ex) { psoEfgLatApl = null; Log.Write("Enhanced FG baja latencia: sin la extrapolacion imposible (" + ex.Message + ")"); }
        }

        int EfgLatImpPrecompile()
        {
            if (!s.EfgLatImp) return 0;
            int n = 0;
            string[] src = EfgLatImpSources();
            for (int i = 0; i < src.Length && !Program.Quit; i++)
                if (!CsCached(EfgLatImpNames[i], src[i])) { CompileCs(EfgLatImpNames[i], src[i]); n++; }
            return n;
        }

        // EfgLatGenList, con la eleccion (y su revision) en efgSel (NON_PIXEL_SHADER_RESOURCE) y el monton de la baja latencia puesto
        void EfgLatImpRun(int c, float T)
        {
            if (!s.EfgLatImp || psoEfgLatApl == null) return;
            uint* k = stackalloc uint[16];
            EfgZero(k);
            k[0] = (uint)efgQw; k[1] = (uint)efgQh; k[2] = (uint)efgBx[0]; k[3] = (uint)efgBy[0];
            k[4] = F(T); k[5] = F(s.EfgLatImpK); k[6] = F(s.EfgLatImpC); k[7] = F(s.EfgStillN);
            k[8] = (uint)efgLw[0]; k[9] = (uint)efgLh[0]; k[10] = 0;
            k[11] = F(s.EfgLatImp0); k[12] = F(s.EfgLatImp1); k[13] = F(s.EfgLatImpV0); k[14] = 1u; k[15] = F(s.EfgLatImpV1);
            EB(efgLatSel2, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            EfgLatUavBarrier(efgGm);
            EfgLatRun(psoEfgLatEst, c, EfgLatTabRef1, k, 1, 1);
            EfgLatRun(psoEfgLatFix, c, EfgLatTabRef1, k, Groups(efgQw, 16), Groups(efgQh, 8));
            EfgLatUavBarrier(efgGm);
            EB(efgLatSel2, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            EB(efgSel, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            EfgLatRun(psoEfgLatApl, c, EfgLatTabRef2, k, Groups(efgQw, 16), Groups(efgQh, 8));
            EB(efgSel, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
        }
    }
}
