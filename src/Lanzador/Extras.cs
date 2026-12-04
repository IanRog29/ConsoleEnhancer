// Extras.cs - (20-11-2026, agente PUBLICAR) lo que ConsoleEnhancer no puede repartir lo pone el usuario con un boton, y el enlace
// voluntario para apoyar el proyecto. C# 5.
//  - "Anadir DLSS 5 (tu propio archivo)..." (bandeja y ultimo paso del asistente): el usuario elige SU nvngx_dlssnr.dll (y, si quiere,
//    su carpeta dlssg_sm86 para DLSS-G en RTX 30). Se comprueba que es una DLL de Windows de 64 bits (cabecera MZ / PE, x64, DLL) con el
//    nombre esperado, se avisa una vez de que no es oficial ni la soporta NVIDIA y se copia a <app>\extras\ (donde la busca la
//    deteccion, OpcionesDeteccion.RutasExtra, y de donde Ce.PrepararExtras la copia a magpie\). La app NO dice de donde sacarla ni
//    enlaza ninguna descarga. "Quitar DLSS 5" lo borra de extras\ (PrepararExtras quita luego la copia de magpie\).
//  - Encender DLSS 5: games\dlss5_on.txt (como el boton A jugando). DLSS 5 dentro del motor propio siempre que junto
//    al motor este PrismaNr.dll (pieza propia del motor, en el zip desde la 1.2.4; sin preguntar ni clave): sin ella va por mpv + Magpie.
//  - Componentes (mpv, Magpie): comprobar y volver a bajar (--componentes-reparar, Componentes.cs).
//  - Apoyo: Ko-fi, siempre opcional (la app es gratis y completa).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    static class Apoyo
    {
        public const string KoFi = "https://ko-fi.com/ianrog29";
        public const string Repo = "https://github.com/IanRog29/ConsoleEnhancer";
        public const string Releases = "https://github.com/IanRog29/ConsoleEnhancer/releases";

        public static string Linea
        {
            get
            {
                return Tx.T("ConsoleEnhancer es gratis y completo, sin anuncios. Si te es útil y quieres apoyarlo (opcional): " + KoFi,
                            "ConsoleEnhancer is free and complete, with no ads. If you find it useful and want to support it (optional): " + KoFi);
            }
        }

        public static void Abrir(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); Log.Write("Abierto en el navegador: " + url); }
            catch (Exception ex) { Log.Error("Abriendo " + url, ex); MessageBox.Show(url, "ConsoleEnhancer"); }
        }
    }

    static class Extras
    {
        public static string Dir { get { return Path.Combine(Paths.AppDir, "extras"); } }
        public static string Dll { get { return Path.Combine(Dir, Integrado.Dlss5Dll); } }
        public static string Sm86 { get { return Path.Combine(Dir, @"runtimes\dlssg_sm86"); } }
        public static string Sm86Viejo { get { return Path.Combine(Dir, "dlssg_sm86"); } }
        public static string PrismaNr { get { return Path.Combine(Paths.AppDir, @"engine\PrismaNr.dll"); } }
        public static bool HayDlss5 { get { return File.Exists(Dll); } }
        // (1.2.4 ronda 6, QUITAFG: dlssg_sm86 -el runtime que pedia el DLSS FG de Magpie- ya no se busca ni se copia; "Quitar DLSS 5" quita el
        // que quedara en extras\ de antes)
        public static bool HaySm86 { get { return Directory.Exists(Sm86) || Directory.Exists(Sm86Viejo); } }
        public static bool MotorPuede { get { return File.Exists(PrismaNr); } }

        // null = DLL de Windows de 64 bits; si no, el motivo
        public static string MirarDll(string f)
        {
            try
            {
                using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    if (fs.Length < 4096) return Tx.T("el archivo es demasiado pequeño", "the file is too small");
                    if (br.ReadUInt16() != 0x5A4D) return Tx.T("no es un programa de Windows (sin cabecera MZ)", "not a Windows binary (no MZ header)");
                    fs.Position = 0x3C;
                    int pe = br.ReadInt32();
                    if (pe <= 0 || pe > fs.Length - 64) return Tx.T("cabecera PE rota", "broken PE header");
                    fs.Position = pe;
                    if (br.ReadUInt32() != 0x00004550) return Tx.T("sin cabecera PE", "no PE header");
                    ushort maquina = br.ReadUInt16();
                    fs.Position = pe + 22;
                    ushort carac = br.ReadUInt16();
                    ushort magia = br.ReadUInt16();
                    if (maquina != 0x8664 || magia != 0x20B) return Tx.T("no es de 64 bits (x64)", "not 64-bit (x64)");
                    if ((carac & 0x2000) == 0) return Tx.T("no es una DLL", "not a DLL");
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        static bool Pregunta(IWin32Window w, string t, MessageBoxIcon i)
        {
            return MessageBox.Show(w, t, "ConsoleEnhancer", MessageBoxButtons.YesNo, i) == DialogResult.Yes;
        }

        static void Mal(IWin32Window w, string t) { MessageBox.Show(w, t, "ConsoleEnhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        // El asistente de "Anadir DLSS 5". true = se ha copiado (1.2.4 SOLOMOTOR: sin la pregunta del motor: con engine\PrismaNr.dll DLSS 5
        // va siempre en el motor, SoloMotor.cs)
        public static bool Anadir(IWin32Window w)
        {
            // el aviso, una vez por cada vez que se anade
            // (22-11, 1.2.4 DLSS5LEGAL) lo que es cada DLL y lo que dice NVIDIA, claro: hoy no hay forma oficial de usar DLSS 5 fuera de
            // los juegos que lo traen (sin SDK publico ni plugin de Streamline) y NVIDIA solo lo soporta en RTX 50
            if (!Pregunta(w, Tx.T(
                    "DLSS 5 no es una función oficial de ConsoleEnhancer.\r\n\r\n" +
                    "NVIDIA aún no deja que otras aplicaciones usen DLSS 5 (no está en su SDK ni en Streamline) y solo lo soporta en RTX 50, " +
                    "dentro de los juegos que lo traen. Hay dos nvngx_dlssnr.dll: la original de NVIDIA (firmada por NVIDIA; solo funciona en " +
                    "RTX 50) y una modificada por la comunidad para RTX 20/30/40 (sin firma). Ninguna trae permiso para usarla fuera de su juego, " +
                    "y para hacer DLSS 5 aquí se carga sin pasar por las comprobaciones de NVIDIA: su uso puede ir contra las condiciones de NVIDIA. " +
                    "\r\n\r\n" +
                    "ConsoleEnhancer no la incluye, no la descarga ni dice de dónde sacarla. Si la usas es bajo tu responsabilidad. " +
                    "La app funciona entera sin ella.\r\n\r\n¿Elegir tu archivo nvngx_dlssnr.dll?",
                    "DLSS 5 is not an official ConsoleEnhancer feature.\r\n\r\n" +
                    "NVIDIA does not yet let other applications use DLSS 5 (it is not in its SDK or in Streamline) and only supports it on RTX 50, " +
                    "inside the games that ship it. Two nvngx_dlssnr.dll files exist: NVIDIA's original (signed by NVIDIA; only works on RTX 50) " +
                    "and a community-modified one for RTX 20/30/40 (unsigned). Neither comes with permission to use it outside its game, and to " +
                    "run DLSS 5 here it is loaded without going through NVIDIA's checks: using it may breach NVIDIA's terms.\r\n\r\n" +
                    "ConsoleEnhancer does not include it, download it or say where to get it. Using it is your own responsibility. " +
                    "The app works fully without it.\r\n\r\nPick your nvngx_dlssnr.dll file?") +
                    (Ce.GpuAmd ? Tx.T("\r\n\r\nGráfica AMD (experimental): la red de DLSS 5 va con el runtime Mochi de DLSSNR-AMD (mochizuki0323) en la versión de AMDNR (3zwr1), " +
                                      "a partir del trabajo de lmxxf (Kien); todo con licencia MIT. Con tu archivo (310.9.16 o 310.8.0) se hace el modelo en este PC " +
                                      "(no se carga la DLL de NVIDIA ni sale nada de este PC). RX 9000 y RX 6000; RX 7000 a prueba. Si no va, sigue FSR.",
                                      "\r\n\r\nAMD GPU (experimental): the DLSS 5 network runs on the Mochi runtime of DLSSNR-AMD (mochizuki0323) as built by AMDNR (3zwr1), " +
                                      "based on lmxxf's (Kien) work; all MIT-licensed. Your file (310.9.16 or 310.8.0) is used to make the model on this PC " +
                                      "(NVIDIA's DLL is not loaded and nothing leaves this PC). RX 9000 and RX 6000; RX 7000 on trial. If it fails, FSR stays.") : ""),
                    MessageBoxIcon.Warning))
                return false;
            string origen = null;
            // (1.2.4, lo aprobo el usuario) primero se busca en ESTE PC lo que ya tenga (BuscaExtras.cs: solo local, ~4 s como mucho,
            // cancelable) y se elige de la lista; con "Elegir otro archivo...", la busqueda cancelada o nada encontrado: el selector de siempre
            {
                bool otro, cancel;
                BuscaExtras.Hallazgo h = BuscaExtras.Elegir(w, 4000, out otro, out cancel);
                if (h != null) origen = h.Ruta;
                else if (cancel || otro) { }
                else return false;   // (la lista cerrada sin elegir)
            }
            if (origen == null)
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = Tx.T("Tu archivo nvngx_dlssnr.dll", "Your nvngx_dlssnr.dll file");
                d.Filter = "nvngx_dlssnr.dll|nvngx_dlssnr.dll|DLL (*.dll)|*.dll";
                d.CheckFileExists = true;
                d.RestoreDirectory = true;
                if (d.ShowDialog(w) != DialogResult.OK) return false;
                origen = d.FileName;
            }
            if (!Path.GetFileName(origen).Equals(Integrado.Dlss5Dll, StringComparison.OrdinalIgnoreCase))
            {
                Mal(w, Tx.T("El archivo tiene que llamarse " + Integrado.Dlss5Dll + " (es: " + Path.GetFileName(origen) + ").",
                            "The file must be named " + Integrado.Dlss5Dll + " (it is: " + Path.GetFileName(origen) + ")."));
                return false;
            }
            string mal = MirarDll(origen);
            if (mal != null) { Mal(w, Tx.T("No vale como " + Integrado.Dlss5Dll + ": ", "Not valid as " + Integrado.Dlss5Dll + ": ") + mal); return false; }
            // (22-11, 1.2.4 DLSS5LEGAL) de quien es: la original de NVIDIA (firmada, solo RTX 50) o la modificada (sin firma)
            string firmante;
            int firma = FirmaNvidia.Comprobar(origen, out firmante);
            string ver = "";
            try { ver = FileVersionInfo.GetVersionInfo(origen).FileVersion ?? ""; } catch { }
            string queEs = FirmaNvidia.Texto(firma) + (ver.Length > 0 ? " · " + ver.Replace(',', '.').Replace(" ", "") : "");
            Log.Write("DLSS 5: la DLL elegida es " + (firma == FirmaNvidia.Nvidia ? "la original de NVIDIA (firma valida)" : firma == FirmaNvidia.SinFirma ? "SIN FIRMA (modificada)" : "de otro firmante: " + firmante) +
                      (ver.Length > 0 ? ", version " + ver : ""));
            try
            {
                Directory.CreateDirectory(Dir);
                if (!Path.GetFullPath(origen).Equals(Path.GetFullPath(Dll), StringComparison.OrdinalIgnoreCase))
                {
                    string tmp = Dll + ".parcial";
                    File.Copy(origen, tmp, true);
                    if (File.Exists(Dll)) File.Delete(Dll);
                    File.Move(tmp, Dll);
                }
                Log.Write("DLSS 5: el usuario ha puesto su " + Integrado.Dlss5Dll + " en extras\\ (" + new FileInfo(Dll).Length + " bytes; " +
                          (firma == FirmaNvidia.Nvidia ? "la original de NVIDIA, firmada; NVIDIA solo la soporta en RTX 50" : firma == FirmaNvidia.SinFirma ? "DLL de NVIDIA modificada, SIN FIRMA" : "firmante: " + firmante) + "; no oficial fuera de su juego)");
            }
            catch (Exception ex)
            {
                Log.Error("DLSS 5: copiando a extras\\", ex);
                Mal(w, Tx.T("No se pudo copiar a ", "Could not copy to ") + Dir + ":\r\n" + ex.Message);
                return false;
            }
            // (2.2.1, DLSS 5 en AMD) el modelo para el runtime de AMD, ya (el motor lo haria al encenderlo, con la imagen sin DLSS 5 unos segundos)
            if (Ce.GpuAmd)
            {
                string errA;
                Cursor cur = Cursor.Current;
                Cursor.Current = Cursors.WaitCursor;
                bool okA = ModeloAmd(true, out errA);
                Cursor.Current = cur;
                if (!okA)
                    Mal(w, Tx.T("DLSS 5 en AMD: no se pudo hacer el modelo con este archivo (" + errA + ").\r\n\r\nEn AMD hace falta la nvngx_dlssnr.dll 310.9.16 o 310.8.0 " +
                                "(sus pesos se comprueban uno a uno). Sin el modelo, la app sigue con FSR.",
                                "DLSS 5 on AMD: the model could not be made from this file (" + errA + ").\r\n\r\nOn AMD it needs nvngx_dlssnr.dll 310.9.16 or 310.8.0 " +
                                "(its weights are checked one by one). Without the model, the app keeps using FSR."));
            }
            // (1.2.02-1.2.4: y la carpeta dlssg_sm86 si estaba al lado, para el DLSS FG de Magpie. 1.2.4 ronda 6, QUITAFG: sin DLSS FG, ya no)
            // (22-11, 1.2.3 MOTOR5) y PrismaNr.dll ("DLSS 5" en el motor propio) si esta junto a la DLL elegida: a engine\. (1.2.4: viene ya en
            // el zip; solo si falta, para no cambiar la de esta version por una de otra)
            if (!File.Exists(PrismaNr)) { string pn = BuscarPrismaNr(origen); if (pn != null) PonerPrismaNr(w, pn); }
            // (1.2.3 MOTOR5) lo puesto, tambien fuera de la carpeta de la app: una version nueva lo recoge sola (ExtrasGuardados.cs)
            ExtrasGuardados.Guardar("añadido");
            // encenderlo
            bool on = Pregunta(w, Tx.T("Tu " + Integrado.Dlss5Dll + ": " + queEs + (firma == FirmaNvidia.Nvidia ? " (NVIDIA solo la hace funcionar en RTX 50)." : ".") +
                                       "\r\n\r\n¿Encender DLSS 5 ya? (Jugando se enciende y se apaga con el botón A del mando.)",
                                       "Your " + Integrado.Dlss5Dll + ": " + queEs + (firma == FirmaNvidia.Nvidia ? " (NVIDIA only makes it work on RTX 50)." : ".") +
                                       "\r\n\r\nTurn DLSS 5 on now? (While playing, the controller's A button turns it on and off.)"), MessageBoxIcon.Question);
            PonerActivo(on);
            Integrado.Dlss5Rever();
            return true;
        }

        // (2.2.1, DLSS 5 en AMD) El modelo de la red para el runtime de AMD (engine\amd\dlssnr-amd\CC_SMALL_FP8.bin y CC_SILVER_AARDWOLD.bin), hecho
        // en ESTE PC desde extras\nvngx_dlssnr.dll con engine\amd\dlssnr_extract_model.exe (las herramientas de modelo de mochizuki0323, MIT;
        // solo leen los pesos de la DLL, no la cargan, y comprueban cada uno con su SHA-256). No sale de este PC ni va en ningun paquete.
        // rehacer = aunque ya este (otra DLL). true = listo
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string nuevo, string existente, IntPtr sa);

        public static string AmdDir { get { return Path.Combine(Paths.AppDir, @"engine\amd"); } }

        public static bool ModeloAmd(bool rehacer, out string err)
        {
            err = "";
            string dir = Path.Combine(AmdDir, "dlssnr-amd"), exe = Path.Combine(AmdDir, "dlssnr_extract_model.exe");
            string small = Path.Combine(dir, "CC_SMALL_FP8.bin"), big = Path.Combine(dir, "CC_SILVER_AARDWOLD.bin");
            try
            {
                if (!rehacer && File.Exists(small)) return true;
                if (!HayDlss5) { err = Tx.T("no está extras\\" + Integrado.Dlss5Dll, "extras\\" + Integrado.Dlss5Dll + " is missing"); return false; }
                if (!File.Exists(exe)) { err = Tx.T("falta ", "missing ") + exe; return false; }
                Directory.CreateDirectory(dir);
                foreach (string f in new[] { small, big, Path.Combine(dir, "dlssnr-small.bin"), Path.Combine(dir, "dlssnr.bin") })
                    if (File.Exists(f)) File.Delete(f);
                ProcessStartInfo psi = new ProcessStartInfo(exe, "\"" + Dll + "\" \"" + dir + "\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                string salida;
                int code;
                using (Process p = Process.Start(psi))
                {
                    System.Threading.Tasks.Task<string> eo = p.StandardError.ReadToEndAsync();
                    string so = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } err = Tx.T("tardaba demasiado", "took too long"); return false; }
                    salida = (so + eo.Result).Trim();
                    code = p.ExitCode;
                }
                try { File.WriteAllText(Path.Combine(AmdDir, "modelo.log"), salida); } catch { }
                string a = Path.Combine(dir, "dlssnr-small.bin"), b = Path.Combine(dir, "dlssnr.bin");
                if (code != 0 || !File.Exists(a)) { err = salida.Length > 0 ? salida.Replace("\r\n", " ") : "codigo " + code; Log.Write("DLSS 5 en AMD: el modelo no se pudo hacer: " + err); return false; }
                if (!CreateHardLink(small, a, IntPtr.Zero)) File.Copy(a, small, true);
                if (File.Exists(b) && !CreateHardLink(big, b, IntPtr.Zero)) File.Copy(b, big, true);
                Log.Write("DLSS 5 en AMD: modelo hecho en este PC desde " + Dll + " (" + salida.Replace("\r\n", " / ") + ")");
                return true;
            }
            catch (Exception ex) { err = ex.Message; Log.Error("DLSS 5 en AMD: modelo", ex); return false; }
        }

        // (22-11, 1.2.3 MOTOR5) PrismaNr.dll junto a la DLL elegida: en su carpeta o hasta dos mas arriba (X\PrismaNr.dll o
        // X\engine\PrismaNr.dll). null = no esta. (Solo la busca: PonerPrismaNr mira que valga)
        public static string BuscarPrismaNr(string dll)
        {
            try
            {
                string x = Path.GetDirectoryName(Path.GetFullPath(dll));
                for (int i = 0; i < 3 && !string.IsNullOrEmpty(x); i++, x = Path.GetDirectoryName(x))
                    foreach (string c in new[] { Path.Combine(x, "PrismaNr.dll"), Path.Combine(x, @"engine\PrismaNr.dll") })
                        if (File.Exists(c)) return c;
            }
            catch { }
            return null;
        }

        // A engine\ si es una DLL de 64 bits y no es la misma que ya hay (sin preguntar; solo avisa si no se puede: el motor abierto la tiene cargada)
        static void PonerPrismaNr(IWin32Window w, string de)
        {
            string m = MirarDll(de);
            if (m != null) { Log.Write("PrismaNr.dll junto a la DLL no vale (" + m + "): no se copia"); return; }
            try
            {
                if (Path.GetFullPath(de).Equals(Path.GetFullPath(PrismaNr), StringComparison.OrdinalIgnoreCase)) return;
                FileInfo a = new FileInfo(de), b = new FileInfo(PrismaNr);
                if (b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc) return;
                Directory.CreateDirectory(Path.GetDirectoryName(PrismaNr));
                string tmp = PrismaNr + ".parcial";
                File.Copy(de, tmp, true);
                if (File.Exists(PrismaNr)) File.Delete(PrismaNr);
                File.Move(tmp, PrismaNr);
                Log.Write("DLSS 5 en el motor propio: PrismaNr.dll de " + de + " puesta en engine\\ (" + a.Length + " bytes; pieza propia del motor)");
            }
            catch (Exception ex)
            {
                Log.Error("PrismaNr.dll: copiando a engine\\", ex);
                Mal(w, Tx.T("No se pudo poner PrismaNr.dll en engine\\ (si el motor está abierto, cierra la app y vuelve a añadir DLSS 5):\r\n",
                            "Could not put PrismaNr.dll in engine\\ (if the engine is open, close the app and add DLSS 5 again):\r\n") + ex.Message);
            }
        }

        // Fuera de extras\ (y la copia de magpie\ que puso la app, con su marca: si Magpie la tiene abierta, se quita al volver a abrir la app)
        static void QuitarSm86()
        {
            foreach (string d in new[] { Sm86, Sm86Viejo }) if (Directory.Exists(d)) Directory.Delete(d, true);
            string mag = Path.Combine(Paths.MagpieDir, @"runtimes\dlssg_sm86");
            try { if (File.Exists(mag + ".de_extras")) { if (Directory.Exists(mag)) Directory.Delete(mag, true); File.Delete(mag + ".de_extras"); } } catch { }
        }

        public static void PonerActivo(bool on)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Paths.Dlss5OnFile));
                Guardado.Escribir(Paths.Dlss5OnFile, on ? "1" : "0");
                Log.Write("DLSS 5 " + (on ? "encendido" : "apagado") + " al anadirlo");
            }
            catch (Exception ex) { Log.Error("DLSS 5 activo", ex); }
        }

        // true = quitado
        public static bool Quitar(IWin32Window w)
        {
            if (!HayDlss5 && !HaySm86) return false;
            if (!Pregunta(w, Tx.T("¿Quitar DLSS 5? Se borran de la carpeta extras\\ de la app " + Integrado.Dlss5Dll + (HaySm86 ? " y dlssg_sm86" : "") +
                                  " (tu archivo original no se toca).", "Remove DLSS 5? " + Integrado.Dlss5Dll + (HaySm86 ? " and dlssg_sm86 are" : " is") +
                                  " deleted from the app's extras\\ folder (your original file is not touched)."), MessageBoxIcon.Question))
                return false;
            try
            {
                if (File.Exists(Dll)) File.Delete(Dll);
                // (2.2.1, DLSS 5 en AMD) y el modelo hecho con ella en este PC
                try
                {
                    string md = Path.Combine(AmdDir, "dlssnr-amd");
                    foreach (string f in new[] { "CC_SMALL_FP8.bin", "CC_SILVER_AARDWOLD.bin", "dlssnr-small.bin", "dlssnr.bin" })
                        if (File.Exists(Path.Combine(md, f))) File.Delete(Path.Combine(md, f));
                }
                catch (Exception ex) { Log.Error("Quitando el modelo de DLSS 5 en AMD (si el motor esta abierto, se quita al cerrarlo)", ex); }
                QuitarSm86();
                string mag = Path.Combine(Paths.MagpieDir, Integrado.Dlss5Dll);
                try { if (File.Exists(mag + ".de_extras")) { if (File.Exists(mag)) File.Delete(mag); File.Delete(mag + ".de_extras"); } } catch { }
                Integrado.Dlss5Rever();
                Log.Write("DLSS 5 quitado por el usuario (extras\\)");
                ExtrasGuardados.QuitarDlss5();   // (1.2.3 MOTOR5: y de lo guardado fuera de la app: una version nueva ya no lo recoge)
                if (File.Exists(mag) && !File.Exists(mag + ".de_extras"))
                    Mal(w, Tx.T("Hay otra " + Integrado.Dlss5Dll + " puesta a mano en " + Paths.MagpieDir + ": bórrala tú si tampoco la quieres.",
                                "Another " + Integrado.Dlss5Dll + " was put by hand in " + Paths.MagpieDir + ": delete it yourself if you do not want it either."));
                return true;
            }
            catch (Exception ex) { Log.Error("Quitando DLSS 5", ex); Mal(w, ex.Message); return false; }
        }

        // Lo que tiene la GPU en la deteccion ya hecha (el asistente): como si se hubiera detectado con o sin la DLL
        public static void Redetectar(Hardware hw)
        {
            foreach (GpuInfo g in hw.Gpus)
            {
                if (g.Fab == Fabricante.Amd)
                {
                    // (2.2.1, DLSS 5 en AMD) como en la deteccion (src\Deteccion\Gpu.cs)
                    bool arq = g.Familia == FamiliaGpu.AmdRdna4 || g.Familia == FamiliaGpu.AmdRdna3 || (g.Familia == FamiliaGpu.AmdRdna2 && !g.Integrada);
                    if (!arq) g.F.DlssNr.Pon(false, Tx.T("en AMD pide RX 6000 / 7000 / 9000", "on AMD needs RX 6000 / 7000 / 9000"));
                    else if (!HayDlss5) { g.F.DlssNr.Pon(false, Tx.T("no está nvngx_dlssnr.dll (extra no oficial: no va en la app)", "nvngx_dlssnr.dll not present (unofficial extra)")); g.F.DlssNr.NoOficial = false; }
                    else if (g.VramGb < 6) g.F.DlssNr.Pon(false, Tx.T("menos de 6 GB de VRAM", "under 6 GB VRAM"));
                    else { g.F.DlssNr.Pon(true, Tx.T("en AMD, experimental (modelo hecho en este PC desde tu DLL): ", "on AMD, experimental (model made on this PC from your DLL): ") + Dll); g.F.DlssNr.NoOficial = true; g.F.DlssNr.Dudoso = true; }
                    continue;
                }
                if (!g.EsRtx) continue;
                if (!HayDlss5) { g.F.DlssNr.Pon(false, Tx.T("no está nvngx_dlssnr.dll (extra no oficial: no va en la app)", "nvngx_dlssnr.dll not present (unofficial extra)")); g.F.DlssNr.NoOficial = false; }
                else if (g.VramGb < 6) g.F.DlssNr.Pon(false, Tx.T("menos de 6 GB de VRAM", "under 6 GB VRAM"));
                else
                {
                    // (22-11, 1.2.4 DLSS5LEGAL) lo que es de verdad (la original firmada de NVIDIA o la modificada sin firma), sin calcular el hash
                    string fm; int fr = FirmaNvidia.Rapida(Dll, out fm);
                    g.F.DlssNr.Pon(true, (fr == FirmaNvidia.Nvidia ? Tx.T("DLL del usuario (la original de NVIDIA, solo RTX 50; no oficial fuera de su juego): ", "user DLL (NVIDIA's original, RTX 50 only; unofficial outside its game): ")
                                                                  : Tx.T("DLL del usuario (sin firma, no oficial): ", "user DLL (unsigned, unofficial): ")) + Dll);
                    g.F.DlssNr.NoOficial = true;
                }
            }
        }

        // ---- componentes: lo que dice el asistente y la bandeja ----
        // Una linea por componente (mpv, Magpie): instalado / otra version / falta. null si no hay tabla
        public static string EstadoComponentes(out bool todoBien)
        {
            todoBien = true;
            try
            {
                if (!File.Exists(Componentes.Tabla)) return null;
                StringBuilder sb = new StringBuilder();
                foreach (Componente c in Componentes.Leer(Componentes.Tabla))
                {
                    if (!c.AlAbrir) continue;
                    int e = Componentes.Estado(c, Paths.AppDir);
                    if (e != 0) todoBien = false;
                    sb.Append("  •  ").Append(c.Titulo).Append(" ").Append(c.Version).Append(": ")
                      .Append(e == 0 ? Tx.T("instalado", "installed") : e == 1 ? Tx.T("de otra versión", "other version") : Tx.T("falta", "missing"))
                      .Append(" (").Append(c.Descripcion).Append(")\r\n");
                }
                return sb.ToString();
            }
            catch (Exception ex) { Log.Error("Componentes: estado", ex); return null; }
        }
    }

    partial class TrayApp
    {
        // (una linea en el constructor del menu, tras MenuAcercaDe): componentes, DLSS 5 y apoyo
        void MenuExtras(ContextMenuStrip menu)
        {
            menu.Items.Add(Tx.T("Componentes: comprobar / volver a descargar", "Components: check / download again"), null, delegate { MenuComponentes(); });
            ToolStripMenuItem d5 = new ToolStripMenuItem("", null, delegate
            {
                if (!Extras.Anadir(null)) return;
                Ce.PrepararExtras();
                bool asis = MessageBox.Show(Tx.T("DLSS 5 añadido. La app se vuelve a abrir para usarlo.\r\n\r\n¿Abrir antes el asistente para que ajuste DLSS 5 a tu gráfica? (recomendado)",
                                                 "DLSS 5 added. The app reopens to use it.\r\n\r\nOpen the setup wizard first so it tunes DLSS 5 for your GPU? (recommended)"),
                                            "ConsoleEnhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                if (asis) AbrirAsistente(); else CeReabrir();
            });
            ToolStripMenuItem q5 = new ToolStripMenuItem(Tx.T("Quitar DLSS 5", "Remove DLSS 5"), null, delegate
            {
                if (Extras.Quitar(null)) CeReabrir();
            });
            ToolStripMenuItem ko = new ToolStripMenuItem(Tx.T("Apoyar el proyecto (Ko-fi)", "Support the project (Ko-fi)"), null, delegate { Apoyo.Abrir(Apoyo.KoFi); });
            menu.Items.Add(d5);
            menu.Items.Add(q5);
            menu.Items.Add(ko);
            Action marcar = delegate
            {
                d5.Text = Extras.HayDlss5 ? Tx.T("Cambiar el archivo de DLSS 5…", "Change the DLSS 5 file…") : Tx.T("Añadir DLSS 5 (tu propio archivo)…", "Add DLSS 5 (your own file)…");
                q5.Visible = Extras.HayDlss5 || Extras.HaySm86;
            };
            marcar();
            menu.Opening += delegate { marcar(); };
        }

        void MenuComponentes()
        {
            bool bien;
            string est = Extras.EstadoComponentes(out bien);
            if (est == null) { MessageBox.Show(Tx.T("No está scripts\\components.json en la carpeta de la app.", "scripts\\components.json is not in the app folder."), "ConsoleEnhancer"); return; }
            string t = Tx.T("Programas libres que usa ConsoleEnhancer (se bajan de sus páginas oficiales, con su SHA-256 comprobado):\r\n\r\n",
                            "Free programs ConsoleEnhancer uses (downloaded from their official pages, SHA-256 checked):\r\n\r\n") + est + "\r\n" +
                       Tx.T("NVIDIA Streamline / DLSS / Reflex (engine\\): vienen en el zip.\r\n\r\n", "NVIDIA Streamline / DLSS / Reflex (engine\\): included in the zip.\r\n\r\n") +
                       (bien ? Tx.T("Todo está bien. ¿Volver a descargarlos igualmente (repara una instalación dañada)? La app se cierra y se vuelve a abrir.",
                                    "Everything is fine. Download them again anyway (repairs a damaged install)? The app closes and reopens.")
                             : Tx.T("Falta algo o es de otra versión. ¿Descargarlo ahora? La app se cierra y se vuelve a abrir.",
                                    "Something is missing or outdated. Download it now? The app closes and reopens."));
            if (MessageBox.Show(t, "ConsoleEnhancer", MessageBoxButtons.YesNo, bien ? MessageBoxIcon.Information : MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                string exe = System.Reflection.Assembly.GetEntryAssembly().Location;
                ProcessStartInfo psi = new ProcessStartInfo(exe, (bien ? "--componentes-reparar " : "") + "--esperar-salida");
                psi.UseShellExecute = false;
                Process.Start(psi);
                Log.Write("Componentes pedidos desde la bandeja (" + (bien ? "volver a bajar" : "faltan") + "): la app se cierra y se abre otra vez");
                QuitRequested();
            }
            catch (Exception ex) { Log.Error("Componentes desde la bandeja", ex); }
        }
    }
}
