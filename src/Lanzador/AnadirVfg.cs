// AnadirVfg.cs - (05-12-2026, 2.2.39) "Añadir VFG": como "Añadir DLSS 5", pero para las DLL del Video Effects SDK de NVIDIA que usa VFG
// (NVVideoEffects.dll, NVCVImage.dll, nvVFXVideoFrameGeneration.dll y, si estan al lado, las de VFG Upscaling y cudart). La licencia
// del SDK no deja repartirlas: no van en el zip de GitHub y sin ellas VFG no sale (Config.VfgDir, TiposGeneracion.cs). Al arrancar,
// si faltan, se buscan en ESTE PC (BuscaExtras.AlArrancar, una vez: games\vfg_buscado.txt) y se pregunta; desde el panel, cuando quiera.
// Se copian a %LOCALAPPDATA%\ConsoleEnhancer\vfx: el lanzador y el motor ya miran ahi (EngineFgVfx.cs) y una version nueva las encuentra
// sin volver a copiarlas. Nada se descarga. C# 5.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    static class AnadirVfg
    {
        public const string DllFg = "nvVFXVideoFrameGeneration.dll";
        static readonly string[] Necesarias = { "NVVideoEffects.dll", "NVCVImage.dll", DllFg };
        // (las de VFG Upscaling -VfgUpscaling.cs- y el runtime de CUDA, si estan junto a las de base)
        static readonly string[] Opcionales = { "cudart64_12.dll", "nvVFXVideoSuperRes.dll", "nvngx_vsr.dll", "nvngxruntime.dll", "nvVFXUpscale.dll" };

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ConsoleEnhancer\vfx"); } }
        public static bool Hay { get { return Config.VfgDir().Length > 0; } }

        public static bool Completa(string carpeta)
        {
            foreach (string n in Necesarias) if (!File.Exists(Path.Combine(carpeta, n))) return false;
            return true;
        }

        static string Tam(long b) { return (b / 1048576.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB"; }

        // Copia la carpeta encontrada a Dir. null = bien; si no, el error
        public static string Copiar(string origen) { return CopiarA(origen, Dir); }
        public static string CopiarA(string origen, string dest)
        {
            try
            {
                if (!Completa(origen)) return Tx.T("en esa carpeta faltan DLL del SDK (hacen falta NVVideoEffects.dll, NVCVImage.dll y " + DllFg + ")",
                                                   "that folder is missing SDK DLLs (NVVideoEffects.dll, NVCVImage.dll and " + DllFg + " are needed)");
                if (Path.GetFullPath(origen).TrimEnd('\\').Equals(Path.GetFullPath(dest).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
                Directory.CreateDirectory(dest);
                long total = 0;
                List<string> todas = new List<string>(Necesarias); todas.AddRange(Opcionales);
                foreach (string n in todas)
                {
                    string de = Path.Combine(origen, n);
                    if (!File.Exists(de)) continue;
                    string a = Path.Combine(dest, n), tmp = a + ".parcial";
                    File.Copy(de, tmp, true);
                    if (File.Exists(a)) File.Delete(a);
                    File.Move(tmp, a);
                    total += new FileInfo(a).Length;
                }
                Log.Write("VFG: DLL del SDK de NVIDIA copiadas de " + origen + " a " + dest + " (" + Tam(total) + ")");
                return null;
            }
            catch (Exception ex)
            {
                Log.Error("VFG: copiando las DLL del SDK", ex);
                return ex.Message;
            }
        }

        static string Aviso()
        {
            return Tx.T("NVIDIA VFG (generación de fotogramas de NVIDIA, RTX) necesita las DLL del NVIDIA Video Effects SDK. " +
                        "Su licencia no deja repartirlas, así que no vienen en el paquete de ConsoleEnhancer: se usan las que ya tengas en este PC. " +
                        "No se descarga nada.",
                        "NVIDIA VFG (NVIDIA's frame generation, RTX) needs the NVIDIA Video Effects SDK DLLs. Their licence does not allow " +
                        "redistributing them, so they are not in the ConsoleEnhancer package: the ones already on this PC are used. Nothing is downloaded.");
        }

        static void Hecho(IWin32Window w, string err, string origen)
        {
            if (err == null)
                MessageBox.Show(w, Tx.T("Listo: VFG ya sale como tipo de generación (copiado a " + Dir + ").",
                                        "Done: VFG now shows up as a frame generation type (copied to " + Dir + ")."),
                                "ConsoleEnhancer", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(w, Tx.T("No se pudo copiar de " + origen + ":\r\n", "Could not copy from " + origen + ":\r\n") + err,
                                "ConsoleEnhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Al arrancar (BuscaExtras.AlArrancar), con lo encontrado: preguntar y copiar
        public static void Ofrecer(IWin32Window w, string carpeta, int cuantas)
        {
            DialogResult q = MessageBox.Show(w, Aviso() + "\r\n\r\n" +
                Tx.T("En este PC están en:\r\n" + carpeta + (cuantas > 1 ? "\r\n(y en " + (cuantas - 1) + " sitio(s) más)" : "") + "\r\n\r\n¿Usarlas para VFG?",
                     "On this PC they are in:\r\n" + carpeta + (cuantas > 1 ? "\r\n(and in " + (cuantas - 1) + " more place(s))" : "") + "\r\n\r\nUse them for VFG?"),
                "ConsoleEnhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (q != DialogResult.Yes) { Log.Write("VFG: el usuario no quiere copiar las DLL de " + carpeta); return; }
            Hecho(w, Copiar(carpeta), carpeta);
        }

        // Desde el panel: buscar en el PC (cancelable) o elegir la carpeta a mano. true = puestas
        public static bool Anadir(IWin32Window w)
        {
            bool cancel;
            List<BuscaExtras.Hallazgo> l = BuscaExtras.BuscarConVentana(w, 4000, out cancel);
            List<BuscaExtras.Hallazgo> vf = l.FindAll(delegate(BuscaExtras.Hallazgo h) { return h.Tipo == BuscaExtras.TipoVfg; });
            string origen = null;
            if (vf.Count > 0)
            {
                BuscaExtras.Ordenar(vf, "");
                DialogResult q = MessageBox.Show(w, Aviso() + "\r\n\r\n" +
                    Tx.T("Encontradas en:\r\n" + vf[0].Ruta + "\r\n\r\nSí = usar esas · No = elegir otra carpeta",
                         "Found in:\r\n" + vf[0].Ruta + "\r\n\r\nYes = use those · No = pick another folder"),
                    "ConsoleEnhancer", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (q == DialogResult.Cancel) return false;
                if (q == DialogResult.Yes) origen = vf[0].Ruta;
            }
            else if (!cancel)
            {
                if (MessageBox.Show(w, Aviso() + "\r\n\r\n" + Tx.T("No se han encontrado en este PC. ¿Elegir a mano la carpeta que las tiene?",
                                                                    "They were not found on this PC. Pick the folder that has them?"),
                                    "ConsoleEnhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            }
            if (origen == null)
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = Tx.T("La carpeta con NVVideoEffects.dll, NVCVImage.dll y " + DllFg, "The folder with NVVideoEffects.dll, NVCVImage.dll and " + DllFg);
                    d.ShowNewFolderButton = false;
                    if (d.ShowDialog(w) != DialogResult.OK) return false;
                    origen = d.SelectedPath;
                    // (la instalacion del SDK: las de base en bin\)
                    if (!Completa(origen) && Completa(Path.Combine(origen, "bin"))) origen = Path.Combine(origen, "bin");
                }
            string err = Copiar(origen);
            Hecho(w, err, origen);
            return err == null;
        }
    }
}
