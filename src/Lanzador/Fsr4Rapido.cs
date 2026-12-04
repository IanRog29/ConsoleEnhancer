// Fsr4Rapido.cs - 2.2.1 (FSR4Fast). C# 5
//
// FSR 4 en AMD RX 6000 / 7000 e integradas RDNA 2 / 3 / 3.5 con las DLL de FSR4Fast (zgauthier2000, fsr4-shader-performance-overrides,
// release dll-2026-11-22; binarios de AMD modificados, GPL-2.0-or-later + MIT; ver src\Deteccion\Fsr4Fast.cs y THIRD-PARTY.md).
//  - La arquitectura: fsr4_arquitectura= (la escribe el plan, PlanComoIni); si no esta (un ini de antes), se mira la grafica una vez.
//  - La variante: "exact" de serie (la imagen de AMD, mas rapida que su DLL), "lossy" (aun mas rapida, algo distinta) o "0" (sin
//    FSR4Fast: el FSR oficial de AMD). ini: fsr4_variante=exact|lossy|0; el menu de ajustes la guarda en data\games\fsr4_variante.txt.
//  - Al motor: fsr4fast=<app>\engine\fsr4fast\<arquitectura>\<variante> (EngineSr.cs). Cambiarla reabre la imagen (la DLL se carga al
//    arrancar el motor).
using System;
using System.Collections.Generic;
using System.IO;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class Config
    {
        static string fsr4Arq = "";               // fsr4_arquitectura= del ini
        static string fsr4VarIni = "exact";       // fsr4_variante= del ini
        static string fsr4VarPick = null;         // lo elegido en el menu (null = sin leer, "" = nada)
        static readonly object fsr4Sync = new object();
        static string Fsr4VarFile { get { return Path.Combine(Paths.Datos, @"games\fsr4_variante.txt"); } }

        public bool CeParseFsr4(string key, string val)
        {
            switch (key)
            {
                case "fsr4_arquitectura": { string a = (val ?? "").Trim().ToLowerInvariant(); fsr4Arq = Fsr4Fast.ArquitecturaValida(a) ? a : ""; Fsr4Fast.Variante = Fsr4Variante; return true; }
                case "fsr4_variante": fsr4VarIni = Fsr4Fast.Normaliza(val); Fsr4Fast.Variante = Fsr4Variante; return true;
            }
            return false;
        }

        // La variante que vale: la del menu o la del ini
        public static string Fsr4Variante
        {
            get
            {
                lock (fsr4Sync)
                {
                    if (fsr4VarPick == null)
                    {
                        fsr4VarPick = "";
                        try { if (File.Exists(Fsr4VarFile)) fsr4VarPick = Fsr4Fast.Normaliza(File.ReadAllText(Fsr4VarFile)); } catch { }
                    }
                    return fsr4VarPick.Length > 0 ? fsr4VarPick : fsr4VarIni;
                }
            }
        }

        public static void Fsr4VarianteSet(string v)
        {
            lock (fsr4Sync)
            {
                fsr4VarPick = Fsr4Fast.Normaliza(v);
                Fsr4Fast.Variante = fsr4VarPick;
                try { Directory.CreateDirectory(Path.GetDirectoryName(Fsr4VarFile)); Guardado.Escribir(Fsr4VarFile, fsr4VarPick); }
                catch (Exception ex) { Log.Error("FSR4Fast: guardando la variante", ex); }
            }
        }

        static bool fsr4ArqMirada;
        // La arquitectura de la grafica del motor ("" = no es AMD RX 6000 / 7000 ni integrada RDNA 2 / 3)
        public static string Fsr4Arquitectura
        {
            get
            {
                // (2.2.1 r2, el usuario: "haz que funcione en nvidia") en NVIDIA la DLL de RX 7000 (desktop-r3): probada en una RTX 4060 Ti
                // (crea el contexto y escala 1080p -> 4K a 60 fps, 9,9 ms); solo se usa si se elige FSR 4 de escalador (EngineSr.cs Fsr4FastPedido)
                if (!Ce.GpuAmd) return !Ce.NoNvidia ? Fsr4Fast.ArquitecturaNvidia : "";
                if (fsr4Arq.Length > 0) return fsr4Arq;
                if (!fsr4ArqMirada)
                {
                    fsr4ArqMirada = true;
                    try
                    {
                        OpcionesDeteccion op = new OpcionesDeteccion();
                        op.ProbarD3D12 = false; op.BuscarCapturadoras = false; op.UsarMediaFoundation = false;
                        foreach (GpuInfo g in DetectorGpu.Detectar(op, new List<string>()))
                        {
                            string a = Fsr4Fast.Arquitectura(g);
                            if (a.Length > 0) { fsr4Arq = a; break; }
                        }
                        Log.Write("FSR4Fast: sin fsr4_arquitectura en el ini; mirada la grafica: " + (fsr4Arq.Length > 0 ? fsr4Arq : "no le toca"));
                    }
                    catch (Exception ex) { Log.Error("FSR4Fast: mirando la grafica", ex); }
                }
                return fsr4Arq;
            }
        }

        public static string Fsr4FastBase { get { return Path.Combine(Paths.AppDir, @"engine\fsr4fast"); } }

        // La carpeta para el motor ("" = la DLL oficial de AMD)
        public static string Fsr4FastCarpeta()
        {
            string a = Fsr4Arquitectura;
            if (a.Length == 0) return "";
            // (04-12, el usuario: "en nvidia rtx ... dlss, fsr o xess") en NVIDIA "FSR" es siempre Exacto: Rapido (lossy) va mas lento que Exacto
            // en GeForce (banco en una RTX 4060 Ti: 10,4 ms de reescalado contra 7,3, con las 4 DLL y a 1080p y 1440p) y no hay fila para elegir
            string v = Ce.GpuAmd ? Fsr4Variante : "exact";
            Fsr4Fast.Variante = v;
            return Fsr4Fast.CarpetaSiEsta(Fsr4FastBase, a, v);
        }
    }

    partial class TrayApp
    {
        // Fila "FSR 4 en esta AMD": Exacto / Rápido / Oficial. Solo en AMD RX 6000 / 7000 e integradas RDNA 2 / 3 con las DLL en engine\fsr4fast
        FilaAjuste Fsr4Fila()
        {
            FilaAjuste f = new FilaAjuste { Id = "fsr4v", Nombre = Ce.GpuAmd ? Tx.T("FSR 4 en esta AMD", "FSR 4 on this AMD") : Tx.T("FSR 4 (FSR4Fast)", "FSR 4 (FSR4Fast)") };
            string a = Config.Fsr4Arquitectura;
            List<string> v = new List<string>(), t = new List<string>();
            if (a.Length > 0 && Fsr4Fast.CarpetaSiEsta(Config.Fsr4FastBase, a, "exact").Length > 0) { v.Add("exact"); t.Add(Tx.T("Exacto", "Exact")); }
            if (a.Length > 0 && Fsr4Fast.CarpetaSiEsta(Config.Fsr4FastBase, a, "lossy").Length > 0) { v.Add("lossy"); t.Add(Tx.T("Rápido", "Fast")); }
            v.Add("0"); t.Add(Ce.GpuAmd ? Tx.T("Oficial de AMD", "AMD official") : Tx.T("FSR 3.1 oficial", "Official FSR 3.1"));
            string ahora = Config.Fsr4Variante;
            if (!v.Contains(ahora)) ahora = "0";
            f.Poner(v, t, ahora, ahora);
            f.Visible = a.Length > 0 && v.Count > 1 && Ce.GpuAmd;   // (04-12: en NVIDIA sin esta fila: FSR = Exacto, Fsr4FastCarpeta)
            fsr4vHay = f.Visible;   // (AjustesDepende: se ve solo con FSR 4 elegido en "Reescalado", Fsr4Depende)
            f.Nota = "";
            f.Ayuda = Tx.T("FSR4Fast (zgauthier2000): DLL de AMD modificada, no oficial. Si falla, FSR 3.1 oficial", "FSR4Fast (zgauthier2000): modified AMD DLL, unofficial. Falls back to official FSR 3.1");
            return f;
        }

        // (04-12, el usuario: "lo de fsr 4 fast no deberia salir solo cuando seleccionamos fsr 4?") la fila de FSR4Fast solo con FSR 4 en la
        // fila de reescalado (elegido para este juego, el escalador normal o el alternativo) y sin 4K (a 4K no se escala)
        bool fsr4vHay;
        void Fsr4Depende()
        {
            FilaAjuste f = AjFila("fsr4v");
            if (f == null) return;
            FilaAjuste esc = AjFila("esc");
            string e = esc != null ? esc.Val : "";
            bool esFsr4 = e == "pick:fsr4" || (e == "normal" && cfg.Scaler == "fsr4") || (e == "alt" && cfg.AltScaler == "fsr4");
            f.Visible = fsr4vHay && esFsr4 && (esc == null || esc.Activa);
        }

        // (AjPonerEstado) lo elegido: se guarda; la imagen se reabre con el (el motor carga la DLL al arrancar)
        void Fsr4Aplicar(Dictionary<string, string> e)
        {
            string v = AjVal(e, "fsr4v");
            if (v == null || Fsr4Fast.Normaliza(v) == Config.Fsr4Variante) return;
            Config.Fsr4VarianteSet(v);
            Log.Write("FSR4Fast: variante " + Fsr4Fast.NombreVariante(v) + " (menu de ajustes)");
        }
    }

    static partial class Ce
    {
        // (EngineArgsExtra) la carpeta de FSR4Fast para el motor
        public static void Fsr4FastArgs(List<string> a)
        {
            try
            {
                string d = Config.Fsr4FastCarpeta();
                if (d.Length > 0) a.Add("fsr4fast=" + d);
            }
            catch (Exception ex) { Log.Error("FSR4Fast: argumentos del motor", ex); }
        }
    }
}
