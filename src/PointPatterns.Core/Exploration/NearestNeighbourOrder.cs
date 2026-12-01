using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Curva de la distancia media al k-ésimo vecino, ANN(k), con lo esperado bajo CSR.</summary>
/// <param name="K">Órdenes 1, 2, …, K.</param>
/// <param name="Observed">Media de las distancias al k-ésimo vecino (mean(nndist(X, k)) de spatstat).</param>
/// <param name="ExpectedCsr">E[D_k] de un Poisson homogéneo de la misma intensidad, sin efecto de borde.</param>
public sealed record AnnCurve(int[] K, double[] Observed, double[] ExpectedCsr, double Intensity, int Count)
{
    /// <summary>Razón observado / esperado en cada k (&lt; 1: vecinos más cerca que bajo CSR).</summary>
    public double Ratio(int k) => Observed[k - 1] / ExpectedCsr[k - 1];
}

/// <summary>Distancias a los vecinos de orden k (nndist(X, k = 1:K) de spatstat).</summary>
public static class NearestNeighbourOrder
{
    /// <summary>Mayor orden que se calcula de una vez (memoria n × K).</summary>
    public const int MaxOrder = 2000;

    /// <summary>Distancia de cada punto a su k-ésimo vecino más cercano.</summary>
    public static double[] Distances(PointPattern pattern, int k)
    {
        var all = DistancesUpTo(pattern, k);
        return all.Select(d => d[k - 1]).ToArray();
    }

    /// <summary>[i][k − 1] = distancia del punto i a su k-ésimo vecino, para k = 1…K.</summary>
    public static double[][] DistancesUpTo(PointPattern pattern, int maxK, CancellationToken cancel = default)
    {
        int n = pattern.Count;
        if (n < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        if (maxK < 1 || maxK > n - 1) throw new ArgumentOutOfRangeException(nameof(maxK), $"El orden k debe estar entre 1 y n − 1 = {n - 1}.");
        var tree = pattern.Tree;
        var pts = pattern.Points;
        var result = new double[n][];
        // Con K cerca de n el árbol no poda nada: se ordenan todas las distancias.
        bool brute = maxK > n / 4 && n <= 20000;
        Parallel.For(0, n, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            if (!brute)
            {
                result[i] = tree.KNearestDistances(i, maxK);
                return;
            }
            var d = new double[n - 1];
            for (int j = 0, m = 0; j < n; j++)
                if (j != i) d[m++] = pts[i].DistanceTo(pts[j]);
            Array.Sort(d);
            result[i] = d.Take(maxK).ToArray();
        });
        return result;
    }

    /// <summary>Distancia media al k-ésimo vecino.</summary>
    public static double MeanDistance(PointPattern pattern, int k)
    {
        if (k == 1) return NearestNeighbour.Distances(pattern).Average();
        var tree = pattern.Tree;
        double s = 0;
        var locker = new object();
        Parallel.For(0, pattern.Count, () => 0.0, (i, _, acc) => acc + tree.KNearestDistances(i, k)[k - 1],
                     acc => { lock (locker) s += acc; });
        return s / pattern.Count;
    }

    /// <summary>
    /// E[D_k] para un Poisson homogéneo de intensidad λ en el plano: Γ(k + ½) / (Γ(k)·√(πλ)). Con k = 1 es 1/(2√λ),
    /// el denominador del índice de Clark-Evans. No incluye el efecto de borde (en una ventana finita, los vecinos de
    /// orden alto quedan más lejos que lo que dice la fórmula).
    /// </summary>
    public static double ExpectedCsr(int k, double lambda) =>
        Math.Exp(SpecialFunctions.LogGamma(k + 0.5) - SpecialFunctions.LogGamma(k)) / Math.Sqrt(Math.PI * lambda);

    /// <summary>ANN(k) para k = 1…K y su valor esperado bajo CSR.</summary>
    public static AnnCurve Curve(PointPattern pattern, int maxK, CancellationToken cancel = default)
    {
        var d = DistancesUpTo(pattern, maxK, cancel);
        var ks = Enumerable.Range(1, maxK).ToArray();
        var obs = new double[maxK];
        for (int k = 0; k < maxK; k++)
        {
            double s = 0;
            for (int i = 0; i < d.Length; i++) s += d[i][k];
            obs[k] = s / d.Length;
        }
        double lambda = pattern.Intensity;
        return new AnnCurve(ks, obs, ks.Select(k => ExpectedCsr(k, lambda)).ToArray(), lambda, pattern.Count);
    }
}

/// <summary>Estadístico escalar del test Monte Carlo de vecino más cercano.</summary>
public enum NearestNeighbourStatistic
{
    /// <summary>ANN de orden k: media de las distancias al k-ésimo vecino.</summary>
    MeanDistance,
    /// <summary>Índice de Clark-Evans R = ANN(1) / (1/(2√λ)), sin corrección de borde, con λ = n/|W| de cada patrón.</summary>
    ClarkEvansR,
}

/// <summary>
/// Resultado de un test Monte Carlo de un estadístico escalar. Los p-valores son los del taller de Gimond:
/// bilateral min(N₊ + 1, nsim + 1 − N₊)/(nsim + 1), con N₊ = número de simulaciones con valor mayor que el observado;
/// unilaterales (1 + #{sim ≥ obs})/(nsim + 1) («mayor que lo esperado») y (1 + #{sim ≤ obs})/(nsim + 1) («menor»).
/// </summary>
public sealed record MonteCarloTestResult(
    NearestNeighbourStatistic Statistic,
    int Order,
    double Observed,
    double[] Simulated,
    int Greater,
    int GreaterOrEqual,
    int LessOrEqual,
    double PTwoSided,
    double PGreater,
    double PLess,
    int Seed,
    string NullModel)
{
    public int Simulations => Simulated.Length;
    public double SimulatedMean => Simulated.Where(double.IsFinite).DefaultIfEmpty(double.NaN).Average();

    /// <summary>Cuantil empírico de las simulaciones (tipo 7), ignorando NaN.</summary>
    public double Quantile(double p)
    {
        var v = Simulated.Where(double.IsFinite).OrderBy(x => x).ToArray();
        if (v.Length == 0) return double.NaN;
        double h = (v.Length - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, v.Length - 1);
        return v[lo] + (h - lo) * (v[hi] - v[lo]);
    }
}

/// <summary>
/// Test Monte Carlo de la distancia media al vecino de orden k (o del índice de Clark-Evans) frente a una hipótesis
/// nula que se simula: CSR con n fijo o de Poisson, un Poisson inhomogéneo con λ proporcional a un ráster o el último
/// modelo ajustado. Es el test del taller de Gimond: se compara el valor observado con su distribución bajo H0.
/// </summary>
public static class MonteCarloNearestNeighbour
{
    /// <summary>Valor del estadístico en un patrón (NaN si tiene k puntos o menos).</summary>
    public static double Statistic(PointPattern x, NearestNeighbourStatistic statistic, int k)
    {
        int order = statistic == NearestNeighbourStatistic.ClarkEvansR ? 1 : k;
        if (x.Count <= order) return double.NaN;
        double ann = NearestNeighbourOrder.MeanDistance(x, order);
        if (statistic == NearestNeighbourStatistic.MeanDistance) return ann;
        return ann / (0.5 / Math.Sqrt(x.Count / x.Window.Area));
    }

    /// <summary>Simula la hipótesis nula <paramref name="nsim"/> veces (en paralelo, con semillas derivadas) y calcula el test.</summary>
    public static MonteCarloTestResult Run(PointPattern x, NearestNeighbourStatistic statistic, int k, Func<Random, PointPattern> simulate,
                                           int nsim, int seed, string nullModel, CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        if (nsim < 1) throw new ArgumentException("Se necesita al menos una simulación.");
        if (statistic == NearestNeighbourStatistic.MeanDistance && (k < 1 || k > x.Count - 1))
            throw new ArgumentOutOfRangeException(nameof(k), $"El orden k debe estar entre 1 y n − 1 = {x.Count - 1}.");
        double obs = Statistic(x, statistic, k);
        var sims = new double[nsim];
        int done = 0;
        Parallel.For(0, nsim, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            var y = simulate(new Random(Interaction.Envelopes.SeedFor(seed, i)));
            sims[i] = Statistic(y, statistic, k);
            progress?.Report(Interlocked.Increment(ref done));
        });
        return Evaluate(statistic, statistic == NearestNeighbourStatistic.ClarkEvansR ? 1 : k, obs, sims, seed, nullModel);
    }

    /// <summary>p-valores a partir del valor observado y los simulados (los NaN se descartan).</summary>
    public static MonteCarloTestResult Evaluate(NearestNeighbourStatistic statistic, int k, double observed, double[] simulated, int seed, string nullModel)
    {
        var valid = simulated.Where(double.IsFinite).ToArray();
        int n = valid.Length;
        if (n == 0) throw new InvalidOperationException("Ninguna simulación produjo un valor del estadístico (¿patrones con muy pocos puntos?).");
        int greater = valid.Count(v => v > observed);
        int ge = valid.Count(v => v >= observed);
        int le = valid.Count(v => v <= observed);
        double two = Math.Min(greater + 1, n + 1 - greater) / (double)(n + 1);
        return new MonteCarloTestResult(statistic, k, observed, simulated, greater, ge, le, two,
                                        (1.0 + ge) / (n + 1), (1.0 + le) / (n + 1), seed, nullModel);
    }
}
