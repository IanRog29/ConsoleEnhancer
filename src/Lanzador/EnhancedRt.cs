// EnhancedRt.cs - 24-11-2026 (1.3.3, decima ronda, agente RTX). C# 5
//
// El usuario: "Crea un shader para la imagen que haga la funcion que hace complete rt de añadir raytracing y haz que funcione bien creando
// vectores para ello, esta opcion aparecera como experimental y se podra activar o desactivar desde el menu de ajustes del mando."
// Enhanced RT (experimental): el trazado de rayos sobre la imagen del motor propio (src\Motor\Engine\EngineRt.cs y EngineRtShaders.cs:
// oclusion de contacto y luz rebotada trazadas sobre un relieve estimado de la captura, con acumulacion temporal y vectores propios).
// En el lanzador:
//  - clave del ini enhanced_rt=0|1 (de serie 0): lo de partida;
//  - las filas "Enhanced RT (experimental)" e "Intensidad / Resolucion del RT" del menu de ajustes del mando: lo elegido alli se guarda en data\games\enhanced_rt.txt
//    y manda sobre el ini; aplicar SOLO esa fila no reabre la imagen (el motor lo enciende / apaga en marcha: 'set rt=0|1');
//  - el motor recibe rt=1 con EngineLive (nunca en el HOME a 4K nativo: menus de la consola = todo HUD).
// (1.3.4, "el enhanced rt no se nota practicamente nada") Niveles: No / Bajo / Medio / Alto (0..3; el ini acepta tambien si / on = Medio,
// bajo / low, medio / medium, alto / high). El fichero del menu guarda 0..3 (un "1" de la 1.3.3 -Si- queda en Bajo: era aun mas suave).
// El motor recibe rt=1 rt_nivel=1..3.
// (1.3.13) Niveles 4 y 5 = "Completo" al 50 % / 100 % (la resolucion de calculo; el usuario no quiere "IA" en el nombre): la
// profundidad la calcula una IA y sobre ella van sombras, luz rebotada y reflejos en el suelo (src\Motor\Engine\EngineRtIa.cs; sus ficheros,
// en la carpeta ia\ de la app, van dentro del exe). El motor recibe rt=0 rtia=1 rtia_escala=50|100.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        public int EnhancedRtIni = 0;        // enhanced_rt= del ini (0 = no, 1..3 = Bajo / Medio / Alto)
        static int rtPick = -2;              // -2 sin leer, -1 sin elegir en el menu, 0..3 lo elegido
        static readonly object rtSync = new object();
        static string RtFile { get { return Path.Combine(Paths.Datos, @"games\enhanced_rt.txt"); } }

        static int RtPick
        {
            get
            {
                lock (rtSync)
                {
                    if (rtPick == -2)
                    {
                        rtPick = -1;
                        try { if (File.Exists(RtFile)) { string v = File.ReadAllText(RtFile).Trim(); if (v.Length == 1 && v[0] >= '0' && v[0] <= '5') rtPick = v[0] - '0'; } } catch { }
                    }
                    return rtPick;
                }
            }
        }
        // (28-11, "como el enhanced rt avanzado funciona de culo quitalo de momento y guardalo por si decido volver") El Completo (niveles 4 y 5)
        // queda oculto y sin usar salvo rt_completo=1 en el ini. Lo elegido antes no se borra: un 4 / 5 guardado va como Basico medio (2)
        // mientras este oculto y vuelve solo si se enciende otra vez. El codigo del motor (EngineRtIa.cs) sigue igual.
        public bool RtCompletoIni { get { return RtCompletoVer; } set { RtCompletoVer = value; } }
        public static bool RtCompletoVer = false;
        // (28-11) apagado solo esta partida tras colgarse la grafica con el (TrayApp.CaidaSegura); elegirlo en el menu lo quita
        public static bool RtOffSesion = false;   // (lo mismo, para las ayudas estaticas del menu: MenuGrupos.AjExplica)
        public int EnhancedRtLevel { get { int p = RtPick; int n = p >= 0 ? p : EnhancedRtIni; return n >= 4 && !RtCompletoIni ? 2 : n; } }
        public bool EnhancedRtOn { get { return EnhancedRtLevel > 0; } }
        public static void EnhancedRtSet(int nivel)
        {
            lock (rtSync)
            {
                rtPick = Math.Max(0, Math.Min(5, nivel));
                try { Directory.CreateDirectory(Path.GetDirectoryName(RtFile)); Guardado.Escribir(RtFile, rtPick.ToString()); }
                catch (Exception ex) { Log.Error("Enhanced RT: guardando lo elegido", ex); }
            }
        }
        // (ini) false = no es de aqui
        public bool ParseEnhancedRt(string key, string val)
        {
            if (key == "rt_completo") { string c = (val ?? "").Trim().ToLowerInvariant(); RtCompletoIni = c == "1" || c == "si" || c == "sí" || c == "true" || c == "on" || c == "yes"; return true; }
            if (key != "enhanced_rt") return false;
            string v = (val ?? "").Trim().ToLowerInvariant();
            if (v == "1" || v == "bajo" || v == "low") EnhancedRtIni = 1;
            else if (v == "2" || v == "medio" || v == "medium" || v == "true" || v == "si" || v == "sí" || v == "on" || v == "yes") EnhancedRtIni = 2;
            else if (v == "3" || v == "alto" || v == "high") EnhancedRtIni = 3;
            else if (v == "4" || v == "50" || v == "50%") EnhancedRtIni = 4;
            else if (v == "5" || v == "100" || v == "100%") EnhancedRtIni = 5;
            else EnhancedRtIni = 0;
            return true;
        }
        // Lo que va en EngineLive
        public string EnhancedRtLiveArgs()
        {
            int n = HomeNative || RtOffSesion ? 0 : EnhancedRtLevel;
            return n >= 4 ? " rt=0 rtia=1 rtia_escala=" + (n == 5 ? "100" : "50") : " rtia=0 rt=" + (n > 0 ? "1 rt_nivel=" + n : "0");
        }
    }

    partial class TrayApp
    {
        public static string RtNombre { get { return Tx.T("Enhanced RT (experimental)", "Enhanced RT (Experimental)"); } }

        // (1.3.13, "no me gustan esos nombres, es lioso, separalo mejor") Dos filas: cual (No / Basico / Completo) y, debajo, lo suyo: con el basico
        // la intensidad (niveles 1..3) y con el completo la resolucion (niveles 4 = 50 % y 5 = 100 %).
        FilaAjuste RtFila()
        {
            FilaAjuste f = new FilaAjuste { Id = "rt", Nombre = RtNombre };
            string v = RtTipo(cfg.EnhancedRtLevel);
            if (cfg.RtCompletoIni) f.Poner(new List<string> { "0", "n", "a" }, new List<string> { Tx.T("No", "Off"), Tx.T("Básico", "Basic"), Tx.T("Completo", "Full") }, v, v);
            else f.Poner(new List<string> { "0", "n" }, new List<string> { Tx.T("No", "Off"), Tx.T("Sí", "On") }, v, v);   // (28-11: Completo oculto; sin "Básico", a peticion)
            return f;
        }
        FilaAjuste RtAjusteFila() { return new FilaAjuste { Id = "rtq", Nombre = Tx.T("Intensidad del RT", "RT strength"), Visible = false }; }
        static string RtTipo(int nivel) { return nivel >= 4 ? "a" : nivel >= 1 ? "n" : "0"; }

        // (AjustesDepende) lo que ofrece la segunda fila segun la primera
        void RtDepende()
        {
            FilaAjuste rt = AjFila("rt"), q = AjFila("rtq");
            if (rt == null || q == null) return;
            string tipo = rt.Val;
            int ahora = cfg.EnhancedRtLevel;
            rt.Nota = tipo == "a" ? Tx.T("Más sombras y reflejos suaves en el suelo", "More shadows and soft floor reflections") :
                      tipo == "n" ? (cfg.RtCompletoIni ? Tx.T("El ligero: sombras suaves", "The light one: soft shadows") : Tx.T("Sombras suaves y luz rebotada", "Soft shadows and bounced light")) : "";
            q.Visible = tipo != "0";
            if (!q.Visible) return;
            bool completo = tipo == "a";
            List<string> v = completo ? new List<string> { "4", "5" } : new List<string> { "1", "2", "3" };
            List<string> t = completo ? new List<string> { "50 %", "100 %" } : new List<string> { Tx.T("Baja", "Low"), Tx.T("Media", "Medium"), Tx.T("Alta", "High") };
            string sel = v.Contains(q.Val) ? q.Val : v.Contains(ahora.ToString()) ? ahora.ToString() : completo ? "4" : "2";
            q.Nombre = completo ? Tx.T("Resolución del RT", "RT resolution") : Tx.T("Intensidad del RT", "RT strength");
            q.Poner(v, t, sel, v.Contains(ahora.ToString()) ? ahora.ToString() : "\u0000");
            q.Nota = !completo ? "" : sel == "5" ? Tx.T("Baja sola a 50 % si no llega o con NVIDIA VFG", "Drops to 50% if the GPU cannot keep up or with NVIDIA VFG") : Tx.T("Recomendada", "Recommended");
        }

        // (AjPonerEstado) lo elegido en sus filas
        void RtAplicar(Dictionary<string, string> e)
        {
            string tipo = AjVal(e, "rt"), q = AjVal(e, "rtq");
            if (tipo == null) return;
            int n, m, ahora = cfg.EnhancedRtLevel;
            if (!int.TryParse(q ?? "", out m)) m = -1;
            if (tipo == "n") n = m >= 1 && m <= 3 ? m : ahora >= 1 && ahora <= 3 ? ahora : 2;
            else if (tipo == "a") n = m >= 4 ? m : ahora >= 4 ? ahora : 4;
            else if (!int.TryParse(tipo, out n)) return;   // ("0" = no; un numero suelto, lo guardado por una version anterior)
            if (n == ahora && !(Config.RtOffSesion && n > 0)) return;
            Config.RtOffSesion = false;   // (28-11: elegido a mano, vuelve aunque se quitara tras una caida)
            Config.EnhancedRtSet(n);
            Log.Write("Enhanced RT (experimental): " + (n == 0 ? "apagado" : n >= 4 ? "completo al " + (n == 5 ? "100" : "50") + " %" : "encendido, nivel " + n) + " (menu de ajustes)");
        }

        // (AjustesAplicar) solo han cambiado estas filas: sin reabrir la imagen, el motor lo cambia en marcha
        bool RtSoloEsto(Dictionary<string, string> e, HashSet<string> cambiadas)
        {
            if (cambiadas.Count == 0) return false;
            foreach (string c in cambiadas) if (c != "rt" && c != "rtq") return false;
            RtAplicar(e);
            ThreadPool.QueueUserWorkItem(delegate { try { SyncEngine(); } catch (Exception ex) { Log.Error("Enhanced RT: al motor", ex); } });
            return true;
        }
    }
}
