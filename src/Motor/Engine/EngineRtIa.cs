// EngineRtIa.cs - 27-11-2026 (1.3.13). C# 5
//
// Enhanced RT "Con IA (experimental)" (clave rtia=1): el Enhanced RT de siempre adivina el relieve por el brillo; aqui la profundidad la calcula
// una IA (Depth Anything V2 Small, Apache-2.0, con ONNX Runtime sobre DirectML: src\CeProf\CeProf.cpp, carpeta ia\ junto a la app) y sobre ella
// se trazan rayos en pantalla propios: sombra de contacto y luz rebotada (rayos por el hemisferio de cada punto) y reflejos en lo que mira hacia
// arriba (suelos). Luego se acumula entre imagenes con los vectores, se limpia respetando los bordes y se compone.
// La IA va en su hilo: la imagen N se le da por una copia reducida (518x294) y su profundidad llega para la N+1, llevada a su sitio con los
// vectores; sin respuesta nueva, se sigue llevando la anterior. No espera nunca al hilo de pintado.
// La tecnica (rayos en pantalla sobre profundidad, acumulacion y filtro) es la habitual de los sombreadores de este tipo; el codigo es propio.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    partial class Settings
    {
        public bool RtIa = false;
        public string RtIaDir = "";                 // rtia_dir= (por defecto ..\ia junto al motor)
        public float RtIaAo = 1f, RtIaGi = 1f, RtIaRefl = 1f;
        public int RtIaEscala = 50;                 // rtia_escala=50|100: la resolucion de trabajo, en % de la captura (como mucho de 1920x1080)
        public int RtIaCada = 0;                    // rtia_cada=: la IA, cada cuantas imagenes (0 = automatico: 1, o 3 en modo ligero)
        public int RtIaLigero = -1;                 // rtia_ligero=: -1 automatico (con DLSS 5 o VFG x3 / x4: menos rayos y la IA cada 3), 0 no, 1 si
        public int RtIaFlags = 10175;               // (28-11) rtia_arreglos=: 1 atenuar por la camara entera, 2 fiabilidad suave, 4 ruido quieto, 8 reflejos solo en lo liso, 16 sombra corta, 32 reflejos flojos y fuera al moverse, 64 mas memoria de profundidad (no: peor en ligero), 128 luz rebotada comedida,
                                                    // (ronda 3) 256 profundidad nueva repartida entre imagenes (modo ligero), 512 lo quieto en pantalla con la camara en marcha (marcadores, minimapa, arma, coche propio) sin efecto, 1024 sin luz rebotada en primer plano, 2048 algo mas de presencia,
                                                    // (ronda 4) 4096 mas presencia solo donde es de fiar (fuera de serie: +7-11 % de efecto pero +10-30 % de puntos que saltan fuerte), 8192 bordes, textura y reflejos fuera
                                                    // antes donde la camara o el suelo corren, 16384 sin rebote en el arma, corte mas amplio (fuera de serie: sin mejora medida)
                                                    // (de serie 10175 = 1983 + 8192; 1983 = la ronda 3; 14271 = con mas presencia; 191 = la ronda 2; 0 = como antes)
        public bool RtIaVectores = true;           // (29-11, agente 2002) rtia_vectores=1: los vectores del motor tambien sin escalado temporal ni generacion (EngineMotion.cs)
        public int RtIaVer = 0;                    // pruebas: 1 profundidad, 2 normales, 3 sombra, 4 luz rebotada, 5 reflejos, 6 pantalla partida sin/con, 7 suelo encontrado, 8 diferencia
    }

    static class CeProfApi
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadLibraryExW(string f, IntPtr h, uint flags);
        [DllImport("CeProf.dll")] public static extern int PROF_Init([MarshalAs(UnmanagedType.LPWStr)] string modelo, long luid, int ancho, int alto);
        [DllImport("CeProf.dll")] public static extern int PROF_Run(float[] entrada, float[] salida);
        [DllImport("CeProf.dll")] public static extern void PROF_Close();
        [DllImport("CeProf.dll")] public static extern IntPtr PROF_LastError();
    }

    unsafe partial class Engine
    {
        // la medida que ve la IA (multiplos de 14). Con VFG x3 / x4, mas pequena: tarda menos y VFG casi no la espera
        int IaPW = 518, IaPH = 294;
        int IaPitch { get { return (IaPW * 4 + 255) & ~255; } }
        const int IaBufs = 4;
        int IaWW = 960, IaWH = 540;   // la medida de trabajo (rtia_escala)
        int iaEscala;
        bool iaLigero;

        // ---- cuanto cabe, decidido en cada equipo ("dependera de si le cabe al usuario")
        // Escalones: 0 = 50 % ligero (menos rayos y la IA cada 3 imagenes), 1 = 50 % completo, 2 = 100 % ligero, 3 = 100 % completo. Con 50 %
        // pedido, hasta el 1; con 100 %, hasta el 3. Se empieza abajo, se sube uno cuando la grafica va sobrada unos segundos y se baja (sin
        // volver a probarlo en esta sesion) si no llega. Si VFG se cae estando arriba, al 0 y apuntado para ese modo (rtia_tope.txt).
        int iaNivel = -1, iaTecho = 3, iaBien, iaMal, iaVgFallos;
        long iaCambioAt;
        bool iaAvisado;
        string iaModo = "";
        string IaModoAhora { get { return inW + "x" + inH + "|vfg" + s.VfgMult + "|nr" + (s.Nr ? 1 : 0) + "|" + s.RtIaEscala; } }
        string IaTopeFichero { get { return Program.DataPath("rtia_tope.txt"); } }
        // con NVIDIA VFG, como mucho al 50 %: al 100 % VFG se caia a los pocos segundos y habia que cerrar el motor (medido 27-11)
        int IaNivelMax { get { return Math.Min(s.RtIaEscala >= 100 && s.VfgMult == 0 ? 3 : 1, iaTecho); } }
        void IaMiraModo()
        {
            string m = IaModoAhora;
            if (m == iaModo) return;
            iaModo = m; iaTecho = 3; iaBien = iaMal = 0; iaCambioAt = Clock.Now;
            try
            {
                if (File.Exists(IaTopeFichero))
                    foreach (string l in File.ReadAllLines(IaTopeFichero)) { string[] p = l.Split('='); int n; if (p.Length == 2 && p[0] == m && int.TryParse(p[1], out n)) iaTecho = n; }
            }
            catch (Exception ex) { Log.Write("Enhanced RT avanzado: no se pudo leer el tope (" + ex.Message + ")"); }
            iaNivel = Math.Min(s.Nr || s.VfgMult >= 3 ? 0 : 1, IaNivelMax);
        }
        bool IaLigeroQuerido { get { return s.RtIaLigero >= 0 ? s.RtIaLigero == 1 : iaNivel == 0 || iaNivel == 2; } }
        int IaEscalaQuerida { get { return s.RtIaLigero >= 0 ? s.RtIaEscala : iaNivel >= 2 ? 100 : 50; } }   // (rtia_ligero= fijo: pruebas)
        string IaNombre(int n) { return (n >= 2 ? "100 %" : "50 %") + (n == 0 || n == 2 ? " ligero" : ""); }
        void IaPonNivel(int n, string por)
        {
            Log.Write("Enhanced RT avanzado: " + IaNombre(iaNivel) + " -> " + IaNombre(n) + " (" + por + ")");
            iaNivel = n; iaBien = iaMal = 0; iaCambioAt = Clock.Now;
        }

        // (SecondTick)
        void IaSegundo()
        {
            if (!s.RtIa || iaRota || iaIn == null || !iaHayProf || s.RtIaLigero >= 0 || iaNivel < 0 || Program.MedidaSucia || inStandby || stats.LastGpuP95 <= 0 || Clock.SinceMs(iaCambioAt) < 6000) { iaBien = iaMal = 0; return; }
            double tope = TopeGpu(), p95 = stats.LastGpuP95;
            int tarde = s.Mode == 60 ? stats.LastLate : 0;
            bool mal = p95 > tope || tarde >= 3;
            bool sobra = !mal && tarde == 0 && p95 < tope * (iaNivel == 1 ? 0.5 : 0.65) && (s.VfgMult == 0 || vgState == 1);   // (el salto al 100 % pide mas hueco)
            iaMal = mal ? iaMal + 1 : 0; iaBien = sobra ? iaBien + 1 : 0;
            string g = string.Format(IC, "grafica p95 {0:0.0} ms de {1:0.0}", p95, tope);
            if (iaMal >= 3 && iaNivel > 0) { iaTecho = iaNivel - 1; IaPonNivel(iaNivel - 1, "no llega: " + g); }
            else if (iaBien >= 8 && iaNivel < IaNivelMax) IaPonNivel(iaNivel + 1, "sobra: " + g);
            else if (iaMal >= 10 && iaNivel == 0 && !iaAvisado)
            {
                iaAvisado = true;
                Log.Write("Enhanced RT avanzado: no llega ni al 50 % ligero (" + g + ")");
                if (s.TextosAviso) osd.Show("El RT completo no cabe junto a lo demás: prueba el básico o baja DLSS 5 / VFG", 6000, null);
            }
        }

        // (cada imagen) VFG que falla estando por encima del minimo: abajo ya, y que ese modo no vuelva a subir
        void IaMiraVfg()
        {
            int f = vgFails;
            if (f > iaVgFallos && s.VfgMult > 0 && iaNivel > 0 && s.RtIaLigero < 0)
            {
                iaTecho = 0; IaPonNivel(0, "NVIDIA VFG ha fallado");
                try { File.AppendAllText(IaTopeFichero, iaModo + "=0\r\n"); } catch (Exception ex) { Log.Write("Enhanced RT avanzado: no se pudo apuntar el tope (" + ex.Message + ")"); }
            }
            iaVgFallos = f;
        }
        // dos juegos de tablas: al rehacerlo en marcha (otra resolucion, DLSS 5 si / no) se escribe el otro, no el que la grafica aun usa
        int iaJuego;
        int TIa { get { return TablesCount - 16 - iaJuego * 16; } }   // 0 reducir, 1-4 llevar la profundidad, 5-6 geometria, 7 rayos, 8-9 acumular, 10-12 filtrar, 13 componer

        ID3D12PipelineState psoIaRed, psoIaLlevar, psoIaGeo, psoIaRayos, psoIaAcum, psoIaFiltro, psoIaFin;
        ID3D12Resource iaColPrev;
        ID3D12Resource iaIn, iaRaw, iaGeo, iaColW, iaRayA, iaRayB, iaF1A, iaF1B, iaF2A, iaF2B, iaOut;
        readonly ID3D12Resource[] iaProf = new ID3D12Resource[2], iaHA = new ID3D12Resource[2], iaHB = new ID3D12Resource[2];
        // (ronda 3, rtia_arreglos 256) la ultima profundidad de la IA, llevada con los vectores como la que se usa: la que se usa se le acerca
        // poco a poco (en el modo ligero llegaba una cada 3 imagenes y todo el efecto cambiaba de golpe en esa imagen)
        readonly ID3D12Resource[] iaObj = new ID3D12Resource[2];
        bool iaObjOk;
        readonly System.Collections.Generic.Dictionary<ID3D12Resource, D3D12_RESOURCE_STATES> iaEstado = new System.Collections.Generic.Dictionary<ID3D12Resource, D3D12_RESOURCE_STATES>();
        ID3D12Resource iaDeColor, iaDeMv;
        int iaPing, iaFrames, iaInW, iaInH;
        bool iaHayProf, iaReset;

        // lectura (grafica -> IA) y subida (IA -> grafica)
        readonly ID3D12Resource[] iaLee = new ID3D12Resource[IaBufs], iaSube = new ID3D12Resource[IaBufs];
        readonly IntPtr[] iaLeePtr = new IntPtr[IaBufs], iaSubePtr = new IntPtr[IaBufs];
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT iaPie8, iaPieF;
        ID3D12Fence iaValla;
        ulong iaVallaV;
        Thread iaHilo;
        readonly AutoResetEvent iaTrabajo = new AutoResetEvent(false), iaVallaEv = new AutoResetEvent(false);
        volatile int iaPendiente = -1;     // buffer grabado en la lista de ahora, sin senalar
        volatile int iaParaIa = -1;        // buffer con valla, para el hilo de la IA (-1 = libre)
        long iaParaIaV;
        volatile int iaListo = -1;         // buffer de subida con profundidad nueva
        int iaSubeN, iaLeeN;
        volatile bool iaRota, iaIniciada, iaSoltar, iaPedir = true;
        long iaRuns; double iaMs;
        // el suelo: en la imagen, un plano cumple d = a*u + b*v + c (d = cercania de la IA); {a, b, c, fiabilidad}
        volatile float[] iaPlano = new float[4];
        readonly Random iaAzar = new Random(7);
        readonly float[] iaMu = new float[4400], iaMv = new float[4400], iaMd = new float[4400];

        // busca el plano dominante de la parte de abajo (prueba tres puntos al azar muchas veces y afina con los que encajan)
        void IaSuelo(float[] d)
        {
            int n = 0;
            for (int y = (int)(IaPH * 0.52f); y < IaPH - 4; y += 5)
                for (int x = 3; x < IaPW; x += 7) { if (n >= iaMu.Length) break; iaMu[n] = (x + 0.5f) / IaPW; iaMv[n] = (y + 0.5f) / IaPH; iaMd[n] = d[y * IaPW + x]; n++; }
            const float Tol = 0.014f;
            float[] antes = iaPlano;
            float ba = 0, bb = 0, bc = 0; int mejor = 0;
            for (int it = -1; it < 160; it++)
            {
                float a, b, c;
                if (it < 0) { if (antes[3] <= 0) continue; a = antes[0]; b = antes[1]; c = antes[2]; }   // el de antes, el primero
                else
                {
                    int i = iaAzar.Next(n), j = iaAzar.Next(n), k = iaAzar.Next(n);
                    float u1 = iaMu[j] - iaMu[i], v1 = iaMv[j] - iaMv[i], d1 = iaMd[j] - iaMd[i], u2 = iaMu[k] - iaMu[i], v2 = iaMv[k] - iaMv[i], d2 = iaMd[k] - iaMd[i];
                    float det = u1 * v2 - u2 * v1; if (Math.Abs(det) < 0.01f) continue;
                    a = (d1 * v2 - d2 * v1) / det; b = (u1 * d2 - u2 * d1) / det; c = iaMd[i] - a * iaMu[i] - b * iaMv[i];
                }
                if (b < 0.18f || Math.Abs(a) > 0.6f * b) continue;   // suelo: se acerca hacia abajo y no esta muy ladeado (si no, es una pared)
                int q = 0;
                for (int m = 0; m < n; m++) if (Math.Abs(a * iaMu[m] + b * iaMv[m] + c - iaMd[m]) < Tol) q++;
                if (q > mejor) { mejor = q; ba = a; bb = b; bc = c; }
            }
            // afinar por minimos cuadrados con los que encajan
            for (int vuelta = 0; vuelta < 2 && mejor > 20; vuelta++)
            {
                double su = 0, sv = 0, sd = 0; int q = 0;
                for (int m = 0; m < n; m++) if (Math.Abs(ba * iaMu[m] + bb * iaMv[m] + bc - iaMd[m]) < Tol) { su += iaMu[m]; sv += iaMv[m]; sd += iaMd[m]; q++; }
                if (q < 20) break;
                su /= q; sv /= q; sd /= q;
                double uu = 0, uv = 0, vv = 0, ud = 0, vd = 0;
                for (int m = 0; m < n; m++)
                    if (Math.Abs(ba * iaMu[m] + bb * iaMv[m] + bc - iaMd[m]) < Tol)
                    { double x = iaMu[m] - su, y = iaMv[m] - sv, z = iaMd[m] - sd; uu += x * x; uv += x * y; vv += y * y; ud += x * z; vd += y * z; }
                double det = uu * vv - uv * uv; if (det < 1e-9) break;
                ba = (float)((ud * vv - vd * uv) / det); bb = (float)((vd * uu - ud * uv) / det); bc = (float)(sd - ba * su - bb * sv); mejor = q;
            }
            float parte = n > 0 ? (float)mejor / n : 0, fia = bb < 0.15f ? 0 : Math.Max(0, Math.Min(1, (parte - 0.14f) / 0.2f));
            // vista desde arriba (el horizonte cae fuera por arriba): alli un reflejo en pantalla no tiene sentido
            if (fia > 0) { float h = Math.Max(0, Math.Min(1, (-(bc + 0.5f * ba) / bb - 0.03f) / 0.17f)); fia *= h * h * (3 - 2 * h); }
            float[] nuevo = new float[4];
            if (mejor > 20 && bb >= 0.15f)
            {
                float k = antes[3] <= 0.01f ? 1f : 0.12f;
                nuevo[0] = antes[0] + (ba - antes[0]) * k; nuevo[1] = antes[1] + (bb - antes[1]) * k; nuevo[2] = antes[2] + (bc - antes[2]) * k;
            }
            else { nuevo[0] = antes[0]; nuevo[1] = antes[1]; nuevo[2] = antes[2]; }
            nuevo[3] = antes[3] + (fia - antes[3]) * 0.2f;
            iaPlano = nuevo;
        }

        string IaDir { get { return s.RtIaDir.Length > 0 ? s.RtIaDir : Path.GetFullPath(Path.Combine(Program.Dir, @"..\ia")); } }

        // ---- el hilo de la IA
        void IaHiloBucle()
        {
            try
            {
                string d = IaDir;
                if (!File.Exists(Path.Combine(d, "CeProf.dll")) || !File.Exists(Path.Combine(d, "profundidad.onnx"))) { IaFalla("faltan los ficheros de la IA en " + d); return; }
                // las dos DLL de la IA, las nuestras y por su ruta: Windows trae otras mas viejas en System32
                foreach (string n1 in new string[] { "DirectML.dll", "onnxruntime.dll" })
                    if (File.Exists(Path.Combine(d, n1))) CeProfApi.LoadLibraryExW(Path.Combine(d, n1), IntPtr.Zero, 8);
                if (CeProfApi.LoadLibraryExW(Path.Combine(d, "CeProf.dll"), IntPtr.Zero, 8) == IntPtr.Zero) { IaFalla("no se pudo cargar CeProf.dll (" + Marshal.GetLastWin32Error() + ")"); return; }
                int bien;
                float[] ent = new float[3 * IaPW * IaPH], sal = new float[IaPW * IaPH];
                float[] m = { 0.485f, 0.456f, 0.406f }, dv = { 0.229f, 0.224f, 0.225f };
                float mn = 0, mx = 0;
                while (!Program.Quit)
                {
                    // (1.3.13, memoria) en espera se suelta la sesion de la IA (cientos de MB de la grafica) y se rehace al volver
                    if (iaSoltar)
                    {
                        iaSoltar = false;
                        if (iaIniciada) { iaIniciada = false; lock (CalculoTurno) CeProfApi.PROF_Close(); Log.Write("Enhanced RT con IA: soltada (en espera)"); }
                    }
                    if (iaPedir && !iaIniciada && !inStandby)
                    {
                        long t = Clock.Now;
                        lock (CalculoTurno) bien = CeProfApi.PROF_Init(Path.Combine(d, "profundidad.onnx"), gpu != null && gpu.Found ? gpu.Luid : 0, IaPW, IaPH);
                        if (bien == 0) { IaFalla(Marshal.PtrToStringAnsi(CeProfApi.PROF_LastError())); return; }
                        Log.Write(string.Format(IC, "Enhanced RT con IA: lista en {0:0} ms ({1}x{2}, DirectML)", Clock.SinceMs(t), IaPW, IaPH));
                        iaParaIa = -1; iaPedir = false; iaIniciada = true;
                    }
                    if (!iaTrabajo.WaitOne(200) || !iaIniciada) continue;
                    int b = iaParaIa; if (b < 0) continue;
                    ulong v = (ulong)Interlocked.Read(ref iaParaIaV);
                    if (iaValla.GetCompletedValue() < v) { iaValla.SetEventOnCompletion(v, iaVallaEv.SafeWaitHandle.DangerousGetHandle()); if (!FenceReached(iaVallaEv, iaValla, v, 500)) { iaParaIa = -1; continue; } }
                    long t0 = Clock.Now;
                    byte* p = (byte*)iaLeePtr[b];
                    int n = IaPW * IaPH;
                    for (int y = 0; y < IaPH; y++)
                    {
                        byte* f = p + (long)y * IaPitch;
                        for (int x = 0; x < IaPW; x++)
                        {
                            int i = y * IaPW + x;
                            ent[i] = (f[4 * x] / 255f - m[0]) / dv[0]; ent[n + i] = (f[4 * x + 1] / 255f - m[1]) / dv[1]; ent[2 * n + i] = (f[4 * x + 2] / 255f - m[2]) / dv[2];
                        }
                    }
                    iaParaIa = -1;
                    // justo despues de que VFG acabe lo suyo: el hueco hasta la imagen siguiente
                    if (s.VfgMult > 0 && !fmBroken) { CalculoHueco.Reset(); CalculoHueco.WaitOne(45); }
                    lock (CalculoTurno) bien = CeProfApi.PROF_Run(ent, sal);
                    if (bien == 0) { IaFalla(Marshal.PtrToStringAnsi(CeProfApi.PROF_LastError())); return; }
                    float a = float.MaxValue, z = float.MinValue;
                    for (int i = 0; i < n; i++) { float q = sal[i]; if (q < a) a = q; if (q > z) z = q; }
                    // el rango, suavizado: cada imagen con el suyo la profundidad "respiraba"
                    if (iaRuns == 0) { mn = a; mx = z; } else { mn += (a - mn) * 0.15f; mx += (z - mx) * 0.15f; }
                    float k = 1f / Math.Max(1e-3f, mx - mn);
                    for (int i = 0; i < n; i++) sal[i] = Math.Max(0f, Math.Min(1f, (sal[i] - mn) * k));
                    IaSuelo(sal);
                    int u = iaSubeN = (iaSubeN + 1) % IaBufs;
                    byte* o = (byte*)iaSubePtr[u];
                    for (int y = 0; y < IaPH; y++)
                    {
                        float* f = (float*)(o + (long)y * IaPitch);
                        for (int x = 0; x < IaPW; x++) f[x] = sal[y * IaPW + x];
                    }
                    iaListo = u;
                    iaMs += Clock.SinceMs(t0); iaRuns++;
                    if (iaRuns % 300 == 0 || iaRuns == 60) { float[] pl = iaPlano; Log.Write(string.Format(IC, "Enhanced RT con IA: {0:0.0} ms por profundidad ({1} hechas, {2} imagenes); suelo {3:0.00} {4:0.00} {5:0.00} fiabilidad {6:0.00}", iaMs / (iaRuns == 60 ? 60 : iaRuns % 300 == 0 && iaRuns == 300 ? 240 : 300), iaRuns, iaFrames, pl[0], pl[1], pl[2], pl[3])); iaMs = 0; }
                }
            }
            catch (Exception ex) { IaFalla(ex.Message); }
        }
        void IaFalla(string por) { iaRota = true; Log.Write("Enhanced RT con IA: no va (" + por + "): sin ella"); }

        // (RenderFrame, tras mandar la lista del motor) la copia reducida de esta imagen, ya enviada: a la IA cuando la grafica la termine
        void IaTrasEnviar()
        {
            int b = iaPendiente; if (b < 0) return;
            iaPendiente = -1;
            queue.Signal(iaValla, ++iaVallaV);
            Interlocked.Exchange(ref iaParaIaV, (long)iaVallaV);
            iaParaIa = b; iaTrabajo.Set();
        }

        void IaA(ID3D12Resource r, D3D12_RESOURCE_STATES a)
        {
            D3D12_RESOURCE_STATES de = iaEstado[r];
            if (de != a) { Barrier(r, de, a); iaEstado[r] = a; }
        }
        void IaLee(ID3D12Resource r) { IaA(r, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE); }
        void IaEscribe(ID3D12Resource r) { IaA(r, D3D12_RESOURCE_STATES.UNORDERED_ACCESS); }
        ID3D12Resource IaTex(DXGI_FORMAT f, int w, int h, string n)
        {
            ID3D12Resource r = Tex(f, w, h, true, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, "RT con IA: " + n);
            iaEstado[r] = D3D12_RESOURCE_STATES.UNORDERED_ACCESS; return r;
        }

        // (EnterStandby) el motor se queda en espera: fuera las texturas y la sesion de la IA
        void IaEnEspera()
        {
            IaSuelta();
            iaListo = -1; iaPendiente = -1; iaEsperaDesde = 0;
            iaSoltar = true; iaTrabajo.Set();
        }

        void IaSuelta()
        {
            if (iaIn == null) return;
            foreach (ID3D12Resource r in new ID3D12Resource[] { iaColPrev, iaIn, iaRaw, iaGeo, iaColW, iaRayA, iaRayB, iaF1A, iaF1B, iaF2A, iaF2B, iaOut, iaProf[0], iaProf[1], iaHA[0], iaHA[1], iaHB[0], iaHB[1], iaObj[0], iaObj[1] }) if (r != null) Bury(r);
            iaEstado.Clear(); iaIn = null; iaHayProf = false; iaObjOk = false;
        }

        void IaCrea()
        {
            if (psoIaRed == null)
            {
                psoIaRed = Pso(CompileCs("ia_reducir", IaComun + IaReducir)); psoIaLlevar = Pso(CompileCs("ia_llevar", IaComun + IaLlevar));
                psoIaGeo = Pso(CompileCs("ia_geometria", IaComun + IaGeometria)); psoIaRayos = Pso(CompileCs("ia_rayos", IaComun + IaRayos));
                psoIaAcum = Pso(CompileCs("ia_acumular", IaComun + IaAcumular)); psoIaFiltro = Pso(CompileCs("ia_filtrar", IaComun + IaFiltrar));
                psoIaFin = Pso(CompileCs("ia_componer", IaComun + IaComponer));
            }
            if (iaValla == null)
            {
                if (s.VfgMult >= 3) { IaPW = 392; IaPH = 224; }
                object o; Guid iid = typeof(ID3D12Fence).GUID;
                Hr.Check(dev.CreateFence(0, D3D12_FENCE_FLAGS.NONE, ref iid, out o), "CreateFence (RT con IA)"); iaValla = (ID3D12Fence)o;
                iaPie8.Footprint.Format = ColorFmt; iaPie8.Footprint.Width = (uint)IaPW; iaPie8.Footprint.Height = (uint)IaPH; iaPie8.Footprint.Depth = 1; iaPie8.Footprint.RowPitch = (uint)IaPitch;
                iaPieF = iaPie8; iaPieF.Footprint.Format = DXGI_FORMAT.R32_FLOAT;
                D3D12_RANGE nada = new D3D12_RANGE();
                for (int i = 0; i < IaBufs; i++)
                {
                    iaLee[i] = MakeBuffer(D3D12_HEAP_TYPE.READBACK, (long)IaPitch * IaPH, D3D12_RESOURCE_STATES.COPY_DEST, "RT con IA: lectura " + i);
                    Hr.Check(iaLee[i].Map(0, null, out iaLeePtr[i]), "Map (RT con IA lectura)");
                    iaSube[i] = MakeBuffer(D3D12_HEAP_TYPE.UPLOAD, (long)IaPitch * IaPH, D3D12_RESOURCE_STATES.GENERIC_READ, "RT con IA: subida " + i);
                    Hr.Check(iaSube[i].Map(0, &nada, out iaSubePtr[i]), "Map (RT con IA subida)");
                }
                iaHilo = new Thread(IaHiloBucle) { IsBackground = true, Name = "RT con IA", Priority = ThreadPriority.AboveNormal };
                iaHilo.Start();
            }
            IaSuelta();
            iaJuego = 1 - iaJuego;
            iaLigero = IaLigeroQuerido; iaEscala = s.RtIaEscala;
            iaLigero = IaLigeroQuerido; iaEscala = IaEscalaQuerida;
            double tope = Math.Min(1.0, Math.Min(1920.0 / inW, 1080.0 / inH)) * iaEscala / 100.0;
            IaWW = Math.Max(320, (int)(inW * tope + 0.5)) & ~1; IaWH = Math.Max(180, (int)(inH * tope + 0.5)) & ~1;
            Log.Write("Enhanced RT con IA: al " + iaEscala + " % (" + IaWW + "x" + IaWH + ")" + (iaLigero ? ", modo ligero (menos rayos, profundidad cada 3 imagenes)" : "") + "; pedido " + s.RtIaEscala + " %");
            iaIn = IaTex(ColorFmt, IaPW, IaPH, "entrada de la IA");
            iaRaw = IaTex(DXGI_FORMAT.R32_FLOAT, IaPW, IaPH, "profundidad de la IA");
            for (int i = 0; i < 2; i++)
            {
                iaProf[i] = IaTex(DXGI_FORMAT.R32_FLOAT, IaPW, IaPH, "profundidad " + i);
                iaObj[i] = IaTex(DXGI_FORMAT.R32_FLOAT, IaPW, IaPH, "profundidad buscada " + i);
                iaHA[i] = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "historia luz " + i);
                iaHB[i] = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "historia reflejos " + i);
            }
            iaGeo = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "geometria");
            iaColW = IaTex(ColorFmt, IaWW, IaWH, "color de trabajo");
            iaRayA = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "rayos luz"); iaRayB = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "rayos reflejos");
            iaF1A = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "filtro 1 luz"); iaF1B = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "filtro 1 reflejos");
            iaF2A = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "filtro 2 luz"); iaF2B = IaTex(DXGI_FORMAT.R16G16B16A16_FLOAT, IaWW, IaWH, "filtro 2 reflejos");
            iaOut = IaTex(ColorFmt, inW, inH, "salida");
            iaColPrev = IaTex(ColorFmt, IaWW, IaWH, "color de la anterior");
            DXGI_FORMAT H = DXGI_FORMAT.R16G16B16A16_FLOAT, F = DXGI_FORMAT.R32_FLOAT, MV = DXGI_FORMAT.R16G16_FLOAT;
            SrvTex(TIa, 0, inColor, ColorFmt); UavTex(TIa, U0, iaIn, ColorFmt);
            // 1, 2: de la nueva (iaRaw) a prof[0 / 1];  3, 4: de la anterior a la otra
            for (int p = 0; p < 2; p++)
            {
                SrvTex(TIa + 1 + p, 0, iaRaw, F); SrvTex(TIa + 1 + p, 1, mvec, MV); SrvTex(TIa + 1 + p, 2, iaProf[1 - p], F); SrvTex(TIa + 1 + p, 3, iaObj[1 - p], F); UavTex(TIa + 1 + p, U0, iaProf[p], F); UavTex(TIa + 1 + p, U0 + 1, iaObj[p], F);
                SrvTex(TIa + 3 + p, 0, iaProf[1 - p], F); SrvTex(TIa + 3 + p, 1, mvec, MV); SrvTex(TIa + 3 + p, 2, iaProf[1 - p], F); SrvTex(TIa + 3 + p, 3, iaObj[1 - p], F); UavTex(TIa + 3 + p, U0, iaProf[p], F); UavTex(TIa + 3 + p, U0 + 1, iaObj[p], F);
                SrvTex(TIa + 5 + p, 0, inColor, ColorFmt); SrvTex(TIa + 5 + p, 1, iaProf[p], F); SrvTex(TIa + 5 + p, 2, iaColPrev, ColorFmt); UavTex(TIa + 5 + p, U0, iaGeo, H); UavTex(TIa + 5 + p, U0 + 1, iaColW, ColorFmt);
                SrvTex(TIa + 8 + p, 0, iaRayA, H); SrvTex(TIa + 8 + p, 1, iaRayB, H); SrvTex(TIa + 8 + p, 2, iaHA[1 - p], H); SrvTex(TIa + 8 + p, 3, iaHB[1 - p], H); SrvTex(TIa + 8 + p, 4, mvec, MV);
                UavTex(TIa + 8 + p, U0, iaHA[p], H); UavTex(TIa + 8 + p, U0 + 1, iaHB[p], H);
                SrvTex(TIa + 10 + p, 0, iaHA[p], H); SrvTex(TIa + 10 + p, 1, iaHB[p], H); SrvTex(TIa + 10 + p, 2, iaGeo, H); UavTex(TIa + 10 + p, U0, iaF1A, H); UavTex(TIa + 10 + p, U0 + 1, iaF1B, H);
            }
            SrvTex(TIa + 7, 0, iaColW, ColorFmt); SrvTex(TIa + 7, 1, iaGeo, H); UavTex(TIa + 7, U0, iaRayA, H); UavTex(TIa + 7, U0 + 1, iaRayB, H);
            SrvTex(TIa + 12, 0, iaF1A, H); SrvTex(TIa + 12, 1, iaF1B, H); SrvTex(TIa + 12, 2, iaGeo, H); UavTex(TIa + 12, U0, iaF2A, H); UavTex(TIa + 12, U0 + 1, iaF2B, H);
            SrvTex(TIa + 13, 0, inColor, ColorFmt); SrvTex(TIa + 13, 1, iaF2A, H); SrvTex(TIa + 13, 2, iaF2B, H); SrvTex(TIa + 13, 3, iaGeo, H); SrvTex(TIa + 13, 4, mvec, MV); SrvTex(TIa + 13, 5, iaColPrev, ColorFmt); SrvTex(TIa + 13, 6, iaColW, ColorFmt); UavTex(TIa + 13, U0, iaOut, ColorFmt);
            iaDeColor = inColor; iaDeMv = mvec; iaInW = inW; iaInH = inH; iaPing = 0; iaReset = true;
        }

        // (28-11, ronda 2: "manchas al moverse") lo que se mueve la camara, de la rejilla de cortes (EngineGiro.cs, hilo de la captura):
        // fraccion del ancho por captura, con un poco de memoria (en el modo 30 una captura de cada dos es repetida y mide 0). -1 = sin medida
        volatile float iaMovCap = -1;
        float iaMovS;
        void IaMovCaptura(CutGrid.Result r, int w)
        {
            if (!s.RtIa) return;
            if (r.Cut) { iaMovCap = 0; return; }
            if (!r.MOk) return;
            float m = (float)(Math.Sqrt(r.Mx * r.Mx + r.My * r.My) / Math.Max(1, w)), a = iaMovCap < 0 ? 0 : iaMovCap;
            iaMovCap = Math.Max(m, a * 0.8f);
        }
        // (cada imagen nueva) cuanto se atenua el efecto por moverse la camara: igual en toda la imagen (antes iba punto a punto con los
        // vectores y salian manchas: zonas a medio efecto que cambiaban de forma al girar), sube deprisa (~0,1 s) y baja despacio (~0,5 s)
        // para que no se note como un parpadeo. 1 + atenuacion (0..1) al sombreador de componer; 0 = sin medida (lo de antes)
        float IaMovExtra()
        {
            float m = iaMovCap;
            if (m < 0 || (s.RtIaFlags & 1) == 0) return 0f;
            float t = Math.Max(0f, Math.Min(1f, (m - 0.003f) / 0.022f)); t = t * t * (3 - 2 * t);
            iaMovS += (t - iaMovS) * (t > iaMovS ? 0.35f : 0.07f);
            return 1f + iaMovS;
        }

        void IaPasada(ID3D12PipelineState pso, int tabla, int w, int h, float extra)
        {
            uint* c = stackalloc uint[16];
            c[0] = (uint)w; c[1] = (uint)h; c[2] = (uint)inW; c[3] = (uint)inH; c[4] = (uint)iaFrames; c[5] = iaReset || frameReset ? 1u : 0u;
            c[6] = F(s.RtIaAo); c[7] = F(s.RtIaGi); c[8] = F(s.RtIaRefl); c[9] = (uint)(s.RtIaVer & 15) | ((uint)s.RtIaFlags << 4); c[10] = F(extra);
            float[] pl = iaPlano; c[11] = F(pl[3]); c[12] = F(pl[0]); c[13] = F(pl[1]); c[14] = F(pl[2]); c[15] = F(iaLigero ? 1f : 0f);
            BindCompute(pso, tabla, c, 16);
            list.Dispatch(Groups(w, 8), Groups(h, 8), 1);
        }

        // (RenderFrame, en la lista del motor, donde Enhanced RT)
        bool iaDicho;
        // el turno de calculo compartido con VFG (EngineFgVfgPres.cs): nunca los dos a la vez en la grafica
        readonly object CalculoTurno = new object();
        readonly AutoResetEvent CalculoHueco = new AutoResetEvent(false);
        long iaEsperaDesde;
        void RecordRtIa(bool newFrame)
        {
            if (s.RtIa && iaRota && !iaDicho) { iaDicho = true; if (s.TextosAviso) osd.Show("Enhanced RT avanzado no puede arrancar en este equipo (elige otro nivel)", 6000, null); }
            if (!s.RtIa || iaRota) { if (iaIn != null && newFrame) IaSuelta(); return; }
            if (!newFrame || inColor == null || mvec == null || noSignalScreen) return;
            // con VFG, primero ella: arrancando las dos a la vez, VFG se caia (NvVFX_Run) y se llevaba CUDA por delante (visto 3 veces, 27-11)
            if (iaValla == null && s.VfgMult > 0 && !fmBroken)
            {
                if (iaEsperaDesde == 0) iaEsperaDesde = Clock.Now;
                if (!(vgState == 1 && vgTrabajosTotal >= 150) && Clock.SinceMs(iaEsperaDesde) < 15000) return;
            }
            try
            {
                IaMiraModo(); IaMiraVfg();
                if (iaIn == null || iaLigero != IaLigeroQuerido || iaEscala != IaEscalaQuerida || iaInW != inW || iaInH != inH || !ReferenceEquals(iaDeColor, inColor) || !ReferenceEquals(iaDeMv, mvec)) IaCrea();
                if (!iaIniciada) { iaPedir = true; return; }   // (la IA cargando: sin efecto todavia)
                iaFrames++;
                // 1) la copia reducida de esta imagen para la IA (si la anterior ya la cogio)
                int cada = s.RtIaCada > 0 ? s.RtIaCada : iaLigero || s.VfgMult >= 3 ? 3 : 1;   // entre medias, la profundidad se lleva con los vectores (con VFG x3 / x4 siempre 3: cada imagen, VFG volvia a caerse)
                if (iaParaIa < 0 && iaPendiente < 0 && (!iaHayProf || iaFrames % cada == 0))
                {
                    int b = iaLeeN = (iaLeeN + 1) % IaBufs;
                    IaEscribe(iaIn); IaPasada(psoIaRed, TIa, IaPW, IaPH, 0);
                    IaA(iaIn, D3D12_RESOURCE_STATES.COPY_SOURCE);
                    D3D12_TEXTURE_COPY_LOCATION d = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(iaLee[b], iaPie8), o = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(iaIn, 0);
                    list.CopyTextureRegion(ref d, 0, 0, 0, ref o, null);
                    iaPendiente = b;
                }
                // 2) la profundidad de ahora: la nueva de la IA (de la imagen anterior) o la que habia, llevada a su sitio con los vectores
                int nueva = Interlocked.Exchange(ref iaListo, -1);
                if (nueva >= 0)
                {
                    IaA(iaRaw, D3D12_RESOURCE_STATES.COPY_DEST);
                    D3D12_TEXTURE_COPY_LOCATION d = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(iaRaw, 0), o = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(iaSube[nueva], iaPieF);
                    list.CopyTextureRegion(ref d, 0, 0, 0, ref o, null);
                }
                else if (!iaHayProf) return;
                int p = iaPing;
                bool habia = iaHayProf;
                if (nueva >= 0) { IaLee(iaRaw); IaLee(iaProf[1 - p]); } else IaLee(iaProf[1 - p]);
                IaEscribe(iaProf[p]);
                // Extra, por bits: 1 la nueva se mezcla con la de antes, 2 repartida entre imagenes (rtia_arreglos 256, solo si la IA no va en cada una), 4 hay nueva
                bool rampa = (s.RtIaFlags & 256) != 0 && cada > 1 && (nueva >= 0 || iaObjOk);
                if (rampa) { IaLee(iaObj[1 - p]); IaEscribe(iaObj[p]); }
                int ex = (nueva >= 0 && habia && !iaReset && !frameReset && (!rampa || iaObjOk) ? 1 : 0) | (rampa ? 2 : 0) | (nueva >= 0 ? 4 : 0);
                IaPasada(psoIaLlevar, TIa + (nueva >= 0 ? 1 : 3) + p, IaPW, IaPH, ex);   // (la nueva, mezclada con la de antes)
                IaLee(iaProf[p]); iaHayProf = true; iaObjOk = rampa;
                // 3) geometria, rayos, acumulacion, filtro y composicion
                float mov = IaMovExtra();
                if (s.BenchSecs > 0 && s.RtIaVer == 9 && iaFrames % 60 == 0) Log.Write("RTIA prueba: mov=" + mov.ToString("0.000") + " cap=" + iaMovCap.ToString("0.0000"));
                IaLee(iaColPrev);
                IaEscribe(iaGeo); IaEscribe(iaColW); IaPasada(psoIaGeo, TIa + 5 + p, IaWW, IaWH, mov);
                IaLee(iaGeo); IaLee(iaColW);
                IaEscribe(iaRayA); IaEscribe(iaRayB); IaPasada(psoIaRayos, TIa + 7, IaWW, IaWH, 0);
                IaLee(iaRayA); IaLee(iaRayB); IaLee(iaHA[1 - p]); IaLee(iaHB[1 - p]);
                IaEscribe(iaHA[p]); IaEscribe(iaHB[p]); IaPasada(psoIaAcum, TIa + 8 + p, IaWW, IaWH, 0);
                IaLee(iaHA[p]); IaLee(iaHB[p]);
                IaEscribe(iaF1A); IaEscribe(iaF1B); IaPasada(psoIaFiltro, TIa + 10 + p, IaWW, IaWH, IaWW > 1280 ? 2 : 1);   // el filtro, en puntos: el doble de ancho a mas resolucion
                IaLee(iaF1A); IaLee(iaF1B);
                IaEscribe(iaF2A); IaEscribe(iaF2B); IaPasada(psoIaFiltro, TIa + 12, IaWW, IaWH, IaWW > 1280 ? 6 : 3);
                IaLee(iaF2A); IaLee(iaF2B);
                IaLee(iaColPrev); IaLee(iaColW);
                IaEscribe(iaOut); IaPasada(psoIaFin, TIa + 13, inW, inH, mov);
                IaA(iaColW, D3D12_RESOURCE_STATES.COPY_SOURCE); IaA(iaColPrev, D3D12_RESOURCE_STATES.COPY_DEST);
                list.CopyResource(iaColPrev, iaColW);
                IaA(iaOut, D3D12_RESOURCE_STATES.COPY_SOURCE);
                Barrier(inColor, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.COPY_DEST);
                list.CopyResource(inColor, iaOut);
                Barrier(inColor, D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                iaPing = 1 - p; iaReset = false;
            }
            catch (Exception ex) { IaFalla(ex.Message); }
        }

        const string IaComun = @"
cbuffer C : register(b0) { uint W, H, IW, IH; uint Frame, Reset; float KAo, KGi, KRefl; uint Ver; float Extra; float Fia; float4 Plano; };
SamplerState Lin : register(s0);
static const float3 LW = float3(0.299, 0.587, 0.114);
// camara supuesta: focal 0,9 anchos. La IA da cercania (1 = cerca): distancia = 1 / (d + 0,08)
float Dist(float d) { return 1.0 / (d + 0.08); }
float3 Pos(float2 px, float z) { return float3((px - float2(W, H) * 0.5) * z / (0.9 * W), z); }
float2 Pant(float3 q) { return q.xy * (0.9 * W) / q.z + float2(W, H) * 0.5; }
";

        const string IaReducir = @"
Texture2D<float4> In : register(t0);
RWTexture2D<unorm float4> Out : register(u0);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 uv = (id.xy + 0.5) / float2(W, H), q = 0.25 / float2(W, H);
    Out[id.xy] = 0.25 * (In.SampleLevel(Lin, uv - q, 0) + In.SampleLevel(Lin, uv + q, 0) + In.SampleLevel(Lin, uv + float2(q.x, -q.y), 0) + In.SampleLevel(Lin, uv + float2(-q.x, q.y), 0));
}
";

        const string IaLlevar = @"
Texture2D<float> D : register(t0);
Texture2D<float2> Mv : register(t1);
Texture2D<float> Ant : register(t2);
Texture2D<float> ObjAnt : register(t3);
RWTexture2D<float> Out : register(u0);
RWTexture2D<float> Obj : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 uv = (id.xy + 0.5) / float2(W, H);
    // puntos de la captura, de ahora a la anterior; la media de los vectores de alrededor: con el de un solo punto la profundidad salia con grano
    float2 v = 0, p = uv * float2(IW, IH);
    [unroll] for (int j = -1; j <= 1; j++) [unroll] for (int i = -1; i <= 1; i++) v += Mv.Load(int3(clamp(int2(p + float2(i, j) * 7.0), int2(0, 0), int2(IW - 1, IH - 1)), 0));
    v /= 9.0;
    float2 u = uv + v / float2(IW, IH);
    if (any(u < 0) || any(u > 1)) u = uv;
    float d = D.SampleLevel(Lin, u, 0);
    // la profundidad nueva, mezclada con la anterior donde coinciden: cada calculo de la IA sale algo distinto y la sombra parpadeaba
    // (28-11, rtia_arreglos 64) mas memoria: cada profundidad nueva de la IA (cada 3 imagenes en el modo ligero) movia las manchas de golpe
    uint e = (uint)(Extra + 0.5);
    if ((e & 2) != 0)
    {
        // (ronda 3, rtia_arreglos 256) la buscada (la ultima de la IA, llevada) y la que se usa, que se le acerca un poco en cada imagen;
        // deprisa solo donde son muy distintas (algo que aparece)
        float pr = (e & 4) != 0 ? Ant.SampleLevel(Lin, u, 0) : d, o = d;
        if ((e & 4) == 0) o = ObjAnt.SampleLevel(Lin, u, 0);
        else if ((e & 1) != 0) { float oa = ObjAnt.SampleLevel(Lin, u, 0); o = lerp(d, oa, 0.5 * (1.0 - smoothstep(0.025, 0.09, abs(d - oa)))); }
        if ((e & 5) == 4) pr = o;
        Obj[id.xy] = o;
        Out[id.xy] = lerp(pr, o, lerp(0.35, 0.85, smoothstep(0.1, 0.25, abs(o - pr))));
        return;
    }
    if ((e & 1) != 0) { float a = Ant.SampleLevel(Lin, u, 0); bool mas = (Ver & 1024) != 0; d = lerp(d, a, (mas ? 0.8 : 0.6) * (1.0 - smoothstep(0.025, mas ? 0.12 : 0.09, abs(d - a)))); }
    Out[id.xy] = d;
}
";

        const string IaGeometria = @"
Texture2D<float4> In : register(t0);
Texture2D<float> D : register(t1);
Texture2D<float4> Prev : register(t2);
RWTexture2D<float4> Geo : register(u0);
RWTexture2D<unorm float4> Col : register(u1);
float Z(float2 px)
{
    float2 u = px / float2(W, H), t = 1.0 / float2(518, 294);
    float d = 0.4 * D.SampleLevel(Lin, u, 0) + 0.15 * (D.SampleLevel(Lin, u + float2(t.x, 0), 0) + D.SampleLevel(Lin, u - float2(t.x, 0), 0) + D.SampleLevel(Lin, u + float2(0, t.y), 0) + D.SampleLevel(Lin, u - float2(0, t.y), 0));
    return Dist(d);
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 c = id.xy + 0.5, uv = c / float2(W, H), q = 0.25 / float2(W, H);
    float4 col = 0.25 * (In.SampleLevel(Lin, uv - q, 0) + In.SampleLevel(Lin, uv + q, 0) + In.SampleLevel(Lin, uv + float2(q.x, -q.y), 0) + In.SampleLevel(Lin, uv + float2(-q.x, q.y), 0));
    // los marcadores de colores puros (barras, letras) no dan luz rebotada ni se reflejan
    float mx = max(col.r, max(col.g, col.b)), mn = min(col.r, min(col.g, col.b));
    float hud = smoothstep(0.75, 0.92, (mx - mn) / max(mx, 0.05)) * smoothstep(0.55, 0.8, mx);
    // letras e iconos: trazos claros con mucho contraste a pocos puntos
    float lo = 1.0, hi = 0.0;
    [unroll] for (int k = 0; k < 8; k++)
    {
        float ang = k * 0.785398;
        float v = dot(In.SampleLevel(Lin, uv + float2(cos(ang), sin(ang)) * 4.0 / float2(IW, IH), 0).rgb, LW); lo = min(lo, v); hi = max(hi, v);
    }
    hud = max(hud, smoothstep(0.25, 0.45, hi - lo) * smoothstep(0.35, 0.6, hi));
    if ((Ver & 8192) != 0)
    {
        // (ronda 3, rtia_arreglos 512) lo que no cambia en su sitio de la pantalla mientras la camara se mueve (minimapa, marcadores, el arma
        // en primera persona, el coche propio) no es del mundo o su profundidad no es de fiar: va subiendo mientras siga quieto y cae en cuanto
        // cambia. Se guarda en el alfa (1 - eso) y lo usan los rayos (no da luz) y la composicion (sin efecto). Sin camara en marcha, se queda
        // como estaba. El color ya no se oscurece aqui (se compara con el de la anterior)
        float4 pv = Prev.Load(int3(id.xy, 0));
        float est = Reset != 0 ? 0.0 : 1.0 - pv.a, mov = saturate(Extra - 1.0);
        if (mov > 0.25)
        {
            float dl = abs(dot(col.rgb - pv.rgb, LW));
            if (dl < 0.015 && hi - lo > 0.05) est += 0.06 * mov;
            else est -= dl > 0.04 ? 0.3 : 0.08;
        }
        else if (abs(dot(col.rgb - pv.rgb, LW)) > 0.04) est -= 0.3;
        est = saturate(est);
        col.a = 1.0 - max(hud, est);
    }
    else
    {
        col.rgb *= 1.0 - hud;
        col.a = 1.0 - hud;
    }
    Col[id.xy] = col;
    float z = Z(c);
    const float s = 7.0;
    float xa = Z(c - float2(s, 0)), xb = Z(c + float2(s, 0)), ya = Z(c - float2(0, s)), yb = Z(c + float2(0, s));
    // de cada lado, el que menos salta: en los bordes la normal no mezcla dos cosas
    float3 P = Pos(c, z);
    float3 dx = abs(xa - z) < abs(xb - z) ? P - Pos(c - float2(s, 0), xa) : Pos(c + float2(s, 0), xb) - P;
    float3 dy = abs(ya - z) < abs(yb - z) ? P - Pos(c - float2(0, s), ya) : Pos(c + float2(0, s), yb) - P;
    float3 N = normalize(cross(dy, dx) + float3(0, 0, -1e-6));
    if (dot(N, P) > 0) N = -N;
    Geo[id.xy] = float4(N, z);
}
";

        const string IaRayos = @"
Texture2D<float4> Col : register(t0);
Texture2D<float4> Geo : register(t1);
RWTexture2D<float4> Luz : register(u0);
RWTexture2D<float4> Ref : register(u1);
float Ruido(float2 p, float k) { return frac(52.9829189 * frac(dot(p + k * 5.588238, float2(0.06711056, 0.00583715)))); }
// la imagen ya viene comprimida en brillo: se deshace (las luces vuelven a valer mucho) para que den luz de verdad
float3 Hdr(float3 c) { float3 l = c * c; return l / (1.0 - 0.75 * saturate(dot(l, LW))); }
// avanza por el rayo; devuelve la distancia a la que toca algo (o -1) y el punto de pantalla
float Marcha(float3 P, float3 dir, float largo, int pasos, float azar, float zo, out float2 donde)
{
    float antes = 0;
    donde = 0;
    for (int k = 0; k < pasos; k++)
    {
        float u = (k + 0.3 + 0.7 * azar) / pasos, t = largo * u * u;
        float3 Q = P + dir * t;
        if (Q.z <= 0.05) break;
        float2 s = Pant(Q);
        if (any(s < 0) || any(s >= float2(W, H))) break;
        float z = Geo.Load(int3(int2(s), 0)).w, dz = Q.z - z;
        if (dz > zo * 0.004 && dz < zo * 0.07 + abs(dir.z) * (t - antes))
        {
            float lo = antes, hi = t;
            for (int m = 0; m < 3; m++) { float md = 0.5 * (lo + hi); float3 M = P + dir * md; if (M.z > Geo.Load(int3(int2(Pant(M)), 0)).w) hi = md; else lo = md; }
            donde = Pant(P + dir * hi);
            return hi;
        }
        antes = t;
    }
    return -1;
}
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 c = id.xy + 0.5;
    float4 g = Geo[id.xy];
    float3 N = g.xyz, P = Pos(c, g.w) + N * (g.w * 0.006);
    if (g.w > 7.0) { Luz[id.xy] = float4(0, 0, 0, 1); Ref[id.xy] = 0; return; }   // cielo / muy lejos
    // (28-11) rtia_arreglos 4: el azar de los rayos quieto (el mismo patron en cada imagen; el filtro lo alisa): cambiandolo en cada imagen
    // la sombra y la luz rebotada hervian a manchas, sobre todo al moverse (la acumulacion apenas guarda historia en movimiento)
    float f = (Ver & 64) != 0 ? 0 : Frame % 32;
    float3 T = normalize(abs(N.y) < 0.9 ? cross(N, float3(0, 1, 0)) : cross(N, float3(1, 0, 0))), B = cross(N, T);
    float ocl = 0; float3 gi = 0;
    int RAYOS = Plano.w > 0.5 ? 4 : 6, PASOS_LUZ = Plano.w > 0.5 ? 16 : 22;
    // (28-11, rtia_arreglos 16) sombra de contacto de verdad: con radio = 0,55 de la distancia y rayos de 1,6 la sombra cubria coches
    // enteros y trozos de calle, y como sale de la profundidad estimada (que cambia de una imagen a otra) eran manchas oscuras que
    // cambiaban de forma al moverse. Mas corto: solo los rincones y lo que toca
    bool corto = (Ver & 256) != 0;
    float giro = Ruido(c, f), r0 = Ruido(c.yx + 17.0, f), radio = g.w * (corto ? 0.22 : 0.55);
    for (int i = 0; i < RAYOS; i++)
    {
        float u = frac((i + r0) / RAYOS), a = 6.2831853 * frac(giro + i * 0.618034);
        float3 dir = T * (sqrt(u) * cos(a)) + B * (sqrt(u) * sin(a)) + N * sqrt(max(0.0, 1.0 - u));
        float2 s;
        float t = Marcha(P, dir, g.w * (corto ? 0.7 : 1.6), PASOS_LUZ, Ruido(c + i * 7.0, f + 11), g.w, s);
        if (t >= 0)
        {
            float x = saturate(t / radio);
            ocl += 1.0 - x * x;
            float4 h = Geo.Load(int3(int2(s), 0));
            // (ronda 3) con rtia_arreglos 1024 lo claro no se infla tanto (la carroceria blanca daba un brillo blanco al lado del coche) y lo
            // marcado en el alfa (marcadores, lo quieto en pantalla) no da luz
            float4 cs = Col.Load(int3(int2(s), 0));
            if ((Ver & 16384) != 0) { float3 l2 = cs.rgb * cs.rgb; gi += l2 / (1.0 - 0.5 * saturate(dot(l2, LW))) * cs.a * saturate(0.65 - dot(h.xyz, dir)) * step(h.w, 7.0); }
            else if (h.w < 7.0) gi += Hdr(cs.rgb * ((Ver & 8192) != 0 ? cs.a : 1.0)) * saturate(0.65 - dot(h.xyz, dir));
        }
    }
    Luz[id.xy] = float4(min(gi / RAYOS, 4.0), saturate(1.0 - ocl / RAYOS));
    // reflejos: solo en el suelo (lo que encaja en el plano encontrado), como un espejo plano de verdad: asi no se pintan sobre nada que
    // sobresalga y no salen manchas. El rayo se sigue por la pantalla, paso a paso en puntos.
    float4 rf = 0;
    float2 uv = c / float2(W, H);
    float dp = dot(float3(uv, 1), Plano.xyz), d = 1.0 / g.w - 0.08;
    float suelo = Fia * (1.0 - smoothstep(0.016, 0.045, abs(d - dp))) * smoothstep(0.05, 0.12, dp) * smoothstep(0.3, 0.6, -N.y);
    // (28-11, ronda 2) solo en lo LISO: en hierba, tierra o asfalto con grano el reflejo salia como una mancha borrosa de lo que hay
    // encima (Ciri y el lobo en Witcher 3, las columnas en GTA V). El grano: la variacion del brillo alrededor, relativa a su brillo
    float lm = 0, lq = 0;
    [unroll] for (int jj = -2; jj <= 2; jj++) [unroll] for (int ii = -2; ii <= 2; ii++)
    {
        float lv = dot(Col.Load(int3(clamp(int2(id.xy) + int2(ii, jj) * 2, int2(0, 0), int2(W - 1, H - 1)), 0)).rgb, LW);
        lm += lv; lq += lv * lv;
    }
    lm /= 25.0;
    float grano = sqrt(max(lq / 25.0 - lm * lm, 0.0)) / (lm + 0.04);
    if ((Ver & 128) != 0) suelo *= 1.0 - smoothstep(0.05, 0.14, grano);   // (rtia_arreglos 8)
    if (suelo > 0.02 && KRefl > 0)
    {
        float3 n = -normalize(float3(0.9 * Plano.x, 0.9 * W / H * Plano.y, 0.5 * Plano.x + 0.5 * Plano.y + Plano.z + 0.08));
        float zp = 1.0 / (dp + 0.08);
        float3 P0 = Pos(c, zp), V = normalize(P0), R = reflect(V, n);
        float largo = zp * 5.0;
        if (R.z < 0) largo = min(largo, (zp - 0.15) / -R.z);
        float3 P1 = P0 + R * max(largo, 0.01);
        float2 s1 = Pant(P1);
        float i0 = 1.0 / zp, i1 = 1.0 / P1.z;
        // el trozo de la linea que cae dentro de la pantalla
        float2 m = s1 - c;
        float fin = 1.0;
        if (m.x > 0) fin = min(fin, (W - 1 - c.x) / m.x); else if (m.x < 0) fin = min(fin, -c.x / m.x);
        if (m.y > 0) fin = min(fin, (H - 1 - c.y) / m.y); else if (m.y < 0) fin = min(fin, -c.y / m.y);
        int PASOS = Plano.w > 0.5 ? 56 : 80;
        float antes = 0, zAntes = zp;
        for (int k = 0; k < PASOS; k++)
        {
            float q = (k + 0.7) / PASOS, t = fin * (0.4 * q + 0.6 * q * q);
            float2 s = c + m * t;
            if (length(s - c) < 3.0) continue;
            float rz = 1.0 / lerp(i0, i1, t);
            float z = Geo.Load(int3(int2(s), 0)).w, dz = rz - z;
            if (dz > z * 0.006 && z < 7.0)
            {
                if (dz < z * 0.05 + abs(rz - zAntes) * 1.2)
                {
                    float lo = antes, hi = t;
                    for (int j = 0; j < 5; j++) { float md = 0.5 * (lo + hi); if (1.0 / lerp(i0, i1, md) > Geo.Load(int3(int2(c + m * md), 0)).w) hi = md; else lo = md; }
                    s = c + m * hi;
                    float zs = Geo.Load(int3(int2(s), 0)).w;
                    float2 su = s / float2(W, H);
                    // tiene que ser algo que sobresale del suelo, no el propio suelo
                    float sobre = smoothstep(0.008, 0.03, abs((1.0 / zs - 0.08) - dot(float3(su, 1), Plano.xyz)));
                    float2 e = min(s, float2(W, H) - s) / (0.07 * W);
                    float cosv = saturate(abs(dot(V, n)));
                    float fres = 0.10 + 0.90 * pow(1.0 - cosv, 2.5);
                    float a = suelo * sobre * fres * saturate(min(e.x, e.y + 0.4)) * (1.0 - smoothstep(0.7, 1.0, q));
                    // las zonas donde suelen ir los marcadores no se reflejan (abajo, esquinas de abajo y el borde de arriba)
                    a *= (1.0 - smoothstep(0.74, 0.82, su.y)) * smoothstep(0.07, 0.15, su.y) * (1.0 - smoothstep(0.62, 0.70, su.y) * (1.0 - smoothstep(0.20, 0.28, min(su.x, 1.0 - su.x))));
                    // en los bordes de las cosas el punto tocado salta de una imagen a otra: alli, sin reflejo
                    float2 tz = 4.0 / float2(W, H);
                    float j1 = abs(Geo.SampleLevel(Lin, su + float2(tz.x, 0), 0).w - zs), j2 = abs(Geo.SampleLevel(Lin, su - float2(tz.x, 0), 0).w - zs), j3 = abs(Geo.SampleLevel(Lin, su - float2(0, tz.y), 0).w - zs);
                    a *= 1.0 - smoothstep(0.08, 0.25, max(j1, max(j2, j3)) / max(zs, 0.1));
                    // un reflejo de suelo es borroso, mas cuanto mas lejos, y estirado hacia abajo; lo que sea marcador no cuenta
                    float2 ab = (2.0 + 16.0 * q) * W / 960.0 / float2(W, H);
                    float3 cr = 0; float pr = 0;
                    [unroll] for (int j = -1; j <= 1; j++) [unroll] for (int i = -1; i <= 1; i++)
                    {
                        float4 m4 = Col.SampleLevel(Lin, su + float2(i * 0.7, j * 1.6) * ab, 0);
                        float wk = (i == 0 ? 2.0 : 1.0) * (j == 0 ? 2.0 : 1.0) * smoothstep(0.5, 0.95, m4.a) + 0.001;
                        cr += Hdr(m4.rgb) * wk; pr += wk;
                    }
                    a *= smoothstep(1.0, 8.0, pr);
                    rf = float4(min(cr / pr, 2.5), a);
                    break;
                }
                // pasa por detras de algo: sigue
            }
            antes = t; zAntes = rz;
        }
    }
    Ref[id.xy] = float4(min(rf.rgb, 6.0) * rf.a, rf.a);
}
";

        const string IaAcumular = @"
Texture2D<float4> A : register(t0);
Texture2D<float4> B : register(t1);
Texture2D<float4> HA : register(t2);
Texture2D<float4> HB : register(t3);
Texture2D<float2> Mv : register(t4);
RWTexture2D<float4> OA : register(u0);
RWTexture2D<float4> OB : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 uv = (id.xy + 0.5) / float2(W, H);
    float2 v = Mv.Load(int3(int2(uv * float2(IW, IH)), 0));
    float2 u = uv + v / float2(IW, IH);
    float4 a = A[id.xy], b = B[id.xy];
    if (Reset == 0 && all(u > 0) && all(u < 1))
    {
        float4 ma = 0, qa = 0, mb = 0, qb = 0;
        [unroll] for (int j = -2; j <= 2; j++) [unroll] for (int i = -2; i <= 2; i++)
        {
            int2 p = clamp(int2(id.xy) + int2(i, j), int2(0, 0), int2(W - 1, H - 1));
            float4 x = A[p], y = B[p]; ma += x; qa += x * x; mb += y; qb += y * y;
        }
        ma /= 25; mb /= 25;
        float4 sa = sqrt(max(qa / 25 - ma * ma, 0)), sb = sqrt(max(qb / 25 - mb * mb, 0));
        float4 ha = clamp(HA.SampleLevel(Lin, u, 0), ma - sa * 1.0 - 0.01, ma + sa * 1.0 + 0.01);   // la historia, ceñida a lo de ahora: menos rastro
        float4 hb = clamp(HB.SampleLevel(Lin, u, 0), mb - sb * 1.0 - 0.01, mb + sb * 1.0 + 0.01);
        float k = lerp(0.14, 0.6, saturate(length(v) / 32.0));
        a = lerp(ha, a, k); b = lerp(hb, b, lerp(0.10, 0.4, saturate(length(v) / 32.0)));
    }
    OA[id.xy] = a; OB[id.xy] = b;
}
";

        const string IaFiltrar = @"
Texture2D<float4> A : register(t0);
Texture2D<float4> B : register(t1);
Texture2D<float4> Geo : register(t2);
RWTexture2D<float4> OA : register(u0);
RWTexture2D<float4> OB : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float4 g = Geo[id.xy];
    int paso = (int)Extra;
    float4 sa = 0, sb = 0; float sw = 0, swr = 0;
    [unroll] for (int j = -2; j <= 2; j++) [unroll] for (int i = -2; i <= 2; i++)
    {
        int2 p = clamp(int2(id.xy) + int2(i, j) * paso, int2(0, 0), int2(W - 1, H - 1));
        float4 h = Geo[p];
        float w = exp(-(i * i + j * j) * 0.25) * exp(-abs(h.w - g.w) / (0.03 * g.w)) * pow(saturate(dot(h.xyz, g.xyz)), 6.0) + 1e-5;
        sa += A[p] * w; sw += w;
        int2 p1 = clamp(int2(id.xy) + int2(i, j * 2) * (paso >= 3 ? 2 : 1), int2(0, 0), int2(W - 1, H - 1));
        float wr = exp(-(i * i + j * j) * 0.35) * (abs(Geo[p1].w - g.w) < 0.12 * g.w ? 1.0 : 0.05);
        sb += B[p1] * wr; swr += wr;
    }
    OA[id.xy] = sa / sw; OB[id.xy] = sb / swr;
}
";

        const string IaComponer = @"
Texture2D<float4> In : register(t0);
Texture2D<float4> A : register(t1);
Texture2D<float4> B : register(t2);
Texture2D<float4> Geo : register(t3);
Texture2D<float2> Mv : register(t4);
Texture2D<float4> Ant : register(t5);
Texture2D<float4> Act : register(t6);
RWTexture2D<unorm float4> Out : register(u0);
float3 T(int2 p) { return In.Load(int3(clamp(p, int2(0, 0), int2(W - 1, H - 1)), 0)).rgb; }
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    float2 uv = (id.xy + 0.5) / float2(W, H);
    float3 c = T(id.xy);
    float4 a = A.SampleLevel(Lin, uv, 0), b = B.SampleLevel(Lin, uv, 0), g = Geo.SampleLevel(Lin, uv, 0);
    float l = dot(c, LW), lo = l, hi = l;
    [unroll] for (int k = 0; k < 4; k++)
    {
        int2 d = k == 0 ? int2(3, 0) : k == 1 ? int2(-3, 0) : k == 2 ? int2(0, 3) : int2(0, -3);
        float q = dot(T(int2(id.xy) + d), LW); lo = min(lo, q); hi = max(hi, q);
    }
    // letreros y marcadores (muy claros sobre fondo muy distinto): sin efecto
    float prot = smoothstep(0.22, 0.42, hi - lo) * smoothstep(0.32, 0.55, hi);
    // la luz de cada punto: la de ambiente (menos donde esta tapado) mas la rebotada, multiplicando su color; se hace con el brillo deshecho
    // y se vuelve a comprimir, asi sin sombra ni rebote la imagen sale identica
    float3 lin = c * c;
    float3 hdr = lin / (1.0 - 0.9 * saturate(dot(lin, LW)));
    // en los bordes de las cosas la profundidad no es de fiar: alli, casi nada (si no, salian filos claros)
    float2 t = 3.0 / float2(960, 540);
    float za = Geo.SampleLevel(Lin, uv + float2(t.x, 0), 0).w, zb = Geo.SampleLevel(Lin, uv - float2(t.x, 0), 0).w, zc = Geo.SampleLevel(Lin, uv + float2(0, t.y), 0).w, zd = Geo.SampleLevel(Lin, uv - float2(0, t.y), 0).w;
    float salto = max(max(abs(za - g.w), abs(zb - g.w)), max(abs(zc - g.w), abs(zd - g.w))) / max(g.w, 0.1);
    // (ronda 4, rtia_arreglos 8192) con la camara en marcha, los bordes (el coche al girar) y la textura del suelo, fuera antes: alli la
    // profundidad de la IA salta de una imagen a otra
    // (pruebas, rtia_ver=9: como 8 pero en franjas de 16 puntos alternas, las pares sin los arreglos de la ronda 4: compara en la misma imagen)
    uint Vn = Ver & ((Ver & 15) == 9 && ((id.x >> 4) & 1) == 0 ? ~(65536u | 131072u | 262144u) : 0xFFFFFFFFu);
    float movG = Extra >= 1.0 ? saturate(Extra - 1.0) : 0.0, bm = (Vn & 131072) != 0 ? movG : 0.0;
    float firme = (1.0 - smoothstep(lerp(0.05, 0.025, bm), lerp(0.16, 0.08, bm), salto)) * (1.0 - smoothstep(5.0, 7.0, g.w));
    bool mas = (Ver & 32768) != 0;   // (ronda 3, rtia_arreglos 2048) algo mas de presencia: sombra de contacto hasta 52 %, reflejos hasta 0,3
    // (28-11, rtia_arreglos 128) luz rebotada mas comedida: a x5 con tope 0,5 salian halos de color (naranja de los pilotos, blanco de la
    // carroceria) que hervian de una imagen a otra, sobre todo en el modo ligero (4 rayos)
    float3 gi = ((Ver & 2048) != 0 ? min(a.rgb * 3.0 * KGi, 0.25) : min(a.rgb * 5.0 * KGi, 0.5)) * firme;
    // (ronda 3, rtia_arreglos 1024) en primer plano abajo (el arma, el capo o el coche de cerca) sin luz rebotada: la profundidad de lo mas
    // cercano es la peor y alli salian brillos
    if ((Ver & 16384) != 0) gi *= 1.0 - 0.85 * smoothstep(0.65, 0.85, 1.0 / max(g.w, 0.01) - 0.08) * smoothstep(0.4, 0.7, uv.y);
    // (ronda 4, rtia_arreglos 16384) el arma en primera persona aun recibia rebote por arriba y en su parte algo mas lejana: corte mas amplio
    if ((Vn & 262144) != 0) gi *= 1.0 - smoothstep(0.5, 0.7, 1.0 / max(g.w, 0.01) - 0.08) * smoothstep(0.3, 0.55, uv.y);
    // en movimiento: donde asoma algo que no estaba en la imagen anterior no hay historia ni profundidad de fiar (sin efecto), y cuanto mas
    // se mueve, menos efecto (los reflejos, ninguno): era donde salian los rastros
    float2 v = 0;
    [unroll] for (int k = 0; k < 4; k++) v += Mv.Load(int3(clamp(int2(uv * float2(IW, IH)) + (k == 0 ? int2(6, 0) : k == 1 ? int2(-6, 0) : k == 2 ? int2(0, 6) : int2(0, -6)), int2(0, 0), int2(IW - 1, IH - 1)), 0));
    v *= 0.25;
    // (28-11, ronda 2: manchas al moverse) con rtia_arreglos 2 la comparacion con la anterior va a mas escala y mas suave: punto a punto
    // salian islas a medio efecto que cambiaban de forma en cada imagen al girar
    uint F = Ver >> 4;
    float2 u = uv + v / float2(IW, IH), tx = ((F & 2) != 0 ? 10.0 : 4.0) / float2(960, 540);
    float dif = 0;
    [unroll] for (int k = 0; k < 5; k++)
    {
        float2 o = k == 0 ? float2(0, 0) : k == 1 ? float2(tx.x, tx.y) : k == 2 ? float2(-tx.x, tx.y) : k == 3 ? float2(tx.x, -tx.y) : float2(-tx.x, -tx.y);
        dif += abs(dot(Ant.SampleLevel(Lin, u + o, 0).rgb, LW) - dot(Act.SampleLevel(Lin, uv + o, 0).rgb, LW));
    }
    float fiable = ((F & 2) != 0 ? 1.0 - smoothstep(0.06, 0.22, dif / 5.0) : 1.0 - smoothstep(0.045, 0.13, dif / 5.0)) * (any(u < 0) || any(u > 1) || Reset != 0 ? 0.0 : 1.0);
    float quieto = 1.0 - smoothstep(2.0, 18.0, length(v));
    // (28-11) con la medida de la camara entera (Extra = 1 + atenuacion): la misma en toda la imagen, sin manchas
    if (Extra >= 1.0) quieto = 1.0 - 0.6 * saturate(Extra - 1.0);
    // (ronda 4, rtia_arreglos 4096) mas presencia solo donde es de fiar: sin salto de profundidad, igual que la anterior y la camara quieta
    // (el 2048 la subia en toda la imagen y en GTA, girando, saltaba el doble)
    // ni en lo que se mueve por si mismo (el personaje con la camara quieta: alli saltaba) ni en lo de mucho detalle
    float conf = (Vn & 65536) != 0 ? smoothstep(0.3, 0.9, firme * fiable * (1.0 - movG)) * (1.0 - smoothstep(1.0, 5.0, length(v))) * (1.0 - smoothstep(0.12, 0.35, (hi - lo) / (hi + 0.08))) : 0.0;
    // ni en lo muy cercano (el coche propio, el arma: la peor profundidad) ni en lo marcado como quieto en pantalla o marcador
    if (conf > 0) conf *= (1.0 - smoothstep(0.4, 0.6, 1.0 / max(g.w, 0.01) - 0.08)) * ((Ver & 8192) != 0 ? smoothstep(0.5, 0.9, Act.SampleLevel(Lin, uv, 0).a) : 1.0);
    float ao = max(lerp(1.0, pow(max(a.a, 0.02), mas ? 2.6 : lerp(2.2, 3.0, conf)), saturate(KAo)), (Ver & 256) != 0 ? (mas ? 0.48 : lerp(0.55, 0.46, conf)) : 0.4);
    gi *= 1.0 + 0.3 * conf;
    ao = lerp(1.0, ao, 1.0 - 0.7 * smoothstep(0.2, 0.5, salto));       // en los saltos grandes de profundidad, suave (puntitos)
    // (8192) tambien con el movimiento de cada zona (conduciendo hacia delante la camara entera apenas se desplaza, pero el suelo si)
    float lm = (Vn & 131072) != 0 ? smoothstep(3.0, 14.0, length(v)) : 0.0, bl = max(bm, lm);
    if (bl > 0) { ao = lerp(1.0, ao, lerp(1.0, firme, bl)); ao = lerp(ao, 1.0, 0.6 * bl * smoothstep(0.06, 0.22, (hi - lo) / (hi + 0.08))); gi *= lerp(1.0, firme, bl); }
    ao = lerp(ao, 1.0, smoothstep(0.7, 0.97, l));                       // las luces no se ensombrecen
    ao = lerp(ao, 1.0, smoothstep(3.5, 6.5, g.w));                       // lo muy lejano, casi sin sombra (alli la profundidad es ruido)
    ao = lerp(ao, 1.0, 0.45 * (1.0 - smoothstep(0.04, 0.2, l)));         // en lo muy oscuro, sin empastar los negros
    float fe = fiable * lerp(0.5, 1.0, quieto);
    ao = lerp(1.0, ao, fe); gi *= fe;
    float3 r = hdr * (ao + gi);
    // (28-11, rtia_arreglos 32) los reflejos eran las manchas mas grandes al moverse (el cielo y los edificios en el asfalto, a parches que
    // cambiaban de forma): mas flojos y fuera mientras la camara se mueve (con la medida de la camara entera, sin manchas)
    float wq = quieto;
    if ((Ver & 512) != 0) wq = Extra >= 1.0 ? 1.0 - saturate(Extra - 1.0) : quieto * quieto;
    wq *= 1.0 - lm;   // (ronda 4, rtia_arreglos 8192) los reflejos de las luces en el asfalto saltaban conduciendo: fuera donde el suelo corre
    float w = min(b.a * KRefl, (Ver & 512) != 0 ? (mas ? 0.3 : lerp(0.22, 0.32, conf)) : 0.4) * fiable * wq *(1.0 - smoothstep(0.8, 0.97, l)) * (1.0 - 0.65 * smoothstep(0.05, 0.2, (hi - lo) / (hi + 0.08) * 0.35));
    if (b.a > 0.001) r = lerp(r, min(b.rgb / b.a, r * 2.0 + 0.08), w);   // con tope: un reflejo no pinta una mancha
    r = r / (1.0 + 0.9 * dot(r, LW));
    // (ronda 3, rtia_arreglos 512) lo quieto en pantalla con la camara en marcha (marcado en el alfa del color de trabajo), sin efecto; con
    // la media de alrededor para que no queden bordes
    if ((Ver & 8192) != 0)
    {
        float2 o2 = 6.0 / float2(960, 540);
        float m = Act.SampleLevel(Lin, uv, 0).a + Act.SampleLevel(Lin, uv + o2, 0).a + Act.SampleLevel(Lin, uv - o2, 0).a + Act.SampleLevel(Lin, uv + float2(o2.x, -o2.y), 0).a + Act.SampleLevel(Lin, uv + float2(-o2.x, o2.y), 0).a;
        prot = max(prot, smoothstep(0.3, 0.7, 1.0 - m / 5.0));
    }
    r = lerp(sqrt(saturate(r)), c, prot);
    uint vv = Ver & 15;
    if (vv == 1) { float d = saturate(1.0 / max(g.w, 0.01) - 0.08); r = d.xxx; }
    else if (vv == 2) r = g.xyz * 0.5 + 0.5;
    else if (vv == 3) r = a.aaa;
    else if (vv == 4) r = sqrt(saturate(a.rgb * 4));
    else if (vv == 5) r = sqrt(saturate(b.rgb));
    else if (vv == 7) { float s = Fia * (1.0 - smoothstep(0.016, 0.045, abs(1.0 / g.w - 0.08 - dot(float3(uv, 1), Plano.xyz)))); r = lerp(c, float3(0, 1, 0), 0.6 * s); }   // pruebas: suelo
    else if (vv == 8 || vv == 9) r = 0.5 + (r - c) * 2.0;   // pruebas: solo lo que cambia el efecto (para medir el parpadeo)
    else if (vv == 6) { float d = 0.5 + 0.3 * sin(Frame * 0.035); if (uv.x < d) r = c; if (abs(uv.x - d) * W < 1.5) r = 1; }   // pruebas: partida
    Out[id.xy] = float4(r, 1);
}
";
    }
}
