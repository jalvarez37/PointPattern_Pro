namespace PointPatterns.Exploration;

/// <summary>Intensidad homogénea λ = n / |W| con su error estándar de Poisson √n / |W|.</summary>
public sealed record IntensityResult(int Count, double Area, double Intensity, double StandardError)
{
    /// <summary>Intervalo de confianza aproximado al 95 % (normal).</summary>
    public (double Lower, double Upper) ConfidenceInterval95 =>
        (Math.Max(0, Intensity - 1.959963984540054 * StandardError), Intensity + 1.959963984540054 * StandardError);
}

public static class IntensityAnalysis
{
    public static IntensityResult Compute(PointPattern pattern)
    {
        double a = pattern.Window.Area;
        int n = pattern.Count;
        return new IntensityResult(n, a, n / a, Math.Sqrt(n) / a);
    }
}
