using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Interaction;

namespace PointPatterns.Marked;

/// <summary>Probabilidad de cada tipo en una grilla: p_k(u) = λ_k(u) / Σ λ(u). NaN fuera de la ventana.</summary>
public sealed class TypeProbabilityGrids
{
    internal TypeProbabilityGrids(string[] types, DensityGrid[] grids, double sigma, int underflowCells)
    {
        Types = types;
        Grids = grids;
        Sigma = sigma;
        UnderflowCells = underflowCells;
    }

    public string[] Types { get; }
    /// <summary>Una grilla por tipo, en el orden de <see cref="Types"/>.</summary>
    public DensityGrid[] Grids { get; }
    public double Sigma { get; }
    /// <summary>Celdas lejos de todo punto (la suma de kernels se anula): se asigna el tipo del punto más cercano, como spatstat.</summary>
    public int UnderflowCells { get; }
}

/// <summary>Resultado del test de segregación espacial de tipos.</summary>
public sealed record SegregationTestResult(double Statistic, double PValue, int Simulations, double Sigma, int Seed,
                                           double[] Simulated, double[] ObservedByType, double[] MeanSimulatedByType);

/// <summary>
/// Riesgo relativo (probabilidad de cada tipo en el espacio) y test de segregación (relrisk, bw.relrisk y
/// segregation.test de spatstat; Diggle, Zheng y Durr 2005). Se usa un kernel gaussiano isotrópico común a
/// todos los tipos; la corrección de borde uniforme divide a todos los tipos por el mismo factor, así que no
/// cambia las probabilidades y se omite.
/// </summary>
public static class RelativeRisk
{
    /// <summary>Umbral de spatstat (8·ε de la máquina, en unidades de densidad) para considerar nula la suma de kernels.</summary>
    private const double Tiny = 8 * 2.220446049250313e-16;

    private static double Gauss(double d2, double sigma) => Math.Exp(-d2 / (2 * sigma * sigma)) / (2 * Math.PI * sigma * sigma);

    /// <summary>
    /// p̂_k(x_u) en cada punto, dejando fuera el propio punto (relrisk con at = "points"): Σ_{v≠u, m_v=k} κ / Σ_{v≠u} κ.
    /// Devuelve [punto][tipo].
    /// </summary>
    public static double[][] AtPoints(MarkedPattern x, double sigma) => AtPoints(x, sigma, x.Marks, KernelNeighbours(x, sigma));

    internal static double[][] AtPoints(MarkedPattern x, double sigma, int[] marks, Neighbours nb)
    {
        int n = x.Count, nt = x.TypeCount;
        var result = new double[n][];
        Parallel.For(0, n, u =>
        {
            var s = new double[nt];
            nb.ForEach(u, (v, k) => s[marks[v]] += k);
            double all = s.Sum();
            if (!(all >= Tiny))
            {
                // Subdesbordamiento: el tipo del vecino más cercano, como spatstat.
                Array.Clear(s);
                s[marks[nb.Nearest[u]]] = 1;
            }
            else
            {
                for (int t = 0; t < nt; t++) s[t] = Math.Clamp(s[t] / all, 0, 1);
            }
            result[u] = s;
        });
        return result;
    }

    /// <summary>Vecinos de cada punto a menos del radio de corte del kernel, con el valor del kernel (sin el propio punto).</summary>
    internal sealed class Neighbours
    {
        private readonly int[]? _start, _index;
        private readonly double[]? _value;
        private readonly MarkedPattern _x;
        private readonly double _sigma, _cutoff;

        public Neighbours(MarkedPattern x, double sigma, double cutoff, long maxStored)
        {
            _x = x;
            _sigma = sigma;
            _cutoff = cutoff;
            int n = x.Count;
            var tree = x.Pattern.Tree;
            Nearest = new int[n];
            Parallel.For(0, n, u => Nearest[u] = tree.NearestNeighbour(u).Index);
            var counts = new int[n];
            Parallel.For(0, n, u =>
            {
                int c = 0;
                tree.Radius(x.Points[u], cutoff, (v, _) => { if (v != u) c++; });
                counts[u] = c;
            });
            long total = counts.Sum(c => (long)c);
            if (total > maxStored) return; // demasiados pares: se recalculan en cada pasada
            _start = new int[n + 1];
            for (int u = 0; u < n; u++) _start[u + 1] = _start[u] + counts[u];
            _index = new int[total];
            _value = new double[total];
            Parallel.For(0, n, u =>
            {
                int pos = _start[u];
                var p = x.Points[u];
                tree.Radius(p, cutoff, (v, d2) =>
                {
                    if (v == u) return;
                    _index[pos] = v;
                    _value[pos] = Gauss(d2, sigma);
                    pos++;
                });
            });
        }

        /// <summary>Índice del vecino más cercano de cada punto.</summary>
        public int[] Nearest { get; }

        public void ForEach(int u, Action<int, double> visit)
        {
            if (_start != null)
            {
                for (int k = _start[u]; k < _start[u + 1]; k++) visit(_index![k], _value![k]);
                return;
            }
            _x.Pattern.Tree.Radius(_x.Points[u], _cutoff, (v, d2) => { if (v != u) visit(v, Gauss(d2, _sigma)); });
        }
    }

    /// <summary>Radio de corte: 8σ como spatstat, ampliado a 2 veces la mayor distancia al vecino más cercano para no dejar puntos aislados.</summary>
    internal static Neighbours KernelNeighbours(MarkedPattern x, double sigma, long maxStored = 40_000_000)
    {
        double maxNnd = x.Count > 1 ? NearestNeighbour.Distances(x.Pattern).Max() : 0;
        return new Neighbours(x, sigma, Math.Max(8 * sigma, 2 * maxNnd), maxStored);
    }

    /// <summary>
    /// Probabilidad de cada tipo en una grilla de celdas cuadradas de lado <paramref name="cellSize"/>
    /// anclada en la esquina inferior izquierda de la ventana (como la densidad kernel de la fase 1).
    /// </summary>
    public static TypeProbabilityGrids OnSquareGrid(MarkedPattern x, double sigma, double cellSize, CancellationToken cancel = default)
    {
        if (!(sigma > 0)) throw new ArgumentException("El ancho de banda debe ser positivo.");
        if (!(cellSize > 0)) throw new ArgumentException("El tamaño de celda debe ser positivo.");
        var b = x.Window.Bounds;
        int cols = Math.Max(2, (int)Math.Ceiling(b.Width / cellSize));
        int rows = Math.Max(2, (int)Math.Ceiling(b.Height / cellSize));
        if ((long)cols * rows > 25_000_000) throw new ArgumentException("La grilla supera 25 millones de celdas; aumente el tamaño de celda.");
        var ext = new Envelope(b.MinX, b.MinY, b.MinX + cols * cellSize, b.MinY + rows * cellSize);
        int nt = x.TypeCount;
        var values = Enumerable.Range(0, nt).Select(_ => new double[cols * rows]).ToArray();
        var tree = x.Pattern.Tree;
        double cutoff = 8 * sigma;
        int underflow = 0;
        Parallel.For(0, rows, new ParallelOptions { CancellationToken = cancel }, r =>
        {
            var s = new double[nt];
            double y = ext.MinY + (r + 0.5) * cellSize;
            for (int c = 0; c < cols; c++)
            {
                int k = r * cols + c;
                var u = new Point2D(ext.MinX + (c + 0.5) * cellSize, y);
                if (!x.Window.Contains(u))
                {
                    for (int t = 0; t < nt; t++) values[t][k] = double.NaN;
                    continue;
                }
                Array.Clear(s);
                tree.Radius(u, cutoff, (v, d2) => s[x.Marks[v]] += Gauss(d2, sigma));
                double all = s.Sum();
                if (!(all >= Tiny))
                {
                    Array.Clear(s);
                    s[x.Marks[tree.Nearest(u).Index]] = 1;
                    Interlocked.Increment(ref underflow);
                    all = 1;
                }
                for (int t = 0; t < nt; t++) values[t][k] = Math.Clamp(s[t] / all, 0, 1);
            }
        });
        var grids = values.Select(v => new DensityGrid(ext, cols, rows, v)).ToArray();
        return new TypeProbabilityGrids(x.Types, grids, sigma, underflow);
    }

    /// <summary>
    /// Ancho de banda por validación cruzada de verosimilitud (bw.relrisk de spatstat, método por defecto):
    /// minimiza −media log p̂_{m_u}(x_u) con p̂ sin el propio punto, sobre 32 valores geométricamente espaciados
    /// entre max(distancia mínima entre puntos, 0,15/√(n_max/|W|)/5) y min(diámetro/4, 20 · 0,15/√(n_min/|W|)).
    /// </summary>
    public static Exploration.BandwidthSelection SelectBandwidth(MarkedPattern x, int candidates = 32, CancellationToken cancel = default)
    {
        if (x.TypeCount < 2) throw new InvalidOperationException("Se necesitan al menos dos tipos.");
        var w = x.Window;
        double a = w.Area;
        double d = w.FrameDiameter;
        int nmin = Math.Max(1, x.Counts.Min());
        int nmax = Math.Max(1, x.Counts.Max());
        double stoyanLow = 0.15 / Math.Sqrt(nmax / a);
        double stoyanHigh = 0.15 / Math.Sqrt(nmin / a);
        double minDist = MinDistanceBetweenDistinctLocations(x.Pattern);
        double hmin = Math.Max(minDist, stoyanLow / 5);
        double hmax = Math.Max(Math.Min(d / 4, stoyanHigh * 20), hmin * 2);
        var h = new double[candidates];
        for (int k = 0; k < candidates; k++)
            h[k] = Math.Exp(Math.Log(hmin) + (Math.Log(hmax) - Math.Log(hmin)) * k / (candidates - 1));
        h[^1] = hmax;
        h[0] = hmin;

        var cv = new double[candidates];
        for (int k = 0; k < candidates; k++)
        {
            cancel.ThrowIfCancellationRequested();
            cv[k] = LikelihoodCriterion(x, h[k]);
        }
        int best = -1;
        for (int k = 0; k < candidates; k++)
            if (!double.IsNaN(cv[k]) && (best < 0 || cv[k] < cv[best])) best = k;
        if (best < 0) throw new InvalidOperationException("No se pudo elegir el ancho de banda: el criterio no es finito en ningún valor.");
        return new Exploration.BandwidthSelection(h[best], h, cv, best == 0 || best == candidates - 1);
    }

    /// <summary>
    /// −media log(D_this / D_all) con densidades gaussianas sin corrección de borde y sin el propio punto
    /// (density.ppp con at = "points", que amplía el corte como en la densidad kernel).
    /// </summary>
    internal static double LikelihoodCriterion(MarkedPattern x, double sigma)
    {
        var opt = new KernelOptions(sigma, KernelType.Gaussian, EdgeCorrection.None);
        var all = KernelDensity.AtPoints(x.Pattern, opt);
        var mine = new double[x.Count];
        for (int t = 0; t < x.TypeCount; t++)
        {
            if (x.Counts[t] == 0) continue;
            var idx = x.IndicesOf(t);
            var dens = x.Counts[t] >= 2
                ? KernelDensity.AtPoints(x.Subset(t), opt)
                : new double[] { 0 };
            for (int k = 0; k < idx.Length; k++) mine[idx[k]] = dens[k];
        }
        double s = 0;
        for (int u = 0; u < x.Count; u++) s += Math.Log(mine[u] / all[u]);
        return -s / x.Count;
    }

    private static double MinDistanceBetweenDistinctLocations(PointPattern p)
    {
        var unique = p.Points.Distinct().ToList();
        if (unique.Count < 2) return 0;
        var tree = new Spatial.KdTree(unique);
        double m = double.PositiveInfinity;
        for (int i = 0; i < unique.Count; i++) m = Math.Min(m, tree.NearestNeighbour(i).Distance);
        return m;
    }

    /// <summary>T = Σ_u Σ_k (p̂_k(x_u) − n_k/n)² (estadístico de segregation.test).</summary>
    internal static double SegregationStatistic(double[][] p, double[] pbar, double[] byType)
    {
        double total = 0;
        Array.Clear(byType);
        foreach (var row in p)
            for (int t = 0; t < row.Length; t++)
            {
                double dev = row[t] - pbar[t];
                byType[t] += dev * dev;
                total += dev * dev;
            }
        return total;
    }

    /// <summary>
    /// Test Monte Carlo de segregación (segregation.test de spatstat): compara T observado con T en
    /// <paramref name="simulations"/> etiquetados aleatorios (permutaciones de las marcas). El ancho de banda queda
    /// fijo en todas las simulaciones (spatstat lo vuelve a elegir en cada una si no se le da). p = (1 + #{T_sim ≥ T}) / (nsim + 1).
    /// </summary>
    public static SegregationTestResult SegregationTest(MarkedPattern x, double sigma, int simulations, int seed,
                                                        CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        if (simulations < 2) throw new ArgumentException("Se necesitan al menos 2 simulaciones.");
        if (x.TypeCount < 2) throw new InvalidOperationException("Se necesitan al menos dos tipos.");
        var nb = KernelNeighbours(x, sigma);
        var pbar = x.Counts.Select(c => (double)c / x.Count).ToArray();
        var obsByType = new double[x.TypeCount];
        double obs = SegregationStatistic(AtPoints(x, sigma, x.Marks, nb), pbar, obsByType);

        var sims = new double[simulations];
        var simByType = new double[simulations][];
        int done = 0;
        Parallel.For(0, simulations, new ParallelOptions { CancellationToken = cancel }, s =>
        {
            var rng = new Random(Envelopes.SeedFor(seed, s));
            var y = x.Relabel(rng);
            simByType[s] = new double[x.TypeCount];
            sims[s] = SegregationStatistic(AtPoints(y, sigma, y.Marks, nb), pbar, simByType[s]);
            progress?.Report(Interlocked.Increment(ref done));
        });
        int ge = sims.Count(v => v >= obs);
        var meanByType = Enumerable.Range(0, x.TypeCount).Select(t => simByType.Average(v => v[t])).ToArray();
        return new SegregationTestResult(obs, (1.0 + ge) / (simulations + 1), simulations, sigma, seed, sims, obsByType, meanByType);
    }
}
