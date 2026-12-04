// EscaladorRtx.cs - 04-12-2026 (2.2.1). C# 5
//
// El usuario: "en nvidia rtx vamos a quitar que haya tantos reescalados, vamos a dar a elegir entre dlss, fsr o xess. Dentro de Dlss habra
// tres opciones, calidad (Dlss M), equilibrado (Dlss K) y rendimiento (Dlss E)".
// En NVIDIA RTX (escalador normal DLSS) la fila "Escalador" es DLSS / FSR / XeSS (antes: DLSS automatico, M, L, K, J, E, FSR 1, FSR 4,
// VFG Upscaling, sin reescalado y el alternativo) y debajo, solo con DLSS, "Calidad de DLSS": Calidad (M) / Equilibrado (K) /
// Rendimiento (E). FSR = FSR 4 por FSR4Fast Exacto (en NVIDIA sin Rapido: mas lento que Exacto en una RTX 4060 Ti, 10,4 ms contra 7,3;
// ni la fila "FSR 4 (FSR4Fast)": si no crea el contexto, el motor cae solo a FSR 3.1 oficial). Lo que ya estaba elegido de antes y no
// esta en la lista (FSR 1, VFG Upscaling, el alternativo) se sigue viendo mientras este puesto. (04-12) Tambien "Sin reescalado".
// Al aplicar, AjRecoge junta las dos filas en el valor de siempre ("dlss:M"...): el resto (AjPonerEstado, avisos) no cambia.
using System;
using System.Collections.Generic;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class TrayApp
    {
        bool dlssqHay;   // la fila "Calidad de DLSS" existe (NVIDIA RTX con DLSS de escalador normal)

        static bool EscRtxSi(Config c) { return c.Scaler == "dlss" && !Ce.NoNvidia; }

        // (AjustesModelo) la fila "Escalador" en NVIDIA RTX
        void EscRtx(FilaAjuste esc, bool xessSr)
        {
            esc.Nombre = Tx.T("Escalador", "Upscaler");
            List<string> ev = new List<string>(), et = new List<string>();
            ev.Add("dlss"); et.Add("DLSS");
            if (Config.Fsr4FastCarpeta().Length > 0 || scalerPick == "fsr4") { ev.Add("pick:fsr4"); et.Add("FSR"); }
            if (xessSr || scalerPick == "xess") { ev.Add("pick:xess"); et.Add("XeSS"); }
            // (04-12, el usuario: "añade sin reescalado en donde hay reescalados") como en AMD / Intel / GTX: para este juego
            ev.Add("pick:ninguno"); et.Add(Tx.T("Sin reescalado", "No upscaling"));
            string ea = scalerPick.Length > 0 ? "pick:" + scalerPick : !dlssScalerOn ? "alt" : "dlss";
            if (!ev.Contains(ea)) { ev.Add(ea); et.Add(EscRtxNombreViejo(ea)); }   // (lo de antes, mientras siga puesto)
            esc.Poner(ev, et, ea, ea);
            esc.Carrusel = ev.Count > 3;
        }

        string EscRtxNombreViejo(string v)
        {
            if (v == "alt") return cfg.ScalerName(cfg.AltScaler);
            string p = v.StartsWith("pick:") ? v.Substring(5) : v;
            if (p == "fsr") return "FSR 1";
            if (p == Config.VfgSrId) return Config.VfgSrNombre;
            return cfg.ScalerName(p);
        }

        // La fila "Calidad de DLSS": lo elegido (DlssPick) o, con el automatico de antes, el modelo que usa el motor; L cuenta como M y J como K
        FilaAjuste DlssCalidadFila()
        {
            FilaAjuste f = new FilaAjuste { Id = "dlssq", Nombre = Tx.T("Calidad de DLSS", "DLSS quality") };
            dlssqHay = EscRtxSi(cfg);
            string l = Config.DlssPick.Length > 0 ? Config.DlssPick : ModeloMotor;
            string q = l == "K" || l == "J" ? "K" : l == "E" ? "E" : "M";
            f.Poner(new List<string> { "M", "K", "E" },
                    new List<string> { Tx.T("Calidad", "Quality"), Tx.T("Equilibrado", "Balanced"), Tx.T("Rendimiento", "Performance") }, q, q);
            f.Visible = dlssqHay;
            f.Ayuda = Tx.T("Calidad: DLSS M (4.5) · Equilibrado: DLSS K (4) · Rendimiento: DLSS E (3, el más ligero)",
                           "Quality: DLSS M (4.5) · Balanced: DLSS K (4) · Performance: DLSS E (3, the lightest)");
            return f;
        }

        // (AjustesDepende) solo con DLSS elegido y sin 4K (a 4K no se escala)
        void DlssCalidadDepende()
        {
            FilaAjuste f = AjFila("dlssq");
            if (f == null) return;
            FilaAjuste esc = AjFila("esc");
            f.Visible = dlssqHay && esc != null && esc.Val == "dlss" && esc.Activa;
        }

        // (AjRecoge) el valor de "esc" que se aplica: con DLSS, "dlss:" + la calidad; y si solo se ha tocado la calidad, cuenta como el escalador
        bool EscRtxCambiada(FilaAjuste esc)
        {
            FilaAjuste q = AjFila("dlssq");
            return esc.Cambiada || (q != null && q.Visible && q.Cambiada && esc.Val == "dlss");
        }

        string EscRtxValor(FilaAjuste esc)
        {
            FilaAjuste q = AjFila("dlssq");
            return esc.Val == "dlss" && q != null ? "dlss:" + q.Val : esc.Val;
        }

        // (AjPruebaPon, las pruebas de los avisos) "dlss:X" en las dos filas; "auto" ya no esta: Calidad
        int EscRtxPruebaPon(string val)
        {
            int r = AjPruebaPon("esc", "dlss");
            if (r != 0) return r;
            string l = val.Substring(5);
            return AjPruebaPon("dlssq", l == "K" || l == "J" ? "K" : l == "E" ? "E" : "M");
        }
    }
}
