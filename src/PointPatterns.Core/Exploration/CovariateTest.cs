using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Resultado de los tests de dependencia de la intensidad respecto de una covariable bajo CSR.</summary>
public sealed record CovariateTestResult
{
    /// <summary>Estadístico D de Kolmogorov-Smirnov: máxima distancia entre la distribución de z en los puntos y en la ventana.</summary>
    public required double KsStatistic { get; init; }
    /// <summary>Valor p bilateral del test KS (cdf.test de spatstat).</summary>
    public required double KsPValue { get; init; }
    /// <summary>true si el valor p es exacto (Marsaglia, Tsang y Wang 2003); false si es asintótico (n ≥ 100 o empates).</summary>
    public required bool KsExact { get; init; }
    /// <summary>Hay valores repetidos de z en los puntos (ráster de valores discretos): el valor p KS es aproximado.</summary>
    public required bool Ties { get; init; }
    /// <summary>Estadístico Z₁ de Berman (1986), condicional al número de puntos: (Σ z(xᵢ) − n·z̄_W) / √(n·Var_W z).</summary>
    public required double BermanZ1 { get; init; }
    /// <summary>Valor p bilateral de Z₁ (normal estándar).</summary>
    public required double BermanPValue { get; init; }
    /// <summary>Media de z en los puntos.</summary>
    public required double MeanAtPoints { get; init; }
    /// <summary>Media de z en la ventana (lo que se esperaría bajo CSR).</summary>
    public required double MeanInWindow { get; init; }
    /// <summary>Número de puntos.</summary>
    public required int Count { get; init; }
}

/// <summary>
/// Tests de que la intensidad no depende de la covariable Z, bajo la hipótesis nula de CSR (Poisson homogéneo):
/// si λ no depende de Z, los valores z(xᵢ) en los puntos son una muestra de la distribución de Z en la ventana.
/// <list type="bullet">
/// <item>Kolmogorov-Smirnov espacial (cdf.test de spatstat, Berman 1986; Baddeley, Rubak y Turner 2015, §10.5.1):
/// transforma uᵢ = F̂_W(z(xᵢ)) con la distribución empírica de Z en los píxeles de la ventana y compara las uᵢ con la
/// uniforme. Detecta cualquier forma de dependencia (también no monótona).</item>
/// <item>Z₁ de Berman (berman.test de spatstat): compara la suma de z en los puntos con su esperanza bajo CSR. Más
/// potente que KS para una tendencia monótona, pero no ve una relación en forma de U.</item>
/// </list>
/// Los dos suponen puntos independientes: con agregación los valores p salen demasiado chicos (el test rechaza más de
/// la cuenta), y con regularidad demasiado grandes.
/// </summary>
public static class CovariateTest
{
    /// <param name="zx">Valores de la covariable en los puntos.</param>
    /// <param name="zvalues">Valores en la ventana (un valor por píxel de igual área).</param>
    public static CovariateTestResult Compute(double[] zx, double[] zvalues)
    {
        int n = zx.Length;
        if (n < 1) throw new InvalidOperationException("Se necesita al menos un punto.");
        if (zvalues.Length < 2) throw new InvalidOperationException("La covariable no tiene suficientes valores en la ventana.");

        // F̂_W: distribución empírica de Z en la ventana (ecdf, continua por la derecha).
        var sorted = (double[])zvalues.Clone();
        Array.Sort(sorted);
        var u = zx.Select(v => (double)UpperBound(sorted, v) / sorted.Length).ToArray();
        Array.Sort(u);
        double d = 0;
        for (int i = 0; i < n; i++)
            d = Math.Max(d, Math.Max((i + 1.0) / n - u[i], u[i] - (double)i / n));
        bool ties = false;
        for (int i = 1; i < n && !ties; i++) ties = u[i] == u[i - 1];
        bool exact = n < 100 && !ties;
        double p = exact ? 1 - KolmogorovExactCdf(n, d) : KolmogorovAsymptoticUpper(Math.Sqrt(n) * d);

        // Berman Z₁ condicional a n.
        double meanW = zvalues.Average();
        double varW = zvalues.Sum(v => (v - meanW) * (v - meanW)) / zvalues.Length;
        double sum = zx.Sum();
        double z1 = varW > 0 ? (sum - n * meanW) / Math.Sqrt(n * varW) : 0;
        double pz = 2 * SpecialFunctions.NormalCdf(-Math.Abs(z1));

        return new CovariateTestResult
        {
            KsStatistic = d,
            KsPValue = Math.Clamp(p, 0, 1),
            KsExact = exact,
            Ties = ties,
            BermanZ1 = z1,
            BermanPValue = Math.Clamp(pz, 0, 1),
            MeanAtPoints = sum / n,
            MeanInWindow = meanW,
            Count = n,
        };
    }

    /// <summary>Cantidad de elementos ≤ v en un arreglo ordenado.</summary>
    private static int UpperBound(double[] sorted, double v)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (sorted[mid] <= v) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>
    /// P(Dₙ &lt; d) exacta para el estadístico KS de una muestra (Marsaglia, Tsang y Wang 2003, «Evaluating
    /// Kolmogorov's distribution», J. Stat. Softw. 8(18)); la que usa ks.test de R con n &lt; 100.
    /// </summary>
    public static double KolmogorovExactCdf(int n, double d)
    {
        if (d <= 0) return 0;
        if (d >= 1) return 1;
        int k = (int)(n * d) + 1;
        int m = 2 * k - 1;
        double h = k - n * d;
        var H = new double[m * m];
        for (int i = 0; i < m; i++)
            for (int j = 0; j < m; j++)
                H[i * m + j] = i - j + 1 < 0 ? 0 : 1;
        for (int i = 0; i < m; i++)
        {
            H[i * m] -= Math.Pow(h, i + 1);
            H[(m - 1) * m + i] -= Math.Pow(h, m - i);
        }
        H[(m - 1) * m] += 2 * h - 1 > 0 ? Math.Pow(2 * h - 1, m) : 0;
        for (int i = 0; i < m; i++)
            for (int j = 0; j < m; j++)
                if (i - j + 1 > 0)
                    for (int g = 1; g <= i - j + 1; g++) H[i * m + j] /= g;
        var (Q, eQ) = MatrixPower(H, 0, m, n);
        double s = Q[(k - 1) * m + k - 1];
        for (int i = 1; i <= n; i++)
        {
            s = s * i / n;
            if (s < 1e-140) { s *= 1e140; eQ -= 140; }
        }
        return s * Math.Pow(10, eQ);
    }

    private static double[] Multiply(double[] a, double[] b, int m)
    {
        var c = new double[m * m];
        for (int i = 0; i < m; i++)
            for (int l = 0; l < m; l++)
            {
                double ail = a[i * m + l];
                if (ail == 0) continue;
                for (int j = 0; j < m; j++) c[i * m + j] += ail * b[l * m + j];
            }
        return c;
    }

    /// <summary>Aᵖ con un exponente decimal aparte para no desbordar (mPower de Marsaglia et al.).</summary>
    private static (double[] V, int E) MatrixPower(double[] a, int ea, int m, int p)
    {
        if (p == 1) return ((double[])a.Clone(), ea);
        var (v, ev) = MatrixPower(a, ea, m, p / 2);
        var b = Multiply(v, v, m);
        int eb = 2 * ev;
        if (p % 2 == 1) { b = Multiply(a, b, m); eb += ea; }
        if (b[(m / 2) * m + m / 2] > 1e140)
        {
            for (int i = 0; i < b.Length; i++) b[i] *= 1e-140;
            eb += 140;
        }
        return (b, eb);
    }

    /// <summary>P(√n·Dₙ &gt; x) por la distribución límite de Kolmogorov (pkolmogorov1x asintótica de R).</summary>
    public static double KolmogorovAsymptoticUpper(double x)
    {
        if (x <= 0) return 1;
        if (x < 1)
        {
            // Serie de Jacobi, que converge rápido para x chico: P(K ≤ x) = √(2π)/x Σ exp(−(2k−1)²π²/(8x²)).
            double w = Math.Log(x), z = -(Math.PI * Math.PI / 8) / (x * x), s = 0;
            for (int k = 1; k < 1000; k += 2)
            {
                double t = Math.Exp(k * k * z - w);
                s += t;
                if (t < 1e-16 * s) break;
            }
            return 1 - s * Math.Sqrt(2 * Math.PI);
        }
        double sum = 0, sign = 1;
        for (int j = 1; j < 1000; j++)
        {
            double t = Math.Exp(-2 * j * j * x * x);
            sum += sign * t;
            sign = -sign;
            if (t < 1e-16) break;
        }
        return Math.Clamp(2 * sum, 0, 1);
    }
}
