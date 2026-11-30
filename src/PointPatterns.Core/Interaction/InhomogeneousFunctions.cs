using PointPatterns.Geometry;

namespace PointPatterns.Interaction;

/// <summary>
/// K, L y g inhomogéneas (Baddeley, Møller y Waagepetersen 2000): cada par se pondera por 1/(λ(xᵢ)λ(xⱼ)),
/// con λ estimada, por ejemplo, por un modelo de Poisson ajustado. Para un proceso de Poisson con esa
/// intensidad, K_inhom(r) = πr², L_inhom(r) = r y g_inhom(r) = 1, así que estas funciones separan la
/// interacción entre puntos de la variación espacial de la intensidad.
/// </summary>
public static class InhomogeneousFunctions
{
    /// <summary>Correcciones disponibles (la preferida primero).</summary>
    public static EdgeCorrectionKind[] AvailableCorrections(FunctionKind kind) => kind == FunctionKind.Pcf
        ? new[] { EdgeCorrectionKind.Translate, EdgeCorrectionKind.Isotropic }
        : new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate, EdgeCorrectionKind.None };

    /// <summary>
    /// Denominador: |W|, o con renormalización (renormalise = TRUE de spatstat, normpower = 1) Σ 1/λ(xᵢ), que
    /// corrige un error de escala en λ (con λ exacta ambos coinciden en promedio).
    /// </summary>
    public static double Denominator(Window w, IReadOnlyList<double> lambda, bool renormalise) =>
        renormalise ? lambda.Sum(l => 1 / l) : w.Area;

    /// <summary>K inhomogénea: K̂(r) = Σᵢ Σⱼ≠ᵢ 1{dᵢⱼ ≤ r} eᵢⱼ / (λ(xᵢ)λ(xⱼ)) / D.</summary>
    public static SummaryFunction K(PointPattern x, IReadOnlyList<double> lambda, SummaryFunctionOptions? options = null, bool renormalise = true)
    {
        options ??= new SummaryFunctionOptions();
        Check(x, lambda);
        var breaks = SummaryFunctions.Breaks(FunctionKind.K, x, options);
        var corrections = Corrections(FunctionKind.K, options);
        var w = x.Window;
        double denom = Denominator(w, lambda, renormalise);
        var pairs = SecondOrder.ClosePairs(x.Points, x.Points, true, breaks.Max);
        var d = pairs.Select(p => p.D).ToArray();
        var bd = corrections.Contains(EdgeCorrectionKind.Isotropic)
            ? x.Points.AsParallel().AsOrdered().Select(w.DistanceToBoundary).ToArray()
            : null;
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
        {
            var wt = EdgeWeights(c, pairs, x, bd, lambda);
            var k = CumulativeAtMost(d, wt, breaks.R, denom);
            if (c != EdgeCorrectionKind.None)
            {
                double rb = w.BoundingRadius;
                for (int i = 0; i < k.Length; i++) if (breaks.R[i] >= rb) k[i] = double.NaN;
            }
            est[c] = k;
        }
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

    /// <summary>L inhomogénea: √(K_inhom/π).</summary>
    public static SummaryFunction L(PointPattern x, IReadOnlyList<double> lambda, SummaryFunctionOptions? options = null, bool renormalise = true) =>
        SummaryFunctions.KToL(K(x, lambda, options, renormalise));

    /// <summary>
    /// g inhomogénea: ĝ(r) = Σ k_h(r − dᵢⱼ) eᵢⱼ / (λ(xᵢ)λ(xⱼ)) / (2πr D), kernel de Epanechnikov con
    /// h = c/√(n/|W|) (regla de Stoyan con la intensidad media).
    /// </summary>
    public static SummaryFunction Pcf(PointPattern x, IReadOnlyList<double> lambda, SummaryFunctionOptions? options = null, bool renormalise = true)
    {
        options ??= new SummaryFunctionOptions();
        Check(x, lambda);
        var breaks = SummaryFunctions.Breaks(FunctionKind.Pcf, x, options);
        var r = breaks.R;
        var corrections = Corrections(FunctionKind.Pcf, options);
        var w = x.Window;
        double h = options.PcfBandwidth ?? options.Stoyan / Math.Sqrt(x.Intensity);
        double denom = Denominator(w, lambda, renormalise);
        var pairs = SecondOrder.ClosePairs(x.Points, x.Points, true, r[^1] + h);
        var d = pairs.Select(p => p.D).ToArray();
        var zero = SecondOrder.ZeroWeights(d, h, options.PcfZeroCorrection);
        var bd = corrections.Contains(EdgeCorrectionKind.Isotropic)
            ? x.Points.AsParallel().AsOrdered().Select(w.DistanceToBoundary).ToArray()
            : null;
        var est = new Dictionary<EdgeCorrectionKind, double[]>();
        foreach (var c in corrections)
            est[c] = SecondOrder.SmoothPcf(d, EdgeWeights(c, pairs, x, bd, lambda), zero, r, h, denom);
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

    /// <summary>Calcula K, L o g inhomogénea.</summary>
    public static SummaryFunction Compute(FunctionKind kind, PointPattern x, IReadOnlyList<double> lambda, SummaryFunctionOptions? options = null,
                                          bool renormalise = true) => kind switch
    {
        FunctionKind.K => K(x, lambda, options, renormalise),
        FunctionKind.L => L(x, lambda, options, renormalise),
        FunctionKind.Pcf => Pcf(x, lambda, options, renormalise),
        _ => throw new ArgumentException("Solo K, L y g tienen versión inhomogénea."),
    };

    /// <summary>
    /// Σ pesos de los pares con d ≤ r, comparando cada distancia con r exactamente (como Kinhom de spatstat;
    /// con coordenadas redondeadas hay muchos pares a distancia exactamente igual a un valor de r).
    /// </summary>
    private static double[] CumulativeAtMost(double[] d, double[] wt, double[] r, double denom)
    {
        var order = Enumerable.Range(0, d.Length).OrderBy(i => d[i]).ToArray();
        var k = new double[r.Length];
        double s = 0;
        int p = 0;
        for (int i = 0; i < r.Length; i++)
        {
            // closepairs de spatstat busca los pares a distancia < r máximo: en el último r el límite es estricto.
            bool last = i == r.Length - 1;
            while (p < order.Length && (last ? d[order[p]] < r[i] : d[order[p]] <= r[i])) s += wt[order[p++]];
            k[i] = s / denom;
        }
        return k;
    }

    private static double[] EdgeWeights(EdgeCorrectionKind c, SecondOrder.Pair[] pairs, PointPattern x, double[]? bd, IReadOnlyList<double> lambda)
    {
        var w = x.Window;
        var wt = new double[pairs.Length];
        Parallel.For(0, pairs.Length, k =>
        {
            var p = pairs[k];
            double e = c switch
            {
                EdgeCorrectionKind.Isotropic => SecondOrder.RipleyWeight(w, x.Points[p.I], p.D, bd![p.I]),
                EdgeCorrectionKind.Translate => SecondOrder.TranslationWeight(w, p.Dx, p.Dy),
                _ => 1.0,
            };
            wt[k] = e / (lambda[p.I] * lambda[p.J]);
        });
        return wt;
    }

    private static EdgeCorrectionKind[] Corrections(FunctionKind kind, SummaryFunctionOptions o)
    {
        var available = AvailableCorrections(kind);
        var wanted = o.Corrections ?? available;
        var result = available.Where(wanted.Contains).ToArray();
        if (result.Length == 0) throw new ArgumentException("Ninguna de las correcciones pedidas se aplica a la función inhomogénea.");
        return result;
    }

    private static void Check(PointPattern x, IReadOnlyList<double> lambda)
    {
        if (x.Count < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        if (lambda.Count != x.Count) throw new ArgumentException("Hace falta un valor de λ por punto.");
        for (int i = 0; i < lambda.Count; i++)
            if (!(lambda[i] > 0) || double.IsInfinity(lambda[i]))
                throw new InvalidOperationException("La intensidad ajustada debe ser positiva y finita en todos los puntos (¿alguna covariable sin valor en un punto?).");
    }
}
