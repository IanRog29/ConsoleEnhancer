// MenuSonidos.cs - (1.3.5, ronda 13) los soniditos del menu de ajustes: cortos, bajitos, generados aqui (senos con envolvente, nada de archivos ni
// licencias). Se sintetizan una vez como WAV en memoria y se tocan con PlaySound (winmm) desde un hilo propio: la interfaz no espera y no se toca el
// audio de la consola ni la salida del motor (es el mezclador normal de Windows, como cualquier aviso). Con la tecla repetida (mantener una flecha)
// se espacian (no se amontonan).
// C# 5
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConsoleEnhancer
{
    enum Snd { Mover, Valor, Aceptar, Atras, Pestana, Abrir, Cerrar, Exito, Error, Tecla }

    static class SonidosMenu
    {
        [DllImport("winmm.dll")] static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint flags);
        const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

        const int Hz = 32000;
        const double Volumen = 0.30;   // (0..1 de la onda; ~30 %: discreto)

        static readonly object sync = new object();
        static readonly Dictionary<Snd, IntPtr> bufs = new Dictionary<Snd, IntPtr>();   // (fijos en memoria no administrada: PlaySound asincrono los sigue leyendo)
        static Thread hilo;
        static readonly AutoResetEvent aviso = new AutoResetEvent(false);
        static volatile int pedido = -1;
        static int ultimoMs;
        static Snd ultimoSnd = Snd.Abrir;

        // Siempre activos (ya no hay opcion para quitarlos). Pruebas (PNG): Mudo
        public static bool Mudo;   // (AjPruebaPng)

        // Toca un sonido (no espera). Los de moverse se espacian a 55 ms (y no pisan a uno mas importante hace menos de 90 ms)
        public static void Toca(Snd s)
        {
            if (Mudo) return;
            try
            {
                int now = Environment.TickCount;
                int dt = unchecked(now - ultimoMs);
                bool suave = s == Snd.Mover || s == Snd.Valor || s == Snd.Tecla;
                if (suave && dt >= 0 && dt < 55) return;
                if (suave && ultimoSnd != Snd.Mover && ultimoSnd != Snd.Valor && ultimoSnd != Snd.Tecla && dt >= 0 && dt < 90) return;
                ultimoMs = now; ultimoSnd = s;
                pedido = (int)s;
                lock (sync)
                {
                    if (hilo == null)
                    {
                        hilo = new Thread(Bucle) { IsBackground = true, Name = "Sonidos del menu", Priority = ThreadPriority.BelowNormal };
                        hilo.Start();
                    }
                }
                aviso.Set();
            }
            catch { }
        }

        static void Bucle()
        {
            try
            {
                foreach (Snd s in (Snd[])Enum.GetValues(typeof(Snd))) Prepara(s);
            }
            catch (Exception ex) { Log.Error("Sonidos del menu: sintetizando", ex); return; }
            while (true)
            {
                aviso.WaitOne();
                int p = pedido; pedido = -1;
                if (p < 0) continue;
                try
                {
                    IntPtr b;
                    if (bufs.TryGetValue((Snd)p, out b)) PlaySound(b, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
                }
                catch { }
            }
        }

        static void Prepara(Snd s)
        {
            byte[] wav = Sintetiza(Notas(s));
            IntPtr p = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, p, wav.Length);
            bufs[s] = p;
        }

        // (frecuencia en Hz, milisegundos, amplitud 0..1, decaimiento ms); 0 Hz = silencio
        struct Nota { public double F, Ms, A, Tau; public Nota(double f, double ms, double a, double tau) { F = f; Ms = ms; A = a; Tau = tau; } }

        static Nota[] Notas(Snd s)
        {
            switch (s)
            {
                case Snd.Mover:   return new[] { new Nota(1250, 26, 0.55, 7) };                                  // un tic suave
                case Snd.Valor:   return new[] { new Nota(820, 30, 0.7, 9), new Nota(1040, 36, 0.7, 11) };
                case Snd.Aceptar: return new[] { new Nota(660, 38, 0.8, 14), new Nota(990, 56, 0.8, 22) };
                case Snd.Atras:   return new[] { new Nota(740, 36, 0.7, 13), new Nota(494, 56, 0.7, 20) };
                case Snd.Pestana: return new[] { new Nota(900, 28, 0.65, 9), new Nota(1350, 40, 0.65, 14) };
                case Snd.Abrir:   return new[] { new Nota(523, 34, 0.7, 14), new Nota(659, 34, 0.7, 14), new Nota(880, 60, 0.7, 24) };
                case Snd.Cerrar:  return new[] { new Nota(784, 30, 0.65, 12), new Nota(587, 30, 0.65, 12), new Nota(440, 56, 0.65, 22) };
                case Snd.Exito:   return new[] { new Nota(784, 40, 0.8, 16), new Nota(988, 40, 0.8, 16), new Nota(1319, 90, 0.8, 38) };
                case Snd.Error:   return new[] { new Nota(220, 55, 0.85, 40), new Nota(165, 90, 0.85, 55) };
                default:          return new[] { new Nota(1650, 18, 0.45, 5) };                                   // Tecla: un clic fino
            }
        }

        static byte[] Sintetiza(Nota[] notas)
        {
            List<short> m = new List<short>();
            foreach (Nota n in notas)
            {
                int cuenta = (int)(Hz * n.Ms / 1000.0), ataque = Math.Max(1, (int)(Hz * 0.003)), suelta = Math.Max(1, (int)(Hz * 0.006));
                for (int i = 0; i < cuenta; i++)
                {
                    double t = i / (double)Hz;
                    double env = Math.Exp(-(i * 1000.0 / Hz) / n.Tau);            // decae
                    if (i < ataque) env *= i / (double)ataque;                     // sin clic al empezar
                    if (i > cuenta - suelta) env *= Math.Max(0, (cuenta - i) / (double)suelta);   // ni al acabar
                    double v = Math.Sin(2 * Math.PI * n.F * t) + 0.18 * Math.Sin(4 * Math.PI * n.F * t);   // el seno y un poco de su octava: mas calido
                    m.Add((short)Math.Round(v / 1.18 * env * n.A * Volumen * 32767));
                }
            }
            for (int i = 0; i < Hz / 100; i++) m.Add(0);   // 10 ms de silencio al final
            int datos = m.Count * 2;
            using (MemoryStream ms = new MemoryStream(44 + datos))
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + datos);
                w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Hz); w.Write(Hz * 2); w.Write((short)2); w.Write((short)16);
                w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(datos);
                foreach (short x in m) w.Write(x);
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
