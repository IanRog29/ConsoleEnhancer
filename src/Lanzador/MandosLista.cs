// MandosLista.cs - (1.3.5, ronda 13, MANDOS) los mandos que ve Windows y quien los usa: «Mando de la app».
//   - Lista viva (XInput y HID: PadHub.Pads()), con un identificador estable (PadHub.IdDe: xi:<hueco>, hid:<ruta>) y, si la API lo da, bateria.
//   - El rol, guardado en games\mando_ps5.txt (mando_app) y aplicado al instante: "" = cualquiera, un id, o varios separados por «|» (1.3.13:
//     todos manejan la app). La app solo lee los de la app (PadHub.Filtro: menu, atajos, Guia, modo PC...).
//   - (2.1.0) Fuera el «Mando de la PS5», el silencio y el mando prestado: eran del puente de Remote Play (quitado).
//   - Lo decidible va en funciones puras (Admite) para probarlo sin mandos.
// C# 5
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    sealed class MandoVisto
    {
        public string Id = "", Nombre = "", Conexion = "";
        public int Bateria = -1;          // 0-100; -1 = no se sabe; -2 = con cable
        public bool Cargando, Llena;      // (29-11, BATERIA) del informe del mando (DualSense, DualShock 4, Switch)
        public bool Niveles;              // (29-11) el mando da escalones (XInput 4, Switch 5): se enseña la palabra, no un % inventado
        public bool Activo;              // se esta tocando ahora (con el que se navega)
        public PadKind Tipo;
    }

    static class MandosLista
    {
        // Pruebas: una lista inventada en lugar de la de Windows
        public static Func<List<MandoVisto>> Proveedor;

        [StructLayout(LayoutKind.Sequential)] struct XBat { public byte Type, Level; }
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern uint XBatInfo(uint user, byte devType, out XBat b);

        public static List<MandoVisto> Lee()
        {
            Func<List<MandoVisto>> f = Proveedor;
            if (f != null) return f();
            List<MandoVisto> l = new List<MandoVisto>();
            try
            {
                foreach (Pad p in PadHub.Shared.Pads())
                {
                    MandoVisto m = new MandoVisto { Id = PadHub.IdDe(p), Nombre = string.IsNullOrEmpty(p.Name) ? PadNames.KindName(p.Kind) : p.Name, Tipo = p.Kind };
                    bool xi = p.XIndex >= 0, hid = !string.IsNullOrEmpty(p.Path);
                    m.Conexion = xi ? "XInput " + (p.XIndex + 1).ToString(CultureInfo.InvariantCulture) : p.Bluetooth ? "Bluetooth" : hid ? "USB" : p.Source;
                    m.Activo = p.Buttons != 0 || Math.Abs((int)p.LX) > 12000 || Math.Abs((int)p.LY) > 12000 || Math.Abs((int)p.RX) > 12000 || Math.Abs((int)p.RY) > 12000 || p.LT > 40 || p.RT > 40;
                    if (xi)
                    {
                        try
                        {
                            XBat b;
                            // (29-11, BATERIA) XInput solo da 4 niveles: «baja» cuenta como 15 % (sale el aviso de batería baja) y «vacía» como 5 %;
                            // 0xFF = tipo desconocido (los mandos que no lo dicen): no se sabe
                            if (XBatInfo((uint)p.XIndex, 0, out b) == 0)
                            {
                                m.Bateria = b.Type == 1 ? -2 : b.Type == 0 || b.Type == 0xFF ? -1 : b.Level == 0 ? 5 : b.Level == 1 ? 15 : b.Level == 2 ? 60 : 100;
                                m.Niveles = true;
                            }
                        }
                        catch { }
                    }
                    else if (p.Bateria >= 0) { m.Bateria = p.Bateria; m.Cargando = p.BatCargando; m.Llena = p.BatLlena; m.Niveles = p.BatNiveles; }
                    l.Add(m);
                }
            }
            catch (Exception ex) { Log.Error("Mandos: la lista", ex); }
            return l;
        }
    }

    static class MandosRoles
    {
        // (2.1.0) solo el «Mando de la app» (el de la PS5 se ha ido con el puente): en games\mando_ps5.txt (mando_app), como antes
        static KvArchivo kv { get { return MenuGuardado.MandoPs5; } }
        public static string App { get { return kv.Get("mando_app", ""); } }

        // (1.3.13, "que se controle la app con mas de un mando") los mandos de la app
        public static List<string> ListaApp(string app) { return new List<string>((app ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)); }
        public static bool EsDeLaApp(string app, string id) { return ListaApp(app).Contains(id); }
        // lo pone si no estaba y lo quita si estaba
        public static string Alterna(string app, string id) { List<string> l = ListaApp(app); if (!l.Remove(id)) l.Add(id); return string.Join("|", l.ToArray()); }

        // ¿lo lee la app? (el filtro de PadHub): sin ninguno marcado, todos
        public static bool Admite(string app, string id)
        {
            if (app != "") return EsDeLaApp(app, id);
            return true;
        }

        public static void Pon(string app)
        {
            kv.Set("mando_app", app ?? "");
            Aplica();
        }

        // (al arrancar y al cambiar el rol) el filtro de la app
        public static void Aplica()
        {
            string a = App;
            PadHub.Shared.Filtro = delegate (Pad p) { return Admite(a, PadHub.IdDe(p)); };
        }

        // Pruebas sin mandos (por reflexion desde un guion): los roles, su guardado y que el filtro de la app usa el id
        public static List<string> Autoprueba()
        {
            List<string> r = new List<string>();
            Action<string, bool> ck = delegate (string n, bool ok) { r.Add((ok ? "OK    " : "FALLO ") + n); };
            string xi0 = "xi:0", ds = "hid:\\\\?\\hid#vid_054c&pid_0ce6#7&a1", pro = "hid:\\\\?\\hid#vid_057e&pid_2009#7&b2";
            // el filtro de la app
            ck("sin asignar: lee todos", Admite("", xi0) && Admite("", ds));
            ck("uno marcado: la app lee solo ese", Admite(xi0, xi0) && !Admite(xi0, ds));
            // varios mandos para la app
            ck("varios: se anaden y se quitan", Alterna(Alterna("", xi0), pro) == xi0 + "|" + pro && Alterna(xi0 + "|" + pro, xi0) == pro && Alterna(pro, pro) == "");
            ck("varios: la app lee todos los marcados y ninguno mas", Admite(xi0 + "|" + pro, xi0) && Admite(xi0 + "|" + pro, pro) && !Admite(xi0 + "|" + pro, ds));
            // el rol se guarda, se lee y llega al filtro
            string app0 = MandosRoles.App;
            try
            {
                MandosRoles.Pon(xi0);
                ck("se guarda: mando_app", MandosRoles.App == xi0);
                Pad pxi = new Pad { XIndex = 0 }, pds = new Pad { Path = "\\\\?\\HID#VID_054C&PID_0CE6#7&A1" }, ppro = new Pad { Path = "\\\\?\\hid#vid_057e&pid_2009#7&b2" };
                Func<Pad, bool> f = PadHub.Shared.Filtro;
                ck("el id estable: XInput = xi:<hueco>; HID = su ruta en minusculas", PadHub.IdDe(pxi) == xi0 && PadHub.IdDe(pds) == ds && PadHub.IdDe(ppro) == pro);
                ck("PadHub.Filtro: pasa el de la app, no los otros", f != null && f(pxi) && !f(pds) && !f(ppro));
                MandosRoles.Pon("");
                ck("sin asignar: el filtro lo deja pasar todo", PadHub.Shared.Filtro(pxi) && PadHub.Shared.Filtro(pds));
            }
            finally { MandosRoles.Pon(app0); }
            return r;
        }

        // los nombres de los mandos de la app que se ven ahora ("" = ninguno de ellos conectado)
        public static string NombresApp(List<MandoVisto> l, string app)
        {
            List<string> n = new List<string>();
            foreach (string id in ListaApp(app)) { string x = Nombre(l, id); if (x != null) n.Add(x); }
            return string.Join(" + ", n.ToArray());
        }

        public static string Nombre(List<MandoVisto> l, string id)
        {
            foreach (MandoVisto m in l) if (m.Id == id) return m.Nombre;
            return null;
        }
    }
}
