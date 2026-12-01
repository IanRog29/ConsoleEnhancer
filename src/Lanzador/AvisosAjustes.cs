// AvisosAjustes.cs - 27-11-2026 (1.3.13). C# 5
//
// El usuario: "en el menu de ajustes añade una opcion de desactivar los textos que salen al aplicar ajustes". Fila "Textos al aplicar ajustes"
// (Si / No; de serie Si), guardada en games\textos_ajustes.txt. Con No no salen "Aplicando ajustes", "Ajustes aplicados ...", "... para que
// quepa" ni los de los atajos del mando, y la pantalla de entre un ajuste y otro va sin texto. Los avisos de fallos (punto rojo) siguen.
using System;
using System.Collections.Generic;
using System.IO;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        static int textosAjustes = -1;
        // (29-11, el usuario: "el texto de que esta listo y asi no lo pongas, que ya este listo cuando cargue") con la pantalla de carga de
        // Aplicar a la vista y unos segundos despues, ninguno de los avisos de aplicar ajustes (PantallaCalculo.cs pone CalSilencioHasta)
        public static DateTime CalSilencioHasta = DateTime.MinValue;
        public static bool TextosAhora { get { return TextosAjustes && DateTime.Now > CalSilencioHasta; } }
        static string TextosFile { get { return Path.Combine(Paths.Datos, @"games\textos_ajustes.txt"); } }
        public static bool TextosAjustes
        {
            get
            {
                if (textosAjustes < 0)
                {
                    textosAjustes = 0; return false;   // (29-11: sin la opcion; los textos de la app siempre en No)
                    textosAjustes = 1;
                    try { if (File.Exists(TextosFile) && File.ReadAllText(TextosFile).Trim() == "0") textosAjustes = 0; } catch { }
                }
                return textosAjustes == 1;
            }
            set
            {
                textosAjustes = value ? 1 : 0;
                try { Directory.CreateDirectory(Path.GetDirectoryName(TextosFile)); Guardado.Escribir(TextosFile, value ? "1" : "0"); }
                catch (Exception ex) { Log.Error("Textos al aplicar ajustes: guardando lo elegido", ex); }
            }
        }
    }

    partial class TrayApp
    {
        // Los textos de aplicar ajustes (en los dos idiomas); lo demas (el menu de la consola, un fallo) sale igual
        static readonly string[] TextosDeAjustes = {
            "Ajustes aplicados", "Settings applied", "preparando", "getting ready", "para que quepa", "so it fits", "ya activo", "already on",
            "Generación · ", "Frame generation · ", "DLSS 5 · ", "Captura · ", "Capture · " };

        internal static bool EsTextoDeAjustes(string texto)
        {
            if (texto == null) return false;
            foreach (string t in TextosDeAjustes) if (texto.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        FilaAjuste TextosFila()
        {
            FilaAjuste f = new FilaAjuste { Id = "textos", Nombre = Tx.T("Textos al aplicar ajustes", "Messages when applying settings") };
            string v = Config.TextosAjustes ? "1" : "0";
            f.Poner(SiNo(), SiNoTxt(), v, v);
            return f;
        }

        void TextosAplicar(Dictionary<string, string> e)
        {
            string v = AjVal(e, "textos");
            if (v == null || (v == "1") == Config.TextosAjustes) return;
            Config.TextosAjustes = v == "1";
            Log.Write("Textos al aplicar ajustes: " + (v == "1" ? "si" : "no") + " (menu de ajustes)");
            if (v != "1") TextosQuitarYa();
        }

        // (con los textos en No) lo que no se enseña, solo al log
        static void TextoCallado(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Log.Write("Aviso sin enseñar (textos de la app en No): " + text);
        }

        // (1.3.13; el usuario: "al ponerla en No y pulsar Aplicar, los textos de la app deben dejar de mostrarse en pantalla inmediatamente")
        // Antes solo dejaban de salir los de despues: el que ya estaba en pantalla seguia sus 2,5-7 s, lo que esperaba en la cola salia igual
        // y el motor seguia con textos=1 (sus avisos de calidad) hasta el siguiente cambio de ajustes. Ahora, al momento: fuera los de la cola
        // (los rojos se quedan), el motor quita el que enseña (switch2-osd-quitar, Osd.Hide) y recibe textos=0
        void TextosQuitarYa()
        {
            try
            {
                int quitados = 0;
                lock (osdQueue) quitados = osdQueue.RemoveAll(delegate (string c) { return c != null && c.IndexOf("\"warn\"", StringComparison.Ordinal) < 0; });
                lock (cmdQueue) cmdQueue.Add(JsonCmd("script-message", "switch2-osd-quitar"));
                SyncEngine();
                Log.Write("Textos de la app en No: fuera de la pantalla ya (" + quitados + " en cola quitados)");
            }
            catch (Exception ex) { Log.Error("Textos de la app: quitandolos de la pantalla", ex); }
        }

        // (AjustesAplicar) solo ha cambiado esta fila: nada que reabrir
        bool TextosSoloEsto(Dictionary<string, string> e, HashSet<string> cambiadas)
        {
            if (cambiadas.Count != 1 || !cambiadas.Contains("textos")) return false;
            TextosAplicar(e);
            return true;
        }
    }
}
