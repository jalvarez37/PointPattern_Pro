using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Spatial;

namespace PointPatterns.Marked;

/// <summary>Funciones resumen de patrones marcados (marcas categóricas).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CrossFunctionKind
{
    /// <summary>K cruzada K_ij: puntos de tipo j alrededor de los de tipo i.</summary>
    Kcross,
    /// <summary>L cruzada, √(K_ij/π).</summary>
    Lcross,
    /// <summary>Correlación de pares cruzada g_ij(r).</summary>
    PcfCross,
    /// <summary>G cruzada: distancia de cada punto de tipo i al punto de tipo j más cercano.</summary>
    Gcross,
    /// <summary>K «punto»: puntos de cualquier tipo alrededor de los de tipo i.</summary>
    Kdot,
    /// <summary>L «punto».</summary>
    Ldot,
    /// <summary>Correlación de pares «punto» g_i•(r).</summary>
    PcfDot,
    /// <summary>G «punto»: distancia de cada punto de tipo i al punto más cercano de cualquier tipo.</summary>
    Gdot,
    /// <summary>Función de conexión de marcas p_ij(r).</summary>
    MarkConnect,
}

/// <summary>Opciones de cálculo de una función de patrones marcados. Sin opciones se usan los valores por defecto de spatstat.</summary>
public sealed record CrossFunctionOptions
{
    /// <summary>Valores de r explícitos (empiezan en 0, crecientes; igualmente espaciados para g y p_ij).</summary>
    public double[]? R { get; init; }
    public double? RMax { get; init; }
    public EdgeCorrectionKind[]? Corrections { get; init; }
    /// <summary>Coeficiente de Stoyan de g cruzada: h = c / √λ_j.</summary>
    public double Stoyan { get; init; } = 0.15;
    /// <summary>Semiancho del Epanechnikov de g cruzada; si falta, la regla de Stoyan.</summary>
    public double? PcfBandwidth { get; init; }
    /// <summary>Desviación estándar del kernel gaussiano de p_ij; si falta, bw.nrd0 de las distancias (como spatstat).</summary>
    public double? MarkConnectBandwidth { get; init; }
}

/// <summary>
/// Funciones K, L, g y G cruzadas y «punto» y la función de conexión de marcas, como Kcross, Lcross,
/// pcfcross, Gcross, Kdot, Gdot, pcfdot y markconnect de spatstat 3.5 (Baddeley, Rubak y Turner 2015,
/// cap. 14). Reproducen sus mallas de r, denominadores y correcciones de borde.
/// </summary>
public static class CrossFunctions
{
    /// <summary>Verdadero para las funciones «i contra todos los tipos».</summary>
    public static bool IsDot(CrossFunctionKind kind) => kind is CrossFunctionKind.Kdot or CrossFunctionKind.Ldot
        or CrossFunctionKind.PcfDot or CrossFunctionKind.Gdot;

    /// <summary>Función univariada equivalente (K, L, g, G o conexión de marcas).</summary>
    public static FunctionKind BaseKind(CrossFunctionKind kind) => kind switch
    {
        CrossFunctionKind.Kcross or CrossFunctionKind.Kdot => FunctionKind.K,
        CrossFunctionKind.Lcross or CrossFunctionKind.Ldot => FunctionKind.L,
        CrossFunctionKind.PcfCross or CrossFunctionKind.PcfDot => FunctionKind.Pcf,
        CrossFunctionKind.Gcross or CrossFunctionKind.Gdot => FunctionKind.G,
        _ => FunctionKind.MarkConnect,
    };

    /// <summary>Correcciones disponibles, la preferida primero.</summary>
    public static EdgeCorrectionKind[] AvailableCorrections(CrossFunctionKind kind) => BaseKind(kind) switch
    {
        FunctionKind.K or FunctionKind.L => new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate, EdgeCorrectionKind.Border, EdgeCorrectionKind.None },
        FunctionKind.Pcf => new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate },
        FunctionKind.G => new[] { EdgeCorrectionKind.KaplanMeier, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.None },
        _ => new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate, EdgeCorrectionKind.None },
    };

    /// <summary>Número de puntos del segundo conjunto (tipo j, o todos los puntos en las funciones «punto»).</summary>
    private static int CountJ(CrossFunctionKind kind, MarkedPattern x, int j) => IsDot(kind) ? x.Count : x.Counts[j];

    /// <summary>
    /// r máximo por defecto (rmax.rule de spatstat con la intensidad del tipo j): ¼ del lado menor o
    /// √(1000/(πλ_j)) para K, L y g; donde 1 − exp(−λ_jπr²) llega a 1 − 10⁻⁵ para G; con la intensidad total para p_ij.
    /// </summary>
    public static double DefaultRMax(CrossFunctionKind kind, MarkedPattern x, int i, int j)
    {
        var w = x.Window;
        double lambdaJ = CountJ(kind, x, j) / w.Area;
        return BaseKind(kind) switch
        {
            FunctionKind.G => SummaryFunctions.DefaultRMax(FunctionKind.G, w, lambdaJ),
            FunctionKind.MarkConnect => SummaryFunctions.DefaultRMax(FunctionKind.K, w, x.Count / w.Area),
            _ => SummaryFunctions.DefaultRMax(FunctionKind.K, w, lambdaJ),
        };
    }

    /// <summary>Malla de r de la función.</summary>
    public static DistanceBreaks Breaks(CrossFunctionKind kind, MarkedPattern x, int i, int j, CrossFunctionOptions? options = null)
    {
        options ??= new CrossFunctionOptions();
        if (options.R != null) return DistanceBreaks.FromR(options.R);
        return DistanceBreaks.Default(options.RMax ?? DefaultRMax(kind, x, i, j));
    }

    private static EdgeCorrectionKind[] Corrections(CrossFunctionKind kind, CrossFunctionOptions o)
    {
        var available = AvailableCorrections(kind);
        var wanted = o.Corrections ?? available;
        var result = available.Where(wanted.Contains).ToArray();
        if (result.Length == 0)
            throw new ArgumentException($"Ninguna de las correcciones pedidas se aplica a {kind}.");
        return result;
    }

    private static void Validate(CrossFunctionKind kind, MarkedPattern x, int i, int j)
    {
        if (i < 0 || i >= x.TypeCount) throw new ArgumentOutOfRangeException(nameof(i), "Tipo i inexistente.");
        if (x.Counts[i] == 0) throw new InvalidOperationException($"No hay puntos del tipo «{x.Types[i]}».");
        if (IsDot(kind))
        {
            if (x.Count < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
            return;
        }
        if (j < 0 || j >= x.TypeCount) throw new ArgumentOutOfRangeException(nameof(j), "Tipo j inexistente.");
        if (x.Counts[j] == 0) throw new InvalidOperationException($"No hay puntos del tipo «{x.Types[j]}».");
        if (i == j && kind != CrossFunctionKind.MarkConnect)
            throw new ArgumentException("Elija dos tipos distintos. Para un solo tipo use la pestaña Interacción con ese subconjunto, o la función «punto».");
    }

    /// <summary>Calcula la función para los tipos i y j (j se ignora en las funciones «punto»).</summary>
    public static SummaryFunction Compute(CrossFunctionKind kind, MarkedPattern x, int i, int j, CrossFunctionOptions? options = null) =>
        Compute(kind, x, i, j, options, null);

    internal static SummaryFunction Compute(CrossFunctionKind kind, MarkedPattern x, int i, int j, CrossFunctionOptions? options,
                                            MarkedPairCache? cache)
    {
        options ??= new CrossFunctionOptions();
        Validate(kind, x, i, j);
        var breaks = Breaks(kind, x, i, j, options);
        var corrections = Corrections(kind, options);
        return BaseKind(kind) switch
        {
            FunctionKind.K => K(x, i, IsDot(kind) ? -1 : j, breaks, corrections, cache),
            FunctionKind.L => SummaryFunctions.KToL(K(x, i, IsDot(kind) ? -1 : j, breaks, corrections, cache)),
            FunctionKind.Pcf => Pcf(x, i, IsDot(kind) ? -1 : j, breaks, corrections, options, cache),
            FunctionKind.G => G(x, i, IsDot(kind) ? -1 : j, breaks, corrections),
            _ => MarkConnect(x, i, j, breaks, corrections, options, cache),
        };
    }

    /// <summary>Distancia de búsqueda de pares que necesita la función (para preparar la caché de pares).</summary>
    internal static double PairRange(CrossFunctionKind kind, MarkedPattern x, int i, int j, CrossFunctionOptions options, DistanceBreaks breaks)
    {
        if (BaseKind(kind) != FunctionKind.Pcf) return breaks.Max;
        double lambdaJ = CountJ(kind, x, j) / x.Window.Area;
        return breaks.Max + (options.PcfBandwidth ?? options.Stoyan / Math.Sqrt(lambdaJ));
    }

    private static MarkedPairCache Pairs(MarkedPattern x, double range, MarkedPairCache? cache) =>
        cache != null && ReferenceEquals(cache.Pattern, x.Pattern) && cache.MaxDistance >= range
            ? cache
            : MarkedPairCache.Build(x.Pattern, range);

    #region K y L

    /// <summary>
    /// K_ij(r) = |W| / (n_i n_j) Σ_{x ∈ i} Σ_{y ∈ j, y ≠ x} 1{d ≤ r} e(x, y) (Kmulti de spatstat). Con j = −1 es K_i•.
    /// </summary>
    private static SummaryFunction K(MarkedPattern x, int i, int j, DistanceBreaks breaks, EdgeCorrectionKind[] corrections,
                                     MarkedPairCache? cache)
    {
        var w = x.Window;
        double area = w.Area;
        int nI = x.Counts[i];
        int nJ = j < 0 ? x.Count : x.Counts[j];
        double denom = (double)nI * nJ / area;
        var pc = Pairs(x, breaks.Max, cache);
        var sel = pc.Select(x.Marks, i, j, breaks.Max);
        var d = sel.Select(k => pc.D[k]).ToArray();
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        double trunc = w.FrameDiameter / 2; // Kmulti: NA para r ≥ diameter(W)/2

        double[] Cumulative(double[]? weights)
        {
            var h = breaks.Histogram(d, weights);
            var k = new double[h.Length];
            double s = 0;
            for (int t = 0; t < h.Length; t++) { s += h[t]; k[t] = s / denom; }
            return k;
        }

        foreach (var c in corrections)
        {
            switch (c)
            {
                case EdgeCorrectionKind.None:
                    est[c] = Cumulative(null);
                    break;
                case EdgeCorrectionKind.Isotropic:
                case EdgeCorrectionKind.Translate:
                {
                    var all = c == EdgeCorrectionKind.Isotropic ? pc.Isotropic : pc.Translation;
                    var v = Cumulative(sel.Select(k => all[k]).ToArray());
                    for (int t = 0; t < v.Length; t++) if (breaks.R[t] >= trunc) v[t] = double.NaN;
                    est[c] = v;
                    break;
                }
                case EdgeCorrectionKind.Border:
                {
                    // Kmulti usa Kount (también en rectángulos): bᵢ del primer punto de cada par.
                    var bI = x.IndicesOf(i).Select(k => pc.Boundary[k]).ToArray();
                    var pairB = sel.Select(k => pc.Boundary[pc.I[k]]).ToArray();
                    est[c] = SecondOrder.BorderKount(breaks, d, pairB, bI, nJ / area);
                    break;
                }
            }
        }
        return new SummaryFunction
        {
            Kind = FunctionKind.K,
            R = breaks.R,
            Theo = breaks.R.Select(r => Math.PI * r * r).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = nI,
            Intensity = nI / area,
        };
    }

    #endregion

    #region g

    /// <summary>
    /// g_ij(r) con kernel de Epanechnikov de semiancho h = 0,15/√λ_j, suma exacta y sin corrección cerca de 0
    /// (pcfmulti de spatstat con fast = FALSE). El denominador cuenta n_i n_j − n_{i∩j} pares.
    /// </summary>
    private static SummaryFunction Pcf(MarkedPattern x, int i, int j, DistanceBreaks breaks, EdgeCorrectionKind[] corrections,
                                       CrossFunctionOptions options, MarkedPairCache? cache)
    {
        var r = breaks.R;
        double step = r[1] - r[0];
        for (int t = 2; t < r.Length; t++)
            if (Math.Abs(r[t] - r[t - 1] - step) > 1e-9 * step)
                throw new ArgumentException("Para g(r) los valores de r deben estar igualmente espaciados.");
        var w = x.Window;
        double area = w.Area;
        int nI = x.Counts[i];
        int nJ = j < 0 ? x.Count : x.Counts[j];
        int nIJ = j < 0 ? nI : 0;
        double lambdaJ = nJ / area;
        double h = options.PcfBandwidth ?? options.Stoyan / Math.Sqrt(lambdaJ);
        double pairsPerArea = ((double)nI * nJ - nIJ) / area;
        var pc = Pairs(x, r[^1] + h, cache);
        var sel = pc.Select(x.Marks, i, j, r[^1] + h);
        var d = sel.Select(k => pc.D[k]).ToArray();
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
        {
            var all = c switch
            {
                EdgeCorrectionKind.Isotropic => pc.Isotropic,
                EdgeCorrectionKind.Translate => pc.Translation,
                _ => null,
            };
            if (all == null) continue;
            est[c] = SecondOrder.SmoothPcf(d, sel.Select(k => all[k]).ToArray(), null, r, h, pairsPerArea);
        }
        return new SummaryFunction
        {
            Kind = FunctionKind.Pcf,
            R = r,
            Theo = r.Select(_ => 1.0).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = nI,
            Intensity = nI / area,
            Bandwidth = h,
        };
    }

    #endregion

    #region G

    /// <summary>G_ij(r): distancia de cada punto de tipo i al punto de tipo j más cercano (Gmulti de spatstat).</summary>
    private static SummaryFunction G(MarkedPattern x, int i, int j, DistanceBreaks breaks, EdgeCorrectionKind[] corrections)
    {
        var w = x.Window;
        var idx = x.IndicesOf(i);
        int nJ = j < 0 ? x.Count : x.Counts[j];
        var nnd = new double[idx.Length];
        var bd = new double[idx.Length];
        KdTree? treeJ = j < 0 ? null : x.Subset(j).Tree;
        var fullTree = x.Pattern.Tree;
        Parallel.For(0, idx.Length, k =>
        {
            var p = x.Points[idx[k]];
            nnd[k] = treeJ != null ? treeJ.Nearest(p).Distance : fullTree.NearestNeighbour(idx[k]).Distance;
            bd[k] = w.DistanceToBoundary(p);
        });
        double lambdaJ = nJ / w.Area;
        return new SummaryFunction
        {
            Kind = FunctionKind.G,
            R = breaks.R,
            Theo = SummaryFunctions.PoissonEmptySpace(breaks.R, lambdaJ),
            Estimates = SummaryFunctions.Censored(breaks, nnd, bd, corrections),
            Preferred = corrections[0],
            Count = idx.Length,
            Intensity = idx.Length / w.Area,
        };
    }

    #endregion

    #region Conexión de marcas

    /// <summary>
    /// p_ij(r): entre los pares de puntos a distancia r, fracción con el primero de tipo i y el segundo de tipo j
    /// (markconnect de spatstat). Es Σ k(r − d) 1{i, j} e / Σ k(r − d) e con kernel gaussiano de desviación
    /// bw.nrd0 de las distancias de todos los pares hasta r máximo; bajo marcas independientes vale p_i p_j.
    /// </summary>
    private static SummaryFunction MarkConnect(MarkedPattern x, int i, int j, DistanceBreaks breaks, EdgeCorrectionKind[] corrections,
                                               CrossFunctionOptions options, MarkedPairCache? cache)
    {
        var r = breaks.R;
        double step = r[1] - r[0];
        for (int t = 2; t < r.Length; t++)
            if (Math.Abs(r[t] - r[t - 1] - step) > 1e-9 * step)
                throw new ArgumentException("Para p_ij(r) los valores de r deben estar igualmente espaciados.");
        var pc = Pairs(x, r[^1], cache);
        var all = pc.Within(r[^1]);
        double bw = options.MarkConnectBandwidth ?? pc.Nrd0(r[^1]);
        var both = pc.Select(x.Marks, i, j, r[^1]);
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
        {
            double[]? weights = c switch
            {
                EdgeCorrectionKind.Isotropic => pc.Isotropic,
                EdgeCorrectionKind.Translate => pc.Translation,
                _ => null,
            };
            var den = pc.GaussianSum(all, weights, r, bw, c);
            var num = GaussianSmoother.Sum(both.Select(k => pc.D[k]).ToArray(),
                                           weights == null ? null : both.Select(k => weights[k]).ToArray(), r, bw);
            est[c] = num.Select((v, t) => den[t] > 0 ? v / den[t] : double.NaN).ToArray();
        }
        double pi = (double)x.Counts[i] / x.Count, pj = (double)x.Counts[j] / x.Count;
        return new SummaryFunction
        {
            Kind = FunctionKind.MarkConnect,
            R = r,
            Theo = r.Select(_ => pi * pj).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = x.Counts[i],
            Intensity = x.Intensity(i),
            Bandwidth = bw,
        };
    }

    /// <summary>bw.nrd0 de R: 0,9 · min(sd, IQR/1,34) · n^(−1/5).</summary>
    public static double Nrd0(IReadOnlyList<double> values)
    {
        int n = values.Count;
        if (n < 2) throw new InvalidOperationException("Se necesitan al menos 2 pares de puntos para elegir el ancho de banda.");
        double mean = values.Average();
        double sd = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (n - 1));
        var sorted = values.ToArray();
        Array.Sort(sorted);
        double iqr = Quantile7(sorted, 0.75) - Quantile7(sorted, 0.25);
        double lo = Math.Min(sd, iqr / 1.34);
        if (!(lo > 0)) lo = sd > 0 ? sd : Math.Abs(values[0]) > 0 ? Math.Abs(values[0]) : 1;
        return 0.9 * lo * Math.Pow(n, -0.2);
    }

    /// <summary>Cuantil de tipo 7 de R sobre valores ordenados.</summary>
    private static double Quantile7(double[] sorted, double p)
    {
        double h = (sorted.Length - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    #endregion
}

/// <summary>
/// Pares ordenados (i, j), i ≠ j, a distancia ≤ <see cref="MaxDistance"/> de un patrón, con sus pesos de borde.
/// En el etiquetado aleatorio las ubicaciones no cambian, así que los pares y sus pesos se calculan una sola vez
/// y cada simulación solo vuelve a filtrar por tipo.
/// </summary>
internal sealed class MarkedPairCache
{
    private readonly Lazy<double[]> _iso, _trans, _boundary;
    private readonly Dictionary<double, double[]> _denominators = new();
    private readonly Dictionary<double, double> _bandwidths = new();

    private MarkedPairCache(PointPattern pattern, double maxDistance, SecondOrder.Pair[] pairs)
    {
        Pattern = pattern;
        MaxDistance = maxDistance;
        I = pairs.Select(p => p.I).ToArray();
        J = pairs.Select(p => p.J).ToArray();
        D = pairs.Select(p => p.D).ToArray();
        var w = pattern.Window;
        _boundary = new Lazy<double[]>(() => pattern.Points.AsParallel().AsOrdered().Select(w.DistanceToBoundary).ToArray());
        _iso = new Lazy<double[]>(() =>
        {
            var bd = Boundary;
            var wt = new double[pairs.Length];
            Parallel.For(0, pairs.Length, k => wt[k] = SecondOrder.RipleyWeight(w, pattern.Points[pairs[k].I], pairs[k].D, bd[pairs[k].I]));
            return wt;
        });
        _trans = new Lazy<double[]>(() =>
        {
            var wt = new double[pairs.Length];
            Parallel.For(0, pairs.Length, k => wt[k] = SecondOrder.TranslationWeight(w, pairs[k].Dx, pairs[k].Dy));
            return wt;
        });
    }

    public static MarkedPairCache Build(PointPattern pattern, double maxDistance) =>
        new(pattern, maxDistance, SecondOrder.ClosePairs(pattern.Points, pattern.Points, sameSet: true, maxDistance));

    public PointPattern Pattern { get; }
    public double MaxDistance { get; }
    public int[] I { get; }
    public int[] J { get; }
    public double[] D { get; }
    /// <summary>Distancia al borde de cada punto del patrón.</summary>
    public double[] Boundary => _boundary.Value;
    public double[] Isotropic => _iso.Value;
    public double[] Translation => _trans.Value;

    /// <summary>Pares con el primero de tipo i y el segundo de tipo j (cualquiera si j &lt; 0), a distancia ≤ <paramref name="max"/>.</summary>
    public int[] Select(int[] marks, int i, int j, double max)
    {
        var list = new List<int>();
        for (int k = 0; k < D.Length; k++)
            if (D[k] <= max && marks[I[k]] == i && (j < 0 || marks[J[k]] == j)) list.Add(k);
        return list.ToArray();
    }

    /// <summary>Todos los pares a distancia ≤ <paramref name="max"/>.</summary>
    public int[] Within(double max)
    {
        var list = new List<int>(D.Length);
        for (int k = 0; k < D.Length; k++) if (D[k] <= max) list.Add(k);
        return list.ToArray();
    }

    /// <summary>bw.nrd0 de las distancias de todos los pares hasta <paramref name="max"/> (no depende de las marcas).</summary>
    public double Nrd0(double max)
    {
        lock (_bandwidths)
        {
            if (!_bandwidths.TryGetValue(max, out double bw))
                _bandwidths[max] = bw = CrossFunctions.Nrd0(Within(max).Select(k => D[k]).ToArray());
            return bw;
        }
    }

    /// <summary>Suma gaussiana de todos los pares (denominador de p_ij), guardada porque no depende de las marcas.</summary>
    public double[] GaussianSum(int[] all, double[]? weights, double[] r, double bw, EdgeCorrectionKind correction)
    {
        double key = HashCode.Combine(r.Length, r[^1], bw, correction);
        lock (_denominators)
        {
            if (_denominators.TryGetValue(key, out var v)) return v;
        }
        var s = GaussianSmoother.Sum(all.Select(k => D[k]).ToArray(), weights == null ? null : all.Select(k => weights[k]).ToArray(), r, bw);
        lock (_denominators) _denominators[key] = s;
        return s;
    }
}

/// <summary>Sumas Σₖ wₖ exp(−(r − dₖ)²/(2b²)) en r igualmente espaciados, exactas (sin binning ni FFT).</summary>
internal static class GaussianSmoother
{
    public static double[] Sum(double[] d, double[]? weights, double[] r, double bw)
    {
        int nr = r.Length;
        double step = r[1] - r[0];
        double cut = 10 * bw; // exp(−50): despreciable
        double a = 1 / (2 * bw * bw);
        double ratio = Math.Exp(-step * step / (bw * bw)); // cociente de cocientes sucesivos
        // Bloques fijos sumados en orden: el resultado no depende de los hilos (envolventes reproducibles).
        int chunk = Math.Max(2048, d.Length / (4 * Environment.ProcessorCount) + 1);
        int nchunks = (d.Length + chunk - 1) / chunk;
        var parts = new double[nchunks][];
        Parallel.For(0, nchunks, ci =>
        {
            var y = new double[nr];
            int end = Math.Min(d.Length, (ci + 1) * chunk);
            for (int k = ci * chunk; k < end; k++)
            {
                double dk = d[k], wk = weights?[k] ?? 1;
                int lo = Math.Max(0, (int)Math.Ceiling((dk - cut - r[0]) / step));
                int hi = Math.Min(nr - 1, (int)Math.Floor((dk + cut - r[0]) / step));
                if (lo > hi) continue;
                // e_{t+1} = e_t·q_t, q_{t+1} = q_t·exp(−Δ²/b²): dos multiplicaciones por r en vez de una exp.
                double u = r[lo] - dk;
                double e = Math.Exp(-a * u * u);
                double q = Math.Exp(-a * (2 * u * step + step * step));
                for (int t = lo; t <= hi; t++)
                {
                    y[t] += wk * e;
                    e *= q;
                    q *= ratio;
                }
            }
            parts[ci] = y;
        });
        var total = new double[nr];
        foreach (var y in parts)
            for (int t = 0; t < nr; t++) total[t] += y[t];        return total;
    }
}
