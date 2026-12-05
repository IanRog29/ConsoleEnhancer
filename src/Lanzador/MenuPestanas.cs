// MenuPestanas.cs - (2.1.0) Lo comun de las pestañas del menu de ajustes, que vivia en MenuMandoPs5.cs (quitado con el puente de mando de la
// PS5 / Remote Play: el mando conectado a la consola tiene mucha menos latencia que pasando por el PC y el puente).
// Quedan dos pestañas: «Ajustes» (0) y «Bluetooth» (PagBt = 1, MenuBluetooth.cs). Dentro de un juego salen las dos (L1/R1 o LB/RB, o Tab,
// cambian de una a otra; cada pestaña recuerda su fila); en el menu principal de la consola solo la de Bluetooth.
//   - La tira de pestañas, la tarjeta de estado (la de Bluetooth), las pastillas de accion y la tarjeta "Cómo se hace".
//   - Los mensajes de la pestaña (Ps5Dice...: los nombres se quedan como estaban; los usan MenuBluetooth.cs y MenuMandos.cs).
//   - De-Vignette (pestaña de Ajustes): "Aplicar" lo guarda (games\mando_ps5.txt, de_vignette=; el mismo fichero de antes para no perderlo) y,
//     si solo cambia eso, el motor lo coge en marcha (DvSoloEsto, como Enhanced RT).
//   - La prueba del menu a PNG (--test-menu-png).
// C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    // De-Vignette: lo elegido en el menu (antes en PuentePs5.cs, en el mismo fichero)
    static class DeVignette
    {
        static KvArchivo kv { get { return MenuGuardado.MandoPs5; } }
        public static bool On { get { return kv.Get("de_vignette", "0") == "1"; } }
        public static void Pon(bool on) { kv.Set("de_vignette", on ? "1" : "0"); }
        // Lo que va al motor (EngineLive / base.ini)
        public static string LiveArgs() { return " de_vignette=" + (On ? "1" : "0"); }
    }

    // (2.2.0, el usuario: "añade en el menu de ajustes una opcion para subir o bajar el volumen de la app") el volumen del sonido de la
    // consola que pasa por la app (el proceso de sonido del motor, src\Motor\Audio\AudioMain.cs): 0-150 %, guardado como De-Vignette
    // (games\mando_ps5.txt, audio_volumen=) y aplicado en marcha por la tuberia del sonido (AudioLink: set_property volume)
    static class VolumenConsola
    {
        static KvArchivo kv { get { return MenuGuardado.MandoPs5; } }
        public static readonly int[] Pasos = { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150 };
        public static int Pct
        {
            get
            {
                int n;
                if (!int.TryParse(kv.Get("audio_volumen", "100"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n)) n = 100;
                return Math.Max(0, Math.Min(150, n));
            }
        }
        public static void Pon(int pct) { kv.Set("audio_volumen", Math.Max(0, Math.Min(150, pct)).ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        // Para el argumento del proceso de sonido (audio_volumen=1.00)
        public static string Ganancia() { return (Pct / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }
    }

    partial class TrayApp
    {
        // (2.2.0) la fila del volumen (seccion Aplicacion de la pestaña de Ajustes)
        FilaAjuste VolFila()
        {
            FilaAjuste f = new FilaAjuste { Id = "vol", Nombre = Tx.T("Volumen de la consola", "Console volume"), Pagina = PagSon, Carrusel = true };   // (2.2.1: en la pestaña Sonido)
            List<string> v = new List<string>(), t = new List<string>();
            foreach (int p in VolumenConsola.Pasos) { v.Add(p.ToString(System.Globalization.CultureInfo.InvariantCulture)); t.Add(p == 0 ? Tx.T("Silencio", "Mute") : p + " %"); }
            int ahora = VolumenConsola.Pct;
            int mejor = 0;
            for (int i = 0; i < VolumenConsola.Pasos.Length; i++) if (Math.Abs(VolumenConsola.Pasos[i] - ahora) < Math.Abs(VolumenConsola.Pasos[mejor] - ahora)) mejor = i;
            string s = v[mejor];
            f.Poner(v, t, s, s);
            return f;
        }

        void VolAplicar()
        {
            FilaAjuste f = AjFila("vol");
            int n;
            if (f != null && f.Cambiada && int.TryParse(f.Val, out n))
            {
                VolumenConsola.Pon(n);
                if (RemotePlay.Integrado) PuentePs5.Volumen(RemotePlay.VolumenPct());   // (2.2.43: el sonido del Remote Play integrado)
                Log.Write("Volumen de la consola: " + n + " % (menu de ajustes; al sonido en marcha)");
            }
        }

        // Solo ha cambiado el volumen (y quiza De-Vignette): nada que reabrir; el sonido lo coge en marcha (AudioLink, cada segundo)
        bool VolSoloEsto(HashSet<string> cambiadas)
        {
            if (!cambiadas.Contains("vol")) return false;
            foreach (string id in cambiadas) if (id != "vol" && id != "de_vignette") return false;
            VolAplicar();
            if (cambiadas.Contains("de_vignette")) { DvAplicar(); ThreadPool.QueueUserWorkItem(delegate { try { SyncEngine(); } catch (Exception ex) { Log.Error("Menu de ajustes: De-Vignette al motor", ex); } }); }
            return true;
        }

        static string ps5Msg = "";
        static bool ps5MsgMal;                                   // el mensaje es un fallo (ambar)
        static DateTime ps5MsgEn = DateTime.MinValue;
        // pruebas (AjPruebaPng): sin tocar nada de fuera
        static bool ps5PruebaOn;

        static void Ps5Dice(string t) { ps5Msg = t; ps5MsgMal = false; ps5MsgEn = DateTime.Now; }
        static void Ps5DiceMal(string t) { ps5Msg = t; ps5MsgMal = true; ps5MsgEn = DateTime.Now; }
        static bool Ps5MsgVigente() { return ps5Msg.Length > 0 && (DateTime.Now - ps5MsgEn).TotalSeconds < 45; }

        // El nombre del boton A de este mando (× en el de PlayStation)
        static string Ps5NomA()
        {
            PadKind k = PadKind.XInput;
            try { k = PadHub.Shared.MainKind; } catch { }
            try { return BotonesCe.NombreBoton(k, PadBtn.A); } catch { return "A"; }
        }

        // Lo que hace falta repintar aunque el modelo no cambie (un mensaje que caduca, lo de Bluetooth)
        static string Ps5PintaFirma()
        {
            return (Ps5MsgVigente() ? ps5Msg : "") + ConFirmaExtra();
        }

        // AjustesModelo: la fila de De-Vignette (pestaña de Ajustes; en el menu de la consola no hay imagen que ajustar)
        FilaAjuste[] DvFilas()
        {
            // (2.2.1, el usuario: "que se pueda subir y bajar el volumen tambien en el menu de inicio de las consolas") en el HOME solo el
            // volumen (el sonido de la consola pasa igual por la app; De-Vignette no: no hay imagen de juego que ajustar)
            // (2.2.1, despues: "el audio no tiene por que ser Bluetooth") el volumen va en su propia pestaña, «Sonido» (PagSon), en un juego
            // y en el menu de inicio de la consola; se sigue aplicando al momento (VolSoloEsto)
            if (Ps5EnHome()) return new[] { VolFila(), SalirFila() };
            FilaAjuste dv = new FilaAjuste { Id = "de_vignette", Nombre = "De-Vignette", Pagina = 0 };
            string d1 = !ps5PruebaOn && DeVignette.On ? "1" : "0";
            dv.Poner(SiNo(), SiNoTxt(), d1, d1);
            return new[] { dv, VolFila(), SalirFila() };
        }

        // (2.2.30, el usuario: "el boton de cerrar console enhancer metelo con sonido en un apartado") «Cerrar la app» como fila de la pestaña
        // Sonido, debajo del volumen (antes, el tercer boton del pie). A dos veces (la primera pide confirmarlo, AjSalir); Start / F10 siguen
        const string SalirId = "salir_app";
        static FilaAjuste SalirFila()
        {
            FilaAjuste f = new FilaAjuste { Id = SalirId, Nombre = Tx.T("Cerrar Console Enhancer", "Close Console Enhancer"), Boton = true, Pagina = PagSon };
            f.Poner(new List<string> { "salir" }, new List<string> { Tx.T("Cerrar la app", "Close the app") }, "salir", "salir");
            return f;
        }

        // ¿se esta en el menu principal de la consola (sin juego)? curGame es null o el perfil unico "Consola" ahi; HomeNative = el HOME a 4K nativo
        bool Ps5EnHome() { return ps5PruebaOn ? ajEnHome : InHome; }

        // ¿se abre el menu de ajustes en el menu de la consola? Si: con la pestaña Bluetooth (antes, solo con el puente instalado, que se
        // empaquetaba siempre)
        bool Ps5HomeAbre() { return true; }
        bool ajEnHome;   // el menu abierto ahora se abrio en el menu de la consola

        // AjPonerEstado: lo guardado con "Aplicar" (solo lo que ha cambiado)
        void DvAplicar()
        {
            FilaAjuste f = AjFila("de_vignette");
            if (f != null && f.Cambiada) { DeVignette.Pon(f.Val == "1"); Log.Write("De-Vignette: " + (f.Val == "1" ? "encendido" : "apagado") + " (menu de ajustes)"); }
        }

        // AjustesAplicar: solo ha cambiado De-Vignette: sin reabrir la imagen, el motor lo coge en marcha (como Enhanced RT)
        bool DvSoloEsto(HashSet<string> cambiadas)
        {
            if (cambiadas.Count == 0) return false;
            foreach (string id in cambiadas) if (id != "de_vignette") return false;
            DvAplicar();
            ThreadPool.QueueUserWorkItem(delegate { try { SyncEngine(); } catch (Exception ex) { Log.Error("Menu de ajustes: De-Vignette al motor", ex); } });
            return true;
        }

        // ================================================================== dibujo

        static float Ps5Ancho(Graphics g, string t, Font f)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces })
                return g.MeasureString(t, f, 2000, sf).Width;
        }

        // La tira de pestañas, a todo lo ancho debajo del titulo (sola = sin la de Ajustes ni los botones, en el menu de la consola)
        static void Ps5DibujaPestanas(Graphics g, RectangleF panel, float u, int pag, bool sola, bool[] cambios, Font fN, Font fSel, Font fTecla,
                                      Color acc, Color txt, Color det, Color oscuro, PadKind k)
        {
            string[] nom = ConNombresPestanas();   // (2.1.0: dos pestañas, Ajustes y Bluetooth)
            int total = nom.Length;
            float h = 50 * u, y0 = panel.Y + 100 * u, kh = 30 * u;
            int ini = sola ? PagBt : 0, n = total - ini;
            float x = panel.X + 32 * u, xr = panel.Right - 32 * u;
            if (n > 1)   // (2.2.1: en el menu de la consola tambien hay dos, Bluetooth y Sonido)
            {
                string lb = "LB", rb = "RB";
                try { lb = BotonesCe.NombreBoton(k, PadBtn.LB); rb = BotonesCe.NombreBoton(k, PadBtn.RB); } catch { }
                float lw = MenuEstilo.AnchoTecla(g, lb, fTecla, u), rw = MenuEstilo.AnchoTecla(g, rb, fTecla, u);
                MenuEstilo.Tecla(g, new RectangleF(x, y0 + (h - kh) / 2, lw, kh), lb, fTecla, u);
                MenuEstilo.Tecla(g, new RectangleF(xr - rw, y0 + (h - kh) / 2, rw, kh), rb, fTecla, u);
                x += lw + 14 * u; xr -= rw + 14 * u;
            }
            RectangleF cont = new RectangleF(x, y0, xr - x, h);
            MenuEstilo.Caja(g, cont, 15 * u, Color.FromArgb(120, 4, 7, 13), MenuEstilo.Blanco(28), u);
            float w = (cont.Width - 8 * u) / n;
            for (int i = ini; i < total; i++)
            {
                RectangleF tr = new RectangleF(cont.X + 4 * u + (i - ini) * w, y0 + 4 * u, w, h - 8 * u);
                AjZona(tr, ZonaPest, null, i);   // (2.2.28: el raton)
                bool act = i == pag;
                if (act)
                {
                    MenuEstilo.Caja(g, tr, 12 * u, MenuEstilo.Blanco(38), MenuEstilo.Blanco(96), u);
                    MenuEstilo.Relleno(g, new RectangleF(tr.X + tr.Width / 2 - 34 * u, tr.Bottom - 3 * u, 68 * u, 5 * u), 2.5f * u, acc);
                }
                else if (i > ini && i - 1 != pag)
                    using (Pen p = new Pen(MenuEstilo.Blanco(30), MenuEstilo.Raya(1f, u))) g.DrawLine(p, tr.X, tr.Y + 9 * u, tr.X, tr.Bottom - 9 * u);
                bool cambio = i < cambios.Length && cambios[i];
                float ico = 22 * u, dot = cambio ? 20 * u : 0;
                float letra = 20 * u, tw;
                using (Font fm = act ? PrismaUi.TitleFont(letra) : PrismaUi.BodyFont(letra)) tw = Math.Min(g.MeasureString(nom[i], fm).Width + 2 * u, tr.Width - ico - dot - 30 * u);
                float cx = tr.X + (tr.Width - ico - 8 * u - tw - dot) / 2, cy = tr.Y + tr.Height / 2;
                MenuEstilo.Icono(g, i == 0 ? "ajustes" : i == PagSon ? "altavoz" : "bluetooth",new RectangleF(cx, cy - ico / 2, ico, ico), act ? acc : MenuEstilo.Con(det, 175));
                MenuEstilo.EscribeAjustado(g, nom[i], act, 20, 15, act ? txt : det, new RectangleF(cx + ico + 8 * u, tr.Y, tw, tr.Height - 2 * u), StringAlignment.Near, u);
                if (cambio) using (SolidBrush db = new SolidBrush(acc)) g.FillEllipse(db, cx + ico + 8 * u + tw + 7 * u, cy - 4.5f * u, 9 * u, 9 * u);
            }
        }

        // La tarjeta de estado (la de Bluetooth): el logo con el radar y la frase; debajo, lo ultimo que se ha hecho
        static void Ps5DibujaEstado(Graphics g, RectangleF fr, float u, Font fTxt, Font fMsg, Color txt, Color acc, string id)
        {
            string frase, msg; Color dc; bool malo;
            ConTarjeta(id, out frase, out dc, out msg, out malo);
            MenuEstilo.Caja(g, fr, 14 * u, MenuEstilo.Con(dc, 28), MenuEstilo.Con(dc, 120), u);
            float cx = fr.X + 34 * u, cy = fr.Y + fr.Height / 2;
            if (id == "btestado") BtDibujaRadar(g, fr, cx, cy, u, dc);   // (1.3.13: el logo de Bluetooth, con ondas mientras busca, y la barra del tiempo)
            else
            {
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(56, dc))) g.FillEllipse(gb, cx - 16 * u, cy - 16 * u, 32 * u, 32 * u);
                using (SolidBrush db = new SolidBrush(dc)) g.FillEllipse(db, cx - 7.5f * u, cy - 7.5f * u, 15 * u, 15 * u);
            }
            float xt = fr.X + 70 * u, wAll = fr.Right - 20 * u - xt;
            // con un mensaje (lo ultimo que se ha hecho, o por que ha fallado): dos lineas; la frase del estado arriba y el mensaje debajo
            if (msg.Length > 0)
            {
                float y0 = id == "btestado" ? fr.Y + 7 * u : fr.Y;   // (1.3.13: la de Bluetooth es mas alta: sitio para la barra del tiempo)
                MenuEstilo.EscribeAjustado(g, frase, true, 20, 16, txt, new RectangleF(xt, y0 + 1 * u, wAll, 27 * u), StringAlignment.Near, u);
                if (id == "btestado")   // (en dos lineas si hace falta: el motivo de un fallo y que hacer)
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit })
                    using (SolidBrush b = new SolidBrush(malo ? MenuEstilo.Ambar : acc))
                        g.DrawString(msg, fMsg, b, new RectangleF(xt, y0 + 29 * u, wAll, fr.Bottom - y0 - 36 * u), sf);
                else MenuEstilo.Escribe(g, msg, fMsg, malo ? MenuEstilo.Ambar : acc, new RectangleF(xt, y0 + 27 * u, wAll, fr.Height - 28 * u), StringAlignment.Near);
            }
            else MenuEstilo.EscribeAjustado(g, frase, true, 21, 16, txt, new RectangleF(xt, fr.Y, wAll, fr.Height - 2 * u), StringAlignment.Near, u);
        }

        // Una fila de botones (acciones): el elegido, relleno si la fila esta enfocada. Devuelve donde empiezan
        static float Ps5DibujaBoton(Graphics g, FilaAjuste f, RectangleF vr, float u, bool sel, Font fChip, Font fChipSel, Color acc, Color txt, Color det, Color oscuro, List<string> txts = null)
        {
            List<string> ft = txts ?? f.Txts;   // (2.2.30: «Cerrar la app» armado dice "¿Cerrar? Otra vez" sin tocar la fila)
            float ch = 42 * u, gap = 10 * u;
            int n = f.Vals.Count;
            float[] ws = new float[n];
            float total = 0;
            for (int i = 0; i < n; i++) { ws[i] = Math.Max(118 * u, MenuEstilo.Mide(g, ft[i], i == f.Sel ? fChipSel : fChip) + 46 * u); total += ws[i]; }
            float huecos = Math.Max(0, n - 1) * gap;
            if (total + huecos > vr.Width) { float k = (vr.Width - huecos) / total; for (int i = 0; i < n; i++) ws[i] *= k; total *= k; }
            total += huecos;
            float x0 = vr.Right - total, x = x0, y = vr.Y + (vr.Height - ch) / 2;
            for (int i = 0; i < n; i++)
            {
                RectangleF r = new RectangleF(x, y, ws[i], ch);
                AjZonaCelda(f, r, i);   // (2.2.28: el raton)
                bool es = i == f.Sel;
                if (es && sel) MenuEstilo.Relleno(g, r, 12 * u, acc);
                else MenuEstilo.Caja(g, r, 12 * u, es ? MenuEstilo.Blanco(30) : sel ? Color.FromArgb(150, 4, 7, 13) : Color.FromArgb(105, 4, 7, 13),
                                     es ? MenuEstilo.Con(acc, 180) : MenuEstilo.Blanco(sel ? 70 : 48), u);
                Color tc = es && sel ? oscuro : es ? txt : sel ? MenuEstilo.Blanco(225) : MenuEstilo.Con(det, 225);
                MenuEstilo.EscribeAjustado(g, ft[i], es, (es ? fChipSel : fChip).Size / u, 13, tc, new RectangleF(r.X, r.Y, r.Width, r.Height - 1 * u), StringAlignment.Center, u);
                x += ws[i] + gap;
            }
            return x0;
        }

        // La tarjeta "Cómo se hace": un icono, el titulo y la guia de la fila enfocada (ajustada a lo ancho; si no cabe, letra algo menor)
        static void Ps5DibujaGuia(Graphics g, RectangleF r, float u, string texto, Font fTitulo, Color acc, Color txt, string titulo = null, string icono = null)
        {
            MenuEstilo.Caja(g, r, 18 * u, MenuEstilo.Blanco(13), MenuEstilo.Blanco(28), u);
            MenuEstilo.Relleno(g, new RectangleF(r.X, r.Y + 18 * u, 5 * u, r.Height - 36 * u), 2.5f * u, acc);
            RectangleF ic = new RectangleF(r.X + 20 * u, r.Y + 10 * u, 30 * u, 30 * u);
            MenuEstilo.Relleno(g, ic, 15 * u, MenuEstilo.Con(acc, 46));
            MenuEstilo.Icono(g, icono ?? "info", RectangleF.Inflate(ic, -5.5f * u, -5.5f * u), acc);
            MenuEstilo.Escribe(g, titulo ?? Tx.T("Cómo se hace", "How to"), fTitulo, acc, new RectangleF(ic.Right + 12 * u, ic.Y, r.Right - ic.Right - 28 * u, ic.Height - 1 * u), StringAlignment.Near);
            RectangleF tr = new RectangleF(r.X + 22 * u, r.Y + 44 * u, r.Width - 40 * u, r.Height - 48 * u);
            // (1.3.12) los pasos numerados, cada uno en su linea: se leen desde el sofa
            texto = System.Text.RegularExpressions.Regex.Replace(texto ?? "", @" (?=[2-9]\) )", "\n");
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord })
            {
                float tam = 18.5f * u;
                Font fc = PrismaUi.BodyFont(tam);
                try
                {
                    while (tam > 12.5f * u && g.MeasureString(texto, fc, (int)tr.Width, sf).Height > tr.Height)
                    {
                        tam -= 0.5f * u;
                        Font nf = PrismaUi.BodyFont(tam);
                        fc.Dispose(); fc = nf;
                    }
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(236, txt))) g.DrawString(texto, fc, b, tr, sf);
                }
                finally { fc.Dispose(); }
            }
        }

        // ================================================================== prueba: el menu a PNG (--test-menu-png=<carpeta>, sin mostrar nada)
        // Pinta cada caso en la superficie propia de la ventana y la guarda.
        internal static void MenuPng(string dir) { new TrayApp(new Config(), true).AjPruebaPng(dir); }
        public void AjPruebaPng(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            ps5PruebaOn = true; SonidosMenu.Mudo = true;
            MandosLista.Proveedor = delegate ()
            {
                return new List<MandoVisto>
                {
                    new MandoVisto { Id = "xi:0", Nombre = Tx.T("Mando Xbox", "Xbox controller"), Conexion = "XInput 1", Bateria = 60, Activo = true, Tipo = PadKind.XInput },
                    new MandoVisto { Id = "hid:ds", Nombre = "DualSense", Conexion = "Bluetooth", Bateria = -1, Tipo = PadKind.DualSense },
                    new MandoVisto { Id = "hid:pro", Nombre = "Pro Controller", Conexion = "USB", Bateria = -1, Tipo = PadKind.SwitchPro },
                };
            };
            VentanaAjustes.Prueba = true;
            ajFilas = new List<FilaAjuste>();
            try
            {
                float[] escalas = { 2f, 1f };
                foreach (float esc in escalas)
                {
                    VentanaAjustes.UPrueba = esc;
                    VentanaAjustes.PantallaAltoPrueba = (int)(1080 * esc);
                    string sx = esc == 1f ? "1080" : "2160";
                    // --- en un juego
                    ajEnHome = false;
                    AjPruebaCaso(dir, "juego_ajustes_" + sx, 0, "cap", "");
                    AjPruebaCaso(dir, "juego_devignette_" + sx, 0, "de_vignette", "");
                    AjPruebaCaso(dir, "juego_bluetooth_" + sx, PagBt, "btbuscar", "");
                    ps5Msg = "";
                    ps5ManBase = null; ps5ManNuevos.Clear(); ps5ManMsg = ""; ps5ManSel = 0; ps5ManZona = 0; ps5ManPill = 0;
                    MandosRoles.Pon(""); Ps5MandosRefresca();
                    AjPruebaCaso(dir, "mandos_lista_" + sx, PagBt, "btmandos", "man");
                    MandosRoles.Pon("xi:0"); ps5ManSel = 0; ps5ManPill = 0; Ps5MandosRefresca();
                    AjPruebaCaso(dir, "mandos_mismo_" + sx, PagBt, "btmandos", "man");
                    MandosRoles.Pon(""); ps5ManNuevos.Add("hid:ds"); ps5ManSel = 1; ps5ManPill = 2; Ps5MandosRefresca();
                    AjPruebaCaso(dir, "mandos_nuevo_" + sx, PagBt, "btmandos", "man");
                    ps5ManNuevos.Clear(); MandosRoles.Pon(""); ps5ManZona = 0; Ps5MandosRefresca();
                    ps5MandosOn = false;
                }
                // --- el menu de la consola: solo la pestaña Bluetooth
                ajEnHome = true;
                foreach (float esc in escalas)
                {
                    VentanaAjustes.UPrueba = esc;
                    VentanaAjustes.PantallaAltoPrueba = (int)(1080 * esc);
                    AjPruebaCaso(dir, "consola_" + (esc == 1f ? "1080" : "2160"), PagBt, "btbuscar", "");
                    AjPruebaCaso(dir, "consola_sonido_" + (esc == 1f ? "1080" : "2160"), PagSon, "vol", "");   // (2.2.1: la pestaña Sonido)
                }
                ajEnHome = false;
                VentanaAjustes.UPrueba = 1f; VentanaAjustes.PantallaAltoPrueba = 1080;
                AjPruebaCaso(dir, "juego_sonido_1080", PagSon, "vol", "");
            }
            finally { ps5PruebaOn = false; VentanaAjustes.Prueba = false; VentanaAjustes.UPrueba = 0; VentanaAjustes.PantallaAltoPrueba = 0; ps5MandosOn = false; SonidosMenu.Mudo = false; MandosLista.Proveedor = null; }
        }

        void AjPruebaCaso(string dir, string nombre, int pagina, string foco, string edita)
        {
            // las filas de Ajustes de juguete (las de verdad salen de AjustesModelo, que necesita la app) y las de Bluetooth, las de verdad
            ajFilas.Clear();
            if (!ajEnHome)
            {
                FilaAjuste cap = new FilaAjuste { Id = "cap", Nombre = Tx.T("Captura", "Capture") };
                cap.Poner(new List<string> { "1280x720", "1920x1080", "2560x1440", "3840x2160" }, new List<string> { "720p", "1080p", "1440p", "4K" }, "1920x1080", "1920x1080");
                FilaAjuste mo = new FilaAjuste { Id = "modo", Nombre = Tx.T("Modo", "Mode") };
                mo.Poner(new List<string> { "30", "40", "60", "120" }, new List<string> { "30 fps", "40 fps", "60 fps", "120 fps" }, "60", "30");
                FilaAjuste fg = new FilaAjuste { Id = "fg", Nombre = Tx.T("Generación de fotogramas", "Frame generation") };
                fg.Poner(SiNo(), SiNoTxt(), "1", "1");
                FilaAjuste tipo = new FilaAjuste { Id = "tipo", Nombre = Tx.T("Tipo de generación", "Frame generation type"), Carrusel = true };
                tipo.Poner(new List<string> { "a", "b", "c" }, new List<string> { "Enhanced FG", "Smooth Motion", "FSR 3 FG" }, "a", "a");
                FilaAjuste d5 = new FilaAjuste { Id = "d5", Nombre = "DLSS 5" };
                d5.Poner(SiNo(), SiNoTxt(), "0", "0");
                FilaAjuste esc = new FilaAjuste { Id = "esc", Nombre = Tx.T("Escalador", "Upscaler"), Carrusel = true };
                esc.Poner(new List<string> { "n", "d", "f" }, new List<string> { "DLSS automático", "DLSS M", "FSR 1" }, "n", "n");
                ajFilas.AddRange(new[] { cap, mo, fg, tipo, d5, esc, AppFilaInicio() });
            }
            ajFilas.AddRange(DvFilas());
            ajFilas.AddRange(BtFilas());
            AjOrdenaGrupos();
            BtDepende();
            if (!ajEnHome) { FilaAjuste t = AjFila("de_vignette"); if (t != null) { t.Sel = 0; t.Orig = 1; } }   // (un cambio sin aplicar, para ver su marca)
            ajPagina = pagina;
            ps5MandosOn = edita == "man";
            btAuriOn = edita == "auri";   // (2.1.1)
            List<FilaAjuste> nav = AjNavegables();
            ajFoco = Math.Max(0, nav.FindIndex(delegate(FilaAjuste f) { return f.Id == foco; }));
            ajPie = foco == null ? 0 : -1;
            ajScroll = 0;
            VentanaAjustes v = new VentanaAjustes(IntPtr.Zero, AjAltas(ajFilas));
            ajVentana = v;
            try
            {
                AjustesPintar(255);
                v.GuardarPng(System.IO.Path.Combine(dir, nombre + ".png"));
            }
            finally { ajVentana = null; v.Dispose(); }
        }
    }
}
