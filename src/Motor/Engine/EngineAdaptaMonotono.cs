using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ConsoleEnhancer.Motor
{
    // EngineAdaptaMonotono.cs - 2.2.1 (04-12-2026, ESCALA DETERMINISTA). El usuario: "con dos pasadas de DLSS 5 da mas % de escala que con
    // una (no tiene sentido)". En su scales_engine.txt (RTX 4060 Ti) habia, para la misma combinacion: 4K VFG x2 con Enhanced RT "nr1p2 pct=50"
    // y "nr1p1 pct=40"; 1080p VFG x2 "nr1p2|rt3 pct=85" (con RT) y "nr1p2 pct=65" (sin RT). Cada fila se media por separado y en otro momento
    // (con el peor segundo: un pico la dejaba baja para siempre). Dos pasadas cuestan mas que una y con Enhanced RT mas que sin el, asi que:
    //  - al usar una fila: nunca por encima de la de la misma combinacion con menos pasadas (ni, con RT, de la de sin RT);
    //  - al acabar un calculo: lo medido manda sobre sus vecinas: las de mas pasadas (o con RT) bajan hasta ello y las de menos pasadas (o sin
    //    RT) suben hasta ello si estaban por debajo (si cabe con mas trabajo, con menos tambien cabe).
    // dlss5_monotono=0: como la 2.2.0
    unsafe partial class Engine
    {
        // (2.2.1, DLSS 5 en AMD: "|nra" al final de las filas del runtime de AMD; cuenta en la base: solo se comparan entre ellas)
        static readonly Regex AdReNr = new Regex(@"^(.*)\|nr1p([1-3])(\|rt[0-9]+)?(\|nra)?$");

        // clave -> (base sin pasadas ni RT, pasadas de la clave, con RT)
        static bool AdPartes(string k, out string b, out int pas, out bool rt)
        {
            b = ""; pas = 0; rt = false;
            Match m = AdReNr.Match(k);
            if (!m.Success) return false;
            b = m.Groups[1].Value + m.Groups[4].Value; pas = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture); rt = m.Groups[3].Success;
            return true;
        }

        static int AdPasadasFila(AdaptaFila f, int pasClave) { return f.Pasadas >= 1 ? Math.Min(f.Pasadas, pasClave) : pasClave; }

        // El % mas alto que puede usar la clave k con "pasadas" pasadas de verdad: el de sus vecinas mas ligeras (int.MaxValue = sin limite)
        int AdTechoMonotono(string k, int pasadas)
        {
            if (!s.NrMonotono || adTabla == null) return int.MaxValue;
            string b; int pk; bool rt;
            if (!AdPartes(k, out b, out pk, out rt)) return int.MaxValue;
            int techo = int.MaxValue;
            foreach (KeyValuePair<string, AdaptaFila> kv in adTabla)
            {
                if (kv.Key == k || kv.Value.Pct < 25) continue;
                string b2; int p2; bool rt2;
                if (!AdPartes(kv.Key, out b2, out p2, out rt2) || b2 != b) continue;
                int e2 = AdPasadasFila(kv.Value, p2);
                // mas ligera: menos pasadas con el mismo RT, o las mismas o menos sin RT cuando esta lleva RT
                bool ligera = (rt2 == rt && e2 < pasadas) || (rt && !rt2 && e2 <= pasadas);
                if (ligera && kv.Value.Pct < techo) techo = kv.Value.Pct;
            }
            return techo;
        }

        // Tras un calculo acabado (CalGuardaBueno): lo medido para k manda sobre sus vecinas
        void AdMonotonoTrasMedir(string k, int pct, int pasadas)
        {
            if (!s.NrMonotono || adTabla == null || pct < 25) return;
            string b; int pk; bool rt;
            if (!AdPartes(k, out b, out pk, out rt)) return;
            List<string> hecho = new List<string>();
            foreach (KeyValuePair<string, AdaptaFila> kv in adTabla)
            {
                if (kv.Key == k || kv.Value.Pct < 25) continue;
                string b2; int p2; bool rt2;
                if (!AdPartes(kv.Key, out b2, out p2, out rt2) || b2 != b) continue;
                int e2 = AdPasadasFila(kv.Value, p2);
                bool masPesada = (rt2 == rt && e2 > pasadas) || (rt2 && !rt && e2 >= pasadas);
                bool masLigera = (rt2 == rt && e2 < pasadas) || (!rt2 && rt && e2 <= pasadas);
                if (masPesada && kv.Value.Pct > pct) { hecho.Add(kv.Key + " " + kv.Value.Pct + " -> " + pct + " %"); kv.Value.Pct = pct; }
                else if (masLigera && kv.Value.Pct < pct) { hecho.Add(kv.Key + " " + kv.Value.Pct + " -> " + pct + " %"); kv.Value.Pct = pct; if (kv.Value.NoPct > 0 && kv.Value.NoPct <= pct) kv.Value.NoPct = 0; }
            }
            if (hecho.Count == 0) return;
            Log.Write("Adapta: escala coherente con lo medido (" + pasadas + " pasada(s) al " + pct + " % en " + k + "): " + string.Join("; ", hecho.ToArray()));
            AdaptaEscribir();
        }
    }
}
