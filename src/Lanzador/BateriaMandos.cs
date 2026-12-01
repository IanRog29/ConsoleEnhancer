// BateriaMandos.cs - 29-11-2026 (BATERIA). C# 5
//
// El usuario: "que se vea la bateria del mando conectado en los ajustes y que avise cuando quede poca". De donde sale:
//  - DualSense (USB 0x01 byte 53, Bluetooth 0x31 byte 54) y DualShock 4 (USB 0x01 byte 30, Bluetooth 0x11 byte 32): el informe que ya lee
//    PadHub (Mandos.cs, BateriaDualSense / ParseDs4), con su estado de carga. El informe corto de Bluetooth (antes de pedir los completos) no la trae: «no se sabe».
//  - Mando Pro de Switch / Joy-Con (informe 0x30 / 0x21, byte 2): 5 escalones y si carga (solo los de Nintendo).
//  - XInput (Xbox y los que se hacen pasar por uno): XInputGetBatteryInformation, 4 escalones, sin estado de carga (MandosLista.Lee).
//  - Mando Pro de Switch 2: su informe no se sabe leer aun (sin bateria).
// Se ve en Ajustes > Bluetooth (fila «Batería de los mandos», MenuBluetooth.cs) y en la pantalla Mandos (MenuMandos.cs), con icono.
// Aviso en pantalla (rojo, como los fallos: sale aunque los textos de la app esten en No) al bajar a aviso_bateria_pct (15 %) y otra vez a
// 5 %, una vez por bajada (vuelve a avisar si se carga y baja otra vez). aviso_bateria=0 = sin aviso (como antes).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        public static bool AvisoBateria = true;     // aviso_bateria
        public static int AvisoBateriaPct = 15;     // aviso_bateria_pct (5-50): el primer aviso; el segundo, a 5 %

        public bool CeParseBateria(string key, string val)
        {
            int n;
            switch (key)
            {
                case "aviso_bateria": AvisoBateria = val.Trim() != "0"; return true;
                case "aviso_bateria_pct": if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) AvisoBateriaPct = Math.Max(5, Math.Min(50, n)); return true;
            }
            return false;
        }
    }

    static class BateriaTexto
    {
        // "70 %", "70 % · cargando", "llena", "baja" (escalones)...; "" si no se sabe
        public static string De(MandoVisto m)
        {
            if (m == null || m.Bateria == -1 || m.Bateria < -2) return "";
            if (m.Bateria == -2) return Tx.T("con cable", "wired");
            string v;
            if (m.Llena) v = Tx.T("llena", "full");
            else if (m.Niveles) v = m.Bateria >= 90 ? Tx.T("alta", "high") : m.Bateria >= 45 ? Tx.T("media", "medium") : m.Bateria > 5 ? Tx.T("baja", "low") : Tx.T("casi vacía", "almost empty");
            else v = m.Bateria.ToString(CultureInfo.InvariantCulture) + " %";
            if (m.Cargando) v += Tx.T(" · cargando", " · charging");
            return v;
        }

        // la fila del menu: "DualSense 70 % · cargando   ·   Mando Xbox media"
        public static string Resumen(List<MandoVisto> l)
        {
            StringBuilder sb = new StringBuilder();
            int sin = 0;
            foreach (MandoVisto m in l)
            {
                string t = De(m);
                if (t.Length == 0) { sin++; continue; }
                if (sb.Length > 0) sb.Append("   ·   ");
                sb.Append(m.Nombre).Append(' ').Append(t);
            }
            if (sb.Length == 0) return l.Count == 0 ? Tx.T("Ningún mando conectado", "No controller connected") : Tx.T("Estos mandos no dicen su batería", "These controllers do not report their battery");
            return sb.ToString();
        }

        // Una pila pequeña: el contorno, el borne y el relleno por la carga (rojo a 15 % o menos), y un rayo si carga
        public static void Icono(Graphics g, RectangleF r, int pct, bool cargando, Color c)
        {
            if (pct < 0) return;
            SmoothingMode sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                float bw = r.Width * 0.86f, bh = Math.Min(r.Height, r.Width * 0.5f), x = r.X, y = r.Y + (r.Height - bh) / 2, lw = Math.Max(1f, bh * 0.12f);
                using (Pen p = new Pen(c, lw)) g.DrawRectangle(p, x, y, bw, bh);
                using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, x + bw, y + bh * 0.3f, r.Width - bw, bh * 0.4f);
                float f = Math.Max(0.06f, Math.Min(1f, pct / 100f));
                Color fc = pct <= 15 && !cargando ? Color.FromArgb(255, 238, 84, 84) : c;
                using (SolidBrush b = new SolidBrush(fc)) g.FillRectangle(b, x + lw * 1.5f, y + lw * 1.5f, (bw - lw * 3f) * f, bh - lw * 3f);
                if (cargando)
                {
                    float cx = x + bw / 2, cy = y + bh / 2, s = bh * 0.42f;
                    PointF[] rayo = { new PointF(cx + s * 0.2f, cy - s), new PointF(cx - s * 0.5f, cy + s * 0.15f), new PointF(cx, cy + s * 0.15f),
                                      new PointF(cx - s * 0.2f, cy + s), new PointF(cx + s * 0.5f, cy - s * 0.15f), new PointF(cx, cy - s * 0.15f) };
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 255, 214, 64))) g.FillPolygon(b, rayo);
                    using (Pen p = new Pen(Color.FromArgb(200, 20, 20, 24), Math.Max(1f, lw * 0.6f))) g.DrawPolygon(p, rayo);
                }
            }
            finally { g.SmoothingMode = sm; }
        }
    }

    partial class TrayApp
    {
        // por mando: 0 = sin avisar, 1 = avisado a aviso_bateria_pct, 2 = avisado a 5 %
        static readonly Dictionary<string, int> batAvisado = new Dictionary<string, int>();
        static DateTime batMirado = DateTime.MinValue;

        // (desde Ps5PadTick, cada ~50 ms: se mira cada 5 s)
        void BateriaTick()
        {
            if (!Config.AvisoBateria) return;
            DateTime ahora = DateTime.UtcNow;
            if ((ahora - batMirado).TotalSeconds < 5) return;
            batMirado = ahora;
            try
            {
                List<MandoVisto> l = MandosLista.Lee();
                HashSet<string> vistos = new HashSet<string>();
                foreach (MandoVisto m in l)
                {
                    vistos.Add(m.Id);
                    int antes; batAvisado.TryGetValue(m.Id, out antes);
                    int nivel = BateriaNivelAviso(m.Bateria, m.Cargando, Config.AvisoBateriaPct, antes);
                    if (nivel > antes)
                    {
                        string t = BateriaTexto.De(m);
                        OsdWarn(nivel == 2 ? Tx.T("Batería casi agotada · " + m.Nombre + " " + t + ": cárgalo ya", "Battery almost empty · " + m.Nombre + " " + t + ": charge it now")
                                           : Tx.T("Batería baja · " + m.Nombre + " " + t, "Low battery · " + m.Nombre + " " + t), "6000");
                        Log.Write("Mandos: bateria baja (" + (nivel == 2 ? "5 %" : Config.AvisoBateriaPct + " %") + "): " + m.Nombre + " " + m.Bateria + " %" + (m.Niveles ? " (por escalones)" : ""));
                    }
                    batAvisado[m.Id] = nivel;
                }
                foreach (string id in new List<string>(batAvisado.Keys)) if (!vistos.Contains(id)) batAvisado.Remove(id);
            }
            catch (Exception ex) { Log.Error("Mandos: aviso de bateria", ex); }
        }

        // Lo que toca segun la bateria y lo ya avisado: sube a 1 / 2 al bajar de los umbrales; vuelve a 0 al cargar o con 10 puntos por
        // encima del umbral (para no avisar otra vez por una lectura que baila). Pura, para probarla sin mandos
        internal static int BateriaNivelAviso(int pct, bool cargando, int umbral, int antes)
        {
            if (pct < 0) return antes;              // (no se sabe / con cable: se deja como estaba)
            if (cargando) return 0;
            if (pct <= 5) return 2;
            if (pct <= umbral) return Math.Max(antes, 1) == 2 ? 2 : 1;
            if (pct >= umbral + 10) return 0;
            return antes;
        }

        // Pruebas sin mandos (por reflexion desde un guion, como MandosRoles.Autoprueba)
        public static List<string> BateriaAutoprueba()
        {
            List<string> r = new List<string>();
            Action<string, bool> ck = delegate (string n, bool ok) { r.Add((ok ? "OK    " : "FALLO ") + n); };
            ck("80 %: nada", BateriaNivelAviso(80, false, 15, 0) == 0);
            ck("15 %: primer aviso", BateriaNivelAviso(15, false, 15, 0) == 1);
            ck("12 % ya avisado: no repite", BateriaNivelAviso(12, false, 15, 1) == 1);
            ck("5 %: segundo aviso", BateriaNivelAviso(5, false, 15, 1) == 2);
            ck("lectura que baila a 18 %: sin rearmar", BateriaNivelAviso(18, false, 15, 1) == 1);
            ck("cargando: se rearma", BateriaNivelAviso(10, true, 15, 2) == 0);
            ck("25 %: se rearma", BateriaNivelAviso(25, false, 15, 1) == 0);
            ck("no se sabe: igual", BateriaNivelAviso(-1, false, 15, 1) == 1);
            ck("texto DualSense 75 % cargando", BateriaTexto.De(new MandoVisto { Bateria = 75, Cargando = true }).StartsWith("75 %", StringComparison.Ordinal));
            return r;
        }
    }
}
