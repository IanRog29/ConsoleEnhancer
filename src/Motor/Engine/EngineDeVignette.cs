using System;
using System.Globalization;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    // EngineDeVignette.cs - 25-11-2026 (1.3.5 ronda 13, SOMBRAS). De-Vignette opcional: corrige el viñeteado radial (esquinas mas oscuras que el
    // centro) de la imagen de la consola / del juego. Pase de DirectCompute propio (cs_5_1, la firma de raiz comun del motor: b0 = 16 constantes,
    // t0-t7, u0-u1) en luz LINEAL (pow 2,2 / pow 1/2,2): ganancia g(r) = 1 / (1 - K r^2), r = 0 en el centro y 1 en las esquinas (media diagonal),
    // limitada a MaxGain. Protecciones: los negros puros no se aclaran (suavizado por luminancia lineal), las barras de cine (una fila o columna
    // lisa y negra de lado a lado) no se tocan, la interfaz quieta (la mascara St de Enhanced FG, si se la pasa) tampoco (minimapas, textos de las
    // esquinas) y, sin esa mascara o fuera de ella, los bordes de mucho contraste en las esquinas (texto / iconos) se respetan. Los brillos
    // altos suben con un hombro suave (sin quemarse).
    // Claves: de_vignette = 0 / 1 (de serie 0), de_vignette_fuerza = 0,05-0,8 (K; de serie 0,35: esquinas x1,54 en luz lineal).
    // Uso (ver C:\CE_wt13\notas\INTEGRACION_1.md): Engine.RecordDeVignette(src, dst, st, ...) al final de la cadena, en un hueco entre dos imagenes.
    partial class Settings
    {
        public bool DeVignette = false;
        public float DeVignetteStrength = 0.35f;

        bool ApplyDeVignette(string key, string val)
        {
            switch (key.Trim().ToLowerInvariant())
            {
                case "de_vignette": DeVignette = B(val); return true;
                case "de_vignette_fuerza": DeVignetteStrength = (float)Math.Max(0.05, Math.Min(0.8, D(val))); return true;
            }
            return false;
        }
    }

    static class DeVignetteShaders
    {
        // c0: ancho y alto de la salida, hay mascara (St), ancho de St | c1: alto de St, K, StillN, ganancia maxima
        public const string Pass = @"
cbuffer C : register(b0) { uint W, H, HasSt, W0; uint H0; float K, StillN, MaxGain; uint4 P3; uint4 P4; }
Texture2D<float4> Src : register(t0);
Texture2D<float2> St : register(t1);
RWTexture2D<unorm float4> Dst : register(u0);
float Ly(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
bool HudAt(float2 p)
{
    float2 q = St.Load(int3(clamp(int2(p * float2(W0, H0) / float2(W, H)), int2(0, 0), int2(W0 - 1, H0 - 1)), 0));
    return (q.x >= StillN && q.y > 0.5) || q.y > 1.5;
}
[numthreads(16, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= W || id.y >= H) return;
    int2 p = int2(id.xy);
    float4 c4 = Src.Load(int3(p, 0));
    float3 c = c4.rgb;
    float2 X = float2(p) + 0.5, ctr = float2(W, H) * 0.5;
    float r = length(X - ctr) / (0.5 * length(float2(W, H)));
    float V = max(1.0 - K * r * r, 1.0 / MaxGain);
    float g = 1.0 / V;
    float3 lin = pow(max(c, 0), 2.2);
    float y = Ly(lin);
    // negros puros: nada por debajo de ~0,3 % de luz lineal (unos 7 / 255) sube; lleno a partir de ~3 %
    float w = smoothstep(0.003, 0.03, y);
    // barras de cine: una fila o una columna negra y lisa de lado a lado (9 muestras) no se toca
    float rowMax = 0, colMax = 0;
    [unroll] for (int i = 1; i <= 9; i++)
    {
        rowMax = max(rowMax, Ly(pow(max(Src.Load(int3(int2(W * i / 10, p.y), 0)).rgb, 0), 2.2)));
        colMax = max(colMax, Ly(pow(max(Src.Load(int3(int2(p.x, H * i / 10), 0)).rgb, 0), 2.2)));
    }
    if (rowMax < 0.0015 || colMax < 0.0015) w = 0;
    // interfaz quieta (mascara de Enhanced FG): cruz de 5 muestras para un borde suave
    if (HasSt != 0)
    {
        float hs = 0;
        float2 o[5] = { float2(0, 0), float2(6, 0), float2(-6, 0), float2(0, 6), float2(0, -6) };
        [unroll] for (int k = 0; k < 5; k++) hs += HudAt(X + o[k]) ? 0.2 : 0;
        w *= 1 - hs;
    }
    // bordes de mucho contraste en la zona de las esquinas (texto / iconos): no se tocan
    float lx = Ly(pow(max(Src.Load(int3(min(p + int2(2, 0), int2(W - 1, H - 1)), 0)).rgb, 0), 2.2)) - Ly(pow(max(Src.Load(int3(max(p - int2(2, 0), 0), 0)).rgb, 0), 2.2));
    float ly = Ly(pow(max(Src.Load(int3(min(p + int2(0, 2), int2(W - 1, H - 1)), 0)).rgb, 0), 2.2)) - Ly(pow(max(Src.Load(int3(max(p - int2(0, 2), 0), 0)).rgb, 0), 2.2));
    float grad = max(abs(lx), abs(ly)) / max(y, 0.02);
    w *= 1 - smoothstep(0.5, 1.5, grad) * smoothstep(0.5, 0.8, r);
    // los brillos altos suben con hombro (no se queman)
    float mx = max(lin.r, max(lin.g, lin.b));
    w *= 1 - smoothstep(0.75, 1.0, mx) * 0.8;
    float gg = lerp(1, g, w);
    Dst[id.xy] = float4(pow(saturate(lin * gg), 1.0 / 2.2), c4.a);
}";
    }

    unsafe partial class Engine
    {
        ID3D12PipelineState psoDeVig;
        ID3D12DescriptorHeap dvHeap;
        IntPtr dvHeapPtr;
        D3D12_GPU_DESCRIPTOR_HANDLE dvGpu0;
        ID3D12Resource dvSrc, dvDst, dvSt;
        bool dvBroken;

        // Graba el pase src -> dst (mismo tamaño, ColorFmt; src distinto de dst) en `list`. Estados de entrada y salida: src y dst en
        // NON_PIXEL_SHADER_RESOURCE (dst pasa a UAV dentro y vuelve). st = la mascara de la interfaz quieta de Enhanced FG (efgSt[c], R16G16_FLOAT,
        // media resolucion de la salida: x = imagenes quietas, y = borde / interfaz de ahora) o null; w0 / h0 su tamaño; stillN = s.EfgStillN.
        // Devuelve false si esta apagado o no se pudo (entonces el llamador sigue con src). Si cambia alguno de los recursos espera a la grafica una vez.
        bool RecordDeVignette(ID3D12Resource src, ID3D12Resource dst, ID3D12Resource st, int w, int h, int w0, int h0, float stillN)
        {
            if (!s.DeVignette || dvBroken || src == null || dst == null || src == dst) return false;
            try
            {
                if (psoDeVig == null) psoDeVig = Pso(CompileCs("de_vignette", DeVignetteShaders.Pass));
                if (dvHeap == null || dvSrc != src || dvDst != dst || dvSt != st)
                {
                    WaitIdle();
                    object o;
                    D3D12_CPU_DESCRIPTOR_HANDLE cpu;
                    if (dvHeap == null)
                    {
                        D3D12_DESCRIPTOR_HEAP_DESC hd = new D3D12_DESCRIPTOR_HEAP_DESC();
                        hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE.CBV_SRV_UAV;
                        hd.NumDescriptors = (uint)Shaders.TableSize;
                        hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAGS.SHADER_VISIBLE;
                        Guid iid = typeof(ID3D12DescriptorHeap).GUID;
                        Hr.Check(dev.CreateDescriptorHeap(ref hd, ref iid, out o), "CreateDescriptorHeap (De-Vignette)");
                        dvHeap = (ID3D12DescriptorHeap)o;
                        dvHeapPtr = Com.BorrowPtr(dvHeap, typeof(ID3D12DescriptorHeap));
                        dvHeap.GetGPUDescriptorHandleForHeapStart(out dvGpu0);
                    }
                    dvHeap.GetCPUDescriptorHandleForHeapStart(out cpu);
                    D3D12_SHADER_RESOURCE_VIEW_DESC nsd = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(ColorFmt);
                    D3D12_UNORDERED_ACCESS_VIEW_DESC nud = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(ColorFmt);
                    for (int i = 0; i < U0; i++) dev.CreateShaderResourceView(null, &nsd, cpu.Offset(i, inc));
                    for (int i = U0; i < Shaders.TableSize; i++) dev.CreateUnorderedAccessView(null, null, &nud, cpu.Offset(i, inc));
                    D3D12_SHADER_RESOURCE_VIEW_DESC sd = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(ColorFmt);
                    dev.CreateShaderResourceView(src, &sd, cpu.Offset(0, inc));
                    if (st != null) { D3D12_SHADER_RESOURCE_VIEW_DESC td = D3D12_SHADER_RESOURCE_VIEW_DESC.Tex2D(DXGI_FORMAT.R16G16_FLOAT); dev.CreateShaderResourceView(st, &td, cpu.Offset(1, inc)); }
                    D3D12_UNORDERED_ACCESS_VIEW_DESC ud = D3D12_UNORDERED_ACCESS_VIEW_DESC.Tex2D(ColorFmt);
                    dev.CreateUnorderedAccessView(dst, null, &ud, cpu.Offset(U0, inc));
                    dvSrc = src; dvDst = dst; dvSt = st;
                    Log.Write("De-Vignette: encendido (fuerza " + s.DeVignetteStrength.ToString("0.##", CultureInfo.InvariantCulture) + ", " + w + "x" + h + (st != null ? ", con la mascara de la interfaz" : ", sin mascara de la interfaz") + ")");
                }
                uint* c = stackalloc uint[16];
                for (int i = 0; i < 16; i++) c[i] = 0;
                c[0] = (uint)w; c[1] = (uint)h; c[2] = st != null ? 1u : 0u; c[3] = (uint)Math.Max(1, w0);
                c[4] = (uint)Math.Max(1, h0); c[5] = F(s.DeVignetteStrength); c[6] = F(stillN); c[7] = F(2f);
                Barrier(dst, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATES.UNORDERED_ACCESS);
                list.SetDescriptorHeaps(1, ref dvHeapPtr);
                list.SetComputeRootSignature(rootSig);
                list.SetPipelineState(psoDeVig);
                list.SetComputeRootDescriptorTable(1, dvGpu0);
                list.SetComputeRoot32BitConstants(0, 16, c, 0);
                list.Dispatch(Groups(w, 16), Groups(h, 8), 1);
                Barrier(dst, D3D12_RESOURCE_STATES.UNORDERED_ACCESS, D3D12_RESOURCE_STATES.NON_PIXEL_SHADER_RESOURCE);
                return true;
            }
            catch (Exception ex) { dvBroken = true; Log.Write("De-Vignette no disponible: " + ex.Message + " (se sigue sin el en esta sesion)"); return false; }
        }
    }
}
