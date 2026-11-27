using PointPatterns.Geometry;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Un cuadrante: su rectángulo, el área dentro de la ventana y los conteos observado y esperado.</summary>
public sealed record Quadrat(int Column, int Row, Envelope Bounds, double Area, int Observed, double Expected)
{
    public double PearsonResidual => (Observed - Expected) / Math.Sqrt(Expected);
}

public sealed record QuadratTestResult(
    int Columns,
    int Rows,
    IReadOnlyList<Quadrat> Quadrats,
    double ChiSquared,
    int DegreesOfFreedom,
    double PValue,
    Alternative Alternative,
    double MorisitaIndex,
    double VarianceMeanRatio)
{
    /// <summary>Verdadero si algún conteo esperado es menor que 5 (la aproximación χ² puede ser pobre).</summary>
    public bool HasSmallExpectedCounts => Quadrats.Any(q => q.Expected < 5);

    public string Interpretation(double alpha = 0.05)
    {
        if (PValue >= alpha) return "No se rechaza CSR (aleatoriedad espacial completa)";
        return VarianceMeanRatio > 1 ? "Agregación significativa" : "Regularidad significativa";
    }
}

/// <summary>
/// Test de cuadrantes: divide el rectángulo envolvente de la ventana en una grilla nx × ny,
/// cuenta puntos por cuadrante (recortado a la ventana) y compara con lo esperado bajo CSR
/// mediante el χ² de Pearson, como quadrat.test de spatstat.
/// </summary>
public static class QuadratTest
{
    public static QuadratTestResult Compute(PointPattern pattern, int nx, int ny, Alternative alternative = Alternative.TwoSided)
    {
        if (nx < 1 || ny < 1 || nx * ny < 2) throw new ArgumentException("La grilla debe tener al menos 2 cuadrantes.");
        var b = pattern.Window.Bounds;

        // Intervalos cerrados por la derecha, (a, b], y el primero cerrado en ambos extremos, como spatstat:
        // un punto sobre una línea de la grilla cuenta en el cuadrante de la izquierda (o de abajo).
        var xb = Breaks(b.MinX, b.MaxX, nx);
        var yb = Breaks(b.MinY, b.MaxY, ny);
        var counts = new int[nx, ny];
        foreach (var pt in pattern.Points)
            counts[Bin(xb, pt.X), Bin(yb, pt.Y)]++;

        var cells = new List<(int I, int J, Envelope E, double A)>();
        for (int j = 0; j < ny; j++)
        {
            for (int i = 0; i < nx; i++)
            {
                var e = new Envelope(xb[i], yb[j], xb[i + 1], yb[j + 1]);
                double a = pattern.Window.IntersectionArea(e);
                if (a > 0) cells.Add((i, j, e, a));
            }
        }
        if (cells.Count < 2) throw new InvalidOperationException("Menos de 2 cuadrantes intersectan la ventana.");

        int n = pattern.Count;
        double totalArea = cells.Sum(c => c.A);
        var quadrats = cells
            .Select(c => new Quadrat(c.I, c.J, c.E, c.A, counts[c.I, c.J], n * c.A / totalArea))
            .ToList();

        double x2 = quadrats.Sum(q => (q.Observed - q.Expected) * (q.Observed - q.Expected) / q.Expected);
        int df = quadrats.Count - 1;
        double upper = SpecialFunctions.ChiSquaredUpper(x2, df);
        double lower = SpecialFunctions.ChiSquaredCdf(x2, df);
        double p = alternative switch
        {
            Alternative.Clustered => upper,
            Alternative.Regular => lower,
            _ => Math.Min(1, 2 * Math.Min(upper, lower)),
        };

        // Índice de Morisita: I = Q Σ nᵢ(nᵢ−1) / (N(N−1)); vale ≈1 bajo CSR, >1 agregación, <1 regularidad.
        int q = quadrats.Count;
        double sumNn1 = quadrats.Sum(t => (double)t.Observed * (t.Observed - 1));
        double morisita = n > 1 ? q * sumNn1 / ((double)n * (n - 1)) : double.NaN;

        double mean = quadrats.Average(t => (double)t.Observed);
        double variance = quadrats.Sum(t => (t.Observed - mean) * (t.Observed - mean)) / (q - 1);
        double vmr = mean > 0 ? variance / mean : double.NaN;

        return new QuadratTestResult(nx, ny, quadrats, x2, df, p, alternative, morisita, vmr);
    }

    private static double[] Breaks(double min, double max, int n)
    {
        var br = new double[n + 1];
        for (int i = 0; i <= n; i++) br[i] = min + (max - min) * i / n;
        br[n] = max;
        return br;
    }

    private static int Bin(double[] breaks, double v)
    {
        int n = breaks.Length - 1;
        int i = (int)Math.Ceiling((v - breaks[0]) / (breaks[n] - breaks[0]) * n) - 1;
        i = Math.Clamp(i, 0, n - 1);
        // Ajuste fino contra los cortes exactos para resolver el redondeo.
        while (i > 0 && v <= breaks[i]) i--;
        while (i < n - 1 && v > breaks[i + 1]) i++;
        return i;
    }
}
