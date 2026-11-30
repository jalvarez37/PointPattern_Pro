namespace PointPatterns.Statistics;

/// <summary>Álgebra lineal mínima para matrices simétricas definidas positivas pequeñas (p × p).</summary>
internal static class SymmetricMatrix
{
    /// <summary>
    /// Factorización de Cholesky A = L·Lᵀ (triangular inferior en una copia). Devuelve falso si A no es
    /// definida positiva (columnas colineales en el diseño).
    /// </summary>
    public static bool TryCholesky(double[,] a, out double[,] l)
    {
        int p = a.GetLength(0);
        l = new double[p, p];
        for (int j = 0; j < p; j++)
        {
            double s = a[j, j];
            for (int k = 0; k < j; k++) s -= l[j, k] * l[j, k];
            if (!(s > 1e-12 * Math.Max(1.0, Math.Abs(a[j, j])))) return false;
            double d = Math.Sqrt(s);
            l[j, j] = d;
            for (int i = j + 1; i < p; i++)
            {
                double t = a[i, j];
                for (int k = 0; k < j; k++) t -= l[i, k] * l[j, k];
                l[i, j] = t / d;
            }
        }
        return true;
    }

    /// <summary>Resuelve L·Lᵀ x = b.</summary>
    public static double[] Solve(double[,] l, double[] b)
    {
        int p = b.Length;
        var y = new double[p];
        for (int i = 0; i < p; i++)
        {
            double s = b[i];
            for (int k = 0; k < i; k++) s -= l[i, k] * y[k];
            y[i] = s / l[i, i];
        }
        var x = new double[p];
        for (int i = p - 1; i >= 0; i--)
        {
            double s = y[i];
            for (int k = i + 1; k < p; k++) s -= l[k, i] * x[k];
            x[i] = s / l[i, i];
        }
        return x;
    }

    /// <summary>Inversa de A a partir de su factor de Cholesky.</summary>
    public static double[,] Inverse(double[,] l)
    {
        int p = l.GetLength(0);
        var inv = new double[p, p];
        var e = new double[p];
        for (int j = 0; j < p; j++)
        {
            Array.Clear(e);
            e[j] = 1;
            var col = Solve(l, e);
            for (int i = 0; i < p; i++) inv[i, j] = col[i];
        }
        // simetrizar el redondeo
        for (int i = 0; i < p; i++)
            for (int j = i + 1; j < p; j++)
            {
                double m = 0.5 * (inv[i, j] + inv[j, i]);
                inv[i, j] = inv[j, i] = m;
            }
        return inv;
    }

    /// <summary>xᵀ·A·x.</summary>
    public static double QuadraticForm(double[,] a, double[] x)
    {
        int p = x.Length;
        double s = 0;
        for (int i = 0; i < p; i++)
        {
            double t = 0;
            for (int j = 0; j < p; j++) t += a[i, j] * x[j];
            s += x[i] * t;
        }
        return s;
    }
}
