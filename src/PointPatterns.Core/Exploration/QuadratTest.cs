using PointPatterns.Geometry;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>
/// Un cuadrante: sus polígonos sin recortar (más de uno si se le fusionaron astillas del borde),
/// el área dentro de la ventana y los conteos observado y esperado.
/// </summary>
public sealed record Quadrat(int Column, int Row, IReadOnlyList<IReadOnlyList<Point2D>> Parts, double Area, int Observed, double Expected)
{
    public Envelope Bounds => Envelope.Of(Parts.SelectMany(p => p));
    public int MergedCells => Parts.Count - 1;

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
    double VarianceMeanRatio,
    QuadratShape Shape = QuadratShape.Square)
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
    public static QuadratTestResult Compute(PointPattern pattern, int nx, int ny, Alternative alternative = Alternative.TwoSided) =>
        Compute(pattern, QuadratShape.Square, nx, ny, alternative);

    /// <summary>
    /// Test con cuadrantes de la forma indicada. Con cuadrados, <paramref name="columns"/> × <paramref name="rows"/>
    /// exactos; con hexágonos o triángulos, <paramref name="columns"/> fija el tamaño de celda y las filas salen solas.
    /// </summary>
    public static QuadratTestResult Compute(PointPattern pattern, QuadratShape shape, int columns, int rows,
                                            Alternative alternative = Alternative.TwoSided)
    {
        if (columns < 1 || (shape == QuadratShape.Square && (rows < 1 || columns * rows < 2)))
            throw new ArgumentException("La grilla debe tener al menos 2 cuadrantes.");
        var b = pattern.Window.Bounds;
        var tiles = Tessellation.Cells(b, shape, columns, rows);
        var counts = new int[tiles.Count];

        if (shape == QuadratShape.Square)
        {
            // Intervalos cerrados por la derecha, (a, b], y el primero cerrado en ambos extremos, como spatstat:
            // un punto sobre una línea de la grilla cuenta en el cuadrante de la izquierda (o de abajo).
            var xb = Tessellation.Breaks(b.MinX, b.MaxX, columns);
            var yb = Tessellation.Breaks(b.MinY, b.MaxY, rows);
            foreach (var pt in pattern.Points)
                counts[Bin(yb, pt.Y) * columns + Bin(xb, pt.X)]++;
        }
        else
        {
            foreach (var pt in pattern.Points) counts[Locate(tiles, pt, b)]++;
        }

        var areas = new double[tiles.Count];
        for (int k = 0; k < tiles.Count; k++)
        {
            var t = tiles[k];
            areas[k] = shape == QuadratShape.Square
                ? pattern.Window.IntersectionArea(t.Bounds)
                : pattern.Window.IntersectionArea(t.Polygon);
            if (areas[k] <= 0 && counts[k] > 0)
            {
                // Punto sobre el borde de una celda que no entra en la ventana: se pasa a la vecina que sí entra.
                int alt = Locate(tiles, Centroid(t.Polygon), b, exclude: k);
                if (alt >= 0) counts[alt] += counts[k];
                counts[k] = 0;
            }
        }
        var groups = Tessellation.Group(tiles, areas, mergeSlivers: shape != QuadratShape.Square);
        if (groups.Count < 2) throw new InvalidOperationException("Menos de 2 cuadrantes intersectan la ventana.");

        int n = pattern.Count;
        double totalArea = groups.Sum(g => g.Area);
        var quadrats = groups
            .Select(g => new Quadrat(tiles[g.Host].Column, tiles[g.Host].Row,
                                     g.Members.Select(k => tiles[k].Polygon).ToList(),
                                     g.Area, g.Members.Sum(k => counts[k]), n * g.Area / totalArea))
            .ToList();
        int effectiveRows = shape == QuadratShape.Square ? rows : quadrats.Select(q => q.Row).Distinct().Count();
        return Finish(quadrats, n, columns, effectiveRows, alternative, shape);
    }

    private static QuadratTestResult Finish(List<Quadrat> quadrats, int n, int columns, int rows, Alternative alternative, QuadratShape shape)
    {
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

        return new QuadratTestResult(columns, rows, quadrats, x2, df, p, alternative, morisita, vmr, shape);
    }

    /// <summary>Celda que contiene al punto (la primera, si cae sobre un borde compartido).</summary>
    private static int Locate(IReadOnlyList<TessellationCell> tiles, Point2D p, Envelope b, int exclude = -1)
    {
        double eps = 1e-9 * Math.Max(b.Width, b.Height) * Math.Max(b.Width, b.Height);
        int best = -1;
        double bestD = double.PositiveInfinity;
        for (int k = 0; k < tiles.Count; k++)
        {
            if (k == exclude) continue;
            var t = tiles[k];
            var e = t.Bounds;
            if (p.X < e.MinX - 1e-9 * b.Width || p.X > e.MaxX + 1e-9 * b.Width || p.Y < e.MinY - 1e-9 * b.Height || p.Y > e.MaxY + 1e-9 * b.Height)
                continue;
            if (Tessellation.ContainsConvex(t.Polygon, p, eps)) return k;
            double d = Centroid(t.Polygon).DistanceSquaredTo(p);
            if (d < bestD) { bestD = d; best = k; }
        }
        return best >= 0 ? best : 0;
    }

    private static Point2D Centroid(IReadOnlyList<Point2D> poly) =>
        new(poly.Average(v => v.X), poly.Average(v => v.Y));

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
