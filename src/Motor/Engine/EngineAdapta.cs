using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ConsoleEnhancer.Motor
{
    // EngineAdapta.cs - (20-11-2026, agente CE-FUNCIONES, ConsoleEnhancer) escalas que se adaptan a cada PC en marcha.
    //
    // En Prisma las escalas (modelo de DLSS SR, % de entrada y pasadas de DLSS 5) estan medidas a mano en la grafica del usuario. En
    // ConsoleEnhancer el lanzador da una estimacion por la gama de la grafica (src\Lanzador\Escalas.cs) y aqui se ajusta con el tiempo de
    // grafica medido (el p95 de cada segundo, como AutoPresetTick) y las imagenes perdidas:
    //   - NO CABE (p95 por encima del tope del modo, o se pierden imagenes en el 60) 2 s seguidos: con DLSS 5 en el motor, su % de entrada
    //     baja 10 puntos (minimo 25) y, ya en 25, una pasada menos; sin DLSS 5 (o ya en lo minimo) baja el modelo AutoPresetTick (L>M>K>E).
    //   - SOBRA (p95 por debajo del 70 % del tope y nada perdido) 20 s seguidos: sube un paso lo que se bajo, solo si lo previsto (el p95
    //     de ahora por lo que cuesta mas el paso siguiente) queda por debajo del 85 % del tope: % de DLSS 5 +5 hasta 100, luego el modelo
    //     de DLSS SR hasta adapta_techo (de serie el que pidio el lanzador). Las pasadas nunca por encima de las pedidas (son del mando).
    //   - Histéresis: tras cada cambio 8 s sin juzgar; si una subida acaba en "no cabe" en menos de 40 s, ese valor queda como techo
    //     ("no_pct" / "no_preset") de esa clave y no se vuelve a probar.
    //   - Se recuerda por clave = adapta_clave (grafica + driver, la pone el lanzador) | modo | generacion | Smooth Motion | captura |
    //     entrada | salida | DLSS 5 y pasadas, en adapta_fichero (relativo a datos=): la proxima vez se empieza por lo que cupo.
    // Ajustes: adapta=1 (de serie 0: el motor de Prisma igual que siempre), adapta_clave=, adapta_fichero=, adapta_techo=L|M|K|E.
    // Enganches (una linea cada uno): Common.cs (Settings partial + default -> ApplyCierres || ApplyCe), Engine.cs (SecondTick -> AdaptaTick
    // antes de AutoPresetTick; ApplyPending -> AdaptaTrasAjustes), EngineDlss5.cs (Dlss5GuardTick: el tope AdTope y AdaptaFreno; fusion 20-11,
    // el guardian de DLSS 5 de Prisma CIERRES como freno de emergencia sobre el mismo estado: ver AdGuardianDelante / AdaptaFreno).
    partial class Settings
    {
        public bool Adapta = false;
        public string AdaptaClave = "", AdaptaFichero = "scales_engine.txt", AdaptaTecho = "";
        public int AdaptaNrSubeS = 45, AdaptaNrPaso = 15;   // 22-11 (1.2.3, MOTOR5): adapta_dlss5_sube_s / adapta_dlss5_paso (ver AdaptaSubir)
        // (1.3.13; "no para de pasar de 33 a 48 %, que tome decisiones al principio y ya") adapta_dlss5_fijar_s: los primeros segundos con imagen
        // de cada combinacion se ajusta deprisa; despues el % queda fijo (ya no sube; solo baja si no cabe 6 s seguidos). Tras una bajada tampoco
        // vuelve a subir. Dura mientras el motor este abierto. 0 = como antes
        public int AdaptaNrFijarS = 45;
        public int AdaptaNrCorteS = 90;   // 22-11 (1.2.4 DLSS5Q): adapta_dlss5_corte_s, la subida del % espera a un corte de escena (como mucho esto; 0 = sin esperar)
        public bool AdaptaSobrePedido = false;   // 23-11 (1.2.4 ronda 6, DLSSSR): adapta_modelo_sobre_pedido=1, el modelo puede pasar de lo pedido hasta adapta_techo (como antes)
        public string SrDlls = "";
        public string Fsr4Fast = "";   // (2.2.1, FSR4Fast) fsr4fast=: la carpeta con la amd_fidelityfx_upscaler_dx12.dll de FSR4Fast de esta grafica (EngineSr.cs); "" = la oficial

        // Claves de ConsoleEnhancer que el Apply de siempre no conoce (false = desconocida, como antes)
        bool ApplyCe(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "adapta": { string v = val.Trim().ToLowerInvariant(); Adapta = v == "1" || v == "si" || v == "true" || v == "on"; return true; }
                case "adapta_clave": AdaptaClave = val.Trim(); return true;
                case "adapta_fichero": AdaptaFichero = val.Trim(); return true;
                case "adapta_techo": AdaptaTecho = val.Trim().ToUpperInvariant(); return true;
                case "adapta_dlss5_sube_s": { int n; if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) AdaptaNrSubeS = Math.Max(20, Math.Min(600, n)); return true; }   // (1.2.3 MOTOR5)
                case "adapta_dlss5_paso": { int n; if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) AdaptaNrPaso = Math.Max(5, Math.Min(50, n)); return true; }
                case "adapta_dlss5_fijar_s": { int n; if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) AdaptaNrFijarS = Math.Max(0, Math.Min(600, n)); return true; }
                case "adapta_dlss5_corte_s": { int n; if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) AdaptaNrCorteS = Math.Max(0, Math.Min(600, n)); return true; }   // (1.2.4 DLSS5Q)
                case "adapta_modelo_sobre_pedido": { string v = val.Trim().ToLowerInvariant(); AdaptaSobrePedido = v == "1" || v == "si" || v == "true" || v == "on"; return true; }   // (1.2.4 ronda 6, DLSSSR)
                case "dlls_sr": SrDlls = val.Trim(); return true;
                case "fsr4fast": Fsr4Fast = val.Trim(); return true;   // (2.2.1, FSR4Fast: EngineSr.cs)
                case "fsrfg_profundidad": FsrFgProf = B(val); return true;   // (2.2.1 r3, EngineFgFfx.cs)
                case "fg_tipo": FgTipo = val.Trim().ToLowerInvariant(); return true;   // 21-11 (EngineFgFfx.cs): fsr3 = FSR 3 FG de FidelityFX   // 21-11 (EngineSr.cs): la carpeta de libxess.dll / amd_fidelityfx_*.dll (la de Magpie)
                case "uso_grafica": case "gpu_indice": case "fg_reserva_ms": case "cadena_buffers": return ApplyMargen(key, val);   // (FGREAL: fg_reserva_ms, cadena_buffers)   // (1.2.2, UNIVERSAL: EngineMargen.cs)
                // (vrr= y vrr_fg_vsync= ya los hace el motor: Settings.Apply de Common.cs y EngineLatencia.cs, de Prisma LATENCIA4, fusion 20-11)
            }
            return ApplySrVec(key.Trim().ToLowerInvariant(), val) || ApplyX4D5(key, val) || ApplyEscalera(key, val);   // (1.3.1, FPS: escalera*, EngineEscalera.cs)   // (1.2.4 ronda 6, DLSSSR: sr_vectores, sr_vec_*: EngineSrVec.cs) (ronda 7, EFGFIX: x4d5*, EngineX4D5.cs)
        }
    }

    unsafe partial class Engine
    {
        sealed class AdaptaFila
        {
            public string Preset = "", NoPreset = "";
            public string Pedido = "";   // (23-11 DLSSSR) el modelo que se pedia cuando se guardo (vacio en las filas de antes)
            public bool Bajada;          // (23-11 ronda 7, SRBLUR) bajada=1: el modelo de la fila es una bajada de verdad (ver AdModeloAprendidoVale)
            public int Pct, Pasadas, NoPct;
            public int Calc;             // (2.2.2, ESCALA) calc=: el % del ultimo calculo (tras Aplicar o al entrar), aparte de lo que bajo luego algo puntual
            public string Fecha = "";
        }

        Dictionary<string, AdaptaFila> adTabla;
        string adClave = "";
        string adPedidoPreset = "";          // lo que pidio el lanzador (ini / set)
        int adPedidoPct = -1, adPedidoPasadas = -1;
        string adVistoPreset = "";            // el modelo de la vez anterior (para ver lo que bajo AutoPresetTick)
        int adMal, adBien;                    // segundos seguidos sin caber / sobrando
        long adCambioAt;                      // ultimo cambio (8 s sin juzgar)
        long adReevalAt;                      // (2.1.2, PERFILES) ultima clave nueva: la reevaluacion callada, a los dlss5_reevaluar_ms sin mas cambios
        string adSubida = "";                 // lo ultimo subido: "pct" / "preset" ("" = nada)
        long adSubidaAt;
        int adSubidaDe; string adSubidaDePreset = "";

        static readonly string[] AdOrden = { "E", "K", "M", "L" };     // de mas ligero a mas caro
        static double AdCoste(string p) { return p == "L" ? 12.1 : p == "M" ? 10.1 : p == "K" || p == "J" ? 6.2 : 4.8; }   // ms a 4K en la RTX 4060 (solo la proporcion)
        static int AdRango(string p) { return p == "L" ? 3 : p == "M" ? 2 : p == "K" || p == "J" ? 1 : 0; }

        bool AdNrActivo { get { return s.Nr && !nrBroken && nrW > 0; } }

        // (1.3.13) por combinacion (clave): segundos con imagen juzgados y si ya hubo una bajada
        readonly Dictionary<string, int> adVivo = new Dictionary<string, int>();
        readonly HashSet<string> adBajadas = new HashSet<string>();
        readonly HashSet<string> adPasNo = new HashSet<string>();   // (28-11) clave|pasadas que se devolvieron y no cabian (esta sesion)
        int AdVivo { get { int n; adVivo.TryGetValue(adClave, out n); return n; } }
        int adRecalcVisto;   // (28-11) el ultimo adapta_recalcula atendido
        // (28-11) lo de esta sesion que impedia volver a probar en la combinacion k: "ya no sube", subidas que no cupieron, lo que bajo el
        // guardian y lo que no ayudo
        void AdRecalcular(string k)
        {
            adBajadas.Remove(k);
            adVivo.Remove(k);
            adPasNo.RemoveWhere(delegate (string x) { return x.StartsWith(k + "|", StringComparison.Ordinal); });
            string ck = CapKey;
            nrPassCap.Remove(ck); nrPctCap.Remove(ck);
            nrNoAyuda.RemoveWhere(delegate (string x) { return x.StartsWith(ck + "|", StringComparison.Ordinal); });
            nrFloorSaid = false;
        }
        // (29-11) el % de DLSS 5 por donde empezar el calculo con "pasadas" pasadas, desde lo que va ahora (su % y sus pasadas) y el p95 de la
        // grafica del motor: el 30 % fijo y el resto con las pasadas y el cuadrado del %, hasta el 85 % del tope. 0 = sin datos (otra entrada,
        // sin DLSS 5 en marcha, sin medida)
        int AdInicioMedido(int pasadas)
        {
            if (nrW <= 0 || nrPasses < 1 || inW <= 0) return 0;
            int iw, ih;
            AdaptaEntradaPrevista(out iw, out ih);
            if (iw != inW || ih != inH) return 0;
            double p = stats.LastGpuP95, tope = AdTope;
            if (p <= 0 || tope <= 0) return 0;
            int cur = nrW >= inW ? 100 : (int)Math.Round(100.0 * nrW / inW);
            if (cur < 20) return 0;
            int techo = Math.Min(100, adPedidoPct >= 25 ? adPedidoPct : 100), suelo = NrSueloPara(iw);
            int r = suelo;
            for (int t = suelo; t <= techo; t += 5)
            {
                double est = p * 0.3 + p * 0.7 * (pasadas / (double)nrPasses) * (t * (double)t) / (cur * (double)cur);
                if (est > tope * 0.85) break;
                r = t;
            }
            if (techo % 5 != 0 && r + 5 > techo)
            {
                double estT = p * 0.3 + p * 0.7 * (pasadas / (double)nrPasses) * (techo * (double)techo) / (cur * (double)cur);
                if (estT <= tope * 0.85) r = techo;
            }
            Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: inicio del calculo por lo medido: va al {0} % con {1} pasada(s), p95 {2:0.0} ms de {3:0.0}: con {4} pasada(s), al {5} %",
                      cur, nrPasses, p, tope, pasadas, r));
            return r;
        }

        bool AdNrCerrado { get { return s.AdaptaNrFijarS > 0 && (adBajadas.Contains(adClave) || AdVivo >= s.AdaptaNrFijarS); } }

        string AdaptaClaveAhora()
        {
            // 22-11 (1.2.4, 5a ronda DLSS5Q): (1) la entrada que va a tener el motor con la captura pedida: al despertar inW era 0 y al cambiar de
            // captura aun la de antes; la clave salia "in0x0" o con la entrada vieja, se creaba DLSS 5 con lo pedido y al llegar la imagen se
            // rehacia con lo aprendido (dos paradas y dos cambios de aspecto en 0,3-0,7 s: log del usuario 21:32:48-49 y 21:37:31-32).
            // (2) el tipo de generacion y el multiplicador: con "fg1" para todo, lo aprendido con DLSS FG x2 (70 % a 4K) valia para XeSS FG
            // (8 ms por inventada) y lo de la FG propia x4 (45 %) para "sin generacion": el % saltaba en cuanto se media. DLSS FG x2 y sin
            // generacion siguen con la clave de antes (fg1 / fg0): lo aprendido se conserva
            int iw = inW, ih = inH;
            if (!s.NrSuave)   // (dlss5_suave=0: la clave de la 1.2.4)
                return (s.AdaptaClave.Length > 0 ? s.AdaptaClave : "-") + "|" + s.Mode + "|fg" + (s.Fg ? 1 : 0) + "|sm" + s.SmoothMode + "|" + s.CapW + "x" + s.CapH +
                       "|in" + inW + "x" + inH + "|out" + outW + "x" + outH + "|nr" + (s.Nr ? 1 : 0) + (s.Nr ? "p" + Math.Max(1, Math.Min(3, adPedidoPasadas > 0 ? adPedidoPasadas : s.NrPasses)) : "") +
                       (s.Nr && NrAmdQuiere ? "|nra" : "");   // (2.2.1, DLSS 5 en AMD)
            if (inW <= 0 || inH <= 0 || capW != s.CapW || capH != s.CapH) AdaptaEntradaPrevista(out iw, out ih);
            // (1.2.4 ronda 6, QUITAFG: sin x3 / x4 -fg1xm3, fg0p4...- ni DLSS-G: fg=1 sin fg_tipo no genera, cuenta como fg0)
            string fg = s.Fg && (s.FgTipo == "xess" || s.FgTipo == "xefg" || s.FgTipo == "fsr3") ? "fg1" + (s.FgTipo == "fsr3" ? "f" : "x") : "fg0";
            // (1.2.4 ronda 7, EFGFIX) Enhanced FG con su multiplicador: con "fg0" compartia lo aprendido con sin generacion (y x2 con x4)
            if (fg == "fg0" && s.Efg >= 2) fg = "efg" + s.Efg;
            // (1.3.6, ESCALA BIDIRECCIONAL) NVIDIA VFG, FSR FG multiple y Enhanced RT cuestan grafica y no estaban en la clave: al encenderlos el % de
            // DLSS 5 bajaba y quedaba aprendido en la clave "sin ellos"; al apagarlos se volvia a esa fila baja y solo subia +5 cada 20 s. Con su propia
            // clave, cada combinacion aprende lo suyo y al quitarlos se vuelve a lo de antes (o a lo pedido si nunca se vio)
            if (fg == "fg0" && VfgOn) fg = "vfg" + s.VfgMult;
            else if (fg == "fg0" && s.FsrMulti >= 2) fg = "fsrm" + s.FsrMulti;
            string rt = s.Rt && !rtBroken ? "|rt" + s.RtLevel : "";
            // (2.2.1, DLSS 5 en AMD) con el runtime de AMD (EngineDlss5Amd.cs) sus propias filas: la red cuesta otra cosa que en NVIDIA
            if (s.Nr && NrAmdQuiere) rt += "|nra";
            return (s.AdaptaClave.Length > 0 ? s.AdaptaClave : "-") + "|" + s.Mode + "|" + fg + "|sm" + s.SmoothMode + "|" + s.CapW + "x" + s.CapH +
                   "|in" + iw + "x" + ih + "|out" + outW + "x" + outH + AdClaveSr() + "|nr" + (s.Nr ? 1 : 0) + (s.Nr ? "p" + Math.Max(1, Math.Min(3, adPedidoPasadas > 0 ? adPedidoPasadas : s.NrPasses)) : "") + rt;
        }

        // (04-12, el usuario: "he pasado de fsr 4 exacto a lite y la escala de dlss 5 seguia en 33% no tiene sentido") el escalador cuesta
        // grafica y no estaba en la clave: FSR 4 Exacto, Rapido (lossy), XeSS... compartian lo aprendido. Cada uno su fila; con DLSS (o auto)
        // nada, para conservar lo aprendido. Va antes de "|nr": las filas de pasadas / RT (EngineAdaptaMonotono.cs) se comparan con el mismo escalador
        string AdClaveSr()
        {
            string u = (s.Upscaler ?? "").Trim().ToLowerInvariant();
            // (04-12, el usuario: "he pasado de dlss calidad a rendimiento y la escala del dlss 5 seguia en 33%") con un modelo de DLSS elegido
            // (modelo_fijo, la fila "Calidad de DLSS") el modelo tampoco estaba en la clave: Rendimiento (E) y Equilibrado (K) heredaban lo
            // aprendido con Calidad (M). Cada uno su fila; M / L (y el automatico, que mueve el modelo el mismo) sin nada: se conserva lo aprendido
            if (u.Length == 0 || u == "auto" || u == "dlss")
            {
                if (!s.ModeloFijo) return "";
                string m = (s.Preset ?? "").Trim().ToUpperInvariant();
                return m == "K" || m == "J" ? "|srdlss-k" : m == "E" ? "|srdlss-e" : "";
            }
            if (Fsr4FastPedido)
            {
                string v = Path.GetFileName((s.Fsr4Fast ?? "").TrimEnd('\\', '/')).ToLowerInvariant();
                return "|sr" + u + (v == "lossy" ? "-l" : "-x");
            }
            return "|sr" + u;
        }

        // (DLSS5Q) la de EnsureInputResources (Engine.cs) con la captura pedida
        void AdaptaEntradaPrevista(out int iw, out int ih)
        {
            iw = s.CapW; ih = s.CapH;
            if (s.InW > 0 && s.InH > 0 && iw > s.InW && ih > s.InH && !(iw >= s.OutW && ih >= s.OutH)) { iw = s.InW; ih = s.InH; }
            if (iw <= 0 || ih <= 0) { iw = inW; ih = inH; }
        }

        // los de AutoPresetTick; con Smooth Motion (la generacion del driver no se ve aqui) algo menos. (1.2.2, UNIVERSAL: el 85 % del tiempo
        // de una imagen menos lo de la generacion de NVIDIA, EngineMargen.cs; antes 15,5 / 11,0 / 12,5 / 31 / 26 / 27 / 8,0 ms fijos)
        double AdTope { get { return TopeGpu(); } }

        // ApplyPending (tras los "set" del lanzador): lo pedido es el techo de lo que se sube; la clave nueva empieza por lo aprendido
        void AdaptaTrasAjustes(List<KeyValuePair<string, string>> p)
        {
            if (!s.Adapta) return;
            bool pide = false;
            foreach (KeyValuePair<string, string> kv in p)
            {
                string k = kv.Key.Trim().ToLowerInvariant();
                int n;
                if (k == "preset") { adPedidoPreset = kv.Value.Trim().ToUpperInvariant(); pide = true; }
                else if (k == "dlss5_entrada" && int.TryParse(kv.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { adPedidoPct = Math.Max(30, Math.Min(100, n)); pide = true; }
                else if (k == "dlss5_pasadas" && int.TryParse(kv.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { adPedidoPasadas = Math.Max(1, Math.Min(3, n)); pide = true; }
                else if (k == "dlss5" || k == "adapta_recalcula") pide = true;
            }
            // (2.1.3, ESCALA; log del usuario 30-11 13:34:45 "lo que cupo la ultima vez (13:34): DLSS 5 85 -> 50 %", 13:16:51 "58 -> 33 %",
            // 13:04:16 "95 -> 100 %") cualquier "set" del lanzador con la MISMA combinacion (otro ajuste, el texto, el De-Vignette...) volvia a
            // poner la fila aprendida encima de lo que acababa de calcular / subir el motor: 70 % y de golpe 48 %. Con la misma clave y sin
            // pedir % / pasadas / modelo, lo de ahora se queda
            AdaptaMirarClave(pide || AdaptaClaveAhora() != adClave);
        }

        // SecondTick, antes de AutoPresetTick
        void AdaptaTick()
        {
            if (!s.Adapta) return;
            try
            {
                if (adTabla == null) AdaptaCargar();
                if (adPedidoPreset.Length == 0) { adPedidoPreset = s.Preset; adPedidoPct = s.NrPct; adPedidoPasadas = s.NrPasses; adVistoPreset = s.Preset; }
                AdaptaMirarClave(false);
                // (2.1.2, PERFILES) todo puesto (dlss5_reevaluar_ms sin otra clave nueva) y DLSS 5 ya creado con ello: lo que cabe, otra vez y
                // callado. Antes, jugando, lo de la combinacion nueva (prudente o aprendido de un estado a medias) se quedaba fijo
                if (adReevalAt != 0 && (!s.Nr || s.NrReevalMs <= 0)) adReevalAt = 0;
                else if (adReevalAt != 0 && !calActivo && Clock.SinceMs(adReevalAt) >= s.NrReevalMs && AdNrActivo && Clock.SinceMs(nrCreatedAt) >= 1000 && !inStandby)
                {
                    adReevalAt = 0;
                    if (s.Dlss5FijoJugando) CalEmpiezaCallado("combinacion " + adClave + ", DLSS 5 al " + s.NrPct + " % de " + adPedidoPct + " % pedido");
                }
                // lo que haya bajado AutoPresetTick (y si fue justo tras una subida nuestra: techo)
                if (adVistoPreset.Length > 0 && AdRango(s.Preset) < AdRango(adVistoPreset))
                {
                    if (adSubida == "preset" && Clock.SinceMs(adSubidaAt) < 40000) AdaptaTecho("preset", adVistoPreset);
                    AdaptaGuardarFila();
                    adCambioAt = Clock.Now;
                }
                adVistoPreset = s.Preset;
                if (Program.MedidaSucia || inStandby || stats.LastGpuP95 <= 0 || lastCapture == 0 || Clock.SinceMs(lastCapture) > 1500) { adMal = adBien = 0; return; }
                if (AdNrActivo && s.AdaptaNrFijarS > 0 && AdVivo < s.AdaptaNrFijarS)
                {
                    adVivo[adClave] = AdVivo + 1;
                    if (AdVivo == s.AdaptaNrFijarS) Log.Write("Adapta: DLSS 5 queda fijo al " + s.NrPct + " % (ya no sube; solo baja si no cabe " + 6 + " s seguidos)");
                }
                if (Clock.SinceMs(adCambioAt) < 8000 || Clock.SinceMs(presetSetAt) < 5000) { adMal = adBien = 0; return; }
                if (D5FijoAhora && AdNrActivo) { adMal = adBien = 0; adSubirCorte = 0; AdaptaVuelta(); return; }   // (29-11: jugando, DLSS 5 fijo)
                // (2.2.2, ESCALA; log del usuario 05-12 01:06:43 y 01:07:04: "Adapta: no cabe (p95 34.9 / 32.9 ms, tope 26.8): 60 -> 45 %" con el menu
                // de ajustes abierto y en los 20 s tras el calculo -con la mediana del calculo en 15,9 ms-, y quedo aprendido) con el menu del
                // lanzador encima no se juzga; y calculando o en la guardia de despues, DLSS 5 solo lo baja el guardian (con la mediana, 5 s)
                if (AdNrActivo && MenuSucio) { adMal = adBien = 0; return; }
                bool d5SoloGuardian = AdNrActivo && s.Dlss5FijoJugando && (calActivo || (calGuardiaHasta != 0 && Clock.SinceMs(calGuardiaHasta) < 0));
                double tope = AdTope, p95 = stats.LastGpuP95;
                int lost = s.Mode == 60 ? stats.LastLate : 0;
                bool mal = p95 > tope || lost >= (fgApplied && s.VsyncFg ? 5 : 3);
                bool sobra = !mal && p95 < tope * 0.70 && lost == 0;
                adMal = mal ? adMal + 1 : 0;
                adBien = sobra ? adBien + 1 : 0;
                if (mal) adSubirCorte = 0;   // (DLSS5Q: la subida que esperaba un corte ya no vale)
                if (adSubirCorte != 0 && Clock.SinceMs(adSubirCorte) > s.AdaptaNrCorteS * 1000.0)
                {
                    // (DLSS5Q) sin corte de escena en adapta_dlss5_corte_s: se sube igual
                    adSubirCorte = 0;
                    Log.Write("Adapta: sin corte de escena en " + s.AdaptaNrCorteS + " s: se sube ya");
                    AdaptaSubir(p95, tope);
                    return;
                }
                bool fijar = AdNrActivo && s.AdaptaNrFijarS > 0, cerrado = fijar && AdNrCerrado;
                if (cerrado) adSubirCorte = 0;
                if (adMal >= (cerrado ? 6 : 2) && d5SoloGuardian) adMal = 0;
                else if (adMal >= (cerrado ? 6 : 2))
                {
                    adMal = 0;
                    if (AdGuardianDelante(p95, tope)) { }   // (muy por encima del tope: frena el guardian de DLSS 5, que baja mas de golpe; ver AdaptaFreno)
                    else if (AdaptaBajar(p95, tope)) overSecs = 0;   // (lo ha hecho esto: AutoPresetTick no baja ademas el modelo en este segundo)
                }
                else if (adBien >= (fijar && !cerrado ? 6 : AdNrActivo && s.NrPct < 100 && !cerrado ? Math.Max(20, s.AdaptaNrSubeS) : 20) && ((fijar && !cerrado) || EscDejaSubir()))   // (22-11, 1.2.3 MOTOR5: ver AdaptaSubir) (1.3.1, FPS: con generacion, solo tras escalera_subir_s sin perdidas)
                {
                    adBien = 0;
                    // 22-11 (1.2.4 DLSS5Q): subir el % de DLSS 5 la rehace (paron de 0,15-0,3 s y el efecto cambia de aspecto): no hay prisa
                    // (sobra grafica), asi que se hace en el proximo corte de escena (AdaptaCorte, desde RecordDlss5), donde la imagen cambia
                    // igual, o como mucho a los adapta_dlss5_corte_s. Bajar (no cabe) sigue siendo enseguida
                    if (AdNrActivo && s.NrPct < 100 && s.AdaptaNrCorteS > 0 && s.NrSuave && !fijar)   // (1.3.13: fijando, al momento o nunca)
                    {
                        if (adSubirCorte == 0) { adSubirCorte = Clock.Now; Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: sobra grafica (p95 {0:0.0} ms de {1:0.0}): la subida de DLSS 5 espera a un corte de escena (como mucho {2} s)", p95, tope, s.AdaptaNrCorteS)); }
                    }
                    else AdaptaSubir(p95, tope);
                }
            }
            catch (Exception ex) { Log.Error("Adapta", ex); s.Adapta = false; }
        }

        // (2.1.3, ESCALA; el usuario: "a veces el mismo perfil pone 70 % y de repente 48 %"; "que una bajada puntual no se quede pegada y que
        // vuelva a subir sola en cuanto quepa") jugando DLSS 5 va fijo, pero si algo lo bajo POR DEBAJO de lo ultimo calculado para esta misma
        // combinacion (el guardian por un pico, una pantalla de carga...) y llevan 15 s seguidos con la grafica holgada (p95 < 70 % del tope y la
        // grafica entera < 85 % con generacion / 92 % sin ella), vuelve a lo calculado de una vez. Si en 25 s el guardian vuelve a frenar, ya no
        // se intenta mas con esa combinacion en la sesion. dlss5_vuelta=0 = como la 2.1.2
        long adVueltaAt; int adVueltaOk; readonly HashSet<string> adVueltaNo = new HashSet<string>();
        void AdaptaVuelta()
        {
            if (!s.NrVuelta || nrBuenoClave != adClave || nrBuenoPct <= 0 || adVueltaNo.Contains(adClave)) { adVueltaOk = 0; return; }
            bool bajo = s.NrPct < nrBuenoPct || s.NrPasses < nrBuenoPasadas;
            if (!bajo || Clock.SinceMs(adCambioAt) < 8000 || Clock.SinceMs(nrCreatedAt) < 5000 || GpuFrenada || VramJusta) { adVueltaOk = 0; return; }
            bool conGen = (s.Efg >= 2 && EfgWanted()) || s.Fg || s.VfgMult >= 2;
            int uso = GpuUsoMedia(2000);
            double p95 = stats.LastGpuP95, tope = AdTope;
            bool holgada = p95 > 0 && p95 < tope * 0.70 && (uso < 0 || uso < (conGen ? 85 : 92));
            adVueltaOk = holgada ? adVueltaOk + 1 : 0;
            if (adVueltaOk < 15) return;
            adVueltaOk = 0;
            Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: DLSS 5 vuelve a su escala buena de esta combinacion: {0} pasada(s) al {1} % -> {2} al {3} % (15 s holgada: p95 {4:0.0} ms de {5:0.0}, grafica entera {6} %)",
                s.NrPasses, s.NrPct, Math.Max(s.NrPasses, nrBuenoPasadas), Math.Max(s.NrPct, nrBuenoPct), p95, tope, uso));
            s.NrPct = Math.Max(s.NrPct, nrBuenoPct); s.NrPasses = Math.Max(s.NrPasses, nrBuenoPasadas);
            adCambioAt = Clock.Now; adVueltaAt = Clock.Now;
            calGuardiaHasta = Clock.Now + 25 * System.Diagnostics.Stopwatch.Frequency;   // (el guardian 25 s: si no cabe, baja otra vez)
            AdaptaGuardarFila();
        }

        // 22-11 (1.2.4 DLSS5Q): la subida pendiente, en el corte de escena (RecordDlss5, antes de mirar si hay que rehacer DLSS 5)
        long adSubirCorte;
        void AdaptaCorte()
        {
            if (adSubirCorte == 0 || !frameReset || !s.Adapta) return;
            adSubirCorte = 0;
            if (D5FijoAhora) return;   // (29-11)
            double p95 = stats.LastGpuP95, tope = AdTope;
            if (p95 <= 0 || p95 > tope * 0.70) { Log.Write("Adapta: en el corte de escena ya no sobra grafica: no se sube"); return; }
            Log.Write("Adapta: corte de escena: se sube DLSS 5 ahora");
            AdaptaSubir(p95, tope);
        }

        // (2.1.3, ESCALA) la fila de una clave que solo cambia en Enhanced RT (con / sin, otro nivel): al encender o apagar el RT la
        // combinacion era "nueva" y empezaba al 60 % prudente aunque la de al lado se supiera (13:04:19 "90 -> 60 %", 13:06:20 "100 -> 60 %").
        // Devuelve su % (con RT de mas, 10 menos), o -1
        int AdPctVecina(string k)
        {
            string sinRt = System.Text.RegularExpressions.Regex.Replace(k, @"\|rt[0-9]+$", "");
            bool conRt = sinRt.Length != k.Length;
            int mejor = -1;
            foreach (KeyValuePair<string, AdaptaFila> kv in adTabla)
            {
                if (kv.Value.Pct < 25 || kv.Key == k) continue;
                string o = System.Text.RegularExpressions.Regex.Replace(kv.Key, @"\|rt[0-9]+$", "");
                if (o != sinRt) continue;
                bool oRt = o.Length != kv.Key.Length;
                int v = conRt && !oRt ? kv.Value.Pct - 10 : kv.Value.Pct;
                if (v > mejor) mejor = v;
            }
            return mejor;
        }

        static string AdSinPasadas(string k) { return System.Text.RegularExpressions.Regex.Replace(k, @"\|nr1p[0-9]", "|nr1"); }

        // Clave nueva (otro modo, generacion, captura...): lo aprendido de ella, sin pasar de lo pedido en pasadas
        void AdaptaMirarClave(bool forzar)
        {
            if (adTabla == null) AdaptaCargar();
            string k = AdaptaClaveAhora();
            if (k == adClave && !forzar) return;
            bool nueva = k != adClave;
            string claveAntes = adClave;
            adClave = k; adMal = adBien = 0; adSubida = ""; adSubirCorte = 0;
            if (nueva && s.Nr && s.NrReevalMs > 0) adReevalAt = Clock.Now;   // (2.1.2, PERFILES: AdaptaTick, cuando se quede quieto)
            // (28-11, el usuario: "despues de cambiar ajustes no recalcula para ver si realmente caben mas pasadas de dlss 5, haz que recalcule
            // siempre. y piensa que cada uno tiene ordenador diferente") con ajustes cambiados (adapta_recalcula=<n> nuevo, del lanzador) se
            // olvida lo de esta combinacion -lo aprendido, los techos, "ya no sube", lo que no ayudo- y se empieza por lo PEDIDO: el guardian
            // y adapta miden en este PC y bajan el % y luego las pasadas de una en una hasta lo que quepa
            if (s.AdRecalcula != 0 && s.AdRecalcula != adRecalcVisto && !s.Nr)
            {
                // (sin DLSS 5 no hay nada que medir: la pantalla de carga se va ya)
                adRecalcVisto = s.AdRecalcula;
                CalEmpieza();   // (sin DLSS 5: solo se miran los fps)
            }
            // (2.2.2, ESCALA; log del usuario 05-12 01:32:54: el recalculo se hizo con la clave 4K y 30 ms despues llego la de 1440p, que tomo
            // "lo que cupo la ultima vez: 75 -> 45 %" sin recalcular) la clave que cambia en los primeros 5 s del calculo tras Aplicar es parte de el
            bool reRecalc = nueva && s.Nr && claveAntes.Length > 0 && calActivo && !calCallado && Clock.SinceMs(calDesde) < 5000;
            if ((s.AdRecalcula != 0 && s.AdRecalcula != adRecalcVisto && s.Nr) || reRecalc)
            {
                if (reRecalc && s.AdRecalcula == adRecalcVisto) Log.Write("Adapta: la combinacion cambio durante el calculo (" + claveAntes + " -> " + k + "): se recalcula con la nueva");
                adRecalcVisto = s.AdRecalcula;
                adReevalAt = 0;   // (2.1.2: ya se calcula, con su pantalla)
                AdRecalcular(k);
                AdaptaFila fr;
                // (28-11, 21:24:46 el driver de la grafica se reinicio: Enhanced FG x3 + DLSS 5 empezado al 100 %) se empieza PRUDENTE: lo que
                // cupo la ultima vez con esta combinacion o el 60 %, nunca por encima de lo pedido; el calculo sube solo si sobra (CalTick)
                int inicio = 60;
                // (2.2.2, ESCALA) desde lo CALCULADO (calc=), no desde lo que bajo luego algo puntual (01:06:43, menu abierto: 45 %); las filas de
                // antes, sin calc=, nunca por debajo del 60 % prudente (el guardian, con la pantalla de carga, baja si no cabe)
                if (adTabla.TryGetValue(k, out fr)) { int fp = fr.Calc >= 25 ? Math.Max(fr.Pct, fr.Calc) : Math.Max(fr.Pct, 60); if (fp >= 25) inicio = fp; fr.NoPct = 0; fr.Pasadas = 0; }
                { int techoM = AdTechoMonotono(k, adPedidoPasadas >= 1 ? adPedidoPasadas : s.NrPasses); if (techoM < inicio) inicio = Math.Max(25, techoM); }   // (2.2.1)
                // (29-11, el usuario: "al pasar de 2 a 1 pasada bajo de 80 % a 60 %, y de VFG a Smooth Motion de 45 % a 40 %") era de verdad, no
                // solo el texto: se empezaba por lo aprendido de otro dia o el 60 % y el calculo casi nunca subia con generacion. Ahora, con
                // DLSS 5 en marcha y la misma entrada, se parte de lo que va AHORA y de lo medido: con menos pasadas cabe mas %, con mas, menos
                // (04-12, log del usuario 13:39:46: de DLSS Calidad con RT a Rendimiento, "por lo medido: va al 33 %, p95 18.5 ms" y se quedo en
                // 33 % midiendo luego 9,2 ms de 13,6) lo medido es de la combinacion de ANTES: solo vale si lo unico que cambia son las pasadas
                // (la cuenta de AdInicioMedido). Con otro modelo de DLSS, escalador, RT, generacion... se empieza por su fila, la vecina o el 60 %
                bool soloPasadas = claveAntes.Length > 0 && AdSinPasadas(claveAntes) == AdSinPasadas(k);
                int inicioMedido = soloPasadas ? AdInicioMedido(adPedidoPasadas >= 1 ? adPedidoPasadas : s.NrPasses) : 0;
                if (inicioMedido > 0) inicio = inicioMedido;
                else if (!soloPasadas && fr == null)
                {
                    int vec = AdPctVecina(k);
                    if (vec >= 30) inicio = vec;
                    { int techoM = AdTechoMonotono(k, adPedidoPasadas >= 1 ? adPedidoPasadas : s.NrPasses); if (techoM < inicio) inicio = Math.Max(25, techoM); }
                }
                if (adPedidoPct >= 25) s.NrPct = Math.Min(adPedidoPct, inicio);
                if (adPedidoPasadas >= 1) s.NrPasses = adPedidoPasadas;
                AdNrAlSuelo(null);
                adCambioAt = Clock.Now;
                CalEmpieza();   // (28-11: unos segundos de calculo con aviso; EngineDlss5.cs)
                Log.Write("Adapta: ajustes cambiados: se recalcula en este PC desde lo pedido (" + k + ": DLSS 5 al " + s.NrPct + " %, " + s.NrPasses + " pasada(s))");
                return;
            }
            // (con la misma clave tambien: el lanzador vuelve a mandar lo pedido con cualquier cambio y se volveria a lo pedido)
            AdaptaFila f;
            if (!adTabla.TryGetValue(k, out f))
            {
                // (1.3.6, ESCALA BIDIRECCIONAL) clave que nunca se vio (p. ej. se apago Enhanced RT / VFG que habian bajado el %): se vuelve a lo
                // PEDIDO -el techo-, no se deja el % bajado por la combinacion anterior; si esta tambien pesa, adapta lo vuelve a bajar enseguida
                // (2.2.1, GPU REINICIADA; 03-12 20:50 y 04-12 01:28: al despertar, la misma clave sin fila y DLSS 5 creado con lo PEDIDO, 2 pasadas al
                // 100 % con VFG -> reinicio del driver) tambien con la misma clave: sin nada medido se empieza prudente
                if (s.Nr && (nueva || s.NrPct > Math.Min(adPedidoPct, 60)))
                {
                    int ini = Math.Min(adPedidoPct, 60);
                    // (28-11: una combinacion nueva empieza prudente, al 60 % como mucho; adapta sube si sobra)
                    int vec = AdPctVecina(k);   // (2.1.3: la misma combinacion con / sin RT ya se sabe: de ahi, no del 60 %)
                    if (vec >= 30) { ini = Math.Min(adPedidoPct, vec); Log.Write("Adapta: " + k + " sin fila, pero la misma con otro Enhanced RT cupo al " + vec + " %: se empieza ahi"); }
                    { int techoM = AdTechoMonotono(k, adPedidoPasadas >= 1 ? adPedidoPasadas : s.NrPasses); if (techoM < ini) ini = Math.Max(25, techoM); }   // (2.2.1: nunca mas que con menos trabajo)
                    if (adPedidoPct >= 30 && s.NrPct != ini) { Log.Write("Adapta: combinacion nueva: DLSS 5 " + s.NrPct + " -> " + ini + " % (prudente; lo pedido " + adPedidoPct + " %)"); s.NrPct = ini; adCambioAt = Clock.Now; }
                    if (adPedidoPasadas >= 1 && s.NrPasses < adPedidoPasadas) { s.NrPasses = adPedidoPasadas; adCambioAt = Clock.Now; }
                }
                AdNrAlSuelo(null);   // (1.3.2, FPS: lo pedido, nunca por debajo del suelo de DLSS 5 con esta entrada)
                if (nueva) Log.Write("Adapta: clave nueva " + k + " (se empieza por lo pedido: " + s.Preset + (s.Nr ? ", DLSS 5 al " + s.NrPct + " %" : "") + ")");
                // (1.2.4 ronda 7, EFGFIX: Smooth Motion x4 + DLSS 5 la primera vez, de x4d5_inicio; EngineX4D5.cs). (1.3.1, FPS: tambien con la misma
                // clave -el motor en espera que se despierta con lo de antes: recibia lo pedido, 65 %, y no el 35 % de x4d5_inicio-, y queda guardado)
                X4D5ClaveNueva();
                return;
            }
            List<string> hecho = new List<string>();
            if (!s.ModeloFijo && f.Preset.Length > 0 && f.Preset != s.Preset && AdRango(f.Preset) <= AdRango(TechoPreset) && AdModeloAprendidoVale(f))
            {
                hecho.Add("DLSS " + s.Preset + " -> " + f.Preset);
                s.Preset = f.Preset;
                presetCap[CapKey] = f.Preset;
                adVistoPreset = f.Preset;
            }
            // (2.2.1, ESCALA DETERMINISTA) nunca por encima de lo que cupo con menos pasadas (o sin Enhanced RT): EngineAdaptaMonotono.cs
            int fPct = f.Calc >= 25 ? Math.Max(f.Pct, f.Calc) : f.Pct;   // (2.2.2: lo calculado manda sobre una bajada puntual de despues)
            if (s.Nr && fPct >= 25)
            {
                int techoM = AdTechoMonotono(k, AdPasadasFila(f, Math.Max(1, adPedidoPasadas > 0 ? adPedidoPasadas : s.NrPasses)));
                if (techoM < fPct) { Log.Write("Adapta: " + k + ": lo aprendido (" + fPct + " %) pasa de lo que cupo con menos trabajo (" + techoM + " %): se usa " + techoM + " %"); fPct = techoM; f.Pct = techoM; }
            }
            if (s.Nr && fPct >= 25 && fPct != s.NrPct) { hecho.Add("DLSS 5 " + s.NrPct + " -> " + fPct + " %"); s.NrPct = fPct; }
            // (28-11, "no se porque no se me activan 2 y 3 pasadas de dlss 5") las pasadas quitadas se recordaban para siempre: 1 pasada aunque
            // ya cupieran (otra version, otro juego con la misma clave). Ahora lo aprendido de las pasadas vale 24 h; luego se vuelven a probar
            // (si no caben, el guardian las quita otra vez en ~5 s y lo dice). Y se dice en pantalla aunque los textos esten en No
            if (s.Nr && f.Pasadas >= 1 && f.Pasadas < s.NrPasses)
            {
                DateTime fe;
                bool reciente = DateTime.TryParseExact(f.Fecha, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out fe) && (DateTime.Now - fe).TotalHours < 24;
                if (reciente)
                {
                    hecho.Add("pasadas " + s.NrPasses + " -> " + f.Pasadas);
                    nrAvisoPend = s.NrPasses + " pasadas de DLSS 5 no caben aquí: va con " + f.Pasadas + ". Para usar más, cambia otros ajustes";
                    s.NrPasses = f.Pasadas;
                }
                else Log.Write("Adapta: " + k + ": las pasadas bajadas el " + f.Fecha + " (" + s.NrPasses + " -> " + f.Pasadas + ") se vuelven a probar (mas de 24 h)");
            }
            AdNrAlSuelo(hecho);   // (1.3.2, FPS: lo aprendido de antes -el 25 % a 1440p de la 1.3.1-, al suelo de ahora)
            if (hecho.Count > 0) { adCambioAt = Clock.Now; Log.Write("Adapta: " + k + ": lo que cupo la ultima vez (" + f.Fecha + "): " + string.Join(", ", hecho.ToArray())); }
        }

        // 23-11 (1.2.4 ronda 6, DLSSSR): el techo del modelo es lo PEDIDO (el modelo elegido en el menu o el del plan), y adapta_techo solo lo
        // baja. Antes adapta_techo (escalas_modelo_max=L, lo escribe el plan) mandaba sobre lo pedido y lo aprendido de otra vez SUBIA el
        // modelo: log del usuario 23-11 01:42:37 "DLSS K -> M", 01:43:24 y 02:16:14 "DLSS E -> M" (elegia K o E a 1440p y veia M, el que mas
        // emborronaba al mover la camara). adapta_modelo_sobre_pedido=1 = como antes
        string TechoPreset
        {
            get
            {
                string t = s.AdaptaTecho, pedido = adPedidoPreset.Length > 0 ? adPedidoPreset : s.Preset;
                bool tv = t == "L" || t == "M" || t == "K" || t == "E";
                if (s.AdaptaSobrePedido) return tv ? t : pedido;
                return tv && AdRango(t) < AdRango(pedido) ? t : pedido;
            }
        }

        // 23-11 (1.2.4 ronda 6, DLSSSR): el modelo de la fila solo vale si fue una BAJADA desde lo que se pedia entonces y ahora se pide eso
        // o algo mas caro (entonces tampoco cabria). La fila guarda el modelo que habia cada vez que cambia algo (tambien el % de DLSS 5): con
        // E elegido la fila decia E y al elegir M se ponia E (log de la prueba 23-11 03:23:33 "DLSS M -> E"; y al reves 03:27:08 "E -> M").
        // Las filas de antes (sin pedido=) no cambian el modelo (si no cabe, lo baja AutoPresetTick como siempre).
        // adapta_modelo_sobre_pedido=1 = como antes
        bool AdModeloAprendidoVale(AdaptaFila f)
        {
            if (s.AdaptaSobrePedido) return true;
            string pedido = adPedidoPreset.Length > 0 ? adPedidoPreset : s.Preset;
            if (f.Pedido.Length == 0) return false;
            // 23-11 (1.2.4 ronda 7, SRBLUR): y solo las filas con bajada=1 (las de antes de AutoPresetEspera podian llevar una bajada falsa,
            // por el pico de rehacer DLSS 5: "preset=K pct=80 pedido=M" del 23-11 12:10-12:11; EngineSrBlur.cs)
            if (!f.Bajada) return false;
            return AdRango(f.Preset) < AdRango(f.Pedido) && AdRango(f.Pedido) <= AdRango(pedido);
        }

        // (1.3.2, FPS; el usuario: "el dlss 5 a 1440p evita que sea menor que 33%") el % de DLSS 5 pedido o aprendido, nunca por debajo del
        // suelo con la entrada que va a haber (NrSueloPara, EngineEscalera.cs: 4K 25 %, 1440p 33 %, 1080p 44 %)
        void AdNrAlSuelo(List<string> hecho)
        {
            if (!s.Nr) return;
            int iw, ih;
            AdaptaEntradaPrevista(out iw, out ih);
            int su = NrSueloPara(iw);
            if (s.NrPct >= su) return;
            if (hecho != null) hecho.Add("DLSS 5 " + s.NrPct + " -> " + su + " % (su suelo con " + iw + "x" + ih + ")");
            else Log.Write("Adapta: DLSS 5 al " + s.NrPct + " % pedido, por debajo de su suelo con " + iw + "x" + ih + ": al " + su + " %");
            s.NrPct = su;
        }

        bool AdaptaBajar(double p95, double tope)
        {
            int suelo = NrSuelo;   // (1.3.2, FPS)
            // (28-11) lo que el guardian ya vio que no ayuda (EngineDlss5.cs, Dlss5GuardEficaz) tampoco se baja aqui
            bool pctNo = nrNoAyuda.Contains(CapKey + "|pct"), pasNo = nrNoAyuda.Contains(CapKey + "|pasadas");
            if (pctNo && s.NrPct > suelo && adSubida != "pct") suelo = s.NrPct;
            if (pasNo && s.NrPct <= suelo && s.NrPasses > 1 && adSubida != "pasadas") return false;
            if (AdNrActivo && (s.NrPct > suelo || s.NrPasses > 1))
            {
                if (adSubida == "pasadas" && Clock.SinceMs(adSubidaAt) < 40000 && adSubidaDe >= 1 && adSubidaDe < s.NrPasses)
                {
                    // (28-11) la pasada que se acaba de devolver no cabe: fuera y no se vuelve a probar en esta sesion con esta combinacion
                    adPasNo.Add(adClave + "|" + s.NrPasses);
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: DLSS 5 con {0} pasadas no cabe (p95 {1:0.0} ms, tope {2:0.0}): vuelve a {3}", s.NrPasses, p95, tope, adSubidaDe));
                    s.NrPasses = adSubidaDe;
                }
                else if (adSubida == "pct" && Clock.SinceMs(adSubidaAt) < 40000 && adSubidaDe >= suelo && adSubidaDe < s.NrPct)
                {
                    // la subida de hace nada no cupo: techo y de vuelta a lo de antes (que si cabia)
                    AdaptaTecho("pct", s.NrPct);
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: DLSS 5 al {0} % -> {1} % (p95 {2:0.0} ms, tope {3:0.0})", s.NrPct, adSubidaDe, p95, tope));
                    s.NrPct = adSubidaDe;
                }
                else if (s.NrPct > suelo)
                {
                    int antes = s.NrPct;
                    // 22-11 (1.2.4 DLSS5Q): de una vez hasta lo que cabe (como la subida), no -10 cada 2 s: cada cambio rehace DLSS 5 (paron de
                    // 0,15-0,3 s y otro aspecto) y el usuario vio 65 -> 55 -> 45 en 10 s (21:29:55-21:30:05). Prudente: el 30 % del tiempo de
                    // grafica no depende del % (generacion, vectores...) y lo demas va con el cuadrado del %; al menos -10, como mucho -40
                    double fijo = p95 * 0.3, varia = p95 - fijo, obj = tope * 0.92;
                    int sig = antes - 10;
                    if (s.NrSuave)   // (dlss5_suave=0: -10 como en la 1.2.4)
                    for (int t = antes - 10; t >= Math.Max(suelo, antes - 40); t -= 5) { sig = t; if (fijo + varia * (t * (double)t) / (antes * (double)antes) <= obj) break; }
                    if (ModeloAntesQueD5(Math.Max(suelo, sig), "adapta")) { adSubida = ""; adCambioAt = Clock.Now; AdaptaGuardarFila(); return true; }   // (28-11)
                    s.NrPct = Math.Max(suelo, sig);
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: no cabe (grafica p95 {0:0.0} ms, tope {1:0.0}): DLSS 5 al {2} % -> {3} %", p95, tope, antes, s.NrPct));
                }
                else
                {
                    s.NrPasses--;
                    AvisoPasadas(s.NrPasses + 1, s.NrPasses);   // (28-11)
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: no cabe ni al {3} % (p95 {0:0.0} ms, tope {1:0.0}): DLSS 5 con {2} pasada(s)", p95, tope, s.NrPasses, suelo));
                }
                adSubida = ""; adCambioAt = Clock.Now; adBajadas.Add(adClave);   // (1.3.13: tras bajar ya no se vuelve a subir)
                AdaptaGuardarFila();
                return true;
            }
            return false;   // (el modelo lo baja AutoPresetTick, como siempre)
        }

        void AdaptaSubir(double p95, double tope)
        {
            // (29-11) con generacion no se sube nada si la grafica ENTERA (NVML) va por encima del 85 %: el p95 del motor no ve la generacion
            // (01:10:36: colgada con Enhanced FG + DLSS 5 al 90 %)
            bool gen = (s.Efg >= 2 && EfgWanted()) || s.Fg || s.VfgMult >= 2;
            int usoA = GpuUsoMax(3000);
            if (gen && usoA >= 85) return;
            // (29-11, 01:37:14 colgada 6 s despues de que adapta subiera DLSS 5 75 -> 90 -> 100 % jugando con Enhanced FG) con generacion, jugando
            // no se sube nada: lo que cabe se decide en la pantalla de carga (CalTick); bajar si. adapta_sube_con_gen=1 = como antes
            if (gen && !s.AdSubeConGen) return;
            if (GpuFrenada || VramJusta) return;   // (2.2.1, EngineFrenoGpu.cs)
            AdaptaFila f;
            adTabla.TryGetValue(adClave, out f);
            // 0) (28-11, "DLSS 5 solo funciona con 1 pasada") las pasadas que se quitaron no volvian nunca: se aprendian (pasadas=1 en
            // scales_engine.txt) y AdaptaSubir solo subia el % y el modelo, asi que con 2-3 pasadas pedidas quedaba 1 para siempre en esa
            // combinacion. Ahora vuelven, de una en una y hasta las pedidas, si la cuenta prudente cabe (el 30 % de la grafica no depende de
            // las pasadas, el resto va con ellas) y sin que esta sesion haya visto ya que esa subida no cabia (adPasNo)
            if (AdNrActivo && adPedidoPasadas > s.NrPasses && nrPasses >= 1 && !adPasNo.Contains(adClave + "|" + (s.NrPasses + 1)))
            {
                int to = s.NrPasses + 1;
                double prevP = p95 * 0.3 + p95 * 0.7 / nrPasses * to;
                if (prevP <= tope * 0.85)
                {
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: sobra grafica (p95 {0:0.0} ms de {1:0.0}; con {2} pasadas, unos {3:0.0}): DLSS 5 vuelve a {2} pasadas", p95, tope, to, prevP));
                    adSubida = "pasadas"; adSubidaAt = Clock.Now; adSubidaDe = s.NrPasses;
                    s.NrPasses = to; adCambioAt = Clock.Now;
                    AdaptaGuardarFila();
                    return;
                }
            }
            // 1) el % de DLSS 5 (hasta 100 o el techo aprendido)
            // 22-11 (1.2.3, MOTOR5): cada cambio del % rehace la DLSSNR a otro tamaño y eso PARA la imagen ~0,2 s (medido: 226 ms del
            // "sobra grafica" al "creado", la peor imagen 220 ms; RTX 4060 Ti, 4K). Antes +5 cada 20 s: 65 -> 70 -> 75... un paron cada paso.
            // Ahora de una vez hasta lo que cabe segun la cuenta prudente (como mucho +adapta_dlss5_paso, de serie 15) y tras
            // adapta_dlss5_sube_s (45) seguidos sobrando: casi siempre un solo paron, y la proxima vez ya se empieza ahi (lo aprendido)
            if (AdNrActivo && s.NrPct < 100 && !AdNrCerrado)
            {
                int sig = Math.Min(100, s.NrPct + 5);
                for (int t = s.NrPct + 10; t <= Math.Min(100, s.NrPct + Math.Max(5, s.AdaptaNrPaso)); t += 5)
                {
                    if (f != null && f.NoPct > 0 && t >= f.NoPct) break;
                    if (p95 * (t * t) / (double)(s.NrPct * s.NrPct) > tope * 0.85) break;
                    sig = t;
                }
                double prev = p95 * (sig * sig) / (double)(s.NrPct * s.NrPct);   // (prudente: como si todo el tiempo fuera de DLSS 5)
                if ((f == null || f.NoPct == 0 || sig < f.NoPct) && prev <= tope * 0.85)
                {
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: sobra grafica (p95 {0:0.0} ms de {1:0.0}): DLSS 5 al {2} % -> {3} %", p95, tope, s.NrPct, sig));
                    adSubida = "pct"; adSubidaAt = Clock.Now; adSubidaDe = s.NrPct;
                    s.NrPct = sig; adCambioAt = Clock.Now;
                    AdaptaGuardarFila();
                    return;
                }
            }
            // 2) el modelo de DLSS SR, hacia el techo
            if (!s.ModeloFijo && dlssOk && scalerNow == "dlss" && (inW != outW || inH != outH) && AdRango(s.Preset) < AdRango(TechoPreset))
            {
                string sig = AdOrden[Math.Min(AdOrden.Length - 1, AdRango(s.Preset) + 1)];
                double prev = p95 * AdCoste(sig) / AdCoste(s.Preset);
                if ((f == null || f.NoPreset.Length == 0 || AdRango(sig) < AdRango(f.NoPreset)) && prev <= tope * 0.85)
                {
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: sobra grafica (p95 {0:0.0} ms de {1:0.0}): DLSS {2} -> {3}", p95, tope, s.Preset, sig));
                    adSubida = "preset"; adSubidaAt = Clock.Now; adSubidaDePreset = s.Preset;
                    s.Preset = sig; presetCap[CapKey] = sig; adVistoPreset = sig; adCambioAt = Clock.Now;
                    AdaptaGuardarFila();
                }
            }
        }

        // Una subida que no cupo: ese valor no se vuelve a probar con esta clave (y se vuelve al de antes)
        void AdaptaTecho(string que, object valor)
        {
            AdaptaFila f = Fila();
            if (que == "pct") { f.NoPct = (int)valor; Log.Write("Adapta: DLSS 5 al " + f.NoPct + " % no cabe aqui: no se vuelve a probar (" + adClave + ")"); }
            else { f.NoPreset = (string)valor; Log.Write("Adapta: DLSS " + f.NoPreset + " no cabe aqui: no se vuelve a probar (" + adClave + ")"); }
            adSubida = "";
        }

        // ---- (fusion 20-11) El guardian de DLSS 5 de Prisma (CIERRES: EngineDlss5.cs, Dlss5GuardTick) y esto, sin pelearse ni oscilar:
        //  - Un solo tope (AdTope) para los dos.
        //  - El guardian es el FRENO DE EMERGENCIA: grafica p95 > 1,6 x tope 2 s o > 1,15 x tope 5 s -> una pasada menos o el % a 75 / 50
        //    de golpe. Esto (adapta) es el ajuste fino: > tope 2 s -> -10 puntos (hasta 25) y luego una pasada; sobra 20 s -> +5.
        //  - Muy por encima (> 1,6 x tope) y con el guardian aun pudiendo bajar, adapta no baja: lo hace el (AdGuardianDelante).
        //  - Lo que baja el guardian (con adapta=1) no se queda en sus topes de la sesion (nrPassCap / nrPctCap: adapta no los ve y sus subidas
        //    no harian nada por encima de ellos, creyendo que si) sino aqui (AdaptaFreno): s.NrPasses / s.NrPct (lo que se pinta), la fila
        //    aprendida (pasadas y %, y el % que no cupo como techo no_pct: no se vuelve a probar) y 8 s sin juzgar (AutoPresetTick tampoco
        //    baja el modelo ese segundo). Un solo estado, recordado para la proxima vez; adapta sube despacio desde ahi sin llegar al techo.
        //  - Cada cambio de cualquiera de los dos recrea DLSS 5 (otro tamaño u otras pasadas): el guardian no juzga en 5 s y adapta en 8 s.
        //  - Sin adapta (adapta=0, escalas_adaptables=0 en el ini): el guardian como en Prisma (sus topes, solo esa sesion del motor).
        bool AdGuardianDelante(double p95, double tope)
        {
            if (!s.Dlss5Guard || !AdNrActivo || p95 <= tope * 1.6) return false;
            int cur = nrW >= inW ? 100 : (int)Math.Round(100.0 * nrW / Math.Max(1, inW));
            return nrPasses > 1 || cur > NrSuelo;   // (28-11: el suelo de la entrada, no el 50 % fijo)
        }

        // Desde Dlss5GuardTick, justo despues de poner su tope (capKey = CapKey)
        // (2.1.3) transitorio = frenado solo por la grafica entera llena (el motor cabia): vale para la sesion, no se aprende ni deja techo
        void AdaptaFreno(string capKey, double p95, double tope, bool transitorio)
        {
            if (!s.Adapta) return;
            try
            {
                if (adTabla == null) AdaptaCargar();
                if (adPedidoPreset.Length == 0) { adPedidoPreset = s.Preset; adPedidoPct = s.NrPct; adPedidoPasadas = s.NrPasses; adVistoPreset = s.Preset; }
                AdaptaMirarClave(false);
                int c, pasAntes = s.NrPasses, pctAntes = Math.Max(30, Math.Min(100, s.NrPct));
                if (nrPassCap.TryGetValue(capKey, out c)) { nrPassCap.Remove(capKey); if (c < s.NrPasses) s.NrPasses = Math.Max(1, c); }
                if (nrPctCap.TryGetValue(capKey, out c)) { nrPctCap.Remove(capKey); if (c < pctAntes) s.NrPct = Math.Max(NrSuelo, c); }
                AdaptaFila f = Fila();
                if (!transitorio && s.NrPct < pctAntes && (f.NoPct == 0 || pctAntes < f.NoPct)) f.NoPct = pctAntes;
                if (adSubida == "pct") adBajadas.Add(adClave);   // (1.3.13: la subida de hace nada no cabia: ya no se vuelve a subir)
                if (adSubida == "pasadas" && s.NrPasses < pasAntes) adPasNo.Add(adClave + "|" + pasAntes);   // (28-11: la pasada devuelta no cabia)
                adMal = adBien = 0; adSubida = ""; adCambioAt = Clock.Now; overSecs = 0;   // (el freno baja de golpe: dentro del plazo aun puede afinar hacia arriba, por debajo del techo)
                if (!transitorio) AdaptaGuardarFila();
                if (Clock.SinceMs(adVueltaAt) < 25000) { adVueltaNo.Add(adClave); Log.Write("Adapta: la vuelta a la escala buena de " + adClave + " no cabia: ya no se vuelve a intentar en esta sesion"); }
                Log.Write(string.Format(CultureInfo.InvariantCulture, "Adapta: freno del guardian de DLSS 5 (p95 {0:0.0} ms, tope {1:0.0}): {2} pasada(s) al {3} % -> {4} al {5} %; " +
                    "{6} {7}{8}", p95, tope, pasAntes, pctAntes, s.NrPasses, s.NrPct, transitorio ? "solo esta sesion (la grafica entera llena, el motor cabia):" : "queda como lo aprendido de", adClave, f.NoPct > 0 ? " (techo: menos del " + f.NoPct + " %)" : ""));
            }
            catch (Exception ex) { Log.Error("Adapta (freno del guardian)", ex); }
        }

        AdaptaFila Fila()
        {
            AdaptaFila f;
            if (!adTabla.TryGetValue(adClave, out f)) { f = new AdaptaFila(); adTabla[adClave] = f; }
            return f;
        }

        void AdaptaGuardarFila()
        {
            if (adClave.Length == 0) return;
            AdaptaFila f = Fila();
            // (2.2.1 r2) con el freno de la grafica en esta sesion lo bajado es por seguridad, no lo que cabe: no se guarda por debajo de lo
            // aprendido (el 04-12 12:04 quedo "pct=25" en vez de 60 y la monotonia lo paso a las filas de 2 pasadas / RT)
            if (gpuFrenoSesion && s.Nr && f.Pct > 0 && (s.NrPct < f.Pct || s.NrPasses < f.Pasadas)) return;
            f.Preset = s.Preset;
            f.Pedido = adPedidoPreset.Length > 0 ? adPedidoPreset : s.Preset;   // (23-11 DLSSSR)
            f.Bajada = AdRango(f.Preset) < AdRango(f.Pedido);   // (23-11 ronda 7, SRBLUR)
            f.Pct = s.Nr ? s.NrPct : f.Pct;
            f.Pasadas = s.Nr ? s.NrPasses : f.Pasadas;
            f.Fecha = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            AdaptaEscribir();
        }

        string AdRuta { get { return Program.DataPath(s.AdaptaFichero.Length > 0 ? s.AdaptaFichero : "scales_engine.txt"); } }

        void AdaptaCargar()
        {
            adTabla = new Dictionary<string, AdaptaFila>();
            try
            {
                string r = AdRuta;
                if (!File.Exists(r)) return;
                foreach (string raw in File.ReadAllLines(r))
                {
                    if (raw.Length == 0 || raw[0] == '#') continue;
                    string[] c = raw.Split('\t');
                    if (c.Length < 2) continue;
                    AdaptaFila f = new AdaptaFila();
                    for (int i = 1; i < c.Length; i++)
                    {
                        int eq = c[i].IndexOf('=');
                        if (eq <= 0) continue;
                        string k = c[i].Substring(0, eq), v = c[i].Substring(eq + 1);
                        int n; int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                        switch (k)
                        {
                            case "preset": f.Preset = v; break;
                            case "pct": f.Pct = n; break;
                            case "pasadas": f.Pasadas = n; break;
                            case "no_preset": f.NoPreset = v; break;
                            case "pedido": f.Pedido = v; break;   // (23-11 DLSSSR)
                            case "bajada": f.Bajada = n == 1; break;   // (23-11 ronda 7, SRBLUR)
                            case "no_pct": f.NoPct = n; break;
                            case "calc": f.Calc = n; break;   // (2.2.2)
                            case "fecha": f.Fecha = v; break;
                        }
                    }
                    adTabla[c[0]] = f;
                }
                Log.Write("Adapta: " + adTabla.Count + " clave(s) aprendidas en " + r);
            }
            catch (Exception ex) { Log.Error("Adapta: leyendo " + AdRuta, ex); }
        }

        void AdaptaEscribir()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# ConsoleEnhancer: escalas del motor que caben en este PC (las ajusta el motor solo; borrar este fichero = empezar de cero)");
                sb.AppendLine("# clave (grafica+driver|modo|generacion|Smooth Motion|captura|entrada|salida|DLSS 5 y pasadas) <TAB> lo que cupo <TAB> lo que no");
                foreach (KeyValuePair<string, AdaptaFila> kv in adTabla)
                {
                    AdaptaFila f = kv.Value;
                    sb.Append(kv.Key).Append("\tpreset=").Append(f.Preset);
                    if (f.Pct > 0) sb.Append("\tpct=").Append(f.Pct.ToString(CultureInfo.InvariantCulture));
                    if (f.Pasadas > 0) sb.Append("\tpasadas=").Append(f.Pasadas.ToString(CultureInfo.InvariantCulture));
                    if (f.NoPreset.Length > 0) sb.Append("\tno_preset=").Append(f.NoPreset);
                    if (f.Pedido.Length > 0) sb.Append("\tpedido=").Append(f.Pedido);   // (23-11 DLSSSR)
                    if (f.Bajada) sb.Append("\tbajada=1");   // (23-11 ronda 7, SRBLUR)
                    if (f.NoPct > 0) sb.Append("\tno_pct=").Append(f.NoPct.ToString(CultureInfo.InvariantCulture));
                    if (f.Calc > 0) sb.Append("\tcalc=").Append(f.Calc.ToString(CultureInfo.InvariantCulture));   // (2.2.2)
                    sb.Append("\tfecha=").Append(f.Fecha).AppendLine();
                }
                string r = AdRuta;
                string tmp = r + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(r)) File.Delete(r);
                File.Move(tmp, r);
            }
            catch (Exception ex) { Log.Error("Adapta: guardando " + AdRuta, ex); }
        }
    }
}
