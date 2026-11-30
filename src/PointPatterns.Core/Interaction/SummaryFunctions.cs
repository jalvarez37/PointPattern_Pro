using PointPatterns.Geometry;
using PointPatterns.Spatial;

namespace PointPatterns.Interaction;

/// <summary>
/// Estimadores de las funciones resumen K, L, g, G, F y J con sus correcciones de borde
/// (Baddeley, Rubak y Turner 2015, cap. 7 y 8). Reproducen a spatstat 3.5 en la malla de r y en la forma
/// de contar por intervalo, así que los resultados coinciden con los de R número a número.
/// </summary>
public static class SummaryFunctions
{
    /// <summary>Peso máximo de una corrección de borde (maxedgewt de spatstat).</summary>
    public const double MaxEdgeWeight = 100;

    /// <summary>Calcula la función pedida.</summary>
    public static SummaryFunction Compute(FunctionKind kind, PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        return kind switch
        {
            FunctionKind.K => K(x, options),
            FunctionKind.L => L(x, options),
            FunctionKind.Pcf => Pcf(x, options),
            FunctionKind.G => G(x, options),
            FunctionKind.F => F(x, options),
            FunctionKind.J => J(x, options),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>Correcciones disponibles para cada función, la preferida primero.</summary>
    public static EdgeCorrectionKind[] AvailableCorrections(FunctionKind kind) => kind switch
    {
        FunctionKind.K or FunctionKind.L => new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate, EdgeCorrectionKind.Border, EdgeCorrectionKind.None },
        FunctionKind.Pcf => new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate, EdgeCorrectionKind.None },
        _ => new[] { EdgeCorrectionKind.KaplanMeier, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.None },
    };

    /// <summary>
    /// r máximo por defecto (rmax.rule de spatstat): para K, L y g, el menor entre ¼ del lado menor de la
    /// ventana y √(1000/(πλ)); para G, F y J, el menor entre la mitad del diámetro del rectángulo envolvente
    /// y √(ln(10⁵)/(πλ)), donde la función teórica ya casi llegó a 1.
    /// </summary>
    public static double DefaultRMax(FunctionKind kind, Window w, double lambda) => kind switch
    {
        FunctionKind.K or FunctionKind.L or FunctionKind.Pcf => Math.Min(w.ShortSide / 4, Math.Sqrt(1000 / (Math.PI * lambda))),
        _ => Math.Min(w.FrameDiameter / 2, Math.Sqrt(Math.Log(1e5) / (Math.PI * lambda))),
    };

    /// <summary>Malla de r que usará la función (la de spatstat si no se dan valores de r).</summary>
    public static DistanceBreaks Breaks(FunctionKind kind, PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        if (options.R != null) return DistanceBreaks.FromR(options.R);
        double rmax = options.RMax ?? DefaultRMax(kind, x.Window, x.Intensity);
        if (kind == FunctionKind.F)
        {
            var b = x.Window.Bounds;
            int npix = options.FGridSize;
            return DistanceBreaks.Default(rmax, Math.Min(b.Width / npix, b.Height / npix));
        }
        return DistanceBreaks.Default(rmax);
    }

    internal static EdgeCorrectionKind[] Corrections(FunctionKind kind, SummaryFunctionOptions o)
    {
        var available = AvailableCorrections(kind);
        var wanted = o.Corrections ?? available;
        var result = available.Where(wanted.Contains).ToArray();
        if (result.Length == 0)
            throw new ArgumentException($"Ninguna de las correcciones pedidas se aplica a la función {kind}.");
        return result;
    }

    private static void RequirePoints(PointPattern x, int min = 2)
    {
        if (x.Count < min) throw new InvalidOperationException($"Se necesitan al menos {min} puntos.");
    }

    #region K y L

    /// <summary>K de Ripley: K̂(r) = |W| / (n(n−1)) Σᵢ Σⱼ≠ᵢ 1{dᵢⱼ ≤ r} eᵢⱼ.</summary>
    public static SummaryFunction K(PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        RequirePoints(x);
        var breaks = Breaks(FunctionKind.K, x, options);
        var corrections = Corrections(FunctionKind.K, options);
        var est = SecondOrder.K(x.Points, x.Points, sameSet: true, x.Window, breaks, corrections);
        return new SummaryFunction
        {
            Kind = FunctionKind.K,
            R = breaks.R,
            Theo = breaks.R.Select(r => Math.PI * r * r).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = x.Count,
            Intensity = x.Intensity,
        };
    }

    /// <summary>L(r) = √(K(r)/π); bajo CSR, L(r) = r.</summary>
    public static SummaryFunction L(PointPattern x, SummaryFunctionOptions? options = null)
    {
        var k = K(x, options);
        return KToL(k);
    }

    /// <summary>Transforma K en L.</summary>
    public static SummaryFunction KToL(SummaryFunction k) => k with
    {
        Kind = FunctionKind.L,
        Theo = k.R.ToArray(),
        Estimates = k.Estimates.ToDictionary(kv => kv.Key, kv => kv.Value.Select(v => Math.Sqrt(v / Math.PI)).ToArray()),
    };

    #endregion

    #region g(r)

    /// <summary>
    /// Función de correlación de pares: ĝ(r) = Σᵢ Σⱼ≠ᵢ k_h(r − dᵢⱼ) eᵢⱼ / (2π r n(n−1)/|W|), con kernel de
    /// Epanechnikov de semiancho h = 0,15/√λ (regla de Stoyan) y suma exacta (sin FFT).
    /// </summary>
    public static SummaryFunction Pcf(PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        RequirePoints(x);
        var breaks = Breaks(FunctionKind.Pcf, x, options);
        var r = breaks.R;
        double step = r[1] - r[0];
        for (int i = 2; i < r.Length; i++)
            if (Math.Abs(r[i] - r[i - 1] - step) > 1e-9 * step)
                throw new ArgumentException("Para g(r) los valores de r deben estar igualmente espaciados.");
        var corrections = Corrections(FunctionKind.Pcf, options);
        double h = options.PcfBandwidth ?? options.Stoyan / Math.Sqrt(x.Intensity);
        var est = SecondOrder.Pcf(x.Points, x.Points, sameSet: true, x.Window, r, h, options.PcfZeroCorrection, corrections);
        return new SummaryFunction
        {
            Kind = FunctionKind.Pcf,
            R = r,
            Theo = r.Select(_ => 1.0).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = x.Count,
            Intensity = x.Intensity,
            Bandwidth = h,
        };
    }

    #endregion

    #region G, F y J

    /// <summary>G(r): proporción de puntos cuyo vecino más cercano está a distancia ≤ r.</summary>
    public static SummaryFunction G(PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        RequirePoints(x);
        var breaks = Breaks(FunctionKind.G, x, options);
        return G(x, breaks, Corrections(FunctionKind.G, options));
    }

    private static SummaryFunction G(PointPattern x, DistanceBreaks breaks, EdgeCorrectionKind[] corrections)
    {
        var tree = x.Tree;
        var nnd = new double[x.Count];
        var bd = new double[x.Count];
        Parallel.For(0, x.Count, i =>
        {
            nnd[i] = tree.NearestNeighbour(i).Distance;
            bd[i] = x.Window.DistanceToBoundary(x.Points[i]);
        });
        return new SummaryFunction
        {
            Kind = FunctionKind.G,
            R = breaks.R,
            Theo = PoissonEmptySpace(breaks.R, x.Intensity),
            Estimates = Censored(breaks, nnd, bd, corrections),
            Preferred = corrections[0],
            Count = x.Count,
            Intensity = x.Intensity,
        };
    }

    /// <summary>
    /// F(r): proporción de la ventana a distancia ≤ r de algún punto. Se evalúa en los centros de una grilla
    /// de píxeles sobre el rectángulo envolvente (128 × 128 por defecto, como spatstat), con las distancias
    /// exactas de cada centro al punto más cercano y al borde.
    /// </summary>
    public static SummaryFunction F(PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        RequirePoints(x, 1);
        var breaks = Breaks(FunctionKind.F, x, options);
        return F(x, breaks, Corrections(FunctionKind.F, options), options.FGridSize);
    }

    private static SummaryFunction F(PointPattern x, DistanceBreaks breaks, EdgeCorrectionKind[] corrections, int npix)
    {
        var (dist, bd) = EmptySpaceDistances(x, npix);
        return new SummaryFunction
        {
            Kind = FunctionKind.F,
            R = breaks.R,
            Theo = PoissonEmptySpace(breaks.R, x.Intensity),
            Estimates = Censored(breaks, dist, bd, corrections),
            Preferred = corrections[0],
            Count = x.Count,
            Intensity = x.Intensity,
        };
    }

    /// <summary>Distancias de los centros de píxel dentro de la ventana al punto más cercano y al borde.</summary>
    internal static (double[] Distance, double[] Boundary) EmptySpaceDistances(PointPattern x, int npix)
    {
        var w = x.Window;
        var b = w.Bounds;
        double xstep = b.Width / npix, ystep = b.Height / npix;
        var tree = x.Tree;
        var rows = new (List<double> D, List<double> B)[npix];
        Parallel.For(0, npix, row =>
        {
            var dl = new List<double>(npix);
            var bl = new List<double>(npix);
            double py = b.MinY + (row + 0.5) * ystep;
            for (int col = 0; col < npix; col++)
            {
                var p = new Point2D(b.MinX + (col + 0.5) * xstep, py);
                if (!w.Contains(p)) continue;
                dl.Add(tree.Nearest(p).Distance);
                bl.Add(w.DistanceToBoundary(p));
            }
            rows[row] = (dl, bl);
        });
        return (rows.SelectMany(r => r.D).ToArray(), rows.SelectMany(r => r.B).ToArray());
    }

    /// <summary>J(r) = (1 − G(r)) / (1 − F(r)), con G y F en la misma malla y la misma corrección.</summary>
    public static SummaryFunction J(PointPattern x, SummaryFunctionOptions? options = null)
    {
        options ??= new SummaryFunctionOptions();
        RequirePoints(x);
        var breaks = Breaks(FunctionKind.J, x, options);
        var corrections = Corrections(FunctionKind.J, options);
        var g = G(x, breaks, corrections);
        var f = F(x, breaks, corrections, options.FGridSize);
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
        {
            var gv = g[c];
            var fv = f[c];
            est[c] = gv.Select((v, i) =>
            {
                double a = 1 - v, d = 1 - fv[i];
                return d == 0 ? double.NaN : a / d;
            }).ToArray();
        }
        return new SummaryFunction
        {
            Kind = FunctionKind.J,
            R = breaks.R,
            Theo = breaks.R.Select(_ => 1.0).ToArray(),
            Estimates = est,
            Preferred = corrections[0],
            Count = x.Count,
            Intensity = x.Intensity,
        };
    }

    internal static double[] PoissonEmptySpace(double[] r, double lambda) =>
        r.Select(v => 1 - Math.Exp(-lambda * Math.PI * v * v)).ToArray();

    /// <summary>Estimadores sin corrección, de borde reducido y de Kaplan-Meier para distancias censuradas por el borde.</summary>
    internal static Dictionary<EdgeCorrectionKind, double[]> Censored(DistanceBreaks breaks, double[] dist, double[] bd,
                                                                     EdgeCorrectionKind[] corrections)
    {
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        if (corrections.Contains(EdgeCorrectionKind.None))
            est[EdgeCorrectionKind.None] = breaks.CumulativeFraction(dist);
        if (corrections.Contains(EdgeCorrectionKind.KaplanMeier) || corrections.Contains(EdgeCorrectionKind.ReducedSample))
        {
            var o = new double[dist.Length];
            var d = new bool[dist.Length];
            for (int i = 0; i < dist.Length; i++)
            {
                o[i] = Math.Min(dist[i], bd[i]);
                d[i] = dist[i] <= bd[i];
            }
            var (km, rs) = breaks.KaplanMeierReducedSample(o, bd, d);
            if (corrections.Contains(EdgeCorrectionKind.KaplanMeier)) est[EdgeCorrectionKind.KaplanMeier] = km;
            if (corrections.Contains(EdgeCorrectionKind.ReducedSample)) est[EdgeCorrectionKind.ReducedSample] = rs;
        }
        return est;
    }

    #endregion
}

/// <summary>
/// Núcleo de los estimadores de segundo orden sobre pares (i, j) con i en un conjunto y j en otro.
/// Con <c>sameSet</c> se excluye i = j (función univariada); sin él sirve para las funciones cruzadas
/// entre dos tipos de puntos de los patrones marcados.
/// </summary>
internal static class SecondOrder
{
    internal readonly record struct Pair(int I, int J, double Dx, double Dy, double D);

    /// <summary>Pares a distancia ≤ <paramref name="rmax"/>, en los dos órdenes (i, j) y (j, i).</summary>
    internal static Pair[] ClosePairs(IReadOnlyList<Point2D> from, IReadOnlyList<Point2D> to, bool sameSet, double rmax)
    {
        var tree = new KdTree(to);
        var lists = new List<Pair>[from.Count];
        Parallel.For(0, from.Count, i =>
        {
            var list = new List<Pair>();
            var p = from[i];
            tree.Radius(p, rmax, (j, d2) =>
            {
                if (sameSet && j == i) return;
                var q = to[j];
                double dx = q.X - p.X, dy = q.Y - p.Y;
                list.Add(new Pair(i, j, dx, dy, Math.Sqrt(dx * dx + dy * dy)));
            });
            lists[i] = list;
        });
        return lists.SelectMany(l => l).ToArray();
    }

    /// <summary>Peso isotrópico de Ripley: 2π / ángulo de la circunferencia de radio d en xᵢ dentro de W.</summary>
    internal static double RipleyWeight(Window w, Point2D center, double d, double boundaryDistance)
    {
        if (d <= boundaryDistance) return 1;
        double angle = w.InteriorAngle(center, d);
        double weight = angle > 0 ? 2 * Math.PI / angle : double.PositiveInfinity;
        return Math.Clamp(weight, 1, SummaryFunctions.MaxEdgeWeight);
    }

    /// <summary>Peso de traslación: |W| / |W ∩ (W + v)|, recortado a 100.</summary>
    internal static double TranslationWeight(Window w, double dx, double dy)
    {
        double overlap = w.OverlapWithShift(dx, dy);
        double weight = overlap > 0 ? w.Area / overlap : double.PositiveInfinity;
        return Math.Min(weight, SummaryFunctions.MaxEdgeWeight);
    }

    internal static Dictionary<EdgeCorrectionKind, double[]> K(IReadOnlyList<Point2D> from, IReadOnlyList<Point2D> to, bool sameSet,
                                                              Window w, DistanceBreaks breaks, EdgeCorrectionKind[] corrections)
    {
        double area = w.Area;
        int nFrom = from.Count, nTo = to.Count;
        double pairsPerArea = (double)nFrom * (sameSet ? nTo - 1 : nTo) / area; // λ2·|W|
        double lambdaTo = nTo / area; // spatstat divide el borde por λ = n/|W| (no (n−1)/|W|)
        var pairs = ClosePairs(from, to, sameSet, breaks.Max);
        var d = pairs.Select(p => p.D).ToArray();
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        var bd = corrections.Any(c => c is EdgeCorrectionKind.Border or EdgeCorrectionKind.Isotropic)
            ? from.AsParallel().AsOrdered().Select(w.DistanceToBoundary).ToArray()
            : null;

        double[] Cumulative(double[]? weights)
        {
            var h = breaks.Histogram(d, weights);
            var k = new double[h.Length];
            double s = 0;
            for (int i = 0; i < h.Length; i++) { s += h[i]; k[i] = s / pairsPerArea; }
            return k;
        }

        void Truncate(double[] k)
        {
            double h = w.BoundingRadius;
            for (int i = 0; i < k.Length; i++) if (breaks.R[i] >= h) k[i] = double.NaN;
        }

        foreach (var c in corrections)
        {
            switch (c)
            {
                case EdgeCorrectionKind.None:
                    est[c] = Cumulative(null);
                    break;
                case EdgeCorrectionKind.Isotropic:
                {
                    var wt = new double[pairs.Length];
                    Parallel.For(0, pairs.Length, k =>
                    {
                        var p = pairs[k];
                        wt[k] = RipleyWeight(w, from[p.I], p.D, bd![p.I]);
                    });
                    var v = Cumulative(wt);
                    Truncate(v);
                    est[c] = v;
                    break;
                }
                case EdgeCorrectionKind.Translate:
                {
                    var wt = new double[pairs.Length];
                    Parallel.For(0, pairs.Length, k => wt[k] = TranslationWeight(w, pairs[k].Dx, pairs[k].Dy));
                    var v = Cumulative(wt);
                    Truncate(v);
                    est[c] = v;
                    break;
                }
                case EdgeCorrectionKind.Border when w.IsRectangle:
                {
                    // Krect de spatstat (rectángulos): pares con dᵢⱼ ≤ r y bᵢ ≥ r, sobre los puntos con bᵢ ≥ r.
                    // Cada par cuenta en los r de [dᵢⱼ, bᵢ]; se acumula con un arreglo de diferencias.
                    var r = breaks.R;
                    int nr = r.Length;
                    var numDiff = new double[nr + 1];
                    var denDiff = new double[nr + 1];
                    int LastAtMost(double v)
                    {
                        int idx = Array.BinarySearch(r, v);
                        if (idx < 0) idx = ~idx - 1;
                        else while (idx + 1 < nr && r[idx + 1] <= v) idx++;
                        return idx;
                    }
                    int FirstAtLeast(double v)
                    {
                        int idx = Array.BinarySearch(r, v);
                        if (idx < 0) return ~idx;
                        while (idx > 0 && r[idx - 1] >= v) idx--;
                        return idx;
                    }
                    foreach (double b in bd!)
                    {
                        int last = LastAtMost(b);
                        if (last < 0) continue;
                        denDiff[0]++;
                        denDiff[last + 1]--;
                    }
                    foreach (var p in pairs)
                    {
                        int first = FirstAtLeast(p.D);
                        int last = LastAtMost(bd![p.I]);
                        if (first > last) continue;
                        numDiff[first]++;
                        numDiff[last + 1]--;
                    }
                    var v = new double[nr];
                    double num = 0, den = 0;
                    for (int i = 0; i < nr; i++)
                    {
                        num += numDiff[i];
                        den += denDiff[i];
                        v[i] = num / (lambdaTo * den);
                    }
                    est[c] = v;
                    break;
                }
                case EdgeCorrectionKind.Border:
                    // Kount de spatstat: pares no censurados (dᵢⱼ ≤ bᵢ) y puntos con bᵢ ≥ r.
                    est[c] = BorderKount(breaks, d, pairs.Select(p => bd![p.I]).ToArray(), bd!, lambdaTo);
                    break;
            }
        }
        return est;
    }

    internal static Dictionary<EdgeCorrectionKind, double[]> Pcf(IReadOnlyList<Point2D> from, IReadOnlyList<Point2D> to, bool sameSet,
                                                                Window w, double[] r, double h, PcfZeroCorrection zero,
                                                                EdgeCorrectionKind[] corrections)
    {
        double area = w.Area;
        double pairsPerArea = (double)from.Count * (sameSet ? to.Count - 1 : to.Count) / area;
        var pairs = ClosePairs(from, to, sameSet, r[^1] + h);
        var bd = corrections.Contains(EdgeCorrectionKind.Isotropic)
            ? from.AsParallel().AsOrdered().Select(w.DistanceToBoundary).ToArray()
            : null;

        var zeroWeight = ZeroWeights(pairs.Select(p => p.D).ToArray(), h, zero);

        var d = pairs.Select(p => p.D).ToArray();
        double[] Smooth(double[] edge) => SmoothPcf(d, edge, zeroWeight, r, h, pairsPerArea);

        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
        {
            var wt = new double[pairs.Length];
            switch (c)
            {
                case EdgeCorrectionKind.None:
                    Array.Fill(wt, 1.0);
                    break;
                case EdgeCorrectionKind.Isotropic:
                    Parallel.For(0, pairs.Length, k => wt[k] = RipleyWeight(w, from[pairs[k].I], pairs[k].D, bd![pairs[k].I]));
                    break;
                case EdgeCorrectionKind.Translate:
                    Parallel.For(0, pairs.Length, k => wt[k] = TranslationWeight(w, pairs[k].Dx, pairs[k].Dy));
                    break;
                default:
                    continue;
            }
            est[c] = Smooth(wt);
        }
        return est;
    }

    /// <summary>Corrección cerca de 0: el kernel de un par a distancia d &lt; h pierde la masa que cae en r &lt; 0.</summary>
    internal static double[] ZeroWeights(double[] d, double h, PcfZeroCorrection zero)
    {
        var zw = new double[d.Length];
        for (int k = 0; k < d.Length; k++)
        {
            double t = d[k] / h;
            zw[k] = zero == PcfZeroCorrection.Weighted && t <= 1 ? 1 / (0.5 + 0.75 * (t - t * t * t / 3)) : 1;
        }
        return zw;
    }

    /// <summary>
    /// ĝ(r) = Σ k_h(r − dₖ) wₖ / (2π r · pares/|W|) con kernel de Epanechnikov de semiancho h, en r igualmente
    /// espaciados. Cada par solo aporta a los r a menos de h de su distancia.
    /// </summary>
    internal static double[] SmoothPcf(double[] d, double[] edge, double[]? zeroWeight, double[] r, double h, double pairsPerArea)
    {
        double step = r[1] - r[0];
        var y = new double[r.Length];
        for (int k = 0; k < d.Length; k++)
        {
            double dk = d[k];
            int lo = Math.Max(0, (int)Math.Floor((dk - h) / step) - 1);
            int hi = Math.Min(r.Length - 1, (int)Math.Ceiling((dk + h) / step) + 1);
            double wk = edge[k] * (zeroWeight?[k] ?? 1) * 0.75;
            for (int i = lo; i <= hi; i++)
            {
                double u = (r[i] - dk) / h;
                if (u <= -1 || u >= 1) continue;
                y[i] += wk * (1 - u * u);
            }
        }
        var g = new double[r.Length];
        for (int i = 0; i < r.Length; i++) g[i] = y[i] / h / (2 * Math.PI * r[i] * pairsPerArea);
        return g;
    }

    /// <summary>
    /// Kount de spatstat (estimador de borde de K por muestra reducida): pares no censurados (dᵢⱼ ≤ bᵢ) en el
    /// numerador y puntos con bᵢ ≥ r en el denominador. <paramref name="lambdaTo"/> es la intensidad del segundo tipo.
    /// </summary>
    internal static double[] BorderKount(DistanceBreaks breaks, IReadOnlyList<double> pairD, IReadOnlyList<double> pairB,
                                         IReadOnlyList<double> bdFrom, double lambdaTo)
    {
        var dU = new List<double>();
        var bU = new List<double>();
        for (int k = 0; k < pairD.Count; k++)
        {
            if (pairD[k] > pairB[k]) continue;
            dU.Add(pairD[k]);
            bU.Add(pairB[k]);
        }
        var nco = breaks.Histogram(dU);
        var ncc = breaks.Histogram(bU);
        var cen = breaks.Histogram(bdFrom, null, out _);
        double maxCut = breaks.Cuts[^1];
        double upper = bdFrom.Count(b => b > maxCut);
        DistanceBreaks.ReducedSample(nco, cen, ncc, upper, out var num, out var den);
        return num.Select((v, i) => v / (lambdaTo * den[i])).ToArray();
    }
}
