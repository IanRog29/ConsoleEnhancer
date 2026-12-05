// SteamOrden.cs - 05-12-2026 (2.2.34). El usuario: Modo reposo y ConsoleEnhancer siempre a la izquierda en el inicio de Big Picture.
// La fila del inicio la ordena Steam por su hora de ultima partida local (rt_last_time_locally_played, coleccion "local-played"; el
// escritorio por rt_recent_activity_time, coleccion "recent") y la guarda en memoria: el LastPlayTime de 2033 del shortcuts.vdf
// (SteamAcceso) solo vale al arrancar Steam. Con steam_orden_vivo=1:
//  - Con Steam cerrado se pone <Steam>\.cef-enable-remote-debugging (funcion de Steam para desarrolladores): su interfaz escucha en
//    127.0.0.1:8080 (solo este PC) el protocolo de depuracion de Chromium. Si el 8080 ya es de otro programa, no se pone.
//  - El vigilante de Big Picture (SteamBigPicture.cs) mete cada 5 s un script en la interfaz de Steam (SharedJSContext) que, cada 0,7 s,
//    pone a los dos accesos una hora de actividad 1-2 s mas reciente que la del resto (solo en memoria; nada en archivos de Steam).
//    Solo usa window.appStore / collectionStore (si aun no estan, espera sin tocar nada; 2.2.35: ya no busca en otros globales ni
//    ejecuta modulos de webpack, que rompia la biblioteca de Steam), los campos de hora conocidos y los que se parezcan (rt_*play*/recent/activity), y COMPRUEBA el orden resultante
//    leyendo las colecciones que pinta Big Picture. Si no lo logra, devuelve lo que toco y se queda quieto.
//  - Plan B (sin el puerto o el script sin lograrlo 15 s): al cerrarse un juego de Steam, se abren ConsoleEnhancer y luego Modo reposo
//    por steam://rungameid con una marca (%LOCALAPPDATA%\ConsoleEnhancer\steam_reabrir.txt, 2 usos, 20 s) que los cierra al instante
//    (EsReapertura, lo primero de Main): Steam los pone los ultimos jugados = los primeros.
// C# 5
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ConsoleEnhancer
{
    static class SteamOrden
    {
        public const string ArchivoCef = ".cef-enable-remote-debugging";
        const int Puerto = 8080;
        const int VersionScript = 2;   // (2.2.35: sin buscar por webpack ni globales)

        public static bool Activo { get { return Ce.IniLeer("steam_orden_vivo") == "1"; } }
        static string MarcaCef { get { return Path.Combine(Paths.Datos, @"steam\cef_puesto.txt"); } }

        // ------------------------------------------------------------------ con Steam cerrado: el archivo de depuracion
        public static bool FaltaArchivo(SteamAcceso.Estado s)
        {
            if (s == null || s.Raiz == null) return false;
            bool hay = File.Exists(Path.Combine(s.Raiz, ArchivoCef));
            return Activo ? !hay : (hay && File.Exists(MarcaCef));
        }

        // Steam cerrado: con la opcion, el archivo puesto (si el 8080 esta libre); sin ella, fuera el que puso la app
        public static void PrepararSteamCerrado(SteamAcceso.Estado s)
        {
            try
            {
                if (s == null || s.Raiz == null || s.Abierto) return;
                string f = Path.Combine(s.Raiz, ArchivoCef);
                if (Activo)
                {
                    if (File.Exists(f)) return;
                    string quien = PuertoOcupado();
                    if (quien != null) { Log.Write("Steam: orden vivo sin poner: el puerto " + Puerto + " ya lo usa " + quien + " (Steam lo necesita para esto)"); return; }
                    File.WriteAllBytes(f, new byte[0]);
                    Directory.CreateDirectory(Path.GetDirectoryName(MarcaCef));
                    File.WriteAllText(MarcaCef, f);
                    Log.Write("Steam: orden vivo: puesto " + f + " (la interfaz de Steam escucha en 127.0.0.1:" + Puerto + ", solo este PC)");
                }
                else if (File.Exists(f) && File.Exists(MarcaCef))
                {
                    File.Delete(f);
                    File.Delete(MarcaCef);
                    Log.Write("Steam: orden vivo apagado: quitado " + f);
                }
            }
            catch (Exception ex) { Log.Error("Steam: archivo del orden vivo", ex); }
        }

        // Con Steam cerrado nadie deberia escuchar en el 8080: si alguien lo hace, su nombre
        static string PuertoOcupado()
        {
            try
            {
                foreach (IPEndPoint ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                    if (ep.Port == Puerto) return "otro programa";
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------ el protocolo de depuracion
        static string Http(string ruta, int ms)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + Puerto + ruta);
            r.Timeout = ms; r.ReadWriteTimeout = ms; r.Proxy = null;
            using (WebResponse w = r.GetResponse())
            using (StreamReader sr = new StreamReader(w.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static bool PuertoVivo()
        {
            try { return Http("/json/version", 800).IndexOf("Browser", StringComparison.OrdinalIgnoreCase) >= 0; }
            catch { return false; }
        }

        // Las paginas de la interfaz de Steam: SharedJSContext primero (donde viven los almacenes), luego el resto.
        // 2.2.35: el script SOLO va en SharedJSContext. La 2.2.34, sin almacenes alli (Steam recien abierto), lo metia en todas las
        // ventanas y ejecutaba todos los modulos de webpack de cada una: la biblioteca de Steam daba error y no salian los juegos.
        static List<string> Paginas(out string shared)
        {
            shared = null;
            List<string> r = new List<string>(), otras = new List<string>();
            object[] lista = new JavaScriptSerializer().DeserializeObject(Http("/json/list", 1500)) as object[];
            if (lista == null) return r;
            foreach (object o in lista)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("webSocketDebuggerUrl")) continue;
                string ws = d["webSocketDebuggerUrl"] as string, t = d.ContainsKey("title") ? d["title"] as string : "";
                if (ws == null) continue;
                if (t == "SharedJSContext") { r.Add(ws); shared = ws; } else otras.Add(ws);
            }
            r.AddRange(otras);
            return r;
        }

        // Runtime.evaluate en una pagina; el valor (texto) o null
        static string Evaluar(string ws, string js, int ms)
        {
            using (ClientWebSocket c = new ClientWebSocket())
            using (CancellationTokenSource cts = new CancellationTokenSource(ms))
            {
                c.ConnectAsync(new Uri(ws), cts.Token).Wait();
                Dictionary<string, object> pars = new Dictionary<string, object>();
                pars["expression"] = js; pars["returnByValue"] = true; pars["awaitPromise"] = false;
                Dictionary<string, object> msg = new Dictionary<string, object>();
                msg["id"] = 1; msg["method"] = "Runtime.evaluate"; msg["params"] = pars;
                JavaScriptSerializer ser = new JavaScriptSerializer(); ser.MaxJsonLength = 1 << 24;
                byte[] b = Encoding.UTF8.GetBytes(ser.Serialize(msg));
                c.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, cts.Token).Wait();
                byte[] buf = new byte[65536];
                while (true)
                {
                    MemoryStream ms2 = new MemoryStream();
                    WebSocketReceiveResult rr;
                    do
                    {
                        rr = c.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).Result;
                        if (rr.MessageType == WebSocketMessageType.Close) return null;
                        ms2.Write(buf, 0, rr.Count);
                    } while (!rr.EndOfMessage);
                    Dictionary<string, object> resp = ser.DeserializeObject(Encoding.UTF8.GetString(ms2.ToArray())) as Dictionary<string, object>;
                    if (resp == null || !resp.ContainsKey("id") || Convert.ToInt32(resp["id"]) != 1) continue;   // (eventos)
                    Dictionary<string, object> res = resp.ContainsKey("result") ? resp["result"] as Dictionary<string, object> : null;
                    Dictionary<string, object> val = res != null && res.ContainsKey("result") ? res["result"] as Dictionary<string, object> : null;
                    try { c.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(500); } catch { }
                    return val != null && val.ContainsKey("value") ? val["value"] as string : null;
                }
            }
        }

        // ------------------------------------------------------------------ el script (dentro de Steam)
        // cfg: {ver, ids:[primero, segundo...], parar}. Devuelve el estado en JSON: {ok, paso, camino, campos, orden, det}
        const string Script = @"(function(cfg){
var W=window;
function J(o){try{return JSON.stringify(o);}catch(e){return '{}';}}
var G=W.__ceOrden;
if(cfg.parar){ if(G){ if(G.timer)clearInterval(G.timer); try{G.restaurar();}catch(e){} W.__ceOrden=null; } return J({ok:false,paso:'parado'}); }
if(G&&G.ver===cfg.ver){ G.ids=cfg.ids; return J(G.estado); }
if(G){ if(G.timer)clearInterval(G.timer); try{G.restaurar();}catch(e){} W.__ceOrden=null; }
if(!esApps(W.appStore)||!esCols(W.collectionStore)) return J({ok:false,paso:'esperando',det:'Steam aun no tiene sus almacenes (se mira mas tarde, sin tocar nada)'});
G=W.__ceOrden={ver:cfg.ver,ids:cfg.ids,estado:{ok:false,paso:'inicio'},orig:{},est:0,bien:0,mal:0,apps:null,cols:null,camino:''};
var CONOCIDOS=['rt_last_time_locally_played','rt_recent_activity_time','rt_last_time_played','rt_last_time_played_or_installed'];
function esApps(o){try{return !!o&&typeof o==='object'&&typeof o.GetAppOverviewByAppID==='function';}catch(e){return false;}}
function col(o,n){try{var c=o.GetCollection(n);return c&&c.visibleApps?c:null;}catch(e){return null;}}
function esCols(o){try{if(!o||typeof o!=='object'||typeof o.GetCollection!=='function')return false;}catch(e){return false;}return !!(col(o,'local-played')||col(o,'recent'));}
function buscar(){
 var apps=null,cols=null,cam=[];
 if(esApps(W.appStore)){apps=W.appStore;cam.push('appStore');}
 if(esCols(W.collectionStore)){cols=W.collectionStore;cam.push('collectionStore');}
 var n=0;try{n=apps&&apps.allApps?apps.allApps.length:0;}catch(e){}
 if(!n){apps=null;}
 G.apps=apps;G.cols=cols;G.camino=cam.join(', ');return !!(apps&&cols);
}
function todas(){var a=null;try{a=G.apps.allApps;}catch(e){}if(!a||!a.length){try{a=G.cols.GetCollection('all-apps-recent').allApps;}catch(e){}}return a||[];}
function campos(ov){var r=CONOCIDOS.slice();var vistos={};var n=[];try{var o=ov;while(o&&o!==Object.prototype){n=n.concat(Object.getOwnPropertyNames(o));o=Object.getPrototypeOf(o);}}catch(e){}
 for(var i=0;i<n.length;i++){var k=n[i];if(vistos[k])continue;vistos[k]=1;if(/^rt_/.test(k)&&/(play|recent|activity)/.test(k)&&r.indexOf(k)<0)r.push(k);}
 var b=[];for(var j=0;j<r.length;j++){try{if(typeof ov[r[j]]==='number')b.push(r[j]);}catch(e){}}return b;}
function ov(id){try{return G.apps.GetAppOverviewByAppID(id);}catch(e){return null;}}
function lista(n){try{var c=G.cols.GetCollection(n);return c&&c.visibleApps?c.visibleApps:null;}catch(e){return null;}}
function presentes(){var r=[];for(var i=0;i<G.ids.length;i++)if(ov(G.ids[i]))r.push(G.ids[i]);return r;}
function ordenBien(ids){var l=lista('local-played')||lista('recent');if(!l)return {ok:false,orden:[]};
 var orden=[];for(var j=0;j<l.length&&j<ids.length+1;j++)orden.push(l[j].appid);
 var ok=true;for(var j2=0;j2<ids.length;j2++)if(!l[j2]||l[j2].appid!==ids[j2])ok=false;
 return {ok:ok,orden:orden};}
G.restaurar=function(){for(var id in G.orig){var o=ov(Number(id));if(!o)continue;var c=G.orig[id];for(var k in c){try{o[k]=c[k];}catch(e){}}}G.orig={};};
function poner(ids,cs,conMru){var max=0,now=Math.floor(Date.now()/1000);var a=todas();
 for(var i=0;i<a.length;i++){var x=a[i];if(!x||ids.indexOf(x.appid)>=0)continue;for(var j=0;j<cs.length;j++){var v=x[cs[j]];if(typeof v==='number'&&v>max&&v<now+86400*3650)max=v;}}
 var base=Math.max(max,1)+ids.length,toc=0;
 for(var i2=0;i2<ids.length;i2++){var o=ov(ids[i2]);if(!o)continue;var want=base-i2;var g=G.orig[ids[i2]]||(G.orig[ids[i2]]={});
  for(var j2=0;j2<cs.length;j2++){var k=cs[j2];var cur=o[k];if(cur===want)continue;if(!(k in g))g[k]=cur;try{o[k]=want;toc++;}catch(e){}}
  }
 return toc;}
function paso(){
 if(!G.apps||!G.cols){if(!buscar()){G.estado={ok:false,paso:'sin_almacenes',camino:G.camino,det:'no se encuentran los almacenes de Steam'};return;}}
 var ids=presentes();if(!ids.length){G.estado={ok:false,paso:'sin_accesos',camino:G.camino,det:'Steam no conoce los accesos '+J(G.ids)};return;}
 var o0=ov(ids[0]);var cs=campos(o0);var conMru=G.est>=1;
 var toc=poner(ids,cs,conMru);var r=ordenBien(ids);
 if(r.ok){G.bien++;G.mal=0;G.estado={ok:true,paso:'bien',camino:G.camino,campos:cs.join(','),orden:r.orden,toc:toc,est:G.est};return;}
 G.mal++;if(G.mal>=4){if(G.est<1){G.est++;G.mal=0;}else{G.restaurar();G.estado={ok:false,paso:'sin_lograr',camino:G.camino,campos:cs.join(','),orden:r.orden,det:'el orden no cambia con esos campos'};clearInterval(G.timer);G.timer=null;return;}}
 G.estado={ok:false,paso:'probando',camino:G.camino,campos:cs.join(','),orden:r.orden,est:G.est};
}
function fallo(e){try{G.restaurar();}catch(e2){}if(G.timer){clearInterval(G.timer);G.timer=null;}G.estado={ok:false,paso:'error',det:String(e)};}
G.timer=setInterval(function(){try{paso();}catch(e){fallo(e);}},700);
try{paso();}catch(e){fallo(e);}
return J(G.estado);
})";

        static string Llamada(uint[] ids, bool parar)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Script).Append("({ver:").Append(VersionScript).Append(",parar:").Append(parar ? "true" : "false").Append(",ids:[");
            for (int i = 0; i < ids.Length; i++) { if (i > 0) sb.Append(','); sb.Append(ids[i]); }
            sb.Append("]})");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ el hilo (en el vigilante de Big Picture)
        static Thread hilo;
        static string paginaBuena;
        static string ultimoEstado = "";
        static DateTime malDesde = DateTime.MinValue;
        static uint juegoAntes;

        public static void Arrancar()
        {
            if (hilo != null) return;
            hilo = new Thread(Bucle) { IsBackground = true, Name = "orden de Steam" };
            hilo.Start();
        }

        static void Bucle()
        {
            bool parado = false;
            while (true)
            {
                try
                {
                    if (!Activo)
                    {
                        if (!parado && PuertoVivo()) { Inyectar(new uint[0], true); Log.Write("Steam: orden vivo apagado: script quitado de Steam"); }
                        parado = true;
                        // (2.2.37) el plan B (reabrir los accesos por Steam al cerrarse un juego) QUITADO: el usuario no quiere que se
                        // abran solos. No volver a ponerlo
                        Thread.Sleep(2000);
                        continue;
                    }
                    parado = false;
                    uint[] ids = Ids();
                    bool bien = false;
                    if (ids.Length > 0 && PuertoVivo())
                    {
                        string est = Inyectar(ids, false);
                        bien = est != null && est.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0;
                        string clave = est == null ? "sin respuesta" : Resumen(est);
                        if (clave != ultimoEstado) { ultimoEstado = clave; Log.Write("Steam: orden vivo: " + (est ?? "sin respuesta de la interfaz de Steam")); }
                    }
                    else
                    {
                        string clave = ids.Length == 0 ? "sin ids" : "sin puerto";
                        if (clave != ultimoEstado)
                        {
                            ultimoEstado = clave;
                            Log.Write("Steam: orden vivo: " + (ids.Length == 0 ? "sin los accesos en el shortcuts.vdf" : "Steam no escucha en el " + Puerto + " (arrancado sin " + ArchivoCef + ": vale al reiniciar Steam)"));
                        }
                    }
                    if (bien) malDesde = DateTime.MinValue;
                    else if (malDesde == DateTime.MinValue) malDesde = DateTime.Now;   // (2.2.37: sin plan B)
                }
                catch (Exception ex) { Log.Error("Steam: orden vivo", ex); }
                Thread.Sleep(Activo ? 2500 : 10000);
            }
        }

        // el estado sin lo que cambia cada vez (toc), para no llenar el log
        static string Resumen(string est)
        {
            int i = est.IndexOf(",\"toc\":", StringComparison.Ordinal);
            if (i < 0) return est;
            int j = est.IndexOf(',', i + 1);
            return j < 0 ? est.Substring(0, i) : est.Substring(0, i) + est.Substring(j);
        }

        static uint[] Ids()
        {
            SteamAcceso.Estado s = SteamAcceso.Mira();
            List<uint> r = new List<uint>();
            if (s.IdReposo != 0) r.Add(s.IdReposo);   // (el de mas a la izquierda)
            if (s.IdCe != 0) r.Add(s.IdCe);
            return r.ToArray();
        }

        static bool otrasLimpias;   // (los restos de la 2.2.34 en las demas ventanas, quitados una vez)

        static string Inyectar(uint[] ids, bool parar)
        {
            List<string> ps;
            string shared;
            try { ps = Paginas(out shared); } catch { paginaBuena = null; return null; }
            if (parar || !otrasLimpias)
            {
                string alto = Llamada(new uint[0], true);
                foreach (string p in ps) if (p != shared) try { Evaluar(p, alto, 1500); } catch { }
                otrasLimpias = true;
            }
            if (shared == null) { paginaBuena = null; return null; }
            try
            {
                string r = Evaluar(shared, Llamada(ids, parar), 4000);
                paginaBuena = r != null ? shared : null;
                return r;
            }
            catch { paginaBuena = null; return null; }
        }

        // ------------------------------------------------------------------ prueba: --test-steam-orden[=<informe>[;parar]]
        // Mete el script en Steam (sin mirar steam_orden_vivo) cada segundo durante 6 s y apunta los estados en el informe
        public static int Prueba(string arg)
        {
            string informe = arg, modo = "";
            if (arg != null && arg.IndexOf(';') >= 0) { informe = arg.Substring(0, arg.IndexOf(';')); modo = arg.Substring(arg.IndexOf(';') + 1); }
            if (string.IsNullOrEmpty(informe)) informe = Path.Combine(Path.GetTempPath(), "ce_steam_orden.txt");
            StringBuilder sb = new StringBuilder();
            try
            {
                uint[] ids = Ids();
                sb.AppendLine("ids: " + string.Join(",", Array.ConvertAll(ids, x => x.ToString())));
                sb.AppendLine("puerto vivo: " + PuertoVivo());
                if (modo == "parar") { Inyectar(ids, true); sb.AppendLine("parado"); }
                else
                    for (int i = 0; i < 6; i++)
                    {
                        sb.AppendLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + (Inyectar(ids, false) ?? "(sin respuesta)"));
                        Thread.Sleep(1000);
                    }
            }
            catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
            File.WriteAllText(informe, sb.ToString());
            return 0;
        }

        // ------------------------------------------------------------------ plan B: reabrirlas al cerrarse un juego
        static string MarcaReabrir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\steam_reabrir.txt"); }
        }

        static DateTime planBHasta = DateTime.MinValue;   // (las aperturas del propio plan B no cuentan como juego cerrado)

        // ids null = se leen solo si hace falta (2.2.36: llamado cada 2 s sin el orden vivo)
        static void PlanB(uint[] ids, bool toca)
        {
            uint juego = SteamBp.SteamJuegoEnMarcha();
            uint antes = juegoAntes;
            juegoAntes = juego;
            if (antes == 0 || juego != 0 || antes == juego || !toca || DateTime.Now < planBHasta) return;
            if (ids == null) ids = Ids();
            if (ids.Length == 0) return;
            // (2.2.36) cerrada la app abierta desde Steam (ConsoleEnhancer): queda la primera; se reabre solo Modo reposo, que va delante.
            // Cerrado Modo reposo: ya esta el primero
            uint[] abrir = ids;
            if (antes == ids[0]) return;
            if (Array.IndexOf(ids, antes) >= 0) abrir = new uint[] { ids[0] };
            if (SteamBp.AppAbierta()) return;
            Log.Write("Steam: orden (plan B): juego cerrado (" + antes + "): se reabre" + (abrir.Length == 1 ? " " + (ids.Length == 1 ? "ConsoleEnhancer" : "Modo reposo") : "n los accesos") + " para que vuelva" + (abrir.Length == 1 ? "" : "n") + " a la izquierda");
            Thread.Sleep(2500);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MarcaReabrir));
                File.WriteAllText(MarcaReabrir, abrir.Length + "|" + DateTime.UtcNow.AddSeconds(20).Ticks);
                ids = abrir;
                for (int i = ids.Length - 1; i >= 0; i--)   // (el primero de la lista, el ultimo en abrirse: el de mas a la izquierda)
                {
                    ulong gid = ((ulong)ids[i] << 32) | 0x02000000UL;
                    Process.Start(new ProcessStartInfo("steam://rungameid/" + gid) { UseShellExecute = true });
                    Thread.Sleep(4000);
                }
            }
            catch (Exception ex) { Log.Error("Steam: orden plan B", ex); }
            try { File.Delete(MarcaReabrir); } catch { }
            planBHasta = DateTime.Now.AddSeconds(10);
            juegoAntes = SteamBp.SteamJuegoEnMarcha();
            SteamBp.VolverABigPicture("Steam: orden plan B: Big Picture delante");
        }

        // Main, lo primero: abierta por Steam para el plan B -> se cierra ya (sin log ni ventanas). Doble seguro: Steam la abrio (sus
        // variables) y la marca existe, no ha caducado y le quedan usos
        public static bool EsReapertura()
        {
            try
            {
                if (!SteamBp.DesdeSteam) return false;
                string f = MarcaReabrir;
                if (!File.Exists(f)) return false;
                string[] p = File.ReadAllText(f).Trim().Split('|');
                int n; long t;
                if (p.Length != 2 || !int.TryParse(p[0], out n) || !long.TryParse(p[1], out t)) return false;
                if (n <= 0 || DateTime.UtcNow.Ticks > t) return false;
                if (n == 1) File.Delete(f); else File.WriteAllText(f, (n - 1) + "|" + t);
                return true;
            }
            catch { return false; }
        }
    }
}
