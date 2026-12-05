// MenuControles.cs - 27-11-2026 (1.3.12). Las piezas del menu en pantalla: fondo, cabecera, interruptor, selector por segmentos,
// carrusel y pie (Aplicar / Cancelar y los botones del mando). Solo dibujo (los colores y las formas, MenuEstilo.cs).
// C# 5
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    partial class TrayApp
    {
        // La sombra y el panel (no cambian mientras la ventana sea la misma: VentanaAjustes.Fondo los guarda ya pintados)
        static void AjPintaFondo(Graphics g, RectangleF panel, float u)
        {
            float rad = 28 * u;
            for (int i = 10; i >= 1; i--)
                MenuEstilo.Relleno(g, RectangleF.Inflate(panel, i * 2.4f * u, i * 2.4f * u), rad + i * 2.4f * u, Color.FromArgb(11, 0, 0, 0));
            MenuEstilo.Degradado(g, panel, rad, MenuEstilo.PanelArriba, MenuEstilo.PanelAbajo);
            using (GraphicsPath pp = PrismaUi.RoundRect(panel, rad))
            {
                Region antes = g.Clip;
                g.SetClip(pp, CombineMode.Intersect);
                // la luz del prisma: cian a la izquierda, rojo a la derecha, y una linea fina arriba
                PrismaUi.Glow(g, new RectangleF(panel.X - 260 * u, panel.Y - 230 * u, 760 * u, 420 * u), MenuEstilo.Acento, 46);
                PrismaUi.Glow(g, new RectangleF(panel.Right - 420 * u, panel.Y - 220 * u, 640 * u, 330 * u), PrismaUi.Warn, 22);
                RectangleF linea = new RectangleF(panel.X, panel.Y, panel.Width, 4 * u);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(linea.X - 1, linea.Y, linea.Width + 2, linea.Height + 1), MenuEstilo.Acento, PrismaUi.Warn, 0f))
                    g.FillRectangle(lb, linea);
                g.Clip = antes;
                antes.Dispose();
                using (Pen bp = new Pen(MenuEstilo.Blanco(52), MenuEstilo.Raya(1.3f, u))) g.DrawPath(bp, pp);
            }
        }

        // El color del panel a esa altura (para los fundidos de las filas que siguen fuera de la vista)
        static Color AjColorPanel(RectangleF panel, float y)
        {
            float k = Math.Max(0f, Math.Min(1f, (y - panel.Y) / Math.Max(1f, panel.Height)));
            Color a = MenuEstilo.PanelArriba, b = MenuEstilo.PanelAbajo;
            return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        }

        // Una etiqueta de estado a la derecha de la cabecera; xr: su borde derecho (queda a la izquierda de ella)
        static void AjEstadoChip(Graphics g, ref float xr, float cy, float u, string texto, Color c, int simbolo, Font f)
        {
            float h = 36 * u, w = MenuEstilo.Mide(g, texto, f) + 58 * u;
            RectangleF r = new RectangleF(xr - w, cy - h / 2, w, h);
            MenuEstilo.Caja(g, r, h / 2, MenuEstilo.Con(c, 34), MenuEstilo.Con(c, 130), u);
            float ix = r.X + 22 * u;
            if (simbolo == 0)   // punto
                using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, ix - 5 * u, cy - 5 * u, 10 * u, 10 * u);
            else if (simbolo == 1) MenuEstilo.Marca(g, ix, cy, 6 * u, c, 2.2f * u);
            else   // rueda: gira con cada repintado
            {
                float giro = (float)(DateTime.Now.Millisecond * 0.36);
                using (Pen p = new Pen(MenuEstilo.Con(c, 60), 2.4f * u)) g.DrawEllipse(p, ix - 7 * u, cy - 7 * u, 14 * u, 14 * u);
                using (Pen p = new Pen(c, 2.4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, ix - 7 * u, cy - 7 * u, 14 * u, 14 * u, giro, 110);
            }
            MenuEstilo.Escribe(g, texto, f, MenuEstilo.Texto, new RectangleF(r.X + 38 * u, r.Y, w - 42 * u, h - 1 * u), StringAlignment.Near);
            xr = r.X - 10 * u;
        }

        // Cabecera: icono, titulo, de que es (juego / consola y el resumen) y a la derecha lo que hay sin aplicar
        static readonly Color AjRojo = Color.FromArgb(255, 255, 84, 84);

        void AjDibujaCabecera(Graphics g, RectangleF panel, float u, Font fTit, Font fSub, Font fChip)
        {
            float x0 = panel.X + 32 * u, y = panel.Y + 24 * u;
            RectangleF caja = new RectangleF(x0, y, 62 * u, 62 * u);
            MenuEstilo.Caja(g, caja, 17 * u, MenuEstilo.Blanco(14), MenuEstilo.Blanco(30), u);
            Icon ic = PrismaUi.AppIcon((int)(48 * u));
            if (ic != null) { using (Bitmap ib = ic.ToBitmap()) g.DrawImage(ib, caja.X + 8 * u, caja.Y + 8 * u, 46 * u, 46 * u); ic.Dispose(); }
            float tx = caja.Right + 18 * u;
            using (SolidBrush b = new SolidBrush(MenuEstilo.Texto)) g.DrawString(Tx.T("Ajustes", "Settings"), fTit, b, tx - 3 * u, y - 7 * u);

            int nc = AjCambios();
            bool cambiando = AjCambiando();
            string de = ajEnHome ? Tx.T("Menú principal de la consola", "Console main menu") : (JuegoParaMenu(curGame) ?? Tx.T("Consola", "Console"));
            bool resumen = nc == 0 && ajPagina == 0 && !cambiando;   // (1.3.12)
            if (resumen) de += "  ·  " + AjResumen();
            float xr = panel.Right - 32 * u, cy = y + 31 * u;   // (2.2.28: «Cerrar la app» vuelve al pie, AjDibujaPie)
            // (29-11, el usuario: "si no se alcanzan los fps objetivo ... impide salir de Ajustes hasta alcanzar la meta y muestra un aviso en rojo")
            if (ajFpsBloqueo)
            {
                // (2.2.1 r3) Enhanced FG con base 60: en NVIDIA lo que cabe es Smooth Motion (la generacion del driver, casi sin grafica)
                bool efg60 = cfg != null && !cfg.FgOff && !cfg.Mode120 && cfg.FgTypeNow == "efg" && cfg.ModoFps >= 60 && !Ce.NoNvidia;
                AjEstadoChip(g, ref xr, cy, u, efg60 ? Tx.T("No se llega a los fps objetivo · con 60 fps prueba Smooth Motion", "Target fps not reached · at 60 fps try Smooth Motion")
                                                     : Tx.T("No se llega a los fps objetivo · cambia algún ajuste", "Target fps not reached · change a setting"), AjRojo, 0, fChip);
            }
            if (cambiando) AjEstadoChip(g, ref xr, cy, u, Tx.T("preparando la imagen…", "preparing the picture…"), MenuEstilo.Ambar, 2, fChip); // (22-11, 1.2.2: abierto mientras Magpie prepara)
            if (nc > 0) AjEstadoChip(g, ref xr, cy, u, nc == 1 ? Tx.T("1 cambio sin aplicar", "1 pending change") : nc + Tx.T(" cambios sin aplicar", " pending changes"), MenuEstilo.Acento, 0, fChip);
            else if (!resumen) AjEstadoChip(g, ref xr, cy, u, Tx.T("todo como está", "nothing changed"), MenuEstilo.Suave, 1, fChip);
            MenuEstilo.Escribe(g, de, fSub, MenuEstilo.Suave, new RectangleF(tx, y + 36 * u, Math.Max(10, xr - tx), 28 * u), StringAlignment.Near);
        }

        // ---------------- los controles de una fila: pegados a la derecha de vr; devuelven donde empiezan (el nombre ocupa el resto) ----------------

        static bool AjEsSiNo(FilaAjuste f)
        {
            return !f.Carrusel && !f.Boton && f.Vals.Count == 2 && f.Vals[0] == "1" && f.Vals[1] == "0" && f.Txts.Count == 2 && !f.Bloqueado(0) && !f.Bloqueado(1);
        }

        // Lo que esta puesto ahora, cuando se ha elegido otra cosa sin aplicar: contorno a trazos
        static void AjComoEstaba(Graphics g, RectangleF r, float rad, float u)
        {
            using (GraphicsPath p = PrismaUi.RoundRect(RectangleF.Inflate(r, -1 * u, -1 * u), rad))
            using (Pen pn = new Pen(MenuEstilo.Blanco(135), MenuEstilo.Raya(1.5f, u)) { DashStyle = DashStyle.Dash }) g.DrawPath(pn, p);
        }

        // Interruptor Si / No: la pieza se queda en el lado elegido (izquierda / derecha, como la cruceta); encendido en el color del acento
        static float AjInterruptor(Graphics g, FilaAjuste f, RectangleF vr, float u, bool sel, Font fN, Font fSel)
        {
            float mitad = 100 * u, pad = 4 * u, h = 42 * u;
            RectangleF pista = new RectangleF(vr.Right - 2 * mitad - 2 * pad, vr.Y + (vr.Height - h) / 2, 2 * mitad + 2 * pad, h);
            bool si = f.Sel == 0;
            MenuEstilo.Caja(g, pista, h / 2, Color.FromArgb(sel ? 170 : 105, 4, 7, 13), sel ? MenuEstilo.Blanco(70) : MenuEstilo.Blanco(26), u);
            for (int i = 0; i < 2; i++)
            {
                RectangleF c = new RectangleF(pista.X + pad + i * mitad, pista.Y + pad, mitad, h - 2 * pad);
                AjZonaCelda(f, c, i);   // (2.2.28: el raton)
                bool es = i == f.Sel;
                if (es)
                {
                    if (sel) MenuEstilo.Relleno(g, c, c.Height / 2, si ? MenuEstilo.Acento : Color.FromArgb(255, 232, 237, 246));
                    else if (si) MenuEstilo.Caja(g, c, c.Height / 2, MenuEstilo.Con(MenuEstilo.Acento, 86), MenuEstilo.Con(MenuEstilo.Acento, 215), u);
                    else MenuEstilo.Caja(g, c, c.Height / 2, MenuEstilo.Blanco(40), MenuEstilo.Blanco(66), u);
                }
                else if (i == f.Orig && f.Orig != f.Sel) AjComoEstaba(g, c, c.Height / 2, u);
                Color tc = es ? (sel ? MenuEstilo.Tinta : MenuEstilo.Texto) : MenuEstilo.Con(MenuEstilo.Suave, sel ? 220 : 150);
                RectangleF tr = c;
                if (es)
                {
                    // la marca de encendido (una cruz de paso: apagado, una raya)
                    float tw = g.MeasureString(f.Txts[i], fSel).Width, ix = c.X + (c.Width - tw - 18 * u) / 2 + 7 * u, cy = c.Y + c.Height / 2;
                    if (si) MenuEstilo.Marca(g, ix, cy, 6 * u, tc, 2.4f * u);
                    else using (Pen p = new Pen(tc, 2.4f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, ix - 5 * u, cy, ix + 5 * u, cy);
                    tr = new RectangleF(ix + 11 * u, c.Y, tw + 6 * u, c.Height - 1 * u);
                    MenuEstilo.Escribe(g, f.Txts[i], fSel, tc, tr, StringAlignment.Near);
                }
                else MenuEstilo.Escribe(g, f.Txts[i], fN, tc, new RectangleF(c.X, c.Y, c.Width, c.Height - 1 * u), StringAlignment.Center);
            }
            return pista.X;
        }

        // Selector por segmentos: una sola pista con la pieza sobre el valor elegido
        static float AjSegmentado(Graphics g, FilaAjuste f, RectangleF vr, float u, bool sel, Font fN, Font fSel)
        {
            int n = f.Vals.Count;
            float pad = 4 * u, h = 42 * u, libre = vr.Width - 2 * pad;
            float[] ws = new float[n];
            float mayor = 0, suma = 0;
            for (int i = 0; i < n; i++)
            {
                string t = i < f.Txts.Count ? f.Txts[i] : f.Vals[i];
                ws[i] = Math.Max(94 * u, MenuEstilo.Mide(g, t, fSel) + 36 * u + (f.Bloqueado(i) ? 16 * u : 0));
                mayor = Math.Max(mayor, ws[i]); suma += ws[i];
            }
            if (mayor * n <= libre && mayor <= 158 * u) { for (int i = 0; i < n; i++) ws[i] = mayor; suma = mayor * n; }
            else if (suma > libre) { for (int i = 0; i < n; i++) ws[i] *= libre / suma; suma = libre; }
            RectangleF pista = new RectangleF(vr.Right - suma - 2 * pad, vr.Y + (vr.Height - h) / 2, suma + 2 * pad, h);
            MenuEstilo.Caja(g, pista, 13 * u, Color.FromArgb(sel ? 170 : 105, 4, 7, 13), sel ? MenuEstilo.Blanco(70) : MenuEstilo.Blanco(26), u);
            float x = pista.X + pad;
            for (int i = 0; i < n; i++)
            {
                RectangleF c = new RectangleF(x, pista.Y + pad, ws[i], h - 2 * pad);
                AjZonaCelda(f, c, i);   // (2.2.28: el raton)
                bool es = i == f.Sel, orig = i == f.Orig && f.Orig != f.Sel;
                bool bq = f.Bloqueado(i) && !es;   // (1.2.2: bloqueado, gris y con candado; el motivo, en la linea de debajo)
                if (es)
                {
                    if (sel) MenuEstilo.Relleno(g, c, 10 * u, MenuEstilo.Acento);
                    else if (f.Cambiada) MenuEstilo.Caja(g, c, 10 * u, MenuEstilo.Con(MenuEstilo.Acento, 86), MenuEstilo.Con(MenuEstilo.Acento, 215), u);
                    else MenuEstilo.Caja(g, c, 10 * u, MenuEstilo.Blanco(42), MenuEstilo.Blanco(62), u);
                }
                else if (i > 0 && i - 1 != f.Sel && !orig)
                    using (Pen p = new Pen(MenuEstilo.Blanco(30), MenuEstilo.Raya(1f, u))) g.DrawLine(p, c.X, c.Y + 8 * u, c.X, c.Bottom - 8 * u);
                if (orig) AjComoEstaba(g, c, 10 * u, u);
                if (bq) AjCandado(g, new RectangleF(c.X - 5 * u, c.Y, c.Width, c.Height), u, MenuEstilo.Con(MenuEstilo.Suave, 120));
                Color tc = es ? (sel ? MenuEstilo.Tinta : MenuEstilo.Texto) : bq ? MenuEstilo.Con(MenuEstilo.Suave, 105) : sel ? MenuEstilo.Blanco(225) : MenuEstilo.Con(MenuEstilo.Suave, 215);
                string txt = i < f.Txts.Count ? f.Txts[i] : f.Vals[i];
                RectangleF tr = bq ? new RectangleF(c.X + 16 * u, c.Y, c.Width - 16 * u, c.Height - 1 * u) : new RectangleF(c.X, c.Y, c.Width, c.Height - 1 * u);
                MenuEstilo.EscribeAjustado(g, txt, es, (es ? fSel : fN).Size / u, 13, tc, tr, StringAlignment.Center, u);
                x += ws[i];
            }
            return pista.X;
        }

        // Carrusel: el valor en el centro, una flecha a cada lado y puntos que dicen cual de cuantos
        static float AjCarrusel(Graphics g, FilaAjuste f, RectangleF vr, float u, bool sel, Font fN, Font fSel)
        {
            float w = Math.Min(vr.Width, 400 * u), h = 48 * u, lado = 40 * u;
            RectangleF r = new RectangleF(vr.Right - w, vr.Y + (vr.Height - h) / 2, w, h);
            MenuEstilo.Caja(g, r, 13 * u, Color.FromArgb(sel ? 170 : 105, 4, 7, 13), sel ? MenuEstilo.Blanco(70) : MenuEstilo.Blanco(26), u);
            for (int d = 0; d < 2; d++)
            {
                RectangleF a = new RectangleF(d == 0 ? r.X + 4 * u : r.Right - lado - 4 * u, r.Y + 4 * u, lado, h - 8 * u);
                AjZonaFlecha(f, RectangleF.Inflate(a, 3 * u, 3 * u), d == 0 ? -1 : 1);   // (2.2.28: el raton)
                MenuEstilo.Relleno(g, a, 10 * u, sel ? MenuEstilo.Acento : MenuEstilo.Blanco(20));
                MenuEstilo.Punta(g, a.X + a.Width / 2, a.Y + a.Height / 2, 7 * u, d, sel ? MenuEstilo.Tinta : MenuEstilo.Con(MenuEstilo.Suave, 200), 3 * u);
            }
            int n = f.Vals.Count;
            string val = f.Sel < f.Txts.Count ? f.Txts[f.Sel] : "";
            RectangleF tr = new RectangleF(r.X + lado + 8 * u, r.Y, w - 2 * lado - 16 * u, n > 1 ? h - 9 * u : h - 1 * u);
            MenuEstilo.EscribeAjustado(g, val, sel || f.Cambiada, (sel ? fSel : fN).Size / u, 13, f.Cambiada ? MenuEstilo.Acento : MenuEstilo.Texto, tr, StringAlignment.Center, u);
            if (n > 1)
            {
                float dw = 6 * u, gap = Math.Min(6 * u, Math.Max(2 * u, (tr.Width - n * dw) / n));
                float tot = n * dw + (n - 1) * gap + 8 * u, dx = r.X + (w - tot) / 2, dy = r.Bottom - 11 * u;
                for (int i = 0; i < n; i++)
                {
                    float ancho = i == f.Sel ? dw + 8 * u : dw;   // el elegido, alargado
                    MenuEstilo.Relleno(g, new RectangleF(dx, dy, ancho, dw), dw / 2, i == f.Sel ? MenuEstilo.Acento : MenuEstilo.Blanco(70));
                    dx += ancho + gap;
                }
            }
            return r.X;
        }

        // ---------------- el pie: Aplicar / Cancelar y los botones del mando (2.2.30: «Cerrar la app» en la pestaña Sonido) ----------------
        static readonly Color AjRojoSalir = Color.FromArgb(255, 255, 60, 85);

        void AjDibujaPie(Graphics g, RectangleF panel, float u, int nc, List<string[]> pistas, Font fBoton, Font fPista, Font fTecla)
        {
            float y = panel.Bottom - (VentanaAjustes.Pie - 24) * u;
            float aw = 290 * u, cw = 220 * u, bh = 54 * u, bgap = 22 * u;
            // (2.2.30) dos botones otra vez: «Cerrar la app» paso a la pestaña Sonido (SalirFila, MenuPestanas.cs; antes el tercero, rojo)
            float bx = panel.X + (panel.Width - (aw + cw + bgap)) / 2;
            RectangleF ra = new RectangleF(bx, y, aw, bh), rc = new RectangleF(bx + aw + bgap, y, cw, bh);
            AjZona(ra, ZonaPie, null, 0); AjZona(rc, ZonaPie, null, 1);   // (2.2.28: el raton)
            bool hay = nc > 0;
            if (ajPie >= 0) MenuEstilo.Anillo(g, ajPie == 0 ? ra : rc, 15 * u, u);
            if (hay) MenuEstilo.Degradado(g, ra, 15 * u, Color.FromArgb(255, 64, 222, 247), Color.FromArgb(255, 0, 178, 218));
            else MenuEstilo.Caja(g, ra, 15 * u, MenuEstilo.Blanco(10), MenuEstilo.Blanco(26), u);
            string ta = hay ? Tx.T("Aplicar", "Apply") + (nc > 1 ? " (" + nc + ")" : "") : Tx.T("Aplicar", "Apply");
            Color ca = hay ? MenuEstilo.Tinta : MenuEstilo.Con(MenuEstilo.Suave, ajPie == 0 ? 255 : 160);
            float tw = MenuEstilo.Mide(g, ta, fBoton), ix = ra.X + (ra.Width - tw - 34 * u) / 2;
            MenuEstilo.Marca(g, ix + 10 * u, ra.Y + bh / 2, 9 * u, ca, 3 * u);
            MenuEstilo.Escribe(g, ta, fBoton, ca, new RectangleF(ix + 31 * u, ra.Y, tw + 30 * u, bh - 2 * u), StringAlignment.Near);
            MenuEstilo.Caja(g, rc, 15 * u, MenuEstilo.Blanco(ajPie == 1 ? 46 : 20), MenuEstilo.Blanco(64), u);
            MenuEstilo.Escribe(g, Tx.T("Cancelar", "Cancel"), fBoton, MenuEstilo.Texto, new RectangleF(rc.X, rc.Y, rc.Width, bh - 2 * u), StringAlignment.Center);

            // Pistas: los botones de este mando
            float sepY = panel.Bottom - 52 * u;
            using (Pen sep = new Pen(MenuEstilo.Blanco(24), MenuEstilo.Raya(1f, u))) g.DrawLine(sep, panel.X + 32 * u, sepY, panel.Right - 32 * u, sepY);
            float kh = 28 * u, py = panel.Bottom - 40 * u;
            float[] kws = new float[pistas.Count], tws = new float[pistas.Count];
            float total = 0;
            for (int i = 0; i < pistas.Count; i++)
            {
                kws[i] = MenuEstilo.AnchoTecla(g, pistas[i][0], fTecla, u);
                tws[i] = MenuEstilo.Mide(g, pistas[i][1], fPista) + 6 * u;
                total += kws[i] + 8 * u + tws[i];
            }
            float entre = pistas.Count > 1 ? Math.Max(10 * u, Math.Min(30 * u, (panel.Width - 48 * u - total) / (pistas.Count - 1))) : 0;
            float px = panel.X + (panel.Width - total - entre * (pistas.Count - 1)) / 2;
            for (int i = 0; i < pistas.Count; i++)
            {
                MenuEstilo.Tecla(g, new RectangleF(px, py, kws[i], kh), pistas[i][0], fTecla, u);
                px += kws[i] + 8 * u;
                MenuEstilo.Escribe(g, pistas[i][1], fPista, MenuEstilo.Suave, new RectangleF(px, py - 1 * u, tws[i] + 10 * u, kh), StringAlignment.Near);
                px += tws[i] + entre;
            }
        }
    }
}
