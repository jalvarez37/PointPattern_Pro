namespace PointPatterns.Statistics;

/// <summary>Funciones especiales y distribuciones con precisión de doble.</summary>
public static class SpecialFunctions
{
    /// <summary>Función de distribución de la normal estándar, Φ(z) (algoritmo de Hart, versión de West 2005).</summary>
    public static double NormalCdf(double z)
    {
        double x = Math.Abs(z);
        double c;
        if (x > 37.0)
        {
            c = 0.0;
        }
        else
        {
            double e = Math.Exp(-x * x / 2.0);
            if (x < 7.07106781186547)
            {
                double b = 3.52624965998911E-02 * x + 0.700383064443688;
                b = b * x + 6.37396220353165;
                b = b * x + 33.912866078383;
                b = b * x + 112.079291497871;
                b = b * x + 221.213596169931;
                b = b * x + 220.206867912376;
                c = e * b;
                b = 8.83883476483184E-02 * x + 1.75566716318264;
                b = b * x + 16.064177579207;
                b = b * x + 86.7807322029461;
                b = b * x + 296.564248779674;
                b = b * x + 637.333633378831;
                b = b * x + 793.826512519948;
                b = b * x + 440.413735824752;
                c /= b;
            }
            else
            {
                double b = x + 0.65;
                b = x + 4 / b;
                b = x + 3 / b;
                b = x + 2 / b;
                b = x + 1 / b;
                c = e / b / 2.506628274631;
            }
        }
        return z > 0 ? 1 - c : c;
    }

    /// <summary>Logaritmo de la función gamma (aproximación de Lanczos, g = 7).</summary>
    public static double LogGamma(double x)
    {
        if (x < 0.5)
            return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * x))) - LogGamma(1 - x);
        x -= 1;
        double a = Lanczos[0];
        double t = x + 7.5;
        for (int i = 1; i < 9; i++) a += Lanczos[i] / (x + i);
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(a);
    }

    private static readonly double[] Lanczos =
    {
        0.99999999999980993, 676.5203681218851, -1259.1392167224028,
        771.32342877765313, -176.61502916214059, 12.507343278686905,
        -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
    };

    /// <summary>Gamma incompleta regularizada inferior P(a, x).</summary>
    public static double GammaP(double a, double x)
    {
        if (x <= 0) return 0;
        return x < a + 1 ? GammaSeries(a, x) : 1 - GammaContinuedFraction(a, x);
    }

    /// <summary>Gamma incompleta regularizada superior Q(a, x) = 1 − P(a, x).</summary>
    public static double GammaQ(double a, double x)
    {
        if (x <= 0) return 1;
        return x < a + 1 ? 1 - GammaSeries(a, x) : GammaContinuedFraction(a, x);
    }

    private static double GammaSeries(double a, double x)
    {
        double ap = a, sum = 1.0 / a, del = sum;
        for (int n = 0; n < 10000; n++)
        {
            ap += 1;
            del *= x / ap;
            sum += del;
            if (Math.Abs(del) < Math.Abs(sum) * 1e-16) break;
        }
        return sum * Math.Exp(-x + a * Math.Log(x) - LogGamma(a));
    }

    private static double GammaContinuedFraction(double a, double x)
    {
        const double tiny = 1e-300;
        double b = x + 1 - a, c = 1 / tiny, d = 1 / b, h = d;
        for (int i = 1; i < 10000; i++)
        {
            double an = -i * (i - a);
            b += 2;
            d = an * d + b;
            if (Math.Abs(d) < tiny) d = tiny;
            c = b + an / c;
            if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d;
            double del = d * c;
            h *= del;
            if (Math.Abs(del - 1) < 1e-16) break;
        }
        return Math.Exp(-x + a * Math.Log(x) - LogGamma(a)) * h;
    }

    /// <summary>P(χ²_df ≤ x).</summary>
    public static double ChiSquaredCdf(double x, double df) => GammaP(df / 2, x / 2);

    /// <summary>P(χ²_df &gt; x).</summary>
    public static double ChiSquaredUpper(double x, double df) => GammaQ(df / 2, x / 2);
}

/// <summary>Hipótesis alternativa de un test frente a CSR.</summary>
public enum Alternative
{
    /// <summary>Bilateral: el patrón difiere de CSR en cualquier sentido.</summary>
    TwoSided,
    /// <summary>Agregación (más agrupado que CSR).</summary>
    Clustered,
    /// <summary>Regularidad (más disperso que CSR).</summary>
    Regular,
}
