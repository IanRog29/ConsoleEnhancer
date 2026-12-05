// PuentePs5.cs - (1.3.5, ronda 13, MANDO) El lado de la app del PUENTE de mando a la PS5: lanza y vigila el auxiliar CePuentePs5.exe
// (src\CePuente\CePuentePs5.cpp: libchiaki / Remote Play, SIN video ni audio, solo la entrada) y guarda lo que se elige en el menu.
//
// Por que un proceso aparte: libchiaki es AGPL-3.0 y solo se enlaza en el auxiliar; si la red o la libreria fallan, la app y el motor siguen.
// Todo lo que sale del auxiliar son lineas "CE-PUENTE <evento> <texto>" (UTF-8) por su salida; la app le manda "salir" por su entrada.
// Las credenciales (la clave de registro de la PS5) las guarda el auxiliar cifradas con DPAPI (puente\ps5.cred, usuario de Windows); esta clase
// no las ve nunca. Lo unico en claro: puente\conexion.txt (la IP de la consola y el ID de cuenta de PSN, que el usuario pone una vez) y
// games\mando_ps5.txt (timewarp, ganancia, De-Vignette, arrancar con la app).
//
// El PC normalmente no ve el mando (va a la consola): el puente es lo que lo cambia. Con un mando conectado al PC (XInput o DualSense /
// DualShock 4 por HID) el auxiliar lo reenvia a la PS5 y publica su stick derecho en memoria compartida para el motor (Timewarp, baja latencia).
// AVISO en la interfaz: Remote Play entra como un mando mas de la PS5 -no como un truco-, pero no se recomienda en multijugador competitivo online.
// C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    enum PuenteEstado { SinAuxiliar, SinCredenciales, Parado, Conectando, Conectado, Caida, Error }

    static class PuentePs5
    {
        public static string Exe { get { return Path.Combine(Paths.AppDir, @"puente\CePuentePs5.exe"); } }
        public static string Dir { get { return Path.Combine(Paths.Datos, "puente"); } }
        public static string ConexionFile { get { return Path.Combine(Dir, "conexion.txt"); } }
        static string CfgFile { get { return Path.Combine(Paths.Datos, @"games\mando_ps5.txt"); } }
        public static bool Disponible { get { return File.Exists(Exe); } }

        static readonly object sync = new object();
        static Process proc;
        static volatile PuenteEstado estadoF = PuenteEstado.Parado;
        // (1.3.7) cada cambio de estado avisa a ConsolaDetectada (el puente de la PS5 "encendido" = arrancado y sin caerse: Ultra Low Latency solo se desbloquea con alguno)
        static PuenteEstado estado
        {
            get { return estadoF; }
            set
            {
                estadoF = value;
            }
        }
        static string detalle = "", consola = "";
        static volatile bool conCredenciales, sondeado, emparejando, sinMando;
        static string ultimoEmparejado = "";

        public static PuenteEstado Estado { get { if (!Disponible) return PuenteEstado.SinAuxiliar; return estado; } }
        public static string Detalle { get { lock (sync) return detalle; } }
        public static string Consola { get { lock (sync) return consola; } }
        public static bool Corriendo { get { lock (sync) return proc != null && !proc.HasExited; } }
        public static bool Emparejando { get { return emparejando; } }
        public static bool ConCredenciales { get { if (!sondeado) Comprobar(null); return conCredenciales; } }
        public static bool SinMando { get { return sinMando; } }
        public static string UltimoEmparejado { get { lock (sync) return ultimoEmparejado; } }

        // ------------------------------------------------------------ lo elegido (games\mando_ps5.txt: clave=valor)
        static Dictionary<string, string> cfg;
        static bool cfgMal;   // (1.3.13) existe pero no se pudo leer: no se escribe encima solo lo de ahora
        static Dictionary<string, string> Cfg()
        {
            lock (sync)
            {
                if (cfg != null) return cfg;
                cfg = new Dictionary<string, string>();
                cfgMal = false;
                try
                {
                    // (1.3.13, Guardado.cs: con reintentos y, vacio o cortado, su .copia)
                    string[] ls = Guardado.LeerLineas(CfgFile, null);
                    if (ls == null) cfgMal = Guardado.Ocupado(CfgFile);
                    else
                        foreach (string l in ls)
                        {
                            int i = l.IndexOf('=');
                            if (i > 0) cfg[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
                        }
                }
                catch (Exception ex) { cfgMal = true; Log.Error("Puente PS5: leyendo lo elegido", ex); }
                return cfg;
            }
        }
        public static string Get(string k, string def) { string v; lock (sync) return Cfg().TryGetValue(k, out v) ? v : def; }
        public static bool GetB(string k, bool def) { return Get(k, def ? "1" : "0") == "1"; }
        public static float GetF(string k, float def)
        {
            float f;
            return float.TryParse(Get(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : def;
        }
        // (1.3.7, PERFILES) cambia una de las claves que el perfil de juego recuerda (ull, hz, auto): PuenteEnPerfil.cs guarda el cambio en el perfil activo
        public static event Action<string> Cambio;

        public static void Set(string k, string v)
        {
            string antes;
            lock (sync)
            {
                Cfg().TryGetValue(k, out antes);
                SetDentro(k, v);
            }
            if (antes != v && (k == "ull" || k == "hz" || k == "auto")) { Action<string> h = Cambio; if (h != null) { try { h(k); } catch { } } }
        }

        static void SetDentro(string k, string v)
        {
            lock (sync)
            {
                Cfg()[k] = v;
                if (cfgMal)
                {
                    // (1.3.13) no se pudo leer al empezar: otra vez; con lo leido + lo de ahora. Si sigue sin poder, no se escribe solo esto encima
                    Dictionary<string, string> nuevo = cfg; cfg = null; Cfg();
                    if (cfgMal) { cfg = nuevo; Log.Write("Puente PS5: lo elegido no se guarda (no se pudo leer " + CfgFile + ")"); return; }
                    foreach (KeyValuePair<string, string> kv in nuevo) cfg[kv.Key] = kv.Value;
                }
                try
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (KeyValuePair<string, string> kv in cfg) sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                    Guardado.Escribir(CfgFile, sb.ToString(), new UTF8Encoding(false), true);   // (1.3.13: entero o nada, Guardado.cs)
                }
                catch (Exception ex) { Log.Error("Puente PS5: guardando lo elegido", ex); }
            }
        }

        // Lo que va al motor (EngineLive / base.ini): timewarp, su ganancia y el De-Vignette. El motor se entera del puente por la memoria compartida
        public static string LiveArgs()
        {
            return "";   // (2.2.43: el Timewarp, el De-Vignette y Ultra Low Latency del puente de antes se quitaron el 30-11; queda solo por compatibilidad)
        }

        // (1.3.6) Ultra Low Latency FG (experimental): la generacion es Enhanced FG en baja latencia y la camara se predice con el stick (algoritmo
        // nuevo del motor, EngineFgEnhancedUll.cs). Se guarda en games\mando_ps5.txt como ull=1
        public static bool UllOn { get { return GetB("ull", false); } }

        // ------------------------------------------------------------ conexion.txt: IP y cuenta
        // host=192.168.1.50   (la IP de la PS5: Ajustes > Sistema > Informacion de la consola > Red, o en el router)
        // cuenta=BASE64       (el ID de cuenta de PSN en base64, 8 bytes: lo da, por ejemplo, el script psn-account-id.py de chiaki-ng)
        public static void LeeConexion(out string host, out string cuenta)
        {
            host = cuenta = "";
            try
            {
                if (!File.Exists(ConexionFile)) return;
                foreach (string l in File.ReadAllLines(ConexionFile))
                {
                    int i = l.IndexOf('=');
                    if (i <= 0) continue;
                    string k = l.Substring(0, i).Trim().ToLowerInvariant(), v = l.Substring(i + 1).Trim();
                    if (k == "host") host = v; else if (k == "cuenta") cuenta = v;
                }
            }
            catch { }
        }

        // (ronda 13, TECLADO) lo de ahora, en memoria (se lee una vez; GuardaConexion lo pone al dia): el menu lo pinta cada vez
        static string conHost, conCuenta;
        public static string Host { get { lock (sync) { Carga(); return conHost; } } }
        public static string Cuenta { get { lock (sync) { Carga(); return conCuenta; } } }
        static void Carga() { if (conHost == null) { string h, c; LeeConexion(out h, out c); conHost = h; conCuenta = c; } }

        // El nombre de PSN que el usuario escribe para «Buscar mi ID» (clave psn_nombre de conexion.txt; opcional)
        static string conNombre;
        public static string NombrePsn
        {
            get
            {
                lock (sync)
                {
                    if (conNombre == null)
                    {
                        conNombre = "";
                        try
                        {
                            if (File.Exists(ConexionFile))
                                foreach (string l in File.ReadAllLines(ConexionFile))
                                {
                                    int i = l.IndexOf('=');
                                    if (i > 0 && l.Substring(0, i).Trim().ToLowerInvariant() == "psn_nombre") conNombre = l.Substring(i + 1).Trim();
                                }
                        }
                        catch { }
                    }
                    return conNombre;
                }
            }
        }

        public static bool GuardaNombre(string nombre)
        {
            lock (sync)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    List<string> l = new List<string>();
                    bool puesto = false;
                    if (File.Exists(ConexionFile))
                        foreach (string ln in File.ReadAllLines(ConexionFile))
                        {
                            int i = ln.IndexOf('=');
                            string k = i > 0 && !ln.TrimStart().StartsWith("#", StringComparison.Ordinal) ? ln.Substring(0, i).Trim().ToLowerInvariant() : "";
                            if (k == "psn_nombre") { if (!puesto) l.Add("psn_nombre=" + nombre); puesto = true; }
                            else l.Add(ln);
                        }
                    if (!puesto) l.Add("psn_nombre=" + nombre);
                    File.WriteAllText(ConexionFile, string.Join("\r\n", l.ToArray()) + "\r\n", new UTF8Encoding(false));
                    conNombre = nombre;
                    return true;
                }
                catch (Exception ex) { Log.Error("Puente PS5: guardando el nombre de PSN", ex); return false; }
            }
        }

        // ¿una IPv4 de cuatro numeros 0-255 (no 0.0.0.0)?
        public static bool IpValida(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split('.');
            if (p.Length != 4) return false;
            bool algo = false;
            foreach (string o in p)
            {
                int n;
                if (o.Length == 0 || o.Length > 3 || !int.TryParse(o, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 255) return false;
                if (n != 0) algo = true;
            }
            return algo;
        }

        // base64 "seguro para URL" (- y _) a base64 normal (+ y /)
        // Tambien acepta el ID de cuenta como lo dan las webs de consulta de PSN: decimal (17-20 cifras) o hexadecimal (16 caracteres, con 0x o sin
        // el), que es el numero de 64 bits del usuario; el puente lo quiere como esos 8 bytes en orden little-endian y en base64 (como chiaki)
        public static string CuentaNormaliza(string s)
        {
            string t = (s ?? "").Trim();
            if (CuentaValida(t.Replace('-', '+').Replace('_', '/'))) return t.Replace('-', '+').Replace('_', '/');
            try
            {
                ulong v;
                string h = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? t.Substring(2) : t;
                bool hex = h.Length == 16;
                if (hex) foreach (char c in h) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F')) { hex = false; break; }
                if (hex && ulong.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v)) return Convert.ToBase64String(BitConverter.GetBytes(v));
                bool dec = t.Length >= 17 && t.Length <= 20;
                if (dec) foreach (char c in t) if (c < '0' || c > '9') { dec = false; break; }
                if (dec && ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out v)) return Convert.ToBase64String(BitConverter.GetBytes(v));
            }
            catch { }
            return t.Replace('-', '+').Replace('_', '/');
        }

        // ¿el ID de cuenta de PSN? 8 bytes en base64: 11 caracteres y "=" (por ejemplo AAECAwQFBgc=)
        public static bool CuentaValida(string s)
        {
            if (s == null || s.Length != 12 || s[11] != '=') return false;
            for (int i = 0; i < 11; i++)
            {
                char c = s[i];
                if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '+' || c == '/')) return false;
            }
            try { return Convert.FromBase64String(s).Length == 8; } catch { return false; }
        }

        // Guarda la IP y / o la cuenta en conexion.txt (null = la que ya hay; el resto del archivo -comentarios, otras claves- se respeta).
        // Sin Bloc de notas: lo escribe el menu de ajustes (MenuMandoPs5.cs, MenuTeclado.cs). El auxiliar lo lee al emparejar / conectar
        public static bool GuardaConexion(string host, string cuenta)
        {
            lock (sync)
            {
                try
                {
                    Carga();
                    if (host == null) host = conHost;
                    if (cuenta == null) cuenta = conCuenta;
                    Directory.CreateDirectory(Dir);
                    List<string> l = new List<string>();
                    bool h = false, c = false;
                    if (File.Exists(ConexionFile))
                        foreach (string ln in File.ReadAllLines(ConexionFile))
                        {
                            int i = ln.IndexOf('=');
                            string k = i > 0 && !ln.TrimStart().StartsWith("#", StringComparison.Ordinal) ? ln.Substring(0, i).Trim().ToLowerInvariant() : "";
                            if (k == "host") { if (!h) l.Add("host=" + host); h = true; }
                            else if (k == "cuenta") { if (!c) l.Add("cuenta=" + cuenta); c = true; }
                            else l.Add(ln);
                        }
                    else
                    {
                        l.Add("# IP de tu PS5 y tu ID de cuenta de PSN en base64 (8 bytes). Se ponen desde el menu de ajustes (Remote Play).");
                    }
                    if (!h) l.Add("host=" + host);
                    if (!c) l.Add("cuenta=" + cuenta);
                    File.WriteAllText(ConexionFile, string.Join("\r\n", l.ToArray()) + "\r\n", new UTF8Encoding(false));
                    conHost = host; conCuenta = cuenta;
                    return true;
                }
                catch (Exception ex) { Log.Error("Puente PS5: guardando conexion.txt", ex); return false; }
            }
        }

        // Abre conexion.txt en el Bloc de notas (lo crea con las instrucciones si no esta): ya no lo usa el menu (la IP y la cuenta se ponen ahi)
        public static void EditaConexion()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (!File.Exists(ConexionFile))
                    File.WriteAllText(ConexionFile,
                        "# IP de tu PS5 (Ajustes > Sistema > Informacion de la consola) y tu ID de cuenta de PSN en base64 (8 bytes).\r\n" +
                        "# Sin comillas ni espacios. Una vez emparejada la consola, no hace falta volver a tocar este archivo.\r\n" +
                        "host=\r\ncuenta=\r\n", new UTF8Encoding(false));
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + ConexionFile + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Error("Puente PS5: abriendo conexion.txt", ex); }
        }

        // El motivo de un fallo, en claro: el auxiliar da "<codigo> <texto>" (o el texto de libchiaki al caerse la sesion)
        public static string Motivo(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            string c = t.Split(' ')[0];
            // el rechazo de la PS5 a la peticion de sesion: "sesion <texto de libchiaki> [http=403 razon=0x80108b09]" (CePuentePs5.cpp)
            if (c == "sesion" || c == "sesion-detenido")
            {
                Match mh = Regex.Match(t, "http=(\\d+)"), mr = Regex.Match(t, "razon=0x([0-9a-fA-F]+)");
                int http = 0; uint rz = 0;
                if (mh.Success) int.TryParse(mh.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out http);
                if (mr.Success) uint.TryParse(mr.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rz);
                string m;
                switch (rz)
                {
                    case 0x80108b09: m = Tx.T("La PS5 no reconoce este emparejamiento: empareja otra vez con un PIN nuevo (y con el mismo usuario)", "The PS5 does not recognise this pairing: pair again with a new PIN (and the same user)"); break;
                    case 0x80108b02: m = Tx.T("La PS5 no conoce ese ID de cuenta: tiene que ser el de un usuario de la consola (el de la secundaria, si usas esa)", "The PS5 does not know that account ID: it must be a user of the console (the secondary one's, if you use it)"); break;
                    case 0x80108b10: m = Tx.T("Remote Play ya está en uso por otro dispositivo", "Remote Play is already in use by another device"); break;
                    case 0x80108b11: m = Tx.T("La PS5 usa una versión de Remote Play que esta versión no soporta", "The PS5 uses a Remote Play version this version does not support"); break;
                    case 0x80108b12: m = Tx.T("Remote Play está desactivado para ese usuario de la PS5. Entra en la PS5 con ese usuario y actívalo en Ajustes > Sistema > Remote Play (desde el firmware 10 es por usuario); si aparece en gris o sigue igual, prueba con el primer usuario de la consola",
                                              "Remote Play is turned off for that PS5 user. Sign in to the PS5 as that user and turn it on in Settings > System > Remote Play (per user since firmware 10); if it is greyed out or still fails, try the console's first user"); break;
                    case 0x80108b15: m = Tx.T("Remote Play de la PS5 falló: reinicia la consola", "Remote Play on the PS5 failed: restart the console"); break;
                    default:
                        m = Tx.T("La PS5 rechazó la sesión (código HTTP " + http + (rz != 0 ? ", motivo 0x" + rz.ToString("x8", CultureInfo.InvariantCulture) : "") + ")",
                                 "The PS5 rejected the session (HTTP code " + http + (rz != 0 ? ", reason 0x" + rz.ToString("x8", CultureInfo.InvariantCulture) : "") + ")");
                        break;
                }
                return c == "sesion-detenido" ? m + Tx.T(" · Iniciar reintenta", " · Start retries") : m;
            }
            switch (c)
            {
                case "regist-fallido": return Tx.T("No se pudo emparejar: PIN equivocado o caducado, IP incorrecta, o la PS5 apagada / sin Remote Play activado", "Pairing failed: wrong or expired PIN, wrong IP, or the PS5 is off / has Remote Play disabled");
                case "cuenta-invalida": return Tx.T("El ID de cuenta no es válido (8 bytes en base64, p. ej. AAECAwQFBgc=)", "The account ID is not valid (8 bytes in base64, e.g. AAECAwQFBgc=)");
                case "pin-invalido": return Tx.T("El PIN son 8 cifras", "The PIN is 8 digits");
                case "host-vacio": return Tx.T("Falta la IP de la PS5", "The PS5 IP is missing");
                case "sin-libchiaki": return Tx.T("Este puente no trae Remote Play (falta libchiaki)", "This bridge has no Remote Play (libchiaki missing)");
                case "sin-credenciales": return Tx.T("Sin emparejar: pulsa Emparejar", "Not paired: press Pair");
                case "credenciales": return Tx.T("Credenciales dañadas o caducadas: vuelve a emparejar", "Credentials damaged or expired: pair again");
                case "guardar": return Tx.T("No se pudieron guardar las credenciales", "Could not store the credentials");
                case "memoria": return Tx.T("No se pudo abrir la memoria compartida del mando", "Could not open the controller's shared memory");
                case "regist": return Tx.T("No se pudo empezar el emparejamiento", "Could not start pairing");
            }
            string l = t.ToLowerInvariant();
            if (l.Contains("in-use") || l.Contains("in use")) return Tx.T("La PS5 ya tiene una sesión de Remote Play abierta (solo admite una): ciérrala", "The PS5 already has a Remote Play session open (it allows only one): close it");
            if (l.Contains("connection refused")) return Tx.T("La PS5 rechazó la conexión (¿otra sesión de Remote Play abierta? solo admite una)", "The PS5 refused the connection (another Remote Play session open? only one is allowed)");
            if (l.Contains("version mismatch")) return Tx.T("Versión de Remote Play incompatible: actualiza la PS5 o el puente", "Incompatible Remote Play version: update the PS5 or the bridge");
            if (l.Contains("regist failed")) return Tx.T("Credenciales caducadas: vuelve a emparejar", "Credentials expired: pair again");
            if (l.Contains("remote disconnected")) return Tx.T("La PS5 cortó la sesión", "The PS5 ended the session");
            if (l.Contains("remote shutdown")) return Tx.T("La PS5 se apagó o entró en reposo", "The PS5 shut down or went to rest mode");
            if (l.Contains("connect failed") || l.Contains("unknown") || l.Contains("stream connection"))
                return Tx.T("No se alcanza la PS5: ¿apagada o en reposo sin «Mantener conexión», IP incorrecta o sin red?", "Cannot reach the PS5: off or in rest mode without \"Stay connected\", wrong IP, or no network?");
            if (l.Contains("pide el pin")) return Tx.T("La PS5 pide un PIN de inicio de sesión (no soportado)", "The PS5 asks for a login PIN (not supported)");
            if (l.Contains("no se pudo")) return Tx.T("No se pudo crear la sesión de Remote Play", "Could not create the Remote Play session");
            return t.Substring(c.Length).Trim().Length > 0 && c.IndexOf('-') > 0 ? t.Substring(c.Length).Trim() : t;
        }

        // ------------------------------------------------------------ quien tiene el mando (silencio) y que mando es el de la PS5
        // Ordenes al auxiliar por su entrada (CePuentePs5.cpp): "silencio 1|0" y "mando <id>" (xi:N, hid:<ruta>, ninguno, - = el de siempre).
        // Se guardan aqui y se reenvian al arrancar el auxiliar (si se reinicia, vuelve a saberlo)
        static volatile bool silencio;
        static string mandoSel = "-";
        public static bool Silenciado { get { return silencio; } }
        public static string MandoSel { get { return mandoSel; } }
        public static bool MandoPs5Asignado { get { return mandoSel != "-" && mandoSel != "ninguno"; } }
        // El puente esta conectado y reenviando el mando a la PS5
        public static bool Conectado { get { return Estado == PuenteEstado.Conectado && Corriendo; } }

        static void Cmd(string linea)
        {
            lock (sync)
            {
                try { if (proc != null && !proc.HasExited) { proc.StandardInput.WriteLine(linea); proc.StandardInput.Flush(); } }
                catch { }
            }
        }
        public static void Volumen(int pct) { Cmd("volumen " + pct.ToString(CultureInfo.InvariantCulture)); }   // (2.2.43: el sonido de Remote Play integrado)
        public static void Silencio(bool on) { if (silencio == on) return; silencio = on; Cmd("silencio " + (on ? "1" : "0")); }
        // (1.3.7) la frecuencia de lectura del mando del auxiliar (125 a 1000 Hz; de serie 1000: el auxiliar duerme 1 ms entre lecturas en vez de 4). Se guarda y se reenvia al arrancar
        public static int Hz { get { int h; return int.TryParse(Get("hz", "1000"), NumberStyles.Integer, CultureInfo.InvariantCulture, out h) ? Math.Max(125, Math.Min(1000, h)) : 1000; } }
        public static void PonHz(int hz) { hz = Math.Max(125, Math.Min(1000, hz)); Set("hz", hz.ToString(CultureInfo.InvariantCulture)); Cmd("hz " + hz.ToString(CultureInfo.InvariantCulture)); }
        // (1.3.13) la barra de luz del DualSense durante Remote Play: el color de la PS5 o uno fijo, y su brillo
        public static readonly string[] Luces = { "ps5", "azul", "blanco", "rojo", "verde", "morado", "rosa", "naranja", "apagada" };
        static readonly string[] LucesRgb = { "ps5", "0 40 255", "255 255 255", "255 0 0", "0 255 40", "140 0 255", "255 30 120", "255 90 0", "0 0 0" };
        public static string Luz { get { string v = Get("luz", "ps5"); return Array.IndexOf(Luces, v) >= 0 ? v : "ps5"; } }
        public static int LuzBrillo { get { int n; return int.TryParse(Get("luz_brillo", "100"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(5, Math.Min(100, n)) : 100; } }
        static string OrdenLuz() { return "luz " + LucesRgb[Array.IndexOf(Luces, Luz)] + " " + LuzBrillo.ToString(CultureInfo.InvariantCulture); }
        public static void PonLuz(string v) { Set("luz", v); Cmd(OrdenLuz()); }
        public static void PonLuzBrillo(int pct) { Set("luz_brillo", pct.ToString(CultureInfo.InvariantCulture)); Cmd(OrdenLuz()); }
        // (29-11, "el panel tactil por Remote Play es muy sensible") de serie 60 % (antes 100) con el filtro del auxiliar (zona muerta, suavizado,
        // roces y clic: ps5_tactil_filtro=1; 0 = como antes). Lo ya elegido en el menu se queda
        public static int Tactil { get { int n; return int.TryParse(Get("tactil", "60"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(10, Math.Min(100, n)) : 60; } }
        static string OrdenFiltro() { return "tactil-filtro 1"; }
        public static void PonTactil(int pct)
        {
            pct = Math.Max(10, Math.Min(100, pct)); Set("tactil", pct.ToString(CultureInfo.InvariantCulture)); Cmd("tactil " + pct.ToString(CultureInfo.InvariantCulture));
            // (1.3.13) al registro: si el auxiliar esta en marcha contesta "Puente PS5: tactil N" (CePuentePs5.cpp); si no, va al arrancarlo
            Log.Write("Puente PS5: sensibilidad del panel tactil " + pct + " %" + (Corriendo ? " (al auxiliar en marcha)" : " (se manda al arrancar el auxiliar)"));
        }
        // (1.3.13) la consola se ha apagado con Remote Play en marcha: que el auxiliar apague el DualSense (antes de cerrarlo)
        public static void ApagaMando() { if (Estado == PuenteEstado.Conectado || Estado == PuenteEstado.Caida) { Cmd("apagar-mando"); System.Threading.Thread.Sleep(300); } }
        public static void Despierta() { Cmd("despierta"); }   // (1.3.13) la PS5 ya contesta: conectar sin esperar
        public static void Mando(string id) { string v = string.IsNullOrEmpty(id) ? "-" : id; if (v == mandoSel) return; mandoSel = v; Cmd("mando " + v); }

        // ------------------------------------------------------------ el auxiliar
        static void Linea(string l)
        {
            if (!l.StartsWith("CE-PUENTE ", StringComparison.Ordinal)) return;
            string r = l.Substring(10);
            int i = r.IndexOf(' ');
            string ev = i < 0 ? r : r.Substring(0, i), txt = i < 0 ? "" : r.Substring(i + 1);
            lock (sync)
            {
                switch (ev)
                {
                    case "arrancado": estado = PuenteEstado.Conectando; detalle = ""; break;
                    case "conectando": estado = PuenteEstado.Conectando; detalle = txt; break;
                    case "conectado": estado = PuenteEstado.Conectado; detalle = txt; break;
                    case "caida": estado = PuenteEstado.Caida; detalle = Motivo(txt); break;
                    case "error": estado = txt.StartsWith("sin-credenciales", StringComparison.Ordinal) ? PuenteEstado.SinCredenciales : PuenteEstado.Error; detalle = Motivo(txt); break;
                    case "parado": estado = PuenteEstado.Parado; break;
                    case "mando": sinMando = false; break;
                    case "sin-mando": sinMando = true; break;
                    case "log": break;   // (el registro de libchiaki: ni a la pantalla ni a la linea de la UI)
                }
            }
            if (ev != "log") Log.Write("Puente PS5: " + ev + (txt.Length > 0 ? " " + txt : ""));
        }

        // Arranca el auxiliar (la sesion con la PS5 + el mando). false = no se pudo (sin el exe)
        public static bool Iniciar()
        {
            lock (sync)
            {
                if (proc != null && !proc.HasExited) return true;
                if (!Disponible) { estado = PuenteEstado.SinAuxiliar; return false; }
                try
                {
                    string host, cuenta; LeeConexion(out host, out cuenta);
                    ProcessStartInfo psi = new ProcessStartInfo(Exe, "ejecutar --dir \"" + Dir + "\" --padre " + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) +
                                                                (host.Length > 0 ? " --host " + host : "") + (RemotePlay.Integrado ? " --video 1" : ""));   // (2.2.43, RPINTEGRADO: con imagen y sonido)
                    psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    psi.RedirectStandardInput = true; psi.RedirectStandardOutput = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    Process p = Process.Start(psi);
                    proc = p;
                    estado = PuenteEstado.Conectando; detalle = ""; sinMando = false;
                    Thread t = new Thread(delegate ()
                    {
                        try { string l; while ((l = p.StandardOutput.ReadLine()) != null) Linea(l); } catch { }
                        int code = 0;
                        try { p.WaitForExit(1500); code = p.HasExited ? p.ExitCode : 0; } catch { }
                        lock (sync)
                        {
                            if (proc == p)
                            {
                                proc = null;
                                // (se cerro solo y sin decir por que: un fallo del auxiliar, p. ej. le falta una DLL)
                                if (code != 0 && estado != PuenteEstado.Error && estado != PuenteEstado.SinCredenciales)
                                { estado = PuenteEstado.Error; detalle = Tx.T("El auxiliar se cerró solo (código " + code.ToString(CultureInfo.InvariantCulture) + ")", "The helper closed by itself (code " + code.ToString(CultureInfo.InvariantCulture) + ")"); Log.Write("Puente PS5: el auxiliar salio con codigo " + code); }
                                else if (estado != PuenteEstado.Error && estado != PuenteEstado.SinCredenciales) estado = PuenteEstado.Parado;
                            }
                        }
                    });
                    t.IsBackground = true; t.Name = "Puente PS5 (salida)";
                    t.Start();
                    Log.Write("Puente PS5: auxiliar en marcha");
                    try { p.StandardInput.WriteLine("silencio " + (silencio ? "1" : "0")); p.StandardInput.WriteLine("mando " + mandoSel); p.StandardInput.WriteLine("hz " + Hz.ToString(CultureInfo.InvariantCulture)); p.StandardInput.WriteLine("tactil " + Tactil.ToString(CultureInfo.InvariantCulture)); p.StandardInput.WriteLine(OrdenFiltro()); p.StandardInput.WriteLine(OrdenLuz()); p.StandardInput.WriteLine("volumen " + RemotePlay.VolumenPct().ToString(CultureInfo.InvariantCulture)); p.StandardInput.Flush(); } catch { }   // (el estado de ahora)
                    return true;
                }
                catch (Exception ex) { Log.Error("Puente PS5: arrancando el auxiliar", ex); estado = PuenteEstado.Error; detalle = ex.Message; return false; }
            }
        }

        public static void Detener()
        {
            Process p;
            lock (sync) { p = proc; proc = null; if (estado != PuenteEstado.SinCredenciales) estado = PuenteEstado.Parado; }
            if (p == null) return;
            try { p.StandardInput.WriteLine("salir"); p.StandardInput.Flush(); } catch { }
            ThreadPool.QueueUserWorkItem(delegate { try { if (!p.WaitForExit(3000)) p.Kill(); } catch { } });
        }

        // Una orden corta del auxiliar (estado, emparejar, olvidar, pad): su salida, linea a linea, en un segundo plano
        static void Orden(string args, int esperaMs, Action<List<string>, int> fin)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> ls = new List<string>(); int code = -1;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Exe, args + " --dir \"" + Dir + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardInput = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    using (Process p = Process.Start(psi))
                    {
                        System.Threading.Tasks.Task<string> rd = System.Threading.Tasks.Task.Factory.StartNew<string>(delegate { try { return p.StandardOutput.ReadToEnd(); } catch { return ""; } });
                        if (!p.WaitForExit(esperaMs)) { try { p.Kill(); } catch { } }
                        string all = rd.Wait(2000) ? rd.Result : "";
                        foreach (string l in all.Split('\n')) { string t = l.Trim('\r', ' '); if (t.StartsWith("CE-PUENTE ", StringComparison.Ordinal)) ls.Add(t.Substring(10)); }
                        code = p.HasExited ? p.ExitCode : -1;
                    }
                }
                catch (Exception ex) { Log.Error("Puente PS5: orden " + args.Split(' ')[0], ex); }
                try { if (fin != null) fin(ls, code); } catch (Exception ex) { Log.Error("Puente PS5: tras la orden", ex); }
            });
        }

        // ¿hay credenciales guardadas? (y de que consola; sin descifrar nada a la salida)
        public static void Comprobar(Action<bool, string> fin)
        {
            if (!Disponible) { sondeado = true; conCredenciales = false; if (fin != null) fin(false, ""); return; }
            sondeado = true;   // (para que la propiedad no lance otra orden)
            Orden("estado", 8000, delegate (List<string> ls, int code)
            {
                string e = ls.Find(delegate (string l) { return l.StartsWith("estado ", StringComparison.Ordinal); }) ?? "";
                bool si = e.StartsWith("estado emparejada", StringComparison.Ordinal);
                string nick = "";
                int i = e.IndexOf("nick=", StringComparison.Ordinal);
                if (i >= 0) { nick = e.Substring(i + 5); int j = nick.IndexOf(" host=", StringComparison.Ordinal); if (j >= 0) nick = nick.Substring(0, j); }
                lock (sync) { conCredenciales = si; consola = nick; if (!si && estado == PuenteEstado.Parado) estado = PuenteEstado.SinCredenciales; if (si && estado == PuenteEstado.SinCredenciales) estado = PuenteEstado.Parado; }
                if (fin != null) fin(si, nick);
            });
        }

        // Empareja con la PS5: en la consola, Ajustes > Sistema > Remote Play > Vincular dispositivo (da 8 cifras, valen unos minutos)
        public static void Emparejar(string pin, Action<bool, string> fin)
        {
            string host, cuenta; LeeConexion(out host, out cuenta);
            if (!Disponible) { if (fin != null) fin(false, Tx.T("Falta puente\\CePuentePs5.exe", "puente\\CePuentePs5.exe is missing")); return; }
            if (host.Length == 0) { if (fin != null) fin(false, Tx.T("Falta la IP de la PS5", "The PS5 IP is missing")); return; }
            if (cuenta.Length == 0) { if (fin != null) fin(false, Tx.T("Falta el ID de cuenta de PSN", "The PSN account ID is missing")); return; }
            if (pin == null || pin.Length != 8) { if (fin != null) fin(false, Tx.T("El PIN son 8 cifras", "The PIN is 8 digits")); return; }
            if (emparejando) return;
            emparejando = true;
            if (Corriendo) Detener();
            // el PIN y el ID de cuenta van por la linea de mando solo ~segundos (el PIN caduca; el ID no es una clave): no se escriben en el registro
            Orden("emparejar --host " + host + " --pin " + pin + " --cuenta " + cuenta, 40000, delegate (List<string> ls, int code)
            {
                emparejando = false;
                bool ok = ls.Contains("emparejado ok");
                string err = ls.Find(delegate (string l) { return l.StartsWith("error ", StringComparison.Ordinal); }) ?? "";
                string txt = ok ? Tx.T("Emparejada", "Paired") : err.Length > 6 ? Motivo(err.Substring(6)) :
                    code == -1 ? Tx.T("La PS5 no respondió a tiempo: ¿IP incorrecta, apagada o sin red?", "The PS5 did not answer in time: wrong IP, off, or no network?") :
                    Tx.T("El auxiliar falló al emparejar (código " + code.ToString(CultureInfo.InvariantCulture) + ")", "The helper failed while pairing (code " + code.ToString(CultureInfo.InvariantCulture) + ")");
                Log.Write("Puente PS5: emparejar " + (ok ? "ok" : "fallo (" + (err.Length > 0 ? err : "sin respuesta") + ")"));
                lock (sync) { ultimoEmparejado = txt; if (ok) { conCredenciales = true; sondeado = true; if (estado == PuenteEstado.SinCredenciales) estado = PuenteEstado.Parado; } }
                if (ok) Comprobar(null);
                if (fin != null) fin(ok, txt);
            });
        }

        public static void Olvidar(Action fin)
        {
            Detener();
            if (!Disponible) { conCredenciales = false; if (fin != null) fin(); return; }
            Orden("olvidar", 8000, delegate (List<string> ls, int code)
            {
                lock (sync) { conCredenciales = false; consola = ""; sondeado = true; estado = PuenteEstado.SinCredenciales; ultimoEmparejado = ""; }
                if (fin != null) fin();
            });
        }

        // Frase para la fila del menu
        public static string Frase()
        {
            switch (Estado)
            {
                case PuenteEstado.SinAuxiliar: return Tx.T("Falta puente\\CePuentePs5.exe", "puente\\CePuentePs5.exe is missing");
                case PuenteEstado.SinCredenciales: return Tx.T("Sin emparejar · pulsa Emparejar", "Not paired · press Pair");
                case PuenteEstado.Conectando: return detalle != null && detalle.StartsWith("reposo", StringComparison.Ordinal) ? Tx.T("PS5 en reposo · se conecta al encenderla", "PS5 in rest mode · connects when you turn it on") : Tx.T("Conectando…", "Connecting…");
                case PuenteEstado.Conectado:
                    {
                        string quien = SinMando ? (MandoPs5Asignado ? Tx.T("Mando de la PS5 desconectado", "PS5 controller disconnected") : Tx.T("sin mando en el PC", "no controller on the PC"))
                                                : silencio ? Tx.T("Mando: para la app (menú abierto)", "Controller: for the app (menu open)") : Tx.T("Mando: para la PS5", "Controller: for the PS5");
                        return Tx.T("Conectado · ", "Connected · ") + quien;
                    }
                case PuenteEstado.Caida: return Tx.T("Se cayó · reintentando", "Dropped · retrying") + (Detalle.Length > 0 ? " (" + Detalle + ")" : "");
                case PuenteEstado.Error: return Tx.T("Error: ", "Error: ") + Detalle;
                default: return emparejando ? Tx.T("Emparejando…", "Pairing…") : ConCredenciales ? Tx.T("Parado · emparejada" + (Consola.Length > 0 ? " con " + Consola : ""), "Stopped · paired" + (Consola.Length > 0 ? " with " + Consola : "")) : Tx.T("Sin emparejar · pulsa Emparejar", "Not paired · press Pair");
            }
        }
    }
}
