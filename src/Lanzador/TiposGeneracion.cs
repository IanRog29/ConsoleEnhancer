// TiposGeneracion.cs - 23-11-2026 (1.2.4 ronda 6, agente QUITAFG). C# 5
//
// El usuario: "como el dlss fg va fatal, directamente quitalo" y "Quita los xess 3x y 4x que no funcionan bien y que haya pa elegir frame
// gens y ya (da a elegir entre xefg, smooth motion (los que pueden usarlo) y fsr frame generation)".
//
// - Los tipos de generacion que quedan (siempre x2; los multiplicadores x3 / x4 ya no existen):
//     smooth = NVIDIA Smooth Motion, la del driver (perfil de NVIDIA del motor o de Magpie.exe). Solo donde se puede: RTX 40 / 50 con el driver
//              que la da (Deteccion\Gpu.cs: f.SmoothMotion -> el plan la pone en generacion_lista_60 / _30) y nunca con la tele a 119,88 Hz ni si
//              el driver no deja ponerla (NvProfiles.SmoothBroken / EngineSmoothBroken)
//     xess   = XeSS FG (libxess_fg.dll + libxell.dll de xess\, la release oficial de Intel): el motor
//     fsr3   = FSR 3 FG (amd_fidelityfx_framegeneration_dx12.dll de fsr\, la release oficial de AMD): el motor
//   Y "sin generacion" (el boton de captura, la fila Generacion del menu de ajustes, la bandeja).
// - De serie (Deteccion\Plan.cs): Smooth Motion en RTX 40 / 50 (lo que el usuario dice que va mejor); XeSS FG en Intel Arc; FSR 3 FG en lo demas.
// - (1.3.1, AJUSTES; el usuario: "El xefg quitalo de momento") XeSS FG ya no se ofrece como tipo: ni en el menu, ni en L3, ni en las listas
//   generacion_lista_*, ni de reserva ni como salida automatica (GenParecida, FpsBajo, caidas). Lo guardado con xess (perfiles, L3, el menu)
//   pasa al mas parecido de este PC (en RTX 40 / 50 Smooth Motion; XeSS FG era siempre x2: el mismo multiplicador) -AjustesPc.PonerAlDia, y
//   ParsePick por si acaso-; donde el plan lo ponia de serie (Intel Arc, otras), va el mas parecido (Enhanced FG). Smooth Motion x4 SIGUE
//   usando por dentro XeSS FG x2 del motor (XessMotorPuede, SmoothX4.cs): no es una opcion. generacion_xess=1 lo vuelve a poner.
// - Lo guardado de antes con dlss (DLSS FG) o vfg (NVIDIA VFG) -ini generacion_tipo*, games\framegen_type.txt, la columna 10 de
//   games\profiles.txt- pasa al mas parecido de este PC (GenEnVezDeDlss: el primero de la lista del selector que puede ir; en NVIDIA RTX
//   40 / 50, Smooth Motion). Los multiplicadores guardados (x3 / x4 de la columna 10, games\framegen_mult.txt) se leen y se tiran: va el
//   mismo tipo a x2. El resto de cada perfil no cambia.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        // (1.2.4 ronda 6, QUITAFG) las claves de lo que ya no existe (DLSS FG, los multiplicadores x3 / x4, la generacion propia del motor,
        // dlssg_sm86): un ini de antes las trae; se aceptan sin hacer nada (ni "clave desconocida" en el log). La puesta al dia del ini
        // (Ce.ActualizarIni, ClavesQuitadas) las quita
        public static readonly string[] ClavesRetiradas = {
            "fg_dlss_flujo_4k", "fg_dlss_flujo_calidad_4k", "fg_dlss_flujo_4k_multi", "fg_dlss_vectores", "fg_dlss_flujo_calidad_60",
            "fg_flujo_30", "fg_flujo_60", "fg_flujo_calidad", "fg_flujo_calidad_60", "dlss_fg_preset", "magpie_dlssfg_ritmo_vsync", "magpie_dlssfg_lite",
            "magpie_vrr_60_fg", "magpie_sigue_fuente_60_fg", "dxgi_30_fg", "dxgi_30_vfg",
            "motor_generacion_60", "motor_generacion_30", "generacion_60", "modo30_generacion", "generacion_multiplicador", "dlssg_solo_magpie",
            "xess_fg_x4", "xess_fg_multi_cabe", "xess_fg_fijo", "xess_fg_multi_uso", "escala_coste_xess_compat", "generacion_dlss5_minimo",
            "escala_coste_dlss_fg", "escala_coste_dlss_fg_mas", "escala_credito_fijo_dlss",
            "motor_fg_propia", "motor_xefg_propia", "motor_propia_dlss5", "prueba_multiplicador_hz", "motor_dlss5_pasadas",
            // (fase 2, sin Magpie: las de Magpie que ya no lee nadie; dlss5_sin_telon_puente se queda: deja el relevo entre motores)
            "magpie_actualizar", "magpie_arranque_max_s", "magpie_captura", "magpie_origen", "magpie_repetidas", "magpie_ritmo_ntsc", "magpie_cola_cpu",
            "magpie_sm_vaciar_auto", "magpie_sm_vaciar_log", "magpie_sm_vaciar_ms", "magpie_sm_vaciar_objetivo", "magpie_sm_vaciar_partido",
            "magpie_sm_vaciar_real", "magpie_sm_vaciar_real_alto", "magpie_sm_vaciar_real_ganancia", "magpie_sm_vaciar_real_objetivo",
            "magpie_sm_vaciar_tras_ms", "magpie_sm_vaciar_umbral", "pasadas_vigilancia", "pasadas_vigilancia_imagen", "pasadas_vigilancia_imagen_pct",
            "pasadas_vigilancia_imagen_umbral", "pasadas_vigilancia_prueba", "pasadas_vigilancia_reinicios", "puente_ligero",
            "telon_esperar_magpie_max_ms", "rtx_hdr_metodo",
            // (SINMPV / INTEGRA6: las de mpv, que ya no se abre)
            "mpv_path", "test_mpv_args", "mpv_cola_ms", "mpv_cscale", "mpv_sin_marco", "captura_png",
            // (1.3.2, FPS: Smooth Motion x4 quitado; smooth_x4=1 se lee antes -CeParseSmoothX4- para pasarlo a x2 y decirlo)
            "smooth_x4", "smooth_x4_dlss5" };
        // (fase 2) y todas las magpie_* (ritmo, VRR, cola, nitidez... de Magpie: ninguna la lee ya nadie)
        public static bool ClaveRetirada(string key)
        {
            string k = (key ?? "").Trim().ToLowerInvariant();
            return k.StartsWith("magpie_") || Array.IndexOf(ClavesRetiradas, k) >= 0 || ClaveRetiradaPuente(k);
        }

        // (2.1.0) Fuera Remote Play y los puentes de mando (PS5, Xbox, Switch 2), la prediccion de camara (Timewarp 2D, Ultra Low Latency FG,
        // el stick en la baja latencia), el auto-encendido y el mapa de mando unico: sus claves, si siguen en un ini de antes, no hacen nada
        // (ni "clave desconocida" en el registro)
        static readonly string[] ClavesRetiradasPuente = {
            "consola_menu", "xbox_remote_hz", "xbox_rp_url", "bt_audio_ruta", "encender_vigia", "encender_espera_s", "s2_ounce_exe", "s2_ounce_puerto",
            "ounce_exe", "ps5_tactil_filtro", "efg_lat_mando", "efg_lat_mando_r2", "efg_lat_puente" };
        static bool ClaveRetiradaPuente(string k)
        {
            return k == "umap" || k.StartsWith("umap_") || k == "timewarp" || k.StartsWith("timewarp_") || k == "efg_ull" || k.StartsWith("efg_ull_") ||
                   Array.IndexOf(ClavesRetiradasPuente, k) >= 0;
        }

        public static readonly string[] TiposGen = { "smooth", "xess", "fsr3", "efg", "vfg" };   // (1.2.4 ronda 6, ENHANCED: + Enhanced FG, EnhancedFg.cs)
        public static bool TipoGen(string t) { return t == "smooth" || t == "xess" || t == "fsr3" || t == "efg" || t == "vfg"; }

        // Lo que va en lugar de DLSS FG / NVIDIA VFG en lo guardado (ParsePick); "" = lo del ini (hasta que Config.Load lo calcula)
        public static volatile string GenEnVezDeDlss = "";

        // ---- XeSS FG con la ventana de 1080p (19-11, Magpie de antes: "no arranca, 0 imagenes"). xess_fg_1080=1 (de serie): se ofrece y se
        // usa (Magpie 0.6.12, medido el 22-11: 59 imagenes/s). Con 0, como antes: no se ofrece a 1080p
        public static volatile bool XessFg1080 = true;
        // (1.2.4 ronda 7, FGREAL; el usuario tras probarla con su PS5: "Fsr 3 fg ... un verdadero desastre (fallos visuales, muy poca fluidez)",
        // "fsr fg x2 y x4 un desastre en casi todo"; y el coordinador: si no se puede salvar, fuera del menu). FSR 3 FG (x2 de AMD y x3 / x4 de
        // CeFsrFg) ya no se ofrece: ni en el menu, ni en L3, ni de reserva; un perfil o un ini con fsr3 pasa al mas parecido (y se dice por que).
        // generacion_fsr3=1 lo vuelve a poner (como opcion experimental, al final)
        // (1.3.5 ronda 13, el usuario: "xefg y fsr fg siguen sin aparecer"): de serie vuelven a ofrecerse cuando esta su DLL (fsr\); generacion_fsr3=0 las quita
        // (2.2.0, el usuario: "no me sale la opcion de FSR FG" -con NVIDIA-) no era por la grafica: FSR 3 FG es de AMD pero va en cualquiera (el
        // motor la presenta con su propia cola en NVIDIA tambien). Lo de 1.3.5 ronda 13 ("de serie vuelven a ofrecerse") nunca llego al codigo:
        // seguia en false y generacion_fsr3 solo la encendia con "1". Ahora de serie se ofrece con su DLL en fsr\ (al final de la lista, como
        // experimental); generacion_fsr3=0 la quita
        // (2.2.1 r3, el usuario: "pues si va asi de mal mejor quitalo el 3.1"; medido con sus partidas grabadas: alrededor del personaje
        // ~1 de cada 4 bloques roto, y sin los datos del juego no mejora mas) fuera otra vez de serie; generacion_fsr3=1 la vuelve a poner.
        // Lo guardado con ella pasa al mas parecido (GenEnVezDeDlss), en AMD a Enhanced FG
        public static volatile bool FsrFgOfrecer = false;
        // (1.3.1, AJUSTES) XeSS FG como tipo elegible (menu, L3, de serie, reserva): quitada de momento. generacion_xess=1 la vuelve a poner
        // (1.3.5 ronda 13) de serie se ofrece cuando estan sus DLL (xess\) y el motor la sabe; generacion_xess=0 la quita
        public static volatile bool XessFgOfrecer = true;
        // (1.3.5, FG) NVIDIA VFG (Video Frame Generation del Video Effects SDK, RTX; x2 / x3 / x4: src\Motor\Engine\EngineFgVfx.cs). Vuelve como tipo
        // SOLO si el usuario tiene las DLL del SDK (NVVideoEffects.dll, NVCVImage.dll y nvVFXVideoFrameGeneration.dll en vfx\ junto a la app, en la
        // instalacion de NVIDIA o en vfx_dir=): la licencia del SDK no deja repartirlas, no van en el paquete. VfgMotorListo = el motor ya sabe
        // presentarla (los enganches de INTEGRACION_2.md puestos): hasta entonces no se ofrece aunque esten las DLL. generacion_vfg=0 la quita.
        public const bool VfgMotorListo = true;   // (1.3.5 ronda 13, INTEGRA: el presentador de VFG esta cableado -EngineFgVfgPres.cs- y compila)
        public static volatile bool VfgOfrecer = true;
        public static volatile string VfgDirIni = "";
        // La carpeta con el SDK ("" = no esta): lo que NVIDIA pone al instalar el SDK o lo que deja el usuario
        public static string VfgDir()
        {
            try
            {
                List<string> c = new List<string>();
                if (VfgDirIni.Length > 0) foreach (string d in VfgDirIni.Split(';')) if (d.Trim().Length > 0) c.Add(d.Trim());
                c.Add(Path.Combine(Paths.AppDir, "vfx"));
                // (1.3.6, VFG: reservas -junto al motor, en engine\vfx, junto al ejecutable que corre y en los datos del PC-)
                c.Add(Path.Combine(Paths.AppDir, @"engine\vfx")); c.Add(Path.Combine(Paths.AppDir, "engine"));
                try { c.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vfx")); } catch { }
                try { c.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\vfx")); } catch { }
                string pf = Environment.GetEnvironmentVariable("ProgramFiles");
                if (!string.IsNullOrEmpty(pf)) { c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects\bin")); c.Add(Path.Combine(pf, @"NVIDIA Corporation\NVIDIA Video Effects")); }
                foreach (string d in c)
                {
                    if (!Directory.Exists(d) || !File.Exists(Path.Combine(d, "NVVideoEffects.dll")) || !File.Exists(Path.Combine(d, "NVCVImage.dll"))) continue;
                    if (File.Exists(Path.Combine(d, "nvVFXVideoFrameGeneration.dll")) || File.Exists(Path.Combine(d, @"features\nvvfxvideoframegeneration\bin\nvVFXVideoFrameGeneration.dll"))
                        || File.Exists(Path.GetFullPath(Path.Combine(d, @"..\features\nvvfxvideoframegeneration\bin\nvVFXVideoFrameGeneration.dll")))) return d;
                }
            }
            catch { }
            return "";
        }
        public static bool VfgPuede() { return VfgMotorListo && VfgOfrecer && MotorFgSabe("vfg") && !Ce.NoNvidia && VfgDir().Length > 0; }
        public static bool XessNo1080(string videoSize) { return !XessFg1080 && WindowFor(videoSize) == "1920x1080"; }

        public bool CeParseTipos(string key, string val)
        {
            switch (key)
            {
                case "xess_fg_1080": XessFg1080 = val.Trim() != "0"; return true;
                case "generacion_fsr3": FsrFgOfrecer = val.Trim() == "1"; return true;   // (1.2.4 ronda 7, FGREAL; 2.2.0: de serie si; 2.2.1 r3: de serie no)
                case "generacion_xess": XessFgOfrecer = val.Trim() == "1"; return true;   // (1.3.1, AJUSTES: de serie 0)
                case "generacion_vfg": VfgOfrecer = val.Trim() != "0"; return true;   // (1.3.5, FG: de serie 1, pero solo con las DLL del SDK y el motor listo)
                case "vfg_fallo_aviso": VfgFalloAviso = val.Trim() != "0"; return true;   // (29-11, MotorFg.cs)
                case "vfx_dir": VfgDirIni = val.Trim(); return true;   // (1.3.5, FG: la carpeta del SDK de NVIDIA Video Effects)
                case "efg_multi_dlss5": EfgMultiDlss5 = val.Trim() != "0"; return true;   // (1.2.4 ronda 7, EFGFIX: de serie 1)   // (1.2.4 ronda 7, INTEGRA7: Enhanced FG x3 / x4 tambien con DLSS 5, EnhancedFg.cs)
            }
            return CeParseXefgm(key, val) || CeParseMultiFsr(key, val) || CeParseBateria(key, val);   // (29-11: aviso_bateria*, BateriaMandos.cs)   // (1.2.4 ronda 6, FGMULTI: motor_fsr_multi*, MultiFsr.cs)   // (motor_xefg_dlss5: XefgMotor.cs. 1.2.4 ronda 6: proteccion* -Proteccion.cs, la de Magpie- fuera, ClavesRetiradas)
        }

        static bool XessDll() { return Paths.HayLib("libxess_fg.dll"); }
        // (1.3.1, AJUSTES) XeSS FG del motor puede ir aqui (las DLL, el motor, la captura, sin caidas en esta sesion), se ofrezca o no como tipo:
        // lo que pide Smooth Motion x4 (XeSS FG x2 del motor debajo + Smooth Motion encima)
        public static bool XessMotorPuede(string videoSize) { return XessDll() && MotorFgSabe("xess") && !XessNo1080(videoSize) && !XessCaido; }
        static bool FsrFgDll() { return Paths.HayLib("amd_fidelityfx_framegeneration_dx12.dll"); }

        // ¿Puede ir este tipo aqui, ahora? (las DLL, el driver, la tele, la captura)
        public static bool GenPuedeIr(string t, string videoSize)
        {
            switch (t ?? "")
            {
                case "smooth": return !Ce.NoNvidia && !NvProfiles.SmoothBroken && !NvProfiles.EngineSmoothBroken && !Pantalla.Is119;
                case "xess": return XessFgOfrecer && XessMotorPuede(videoSize);   // (1.2.4 ronda 6: y no si la grafica se perdio con el en esta sesion ni si el motor dijo que no arranca -switch2-fgfallo-. 1.3.1, AJUSTES: y solo con generacion_xess=1)
                case "fsr3": return FsrFgDll() && FsrFgOfrecer;   // (1.2.4 ronda 7, FGREAL: fuera salvo generacion_fsr3=1)
                case "vfg": return VfgPuede() && !VfgCaido;   // (1.3.5, FG: RTX + las DLL del SDK del usuario) (29-11: y no si no arranco en esta sesion -VfgCaido, MotorFg.cs-)
                case "efg": return EfgPuede();   // (1.2.4 ronda 6, ENHANCED: cualquier grafica, el motor; EnhancedFg.cs)
            }
            return false;
        }

        // El tipo que va en un modo con esta captura: lo elegido (L3 / el menu / el perfil del juego), si no el del ini del modo, si no
        // generacion_tipo; si eso no vale (dlss / vfg de antes, vacio) o no puede ir aqui, el mas parecido que si puede (GenParecida)
        public string FgTypeFor(bool cap30, string videoSize)
        {
            string t = cap30 ? FgPick30 : FgPick60;
            if (!TipoGen(t)) t = cap30 ? FgType30 : FgType60;
            if (!TipoGen(t)) t = FgType;
            if (TipoGen(t) && GenPuedeIr(t, videoSize)) return t;
            return GenParecida(cap30, videoSize, t);
        }

        // El primero de la lista del selector del modo (la del plan: en RTX 40 / 50 Smooth Motion primero) que pueda ir, sin "quitado"; si
        // ninguno, el primero de la del otro modo y luego XeSS FG / FSR 3 FG. Si nada puede ir: lo pedido si es un tipo (fallara y se dira) o
        // el primero de la lista
        // (1.3.1, AJUSTES: Enhanced FG -cualquier grafica- antes que los quitados; y nunca un tipo quitado -XeSS FG sin generacion_xess=1, FSR 3 FG
        // sin generacion_fsr3=1-: si nada puede ir, lo pedido si no esta quitado, si no Smooth Motion en NVIDIA o Enhanced FG)
        public string GenParecida(bool cap30, string videoSize, string quitado)
        {
            List<string> orden = new List<string>();
            foreach (string g in cap30 ? GenList30 : GenList60) if (TipoGen(g) && !orden.Contains(g)) orden.Add(g);
            foreach (string g in cap30 ? GenList60 : GenList30) if (TipoGen(g) && !orden.Contains(g)) orden.Add(g);
            // (2.2.1, AMD) en una grafica AMD, la FSR FG oficial de AMD antes que la propia
            foreach (string g in Ce.GpuAmd ? new[] { "fsr3", "efg", "xess" } : new[] { "efg", "vfg", "xess", "fsr3" }) if (!orden.Contains(g)) orden.Add(g);
            foreach (string g in orden) if (g != quitado && GenPuedeIr(g, videoSize)) return g;
            if (TipoGen(quitado) && GenOfrecido(quitado)) return quitado;
            foreach (string g in orden) if (GenOfrecido(g)) return g;
            return Ce.NoNvidia ? (Ce.GpuAmd && GenPuedeIr("fsr3", videoSize) ? "fsr3" : "efg") : "smooth";
        }
        // (1.3.1, AJUSTES) ¿Es un tipo que la app ofrece (aunque ahora no pueda ir)? XeSS FG y FSR 3 FG, quitados salvo con su clave
        public static bool GenOfrecido(string t)
        {
            switch (t ?? "")
            {
                case "smooth": return !Ce.NoNvidia;
                case "xess": return XessFgOfrecer;
                case "fsr3": return FsrFgOfrecer;
                case "efg": return true;
                case "vfg": return VfgPuede();
            }
            return false;
        }

        // (al acabar Config.Load) lo que va en lugar de DLSS FG en lo guardado: el de serie del modo 30 en este PC
        internal void CeTiposTrasCargar()
        {
            try
            {
                List<string> l = new List<string>();
                foreach (string g in GenList30) if (TipoGen(g)) l.Add(g);
                foreach (string g in GenList60) if (TipoGen(g) && !l.Contains(g)) l.Add(g);
                string r = "";
                foreach (string g in l)
                {
                    bool va = g == "smooth" ? !Ce.NoNvidia : g == "xess" ? XessDll() && XessFgOfrecer : g == "fsr3" ? FsrFgDll() && FsrFgOfrecer : false;   // (FGREAL: FSR 3 FG solo con generacion_fsr3=1; 1.3.1 AJUSTES: XeSS FG solo con generacion_xess=1)
                    if (va) { r = g; break; }
                }
                GenEnVezDeDlss = r;
            }
            catch { GenEnVezDeDlss = ""; }
        }

        // 19-11 (GENERACION): generacion_lista_60/30 = "smooth,xess,fsr3" (sin, no, ninguna = nada: solo "Sin generacion"). (1.2.4 ronda 6,
        // QUITAFG: dlss y vfg fuera; una lista de antes con dlss -el plan de entonces dejaba fuera FSR 3 FG si habia DLSS FG o Smooth Motion-
        // gana FSR 3 FG al final, para poder elegir las tres)
        public static string[] ParseGenList(string v)
        {
            List<string> l = new List<string>();
            bool vieja = false;
            foreach (string s in v.Split(new char[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = s.Trim().ToLowerInvariant();
                if (t == "sin" || t == "no" || t == "ninguna" || t == "0") continue;
                if (t == "vfg" && VfgPuede()) { if (!l.Contains("vfg")) l.Add("vfg"); continue; }
                if (t == "dlss" || t == "vfg") { vieja = true; continue; }
                t = ParseFg(t);
                if (t == "xess") continue;   // (1.3.1, AJUSTES: XeSS FG quitada de las listas; con generacion_xess=1 la añade GenOptionsFor, Generacion.cs)
                if (TipoGen(t) && !l.Contains(t)) l.Add(t);
            }
            if (vieja && !l.Contains("fsr3")) l.Add("fsr3");
            return l.ToArray();
        }

        // Un tipo del ini (generacion_tipo*): smooth / xess / fsr3; dlss y vfg (de antes) = "" (lo de serie de este PC: FgTypeFor)
        static string ParseFg(string v)
        {
            v = v.Trim().ToLowerInvariant();
            if (v == "fsr3" || v == "xess" || v == "smooth") return v;
            if (v == "fsr") return "fsr3";
            if (v == "smoothmotion" || v == "smooth_motion" || v == "sm") return "smooth"; // (NVIDIA Smooth Motion, la del driver)
            if (v == "vfg") return VfgPuede() ? "vfg" : "";   // (1.3.5, FG: NVIDIA VFG vuelve si estan las DLL; si no, lo de serie de este PC)
            if (v == "dlss" || v == "xefg") return v == "xefg" ? "xess" : "";   // (1.2.4 ronda 6: DLSS FG y NVIDIA VFG ya no existen)
            if (v == "efg" || v == "enhanced" || v == "enhancedfg" || v == "enhanced_fg") return "efg";   // (1.2.4 ronda 6, ENHANCED)
            throw new FormatException("generacion_tipo: smooth, xess, fsr3 o efg");
        }

        // 19-11 (GENERACION): un tipo guardado (perfil, games\framegen_type.txt): el tipo o "" si no vale. (1.2.4 ronda 6: dlss / vfg -> el mas
        // parecido de este PC, GenEnVezDeDlss)
        public static string ParsePick(string v)
        {
            try
            {
                if (string.IsNullOrEmpty(v) || v.Trim().Length == 0) return "";
                string l = v.Trim().ToLowerInvariant();
                if (l == "vfg" && VfgPuede()) return "vfg";
                if (l == "dlss" || l == "vfg") return GenEnVezDeDlss;
                string t = ParseFg(v);
                // (1.3.1, AJUSTES: lo guardado con un tipo quitado -XeSS FG; FSR 3 FG desde la 1.3- pasa al mas parecido, como DLSS FG. Lo normal es
                // que ya lo haya cambiado AjustesPc.PonerAlDia al abrir la app, diciendolo; esto es por si llega de otra parte)
                if ((t == "xess" && !XessFgOfrecer) || (t == "fsr3" && !FsrFgOfrecer)) return GenEnVezDeDlss;
                return t;
            }
            catch { return ""; }
        }
    }

    partial class TrayApp
    {
        // ---------------- el tipo elegido que no puede ir (la app pone otro: que se diga, nunca en silencio) ----------------
        // Por que t no va con esta captura ahora (null = si va)
        string GenNoVaPorque(string t, string capSel)
        {
            if (t == "xess" && !Config.XessFgOfrecer) return Tx.T("quitada de momento (generacion_xess=1 la vuelve a poner)", "removed for now (generacion_xess=1 brings it back)");   // (1.3.1, AJUSTES)
            if (t == "xess" && !Paths.HayLib("libxess_fg.dll")) return Tx.T("falta libxess_fg.dll en xess\\", "libxess_fg.dll is missing in xess\\");
            if (t == "xess" && Config.XessNo1080(capSel)) return Tx.T("no va con la captura de 1080p", "doesn't run with the 1080p capture");
            if (t == "xess" && (Config.XessCaido || !Config.MotorFgSabe("xess")))
                return Tx.T("el motor no ha podido con él en esta sesión", "the engine couldn't run it this session");   // (1.2.4 ronda 6: sin Magpie)
            if (t == "fsr3" && !Config.FsrFgOfrecer) return Tx.T("quitada (fallos y poca fluidez con juego real; generacion_fsr3=1 la vuelve a poner)", "removed (artifacts and poor smoothness in real games; generacion_fsr3=1 brings it back)");   // (1.2.4 ronda 7, FGREAL)
            if (t == "fsr3" && !Paths.HayLib("amd_fidelityfx_framegeneration_dx12.dll")) return Tx.T("falta su DLL en fsr\\", "its DLL is missing in fsr\\");
            if (t == "vfg" && Config.VfgPuede() && Config.VfgCaido) return Config.VfgCaidoTexto(false);   // (29-11, MotorFg.cs)
            if (t == "vfg" && !Config.VfgPuede()) return Tx.T("necesita una RTX y las DLL del SDK de NVIDIA Video Effects en vfx\\", "needs an RTX and the NVIDIA Video Effects SDK DLLs in vfx\\");   // (1.3.5, FG)
            if (t == "smooth" && Ce.NoNvidia) return Tx.T("solo en NVIDIA RTX 40 / 50", "NVIDIA RTX 40 / 50 only");
            if (t == "smooth" && Pantalla.Is119) return Tx.T("no con la tele a 119,88 Hz", "not with the TV at 119.88 Hz");
            if (t == "smooth" && (NvProfiles.SmoothBroken || NvProfiles.EngineSmoothBroken)) return Tx.T("el driver no deja ponerlo", "the driver doesn't allow it");
            // (1.2.4 ronda 7, EFGFIX: antes no habia motivo para Enhanced FG: tras una caida salia de la lista sin explicacion)
            if (t == "efg" && Config.EfgCaido) return Config.EfgCaidoTexto(false);
            if (t == "efg" && !Config.EfgEnMenu()) return Tx.T("necesita la pantalla a 100 Hz o más", "needs the screen at 100 Hz or more");
            return null;
        }

        // Lo elegido en ese modo que no va con esa captura: "XeSS FG: no va con la captura de 1080p" (null = va lo elegido)
        string GenSustituto(bool cap30, string capSel)
        {
            string want = cap30 ? cfg.FgPick30 : cfg.FgPick60;
            if (string.IsNullOrEmpty(want)) return null;
            string porque = GenNoVaPorque(want, capSel);
            return porque == null ? null : GenLabel(want, false) + ": " + porque;
        }

        // (AjustesDepende) la fila del tipo: si lo de antes no esta con la captura / modo elegidos, lo que se pone en su lugar no cuenta como
        // cambio (lo elegido se guarda y vuelve con otra captura) y debajo se dice por que. Antes se aplicaba y se guardaba en el perfil
        // (log del usuario, 22-11 04:01:27: "aplicar Captura 1080p, Tipo de generacion DLSS FG" sin tocar el tipo: adios XeSS FG)
        void AjTipoForzado(FilaAjuste tipo, string pedido, bool cap30, string capSel)
        {
            tipo.Ayuda = null;
            if (tipo.Vals.Count == 0 || !tipo.Activa) return;
            bool forzado = !string.IsNullOrEmpty(pedido) && pedido != "\u0000" && !tipo.Vals.Contains(pedido);
            if (forzado)
            {
                tipo.Orig = tipo.Sel;
                string porque = GenNoVaPorque(pedido, capSel) ?? Tx.T("no está con esto", "not available with this");
                tipo.Ayuda = GenLabel(pedido, false) + ": " + porque + " · " + Tx.T("va ", "using ") + GenLabel(tipo.Val, false) + Tx.T(" (lo elegido se guarda)", " (your choice is kept)");
                return;
            }
            string s = GenSustituto(cap30, capSel);
            // (1.2.4 ronda 7, EFGFIX) Enhanced FG elegido otra vez en la fila tras una caida: al aplicar se reintenta
            if (s != null && tipo.Val == "efg" && Config.EfgCaido)
            { tipo.Ayuda = GenLabel("efg", false) + ": " + Config.EfgCaidoTexto(true).Replace("; elígelo otra vez para reintentar", "").Replace("; pick it again to retry", "") + Tx.T(" · al aplicar se vuelve a intentar", " · applying retries it"); return; }
            if (s != null) tipo.Ayuda = s + " · " + Tx.T("va ", "using ") + GenLabel(tipo.Val, false);
        }

        // (al arrancar Magpie, FinishLsStart) si lo elegido no puede ir, aviso (Config.FgTypeFor pone otro). Antes en MultComprobarArranque
        void GenComprobarArranque()
        {
            try
            {
                string sus = fgWanted && !cfg.FgOff && !cfg.Mode120 && !cfg.HomeNative ? GenSustituto(cfg.CapMode, cfg.VideoSize) : null;
                if (sus == null) return;
                string va = GenLabel(GenCurrent(), false);
                Log.Write("Generacion: lo elegido no puede ir (" + sus + "): va " + va);
                string aviso = sus + " · " + Tx.T("va ", "using ") + va;
                OnUi(delegate { OsdWarn(aviso, "6000"); });
            }
            catch (Exception ex) { Log.Error("Generacion (arranque de Magpie)", ex); }
        }

        // --test-tipos-generacion[=<informe>] (1.2.4 ronda 6, QUITAFG): la puesta al dia de lo guardado de antes sin abrir nada: copias de
        // datos de usuario (carpetas con consoleenhancer.ini y games\, en <dir>; sin dir, unas de ejemplo): el ini, games\framegen_type.txt y
        // games\profiles.txt con dlss, x3 / x4 o vfg pasan al mas parecido (en NVIDIA RTX 40 / 50, Smooth Motion) sin perder lo demas; lo de
        // serie del plan en una RTX 40 es Smooth Motion; los tipos que ofrece el selector. Devuelve los fallos (0 = bien)
        public static int TiposPrueba(string informe, string dir)
        {
            StringBuilder sb = new StringBuilder("# QUITAFG: tipos de generacion (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")\r\n");
            int fallos = 0, n = 0;
            string iniAntes = Paths.IniFile, envez = Config.GenEnVezDeDlss;
            try
            {
                // 1) los valores sueltos
                Config.GenEnVezDeDlss = "smooth";
                // (1.3.1, AJUSTES: XeSS FG y FSR 3 FG quitados -sin generacion_xess=1 / generacion_fsr3=1-: lo guardado con ellos, al mas parecido)
                bool xeAntes = Config.XessFgOfrecer, fsAntes = Config.FsrFgOfrecer;
                Config.XessFgOfrecer = false; Config.FsrFgOfrecer = false;
                string[][] picks = { new[] { "dlss", "smooth" }, new[] { "vfg", "smooth" }, new[] { "xess", "smooth" }, new[] { "fsr3", "smooth" }, new[] { "smooth", "smooth" },
                                     new[] { "", "" }, new[] { "fsr", "smooth" }, new[] { "basura", "" }, new[] { "efg", "efg" }, new[] { "xefg", "smooth" } };
                foreach (string[] p in picks)
                {
                    string r = Config.ParsePick(p[0]);
                    bool ok = r == p[1]; n++; if (!ok) fallos++;
                    sb.AppendLine((ok ? "      " : "FALLO ") + "ParsePick(\"" + p[0] + "\") = \"" + r + "\" (esperado \"" + p[1] + "\")");
                }
                string[][] cols = { new[] { ",dlss", ",smooth" }, new[] { ",smooth,0,2", ",smooth" }, new[] { ",xess,0,4", ",smooth" }, new[] { "dlss,xess,3,4", "smooth,smooth" },
                                    new[] { "", "" }, new[] { "smooth,", "smooth," }, new[] { "efg,xess", "efg,smooth" } };
                foreach (string[] p in cols)
                {
                    GameProfile g = new GameProfile();
                    g.ParsePick(p[0]);
                    bool ok = g.PickText == p[1]; n++; if (!ok) fallos++;
                    sb.AppendLine((ok ? "      " : "FALLO ") + "columna 10 \"" + p[0] + "\" -> \"" + g.PickText + "\" (esperado \"" + p[1] + "\")");
                }
                string[][] listas = { new[] { "dlss,smooth,xess", "smooth,fsr3" }, new[] { "smooth,xess,fsr3", "smooth,fsr3" }, new[] { "dlss", "fsr3" },
                                      new[] { "no", "" }, new[] { "xess,fsr3", "fsr3" } };
                foreach (string[] p in listas)
                {
                    string r = string.Join(",", Config.ParseGenList(p[0]));
                    bool ok = r == p[1]; n++; if (!ok) fallos++;
                    sb.AppendLine((ok ? "      " : "FALLO ") + "generacion_lista \"" + p[0] + "\" -> \"" + r + "\" (esperado \"" + p[1] + "\")");
                }
                // (1.3.1) con generacion_xess=1, XeSS FG vuelve tal cual
                Config.XessFgOfrecer = true;
                { string r = Config.ParsePick("xess"); bool ok = r == "xess"; n++; if (!ok) fallos++; sb.AppendLine((ok ? "      " : "FALLO ") + "con generacion_xess=1: ParsePick(\"xess\") = \"" + r + "\" (esperado \"xess\")"); }
                Config.XessFgOfrecer = false;
                // (1.3.1) ningun tipo quitado como "lo mas parecido": sin nada que pueda ir, Smooth Motion en NVIDIA / Enhanced FG
                {
                    Config cx = new Config();
                    cx.GenList30 = new[] { "xess", "fsr3" }; cx.GenList60 = new[] { "xess", "fsr3" };
                    string r = cx.GenParecida(true, "3840x2160", "xess");
                    bool ok = r != "xess" && r != "fsr3"; n++; if (!ok) fallos++;
                    sb.AppendLine((ok ? "      " : "FALLO ") + "GenParecida con listas xess,fsr3 y xess quitado: " + r + " (ni xess ni fsr3)");
                    bool ok2 = !Config.GenPuedeIr("xess", "3840x2160"); n++; if (!ok2) fallos++;
                    sb.AppendLine((ok2 ? "      " : "FALLO ") + "GenPuedeIr(xess) sin generacion_xess=1: " + !ok2 + " (esperado False); XeSS FG del motor para Smooth Motion x4: " + Config.XessMotorPuede("3840x2160"));
                }
                Config.XessFgOfrecer = xeAntes; Config.FsrFgOfrecer = fsAntes;
                // 2) copias de datos de usuario (solo se leen: el ini y los perfiles se copian a una carpeta temporal)
                List<string> carpetas = new List<string>();
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    foreach (string d in Directory.GetDirectories(dir)) if (File.Exists(Path.Combine(d, "consoleenhancer.ini"))) carpetas.Add(d);
                foreach (string d in carpetas)
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "ce_test_tipos_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".ini");
                    File.Copy(Path.Combine(d, "consoleenhancer.ini"), tmp, true);
                    Paths.IniFile = tmp;
                    Config c = Config.Load();
                    c.CeTiposTrasCargar();
                    sb.AppendLine("== " + Path.GetFileName(d) + ": ini generacion_tipo=" + c.FgType + " _60=" + c.FgType60 + " _30=" + c.FgType30 + "; listas 60 " + string.Join(",", c.GenList60) +
                                  " / 30 " + string.Join(",", c.GenList30) + "; en vez de DLSS FG: " + Config.GenEnVezDeDlss);
                    try { File.Delete(tmp); } catch { }
                    bool okd = Config.GenEnVezDeDlss == "smooth"; n++; if (!okd) fallos++;
                    sb.AppendLine((okd ? "      " : "FALLO ") + "en vez de DLSS FG (RTX 4060 Ti): " + Config.GenEnVezDeDlss + " (esperado smooth)");
                    foreach (bool cap in new[] { true, false })
                    {
                        c.FgPick30 = c.FgPick60 = "";
                        string t = c.FgTypeFor(cap, "3840x2160");
                        // (sin el driver ni la tele de verdad: smooth si puede ir aqui; si no, el siguiente de la lista)
                        string esp = Config.GenPuedeIr("smooth", "3840x2160") ? "smooth" : c.GenParecida(cap, "3840x2160", "smooth");
                        bool ok = t == esp; n++; if (!ok) fallos++;
                        sb.AppendLine((ok ? "      " : "FALLO ") + "modo " + (cap ? 30 : 60) + " sin elegir nada: " + t + " (esperado " + esp + ")");
                    }
                    // framegen_type.txt
                    string ft = Path.Combine(d, @"games\framegen_type.txt");
                    if (File.Exists(ft))
                    {
                        string p60 = "", p30 = "";
                        foreach (string raw in File.ReadAllLines(ft))
                        {
                            string l = raw.Trim();
                            if (l.StartsWith("60=")) p60 = Config.ParsePick(l.Substring(3));
                            else if (l.StartsWith("30=")) p30 = Config.ParsePick(l.Substring(3));
                        }
                        bool ok = Config.TipoGen(p30) || p30.Length == 0; n++; if (!ok) fallos++;
                        sb.AppendLine((ok ? "      " : "FALLO ") + "framegen_type.txt \"" + File.ReadAllText(ft).Replace("\r", "").Replace("\n", " ").Trim() + "\" -> 60=" + p60 + " 30=" + p30);
                    }
                    // profiles.txt: cada linea, la columna 10 nueva y el resto igual (lo que se guardaria)
                    string pf = Path.Combine(d, @"games\profiles.txt");
                    if (File.Exists(pf))
                        foreach (string raw in File.ReadAllLines(pf, Encoding.UTF8))
                        {
                            if (raw.Length == 0 || raw.StartsWith("#")) continue;
                            string[] f = raw.Split('|');
                            if (f.Length < 10) continue;
                            GameProfile g = new GameProfile();
                            g.ParsePick(f[9]);
                            string nueva = string.Join("|", f, 0, 9) + "|" + g.PickText;
                            bool ok = (g.Pick60.Length == 0 || Config.TipoGen(g.Pick60)) && (g.Pick30.Length == 0 || Config.TipoGen(g.Pick30)) &&
                                      g.PickText.Split(',').Length <= 2 && (f[9].IndexOf("dlss", StringComparison.Ordinal) < 0 || g.PickText.IndexOf("smooth", StringComparison.Ordinal) >= 0);
                            n++; if (!ok) fallos++;
                            sb.AppendLine((ok ? "      " : "FALLO ") + "perfil: " + raw.Substring(0, Math.Min(raw.Length, 60)).Split('|')[0] + " | col 10 \"" + f[9] + "\" -> \"" + g.PickText + "\" | " +
                                          (nueva.Substring(0, nueva.LastIndexOf('|')) == string.Join("|", f, 0, 9) ? "el resto igual" : "EL RESTO CAMBIA"));
                        }
                }
                if (carpetas.Count == 0) sb.AppendLine("(sin carpetas de datos: --test-tipos-generacion=<informe> --datos-prueba=<carpeta con copias>)");
            }
            catch (Exception ex) { fallos++; sb.AppendLine("FALLO excepcion: " + ex); }
            finally { Paths.IniFile = iniAntes; Config.GenEnVezDeDlss = envez; }
            sb.AppendLine(n + " pruebas, " + fallos + " fallos");
            string ruta = string.IsNullOrEmpty(informe) ? Path.Combine(Paths.Datos, @"games\test_tipos_generacion.txt") : informe;
            try { File.WriteAllText(ruta, sb.ToString(), new UTF8Encoding(false)); } catch { }
            Console.Write(sb.ToString());
            return fallos;
        }
    }
}
