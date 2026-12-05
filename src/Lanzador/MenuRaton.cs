// MenuRaton.cs - el menu de ajustes con el raton (y las pistas del pie con el teclado) (05-12-2026, 2.2.28)
//
// El usuario: "Haz que se puedan tocar los ajustes de la app con teclado y raton". El teclado ya iba (Ctrl+O lo abre; flechas, Intro /
// Espacio, Esc / Retroceso, Tab, F10; MenuAjustes.cs AjustesTecla), pero el pie solo enseñaba los botones del mando: ahora, si lo ultimo
// fue el teclado o el raton, enseña las teclas. Y el raton: la ventana del menu ya no deja pasar los clics (sin WS_EX_TRANSPARENT; sigue
// sin activarse, el foco se queda en la imagen). Al pintar, cada cosa que se puede tocar apunta su sitio (AjZona):
//   pasar por encima = el foco ahi (la fila o el boton del pie); clic en un valor = ese valor; en las flechas del carrusel = el de al lado;
//   en el resto de la fila = lo de A (el siguiente valor, o la accion); en una pestaña = esa pestaña; Aplicar / Cancelar / Cerrar la app;
//   rueda = arriba / abajo; clic derecho = cerrar sin aplicar (como B). En las pantallas de Mandos / Auriculares: clic = A.
using System;
using System.Collections.Generic;
using System.Drawing;
using ConsoleEnhancer.Deteccion;

namespace ConsoleEnhancer
{
    sealed class AjZonaRaton
    {
        public RectangleF R;
        public int Tipo, I;
        public FilaAjuste F;
    }

    partial class TrayApp
    {
        const int ZonaFila = 1, ZonaCelda = 2, ZonaFlecha = 3, ZonaPest = 4, ZonaPie = 5, ZonaMan = 6;

        // (hilo de la interfaz: se rellenan al pintar y se miran al llegar el raton)
        static readonly List<AjZonaRaton> ajZonas = new List<AjZonaRaton>();
        static FilaAjuste ajZonaFila;          // la fila que se esta pintando (sus valores apuntan su sitio)
        static RectangleF ajZonaClip;          // lo que se ve de las filas (con desplazamiento, lo de fuera no se toca)
        bool ajConTeclado;                     // lo ultimo fue el teclado o el raton: el pie enseña teclas
        int ajRatonX = int.MinValue, ajRatonY = int.MinValue;

        static void AjZona(RectangleF r, int tipo, FilaAjuste f, int i)
        {
            if (!ajZonaClip.IsEmpty) r = RectangleF.Intersect(r, ajZonaClip);
            if (r.Width <= 0 || r.Height <= 0) return;
            ajZonas.Add(new AjZonaRaton { R = r, Tipo = tipo, F = f, I = i });
        }

        static void AjZonaCelda(FilaAjuste f, RectangleF r, int i) { if (f != null && f == ajZonaFila) AjZona(r, ZonaCelda, f, i); }
        static void AjZonaFlecha(FilaAjuste f, RectangleF r, int d) { if (f != null && f == ajZonaFila) AjZona(r, ZonaFlecha, f, d); }

        // La de mas arriba: las ultimas apuntadas (los valores, encima de su fila)
        static AjZonaRaton AjZonaEn(int x, int y)
        {
            for (int i = ajZonas.Count - 1; i >= 0; i--) if (ajZonas[i].R.Contains(x, y)) return ajZonas[i];
            return null;
        }

        void AjRatonPoner()
        {
            ajRatonX = ajRatonY = int.MinValue;
            VentanaAjustes.Raton = delegate(int msg, int x, int y, int rueda) { OnUi(delegate { AjRaton(msg, x, y, rueda); }); };
        }

        void AjPistasTeclado() { if (!ajConTeclado) { ajConTeclado = true; if (ajustesAbierto) AjustesPintar(-1); } }
        void AjPistasMando() { if (ajConTeclado) { ajConTeclado = false; OnUi(delegate { if (ajustesAbierto) AjustesPintar(-1); }); } }

        // (hilo de la interfaz) 0x200 mover, 0x201 clic, 0x204 clic derecho, 0x20A rueda
        void AjRaton(int msg, int x, int y, int rueda)
        {
            if (!ajustesAbierto || ajVentana == null) return;
            try
            {
                if (msg == 0x200)
                {
                    // (Windows manda "se ha movido" tambien cuando la ventana se mueve o se rehace debajo: solo si el raton se movio de verdad)
                    if (x == ajRatonX && y == ajRatonY) return;
                    bool primera = ajRatonX == int.MinValue;
                    ajRatonX = x; ajRatonY = y;
                    if (primera) return;   // (la ventana acaba de salir debajo del raton: no le quita el foco al mando)
                    ajConTeclado = true;
                    AjRatonEncima(AjZonaEn(x, y));
                    return;
                }
                ajConTeclado = true;
                if (msg == 0x20A) { AjustesOrden(rueda > 0 ? AjOrden.Arriba : AjOrden.Abajo); return; }
                if (msg == 0x204) { AjustesOrden(AjOrden.Atras); return; }
                if (msg != 0x201) return;
                AjZonaRaton z = AjZonaEn(x, y);
                if (z == null) return;
                switch (z.Tipo)
                {
                    case ZonaPest:
                        {
                            int antes = ajPagina;
                            AjPestana(z.I);
                            if (ajPagina != antes) SonidosMenu.Toca(Snd.Pestana);
                            AjustesPintar(-1);
                        }
                        return;
                    case ZonaPie:
                        // (2.2.30: «Cerrar la app» ya no esta en el pie: es una fila de la pestaña Sonido)
                        ajPie = z.I;
                        if (z.I == 0) AjustesAplicar(); else AjustesCerrar("cancelar");
                        return;
                    case ZonaMan:
                        AjustesOrden(AjOrden.Ok);
                        return;
                }
                if (!AjRatonFoco(z.F)) return;
                FilaAjuste f = z.F;
                if (z.Tipo == ZonaFlecha) { AjustesOrden(z.I < 0 ? AjOrden.Izq : AjOrden.Der); return; }
                if (z.Tipo == ZonaCelda && f.Activa && z.I >= 0 && z.I < f.Vals.Count)
                {
                    if (f.Boton) { f.Sel = z.I; AjustesOrden(AjOrden.Ok); return; }   // (una pastilla de accion: esa, y hacerla)
                    if (f.Bloqueado(z.I) || z.I == f.Sel) { AjustesPintar(-1); return; }
                    f.Sel = z.I;
                    SonidosMenu.Toca(Snd.Valor);
                    AjustesTrasCambio(f);
                    AjustesPintar(-1);
                    return;
                }
                AjustesOrden(AjOrden.Ok);   // (el resto de la fila: como A)
            }
            catch (Exception ex) { Log.Error("Menu de ajustes: raton", ex); }
        }

        // Pasar por encima: el foco en esa fila o en ese boton del pie (sin sonido: solo se ve)
        void AjRatonEncima(AjZonaRaton z)
        {
            if (z == null) return;
            if (ajPagina == PagBt && (ps5MandosOn || btAuriOn)) return;   // (Mandos / Auriculares llevan su propio foco)
            if (z.Tipo == ZonaPie)
            {
                if (ajPie != z.I) { ajPie = z.I; AjustesPintar(-1); }
                return;
            }
            if (z.F == null) return;
            int antesFoco = ajFoco, antesPie = ajPie;
            if (AjRatonFoco(z.F) && (ajFoco != antesFoco || ajPie != antesPie)) AjustesPintar(-1);
        }

        // El foco en la fila f si se puede (las de solo leer no lo cogen)
        bool AjRatonFoco(FilaAjuste f)
        {
            if (f == null) return false;
            if (ajPagina == PagBt && (ps5MandosOn || btAuriOn)) return false;
            int i = AjNavegables().IndexOf(f);
            if (i < 0) return false;
            ajPie = -1; ajFoco = i;
            return true;
        }

        // El nombre en las pistas del pie: el boton del mando o, si lo ultimo fue el teclado o el raton, su tecla
        string AjPistaBoton(PadKind k, uint boton)
        {
            if (ajConTeclado)
            {
                if (boton == PadBtn.A) return Tx.T("Intro", "Enter");
                if (boton == PadBtn.B) return "Esc";
            }
            return BotonesCe.NombreBoton(k, boton);
        }
    }
}
