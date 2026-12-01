// MenuAuriculares.cs - 30-11-2026 (2.1.1) la pantalla «Auriculares» de la pestaña Bluetooth, como la de «Mandos» (MenuMandos.cs).
// El usuario: "en la pestaña de bluetooth añade una sección de auriculares". Lo de los auriculares estaba dentro del gestor general (una
// fila por dispositivo y, debajo de cada auricular, «Que el sonido salga por aquí»); ahora va aqui, y el gestor general (BtFilas) ya no
// enseña los dispositivos de sonido: los mandos, teclados, ratones... siguen alli.
//  - La lista: los auriculares / altavoces Bluetooth que ve Windows (emparejados y, buscando, los nuevos), con su estado, la cobertura y
//    ● en el que es ahora la salida de sonido de Windows.
//  - Las pastillas del elegido: Conectar / Desconectar, «Sonido por aquí» (una por cada salida suya; BtSalida / PonSalida de BtNativo.cs:
//    vale al reabrir la imagen), Olvidar (dos veces) o Emparejar; y siempre «Buscar auriculares» y, si se cambio desde aqui, «Sonido como antes».
//  - Si al emparejar pide un código, se vuelve a la pestaña con el foco en la fila «Código» (BtFilaPin: la de siempre).
//  - Bateria: BtNativo no la lee de los auriculares (Windows no la da por las propiedades que ya se leen): no se enseña.
// Navegacion (mando de la app o teclado): ▲▼ la lista, A pasa a las pastillas, ◄► eligen, A hace; B vuelve / cierra.
// Sin probar con auriculares de verdad. C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class TrayApp
    {
        static bool btAuriOn;
        static int btAuriSel, btAuriZona, btAuriPill;          // fila de la lista, zona (0 lista, 1 pastillas), pastilla
        static string btAuriPillVal = "";                      // (la pastilla elegida se sigue por su valor: la lista de pastillas cambia)
        static List<BtDisp> btAuriLista = new List<BtDisp>();
        static List<BtSalida> btAuriSalidas = new List<BtSalida>();
        static string btAuriFirma = "", btAuriMsg = "";
        static bool btAuriMsgMal;
        static DateTime btAuriMsgAt = DateTime.MinValue;

        // Los de sonido de la lista del gestor (lo que esta pantalla enseña y BtFilas ya no)
        static List<BtDisp> BtAuriDe(List<BtDisp> todos) { return todos.FindAll(delegate (BtDisp x) { return x.Tipo == BtTipo.Audio; }); }

        static void BtAuriAbre()
        {
            ps5MandosOn = false;
            btAuriOn = true; btAuriSel = 0; btAuriZona = 0; btAuriPill = 0; btAuriPillVal = ""; btAuriMsg = "";
            BtAuriRefresca();
            if (btAuriLista.Count == 0) btAuriZona = 1;   // (sin ninguno: directo a «Buscar auriculares»)
        }

        // La lista de ahora; true = algo ha cambiado (hay que repintar)
        static bool BtAuriRefresca()
        {
            IBtFuente bt = BtGestor.Fuente;
            List<BtDisp> l = BtAuriDe(bt.Lista());
            List<BtSalida> s = l.Exists(delegate (BtDisp x) { return x.Emparejado; }) ? bt.Salidas() : new List<BtSalida>();
            string idSel = btAuriSel >= 0 && btAuriSel < btAuriLista.Count ? btAuriLista[btAuriSel].Id : null;
            btAuriLista = l; btAuriSalidas = s;
            if (idSel != null) { int i = l.FindIndex(delegate (BtDisp x) { return x.Id == idSel; }); if (i >= 0) btAuriSel = i; }   // (sigue en el mismo aunque la lista se reordene)
            if (btAuriSel >= l.Count) btAuriSel = Math.Max(0, l.Count - 1);
            string[] v, t; BtAuriPills(out v, out t);
            int p = Array.IndexOf(v, btAuriPillVal);
            btAuriPill = p >= 0 ? p : Math.Max(0, Math.Min(v.Length - 1, btAuriPill));
            StringBuilder sb = new StringBuilder(BtGestor.Firma).Append('|').Append(btAuriMsg).Append(bt.Mensaje).Append(bt.SalidaCambiada).Append(btConfirma);
            foreach (BtSalida x in s) sb.Append('|').Append(x.Id).Append(x.DeSerie ? "*" : "");
            string f = sb.ToString();
            bool cambio = f != btAuriFirma;
            btAuriFirma = f;
            return cambio;
        }

        // (cada tick del menu con la pantalla abierta) si el emparejamiento pide un codigo: a la pestaña, a la fila «Código»
        bool BtAuriTick()
        {
            if (BtGestor.Fuente.Pin != null)
            {
                btAuriOn = false;
                ajFirma = ""; AjustesRefrescar();
                int i = AjNavegables().FindIndex(delegate (FilaAjuste x) { return x.Id == "btpin"; });
                if (i >= 0) { ajFoco = i; ajPie = -1; }
                return true;
            }
            return BtAuriRefresca();
        }

        static BtDisp BtAuriElegido() { return btAuriSel >= 0 && btAuriSel < btAuriLista.Count ? btAuriLista[btAuriSel] : null; }

        // Las salidas de sonido de unos auriculares (por su ContainerId), la de serie primero
        static List<BtSalida> BtAuriSalidasDe(BtDisp d)
        {
            List<BtSalida> l = new List<BtSalida>();
            if (d == null || d.Contenedor == Guid.Empty) return l;
            foreach (BtSalida s in btAuriSalidas) if (s.Contenedor == d.Contenedor) l.Add(s);
            return l;
        }

        static bool BtAuriEsSalida(BtDisp d) { return BtAuriSalidasDe(d).Exists(delegate (BtSalida s) { return s.DeSerie; }); }

        // Las pastillas del elegido (valor y texto)
        static void BtAuriPills(out string[] vals, out string[] txts)
        {
            IBtFuente bt = BtGestor.Fuente;
            List<string> v = new List<string>(), t = new List<string>();
            BtDisp d = BtAuriElegido();
            if (d != null)
            {
                foreach (string a in BtModelo.Acciones(d))
                {
                    if (a == "olvidar")
                    {
                        // (la salida de sonido, antes de Olvidar)
                        List<BtSalida> ss = BtAuriSalidasDe(d);
                        foreach (BtSalida s in ss) { v.Add("sal:" + s.Id); t.Add((s.DeSerie ? "● " : "") + (ss.Count == 1 ? Tx.T("Sonido por aquí", "Sound here") : Tx.T("Sonido: ", "Sound: ") + BtCortoN(s.Nombre, 18))); }
                    }
                    v.Add(a);
                    t.Add(BtPorConfirmar(d.Id, a) ? Tx.T("¿Seguro?", "Sure?") : a == "espera" ? BtModelo.Estado(d) : BtModelo.AccionTexto(a));
                }
            }
            int seg = bt.Segundos;
            v.Add("buscar");
            t.Add(bt.Buscando ? Tx.T("Parar la búsqueda", "Stop searching") : seg > 0 ? Tx.T("Buscar (en " + seg + " s)", "Search (in " + seg + " s)") : Tx.T("Buscar auriculares", "Search for headphones"));
            if (bt.SalidaCambiada) { v.Add("antes"); t.Add(Tx.T("Sonido como antes", "Sound as before")); }
            vals = v.ToArray(); txts = t.ToArray();
        }

        static string BtCortoN(string n, int max) { n = n ?? ""; return n.Length > max ? n.Substring(0, max - 1) + "…" : n; }

        static string BtAuriPillAyuda(string v)
        {
            string a = Ps5NomA();
            if (v == "emparejar") return Tx.T("Lo une a este PC (solo una vez). Debe seguir en modo de emparejamiento; si pide un código, se pone en la pestaña Bluetooth, en la fila «Código».",
                                              "Links it to this PC (only once). It must still be in pairing mode; if it asks for a code, it is entered in the Bluetooth tab, in the \"Code\" row.");
            if (v == "conectar") return Tx.T("Los usa ahora (enciéndelos antes). Cuando estén conectados sale «Sonido por aquí».", "Uses them now (turn them on first). Once connected, \"Sound here\" shows up.");
            if (v == "desconectar") return Tx.T("Los suelta ahora: el sonido vuelve a la salida que ponga Windows.", "Lets them go now: the sound goes back to the output Windows picks.");
            if (v == "olvidar") return Tx.T("Los quita de este PC (para volver a usarlos hay que emparejarlos otra vez). Pulsa dos veces.", "Removes them from this PC (to use them again they must be paired again). Press twice.");
            if (v == "espera") return Tx.T("Espera un momento: Windows está con ello.", "Wait a moment: Windows is on it.");
            if (v == "antes") return Tx.T("Vuelve a la salida de sonido que había antes de cambiarla desde aquí (se aplica al reabrir la imagen).", "Goes back to the sound output there was before changing it from here (applies when the picture is reopened).");
            if (v == "buscar") return Tx.T("Pon los auriculares en modo de emparejamiento (suele ser mantener su botón de encendido o de Bluetooth hasta que la luz parpadee) y pulsa " + a + ": durante " + BtModelo.SegundosBusqueda + " s van saliendo en la lista; elige los tuyos y «Emparejar».",
                                           "Put the headphones in pairing mode (usually hold their power or Bluetooth button until the light blinks) and press " + a + ": for " + BtModelo.SegundosBusqueda + " s they show up in the list; pick yours and \"Pair\".");
            if (v.StartsWith("sal:", StringComparison.Ordinal))
                return Tx.T("Pone estos auriculares como salida de sonido de Windows: el sonido de la consola sale por ellos (se aplica al reabrir la imagen). ● = la de ahora. El Bluetooth añade algo de retraso.",
                            "Makes these headphones Windows' sound output: the console's sound plays through them (applies when the picture is reopened). ● = current. Bluetooth adds some delay.");
            return "";
        }

        // El resumen de la fila «Auriculares» de la pestaña
        static string BtAuriResumen(List<BtDisp> todos)
        {
            List<BtDisp> l = BtAuriDe(todos);
            int con = 0, emp = 0, nuevos = 0;
            foreach (BtDisp d in l) { if (d.Conectado) con++; if (d.Emparejado) emp++; else nuevos++; }
            string sonido = "";
            if (emp > 0)
            {
                List<BtSalida> ss = BtGestor.Fuente.Salidas();
                foreach (BtDisp d in l)
                    foreach (BtSalida s in ss)
                        if (s.DeSerie && d.Contenedor != Guid.Empty && s.Contenedor == d.Contenedor) sonido = BtCortoN(d.Nombre.Length > 0 ? d.Nombre : s.Nombre, 26);
            }
            string r = emp == 0 && nuevos == 0 ? Tx.T("Ninguno emparejado: ábrelo para añadir unos", "None paired: open it to add some") :
                       Tx.T(con + (con == 1 ? " conectado" : " conectados") + " · " + emp + (emp == 1 ? " emparejado" : " emparejados"), con + " connected · " + emp + " paired");
            if (nuevos > 0 && (emp > 0 || con > 0)) r += Tx.T(" · " + nuevos + (nuevos == 1 ? " nuevo" : " nuevos"), " · " + nuevos + " new");
            else if (nuevos > 0) r = Tx.T(nuevos + (nuevos == 1 ? " nuevo encontrado: ábrelo para emparejarlo" : " nuevos encontrados: ábrelo para emparejarlos"), nuevos + " new found: open it to pair");
            if (sonido.Length > 0) r += Tx.T(" · ● sonido por " + sonido, " · ● sound on " + sonido);
            return r;
        }

        // Ordenes con la pantalla abierta (todo el mando es suyo)
        void BtAuriOrden(AjOrden o)
        {
            int n = btAuriLista.Count;
            string[] v, t; BtAuriPills(out v, out t);
            switch (o)
            {
                case AjOrden.Arriba:
                    if (btAuriZona == 1) { if (n > 0) btAuriZona = 0; }
                    else if (btAuriSel > 0) btAuriSel--;
                    SonidosMenu.Toca(Snd.Mover);
                    break;
                case AjOrden.Abajo:
                    if (btAuriZona == 0) { if (btAuriSel < n - 1) btAuriSel++; else btAuriZona = 1; }
                    SonidosMenu.Toca(Snd.Mover);
                    break;
                case AjOrden.Izq: case AjOrden.Der:
                    if (btAuriZona == 1 && v.Length > 0)
                    {
                        btAuriPill = (btAuriPill + (o == AjOrden.Der ? 1 : v.Length - 1)) % v.Length;
                        btAuriPillVal = v[btAuriPill];
                        SonidosMenu.Toca(Snd.Mover);
                    }
                    break;
                case AjOrden.Ok:
                    if (btAuriZona == 0) { btAuriZona = 1; SonidosMenu.Toca(Snd.Aceptar); }
                    else if (btAuriPill >= 0 && btAuriPill < v.Length) BtAuriHaz(v[btAuriPill]);
                    break;
                case AjOrden.Atras:
                    SonidosMenu.Toca(Snd.Atras);
                    if (btAuriZona == 1 && n > 0) btAuriZona = 0;
                    else { btAuriOn = false; ajFirma = ""; AjustesRefrescar(); }
                    break;
            }
            if (btAuriOn) BtAuriRefresca();
        }

        void BtAuriHaz(string v)
        {
            IBtFuente bt = BtGestor.Fuente;
            BtDisp d = BtAuriElegido();
            try
            {
                if (v == "buscar") { SonidosMenu.Toca(Snd.Aceptar); bt.Busca(!bt.Buscando); BtAuriDice(bt.Buscando ? Tx.T("Buscando: pon los auriculares en modo de emparejamiento", "Searching: put the headphones in pairing mode") : "", false); }
                else if (v == "antes") { SonidosMenu.Toca(Snd.Aceptar); bt.PonSalida(""); BtAuriDice("", false); }
                else if (v.StartsWith("sal:", StringComparison.Ordinal)) { SonidosMenu.Toca(Snd.Aceptar); bt.PonSalida(v.Substring(4)); BtAuriDice("", false); }
                else if (d != null && v != "espera")
                {
                    SonidosMenu.Toca(Snd.Aceptar);
                    BtAccion(d.Id, v);   // (la de siempre: Olvidar pide dos pulsaciones; Emparejar limpia el PIN)
                    BtAuriDice("", false);
                }
                else SonidosMenu.Toca(Snd.Error);
            }
            catch (Exception ex) { Log.Error("Auriculares: " + v, ex); BtAuriDice(ex.Message, true); SonidosMenu.Toca(Snd.Error); }
            btAuriPillVal = v;
        }

        // "" = se enseña lo que diga el gestor (bt.Mensaje: «Salida de sonido cambiada...», un fallo al conectar...)
        static void BtAuriDice(string t, bool mal) { btAuriMsg = t ?? ""; btAuriMsgMal = mal; btAuriMsgAt = DateTime.Now; }

        // ================================================================== dibujo
        static void BtAuriDibuja(Graphics g, RectangleF area, float u, Font fFila, Font fChipSel, Font fNota, Font fPista, Color acc, Color txt, Color det, Color oscuro)
        {
            IBtFuente bt = BtGestor.Fuente;
            Color verde = MenuEstilo.Verde;
            MenuEstilo.Caja(g, area, 20 * u, MenuEstilo.Blanco(11), MenuEstilo.Blanco(28), u);
            StringFormat izq = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            Font fTit = PrismaUi.TitleFont(22 * u);
            try
            {
                float pad = 22 * u, x0 = area.X + pad, w = area.Width - 2 * pad, y = area.Y + 14 * u;
                MenuEstilo.Icono(g, "auriculares", new RectangleF(x0, y + 2 * u, 28 * u, 28 * u), acc);
                using (SolidBrush b = new SolidBrush(acc)) g.DrawString(Tx.T("Auriculares", "Headphones"), fTit, b, new RectangleF(x0 + 38 * u, y, w - 38 * u, 32 * u), izq);
                y += 36 * u;
                // la salida de sonido de ahora (la de Windows: por ella suena la capturadora al abrir la imagen)
                string ahora = "";
                foreach (BtSalida s in btAuriSalidas) if (s.DeSerie) ahora = s.Nombre;
                if (ahora.Length == 0) foreach (BtSalida s in bt.Salidas()) if (s.DeSerie) ahora = s.Nombre;
                MenuEstilo.EscribeAjustado(g, Tx.T("Sonido de Windows ahora: ", "Windows sound output now: ") + (ahora.Length > 0 ? ahora : "—") +
                    (bt.Buscando ? Tx.T("   ·   buscando… quedan " + Math.Max(1, BtModelo.SegundosBusqueda - bt.Segundos) + " s", "   ·   searching… " + Math.Max(1, BtModelo.SegundosBusqueda - bt.Segundos) + " s left") : ""),
                    false, 18, 13, txt, new RectangleF(x0, y, w, 28 * u), StringAlignment.Near, u);
                y += 34 * u;
                // abajo: el aviso, las pastillas y la ayuda
                float hAviso = 30 * u, hPill = 46 * u, hAyuda = 54 * u, gap = 10 * u;
                float ya = area.Bottom - 12 * u - hAyuda - gap - hPill - gap - hAviso;
                float rh = 56 * u;
                int filas = Math.Max(1, (int)((ya - 8 * u - y) / (rh + 6 * u)));
                int n = btAuriLista.Count, ini = Math.Max(0, Math.Min(btAuriSel - filas + 1, n - filas));
                if (n == 0)
                    MenuEstilo.EscribeAjustado(g, bt.Buscando ? Tx.T("Buscando… pon los auriculares en modo de emparejamiento: saldrán aquí", "Searching… put the headphones in pairing mode: they will show up here") :
                        Tx.T("No hay auriculares emparejados: pulsa «Buscar auriculares» (abajo)", "No paired headphones: press \"Search for headphones\" (below)"), false, 18, 13, Color.FromArgb(210, det), new RectangleF(x0, y, w, rh), StringAlignment.Near, u);
                for (int i = ini; i < n && i < ini + filas; i++)
                {
                    BtDisp d = btAuriLista[i];
                    RectangleF fr = new RectangleF(x0, y + (i - ini) * (rh + 6 * u), w, rh);
                    bool sel = btAuriZona == 0 && i == btAuriSel, marca = i == btAuriSel;
                    if (sel) MenuEstilo.Foco(g, fr, 14 * u, u);
                    else MenuEstilo.Caja(g, fr, 14 * u, MenuEstilo.Blanco(marca ? 30 : 14), marca ? MenuEstilo.Con(acc, 170) : MenuEstilo.Blanco(26), u);
                    RectangleF ic = new RectangleF(fr.X + 12 * u, fr.Y + (rh - 38 * u) / 2, 38 * u, 38 * u);
                    MenuEstilo.Relleno(g, ic, 11 * u, sel ? acc : MenuEstilo.Blanco(20));
                    MenuEstilo.Icono(g, "auriculares", RectangleF.Inflate(ic, -6 * u, -6 * u), sel ? oscuro : txt);
                    float xr = fr.Right - 16 * u;
                    bool salida = BtAuriEsSalida(d);
                    if (salida) ManEtiqueta(g, ref xr, fr, Tx.T("● Sonido aquí", "● Sound here"), acc, true, fNota, u, oscuro);
                    MenuEstilo.EscribeAjustado(g, d.Nombre.Length > 0 ? d.Nombre : d.Direccion, sel, 20, 16, txt, new RectangleF(fr.X + 64 * u, fr.Y + 2 * u, xr - fr.X - 68 * u, 28 * u), StringAlignment.Near, u);
                    // segunda linea: punto de color + estado; la cobertura a la derecha
                    Color c = BtColorEstado(d);
                    float dy = fr.Y + 40 * u;
                    using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, fr.X + 65 * u, dy - 4.5f * u, 9 * u, 9 * u);
                    float xFin = fr.Right - 16 * u;
                    int barras = BtModelo.Barras(d.Senal);
                    if (barras >= 0) xFin -= BtDibujaSenal(g, xFin, dy + 7.5f * u, u, barras, barras >= 3 ? verde : barras == 2 ? MenuEstilo.Acento : MenuEstilo.Ambar, MenuEstilo.Blanco(sel ? 60 : 38)) + 10 * u;
                    string sub = BtModelo.Estado(d) + (d.Haciendo != null ? "" : !d.Emparejado ? Tx.T(" · nuevo: «Emparejar»", " · new: \"Pair\"") :
                                 salida ? Tx.T(" · el sonido sale por aquí", " · the sound plays here") :
                                 d.Conectado ? (BtAuriSalidasDe(d).Count > 0 ? Tx.T(" · listo para «Sonido por aquí»", " · ready for \"Sound here\"") : "") :
                                 Tx.T(" · enciéndelos o «Conectar»", " · turn them on or \"Connect\""));
                    MenuEstilo.EscribeAjustado(g, sub, false, 15, 12, sel ? MenuEstilo.Blanco(220) : MenuEstilo.Con(c, 235), new RectangleF(fr.X + 80 * u, fr.Y + 29 * u, Math.Max(20 * u, xFin - fr.X - 84 * u), 22 * u), StringAlignment.Near, u);
                }
                if (n > filas)
                    MenuEstilo.Escribe(g, (ini + 1) + "–" + Math.Min(n, ini + filas) + " / " + n, fPista, Color.FromArgb(180, det), new RectangleF(area.Right - 142 * u, area.Y + 18 * u, 120 * u, 26 * u), StringAlignment.Far);
                // el aviso: lo ultimo hecho (o lo que dice el gestor)
                string aviso = btAuriMsg; bool mal = btAuriMsgMal;
                if (aviso.Length == 0 || (DateTime.Now - btAuriMsgAt).TotalSeconds > 12) { aviso = bt.Mensaje; mal = bt.MensajeMal; }
                if (string.IsNullOrEmpty(aviso)) { aviso = bt.SalidaCambiada ? Tx.T("El sonido se cambió desde aquí: «Sonido como antes» lo devuelve", "The sound was changed from here: \"Sound as before\" puts it back") : Tx.T("Elige unos auriculares y pulsa " + Ps5NomA(), "Pick some headphones and press " + Ps5NomA()); mal = false; }
                MenuEstilo.EscribeAjustado(g, aviso, false, 18, 13, mal ? MenuEstilo.Ambar : acc, new RectangleF(x0, ya, w, hAviso), StringAlignment.Near, u);
                // las pastillas (si no caben, letra menor y, aun asi, mas estrechas)
                string[] pv, pt; BtAuriPills(out pv, out pt);
                float yp = ya + hAviso + gap;
                Font fp = fChipSel;
                float extra = 38 * u, hueco = 10 * u, tot = 0;
                for (int i = 0; i < pt.Length; i++) tot += Ps5Ancho(g, pt[i], fp) + extra + hueco;
                if (tot > w) { fp = fNota; extra = 28 * u; tot = 0; for (int i = 0; i < pt.Length; i++) tot += Ps5Ancho(g, pt[i], fp) + extra + hueco; }
                float k = tot > w + hueco ? (w + hueco) / tot : 1f;
                float xp = x0 + Math.Max(0, (w - tot * k + hueco) / 2);
                for (int i = 0; i < pt.Length; i++)
                {
                    float pw = (Ps5Ancho(g, pt[i], fp) + extra) * k;
                    RectangleF pr = new RectangleF(xp, yp, pw, hPill);
                    bool foco = btAuriZona == 1 && i == btAuriPill;
                    if (foco) { MenuEstilo.Anillo(g, pr, 12 * u, u); MenuEstilo.Relleno(g, pr, 12 * u, acc); }
                    else MenuEstilo.Caja(g, pr, 12 * u, i == btAuriPill ? MenuEstilo.Con(acc, 62) : MenuEstilo.Blanco(18), i == btAuriPill ? MenuEstilo.Con(acc, 220) : MenuEstilo.Blanco(60), u);
                    MenuEstilo.EscribeAjustado(g, pt[i], foco, fp.Size / u, 11, foco ? oscuro : txt, new RectangleF(pr.X + 2 * u, pr.Y, pr.Width - 4 * u, pr.Height - 1 * u), StringAlignment.Center, u);
                    xp += pw + hueco * k;
                }
                string ay = btAuriPill >= 0 && btAuriPill < pv.Length ? BtAuriPillAyuda(pv[btAuriPill]) : "";
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit })
                using (SolidBrush b = new SolidBrush(Color.FromArgb(205, det)))
                    g.DrawString(ay, fNota, b, new RectangleF(x0, area.Bottom - 12 * u - hAyuda, w, hAyuda), sf);
            }
            finally { izq.Dispose(); fTit.Dispose(); }
        }
    }
}
