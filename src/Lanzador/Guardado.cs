// Guardado.cs - 28-11-2026 (1.3.13, agente APP3). C# 5
//
// El usuario: "el perfil se reinicia" / "que nunca se pierda". Lo que habia (codigo y registros del 23-28/11):
//  - casi todo lo elegido (games\*.txt, games\mando_ps5.txt, el ini) se guardaba con File.WriteAllText: trunca y luego escribe. La app
//    apaga el PC al apagarse la consola ("Consola apagada confirmada ... se apaga el PC", varias veces cada noche) y un corte a mitad
//    (apagado, cuelgue, la grafica perdida) deja el fichero vacio o cortado -> al abrir, el valor de serie;
//  - el ini que no se podia abrir (lo tenia otro programa: la copia de seguridad cada 2 min, un antivirus) tumbaba la carga; uno vacio
//    se leia como "sin nada" (todo de serie) y se volvia a escribir asi;
//  - games\profiles.txt: si leerlo fallaba a medias, la lista se quedaba vacia o incompleta y el siguiente guardado la escribia ASI encima
//    (todos los perfiles perdidos).
// Ahora: Escribir = a un .tmp en la misma carpeta, a disco de verdad (Flush(true)) y cambiado por el bueno de una vez (File.Replace),
// dejando el de antes como .copia; Leer = el bueno con reintentos si esta ocupado y, si falta, esta vacio o no se puede leer, el .copia
// (y si tampoco, null: quien llama NO escribe valores de serie encima si Ocupado() dice que el fichero existe pero no se pudo leer).
// --test-guardado[=<informe>]: escritura cortada, fichero vacio, ocupado y .copia, sobre una carpeta temporal propia.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ConsoleEnhancer
{
    static class Guardado
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly object sync = new object();
        // la copia del de antes (no .bak: profiles.txt.bak es la de antes del primer cambio de nombre de la sesion, VueltaJuego.cs)
        public const string Copia = ".copia";

        // El fichero entero o nada. copia = deja el de antes como <ruta>.copia (para los importantes: ini, perfiles, lo elegido del mando)
        public static void Escribir(string ruta, string texto, Encoding enc, bool copia)
        {
            if (enc == null) enc = Utf8;
            byte[] data = enc.GetBytes(texto ?? "");
            byte[] pre = enc.GetPreamble();
            string dir = Path.GetDirectoryName(ruta);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            lock (sync)
            {
                string tmp = ruta + ".tmp";
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (pre.Length > 0) fs.Write(pre, 0, pre.Length);
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }
                // (vacio a proposito: sin .copia, para que Leer no traiga lo de antes)
                if (copia && (texto ?? "").Trim().Length == 0) { try { File.Delete(ruta + Copia); } catch { } copia = false; }
                if (!File.Exists(ruta)) { File.Move(tmp, ruta); return; }
                string bak = copia ? ruta + Copia : null;
                // (un .copia bueno no se pisa con uno vacio: si el de ahora esta vacio, se deja el .copia de antes)
                if (bak != null) { try { if (new FileInfo(ruta).Length == 0) bak = null; } catch { bak = null; } }
                for (int i = 0; ; i++)
                {
                    try { File.Replace(tmp, ruta, bak, true); return; }
                    catch (IOException) { if (i >= 4) break; Thread.Sleep(40); }
                    catch (UnauthorizedAccessException) { if (i >= 4) break; Thread.Sleep(40); }
                }
                // (otro programa con el fichero abierto sin compartir el borrado: copia normal; el .tmp completo queda hasta que salga bien)
                if (bak != null) { try { File.Copy(ruta, bak, true); } catch { } }
                File.Copy(tmp, ruta, true);
                try { File.Delete(tmp); } catch { }
            }
        }
        public static void Escribir(string ruta, string texto) { Escribir(ruta, texto, Utf8, false); }

        // El texto del fichero (o de su .copia si el bueno esta vacio -una escritura cortada- o no se puede leer). Si NO esta, null: borrarlo es a
        // proposito en varios sitios (last_game.txt, la marca de apagado) y no se resucita. null = ninguno. deQuien: lo que se uso
        public static string Leer(string ruta, Encoding enc, out string deQuien)
        {
            deQuien = null;
            string t = LeerUno(ruta, enc);
            if (!string.IsNullOrEmpty(t) && t.Trim().Length > 0) { deQuien = ruta; return t; }
            if (!File.Exists(ruta)) return null;
            string b = LeerUno(ruta + Copia, enc);
            if (!string.IsNullOrEmpty(b) && b.Trim().Length > 0)
            {
                deQuien = ruta + Copia;
                Log.Write("Guardado: " + Path.GetFileName(ruta) + (t == null ? " no se puede leer" : " esta vacio") + ": se usa su copia (.copia)");
                return b;
            }
            if (t != null) deQuien = ruta;
            return t;
        }
        public static string Leer(string ruta) { string d; return Leer(ruta, null, out d); }

        public static string[] LeerLineas(string ruta, Encoding enc)
        {
            string d;
            string t = Leer(ruta, enc, out d);
            if (t == null) return null;
            return t.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        // Si el fichero esta vacio (escritura cortada) y su .copia tiene algo, se vuelve a poner el .copia. true = recuperado (uno que falta no:
        // puede ser a proposito)
        public static bool Recuperar(string ruta)
        {
            try
            {
                if (!File.Exists(ruta) || new FileInfo(ruta).Length > 0) return false;
                string b = LeerUno(ruta + Copia, null);
                if (string.IsNullOrEmpty(b) || b.Trim().Length == 0) return false;
                lock (sync) File.Copy(ruta + Copia, ruta, true);
                Log.Write("Guardado: " + ruta + " estaba vacio: recuperado de su copia (" + Copia + ")");
                return true;
            }
            catch (Exception ex) { Log.Error("Guardado: recuperando " + ruta, ex); return false; }
        }

        // ¿Existe pero no se ha podido leer (ni su .copia)? Entonces quien llama no debe escribir lo de serie encima
        public static bool Ocupado(string ruta)
        {
            try { return File.Exists(ruta) && LeerUno(ruta, null) == null && LeerUno(ruta + Copia, null) == null; }
            catch { return true; }
        }

        // Leer uno, con reintentos si esta ocupado (la copia de seguridad, un antivirus). null = no esta o no se pudo
        static string LeerUno(string ruta, Encoding enc)
        {
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    if (!File.Exists(ruta)) return null;
                    using (FileStream fs = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader r = enc != null ? new StreamReader(fs, enc, true) : new StreamReader(fs, true))
                        return r.ReadToEnd();
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (IOException) { Thread.Sleep(50); }
                catch (UnauthorizedAccessException) { Thread.Sleep(50); }
            }
            return null;
        }

        // ---------------- --test-guardado[=<informe>] ----------------
        public static int Prueba(string informe)
        {
            StringBuilder sb = new StringBuilder();
            int fallos = 0;
            string dir = Path.Combine(Path.GetTempPath(), "ce_test_guardado_" + System.Diagnostics.Process.GetCurrentProcess().Id);
            Action<bool, string> mira = delegate (bool ok, string que) { sb.AppendLine((ok ? "  ok    " : "  FALLO ") + que); if (!ok) fallos++; };
            Action<string> log0 = Log.Hook;
            Log.Hook = delegate (string m) { sb.AppendLine("    (log) " + m); };
            try
            {
                Directory.CreateDirectory(dir);
                string f = Path.Combine(dir, "games", "lo_elegido.txt");
                Escribir(f, "uno\r\n", Utf8, true);
                mira(Leer(f) == "uno\r\n" && !File.Exists(f + ".tmp"), "primera escritura (sin .tmp a medias)");
                Escribir(f, "dos\r\n", Utf8, true);
                mira(Leer(f) == "dos\r\n" && File.Exists(f + Copia) && File.ReadAllText(f + Copia) == "uno\r\n", "segunda: la de antes queda en .copia");
                // escritura cortada a mitad (como un File.WriteAllText con el PC apagandose): el fichero vacio -> se usa el .copia
                File.WriteAllText(f, "");
                mira(Leer(f) == "uno\r\n", "fichero vacio (escritura cortada): se lee el .copia");
                // y guardar encima de uno vacio no pisa el .copia bueno
                Escribir(f, "tres\r\n", Utf8, true);
                mira(Leer(f) == "tres\r\n" && File.ReadAllText(f + Copia) == "uno\r\n", "guardar sobre el vacio no pisa el .copia bueno");
                // un .tmp a medias de una vez anterior no estorba
                File.WriteAllText(f + ".tmp", "basura a me");
                Escribir(f, "cuatro\r\n", Utf8, true);
                mira(Leer(f) == "cuatro\r\n" && !File.Exists(f + ".tmp"), ".tmp a medias de antes: se sustituye");
                // borrado a proposito (last_game.txt, la marca de apagado): no vuelve de su .copia
                File.Delete(f);
                mira(Leer(f) == null && !Recuperar(f) && !File.Exists(f), "borrado a proposito: no se resucita");
                // vacio a proposito (Escribir con ""): tampoco
                Escribir(f, "cinco\r\n", Utf8, true); Escribir(f, "seis\r\n", Utf8, true); Escribir(f, "", Utf8, true);
                mira(Leer(f) == "" && !File.Exists(f + Copia), "vacio a proposito: se lee vacio (sin .copia)");
                // ocupado sin compartir: Leer espera y acaba devolviendo el .copia; Ocupado() dice que no se escriba lo de serie
                string g = Path.Combine(dir, "ocupado.ini");
                Escribir(g, "clave=1\r\n", Utf8, true);
                Escribir(g, "clave=2\r\n", Utf8, true);
                using (new FileStream(g, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    mira(Leer(g) == "clave=1\r\n", "ocupado por otro: se lee su .copia");
                    File.Delete(g + Copia);
                    mira(Leer(g) == null && Ocupado(g), "ocupado y sin .copia: null y Ocupado (no escribir lo de serie)");
                }
                mira(Leer(g) == "clave=2\r\n" && !Ocupado(g), "libre otra vez: el bueno");
                mira(Leer(Path.Combine(dir, "no_esta.txt")) == null && !Ocupado(Path.Combine(dir, "no_esta.txt")), "no esta: null, no ocupado");
                // perfiles: un profiles.txt cortado (vacio) se lee de su .copia y el guardado siguiente no lo deja vacio
                string pdir = Path.Combine(dir, "perfiles");
                Directory.CreateDirectory(pdir);
                string pf = Path.Combine(pdir, "profiles.txt");
                File.WriteAllText(pf + Copia, "# cab\r\nPS5: Bloodborne|1920x1080|4|2|1|1|30|1|1|,vfg\r\nConsola|1920x1080|3|1|0|1|30|1|1|,vfg\r\n", Utf8);
                File.WriteAllText(pf, "");
                int n = GameProfiles.PruebaCarga(pdir);
                mira(n == 2, "profiles.txt vacio: los 2 perfiles de su .copia (" + n + ")");
                string[] ls = File.ReadAllLines(pf, Encoding.UTF8);
                int conDatos = 0; foreach (string l in ls) if (l.Length > 0 && !l.StartsWith("#")) conDatos++;
                mira(conDatos == 3, "guardado despues de uno nuevo: 3 perfiles, ninguno perdido (" + conDatos + ")");
            }
            catch (Exception ex) { mira(false, "excepcion: " + ex); }
            finally
            {
                Log.Hook = log0;
                try { GameProfiles.FinPrueba(); } catch { }
                try { Directory.Delete(dir, true); } catch { }
            }
            sb.Insert(0, "--test-guardado: " + fallos + " fallos\r\n");
            try { if (!string.IsNullOrEmpty(informe)) File.WriteAllText(informe, sb.ToString(), Utf8); } catch { }
            Console.WriteLine(sb.ToString());
            return fallos;
        }
    }
}
