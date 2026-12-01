// KvArchivo.cs - (2.1.0) el fichero clave=valor pequeño de los games\*.txt; antes vivia en MapaMandoUnificado.cs (quitado con el puente
// de mando de la Switch 2). C# 5
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    // Un fichero clave=valor pequeño (lo elegido en el menu: games\*.txt); lo usan los ajustes guardados
    sealed class KvArchivo
    {
        readonly object sync = new object();
        readonly string ruta;
        Dictionary<string, string> d;
        public KvArchivo(string rutaRelativa) { ruta = Path.Combine(Paths.Datos, rutaRelativa); }

        Dictionary<string, string> Cfg()
        {
            if (d != null) return d;
            d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(ruta))
                    foreach (string l in File.ReadAllLines(ruta))
                    {
                        int i = l.IndexOf('=');
                        if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
                    }
            }
            catch (Exception ex) { Log.Error("Leyendo " + ruta, ex); }
            return d;
        }
        public bool Tiene(string k) { lock (sync) return Cfg().ContainsKey(k); }
        public string Get(string k, string def) { string v; lock (sync) return Cfg().TryGetValue(k, out v) ? v : def; }
        public int GetI(string k, int def) { int n; return int.TryParse(Get(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : def; }
        public void Set(string k, string v)
        {
            lock (sync)
            {
                Cfg()[k] = v;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ruta));
                    StringBuilder sb = new StringBuilder();
                    foreach (KeyValuePair<string, string> kv in d) sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                    Guardado.Escribir(ruta, sb.ToString());
                }
                catch (Exception ex) { Log.Error("Guardando " + ruta, ex); }
            }
        }
    }

    // (2.1.0) games\mando_ps5.txt: lo que queda de lo que guardaba el puente de la PS5 (PuentePs5.cs, quitado): De-Vignette (MenuPestanas.cs) y
    // el mando de la app (MandosLista.cs). Un solo KvArchivo para los dos: cada Set escribe el fichero entero
    static class MenuGuardado
    {
        public static readonly KvArchivo MandoPs5 = new KvArchivo(@"games\mando_ps5.txt");
    }
}
