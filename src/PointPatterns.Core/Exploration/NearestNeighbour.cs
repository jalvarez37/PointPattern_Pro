using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

public static class NearestNeighbour
{
    /// <summary>Distancia de cada punto a su vecino más cercano (equivale a nndist de spatstat).</summary>
    public static double[] Distances(PointPattern pattern)
    {
        if (pattern.Count < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        var tree = pattern.Tree;
        var d = new double[pattern.Count];
        Parallel.For(0, d.Length, i => d[i] = tree.NearestNeighbour(i).Distance);
        return d;
    }

    /// <summary>Índice del vecino más cercano de cada punto.</summary>
    public static int[] Indices(PointPattern pattern)
    {
        var tree = pattern.Tree;
        var idx = new int[pattern.Count];
        for (int i = 0; i < idx.Length; i++) idx[i] = tree.NearestNeighbour(i).Index;
        return idx;
    }
}

/// <summary>Resultado del índice de agregación de Clark y Evans.</summary>
public sealed record ClarkEvansResult(
    int Count,
    double MeanObserved,
    double MeanExpected,
    double R,
    double Z,
    double PValue,
    Alternative Alternative,
    ClarkEvansCorrection Correction)
{
    /// <summary>Lectura del índice: R &lt; 1 agregación, R &gt; 1 regularidad.</summary>
    public string Interpretation(double alpha = 0.05)
    {
        if (PValue >= alpha) return "No se rechaza CSR (aleatoriedad espacial completa)";
        return R < 1 ? "Agregación significativa" : "Regularidad significativa";
    }
}

public enum ClarkEvansCorrection
{
    /// <summary>Sin corrección de borde.</summary>
    None,
    /// <summary>Corrección de Donnelly (1978), solo para ventanas rectangulares.</summary>
    Donnelly,
}

/// <summary>
/// Índice de Clark-Evans R = media observada de distancias al vecino más cercano / media esperada bajo CSR,
/// con test Z asintótico (Clark y Evans 1954; Donnelly 1978).
/// </summary>
public static class ClarkEvans
{
    public static ClarkEvansResult Compute(
        PointPattern pattern,
        ClarkEvansCorrection correction = ClarkEvansCorrection.None,
        Alternative alternative = Alternative.TwoSided,
        double[]? nnDistances = null)
    {
        if (correction == ClarkEvansCorrection.Donnelly && !pattern.Window.IsRectangle)
            throw new InvalidOperationException("La corrección de Donnelly solo se aplica a ventanas rectangulares.");

        var d = nnDistances ?? NearestNeighbour.Distances(pattern);
        int n = pattern.Count;
        double area = pattern.Window.Area;
        double lambda = n / area;
        double dObs = d.Average();
        double dPois = 1.0 / (2.0 * Math.Sqrt(lambda));
        double seDObs = Math.Sqrt((4 - Math.PI) * area / (4 * Math.PI)) / n;

        double dExp = correction == ClarkEvansCorrection.Donnelly
            ? dPois + (0.0514 + 0.0412 / Math.Sqrt(n)) * pattern.Window.Perimeter / n
            : dPois;

        double r = dObs / dExp;
        double seR = seDObs / dExp;
        double z = (r - 1) / seR;
        double p = alternative switch
        {
            Alternative.Clustered => SpecialFunctions.NormalCdf(z),
            Alternative.Regular => 1 - SpecialFunctions.NormalCdf(z),
            _ => 2 * (1 - SpecialFunctions.NormalCdf(Math.Abs(z))),
        };
        return new ClarkEvansResult(n, dObs, dExp, r, z, p, alternative, correction);
    }
}
