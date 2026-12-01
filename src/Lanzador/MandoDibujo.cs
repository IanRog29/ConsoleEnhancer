// MandoDibujo.cs - 27-11-2026. El dibujo del mando elegido en la pantalla «Mandos» (MenuMandos.cs), con flechas que dicen que hace
// cada boton en la app con lo que hay puesto AHORA. Todo vectorial (GDI+), sin imagenes ni logotipos.
//   - Que se dice (MandoDibujo.Que, sin dibujar nada): sale de GamepadLoop (Switch2Magpie.cs) y BotonesCe.cs (jugando), de
//     AjustesMando (MenuAjustes.cs: el menu), de PcMode (Mandos.cs: fuera de la imagen), de AjMicro (AjustesGuia.cs) y GuideEdge
//     (Mandos.cs). Si cambia alguno de esos sitios, cambiar aqui. (2.1.0: sin Remote Play ni el puente de la Switch 2)
//   - Con ▲▼ en la lista, ◄► cambia la vista: jugando / en este menu / modo PC.
// Medidas en "u" (pixeles a 1080p); el mando, en su rejilla de 400 x 250.
// C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Text;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    // Lo que hace falta saber del mando elegido y de la app para decir que hace cada boton
    struct MandoDibujoDatos
    {
        public PadKind Tipo;
        public bool LeeApp;         // la app lee sus botones (MandosRoles.Admite)
        public bool Prisma;         // mando_botones=prisma
        public bool ModoPc;         // mando_pc=1
        public string GuiaPc;       // mando_pc_guia ("" = nada)
        public bool Tramado;        // hay filtro de tramado alternativo (L3 mantenido)
        public bool Atajos;         // (2.1.1) atajos_mando=1: jugando, los botones cambian ajustes
    }

    sealed class MandoEtiqueta
    {
        public uint Boton;          // PadBtn, o MandoDibujo.LT / RT / LS / RS (la cruceta entera: PadBtn.Up)
        public string Nombre, Texto; // Texto: '\n' = otra linea
    }

    sealed class MandoExplica
    {
        public bool Vistas;         // se puede elegir jugando / menu / modo PC
        public string Titulo = "", Nota = "";
        public readonly List<MandoEtiqueta> Etiquetas = new List<MandoEtiqueta>();
    }

    static class MandoDibujo
    {
        // lo que PadBtn no tiene
        public const uint LT = 0x01000000, RT = 0x02000000, LS = 0x04000000, RS = 0x08000000;

        // ================================================================== que hace cada boton
        public static MandoExplica Que(MandoDibujoDatos d, int vista)
        {
            MandoExplica m = new MandoExplica();
            string abreCierra = Tx.T("abrir / cerrar ajustes", "open / close settings");
            // (1.3.13) el Mando Pro de Switch 2: su boton C (GameChat) abre y cierra los ajustes en cualquier vista
            if (d.Tipo == PadKind.Switch2Pro) Pon(m, d, PadBtn.Chat, abreCierra);
            if (!d.LeeApp)
            {
                m.Titulo = Tx.T("La app no lee este mando (elige «Usar para la app»)", "The app does not read this controller (pick \"Use for the app\")");
                return m;
            }
            m.Vistas = true;
            if (vista == 1)   // en el menu de ajustes (AjustesMando)
            {
                m.Nota = Tx.T("Con el menú de ajustes abierto", "With the settings menu open");
                Pon(m, d, PadBtn.LB, Tx.T("pestaña anterior", "previous tab"));
                Pon(m, d, PadBtn.Up, Tx.T("moverse y cambiar el valor", "move and change the value"));
                Pon(m, d, LS, Tx.T("igual que la cruceta", "same as the d-pad"));
                Pon(m, d, PadBtn.RB, Tx.T("pestaña siguiente", "next tab"));
                Pon(m, d, PadBtn.A, Tx.T("aceptar", "select"));
                Pon(m, d, PadBtn.B, Tx.T("volver / cerrar", "back / close"));
                Pon(m, d, PadBtn.Guide, Tx.T("cerrar los ajustes", "close the settings"));
                return m;
            }
            if (vista == 2)   // modo PC (PcMode)
            {
                if (!d.ModoPc)
                {
                    m.Nota = Tx.T("Modo PC apagado (mando_pc=0 en el ini): no mueve el ratón", "PC mode off (mando_pc=0 in the ini): it does not move the mouse");
                }
                else
                {
                    m.Nota = Tx.T("Fuera de la imagen; en pausa a pantalla completa o con Joyxoff abierto", "Outside the picture; paused in full screen or with Joyxoff open");
                    string conmuta = Tx.T(" 1 s: modo PC sí / no", " 1 s: PC mode on / off");
                    Pon(m, d, PadBtn.LB, Tx.T("con ", "with ") + Nombre(d.Tipo, PadBtn.RB) + "," + conmuta);
                    Pon(m, d, PadBtn.View, "Alt");
                    Pon(m, d, PadBtn.Up, Tx.T("flechas del teclado", "keyboard arrows"));
                    Pon(m, d, LS, Tx.T("mover el ratón", "move the mouse"));
                    Pon(m, d, PadBtn.L3, Tx.T("teclado en pantalla", "on-screen keyboard"));
                    Pon(m, d, PadBtn.RB, Tx.T("con ", "with ") + Nombre(d.Tipo, PadBtn.LB) + "," + conmuta);
                    Pon(m, d, PadBtn.Start, Tx.T("F4 (con ", "F4 (with ") + Nombre(d.Tipo, PadBtn.View) + ": Alt+F4)");
                    Pon(m, d, PadBtn.B, "Esc");
                    Pon(m, d, PadBtn.X, Tx.T("clic derecho", "right click"));
                    Pon(m, d, PadBtn.A, Tx.T("clic izquierdo", "left click"));
                    Pon(m, d, RS, Tx.T("rueda: desplazar", "wheel: scroll"));
                    Pon(m, d, PadBtn.R3, Tx.T("clic central", "middle click"));
                    string guia = Tx.T("mantener 1 s: modo PC sí / no", "hold 1 s: PC mode on / off");
                    if (!string.IsNullOrEmpty(d.GuiaPc)) guia = Tx.T("pulsar: abrir ", "press: open ") + Path.GetFileName(d.GuiaPc) + "\n" + guia;
                    Pon(m, d, PadBtn.Guide, guia);
                }
                return m;
            }
            // jugando (GamepadLoop)
            if (!d.Atajos)   // (2.1.1) atajos del mando apagados: solo el boton central
            {
                m.Nota = Tx.T("Atajos del mando: No (Bluetooth › «Atajos del mando»): jugando, los botones no cambian ajustes", "Controller shortcuts: Off (Bluetooth › \"Controller shortcuts\"): while playing, the buttons change no settings");
                Pon(m, d, PadBtn.Guide, Tx.T("abrir / cerrar ajustes", "open / close settings"));
                return m;
            }
            m.Nota = Tx.T("Con la imagen del juego delante (no en el menú de la consola)", "With the game picture in front (not on the console menu)");
            string nivel = Tx.T("DLSS 5: nivel ", "DLSS 5: level ");
            string gen = Tx.T("generación de fotogramas sí / no", "frame generation on / off");
            string genCorto = Tx.T("generación sí / no", "frame gen on / off");   // (los de en medio: entre los gatillos o abajo)
            Pon(m, d, LT, nivel + "2");
            Pon(m, d, PadBtn.LB, nivel + "1");
            Pon(m, d, PadBtn.View, d.Prisma ? Tx.T("modo de fps: bajar", "fps mode: down") : gen);
            Pon(m, d, PadBtn.Up, Tx.T("captura:  ← 720p   ↑ 1080p\n→ 1440p   ↓ 4K", "capture:  ← 720p   ↑ 1080p\n→ 1440p   ↓ 4K"));
            string l3 = Tx.T("tipo de generación", "frame generation type");
            if (d.Tramado) l3 += "\n" + Tx.T("mantener: filtro de tramado", "hold: dither filter");
            Pon(m, d, PadBtn.L3, l3);
            Pon(m, d, RT, nivel + "3");
            Pon(m, d, PadBtn.RB, nivel + "4");
            Pon(m, d, PadBtn.Start, d.Prisma ? Tx.T("modo de fps: subir", "fps mode: up") : Tx.T("modo 30 / 40 / 60 / 120 fps", "30 / 40 / 60 / 120 fps mode"));
            Pon(m, d, PadBtn.Y, Tx.T("DLSS 5: 2 pasadas", "DLSS 5: 2 passes"));
            Pon(m, d, PadBtn.B, Tx.T("DLSS 5: 3 pasadas", "DLSS 5: 3 passes"));
            Pon(m, d, PadBtn.X, Tx.T("DLSS 5: 1 pasada", "DLSS 5: 1 pass"));
            Pon(m, d, PadBtn.A, Tx.T("DLSS 5 sí / no", "DLSS 5 on / off"));
            Pon(m, d, PadBtn.R3, Tx.T("cambiar de escalador", "switch upscaler"));
            Pon(m, d, PadBtn.Touchpad, genCorto);
            Pon(m, d, PadBtn.Capture, genCorto);
            Pon(m, d, PadBtn.Guide, Tx.T("abrir / cerrar ajustes", "open / close settings"));
            return m;
        }

        // Los botones de ese mando (PadNames.Has, mas gatillos y sticks)
        static bool Tiene(PadKind k, uint b)
        {
            if (b == LT || b == LS) return k != PadKind.JoyConR;
            if (b == RT || b == RS) return k != PadKind.JoyConL;
            return (PadNames.Has(k) & b) != 0;
        }

        static void Pon(MandoExplica m, MandoDibujoDatos d, uint b, string texto)
        {
            if (Tiene(d.Tipo, b)) m.Etiquetas.Add(new MandoEtiqueta { Boton = b, Nombre = Nombre(d.Tipo, b), Texto = texto });
        }

        static string Nombre(PadKind k, uint b)
        {
            if (b == LT || b == RT) return PadNames.TriggerName(k, b == LT);
            if (b == LS) return Tx.T("Stick izq.", "Left stick");
            if (b == RS) return Tx.T("Stick der.", "Right stick");
            if (b == PadBtn.Up) return Tx.T("Cruceta", "D-pad");
            if (b == PadBtn.Mute) return Tx.T("Micrófono", "Mic button");
            if (b == PadBtn.Chat) return Tx.T("C (GameChat)", "C (GameChat)");
            if (b == PadBtn.Touchpad) return Tx.T("Panel táctil", "Touchpad");
            if (b == PadBtn.Capture) return k == PadKind.GameSir ? Tx.T("Captura", "Capture") : BotonesCe.NombreBoton(k, b);
            if (PadNames.IsNintendo(k) && (b == PadBtn.View || b == PadBtn.Start)) return Tx.T("Botón ", "Button ") + BotonesCe.NombreBoton(k, b);
            return BotonesCe.NombreBoton(k, b);
        }

        // ================================================================== donde esta cada boton
        enum Forma { Sony, DualShock, Xbox, Nintendo, Generico, JoyIzq, JoyDer }
        enum Lado { Izq, Der, Arriba, Abajo }

        struct Punto
        {
            public Lado Lado;
            public PointF A;        // donde acaba la flecha
            public PointF Por;      // por donde llega (para no pisar otros botones); = A si va derecha
        }

        static Forma FormaDe(PadKind k)
        {
            switch (k)
            {
                case PadKind.DualSense: case PadKind.DualSenseEdge: return Forma.Sony;
                case PadKind.DualShock4: return Forma.DualShock;
                case PadKind.XInput: case PadKind.Xbox: case PadKind.GameSir: return Forma.Xbox;
                case PadKind.SwitchPro: case PadKind.Switch2Pro: case PadKind.EightBitDo: return Forma.Nintendo;
                case PadKind.JoyConL: return Forma.JoyIzq;
                case PadKind.JoyConR: return Forma.JoyDer;
                default: return Forma.Generico;
            }
        }

        static void P(Dictionary<uint, Punto> m, uint b, Lado l, float x, float y) { P(m, b, l, x, y, x, y); }
        static void P(Dictionary<uint, Punto> m, uint b, Lado l, float x, float y, float px, float py)
        {
            m[b] = new Punto { Lado = l, A = new PointF(x, y), Por = new PointF(px, py) };
        }

        static Dictionary<uint, Punto> Puntos(Forma f)
        {
            Dictionary<uint, Punto> m = new Dictionary<uint, Punto>();
            if (f == Forma.Sony || f == Forma.DualShock || f == Forma.Generico)
            {
                P(m, LT, Lado.Izq, 94, 12); P(m, PadBtn.LB, Lado.Izq, 88, 28);
                if (f == Forma.Generico) P(m, PadBtn.View, Lado.Izq, 168, 68, 140, 52); else P(m, PadBtn.View, Lado.Izq, 114, 57);
                P(m, PadBtn.Up, Lado.Izq, 71, 94); P(m, LS, Lado.Izq, 127, 135); P(m, PadBtn.L3, Lado.Izq, 134, 156);
                P(m, RT, Lado.Der, 306, 12); P(m, PadBtn.RB, Lado.Der, 312, 28);
                if (f == Forma.Generico) P(m, PadBtn.Start, Lado.Der, 232, 68, 260, 50); else P(m, PadBtn.Start, Lado.Der, 286, 57, 318, 49);
                P(m, PadBtn.Y, Lado.Der, 318, 67); P(m, PadBtn.B, Lado.Der, 343, 94); P(m, PadBtn.X, Lado.Der, 289, 101, 347, 111);
                P(m, PadBtn.A, Lado.Der, 318, 123); P(m, RS, Lado.Der, 275, 136, 308, 140); P(m, PadBtn.R3, Lado.Der, 267, 156, 300, 157);
                if (f == Forma.Generico) P(m, PadBtn.Guide, Lado.Abajo, 200, 113);
                else { P(m, PadBtn.Touchpad, Lado.Arriba, 200, 56); P(m, PadBtn.Guide, Lado.Abajo, 193, 131, 184, 146); }
                if (f == Forma.Sony) P(m, PadBtn.Mute, Lado.Abajo, 207, 153, 216, 164);
            }
            else if (f == Forma.Xbox || f == Forma.Nintendo)
            {
                P(m, LT, Lado.Izq, 98, 13); P(m, PadBtn.LB, Lado.Izq, 92, 31);
                P(m, LS, Lado.Izq, 85, 86); P(m, PadBtn.L3, Lado.Izq, 97, 109); P(m, PadBtn.Up, Lado.Izq, 130, 142);
                P(m, RT, Lado.Der, 302, 13); P(m, PadBtn.RB, Lado.Der, 308, 31);
                P(m, PadBtn.Y, Lado.Der, 304, 66); P(m, PadBtn.B, Lado.Der, 330, 92); P(m, PadBtn.X, Lado.Der, 276, 98, 340, 109);
                P(m, PadBtn.A, Lado.Der, 304, 122); P(m, RS, Lado.Der, 273, 135, 304, 139); P(m, PadBtn.R3, Lado.Der, 265, 155, 296, 156);
                if (f == Forma.Xbox)
                {
                    P(m, PadBtn.View, Lado.Izq, 167, 81, 142, 50); P(m, PadBtn.Start, Lado.Der, 233, 81, 262, 50);
                    P(m, PadBtn.Guide, Lado.Arriba, 200, 46); P(m, PadBtn.Capture, Lado.Abajo, 200, 114);
                }
                else
                {
                    P(m, PadBtn.View, Lado.Izq, 160, 60, 140, 50); P(m, PadBtn.Start, Lado.Der, 241, 58, 262, 48);
                    P(m, PadBtn.Capture, Lado.Arriba, 177, 85); P(m, PadBtn.Guide, Lado.Arriba, 223, 83);
                    P(m, PadBtn.Chat, Lado.Abajo, 223, 121);   // (solo sale con el Mando Pro de Switch 2)
                }
            }
            else if (f == Forma.JoyIzq)
            {
                P(m, LT, Lado.Izq, 170, 13); P(m, PadBtn.LB, Lado.Izq, 168, 30); P(m, LS, Lado.Izq, 176, 82);
                P(m, PadBtn.L3, Lado.Izq, 184, 107); P(m, PadBtn.Up, Lado.Izq, 168, 160);
                P(m, PadBtn.View, Lado.Der, 232, 55); P(m, PadBtn.Capture, Lado.Der, 222, 214);
            }
            else
            {
                P(m, PadBtn.Start, Lado.Izq, 164, 55); P(m, PadBtn.Guide, Lado.Izq, 170, 214);
                P(m, RT, Lado.Der, 230, 13); P(m, PadBtn.RB, Lado.Der, 232, 30);
                P(m, PadBtn.Y, Lado.Der, 209, 68); P(m, PadBtn.B, Lado.Der, 232, 92); P(m, PadBtn.X, Lado.Der, 183, 98, 240, 106);
                P(m, PadBtn.A, Lado.Der, 209, 117); P(m, RS, Lado.Der, 221, 153); P(m, PadBtn.R3, Lado.Der, 214, 177);
            }
            return m;
        }

        // ================================================================== el mando
        sealed class Pincel
        {
            public Graphics G;
            public HashSet<uint> Con = new HashSet<uint>();   // los que llevan etiqueta: resaltados
            public bool Apagado;

            bool Si(params uint[] b) { foreach (uint x in b) if (Con.Contains(x)) return true; return false; }
            Color Fondo(bool on) { return on ? Color.FromArgb(255, 22, 84, 108) : Color.FromArgb(255, 20, 24, 35); }
            Color Borde(bool on) { return on ? MenuEstilo.Acento : MenuEstilo.Blanco(Apagado ? 55 : 88); }
            public Color Tinta(params uint[] b) { return MenuEstilo.Blanco(Si(b) ? 240 : Apagado ? 80 : 130); }

            public void Forma(GraphicsPath p, params uint[] b)
            {
                bool on = Si(b);
                using (SolidBrush br = new SolidBrush(Fondo(on))) G.FillPath(br, p);
                using (Pen pn = new Pen(Borde(on), on ? 1.8f : 1.3f)) G.DrawPath(pn, p);
            }
            public void Caja(float x, float y, float w, float h, float rad, params uint[] b)
            {
                using (GraphicsPath p = PrismaUi.RoundRect(new RectangleF(x, y, w, h), rad)) Forma(p, b);
            }
            public void Circulo(float cx, float cy, float r, params uint[] b)
            {
                using (GraphicsPath p = new GraphicsPath()) { p.AddEllipse(cx - r, cy - r, 2 * r, 2 * r); Forma(p, b); }
            }
            public void Stick(float cx, float cy, uint mueve, uint pulsa)
            {
                Circulo(cx, cy, 23, mueve, pulsa);
                using (SolidBrush br = new SolidBrush(MenuEstilo.Blanco(Si(mueve, pulsa) ? 60 : 24))) G.FillEllipse(br, cx - 14, cy - 14, 28, 28);
                using (Pen pn = new Pen(Tinta(mueve, pulsa), 1.4f)) G.DrawEllipse(pn, cx - 14, cy - 14, 28, 28);
            }
            public void Cruceta(float cx, float cy)
            {
                const float a = 8, l = 23;
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddPolygon(new[] { new PointF(cx - a, cy - l), new PointF(cx + a, cy - l), new PointF(cx + a, cy - a), new PointF(cx + l, cy - a),
                                         new PointF(cx + l, cy + a), new PointF(cx + a, cy + a), new PointF(cx + a, cy + l), new PointF(cx - a, cy + l),
                                         new PointF(cx - a, cy + a), new PointF(cx - l, cy + a), new PointF(cx - l, cy - a), new PointF(cx - a, cy - a) });
                    Forma(p, PadBtn.Up);
                }
                Color c = Tinta(PadBtn.Up);
                MenuEstilo.Punta(G, cx, cy - 16, 3.5f, 2, c, 1.6f); MenuEstilo.Punta(G, cx, cy + 16, 3.5f, 3, c, 1.6f);
                MenuEstilo.Punta(G, cx - 16, cy, 3.5f, 0, c, 1.6f); MenuEstilo.Punta(G, cx + 16, cy, 3.5f, 1, c, 1.6f);
            }
            public void Letra(string t, float cx, float cy, float px, Color c)
            {
                using (Font f = PrismaUi.TitleFont(px))
                using (SolidBrush b = new SolidBrush(c))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
                    G.DrawString(t, f, b, new RectangleF(cx - 30, cy - 15, 60, 31), sf);
            }
            public void Cara(float cx, float cy, uint b, string letra) { Circulo(cx, cy, 11.5f, b); Letra(letra, cx, cy, 13, Tinta(b)); }
            // las cuatro figuras de las caras de PlayStation, en blanco
            public void Figura(float cx, float cy, uint b)
            {
                Circulo(cx, cy, 11.5f, b);
                using (Pen p = new Pen(Tinta(b), 1.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (b == PadBtn.Y) G.DrawPolygon(p, new[] { new PointF(cx, cy - 6), new PointF(cx + 5.6f, cy + 3.8f), new PointF(cx - 5.6f, cy + 3.8f) });
                    else if (b == PadBtn.B) G.DrawEllipse(p, cx - 5, cy - 5, 10, 10);
                    else if (b == PadBtn.A) { G.DrawLine(p, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f); G.DrawLine(p, cx - 4.5f, cy + 4.5f, cx + 4.5f, cy - 4.5f); }
                    else G.DrawRectangle(p, cx - 4.5f, cy - 4.5f, 9, 9);
                }
            }
            public void Cuerpo(GraphicsPath p)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 0, 400, 256), Color.FromArgb(255, 66, 76, 100), Color.FromArgb(255, 32, 38, 54), 90f))
                    G.FillPath(b, p);
                using (Pen pn = new Pen(MenuEstilo.Blanco(Apagado ? 80 : 135), 1.7f) { LineJoin = LineJoin.Round }) G.DrawPath(pn, p);
            }
            public void Micro(float cx, float cy)
            {
                Caja(cx - 11, cy - 4, 22, 8, 4, PadBtn.Mute);
            }
        }

        static GraphicsPath Silueta(bool xbox)
        {
            GraphicsPath p = new GraphicsPath();
            if (!xbox)
            {
                p.AddLine(120, 38, 280, 38);
                p.AddBezier(280, 38, 338, 39, 360, 70, 372, 124);
                p.AddBezier(372, 124, 390, 190, 396, 236, 364, 244);
                p.AddBezier(364, 244, 336, 250, 320, 218, 302, 193);
                p.AddBezier(302, 193, 288, 174, 280, 173, 262, 173);
                p.AddLine(262, 173, 138, 173);
                p.AddBezier(138, 173, 120, 173, 112, 174, 98, 193);
                p.AddBezier(98, 193, 80, 218, 64, 250, 36, 244);
                p.AddBezier(36, 244, 4, 236, 10, 190, 28, 124);
                p.AddBezier(28, 124, 40, 70, 62, 39, 120, 38);
            }
            else
            {
                p.AddBezier(112, 38, 152, 43, 248, 43, 288, 38);
                p.AddBezier(288, 38, 346, 38, 360, 74, 374, 128);
                p.AddBezier(374, 128, 394, 200, 394, 238, 362, 245);
                p.AddBezier(362, 245, 334, 251, 314, 214, 288, 188);
                p.AddBezier(288, 188, 274, 174, 262, 173, 244, 173);
                p.AddLine(244, 173, 156, 173);
                p.AddBezier(156, 173, 138, 173, 126, 174, 112, 188);
                p.AddBezier(112, 188, 86, 214, 66, 251, 38, 245);
                p.AddBezier(38, 245, 6, 238, 6, 200, 26, 128);
                p.AddBezier(26, 128, 40, 74, 54, 38, 112, 38);
            }
            p.CloseFigure();
            return p;
        }

        static void Mando(Pincel k, Forma f, PadKind tipo)
        {
            if (f == Forma.JoyIzq || f == Forma.JoyDer) { JoyCon(k, f == Forma.JoyIzq); return; }
            bool xb = f == Forma.Xbox || f == Forma.Nintendo;
            bool nin = f == Forma.Nintendo;
            // gatillos y botones de arriba (detras del cuerpo)
            if (xb)
            {
                k.Caja(90, 4, 44, 24, 9, LT); k.Caja(266, 4, 44, 24, 9, RT);
                k.Caja(80, 25, 66, 22, 9, PadBtn.LB); k.Caja(254, 25, 66, 22, 9, PadBtn.RB);
            }
            else
            {
                k.Caja(82, 3, 42, 26, 9, LT); k.Caja(276, 3, 42, 26, 9, RT);
                k.Caja(74, 23, 58, 24, 8, PadBtn.LB); k.Caja(268, 23, 58, 24, 8, PadBtn.RB);
            }
            using (GraphicsPath p = Silueta(xb)) k.Cuerpo(p);
            if (xb)
            {
                k.Stick(107, 93, LS, PadBtn.L3); k.Cruceta(151, 142); k.Stick(250, 140, RS, PadBtn.R3);
                if (nin)
                {
                    // por posicion: abajo B, derecha A, izquierda Y, arriba X
                    k.Cara(294, 66, PadBtn.Y, "X"); k.Cara(320, 92, PadBtn.B, "A"); k.Cara(268, 92, PadBtn.X, "Y"); k.Cara(294, 118, PadBtn.A, "B");
                    k.Circulo(167, 60, 8, PadBtn.View); k.Circulo(233, 60, 8, PadBtn.Start);
                    using (Pen pn = new Pen(k.Tinta(PadBtn.View), 1.8f)) k.G.DrawLine(pn, 163, 60, 171, 60);
                    using (Pen pn = new Pen(k.Tinta(PadBtn.Start), 1.8f)) { k.G.DrawLine(pn, 229, 60, 237, 60); k.G.DrawLine(pn, 233, 56, 233, 64); }
                    k.Caja(170, 85, 13, 13, 3, PadBtn.Capture);
                    using (SolidBrush b = new SolidBrush(k.Tinta(PadBtn.Capture))) k.G.FillEllipse(b, 173.5f, 88.5f, 6, 6);
                    if (tipo == PadKind.Switch2Pro)
                    {
                        k.Circulo(223, 113, 8f, PadBtn.Chat);
                        using (Pen pn = new Pen(k.Tinta(PadBtn.Chat), 1.8f)) k.G.DrawArc(pn, 219.5f, 109.5f, 7, 7, 40, 280);   // la C
                    }
                    k.Circulo(223, 91, 8.5f, PadBtn.Guide);
                    using (Pen pn = new Pen(k.Tinta(PadBtn.Guide), 1.4f) { LineJoin = LineJoin.Round })   // una casita
                        k.G.DrawPolygon(pn, new[] { new PointF(218.5f, 91), new PointF(223, 86.5f), new PointF(227.5f, 91), new PointF(226, 91), new PointF(226, 95), new PointF(220, 95), new PointF(220, 91) });
                }
                else
                {
                    k.Cara(294, 66, PadBtn.Y, "Y"); k.Cara(320, 92, PadBtn.B, "B"); k.Cara(268, 92, PadBtn.X, "X"); k.Cara(294, 118, PadBtn.A, "A");
                    k.Circulo(173, 86, 8, PadBtn.View); k.Circulo(227, 86, 8, PadBtn.Start);
                    using (Pen pn = new Pen(k.Tinta(PadBtn.View), 1.2f)) { k.G.DrawRectangle(pn, 169, 82.5f, 5.5f, 5); k.G.DrawRectangle(pn, 171.5f, 84.5f, 5.5f, 5); }
                    using (Pen pn = new Pen(k.Tinta(PadBtn.Start), 1.2f)) for (int i = -1; i <= 1; i++) k.G.DrawLine(pn, 223, 86 + i * 3, 231, 86 + i * 3);
                    k.Circulo(200, 57, 11.5f, PadBtn.Guide);
                    using (Pen pn = new Pen(k.Tinta(PadBtn.Guide), 1.4f)) k.G.DrawEllipse(pn, 195, 52, 10, 10);
                    if (tipo == PadKind.GameSir) k.Caja(194, 102, 12, 12, 3, PadBtn.Capture);
                }
                return;
            }
            // las de forma simetrica (PlayStation y genericos)
            k.Cruceta(92, 94); k.Stick(147, 140, LS, PadBtn.L3); k.Stick(253, 140, RS, PadBtn.R3);
            if (f == Forma.Generico)
            {
                k.Cara(308, 69, PadBtn.Y, "Y"); k.Cara(333, 94, PadBtn.B, "B"); k.Cara(283, 94, PadBtn.X, "X"); k.Cara(308, 119, PadBtn.A, "A");
                k.Caja(163, 64, 18, 9, 4.5f, PadBtn.View); k.Caja(219, 64, 18, 9, 4.5f, PadBtn.Start);
                k.Circulo(200, 104, 9, PadBtn.Guide);
                return;
            }
            k.Figura(308, 69, PadBtn.Y); k.Figura(333, 94, PadBtn.B); k.Figura(283, 94, PadBtn.X); k.Figura(308, 119, PadBtn.A);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(135, 43, 165, 40, 235, 40, 265, 43);
                p.AddBezier(265, 43, 267, 46, 261, 88, 257, 95);
                p.AddBezier(257, 95, 250, 101, 150, 101, 143, 95);
                p.AddBezier(143, 95, 139, 88, 133, 46, 135, 43);
                p.CloseFigure();
                k.Forma(p, PadBtn.Touchpad);
            }
            if (f == Forma.DualShock)
                MenuEstilo.Relleno(k.G, new RectangleF(172, 44, 56, 4), 2, MenuEstilo.Con(Color.FromArgb(124, 174, 255), 170));   // la barra de luz
            else
                using (Pen pn = new Pen(MenuEstilo.Con(Color.FromArgb(124, 174, 255), 150), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    k.G.DrawBezier(pn, 129, 49, 129, 60, 133, 84, 138, 96);
                    k.G.DrawBezier(pn, 271, 49, 271, 60, 267, 84, 262, 96);
                }
            k.Caja(111, 48, 9, 19, 4.5f, PadBtn.View); k.Caja(280, 48, 9, 19, 4.5f, PadBtn.Start);
            k.Circulo(200, 127, 8, PadBtn.Guide);
            if (f == Forma.Sony) k.Micro(200, 150);
        }

        static void JoyCon(Pincel k, bool izq)
        {
            if (izq) { k.Caja(160, 4, 52, 24, 9, LT); k.Caja(154, 24, 66, 20, 9, PadBtn.LB); }
            else { k.Caja(188, 4, 52, 24, 9, RT); k.Caja(180, 24, 66, 20, 9, PadBtn.RB); }
            using (GraphicsPath p = PrismaUi.RoundRect(new RectangleF(148, 37, 104, 210), 44)) k.Cuerpo(p);
            if (izq)
            {
                k.Caja(225, 52, 15, 6, 3, PadBtn.View);
                k.Stick(196, 90, LS, PadBtn.L3);
                uint u = PadBtn.Up;
                k.Circulo(200, 138, 10, u); k.Circulo(222, 160, 10, u); k.Circulo(200, 182, 10, u); k.Circulo(178, 160, 10, u);
                MenuEstilo.Punta(k.G, 200, 138, 3.5f, 2, k.Tinta(u), 1.6f); MenuEstilo.Punta(k.G, 222, 160, 3.5f, 1, k.Tinta(u), 1.6f);
                MenuEstilo.Punta(k.G, 200, 182, 3.5f, 3, k.Tinta(u), 1.6f); MenuEstilo.Punta(k.G, 178, 160, 3.5f, 0, k.Tinta(u), 1.6f);
                k.Caja(209, 207, 14, 14, 3, PadBtn.Capture);
                return;
            }
            k.Circulo(171, 55, 8, PadBtn.Start);
            using (Pen pn = new Pen(k.Tinta(PadBtn.Start), 1.8f)) { k.G.DrawLine(pn, 167, 55, 175, 55); k.G.DrawLine(pn, 171, 51, 171, 59); }
            k.Cara(200, 69, PadBtn.Y, "X"); k.Cara(223, 92, PadBtn.B, "A"); k.Cara(177, 92, PadBtn.X, "Y"); k.Cara(200, 115, PadBtn.A, "B");
            k.Stick(204, 161, RS, PadBtn.R3);
            k.Circulo(179, 214, 8.5f, PadBtn.Guide);
        }

        // ================================================================== el dibujo con sus flechas
        sealed class Chip
        {
            public MandoEtiqueta E;
            public Punto P;
            public string[] Lineas;
            public float Ancho, Alto, Cy;
            public RectangleF R;
        }

        static float Mide(Graphics g, string t, Font f) { return MenuEstilo.Mide(g, t, f); }

        static void Medidas(Graphics g, Chip c, Font fN, Font fT, float u, float k)
        {
            float n = Mide(g, c.E.Nombre, fN) + 8 * u * k, w = 0;
            for (int i = 0; i < c.Lineas.Length; i++) w = Math.Max(w, (i == 0 ? n : 0) + Mide(g, c.Lineas[i], fT));
            c.Ancho = w + 22 * u * k;
            c.Alto = (c.Lineas.Length * 20 + 8) * u * k;
        }

        static void PintaChip(Graphics g, Chip c, Font fN, Font fT, float u, float k, bool fuerte)
        {
            RectangleF r = c.R;
            if (fuerte) MenuEstilo.Caja(g, r, 12 * u * k, Color.FromArgb(255, 30, 58, 82), MenuEstilo.Acento, u);
            else MenuEstilo.Caja(g, r, 9 * u * k, Color.FromArgb(255, 36, 43, 60), MenuEstilo.Blanco(46), u);
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            using (SolidBrush bn = new SolidBrush(MenuEstilo.Acento))
            using (SolidBrush bt = new SolidBrush(MenuEstilo.Texto))
            {
                sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                float x = r.X + 11 * u * k, y = r.Y + (r.Height - c.Lineas.Length * 20 * u * k) / 2, n = Mide(g, c.E.Nombre, fN) + 8 * u * k;
                for (int i = 0; i < c.Lineas.Length; i++)
                {
                    float xx = x;
                    if (i == 0)
                    {
                        g.DrawString(c.E.Nombre, fN, bn, new RectangleF(xx, y, n + 2 * u, 20 * u * k), sf);
                        xx += n;
                    }
                    g.DrawString(c.Lineas[i], fT, bt, new RectangleF(xx, y + i * 20 * u * k, Math.Max(1f, r.Right - xx - 6 * u * k), 20 * u * k), sf);
                }
            }
        }

        // Reparte una columna: cada una lo mas cerca posible de la altura de su boton, sin pisarse y dentro de [arriba, abajo]
        // (las que se tocan forman un bloque que se centra en lo que pide cada una; pesan mas las que tienen que entrar por un sitio)
        static void Reparte(List<Chip> l, float arriba, float abajo, float hueco)
        {
            List<float[]> b = new List<float[]>();   // { suma (con peso) de donde querria empezar, peso, alto, donde empieza, cuantas }
            foreach (Chip c in l)
            {
                float peso = c.P.A != c.P.Por ? 6 : 1;
                float[] n = { peso * (c.Cy - c.Alto / 2), peso, c.Alto, 0, 1 };
                for (; ; )
                {
                    n[3] = Math.Max(arriba, Math.Min(n[0] / n[1], abajo - n[2]));
                    if (b.Count == 0) break;
                    float[] a = b[b.Count - 1];
                    if (a[3] + a[2] + hueco <= n[3]) break;
                    b.RemoveAt(b.Count - 1);
                    n = new[] { a[0] + n[0] - n[1] * (a[2] + hueco), a[1] + n[1], a[2] + hueco + n[2], 0, a[4] + n[4] };
                }
                b.Add(n);
            }
            int i = 0;
            foreach (float[] x in b)
            {
                float y = x[3];
                for (int j = 0; j < (int)x[4]; j++, i++) { l[i].Cy = y + l[i].Alto / 2; y += l[i].Alto + hueco; }
            }
        }

        static void Flecha(Graphics g, List<PointF> pts, float u, bool fuerte)
        {
            for (int i = pts.Count - 1; i > 0; i--)
                if (Math.Abs(pts[i].X - pts[i - 1].X) < 0.5f && Math.Abs(pts[i].Y - pts[i - 1].Y) < 0.5f) pts.RemoveAt(i);
            if (pts.Count < 2) return;
            PointF fin = pts[pts.Count - 1], ant = pts[pts.Count - 2];
            float dx = fin.X - ant.X, dy = fin.Y - ant.Y, n = (float)Math.Sqrt(dx * dx + dy * dy);
            dx /= n; dy /= n;
            float lar = (fuerte ? 13 : 9) * u, an = (fuerte ? 7 : 4.8f) * u;
            PointF baseP = new PointF(fin.X - dx * lar, fin.Y - dy * lar);
            PointF[] punta = { fin, new PointF(baseP.X - dy * an, baseP.Y + dx * an), new PointF(baseP.X + dy * an, baseP.Y - dx * an) };
            using (Pen sombra = new Pen(Color.FromArgb(170, 6, 9, 15), (fuerte ? 7f : 4.4f) * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (Pen linea = new Pen(MenuEstilo.Con(MenuEstilo.Acento, fuerte ? 255 : 225), MenuEstilo.Raya(fuerte ? 3f : 1.5f, u)) { LineJoin = LineJoin.Round })
            {
                g.DrawLines(sombra, pts.ToArray());
                g.DrawPolygon(sombra, punta);
                g.DrawLines(linea, pts.ToArray());
                using (SolidBrush b = new SolidBrush(MenuEstilo.Acento)) g.FillPolygon(b, punta);
            }
        }

        // El mando de ese tipo dentro de r con las etiquetas de m
        public static void Dibuja(Graphics g, RectangleF r, float u, PadKind tipo, MandoExplica m)
        {
            Forma f = FormaDe(tipo);
            Dictionary<uint, Punto> puntos = Puntos(f);
            List<Chip> izq = new List<Chip>(), der = new List<Chip>(), arr = new List<Chip>(), aba = new List<Chip>();
            Pincel k = new Pincel { G = g, Apagado = m.Etiquetas.Count == 0 };
            foreach (MandoEtiqueta e in m.Etiquetas)
            {
                Punto p;
                if (!puntos.TryGetValue(e.Boton, out p)) continue;
                k.Con.Add(e.Boton);
                Chip c = new Chip { E = e, P = p, Lineas = e.Texto.Split('\n') };
                (p.Lado == Lado.Izq ? izq : p.Lado == Lado.Der ? der : p.Lado == Lado.Arriba ? arr : aba).Add(c);
            }
            bool solo = false;   // (2.1.0: era «solo el micro», con Remote Play encendido)
            if (aba.Count == 2)   // dos abajo: el nombre encima, mas estrechas
                foreach (Chip c in aba) if (c.Lineas.Length == 1) c.Lineas = new[] { "", c.Lineas[0] };
            // el sitio del mando: arriba y abajo, una linea para sus etiquetas; a los lados, las columnas
            float hArr = arr.Count > 0 ? 34 * u : f == Forma.Nintendo || f == Forma.Generico ? 18 * u : 4 * u, hAba = solo ? 66 * u : aba.Count > 0 ? 40 * u : 4 * u;
            foreach (Chip c in arr) hArr = Math.Max(hArr, (c.Lineas.Length * 20 + 14) * u);
            if (aba.Count > 0) foreach (Chip c in aba) if (c.Lineas.Length > 1) hAba = Math.Max(hAba, 58 * u);
            bool joy = f == Forma.JoyIzq || f == Forma.JoyDer;
            // una sola etiqueta abajo en un mando con empuñaduras: cabe en el hueco entre las dos y el mando sale mas grande
            bool hueco = aba.Count == 1 && !joy && !solo && aba[0].Lineas.Length == 1;
            if (hueco) hAba = 32 * u;
            float s = Math.Min((r.Height - hArr - (hueco ? 4 * u : hAba)) / 252f, Math.Min(430 * u, r.Width * 0.42f) / 400f);
            if (hueco) s = Math.Min(s, (r.Height - hArr - hAba - 6 * u) / 176f);
            if (s <= 0.05f) return;
            float cx = r.X + r.Width / 2, y0 = r.Y + hArr + (r.Height - hArr - (hueco ? 4 * u : hAba) - 252 * s) / 2;
            Func<PointF, PointF> en = delegate (PointF p) { return new PointF(cx + (p.X - 200) * s, y0 + p.Y * s); };

            GraphicsState estado = g.Save();
            g.TranslateTransform(cx - 200 * s, y0);
            g.ScaleTransform(s, s);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Mando(k, f, tipo);
            g.Restore(estado);

            float media = (joy ? 62 : 196) * s;                      // medio ancho del mando
            float xIzq = cx - media - 16 * u, xDer = cx + media + 16 * u;   // los bordes de dentro de las columnas
            float arriba = r.Y, abajo = r.Bottom;
            // la letra: la normal, y mas pequeña solo si una columna no cabe
            float esc = 1f;
            Font fN = null, fT = null;
            try
            {
                for (; ; )
                {
                    if (fN != null) { fN.Dispose(); fT.Dispose(); }
                    float px = (solo ? 24f : 16f) * u * esc;
                    fN = PrismaUi.TitleFont(px); fT = PrismaUi.BodyFont(px);
                    float k2 = solo ? 1.5f * esc : esc;
                    bool cabe = true;
                    float anchoAba = 0;
                    foreach (Chip c in aba) { Medidas(g, c, fN, fT, u, k2); anchoAba = Math.Max(anchoAba, c.Ancho); }
                    // las columnas llegan hasta abajo si las de abajo no se meten en ellas
                    abajo = r.Bottom - (aba.Count > 0 && !hueco && anchoAba > media + 8 * u ? hAba : 0);
                    foreach (List<Chip> col in new[] { izq, der })
                    {
                        float alto = -3 * u;
                        foreach (Chip c in col) { Medidas(g, c, fN, fT, u, k2); alto += c.Alto + 3 * u; if (c.Ancho > (col == izq ? xIzq - r.X : r.Right - xDer)) cabe = false; }
                        if (alto > abajo - arriba + 1) cabe = false;
                    }
                    foreach (Chip c in arr) { Medidas(g, c, fN, fT, u, k2); if (c.Ancho > 2 * media - 8 * u && !joy) cabe = false; }
                    if (aba.Count > 0 && anchoAba > r.Width / aba.Count - 8 * u) cabe = false;
                    if (cabe || esc <= 0.72f) break;
                    esc -= 0.03f;
                }
                float kk = solo ? 1.5f * esc : esc;
                foreach (Chip c in arr) c.R = new RectangleF(cx - c.Ancho / 2, r.Y, c.Ancho, c.Alto);
                // columnas
                foreach (List<Chip> col in new[] { izq, der })
                {
                    foreach (Chip c in col) c.Cy = en(c.P.Por).Y;
                    col.Sort(delegate (Chip a, Chip b) { return a.Cy.CompareTo(b.Cy); });
                    Reparte(col, arriba, abajo, 3 * u);
                    bool esIzq = col == izq;
                    foreach (Chip c in col)
                    {
                        float ancho = Math.Min(c.Ancho, esIzq ? xIzq - r.X : r.Right - xDer);
                        c.R = new RectangleF(esIzq ? xIzq - ancho : xDer, c.Cy - c.Alto / 2, ancho, c.Alto);
                        PointF a = en(c.P.A), por = en(c.P.Por);
                        PointF sale = new PointF(esIzq ? c.R.Right : c.R.X, c.Cy);
                        // recto todo lo posible y el quiebro junto al boton
                        float dy = Math.Abs(c.Cy - por.Y), codo = esIzq ? Math.Max(sale.X + 6 * u, por.X - dy - 10 * u) : Math.Min(sale.X - 6 * u, por.X + dy + 10 * u);
                        if (c.P.A != c.P.Por && (c.E.Boton == PadBtn.View || (c.E.Boton == PadBtn.Start && f != Forma.Sony && f != Forma.DualShock)))
                            codo = esIzq ? sale.X + 6 * u : sale.X - 6 * u;   // (en diagonal desde ya: por encima del stick y de las caras)
                        // (sin pasar por debajo de la de arriba)
                        foreach (Chip t in arr) if (c.Cy < t.R.Bottom + 3 * u) codo = esIzq ? Math.Min(codo, t.R.X - 5 * u) : Math.Max(codo, t.R.Right + 5 * u);
                        Flecha(g, new List<PointF> { sale, new PointF(codo, c.Cy), por, a }, u, solo);
                    }
                }
                // arriba (centrada)
                foreach (Chip c in arr)
                {
                    PointF a = en(c.P.A);
                    Flecha(g, new List<PointF> { new PointF(a.X, c.R.Bottom), a }, u, solo);
                }
                // abajo (una centrada; dos, a cada lado del centro)
                aba.Sort(delegate (Chip a, Chip b) { return a.P.A.X.CompareTo(b.P.A.X); });
                for (int i = 0; i < aba.Count; i++)
                {
                    Chip c = aba[i];
                    float x = aba.Count == 1 ? cx - c.Ancho / 2 : i == 0 ? cx - 6 * u - c.Ancho : cx + 6 * u;
                    c.R = new RectangleF(x, r.Bottom - c.Alto, c.Ancho, c.Alto);
                    PointF a = en(c.P.A), por = en(c.P.Por);
                    if (solo) { a = en(new PointF(c.P.A.X - 7, c.P.A.Y + 3)); por = a; }   // (la unica: derecha, desde el borde del micro)
                    Flecha(g, new List<PointF> { new PointF(por.X, c.R.Y), por, a }, u, solo);
                }
                foreach (List<Chip> col in new[] { izq, der, arr, aba })
                    foreach (Chip c in col) PintaChip(g, c, fN, fT, u, kk, solo);
            }
            finally { if (fN != null) { fN.Dispose(); fT.Dispose(); } }
        }
    }

    partial class TrayApp
    {
        static int manDibVista;       // 0 jugando, 1 en este menu, 2 modo PC
        // (1.3.13; "añade tambien de otros mandos") 0 = el mando elegido de la lista; 1.. = el dibujo de ese tipo, de ejemplo
        static int manDibTipo;
        static readonly PadKind[] ManDibTipos = { PadKind.DualSense, PadKind.DualShock4, PadKind.Xbox, PadKind.SwitchPro, PadKind.Switch2Pro, PadKind.JoyConL, PadKind.JoyConR };
        static readonly string[] ManDibTiposNombre = { "DualSense (PS5)", "DualShock 4 (PS4)", "Xbox", "Switch Pro", "Switch 2 Pro", "Joy-Con L", "Joy-Con R" };
        static void ManDibOtro() { manDibTipo = (manDibTipo + 1) % (ManDibTipos.Length + 1); }
        static string ManDibEjemploNombre() { return manDibTipo == 0 ? Tx.T("Otros mandos", "Other controllers") : Tx.T("Dibujo: ", "Drawing: ") + ManDibTiposNombre[manDibTipo - 1]; }
        static MandoVisto ManDibEjemplo()
        {
            if (manDibTipo <= 0) return null;
            return new MandoVisto { Id = "ejemplo", Nombre = ManDibTiposNombre[manDibTipo - 1], Tipo = ManDibTipos[manDibTipo - 1] };
        }
        static bool manDibVistas;     // el dibujo de ahora deja elegirla

        // Para repintar la pantalla cuando cambia algo de lo que dice el dibujo (Ps5MandosRefresca)
        static string ManDibFirma()
        {
            return "|dib" + (PadOptions.PcMode ? "1" : "0") + (BotonesCe.Prisma ? "1" : "0") + PadOptions.GuideApp + "|" + manDibTipo;
        }

        // ◄► con el foco en la lista (Ps5MandosOrden): false = ese mando no tiene vistas que cambiar
        static bool ManDibCambia(int d)
        {
            if (!manDibVistas) return false;
            manDibVista = (manDibVista + d + 3) % 3;
            return true;
        }

        static MandoDibujoDatos ManDibDatos(MandoVisto m)
        {
            MandoDibujoDatos d = new MandoDibujoDatos();
            d.Tipo = m.Tipo;
            d.LeeApp = MandosRoles.Admite(MandosRoles.App, m.Id);
            d.Prisma = BotonesCe.Prisma;
            d.ModoPc = PadOptions.PcMode; d.GuiaPc = PadOptions.GuideApp;
            d.Tramado = File.Exists(Paths.EdgeAaShaderStrong);
            d.Atajos = Config.AtajosMando;
            if (m.Id == "ejemplo") d.LeeApp = true;   // (un ejemplo: sus botones normales)
            return d;
        }

        static Bitmap manDibImagen;   // la tarjeta ya pintada (a 4K son ~50 ms y el menu se repinta a cada pulsacion)
        static string manDibClave;

        // La tarjeta del dibujo (Ps5DibujaMandos): arriba las vistas (o de que va) y debajo el mando con sus flechas. Solo se vuelve
        // a pintar si cambia lo que dice o su tamaño
        static void ManDibTarjeta(Graphics g, RectangleF r, float u, MandoVisto m, bool enLista)
        {
            MandoExplica e = MandoDibujo.Que(ManDibDatos(m), manDibVista);
            manDibVistas = e.Vistas;
            StringBuilder clave = new StringBuilder();
            clave.Append(r).Append('|').Append(u).Append('|').Append(m.Tipo).Append(manDibVista).Append(enLista).Append(e.Vistas).Append(Tx.Ingles)
                 .Append('|').Append(e.Titulo).Append('|').Append(e.Nota);
            foreach (MandoEtiqueta x in e.Etiquetas) clave.Append('|').Append(x.Boton).Append(x.Nombre).Append(x.Texto);
            int x0 = (int)Math.Floor(r.X) - 2, y0 = (int)Math.Floor(r.Y) - 2;
            if (manDibImagen == null || manDibClave != clave.ToString())
            {
                if (manDibImagen != null) manDibImagen.Dispose();
                manDibImagen = new Bitmap((int)Math.Ceiling(r.Width) + 5, (int)Math.Ceiling(r.Height) + 5, PixelFormat.Format32bppPArgb);
                using (Graphics f = Graphics.FromImage(manDibImagen))
                {
                    f.SmoothingMode = g.SmoothingMode; f.TextRenderingHint = g.TextRenderingHint; f.PixelOffsetMode = g.PixelOffsetMode;
                    f.TranslateTransform(-x0, -y0);
                    ManDibPinta(f, r, u, m.Tipo, e, enLista);
                }
                manDibClave = clave.ToString();
            }
            GraphicsState antes = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;   // (punto por punto: sin reescalar)
            g.DrawImage(manDibImagen, new Rectangle(x0, y0, manDibImagen.Width, manDibImagen.Height), 0, 0, manDibImagen.Width, manDibImagen.Height, GraphicsUnit.Pixel);
            g.Restore(antes);
        }

        static void ManDibPinta(Graphics g, RectangleF r, float u, PadKind tipo, MandoExplica e, bool enLista)
        {
            MenuEstilo.Caja(g, r, 16 * u, Color.FromArgb(70, 4, 7, 13), MenuEstilo.Blanco(26), u);
            float x = r.X + 12 * u, y = r.Y + 8 * u, h = 30 * u;
            if (e.Vistas)
            {
                string[] t = { Tx.T("Jugando", "Playing"), Tx.T("En este menú", "In this menu"), Tx.T("Modo PC", "PC mode") };
                using (Font fN = PrismaUi.BodyFont(15 * u), fS = PrismaUi.TitleFont(15 * u))
                {
                    if (enLista) { MenuEstilo.Punta(g, x + 5 * u, y + h / 2, 5 * u, 0, MenuEstilo.Acento, 2.2f * u); x += 18 * u; }
                    for (int i = 0; i < t.Length; i++)
                    {
                        RectangleF p = new RectangleF(x, y, MenuEstilo.Mide(g, t[i], fS) + 26 * u, h);
                        bool es = i == manDibVista;
                        if (es) MenuEstilo.Relleno(g, p, h / 2, MenuEstilo.Acento);
                        else MenuEstilo.Caja(g, p, h / 2, MenuEstilo.Blanco(14), MenuEstilo.Blanco(46), u);
                        MenuEstilo.Escribe(g, t[i], es ? fS : fN, es ? MenuEstilo.Tinta : MenuEstilo.Texto, new RectangleF(p.X - 4 * u, p.Y, p.Width + 8 * u, p.Height - 1 * u), StringAlignment.Center);
                        x = p.Right + 6 * u;
                    }
                    if (enLista) { MenuEstilo.Punta(g, x + 7 * u, y + h / 2, 5 * u, 1, MenuEstilo.Acento, 2.2f * u); x += 18 * u; }
                }
                MenuEstilo.EscribeAjustado(g, e.Nota, false, 15, 11.5f, MenuEstilo.Suave, new RectangleF(x + 6 * u, y, r.Right - 12 * u - x - 6 * u, h), StringAlignment.Far, u);
            }
            else MenuEstilo.EscribeAjustado(g, e.Titulo, true, 18, 13, MenuEstilo.Ambar, new RectangleF(x, y, r.Width - 24 * u, h), StringAlignment.Center, u);
            MandoDibujo.Dibuja(g, new RectangleF(r.X + 12 * u, y + h + 6 * u, r.Width - 24 * u, r.Bottom - 8 * u - (y + h + 6 * u)), u, tipo, e);
        }
    }
}
