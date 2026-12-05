// MenuNpsso.cs - (1.3.5, ronda 13) «Obtener automáticamente»: saca el ID de cuenta de PSN (8 bytes en base64) de la cuenta con la que inicies sesion en la
// web de PlayStation, como hace el script scripts\psn-account-id.py de chiaki-ng pero sin Python. Funcion NO oficial; solo se habla con los servidores de
// Sony desde este PC (ningun tercero).
//   1. Se abre en el navegador la URL de login de chiaki (client de Remote Play, prompt=always: deja elegir con que cuenta iniciar sesion, p. ej. una secundaria).
//   2. Tras iniciar sesion, Sony redirige a https://remoteplay.dl.playstation.net/remoteplay/redirect?code=...&cid=... (pagina casi en blanco): el usuario copia
//      la direccion de la barra (Ctrl+L, Ctrl+C). La app vigila el portapapeles hasta 5 minutos; al ver esa URL (o «code=v3.…») toma el code y VACIA el portapapeles.
//   3. Intercambio OAuth como el script: POST /2.0/oauth/token (Basic con el client, grant_type=authorization_code, code, mismo redirect_uri) -> access_token;
//      GET /2.0/oauth/token/<access_token> (Basic) -> user_id (numero de 64 bits) -> 8 bytes little-endian -> base64.
// El code, los tokens y el user_id solo viven en memoria durante la peticion: no se guardan ni van al registro. Lo unico que se guarda es el ID de cuenta
// (PuentePs5.GuardaConexion, conexion.txt). HTTPS con TLS 1.2, tiempo maximo por peticion, hilo aparte.
// C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    static class NpssoPsn
    {
        // Remote Play Windows Client (publicos; los de scripts\psn-account-id.py de chiaki-ng)
        public const string ClientId = "ba495a24-818c-472b-b12d-ff231c1b5745", ClientSecret = "mvaiZkRsAsI1IBkY";
        public const string Redirect = "https://remoteplay.dl.playstation.net/remoteplay/redirect";
        // La URL de login, TAL CUAL el LOGIN_URL de psn-account-id.py (prompt=always: pide elegir / iniciar sesion aunque el navegador ya tenga una)
        public const string LoginUrl = "https://auth.api.sonyentertainmentnetwork.com/2.0/oauth/authorize?service_entity=urn:service-entity:psn&response_type=code&client_id=" + ClientId +
            "&redirect_uri=" + Redirect + "&scope=psn:clientapp&request_locale=en_US&ui=pr&service_logo=ps&layout_type=popup&smcid=remoteplay&prompt=always&PlatformPrivacyWs1=minimal&";
        // (internal y no const: la prueba lo apunta a un servidor local simulado)
        internal static string TokenUrl = "https://auth.api.sonyentertainmentnetwork.com/2.0/oauth/token";

        static readonly Regex ReCode = new Regex("[?&]code=([^&#\\s]+)", RegexOptions.Compiled);
        static readonly Regex ReCodeV3 = new Regex("code=(v3\\.[^&#\\s]+)", RegexOptions.Compiled);
        static readonly Regex ReAccess = new Regex("\"access_token\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex ReUser = new Regex("\"user_id\"\\s*:\\s*\"?(\\d{1,20})\"?", RegexOptions.Compiled);
        static readonly Regex ReErr = new Regex("\"error\"\\s*:\\s*\"([^\"]{1,60})\"", RegexOptions.Compiled);
        static readonly Regex ReErrDesc = new Regex("\"error_description\"\\s*:\\s*\"([^\"]{1,120})\"", RegexOptions.Compiled);

        // El code de lo copiado: la URL de redireccion (…/remoteplay/redirect?code=…&cid=…) o un «code=v3.…»; null = no es. Decodifica los %xx
        public static string ExtraeCode(string clip)
        {
            if (string.IsNullOrEmpty(clip) || clip.Length > 4000) return null;
            string t = clip.Trim();
            Match m = null;
            if (t.IndexOf("remoteplay/redirect", StringComparison.OrdinalIgnoreCase) >= 0) m = ReCode.Match(t);
            if (m == null || !m.Success) m = ReCodeV3.Match(t);
            if (!m.Success) return null;
            try { return Uri.UnescapeDataString(m.Groups[1].Value); } catch { return m.Groups[1].Value; }
        }

        // user_id (64 bits) -> 8 bytes little-endian -> base64
        public static string IdABase64(ulong id)
        {
            byte[] b = new byte[8];
            for (int i = 0; i < 8; i++) b[i] = (byte)(id >> (8 * i));
            return Convert.ToBase64String(b);
        }

        public static string ParseAccessToken(string json) { Match m = ReAccess.Match(json ?? ""); return m.Success ? m.Groups[1].Value : null; }
        public static bool ParseUserId(string json, out ulong id)
        {
            id = 0;
            Match m = ReUser.Match(json ?? "");
            return m.Success && ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id);
        }

        static string Fallo(WebException we)
        {
            switch (we.Status)
            {
                case WebExceptionStatus.NameResolutionFailure: case WebExceptionStatus.ConnectFailure: case WebExceptionStatus.ProxyNameResolutionFailure:
                    return Tx.T("Sin conexión con los servidores de Sony: revisa tu red", "Cannot reach Sony's servers: check your network");
                case WebExceptionStatus.Timeout:
                    return Tx.T("Sony tardó demasiado en responder: inténtalo otra vez", "Sony took too long to answer: try again");
                case WebExceptionStatus.TrustFailure: case WebExceptionStatus.SecureChannelFailure:
                    return Tx.T("No se pudo abrir la conexión segura (TLS) con Sony", "Could not open the secure (TLS) connection to Sony");
                default:
                    return Tx.T("Error de red hablando con Sony", "Network error talking to Sony");
            }
        }

        // Una peticion. Devuelve null o el texto del fallo de red; status y cuerpo de la respuesta
        static string Pide(string metodo, string url, string cuerpo, out int status, out string texto)
        {
            status = 0; texto = "";
            try
            {
                HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
                rq.Method = metodo; rq.AllowAutoRedirect = false; rq.Timeout = 15000; rq.ReadWriteTimeout = 15000;
                rq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                rq.Headers[HttpRequestHeader.Authorization] = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(ClientId + ":" + ClientSecret));
                if (cuerpo != null)
                {
                    byte[] b = Encoding.ASCII.GetBytes(cuerpo);
                    rq.ContentType = "application/x-www-form-urlencoded"; rq.ContentLength = b.Length;
                    using (Stream s = rq.GetRequestStream()) s.Write(b, 0, b.Length);
                }
                HttpWebResponse r;
                try { r = (HttpWebResponse)rq.GetResponse(); }
                catch (WebException we) { if (we.Response == null) return Fallo(we); r = (HttpWebResponse)we.Response; }
                using (r)
                {
                    status = (int)r.StatusCode;
                    using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) texto = sr.ReadToEnd();
                }
                return null;
            }
            catch (WebException we) { return Fallo(we); }
            catch (Exception) { return Tx.T("Error inesperado hablando con Sony", "Unexpected error talking to Sony"); }
        }

        // Cualquier respuesta que no sea 2xx: el codigo HTTP y, si el cuerpo trae «error» / «error_description», eso (nada mas: sin tokens ni datos)
        static string Rechazo(int st, string cuerpo)
        {
            string e = "", d = "";
            Match m = ReErr.Match(cuerpo ?? ""); if (m.Success) e = m.Groups[1].Value;
            m = ReErrDesc.Match(cuerpo ?? ""); if (m.Success) d = m.Groups[1].Value;
            string det = e.Length > 0 || d.Length > 0 ? " · " + e + (e.Length > 0 && d.Length > 0 ? ": " : "") + d : "";
            return Tx.T("Sony rechazó la petición (código " + st + det + "): el code caduca en minutos; vuelve a pulsar",
                        "Sony rejected the request (code " + st + det + "): the code expires in minutes; press again");
        }

        // El intercambio completo con el code (bloqueante: llamar desde un hilo). true = b64 es el ID; false = error en castellano / ingles
        public static bool ObtenerDeCodigo(string code, out string b64, out string error)
        {
            b64 = null; error = null;
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }   // TLS 1.2
                int st; string txt;
                string e = Pide("POST", TokenUrl, "grant_type=authorization_code&code=" + Uri.EscapeDataString(code) + "&redirect_uri=" + Redirect + "&", out st, out txt);
                code = null;
                if (e != null) { error = e; return false; }
                if (st < 200 || st > 299) { error = Rechazo(st, txt); return false; }
                string token = ParseAccessToken(txt);
                if (token == null) { error = Tx.T("Sony no devolvió un token de acceso", "Sony did not return an access token"); return false; }
                e = Pide("GET", TokenUrl + "/" + Uri.EscapeDataString(token), null, out st, out txt);
                token = null;
                if (e != null) { error = e; return false; }
                if (st < 200 || st > 299) { error = Rechazo(st, txt); return false; }
                ulong id;
                if (!ParseUserId(txt, out id)) { error = Tx.T("La respuesta de Sony no traía el ID de usuario", "Sony's answer had no user ID"); return false; }
                b64 = IdABase64(id);
                return true;
            }
            catch (Exception) { error = Tx.T("Error inesperado hablando con Sony", "Unexpected error talking to Sony"); return false; }
        }

        // Pruebas sin red ni cuenta (por reflexion desde un guion): extraccion del code, conversion y el intercambio contra un servidor local simulado.
        // Devuelve una linea por comprobacion ("OK ..." / "FALLO ...")
        public static List<string> Autoprueba()
        {
            List<string> r = new List<string>();
            Action<string, bool> ck = delegate (string n, bool ok) { r.Add((ok ? "OK    " : "FALLO ") + n); };
            ck("LoginUrl lleva prompt=always, el client y el redirect de chiaki", LoginUrl.Contains("prompt=always") && LoginUrl.Contains("client_id=ba495a24-818c-472b-b12d-ff231c1b5745") && LoginUrl.Contains("redirect_uri=https://remoteplay.dl.playstation.net/remoteplay/redirect&") && LoginUrl.Contains("scope=psn:clientapp"));
            ck("code de la URL de redireccion con %2F", ExtraeCode("https://remoteplay.dl.playstation.net/remoteplay/redirect?code=v3.AbC%2FdEf-1_2&cid=abc123") == "v3.AbC/dEf-1_2");
            ck("code de la URL con espacios y salto", ExtraeCode("  https://remoteplay.dl.playstation.net/remoteplay/redirect?code=v3.xyz&cid=1\r\n") == "v3.xyz");
            ck("code=v3.… suelto", ExtraeCode("code=v3.SoloElCode&cid=9") == "v3.SoloElCode");
            ck("code detras de otros parametros", ExtraeCode("https://remoteplay.dl.playstation.net/remoteplay/redirect?cid=7&code=v3.Zz9") == "v3.Zz9");
            ck("URL con error= no vale", ExtraeCode("https://remoteplay.dl.playstation.net/remoteplay/redirect?error=access_denied") == null);
            ck("texto normal no vale", ExtraeCode("hola, esto es un texto cualquiera") == null);
            ck("otra web con code= no vale", ExtraeCode("https://ejemplo.com/pagina?code=1234") == null);
            ck("id 1234567890123456789 -> FYHpffQQIhE=", IdABase64(1234567890123456789UL) == "FYHpffQQIhE=");
            ck("id 0x0706050403020100 -> AAECAwQFBgc=", IdABase64(0x0706050403020100UL) == "AAECAwQFBgc=");
            ulong u;
            ck("user_id como cadena", ParseUserId("{\"scopes\":\"psn:clientapp\",\"user_id\":\"1234567890123456789\",\"expires_in\":3599}", out u) && u == 1234567890123456789UL);
            ck("user_id como numero", ParseUserId("{\"user_id\": 42}", out u) && u == 42);
            ck("sin user_id", !ParseUserId("{\"a\":1}", out u));
            ck("access_token", ParseAccessToken("{\"access_token\":\"abc.def\",\"token_type\":\"bearer\"}") == "abc.def");
            // servidor simulado: /token (POST, Basic, code ...) -> access_token (o 400 con JSON de error), /token/<t> (GET, Basic) -> user_id
            string tok0 = TokenUrl;
            HttpListener l = new HttpListener();
            try
            {
                int port = 18000 + new Random().Next(1000);
                string bas = "http://127.0.0.1:" + port + "/";
                l.Prefixes.Add(bas); l.Start();
                bool basicOk = false, postOk = false, getOk = false; string modo = "ok";
                Thread th = new Thread(delegate ()
                {
                    try
                    {
                        while (l.IsListening)
                        {
                            HttpListenerContext c = l.GetContext();
                            string p = c.Request.Url.AbsolutePath, outp = "{}"; int cod = 200;
                            string bas64 = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(ClientId + ":" + ClientSecret));
                            if (p == "/token" && c.Request.HttpMethod == "POST")
                            {
                                basicOk = (c.Request.Headers["Authorization"] ?? "") == bas64;
                                string body = new StreamReader(c.Request.InputStream).ReadToEnd();
                                postOk = body.Contains("grant_type=authorization_code") && body.Contains("code=v3.AbC%2FdEf-1_2") && body.Contains("redirect_uri=" + Redirect);
                                if (modo == "400") { cod = 400; outp = "{\"error\":\"invalid_grant\",\"error_description\":\"Invalid authorization code\",\"access_token\":\"NO-DEBE-SALIR\"}"; }
                                else if (modo == "html") outp = "<html>mantenimiento</html>";
                                else outp = "{\"access_token\":\"tok-sim\",\"token_type\":\"bearer\"}";
                            }
                            else if (p == "/token/tok-sim") { getOk = (c.Request.Headers["Authorization"] ?? "") == bas64; outp = "{\"user_id\":\"1234567890123456789\",\"scopes\":\"psn:clientapp\"}"; }
                            else cod = 404;
                            byte[] ob = Encoding.UTF8.GetBytes(outp);
                            c.Response.StatusCode = cod; c.Response.OutputStream.Write(ob, 0, ob.Length); c.Response.Close();
                        }
                    }
                    catch { }
                });
                th.IsBackground = true; th.Start();
                TokenUrl = bas + "token";
                string cd = ExtraeCode("https://remoteplay.dl.playstation.net/remoteplay/redirect?code=v3.AbC%2FdEf-1_2&cid=abc123");
                string b, err;
                bool ok = ObtenerDeCodigo(cd, out b, out err);
                ck("intercambio simulado: devuelve FYHpffQQIhE= (" + (ok ? b : err) + ")", ok && b == "FYHpffQQIhE=");
                ck("intercambio simulado: Basic con el client de Remote Play (POST y GET)", basicOk && getOk);
                ck("intercambio simulado: el POST lleva grant_type, el code decodificado y el redirect_uri", postOk);
                modo = "400";
                ok = ObtenerDeCodigo(cd, out b, out err);
                ck("HTTP 400 con JSON de error: muestra codigo y motivo, sin tokens (" + err + ")", !ok && err.Contains("400") && err.Contains("invalid_grant") && err.Contains("Invalid authorization code") && !err.Contains("NO-DEBE-SALIR"));
                modo = "html";
                ok = ObtenerDeCodigo(cd, out b, out err);
                ck("respuesta sin token -> error en claro (" + err + ")", !ok && err.Length > 10);
                TokenUrl = "http://127.0.0.1:1/token";
                ok = ObtenerDeCodigo(cd, out b, out err);
                ck("sin servidor -> error de red (" + err + ")", !ok && err != null);
            }
            catch (Exception ex) { ck("servidor simulado: " + ex.Message, false); }
            finally { TokenUrl = tok0; try { l.Stop(); l.Close(); } catch { } }
            return r;
        }
    }

}
