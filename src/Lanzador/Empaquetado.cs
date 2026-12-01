using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace ConsoleEnhancer
{
    // (1.3.13, "metelo todo en el ConsoleEnhancer.exe") El motor va dentro del exe de la app (comprimido, lo mete
    // scripts\empaquetar.ps1). Al abrirse, antes de arrancar nada, deja en su carpeta los que lleve si son distintos: actualizar la app es
    // cambiar solo ConsoleEnhancer.exe. Sin ellos dentro (compilacion de pruebas) no toca nada.
    static class CeEmpaquetado
    {
        static readonly string[][] Piezas = {
            new[] { "CE.Motor.gz", @"engine\ConsoleEnhancerEngine.exe" },
            // (2.1.0: fuera el puente del mando de la PS5 -puente\CePuentePs5.exe y su fuente- y bt\CeBt.exe / ce_switch2.py, el mando a la Switch 2)
        };

        // Las piezas grandes de la IA (Enhanced RT "Con IA"): para no descomprimir 80 MB en cada arranque, se reconocen por la cola del gzip
        // (suma y tamano), apuntada al lado de cada fichero.
        static readonly string[][] Grandes = {
            new[] { "CE.Ia.Prof.gz", @"ia\CeProf.dll" },
            new[] { "CE.Ia.Ort.gz", @"ia\onnxruntime.dll" },
            new[] { "CE.Ia.Dml.gz", @"ia\DirectML.dll" },
            new[] { "CE.Ia.Modelo.gz", @"ia\profundidad.onnx" },
            new[] { "CE.Ia.Licencias.gz", @"ia\LICENCIAS.txt" },
        };

        static void InstalaGrande(string carpeta, string[] p)
        {
            string destino = Path.Combine(carpeta, p[1]), marca = destino + ".marca";
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(p[0]))
                {
                    if (s == null) return;
                    byte[] cola = new byte[8];
                    s.Seek(-8, SeekOrigin.End);
                    for (int n = 0, r; n < 8; n += r) if ((r = s.Read(cola, n, 8 - n)) <= 0) throw new EndOfStreamException();
                    string id = BitConverter.ToString(cola);
                    long largo = BitConverter.ToUInt32(cola, 4);
                    if (File.Exists(destino) && new FileInfo(destino).Length == largo && File.Exists(marca) && File.ReadAllText(marca) == id) return;
                    s.Seek(0, SeekOrigin.Begin);
                    Directory.CreateDirectory(Path.GetDirectoryName(destino));
                    string tmp = destino + ".nuevo";
                    using (GZipStream z = new GZipStream(s, CompressionMode.Decompress))
                    using (FileStream f = File.Create(tmp)) z.CopyTo(f);
                    if (File.Exists(destino)) File.Replace(tmp, destino, null, true); else File.Move(tmp, destino);
                    File.WriteAllText(marca, id);
                    Log.Write("Empaquetado: " + p[1] + " puesto al dia (" + largo + " bytes)");
                }
            }
            catch (Exception ex)
            {
                Log.Error("Empaquetado: no se pudo poner al dia " + p[1], ex);
                try { File.Delete(destino + ".nuevo"); } catch { }
            }
        }

        public static void Instala(string carpeta)
        {
            foreach (string[] p in Grandes) InstalaGrande(carpeta, p);
            foreach (string[] p in Piezas)
            {
                string destino = Path.Combine(carpeta, p[1]);
                try
                {
                    byte[] nuevo = Lee(p[0]);
                    if (nuevo == null) continue;
                    if (File.Exists(destino) && new FileInfo(destino).Length == nuevo.Length && Igual(File.ReadAllBytes(destino), nuevo)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(destino));
                    string tmp = destino + ".nuevo";
                    File.WriteAllBytes(tmp, nuevo);
                    if (File.Exists(destino)) File.Replace(tmp, destino, null, true); else File.Move(tmp, destino);
                    Log.Write("Empaquetado: " + p[1] + " puesto al dia (" + nuevo.Length + " bytes)");
                }
                catch (Exception ex)
                {
                    // (en uso, carpeta de solo lectura, antivirus): se sigue con el que haya, dicho en el registro
                    Log.Error("Empaquetado: no se pudo poner al dia " + p[1] + " (se usa el que hay)", ex);
                    try { File.Delete(destino + ".nuevo"); } catch { }
                }
            }
        }

        static byte[] Lee(string nombre)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(nombre))
            {
                if (s == null) return null;
                using (GZipStream z = new GZipStream(s, CompressionMode.Decompress))
                using (MemoryStream m = new MemoryStream())
                {
                    z.CopyTo(m);
                    return m.ToArray();
                }
            }
        }

        static bool Igual(byte[] a, byte[] b)
        {
            using (SHA256 h = SHA256.Create())
            {
                byte[] x = h.ComputeHash(a), y = h.ComputeHash(b);
                for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
                return true;
            }
        }
    }
}
