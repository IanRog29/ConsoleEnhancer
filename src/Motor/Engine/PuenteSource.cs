// PuenteSource.cs - (06-12-2026, 2.2.43, RPINTEGRADO) fuente=puente: la imagen de la PS5 por el Remote Play INTEGRADO (CePuentePs5.exe
// ejecutar --video 1, src\CePuente\PuenteAv.cpp): el H.264 de la PS5 ya decodificado a NV12 en la memoria compartida
// "Local\CePuentePs5Video" (3 ranuras; el puente avisa con el evento "Local\CePuentePs5VideoEv"). Se entrega cada imagen nueva como si
// fuera de la capturadora (FmtNv12). Si el puente aun no esta (se abre la sesion), se espera sin imagen.
// Prueba: ConsoleEnhancerEngine.exe --test-puente [segundos] (con CePuentePs5 prueba-video o una sesion en marcha).
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConsoleEnhancer.Motor
{
    unsafe sealed class PuenteSource : IFrameSource
    {
        public event FrameHandler Frame;
        public string Name { get { return "Remote Play integrado de la PS5 (CePuentePs5)"; } }
        Thread th;
        volatile bool stop;
        public volatile int Frames;
        public volatile int LastW, LastH;
        public Action<IntPtr, int, int, int> Peek;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint hi, uint lo, UIntPtr n);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenEventW(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

        // Igual que VidHdr / VidSlot de PuenteAv.cpp (pack 8)
        const int OffMagic = 0, OffSlotBytes = 12, OffLatest = 16, OffReading = 20, OffWriterPid = 24, OffSlots = 32, SlotSize = 32, DataOff = 4096;
        const uint Magic = 0x31564543;

        public void Start()
        {
            th = new Thread(Run) { IsBackground = true, Name = "Fuente puente PS5" };
            th.Start();
        }

        public void Dispose()
        {
            stop = true;
            try { if (th != null) th.Join(2000); } catch { }
        }

        void Run()
        {
            long lastLog = 0;
            while (!stop)
            {
                IntPtr map = OpenFileMappingW(0x0002 | 0x0004, false, "Local\\CePuentePs5Video");   // (FILE_MAP_WRITE | READ: se escribe "reading")
                if (map == IntPtr.Zero)
                {
                    if (Clock.SinceMs(lastLog) > 10000) { Log.Write("Fuente puente: todavia no hay imagen de la PS5 (el puente abre la sesion)"); lastLog = Clock.Now; }
                    Thread.Sleep(250);
                    continue;
                }
                IntPtr ev = IntPtr.Zero, view = IntPtr.Zero;
                try
                {
                    view = MapViewOfFile(map, 0x0002 | 0x0004, 0, 0, UIntPtr.Zero);
                    if (view == IntPtr.Zero) { Thread.Sleep(250); continue; }
                    byte* b = (byte*)view;
                    if (*(uint*)(b + OffMagic) != Magic) { Thread.Sleep(100); continue; }
                    ev = OpenEventW(0x00100000, false, "Local\\CePuentePs5VideoEv");   // (SYNCHRONIZE)
                    Log.Write("Fuente puente: conectada a la imagen de la PS5");
                    Loop(b);
                }
                catch (Exception ex) { Log.Error("Fuente puente", ex); Thread.Sleep(500); }
                finally
                {
                    if (view != IntPtr.Zero) UnmapViewOfFile(view);
                    if (ev != IntPtr.Zero) CloseHandle(ev);
                    CloseHandle(map);
                }
            }
        }

        void Loop(byte* b)
        {
            IntPtr ev = OpenEventW(0x00100000, false, "Local\\CePuentePs5VideoEv");
            try
            {
                long lastSeq = 0; long lastFrame = Clock.Now;
                uint slotBytes = *(uint*)(b + OffSlotBytes);
                int* latest = (int*)(b + OffLatest), reading = (int*)(b + OffReading), writer = (int*)(b + OffWriterPid);
                while (!stop)
                {
                    if (ev != IntPtr.Zero) WaitForSingleObject(ev, 100); else Thread.Sleep(2);
                    if (*writer == 0) { Log.Write("Fuente puente: el puente se ha cerrado"); return; }   // (AvFin)
                    int idx = Volatile.Read(ref *latest);
                    if (idx < 0 || idx > 2)
                    {
                        if (Clock.SinceMs(lastFrame) > 10000) { Log.Write("Fuente puente: sin imagenes de la PS5"); lastFrame = Clock.Now; }
                        continue;
                    }
                    Interlocked.Exchange(ref *reading, idx);
                    if (Volatile.Read(ref *latest) != idx) { Interlocked.Exchange(ref *reading, -1); continue; }   // (otra mas nueva: a por ella)
                    byte* sl = b + OffSlots + idx * SlotSize;
                    long seq = Volatile.Read(ref *(long*)sl);
                    if (seq != lastSeq)
                    {
                        lastSeq = seq;
                        int w = *(int*)(sl + 16), h = *(int*)(sl + 20), pitch = *(int*)(sl + 24);
                        IntPtr data = (IntPtr)(b + DataOff + (long)idx * slotBytes);
                        long arrival = Clock.Now;
                        lastFrame = arrival;
                        LastW = w; LastH = h;
                        if (Peek != null) Peek(data, pitch, w, h);
                        FrameHandler f = Frame;
                        if (f != null && w > 0 && h > 0) f(data, pitch, w, h, Shaders.FmtNv12, arrival, seq);
                        Frames++;
                    }
                    Interlocked.Exchange(ref *reading, -1);
                }
            }
            finally { if (ev != IntPtr.Zero) CloseHandle(ev); }
        }

        // ------------------------------------------------------------------------------------------------ --test-puente [s]
        public static int Prueba(double secs)
        {
            PuenteSource ps = new PuenteSource();
            string bmp = Path.Combine(Program.DataDir, "test_puente.bmp");
            bool saved = false;
            ps.Peek = delegate (IntPtr data, int pitch, int w, int h)
            {
                if (saved || ps.Frames < 30) return;
                saved = true;
                try { SaveNv12(bmp, data, pitch, w, h); } catch (Exception ex) { Console.WriteLine("bmp: " + ex.Message); }
            };
            long t0 = Clock.Now;
            ps.Start();
            Thread.Sleep((int)(secs * 1000));
            ps.Dispose();
            double s = Clock.SinceMs(t0) / 1000.0;
            Console.WriteLine("imagenes: " + ps.Frames + " en " + s.ToString("0.0", CultureInfo.InvariantCulture) + " s (" + (ps.Frames / s).ToString("0.0", CultureInfo.InvariantCulture) + "/s), tamaño " + ps.LastW + "x" + ps.LastH + (saved ? ", " + bmp : ""));
            return ps.Frames > 0 ? 0 : 1;
        }

        static void SaveNv12(string path, IntPtr data, int pitch, int w, int h)
        {
            byte* y = (byte*)data, uv = y + (long)pitch * h;
            using (BinaryWriter bw = new BinaryWriter(File.Create(path)))
            {
                int row = w * 3, pad = (4 - row % 4) % 4;
                bw.Write((ushort)0x4D42); bw.Write(54 + (row + pad) * h); bw.Write(0); bw.Write(54);
                bw.Write(40); bw.Write(w); bw.Write(-h); bw.Write((ushort)1); bw.Write((ushort)24); bw.Write(0); bw.Write((row + pad) * h); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
                byte[] line = new byte[row + pad];
                for (int r = 0; r < h; r++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int Y = y[(long)r * pitch + x] - 16, U = uv[(long)(r / 2) * pitch + (x & ~1)] - 128, V = uv[(long)(r / 2) * pitch + (x & ~1) + 1] - 128;
                        int R = (298 * Y + 459 * V + 128) >> 8, G = (298 * Y - 55 * U - 136 * V + 128) >> 8, B = (298 * Y + 541 * U + 128) >> 8;   // (BT.709)
                        line[x * 3] = (byte)Math.Max(0, Math.Min(255, B)); line[x * 3 + 1] = (byte)Math.Max(0, Math.Min(255, G)); line[x * 3 + 2] = (byte)Math.Max(0, Math.Min(255, R));
                    }
                    bw.Write(line);
                }
            }
        }
    }
}
