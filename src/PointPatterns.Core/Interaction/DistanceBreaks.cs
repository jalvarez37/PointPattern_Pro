namespace PointPatterns.Interaction;

/// <summary>
/// Valores de r en los que se evalúa una función resumen, y los intervalos que los separan.
/// Sigue la convención de spatstat: r empieza en 0, va en pasos iguales, y los cortes son
/// (−Δr, r₀ = 0, r₁, …, r_m). Los estimadores con corrección de Kaplan-Meier o de borde reducido
/// cuentan eventos por intervalo de r, así que la forma de contar (intervalos cerrados a la izquierda
/// o a la derecha) se reproduce tal cual para coincidir con spatstat número a número.
/// </summary>
public sealed class DistanceBreaks
{
    private DistanceBreaks(double[] r, double[] cuts)
    {
        R = r;
        Cuts = cuts;
    }

    /// <summary>Valores de r (el primero es 0).</summary>
    public double[] R { get; }

    /// <summary>Cortes: −Δr seguido de los valores de r (un elemento más que <see cref="R"/>).</summary>
    public double[] Cuts { get; }

    public int Count => R.Length;
    public double Max => R[^1];
    public double Step => R.Length > 1 ? R[1] - R[0] : 0;

    /// <summary>Cortes a partir de valores de r crecientes que empiezan en 0.</summary>
    public static DistanceBreaks FromR(IReadOnlyList<double> r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Count < 2) throw new ArgumentException("Se necesitan al menos 2 valores de r.");
        if (r[0] != 0) throw new ArgumentException("El primer valor de r debe ser 0.");
        for (int i = 1; i < r.Count; i++)
            if (!(r[i] > r[i - 1])) throw new ArgumentException("Los valores de r deben ser crecientes.");
        var rr = r.ToArray();
        var cuts = new double[rr.Length + 1];
        cuts[0] = -(rr[1] - rr[0]);
        Array.Copy(rr, 0, cuts, 1, rr.Length);
        return new DistanceBreaks(rr, cuts);
    }

    /// <summary>r = 0, Δr, 2Δr, … hasta cubrir <paramref name="rmax"/> (make.even.breaks de spatstat con paso dado).</summary>
    public static DistanceBreaks Even(double rmax, double step)
    {
        if (!(rmax > 0)) throw new ArgumentException("r máximo debe ser positivo.");
        if (!(step > 0)) throw new ArgumentException("El paso de r debe ser positivo.");
        int npos = (int)Math.Ceiling(rmax / step);
        double right = step * npos;
        return FromR(Seq(0, right, npos + 1));
    }

    /// <summary>
    /// Malla por defecto de spatstat para un r máximo: paso = (rmax / 128) / 4, es decir unos 513 valores.
    /// <paramref name="pixelStep"/> sustituye a rmax / 128 cuando la ventana se discretiza en píxeles (función F).
    /// </summary>
    public static DistanceBreaks Default(double rmax, double? pixelStep = null)
    {
        double eps = pixelStep ?? rmax / 128;
        return Even(rmax, eps / 4);
    }

    /// <summary>Equivalente a seq(from, to, length.out = n) de R.</summary>
    internal static double[] Seq(double from, double to, int n)
    {
        var v = new double[n];
        if (n == 1) { v[0] = from; return v; }
        double by = (to - from) / (n - 1);
        for (int i = 0; i < n; i++) v[i] = from + i * by;
        v[n - 1] = to;
        return v;
    }

    /// <summary>
    /// Histograma por intervalo [corte_k, corte_k+1) (el último cerrado), como whist de spatstat.
    /// El elemento k corresponde a r_k. <paramref name="above"/> cuenta los valores mayores que r máximo.
    /// </summary>
    public double[] Histogram(IEnumerable<double> values, IEnumerable<double>? weights, out double above)
    {
        var h = new double[R.Length];
        above = 0;
        int last = Cuts.Length - 1;
        using var we = weights?.GetEnumerator();
        foreach (double x in values)
        {
            double w = 1;
            if (we != null)
            {
                if (!we.MoveNext()) throw new ArgumentException("Hay menos pesos que valores.");
                w = we.Current;
            }
            if (double.IsNaN(x)) continue;
            if (x < Cuts[0]) continue;
            if (x > Cuts[last]) { above += w; continue; }
            int cell;
            if (x == Cuts[last]) cell = last - 1;
            else
            {
                // mayor k con Cuts[k] <= x
                int lo = 0, hi = last;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) >>> 1;
                    if (Cuts[mid] <= x) lo = mid; else hi = mid;
                }
                cell = lo;
            }
            h[cell] += w;
        }
        return h;
    }

    public double[] Histogram(IEnumerable<double> values, IEnumerable<double>? weights = null) =>
        Histogram(values, weights, out _);

    /// <summary>
    /// Proporción acumulada de valores ≤ r_k, contando como hist() de R (intervalos cerrados a la derecha,
    /// con su pequeña tolerancia de 1e-7 del paso). Es el estimador sin corrección de G y F.
    /// </summary>
    public double[] CumulativeFraction(IReadOnlyList<double> values)
    {
        int nb = Cuts.Length;
        var diffs = new double[nb - 1];
        for (int i = 0; i < diffs.Length; i++) diffs[i] = Cuts[i + 1] - Cuts[i];
        Array.Sort(diffs);
        double median = diffs.Length % 2 == 1 ? diffs[diffs.Length / 2] : 0.5 * (diffs[diffs.Length / 2 - 1] + diffs[diffs.Length / 2]);
        double diddle = 1e-7 * median;
        var fuzzed = new double[nb];
        fuzzed[0] = Cuts[0] - diddle;
        for (int i = 1; i < nb; i++) fuzzed[i] = Cuts[i] + diddle;

        var counts = new double[R.Length];
        foreach (double x in values)
        {
            if (double.IsNaN(x) || x > Max) continue;
            // intervalos (f_k, f_k+1], el primero cerrado a la izquierda
            if (x < fuzzed[0] || x > fuzzed[nb - 1]) continue;
            int lo = 0, hi = nb - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >>> 1;
                if (x > fuzzed[mid]) lo = mid; else hi = mid;
            }
            counts[lo]++;
        }
        var result = new double[R.Length];
        double s = 0;
        for (int k = 0; k < R.Length; k++)
        {
            s += counts[k];
            result[k] = s / values.Count;
        }
        return result;
    }

    /// <summary>
    /// Estimadores de Kaplan-Meier y de borde reducido para una distancia censurada por el borde
    /// (km.rs de spatstat): <paramref name="observed"/> = min(distancia, borde), <paramref name="boundary"/> =
    /// distancia al borde, <paramref name="uncensored"/> = distancia ≤ borde.
    /// </summary>
    public (double[] KaplanMeier, double[] ReducedSample) KaplanMeierReducedSample(
        IReadOnlyList<double> observed, IReadOnlyList<double> boundary, IReadOnlyList<bool> uncensored)
    {
        var obsU = new List<double>();
        var bU = new List<double>();
        for (int i = 0; i < observed.Count; i++)
        {
            if (!uncensored[i]) continue;
            obsU.Add(observed[i]);
            bU.Add(boundary[i]);
        }
        var nco = Histogram(obsU);
        var obs = Histogram(observed, null, out double upperObs);
        var cen = Histogram(boundary, null, out double upperCen);
        var ncc = Histogram(bU);
        return (KaplanMeier(obs, nco, upperObs), ReducedSample(nco, cen, ncc, upperCen, out _, out _));
    }

    /// <summary>kaplan.meier de spatstat sobre histogramas por intervalo.</summary>
    internal static double[] KaplanMeier(double[] obs, double[] nco, double upperObs)
    {
        int n = obs.Length;
        var km = new double[n];
        double atRisk = upperObs;
        var d = new double[n];
        for (int k = n - 1; k >= 0; k--)
        {
            atRisk += obs[k];
            d[k] = atRisk;
        }
        double prod = 1;
        for (int k = 0; k < n; k++)
        {
            double s = d[k] > 0 ? 1 - nco[k] / d[k] : 1;
            prod *= s;
            km[k] = 1 - prod;
        }
        return km;
    }

    /// <summary>reduced.sample de spatstat: numerador, denominador y su cociente.</summary>
    internal static double[] ReducedSample(double[] nco, double[] cen, double[] ncc, double upperCen,
                                           out double[] numerator, out double[] denominator)
    {
        int n = nco.Length;
        numerator = new double[n];
        denominator = new double[n];
        var rs = new double[n];
        double cc = upperCen;
        for (int k = n - 1; k >= 0; k--)
        {
            cc += cen[k];
            denominator[k] = cc;
        }
        double cumNco = 0, cumNccPrev = 0;
        for (int k = 0; k < n; k++)
        {
            cumNco += nco[k];
            numerator[k] = cumNco - cumNccPrev;
            cumNccPrev += ncc[k];
            rs[k] = numerator[k] / denominator[k];
        }
        return rs;
    }
}
