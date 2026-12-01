// XeFgPerfil.cs - 1.3.5 ronda 13 (INTEGRA, XEFG). C# 5
//
// La API de XeSS FG no tiene perfiles: los definimos nosotros. Fila "Calidad de XeFG" (Calidad / Rendimiento) del menu de ajustes, visible
// solo con el tipo XeSS FG elegido:
//  - Calidad: lo de siempre (vectores y profundidad de la generacion a la resolucion de la entrada, fg_cabeza completo).
//  - Rendimiento: vectores y profundidad calculados y escritos a media resolucion y la busqueda del personaje (fg_cabeza) algo mas corta
//    (xefg_perfil=rendimiento en el motor: EngineFgXe.cs / EngineFgCabeza.cs; las claves sueltas xefg_mv_medio, fg_cabeza_radio... mandan).
// Lo elegido se guarda en data\games\xefg_perfil.txt (0 = Calidad, 1 = Rendimiento). ini: xefg_perfil=calidad|rendimiento (el de partida).
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        public int XeFgPerfilIni = 0;          // xefg_perfil= del ini (0 calidad, 1 rendimiento)
        static int xePerfilPick = -2;          // -2 sin leer, -1 sin elegir en el menu, 0 / 1 lo elegido
        static readonly object xePerfilSync = new object();
        static string XePerfilFile { get { return Path.Combine(Paths.Datos, @"games\xefg_perfil.txt"); } }

        static int XePerfilPick
        {
            get
            {
                lock (xePerfilSync)
                {
                    if (xePerfilPick == -2)
                    {
                        xePerfilPick = -1;
                        try { if (File.Exists(XePerfilFile)) { string v = File.ReadAllText(XePerfilFile).Trim(); if (v == "0" || v == "1") xePerfilPick = v[0] - '0'; } } catch { }
                    }
                    return xePerfilPick;
                }
            }
        }
        public int XeFgPerfil { get { int p = XePerfilPick; return p >= 0 ? p : XeFgPerfilIni; } }
        public static void XeFgPerfilSet(int perfil)
        {
            lock (xePerfilSync)
            {
                xePerfilPick = perfil == 1 ? 1 : 0;
                try { Directory.CreateDirectory(Path.GetDirectoryName(XePerfilFile)); Guardado.Escribir(XePerfilFile, xePerfilPick.ToString()); }
                catch (Exception ex) { Log.Error("XeSS FG: guardando la calidad", ex); }
            }
        }
        // (ini) false = no es de aqui
        public bool ParseXeFgPerfil(string key, string val)
        {
            if (key != "xefg_perfil") return false;
            string v = (val ?? "").Trim().ToLowerInvariant();
            XeFgPerfilIni = v == "1" || v == "rendimiento" || v == "performance" || v == "perf" ? 1 : 0;
            return true;
        }
        // Lo que va en EngineLive (solo con XeSS FG; el motor lo ignora con los demas)
        public string XeFgPerfilLiveArgs() { return " xefg_perfil=" + (XeFgPerfil == 1 ? "rendimiento" : "calidad"); }
    }

    partial class TrayApp
    {
        public static string XeFgPerfilNombre { get { return Tx.T("Calidad de XeFG", "XeFG quality"); } }
        // Lo que ahorra el modo Rendimiento por imagen real a 4K (medido en la RTX 4060 Ti, motor con video real; ver el informe)
        const string XeFgAhorro = "0,5";

        FilaAjuste XeFgPerfilFila() { return XeFgPerfilFila(cfg.XeFgPerfil); }
        FilaAjuste XeFgPerfilFila(int perfil)
        {
            FilaAjuste f = new FilaAjuste { Id = "xeperf", Nombre = XeFgPerfilNombre };
            string v = perfil.ToString();
            f.Poner(new List<string> { "0", "1" }, new List<string> { Tx.T("Calidad", "Quality"), Tx.T("Rendimiento", "Performance") }, v, v);
            f.Visible = false;
            f.Nota = "";
            f.Ayuda = Tx.T("Rendimiento: ≈ " + XeFgAhorro + " ms menos por imagen a 4K (vectores y profundidad a media resolución, búsqueda del personaje más corta)",
                           "Performance: ≈ " + XeFgAhorro.Replace(',', '.') + " ms less per frame at 4K (half-resolution vectors and depth, shorter character search)");
            return f;
        }

        // pruebas (por reflexion, como AjPruebaPng): el menu con XeSS FG elegido y la fila de la calidad, en Calidad y en Rendimiento, a PNG
        public void XeFgPerfilPruebaPng(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            SonidosMenu.Mudo = true; VentanaAjustes.Prueba = true; ajFilas = new List<FilaAjuste>(); ajEnHome = false;
            try
            {
                foreach (float esc in new[] { 1f, 2f })
                    foreach (int perf in new[] { 0, 1 })
                    {
                        VentanaAjustes.UPrueba = esc; VentanaAjustes.PantallaAltoPrueba = (int)(1080 * esc);
                        ajFilas.Clear();
                        FilaAjuste cap = new FilaAjuste { Id = "cap", Nombre = Tx.T("Captura", "Capture") };
                        cap.Poner(new List<string> { "1920x1080", "3840x2160" }, new List<string> { "1080p", "4K" }, "3840x2160", "3840x2160");
                        FilaAjuste mo = new FilaAjuste { Id = "modo", Nombre = Tx.T("Modo", "Mode") };
                        mo.Poner(new List<string> { "30", "60" }, new List<string> { "30 fps", "60 fps" }, "30", "30");
                        FilaAjuste fg = new FilaAjuste { Id = "fg", Nombre = Tx.T("Generación de fotogramas", "Frame generation") };
                        fg.Poner(SiNo(), SiNoTxt(), "1", "1");
                        FilaAjuste tipo = new FilaAjuste { Id = "tipo", Nombre = Tx.T("Tipo de generación", "Frame generation type"), Carrusel = true };
                        tipo.Poner(new List<string> { "smooth", "xess", "fsr3" }, new List<string> { "Smooth Motion", "XeSS FG", "FSR 3 FG" }, "xess", "xess");
                        FilaAjuste xp = XeFgPerfilFila(perf); xp.Visible = true;
                        ajFilas.AddRange(new[] { cap, mo, fg, tipo, xp });
                        ajPagina = 0; List<FilaAjuste> nav = AjNavegables(); ajFoco = Math.Max(0, nav.FindIndex(delegate(FilaAjuste f) { return f.Id == "xeperf"; })); ajPie = -1; ajScroll = 0;
                        VentanaAjustes v = new VentanaAjustes(IntPtr.Zero, AjAltas(ajFilas));
                        ajVentana = v;
                        try { AjustesPintar(255); v.GuardarPng(System.IO.Path.Combine(dir, "xefg_perfil_" + (perf == 1 ? "rend" : "cal") + "_" + (esc == 1f ? "1080" : "2160") + ".png")); }
                        finally { ajVentana = null; v.Dispose(); }
                    }
            }
            finally { VentanaAjustes.Prueba = false; VentanaAjustes.UPrueba = 0; VentanaAjustes.PantallaAltoPrueba = 0; SonidosMenu.Mudo = false; }
        }

        // (AjustesDepende, tras el tipo) visible con XeSS FG elegido
        void XeFgPerfilDepende(string modoSel)
        {
            FilaAjuste tipo = AjFila("tipo"), fg = AjFila("fg"), f = AjFila("xeperf");
            if (f == null) return;
            bool on = tipo != null && tipo.Visible && tipo.Val == "xess" && modoSel != "120";
            bool fgSi = fg == null || fg.Val == "1";
            f.Visible = on;
            f.Activa = on && fgSi;
            f.Nota = !on ? "" : !fgSi ? Tx.T("Con la generación encendida", "With frame generation on") : "";
        }

        // (AjPonerEstado) lo elegido en su fila
        void XeFgPerfilAplicar(Dictionary<string, string> e)
        {
            string v = AjVal(e, "xeperf");
            int n;
            if (v == null || !int.TryParse(v, out n) || n == cfg.XeFgPerfil) return;
            Config.XeFgPerfilSet(n);
            Log.Write("XeSS FG: calidad " + (n == 1 ? "Rendimiento" : "Calidad") + " (menu de ajustes)");
        }

        // (AjustesAplicar) solo ha cambiado esta fila: sin reabrir la imagen, el motor lo cambia en marcha
        bool XeFgPerfilSoloEsto(Dictionary<string, string> e, HashSet<string> cambiadas)
        {
            if (cambiadas.Count != 1 || !cambiadas.Contains("xeperf")) return false;
            XeFgPerfilAplicar(e);
            ThreadPool.QueueUserWorkItem(delegate { try { SyncEngine(); } catch (Exception ex) { Log.Error("XeSS FG: calidad al motor", ex); } });
            return true;
        }
    }
}
