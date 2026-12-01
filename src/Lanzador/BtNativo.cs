// BtNativo.cs - 26-11-2026 (1.3.11, agente B). C# 5
//
// El gestor Bluetooth de la app, entero dentro de ella (antes se abrian los paneles de Windows):
//  - Buscar en tiempo real con Windows.Devices.Enumeration.DeviceWatcher (Bluetooth clasico y LE).
//  - Emparejar con DeviceInformationCustomPairing: el PIN (escribirlo, enseñarlo o confirmarlo) se pide DENTRO de la app. Olvidar: UnpairAsync.
//  - Conectar / desconectar: Windows no lo ofrece en WinRT. Clasico: activar sus servicios (bthprops.cpl, la API; no abre ningun panel) y
//    IOCTL_BTH_DISCONNECT_DEVICE para cortar. LE: una GattSession mantenida. El estado que se enseña es el que dice Windows, no el pedido.
//  - Salida de sonido: Windows.Media.Devices (que salidas hay y cual es cada auricular, por su ContainerId) e IPolicyConfig para ponerla de
//    serie (la interfaz COM del panel de sonido; sin documentar, estable desde Windows 7). El motor suena por la salida de serie.
// Compilar: /r de Windows.Foundation / Windows.Devices / Windows.Media.winmd (C:\Windows\System32\WinMetadata), System.Runtime.dll y
// System.Runtime.InteropServices.WindowsRuntime.dll (build.bat). Sin System.Runtime.WindowsRuntime (pide el Windows.winmd del SDK).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ConsoleEnhancer.Deteccion;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Media.Devices;

namespace ConsoleEnhancer
{
    enum BtTipo { Audio, Mando, Teclado, Raton, Telefono, Ordenador, Reloj, Otro }

    sealed class BtDisp
    {
        public string Id = "", Nombre = "", Direccion = "";
        public bool Le, Emparejado, Conectado, PuedeEmparejar = true;
        public Guid Contenedor;
        public BtTipo Tipo = BtTipo.Otro;
        public string Haciendo;     // "emparejando" / "conectando" / "desconectando" / "olvidando" (null = nada)
        public int Senal = int.MinValue;   // (1.3.13) la intensidad de la señal en dBm (System.Devices.Aep.SignalStrength); MinValue = no se sabe
        public BtDisp Copia() { return (BtDisp)MemberwiseClone(); }
    }

    sealed class BtSalida { public string Id = "", Nombre = ""; public Guid Contenedor; public bool DeSerie; }

    enum BtPinClase { Escribir, Enseñar, Confirmar }
    sealed class BtPin { public BtPinClase Clase; public string Dispositivo = "", Codigo = ""; }

    // ============================================================== lo puro (lo prueba PruebaConexiones sin Bluetooth)
    static class BtModelo
    {
        public const int MaxFilas = 14;
        public const int SegundosBusqueda = 30;   // (lo que dura una busqueda; la barra de la tarjeta de estado)

        // (1.3.13) Las rayas de cobertura (0-4) de una señal en dBm; -1 = no se sabe
        public static int Barras(int dbm)
        {
            if (dbm == int.MinValue || dbm >= 0) return -1;
            return dbm >= -55 ? 4 : dbm >= -67 ? 3 : dbm >= -78 ? 2 : dbm >= -90 ? 1 : 0;
        }

        // El icono de cada tipo (MenuEstilo.Icono)
        public static string Icono(BtTipo t)
        {
            switch (t)
            {
                case BtTipo.Audio: return "auriculares";
                case BtTipo.Mando: return "mando";
                case BtTipo.Teclado: return "teclado";
                case BtTipo.Raton: return "raton";
                case BtTipo.Telefono: return "movil";
                case BtTipo.Ordenador: return "ordenador";
                case BtTipo.Reloj: return "reloj";
                default: return "bluetooth";
            }
        }

        // categorias = System.Devices.Aep.Category; codMayor = clase de dispositivo clasico; apariencia = categoria de apariencia LE
        public static BtTipo Tipo(string[] categorias, int codMayor, int codMenor, int apariencia)
        {
            string c = categorias != null ? string.Join(" ", categorias).ToLowerInvariant() : "";
            if (c.Contains("gaming") || c.Contains("gamepad") || c.Contains("joystick")) return BtTipo.Mando;
            if (c.Contains("keyboard")) return BtTipo.Teclado;
            if (c.Contains("mouse")) return BtTipo.Raton;
            if (c.Contains("audio") || c.Contains("headset") || c.Contains("headphone") || c.Contains("speaker")) return BtTipo.Audio;
            if (c.Contains("phone")) return BtTipo.Telefono;
            if (c.Contains("computer")) return BtTipo.Ordenador;
            if (codMayor == 4) return BtTipo.Audio;
            if (codMayor == 5)   // periferico: bits 4-5 del menor teclado / puntero; bits 0-3: 1 joystick, 2 gamepad
            {
                if ((codMenor & 0x0F) == 1 || (codMenor & 0x0F) == 2) return BtTipo.Mando;
                if ((codMenor & 0x10) != 0) return BtTipo.Teclado;
                if ((codMenor & 0x20) != 0) return BtTipo.Raton;
            }
            if (codMayor == 2) return BtTipo.Telefono;
            if (codMayor == 1) return BtTipo.Ordenador;
            if (apariencia == 15) return BtTipo.Mando;                       // HID: su subtipo no llega aqui
            if (apariencia == 33 || apariencia == 37) return BtTipo.Audio;   // altavoz / dispositivo de audio ponible
            if (apariencia == 1) return BtTipo.Telefono;
            if (apariencia == 2) return BtTipo.Ordenador;
            if (apariencia == 3) return BtTipo.Reloj;
            return BtTipo.Otro;
        }

        public static string TipoTexto(BtTipo t)
        {
            switch (t)
            {
                case BtTipo.Audio: return Tx.T("Auriculares / altavoz", "Headphones / speaker");
                case BtTipo.Mando: return Tx.T("Mando", "Controller");
                case BtTipo.Teclado: return Tx.T("Teclado", "Keyboard");
                case BtTipo.Raton: return Tx.T("Ratón", "Mouse");
                case BtTipo.Telefono: return Tx.T("Teléfono", "Phone");
                case BtTipo.Ordenador: return Tx.T("Ordenador", "Computer");
                case BtTipo.Reloj: return Tx.T("Reloj", "Watch");
                default: return Tx.T("Dispositivo", "Device");
            }
        }

        public static string Estado(BtDisp d)
        {
            if (d.Haciendo == "emparejando") return Tx.T("Emparejando…", "Pairing…");
            if (d.Haciendo == "conectando") return Tx.T("Conectando…", "Connecting…");
            if (d.Haciendo == "desconectando") return Tx.T("Desconectando…", "Disconnecting…");
            if (d.Haciendo == "olvidando") return Tx.T("Olvidando…", "Forgetting…");
            if (d.Conectado) return Tx.T("Conectado", "Connected");
            if (d.Emparejado) return Tx.T("Emparejado", "Paired");
            return Tx.T("Disponible", "Available");
        }

        // Las pastillas de la fila de un dispositivo
        public static List<string> Acciones(BtDisp d)
        {
            List<string> l = new List<string>();
            if (d.Haciendo != null) { l.Add("espera"); return l; }
            if (!d.Emparejado) { l.Add("emparejar"); return l; }
            l.Add(d.Conectado ? "desconectar" : "conectar");
            l.Add("olvidar");
            return l;
        }

        public static string AccionTexto(string a)
        {
            switch (a)
            {
                case "emparejar": return Tx.T("Emparejar", "Pair");
                case "conectar": return Tx.T("Conectar", "Connect");
                case "desconectar": return Tx.T("Desconectar", "Disconnect");
                case "olvidar": return Tx.T("Olvidar", "Forget");
                default: return "…";
            }
        }

        // La lista que se enseña: sin nombres vacios sin emparejar, el mismo aparato clasico + LE una vez, primero los conectados y emparejados
        public static List<BtDisp> Lista(IEnumerable<BtDisp> todos)
        {
            Dictionary<string, BtDisp> por = new Dictionary<string, BtDisp>();
            foreach (BtDisp d in todos)
            {
                if (string.IsNullOrEmpty(d.Nombre) && !d.Emparejado) continue;
                string k = d.Direccion.Length > 0 ? d.Direccion.ToUpperInvariant() : d.Id;
                BtDisp otro;
                if (!por.TryGetValue(k, out otro) || Peso(d) > Peso(otro)) por[k] = d;
            }
            List<BtDisp> l = new List<BtDisp>(por.Values);
            l.Sort(delegate (BtDisp a, BtDisp b)
            {
                int r = Peso(b) - Peso(a);
                return r != 0 ? r : string.Compare(a.Nombre, b.Nombre, StringComparison.CurrentCultureIgnoreCase);
            });
            if (l.Count > MaxFilas) l.RemoveRange(MaxFilas, l.Count - MaxFilas);
            return l;
        }
        static int Peso(BtDisp d)
        {
            return (d.Haciendo != null ? 64 : 0) + (d.Conectado ? 32 : 0) + (d.Emparejado ? 16 : 0) + (d.Tipo == BtTipo.Mando || d.Tipo == BtTipo.Audio ? 4 : 0) + (d.Le ? 0 : 1);
        }

        // El id que quiere IPolicyConfig ("{0.0.0.00000000}.{guid}") dentro del id WinRT de una salida
        public static string IdSalida(string idWinRt)
        {
            Match m = Regex.Match(idWinRt ?? "", @"\{0\.0\.0\.00000000\}\.\{[0-9a-fA-F\-]{36}\}");
            return m.Success ? m.Value.ToLowerInvariant() : "";
        }

        public static ulong Direccion(string s)
        {
            ulong v;
            return ulong.TryParse((s ?? "").Replace(":", ""), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v) ? v : 0;
        }
    }

    // Lo que el menu necesita (el de verdad, BtWindows; las pruebas y las capturas del menu, uno de mentira)
    interface IBtFuente
    {
        bool HayRadio { get; }
        bool Buscando { get; }
        int Segundos { get; }                         // (1.3.13) buscando: los segundos que lleva; parada: los que faltan para poder volver a buscar (0 = ya)
        List<BtDisp> Lista();
        List<BtSalida> Salidas();
        BtPin Pin { get; }
        string Mensaje { get; }
        bool MensajeMal { get; }
        void Lee();                                   // los emparejados, sin buscar
        void Busca(bool si);
        void Empareja(string id);
        void ResponderPin(bool aceptar, string pin);
        void Conecta(string id, bool si);
        void Olvida(string id);
        void PonSalida(string idSalida);              // "" = la de antes
        bool SalidaCambiada { get; }
    }

    static class BtGestor
    {
        static IBtFuente fuente;
        public static IBtFuente Fuente
        {
            get { if (fuente == null) fuente = new BtWindows(); return fuente; }
            set { fuente = value; }
        }
        public static bool Buscando { get { IBtFuente f = fuente; return f != null && f.Buscando; } }   // (sin crear la fuente)
        public static string Firma
        {
            get
            {
                IBtFuente f = fuente;
                if (f == null) return "";
                StringBuilder sb = new StringBuilder(f.Buscando ? "b|" : "|").Append(f.Mensaje).Append('|').Append(f.Segundos);
                // (1.3.13) buscando, el radar de la tarjeta de estado se mueve: un paso cada 0,2 s
                if (f.Buscando) sb.Append('~').Append(DateTime.UtcNow.Ticks / 2000000);
                BtPin p = f.Pin;
                if (p != null) sb.Append(p.Clase).Append(p.Codigo);
                foreach (BtDisp d in f.Lista()) sb.Append('|').Append(d.Id).Append(BtModelo.Estado(d)).Append(BtModelo.Barras(d.Senal));
                return sb.ToString();
            }
        }
    }

    // ============================================================== Windows de verdad
    sealed class BtWindows : IBtFuente
    {
        const string Clasico = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", Le = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";
        const string Selector = "(System.Devices.Aep.ProtocolId:=\"" + Clasico + "\" OR System.Devices.Aep.ProtocolId:=\"" + Le + "\")";
        // (1.3.13, "que encuentre lo que hay") Al buscar, IssueInquiry: sin el, Windows solo da lo que ya tenia visto (los clasicos en modo de
        // emparejamiento no salian o tardaban); es la misma consulta que BluetoothDevice.GetDeviceSelectorFromPairingState(false)
        const string SelectorBusca = "(" + Selector + ") AND (System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True OR " +
            "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False OR System.Devices.Aep.Bluetooth.IssueInquiry:=System.StructuredQueryType.Boolean#True)";
        // (1.3.11) Los adaptadores USB baratos (CSR 0A12:0001) se cuelgan si se les encadenan busquedas o se les pide emparejar mientras buscan
        // (visto el 26-11: dos busquedas seguidas y a los 19 s Windows descargo el controlador, evento BTHUSB 17): busqueda corta, una pausa
        // entre busquedas y nunca buscar con una accion en marcha
        const int SegundosBuscando = BtModelo.SegundosBusqueda, SegundosEntreBusquedas = 15;
        DateTime paradaAt = DateTime.MinValue;
        static readonly string[] Props = { "System.Devices.Aep.DeviceAddress", "System.Devices.Aep.IsConnected", "System.Devices.Aep.IsPaired", "System.Devices.Aep.Category",
            "System.Devices.Aep.ContainerId", "System.Devices.Aep.Bluetooth.Cod.Major", "System.Devices.Aep.Bluetooth.Cod.Minor", "System.Devices.Aep.ProtocolId",
            "System.Devices.Aep.Bluetooth.Le.Appearance.Category", "System.Devices.Aep.SignalStrength" };
        DateTime buscaAt = DateTime.MinValue;

        readonly object sync = new object();
        readonly Dictionary<string, DeviceInformation> infos = new Dictionary<string, DeviceInformation>();
        readonly Dictionary<string, string> haciendo = new Dictionary<string, string>();
        readonly Dictionary<string, IDisposable[]> sesionesLe = new Dictionary<string, IDisposable[]>();
        DeviceWatcher watcher;
        Timer tope;
        bool leyendo, hayRadio = true, radioMirado;
        DateTime radioAt = DateTime.MinValue;
        List<BtSalida> salidas = new List<BtSalida>();
        DateTime salidasAt = DateTime.MinValue, mensajeAt = DateTime.MinValue;
        string mensaje = "";
        bool mensajeMal, mirandoSalidas;
        BtPin pin;
        DevicePairingRequestedEventArgs pinArgs;
        Deferral pinDeferral;

        // espera una operacion WinRT desde un hilo de fondo
        static T Espera<T>(IAsyncOperation<T> op, int ms)
        {
            using (ManualResetEvent e = new ManualResetEvent(false))
            {
                op.Completed = delegate { try { e.Set(); } catch (ObjectDisposedException) { } };
                if (!e.WaitOne(ms)) { op.Cancel(); throw new TimeoutException(Tx.T("Windows no contestó a tiempo", "Windows did not answer in time")); }
                return op.GetResults();
            }
        }

        void Dice(string t, bool mal) { lock (sync) { mensaje = t; mensajeMal = mal; mensajeAt = DateTime.Now; } Log.Write("Bluetooth: " + (mal ? "fallo: " : "") + t); }
        public string Mensaje { get { lock (sync) return (DateTime.Now - mensajeAt).TotalSeconds < 60 ? mensaje : ""; } }
        public bool MensajeMal { get { lock (sync) return mensajeMal; } }
        public BtPin Pin { get { lock (sync) return pin; } }

        public bool HayRadio
        {
            get
            {
                bool ahora;
                lock (sync)
                {
                    // (1.3.11) se vuelve a mirar cada 15 s: un adaptador que se cuelga o se desenchufa deja de darse por bueno
                    ahora = !radioMirado || hayRadio;
                    if ((DateTime.UtcNow - radioAt).TotalSeconds < 15) return ahora;
                    radioAt = DateTime.UtcNow;
                }
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { BluetoothAdapter a = Espera(BluetoothAdapter.GetDefaultAsync(), 5000); lock (sync) { hayRadio = a != null; radioMirado = true; } }
                    catch (Exception ex) { Log.Error("Bluetooth: buscando el adaptador", ex); }
                });
                return ahora;
            }
        }

        // ---------------------------------------------------------------- la lista
        static bool Bool(DeviceInformation d, string k) { object o; return d.Properties.TryGetValue(k, out o) && o is bool && (bool)o; }
        static int Num(DeviceInformation d, string k) { object o; return d.Properties.TryGetValue(k, out o) && o != null ? Convert.ToInt32(o, CultureInfo.InvariantCulture) : -1; }

        BtDisp De(DeviceInformation i)
        {
            BtDisp d = new BtDisp { Id = i.Id, Nombre = i.Name ?? "" };
            object o;
            if (i.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out o) && o is string) d.Direccion = ((string)o).ToUpperInvariant();
            if (i.Properties.TryGetValue("System.Devices.Aep.ContainerId", out o) && o is Guid) d.Contenedor = (Guid)o;
            if (i.Properties.TryGetValue("System.Devices.Aep.ProtocolId", out o) && o is Guid) d.Le = ((Guid)o).ToString("B") == Le;
            string[] cat = i.Properties.TryGetValue("System.Devices.Aep.Category", out o) ? o as string[] : null;
            d.Tipo = BtModelo.Tipo(cat, Num(i, "System.Devices.Aep.Bluetooth.Cod.Major"), Num(i, "System.Devices.Aep.Bluetooth.Cod.Minor"), Num(i, "System.Devices.Aep.Bluetooth.Le.Appearance.Category"));
            d.Emparejado = Bool(i, "System.Devices.Aep.IsPaired") || i.Pairing.IsPaired;
            d.Conectado = Bool(i, "System.Devices.Aep.IsConnected");
            d.PuedeEmparejar = i.Pairing.CanPair;
            int s = Num(i, "System.Devices.Aep.SignalStrength");   // (1.3.13: dBm; -1 de Num = no esta)
            if (s < -1 && s > -127) d.Senal = s;
            return d;
        }

        public List<BtDisp> Lista()
        {
            List<BtDisp> l = new List<BtDisp>();
            lock (sync)
                foreach (DeviceInformation i in infos.Values)
                {
                    try
                    {
                        BtDisp d = De(i);
                        string h;
                        if (haciendo.TryGetValue(d.Id, out h)) d.Haciendo = h;
                        l.Add(d);
                    }
                    catch (Exception ex) { Log.Error("Bluetooth: leyendo un dispositivo", ex); }
                }
            return BtModelo.Lista(l);
        }

        public bool Buscando { get { lock (sync) return watcher != null; } }

        public int Segundos
        {
            get
            {
                lock (sync)
                {
                    if (watcher != null) return Math.Max(0, Math.Min(SegundosBuscando, (int)(DateTime.UtcNow - buscaAt).TotalSeconds));
                    return Math.Max(0, (int)Math.Ceiling(SegundosEntreBusquedas - (DateTime.UtcNow - paradaAt).TotalSeconds));
                }
            }
        }

        // Sin buscar: los emparejados de ahora. Con un vigilante unos segundos (FindAllAsync sobre estos extremos espera a que acabe toda la
        // enumeracion y no contesta a tiempo: medido en este PC, mas de 10 s; los emparejados llegan por el vigilante en el primer segundo)
        public void Lee()
        {
            lock (sync) { if (leyendo) return; leyendo = true; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    DeviceWatcher w = DeviceInformation.CreateWatcher("(" + Selector + ") AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True", Props, DeviceInformationKind.AssociationEndpoint);
                    using (ManualResetEvent fin = new ManualResetEvent(false))
                    {
                        w.Added += new TypedEventHandler<DeviceWatcher, DeviceInformation>(delegate (DeviceWatcher s, DeviceInformation i) { lock (sync) infos[i.Id] = i; });
                        w.Updated += new TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>(delegate (DeviceWatcher s, DeviceInformationUpdate u)
                        {
                            lock (sync) { DeviceInformation i; if (infos.TryGetValue(u.Id, out i)) i.Update(u); }
                        });
                        w.EnumerationCompleted += new TypedEventHandler<DeviceWatcher, object>(delegate { try { fin.Set(); } catch (ObjectDisposedException) { } });
                        w.Start();
                        fin.WaitOne(4000);
                        if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted) w.Stop();
                    }
                }
                catch (Exception ex) { Log.Error("Bluetooth: leyendo los emparejados", ex); Dice(ex.Message, true); }
                finally { lock (sync) leyendo = false; }
            });
        }

        public void Busca(bool si)
        {
            try
            {
                string espera = null;
                lock (sync)
                {
                    if (!si) { Para(); return; }
                    if (watcher != null) return;
                    int faltan = (int)Math.Ceiling(SegundosEntreBusquedas - (DateTime.UtcNow - paradaAt).TotalSeconds);
                    if (haciendo.Count > 0) espera = Tx.T("Espera a que acabe lo que hay en marcha antes de buscar", "Wait for the current action to finish before searching");
                    else if (faltan > 0) espera = Tx.T("El adaptador descansa un momento entre búsquedas: podrás buscar en " + faltan + " s", "The adapter rests briefly between searches: you can search in " + faltan + " s");
                }
                if (espera != null) { Dice(espera, false); return; }
                lock (sync)
                {
                    if (watcher != null) return;
                    List<string> fuera = new List<string>();
                    foreach (KeyValuePair<string, DeviceInformation> kv in infos) if (!kv.Value.Pairing.IsPaired) fuera.Add(kv.Key);
                    foreach (string k in fuera) infos.Remove(k);   // (lo de la busqueda anterior que ya no este)
                    DeviceWatcher w = DeviceInformation.CreateWatcher(SelectorBusca, Props, DeviceInformationKind.AssociationEndpoint);
                    w.Added += new TypedEventHandler<DeviceWatcher, DeviceInformation>(delegate (DeviceWatcher s, DeviceInformation i) { lock (sync) infos[i.Id] = i; });
                    w.Updated += new TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>(delegate (DeviceWatcher s, DeviceInformationUpdate u)
                    {
                        lock (sync) { DeviceInformation i; if (infos.TryGetValue(u.Id, out i)) i.Update(u); }
                    });
                    w.Removed += new TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>(delegate (DeviceWatcher s, DeviceInformationUpdate u)
                    {
                        lock (sync) { DeviceInformation i; if (infos.TryGetValue(u.Id, out i) && !i.Pairing.IsPaired && !haciendo.ContainsKey(u.Id)) infos.Remove(u.Id); }
                    });
                    w.Start();
                    watcher = w; buscaAt = DateTime.UtcNow;
                    if (tope == null) tope = new Timer(delegate { lock (sync) Para(); }, null, Timeout.Infinite, Timeout.Infinite);
                    tope.Change(SegundosBuscando * 1000, Timeout.Infinite);
                }
                Dice(Tx.T("Pon el dispositivo en modo de emparejamiento (normalmente, mantén pulsado su botón de emparejar hasta que parpadee)",
                          "Put the device in pairing mode (usually, hold its pairing button until it blinks)"), false);
            }
            catch (Exception ex) { Log.Error("Bluetooth: buscando", ex); Dice(Tx.T("No se pudo buscar (¿Bluetooth apagado?): ", "Could not search (Bluetooth off?): ") + ex.Message, true); }
        }

        void Para()   // (con sync)
        {
            DeviceWatcher w = watcher;
            watcher = null;
            if (w == null) return;
            paradaAt = DateTime.UtcNow;
            try { if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted) w.Stop(); }
            catch (Exception ex) { Log.Error("Bluetooth: parando la busqueda", ex); }
        }

        // Una accion sobre un dispositivo en su hilo (una a la vez por dispositivo)
        void Hace(string id, string que, Func<DeviceInformation, string> accion)
        {
            DeviceInformation i;
            // (1.3.11) una accion a la vez en todo el adaptador, y con la busqueda parada
            lock (sync) { if (haciendo.Count > 0 || !infos.TryGetValue(id, out i)) return; haciendo[id] = que; Para(); }
            Thread t = new Thread(delegate ()
            {
                try
                {
                    string err = accion(i);
                    // la ficha al dia (emparejado / conectado)
                    try { DeviceInformation n = Espera(DeviceInformation.CreateFromIdAsync(id, Props, DeviceInformationKind.AssociationEndpoint), 5000); if (n != null) lock (sync) infos[id] = n; }
                    catch (Exception) { }
                    if (err != null) Dice((que == "emparejando" ? Tx.T("No se pudo emparejar «", "Could not pair \"") + i.Name + Tx.T("»: ", "\": ") : i.Name + ": ") + err, true);
                }
                catch (Exception ex) { Log.Error("Bluetooth: " + que, ex); Dice(i.Name + ": " + ex.Message, true); }
                finally { lock (sync) haciendo.Remove(id); }
            }) { IsBackground = true, Name = "Bluetooth: " + que };
            t.Start();
        }

        // ---------------------------------------------------------------- emparejar / olvidar
        public void Empareja(string id)
        {
            Hace(id, "emparejando", delegate (DeviceInformation i)
            {
                if (!i.Pairing.CanPair) return Tx.T("no está en modo de emparejamiento. Mantén pulsado su botón de emparejar hasta que parpadee y vuelve a pulsar Emparejar", "it is not in pairing mode. Hold its pairing button until it blinks and press Pair again");
                DeviceInformationCustomPairing c = i.Pairing.Custom;
                TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs> h =
                    new TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs>(delegate (DeviceInformationCustomPairing s, DevicePairingRequestedEventArgs a) { Pide(i.Name, a); });
                c.PairingRequested += h;
                try
                {
                    DevicePairingResult r = Espera(c.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ProvidePin | DevicePairingKinds.ConfirmPinMatch), 90000);
                    if (r.Status == DevicePairingResultStatus.Paired || r.Status == DevicePairingResultStatus.AlreadyPaired) { Dice(Tx.T("Emparejado: ", "Paired: ") + i.Name, false); return null; }
                    return Motivo(r.Status.ToString());
                }
                finally { c.PairingRequested -= h; CierraPin(); }
            });
        }

        public static string Motivo(string estado)
        {
            switch (estado)
            {
                // (1.3.13) el motivo y que hacer
                case "NotReadyToPair": return Tx.T("no está listo para emparejar. Ponlo en modo de emparejamiento y vuelve a pulsar Emparejar", "not ready to pair. Put it in pairing mode and press Pair again");
                case "ConnectionRejected": return Tx.T("ha rechazado la conexión. Apágalo y enciéndelo, ponlo en modo de emparejamiento y vuelve a probar", "it rejected the connection. Turn it off and on, put it in pairing mode and try again");
                case "AuthenticationTimeout": return Tx.T("se acabó el tiempo. Ponlo otra vez en modo de emparejamiento y vuelve a pulsar Emparejar", "pairing timed out. Put it in pairing mode again and press Pair again");
                case "AuthenticationFailure": return Tx.T("el código no coincide o lo ha rechazado. Vuelve a probar con cuidado con el código", "wrong code or pairing rejected. Try again, checking the code");
                case "PairingCanceled": case "RejectedByHandler": return Tx.T("emparejamiento cancelado", "pairing cancelled");
                case "OperationAlreadyInProgress": return Tx.T("ya hay otro emparejamiento en marcha. Espera unos segundos", "another pairing is in progress. Wait a few seconds");
                case "TooManyConnections": return Tx.T("hay demasiados dispositivos conectados. Desconecta alguno y vuelve a probar", "too many devices connected. Disconnect one and try again");
                default: return Tx.T("Windows no pudo emparejarlo (", "Windows could not pair it (") + estado + Tx.T("). Vuelve a ponerlo en modo de emparejamiento y prueba otra vez", "). Put it in pairing mode again and retry");
            }
        }

        // Windows pide algo para emparejar: la confirmacion simple se acepta (el usuario ya pulso «Emparejar»); lo del PIN va al menu
        void Pide(string nombre, DevicePairingRequestedEventArgs a)
        {
            try
            {
                if (a.PairingKind == DevicePairingKinds.ConfirmOnly) { a.Accept(); return; }
                if (a.PairingKind == DevicePairingKinds.DisplayPin)
                {
                    lock (sync) pin = new BtPin { Clase = BtPinClase.Enseñar, Dispositivo = nombre, Codigo = a.Pin };
                    a.Accept();
                    return;
                }
                Deferral d = a.GetDeferral();
                lock (sync)
                {
                    pinArgs = a; pinDeferral = d;
                    pin = new BtPin { Clase = a.PairingKind == DevicePairingKinds.ProvidePin ? BtPinClase.Escribir : BtPinClase.Confirmar, Dispositivo = nombre,
                                      Codigo = a.PairingKind == DevicePairingKinds.ConfirmPinMatch ? a.Pin : "" };
                }
            }
            catch (Exception ex) { Log.Error("Bluetooth: la peticion de emparejamiento", ex); }
        }

        public void ResponderPin(bool aceptar, string codigo)
        {
            DevicePairingRequestedEventArgs a; Deferral d; BtPin p;
            lock (sync) { a = pinArgs; d = pinDeferral; p = pin; pinArgs = null; pinDeferral = null; pin = null; }
            if (a == null || d == null) return;
            try
            {
                if (aceptar) { if (p != null && p.Clase == BtPinClase.Escribir) a.Accept(codigo ?? ""); else a.Accept(); }
            }
            catch (Exception ex) { Log.Error("Bluetooth: respondiendo al emparejamiento", ex); }
            finally { try { d.Complete(); } catch (Exception) { } }
        }

        void CierraPin() { ResponderPin(false, null); lock (sync) pin = null; }

        public void Olvida(string id)
        {
            Hace(id, "olvidando", delegate (DeviceInformation i)
            {
                SueltaLe(id);
                DeviceUnpairingResult r = Espera(i.Pairing.UnpairAsync(), 20000);
                if (r.Status != DeviceUnpairingResultStatus.Unpaired && r.Status != DeviceUnpairingResultStatus.AlreadyUnpaired) return Tx.T("Windows no lo quitó (", "Windows did not remove it (") + r.Status + ")";
                Dice(Tx.T("Olvidado: ", "Forgotten: ") + i.Name, false);
                return null;
            });
        }

        // ---------------------------------------------------------------- conectar / desconectar
        public void Conecta(string id, bool si)
        {
            Hace(id, si ? "conectando" : "desconectando", delegate (DeviceInformation i)
            {
                BtDisp d = De(i);
                string err = d.Le ? ConectaLe(d, si) : ConectaClasico(d, si);
                if (err != null) return err;
                // lo que diga Windows en los 10 s siguientes
                DateTime fin = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < fin)
                {
                    DeviceInformation n = Espera(DeviceInformation.CreateFromIdAsync(id, Props, DeviceInformationKind.AssociationEndpoint), 5000);
                    if (n != null && Bool(n, "System.Devices.Aep.IsConnected") == si) { Dice((si ? Tx.T("Conectado: ", "Connected: ") : Tx.T("Desconectado: ", "Disconnected: ")) + i.Name, false); return null; }
                    Thread.Sleep(500);
                }
                if (!si) return Tx.T("Windows aún lo da por conectado", "Windows still reports it as connected");
                return d.Tipo == BtTipo.Mando ? Tx.T("pedido; enciende el mando (PS / Xbox / HOME) para que conecte", "requested; turn the controller on (PS / Xbox / HOME) so it connects")
                                              : Tx.T("pedido, pero no se ha conectado: ¿encendido y cerca?", "requested, but it did not connect: is it on and nearby?");
            });
        }

        string ConectaLe(BtDisp d, bool si)
        {
            if (!si)
            {
                if (!SueltaLe(d.Id)) return Tx.T("lo mantiene conectado Windows u otro programa; para cortarlo, olvídalo o apágalo", "Windows or another program keeps it connected; forget it or turn it off to cut it");
                return null;
            }
            BluetoothLEDevice dev = Espera(BluetoothLEDevice.FromIdAsync(d.Id), 10000);
            if (dev == null) return Tx.T("Windows no lo abre", "Windows cannot open it");
            GattSession s = Espera(GattSession.FromDeviceIdAsync(dev.BluetoothDeviceId), 10000);
            if (s == null || !s.CanMaintainConnection) { if (s != null) s.Dispose(); dev.Dispose(); return Tx.T("este dispositivo LE no admite mantener la conexión desde la app", "this LE device does not let the app keep the connection"); }
            s.MaintainConnection = true;
            SueltaLe(d.Id);
            lock (sync) sesionesLe[d.Id] = new IDisposable[] { s, dev };
            return null;
        }

        bool SueltaLe(string id)
        {
            IDisposable[] l;
            lock (sync) { if (!sesionesLe.TryGetValue(id, out l)) return false; sesionesLe.Remove(id); }
            foreach (IDisposable x in l) { try { x.Dispose(); } catch (Exception) { } }
            return true;
        }

        [StructLayout(LayoutKind.Sequential)] struct FindRadio { public int Size; }
        [StructLayout(LayoutKind.Sequential)] struct Hora { public ushort A, M, D, S, H, Mi, Se, Ms; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Info
        {
            public int Size; public ulong Address; public uint Clase; public int Conectado, Recordado, Autenticado;
            public Hora Visto, Usado;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Nombre;
        }
        [DllImport("bthprops.cpl", SetLastError = true)] static extern IntPtr BluetoothFindFirstRadio(ref FindRadio p, out IntPtr radio);
        [DllImport("bthprops.cpl", SetLastError = true)] static extern bool BluetoothFindRadioClose(IntPtr h);
        [DllImport("bthprops.cpl", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint BluetoothGetDeviceInfo(IntPtr radio, ref Info i);
        [DllImport("bthprops.cpl", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint BluetoothSetServiceState(IntPtr radio, ref Info i, ref Guid servicio, uint flags);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint codigo, ref ulong entra, int nEntra, IntPtr sale, int nSale, out int devuelto, IntPtr o);
        const uint IoctlBthDisconnect = 0x0041000C;
        static readonly Guid A2dp = new Guid("0000110b-0000-1000-8000-00805f9b34fb"), ManosLibres = new Guid("0000111e-0000-1000-8000-00805f9b34fb"),
                             Auricular = new Guid("00001108-0000-1000-8000-00805f9b34fb"), Hid = new Guid("00001124-0000-1000-8000-00805f9b34fb");

        string ConectaClasico(BtDisp d, bool si)
        {
            ulong dir = BtModelo.Direccion(d.Direccion);
            if (dir == 0) return Tx.T("sin dirección Bluetooth", "no Bluetooth address");
            IntPtr radio;
            FindRadio p = new FindRadio { Size = Marshal.SizeOf(typeof(FindRadio)) };
            IntPtr busca = BluetoothFindFirstRadio(ref p, out radio);
            if (busca == IntPtr.Zero) return Tx.T("Bluetooth apagado o sin adaptador", "Bluetooth off or no adapter");
            BluetoothFindRadioClose(busca);
            try
            {
                if (!si)
                {
                    int n;
                    ulong a = dir;
                    return DeviceIoControl(radio, IoctlBthDisconnect, ref a, 8, IntPtr.Zero, 0, out n, IntPtr.Zero) ? null
                        : Tx.T("Windows no lo desconectó (error ", "Windows did not disconnect it (error ") + Marshal.GetLastWin32Error() + ")";
                }
                if (d.Tipo != BtTipo.Audio && d.Tipo != BtTipo.Mando && d.Tipo != BtTipo.Teclado && d.Tipo != BtTipo.Raton)
                    return Tx.T("este tipo de dispositivo conecta solo cuando se usa", "this kind of device only connects when used");
                Info i = new Info { Size = Marshal.SizeOf(typeof(Info)), Address = dir };
                BluetoothGetDeviceInfo(radio, ref i);
                Guid[] servicios = d.Tipo == BtTipo.Audio ? new[] { A2dp, ManosLibres, Auricular } : new[] { Hid };
                int ok = 0; uint ultimo = 0;
                foreach (Guid g0 in servicios)
                {
                    Guid g = g0;
                    BluetoothSetServiceState(radio, ref i, ref g, 0);   // quitar y poner el servicio es lo que hace conectar
                    uint r = BluetoothSetServiceState(radio, ref i, ref g, 1);
                    if (r == 0) ok++; else ultimo = r;
                }
                return ok > 0 ? null : Tx.T("Windows no activó sus servicios (código ", "Windows did not enable its services (code ") + ultimo + ")";
            }
            finally { CloseHandle(radio); }
        }

        // ---------------------------------------------------------------- salida de sonido
        public List<BtSalida> Salidas()
        {
            lock (sync)
            {
                if (!mirandoSalidas && (DateTime.Now - salidasAt).TotalSeconds >= 3)
                {
                    mirandoSalidas = true;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { List<BtSalida> l = LeeSalidas(); lock (sync) { salidas = l; salidasAt = DateTime.Now; } }
                        catch (Exception ex) { Log.Error("Bluetooth: las salidas de sonido", ex); lock (sync) salidasAt = DateTime.Now; }
                        finally { lock (sync) mirandoSalidas = false; }
                    });
                }
                return new List<BtSalida>(salidas);
            }
        }

        static List<BtSalida> LeeSalidas()
        {
            DeviceInformationCollection c = Espera(DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector(), new[] { "System.Devices.ContainerId" }), 5000);
            string serie = BtModelo.IdSalida(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
            List<BtSalida> l = new List<BtSalida>();
            foreach (DeviceInformation i in c)
            {
                object o;
                BtSalida s = new BtSalida { Id = BtModelo.IdSalida(i.Id), Nombre = i.Name };
                if (i.Properties.TryGetValue("System.Devices.ContainerId", out o) && o is Guid) s.Contenedor = (Guid)o;
                s.DeSerie = s.Id.Length > 0 && s.Id == serie;
                if (s.Id.Length > 0) l.Add(s);
            }
            return l;
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigCo { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
            [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
            [PreserveSig] int ResetDeviceFormat(IntPtr a);
            [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
            [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
            [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
            [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
            [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int rol);
            [PreserveSig] int SetEndpointVisibility(IntPtr a, int b);
        }

        KvArchivo kv;
        KvArchivo Kv { get { if (kv == null) kv = new KvArchivo(@"games\audio_bluetooth.txt"); return kv; } }
        public bool SalidaCambiada { get { return Kv.Get("previo", "").Length > 0; } }

        public void PonSalida(string id)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string antes = BtModelo.IdSalida(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
                    string quiero = string.IsNullOrEmpty(id) ? Kv.Get("previo", "") : id;
                    if (quiero.Length == 0) { Dice(Tx.T("El sonido no se había cambiado desde aquí", "The sound had not been changed from here"), false); return; }
                    if (quiero == antes) { Dice(Tx.T("Ya es la salida de sonido de Windows", "It is already Windows' sound output"), false); if (string.IsNullOrEmpty(id)) Kv.Set("previo", ""); return; }
                    IPolicyConfig pc = (IPolicyConfig)new PolicyConfigCo();
                    for (int rol = 0; rol < 3; rol++)
                    {
                        int hr = pc.SetDefaultEndpoint(quiero, rol);
                        if (hr != 0) { Dice(Tx.T("Windows no dejó cambiar la salida (0x", "Windows would not change the output (0x") + hr.ToString("X8", CultureInfo.InvariantCulture) + ")", true); return; }
                    }
                    if (string.IsNullOrEmpty(id)) Kv.Set("previo", "");
                    else if (Kv.Get("previo", "").Length == 0) Kv.Set("previo", antes);
                    lock (sync) salidasAt = DateTime.MinValue;
                    Dice(Tx.T("Salida de sonido cambiada (la capturadora suena por ella al reabrir la imagen)", "Sound output changed (the capture card uses it when the picture is reopened)"), false);
                }
                catch (Exception ex) { Log.Error("Bluetooth: cambiando la salida de sonido", ex); Dice(ex.Message, true); }
            });
        }
    }
}
