using System.Globalization;
using System.Text;
using PointPatterns.Exploration;
using PointPatterns.Interaction;

namespace PointPatterns.Marked;

/// <summary>Textos de resultados de la fase de patrones marcados, en español.</summary>
public static class MarkedReport
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    private static string N(double v, string fmt = "G4") =>
        double.IsNaN(v) ? "—" : double.IsPositiveInfinity(v) ? "∞" : v.ToString(fmt, Es);

    private static string P(double p) => p < 1e-4 ? "< 0,0001" : N(p, "0.0000");

    public static string FunctionName(CrossFunctionKind k) => k switch
    {
        CrossFunctionKind.Kcross => "K cruzada",
        CrossFunctionKind.Lcross => "L cruzada",
        CrossFunctionKind.PcfCross => "g cruzada (correlación de pares)",
        CrossFunctionKind.Gcross => "G cruzada (vecino más cercano de otro tipo)",
        CrossFunctionKind.Kdot => "K punto (i contra todos)",
        CrossFunctionKind.Ldot => "L punto (i contra todos)",
        CrossFunctionKind.PcfDot => "g punto (i contra todos)",
        CrossFunctionKind.Gdot => "G punto (i contra todos)",
        _ => "conexión de marcas p_ij(r)",
    };

    /// <summary>Símbolo corto, p. ej. «Lcross» (se usa en nombres de tablas).</summary>
    public static string Symbol(CrossFunctionKind k) => k switch
    {
        CrossFunctionKind.PcfCross => "gcross",
        CrossFunctionKind.PcfDot => "gdot",
        CrossFunctionKind.MarkConnect => "pij",
        _ => k.ToString(),
    };

    /// <summary>Etiqueta matemática con los tipos, p. ej. «L_{off,on}(r)» o «K_{off,•}(r)».</summary>
    public static string Label(CrossFunctionKind k, string ti, string? tj)
    {
        string b = CrossFunctions.BaseKind(k) switch
        {
            FunctionKind.Pcf => "g",
            FunctionKind.MarkConnect => "p",
            var f => f.ToString(),
        };
        return $"{b}[{ti}, {(CrossFunctions.IsDot(k) ? "•" : tj)}](r)";
    }

    public static string NullModelName(MarkedNullModel m) => m == MarkedNullModel.RandomLabelling
        ? "etiquetado aleatorio (permutación de las marcas)"
        : "CSR independiente de cada tipo";

    private static string TheoText(CrossFunctionKind k) => CrossFunctions.BaseKind(k) switch
    {
        FunctionKind.K => "K(r) = πr²",
        FunctionKind.L => "L(r) = r",
        FunctionKind.Pcf => "g(r) = 1",
        FunctionKind.G => "1 − exp(−λ_j π r²)",
        _ => "p_ij = p_i · p_j (proporciones de los tipos)",
    };

    private static string Reading(CrossFunctionKind k, string ti, string tj) => CrossFunctions.BaseKind(k) switch
    {
        FunctionKind.K or FunctionKind.L =>
            $"λ_j·K(r) es el número medio de puntos «{tj}» a distancia ≤ r de un punto «{ti}». Por encima de la referencia hay más " +
            $"«{tj}» alrededor de los «{ti}» de lo esperado (asociación positiva, atracción); por debajo, menos (repulsión, segregación).",
        FunctionKind.Pcf =>
            $"g(r) compara la densidad de pares «{ti}»–«{tj}» a la distancia r con la esperada: > 1 atracción a esa distancia, < 1 repulsión.",
        FunctionKind.G =>
            $"Proporción de puntos «{ti}» cuyo «{tj}» más cercano está a ≤ r. Por encima de la referencia, los «{tj}» quedan más cerca " +
            $"de lo esperado (atracción). G cruzada no es simétrica: G[i,j] ≠ G[j,i].",
        _ =>
            $"Entre los pares de puntos separados por r, fracción en que el primero es «{ti}» y el segundo «{tj}». Por encima de " +
            $"p_i·p_j esa combinación es más frecuente de lo esperado a esa distancia; por debajo, menos. Con i ≠ j, la proporción de " +
            $"pares mixtos (en cualquier orden) es p_ij + p_ji.",
    };

    /// <summary>Informe de una función de patrones marcados con su envolvente y tests.</summary>
    public static string DescribeCross(CrossFunctionKind kind, MarkedPattern x, int i, int j, SummaryFunction f, EdgeCorrectionKind correction,
                                       string unit, EnvelopeResult? envelope = null, MarkedNullModel model = MarkedNullModel.RandomLabelling,
                                       GlobalTestResult? dclf = null, GlobalTestResult? mad = null, bool lMinusR = false, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        string ti = x.Types[i];
        string tj = CrossFunctions.IsDot(kind) ? "cualquier tipo" : x.Types[j];
        var y = f[correction];
        sb.AppendLine($"FUNCIÓN {FunctionName(kind).ToUpper(Es)}: {Label(kind, ti, CrossFunctions.IsDot(kind) ? null : tj)}");
        sb.AppendLine($"  Tipos: {string.Join(", ", x.Types.Select((t, k) => $"{t} (n = {x.Counts[k]})"))}");
        sb.AppendLine($"  De «{ti}» hacia «{tj}»; corrección de borde: {InteractionReport.CorrectionName(correction)}");
        sb.AppendLine($"  r de 0 a {N(f.R[^1])} {unit} en {f.R.Length} valores");
        if (f.Bandwidth is double h)
            sb.AppendLine(kind == CrossFunctionKind.MarkConnect
                ? $"  Kernel gaussiano de desviación {N(h)} {unit} (bw.nrd0 de las distancias, como spatstat)"
                : $"  Kernel de Epanechnikov con semiancho h = {N(h)} {unit} (0,15/√λ_j)");
        sb.AppendLine($"  Con marcas independientes / CSR: {TheoText(kind)}");
        if (CrossFunctions.BaseKind(kind) == FunctionKind.L && lMinusR)
            sb.AppendLine("  El gráfico muestra L(r) − r.");
        AppendWrapped(sb, Reading(kind, ti, tj), "  ", "  ");
        sb.AppendLine();

        bool mean = envelope is { UsesTheory: false };
        string refName = mean ? "media sim." : "teórica";
        sb.AppendLine(envelope is null
            ? $"  {"r",10} {"observada",11} {"teórica",11}"
            : $"  {"r",10} {"observada",11} {refName,11} {"inferior",11} {"superior",11}");
        foreach (int k in SampleIndices(f.R.Length, 10))
        {
            string row = envelope is null
                ? $"  {N(f.R[k]),10} {N(y[k]),11} {N(f.Theo[k]),11}"
                : $"  {N(f.R[k]),10} {N(y[k]),11} {N(envelope.Center[k]),11} {N(envelope.Lower[k]),11} {N(envelope.Upper[k]),11}";
            sb.AppendLine(row);
        }
        sb.AppendLine();

        IReadOnlyList<EnvelopeExcursion> exc = Array.Empty<EnvelopeExcursion>();
        if (envelope is not null)
        {
            var o = envelope.Options;
            string type = o.Type == EnvelopeType.Global ? "GLOBAL" : "PUNTUAL";
            sb.AppendLine($"ENVOLVENTE {type} DE {o.Simulations} SIMULACIONES BAJO {NullModelName(model).ToUpper(Es)}");
            sb.AppendLine($"  Semilla {o.Seed}" + (model == MarkedNullModel.IndependentCsr
                ? (o.FixedCount ? "; cada tipo con su número de puntos (n fijo)" : "; cada tipo con un número de Poisson")
                : "; las ubicaciones quedan fijas y se permutan las marcas"));
            if (mean)
                AppendWrapped(sb, "La referencia es la media de las simulaciones, no la curva teórica: bajo este modelo nulo la función esperada depende del patrón conjunto." +
                                  (o.Type == EnvelopeType.Global ? $" Como en spatstat, la media se estimó con otras {o.Simulations} simulaciones." : ""),
                              "  ", "  ");
            sb.AppendLine(o.Type == EnvelopeType.Global
                ? $"  Banda de ancho fijo: test de nivel {N(100 * o.Alpha, "0.#")} % sobre todo el rango de r."
                : $"  Nivel {N(100 * o.Alpha, "0.#")} % en cada r por separado; no es un test global (use la envolvente global o DCLF y MAD).");
            exc = InteractionReport.Excursions(envelope, f.Kind);
            if (exc.Count == 0) sb.AppendLine("  La función observada queda dentro de la envolvente en todo el rango.");
            foreach (var e in exc)
                sb.AppendLine($"  {(e.Above ? "Por encima" : "Por debajo")} entre {N(e.From)} y {N(e.To)} {unit}: {(e.Clustering ? "asociación positiva (atracción)" : "asociación negativa (repulsión o segregación)")}");
            sb.AppendLine();
        }

        if (dclf is not null || mad is not null)
        {
            var any = dclf ?? mad!;
            string alt = any.Alternative switch
            {
                TestAlternative.Greater => "alternativa: atracción",
                TestAlternative.Less => "alternativa: repulsión",
                _ => "alternativa bilateral",
            };
            sb.AppendLine($"TESTS GLOBALES (r de {N(any.RMin)} a {N(any.RMax)} {unit}, {alt})");
            if (dclf is not null)
                sb.AppendLine($"  DCLF: u = {N(dclf.Statistic, "G5")}   p = {P(dclf.PValue)}   (rango {dclf.Rank} de {dclf.Simulations + 1})");
            if (mad is not null)
                sb.AppendLine($"  MAD:  u = {N(mad.Statistic, "G5")}   p = {P(mad.PValue)}   (rango {mad.Rank} de {mad.Simulations + 1})");
            sb.AppendLine();
        }

        sb.AppendLine("  → " + Conclusion(envelope, exc, dclf, mad, model, ti, tj, unit, alpha));
        sb.AppendLine();
        sb.AppendLine("ADVERTENCIAS PARA LA INTERPRETACIÓN");
        foreach (var w in Warnings(kind, x, i, j, envelope, model))
            AppendWrapped(sb, w, "  • ", "    ");
        return sb.ToString();
    }

    /// <summary>Advertencias según la función, el modelo nulo y el tamaño de los tipos.</summary>
    public static IReadOnlyList<string> Warnings(CrossFunctionKind kind, MarkedPattern x, int i, int j, EnvelopeResult? envelope, MarkedNullModel model)
    {
        var list = new List<string>();
        int small = 20;
        var few = new[] { i, CrossFunctions.IsDot(kind) ? -1 : j }.Where(t => t >= 0 && x.Counts[t] < small).Distinct().ToList();
        if (few.Count > 0)
            list.Add($"Pocos puntos de {string.Join(" y ", few.Select(t => $"«{x.Types[t]}» ({x.Counts[t]})"))}: la función es muy variable y los tests tienen poca potencia.");
        if (envelope is null)
            list.Add("Sin envolventes no se puede saber si la diferencia con la referencia es significativa.");
        if (model == MarkedNullModel.RandomLabelling)
        {
            list.Add("El etiquetado aleatorio pregunta si las marcas se reparten al azar entre las ubicaciones observadas. Es la hipótesis " +
                     "natural cuando las marcas se asignan después de que los puntos existen (p. ej. sanos y enfermos). No es lo mismo que la " +
                     "independencia entre dos especies que se establecieron por separado: para eso compare con CSR independiente y tenga en " +
                     "cuenta que la agregación propia de cada especie también saca la curva de la banda.");
        }
        else
        {
            list.Add("CSR independiente supone que cada tipo, por separado, es completamente aleatorio. Si una especie está agregada o la " +
                     "intensidad varía en el espacio (suelo, pendiente), la función cruzada puede salir de la envolvente sin que haya interacción " +
                     "entre tipos. Contrástelo con el etiquetado aleatorio y con la densidad kernel de cada tipo.");
        }
        if (CrossFunctions.BaseKind(kind) == FunctionKind.G)
            list.Add("G cruzada solo mira el vecino más cercano y no es simétrica: calcule también G[j, i] antes de hablar de atracción mutua.");
        if (kind == CrossFunctionKind.MarkConnect)
            list.Add("p_ij depende de las proporciones de los tipos: un tipo abundante tiene p_ij altos en todas las distancias. Lo informativo es " +
                     "cómo cambia con r respecto de p_i·p_j, no su valor absoluto. Cerca de r = 0 hay pocos pares y la curva es inestable.");
        if (CrossFunctions.IsDot(kind))
            list.Add("Las funciones «punto» mezclan todos los tipos (incluido el propio i): resumen si alrededor de «i» hay más o menos puntos en general, no con qué tipo se asocia.");
        return list;
    }

    private static string Conclusion(EnvelopeResult? envelope, IReadOnlyList<EnvelopeExcursion> exc, GlobalTestResult? dclf, GlobalTestResult? mad,
                                     MarkedNullModel model, string ti, string tj, string unit, double alpha)
    {
        string Ranges(bool assoc) => string.Join(", ", exc.Where(e => e.Clustering == assoc).Select(e => $"entre {N(e.From)} y {N(e.To)} {unit}"));
        string nullName = model == MarkedNullModel.RandomLabelling ? "el etiquetado aleatorio" : "la independencia (CSRI)";
        var test = dclf ?? mad;
        if (test is not null)
        {
            string tests = string.Join(" y ", new[] { dclf, mad }.Where(t => t is not null).Select(t => $"{t!.Name}, p = {P(t.PValue)}"));
            bool reject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha;
            if (!reject) return $"No se rechaza {nullName} al {N(100 * alpha, "0.#")} % ({tests}): no hay evidencia de asociación entre «{ti}» y «{tj}».";
            string body = Body();
            return $"Se rechaza {nullName} ({tests})" + (body.Length > 0 ? ": " + body + "." : ".");
        }
        if (envelope is not null)
        {
            if (exc.Count == 0) return $"La función observada no sale de la envolvente: compatible con {nullName}.";
            return envelope.Options.Type == EnvelopeType.Global
                ? $"Se rechaza {nullName} al {N(100 * envelope.Options.Alpha, "0.#")} % (envolvente global): {Body()}."
                : $"Indicios de {Body()} (envolvente puntual; confírmelo con la envolvente global o con DCLF y MAD).";
        }
        return "Active las envolventes para saber si la diferencia con la referencia es significativa.";

        string Body() => string.Join("; ", new[]
        {
            exc.Any(e => e.Clustering) ? $"atracción de «{tj}» hacia «{ti}» " + Ranges(true) : null,
            exc.Any(e => !e.Clustering) ? $"repulsión o segregación " + Ranges(false) : null,
        }.Where(s => s != null));
    }

    /// <summary>Informe del riesgo relativo y del test de segregación.</summary>
    public static string DescribeRisk(MarkedPattern x, double sigma, string bandwidthNote, string unit, TypeProbabilityGrids? grids,
                                      SegregationTestResult? test, BandwidthSelection? selection = null, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        sb.AppendLine("RIESGO RELATIVO: PROBABILIDAD DE CADA TIPO EN EL ESPACIO");
        sb.AppendLine($"  p_k(u) = λ_k(u) / Σ λ(u), kernel gaussiano común de σ = {N(sigma)} {unit} ({bandwidthNote})");
        if (selection is { AtBoundary: true })
            AppendWrapped(sb, "ATENCIÓN: la validación cruzada eligió un extremo del rango probado; el ancho de banda puede no ser óptimo " +
                              "(con σ grande las superficies se aplanan hacia las proporciones globales). Pruebe un σ manual.", "  ", "  ");
        sb.AppendLine();
        sb.AppendLine($"  {"tipo",-20} {"n",7} {"proporción",11}" + (grids is null ? "" : $" {"p mínima",10} {"p máxima",10}"));
        for (int t = 0; t < x.TypeCount; t++)
        {
            string row = $"  {Trunc(x.Types[t], 20),-20} {x.Counts[t],7} {N((double)x.Counts[t] / x.Count, "0.000"),11}";
            if (grids is not null)
            {
                var v = grids.Grids[t].Values.Where(double.IsFinite).ToArray();
                row += v.Length == 0 ? "" : $" {N(v.Min(), "0.000"),10} {N(v.Max(), "0.000"),10}";
            }
            sb.AppendLine(row);
        }
        if (grids is { UnderflowCells: > 0 })
            sb.AppendLine($"  {grids.UnderflowCells} celdas lejos de todo punto tomaron el tipo del punto más cercano (σ chico).");
        sb.AppendLine();

        if (test is not null)
        {
            sb.AppendLine($"TEST DE SEGREGACIÓN (Monte Carlo, {test.Simulations} etiquetados aleatorios, semilla {test.Seed})");
            sb.AppendLine("  T = Σ_u Σ_k (p̂_k(x_u) − n_k/n)², con p̂ estimada en cada punto sin ese punto");
            sb.AppendLine($"  T observado = {N(test.Statistic, "G5")};  media simulada = {N(test.Simulated.Average(), "G5")};  p = {P(test.PValue)}");
            sb.AppendLine($"  {"tipo",-20} {"aporte obs.",12} {"aporte sim.",12}");
            for (int t = 0; t < x.TypeCount; t++)
                sb.AppendLine($"  {Trunc(x.Types[t], 20),-20} {N(test.ObservedByType[t], "G5"),12} {N(test.MeanSimulatedByType[t], "G5"),12}");
            sb.AppendLine();
            sb.AppendLine(test.PValue <= alpha
                ? $"  → Se rechaza que los tipos estén mezclados al azar (p = {P(test.PValue)}): hay segregación espacial. Las superficies muestran dónde domina cada tipo."
                : $"  → No se rechaza que los tipos estén mezclados al azar (p = {P(test.PValue)}): las diferencias en las superficies pueden ser ruido.");
            sb.AppendLine();
        }

        sb.AppendLine("ADVERTENCIAS PARA LA INTERPRETACIÓN");
        AppendWrapped(sb, "Las superficies son proporciones, no densidades: p = 0,8 donde hay 2 puntos pesa lo mismo que donde hay 200. Mire también la " +
                          "densidad kernel del conjunto para saber dónde hay datos.", "  • ", "    ");
        AppendWrapped(sb, "El resultado depende mucho de σ: con σ chico las superficies son ruidosas y con σ grande se aplanan hacia las proporciones globales. " +
                          "Cerca del borde y en zonas vacías la estimación descansa en pocos puntos.", "  • ", "    ");
        if (test is not null)
            AppendWrapped(sb, "El test usa el mismo σ en todas las simulaciones (spatstat lo vuelve a elegir en cada una si no se le da σ), lo que lo hace " +
                              "más rápido y en general algo conservador. La segregación puede deberse a hábitats distintos más que a interacción entre tipos.", "  • ", "    ");
        return sb.ToString();
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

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

    private static IEnumerable<int> SampleIndices(int n, int count)
    {
        var set = new SortedSet<int>();
        for (int k = 0; k < count; k++) set.Add((int)Math.Round((double)k * (n - 1) / (count - 1)));
        return set;
    }
}
