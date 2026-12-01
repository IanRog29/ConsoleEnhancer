using System;
using System.Globalization;
using System.Threading;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineSrVfg.cs - 26-11-2026 (1.3.11, agente A). VFG UPSCALING: el ampliador de NVIDIA Maxine (Video Effects SDK) como un escalador mas
    // del motor (upscaler=vfgsr), valido con cualquier generador (su salida es outColor, como la de DLSS / XeSS / FSR). Usa la misma carga
    // dinamica y la misma memoria compartida D3D12 - CUDA que NVIDIA VFG (EngineFgVfx.cs). C# 5
    //  - Efecto: "VideoSuperRes" (nvVFXVideoSuperRes.dll + nvngx_vsr.dll) y, si no esta, "Upscale" (nvVFXUpscale.dll: solo 4/3, 1,5, 2, 3, 4x).
    //  - Arranca en un hilo aparte (crear y cargar el modelo tarda): mientras, FSR 1. Si falta una DLL, el modelo o falla, FSR 1 y el motivo en
    //    el log (una vez); no se reintenta hasta que cambien los tamaños o las claves.
    //  - Cada imagen: inColor -> buffer compartido, se manda la lista, CUDA espera la valla, ejecuta y señala; la cola espera y la salida vuelve
    //    a outColor. No pasa por la CPU.
    // Claves: vfgsr_efecto=auto|vsr|upscale, vfgsr_modo=0..4 (QualityLevel de VideoSuperRes: 0 bicubico, 1 bajo ... 4 ultra; de serie 3),
    // vfgsr_fuerza=0..1 (Strength; vacio / -1 = la del efecto: 1 en VideoSuperRes, 0,4 en Upscale), vfx_dir (las carpetas del SDK).
    partial class Settings
    {
        public string VfgSrFx = "auto";
        public int VfgSrMode = 3;
        public float VfgSrStrength = -1;
        bool ApplyVfgSr(string key, string val)
        {
            switch (key)
            {
                case "vfgsr_efecto": { string v = val.Trim().ToLowerInvariant(); VfgSrFx = v == "vsr" || v == "upscale" ? v : "auto"; return true; }
                case "vfgsr_modo": { int n; if (int.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) VfgSrMode = Math.Max(0, Math.Min(4, n)); return true; }
                case "vfgsr_fuerza": { double d; VfgSrStrength = double.TryParse(val.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0 ? (float)Math.Min(1, d) : -1; return true; }
            }
            return false;
        }
    }

    unsafe partial class Engine
    {
        bool WantVfgSr { get { return s.Upscaler == "vfgsr" || s.Upscaler == "vfg_sr" || s.Upscaler == "maxine" || s.Upscaler == "vsr"; } }

        // todo lo de una pareja de tamaños / ajustes (lo crea el hilo de arranque; lo suelta el de pintado con la grafica parada)
        sealed class VfgSrState : IDisposable
        {
            public string Key;
            public volatile int State;          // 0 arrancando, 1 listo, 2 fallo
            public string Why = "", Fx = "";
            public int Dev = -1, InW, InH, OutW, OutH, InPitch, OutPitch, Quality;
            public float Strength;
            public IntPtr Stream;
            public VfxShared In, Out;
            public VfxFence FenceIn, FenceOut;
            public VfxApi.Sr Sr;
            public ulong Value;
            public volatile bool Dropped;       // ya no se quiere: el hilo de arranque lo suelta al acabar
            public void Dispose()
            {
                try { if (Dev >= 0) VfxCuda.MakeCurrent(Dev); } catch { }
                try { if (Stream != IntPtr.Zero) VfxCuda.cuStreamSynchronize(Stream); } catch { }
                try { if (Sr != null) Sr.Dispose(); } catch { }
                try { if (Stream != IntPtr.Zero) VfxCuda.cuStreamDestroy_v2(Stream); } catch { }
                try { if (FenceIn != null) FenceIn.Dispose(); if (FenceOut != null) FenceOut.Dispose(); } catch { }
                try { if (In != null) In.Dispose(); if (Out != null) Out.Dispose(); } catch { }
                Sr = null; Stream = IntPtr.Zero; FenceIn = FenceOut = null; In = Out = null;
            }
        }

        VfgSrState vgsr;
        string vgsrWhy = "";
        double vgsrMsSum; int vgsrN; long vgsrAt;

        string VfgSrName
        {
            get
            {
                VfgSrState v = vgsr;
                if (v == null) return "VFG Upscaling";
                return "VFG Upscaling (NVIDIA " + v.Fx + (v.Fx == VfxApi.FxVsr ? ", calidad " + v.Quality : "") + ", fuerza " + v.Strength.ToString("0.00", CultureInfo.InvariantCulture) + ")";
            }
        }

        // (UpdateScaler) true = listo para esta entrada y salida
        bool VfgSrEnsure()
        {
            string key = inW + "x" + inH + ">" + outW + "x" + outH + "|" + s.VfgSrFx + "|" + s.VfgSrMode + "|" + s.VfgSrStrength.ToString(CultureInfo.InvariantCulture) + "|" + s.VfxDir;
            if (vgsr != null && vgsr.Key == key)
            {
                if (vgsr.State == 1) { vgsrWhy = ""; return true; }
                if (vgsr.State == 2) vgsrWhy = vgsr.Why;
                return false;
            }
            VfgSrRelease("cambio de tamaño o de ajustes");
            vgsrWhy = "";
            VfgSrState v = new VfgSrState();
            v.Key = key; v.InW = inW; v.InH = inH; v.OutW = outW; v.OutH = outH;
            v.InPitch = (inW * 4 + 255) & ~255; v.OutPitch = (outW * 4 + 255) & ~255;
            v.Quality = s.VfgSrMode;
            vgsr = v;
            long luid = gpu != null && gpu.Found ? gpu.Luid : 0;
            string efecto = s.VfgSrFx, dirs = s.VfxDir;
            float fuerza = s.VfgSrStrength;
            ID3D12Device d = dev;
            Thread t = new Thread(delegate ()
            {
                string err = "";
                try
                {
                    long t0 = Clock.Now;
                    string fx;
                    if (!VfxApi.LoadSr(dirs, Program.Dir, efecto, out fx, out err)) { }
                    else
                    {
                        v.Fx = fx;
                        v.Strength = fuerza >= 0 ? fuerza : fx == VfxApi.FxVsr ? 1f : 0.4f;
                        v.Dev = VfxCuda.FindDevice(luid);
                        if (v.Dev < 0) err = "CUDA no ve la grafica del motor (no es NVIDIA?)";
                        else if (!VfxCuda.MakeCurrent(v.Dev)) err = "no se pudo activar el contexto de CUDA";
                        else if (VfxCuda.cuStreamCreateWithPriority(out v.Stream, 1, 0) != 0) err = "no se pudo crear el flujo de CUDA";
                        else
                        {
                            v.FenceIn = VfxFence.Create(d, out err);
                            if (v.FenceIn != null) v.FenceOut = VfxFence.Create(d, out err);
                            if (v.FenceOut != null) v.In = VfxShared.Create(d, (long)v.InPitch * v.InH, "VFG Upscaling: entrada", out err);
                            if (v.In != null) v.Out = VfxShared.Create(d, (long)v.OutPitch * v.OutH, "VFG Upscaling: salida", out err);
                            if (v.Out != null) v.Sr = VfxApi.Sr.Create(fx, v.InW, v.InH, v.OutW, v.OutH, v.Quality, v.Strength, v.Stream, v.In.Ptr, v.InPitch, v.Out.Ptr, v.OutPitch, out err);
                        }
                    }
                    if (v.Sr != null)
                    {
                        Log.Write("VFG Upscaling listo: " + v.Fx + " " + v.InW + "x" + v.InH + " -> " + v.OutW + "x" + v.OutH + " (" + Clock.SinceMs(t0).ToString("0", CultureInfo.InvariantCulture) + " ms, " + VfxCuda.Name(v.Dev) + ")");
                        v.State = 1;
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                if (v.State != 1)
                {
                    v.Why = err.Length > 0 ? err : "no arranca";
                    Log.Write("VFG Upscaling: " + v.Why + ": se escala con FSR 1");
                    v.Dispose();
                    v.State = 2;
                }
                else if (v.Dropped) v.Dispose();
            });
            t.IsBackground = true; t.Name = "VFG Upscaling: arranque";
            t.Start();
            return false;
        }

        // RenderFrame, en vez del escalado: inColor -> red de NVIDIA -> outColor (en UNORDERED_ACCESS al entrar y al salir). Parte la lista fi:
        // lo grabado se manda, la grafica señala, CUDA hace lo suyo y la cola espera. false = no se hizo (el que llama escala con FSR 1)
        bool RecordVfgSr(int fi)
        {
            VfgSrState v = vgsr;
            if (v == null || v.State != 1 || v.InW != inW || v.InH != inH || v.OutW != outW || v.OutH != outH) return false;
            if (!VfxCuda.MakeCurrent(v.Dev)) { VfgSrBroke(v, "no se pudo activar el contexto de CUDA"); return false; }
            long t0 = Clock.Now;
            ulong val = ++v.Value;
            D3D12_PLACED_SUBRESOURCE_FOOTPRINT fpi = VfgSrFoot(v.InW, v.InH, v.InPitch), fpo = VfgSrFoot(v.OutW, v.OutH, v.OutPitch);
            Barrier(inColor, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.COPY_SOURCE);
            D3D12_TEXTURE_COPY_LOCATION dst = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(v.In.Res, fpi), src = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(inColor, 0);
            list.CopyTextureRegion(ref dst, 0, 0, 0, ref src, null);
            Barrier(inColor, D3D12_RESOURCE_STATES.COPY_SOURCE, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
            Hr.Check(list.Close(), "Close (VFG Upscaling)");
            IntPtr lp = Com.BorrowPtr(list, typeof(ID3D12CommandList));
            queue.ExecuteCommandLists(1, ref lp);
            queue.Signal(v.FenceIn.Fence, val);
            // (la valla de salida se señala siempre, aunque la red falle: la cola no se queda esperando)
            bool ok = v.FenceIn.CudaWait(v.Stream, val) == 0;
            bool ran = ok && v.Sr.Run();
            bool signaled = v.FenceOut.CudaSignal(v.Stream, val) == 0;
            Hr.Check(list.Reset(alloc[fi], null), "List.Reset (VFG Upscaling)");
            if (!signaled) { VfgSrBroke(v, "CUDA no señala la valla"); return false; }
            queue.Wait(v.FenceOut.Fence, val);
            if (!ran) { VfgSrBroke(v, v.Sr.Error.Length > 0 ? v.Sr.Error : "la espera de CUDA falla"); return false; }
            Barrier(outColor, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.COPY_DEST);
            dst = D3D12_TEXTURE_COPY_LOCATION.FromSubresource(outColor, 0); src = D3D12_TEXTURE_COPY_LOCATION.FromFootprint(v.Out.Res, fpo);
            list.CopyTextureRegion(ref dst, 0, 0, 0, ref src, null);
            Barrier(outColor, D3D12_RESOURCE_STATES.COPY_DEST, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
            vgsrMsSum += Clock.SinceMs(t0); vgsrN++;
            if (vgsrAt == 0) vgsrAt = Clock.Now;
            else if (Clock.SinceMs(vgsrAt) > 10000)
            {
                Log.Write("VFG Upscaling: " + vgsrN + " imagenes, " + (vgsrMsSum / Math.Max(1, vgsrN)).ToString("0.00", CultureInfo.InvariantCulture) + " ms de CPU por imagen para mandarlas");
                vgsrAt = Clock.Now; vgsrN = 0; vgsrMsSum = 0;
            }
            return true;
        }

        D3D12_PLACED_SUBRESOURCE_FOOTPRINT VfgSrFoot(int w, int h, int pitch)
        {
            D3D12_PLACED_SUBRESOURCE_FOOTPRINT fp = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT();
            fp.Footprint.Format = ColorFmt;
            fp.Footprint.Width = (uint)w; fp.Footprint.Height = (uint)h; fp.Footprint.Depth = 1; fp.Footprint.RowPitch = (uint)pitch;
            return fp;
        }

        void VfgSrBroke(VfgSrState v, string why)
        {
            v.Why = why; v.State = 2;
            Log.Write("VFG Upscaling: " + why + ": se escala con FSR 1");
        }

        void VfgSrRelease(string why)
        {
            VfgSrState v = vgsr;
            if (v == null) return;
            vgsr = null;
            v.Dropped = true;
            if (v.State == 0) return;   // (lo suelta su hilo de arranque al acabar)
            try { WaitIdle(); } catch { }
            v.Dispose();
            Log.Write("VFG Upscaling: suelto (" + why + ")");
        }
    }
}
