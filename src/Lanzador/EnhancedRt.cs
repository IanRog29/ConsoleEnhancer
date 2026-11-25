// EnhancedRt.cs - 24-11-2026 (1.3.3, decima ronda, agente RTX). C# 5
//
// El usuario: "Crea un shader para la imagen que haga la funcion que hace complete rt de añadir raytracing y haz que funcione bien creando
// vectores para ello, esta opcion aparecera como experimental y se podra activar o desactivar desde el menu de ajustes del mando."
// Enhanced RT (experimental): el trazado de rayos sobre la imagen del motor propio (src\Motor\Engine\EngineRt.cs y EngineRtShaders.cs:
// oclusion de contacto y luz rebotada trazadas sobre un relieve estimado de la captura, con acumulacion temporal y vectores propios).
// En el lanzador:
//  - clave del ini enhanced_rt=0|1 (de serie 0): lo de partida;
//  - la fila "Enhanced RT (experimental)" del menu de ajustes del mando (Si / No): lo elegido alli se guarda en data\games\enhanced_rt.txt
//    y manda sobre el ini; aplicar SOLO esa fila no reabre la imagen (el motor lo enciende / apaga en marcha: 'set rt=0|1');
//  - el motor recibe rt=1 con EngineLive (nunca en el HOME a 4K nativo: menus de la consola = todo HUD).
// (1.3.4, "el enhanced rt no se nota practicamente nada") Niveles: No / Bajo / Medio / Alto (0..3; el ini acepta tambien si / on = Medio,
// bajo / low, medio / medium, alto / high). El fichero del menu guarda 0..3 (un "1" de la 1.3.3 -Si- queda en Bajo: era aun mas suave).
// El motor recibe rt=1 rt_nivel=1..3.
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
                        try { if (File.Exists(RtFile)) { string v = File.ReadAllText(RtFile).Trim(); if (v.Length == 1 && v[0] >= '0' && v[0] <= '3') rtPick = v[0] - '0'; } } catch { }
                    }
                    return rtPick;
                }
            }
        }
        public int EnhancedRtLevel { get { int p = RtPick; return p >= 0 ? p : EnhancedRtIni; } }
        public bool EnhancedRtOn { get { return EnhancedRtLevel > 0; } }
        public static void EnhancedRtSet(int nivel)
        {
            lock (rtSync)
            {
                rtPick = Math.Max(0, Math.Min(3, nivel));
                try { Directory.CreateDirectory(Path.GetDirectoryName(RtFile)); File.WriteAllText(RtFile, rtPick.ToString()); }
                catch (Exception ex) { Log.Error("Enhanced RT: guardando lo elegido", ex); }
            }
        }
        // (ini) false = no es de aqui
        public bool ParseEnhancedRt(string key, string val)
        {
            if (key != "enhanced_rt") return false;
            string v = (val ?? "").Trim().ToLowerInvariant();
            if (v == "1" || v == "bajo" || v == "low") EnhancedRtIni = 1;
            else if (v == "2" || v == "medio" || v == "medium" || v == "true" || v == "si" || v == "sí" || v == "on" || v == "yes") EnhancedRtIni = 2;
            else if (v == "3" || v == "alto" || v == "high") EnhancedRtIni = 3;
            else EnhancedRtIni = 0;
            return true;
        }
        // Lo que va en EngineLive
        public string EnhancedRtLiveArgs() { return " rt=" + (EnhancedRtOn && !HomeNative ? "1 rt_nivel=" + EnhancedRtLevel : "0"); }
    }

    partial class TrayApp
    {
        public static string RtNombre { get { return Tx.T("Enhanced RT (experimental)", "Enhanced RT (Experimental)"); } }

        FilaAjuste RtFila()
        {
            FilaAjuste f = new FilaAjuste { Id = "rt", Nombre = RtNombre };
            string v = cfg.EnhancedRtLevel.ToString();
            f.Poner(new List<string> { "0", "1", "2", "3" }, new List<string> { Tx.T("No", "Off"), Tx.T("Bajo", "Low"), Tx.T("Medio", "Medium"), Tx.T("Alto", "High") }, v, v);
            f.Nota = Tx.T("Trazado de rayos sobre la imagen", "Ray tracing on the image");
            return f;
        }

        // (AjPonerEstado) lo elegido en su fila
        void RtAplicar(Dictionary<string, string> e)
        {
            string v = AjVal(e, "rt");
            int n;
            if (v == null || !int.TryParse(v, out n) || n == cfg.EnhancedRtLevel) return;
            Config.EnhancedRtSet(n);
            Log.Write("Enhanced RT (experimental): " + (n == 0 ? "apagado" : "nivel " + n) + " (menu de ajustes)");
        }

        // (AjustesAplicar) solo ha cambiado esta fila: sin reabrir la imagen, el motor lo cambia en marcha
        bool RtSoloEsto(Dictionary<string, string> e, HashSet<string> cambiadas)
        {
            if (cambiadas.Count != 1 || !cambiadas.Contains("rt")) return false;
            RtAplicar(e);
            ThreadPool.QueueUserWorkItem(delegate { try { SyncEngine(); } catch (Exception ex) { Log.Error("Enhanced RT: al motor", ex); } });
            return true;
        }
    }
}
