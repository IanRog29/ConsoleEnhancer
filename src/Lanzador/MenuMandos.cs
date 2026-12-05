// MenuMandos.cs - (1.3.5, ronda 13, MANDOS) la pantalla «Mandos» del menu de ajustes (pestaña Bluetooth):
// la lista viva de mandos que ve Windows, emparejar uno Bluetooth, y elegir cuales son el «Mando de la app» (MandosLista.cs).
// Navegacion (mando de la app o teclado): ▲▼ la lista, A pasa a las pastillas, ◄► eligen, A hace; B vuelve / cierra.
// (2.1.0: sin el «Mando de la PS5» ni el silencio: eran del puente de Remote Play, quitado)
// C# 5
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class TrayApp
    {
        static bool ps5MandosOn;
        static int ps5ManSel, ps5ManZona, ps5ManPill;            // fila de la lista, zona (0 lista, 1 pastillas), pastilla
        static List<MandoVisto> ps5ManLista = new List<MandoVisto>();
        static HashSet<string> ps5ManBase;                       // los mandos de antes de «Emparejar Bluetooth»: lo que salga despues es «Nuevo»
        static readonly HashSet<string> ps5ManNuevos = new HashSet<string>();
        static string ps5ManFirma = "";
        static string ps5ManMsg = "";
        bool ps5RolesAplicados;
        System.Windows.Forms.Timer ps5BtTimer;
        DateTime ps5BtHasta = DateTime.MinValue;

        // ---- el rol de la app: UN solo sitio (cada ~50 ms, desde AjustesMando) ----
        void Ps5PadTick()
        {
            if (!ps5RolesAplicados) { ps5RolesAplicados = true; try { MandosRoles.Aplica(); } catch (Exception ex) { Log.Error("Mandos: aplicar los roles", ex); } }
            // (2.2.43, RPINTEGRADO) con el menu de ajustes abierto el mando es de la app: a la PS5 le llega neutro (CePuentePs5 "silencio")
            if (RemotePlay.Integrado) PuentePs5.Silencio(ajustesAbierto);
            BateriaTick();   // (29-11, BateriaMandos.cs: el aviso de bateria baja; mira cada 5 s)
        }

        // ---- la pantalla ----
        static void Ps5MandosAbre()
        {
            btAuriOn = false;   // (2.1.1: una pantalla cada vez)
            ps5MandosOn = true; ps5ManSel = 0; ps5ManZona = 0; ps5ManPill = 0; ps5ManMsg = ""; manDibVista = 0; manDibTipo = 0;
            Ps5MandosRefresca();
        }

        // La lista de ahora; true = algo ha cambiado (hay que repintar). Un mando que no estaba antes de «Emparejar Bluetooth»: «Nuevo» y suena el exito
        static bool Ps5MandosRefresca()
        {
            List<MandoVisto> l = MandosLista.Lee();
            if (ps5ManBase != null)
                foreach (MandoVisto m in l)
                    if (!ps5ManBase.Contains(m.Id) && ps5ManNuevos.Add(m.Id)) SonidosMenu.Toca(Snd.Exito);
            ps5ManLista = l;
            if (ps5ManSel >= l.Count) ps5ManSel = Math.Max(0, l.Count - 1);
            StringBuilder sb = new StringBuilder(MandosRoles.App + "|" + ps5ManMsg);
            foreach (MandoVisto m in l) sb.Append('|').Append(m.Id).Append(m.Activo ? "*" : "").Append(m.Bateria).Append(m.Cargando ? "c" : "").Append(ps5ManNuevos.Contains(m.Id) ? "N" : "");
            sb.Append(ManDibFirma());   // (el dibujo del mando elegido: MandoDibujo.cs)
            string f = sb.ToString();
            bool cambio = f != ps5ManFirma;
            ps5ManFirma = f;
            return cambio;
        }

        static readonly string[] ManPills = { "app", "identificar", "bluetooth", "quitar", "otros" };

        static string ManPillTxt(int i)
        {
            switch (i)
            {
                case 0:
                    {
                        string a = MandosRoles.App;
                        bool sel = ps5ManSel >= 0 && ps5ManSel < ps5ManLista.Count && MandosRoles.EsDeLaApp(a, ps5ManLista[ps5ManSel].Id);
                        return sel ? Tx.T("Quitar de la app", "Remove from the app") : a == "" ? Tx.T("Usar para la app", "Use for the app") : Tx.T("Añadir a la app", "Add to the app");
                    }
                case 1: return Tx.T("Identificar", "Identify");
                case 2: return Tx.T("Emparejar Bluetooth", "Pair Bluetooth");
                case 4: return ManDibEjemploNombre();   // (1.3.13: el dibujo de otros mandos)
                default: return Tx.T("Quitar asignaciones", "Clear assignments");
            }
        }

        static string ManPillAyuda(int i)
        {
            switch (i)
            {
                case 0: return Tx.T("El mando elegido maneja el menú de ConsoleEnhancer, sus atajos y el modo PC. Puedes marcar varios: todos manejan la app. Si marcas alguno, los demás no.", "The picked controller drives ConsoleEnhancer's menu, its shortcuts and PC mode. You can mark several: they all drive the app. Once any is marked, the others do not.");
                case 1: return Tx.T("Hace vibrar un instante el mando elegido (los de Xbox / XInput) para saber cuál es.", "Makes the picked controller rumble for a moment (Xbox / XInput ones) so you know which it is.");
                case 2: return Tx.T("Busca aquí dentro: pon el mando en modo de emparejamiento y pulsa «Emparejar» en su fila de la pestaña Bluetooth; saldrá en esta lista como «Nuevo».", "Searches right here: put the controller in pairing mode and press \"Pair\" on its row in the Bluetooth tab; it shows up in this list as \"New\".");
                case 4: return Tx.T("Enseña el dibujo de otros mandos (DualSense, DualShock 4, Xbox, Pro de Switch, Joy-Con) con lo que haría cada botón. Pulsa para pasar al siguiente.", "Shows the drawing of other controllers (DualSense, DualShock 4, Xbox, Switch Pro, Joy-Con) with what each button would do. Press for the next one.");
                default: return Tx.T("La app vuelve a leer cualquier mando conectado al PC.", "The app reads any controller connected to the PC again.");
            }
        }

        // Ordenes con la pantalla abierta (todo el mando es suyo)
        void Ps5MandosOrden(AjOrden o)
        {
            int n = ps5ManLista.Count;
            switch (o)
            {
                case AjOrden.Arriba:
                    if (ps5ManZona == 1) { ps5ManZona = 0; ps5ManSel = Math.Max(0, n - 1); }
                    else if (ps5ManSel > 0) ps5ManSel--;
                    SonidosMenu.Toca(Snd.Mover);
                    break;
                case AjOrden.Abajo:
                    if (ps5ManZona == 0) { if (ps5ManSel < n - 1) ps5ManSel++; else ps5ManZona = 1; }
                    SonidosMenu.Toca(Snd.Mover);
                    break;
                case AjOrden.Izq: if (ps5ManZona == 1) { ps5ManPill = (ps5ManPill + ManPills.Length - 1) % ManPills.Length; SonidosMenu.Toca(Snd.Mover); } else if (ManDibCambia(-1)) SonidosMenu.Toca(Snd.Mover); break;
                case AjOrden.Der: if (ps5ManZona == 1) { ps5ManPill = (ps5ManPill + 1) % ManPills.Length; SonidosMenu.Toca(Snd.Mover); } else if (ManDibCambia(1)) SonidosMenu.Toca(Snd.Mover); break;
                case AjOrden.Ok:
                    if (ps5ManZona == 0) { ps5ManZona = 1; SonidosMenu.Toca(Snd.Aceptar); }
                    else Ps5ManHaz(ps5ManPill);
                    break;
                case AjOrden.Atras:
                    SonidosMenu.Toca(Snd.Atras);
                    if (ps5ManZona == 1) ps5ManZona = 0; else ps5MandosOn = false;
                    break;
            }
        }

        void Ps5ManHaz(int pill)
        {
            MandoVisto m = ps5ManSel >= 0 && ps5ManSel < ps5ManLista.Count ? ps5ManLista[ps5ManSel] : null;
            string app = MandosRoles.App;
            if (pill <= 1 && m == null) { ps5ManMsg = Tx.T("No hay ningún mando elegido", "No controller picked"); SonidosMenu.Toca(Snd.Error); return; }
            ps5ManNuevos.Remove(m != null ? m.Id : "");
            switch (pill)
            {
                case 0:
                    {
                        string nueva = MandosRoles.Alterna(app, m.Id);
                        MandosRoles.Pon(nueva);
                        int cuantos = MandosRoles.ListaApp(nueva).Count;
                        ps5ManMsg = nueva == "" ? Tx.T("La app vuelve a usar cualquier mando", "The app uses any controller again") :
                                    MandosRoles.EsDeLaApp(nueva, m.Id) ? Tx.T(m.Nombre + " maneja la app (" + cuantos + " en total)", m.Nombre + " drives the app (" + cuantos + " in total)") :
                                    Tx.T(m.Nombre + " ya no maneja la app", m.Nombre + " no longer drives the app");
                    }
                    SonidosMenu.Toca(Snd.Exito);
                    break;
                case 1:
                    if (m.Id.StartsWith("xi:", StringComparison.Ordinal)) { if (!ps5PruebaOn) PadHub.Shared.Identificar(int.Parse(m.Id.Substring(3), CultureInfo.InvariantCulture)); ps5ManMsg = Tx.T("Vibrando: " + m.Nombre, "Rumbling: " + m.Nombre); SonidosMenu.Toca(Snd.Aceptar); }
                    else { ps5ManMsg = Tx.T("Este mando no puede vibrar desde aquí", "This controller cannot rumble from here"); SonidosMenu.Toca(Snd.Error); }
                    break;
                case 2: Ps5ManBluetooth(); break;
                case 4: ManDibOtro(); SonidosMenu.Toca(Snd.Mover); break;
                default:
                    MandosRoles.Pon("");
                    ps5ManMsg = Tx.T("Asignaciones quitadas: la app usa cualquier mando", "Assignments cleared: the app uses any controller");
                    SonidosMenu.Toca(Snd.Atras);
                    break;
            }
            Ps5MandosRefresca();
        }

        // «Emparejar Bluetooth»: el gestor de la propia app (pestaña Bluetooth, BtNativo.cs): empieza a buscar y deja el foco en «Dispositivos»;
        // se apuntan los mandos de ahora y se vigila 3 minutos si sale uno nuevo (con el menu cerrado tambien). No se abre nada de Windows
        void Ps5ManBluetooth()
        {
            ps5ManBase = new HashSet<string>();
            foreach (MandoVisto m in ps5ManLista) ps5ManBase.Add(m.Id);
            string aviso = Tx.T("Mantén Share+PS (DualSense / DS4) o el botón de emparejar del mando hasta que parpadee y pulsa «Emparejar» en su fila",
                                "Hold Share+PS (DualSense / DS4) or the controller's pairing button until it blinks and press \"Pair\" on its row");
            ps5ManMsg = aviso;
            if (ps5PruebaOn) return;
            try { BtGestor.Fuente.Busca(true); }
            catch (Exception ex) { Log.Error("Mandos: buscar por Bluetooth", ex); ps5ManMsg = ex.Message; SonidosMenu.Toca(Snd.Error); return; }
            SonidosMenu.Toca(Snd.Aceptar);
            ps5BtHasta = DateTime.Now.AddMinutes(3);
            if (ps5BtTimer == null)
            {
                ps5BtTimer = new System.Windows.Forms.Timer { Interval = 2000 };
                ps5BtTimer.Tick += delegate { Ps5BtTick(); };
            }
            ps5BtTimer.Start();
            // de vuelta a la pestaña Bluetooth, con el foco en «Buscar dispositivos Bluetooth»
            ps5MandosOn = false;
            Ps5Dice(aviso);
            int i = AjNavegables().FindIndex(delegate(FilaAjuste x) { return x.Id == "btbuscar"; });
            if (i >= 0) { ajFoco = i; ajPie = -1; }
        }

        void Ps5BtTick()
        {
            if (DateTime.Now > ps5BtHasta || ps5ManBase == null) { ps5BtTimer.Stop(); return; }
            foreach (MandoVisto m in MandosLista.Lee())
                if (!ps5ManBase.Contains(m.Id) && ps5ManNuevos.Add(m.Id))
                {
                    ps5BtTimer.Stop();
                    SonidosMenu.Toca(Snd.Exito);
                    AjAvisoFuera();
                    AjAvisar(Tx.T("Mando nuevo: " + m.Nombre + ". Ábrelo en Bluetooth > Mandos", "New controller: " + m.Nombre + ". Open it in Bluetooth > Controllers"), false);
                    return;
                }
        }

        // ================================================================== dibujo
        static void ManEtiqueta(Graphics g, ref float xr, RectangleF fila, string t, Color c, bool lleno, Font f, float u, Color oscuro)
        {
            float w = Ps5Ancho(g, t, f) + 26 * u, h = 28 * u;
            RectangleF r = new RectangleF(xr - w, fila.Y + (fila.Height - h) / 2, w, h);
            if (lleno) MenuEstilo.Relleno(g, r, h / 2, c);
            else MenuEstilo.Caja(g, r, h / 2, MenuEstilo.Con(c, 28), MenuEstilo.Con(c, 200), u);
            MenuEstilo.Escribe(g, t, f, lleno ? oscuro : c, new RectangleF(r.X - 4 * u, r.Y, r.Width + 8 * u, r.Height - 1 * u), StringAlignment.Center);
            xr = r.X - 8 * u;
        }

        static void Ps5DibujaMandos(Graphics g, RectangleF area, float u, Font fFila, Font fChipSel, Font fNota, Font fPista, Color acc, Color txt, Color det, Color oscuro)
        {
            Color amber = MenuEstilo.Ambar, verde = MenuEstilo.Verde;
            MenuEstilo.Caja(g, area, 20 * u, MenuEstilo.Blanco(11), MenuEstilo.Blanco(28), u);
            StringFormat izq = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            Font fTit = PrismaUi.TitleFont(22 * u);
            try
            {
                string app = MandosRoles.App;
                float pad = 22 * u, x0 = area.X + pad, w = area.Width - 2 * pad, y = area.Y + 14 * u;
                MenuEstilo.Icono(g, "mando", new RectangleF(x0, y + 2 * u, 28 * u, 28 * u), acc);
                using (SolidBrush b = new SolidBrush(acc)) g.DrawString(Tx.T("Mandos", "Controllers"), fTit, b, new RectangleF(x0 + 38 * u, y, w - 38 * u, 32 * u), izq);
                y += 36 * u;
                // el rol de ahora
                string nApp = app == "" ? Tx.T("cualquiera", "any") : MandosRoles.NombresApp(ps5ManLista, app) != "" ? MandosRoles.NombresApp(ps5ManLista, app) : Tx.T("desconectado", "disconnected");
                MenuEstilo.EscribeAjustado(g, (MandosRoles.ListaApp(app).Count > 1 ? Tx.T("Mandos de la app: ", "App controllers: ") : Tx.T("Mando de la app: ", "App controller: ")) + nApp, false, 18, 14, txt, new RectangleF(x0, y, w, 28 * u), StringAlignment.Near, u);
                y += 34 * u;
                // espacio: el aviso, las pastillas y la ayuda, abajo
                float hAviso = 30 * u, hPill = 46 * u, hAyuda = 28 * u, gap = 10 * u;
                float libre = area.Bottom - 12 * u - (hAviso + hPill + hAyuda + 3 * gap) - y;
                float rh = 50 * u;
                int filas = Math.Max(1, Math.Min(3, (int)(libre / (rh + 6 * u))));   // (tres como mucho: debajo, el dibujo del mando elegido)
                int n = ps5ManLista.Count, ini = Math.Max(0, Math.Min(ps5ManSel - filas + 1, n - filas));
                if (n == 0)
                    MenuEstilo.EscribeAjustado(g, Tx.T("No veo ningún mando: conecta uno por USB o emparéjalo por Bluetooth (botón de abajo)", "I see no controller: plug one in by USB or pair it by Bluetooth (button below)"), false, 18, 13, Color.FromArgb(210, det), new RectangleF(x0, y, w, rh), StringAlignment.Near, u);
                for (int i = ini; i < n && i < ini + filas; i++)
                {
                    MandoVisto m = ps5ManLista[i];
                    RectangleF fr = new RectangleF(x0, y + (i - ini) * (rh + 6 * u), w, rh);
                    bool sel = ps5ManZona == 0 && i == ps5ManSel, marca = i == ps5ManSel;
                    if (sel) MenuEstilo.Foco(g, fr, 14 * u, u);
                    else MenuEstilo.Caja(g, fr, 14 * u, MenuEstilo.Blanco(marca ? 30 : 14), marca ? MenuEstilo.Con(acc, 170) : MenuEstilo.Blanco(26), u);
                    RectangleF ic = new RectangleF(fr.X + 12 * u, fr.Y + (rh - 38 * u) / 2, 38 * u, 38 * u);
                    MenuEstilo.Relleno(g, ic, 11 * u, sel ? acc : MenuEstilo.Blanco(20));
                    MenuEstilo.Icono(g, "mando", RectangleF.Inflate(ic, -6 * u, -6 * u), sel ? oscuro : txt);
                    float xr = fr.Right - 16 * u;
                    if (ps5ManNuevos.Contains(m.Id)) ManEtiqueta(g, ref xr, fr, Tx.T("Nuevo", "New"), verde, true, fNota, u, oscuro);
                    if (m.Activo) ManEtiqueta(g, ref xr, fr, Tx.T("Este mando", "This controller"), acc, false, fNota, u, oscuro);
                    if (MandosRoles.EsDeLaApp(app, m.Id)) ManEtiqueta(g, ref xr, fr, Tx.T("App", "App"), acc, true, fNota, u, oscuro);
                    // (29-11, BATERIA) con su icono de pila (y rayo si carga) delante del texto; DualSense / DualShock 4 / Switch: del informe del mando
                    string bt = BateriaTexto.De(m);
                    string sub = m.Conexion + (bt.Length > 0 ? " · " + (m.Bateria >= 0 ? Tx.T("batería ", "battery ") : "") + bt : "");
                    MenuEstilo.EscribeAjustado(g, m.Nombre, sel, 20, 16, txt, new RectangleF(fr.X + 64 * u, fr.Y, xr - fr.X - 68 * u, 28 * u), StringAlignment.Near, u);
                    float xs = fr.X + 64 * u;
                    if (m.Bateria >= 0) { BateriaTexto.Icono(g, new RectangleF(xs, fr.Y + 29 * u, 26 * u, 16 * u), m.Bateria, m.Cargando, sel ? MenuEstilo.Blanco(225) : Color.FromArgb(220, det)); xs += 32 * u; }
                    MenuEstilo.EscribeAjustado(g, sub, false, 15, 13, sel ? MenuEstilo.Blanco(215) : Color.FromArgb(200, det), new RectangleF(xs, fr.Y + 26 * u, xr - xs - 4 * u, 22 * u), StringAlignment.Near, u);
                }
                if (n > filas)
                    MenuEstilo.Escribe(g, (ini + 1) + "–" + Math.Min(n, ini + filas) + " / " + n, fPista, Color.FromArgb(180, det), new RectangleF(area.Right - 142 * u, area.Y + 18 * u, 120 * u, 26 * u), StringAlignment.Far);
                // el aviso de lo que implica la asignacion
                float ya = area.Bottom - 12 * u - hAyuda - gap - hPill - gap - hAviso;
                // el dibujo del mando elegido con lo que hace cada boton (MandoDibujo.cs)
                float yd = y + Math.Max(1, Math.Min(n, filas)) * (rh + 6 * u) + 2 * u;
                MandoVisto ejemplo = ManDibEjemplo();
                if (ejemplo != null) ManDibTarjeta(g, new RectangleF(x0, yd, w, ya - 4 * u - yd), u, ejemplo, ps5ManZona == 0);
                else if (ps5ManSel >= 0 && ps5ManSel < n) ManDibTarjeta(g, new RectangleF(x0, yd, w, ya - 4 * u - yd), u, ps5ManLista[ps5ManSel], ps5ManZona == 0);
                else manDibVistas = false;
                bool falta = app != "" && MandosRoles.NombresApp(ps5ManLista, app) == "";
                string aviso; Color ca;
                if (falta) { aviso = Tx.T("Mando de la app desconectado", "App controller disconnected"); ca = amber; }
                else if (ps5ManMsg.Length > 0) { aviso = ps5ManMsg; ca = acc; }
                else if (app == "") { aviso = Tx.T("Sin asignar: la app lee cualquier mando conectado al PC", "Not assigned: the app reads any controller connected to the PC"); ca = Color.FromArgb(215, det); }
                else { aviso = Tx.T("Solo los mandos marcados manejan la app", "Only the marked controllers drive the app"); ca = verde; }
                MenuEstilo.EscribeAjustado(g, aviso, false, 18, 13, ca, new RectangleF(x0, ya, w, hAviso), StringAlignment.Near, u);
                // las pastillas
                float yp = ya + hAviso + gap;
                Font fp = fChipSel;
                float tot = 0;
                for (int i = 0; i < ManPills.Length; i++) tot += Ps5Ancho(g, ManPillTxt(i), fp) + 38 * u + 10 * u;
                if (tot > w) { fp = fNota; tot = 0; for (int i = 0; i < ManPills.Length; i++) tot += Ps5Ancho(g, ManPillTxt(i), fp) + 28 * u + 10 * u; }
                float xp = x0 + Math.Max(0, (w - tot + 10 * u) / 2);
                for (int i = 0; i < ManPills.Length; i++)
                {
                    float pw = Ps5Ancho(g, ManPillTxt(i), fp) + (fp == fChipSel ? 38 : 28) * u;
                    RectangleF pr = new RectangleF(xp, yp, pw, hPill);
                    bool foco = ps5ManZona == 1 && i == ps5ManPill;
                    if (foco) { MenuEstilo.Anillo(g, pr, 12 * u, u); MenuEstilo.Relleno(g, pr, 12 * u, acc); }
                    else MenuEstilo.Caja(g, pr, 12 * u, i == ps5ManPill ? MenuEstilo.Con(acc, 62) : MenuEstilo.Blanco(18), i == ps5ManPill ? MenuEstilo.Con(acc, 220) : MenuEstilo.Blanco(60), u);
                    MenuEstilo.Escribe(g, ManPillTxt(i), fp, foco ? oscuro : txt, new RectangleF(pr.X - 4 * u, pr.Y, pr.Width + 8 * u, pr.Height - 1 * u), StringAlignment.Center);
                    xp += pw + 10 * u;
                }
                MenuEstilo.EscribeAjustado(g, ManPillAyuda(ps5ManPill), false, 17, 13, Color.FromArgb(205, det), new RectangleF(x0, area.Bottom - 12 * u - hAyuda, w, hAyuda), StringAlignment.Near, u);
            }
            finally { izq.Dispose(); fTit.Dispose(); }
        }
    }
}
