namespace PointPatterns.Statistics;

/// <summary>Estimación kernel univariada en una grilla (x, y) y el ancho de banda usado.</summary>
public sealed record DensityCurve(double[] X, double[] Y, double Bandwidth);

/// <summary>
/// Densidad kernel gaussiana univariada por binning lineal sobre una grilla regular, el algoritmo de density() de
/// R (Silverman 1982; Wand y Jones 1995): los datos se reparten linealmente entre los dos nodos vecinos de una grilla
/// de N nodos que se extiende 4 anchos de banda más allá de [from, to], se convoluciona con el kernel en los mismos
/// desplazamientos y se interpola linealmente en la grilla de salida. La convolución se hace directa (N² sumas) en
/// vez de por FFT; el resultado es el mismo salvo redondeo.
/// </summary>
public static class BinnedDensity
{
    /// <param name="x">Datos.</param>
    /// <param name="weights">Pesos (null = 1/n cada uno, densidad que integra 1).</param>
    /// <param name="bandwidth">Desviación estándar del kernel gaussiano.</param>
    /// <param name="n">Número de puntos de la grilla de salida (la interna tiene max(n, 512) nodos).</param>
    public static DensityCurve Estimate(IReadOnlyList<double> x, IReadOnlyList<double>? weights, double bandwidth, double from, double to, int n = 512)
    {
        if (!(bandwidth > 0)) throw new ArgumentException("El ancho de banda debe ser positivo.");
        int nx = x.Count;
        int nGrid = Math.Max(n, 512);
        if (nGrid > 512) nGrid = 1 << (int)Math.Ceiling(Math.Log2(nGrid));
        double lo = from - 4 * bandwidth, up = to + 4 * bandwidth;
        double delta = (up - lo) / (nGrid - 1);

        // Binning lineal (los nodos fuera de la grilla se pierden, como BinDist de R).
        var bins = new double[2 * nGrid];
        for (int i = 0; i < nx; i++)
        {
            double xi = x[i];
            if (!double.IsFinite(xi)) continue;
            double w = weights?[i] ?? 1.0 / nx;
            double pos = (xi - lo) / delta;
            int ix = (int)Math.Floor(pos);
            double fx = pos - ix;
            if (ix >= 0 && ix <= nGrid - 2)
            {
                bins[ix] += w * (1 - fx);
                bins[ix + 1] += w * fx;
            }
            else if (ix == -1) bins[0] += w * fx;
            else if (ix == nGrid - 1) bins[ix] += w * (1 - fx);
        }

        // Kernel en los desplazamientos 0, δ, 2δ, …
        var kern = new double[nGrid];
        double c = 1 / (bandwidth * Math.Sqrt(2 * Math.PI));
        for (int k = 0; k < nGrid; k++)
        {
            double t = k * delta / bandwidth;
            kern[k] = c * Math.Exp(-0.5 * t * t);
        }
        var dens = new double[nGrid];
        Parallel.For(0, nGrid, i =>
        {
            double s = 0;
            for (int j = 0; j < nGrid; j++)
            {
                double b = bins[j];
                if (b != 0) s += b * kern[Math.Abs(j - i)];
            }
            dens[i] = Math.Max(0, s);
        });

        var gridX = Seq(lo, up, nGrid);
        var outX = Seq(from, to, n);
        var outY = new double[n];
        for (int i = 0; i < n; i++) outY[i] = Approx(gridX, dens, outX[i]);
        return new DensityCurve(outX, outY, bandwidth);
    }

    /// <summary>Densidad sin normalizar: Σ w_i·K(x − x_i) (unnormdensity de spatstat). Sin pesos, n veces la densidad.</summary>
    public static DensityCurve Unnormalised(IReadOnlyList<double> x, IReadOnlyList<double>? weights, double bandwidth, double from, double to, int n = 512)
    {
        if (weights != null) return Estimate(x, weights, bandwidth, from, to, n);
        var d = Estimate(x, null, bandwidth, from, to, n);
        int count = x.Count;
        return d with { Y = d.Y.Select(v => v * count).ToArray() };
    }

    /// <summary>Regla de Silverman bw.nrd0 de R: 0,9·min(sd, IQR/1,34)·n^(−1/5).</summary>
    public static double Nrd0(IReadOnlyList<double> x)
    {
        int n = x.Count;
        if (n < 2) throw new InvalidOperationException("Se necesitan al menos 2 valores para elegir el ancho de banda.");
        double mean = x.Average();
        double sd = Math.Sqrt(x.Sum(v => (v - mean) * (v - mean)) / (n - 1));
        var sorted = x.OrderBy(v => v).ToArray();
        double iqr = Quantile7(sorted, 0.75) - Quantile7(sorted, 0.25);
        double lo = Math.Min(sd, iqr / 1.34);
        if (!(lo > 0))
        {
            lo = sd;
            if (!(lo > 0)) lo = Math.Abs(x[0]);
            if (!(lo > 0)) lo = 1;
        }
        return 0.9 * lo * Math.Pow(n, -0.2);
    }

    /// <summary>Cuantil tipo 7 de R sobre valores ordenados.</summary>
    public static double Quantile7(double[] sorted, double p)
    {
        int n = sorted.Length;
        double index = (n - 1) * p;
        int lo = (int)Math.Floor(index);
        int hi = (int)Math.Ceiling(index);
        double q = sorted[lo];
        double h = index - lo;
        if (index > lo && sorted[hi] != q) q = (1 - h) * q + h * sorted[hi];
        return q;
    }

    /// <summary>seq(from, to, length.out = n) de R.</summary>
    public static double[] Seq(double from, double to, int n)
    {
        var s = new double[n];
        if (n == 0) return s;
        s[0] = from;
        if (n == 1) return s;
        s[n - 1] = to;
        double by = (to - from) / (n - 1);
        for (int i = 1; i < n - 1; i++) s[i] = i < n / 2 ? from + i * by : to - (n - 1 - i) * by;
        return s;
    }

    /// <summary>Interpolación lineal en una grilla creciente, constante fuera de ella (approxfun(rule = 2) de R).</summary>
    public static double Approx(double[] xs, double[] ys, double v)
    {
        int n = xs.Length;
        if (double.IsNaN(v)) return double.NaN;
        if (v <= xs[0]) return ys[0];
        if (v >= xs[n - 1]) return ys[n - 1];
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >>> 1;
            if (xs[mid] <= v) lo = mid; else hi = mid;
        }
        if (v == xs[lo]) return ys[lo];
        double t = (v - xs[lo]) / (xs[hi] - xs[lo]);
        return ys[lo] + t * (ys[hi] - ys[lo]);
    }
}
