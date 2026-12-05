// Panel.cs - "ConsoleEnhancer Settings.exe" (21-11-2026, 1.2.0): una ventana con todo lo que se cambia fuera de la imagen.
//
// El usuario: "en la carpeta de la app deja mas claro, pon un ejecutable para cambiar cosas y desinstalar y todo".
// ConsoleEnhancer.exe --ajustes (lo abre "ConsoleEnhancer Settings.exe", src\Ajustes\Ajustes.cs, junto al exe). Sustituye a
// "Inicio y apagado.bat". Con la app abierta o cerrada:
//  - Abrir ConsoleEnhancer / asistente de configuracion.
//  - Como se usa el PC (2.2.23: modo app -como una consola / como un PC normal- o modo Steam -biblioteca, Big Picture al iniciar, todo
//    negro-), abrir con Windows, escritorio negro, que hace el PC al apagar la consola.
//  - DLSS 5 (tu propio archivo): estado, anadir / cambiar, quitar, abrir la carpeta extras\.
//  - Componentes (mpv, Magpie): comprobar / volver a bajar; abrir los registros y la carpeta de datos.
//  - Desinstalar (lo mismo que la bandeja: CeBorrado, src\Lanzador\Desinstalar.cs; 1.2.3: el borrado al cerrarse el panel, en Run).
// Lo que se guarda va al ini; si la app esta abierta, lo lee al volver a abrirse: el panel ofrece reiniciarla (--salir + abrirla).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    sealed class PanelAjustes : Form
    {
        public static int Run()
        {
            try { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); } catch (InvalidOperationException) { }
            // (1.2.02) el idioma elegido en el asistente (idioma= del ini); antes el del Windows siempre
            try { Idioma.Poner((Ce.IniLeer("idioma") ?? "").Trim().ToLowerInvariant()); } catch { }
            Log.Write("Panel de ajustes abierto (" + Paths.AppDir + ")");
            // (2.2.32) el inicio de Windows (Big Picture / telon) a esta carpeta tambien desde el panel: el 05-12 el panel de la 2.2.31 puso
            // el acceso de Steam pero la tarea seguia en la 2.2.30, y al encender el PC arranco la version vieja
            ThreadPool.QueueUserWorkItem(delegate { SteamBp.AlAbrirApp(); });
            using (PanelAjustes f = new PanelAjustes()) Application.Run(f);
            CeBorrado.AlSalir(); // (1.2.3: si se pidio "Desinstalar", el borrado ahora, con el panel ya cerrado; src\Lanzador\Desinstalar.cs)
            return 0;
        }

        static readonly Color Fondo = Color.FromArgb(20, 23, 30), Tarjeta = Color.FromArgb(30, 34, 44), Texto = Color.FromArgb(236, 240, 245),
                              Detalle = Color.FromArgb(150, 160, 175), Rojo = Color.FromArgb(235, 90, 90);
        static string Exe { get { return Path.Combine(Paths.AppDir, "ConsoleEnhancer.exe"); } }

        readonly FlowLayoutPanel cuerpo;
        Label estadoApp, estadoD5, estadoVfg;
        Button bAnadirVfg;
        ComboBox cbFuente;
        static readonly string[] FuentesRp = { "no", "ps5", "ps5app", "xbox" };   // (2.2.43: el orden de «Fuente de imagen»)
        FlowLayoutPanel pPs5; TextBox tIp, tCuenta, tPin; Label lPs5;

        // ---- (2.2.43, RPINTEGRADO) emparejar la PS5 con el Remote Play integrado (PuentePs5.cs, NpssoPsn.cs). Se hace una vez
        void CreaPs5()
        {
            pPs5 = Bloque(16);
            pPs5.Controls.Add(Nota(Tx.T("Emparejar la PS5 (una vez). En la PS5: Ajustes > Sistema > Remote Play > Activar Remote Play, y para el PIN «Vincular dispositivo». " +
                                         "La IP está en Ajustes > Red > Estado de la conexión. Para que la encienda la app desde el reposo: Ajustes > Sistema > Ahorro de energía > " +
                                         "Funciones disponibles en modo de reposo > Mantener conexión a Internet y Habilitar encendido de la PS5 desde la red.",
                                         "Pair the PS5 (once). On the PS5: Settings > System > Remote Play > Enable Remote Play, and for the PIN \"Link Device\". " +
                                         "The IP is in Settings > Network > Connection Status. To wake it from rest mode: Settings > System > Power Saving > " +
                                         "Features Available in Rest Mode > Stay Connected to the Internet and Enable Turning On PS5 from Network.")));
            FlowLayoutPanel f1 = Fila();
            f1.Controls.Add(new Label { Text = Tx.T("IP de la PS5:", "PS5 IP:"), AutoSize = true, ForeColor = Texto, Margin = new Padding(0, S(6), S(6), 0) });
            tIp = new TextBox { Width = S(160), BackColor = Tarjeta, ForeColor = Texto };
            f1.Controls.Add(tIp);
            pPs5.Controls.Add(f1);
            FlowLayoutPanel f2 = Fila();
            f2.Controls.Add(new Label { Text = Tx.T("ID de cuenta de PSN:", "PSN account ID:"), AutoSize = true, ForeColor = Texto, Margin = new Padding(0, S(6), S(6), 0) });
            tCuenta = new TextBox { Width = S(200), BackColor = Tarjeta, ForeColor = Texto };
            f2.Controls.Add(tCuenta);
            f2.Controls.Add(Boton(Tx.T("Sacarlo con mi cuenta de PlayStation…", "Get it with my PlayStation account…"), false, delegate { SacaCuenta(); }));
            pPs5.Controls.Add(f2);
            FlowLayoutPanel f3 = Fila();
            f3.Controls.Add(new Label { Text = Tx.T("PIN (8 cifras):", "PIN (8 digits):"), AutoSize = true, ForeColor = Texto, Margin = new Padding(0, S(6), S(6), 0) });
            tPin = new TextBox { Width = S(120), BackColor = Tarjeta, ForeColor = Texto };
            f3.Controls.Add(tPin);
            f3.Controls.Add(Boton(Tx.T("Emparejar", "Pair"), true, delegate { EmparejaPs5(); }));
            f3.Controls.Add(Boton(Tx.T("Olvidar la PS5", "Forget the PS5"), false, delegate
            {
                PuentePs5.Olvidar(delegate { try { BeginInvoke((MethodInvoker)RefrescaPs5); } catch { } });
            }));
            pPs5.Controls.Add(f3);
            lPs5 = Nota("");
            pPs5.Controls.Add(lPs5);
        }

        void RefrescaPs5()
        {
            if (tIp == null) return;
            if (tIp.Text.Length == 0) tIp.Text = PuentePs5.Host ?? "";
            if (tCuenta.Text.Length == 0) tCuenta.Text = PuentePs5.Cuenta ?? "";
            if (!PuentePs5.Disponible) { lPs5.Text = Tx.T("Falta puente\\CePuentePs5.exe en la carpeta de la app.", "puente\\CePuentePs5.exe is missing from the app folder."); return; }
            PuentePs5.Comprobar(delegate (bool si, string nick)
            {
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        lPs5.Text = si ? Tx.T("Emparejada" + (nick.Length > 0 ? " (" + nick + ")" : "") + ". Con «Remote Play PS5 (integrado)», al abrir la app se conecta sola.",
                                              "Paired" + (nick.Length > 0 ? " (" + nick + ")" : "") + ". With \"Remote Play PS5 (built in)\", it connects by itself when the app opens.")
                                       : Tx.T("Sin emparejar.", "Not paired.");
                    });
                }
                catch { }
            });
        }

        bool GuardaIpCuenta()
        {
            string ip = tIp.Text.Trim(), c = PuentePs5.CuentaNormaliza(tCuenta.Text);
            if (!PuentePs5.IpValida(ip)) { MessageBox.Show(this, Tx.T("La IP no es válida (p. ej. 192.168.1.50).", "The IP is not valid (e.g. 192.168.1.50)."), PrismaUi.AppName); return false; }
            if (!PuentePs5.CuentaValida(c)) { MessageBox.Show(this, Tx.T("El ID de cuenta de PSN no es válido. Usa «Sacarlo con mi cuenta de PlayStation…».", "The PSN account ID is not valid. Use \"Get it with my PlayStation account…\"."), PrismaUi.AppName); return false; }
            tCuenta.Text = c;
            return PuentePs5.GuardaConexion(ip, c);
        }

        void EmparejaPs5()
        {
            if (!GuardaIpCuenta()) return;
            string pin = new string(Array.FindAll(tPin.Text.ToCharArray(), char.IsDigit));
            lPs5.Text = Tx.T("Emparejando… (la PS5 tiene que estar encendida y en la pantalla del PIN)", "Pairing… (the PS5 must be on and showing the PIN)");
            PuentePs5.Emparejar(pin, delegate (bool ok, string txt)
            {
                try { BeginInvoke((MethodInvoker)delegate { lPs5.Text = txt; tPin.Text = ""; if (ok) RefrescaPs5(); }); } catch { }
            });
        }

        // El ID de cuenta con el inicio de sesion de Sony (como el script de chiaki-ng): se abre la web de PlayStation, se inicia sesion y se pega
        // aqui la direccion a la que lleva al final (remoteplay.dl.playstation.net/...?code=...). Solo se habla con los servidores de Sony
        void SacaCuenta()
        {
            try { Process.Start(new ProcessStartInfo(NpssoPsn.LoginUrl) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("PSN: abriendo el inicio de sesion", ex); }
            string url = null;
            using (Form f = new Form())
            {
                f.Text = PrismaUi.AppName; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = f.MinimizeBox = false; f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(S(560), S(170));
                Label l = new Label { Location = new Point(S(12), S(10)), Size = new Size(S(536), S(70)),
                                      Text = Tx.T("Se ha abierto la web de PlayStation. Inicia sesión con la cuenta que usas en la PS5. Al terminar, la página se queda casi en blanco: " +
                                                  "copia su dirección (Ctrl+L, Ctrl+C) y pégala aquí.",
                                                  "The PlayStation website has opened. Sign in with the account you use on the PS5. When done, the page goes almost blank: " +
                                                  "copy its address (Ctrl+L, Ctrl+C) and paste it here.") };
                TextBox t = new TextBox { Location = new Point(S(12), S(86)), Width = S(536) };
                Button ok = new Button { Text = "OK", Location = new Point(S(372), S(124)), Size = new Size(S(84), S(32)), DialogResult = DialogResult.OK };
                Button no = new Button { Text = Tx.T("Cancelar", "Cancel"), Location = new Point(S(464), S(124)), Size = new Size(S(84), S(32)), DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                if (f.ShowDialog(this) == DialogResult.OK) url = t.Text;
            }
            if (string.IsNullOrEmpty(url)) return;
            string code = NpssoPsn.ExtraeCode(url);
            if (code == null) { MessageBox.Show(this, Tx.T("Esa dirección no lleva el código (tiene que tener «code=»).", "That address has no code (it must contain \"code=\")."), PrismaUi.AppName); return; }
            lPs5.Text = Tx.T("Pidiendo el ID a PlayStation…", "Asking PlayStation for the ID…");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string b64, err;
                bool ok = NpssoPsn.ObtenerDeCodigo(code, out b64, out err);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (ok) { tCuenta.Text = b64; if (PuentePs5.IpValida(tIp.Text.Trim())) PuentePs5.GuardaConexion(tIp.Text.Trim(), b64); else PuentePs5.GuardaConexion(null, b64); lPs5.Text = Tx.T("ID de cuenta listo. Ahora el PIN de la PS5 y «Emparejar».", "Account ID ready. Now the PS5 PIN and \"Pair\"."); }
                        else lPs5.Text = Tx.T("No se pudo sacar el ID: ", "Could not get the ID: ") + err;
                    });
                }
                catch { }
            });
        }
        RadioButton rConsola, rNormal;
        CheckBox cInicio, cNegro;
        ComboBox cbApagar;
        Button bReiniciar, bQuitarD5, bAnadirD5;
        Label estadoSteam;
        Button bSteam, bSteamQuitar;
        RadioButton rModoApp, rModoSteam;   // (2.2.23: modo app / modo Steam)
        FlowLayoutPanel pApp, pSteam;
        CheckBox cSteamBp, cSteamBpNegro;   // (2.2.20: Steam en Big Picture al iniciar Windows y el fondo negro con el; SteamBigPicture.cs)
        bool cargando, cambiado;
        static float k = 1f;   // pixeles por pixel de 96 ppp (la app es DPI-aware: a 4K al 300 %, 3)
        static int S(float px) { return (int)Math.Round(px * k); }
        static readonly string[] Modos = { "nada", "espera", "suspender", "apagar" };   // (2.2.44: vuelve "apagar"; nunca viene puesto)

        PanelAjustes()
        {
            Text = Tx.T("Ajustes de ConsoleEnhancer", "ConsoleEnhancer settings");
            try { Icon = PrismaUi.AppIcon(32); } catch { }
            BackColor = Fondo; ForeColor = Texto;
            Font = PrismaUi.BodyFontPt(10f);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            using (Graphics g = CreateGraphics()) k = Math.Max(1f, g.DpiX / 96f);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(S(720), wa.Width - S(40)), Math.Min(S(820), wa.Height - S(60)));

            cuerpo = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(S(22), S(16), S(22), S(16)) };
            Controls.Add(cuerpo);

            // ---- cabecera
            Label tit = new Label { Text = "ConsoleEnhancer", Font = PrismaUi.TitleFontPt(18f), AutoSize = true, ForeColor = Texto, Margin = new Padding(S(0), S(0), S(0), S(2)) };
            cuerpo.Controls.Add(tit);
            estadoApp = Nota("");
            cuerpo.Controls.Add(estadoApp);
            FlowLayoutPanel fila = Fila();
            fila.Controls.Add(Boton(Tx.T("Abrir ConsoleEnhancer", "Open ConsoleEnhancer"), true, delegate { AbrirApp(""); }));
            fila.Controls.Add(Boton(Tx.T("Asistente de configuración…", "Setup wizard…"), false, delegate
            {
                if (!CerrarSiAbierta(Tx.T("El asistente necesita la app cerrada.", "The wizard needs the app closed."))) return;
                AbrirApp("--asistente");
            }));
            cuerpo.Controls.Add(fila);

            // ---- como se usa el PC (2.2.23, el usuario: "en ajustes haz que haya dos opciones, las de modo aplicacion de escritorio normal /
            // modo consola como antes o lo de añadirlo a steam"): dos modos; debajo de cada uno, solo lo suyo. Cada modo en su panel (sus
            // botones de opcion no se mezclan con los de dentro)
            Seccion(Tx.T("Cómo se usa el PC", "How the PC is used"));
            FlowLayoutPanel pModos = Bloque(0);
            rModoApp = Radio(Tx.T("Modo app: como una consola o como un PC normal (como antes)", "App mode: like a console or like a normal PC (as before)"));
            rModoSteam = Radio(Tx.T("Modo Steam: ConsoleEnhancer en Steam y Big Picture", "Steam mode: ConsoleEnhancer in Steam and Big Picture"));
            rModoApp.Font = rModoSteam.Font = PrismaUi.TitleFontPt(10.5f);
            rModoApp.CheckedChanged += delegate { if (!cargando && rModoApp.Checked) CambiarModo(false); };
            rModoSteam.CheckedChanged += delegate { if (!cargando && rModoSteam.Checked) CambiarModo(true); };

            pApp = Bloque(24);
            rConsola = Radio(Tx.T("Como una consola", "Like a console"));
            rNormal = Radio(Tx.T("Como un PC normal", "Like a normal PC"));
            rConsola.CheckedChanged += delegate { if (!cargando && rConsola.Checked) CambiarUso(true); };
            rNormal.CheckedChanged += delegate { if (!cargando && rNormal.Checked) CambiarUso(false); };
            pApp.Controls.Add(rConsola);
            pApp.Controls.Add(Sangria(Nota(Tx.T("Se abre sola con Windows, escritorio negro y, al apagar la consola, el PC en espera.",
                                                "Opens with Windows, black desktop and, when the console turns off, the PC on standby."))));
            pApp.Controls.Add(rNormal);
            pApp.Controls.Add(Sangria(Nota(Tx.T("Windows de siempre: la app solo se abre cuando la abres tú.",
                                                "Regular Windows: the app only opens when you open it."))));
            cInicio = Check(Tx.T("Abrir ConsoleEnhancer al iniciar Windows", "Open ConsoleEnhancer when Windows starts"));
            cInicio.CheckedChanged += delegate { if (!cargando) PonerInicio(cInicio.Checked); };
            cNegro = Check(Tx.T("Escritorio negro mientras la app está abierta", "Black desktop while the app is open"));
            cNegro.CheckedChanged += delegate { if (!cargando) { Ce.IniPoner("escritorio_negro", cNegro.Checked ? "1" : "0"); Cambio("escritorio_negro=" + (cNegro.Checked ? 1 : 0)); } };
            pApp.Controls.Add(cInicio); pApp.Controls.Add(cNegro);

            // (1.3.3, VARIOS: "una opcion de añadir a steam para que aparezca en la app"; src\Lanzador\SteamAcceso.cs)
            pSteam = Bloque(24);
            estadoSteam = Nota("");
            pSteam.Controls.Add(estadoSteam);
            FlowLayoutPanel fs = Fila();
            bSteam = Boton(Tx.T("Añadir a Steam", "Add to Steam"), false, delegate { SteamPoner(); });
            bSteamQuitar = Boton(Tx.T("Quitar de Steam", "Remove from Steam"), false, delegate { SteamQuitar(); });
            fs.Controls.Add(bSteam); fs.Controls.Add(bSteamQuitar);
            pSteam.Controls.Add(fs);
            // (2.2.20, el usuario: "que se inicie Steam Big Picture al iniciar al Pc e integralo todo a la perfeccion en ese modo")
            cSteamBp = Check(Tx.T("Abrir Steam en Big Picture al iniciar Windows (solo Big Picture: la app se abre desde Steam)", "Open Steam in Big Picture when Windows starts (only Big Picture: open the app from Steam)"));
            cSteamBp.CheckedChanged += delegate { if (!cargando) PonerSteamBp(cSteamBp.Checked); };
            pSteam.Controls.Add(cSteamBp);
            // (2.2.20, el usuario: "que en el modo steam big picture el pc el fondo sea negro mientras este abierto")
            cSteamBpNegro = Check(Tx.T("Todo negro al iniciar y mientras Steam Big Picture está abierto", "All black at startup and while Steam Big Picture is open"));
            cSteamBpNegro.CheckedChanged += delegate { if (!cargando) PonerSteamBpNegro(cSteamBpNegro.Checked); };
            pSteam.Controls.Add(cSteamBpNegro);
            pSteam.Controls.Add(Sangria(Nota(Tx.T("Con ConsoleEnhancer en Steam lo abres desde Big Picture con el mando; al cerrarlo vuelves a Big Picture. Si ya está abierto, " +
                                                  "abrirlo otra vez pone la imagen de la consola delante. Steam Input queda desactivado para la app (el mando lo lee ella).",
                                                  "With ConsoleEnhancer in Steam you open it from Big Picture with the controller; closing it takes you back to Big Picture. If it is already open, " +
                                                  "opening it again brings the console picture to the front. Steam Input is turned off for the app (it reads the controller itself)."))));

            pModos.Controls.Add(rModoApp); pModos.Controls.Add(pApp);
            pModos.Controls.Add(rModoSteam); pModos.Controls.Add(pSteam);
            cuerpo.Controls.Add(pModos);

            // (los dos modos) lo que hace el PC al apagar la consola
            Label la = Nota(Tx.T("Al apagar la consola, el PC:", "When the console is turned off, the PC:"));
            la.ForeColor = Texto; la.Margin = new Padding(S(0), S(10), S(0), S(4));
            cuerpo.Controls.Add(la);
            FlowLayoutPanel fa = Fila();
            cbApagar = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(380), BackColor = Tarjeta, ForeColor = Texto, FlatStyle = FlatStyle.Flat };
            foreach (string m in Modos) cbApagar.Items.Add(CeEspera.Nombre(m));
            cbApagar.SelectedIndexChanged += delegate { if (!cargando) PonerApagar(Modos[Math.Max(0, cbApagar.SelectedIndex)]); };
            fa.Controls.Add(cbApagar);
            fa.Controls.Add(Boton(Tx.T("¿Cómo funciona y cuánto gasta?", "How does it work and how much power?"), false, delegate
            {
                MessageBox.Show(this, CeEspera.Explicacion(), PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }));
            cuerpo.Controls.Add(fa);

            // ---- DLSS 5
            Seccion("DLSS 5");
            estadoD5 = Nota("");
            cuerpo.Controls.Add(estadoD5);
            FlowLayoutPanel fd = Fila();
            bAnadirD5 = Boton("", false, delegate
            {
                if (!Extras.Anadir(this)) return;
                Ce.PrepararExtras();
                Integrado.Dlss5Rever();
                Cambio("DLSS 5 anadido");
                Refrescar();
            });
            bQuitarD5 = Boton(Tx.T("Quitar DLSS 5", "Remove DLSS 5"), false, delegate
            {
                if (!CerrarSiAbierta(Tx.T("Para quitarlo, la app tiene que estar cerrada (el motor lo tiene cargado).", "To remove it, the app has to be closed (the engine has it loaded)."))) return;
                if (!Extras.Quitar(this)) return;
                Ce.PrepararExtras();
                Integrado.Dlss5Rever();
                Refrescar();
            });
            fd.Controls.Add(bAnadirD5); fd.Controls.Add(bQuitarD5);
            fd.Controls.Add(Boton(Tx.T("Abrir la carpeta extras", "Open the extras folder"), false, delegate
            {
                try { Directory.CreateDirectory(Extras.Dir); } catch { }
                AbrirCarpeta(Extras.Dir);
            }));
            cuerpo.Controls.Add(fd);

            // ---- (2.2.40 REMOTEPLAY) la imagen por la capturadora o por la ventana de la app de Remote Play (RemotePlay.cs)
            Seccion(Tx.T("Fuente de imagen (Remote Play: EXPERIMENTAL)", "Image source (Remote Play: EXPERIMENTAL)"));   // (2.2.44: el usuario, "lo de remote play pon que es experimental")
            Label nr = Nota(Tx.T("Remote Play es EXPERIMENTAL: puede fallar o cortarse; para jugar en serio, la capturadora. Con Remote Play no hace falta capturadora y la imagen recibe lo mismo que la de la capturadora (reescalado, generación, perfiles). " +
                                 "PS5: integrado en la app (imagen, sonido y mando sin otra app; se empareja una vez aquí abajo) o la ventana de PS Remote Play / chiaki-ng. " +
                                 "Xbox: la ventana de la app de Xbox / xbox.com. Va con más retraso que la capturadora.",
                                 "Remote Play is EXPERIMENTAL: it may fail or drop; for serious play, the capture card. With Remote Play no capture card is needed and the picture gets the same as the capture card's (upscaling, frame generation, profiles). " +
                                 "PS5: built into the app (picture, sound and controller with no other app; pair once below) or the PS Remote Play / chiaki-ng window. " +
                                 "Xbox: the Xbox app / xbox.com window. It has more delay than the capture card."));
            cuerpo.Controls.Add(nr);
            FlowLayoutPanel fr = Fila();
            cbFuente = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(380), BackColor = Tarjeta, ForeColor = Texto, FlatStyle = FlatStyle.Flat };
            cbFuente.Items.Add(Tx.T("Capturadora", "Capture card"));
            cbFuente.Items.Add(Tx.T("Remote Play PS5 (integrado, experimental)", "Remote Play PS5 (built in, experimental)"));
            cbFuente.Items.Add(Tx.T("Remote Play PS5 (ventana de PS Remote Play / chiaki-ng, experimental)", "Remote Play PS5 (PS Remote Play / chiaki-ng window, experimental)"));
            cbFuente.Items.Add(Tx.T("Remote Play Xbox (experimental)", "Remote Play Xbox (experimental)"));
            cbFuente.SelectedIndexChanged += delegate
            {
                pPs5.Visible = cbFuente.SelectedIndex == 1;
                if (cargando) return;
                string v = FuentesRp[Math.Max(0, cbFuente.SelectedIndex)];
                Ce.IniPoner("remoteplay", v);
                Cambio("remoteplay=" + v);
            };
            fr.Controls.Add(cbFuente);
            cuerpo.Controls.Add(fr);
            CreaPs5();   // (2.2.43, RPINTEGRADO: el emparejamiento de la PS5)
            cuerpo.Controls.Add(pPs5);

            // ---- (2.2.39) NVIDIA VFG: las DLL del SDK de NVIDIA no van en el zip (AnadirVfg.cs)
            Seccion("NVIDIA VFG");
            estadoVfg = Nota("");
            cuerpo.Controls.Add(estadoVfg);
            FlowLayoutPanel fv = Fila();
            bAnadirVfg = Boton("", false, delegate
            {
                if (!AnadirVfg.Anadir(this)) return;
                Cambio("VFG anadido");
                Refrescar();
            });
            fv.Controls.Add(bAnadirVfg);
            fv.Controls.Add(Boton(Tx.T("Abrir su carpeta", "Open its folder"), false, delegate
            {
                try { Directory.CreateDirectory(AnadirVfg.Dir); } catch { }
                AbrirCarpeta(AnadirVfg.Dir);
            }));
            cuerpo.Controls.Add(fv);

            // ---- mantenimiento
            Seccion(Tx.T("Mantenimiento", "Maintenance"));
            FlowLayoutPanel fm = Fila();
            fm.Controls.Add(Boton(Tx.T("Comprobar / volver a descargar XeSS y FSR", "Check / download XeSS and FSR again"), false, delegate
            {
                if (!CerrarSiAbierta(Tx.T("Para volver a descargarlos, la app tiene que estar cerrada.", "To download them again, the app has to be closed."))) return;
                AbrirApp("--componentes-reparar");
            }));
            fm.Controls.Add(Boton(Tx.T("Probar el aviso de apagado", "Test the shutdown notice"), false, delegate
            {
                string s = Ce.IniLeer("apagar_pc_aviso_s");
                AbrirApp("--prueba-apagado=" + (string.IsNullOrEmpty(s) || s == "0" ? "10" : s));
            }));
            fm.Controls.Add(Boton(Tx.T("Probar el modo espera", "Test standby"), false, delegate
            {
                if (MessageBox.Show(this, Tx.T("Se apaga la pantalla y el PC queda en espera. Para volver: enciende la consola o un mando, o pulsa una tecla.",
                                               "The screen turns off and the PC goes to standby. To come back: turn on the console or a controller, or press a key."),
                                    PrismaUi.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
                if (!CerrarSiAbierta(Tx.T("La prueba necesita la app cerrada.", "The test needs the app closed."))) return;
                AbrirApp("--prueba-espera");
            }));
            fm.Controls.Add(Boton(Tx.T("Abrir los registros", "Open the logs"), false, delegate { AbrirCarpeta(Path.Combine(Paths.Datos, "logs")); }));
            fm.Controls.Add(Boton(Tx.T("Abrir mis ajustes y perfiles", "Open my settings and profiles"), false, delegate { AbrirCarpeta(Paths.Datos); }));
            cuerpo.Controls.Add(fm);

            // ---- desinstalar
            Seccion(Tx.T("Desinstalar", "Uninstall"));
            Button bd = Boton(Tx.T("Desinstalar ConsoleEnhancer…", "Uninstall ConsoleEnhancer…"), false, delegate { Desinstalar(); });
            bd.ForeColor = Rojo; bd.FlatAppearance.BorderColor = Rojo;
            cuerpo.Controls.Add(bd);

            // ---- pie: reiniciar para aplicar
            bReiniciar = Boton(Tx.T("Reiniciar ConsoleEnhancer para aplicar los cambios", "Restart ConsoleEnhancer to apply the changes"), true, delegate
            {
                if (!CerrarApp()) { MessageBox.Show(this, Tx.T("No se ha podido cerrar la app. Ciérrala desde la bandeja y vuelve a abrirla.", "Could not close the app. Close it from the tray and open it again."), PrismaUi.AppName); return; }
                AbrirApp("");
                cambiado = false;
                Refrescar();
            });
            bReiniciar.Margin = new Padding(S(0), S(22), S(0), S(0));
            cuerpo.Controls.Add(bReiniciar);

            Refrescar();
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += delegate { RefrescarEstadoApp(); };
            t.Start();
        }

        // Pruebas: --ajustes-preview=<png> lo dibuja fuera de la pantalla, sin enseñarlo, y sale
        public static int Preview(string png)
        {
            try { Application.EnableVisualStyles(); } catch (InvalidOperationException) { }
            using (PanelAjustes f = new PanelAjustes())
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-32000, -32000); f.ShowInTaskbar = false;
                f.ClientSize = new Size(f.ClientSize.Width, S(1700));   // (todo, sin barra; 2.2.43: mas alto, con la PS5)
                f.Show(); Application.DoEvents();
                if (png.EndsWith("_fuente.png", StringComparison.OrdinalIgnoreCase)) { f.cuerpo.ScrollControlIntoView(f.pPs5.Visible ? (Control)f.pPs5 : f.cbFuente); Application.DoEvents(); }   // (2.2.43: la seccion de la fuente de imagen)
                using (Bitmap bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(png); }
                f.Close();
            }
            return 0;
        }

        // ------------------------------------------------------------------ estado
        static bool AppAbierta()
        {
            Mutex m;
            if (!Mutex.TryOpenExisting("Local\\ConsoleEnhancer_SingleInstance", out m)) return false;
            m.Dispose();
            return true;
        }

        void RefrescarEstadoApp()
        {
            bool ab = AppAbierta();
            estadoApp.Text = (ab ? Tx.T("La app está abierta ahora.", "The app is open now.") : Tx.T("La app está cerrada.", "The app is closed.")) +
                             "  ·  " + Paths.AppDir;
            bReiniciar.Visible = ab && cambiado;
        }

        void Refrescar()
        {
            cargando = true;
            try
            {
                bool apagar = Ce.IniLeer("apagar_pc") == "1", negro = Ce.IniLeer("escritorio_negro") == "1";
                bool inicio = Ce.IniLeer("iniciar_con_windows") == "1";
                string modo = CeSuspension.Normaliza(Ce.IniLeer("apagar_pc_modo"));
                rConsola.Checked = apagar && negro;
                rNormal.Checked = !apagar && !negro && !inicio;
                cInicio.Checked = inicio;
                cNegro.Checked = negro;
                cbApagar.SelectedIndex = apagar ? Array.IndexOf(Modos, modo) : 0;
                bool steam = ModoSteam;
                rModoSteam.Checked = steam; rModoApp.Checked = !steam;
                pApp.Visible = !steam; pSteam.Visible = steam;
                bool hay = Extras.HayDlss5;
                estadoD5.Text = hay ? Tx.T("Instalado (tu archivo " + Integrado.Dlss5Dll + " en la carpeta extras). No es oficial de NVIDIA.",
                                           "Installed (your " + Integrado.Dlss5Dll + " file in the extras folder). Not official from NVIDIA.")
                                    : Tx.T("No instalado. Para instalarlo, pon tu archivo " + Integrado.Dlss5Dll + " en " + Extras.Dir + " (o usa el botón de abajo).",
                                           "Not installed. To install it, put your " + Integrado.Dlss5Dll + " file in " + Extras.Dir + " (or use the button below).");
                // (1.2.02-1.2.4: aqui se decia que DLSS FG con DLSS 5 necesitaba dlssg_sm86. 1.2.4 ronda 6, QUITAFG: sin DLSS FG, fuera)
                bAnadirD5.Text = hay ? Tx.T("Cambiar el archivo…", "Change the file…") : Tx.T("Añadir DLSS 5 (tu propio archivo)…", "Add DLSS 5 (your own file)…");
                bQuitarD5.Visible = hay || Directory.Exists(Extras.Sm86);
                string rp = RemotePlay.Normaliza(Ce.IniLeer("remoteplay"));
                cbFuente.SelectedIndex = Math.Max(0, Array.IndexOf(FuentesRp, rp.Length == 0 ? "no" : rp));
                pPs5.Visible = cbFuente.SelectedIndex == 1;
                RefrescaPs5();
                string vd = Config.VfgDir();
                estadoVfg.Text = vd.Length > 0 ? Tx.T("Listo (DLL del SDK de NVIDIA en " + vd + ").", "Ready (NVIDIA SDK DLLs in " + vd + ").")
                                               : Tx.T("No sale: faltan las DLL del NVIDIA Video Effects SDK (su licencia no deja incluirlas). Usa el botón para buscarlas en tu PC.",
                                                      "Not available: the NVIDIA Video Effects SDK DLLs are missing (their licence does not allow including them). Use the button to find them on your PC.");
                bAnadirVfg.Text = vd.Length > 0 ? Tx.T("Cambiar las DLL…", "Change the DLLs…") : Tx.T("Añadir VFG (archivos del SDK de NVIDIA)…", "Add VFG (NVIDIA SDK files)…");
                RefrescarSteam();
            }
            finally { cargando = false; }
            RefrescarEstadoApp();
        }

        // ------------------------------------------------------------------ Steam (1.3.3, VARIOS)
        // (2.2.31) el acceso «Modo reposo» que falta (con steam_reposo=0 no se quiere)
        static bool FaltaReposo(SteamAcceso.Estado st) { return false; }   // (2.2.38: sin el acceso «Modo reposo»)

        void RefrescarSteam()
        {
            SteamAcceso.Estado st = SteamAcceso.Mira();
            if (!st.HaySteam)
            {
                estadoSteam.Text = Tx.T("Steam no está instalado en este PC (o nadie ha entrado aún en Steam).", "Steam is not installed on this PC (or nobody has signed in to Steam yet).");
                bSteam.Visible = bSteamQuitar.Visible = false;
                { bool c0 = cargando; cargando = true; cSteamBp.Enabled = SteamBp.Puesto; cSteamBp.Checked = SteamBp.Puesto; cSteamBpNegro.Enabled = SteamBp.NegroPuesto; cSteamBpNegro.Checked = SteamBp.NegroPuesto; cargando = c0; }   // (sin Steam: solo se puede quitar)
                return;
            }
            bSteam.Visible = true;
            { bool c = cargando; cargando = true; cSteamBp.Enabled = true; cSteamBp.Checked = SteamBp.Puesto; cSteamBpNegro.Enabled = true; cSteamBpNegro.Checked = SteamBp.NegroPuesto; cargando = c; }
            if (st.Error)
                estadoSteam.Text = Tx.T("No se puede leer la lista de juegos ajenos de Steam: no se toca. ", "Steam's list of non-Steam games cannot be read: it is left alone. ") + st.Detalle;
            else if (st.Puesto && !st.RutaVieja && !FaltaReposo(st))
                estadoSteam.Text = Tx.T("ConsoleEnhancer está en tu biblioteca de Steam (como juego ajeno a Steam), siempre el primero.", "ConsoleEnhancer is in your Steam library (as a non-Steam game), always first.");
            else if (st.Puesto && !st.RutaVieja)
                estadoSteam.Text = Tx.T("ConsoleEnhancer está en tu biblioteca de Steam; falta «Modo reposo» (el reposo de la app desde Big Picture): «Actualizar en Steam».", "ConsoleEnhancer is in your Steam library; \"Sleep mode\" (the app's standby from Big Picture) is missing: \"Update in Steam\".");
            else if (st.Puesto)
                estadoSteam.Text = Tx.T("ConsoleEnhancer está en Steam, pero abre otra carpeta: ", "ConsoleEnhancer is in Steam, but it opens another folder: ") + st.RutaPuesta;
            else
                estadoSteam.Text = Tx.T("Pon ConsoleEnhancer en tu biblioteca de Steam (como juego ajeno a Steam) para abrirlo desde Steam o su modo Big Picture.",
                                        "Put ConsoleEnhancer in your Steam library (as a non-Steam game) to open it from Steam or its Big Picture mode.");
            bSteam.Text = st.Puesto && (st.RutaVieja || FaltaReposo(st)) ? Tx.T("Actualizar en Steam", "Update in Steam") : Tx.T("Añadir a Steam", "Add to Steam");
            bSteam.Enabled = !st.Error && !(st.Puesto && !st.RutaVieja && !FaltaReposo(st));
            bSteamQuitar.Visible = st.Puesto;
        }

        void PonerSteamBpNegro(bool on)
        {
            string det;
            bool ok = SteamBp.PonerNegro(on, out det);
            Log.Write("Panel de ajustes: escritorio negro con Big Picture " + (on ? "si" : "no") + ": " + det);
            if (!ok) MessageBox.Show(this, Tx.T("No se pudo cambiar: ", "Could not change it: ") + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefrescarSteam();
        }

        void PonerSteamBp(bool on)
        {
            string det;
            bool ok = SteamBp.Poner(on, out det);
            Log.Write("Panel de ajustes: Steam en Big Picture al iniciar Windows " + (on ? "si" : "no") + ": " + det);
            if (!ok) MessageBox.Show(this, Tx.T("No se pudo cambiar: ", "Could not change it: ") + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefrescarSteam();
        }

        // Steam lee su lista al abrirse (y la puede reescribir al cerrarse): con Steam abierto, se cierra, se escribe y se vuelve a abrir
        bool SteamCerrarAntes(SteamAcceso.Estado st, out bool reabrir)
        {
            reabrir = false;
            if (!st.Abierto) return true;
            DialogResult r = MessageBox.Show(this,
                Tx.T("Steam está abierto. Para que vea el cambio hay que cerrarlo y volver a abrirlo.\n\nSí = cerrar Steam ahora, hacerlo y volver a abrirlo.\nNo = hacerlo igualmente (reinicia Steam tú después).",
                     "Steam is open. To see the change it has to be closed and opened again.\n\nYes = close Steam now, do it and open Steam again.\nNo = do it anyway (restart Steam yourself afterwards)."),
                PrismaUi.AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.No) return true;
            UseWaitCursor = true;
            bool ok = SteamAcceso.Cerrar(st, 30000);
            UseWaitCursor = false;
            if (!ok)
            {
                MessageBox.Show(this, Tx.T("Steam no se ha cerrado. Ciérralo (Steam > Salir) y vuelve a pulsar.", "Steam did not close. Close it (Steam > Exit) and press again."), PrismaUi.AppName);
                return false;
            }
            reabrir = true;
            return true;
        }

        void SteamPoner()
        {
            SteamAcceso.Estado st = SteamAcceso.Mira();
            bool reabrir;
            if (!SteamCerrarAntes(st, out reabrir)) return;
            string det;
            bool ok = SteamAcceso.Poner(out det);
            if (ok) Ce.IniPoner("steam_acceso", "1");
            Log.Write("Panel de ajustes: anadir a Steam: " + (ok ? "si" : "no") + " (" + det + ")");
            if (reabrir) SteamAcceso.Abrir(st);
            if (!ok) MessageBox.Show(this, Tx.T("No se ha podido añadir a Steam: ", "Could not add it to Steam: ") + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (st.Abierto && !reabrir)
                MessageBox.Show(this, Tx.T("Hecho. Reinicia Steam (Steam > Salir y ábrelo otra vez) para ver ConsoleEnhancer en tu biblioteca. Si no aparece, vuelve a pulsar con Steam cerrado.",
                                           "Done. Restart Steam (Steam > Exit and open it again) to see ConsoleEnhancer in your library. If it does not appear, press again with Steam closed."), PrismaUi.AppName);
            else
                MessageBox.Show(this, Tx.T("Hecho: ConsoleEnhancer aparecerá en tu biblioteca de Steam" + (reabrir ? "." : " la próxima vez que abras Steam."),
                                           "Done: ConsoleEnhancer will appear in your Steam library" + (reabrir ? "." : " the next time you open Steam.")), PrismaUi.AppName);
            RefrescarSteam();
        }

        void SteamQuitar()
        {
            SteamAcceso.Estado st = SteamAcceso.Mira();
            bool reabrir;
            if (!SteamCerrarAntes(st, out reabrir)) return;
            string det;
            bool ok = SteamAcceso.Quitar(out det);
            if (ok) Ce.IniPoner("steam_acceso", "0");
            Log.Write("Panel de ajustes: quitar de Steam: " + (ok ? "si" : "no") + " (" + det + ")");
            if (reabrir) SteamAcceso.Abrir(st);
            if (!ok) MessageBox.Show(this, Tx.T("No se ha podido quitar de Steam: ", "Could not remove it from Steam: ") + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefrescarSteam();
        }

        void Cambio(string que)
        {
            Log.Write("Panel de ajustes: " + que);
            cambiado = true;
            RefrescarEstadoApp();
        }

        // ------------------------------------------------------------------ cambios
        void CambiarUso(bool consola)
        {
            Ce.IniPoner("apagar_pc", consola ? "1" : "0");
            if (consola) Ce.IniPoner("apagar_pc_modo", "espera");
            Ce.IniPoner("escritorio_negro", consola ? "1" : "0");
            if (!consola) { try { Escritorio.Cambiar(false); } catch (Exception ex) { Log.Error("Panel: escritorio", ex); } }
            PonerInicio(consola, false);
            Cambio("como se usa el PC: " + (consola ? "como una consola" : "como un PC normal"));
            Refrescar();
        }

        // (2.2.23) modo Steam: modo_steam=1 en el ini (sin la clave, el de antes: Big Picture al iniciar puesto = modo Steam)
        static bool ModoSteam
        {
            get
            {
                string m = Ce.IniLeer("modo_steam");
                if (m == "1") return true;
                if (m == "0") return false;
                return SteamBp.Puesto;
            }
        }

        // Modo Steam: en la biblioteca de Steam (si no esta), Big Picture al iniciar Windows y NO la app (se abre desde Steam); el escritorio
        // negro de la app pasa a "todo negro con Big Picture". Modo app: fuera lo de Big Picture al iniciar (en la biblioteca se queda) y, si
        // estaba como una consola, la app otra vez al iniciar Windows
        void CambiarModo(bool steam)
        {
            string det;
            if (steam)
            {
                SteamAcceso.Estado st = SteamAcceso.Mira();
                if (!st.HaySteam)
                {
                    MessageBox.Show(this, Tx.T("Steam no está instalado en este PC (o nadie ha entrado aún en Steam). Instálalo y entra en Steam para usar este modo.",
                                               "Steam is not installed on this PC (or nobody has signed in to Steam yet). Install it and sign in to use this mode."), PrismaUi.AppName);
                    Refrescar();
                    return;
                }
                Ce.IniPoner("modo_steam", "1");
                if (!st.Error && (!st.Puesto || st.RutaVieja)) SteamPoner();
                if (Ce.IniLeer("iniciar_con_windows") == "1") PonerInicio(false, false);
                if (!SteamBp.Poner(true, out det)) Log.Write("Panel de ajustes: modo Steam: Big Picture al iniciar: " + det);
                if (Ce.IniLeer("escritorio_negro") == "1" && !SteamBp.NegroPuesto && !SteamBp.PonerNegro(true, out det)) Log.Write("Panel de ajustes: modo Steam: fondo negro: " + det);
            }
            else
            {
                Ce.IniPoner("modo_steam", "0");
                if (SteamBp.NegroPuesto && !SteamBp.PonerNegro(false, out det)) Log.Write("Panel de ajustes: modo app: fondo negro con Big Picture: " + det);
                if (!SteamBp.Poner(false, out det)) Log.Write("Panel de ajustes: modo app: Big Picture al iniciar: " + det);
                if (Ce.IniLeer("apagar_pc") == "1" && Ce.IniLeer("escritorio_negro") == "1") PonerInicio(true, false);
            }
            Cambio("modo " + (steam ? "Steam" : "app"));
            Refrescar();
        }

        void PonerInicio(bool on, bool refrescar = true)
        {
            string det;
            bool ok = CeInicio.Poner(on, out det);
            Log.Write("Panel de ajustes: iniciar con Windows " + (on ? "si" : "no") + ": " + det);
            if (ok) Ce.IniPoner("iniciar_con_windows", on ? "1" : "0");
            else MessageBox.Show(this, Tx.T("No se pudo cambiar el inicio con Windows: ", "Could not change starting with Windows: ") + det, PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Cambio("iniciar con Windows " + (on ? "si" : "no"));
            if (refrescar) Refrescar();
        }

        void PonerApagar(string modo)
        {
            if (modo == "nada") Ce.IniPoner("apagar_pc", "0");
            else { Ce.IniPoner("apagar_pc", "1"); Ce.IniPoner("apagar_pc_modo", modo); }
            if (modo == "suspender") ThreadPool.QueueUserWorkItem(delegate { try { CeSuspension.PedirArmar(true); } catch { } });
            Cambio("al apagar la consola: " + modo);
            Refrescar();
        }

        // ------------------------------------------------------------------ la app
        void AbrirApp(string args)
        {
            try { Process.Start(new ProcessStartInfo(Exe, args) { UseShellExecute = false, WorkingDirectory = Paths.AppDir }); Log.Write("Panel de ajustes: abierta la app " + args); }
            catch (Exception ex) { Log.Error("Panel: abrir la app", ex); MessageBox.Show(this, ex.Message, PrismaUi.AppName); }
        }

        // La app abierta se cierra como con Salir de la bandeja (--salir) y se espera a que acabe
        static bool CerrarApp()
        {
            if (!AppAbierta()) return true;
            try
            {
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting("Local\\ConsoleEnhancer_Salir", out ev)) using (ev) ev.Set();
            }
            catch (Exception ex) { Log.Error("Panel: --salir", ex); }
            Stopwatch sw = Stopwatch.StartNew();
            while (AppAbierta() && sw.ElapsedMilliseconds < 25000) { Application.DoEvents(); Thread.Sleep(100); }
            Thread.Sleep(500);
            return !AppAbierta();
        }

        bool CerrarSiAbierta(string porque)
        {
            if (!AppAbierta()) return true;
            if (MessageBox.Show(this, porque + "\n\n" + Tx.T("¿Cerrar ConsoleEnhancer ahora?", "Close ConsoleEnhancer now?"), PrismaUi.AppName,
                                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            UseWaitCursor = true;
            bool ok = CerrarApp();
            UseWaitCursor = false;
            if (!ok) MessageBox.Show(this, Tx.T("No se ha podido cerrar la app. Ciérrala desde la bandeja.", "Could not close the app. Close it from the tray."), PrismaUi.AppName);
            return ok;
        }

        static void AbrirCarpeta(string dir)
        {
            try { Directory.CreateDirectory(dir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Panel: abrir " + dir, ex); }
        }

        // ------------------------------------------------------------------ desinstalar (como la bandeja)
        void Desinstalar()
        {
            string app = Paths.AppDir, datos = Paths.Datos;
            string txt = Tx.T(
                "Se va a desinstalar ConsoleEnhancer:\n\n" +
                "• Deja de abrirse con Windows y vuelve el escritorio normal.\n" +
                "• Se cierra (si está abierta) y se borran sus archivos de:\n   " + app + "\n" +
                "  (solo los suyos: si hay otras cosas en esa carpeta, se quedan).\n\n" +
                "No se toca nada más del PC ni de la consola. ¿Desinstalar?",
                "ConsoleEnhancer will be uninstalled:\n\n" +
                "• It stops opening with Windows and the normal desktop comes back.\n" +
                "• It closes (if open) and its files are deleted from:\n   " + app + "\n" +
                "  (only its own: anything else in that folder stays).\n\n" +
                "Nothing else on the PC or the console is touched. Uninstall?");
            if (MessageBox.Show(this, txt, PrismaUi.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            DialogResult borrarDatos = MessageBox.Show(this,
                Tx.T("¿Borrar también tus ajustes y perfiles de juegos?\n\n" + datos + "\n\nSí = se borra todo. No = se guardan (si vuelves a instalar ConsoleEnhancer, los recupera).",
                     "Also delete your settings and game profiles?\n\n" + datos + "\n\nYes = everything is deleted. No = they are kept (if you install ConsoleEnhancer again, it gets them back)."),
                PrismaUi.AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (borrarDatos == DialogResult.Cancel) return;
            UseWaitCursor = true;
            if (!CerrarApp())
            {
                UseWaitCursor = false;
                MessageBox.Show(this, Tx.T("No se ha podido cerrar la app. Ciérrala desde la bandeja y vuelve a intentarlo.", "Could not close the app. Close it from the tray and try again."), PrismaUi.AppName);
                return;
            }
            Log.Write("Desinstalar pedido desde el panel de ajustes (" + app + (borrarDatos == DialogResult.Yes ? ", con los datos " : ", sin los datos ") + datos + ")");
            string det;
            CeInicio.Poner(false, out det);
            Log.Write("Desinstalar: inicio con Windows quitado (" + det + ")");
            // (1.2.3: iniciar_con_windows=0 tambien, en los ajustes que se guardan: una copia nueva que los herede no se pone sola en el inicio)
            try { Ce.IniPoner("escritorio_negro", "0"); Ce.IniPoner("apagar_pc", "0"); Ce.IniPoner("iniciar_con_windows", "0"); } catch { }
            SteamAlDesinstalar();   // (1.3.3, VARIOS)
            try { Escritorio.Cambiar(false); } catch (Exception ex) { Log.Error("Desinstalar: escritorio", ex); }
            CeEspera.PlanDeAntes("desinstalar");
            // (1.2.2: con "Sí", tambien la copia de seguridad. 1.2.3: el borrado lo hace este proceso al cerrarse el panel, Run, y dice como ha ido)
            bool ok = CeBorrado.Preparar(app, datos, borrarDatos == DialogResult.Yes, true);
            UseWaitCursor = false;
            if (!ok)
                MessageBox.Show(this, Tx.T("No se pudieron borrar los archivos. Borra la carpeta a mano:\n", "Could not delete the files. Delete the folder yourself:\n") + app,
                                PrismaUi.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }

        // (1.3.3, VARIOS) el acceso de Steam fuera al desinstalar, solo con Steam cerrado (abierto podria volver a escribir su lista)
        public static void SteamAlDesinstalar()
        {
            try
            {
                if (Ce.IniLeer("steam_acceso") != "1") return;
                SteamAcceso.Estado st = SteamAcceso.Mira();
                if (!st.Puesto) return;
                if (st.Abierto) { Log.Write("Desinstalar: el acceso de Steam se queda (Steam abierto): " + st.Detalle); return; }
                string det;
                SteamAcceso.Quitar(out det);
                Ce.IniPoner("steam_acceso", "0");
                Log.Write("Desinstalar: acceso de Steam: " + det);
            }
            catch (Exception ex) { Log.Error("Desinstalar: Steam", ex); }
        }

        // ------------------------------------------------------------------ controles
        void Seccion(string t)
        {
            Label l = new Label { Text = t, Font = PrismaUi.TitleFontPt(12f), AutoSize = true, ForeColor = PrismaUi.Accent, Margin = new Padding(S(0), S(20), S(0), S(6)) };
            cuerpo.Controls.Add(l);
        }
        static Label Nota(string t) { return new Label { Text = t, AutoSize = true, MaximumSize = new Size(S(640), 0), ForeColor = Detalle, Margin = new Padding(S(0), S(2), S(0), S(6)) }; }
        // (2.2.23) un bloque vertical (los dos modos y lo de dentro de cada uno), con sangria
        static FlowLayoutPanel Bloque(int sangria) { return new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(S(sangria), 0, 0, S(4)), Padding = new Padding(0) }; }
        static Label Sangria(Label l) { l.Margin = new Padding(S(24), 0, 0, S(4)); return l; }
        static FlowLayoutPanel Fila() { return new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(S(650), 0), Margin = new Padding(S(0), S(2), S(0), S(2)) }; }
        RadioButton Radio(string t) { return new RadioButton { Text = t, AutoSize = true, MaximumSize = new Size(S(640), 0), ForeColor = Texto, Margin = new Padding(S(0), S(3), S(0), S(3)) }; }
        CheckBox Check(string t) { return new CheckBox { Text = t, AutoSize = true, ForeColor = Texto, Margin = new Padding(S(0), S(3), S(0), S(3)) }; }
        static Button Boton(string t, bool principal, EventHandler click)
        {
            Button b = new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, Padding = new Padding(S(10), S(5), S(10), S(5)), Margin = new Padding(S(0), S(4), S(10), S(4)), Cursor = Cursors.Hand };
            b.BackColor = principal ? PrismaUi.Accent : Tarjeta;
            b.ForeColor = principal ? Color.FromArgb(8, 12, 18) : Texto;
            b.FlatAppearance.BorderColor = principal ? PrismaUi.Accent : Color.FromArgb(70, 78, 92);
            b.Click += click;
            return b;
        }
    }
}
