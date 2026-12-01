using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Statistics;

namespace PointPatterns.Interaction;

/// <summary>Tipo de envolvente.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EnvelopeType
{
    /// <summary>Puntual: mínimo y máximo de las simulaciones en cada r. No es un test (se compara en muchos r).</summary>
    Pointwise,
    /// <summary>Global (de banda fija): teórica ± la mayor desviación simulada; es un test exacto de nivel rank/(nsim+1).</summary>
    Global,
}

/// <summary>Opciones de las envolventes Monte Carlo.</summary>
public sealed record EnvelopeOptions
{
    /// <summary>Número de simulaciones (el plan propone 199; spatstat usa 99 por defecto).</summary>
    public int Simulations { get; init; } = 199;
    /// <summary>Rango de los extremos: 1 = mínimo y máximo.</summary>
    public int Rank { get; init; } = 1;
    public EnvelopeType Type { get; init; } = EnvelopeType.Pointwise;
    /// <summary>Simular con el mismo número de puntos (proceso binomial) en vez de un número de Poisson.</summary>
    public bool FixedCount { get; init; }
    /// <summary>Semilla del generador; cada simulación usa una semilla derivada, así el resultado no depende de los hilos.</summary>
    public int Seed { get; init; } = 1;

    /// <summary>Nivel de significación: 2·rank/(nsim+1) por r en la puntual, rank/(nsim+1) en la global.</summary>
    public double Alpha => Type == EnvelopeType.Global ? (double)Rank / (Simulations + 1) : 2.0 * Rank / (Simulations + 1);
}

/// <summary>Una envolvente: función observada, teórica y límites inferior y superior en cada r.</summary>
public sealed record EnvelopeResult
{
    public required double[] R { get; init; }
    public required double[] Observed { get; init; }
    public required double[] Theo { get; init; }
    public required double[] Lower { get; init; }
    public required double[] Upper { get; init; }
    public required EnvelopeOptions Options { get; init; }
    /// <summary>
    /// Verdadero si la referencia de la envolvente global y de los tests es la función teórica (CSR). Falso
    /// cuando el modelo nulo no tiene una teórica exacta (p. ej. etiquetado aleatorio de marcas): la referencia
    /// es entonces la media de las simulaciones, como use.theory = FALSE en spatstat.
    /// </summary>
    public bool UsesTheory { get; init; } = true;
    /// <summary>Referencia en cada r: la teórica, o la media de las simulaciones si <see cref="UsesTheory"/> es falso.</summary>
    public double[]? Reference { get; init; }
    public double[] Center => Reference ?? Theo;
    /// <summary>Valores simulados [simulación][r]; se usan para los tests globales.</summary>
    [JsonIgnore] public double[][] Simulated { get; init; } = Array.Empty<double[]>();
}

/// <summary>Resultado de un test global (DCLF o MAD).</summary>
public sealed record GlobalTestResult(
    string Name, double Statistic, double PValue, int Rank, int Simulations, TestAlternative Alternative,
    double RMin, double RMax);

/// <summary>Hipótesis alternativa de un test global, en términos de la función (no del patrón).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestAlternative
{
    TwoSided,
    /// <summary>La función observada está por encima de la teórica.</summary>
    Greater,
    /// <summary>La función observada está por debajo de la teórica.</summary>
    Less,
}

/// <summary>
/// Envolventes Monte Carlo y tests globales (Baddeley, Rubak y Turner 2015, cap. 10). El simulador y la
/// función resumen se pasan como funciones, así que el mismo motor sirve para CSR, para el etiquetado
/// aleatorio de marcas y para modelos ajustados.
/// </summary>
public static class Envelopes
{
    /// <summary>Simulador de CSR en la ventana: Poisson con la intensidad observada, o binomial con n fijo.</summary>
    public static Func<Random, PointPattern> Csr(PointPattern x, bool fixedCount)
    {
        var w = x.Window;
        double mean = x.Count;
        int n = x.Count;
        return rng => new PointPattern(UniformPoints(w, fixedCount ? n : Poisson(rng, mean), rng), w);
    }

    /// <summary>n puntos uniformes en la ventana, por rechazo en el rectángulo envolvente.</summary>
    public static List<Point2D> UniformPoints(Window w, int n, Random rng)
    {
        var b = w.Bounds;
        var pts = new List<Point2D>(n);
        while (pts.Count < n)
        {
            var p = new Point2D(b.MinX + rng.NextDouble() * b.Width, b.MinY + rng.NextDouble() * b.Height);
            if (w.Contains(p)) pts.Add(p);
        }
        return pts;
    }

    /// <summary>Número aleatorio de Poisson (multiplicación de Knuth para medias chicas, PTRS de Hörmann para grandes).</summary>
    public static int Poisson(Random rng, double mean)
    {
        if (mean <= 0) return 0;
        if (mean < 30)
        {
            double l = Math.Exp(-mean), p = 1;
            int k = 0;
            do { k++; p *= rng.NextDouble(); } while (p > l);
            return k - 1;
        }
        double slam = Math.Sqrt(mean), loglam = Math.Log(mean);
        double b = 0.931 + 2.53 * slam, a = -0.059 + 0.02483 * b;
        double invalpha = 1.1239 + 1.1328 / (b - 3.4), vr = 0.9277 - 3.6224 / (b - 2);
        while (true)
        {
            double u = rng.NextDouble() - 0.5, v = rng.NextDouble();
            double us = 0.5 - Math.Abs(u);
            int k = (int)Math.Floor((2 * a / us + b) * u + mean + 0.43);
            if (us >= 0.07 && v <= vr) return k;
            if (k < 0 || (us < 0.013 && v > us)) continue;
            if (Math.Log(v) + Math.Log(invalpha) - Math.Log(a / (us * us) + b) <=
                -mean + k * loglam - SpecialFunctions.LogGamma(k + 1))
                return k;
        }
    }

    /// <summary>Semilla derivada para la simulación i (SplitMix64), independiente del orden de los hilos.</summary>
    public static int SeedFor(int seed, int index)
    {
        ulong z = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(index + 1) * 0xBF58476D1CE4E5B9UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (int)(z & 0x7FFFFFFF);
    }

    /// <summary>
    /// Simula <see cref="EnvelopeOptions.Simulations"/> patrones y evalúa en cada uno la estadística, en paralelo.
    /// </summary>
    public static double[][] Simulate<T>(Func<Random, T> simulate, Func<T, double[]> statistic,
                                      EnvelopeOptions options, CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        int nsim = options.Simulations;
        if (nsim < 1) throw new ArgumentException("Se necesita al menos una simulación.");
        var result = new double[nsim][];
        int done = 0;
        Parallel.For(0, nsim, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            var rng = new Random(SeedFor(options.Seed, i));
            var y = simulate(rng);
            result[i] = statistic(y);
            int d = Interlocked.Increment(ref done);
            progress?.Report(d);
        });
        return result;
    }

    /// <summary>Envolvente de la función observada a partir de las funciones simuladas (envelope de spatstat con use.theory).</summary>
    public static EnvelopeResult FromSimulations(double[] r, double[] observed, double[] theo, double[][] sims, EnvelopeOptions options) =>
        FromSimulations(r, observed, theo, sims, options, useTheory: true, meanSims: null);

    /// <summary>
    /// Envolvente sin función teórica (use.theory = FALSE de spatstat): la referencia es la media de las
    /// simulaciones. La envolvente global usa, como spatstat, un segundo grupo de simulaciones
    /// (<paramref name="meanSims"/>) para estimar esa media sin sesgar la banda; la puntual no la necesita.
    /// </summary>
    public static EnvelopeResult FromSimulations(double[] r, double[] observed, double[] theo, double[][] sims, EnvelopeOptions options,
                                                 bool useTheory, double[][]? meanSims)
    {
        int nsim = sims.Length, nr = r.Length, rank = options.Rank;
        double[] reference = useTheory ? theo : MeanCurve(meanSims is { Length: > 0 } ? meanSims : sims, nr);
        if (rank < 1 || rank >= nsim / 2.0) throw new ArgumentException("El rango debe ser al menos 1 y menor que la mitad de las simulaciones.");
        var lo = new double[nr];
        var hi = new double[nr];
        if (options.Type == EnvelopeType.Pointwise)
        {
            var col = new double[nsim];
            for (int k = 0; k < nr; k++)
            {
                bool bad = false;
                for (int s = 0; s < nsim; s++)
                {
                    col[s] = sims[s][k];
                    if (double.IsNaN(col[s])) bad = true;
                }
                if (bad) { lo[k] = hi[k] = double.NaN; continue; }
                Array.Sort(col);
                lo[k] = col[rank - 1];
                hi[k] = col[nsim - rank];
            }
        }
        else
        {
            var sup = new double[nsim];
            for (int s = 0; s < nsim; s++)
            {
                double m = double.NegativeInfinity;
                for (int k = 0; k < nr; k++)
                {
                    double dev = Math.Abs(sims[s][k] - reference[k]);
                    if (!double.IsNaN(dev) && dev > m) m = dev;
                }
                sup[s] = m;
            }
            Array.Sort(sup);
            double dmax = sup[nsim - rank];
            for (int k = 0; k < nr; k++)
            {
                lo[k] = reference[k] - dmax;
                hi[k] = reference[k] + dmax;
            }
        }
        return new EnvelopeResult
        {
            R = r, Observed = observed, Theo = theo, Lower = lo, Upper = hi, Options = options, Simulated = sims,
            UsesTheory = useTheory, Reference = useTheory ? null : reference,
        };
    }

    /// <summary>Media de las curvas en cada r, sin contar los NaN (apply(…, mean, na.rm = TRUE)).</summary>
    internal static double[] MeanCurve(IReadOnlyList<double[]> curves, int nr)
    {
        var m = new double[nr];
        for (int k = 0; k < nr; k++)
        {
            double s = 0;
            int c = 0;
            foreach (var f in curves)
            {
                double v = f[k];
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                s += v;
                c++;
            }
            m[k] = c > 0 ? s / c : double.NaN;
        }
        return m;
    }

    /// <summary>
    /// Envolvente de una función resumen bajo CSR: simula, evalúa la misma función con la misma malla de r y
    /// la misma corrección, y arma la envolvente.
    /// </summary>
    public static EnvelopeResult Csr(PointPattern x, SummaryFunction observed, EdgeCorrectionKind correction,
                                     SummaryFunctionOptions functionOptions, EnvelopeOptions options,
                                     CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        var fo = functionOptions with { R = observed.R, RMax = null, Corrections = new[] { correction } };
        var sims = Simulate(Csr(x, options.FixedCount), y => Statistic(observed.Kind, y, fo, correction), options, cancel, progress);
        return FromSimulations(observed.R, observed[correction], observed.Theo, sims, options);
    }

    /// <summary>
    /// Envolvente de una función resumen (homogénea) bajo una hipótesis nula cualquiera que se simula: un Poisson
    /// inhomogéneo con λ proporcional a un ráster, un modelo ajustado, etc. Sin teórica exacta, la referencia es la
    /// media de las simulaciones (use.theory = FALSE de spatstat); la global simula el doble y usa la segunda mitad para
    /// estimar esa media.
    /// </summary>
    public static EnvelopeResult Simulated(SummaryFunction observed, EdgeCorrectionKind correction, SummaryFunctionOptions functionOptions,
                                           EnvelopeOptions options, Func<Random, PointPattern> simulate,
                                           CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        var fo = functionOptions with { R = observed.R, RMax = null, Corrections = new[] { correction } };
        int total = options.Type == EnvelopeType.Global ? 2 * options.Simulations : options.Simulations;
        var all = Simulate(simulate, y => Statistic(observed.Kind, y, fo, correction), options with { Simulations = total }, cancel, progress);
        var sims = all.Take(options.Simulations).ToArray();
        var meanSims = all.Skip(options.Simulations).ToArray();
        return FromSimulations(observed.R, observed[correction], observed.Theo, sims, options, useTheory: false,
                               meanSims.Length > 0 ? meanSims : null);
    }

    /// <summary>Valores de la función en un patrón simulado; NaN si el patrón tiene muy pocos puntos.</summary>
    private static double[] Statistic(FunctionKind kind, PointPattern y, SummaryFunctionOptions fo, EdgeCorrectionKind correction)
    {
        int min = kind == FunctionKind.F ? 1 : 2;
        if (y.Count < min) return Enumerable.Repeat(double.NaN, fo.R!.Length).ToArray();
        return SummaryFunctions.Compute(kind, y, fo)[correction];
    }

    /// <summary>Test de Diggle-Cressie-Loosmore-Ford: u = ∫ (f̂ − f_teo)² dr.</summary>
    public static GlobalTestResult Dclf(EnvelopeResult e, TestAlternative alternative = TestAlternative.TwoSided) =>
        Test(e, 2, alternative);

    /// <summary>Test de la máxima desviación absoluta: u = max |f̂ − f_teo|.</summary>
    public static GlobalTestResult Mad(EnvelopeResult e, TestAlternative alternative = TestAlternative.TwoSided) =>
        Test(e, double.PositiveInfinity, alternative);

    /// <summary>
    /// envelopeTest de spatstat con la función teórica como referencia: desviaciones en todos los r de la
    /// malla (se descarta el primero si la función observada no es finita en él, como g en r = 0). El valor p
    /// es (1 + número de simulaciones con estadística mayor + la mitad de los empates) / (nsim + 1).
    /// </summary>
    private static GlobalTestResult Test(EnvelopeResult e, double exponent, TestAlternative alternative)
    {
        var r = e.R;
        int first = 0;
        if (!double.IsFinite(e.Observed[0])) first = 1;
        double rmin = r[first], rmax = r[^1];
        int nr = r.Length - first;
        double length = nr > 1 ? rmax - rmin : 1;

        // Sin teórica: referencia = media de las simulaciones y la observada, y cada curva se compara con la
        // media de las demás, es decir (f − media)·(n+1)/n (leaveout = 1, el valor por defecto de envelopeTest).
        int nsimAll = e.Simulated.Length;
        double[] reference = e.Theo;
        double factor = 1;
        if (!e.UsesTheory)
        {
            var all = new List<double[]>(e.Simulated) { e.Observed };
            reference = MeanCurve(all, r.Length);
            factor = (nsimAll + 1.0) / nsimAll;
        }

        double Stat(double[] f)
        {
            double sum = 0, max = double.NegativeInfinity;
            int count = 0;
            for (int k = first; k < r.Length; k++)
            {
                double dev = (f[k] - reference[k]) * factor;
                if (double.IsNaN(dev)) continue;
                dev = alternative switch
                {
                    TestAlternative.Greater => dev,
                    TestAlternative.Less => -dev,
                    _ => Math.Abs(dev),
                };
                if (double.IsPositiveInfinity(exponent)) max = Math.Max(max, dev);
                else { sum += Math.Sign(dev) * dev * dev; count++; }
            }
            return double.IsPositiveInfinity(exponent) ? max : length * sum / count;
        }

        double data = Stat(e.Observed);
        int greater = 0, ties = 0;
        foreach (var s in e.Simulated)
        {
            double v = Stat(s);
            if (data < v) greater++;
            else if (data == v) ties++;
        }
        double rank = greater + 1 + ties / 2.0;
        int nsim = e.Simulated.Length;
        return new GlobalTestResult(double.IsPositiveInfinity(exponent) ? "MAD" : "DCLF", data, rank / (nsim + 1),
                                    (int)Math.Round(rank), nsim, alternative, rmin, rmax);
    }
}
