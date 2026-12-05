// MenuBluetooth.cs - 26-11-2026 (1.3.7; 1.3.11: gestor nativo; 2.1.0: sin la pestaña de conexion). C# 5
//
// La pestaña «Bluetooth» del menu de ajustes (la segunda, tras «Ajustes»; en el menu de la consola, la unica):
//  - el gestor Bluetooth DENTRO de la app (BtNativo.cs: buscar en tiempo real, emparejar con PIN en la app, conectar / desconectar / olvidar
//    de los que no son de sonido), «Auriculares» (MenuAuriculares.cs: los de sonido y la salida de sonido), «Mandos» (MenuMandos.cs), la
//    bateria de los mandos y si los botones del mando cambian ajustes jugando (atajos_mando).
//  - (2.1.1) Fuera la prueba de vibracion (la fila «Vibración»: «Identificar» de Mandos hace lo mismo con el mando elegido).
//  - (2.1.0) Fuera la pestaña de conexion (Remote Play de PS5 / Xbox, la Entrada Anticipada de la Switch 2, el encendido de la consola y el mapa
//    de mando unico): el mando va directo a la consola, con mucha menos latencia que pasando por el PC. Nada abre paneles ni la Configuracion
//    de Windows. Todo se hace AL INSTANTE (Orig = Sel: no cuenta como cambio).
// Sin probar con auriculares, mandos ni consolas de verdad.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Threading;
using ConsoleEnhancer.Deteccion;


namespace ConsoleEnhancer
{
    // ============================================================== las filas y el dibujo (TrayApp)
    partial class TrayApp
    {
        // la pastilla de cada fila de acciones (se recuerda entre modelos)
        static readonly Dictionary<string, int> conBotonSel = new Dictionary<string, int>();
        static bool conRehacer;
        static bool btLeido;
        // (1.3.13) lo de cada fila de dispositivo que pinta el menu (icono del tipo, punto de estado, cobertura): "btd:<id>" -> dispositivo
        static readonly Dictionary<string, BtDisp> btVistos = new Dictionary<string, BtDisp>();

        static readonly string[] BtIds = { "btmandos", "btauri", "btestado", "btbuscar", "btpin" };
        static readonly string[] ConIds = { "pantalla_inicio", "atajos_mando" };
        // btd:<dispositivo> = la fila de un dispositivo (2.1.1: los de sonido, en la pantalla «Auriculares»; sin las filas bts: de su salida)
        static bool ConEsMia(string id) { return Array.IndexOf(BtIds, id) >= 0 || Array.IndexOf(ConIds, id) >= 0 || id.StartsWith("btd:", StringComparison.Ordinal); }

        const int PagBt = 1;   // (2.1.0: era la 2, tras la de conexion)
        // (2.2.1, el usuario: el volumen no tiene por que ser Bluetooth) la pestaña «Sonido», detras de Bluetooth: sale en un juego y en el
        // menu de inicio de la consola (alli con Bluetooth). Lleva el volumen de la consola (MenuPestanas.cs, VolFila)
        const int PagSon = 2;

        // Una fila de pastillas de accion (se actua con A; izquierda / derecha eligen) en la pestaña dada
        static FilaAjuste ConBoton(string id, string nombre, int pag, string[] acc, string[] txt, string guia)
        {
            int sel; conBotonSel.TryGetValue(id, out sel);
            FilaAjuste f = new FilaAjuste { Id = id, Nombre = nombre, Guia = guia, Boton = true, Pagina = pag };
            List<string> v = new List<string>(acc), t = new List<string>(txt);
            string e = v[Math.Max(0, Math.Min(v.Count - 1, sel))];
            f.Poner(v, t, e, e);
            return f;
        }

        // Una fila de valores que se aplica al instante (Orig = Sel)
        static FilaAjuste ConLista(string id, string nombre, int pag, string[] val, string[] txt, string actual, string guia)
        {
            FilaAjuste f = new FilaAjuste { Id = id, Nombre = nombre, Guia = guia, Pagina = pag };
            f.Poner(new List<string>(val), new List<string>(txt), actual, actual);
            if (f.Sel >= f.Vals.Count || f.Vals.IndexOf(actual) < 0) { f.Sel = 0; f.Orig = 0; }
            return f;
        }

        static FilaAjuste ConSiNo(string id, string nombre, int pag, bool on, string guia)
        {
            return ConLista(id, nombre, pag, new[] { "1", "0" }, new[] { Tx.T("Sí", "On"), Tx.T("No", "Off") }, on ? "1" : "0", guia);
        }

        static string[] Num(params int[] n) { string[] s = new string[n.Length]; for (int i = 0; i < n.Length; i++) s[i] = n[i].ToString(CultureInfo.InvariantCulture); return s; }
        static string[] NumTxt(string sufijo, params int[] n) { string[] s = new string[n.Length]; for (int i = 0; i < n.Length; i++) s[i] = n[i].ToString(CultureInfo.InvariantCulture) + sufijo; return s; }
        static int Cerca(int v, int[] opciones) { int b = opciones[0]; foreach (int o in opciones) if (Math.Abs(o - v) < Math.Abs(b - v)) b = o; return b; }

        // (1.3.13, "añade opción de quitar la pantalla de inicio que sale ConsoleEnhancer en grande para que sea más limpio") En la pestaña
        // de Ajustes, sección «Aplicación»: se guarda al momento (ini pantalla_inicio; de serie, sí) y vale desde la proxima pantalla de carga
        static FilaAjuste AppFilaInicio()
        {
            return ConSiNo("pantalla_inicio", Tx.T("Pantalla de inicio con el logo", "Startup screen with the logo"), 0, SplashForm.ConLogo(),
                Tx.T("El logo y el nombre grande de ConsoleEnhancer al abrirse. «No»: fondo negro limpio con solo una barra fina.", "The big ConsoleEnhancer logo and name when it opens. \"Off\": clean black screen with just a thin bar."));
        }

        // ---------------- pestaña 2: Bluetooth ----------------
        List<FilaAjuste> BtFilas()
        {
            List<FilaAjuste> l = new List<FilaAjuste>();
            string a = Ps5NomA();

            // 1) (1.3.13: arriba del todo, "lo del bluetooth sobre todo la forma de buscar dispositivos") el gestor Bluetooth, dentro de la app
            // (BtNativo.cs): la tarjeta de estado (con el radar mientras busca), el boton de buscar y una fila por dispositivo, que aparecen y
            // se van solos mientras busca (el menu se repinta con BtGestor.Firma)
            IBtFuente bt = BtGestor.Fuente;
            if (!btLeido && !ps5PruebaOn) { btLeido = true; try { bt.Lee(); } catch (Exception ex) { Log.Error("Bluetooth: leyendo", ex); } }   // (los emparejados, una vez)
            FilaAjuste est = new FilaAjuste { Id = "btestado", Nombre = "Bluetooth", Activa = false, Pagina = PagBt };
            est.Poner(new List<string> { "-" }, new List<string> { "-" }, "-", "-");
            l.Add(est);
            int seg = bt.Segundos;
            // (2.1.1: «Sonido como antes» se ha ido a la pantalla «Auriculares»)
            List<string> bv = new List<string> { "buscar" }, bx = new List<string> { bt.Buscando ? Tx.T("Parar la búsqueda", "Stop searching") :
                seg > 0 ? Tx.T("Buscar (en " + seg + " s)", "Search (in " + seg + " s)") : Tx.T("Buscar dispositivos", "Search for devices") };
            l.Add(ConBoton("btbuscar", Tx.T("Añadir un dispositivo", "Add a device"), PagBt, bv.ToArray(), bx.ToArray(),
                Tx.T("1) Pon el mando o el teclado en modo de emparejamiento (suele ser mantener pulsado su botón de emparejar hasta que la luz parpadee). " +
                     "2) Pulsa " + a + " en «Buscar dispositivos»: durante " + BtModelo.SegundosBusqueda + " s van apareciendo solos aquí debajo, con su tipo y la cobertura. " +
                     "3) Baja hasta el tuyo y pulsa " + a + " en «Emparejar». Los auriculares y altavoces, en «Auriculares» (más abajo). Todo se hace aquí dentro, sin abrir la Configuración de Windows.",
                     "1) Put the controller or keyboard in pairing mode (usually hold its pairing button until the light blinks). " +
                     "2) Press " + a + " on \"Search for devices\": for " + BtModelo.SegundosBusqueda + " s they show up here below by themselves, with their type and signal. " +
                     "3) Go down to yours and press " + a + " on \"Pair\". Headphones and speakers: in \"Headphones\" (further down). Everything happens right here, without opening Windows Settings.")));
            BtPin pin = bt.Pin;
            if (pin != null) l.Add(BtFilaPin(pin));
            List<BtDisp> todos = bt.Lista();
            // (2.1.1) los de sonido van en su pantalla («Auriculares», MenuAuriculares.cs): aqui no salen, para no tener lo mismo en dos sitios
            List<BtDisp> ds = todos.FindAll(delegate (BtDisp x) { return x.Tipo != BtTipo.Audio; });
            lock (btVistos)
            {
                btVistos.Clear();
                foreach (BtDisp d in ds) btVistos["btd:" + d.Id] = d;
            }
            foreach (BtDisp d in ds)
            {
                List<string> acc = BtModelo.Acciones(d), tx = new List<string>();
                foreach (string x in acc) tx.Add(BtPorConfirmar(d.Id, x) ? Tx.T("¿Seguro?", "Sure?") : x == "espera" ? BtModelo.Estado(d) : BtModelo.AccionTexto(x));
                FilaAjuste f = ConBoton("btd:" + d.Id, BtCorto(d.Nombre.Length > 0 ? d.Nombre : d.Direccion), PagBt, acc.ToArray(), tx.ToArray(),
                    d.Haciendo != null ? Tx.T("Espera un momento: Windows está con ello. Si pide un código, sale arriba, en la fila «Código».", "Wait a moment: Windows is on it. If it asks for a code, it shows up above, in the \"Code\" row.") :
                    !d.Emparejado ? Tx.T("Emparejar: lo une a este PC (solo hace falta una vez). Si pide un código, se pone aquí mismo. Debe seguir en modo de emparejamiento.",
                                         "Pair: links it to this PC (only needed once). If it asks for a code, it is entered right here. It must still be in pairing mode.") :
                    Tx.T("Conectar / Desconectar: lo usa o lo suelta ahora (los mandos se conectan solos al encenderlos). Olvidar: lo quita de este PC; hay que pulsar dos veces.",
                         "Connect / Disconnect: use it or let it go now (controllers connect by themselves when turned on). Forget: removes it from this PC; press twice."));
                f.Ayuda = BtModelo.Estado(d) + "  ·  " + BtModelo.TipoTexto(d.Tipo);
                l.Add(f);
            }

            // 2) (2.1.1) auriculares: su pantalla, como la de Mandos (la lista, conectar, la salida de sonido, olvidar y emparejar unos nuevos)
            {
                FilaAjuste fa = ConBoton("btauri", Tx.T("Auriculares", "Headphones"), PagBt, new[] { "abrir" }, new[] { Tx.T("Abrir Auriculares…", "Open Headphones…") },
                    Tx.T("Los auriculares y altavoces Bluetooth: conectarlos, que el sonido de la consola salga por ellos (● = la salida de ahora; se aplica al reabrir la imagen), olvidarlos y emparejar unos nuevos. " +
                         "Ábrelo con " + a + ".",
                         "Bluetooth headphones and speakers: connect them, make the console's sound play through them (● = current output; applies when the picture is reopened), forget them and pair new ones. " +
                         "Open it with " + a + "."));
                fa.Ayuda = BtAuriResumen(todos);
                l.Add(fa);
            }

            // 3) mandos: la pantalla de siempre
            l.Add(ConBoton("btmandos", Tx.T("Mandos", "Controllers"), PagBt, new[] { "abrir" }, new[] { Tx.T("Abrir Mandos…", "Open Controllers…") },
                Tx.T("Los mandos que hay conectados (por cable o Bluetooth, con su batería). Ahí eliges cuál maneja la app y cuál juega en la PS5, e «Identificar» hace vibrar el de Xbox para saber cuál es. " +
                     "Ábrelo con " + a + ".",
                     "The controllers that are connected (cable or Bluetooth, with battery). There you choose which one drives the app and which one plays on the PS5; \"Identify\" rumbles the Xbox one so you know which it is. " +
                     "Open it with " + a + ".")));
            // (29-11, BATERIA, BateriaMandos.cs) la bateria de los mandos conectados, viva (el menu se rehace cada 0,5 s)
            {
                string rb = ps5PruebaOn ? "DualSense 75 % · cargando" : BateriaTexto.Resumen(MandosLista.Lee());
                FilaAjuste fb = new FilaAjuste { Id = "btbateria", Nombre = Tx.T("Batería de los mandos", "Controller battery"), Activa = false, Pagina = PagBt };
                fb.Poner(new List<string> { rb }, new List<string> { rb }, rb, rb);
                fb.Guia = Tx.T("La carga de cada mando conectado y si está cargando. DualSense y DualShock 4 la dicen en decenas; Xbox y Switch, por escalones (alta / media / baja). " +
                               "Por Bluetooth el DualSense la dice en cuanto la app le pide los informes completos (unos segundos). " +
                               (Config.AvisoBateria ? "Con " + Config.AvisoBateriaPct + " % o menos sale un aviso en pantalla, y otro al 5 %." : "El aviso de batería baja está apagado (aviso_bateria=0 en el ini)."),
                               "Each connected controller's charge and whether it is charging. DualSense and DualShock 4 report it in tens; Xbox and Switch in steps (high / medium / low). " +
                               "Over Bluetooth the DualSense reports it as soon as the app asks it for full reports (a few seconds). " +
                               (Config.AvisoBateria ? "At " + Config.AvisoBateriaPct + " % or less a notice shows on screen, and another at 5 %." : "The low battery notice is off (aviso_bateria=0 in the ini)."));
                l.Add(fb);
            }

            // 4) (2.1.1, el usuario: "una opción para activar / desactivar los atajos de los botones del mando que aplican ajustes") jugando,
            // la cruceta, A / B / X / Y, los bumpers y gatillos, Vista / Menú, L3 / R3 y Captura / panel tactil cambian ajustes (GamepadLoop);
            // con «No», no hacen nada fuera del menu. El boton central (Guía / HOME / PS, y el C del Mando Pro de Switch 2) abre el menu siempre
            // y el modo PC no cambia. Se guarda al momento (ini atajos_mando; de serie, no: como desde el 29-11)
            {
                string g = Tx.T("el botón central (Guía / HOME / PS)", "the center button (Guide / HOME / PS)");
                l.Add(ConSiNo("atajos_mando", Tx.T("Atajos del mando", "Controller shortcuts"), PagBt, Config.AtajosMando,
                    Tx.T("«Sí»: jugando, los botones del mando cambian ajustes al momento (cruceta = captura, A = DLSS 5 sí / no, X / Y / B = pasadas, bumpers y gatillos = nivel, Vista / Menú = generación / modo, L3 = tipo de generación, R3 = escalador; lo enseña el dibujo de «Mandos»). " +
                         "«No»: no hacen nada en la app, solo llegan a la consola. El menú se abre igual con " + g + " y se maneja con el mando; el modo PC no cambia.",
                         "\"On\": while playing, the controller buttons change settings right away (d-pad = capture, A = DLSS 5 on / off, X / Y / B = passes, bumpers and triggers = level, View / Menu = frame generation / mode, L3 = frame generation type, R3 = upscaler; the drawing in \"Controllers\" shows them). " +
                         "\"Off\": they do nothing in the app, they only reach the console. The menu still opens with " + g + " and works with the controller; PC mode does not change.")));
            }

            // (1.3.13) secciones: los dispositivos (bajo la tarjeta de estado) y, con su titulo, los auriculares (2.1.1) y los mandos
            int grupo = GrupoBtDisp;
            foreach (FilaAjuste f in l) { if (f.Id == "btauri") grupo = GrupoBtAuri; else if (f.Id == "btmandos") grupo = GrupoBtMandos; f.Grupo = grupo; }
            return l;
        }

        static string BtCorto(string n) { return n.Length > 32 ? n.Substring(0, 31) + "…" : n; }   // (1.3.13: 24 cortaba «DualSense Wireless Controller»)

        // El PIN de un emparejamiento: se escribe con − / + y «Añadir», o se confirma el que coincide
        static string btPinTxt = "", btConfirma = "";
        static int btPinDigito;
        static DateTime btConfirmaAt = DateTime.MinValue;
        const int BtPinMax = 16;
        static bool BtPorConfirmar(string id, string accion) { return btConfirma == id + "|" + accion && (DateTime.Now - btConfirmaAt).TotalSeconds < 5; }

        static FilaAjuste BtFilaPin(BtPin p)
        {
            string[] v, t; string ayuda;
            if (p.Clase == BtPinClase.Escribir)
            {
                v = new[] { "menos", "mas", "pon", "borra", "ok", "no" };
                t = new[] { "−", "+", Tx.T("Añadir " + btPinDigito, "Add " + btPinDigito), "⌫", Tx.T("Aceptar", "OK"), Tx.T("Cancelar", "Cancel") };
                ayuda = p.Dispositivo + " · PIN: " + (btPinTxt.Length > 0 ? btPinTxt : "—");
            }
            else if (p.Clase == BtPinClase.Confirmar)
            {
                v = new[] { "ok", "no" }; t = new[] { Tx.T("Coincide", "It matches"), Tx.T("Cancelar", "Cancel") };
                ayuda = p.Dispositivo + " · " + Tx.T("¿ves este código en el dispositivo? ", "do you see this code on the device? ") + p.Codigo;
            }
            else
            {
                v = new[] { "no" }; t = new[] { Tx.T("Cerrar", "Close") };
                ayuda = p.Dispositivo + " · " + Tx.T("escribe en el dispositivo: ", "type on the device: ") + p.Codigo;
            }
            FilaAjuste f = ConBoton("btpin", Tx.T("Código", "Code"), PagBt, v, t, p.Clase == BtPinClase.Escribir ?
                Tx.T("El dispositivo pide un código (PIN) para emparejar: suele venir en sus instrucciones (a menudo 0000). Elige cada cifra con − / +, «Añadir» la escribe y «Aceptar» la envía.",
                     "The device asks for a code (PIN) to pair: it is usually in its manual (often 0000). Pick each digit with − / +, \"Add\" types it and \"OK\" sends it.") :
                Tx.T("Para emparejar, comprueba el código en el dispositivo. Todo se hace aquí.", "To pair, check the code on the device. Everything is done here."));
            f.Ayuda = ayuda;
            return f;
        }

        static void BtPinOrden(string v)
        {
            IBtFuente bt = BtGestor.Fuente;
            if (v == "menos") btPinDigito = (btPinDigito + 9) % 10;
            else if (v == "mas") btPinDigito = (btPinDigito + 1) % 10;
            else if (v == "pon") { if (btPinTxt.Length < BtPinMax) btPinTxt += btPinDigito.ToString(CultureInfo.InvariantCulture); }
            else if (v == "borra") { if (btPinTxt.Length > 0) btPinTxt = btPinTxt.Substring(0, btPinTxt.Length - 1); }
            else if (v == "ok") { BtPin p = bt.Pin; if (p != null && p.Clase == BtPinClase.Escribir && btPinTxt.Length == 0) { SonidosMenu.Toca(Snd.Error); return; } bt.ResponderPin(true, btPinTxt); btPinTxt = ""; }
            else { bt.ResponderPin(false, null); btPinTxt = ""; }
        }

        // La accion de la fila de un dispositivo. Olvidar (y desconectar un mando: quiza el que se esta usando) piden pulsar dos veces
        static void BtAccion(string id, string v)
        {
            IBtFuente bt = BtGestor.Fuente;
            BtDisp d = bt.Lista().Find(delegate (BtDisp x) { return x.Id == id; });
            if (d == null || v == "espera") return;
            if (v == "olvidar" || (v == "desconectar" && d.Tipo == BtTipo.Mando))
            {
                if (!BtPorConfirmar(id, v)) { btConfirma = id + "|" + v; btConfirmaAt = DateTime.Now; return; }
                btConfirma = "";
            }
            if (v == "emparejar") { btPinTxt = ""; btPinDigito = 0; conBotonSel.Remove("btpin"); bt.Empareja(id); }
            else if (v == "olvidar") bt.Olvida(id);
            else bt.Conecta(id, v == "conectar");
        }

        // AjustesDepende: lo que depende de otras filas (nada ahora)
        void BtDepende() { }

        // ---------------- lo que se hace con las ordenes del menu ----------------
        // AjustesOrden sobre una fila de pastillas mia: true = la llevo yo
        bool ConOrden(FilaAjuste f, AjOrden o)
        {
            if (f == null || !f.Boton || !ConEsMia(f.Id)) return false;
            int n = f.Vals.Count;
            if (o == AjOrden.Izq || o == AjOrden.Der)
            {
                if (n > 1) { f.Sel = (f.Sel + (o == AjOrden.Der ? 1 : n - 1)) % n; f.Orig = f.Sel; conBotonSel[f.Id] = f.Sel; }
                return true;
            }
            if (o != AjOrden.Ok) return true;
            conBotonSel[f.Id] = f.Sel;
            try
            {
                string v = f.Val;
                SonidosMenu.Toca(Snd.Aceptar);
                switch (f.Id)
                {
                    case "btmandos": Ps5MandosAbre(); break;
                    case "btauri": BtAuriAbre(); break;
                    case "btbuscar": BtGestor.Fuente.Busca(!BtGestor.Fuente.Buscando); conRehacer = true; break;
                    case "btpin": BtPinOrden(v); conRehacer = true; break;
                    default:
                        if (f.Id.StartsWith("btd:", StringComparison.Ordinal)) { BtAccion(f.Id.Substring(4), v); conRehacer = true; }
                        break;
                }
            }
            catch (Exception ex) { Log.Error("Menu Bluetooth / conexion: " + f.Id, ex); }
            if (conRehacer) { conRehacer = false; ajFirma = ""; AjustesRefrescar(); }
            return true;
        }

        // AjustesTrasCambio: una fila mia de valores cambio: se aplica al instante
        void ConTocada(FilaAjuste f)
        {
            if (f == null || f.Boton || !ConEsMia(f.Id)) return;
            try
            {
                string v = f.Val;
                switch (f.Id)
                {
                    case "pantalla_inicio": SplashForm.PonConLogo(v == "1"); f.Orig = f.Sel; return;   // (1.3.13: solo el ini; no va al perfil)
                    case "atajos_mando":   // (2.1.1: al momento, en el ini; GamepadLoop lo mira en cada pulsacion)
                        Config.AtajosMando = v == "1"; Ce.IniPoner("atajos_mando", v == "1" ? "1" : "0");
                        Log.Write("Atajos del mando = " + (v == "1" ? "si" : "no") + " (menu)");
                        f.Orig = f.Sel; return;
                }
                f.Orig = f.Sel;
            }
            catch (Exception ex) { Log.Error("Menu de conexion / Bluetooth: " + f.Id, ex); }
        }

        // ---------------- la tarjeta de estado (una por pestaña) ----------------
        static void ConTarjeta(string id, out string frase, out Color color, out string msg, out bool malo)
        {
            Color verde = Color.FromArgb(255, 84, 214, 124), ambar = Color.FromArgb(255, 236, 170, 70), gris = Color.FromArgb(255, 140, 146, 158), rojo = Color.FromArgb(255, 238, 84, 84);
            if (id == "btestado")
            {
                IBtFuente bt = BtGestor.Fuente;
                bool radio = bt.HayRadio;
                int conectados = 0, emparejados = 0, nuevos = 0;
                foreach (BtDisp d in bt.Lista()) { if (d.Conectado) conectados++; if (d.Emparejado) emparejados++; else nuevos++; }
                // (1.3.13) frases cortas y sin «(s)»
                string resumen = conectados == 0 && emparejados == 0 ? Tx.T("Nada emparejado todavía", "Nothing paired yet") :
                    Tx.T(conectados + (conectados == 1 ? " conectado" : " conectados") + " · " + emparejados + (emparejados == 1 ? " emparejado" : " emparejados"),
                         conectados + " connected · " + emparejados + " paired");
                bool busca = bt.Buscando;
                frase = !radio ? Tx.T("El Bluetooth está apagado o no hay adaptador", "Bluetooth is off or there is no adapter") :
                        busca ? Tx.T("Buscando dispositivos… " + (nuevos == 0 ? "aún ninguno nuevo" : nuevos == 1 ? "1 nuevo" : nuevos + " nuevos") + " · quedan " + Math.Max(1, BtModelo.SegundosBusqueda - bt.Segundos) + " s",
                                     "Searching for devices… " + (nuevos == 0 ? "none new yet" : nuevos + " new") + " · " + Math.Max(1, BtModelo.SegundosBusqueda - bt.Segundos) + " s left") :
                        resumen + (bt.SalidaCambiada ? Tx.T(" · sonido por Bluetooth", " · sound over Bluetooth") : "");
                msg = bt.Mensaje; malo = bt.MensajeMal;
                color = !radio ? rojo : busca ? MenuEstilo.Acento : malo && msg.Length > 0 ? ambar : conectados > 0 ? verde : gris;
                if (!radio && msg.Length == 0) { msg = Tx.T("Enciéndelo en Windows (Configuración › Bluetooth) o conecta el adaptador USB", "Turn it on in Windows (Settings › Bluetooth) or plug in the USB adapter"); malo = true; }
                else if (busca && msg.Length == 0) msg = Tx.T("Pon el dispositivo en modo de emparejamiento: aparecerá aquí debajo en cuanto Windows lo vea", "Put the device in pairing mode: it shows up below as soon as Windows sees it");
                else if (radio && !busca && msg.Length == 0 && nuevos == 0) msg = Tx.T("Para añadir uno nuevo, pulsa «Buscar dispositivos»", "To add a new one, press \"Search for devices\"");
                return;
            }
            frase = ""; color = gris; msg = Ps5MsgVigente() ? ps5Msg : ""; malo = ps5MsgMal;
        }

        // Lo que hace falta repintar aunque el modelo no cambie (se suma a Ps5PintaFirma)
        static string ConFirmaExtra()
        {
            return "|" + BtGestor.Firma + btConfirma + btPinTxt + btPinDigito;
        }

        // El logo de Bluetooth (la «B» rota: una vertical y dos picos a cada lado) con lineas
        static void BtIcono(Graphics g, float cx, float cy, float s, Color c)
        {
            using (Pen p = new Pen(c, Math.Max(1f, 0.11f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                float h = 0.5f * s, w = 0.28f * s;
                g.DrawLine(p, cx, cy - h, cx, cy + h);
                g.DrawLines(p, new[] { new PointF(cx - w, cy - 0.28f * s), new PointF(cx + w, cy + 0.22f * s), new PointF(cx, cy + h), new PointF(cx, cy - h), new PointF(cx + w, cy - 0.22f * s), new PointF(cx - w, cy + 0.28f * s) });
            }
        }

        // (1.3.13) El simbolo de la tarjeta de Bluetooth: el logo en su circulo; buscando, dos ondas que salen de el y, abajo, una barra fina
        // con el tiempo que lleva la busqueda
        static void BtDibujaRadar(Graphics g, RectangleF fr, float cx, float cy, float u, Color dc)
        {
            IBtFuente bt = BtGestor.Fuente;
            bool busca = bt.Buscando;
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(RectangleF.Inflate(fr, -1 * u, -1 * u), CombineMode.Intersect);
                if (busca)
                {
                    double t = (DateTime.Now - DateTime.Today).TotalSeconds / 1.6;
                    for (int k = 0; k < 2; k++)
                    {
                        float ph = (float)((t + k * 0.5) % 1.0), r = 16 * u + ph * 14 * u;
                        using (Pen p = new Pen(Color.FromArgb((int)(170 * (1 - ph)), dc), Math.Max(1f, 2f * u)))
                            g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
                    }
                }
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(busca ? 80 : 56, dc))) g.FillEllipse(gb, cx - 16 * u, cy - 16 * u, 32 * u, 32 * u);
                BtIcono(g, cx, cy, 20 * u, MenuEstilo.Con(Color.White, 240));
                if (busca)
                {
                    float k0 = Math.Max(0f, Math.Min(1f, bt.Segundos / (float)BtModelo.SegundosBusqueda));
                    RectangleF pista = new RectangleF(fr.X + 70 * u, fr.Bottom - 7 * u, fr.Width - 90 * u, 3 * u);
                    MenuEstilo.Relleno(g, pista, 1.5f * u, MenuEstilo.Blanco(26));
                    if (k0 > 0.01f) MenuEstilo.Relleno(g, new RectangleF(pista.X, pista.Y, Math.Max(3 * u, pista.Width * k0), pista.Height), 1.5f * u, dc);
                }
            }
            finally { g.Restore(st); }
        }

        // (1.3.13) El alto de la tarjeta de Bluetooth (en filas): con un fallo largo, dos lineas para que se lea entero
        static float BtAltoTarjeta()
        {
            try { IBtFuente bt = BtGestor.Fuente; return bt.MensajeMal && bt.Mensaje.Length > 80 ? 1.7f : 1.35f; }
            catch (Exception) { return 1.35f; }
        }

        // (1.3.13) Las rayas de cobertura de un dispositivo (cuatro, de menos a mas altas); las que no llegan, apagadas. Devuelve el ancho
        static float BtDibujaSenal(Graphics g, float xDer, float yBase, float u, int barras, Color on, Color off)
        {
            float w = 4 * u, gap = 2.5f * u, alto = 15 * u, ancho = 4 * w + 3 * gap;
            for (int i = 0; i < 4; i++)
            {
                float h = alto * (i + 1) / 4f;
                RectangleF r = new RectangleF(xDer - ancho + i * (w + gap), yBase - h, w, h);
                using (SolidBrush b = new SolidBrush(i < barras ? on : off)) g.FillRectangle(b, r);
            }
            return ancho;
        }

        // (1.3.13) El color del estado de un dispositivo: verde conectado, cian emparejado o haciendo algo, gris disponible
        static Color BtColorEstado(BtDisp d)
        {
            if (d.Haciendo != null) return MenuEstilo.Ambar;
            if (d.Conectado) return Color.FromArgb(255, 84, 214, 124);
            if (d.Emparejado) return MenuEstilo.Acento;
            return Color.FromArgb(255, 170, 176, 190);
        }

        // (1.3.13) El icono de una fila: el del tipo de dispositivo en las de Bluetooth; el de siempre en las demas
        static string AjIconoFila(FilaAjuste f)
        {
            if (f.Id.StartsWith("btd:", StringComparison.Ordinal))
                lock (btVistos) { BtDisp d; if (btVistos.TryGetValue(f.Id, out d)) return BtModelo.Icono(d.Tipo); }
            return MenuEstilo.IconoDe(f.Id);
        }

        // (1.3.13) La segunda linea de una fila de dispositivo: punto de color + estado · tipo, y la cobertura a la derecha. false = no es mia
        static bool BtDibujaLinea(Graphics g, FilaAjuste f, RectangleF hr, float u, Font fNota, bool sel, Color det)
        {
            BtDisp d;
            if (!f.Id.StartsWith("btd:", StringComparison.Ordinal)) return false;
            lock (btVistos) if (!btVistos.TryGetValue(f.Id, out d)) return false;
            Color c = BtColorEstado(d);
            float dy = hr.Y + fNota.Height / 2f + 1 * u;
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, hr.X + 1 * u, dy - 4.5f * u, 9 * u, 9 * u);
            int barras = BtModelo.Barras(d.Senal);
            float wSen = 0;
            if (barras >= 0)
            {
                Color on = barras >= 3 ? Color.FromArgb(255, 84, 214, 124) : barras == 2 ? MenuEstilo.Acento : MenuEstilo.Ambar;
                wSen = BtDibujaSenal(g, hr.Right, dy + 7.5f * u, u, barras, on, MenuEstilo.Blanco(sel ? 60 : 38)) + 10 * u;
                string cob = barras >= 3 ? Tx.T("Buena señal", "Good signal") : barras == 2 ? Tx.T("Señal media", "Fair signal") : Tx.T("Señal débil: acércalo", "Weak signal: bring it closer");
                float wc = g.MeasureString(cob, fNota).Width + 10 * u;
                using (SolidBrush b = new SolidBrush(sel ? MenuEstilo.Blanco(200) : det))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Near, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(cob, fNota, b, new RectangleF(hr.Right - wSen - wc, hr.Y, wc, hr.Height), sf);
                wSen += wc + 8 * u;
            }
            using (SolidBrush b = new SolidBrush(sel ? MenuEstilo.Blanco(225) : MenuEstilo.Con(c, 235)))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(f.Ayuda, fNota, b, new RectangleF(hr.X + 16 * u, hr.Y, Math.Max(20 * u, hr.Width - 16 * u - wSen), hr.Height), sf);
            return true;
        }

        static string ConGuiaBt()
        {
            return Tx.T("Todo lo de esta pestaña se aplica al momento, sin Aplicar. Arriba: añadir y manejar mandos o teclados Bluetooth. Debajo: «Auriculares» (y llevar el sonido a ellos), los mandos conectados al PC, su batería y sus atajos. Muévete por las filas y aquí verás qué hace cada una.",
                        "Everything on this tab applies right away, without Apply. Top: add and manage Bluetooth controllers or keyboards. Below: \"Headphones\" (and sending the sound to them), the controllers connected to the PC, their battery and their shortcuts. Move through the rows and this card explains each one.");
        }

        // Los titulos de las pestañas (2.1.0: dos; la de conexion se ha ido con Remote Play)
        static string[] ConNombresPestanas() { return new[] { Tx.T("Ajustes", "Settings"), "Bluetooth", Tx.T("Sistema", "System") }; }   // (2.2.1: + Sonido; 2.2.31: «Sistema», con el volumen y «Cerrar la app»)
    }
}
