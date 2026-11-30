using System.Globalization;
using System.Text;

namespace PointPatterns.Interaction;

/// <summary>Un tramo de r donde la función observada sale de la envolvente.</summary>
public sealed record EnvelopeExcursion(double From, double To, bool Above, bool Clustering);

/// <summary>Textos de resultados de la fase de interacción, en español.</summary>
public static class InteractionReport
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    private static string N(double v, string fmt = "G4") =>
        double.IsNaN(v) ? "—" : double.IsPositiveInfinity(v) ? "∞" : v.ToString(fmt, Es);

    private static string P(double p) => p < 1e-4 ? "< 0,0001" : N(p, "0.0000");

    public static string FunctionName(FunctionKind k) => k switch
    {
        FunctionKind.K => "K de Ripley",
        FunctionKind.L => "L de Besag",
        FunctionKind.Pcf => "g(r), correlación de pares",
        FunctionKind.G => "G, distancia al vecino más cercano",
        FunctionKind.F => "F, distancia de espacio vacío",
        FunctionKind.J => "J = (1 − G) / (1 − F)",
        _ => k.ToString(),
    };

    public static string Symbol(FunctionKind k) => k switch
    {
        FunctionKind.Pcf => "g",
        _ => k.ToString(),
    };

    public static string CorrectionName(EdgeCorrectionKind c) => c switch
    {
        EdgeCorrectionKind.Isotropic => "isotrópica de Ripley",
        EdgeCorrectionKind.Translate => "traslación",
        EdgeCorrectionKind.Border => "borde (muestra reducida)",
        EdgeCorrectionKind.ReducedSample => "borde reducido",
        EdgeCorrectionKind.KaplanMeier => "Kaplan-Meier",
        _ => "sin corrección",
    };

    /// <summary>Tramos de r donde la observada queda por encima o por debajo de la envolvente (tramos separados por ≤ 2 pasos se unen).</summary>
    public static IReadOnlyList<EnvelopeExcursion> Excursions(EnvelopeResult e, FunctionKind kind)
    {
        var list = new List<EnvelopeExcursion>();
        bool higherClusters = SummaryFunction.HigherMeansClustering(kind);
        foreach (bool above in new[] { true, false })
        {
            int start = -1, lastIn = -1;
            for (int k = 0; k <= e.R.Length; k++)
            {
                bool outside = k < e.R.Length && double.IsFinite(e.Observed[k]) && double.IsFinite(e.Lower[k]) && double.IsFinite(e.Upper[k])
                               && (above ? e.Observed[k] > e.Upper[k] : e.Observed[k] < e.Lower[k]);
                if (outside)
                {
                    if (start < 0) start = k;
                    else if (k - lastIn > 3)
                    {
                        list.Add(new EnvelopeExcursion(e.R[start], e.R[lastIn], above, above == higherClusters));
                        start = k;
                    }
                    lastIn = k;
                }
                else if (k == e.R.Length && start >= 0)
                {
                    list.Add(new EnvelopeExcursion(e.R[start], e.R[lastIn], above, above == higherClusters));
                }
            }
        }
        return list.OrderBy(x => x.From).ToList();
    }

    /// <summary>Informe completo: función, envolvente, tests y conclusión.</summary>
    public static string Describe(SummaryFunction f, EdgeCorrectionKind correction, string unit,
                                  EnvelopeResult? envelope = null, GlobalTestResult? dclf = null, GlobalTestResult? mad = null,
                                  bool lMinusR = false, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        var y = f[correction];
        string sym = Symbol(f.Kind);
        sb.AppendLine($"FUNCIÓN {FunctionName(f.Kind).ToUpper(Es)}");
        sb.AppendLine($"  Corrección de borde: {CorrectionName(correction)}");
        sb.AppendLine($"  r de 0 a {N(f.R[^1])} {unit} en {f.R.Length} valores;  n = {f.Count},  λ = {N(f.Intensity)} por {unit}²");
        if (f.Bandwidth is double h)
            sb.AppendLine($"  Kernel de Epanechnikov con semiancho h = {N(h)} {unit}");
        sb.AppendLine($"  Bajo CSR: {TheoText(f.Kind)}");
        if (f.Kind == FunctionKind.L && lMinusR)
            sb.AppendLine("  El gráfico muestra L(r) − r: por encima de 0 indica agregación y por debajo regularidad.");
        sb.AppendLine();

        // tabla corta en r representativos
        sb.AppendLine(envelope is null
            ? $"  {"r",10} {"observada",11} {"teórica",11}"
            : $"  {"r",10} {"observada",11} {"teórica",11} {"inferior",11} {"superior",11}");
        foreach (int k in SampleIndices(f.R.Length, 10))
        {
            string row = $"  {N(f.R[k]),10} {N(y[k]),11} {N(f.Theo[k]),11}";
            if (envelope is not null) row += $" {N(envelope.Lower[k]),11} {N(envelope.Upper[k]),11}";
            sb.AppendLine(row);
        }
        sb.AppendLine();

        IReadOnlyList<EnvelopeExcursion> exc = Array.Empty<EnvelopeExcursion>();
        if (envelope is not null)
        {
            var o = envelope.Options;
            string type = o.Type == EnvelopeType.Global ? "GLOBAL" : "PUNTUAL";
            sb.AppendLine($"ENVOLVENTE {type} DE {o.Simulations} SIMULACIONES DE CSR");
            sb.AppendLine($"  Simulación: {(o.FixedCount ? $"{f.Count} puntos uniformes (n fijo)" : "Poisson con la intensidad observada")}, semilla {o.Seed}");
            sb.AppendLine(o.Type == EnvelopeType.Global
                ? $"  Banda de ancho fijo alrededor de la teórica: test de nivel {N(100 * o.Alpha, "0.#")} % sobre todo el rango de r."
                : $"  Nivel {N(100 * o.Alpha, "0.#")} % en cada r por separado. Como compara muchos r a la vez, no es un test global: use la envolvente global o los tests DCLF y MAD para decidir.");
            exc = Excursions(envelope, f.Kind);
            if (exc.Count == 0)
                sb.AppendLine("  La función observada queda dentro de la envolvente en todo el rango.");
            foreach (var x in exc)
                sb.AppendLine($"  {(x.Above ? "Por encima" : "Por debajo")} entre {N(x.From)} y {N(x.To)} {unit}: {(x.Clustering ? "agregación" : "regularidad")}");
            sb.AppendLine();
        }

        if (dclf is not null || mad is not null)
        {
            var any = dclf ?? mad!;
            sb.AppendLine($"TESTS GLOBALES (r de {N(any.RMin)} a {N(any.RMax)} {unit}, {AlternativeText(any.Alternative, f.Kind)})");
            if (dclf is not null)
                sb.AppendLine($"  DCLF (integral de la desviación al cuadrado): u = {N(dclf.Statistic, "G5")}   p = {P(dclf.PValue)}   (rango {dclf.Rank} de {dclf.Simulations + 1})");
            if (mad is not null)
                sb.AppendLine($"  MAD (máxima desviación): u = {N(mad.Statistic, "G5")}   p = {P(mad.PValue)}   (rango {mad.Rank} de {mad.Simulations + 1})");
            sb.AppendLine();
        }

        sb.AppendLine("  → " + Conclusion(f, y, envelope, exc, dclf, mad, unit, alpha));
        return sb.ToString();
    }

    private static string TheoText(FunctionKind k) => k switch
    {
        FunctionKind.K => "K(r) = πr²",
        FunctionKind.L => "L(r) = r",
        FunctionKind.Pcf => "g(r) = 1",
        FunctionKind.G or FunctionKind.F => "1 − exp(−λπr²)",
        _ => "J(r) = 1",
    };

    public static string AlternativeText(TestAlternative a, FunctionKind kind)
    {
        bool hc = SummaryFunction.HigherMeansClustering(kind);
        return a switch
        {
            TestAlternative.Greater => hc ? "alternativa: agregación" : "alternativa: regularidad",
            TestAlternative.Less => hc ? "alternativa: regularidad" : "alternativa: agregación",
            _ => "alternativa bilateral",
        };
    }

    /// <summary>Lectura en lenguaje simple.</summary>
    public static string Conclusion(SummaryFunction f, double[] y, EnvelopeResult? envelope, IReadOnlyList<EnvelopeExcursion> exc,
                                    GlobalTestResult? dclf, GlobalTestResult? mad, string unit, double alpha)
    {
        string Ranges(bool clustering) => string.Join(", ", exc.Where(x => x.Clustering == clustering)
            .Select(x => $"entre {N(x.From)} y {N(x.To)} {unit}"));

        var test = dclf ?? mad;
        if (test is not null)
        {
            string tests = string.Join(" y ", new[] { dclf, mad }.Where(t => t is not null).Select(t => $"{t!.Name}, p = {P(t.PValue)}"));
            bool reject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha;
            if (!reject) return $"No se rechaza CSR al {N(100 * alpha, "0.#")} % ({tests}).";
            string dir = Direction(f, y, exc);
            string where = exc.Count > 0 ? " " + (dir == "agregación" ? Ranges(true) : dir == "regularidad" ? Ranges(false) : "") : "";
            if (dir == "mixta")
                return $"Se rechaza CSR ({tests}): agregación {Ranges(true)} y regularidad {Ranges(false)}.";
            return $"Se rechaza CSR: {dir} significativa{where.TrimEnd()} ({tests}).";
        }
        if (envelope is not null)
        {
            if (exc.Count == 0) return "La función observada no sale de la envolvente: el patrón es compatible con CSR.";
            string body = string.Join("; ", new[]
            {
                exc.Any(x => x.Clustering) ? "agregación " + Ranges(true) : null,
                exc.Any(x => !x.Clustering) ? "regularidad " + Ranges(false) : null,
            }.Where(s => s != null));
            return envelope.Options.Type == EnvelopeType.Global
                ? $"Se rechaza CSR al {N(100 * envelope.Options.Alpha, "0.#")} % (envolvente global): {body}."
                : $"Indicios de {body} (envolvente puntual; confírmelo con la envolvente global o con los tests DCLF y MAD).";
        }
        string d = Direction(f, y, exc);
        return d == "ninguna"
            ? "Sin envolventes no se puede juzgar si la diferencia con CSR es significativa. Active las envolventes."
            : $"La función observada sugiere {d}; active las envolventes y los tests para saber si es significativa.";
    }

    /// <summary>Dirección dominante de la desviación respecto de la teórica.</summary>
    private static string Direction(SummaryFunction f, double[] y, IReadOnlyList<EnvelopeExcursion> exc)
    {
        if (exc.Count > 0)
        {
            bool c = exc.Any(x => x.Clustering), r = exc.Any(x => !x.Clustering);
            if (c && r) return "mixta";
            return c ? "agregación" : "regularidad";
        }
        double s = 0;
        int n = 0;
        for (int k = 1; k < y.Length; k++)
        {
            double d = y[k] - f.Theo[k];
            if (!double.IsFinite(d)) continue;
            s += d;
            n++;
        }
        if (n == 0) return "ninguna";
        bool higher = s > 0;
        return higher == SummaryFunction.HigherMeansClustering(f.Kind) ? "agregación" : "regularidad";
    }

    private static IEnumerable<int> SampleIndices(int n, int count)
    {
        var set = new SortedSet<int>();
        for (int i = 0; i < count; i++) set.Add((int)Math.Round((double)i * (n - 1) / (count - 1)));
        return set;
    }
}
