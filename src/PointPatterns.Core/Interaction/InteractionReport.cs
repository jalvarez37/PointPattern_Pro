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

        var hints = ModelingHints(f, correction, exc, dclf, mad, alpha);
        sb.AppendLine();
        sb.AppendLine("SUGERENCIAS PARA EL MODELAMIENTO (orientativas)");
        if (hints.Count == 0)
        {
            sb.AppendLine(envelope is null
                ? "  Active las envolventes: las sugerencias solo se dan cuando hay evidencia de agregación o regularidad."
                : "  Sin evidencia de interacción: el punto de partida es un proceso de Poisson (homogéneo, o inhomogéneo si la densidad kernel varía mucho).");
        }
        foreach (var hint in hints) AppendWrapped(sb, hint.Text(unit), "  • ", "    ");
        sb.AppendLine("  ADVERTENCIA: son pistas exploratorias leídas de la curva, no estimaciones. Dependen del r máximo, de la");
        sb.AppendLine("  corrección de borde y de la ventana, y una intensidad que varía en el espacio (inhomogeneidad) también");
        sb.AppendLine("  produce curvas de «agregación». Los parámetros de cada modelo se estiman al ajustarlo en la fase de modelos.");
        return sb.ToString();
    }

    /// <summary>Una pista para el modelamiento, con la distancia que la sustenta.</summary>
    public sealed record ModelingHint(string Kind, double? Distance, string Message)
    {
        public string Text(string unit) => Distance is double d
            ? Message.Replace("{d}", N(d) + " " + unit)
            : Message;
    }

    /// <summary>
    /// Pistas exploratorias para elegir modelo y valores iniciales: la escala de los cúmulos (máximo de L(r) − r,
    /// o donde g(r) vuelve a 1) para Thomas o Matérn, y la distancia de inhibición (fin del tramo bajo la
    /// envolvente, o donde g(r) llega a 1) para el radio de Strauss. Solo se dan si hay evidencia: la observada
    /// sale de la envolvente o un test global rechaza CSR.
    /// </summary>
    public static IReadOnlyList<ModelingHint> ModelingHints(SummaryFunction f, EdgeCorrectionKind correction,
                                                            IReadOnlyList<EnvelopeExcursion> exc,
                                                            GlobalTestResult? dclf, GlobalTestResult? mad, double alpha = 0.05)
    {
        var hints = new List<ModelingHint>();
        bool testReject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha;
        if (exc.Count == 0 && !testReject) return hints;

        var y = f[correction];
        var r = f.R;
        bool clustering = exc.Any(x => x.Clustering);
        bool regularity = exc.Any(x => !x.Clustering);
        if (exc.Count == 0)
        {
            // test significativo sin tramos fuera de la envolvente: dirección por el signo medio de la desviación
            double s = 0;
            for (int k = 1; k < y.Length; k++) if (double.IsFinite(y[k] - f.Theo[k])) s += y[k] - f.Theo[k];
            bool higher = s > 0;
            clustering = higher == SummaryFunction.HigherMeansClustering(f.Kind);
            regularity = !clustering;
        }

        // L(r) − r (o √(K/π) − r) para K y L
        double[]? lMinusR = f.Kind switch
        {
            FunctionKind.L => y.Select((v, k) => v - r[k]).ToArray(),
            FunctionKind.K => y.Select((v, k) => Math.Sqrt(v / Math.PI) - r[k]).ToArray(),
            _ => null,
        };

        if (clustering)
        {
            if (lMinusR != null)
            {
                int k = ArgMax(lMinusR, 1);
                if (k > 0)
                    hints.Add(new ModelingHint("EscalaCumulos", r[k],
                        "Agregación: L(r) − r alcanza su máximo cerca de {d}. Es una escala aproximada de los cúmulos (suele ser del orden " +
                        "del diámetro de un cúmulo). Modelos candidatos: Cox de Thomas o de Matérn; use esa distancia como referencia para el tamaño de los cúmulos."));
            }
            else if (f.Kind == FunctionKind.Pcf)
            {
                int peak = ArgMax(y, 1);
                int back = -1;
                for (int k = Math.Max(peak, 1); k < y.Length; k++)
                    if (double.IsFinite(y[k]) && y[k] <= 1) { back = k; break; }
                if (back > 0)
                    hints.Add(new ModelingHint("RadioCumulos", r[back],
                        "Agregación: g(r) vuelve a 1 cerca de {d}; más allá los pares se comportan como bajo CSR. Es una pista del alcance de los cúmulos " +
                        "(en un Matérn, del orden de su diámetro). Modelos candidatos: Cox de Thomas o de Matérn."));
                else
                    hints.Add(new ModelingHint("RadioCumulos", null,
                        "Agregación: g(r) sigue por encima de 1 en todo el rango; amplíe r máximo para ver dónde vuelve a 1. Modelos candidatos: Cox de Thomas o de Matérn."));
            }
            else
            {
                hints.Add(new ModelingHint("Cumulos", null,
                    $"Agregación según {Symbol(f.Kind)}. Modelos candidatos: Cox de Thomas o de Matérn. Para una escala de los cúmulos, calcule L o g."));
            }
        }

        if (regularity)
        {
            var first = exc.Where(x => !x.Clustering).OrderBy(x => x.From).FirstOrDefault();
            if (f.Kind == FunctionKind.Pcf)
            {
                int up = -1;
                for (int k = 1; k < y.Length; k++)
                    if (double.IsFinite(y[k]) && y[k] >= 1) { up = k; break; }
                if (up > 0)
                    hints.Add(new ModelingHint("RadioInhibicion", r[up],
                        "Regularidad: g(r) está por debajo de 1 hasta cerca de {d}: a menos distancia casi no hay pares. Es una pista del radio de " +
                        "interacción R de un modelo de Gibbs de Strauss."));
            }
            else if (first != null && f.Kind is FunctionKind.K or FunctionKind.L)
            {
                hints.Add(new ModelingHint("RadioInhibicion", first.To,
                    "Regularidad: la curva queda bajo la envolvente hasta cerca de {d}. Es una pista del radio de interacción R de un modelo de Gibbs " +
                    "de Strauss (en la fase de modelos se elige R por perfil de pseudoverosimilitud)."));
            }
            else
            {
                hints.Add(new ModelingHint("Inhibicion", null,
                    $"Regularidad según {Symbol(f.Kind)}. Modelo candidato: Gibbs de Strauss. Para una distancia de inhibición, calcule L o g."));
            }
            if (f.Kind == FunctionKind.G)
            {
                int k0 = Array.FindIndex(y, v => double.IsFinite(v) && v > 0);
                if (k0 > 0)
                    hints.Add(new ModelingHint("NucleoDuro", r[k0],
                        "Ningún par de puntos está a menos de {d} (G vale 0 hasta ahí): si esa distancia mínima es física (p. ej. el tamaño de un " +
                        "individuo), sugiere un núcleo duro (hard core)."));
            }
        }
        return hints;
    }

    /// <summary>Parte un texto largo en líneas de unos 110 caracteres (el cuadro de resultados no ajusta líneas).</summary>
    private static void AppendWrapped(StringBuilder sb, string text, string first, string rest, int width = 110)
    {
        var line = new StringBuilder(first);
        foreach (var word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > width && line.Length > first.Length)
            {
                sb.AppendLine(line.ToString().TrimEnd());
                line.Clear().Append(rest);
            }
            line.Append(word).Append(' ');
        }
        sb.AppendLine(line.ToString().TrimEnd());
    }

    private static int ArgMax(double[] v, int from)
    {
        int best = -1;
        double m = double.NegativeInfinity;
        for (int k = from; k < v.Length; k++)
            if (double.IsFinite(v[k]) && v[k] > m) { m = v[k]; best = k; }
        return best;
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
