// EngineDred.cs - 26-11-2026 (1.3.12). Diagnostico de "grafica perdida" (DEVICE_HUNG): con dred=1 Windows apunta que ordenes de cada lista
// llego a hacer la grafica (DRED, auto-breadcrumbs) y, al perderse, se escribe en el log que cola y que orden se quedaron a medias.
// De serie apagado (cuesta algo de grafica). C# 5
using System;
using System.Runtime.InteropServices;
using System.Text;
using ConsoleEnhancer.Motor.Native;

namespace ConsoleEnhancer.Motor
{
    [ComImport, Guid("82BC481C-6B9B-4030-AEDB-7EE3D1DF1E63"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D12DredSettings
    {
        [PreserveSig] void SetAutoBreadcrumbsEnablement(int e);
        [PreserveSig] void SetPageFaultEnablement(int e);
        [PreserveSig] void SetWatsonDumpEnablement(int e);
    }

    [ComImport, Guid("98931D33-5AE8-4791-AA3C-1A73A2934E71"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    unsafe interface ID3D12DredData
    {
        [PreserveSig] int GetAutoBreadcrumbsOutput(IntPtr* head);
        [PreserveSig] int GetPageFaultAllocationOutput(IntPtr* tres);   // { VA, existentes, liberadas }
    }

    unsafe partial class Engine
    {
        static readonly string[] DredOps = { "marca", "evento", "fin de evento", "Draw", "DrawIndexed", "ExecuteIndirect", "Dispatch", "CopyBufferRegion", "CopyTextureRegion", "CopyResource",
            "CopyTiles", "ResolveSubresource", "ClearRTV", "ClearUAV", "ClearDSV", "Barrera", "ExecuteBundle", "Present", "ResolveQueryData", "BeginSubmission", "EndSubmission" };

        // Antes de crear el dispositivo
        void DredEnable()
        {
            try
            {
                Guid iid = typeof(ID3D12DredSettings).GUID;
                object o;
                int hr = D3D12Api.D3D12GetDebugInterface(ref iid, out o);
                if (hr < 0 || o == null) { Log.Write("DRED: no disponible (" + Hr.Format(hr) + ")"); return; }
                ID3D12DredSettings d = (ID3D12DredSettings)o;
                d.SetAutoBreadcrumbsEnablement(2);
                d.SetPageFaultEnablement(2);
                Log.Write("DRED activado (dred=1)");
            }
            catch (Exception ex) { Log.Write("DRED: " + ex.Message); }
        }

        string DredQueueName(IntPtr q)
        {
            object[] qs = { queue, efgQueue, fmCq, capQueue, scQueue };
            string[] nm = { "motor", "Enhanced FG (presentacion)", "calculo de FSR FG / VFG", "copia", "presentacion de FSR FG" };
            for (int i = 0; i < qs.Length; i++)
            {
                if (qs[i] == null) continue;
                IntPtr p = Marshal.GetIUnknownForObject(qs[i]);
                Marshal.Release(p);
                if (p == q) return nm[i];
            }
            return "otra (0x" + q.ToInt64().ToString("X") + ")";
        }

        // marcas con nombre en la lista del motor: dicen en que paso se quedo (SetMarker entra en las migas como "marca")
        readonly System.Collections.Generic.List<string> dredMarks = new System.Collections.Generic.List<string>();
        void DredMark(string n) { if (!s.Dred) return; list.SetMarker(0, null, 0); dredMarks.Add(n); }

        string DredListName(IntPtr l)
        {
            object[] ls = { list, efgList, fmCList, fmhList, copyList, capList, d5aList };
            string[] nm = { "motor", "Enhanced FG", "calculo FSR FG / VFG", "presentacion FSR FG", "copia", "bandas de captura", "DLSS 5 aparte" };
            for (int i = 0; i < ls.Length; i++)
            {
                if (ls[i] == null) continue;
                IntPtr u = System.Runtime.InteropServices.Marshal.GetIUnknownForObject(ls[i]);
                IntPtr c = Com.BorrowPtr(ls[i], typeof(ID3D12GraphicsCommandList));
                bool si = u == l || c == l;
                System.Runtime.InteropServices.Marshal.Release(u);
                if (si) return nm[i];
            }
            return "?";
        }

        void DredDump()
        {
            try
            {
                ID3D12DredData d = (ID3D12DredData)(object)dev;
                IntPtr head;
                int hr = d.GetAutoBreadcrumbsOutput(&head);
                if (hr < 0) { Log.Write("DRED: sin ordenes (" + Hr.Format(hr) + ")"); return; }
                int n = 0, total = 0;
                for (byte* p = (byte*)head; p != null && total < 4000; p = *(byte**)(p + 72))
                {
                    total++;
                    uint count = *(uint*)(p + 48);
                    uint* pl = *(uint**)(p + 56);
                    int* h = *(int**)(p + 64);
                    uint last = pl != null ? *pl : 0;
                    if (count == 0 || last >= count || h == null) continue;   // terminadas
                    IntPtr list_ = *(IntPtr*)(p + 32), q = *(IntPtr*)(p + 40);
                    StringBuilder sb = new StringBuilder();
                    int disp = 0;
                    for (uint i = 0; i < count; i++)
                    {
                        if (i + 6 >= last && i <= last + 6)
                            sb.Append(i == last ? " >>> " : " ").Append(h[i] >= 0 && h[i] < DredOps.Length ? DredOps[h[i]] : "op" + h[i]);
                        if (i < last && h[i] == 6) disp++;
                    }
                    if (DredListName(list_) == "motor" && last > 0)
                    {
                        int m = 0; for (uint i = 0; i < last; i++) if (h[i] == 0) m++;
                        Log.Write("DRED: ultimo paso empezado: " + (m > 0 && m <= dredMarks.Count ? dredMarks[m - 1] : "?") + " (siguiente: " + (m < dredMarks.Count ? dredMarks[m] : "-") + "; marcas " + m + " de " + dredMarks.Count + ": " + string.Join(" ", dredMarks.ToArray()) + ")");
                    }
                    if (last > 0)
                    {
                        // la secuencia entera, una letra por orden (D = Dispatch, b = barrera, C = CopyResource, T = CopyTextureRegion, c = CopyBufferRegion, q = consulta, ? = otra)
                        StringBuilder all = new StringBuilder();
                        for (uint i = 0; i < count; i++) { int op = h[i]; if (i == last) all.Append('|'); all.Append(op == 6 ? 'D' : op == 15 ? 'b' : op == 9 ? 'C' : op == 8 ? 'T' : op == 7 ? 'c' : op == 18 ? 'q' : op == 17 ? 'P' : '?'); }
                        Log.Write("DRED: secuencia: " + all);
                    }
                    Log.Write("DRED: cola " + DredQueueName(q) + ", lista 0x" + list_.ToInt64().ToString("X") + " (" + DredListName(list_) + "): hechas " + last + " de " + count + " ordenes (" + disp + " Dispatch hechos); alrededor:" + sb);
                    if (++n >= 40) break;
                }
                Log.Write("DRED: " + n + " lista(s) a medias de " + total);
                IntPtr* pf = stackalloc IntPtr[3];
                if (d.GetPageFaultAllocationOutput(pf) >= 0) Log.Write("DRED: fallo de pagina en 0x" + pf[0].ToInt64().ToString("X") + (pf[1] != IntPtr.Zero ? " (hay recursos vivos ahi)" : "") + (pf[2] != IntPtr.Zero ? " (hay recursos recien liberados ahi)" : ""));
            }
            catch (Exception ex) { Log.Write("DRED: al leerlo: " + ex.Message); }
        }
    }
}
