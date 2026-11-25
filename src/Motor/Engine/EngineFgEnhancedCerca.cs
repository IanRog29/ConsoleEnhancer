using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedCerca.cs - 24-11-2026 (1.3.4, ronda 11, agente CERCA). El GIRO IMPOSIBLE de Enhanced FG (modo calidad). Ver notas\CERCA.md.
    // El usuario: los giros muy rapidos con objetos muy cerca de la camara se rompen en el modo calidad (Fallout 4: una viga a un metro se
    // mueve un cuarto de pantalla entre dos reales). EFGCAL (ronda 10) vio que buscar mejor por bloques no basta: el vector de lo cercano no
    // existe y el fondo con textura tambien falla (giro + perspectiva + desenfoque distintos en cada real); la inventada sale en trozos.
    // Arreglo: cuando la inventada es de un "giro imposible" (muchos puntos de la eleccion cuyo mejor candidato no casa Y un movimiento
    // mediano grande, y no es un paneo plano), la inventada pasa a ser la real MAS CERCANA en el tiempo llevada con el movimiento global de
    // la camara (el de EFGGIRO) hasta el instante T: una imagen entera y limpia (lo cercano algo atrasado, como en una real) en vez de trozos.
    // Lo que va con la pantalla no se mueve y no se trae a otro sitio: la interfaz quieta (St) y lo que casi no se mueve aunque la camara si
    // (el arma: su bloque de L0 con |v| < 0,3 |global|); si lo que se trae es eso, de la otra real; lo que cae fuera de la imagen, la inventada.
    //  - EfgShaders.Fin (FOpts 4): la caida, con la fuerza [28] y el global ([0], [1]) de la textura de EFGGIRO (u1) y los vectores de L0 (t6, t7).
    //  - EfgCercaShaders.Det (por pareja, con el flujo): la mediana de |v| [30] y si puede ser ([31]); EfgCercaShaders.Sel (por inventada,
    //    tras la eleccion): la parte de puntos que no casan [29] y la fuerza [28].
    // Solo al interpolar (modo calidad). Necesita efg_giro (su textura y su global).
    // Claves (motor): efg_cerca (1 de serie; 0 = como la 1.3.3), efg_cerca_parte=0.30,0.32 (rampa corta: a medias sale doble; la parte de puntos de la eleccion que
    // no casan), efg_cerca_mov=0.045,0.06 (rampa de la mediana de |v| / ancho de L0), efg_cerca_coste=0.06 (no casa = coste mayor).
    partial class Settings
    {
        public int EfgCerca = 1;
        public float EfgCercaFa = 0.30f, EfgCercaFb = 0.32f, EfgCercaVa = 0.045f, EfgCercaVb = 0.06f, EfgCercaCoste = 0.06f;

        static bool Par(string val, out float a, out float b)
        {
            a = b = 0;
            string[] p = (val ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 2) return false;
            double x, y;
            if (!double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return false;
            a = (float)Math.Max(0, Math.Min(1, x)); b = (float)Math.Max(a + 0.001, Math.Min(1.001, y));
            return true;
        }

        bool ApplyEfgCerca(string key, string val)
        {
            float a, b;
            switch (key.Trim().ToLowerInvariant())
            {
                case "efg_cerca": EfgCerca = Math.Max(0, Math.Min(1, I(val))); return true;
                case "efg_cerca_parte": if (Par(val, out a, out b)) { EfgCercaFa = a; EfgCercaFb = b; } return true;
                case "efg_cerca_mov": if (Par(val, out a, out b)) { EfgCercaVa = a; EfgCercaVb = b; } return true;
                case "efg_cerca_coste": EfgCercaCoste = (float)Math.Max(0.005, Math.Min(0.5, D(val))); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        ID3D12PipelineState psoEfgCercaDet, psoEfgCercaSel;
        bool efgCercaReady;
        long efgCercaPairs, efgCercaSi;
        double efgCercaMax;

        static readonly string[] EfgCercaNames = { "efg_cerca_det", "efg_cerca_sel" };
        static string[] EfgCercaSources() { return new string[] { EfgCercaShaders.Det, EfgCercaShaders.Sel }; }

        bool EfgCercaOn() { return s.EfgCerca != 0 && efgCercaReady && EfgGiroOn(); }
        // lo que va a la inventada (bit 4 de FOpts): solo al interpolar (lo dice quien llama)
        uint EfgCercaFinOpts() { return EfgCercaOn() ? 4u : 0u; }

        // con los de EFGGIRO (EfgGiroPsos): si falla, sin el giro imposible (lo demas sigue)
        void EfgCercaPsos()
        {
            if (psoEfgCercaSel != null || s.EfgCerca == 0) return;
            try
            {
                string[] src = EfgCercaSources();
                byte[][] cs = new byte[src.Length][];
                System.Threading.Tasks.Parallel.For(0, src.Length, delegate (int i) { cs[i] = CompileCs(EfgCercaNames[i], src[i]); });
                psoEfgCercaDet = Pso(cs[0]); psoEfgCercaSel = Pso(cs[1]);
            }
            catch (Exception ex) { psoEfgCercaSel = null; Log.Write("Enhanced FG cerca: sin la caida del giro imposible (" + ex.Message + ")"); }
        }

        int EfgCercaPrecompile()
        {
            int n = 0;
            string[] src = EfgCercaSources();
            for (int i = 0; i < src.Length && !Program.Quit; i++)
                if (!CsCached(EfgCercaNames[i], src[i])) { CompileCs(EfgCercaNames[i], src[i]); n++; }
            return n;
        }

        // EfgGiroEnsure, por cada juego c: sus tablas en el monton de EFGGIRO y el u1 / t6 / t7 de la inventada
        void EfgCercaTables(int c)
        {
            if (s.EfgCerca == 0 || psoEfgCercaSel == null) return;
            const DXGI_FORMAT R = DXGI_FORMAT.R32_FLOAT, V = DXGI_FORMAT.R16G16B16A16_FLOAT;
            EfgGiroSrv(c, EfgGiroTabCercaDet, 0, efgF[c, 0, 0], V); EfgGiroUav(c, EfgGiroTabCercaDet, 0, efgGiroG[c], R);
            EfgGiroSrv(c, EfgGiroTabCercaSel, 0, efgSel, V); EfgGiroUav(c, EfgGiroTabCercaSel, 0, efgGiroG[c], R);
            EfgSrv(c, EfgTabFin, 6, efgF[c, 0, 0], V); EfgSrv(c, EfgTabFin, 7, efgF[c, 1, 0], V);
            EfgUav(c, EfgTabFin, 1, efgGiroG[c], R);   // (la misma que pone EFGMAPA: la inventada lee el global)
            if (c == EfgSets - 1)
            {
                efgCercaReady = true;
                Log.Write("Enhanced FG cerca: giro imposible (la inventada que se romperia pasa a ser la real mas cercana llevada con la camara; efg_cerca=" + s.EfgCerca +
                          ", parte " + s.EfgCercaFa.ToString("0.##", IC) + "-" + s.EfgCercaFb.ToString("0.##", IC) + ", mov " + s.EfgCercaVa.ToString("0.###", IC) + "-" +
                          s.EfgCercaVb.ToString("0.###", IC) + ", coste " + s.EfgCercaCoste.ToString("0.###", IC) + ")");
            }
        }

        // EfgFlowList, tras el paneo plano: la mediana del movimiento de la pareja y si puede ser un giro imposible
        void EfgCercaFit(int c, bool flow)
        {
            if (!EfgCercaOn() || !flow) return;
            uint* k = stackalloc uint[16];
            efgList.SetDescriptorHeaps(1, ref efgGiroHeapPtr);
            EfgGiroUavBarrier(efgGiroG[c]);
            EfgZero(k);
            k[0] = (uint)efgBx[0]; k[1] = (uint)efgBy[0]; k[2] = (uint)efgLw[0]; k[3] = 1u;
            efgList.SetPipelineState(psoEfgCercaDet);
            efgList.SetComputeRootDescriptorTable(1, EfgGiroGpu(c, EfgGiroTabCercaDet));
            efgList.SetComputeRoot32BitConstants(0, 16, k, 0);
            efgList.Dispatch(1, 1, 1);
            EfgGiroUavBarrier(efgGiroG[c]);
            efgList.SetDescriptorHeaps(1, ref efgHeapPtr);
        }

        // EfgGenList, tras la eleccion de una inventada (al interpolar): su fuerza
        void EfgCercaSel(int c)
        {
            if (!EfgCercaOn()) return;
            uint* k = stackalloc uint[16];
            efgList.SetDescriptorHeaps(1, ref efgGiroHeapPtr);
            EfgGiroUavBarrier(efgGiroG[c]);
            EfgZero(k);
            k[0] = (uint)efgQw; k[1] = (uint)efgQh;
            k[4] = F(s.EfgCercaCoste); k[5] = F(s.EfgCercaFa); k[6] = F(s.EfgCercaFb); k[7] = F(s.EfgCercaVa); k[8] = F(s.EfgCercaVb);
            efgList.SetPipelineState(psoEfgCercaSel);
            efgList.SetComputeRootDescriptorTable(1, EfgGiroGpu(c, EfgGiroTabCercaSel));
            efgList.SetComputeRoot32BitConstants(0, 16, k, 0);
            efgList.Dispatch(1, 1, 1);
            EfgGiroUavBarrier(efgGiroG[c]);
            efgList.SetDescriptorHeaps(1, ref efgHeapPtr);
        }

        // el registro de EFGGIRO (cada 10 s; rb = la lectura de la pareja anterior, con [28]-[30] ya puestos)
        void EfgCercaNote(float* rb)
        {
            if (!EfgCercaOn()) return;
            efgCercaPairs++;
            if (rb[28] > 0) { efgCercaSi++; if (rb[28] > efgCercaMax) efgCercaMax = rb[28]; }
        }
        string EfgCercaLog(float* rb)
        {
            if (!EfgCercaOn()) return "";
            string r = "; cerca: giro imposible en " + efgCercaSi + " de " + efgCercaPairs + " parejas (fuerza mayor " + efgCercaMax.ToString("0.00", IC) + "; la ultima: " +
                       (rb[29] * 100).ToString("0", IC) + " % de la eleccion no casa, mediana " + (rb[30] * 100).ToString("0.0", IC) + " % del ancho)";
            efgCercaPairs = 0; efgCercaSi = 0; efgCercaMax = 0;
            return r;
        }
    }
}
