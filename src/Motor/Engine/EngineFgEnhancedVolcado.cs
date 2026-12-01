using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFgEnhancedVolcado.cs - 25-11-2026 (1.3.5 ronda 12, EFG). SOLO PRUEBAS: lo que el hilo de Enhanced FG copia a la cadena (inventadas
    // y reales), a media resolucion en JPEG, con la hora del contenido de la real y el instante T de la inventada (meta.txt), para medir la
    // calidad de lo que de verdad sale del motor contra la verdad del video (test=archivo + test_archivo_registro). De serie apagado: nada se
    // crea. efg_volcado=<carpeta>, efg_volcado_desde=N (copias que se saltan), efg_volcado_n=N, efg_volcado_reales=0/1 (tambien las reales).
    partial class Settings
    {
        public string EfgDump = "";
        public int EfgDumpFrom = 120, EfgDumpN = 200;
        public bool EfgDumpReals = false;

        bool ApplyEfgVolcado(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "efg_volcado": EfgDump = val.Trim().Trim('"'); return true;
                case "efg_volcado_desde": EfgDumpFrom = Math.Max(0, I(val)); return true;
                case "efg_volcado_n": EfgDumpN = Math.Max(1, I(val)); return true;
                case "efg_volcado_reales": EfgDumpReals = B(val); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        const int EvRing = 8;
        int evPrep;   // (2.1.4) 0 = sin pedir, 1 = reservando la memoria aparte
        readonly ID3D12Resource[] evRb = new ID3D12Resource[EvRing];
        readonly IntPtr[] evPtr = new IntPtr[EvRing];
        readonly ulong[] evFence = new ulong[EvRing];
        readonly string[] evMeta = new string[EvRing];
        readonly long[] evOrder = new long[EvRing];
        readonly bool[] evUsed = new bool[EvRing];
        readonly long[] evSlotContent = new long[EfgSets];
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT evFp;
        bool evReady;
        int evSeen, evTaken, evPending = -1, evLost;
        long evSeq;
        float evGenT; bool evGenDup;
        Thread evThread;
        readonly object evLock = new object();

        // (EfgDoJob) la hora del contenido de la real de la ranura c
        void EfgVolSlot(int c, long content) { if (s.EfgDump.Length > 0 && c >= 0 && c < EfgSets) evSlotContent[c] = content; }
        // (EfgGenList) lo de la inventada que se va a copiar
        void EfgVolGen(float t, bool dup) { evGenT = t; evGenDup = dup; }

        // (EfgCopyList, con src en COPY_SOURCE) a la memoria de lectura
        void EfgVolRecord(ID3D12Resource src, bool gen, int c)
        {
            evPending = -1;
            if (s.EfgDump.Length == 0) return;
            if (!gen && !s.EfgDumpReals) return;
            evSeen++;
            if (evSeen <= s.EfgDumpFrom || evTaken >= s.EfgDumpN) return;
            if (!evReady)
            {
                // (2.1.4, "el volcado para el pintado 3 s al arrancar") la memoria de lectura (8 x 33 MB a 4K) se reserva en otro hilo: hasta
                // que este, las copias no se apuntan (sin parar el pintado ni la cadena)
                if (evPrep == 0)
                {
                    evPrep = 1;
                    evFp = Foot(0, ColorFmt, outW, outH, 4);
                    long total = (long)((ulong)evFp.Footprint.RowPitch * (ulong)outH);
                    string dir = s.EfgDump; int ow = outW, oh = outH;
                    Thread prep = new Thread(delegate ()
                    {
                        try
                        {
                            for (int i = 0; i < EvRing; i++)
                            {
                                evRb[i] = MakeBuffer(D3D12_HEAP_TYPE.READBACK, total, D3D12_RESOURCE_STATES.COPY_DEST, "Enhanced FG: volcado " + i);
                                Hr.Check(evRb[i].Map(0, null, out evPtr[i]), "Map (Enhanced FG, volcado)");
                            }
                            Directory.CreateDirectory(dir);
                            File.WriteAllText(Path.Combine(dir, "meta.txt"), "n;tipo;c;t;contenido_c;contenido_p;dup\r\n");
                            evThread = new Thread(EfgVolWriter);
                            evThread.IsBackground = true; evThread.Name = "volcado de Enhanced FG";
                            evThread.Start();
                            Log.Write("Enhanced FG: volcado de lo que se copia a la cadena a " + dir + " (pruebas, " + ow + "x" + oh + " a la mitad; memoria reservada aparte)");
                            evReady = true;
                        }
                        catch (Exception ex) { Log.Error("Enhanced FG: volcado", ex); }
                    });
                    prep.IsBackground = true; prep.Name = "volcado de Enhanced FG (memoria)"; prep.Start();
                }
                return;
            }
            int e = -1;
            lock (evLock) for (int i = 0; i < EvRing && e < 0; i++) if (!evUsed[i]) e = i;
            if (e < 0) { evLost++; return; }
            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(evRb[e], evFp);
            D3D12_TEXTURE_COPY_LOCATION sl = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(src, 0);
            efgList.CopyTextureRegion(ref dst, 0, 0, 0, ref sl, null);
            int p = (c + EfgSets - 1) % EfgSets;
            string meta = (gen ? (evGenDup ? "d" : "g") : "r") + ";" + c + ";" + (gen ? evGenT : 1f).ToString("0.0000", IC) + ";" + evSlotContent[c] + ";" + evSlotContent[p] + ";" + (gen && evGenDup ? 1 : 0);
            lock (evLock) { evUsed[e] = true; evFence[e] = 0; evMeta[e] = meta; evOrder[e] = ++evSeq; }
            evPending = e;
            evTaken++;
        }

        // (tras EfgSubmit) la valla de lo grabado
        void EfgVolSubmitted(ulong v) { if (evPending >= 0) { lock (evLock) evFence[evPending] = v; evPending = -1; } }

        void EfgVolWriter()
        {
            ImageCodecInfo jpg = null;
            foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders()) if (ci.MimeType == "image/jpeg") jpg = ci;
            EncoderParameters ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L);
            int hw = outW / 2, hh = outH / 2;
            while (!Program.Quit)
            {
                int e = -1; long best = long.MaxValue;
                ulong done = efgFence != null ? efgFence.GetCompletedValue() : 0;
                lock (evLock) for (int i = 0; i < EvRing; i++) if (evUsed[i] && evFence[i] != 0 && evOrder[i] < best) { best = evOrder[i]; e = i; }
                if (e < 0 || done < evFence[e]) { Thread.Sleep(2); continue; }
                try
                {
                    using (Bitmap bm = new Bitmap(hw, hh, PixelFormat.Format24bppRgb))
                    {
                        BitmapData d = bm.LockBits(new Rectangle(0, 0, hw, hh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                        byte* p = (byte*)evPtr[e];
                        uint rp = evFp.Footprint.RowPitch;
                        for (int y = 0; y < hh; y++)
                        {
                            byte* r0 = p + (ulong)(2 * y) * rp, r1 = r0 + rp;
                            byte* o = (byte*)d.Scan0 + (long)y * d.Stride;
                            for (int x = 0; x < hw; x++, r0 += 8, r1 += 8, o += 3)
                            {
                                o[2] = (byte)((r0[0] + r0[4] + r1[0] + r1[4] + 2) >> 2);
                                o[1] = (byte)((r0[1] + r0[5] + r1[1] + r1[5] + 2) >> 2);
                                o[0] = (byte)((r0[2] + r0[6] + r1[2] + r1[6] + 2) >> 2);
                            }
                        }
                        bm.UnlockBits(d);
                        string name = best.ToString("00000") + ".jpg";
                        bm.Save(Path.Combine(s.EfgDump, name), jpg, ep);
                    }
                    File.AppendAllText(Path.Combine(s.EfgDump, "meta.txt"), best.ToString("00000") + ";" + evMeta[e] + "\r\n");
                }
                catch (Exception ex) { Log.Error("Enhanced FG: volcado", ex); }
                lock (evLock) { evUsed[e] = false; evFence[e] = 0; }
                if (best == s.EfgDumpN) Log.Write("Enhanced FG: volcado hecho (" + best + " imagenes, " + evLost + " perdidas por la memoria de lectura llena)");
            }
        }
    }
}
