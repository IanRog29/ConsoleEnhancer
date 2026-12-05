// SteamAcceso.cs - 24-11-2026 (1.3.3, VARIOS): "Añadir a Steam" en el panel de ajustes (ConsoleEnhancer Settings.exe, src\Lanzador\Panel.cs).
//
// El usuario: "Si es legal añade en los ajustes generales de la app (los del archivo) una opcion de añadir a steam para que aparezca en la
// app." Es lo mismo que hace Steam con "Añadir un juego ajeno a Steam": una entrada en el shortcuts.vdf del usuario de Steam
// (<Steam>\userdata\<id de cuenta>\config\shortcuts.vdf, formato KeyValues binario). Se escribe solo:
//  - con una lectura completa del archivo que entiende TODO lo que trae (si hay algo raro o esta cortado, no se toca y se dice);
//  - sin duplicar: si ya hay una entrada de ConsoleEnhancer (por el nombre del exe o el de la app) se actualiza esa (la ruta de una version
//    nueva en otra carpeta), con su appid de siempre (sus horas y colecciones se quedan);
//  - con copia de seguridad: shortcuts.vdf.antes-ce (la primera vez, la de antes de ConsoleEnhancer) y shortcuts.vdf.ce-copia (la ultima);
//    se escribe en un archivo aparte, se vuelve a leer para comprobarlo y solo entonces sustituye al de verdad;
//  - con el icono de la app (un .ico en la carpeta de los ajustes, que sobrevive a las versiones nuevas) y sin el overlay de Steam (no se
//    mete en el motor);
//  - Steam lee el archivo al abrirse: si esta abierto, el panel ofrece cerrarlo y volverlo a abrir (y si no, avisa de que hay que hacerlo).
// "Quitar de Steam" borra solo las entradas de ConsoleEnhancer (las demas, byte a byte como estaban). Clave del ini steam_acceso (0 de serie):
// 1 = puesto desde el panel; con ella a 1, al abrir la app con Steam cerrado se corrige la ruta si apunta a otra carpeta (version nueva).
// Pruebas: CE_STEAM_DIR=<carpeta falsa con userdata\...> (nunca cierra ni abre Steam) y --test-steam. C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ConsoleEnhancer
{
    static class SteamAcceso
    {
        public const string Nombre = "ConsoleEnhancer";
        const string ExeNombre = "ConsoleEnhancer.exe";
        // 05-12 (2.2.31) El usuario: "hay alguna forma de el modo reposo de la consola enhancer meterlo en el big picture?". El menu de
        // apagado de Big Picture es de Steam (su "Suspender" es el de Windows): un segundo acceso, «Modo reposo», el mismo exe con --reposo
        // (Reposo.cs: la espera ligera ya, como al apagar la consola). Se reconoce por las opciones de lanzamiento, no por el nombre.
        // Clave del ini steam_reposo (1 de serie; 0 = sin el acceso)
        public const string ArgReposo = "--reposo";
        static string NombreReposo { get { return Deteccion.Tx.T("Modo reposo", "Sleep mode"); } }
        // (2.2.31) Y: "lo que no quiero es que console enhancer y el modo reposo cada vez que se abra otro juego se muevan a la derecha".
        // Los recientes de Big Picture van por LastPlayTime (la de los accesos, en el shortcuts.vdf: Steam la pone al abrirlos). Con una
        // fecha fija en el futuro (2033) los dos van siempre primero: el modo reposo el de mas a la izquierda y ConsoleEnhancer a su derecha
        // (el usuario: "lo logico es que el modo reposo sea lo que esta mas a la izquierda"). Steam la cambia al
        // abrirlos y solo lee el archivo al arrancar: se vuelve a poner con Steam cerrado (al abrir la app, al iniciar Windows antes de
        // Big Picture y en el modo reposo, que cierra y abre Steam con la pantalla apagada: OrdenEnEspera). steam_orden_fijo=0: sin tocarla
        const int OrdenReposo = 2000000000, OrdenCe = 1999999999;
        public static string RaizPrueba;   // (pruebas: la carpeta de Steam falsa; tambien CE_STEAM_DIR)

        // ------------------------------------------------------------------ KeyValues binario
        sealed class Nodo
        {
            public byte Tipo;          // 0 mapa, 1 texto, 2 int32, 3 float, 4 puntero, 5 texto ancho, 6 color, 7 uint64, 10 int64
            public string Clave;
            public byte[] Valor;       // texto (UTF-8 sin el 0 final) o los bytes fijos; null en un mapa
            public List<Nodo> Hijos;   // mapa
            public string Texto { get { return Valor == null ? "" : Encoding.UTF8.GetString(Valor); } }
            public Nodo Hijo(string k)
            {
                if (Hijos == null) return null;
                foreach (Nodo n in Hijos) if (string.Equals(n.Clave, k, StringComparison.OrdinalIgnoreCase)) return n;
                return null;
            }
        }

        sealed class Lector
        {
            readonly byte[] b; int p;
            public Lector(byte[] datos) { b = datos; }
            byte[] HastaCero()
            {
                int i = p;
                while (i < b.Length && b[i] != 0) i++;
                if (i >= b.Length) throw new InvalidDataException("texto sin terminar en " + p);
                byte[] r = new byte[i - p];
                Buffer.BlockCopy(b, p, r, 0, r.Length);
                p = i + 1;
                return r;
            }
            byte[] Fijos(int n)
            {
                if (p + n > b.Length) throw new InvalidDataException("cortado en " + p);
                byte[] r = new byte[n];
                Buffer.BlockCopy(b, p, r, 0, n);
                p += n;
                return r;
            }
            // Hijos de un mapa hasta su 8 (arriba del todo, hasta el 8 final o el final del archivo)
            public List<Nodo> Mapa(bool raiz)
            {
                List<Nodo> l = new List<Nodo>();
                while (true)
                {
                    if (p >= b.Length) { if (raiz) return l; throw new InvalidDataException("mapa sin cerrar"); }
                    byte t = b[p++];
                    if (t == 8 || t == 11)
                    {
                        if (raiz && p != b.Length) throw new InvalidDataException("datos despues del final en " + p);
                        return l;
                    }
                    Nodo n = new Nodo { Tipo = t, Clave = Encoding.UTF8.GetString(HastaCero()) };
                    switch (t)
                    {
                        case 0: n.Hijos = Mapa(false); break;
                        case 1: n.Valor = HastaCero(); break;
                        case 2: case 3: case 4: case 6: n.Valor = Fijos(4); break;
                        case 7: case 10: n.Valor = Fijos(8); break;
                        case 5:
                            {
                                int i = p;
                                while (i + 1 < b.Length && (b[i] != 0 || b[i + 1] != 0)) i += 2;
                                if (i + 1 >= b.Length) throw new InvalidDataException("texto ancho sin terminar");
                                n.Valor = Fijos(i - p); p += 2;
                                break;
                            }
                        default: throw new InvalidDataException("tipo desconocido " + t + " en " + (p - 1));
                    }
                    l.Add(n);
                }
            }
        }

        static void Escribe(Stream s, List<Nodo> l)
        {
            foreach (Nodo n in l)
            {
                s.WriteByte(n.Tipo);
                byte[] k = Encoding.UTF8.GetBytes(n.Clave ?? "");
                s.Write(k, 0, k.Length); s.WriteByte(0);
                if (n.Tipo == 0) { Escribe(s, n.Hijos ?? new List<Nodo>()); s.WriteByte(8); }
                else if (n.Tipo == 1) { s.Write(n.Valor, 0, n.Valor.Length); s.WriteByte(0); }
                else if (n.Tipo == 5) { s.Write(n.Valor, 0, n.Valor.Length); s.WriteByte(0); s.WriteByte(0); }
                else s.Write(n.Valor, 0, n.Valor.Length);
            }
        }
        static byte[] Serializa(List<Nodo> raiz)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                Escribe(ms, raiz);
                ms.WriteByte(8);
                return ms.ToArray();
            }
        }
        static List<Nodo> Lee(byte[] datos) { return new Lector(datos).Mapa(true); }

        static Nodo Txt(string k, string v) { return new Nodo { Tipo = 1, Clave = k, Valor = Encoding.UTF8.GetBytes(v ?? "") }; }
        static Nodo Int(string k, int v) { return new Nodo { Tipo = 2, Clave = k, Valor = BitConverter.GetBytes(v) }; }
        static void PonTxt(Nodo e, string k, string v)
        {
            Nodo n = e.Hijo(k);
            if (n == null) { e.Hijos.Add(Txt(k, v)); return; }
            n.Tipo = 1; n.Valor = Encoding.UTF8.GetBytes(v ?? "");
        }
        static void PonInt(Nodo e, string k, int v)
        {
            Nodo n = e.Hijo(k);
            if (n == null) { e.Hijos.Add(Int(k, v)); return; }
            n.Tipo = 2; n.Valor = BitConverter.GetBytes(v);
        }

        // ------------------------------------------------------------------ donde esta Steam
        public sealed class Estado
        {
            public bool HaySteam, Abierto, Puesto, RutaVieja, Error;
            public bool ReposoPuesto, OrdenMal;   // (2.2.31)
            public uint IdCe, IdReposo;   // (2.2.34: el appid sin signo de los dos accesos; SteamOrden.cs)
            public string Raiz, Cuenta, Vdf, RutaPuesta, SteamExe, Detalle;
        }

        static bool EsPrueba { get { return Raiz0() != null; } }
        static string Raiz0()
        {
            if (!string.IsNullOrEmpty(RaizPrueba)) return RaizPrueba;
            string e = Environment.GetEnvironmentVariable("CE_STEAM_DIR");
            return string.IsNullOrEmpty(e) ? null : e;
        }

        static string RegTexto(string clave, string valor)
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(clave)) { object o = k != null ? k.GetValue(valor) : null; return o != null ? o.ToString() : null; } }
            catch { return null; }
        }
        static int RegInt(string clave, string valor)
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(clave)) { object o = k != null ? k.GetValue(valor) : null; return o is int ? (int)o : 0; } }
            catch { return 0; }
        }

        public static string RutaExe { get { return Path.Combine(Paths.AppDir, ExeNombre); } }
        public static string Icono { get { return Path.Combine(Paths.Datos, @"steam\ConsoleEnhancer.ico"); } }
        public static string IconoReposo { get { return Path.Combine(Paths.Datos, @"steam\ModoReposo.png"); } }

        // (2.2.31) el icono del modo reposo (la luna de SteamArte), en PNG: Steam lo lee igual que un .ico
        static bool PonIconoReposo()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(IconoReposo));
                using (System.Drawing.Bitmap b = SteamArte.Dibuja("_icon", true))
                using (MemoryStream ms = new MemoryStream())
                {
                    b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    byte[] bytes = ms.ToArray();
                    if (!File.Exists(IconoReposo) || new FileInfo(IconoReposo).Length != bytes.Length) File.WriteAllBytes(IconoReposo, bytes);
                }
                return true;
            }
            catch (Exception ex) { Log.Error("Steam: el icono del modo reposo", ex); return false; }
        }

        public static Estado Mira()
        {
            Estado s = new Estado();
            try
            {
                string raiz = Raiz0();
                if (raiz == null)
                {
                    raiz = RegTexto(@"Software\Valve\Steam", "SteamPath");
                    if (raiz != null) raiz = raiz.Replace('/', '\\');
                    s.SteamExe = RegTexto(@"Software\Valve\Steam", "SteamExe");
                    if (s.SteamExe != null) s.SteamExe = s.SteamExe.Replace('/', '\\');
                    else if (raiz != null) s.SteamExe = Path.Combine(raiz, "steam.exe");
                }
                if (raiz == null || !Directory.Exists(Path.Combine(raiz, "userdata"))) { s.Detalle = "Steam no esta instalado (sin userdata)"; return s; }
                s.Raiz = raiz;
                s.Cuenta = Cuenta(raiz);
                if (s.Cuenta == null) { s.Detalle = "Steam sin ningun usuario que haya entrado"; return s; }
                s.HaySteam = true;
                s.Vdf = Path.Combine(raiz, "userdata", s.Cuenta, "config", "shortcuts.vdf");
                s.Abierto = SteamAbierto();
                if (File.Exists(s.Vdf))
                {
                    List<Nodo> r = Lee(File.ReadAllBytes(s.Vdf));
                    Nodo lista = Lista(r, false);
                    if (lista != null)
                        foreach (Nodo e in lista.Hijos)
                        {
                            if (EsReposo(e)) { s.ReposoPuesto = true; s.IdReposo = AppIdDe(e); if (OrdenFijo && Ultima(e) != OrdenReposo) s.OrdenMal = true; }
                            if (EsNuestra(e))
                            {
                                if (OrdenFijo && Ultima(e) != OrdenCe) s.OrdenMal = true;
                                s.IdCe = AppIdDe(e);
                                s.Puesto = true;
                                Nodo ex = e.Hijo("Exe");
                                s.RutaPuesta = ex != null ? ex.Texto.Trim('"') : "";
                                s.RutaVieja = !string.Equals(Path.GetFullPath(s.RutaPuesta.Length > 0 ? s.RutaPuesta : "x"), Path.GetFullPath(RutaExe), StringComparison.OrdinalIgnoreCase);
                            }
                        }
                }
                s.Detalle = "Steam en " + raiz + ", cuenta " + s.Cuenta + (s.Abierto ? " (abierto)" : " (cerrado)") +
                            (s.Puesto ? ", ConsoleEnhancer puesto (" + s.RutaPuesta + (s.RutaVieja ? ", ruta de otra carpeta" : "") + ")" : ", sin ConsoleEnhancer") +
                            (s.ReposoPuesto ? ", modo reposo puesto" : "") + (s.OrdenMal ? ", orden por fijar" : "");
            }
            catch (Exception ex) { s.Error = true; s.Detalle = "no se puede leer el shortcuts.vdf: " + ex.Message; }
            return s;
        }

        // La cuenta: la de Steam abierto (ActiveUser), la ultima que entro (loginusers.vdf MostRecent) o la carpeta tocada mas tarde
        static string Cuenta(string raiz)
        {
            string ud = Path.Combine(raiz, "userdata");
            List<string> hay = new List<string>();
            foreach (string d in Directory.GetDirectories(ud))
            {
                string n = Path.GetFileName(d);
                uint id;
                if (uint.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0) hay.Add(n);
            }
            if (hay.Count == 0) return null;
            if (!EsPrueba)
            {
                int act = RegInt(@"Software\Valve\Steam\ActiveProcess", "ActiveUser");
                if (act != 0 && hay.Contains(((uint)act).ToString(CultureInfo.InvariantCulture))) return ((uint)act).ToString(CultureInfo.InvariantCulture);
            }
            try
            {
                string lu = Path.Combine(raiz, @"config\loginusers.vdf");
                if (File.Exists(lu))
                {
                    string t = File.ReadAllText(lu);
                    foreach (Match m in Regex.Matches(t, "\"(\\d{17})\"\\s*\\{([^}]*)\\}"))
                        if (Regex.IsMatch(m.Groups[2].Value, "\"(?i:mostrecent)\"\\s*\"1\""))
                        {
                            ulong id64 = ulong.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                            string c = (id64 - 76561197960265728UL).ToString(CultureInfo.InvariantCulture);
                            if (hay.Contains(c)) return c;
                        }
                }
            }
            catch { }
            string mejor = null; DateTime t0 = DateTime.MinValue;
            foreach (string c in hay)
            {
                string cfg = Path.Combine(ud, c, "config");
                DateTime t = Directory.Exists(cfg) ? Directory.GetLastWriteTimeUtc(cfg) : Directory.GetLastWriteTimeUtc(Path.Combine(ud, c));
                if (mejor == null || t > t0) { mejor = c; t0 = t; }
            }
            return mejor;
        }

        static bool SteamAbierto()
        {
            if (EsPrueba) return Environment.GetEnvironmentVariable("CE_STEAM_ABIERTO") == "1";
            try { Process[] p = Process.GetProcessesByName("steam"); foreach (Process x in p) x.Dispose(); return p.Length > 0; }
            catch { return false; }
        }

        static Nodo Lista(List<Nodo> raiz, bool crear)
        {
            foreach (Nodo n in raiz) if (n.Tipo == 0 && string.Equals(n.Clave, "shortcuts", StringComparison.OrdinalIgnoreCase)) return n;
            if (!crear) return null;
            Nodo l = new Nodo { Tipo = 0, Clave = "shortcuts", Hijos = new List<Nodo>() };
            raiz.Add(l);
            return l;
        }

        static bool EsNuestra(Nodo e)
        {
            if (e.Tipo != 0 || e.Hijos == null) return false;
            if (EsReposo(e)) return false;   // (2.2.31: el mismo exe con --reposo es el otro acceso)
            Nodo exe = e.Hijo("Exe"), nom = e.Hijo("AppName") ?? e.Hijo("appname");
            string x = exe != null ? exe.Texto.Trim().Trim('"') : "";
            string fn = "";
            try { fn = Path.GetFileName(x); } catch { }
            return string.Equals(fn, ExeNombre, StringComparison.OrdinalIgnoreCase) ||
                   (nom != null && string.Equals(nom.Texto.Trim(), Nombre, StringComparison.OrdinalIgnoreCase));
        }

        // (2.2.31) El acceso «Modo reposo»: el exe de la app con --reposo en las opciones
        static bool EsReposo(Nodo e)
        {
            if (e.Tipo != 0 || e.Hijos == null) return false;
            Nodo exe = e.Hijo("Exe"), op = e.Hijo("LaunchOptions");
            string fn = "";
            try { fn = Path.GetFileName(exe != null ? exe.Texto.Trim().Trim('"') : ""); } catch { }
            return string.Equals(fn, ExeNombre, StringComparison.OrdinalIgnoreCase) && op != null &&
                   Array.IndexOf(op.Texto.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries), ArgReposo) >= 0;
        }
        // 05-12 (2.2.38) El usuario: "na quita el modo reposo de steam". Sin el acceso: el que ya estaba se quita (con sus imagenes) al
        // sincronizar, como con steam_reposo=0. El --reposo del exe se queda (un acceso viejo sigue funcionando hasta que se quite)
        static bool ConReposo { get { return false; } }
        static bool OrdenFijo { get { return Ce.IniLeer("steam_orden_fijo") != "0"; } }
        static int Ultima(Nodo e)
        {
            Nodo n = e.Hijo("LastPlayTime");
            return n != null && n.Valor != null && n.Valor.Length == 4 ? BitConverter.ToInt32(n.Valor, 0) : 0;
        }
        // Las fechas fijas de los dos accesos; true = ha cambiado algo
        static bool PonOrden(Nodo lista)
        {
            if (!OrdenFijo) return false;
            bool c = false;
            foreach (Nodo e in lista.Hijos)
            {
                int quiero = EsReposo(e) ? OrdenReposo : EsNuestra(e) ? OrdenCe : 0;
                if (quiero == 0 || Ultima(e) == quiero) continue;
                PonInt(e, "LastPlayTime", quiero);
                c = true;
            }
            return c;
        }

        // El appid de un juego ajeno: crc32(exe + nombre) con el bit alto (como lo calcula Steam; luego se queda el que tenga)
        public static int AppId(string exe, string nombre)
        {
            byte[] b = Encoding.UTF8.GetBytes(exe + nombre);
            uint c = 0xFFFFFFFF;
            foreach (byte x in b)
            {
                c ^= x;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1;
            }
            c = ~c;
            return unchecked((int)(c | 0x80000000));
        }

        static Nodo Entrada(string exe, string dir, string icono) { return Entrada(exe, dir, icono, Nombre, ""); }
        static Nodo Entrada(string exe, string dir, string icono, string nombre, string opciones)
        {
            Nodo e = new Nodo { Tipo = 0, Clave = "0", Hijos = new List<Nodo>() };
            e.Hijos.Add(Int("appid", AppId(exe, nombre)));
            e.Hijos.Add(Txt("AppName", nombre));
            e.Hijos.Add(Txt("Exe", exe));
            e.Hijos.Add(Txt("StartDir", dir));
            e.Hijos.Add(Txt("icon", icono));
            e.Hijos.Add(Txt("ShortcutPath", ""));
            e.Hijos.Add(Txt("LaunchOptions", opciones ?? ""));
            e.Hijos.Add(Int("IsHidden", 0));
            e.Hijos.Add(Int("AllowDesktopConfig", 1));
            e.Hijos.Add(Int("AllowOverlay", 0));
            e.Hijos.Add(Int("OpenVR", 0));
            e.Hijos.Add(Int("Devkit", 0));
            e.Hijos.Add(Txt("DevkitGameID", ""));
            e.Hijos.Add(Int("DevkitOverrideAppID", 0));
            e.Hijos.Add(Int("LastPlayTime", 0));
            e.Hijos.Add(Txt("FlatpakAppID", ""));
            e.Hijos.Add(new Nodo { Tipo = 0, Clave = "tags", Hijos = new List<Nodo>() });
            return e;
        }

        static void Renumera(Nodo lista)
        {
            int i = 0;
            foreach (Nodo e in lista.Hijos) if (e.Tipo == 0) e.Clave = (i++).ToString(CultureInfo.InvariantCulture);
        }

        static bool PonIcono(out string det)
        {
            det = "";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Icono));
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Prisma.ico"))
                {
                    if (s == null) { det = "sin el icono en el exe"; return false; }
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        byte[] b = ms.ToArray();
                        if (!File.Exists(Icono) || new FileInfo(Icono).Length != b.Length) File.WriteAllBytes(Icono, b);
                    }
                }
                return true;
            }
            catch (Exception ex) { det = ex.Message; return false; }
        }

        // Escribe el vdf nuevo: aparte, comprobado al volver a leerlo, con las copias, y luego en su sitio
        static void Guarda(string vdf, List<Nodo> raiz)
        {
            byte[] nuevo = Serializa(raiz);
            Lee(nuevo);   // (lo que se va a escribir se entiende entero)
            Directory.CreateDirectory(Path.GetDirectoryName(vdf));
            string tmp = vdf + ".ce-nuevo";
            File.WriteAllBytes(tmp, nuevo);
            byte[] vuelta = File.ReadAllBytes(tmp);
            if (vuelta.Length != nuevo.Length) throw new IOException("el archivo nuevo no se escribio entero");
            if (File.Exists(vdf))
            {
                string antes = vdf + ".antes-ce";
                if (!File.Exists(antes)) File.Copy(vdf, antes, false);
                File.Copy(vdf, vdf + ".ce-copia", true);
                File.Copy(tmp, vdf, true);
                File.Delete(tmp);
            }
            else File.Move(tmp, vdf);
        }

        // Pone (o actualiza) ConsoleEnhancer y (2.2.31) el modo reposo, con su orden. false con det = por que no
        public static bool Poner(out string det)
        {
            Estado s = Mira();
            if (!s.HaySteam || s.Error) { det = s.Detalle; return false; }
            try
            {
                string icDet;
                bool ic = PonIcono(out icDet);
                string exe = "\"" + RutaExe + "\"", dir = "\"" + Paths.AppDir.TrimEnd('\\') + "\\\"", icono = ic ? Icono : RutaExe;
                List<Nodo> raiz = File.Exists(s.Vdf) ? Lee(File.ReadAllBytes(s.Vdf)) : new List<Nodo>();
                Nodo lista = Lista(raiz, true);
                Nodo nuestra = null, reposo = null;
                List<Nodo> sobran = new List<Nodo>();
                foreach (Nodo e in lista.Hijos)
                {
                    if (EsNuestra(e)) { if (nuestra == null) nuestra = e; else sobran.Add(e); }
                    else if (EsReposo(e)) { if (reposo == null && ConReposo) reposo = e; else sobran.Add(e); }
                }
                foreach (Nodo e in sobran) { if (EsReposo(e)) QuitaArte(s, AppIdDe(e)); lista.Hijos.Remove(e); }   // (si alguien la puso dos veces: una; el reposo con steam_reposo=0: fuera)
                bool cambio = sobran.Count > 0;
                string que;
                if (nuestra == null)
                {
                    lista.Hijos.Add(Entrada(exe, dir, icono));
                    que = "anadido";
                    cambio = true;
                }
                else
                {
                    bool igual = nuestra.Hijo("Exe") != null && nuestra.Hijo("Exe").Texto == exe && nuestra.Hijo("StartDir") != null && nuestra.Hijo("StartDir").Texto == dir &&
                                 nuestra.Hijo("icon") != null && nuestra.Hijo("icon").Texto == icono;
                    if (igual) que = "ya estaba";
                    else
                    {
                        PonTxt(nuestra, "Exe", exe); PonTxt(nuestra, "StartDir", dir); PonTxt(nuestra, "icon", icono);
                        if (nuestra.Hijo("appid") == null) PonInt(nuestra, "appid", AppId(exe, Nombre));
                        que = "actualizado (la ruta o el icono)";
                        cambio = true;
                    }
                }
                if (sobran.Count > 0) que += "; " + sobran.Count + " repetida(s) quitada(s)";
                // (2.2.31) el modo reposo
                if (ConReposo)
                {
                    string icR = PonIconoReposo() ? IconoReposo : RutaExe;
                    if (reposo == null)
                    {
                        lista.Hijos.Add(Entrada(exe, dir, icR, NombreReposo, ArgReposo));
                        que += "; modo reposo anadido";
                        cambio = true;
                    }
                    else if (reposo.Hijo("Exe") == null || reposo.Hijo("Exe").Texto != exe || reposo.Hijo("StartDir") == null || reposo.Hijo("StartDir").Texto != dir ||
                             reposo.Hijo("icon") == null || reposo.Hijo("icon").Texto != icR)
                    {
                        PonTxt(reposo, "Exe", exe); PonTxt(reposo, "StartDir", dir); PonTxt(reposo, "icon", icR);
                        que += "; modo reposo actualizado";
                        cambio = true;
                    }
                }
                if (PonOrden(lista)) { que += "; orden fijo (el modo reposo el primero y ConsoleEnhancer a su derecha)"; cambio = true; }
                if (cambio)
                {
                    Renumera(lista);
                    Guarda(s.Vdf, raiz);
                }
                Nodo puesta = null, puestaR = null;
                foreach (Nodo e in lista.Hijos) { if (puesta == null && EsNuestra(e)) puesta = e; if (puestaR == null && EsReposo(e)) puestaR = e; }
                det = que + " en " + s.Vdf + (ic ? "" : " (sin icono propio: " + icDet + ")") + Extras(s, puesta, false) + (puestaR != null ? " | modo reposo" + Extras(s, puestaR, true) : "");
                Log.Write("Steam: ConsoleEnhancer " + det);
                return true;
            }
            catch (Exception ex) { det = "no se ha tocado el shortcuts.vdf: " + ex.Message; Log.Write("Steam: " + det); return false; }
        }

        // Quita las entradas de ConsoleEnhancer (las demas, igual)
        public static bool Quitar(out string det)
        {
            Estado s = Mira();
            if (!s.HaySteam || s.Error) { det = s.Detalle; return false; }
            if (!s.Puesto) { det = "no estaba"; return true; }
            try
            {
                List<Nodo> raiz = Lee(File.ReadAllBytes(s.Vdf));
                Nodo lista = Lista(raiz, false);
                foreach (Nodo e in lista.Hijos) if (EsNuestra(e) || EsReposo(e)) QuitaArte(s, AppIdDe(e));   // (2.2.20: las imagenes que puso la app)
                int n = lista.Hijos.RemoveAll(delegate (Nodo e) { return EsNuestra(e) || EsReposo(e); });   // (2.2.31: y el modo reposo)
                Renumera(lista);
                Guarda(s.Vdf, raiz);
                det = "quitado (" + n + ") de " + s.Vdf;
                Log.Write("Steam: ConsoleEnhancer " + det);
                return true;
            }
            catch (Exception ex) { det = "no se ha tocado el shortcuts.vdf: " + ex.Message; Log.Write("Steam: " + det); return false; }
        }

        // ------------------------------------------------------------------ 2.2.20: imagenes de la biblioteca y Steam Input (SteamArte.cs)
        // El usuario: "que tenga icono y fondo y todo eso en steam y se vea bien". Steam las busca en userdata\<cuenta>\config\grid con el appid
        // sin signo del acceso. Las que haya puesto el usuario a mano (otro tamaño del que escribio la app, u otra extension) no se tocan: lo
        // escrito se apunta en <ajustes>\steam\arte.txt (nombre|bytes)
        static uint AppIdDe(Nodo e)
        {
            Nodo a = e != null ? e.Hijo("appid") : null;
            if (a != null && a.Valor != null && a.Valor.Length == 4) return BitConverter.ToUInt32(a.Valor, 0);
            return unchecked((uint)AppId("\"" + RutaExe + "\"", Nombre));
        }

        static string Grid(Estado s) { return Path.Combine(s.Raiz, "userdata", s.Cuenta, "config", "grid"); }
        static string MarcaArte { get { return Path.Combine(Paths.Datos, @"steam\arte.txt"); } }

        static Dictionary<string, long> LeeMarca()
        {
            Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(MarcaArte))
                    foreach (string l in File.ReadAllLines(MarcaArte))
                    {
                        string[] p = l.Split('|');
                        long n;
                        if (p.Length == 2 && long.TryParse(p[1], out n)) d[p[0]] = n;
                    }
            }
            catch { }
            return d;
        }

        static void GuardaMarca(Dictionary<string, long> d)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MarcaArte));
            List<string> l = new List<string>();
            foreach (KeyValuePair<string, long> kv in d) l.Add(kv.Key + "|" + kv.Value.ToString(CultureInfo.InvariantCulture));
            File.WriteAllLines(MarcaArte, l.ToArray());
        }

        // ¿Es de la app (o no hay nada)? Lo que no sea suyo, del usuario
        static bool Mio(string ruta, Dictionary<string, long> marca)
        {
            string b = Path.Combine(Path.GetDirectoryName(ruta), Path.GetFileNameWithoutExtension(ruta));
            foreach (string ext in new[] { ".jpg", ".jpeg", ".webp" }) if (File.Exists(b + ext)) return false;
            if (!File.Exists(ruta)) return true;
            long n;
            return marca.TryGetValue(Path.GetFileName(ruta), out n) && n == new FileInfo(ruta).Length;
        }

        public static string PonArte(Estado s, uint appid) { return PonArte(s, appid, false); }
        public static string PonArte(Estado s, uint appid, bool reposo)
        {
            try
            {
                string dir = Grid(s);
                Directory.CreateDirectory(dir);
                Dictionary<string, long> marca = LeeMarca();
                int puestas = 0, suyas = 0;
                string id = appid.ToString(CultureInfo.InvariantCulture);
                foreach (string suf in SteamArte.Sufijos)
                {
                    string ruta = Path.Combine(dir, id + suf + ".png");
                    if (!Mio(ruta, marca)) { suyas++; continue; }
                    using (System.Drawing.Bitmap b = SteamArte.Dibuja(suf, reposo))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        byte[] bytes = ms.ToArray();
                        if (!File.Exists(ruta) || new FileInfo(ruta).Length != bytes.Length) File.WriteAllBytes(ruta, bytes);
                        marca[Path.GetFileName(ruta)] = bytes.Length;
                        puestas++;
                    }
                }
                // donde va el logo encima del fondo: abajo a la izquierda (el prisma del fondo esta a la derecha)
                string js = Path.Combine(dir, id + ".json");
                if (!File.Exists(js))
                {
                    File.WriteAllText(js, "{\"nVersion\":1,\"logoPosition\":{\"pinnedPosition\":\"BottomLeft\",\"nWidthPct\":42,\"nHeightPct\":36}}");
                    marca[Path.GetFileName(js)] = new FileInfo(js).Length;
                }
                GuardaMarca(marca);
                return "; imagenes: " + puestas + " puestas" + (suyas > 0 ? ", " + suyas + " del usuario sin tocar" : "") + " (" + dir + ")";
            }
            catch (Exception ex) { return "; imagenes no puestas: " + ex.Message; }
        }

        static void QuitaArte(Estado s, uint appid)
        {
            try
            {
                string dir = Grid(s), id = appid.ToString(CultureInfo.InvariantCulture);
                Dictionary<string, long> marca = LeeMarca();
                List<string> rutas = new List<string>();
                foreach (string suf in SteamArte.Sufijos) rutas.Add(Path.Combine(dir, id + suf + ".png"));
                rutas.Add(Path.Combine(dir, id + ".json"));
                foreach (string r in rutas)
                {
                    long n;
                    if (File.Exists(r) && marca.TryGetValue(Path.GetFileName(r), out n) && n == new FileInfo(r).Length) File.Delete(r);
                    marca.Remove(Path.GetFileName(r));
                }
                GuardaMarca(marca);
            }
            catch (Exception ex) { Log.Error("Steam: quitando las imagenes", ex); }
        }

        // Steam Input apagado para ConsoleEnhancer (como "Steam Input: desactivado" en sus propiedades): con el, al abrir la app desde Steam,
        // Steam se queda el mando de PS5 (sin tactil ni bateria en la app) y crea un mando virtual (cada pulsacion llegaria dos veces).
        // localconfig.vdf es texto KeyValues; Steam lo reescribe al cerrarse, asi que solo con Steam cerrado. Copia: localconfig.vdf.antes-ce
        public static string SinSteamInput(Estado s, uint appid)
        {
            if (s.Abierto) return "; Steam Input sin cambiar (Steam abierto)";
            try
            {
                string vdf = Path.Combine(s.Raiz, "userdata", s.Cuenta, "config", "localconfig.vdf");
                if (!File.Exists(vdf)) return "; Steam Input sin cambiar (sin localconfig.vdf)";
                // (byte a byte: trae textos que no son UTF-8 valido -el nombre de un microfono- y no se pueden estropear)
                Encoding bytes = Encoding.GetEncoding(28591);
                string t = bytes.GetString(File.ReadAllBytes(vdf));   // (ReadAllText miraria la marca BOM y cambiaria la lectura)
                string nuevo = KvPon(t, new[] { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps", appid.ToString(CultureInfo.InvariantCulture) }, "UseSteamControllerConfig", "0");
                if (nuevo == null) return "; Steam Input sin cambiar (localconfig.vdf con otra forma)";
                if (nuevo == t) return "; Steam Input ya desactivado";
                string antes = vdf + ".antes-ce";
                if (!File.Exists(antes)) File.Copy(vdf, antes, false);
                string tmp = vdf + ".ce-nuevo";
                File.WriteAllBytes(tmp, bytes.GetBytes(nuevo));
                File.Copy(tmp, vdf, true);
                File.Delete(tmp);
                return "; Steam Input desactivado para la app";
            }
            catch (Exception ex) { return "; Steam Input sin cambiar: " + ex.Message; }
        }

        // Texto KeyValues: pone clave=valor en la ruta de mapas (crea los que falten, salvo el primero). null si no se entiende
        internal static string KvPon(string t, string[] ruta, string clave, string valor)
        {
            // fichas: (inicio, fin, tipo) con tipo 's' texto entre comillas, '{', '}'
            List<int[]> f = new List<int[]>();
            int i = 0;
            while (i < t.Length)
            {
                char c = t[i];
                if (c == '"')
                {
                    int j = i + 1;
                    while (j < t.Length && t[j] != '"') { if (t[j] == '\\') j++; j++; }
                    if (j >= t.Length) return null;
                    f.Add(new[] { i, j + 1, 's' }); i = j + 1;
                }
                else if (c == '{' || c == '}') { f.Add(new[] { i, i + 1, c }); i++; }
                else if (c == '/' && i + 1 < t.Length && t[i + 1] == '/') { while (i < t.Length && t[i] != '\n') i++; }
                else if (char.IsWhiteSpace(c)) i++;
                else return null;   // (texto sin comillas: no es lo que escribe Steam)
            }
            Func<int, string> txt = delegate (int k) { int[] x = f[k]; return t.Substring(x[0] + 1, x[1] - x[0] - 2); };
            // busca la clave k (mapa) entre las fichas [a, b) del nivel de dentro; devuelve el indice de su '{'
            Func<int, int, string, int> busca = delegate (int a, int b, string k)
            {
                int n = a;
                while (n < b)
                {
                    if (f[n][2] != 's') return -2;
                    if (n + 1 >= b) return -2;
                    if (f[n + 1][2] == 's') { n += 2; continue; }
                    if (f[n + 1][2] != '{') return -2;
                    int prof = 0, m = n + 1;
                    for (; m < b; m++) { if (f[m][2] == '{') prof++; else if (f[m][2] == '}' && --prof == 0) break; }
                    if (m >= b) return -2;
                    if (string.Equals(txt(n), k, StringComparison.OrdinalIgnoreCase)) return n + 1;
                    n = m + 1;
                }
                return -1;
            };
            Func<int, int> cierra = delegate (int a) { int prof = 0; for (int m = a; m < f.Count; m++) { if (f[m][2] == '{') prof++; else if (f[m][2] == '}' && --prof == 0) return m; } return -1; };
            int ini = 0, fin = f.Count;
            for (int r = 0; r < ruta.Length; r++)
            {
                int k = busca(ini, fin, ruta[r]);
                if (k == -2) return null;
                if (k == -1)
                {
                    if (r == 0) return null;
                    // los mapas que faltan, antes de la llave de cierre del de fuera
                    int pos = f[fin][0];
                    StringBuilder sb = new StringBuilder();
                    for (int q = r; q < ruta.Length; q++) { string s2 = new string('\t', q); sb.Append(s2).Append('"').Append(ruta[q]).Append("\"\n").Append(s2).Append("{\n"); }
                    sb.Append(new string('\t', ruta.Length)).Append('"').Append(clave).Append("\"\t\t\"").Append(valor).Append("\"\n");
                    for (int q = ruta.Length - 1; q >= r; q--) sb.Append(new string('\t', q)).Append("}\n");
                    // (la llave de cierre de fuera, a principio de su linea)
                    int bol = t.LastIndexOf('\n', Math.Max(0, pos - 1)) + 1;
                    bool soloTabs = t.Substring(bol, pos - bol).Trim().Length == 0;
                    return soloTabs ? t.Substring(0, bol) + sb.ToString() + t.Substring(bol) : t.Substring(0, pos) + "\n" + sb.ToString() + t.Substring(pos);
                }
                ini = k + 1; fin = cierra(k);
                if (fin < 0) return null;
            }
            // dentro del mapa final: la clave de texto
            for (int n = ini; n + 1 < fin; )
            {
                if (f[n][2] == 's' && f[n + 1][2] == 's')
                {
                    if (string.Equals(txt(n), clave, StringComparison.OrdinalIgnoreCase))
                    {
                        if (txt(n + 1) == valor) return t;
                        return t.Substring(0, f[n + 1][0]) + "\"" + valor + "\"" + t.Substring(f[n + 1][1]);
                    }
                    n += 2;
                }
                else if (f[n][2] == 's' && f[n + 1][2] == '{') { int c2 = cierra(n + 1); if (c2 < 0) return null; n = c2 + 1; }
                else return null;
            }
            {
                int pos = f[fin][0];
                int bol = t.LastIndexOf('\n', Math.Max(0, pos - 1)) + 1;
                string linea = new string('\t', ruta.Length) + "\"" + clave + "\"\t\t\"" + valor + "\"\n";
                bool soloTabs = t.Substring(bol, pos - bol).Trim().Length == 0;
                return soloTabs ? t.Substring(0, bol) + linea + t.Substring(bol) : t.Substring(0, pos) + "\n" + linea + t.Substring(pos);
            }
        }

        static string Extras(Estado s, Nodo entrada, bool reposo)
        {
            uint id = AppIdDe(entrada);
            return PonArte(s, id, reposo) + SinSteamInput(s, id);
        }

        // Cerrar Steam (como su "Salir") y esperar; abrirlo
        public static bool Cerrar(Estado s, int esperaMs)
        {
            if (EsPrueba || !s.Abierto) return true;
            try
            {
                Log.Write("Steam: se cierra para que lea el acceso");
                Process.Start(new ProcessStartInfo(s.SteamExe, "-shutdown") { UseShellExecute = false });
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < esperaMs) { if (!SteamAbierto()) { Thread.Sleep(1500); return true; } Thread.Sleep(300); }
            }
            catch (Exception ex) { Log.Error("Steam: cerrar", ex); }
            return !SteamAbierto();
        }
        public static void Abrir(Estado s)
        {
            if (EsPrueba || s.SteamExe == null || !File.Exists(s.SteamExe)) return;
            try { Process.Start(new ProcessStartInfo(s.SteamExe) { UseShellExecute = true }); Log.Write("Steam: abierto otra vez"); }
            catch (Exception ex) { Log.Error("Steam: abrir", ex); }
        }

        // Al abrir la app: con steam_acceso=1 y Steam cerrado, la ruta al dia (una version nueva en otra carpeta)
        public static void AlAbrirApp()
        {
            try
            {
                if (Ce.IniLeer("steam_acceso") != "1") return;
                Estado s = Mira();
                if (!s.HaySteam || s.Error || !s.Puesto) return;
                SteamOrden.PrepararSteamCerrado(s);   // (2.2.34: el orden vivo, con Steam cerrado)
                if (!PorArreglar(s)) return;
                if (s.Abierto)
                {
                    if (s.RutaVieja) Log.Write("Steam: el acceso de ConsoleEnhancer apunta a " + s.RutaPuesta + " (Steam abierto: se corrige desde el panel de ajustes o con Steam cerrado)");
                    return;
                }
                string det;
                Poner(out det);
            }
            catch (Exception ex) { Log.Error("Steam: al abrir", ex); }
        }

        // (2.2.31) ¿Algo que poner al dia? La ruta, el modo reposo que falta (o sobra) y el orden
        static bool PorArreglar(Estado s) { return s.RutaVieja || s.ReposoPuesto != ConReposo || s.OrdenMal || SteamOrden.FaltaArchivo(s); }

        // (2.2.31) --steam-bigpicture al iniciar Windows, con Steam aun cerrado: lo mismo que al abrir la app
        public static void AntesDeAbrirSteam() { AlAbrirApp(); }

        // (2.2.31) En el modo reposo (Espera.cs, con la pantalla apagada y la app cerrada): si ConsoleEnhancer o el modo reposo han perdido
        // su sitio (Steam les puso la hora al abrirlos), Steam se cierra, se arregla el shortcuts.vdf y se abre como estaba (Big Picture o
        // en la bandeja). Nunca con un juego de Steam en marcha (RunningAppID) ni con la app abierta
        public static void OrdenEnEspera()
        {
            try
            {
                if (EsPrueba || Ce.IniLeer("steam_acceso") != "1" || !OrdenFijo) return;
                Estado s = Mira();
                if (!s.HaySteam || s.Error || !s.Puesto || !PorArreglar(s)) return;
                if (!s.Abierto) { SteamOrden.PrepararSteamCerrado(s); string d0; Poner(out d0); return; }
                // (2.2.34) con el orden vivo funcionando (Steam escucha), el orden lo pone la app en marcha: no se reinicia Steam por el
                if (SteamOrden.Activo && !SteamOrden.FaltaArchivo(s) && SteamOrden.PuertoVivo() && !s.RutaVieja && s.ReposoPuesto == ConReposo)
                    return;
                uint juego = 0;
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    {
                        object o = k != null ? k.GetValue("RunningAppID") : null;
                        if (o is int) juego = unchecked((uint)(int)o);
                    }
                }
                catch { }
                if (juego != 0) { Log.Write("Steam: orden de la biblioteca por fijar, pero hay un juego de Steam en marcha (" + juego + "): se deja"); return; }
                if (SteamBp.AppAbierta()) { Log.Write("Steam: orden de la biblioteca por fijar con la app abierta: se deja"); return; }
                bool bp = SteamBp.Ventana() != IntPtr.Zero;
                Log.Write("Steam: en el modo reposo, ConsoleEnhancer / el modo reposo fuera de su sitio en la biblioteca: se cierra Steam para fijarlo (" + s.Detalle + ")");
                if (!Cerrar(s, 60000)) { Log.Write("Steam: no se ha cerrado en 60 s: se deja"); return; }
                s.Abierto = false;
                SteamOrden.PrepararSteamCerrado(s);
                string det;
                Poner(out det);
                try
                {
                    Process.Start(new ProcessStartInfo(s.SteamExe, bp ? "-gamepadui" : "-silent") { UseShellExecute = false });
                    Log.Write("Steam: abierto otra vez " + (bp ? "en Big Picture (-gamepadui)" : "en la bandeja (-silent)"));
                }
                catch (Exception ex) { Log.Error("Steam: abrir tras fijar el orden", ex); }
            }
            catch (Exception ex) { Log.Error("Steam: orden en el modo reposo", ex); }
        }

        // ------------------------------------------------------------------ prueba: --test-steam[=<informe>][;<carpeta>[;<shortcuts.vdf a copiar>]]
        public static int Prueba(string arg)
        {
            string informe = null, carpeta = null, real = null;
            if (!string.IsNullOrEmpty(arg))
            {
                string[] p = arg.Split(';');
                if (p[0].Length > 0) informe = p[0];
                if (p.Length > 1 && p[1].Length > 0) carpeta = p[1];
                if (p.Length > 2 && p[2].Length > 0) real = p[2];
            }
            if (carpeta == null) carpeta = Path.Combine(Path.GetTempPath(), "ce_test_steam_" + Process.GetCurrentProcess().Id);
            StringBuilder sb = new StringBuilder();
            int fallos = 0, total = 0;
            Action<string, bool> check = delegate (string que, bool ok) { total++; if (!ok) fallos++; sb.AppendLine((ok ? "bien   " : "FALLO  ") + que); };
            string realSteam = null;
            try { realSteam = (RegTexto(@"Software\Valve\Steam", "SteamPath") ?? "").Replace('/', '\\'); } catch { }
            try
            {
                string raiz = Path.Combine(carpeta, "Steam");
                if (realSteam != null && realSteam.Length > 0 && Path.GetFullPath(raiz).StartsWith(Path.GetFullPath(realSteam), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("la carpeta de prueba esta dentro del Steam de verdad");
                if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
                string cfg = Path.Combine(raiz, @"userdata\12345678\config");
                Directory.CreateDirectory(cfg);
                Directory.CreateDirectory(Path.Combine(raiz, @"userdata\0"));
                RaizPrueba = raiz;
                string vdf = Path.Combine(cfg, "shortcuts.vdf");
                string exe = "\"" + RutaExe + "\"";

                Estado s = Mira();
                check("carpeta falsa: cuenta 12345678, sin vdf, sin poner (" + s.Detalle + ")", s.HaySteam && s.Cuenta == "12345678" && !s.Puesto && !File.Exists(vdf));
                check("el vdf es el de la carpeta falsa, nunca el de verdad", s.Vdf != null && s.Vdf.StartsWith(raiz, StringComparison.OrdinalIgnoreCase));

                // 1. sin shortcuts.vdf: se crea con una entrada
                string det;
                bool ok = Poner(out det);
                List<Nodo> r = Lee(File.ReadAllBytes(vdf));
                Nodo l = Lista(r, false);
                // (2.2.38) sin el acceso «Modo reposo»: una sola entrada
                Nodo e = l != null && l.Hijos.Count == 1 ? l.Hijos[0] : null;
                check("1. sin vdf: creado con 1 entrada, la app, sin modo reposo (" + det + ")", ok && e != null && EsNuestra(e));
                check("1. la clave de la app es 0", e != null && e.Clave == "0");
                check("1. orden fijo: la app la primera", e != null && Ultima(e) == OrdenCe);
                s = Mira();
                check("1. Mira: puesto, sin reposo, orden bien", s.Puesto && !s.ReposoPuesto && !s.OrdenMal);
                // un «Modo reposo» de antes (2.2.31-2.2.37): se quita
                {
                    List<Nodo> r0 = Lee(File.ReadAllBytes(vdf));
                    Nodo l0 = Lista(r0, false);
                    l0.Hijos.Add(Entrada(exe, "\"" + Paths.AppDir.TrimEnd('\\') + "\\\"", RutaExe, NombreReposo, ArgReposo));
                    Renumera(l0);
                    File.WriteAllBytes(vdf, Serializa(r0));
                    s = Mira();
                    bool habia = s.ReposoPuesto && PorArreglar(s);
                    Poner(out det);
                    l = Lista(Lee(File.ReadAllBytes(vdf)), false);
                    s = Mira();
                    check("1. el modo reposo de antes se quita (" + det + ")", habia && l.Hijos.Count == 1 && EsNuestra(l.Hijos[0]) && !s.ReposoPuesto && !PorArreglar(s));
                    e = l.Hijos[0];
                }
                // Steam le pone la hora al abrirlo: orden mal, y Poner lo arregla
                {
                    List<Nodo> r1 = Lee(File.ReadAllBytes(vdf));
                    PonInt(Lista(r1, false).Hijos[0], "LastPlayTime", 1796499471);
                    File.WriteAllBytes(vdf, Serializa(r1));
                    s = Mira();
                    bool mal = s.OrdenMal;
                    Poner(out det);
                    s = Mira();
                    check("1. abierta desde Steam (hora de ahora): se ve y se vuelve a fijar (" + det + ")", mal && !s.OrdenMal);
                }
                check("1. campos: AppName, Exe entre comillas, StartDir, icono que existe, overlay apagado", e != null && e.Hijo("AppName").Texto == Nombre && e.Hijo("Exe").Texto == exe &&
                      e.Hijo("StartDir").Texto.StartsWith("\"") && File.Exists(e.Hijo("icon").Texto) && BitConverter.ToInt32(e.Hijo("AllowOverlay").Valor, 0) == 0);
                int appid = e != null ? BitConverter.ToInt32(e.Hijo("appid").Valor, 0) : 0;
                check("1. appid crc32(exe+nombre) con el bit alto (" + ((uint)appid).ToString("X8") + ")", appid == AppId(exe, Nombre) && appid < 0);
                // 2. otra vez: sin duplicar
                byte[] antes = File.ReadAllBytes(vdf);
                ok = Poner(out det);
                check("2. otra vez: no se duplica y no se reescribe (" + det + ")", ok && Lista(Lee(File.ReadAllBytes(vdf)), false).Hijos.Count == 1 && Igual(antes, File.ReadAllBytes(vdf)));
                ok = Quitar(out det);
                check("2. quitar: lista vacia (" + det + ")", ok && Lista(Lee(File.ReadAllBytes(vdf)), false).Hijos.Count == 0 && File.Exists(vdf + ".ce-copia") && File.Exists(vdf + ".antes-ce"));

                // 3. un vdf con dos juegos ajenos (y tipos raros: float, uint64, etiquetas): se anaden y se quitan y queda byte a byte
                List<Nodo> ajeno = new List<Nodo>();
                Nodo la = Lista(ajeno, true);
                Nodo a1 = Entrada("\"C:\\Juegos\\Otro\\juego.exe\"", "\"C:\\Juegos\\Otro\\\"", "");
                a1.Hijo("AppName").Valor = Encoding.UTF8.GetBytes("Juego ñandú 日本");
                a1.Hijo("tags").Hijos.Add(Txt("0", "favorite"));
                a1.Hijos.Add(new Nodo { Tipo = 3, Clave = "flotante", Valor = BitConverter.GetBytes(1.5f) });
                a1.Hijos.Add(new Nodo { Tipo = 7, Clave = "grande", Valor = BitConverter.GetBytes(123456789012345UL) });
                Nodo a2 = Entrada("\"D:\\Emu\\emu.exe\"", "\"D:\\Emu\\\"", "D:\\Emu\\emu.ico");
                a2.Hijo("AppName").Valor = Encoding.UTF8.GetBytes("Emu");
                la.Hijos.Add(a1); la.Hijos.Add(a2); Renumera(la);
                byte[] orig = Serializa(ajeno);
                File.WriteAllBytes(vdf, orig);
                check("3. lectura y escritura sin cambios byte a byte", Igual(orig, Serializa(Lee(orig))));
                ok = Poner(out det);
                l = Lista(Lee(File.ReadAllBytes(vdf)), false);
                check("3. con 2 ajenos: 3 entradas, la nuestra la 2 (" + det + ")", ok && l.Hijos.Count == 3 && EsNuestra(l.Hijos[2]) && l.Hijos[2].Clave == "2" &&
                      !EsNuestra(l.Hijos[0]) && !EsNuestra(l.Hijos[1]) && !EsReposo(l.Hijos[0]) && !EsReposo(l.Hijos[1]) && Ultima(l.Hijos[0]) == 0);
                check("3. copia de seguridad = el de antes", Igual(File.ReadAllBytes(vdf + ".ce-copia"), orig));
                ok = Quitar(out det);
                check("3. quitar: igual byte a byte que el de antes (" + det + ")", ok && Igual(File.ReadAllBytes(vdf), orig));

                // 4. la de una version vieja en otra carpeta, en medio: se actualiza en su sitio con su appid; y una repetida se quita
                List<Nodo> viejo = Lee(orig);
                Nodo lv = Lista(viejo, false);
                Nodo v1 = Entrada("\"C:\\Users\\x\\Downloads\\ConsoleEnhancer-v1.3.2\\ConsoleEnhancer.exe\"", "\"C:\\Users\\x\\Downloads\\ConsoleEnhancer-v1.3.2\\\"", "");
                PonInt(v1, "appid", -12345);
                lv.Hijos.Insert(1, v1);
                Nodo v2 = Entrada("\"E:\\ce\\ConsoleEnhancer.exe\"", "\"E:\\ce\\\"", "");
                lv.Hijos.Add(v2);
                Renumera(lv);
                File.WriteAllBytes(vdf, Serializa(viejo));
                s = Mira();
                check("4. ruta de otra carpeta vista (" + s.Detalle + ")", s.Puesto && s.RutaVieja);
                ok = Poner(out det);
                l = Lista(Lee(File.ReadAllBytes(vdf)), false);
                int nuestras = 0; foreach (Nodo x in l.Hijos) if (EsNuestra(x)) nuestras++;
                check("4. actualizada en su sitio, 1 sola, su appid de siempre, ruta nueva (" + det + ")", ok && l.Hijos.Count == 3 && nuestras == 1 && EsNuestra(l.Hijos[1]) &&
                      BitConverter.ToInt32(l.Hijos[1].Hijo("appid").Valor, 0) == -12345 && l.Hijos[1].Hijo("Exe").Texto == exe && l.Hijos[2].Clave == "2");
                s = Mira();
                check("4. ya no es de otra carpeta", s.Puesto && !s.RutaVieja);

                // 5. un vdf roto (cortado / tipo desconocido): no se toca
                byte[] roto = new byte[orig.Length - 7]; Buffer.BlockCopy(orig, 0, roto, 0, roto.Length);
                File.WriteAllBytes(vdf, roto);
                ok = Poner(out det);
                check("5. cortado: no se toca (" + det + ")", !ok && Igual(File.ReadAllBytes(vdf), roto));
                byte[] raro = (byte[])orig.Clone(); raro[Array.IndexOf(raro, (byte)2, 14)] = 0x09;
                File.WriteAllBytes(vdf, raro);
                ok = Poner(out det);
                check("5. tipo desconocido: no se toca (" + det + ")", !ok && Igual(File.ReadAllBytes(vdf), raro));

                // 6. Steam abierto (simulado): Mira lo dice; nunca se cierra ni se abre nada en la prueba
                Environment.SetEnvironmentVariable("CE_STEAM_ABIERTO", "1");
                File.WriteAllBytes(vdf, orig);
                s = Mira();
                check("6. Steam abierto se ve y Cerrar no toca procesos en la prueba", s.Abierto && Cerrar(s, 10));
                Environment.SetEnvironmentVariable("CE_STEAM_ABIERTO", null);

                // 7. loginusers.vdf: la cuenta de MostRecent entre varias
                Directory.CreateDirectory(Path.Combine(raiz, @"userdata\87654321\config"));
                Directory.CreateDirectory(Path.Combine(raiz, "config"));
                ulong id64 = 76561197960265728UL + 12345678UL;
                File.WriteAllText(Path.Combine(raiz, @"config\loginusers.vdf"), "\"users\"\n{\n\t\"" + (76561197960265728UL + 87654321UL) + "\"\n\t{\n\t\t\"AccountName\"\t\t\"b\"\n\t\t\"MostRecent\"\t\t\"0\"\n\t}\n\t\"" + id64 + "\"\n\t{\n\t\t\"AccountName\"\t\t\"a\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n}\n");
                Directory.SetLastWriteTimeUtc(Path.Combine(raiz, @"userdata\87654321\config"), DateTime.UtcNow.AddMinutes(5));
                s = Mira();
                check("7. varias cuentas: la de MostRecent (" + s.Cuenta + ")", s.Cuenta == "12345678");

                // 9. (2.2.20) las imagenes de la biblioteca, las del usuario sin tocar, y Steam Input apagado en localconfig.vdf
                {
                    if (File.Exists(vdf)) File.Delete(vdf);
                    string cfg9 = Path.Combine(raiz, @"userdata\12345678\config"), grid = Path.Combine(cfg9, "grid"), lcf = Path.Combine(cfg9, "localconfig.vdf");
                    string lc = "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"480\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1795868234\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n\t\"friends\"\n\t{\n\t\t\"PersonaName\"\t\t\"Micrófono \\\"x\\\"\"\n\t}\n}\n";
                    Encoding l1 = Encoding.GetEncoding(28591);
                    File.WriteAllBytes(lcf, l1.GetBytes(lc));
                    ok = Poner(out det);
                    Nodo e9 = null;
                    foreach (Nodo x in Lista(Lee(File.ReadAllBytes(vdf)), false).Hijos) if (EsNuestra(x)) e9 = x;
                    string id9 = AppIdDe(e9).ToString(CultureInfo.InvariantCulture);
                    bool todas = true;
                    foreach (string suf in SteamArte.Sufijos) if (!File.Exists(Path.Combine(grid, id9 + suf + ".png"))) todas = false;
                    check("9. imagenes: las 5 y el json con el appid " + id9 + " (" + det + ")", ok && todas && File.Exists(Path.Combine(grid, id9 + ".json")));
                    using (System.Drawing.Image im = System.Drawing.Image.FromFile(Path.Combine(grid, id9 + "p.png"))) check("9. portada 600x900", im.Width == 600 && im.Height == 900);
                    using (System.Drawing.Image im = System.Drawing.Image.FromFile(Path.Combine(grid, id9 + "_hero.png"))) check("9. fondo 3840x1240", im.Width == 3840 && im.Height == 1240);
                    string lc2 = l1.GetString(File.ReadAllBytes(lcf));
                    string[] ruta9 = { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps", id9 };
                    check("9. Steam Input apagado (y lo demas igual, el texto raro byte a byte)", KvPon(lc2, ruta9, "UseSteamControllerConfig", "0") == lc2 && lc2.Contains("\"480\"") &&
                          lc2.Contains("Micrófono \\\"x\\\"") && lc2.Length > lc.Length && File.Exists(lcf + ".antes-ce"));
                    // las del usuario: una portada suya (otro tamaño) y un fondo .jpg: no se tocan al volver a poner ni al quitar
                    string suya = Path.Combine(grid, id9 + "p.png"), suyaJpg = Path.Combine(grid, id9 + "_hero.jpg");
                    File.WriteAllBytes(suya, new byte[] { 1, 2, 3 });
                    File.WriteAllBytes(suyaJpg, new byte[] { 4, 5 });
                    File.Delete(Path.Combine(grid, id9 + "_hero.png"));
                    ok = Poner(out det);
                    check("9. las del usuario se quedan al volver a poner (" + det + ")", ok && new FileInfo(suya).Length == 3 && !File.Exists(Path.Combine(grid, id9 + "_hero.png")));
                    ok = Quitar(out det);
                    check("9. quitar: fuera las de la app, las del usuario se quedan", ok && File.Exists(suya) && File.Exists(suyaJpg) && !File.Exists(Path.Combine(grid, id9 + "_logo.png")) &&
                          !File.Exists(Path.Combine(grid, id9 + ".png")) && !File.Exists(Path.Combine(grid, id9 + ".json")));
                    // KvPon: sin "apps" crea lo que falta; con la clave a 1 la cambia; algo que no es de Steam: null
                    string sinSw = "\"UserLocalConfigStore\"\n{\n\t\"friends\"\n\t{\n\t}\n}\n";
                    string r1 = KvPon(sinSw, ruta9, "UseSteamControllerConfig", "0");
                    check("9. sin Software: se crea la ruta entera", r1 != null && KvPon(r1, ruta9, "UseSteamControllerConfig", "0") == r1 && r1.EndsWith("}\n") && r1.Contains("\t\"friends\""));
                    string conUno = KvPon(r1, ruta9, "UseSteamControllerConfig", "1");
                    check("9. con la clave a 1: se cambia a 0", conUno != null && conUno != r1 && KvPon(conUno, ruta9, "UseSteamControllerConfig", "0") == r1);
                    check("9. texto sin comillas: no se toca", KvPon("UserLocalConfigStore { x }", ruta9, "a", "0") == null);
                    check("9. sin la raiz: no se toca", KvPon("\"Otra\"\n{\n}\n", ruta9, "a", "0") == null);
                    // una copia del localconfig.vdf de verdad (solo se lee): se entiende y solo crece con lo nuestro
                    string realLc = null;
                    try
                    {
                        if (!string.IsNullOrEmpty(realSteam) && Directory.Exists(Path.Combine(realSteam, "userdata")))
                            foreach (string d in Directory.GetDirectories(Path.Combine(realSteam, "userdata")))
                                if (File.Exists(Path.Combine(d, @"config\localconfig.vdf"))) { realLc = Path.Combine(d, @"config\localconfig.vdf"); break; }
                    }
                    catch { }
                    if (realLc != null)
                    {
                        string rt = l1.GetString(File.ReadAllBytes(realLc));
                        string rn = KvPon(rt, ruta9, "UseSteamControllerConfig", "0");
                        bool solo = rn != null && (rn == rt || (rn.Length > rt.Length && KvPon(rn, ruta9, "UseSteamControllerConfig", "0") == rn));
                        // lo que cambia es un trozo seguido (lo insertado)
                        if (solo && rn != rt)
                        {
                            int a = 0; while (a < rt.Length && rt[a] == rn[a]) a++;
                            int b = 0; while (b < rt.Length - a && rt[rt.Length - 1 - b] == rn[rn.Length - 1 - b]) b++;
                            solo = a + b >= rt.Length;
                            sb.AppendLine("       (localconfig de verdad: " + rt.Length + " caracteres; se insertarian " + (rn.Length - rt.Length) + " en " + a + ")");
                        }
                        check("9. localconfig.vdf de verdad (copia en memoria): se entiende y solo se inserta lo nuestro", solo);
                    }
                }

                // 8. una copia de un shortcuts.vdf de verdad (si se da): se lee, se escribe igual, poner y quitar lo deja igual
                if (real != null && File.Exists(real))
                {
                    byte[] rb = File.ReadAllBytes(real);
                    File.WriteAllBytes(vdf, rb);
                    bool lee = false; try { lee = Igual(Serializa(Lee(rb)), rb); } catch (Exception ex) { sb.AppendLine("       (" + ex.Message + ")"); }
                    check("8. copia de verdad (" + rb.Length + " bytes): se lee y se reescribe byte a byte", lee);
                    s = Mira();
                    bool yaEstaba = s.Puesto;
                    ok = Poner(out det);
                    bool ok2 = Quitar(out det);
                    check("8. copia de verdad: poner y quitar" + (yaEstaba ? " (ya tenia ConsoleEnhancer: no se compara)" : " la deja igual"), ok && ok2 && (yaEstaba || Igual(File.ReadAllBytes(vdf), rb)));
                }
                else sb.AppendLine("       (sin copia de un shortcuts.vdf de verdad)");
            }
            catch (Exception ex) { check("excepcion: " + ex, false); }
            finally
            {
                RaizPrueba = null;
                try { Directory.Delete(Path.Combine(carpeta, "Steam"), true); } catch { }
            }
            sb.Insert(0, "Anadir a Steam: " + (total - fallos) + " de " + total + " bien\r\n");
            string txt = sb.ToString();
            if (informe != null) File.WriteAllText(informe, txt, new UTF8Encoding(false));
            Console.Write(txt);
            return fallos;
        }

        static bool Igual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
