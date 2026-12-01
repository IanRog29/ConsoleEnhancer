using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineFsrMultiVolcado.cs - 23-11-2026 (1.2.4 ronda 6, FGMULTI). SOLO PRUEBAS: lo que el hilo de FSR FG presenta (inventadas y reales), a
    // un fichero .fgm como el que graba fgreal de FGCAL por Desktop Duplication (recorte 1920x1440 en 960,360 en luma, y los 16 cuadros del
    // codigo de la escena de prueba), para medir la calidad sin depender de la tele (con la tele en reposo DWM compone 1 vez por segundo y la
    // duplicacion no ve nada). fsrfg_multi_volcado=<fichero.fgm>, _desde=N (Present que se saltan), _n=N; fsrfg_multi_sin_presentar=1
    // (el hilo sigue a su ritmo pero sin Present).
    partial class Settings
    {
        public string FsrMultiDump = "";
        public int FsrMultiDumpFrom = 120, FsrMultiDumpN = 300;
        public bool FsrMultiNoPresent = false;
        public string FsrMultiJpg = "";   // fsrfg_multi_jpg=<carpeta> (pruebas, 1.3.5 ronda 13): cada imagen presentada a media resolucion en JPEG + meta.txt (como efg_volcado)
        public int FsrMultiJpgFrom = 60, FsrMultiJpgN = 200;

        bool ApplyFsrMultiDump(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "fsrfg_multi_volcado": FsrMultiDump = val.Trim(); return true;
                case "fsrfg_multi_volcado_desde": FsrMultiDumpFrom = Math.Max(0, I(val)); return true;
                case "fsrfg_multi_volcado_n": FsrMultiDumpN = Math.Max(1, I(val)); return true;
                case "fsrfg_multi_sin_presentar": FsrMultiNoPresent = B(val); return true;
                case "fsrfg_multi_jpg": FsrMultiJpg = val.Trim().Trim('"'); return true;
                case "fsrfg_multi_jpg_desde": FsrMultiJpgFrom = Math.Max(0, I(val)); return true;
                case "fsrfg_multi_jpg_n": FsrMultiJpgN = Math.Max(1, I(val)); return true;
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        const int FmdRing = 8, FmdX = 960, FmdY = 360, FmdW = 1920, FmdH = 1440;
        readonly ID3D12Resource[] fmdRb = new ID3D12Resource[FmdRing];
        readonly IntPtr[] fmdPtr = new IntPtr[FmdRing];
        readonly ulong[] fmdFence = new ulong[FmdRing];
        readonly long[] fmdPres = new long[FmdRing];
        readonly bool[] fmdUsed = new bool[FmdRing];
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT fmdFpA, fmdFpB;
        bool fmdReady;
        int fmdSeen, fmdTaken, fmdCount, fmdPending = -1;
        FileStream fmdFile;
        System.Threading.Thread fmdThread;
        readonly object fmdLock = new object();

        // (hilo de presentacion, en FmhCopyPresent antes de cerrar la lista: src en COPY_SOURCE) el recorte y el codigo a la memoria de lectura
        void FmdRecord(ID3D12Resource src, long pres)
        {
            fmdPending = -1;
            if (s.FsrMultiDump.Length == 0) return;
            FmdCollect();
            fmdSeen++;
            if (fmdSeen <= s.FsrMultiDumpFrom || fmdTaken >= s.FsrMultiDumpN || outW < FmdX + FmdW || outH < Parallax.CodeY + Parallax.CodeSize) return;
            if (!fmdReady)
            {
                fmdFpA = Foot(0, ColorFmt, FmdW, FmdH, 4);
                fmdFpB = Foot(Align512(fmdFpA.Offset + (ulong)fmdFpA.Footprint.RowPitch * FmdH), ColorFmt, Parallax.CodeBits * Parallax.CodeSize, Parallax.CodeSize, 4);
                long total = (long)(fmdFpB.Offset + (ulong)fmdFpB.Footprint.RowPitch * (ulong)Parallax.CodeSize);
                for (int i = 0; i < FmdRing; i++)
                {
                    fmdRb[i] = MakeBuffer(D3D12_HEAP_TYPE.READBACK, total, D3D12_RESOURCE_STATES.COPY_DEST, "FSR FG: volcado " + i);
                    Hr.Check(fmdRb[i].Map(0, null, out fmdPtr[i]), "Map (FSR FG, volcado)");
                }
                fmdFile = new FileStream(s.FsrMultiDump, FileMode.Create, FileAccess.Write);
                BinaryWriter w = new BinaryWriter(fmdFile);
                w.Write(0x314D4746); w.Write(FmdX); w.Write(FmdY); w.Write(FmdW); w.Write(FmdH); w.Write(0); w.Write(Stopwatch.Frequency);
                w.Flush();
                fmdReady = true;
                fmdThread = new System.Threading.Thread(FmdWriter);
                fmdThread.IsBackground = true; fmdThread.Name = "volcado de FSR FG";
                fmdThread.Start();
                Log.Write("FSR FG: volcado de lo presentado a " + s.FsrMultiDump + " (pruebas)");
            }
            int e = -1;
            lock (fmdLock) for (int i = 0; i < FmdRing && e < 0; i++) if (!fmdUsed[i]) e = i;
            if (e < 0) return;   // (todas en vuelo: esta no; el .fgm lo dira como perdida)
            D3D12_BOX box = new D3D12_BOX(FmdX, FmdY, FmdX + FmdW, FmdY + FmdH);
            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(fmdRb[e], fmdFpA);
            D3D12_TEXTURE_COPY_LOCATION sl = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(src, 0);
            fmhList.CopyTextureRegion(ref dst, 0, 0, 0, ref sl, &box);
            D3D12_BOX cb = new D3D12_BOX(Parallax.CodeX, Parallax.CodeY, Parallax.CodeX + Parallax.CodeBits * Parallax.CodeSize, Parallax.CodeY + Parallax.CodeSize);
            dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(fmdRb[e], fmdFpB);
            fmhList.CopyTextureRegion(ref dst, 0, 0, 0, ref sl, &cb);
            lock (fmdLock) { fmdUsed[e] = true; fmdPres[e] = pres; fmdFence[e] = 0; }
            fmdPending = e;
            fmdTaken++;
        }

        // (tras Signal de la lista) la valla de lo grabado en FmdRecord
        void FmdSubmitted(ulong v) { if (fmdPending >= 0) { lock (fmdLock) fmdFence[fmdPending] = v; fmdPending = -1; } }

        // (hilo del volcado) lo ya copiado, a luma y al fichero, en el orden en que se presento
        void FmdWriter()
        {
            while (!Program.Quit)
            {
                if (!FmdWriteOne()) System.Threading.Thread.Sleep(2);
            }
        }

        // (del hilo de presentacion: ya no hace nada, lo escribe FmdWriter)
        void FmdCollect() { }

        bool FmdWriteOne()
        {
            if (!fmdReady || fmdFile == null) return false;
            ulong done = fmhFence.GetCompletedValue();
            {
                int e = -1; long best = long.MaxValue;
                lock (fmdLock) for (int i = 0; i < FmdRing; i++) if (fmdUsed[i] && fmdFence[i] != 0 && fmdPres[i] < best) { best = fmdPres[i]; e = i; }
                if (e < 0 || done < fmdFence[e]) return false;
                byte* p = (byte*)fmdPtr[e];
                byte[] luma = new byte[FmdW * FmdH];
                uint ra = fmdFpA.Footprint.RowPitch;
                for (int y = 0; y < FmdH; y++)
                {
                    byte* r = p + (ulong)y * ra;
                    int o = y * FmdW;
                    for (int x = 0; x < FmdW; x++, r += 4) { int v = (int)(0.2126 * r[0] + 0.7152 * r[1] + 0.0722 * r[2] + 0.5); luma[o + x] = (byte)(v > 255 ? 255 : v); }
                }
                byte[] code = new byte[16];
                byte* q = p + fmdFpB.Offset;
                uint rb = fmdFpB.Footprint.RowPitch;
                for (int b = 0; b < 16; b++)
                {
                    int x0 = b * Parallax.CodeSize + Parallax.CodeSize / 2, y0 = Parallax.CodeSize / 2;
                    double sm = 0;
                    for (int k = -8; k < 8; k++) { byte* r = q + (ulong)y0 * rb + (ulong)((x0 + k) * 4); sm += 0.2126 * r[0] + 0.7152 * r[1] + 0.0722 * r[2]; }
                    code[b] = (byte)(sm / 16);
                }
                BinaryWriter w = new BinaryWriter(fmdFile);
                w.Write(fmdPres[e]); w.Write(fmdPres[e]); w.Write(1u); w.Write(code); w.Write(luma);
                fmdCount++;
                long end = fmdFile.Position;
                fmdFile.Position = 20; w.Write(fmdCount); fmdFile.Position = end;
                w.Flush();
                lock (fmdLock) { fmdUsed[e] = false; fmdFence[e] = 0; }
                return true;
            }
        }

        // ---- (1.3.5 ronda 13) volcado en JPEG de lo presentado, con el instante de cada inventada: lo lee el analizador de calidad (an.exe de EFG)
        const int FmjRing = 8;
        readonly ID3D12Resource[] fmjRb = new ID3D12Resource[FmjRing];
        readonly IntPtr[] fmjPtr = new IntPtr[FmjRing];
        readonly ulong[] fmjFence = new ulong[FmjRing];
        readonly string[] fmjMeta = new string[FmjRing];
        readonly long[] fmjOrder = new long[FmjRing];
        readonly bool[] fmjUsed = new bool[FmjRing];
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT fmjFp;
        bool fmjReady;
        int fmjSeen, fmjTaken, fmjPending = -1, fmjLost;
        long fmjSeq;
        System.Threading.Thread fmjThread;
        readonly object fmjLock = new object();
        long fmjCc, fmjCp;     // (hilo de presentacion) la hora del contenido de la real de este trabajo y de la anterior
        int fmjK = 1;

        void FmjRecord(ID3D12Resource src, int j)
        {
            fmjPending = -1;
            if (s.FsrMultiJpg.Length == 0) return;
            fmjSeen++;
            if (fmjSeen <= s.FsrMultiJpgFrom || fmjTaken >= s.FsrMultiJpgN) return;
            if (!fmjReady)
            {
                fmjFp = Foot(0, ColorFmt, outW, outH, 4);
                long total = (long)((ulong)fmjFp.Footprint.RowPitch * (ulong)outH);
                for (int i = 0; i < FmjRing; i++)
                {
                    fmjRb[i] = MakeBuffer(D3D12_HEAP_TYPE.READBACK, total, D3D12_RESOURCE_STATES.COPY_DEST, "FSR FG: volcado jpg " + i);
                    Hr.Check(fmjRb[i].Map(0, null, out fmjPtr[i]), "Map (FSR FG, volcado jpg)");
                }
                Directory.CreateDirectory(s.FsrMultiJpg);
                File.WriteAllText(Path.Combine(s.FsrMultiJpg, "meta.txt"), "n;tipo;c;t;contenido_c;contenido_p;dup\r\n");
                fmjReady = true;
                fmjThread = new System.Threading.Thread(FmjWriter);
                fmjThread.IsBackground = true; fmjThread.Name = "volcado jpg de FSR FG";
                fmjThread.Start();
                Log.Write("FSR FG: volcado jpg de lo presentado a " + s.FsrMultiJpg + " (pruebas)");
            }
            int e = -1;
            lock (fmjLock) for (int i = 0; i < FmjRing && e < 0; i++) if (!fmjUsed[i]) e = i;
            if (e < 0) { fmjLost++; return; }
            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(fmjRb[e], fmjFp);
            D3D12_TEXTURE_COPY_LOCATION sl = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(src, 0);
            fmhList.CopyTextureRegion(ref dst, 0, 0, 0, ref sl, null);
            string meta = (j > 0 ? "g" : "r") + ";" + j + ";" + (j > 0 ? (float)j / fmjK : 1f).ToString("0.0000", IC) + ";" + fmjCc + ";" + fmjCp + ";0";
            lock (fmjLock) { fmjUsed[e] = true; fmjFence[e] = 0; fmjMeta[e] = meta; fmjOrder[e] = ++fmjSeq; }
            fmjPending = e;
            fmjTaken++;
        }

        void FmjSubmitted(ulong v) { if (fmjPending >= 0) { lock (fmjLock) fmjFence[fmjPending] = v; fmjPending = -1; } }

        void FmjWriter()
        {
            ImageCodecInfo jpg = null;
            foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders()) if (ci.MimeType == "image/jpeg") jpg = ci;
            EncoderParameters ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L);
            int hw = outW / 2, hh = outH / 2;
            while (!Program.Quit)
            {
                int e = -1; long best = long.MaxValue;
                ulong done = fmhFence != null ? fmhFence.GetCompletedValue() : 0;
                lock (fmjLock) for (int i = 0; i < FmjRing; i++) if (fmjUsed[i] && fmjFence[i] != 0 && fmjOrder[i] < best) { best = fmjOrder[i]; e = i; }
                if (e < 0 || done < fmjFence[e]) { System.Threading.Thread.Sleep(2); continue; }
                try
                {
                    using (Bitmap bm = new Bitmap(hw, hh, PixelFormat.Format24bppRgb))
                    {
                        BitmapData d = bm.LockBits(new Rectangle(0, 0, hw, hh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                        byte* p = (byte*)fmjPtr[e];
                        uint rp = fmjFp.Footprint.RowPitch;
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
                        bm.Save(Path.Combine(s.FsrMultiJpg, best.ToString("00000") + ".jpg"), jpg, ep);
                    }
                    File.AppendAllText(Path.Combine(s.FsrMultiJpg, "meta.txt"), best.ToString("00000") + ";" + fmjMeta[e] + "\r\n");
                }
                catch (Exception ex) { Log.Error("FSR FG: volcado jpg", ex); }
                lock (fmjLock) { fmjUsed[e] = false; fmjFence[e] = 0; }
                if (best == s.FsrMultiJpgN) Log.Write("FSR FG: volcado jpg hecho (" + best + " imagenes, " + fmjLost + " perdidas)");
            }
        }
    }
}
