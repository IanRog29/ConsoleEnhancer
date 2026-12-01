// PruebaConexiones.cs - 26-11-2026 (1.3.11, agente B). C# 5
//   ConsoleEnhancer.exe --datos=<carpeta de pruebas> --test-conexiones=<informe>[;bt]
// El Bluetooth de la app SIN tocar nada de fuera: el Bluetooth es una fuente falsa y los datos, los de la carpeta de pruebas. Con ";bt" ademas
// lee los dispositivos Bluetooth y las salidas de sonido de este PC (solo lectura: ni empareja, ni conecta, ni cambia nada). Devuelve los fallos.
// (2.1.0: fuera las pruebas del encendido de las consolas, del puente de la PS5 y de la Switch 2 con el Bluetooth del PC: quitados)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ConsoleEnhancer
{
    static class PruebaConexiones
    {
        static StringBuilder sb;
        static int fallos;
        static void Mira(bool ok, string que) { PruebaSeguimientoJuego.Mira(sb, ref fallos, ok, que); }

        public static int Run(string spec)
        {
            string[] p = (spec ?? "").Split(';');
            string informe = p[0];
            sb = new StringBuilder("PruebaConexiones (" + DateTime.Now.ToString("s") + ")\r\n");
            fallos = 0;
            if (PruebaSeguimientoJuego.DatosDeVerdad()) { sb.Append("NO se ejecuta sobre los datos de verdad: usa --datos=<carpeta de pruebas>\r\n"); File.WriteAllText(informe, sb.ToString()); return -1; }
            foreach (Action parte in new Action[] { Bluetooth })
                try { parte(); }
                catch (Exception ex) { Mira(false, "excepcion en " + parte.Method.Name + ": " + ex); }
            try { sb.Append("-- el menu --\r\n"); sb.Append(TrayApp.ConexionesSelfTest(ref fallos)); }
            catch (Exception ex) { Mira(false, "excepcion en el menu: " + ex); }
            string png = Environment.GetEnvironmentVariable("CE_CONEXIONES_PNG");   // (capturas del menu, sin enseñar nada)
            if (!string.IsNullOrEmpty(png)) try { TrayApp.ConexionesPng(png); } catch (Exception ex) { Mira(false, "capturas del menu: " + ex); }
            if (p.Length > 1 && p[1] == "bt") try { BluetoothDeVerdad(); } catch (Exception ex) { Mira(false, "Bluetooth de este PC: " + ex); }
            sb.Append("\r\n").Append(fallos).Append(" fallos\r\n");
            File.WriteAllText(informe, sb.ToString(), new UTF8Encoding(false));
            return fallos;
        }

        static void Bluetooth()
        {
            sb.Append("-- Bluetooth: lo puro --\r\n");
            Mira(BtModelo.Tipo(new[] { "Input.Gaming" }, 5, 2, -1) == BtTipo.Mando && BtModelo.Tipo(null, 5, 0x02, -1) == BtTipo.Mando && BtModelo.Tipo(null, 4, 0, -1) == BtTipo.Audio &&
                 BtModelo.Tipo(new[] { "Audio.Headphone" }, -1, -1, -1) == BtTipo.Audio && BtModelo.Tipo(null, 5, 0x10, -1) == BtTipo.Teclado && BtModelo.Tipo(null, -1, -1, 15) == BtTipo.Mando && BtModelo.Tipo(null, -1, -1, -1) == BtTipo.Otro, "tipos");
            BtDisp d = new BtDisp { Id = "a", Nombre = "Cascos" };
            Mira(string.Join(",", BtModelo.Acciones(d).ToArray()) == "emparejar" && BtModelo.Estado(d) == Deteccion.Tx.T("Disponible", "Available"), "disponible: emparejar");
            d.Haciendo = "emparejando"; Mira(string.Join(",", BtModelo.Acciones(d).ToArray()) == "espera" && BtModelo.Estado(d).StartsWith(Deteccion.Tx.T("Emparejando", "Pairing")), "emparejando…: sin acciones");
            d.Haciendo = null; d.Emparejado = true; Mira(string.Join(",", BtModelo.Acciones(d).ToArray()) == "conectar,olvidar", "emparejado: conectar y olvidar");
            d.Conectado = true; Mira(string.Join(",", BtModelo.Acciones(d).ToArray()) == "desconectar,olvidar", "conectado: desconectar y olvidar");
            List<BtDisp> l = BtModelo.Lista(new[] {
                new BtDisp { Id = "1", Nombre = "Zeta" }, new BtDisp { Id = "2", Nombre = "", Direccion = "01" }, new BtDisp { Id = "3", Nombre = "Mando", Direccion = "AA", Le = true },
                new BtDisp { Id = "4", Nombre = "Mando", Direccion = "AA", Emparejado = true }, new BtDisp { Id = "5", Nombre = "Cascos", Direccion = "BB", Conectado = true, Emparejado = true } });
            Mira(l.Count == 3 && l[0].Id == "5" && l[1].Id == "4" && l[2].Id == "1", "lista: sin anonimos, sin repetidos clasico/LE, primero conectados");
            Mira(BtModelo.IdSalida(@"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{AB12CD34-0000-1111-2222-333344445555}#{e6327cad-dcec-4949-ae8a-991e976a79d2}") == "{0.0.0.00000000}.{ab12cd34-0000-1111-2222-333344445555}" && BtModelo.IdSalida("x") == "", "id de salida para IPolicyConfig");
            Mira(BtModelo.Direccion("AA:BB:CC:DD:EE:FF") == 0xAABBCCDDEEFFUL, "direccion");
        }

        static void BluetoothDeVerdad()
        {
            sb.Append("-- Bluetooth de ESTE PC (solo lectura) --\r\n");
            BtWindows w = new BtWindows();
            bool radio = w.HayRadio;
            w.Lee();
            Thread.Sleep(5000);
            List<BtDisp> a = w.Lista();
            w.Busca(true);
            Mira(w.Buscando, "la busqueda arranca (DeviceWatcher)");
            Thread.Sleep(9000);
            List<BtDisp> b = w.Lista();
            w.Busca(false);
            Mira(!w.Buscando, "y se para");
            w.Salidas(); Thread.Sleep(2500);
            List<BtSalida> s = w.Salidas();
            int emp = 0; foreach (BtDisp x in b) if (x.Emparejado) emp++;
            sb.Append("  emparejados leidos " + a.Count + "; tras buscar " + b.Count + " en la lista (" + emp + " emparejados); salidas de sonido " + s.Count + "\r\n");
            Mira(s.Count > 0 && s.Exists(delegate (BtSalida x) { return x.DeSerie; }), "salidas de sonido leidas, una de serie");
            Mira(radio, "adaptador Bluetooth detectado");
            if (emp > 0) Mira(a.Count > 0, "los emparejados salen sin buscar");
        }
    }

    partial class TrayApp
    {
        // La pestaña Bluetooth con una fuente de mentira, sin ventana
        sealed class BtFalso : IBtFuente
        {
            public List<BtDisp> Ds = new List<BtDisp>();
            public List<string> Hechos = new List<string>();
            public BtPin PinActual;
            public bool HayRadio { get { return true; } }
            public bool Buscando { get; set; }
            public int Segundos { get; set; }
            public string MensajeTxt = "";
            public bool Mal;
            public List<BtDisp> Lista() { return BtModelo.Lista(Ds); }
            public List<BtSalida> Salidas() { return new List<BtSalida> { new BtSalida { Id = "{0.0.0.00000000}.{1}", Nombre = "Auriculares (WH)", Contenedor = new Guid(1, 0, 0, new byte[8]) } }; }
            public BtPin Pin { get { return PinActual; } }
            public string Mensaje { get { return MensajeTxt; } }
            public bool MensajeMal { get { return Mal; } }
            public void Lee() { Hechos.Add("lee"); }
            public void Busca(bool si) { Buscando = si; Hechos.Add("busca " + si); }
            public void Empareja(string id) { Hechos.Add("empareja " + id); }
            public void ResponderPin(bool ok, string pin) { Hechos.Add("pin " + ok + " " + pin); PinActual = null; }
            public void Conecta(string id, bool si) { Hechos.Add("conecta " + id + " " + si); }
            public void Olvida(string id) { Hechos.Add("olvida " + id); }
            public void PonSalida(string id) { Hechos.Add("salida " + id); }
            public bool SalidaCambiada { get { return false; } }
        }

        internal static void ConexionesPng(string dir)
        {
            Directory.CreateDirectory(dir);
            BtFalso f = new BtFalso { Buscando = true };
            f.Ds.Add(new BtDisp { Id = "cascos", Nombre = "WH-1000XM5", Direccion = "AA:BB:CC:00:11:22", Tipo = BtTipo.Audio, Emparejado = true, Conectado = true, Contenedor = new Guid(1, 0, 0, new byte[8]) });
            f.Ds.Add(new BtDisp { Id = "mando", Nombre = "DualSense Wireless Controller", Direccion = "AA:BB:CC:33:44:55", Tipo = BtTipo.Mando, Emparejado = true });
            f.Ds.Add(new BtDisp { Id = "nuevo", Nombre = "Pro Controller", Direccion = "AA:BB:CC:66:77:88", Tipo = BtTipo.Mando, Haciendo = "emparejando" });
            f.Ds.Add(new BtDisp { Id = "otro", Nombre = "Altavoz del salón", Direccion = "AA:BB:CC:99:AA:BB", Tipo = BtTipo.Audio, Le = true });
            IBtFuente antes = BtGestor.Fuente;
            BtGestor.Fuente = f; ps5PruebaOn = true; SonidosMenu.Mudo = true; VentanaAjustes.Prueba = true;
            try
            {
                TrayApp t = new TrayApp(new Config(), true);
                t.ajFilas = new List<FilaAjuste>();
                VentanaAjustes.UPrueba = 1f; VentanaAjustes.PantallaAltoPrueba = 1080;
                t.ajEnHome = false;
                t.AjPruebaCaso(dir, "bt_buscar", PagBt, "btbuscar", "");
                t.AjPruebaCaso(dir, "bt_fila", PagBt, "btd:mando", "");
                BtAuriAbre(); btAuriSel = 0; btAuriZona = 1; btAuriPill = 1;   // (2.1.1: la pantalla «Auriculares», en «Sonido por aquí»)
                t.AjPruebaCaso(dir, "bt_auriculares", PagBt, "btauri", "auri");
                btAuriOn = false;
                f.PinActual = new BtPin { Clase = BtPinClase.Escribir, Dispositivo = "Teclado" };
                t.AjPruebaCaso(dir, "bt_pin", PagBt, "btpin", "");
                f.PinActual = null;
            }
            finally { BtGestor.Fuente = antes; ps5PruebaOn = false; VentanaAjustes.Prueba = false; VentanaAjustes.UPrueba = 0; VentanaAjustes.PantallaAltoPrueba = 0; SonidosMenu.Mudo = false; }
        }

        internal static string ConexionesSelfTest(ref int fallos)
        {
            StringBuilder sb = new StringBuilder();
            BtFalso f = new BtFalso();
            f.Ds.Add(new BtDisp { Id = "cascos", Nombre = "WH-1000XM5", Direccion = "AA:00", Tipo = BtTipo.Audio, Emparejado = true, Conectado = true, Contenedor = new Guid(1, 0, 0, new byte[8]) });
            f.Ds.Add(new BtDisp { Id = "mando", Nombre = "DualSense Wireless Controller", Direccion = "BB:00", Tipo = BtTipo.Mando, Emparejado = true });
            f.Ds.Add(new BtDisp { Id = "nuevo", Nombre = "Altavoz", Direccion = "CC:00", Tipo = BtTipo.Audio });
            IBtFuente antes = BtGestor.Fuente;
            BtGestor.Fuente = f; ps5PruebaOn = true;
            try
            {
                TrayApp t = new TrayApp(new Config(), true);
                List<FilaAjuste> l = t.BtFilas();
                Func<string, FilaAjuste> fila = delegate (string id) { return l.Find(delegate (FilaAjuste x) { return x.Id == id; }); };
                PruebaSeguimientoJuego.Mira(sb, ref fallos, fila("btbuscar") != null && fila("btbuscar").Txts[0] == Deteccion.Tx.T("Buscar dispositivos", "Search for devices"), "boton «Buscar dispositivos»");
                // (1.3.13) la cobertura en rayas y el icono de cada tipo
                PruebaSeguimientoJuego.Mira(sb, ref fallos, BtModelo.Barras(-50) == 4 && BtModelo.Barras(-70) == 2 && BtModelo.Barras(-95) == 0 && BtModelo.Barras(int.MinValue) == -1 && BtModelo.Icono(BtTipo.Audio) == "auriculares" && BtModelo.Icono(BtTipo.Mando) == "mando", "Bluetooth: rayas de cobertura e icono por tipo");
                f.Buscando = false; f.Segundos = 9;
                PruebaSeguimientoJuego.Mira(sb, ref fallos, t.BtFilas().Find(delegate (FilaAjuste x) { return x.Id == "btbuscar"; }).Txts[0] == Deteccion.Tx.T("Buscar (en 9 s)", "Search (in 9 s)"), "Bluetooth: entre busquedas, el boton dice cuanto falta");
                f.Segundos = 0;
                PruebaSeguimientoJuego.Mira(sb, ref fallos, fila("btd:mando") != null && fila("btd:mando").Vals[0] == "conectar" && fila("btd:cascos") == null && fila("btd:nuevo") == null, "una fila por dispositivo con sus acciones (sin los de sonido: 2.1.1)");
                PruebaSeguimientoJuego.Mira(sb, ref fallos, fila("btauri") != null && fila("umap_vib") == null && fila("atajos_mando") != null, "fila «Auriculares» y «Atajos del mando»; sin «Vibración»");
                // (2.1.1) la pantalla «Auriculares»: los dos de sonido, el emparejado con su salida
                BtAuriAbre();
                string[] pv, pt; BtAuriPills(out pv, out pt);
                PruebaSeguimientoJuego.Mira(sb, ref fallos, btAuriLista.Count == 2 && btAuriLista[0].Id == "cascos" && Array.IndexOf(pv, "sal:{0.0.0.00000000}.{1}") >= 0 && Array.IndexOf(pv, "olvidar") >= 0 && Array.IndexOf(pv, "buscar") >= 0, "auriculares: lista y pastillas");
                btAuriZona = 1; btAuriPill = Array.IndexOf(pv, "sal:{0.0.0.00000000}.{1}"); t.BtAuriOrden(AjOrden.Ok);
                btAuriSel = 1; BtAuriPills(out pv, out pt);
                PruebaSeguimientoJuego.Mira(sb, ref fallos, f.Hechos.Contains("salida {0.0.0.00000000}.{1}") && pv[0] == "emparejar", "auriculares: sonido por aquí y emparejar el nuevo");
                btAuriOn = false;
                bool todas = true; foreach (FilaAjuste x in l) if (x.Pagina == PagBt && x.Activa && !ConEsMia(x.Id)) todas = false;
                PruebaSeguimientoJuego.Mira(sb, ref fallos, todas, "todas las filas navegables las lleva la pestaña");
                t.ConOrden(fila("btbuscar"), AjOrden.Ok);
                t.ConOrden(fila("btd:mando"), AjOrden.Ok);
                PruebaSeguimientoJuego.Mira(sb, ref fallos, f.Hechos.Contains("busca True") && f.Hechos.Contains("conecta mando True"), "con el mando (A): buscar y conectar");
                FilaAjuste fm = fila("btd:mando"); t.ConOrden(fm, AjOrden.Der); t.ConOrden(fm, AjOrden.Ok);
                bool unaVez = !f.Hechos.Contains("olvida mando");
                t.ConOrden(fm, AjOrden.Ok);
                PruebaSeguimientoJuego.Mira(sb, ref fallos, unaVez && f.Hechos.Contains("olvida mando"), "olvidar: hay que pulsar dos veces");
                f.PinActual = new BtPin { Clase = BtPinClase.Escribir, Dispositivo = "Altavoz" };
                l = t.BtFilas();
                FilaAjuste pin = fila("btpin");
                Action<string> pulsa = delegate (string v) { pin.Sel = pin.Vals.IndexOf(v); t.ConOrden(pin, AjOrden.Ok); };
                if (pin != null) { pulsa("mas"); pulsa("mas"); pulsa("pon"); pulsa("menos"); pulsa("pon"); pulsa("pon"); pulsa("borra"); pulsa("ok"); }
                PruebaSeguimientoJuego.Mira(sb, ref fallos, pin != null && f.Hechos.Contains("pin True 21"), "el PIN escrito con el mando dentro de la app");

            }
            finally { BtGestor.Fuente = antes; ps5PruebaOn = false; conRehacer = false; btPinTxt = ""; btConfirma = ""; }
            return sb.ToString();
        }
    }
}
