// PruebaSeguimientoJuego.cs - 26-11-2026 (1.3.11, agente B). C# 5
//   ConsoleEnhancer.exe --datos=<carpeta de pruebas> --test-seguimiento=<informe>
// Sin consola ni capturadora: imagenes inventadas (un fondo que se mueve con un HUD fijo por juego), reloj falso y la app sin arrancar.
// Se niega a correr sobre los datos de verdad. Devuelve los fallos.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace ConsoleEnhancer
{
    static class PruebaSeguimientoJuego
    {
        static StringBuilder sb;
        static int fallos;
        internal static void Mira(StringBuilder s, ref int f, bool ok, string que) { if (!ok) f++; s.Append(ok ? "  OK    " : "  FALLO ").Append(que).Append("\r\n"); }
        static void Mira(bool ok, string que) { Mira(sb, ref fallos, ok, que); }

        internal static bool DatosDeVerdad()
        {
            string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConsoleEnhancer");
            return Path.GetFullPath(Paths.Datos).StartsWith(real, StringComparison.OrdinalIgnoreCase);
        }

        // Una imagen de un juego: fondo que cambia con "paso" y un HUD propio (cajas con borde en sitios fijos). juego 0 = sin HUD
        static Bitmap Imagen(int juego, int paso)
        {
            Bitmap b = new Bitmap(640, 360, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                Random r = new Random(1000 * paso + juego);
                g.Clear(Color.FromArgb(40, 60, 50));
                for (int i = 0; i < 90; i++)
                    using (SolidBrush br = new SolidBrush(Color.FromArgb(30 + r.Next(180), 30 + r.Next(180), 30 + r.Next(180))))
                        g.FillRectangle(br, r.Next(-40, 620), r.Next(-40, 340), 30 + r.Next(110), 20 + r.Next(80));
                // el HUD: cajas oscuras con rayas claras, quietas
                Rectangle[] hud = juego == 1 ? new[] { new Rectangle(16, 12, 150, 40), new Rectangle(500, 290, 120, 60) }
                                : juego == 2 ? new[] { new Rectangle(240, 8, 170, 32), new Rectangle(12, 250, 110, 100) }
                                : juego == 3 ? new[] { new Rectangle(430, 20, 190, 50), new Rectangle(220, 300, 200, 45) } : new Rectangle[0];
                foreach (Rectangle h in hud)
                {
                    g.FillRectangle(Brushes.Black, h);
                    for (int x = h.X + 6; x < h.Right - 8; x += 14) g.FillRectangle(Brushes.White, x, h.Y + 6, 6, h.Height - 12);
                }
            }
            return b;
        }

        static readonly DateTime T0 = new DateTime(2026, 11, 26, 10, 0, 0);

        // Llena la ventana (4 cuadros) con 'juego' acabando en el instante t y hace la comprobacion
        static DecisionJuego Paso(SeguimientoJuego s, BibliotecaEscenas bib, int juego, double t, ref int paso, string portada = null)
        {
            for (int i = 3; i >= 0; i--)
                using (Bitmap b = Imagen(juego, ++paso)) s.Cuadro(FirmaEscena.Mide(b, T0.AddSeconds(t - i * 0.3)));
            return s.Comprueba(T0.AddSeconds(t), bib, new[] { "Ocarina of Time", "FC 26", "Otro" }, portada);
        }

        static FirmaEscena Firma(int juego, int semilla)
        {
            List<FirmaEscena.Cuadro> l = new List<FirmaEscena.Cuadro>();
            for (int i = 0; i < 3; i++) using (Bitmap b = Imagen(juego, semilla + i)) l.Add(FirmaEscena.Mide(b, T0.AddSeconds(i)));
            return FirmaEscena.De(l);
        }

        static void CorteDeConsola()
        {
            string antes = Consolas.Elegida;
            string carpeta = Consolas.CarpetaDePrueba(null);
            string dir = Path.Combine(Paths.Datos, "prueba_corte_" + Guid.NewGuid().ToString("N"));
            DateTime t = new DateTime(2026, 11, 27, 21, 3, 0), ahora = t;
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "console.txt"), "ps5");
                Consolas.CarpetaDePrueba(dir);
                Consolas.Reloj = delegate { return ahora; };
                // sin corte: dos horas de la Switch seguidas no bastan (como siempre)
                Consolas.Reiniciar("auto");
                Consolas.VistoMenuPropio(Consolas.Ps5, "21:03");
                ahora = t.AddSeconds(30); Consolas.VistoRelojSwitch("21:03");
                ahora = t.AddSeconds(30.6); Consolas.VistoRelojSwitch("21:03");
                Mira(Consolas.Actual == Consolas.Ps5, "sin corte, 2 lecturas en 0,6 s: sigue la PS5");
                // con corte
                ahora = t; Consolas.Reiniciar("auto");
                for (int i = 0; i < 4; i++) { ahora = t.AddSeconds(5 * i); Consolas.VistoMenuPropio(Consolas.Ps5, "21:03"); }
                ahora = t.AddSeconds(23); Consolas.SinSenal();
                ahora = t.AddSeconds(27);
                Mira(Consolas.ApuntaAOtra() == null, "solo el corte: nada apunta a otra");
                Consolas.VistoRelojSwitch("21:03");
                ahora = t.AddSeconds(27.2);
                Mira(Consolas.Actual == Consolas.Ps5 && Consolas.ApuntaAOtra() == Consolas.Switch2, "tras el corte, 1 lectura de la Switch: ya apunta a ella (la PS5 no actua)");
                ahora = t.AddSeconds(27.6); Consolas.VistoRelojSwitch("21:03");
                Mira(Consolas.Actual == Consolas.Switch2, "a la segunda (0,6 s): Switch 2");
                // un texto suelto tras un corte (un video que nombra otra consola) no tiene atajo
                ahora = t; File.WriteAllText(Path.Combine(dir, "console.txt"), "ps5"); Consolas.Reiniciar("auto");
                Consolas.SinSenal();
                ahora = t.AddSeconds(3); Consolas.VistoTexto("Nintendo Switch 2");
                ahora = t.AddSeconds(4); Consolas.VistoTexto("Nintendo Switch 2");
                Mira(Consolas.Actual == Consolas.Ps5, "tras el corte, 2 textos \"Nintendo Switch 2\" en 1 s: sigue la PS5 (como antes)");
                // la misma consola vuelve tras el corte (un cambio de modo de video): se acaba la duda
                ahora = t; Consolas.Reiniciar("auto"); File.WriteAllText(Path.Combine(dir, "console.txt"), "ps5"); Consolas.Reiniciar("auto");
                Consolas.SinSenal();
                ahora = t.AddSeconds(3); Consolas.VistoMenuPropio(Consolas.Ps5, "21:03");
                Mira(!Consolas.TrasCorte, "tras el corte se ve su menu: sin duda");
                ahora = t.AddSeconds(4); Consolas.VistoRelojSwitch("21:03");
                ahora = t.AddSeconds(4.6); Consolas.VistoRelojSwitch("21:03");
                Mira(Consolas.Actual == Consolas.Ps5, "y entonces 2 lecturas sueltas de otra no la cambian");
            }
            finally
            {
                Consolas.Reloj = null;
                Consolas.CarpetaDePrueba(carpeta);
                Consolas.Reiniciar(antes);
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        public static int Run(string informe)
        {
            sb = new StringBuilder("PruebaSeguimientoJuego (" + DateTime.Now.ToString("s") + ")\r\n");
            fallos = 0;
            if (DatosDeVerdad()) { sb.Append("NO se ejecuta sobre los datos de verdad: usa --datos=<carpeta de pruebas>\r\n"); File.WriteAllText(informe, sb.ToString()); return -1; }
            string dir = Path.Combine(Paths.Datos, "prueba_seguimiento_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                sb.Append("-- firma del HUD --\r\n");
                FirmaEscena a1 = Firma(1, 10), a2 = Firma(1, 500), b1 = Firma(2, 20), sin = Firma(0, 30);
                Mira(a1.Hud != null && b1.Hud != null, "con fondo en movimiento hay HUD medible (" + a1.HudN + " / " + b1.HudN + " bordes)");
                Mira(FirmaEscena.Hudes(a1, a2) >= 0.8, "mismo juego, otra escena: " + FirmaEscena.Hudes(a1, a2).ToString("0.00"));
                Mira(FirmaEscena.Hudes(a1, b1) < 0.45, "otro juego: " + FirmaEscena.Hudes(a1, b1).ToString("0.00"));
                List<FirmaEscena.Cuadro> quieta = new List<FirmaEscena.Cuadro>();
                for (int i = 0; i < 3; i++) using (Bitmap b = Imagen(1, 7)) quieta.Add(FirmaEscena.Mide(b, T0.AddSeconds(i)));
                Mira(FirmaEscena.De(quieta).Hud == null, "imagen quieta: sin HUD (no cuenta)");
                Mira(sin.Hud == null || sin.HudN < a1.HudN / 2, "juego sin HUD: " + (sin.Hud == null ? "sin HUD" : sin.HudN + " bordes"));
                FirmaEscena vuelta = FirmaEscena.Parse(a1.Texto);
                Mira(vuelta != null && vuelta.HudN == a1.HudN && FirmaEscena.Hudes(a1, vuelta) > 0.999, "texto de la firma ida y vuelta");
                Mira(FirmaEscena.Parse("basura") == null && FirmaEscena.Parse("") == null, "basura: sin firma");

                sb.Append("-- biblioteca --\r\n");
                string f = Path.Combine(dir, "game_scenes.txt");
                BibliotecaEscenas bib = new BibliotecaEscenas(f);
                for (int i = 0; i < BibliotecaEscenas.MaxPorJuego + 5; i++) bib.Aprende("Ocarina of Time", Firma(1, 100 + 10 * i));
                for (int i = 0; i < 4; i++) bib.Aprende("FC 26", Firma(2, 900 + 10 * i));
                bib.Aprende("Sin HUD", sin.Hud == null ? sin : null);
                Mira(bib.Cuantas("Ocarina of Time") == BibliotecaEscenas.MaxPorJuego && bib.Cuantas("Sin HUD") == 0, "tope por juego; sin HUD no se guarda");
                bib.Guarda();
                BibliotecaEscenas bib2 = new BibliotecaEscenas(f);
                Mira(bib2.Cuantas("Ocarina of Time") == BibliotecaEscenas.MaxPorJuego && bib2.Cuantas("FC 26") == 4, "se guarda y se vuelve a leer");

                sb.Append("-- invalidaciones: CurrentDetectedGame / ActiveGameConfidence --\r\n");
                SeguimientoJuego s = new SeguimientoJuego();
                s.Fijar("Ocarina of Time", 1, T0);
                Mira(s.CurrentDetectedGame == "Ocarina of Time" && s.ActiveGameConfidence == 1 && s.Estado == EstadoJuego.Fijado, "confirmado por el menu");
                foreach (MotivoInvalida m in new[] { MotivoInvalida.MenuConsola, MotivoInvalida.SinSenal, MotivoInvalida.Negro, MotivoInvalida.CambioSenal })
                {
                    s.Fijar("Ocarina of Time", 1, T0); s.Invalida(m);
                    Mira(s.CurrentDetectedGame == null && s.ActiveGameConfidence == 0 && s.Pista == "Ocarina of Time" && s.Estado == EstadoJuego.SinConfirmar, m + ": null / 0 (el perfil puesto se recuerda)");
                }
                s.Fijar("Ocarina of Time", 1, T0); s.Invalida(MotivoInvalida.Consola);
                Mira(s.CurrentDetectedGame == null && s.ActiveGameConfidence == 0 && s.Pista == null && s.Estado == EstadoJuego.Nada, "otra consola: ni la pista");

                sb.Append("-- Ocarina of Time -> FC 26 sin pasar por un menu que se vea --\r\n");
                int paso = 2000;
                s = new SeguimientoJuego(); s.Fijar("Ocarina of Time", 1, T0);
                DecisionJuego d = null;
                int soltado = -1, cambiado = -1;
                for (int i = 1; i <= 20; i++)
                {
                    d = Paso(s, bib, 2, 200 + i * 1.5, ref paso);   // (pasados los 120 s de aprendizaje libre)
                    if (d.Accion == AccionJuego.Soltar && soltado < 0) { soltado = i; Mira(s.CurrentDetectedGame == null && s.ActiveGameConfidence == 0 && s.Estado == EstadoJuego.Dudoso, "al soltar: null / 0, dudoso"); }
                    if (d.Accion == AccionJuego.Cambiar) { cambiado = i; break; }
                }
                Mira(soltado == SeguimientoJuego.FallosParaSoltar, "se suelta a la comprobacion " + soltado + " (3 seguidas por debajo)");
                Mira(cambiado > 0 && d.Juego == "FC 26" && cambiado <= 6, "y se pasa a FC 26 a la comprobacion " + cambiado);
                Mira(s.CurrentDetectedGame == "FC 26" && s.ActiveGameConfidence > 0.6, "queda FC 26 (" + s.ActiveGameConfidence.ToString("0.00") + ")");
                int cambios = 0;
                for (int i = 1; i <= 6; i++) { d = Paso(s, bib, 1, 200 + cambiado * 1.5 + i * 1.5, ref paso); if (d.Accion == AccionJuego.Cambiar) cambios++; }
                Mira(cambios == 0, "no vuelve a cambiar antes de " + SeguimientoJuego.MinEntreCambiosS + " s (sin parpadeo)");

                sb.Append("-- sin parpadeo --\r\n");
                s = new SeguimientoJuego(); s.Fijar("Ocarina of Time", 1, T0);
                cambios = 0; int sueltas = 0;
                for (int i = 1; i <= 30; i++) { d = Paso(s, bib, i % 3 == 0 ? 1 : 2, 200 + i * 1.5, ref paso); if (d.Accion == AccionJuego.Cambiar) cambios++; if (d.Accion == AccionJuego.Soltar) sueltas++; }
                Mira(cambios == 0 && sueltas == 0, "2 malas y 1 buena alternadas: ni se suelta ni se cambia");
                s = new SeguimientoJuego(); s.Fijar("Ocarina of Time", 1, T0);
                cambios = 0; sueltas = 0;
                for (int i = 1; i <= 30; i++) { d = Paso(s, bib, 0, 200 + i * 1.5, ref paso); if (d.Accion != AccionJuego.Nada) cambios++; }
                Mira(cambios == 0 && s.CurrentDetectedGame == "Ocarina of Time", "escenas sin HUD (cinematicas): no cuentan, sigue el juego");
                s = new SeguimientoJuego(); s.Fijar("Ocarina of Time", 1, T0);
                for (int i = 1; i <= 8; i++) d = Paso(s, bib, 3, 200 + i * 1.5, ref paso);
                Mira(s.Estado == EstadoJuego.Dudoso && s.Pista == "Ocarina of Time", "un HUD que no es de nadie: dudoso, sin elegir otro (el perfil no se toca)");
                DecisionJuego r1 = Paso(s, bib, 1, 220, ref paso), r2 = Paso(s, bib, 1, 221.6, ref paso);
                Mira(r1.Accion == AccionJuego.Nada && r2.Accion == AccionJuego.Refijar && s.CurrentDetectedGame == "Ocarina of Time", "vuelve su HUD 2 veces: se confirma otra vez");
                Mira(!s.Toca(T0.AddSeconds(222.0)) && s.Toca(T0.AddSeconds(223.2)), "una comprobacion cada 1,5 s");

                sb.Append("-- portada y juego sin escenas --\r\n");
                s = new SeguimientoJuego(); s.Fijar("Ocarina of Time", 1, T0);
                r1 = Paso(s, bib, 0, 200, ref paso, "FC 26"); r2 = Paso(s, bib, 0, 201.6, ref paso, "FC 26");
                Mira(r1.Accion == AccionJuego.Nada && r2.Accion == AccionJuego.Cambiar && r2.Juego == "FC 26", "la portada de otro juego 2 veces: se cambia");
                s = new SeguimientoJuego(); s.Fijar("Nuevo sin escenas", 1, T0); s.Invalida(MotivoInvalida.Negro);
                DecisionJuego u = null;
                for (int i = 1; i <= 3; i++) u = Paso(s, bib, 0, 200 + i * 1.5, ref paso);
                Mira(u.Accion == AccionJuego.Refijar && s.CurrentDetectedGame == "Nuevo sin escenas" && s.ActiveGameConfidence == 0.5, "tras un negro, sin con que desmentirlo: vuelve con poca confianza");
                s = new SeguimientoJuego(); s.Fijar("Nueva", 1, T0);
                BibliotecaEscenas bn = new BibliotecaEscenas(null);
                for (int i = 1; i <= 20; i++) Paso(s, bn, 1, i * 6.5, ref paso);
                Mira(bn.Cuantas("Nueva") >= 1 && bn.Cuantas("Nueva") <= BibliotecaEscenas.MaxPorJuego, "recien confirmado se aprenden sus escenas (" + bn.Cuantas("Nueva") + ")");
                BibliotecaEscenas bn2 = new BibliotecaEscenas(null);
                s = new SeguimientoJuego(); s.Fijar("Provisional", 0.5, T0);
                for (int i = 1; i <= 10; i++) Paso(s, bn2, 1, i * 6.5, ref paso);
                Mira(bn2.Cuantas("Provisional") == 0, "con poca confianza (provisional) no se aprende");

                // 1.3.13 (DETECCION): 27-11 21:19, de vuelta del HOME sin leer la casilla: el juego es una suposicion
                sb.Append("-- 1.3.13: juego supuesto (vuelta sin leer cual) --\r\n");
                s = new SeguimientoJuego(); s.Supone("Ocarina of Time", T0);
                Mira(s.PorVerificar && s.CurrentDetectedGame == null && s.Pista == "Ocarina of Time", "supuesto: ningun juego detectado, el perfil recordado");
                soltado = -1; cambiado = -1;
                for (int i = 1; i <= 20 && cambiado < 0; i++)
                {
                    d = Paso(s, bib, 2, 200 + i * 1.5, ref paso);
                    if (d.Accion == AccionJuego.Soltar && soltado < 0) soltado = i;
                    if (d.Accion == AccionJuego.Cambiar) cambiado = i;
                }
                Mira(cambiado > 0 && cambiado <= 6 && d.Juego == "FC 26" && !s.PorVerificar, "se ve otro: se pasa a FC 26 a la comprobacion " + cambiado);
                s = new SeguimientoJuego(); s.Supone("Ocarina of Time", T0);
                soltado = -1;
                for (int i = 1; i <= 8; i++) { d = Paso(s, bib, 3, 200 + i * 1.5, ref paso); if (d.Accion == AccionJuego.Soltar && soltado < 0) soltado = i; }
                Mira(soltado == SeguimientoJuego.FallosParaSoltar && s.Estado == EstadoJuego.Dudoso, "un HUD que no es de nadie: se suelta a la comprobacion " + soltado);
                s = new SeguimientoJuego(); s.Supone("Ocarina of Time", T0);
                r1 = Paso(s, bib, 1, 220, ref paso); r2 = Paso(s, bib, 1, 221.6, ref paso);
                Mira(r2.Accion == AccionJuego.Refijar && !s.PorVerificar && s.CurrentDetectedGame == "Ocarina of Time", "se ve su HUD 2 veces: confirmado");
                s = new SeguimientoJuego(); s.Supone("Ocarina of Time", T0);
                for (int i = 1; i <= 8; i++) Paso(s, bib, 0, 200 + i * 1.5, ref paso);
                Mira(s.PorVerificar && s.CurrentDetectedGame == null, "con escenas suyas, imagenes sin HUD no lo confirman");
                s = new SeguimientoJuego(); s.Supone("Nuevo sin escenas", T0);
                for (int i = 1; i <= 3; i++) u = Paso(s, bib, 0, 200 + i * 1.5, ref paso);
                Mira(u.Accion == AccionJuego.Refijar && !s.PorVerificar, "sin escenas suyas: vuelve a valer con poca confianza");
                s = new SeguimientoJuego(); s.Supone("Supuesto sin escenas", T0);
                BibliotecaEscenas bn4 = new BibliotecaEscenas(null);
                for (int i = 1; i <= 3; i++) Paso(s, bn4, 0, 200 + i * 1.5, ref paso);
                for (int i = 1; i <= 10; i++) Paso(s, bn4, 1, 210 + i * 6.5, ref paso);
                Mira(bn4.Cuantas("Supuesto sin escenas") == 0, "y aceptado por no tener escenas, tampoco aprende las de lo que se vea");
                BibliotecaEscenas bn3 = new BibliotecaEscenas(null);
                s = new SeguimientoJuego(); s.Supone("Supuesto", T0);
                Paso(s, bn3, 1, 3, ref paso);
                Mira(bn3.Cuantas("Supuesto") == 0, "de un supuesto sin confirmar no se aprende nada");

                // 1.3.13 (DETECCION): 27-11 21:03, PS5 -> Switch 2 con 4 s de No Signal
                sb.Append("-- 1.3.13: cambio de consola tras un corte de señal --\r\n");
                CorteDeConsola();

                Mira(JuegoConsola.EsAppSistema("PS5: PlayStation Stor") && !JuegoConsola.EsAppSistema("PS5: PlayStation All-Stars") && !JuegoConsola.EsAppSistema("PS5: PlayStation"),
                     "1.3.13: \"PlayStation Stor\" (cortado) es la tienda, no un juego");

                sb.Append("-- negro, sin señal y formato --\r\n");
                VigiaSenal v = new VigiaSenal();
                Mira(v.Observa(T0, false, true) == null && v.Observa(T0.AddMilliseconds(450), false, true) == null, "negro de 450 ms: nada");
                Mira(v.Observa(T0.AddMilliseconds(600), false, true) == MotivoInvalida.Negro && v.Observa(T0.AddMilliseconds(900), false, true) == null, "negro de mas de 500 ms: una vez");
                Mira(v.Observa(T0.AddSeconds(2), false, false) == null && v.Observa(T0.AddSeconds(3), true, false) == MotivoInvalida.SinSenal && v.Observa(T0.AddSeconds(4), true, false) == null, "sin señal: una vez");
                Mira(v.Formato(3840, 2160, 60) == null && v.Formato(3840, 2160, 59.94) == null && v.Formato(3840, 2160, 120) == MotivoInvalida.CambioSenal && v.Formato(1920, 1080, 120) == MotivoInvalida.CambioSenal, "cambio de resolucion / Hz");

                sb.Append("-- en la app --\r\n");
                sb.Append(TrayApp.SeguimientoSelfTest(ref fallos));
            }
            catch (Exception ex) { Mira(false, "excepcion: " + ex); }
            finally { try { Directory.Delete(dir, true); } catch { } }
            sb.Append("\r\n").Append(fallos).Append(" fallos\r\n");
            File.WriteAllText(informe, sb.ToString(), new UTF8Encoding(false));
            return fallos;
        }
    }

    partial class TrayApp
    {
        internal static string SeguimientoSelfTest(ref int fallos)
        {
            StringBuilder sb = new StringBuilder();
            TrayApp t = new TrayApp(new Config(), true);
            // de la PS5 a otra consola: nada de la PS5 sigue
            lock (t.profileSync) t.curGame = "PS5: Bloodborne";
            t.recoJuego.Pon("Bloodborne"); t.ps5Candidato = "PS5: Otro"; t.ps5JuegoAntesMenu = "PS5: Bloodborne"; t.ps5PortadaJuego = "PS5: Otro";
            t.ps5AppSistema = "Netflix"; t.inUseGame = "Ocarina of Time"; t.homeGame = "Ocarina of Time"; t.ultimaSel = "Ocarina of Time"; t.segCambio = "X";
            t.seguimiento.Fijar("PS5: Bloodborne", 1, DateTime.Now);
            t.JuegoConsolaCambia(Consolas.Ps5);
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.recoJuego.Juego == null && t.ps5Candidato == null && t.ps5JuegoAntesMenu == null && t.ps5PortadaJuego == null && t.ps5AppSistema == null,
                "cambio de consola: reconocedor, candidato, juego de antes del menu, portada y app de la consola olvidados");
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.inUseGame == null && t.homeGame == null && t.ultimaSel == null && t.segCambio == null, "y la casilla en uso y la seleccion del HOME");
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.seguimiento.CurrentDetectedGame == null && t.seguimiento.ActiveGameConfidence == 0, "CurrentDetectedGame = null, ActiveGameConfidence = 0");

            // juego en duda: lo cambiado no se escribe en su perfil; al confirmar, se escribe; si era otro, se descarta
            GameProfile p = new GameProfile { Name = "Zelda prueba", Capture = "1920x1080", Level = 1, Passes = 1 };
            GameProfiles.Save(p);
            GameProfile cambiado = new GameProfile { Name = "Zelda prueba", Capture = "2560x1440", Level = 1, Passes = 1 };
            t.seguimiento.Fijar("Zelda prueba", 1, DateTime.Now);
            PruebaSeguimientoJuego.Mira(sb, ref fallos, !t.SegAparta(cambiado), "juego confirmado: se guarda como siempre");
            BibliotecaEscenas vacia = new BibliotecaEscenas(null);
            Poner(t.seguimiento, EstadoJuego.Dudoso);
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.JuegoDudoso("Zelda prueba") && t.SegAparta(cambiado) && GameProfiles.Find("Zelda prueba").Capture == "1920x1080", "en duda: apartado, el perfil no cambia");
            t.JuegoConfirmado("Zelda prueba");
            PruebaSeguimientoJuego.Mira(sb, ref fallos, GameProfiles.Find("Zelda prueba").Capture == "2560x1440", "confirmado: se guarda lo apartado");
            Poner(t.seguimiento, EstadoJuego.Dudoso);
            cambiado.Capture = "1280x720"; t.SegAparta(cambiado); t.JuegoConfirmado("Otro juego");
            PruebaSeguimientoJuego.Mira(sb, ref fallos, GameProfiles.Find("Zelda prueba").Capture == "2560x1440" && t.segPorGuardar == null, "era otro juego: lo apartado se descarta");
            Poner(t.seguimiento, EstadoJuego.Dudoso);
            t.seguimiento.Fijar("Zelda prueba", 1, DateTime.Now); Poner(t.seguimiento, EstadoJuego.Dudoso);
            cambiado.Capture = "1280x720"; t.SegAparta(cambiado); t.JuegoConsolaCambia(Consolas.Ps5);
            PruebaSeguimientoJuego.Mira(sb, ref fallos, GameProfiles.Find("Zelda prueba").Capture == "2560x1440" && t.segPorGuardar == null,
                "en duda y cambio de consola: lo apartado no se guarda en el");
            t.JuegoConfirmado(ConsolaPerfil.NombrePerfilConsola);
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.seguimiento.CurrentDetectedGame == null, "el perfil de la consola no es un juego detectado");
            // (1.3.13) un juego supuesto no recibe cambios hasta confirmarse
            t.JuegoSupuesto("Zelda prueba");
            t.JuegoConfirmado("Zelda prueba");
            cambiado.Capture = "3840x2160";
            PruebaSeguimientoJuego.Mira(sb, ref fallos, t.JuegoDudoso("Zelda prueba") && t.SegAparta(cambiado) && GameProfiles.Find("Zelda prueba").Capture == "2560x1440" &&
                t.JuegoParaMenu("Zelda prueba") != "Zelda prueba", "supuesto: nada se guarda en el y el menu lo dice sin confirmar");
            t.JuegoConfirmado("Zelda prueba");
            PruebaSeguimientoJuego.Mira(sb, ref fallos, !t.JuegoDudoso("Zelda prueba") && GameProfiles.Find("Zelda prueba").Capture == "3840x2160", "confirmado despues: se guarda");
            bool activo = SeguimientoConfig.Activo;
            PruebaSeguimientoJuego.Mira(sb, ref fallos, SeguimientoConfig.Parse("juego_umbral", "55") && SeguimientoConfig.Umbral == 0.55 && SeguimientoConfig.Parse("juego_seguimiento", "0") && !SeguimientoConfig.Activo && !SeguimientoConfig.Parse("otra", "1"), "claves de base.ini");
            SeguimientoConfig.Activo = activo; SeguimientoConfig.Umbral = 0.45;
            return sb.ToString();
        }

        // (prueba) pone el seguimiento en duda por su camino: 3 comprobaciones sin parecerse no hacen falta aqui
        static void Poner(SeguimientoJuego s, EstadoJuego e)
        {
            typeof(SeguimientoJuego).GetProperty("Estado").GetSetMethod(true).Invoke(s, new object[] { e });
        }
    }
}
