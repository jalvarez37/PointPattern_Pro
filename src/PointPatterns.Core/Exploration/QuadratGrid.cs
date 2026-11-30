using PointPatterns.Geometry;

namespace PointPatterns.Exploration;

/// <summary>Criterio para elegir el tamaño de los cuadrantes.</summary>
public enum QuadratSizeRule
{
    /// <summary>
    /// La grilla más fina en la que la aproximación χ² sigue siendo fiable (regla de Cochran):
    /// ningún conteo esperado menor que 1 y como mucho el 20 % menor que 5.
    /// </summary>
    ChiSquaredValidity,

    /// <summary>Área de cuadrante ≈ 2|W|/n (Greig-Smith; Bailey y Gatrell, 1995): unos 2 puntos esperados por cuadrante.</summary>
    TwiceMeanArea,
}

/// <summary>Grilla sugerida para el test de cuadrantes.</summary>
public sealed record QuadratGridSuggestion(
    int Columns,
    int Rows,
    int QuadratsInWindow,
    double MinExpected,
    double MeanExpected,
    double ShareBelowFive,
    QuadratSizeRule Rule,
    bool MeetsChiSquaredRule,
    QuadratShape Shape = QuadratShape.Square);

/// <summary>Elección de filas y columnas con cuadrantes lo más cuadrados posible.</summary>
public static class QuadratGrid
{
    /// <summary>Máximo de cuadrantes que se evalúan en una grilla candidata.</summary>
    private const int MaxCells = 40_000;

    public static QuadratGridSuggestion Suggest(PointPattern pattern, QuadratSizeRule rule, QuadratShape shape = QuadratShape.Square)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        int n = pattern.Count;
        if (n < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        var b = pattern.Window.Bounds;
        if (shape != QuadratShape.Square) return SuggestTiled(pattern, rule, shape);

        if (rule == QuadratSizeRule.TwiceMeanArea)
        {
            double side = Math.Sqrt(2 * pattern.Window.Area / n);
            int nx = Math.Max(1, (int)Math.Round(b.Width / side));
            int ny = Math.Max(1, (int)Math.Round(b.Height / side));
            if (nx * ny > MaxCells) (nx, ny) = Shrink(nx, ny);
            var s = Evaluate(pattern, nx, ny, rule);
            // Siempre al menos 2 cuadrantes dentro de la ventana.
            while (s.QuadratsInWindow < 2)
            {
                if (b.Width >= b.Height) nx++; else ny++;
                s = Evaluate(pattern, nx, ny, rule);
            }
            return s;
        }

        // χ²: se recorren grillas de cuadrantes casi cuadrados, de más gruesa a más fina, y se
        // queda la más fina que cumple la regla de Cochran. Con conteos esperados ≥ 1 no puede
        // haber más cuadrantes que puntos, lo que acota la búsqueda.
        QuadratGridSuggestion? best = null;
        QuadratGridSuggestion? fallback = null;
        double aspect = b.Height / b.Width;
        int maxShort = (int)Math.Ceiling(Math.Sqrt(n * Math.Min(aspect, 1 / aspect))) + 2;
        var seen = new HashSet<(int, int)>();
        for (int k = 1; k <= maxShort; k++)
        {
            int nx, ny;
            if (b.Width >= b.Height) { ny = k; nx = Math.Max(1, (int)Math.Round(k / aspect)); }
            else { nx = k; ny = Math.Max(1, (int)Math.Round(k * aspect)); }
            if (nx * ny < 2 || nx * ny > Math.Min(MaxCells, 4L * n) || !seen.Add((nx, ny))) continue;

            var s = Evaluate(pattern, nx, ny, rule);
            if (s.QuadratsInWindow < 2) continue;
            fallback ??= s;
            if (s.MeetsChiSquaredRule && (best is null || s.QuadratsInWindow > best.QuadratsInWindow)) best = s;
        }

        if (best is not null) return best;
        if (fallback is not null) return fallback;
        // Ventana muy alargada o muy pocos puntos: 2 cuadrantes a lo largo del lado mayor.
        return b.Width >= b.Height ? Evaluate(pattern, 2, 1, rule) : Evaluate(pattern, 1, 2, rule);
    }

    /// <summary>Conteos esperados bajo CSR de una grilla nx × ny (no dependen de dónde caen los puntos).</summary>
    public static QuadratGridSuggestion Evaluate(PointPattern pattern, int nx, int ny, QuadratSizeRule rule)
    {
        var b = pattern.Window.Bounds;
        var areas = new List<double>();
        for (int j = 0; j < ny; j++)
        {
            double y0 = b.MinY + b.Height * j / ny, y1 = j == ny - 1 ? b.MaxY : b.MinY + b.Height * (j + 1) / ny;
            for (int i = 0; i < nx; i++)
            {
                double x0 = b.MinX + b.Width * i / nx, x1 = i == nx - 1 ? b.MaxX : b.MinX + b.Width * (i + 1) / nx;
                double a = pattern.Window.IntersectionArea(new Envelope(x0, y0, x1, y1));
                if (a > 0) areas.Add(a);
            }
        }

        if (areas.Count == 0)
            return new QuadratGridSuggestion(nx, ny, 0, double.NaN, double.NaN, double.NaN, rule, false);

        double total = areas.Sum();
        int n = pattern.Count;
        double min = areas.Min() * n / total;
        double mean = (double)n / areas.Count;
        double below5 = areas.Count(a => a * n / total < 5) / (double)areas.Count;
        bool ok = areas.Count >= 2 && min >= 1 && below5 <= 0.2;
        return new QuadratGridSuggestion(nx, ny, areas.Count, min, mean, below5, rule, ok);
    }

    /// <summary>
    /// Hexágonos o triángulos: el tamaño de celda se fija con el número de columnas, así que se busca
    /// ese número con los mismos criterios que para los cuadrados.
    /// </summary>
    private static QuadratGridSuggestion SuggestTiled(PointPattern pattern, QuadratSizeRule rule, QuadratShape shape)
    {
        int n = pattern.Count;
        var b = pattern.Window.Bounds;
        if (rule == QuadratSizeRule.TwiceMeanArea)
        {
            double side = Tessellation.SideForArea(shape, 2 * pattern.Window.Area / n);
            int cols = Math.Max(1, (int)Math.Round(b.Width / Tessellation.ColumnWidth(shape, side)));
            var s = EvaluateTiled(pattern, shape, cols, rule);
            while (s.QuadratsInWindow < 2) s = EvaluateTiled(pattern, shape, ++cols, rule);
            return s;
        }

        QuadratGridSuggestion? best = null, fallback = null;
        for (int cols = 1; cols <= 2000; cols++)
        {
            var s = EvaluateTiled(pattern, shape, cols, rule);
            if (s.QuadratsInWindow > Math.Min(MaxCells, 4L * n)) break;
            if (s.QuadratsInWindow < 2) continue;
            fallback ??= s;
            if (s.MeetsChiSquaredRule && (best is null || s.QuadratsInWindow > best.QuadratsInWindow)) best = s;
        }
        return best ?? fallback ?? EvaluateTiled(pattern, shape, 2, rule);
    }

    /// <summary>Conteos esperados bajo CSR de una teselación de hexágonos o triángulos con <paramref name="columns"/> columnas.</summary>
    public static QuadratGridSuggestion EvaluateTiled(PointPattern pattern, QuadratShape shape, int columns, QuadratSizeRule rule)
    {
        var tiles = Tessellation.Cells(pattern.Window.Bounds, shape, columns, 0);
        var cellAreas = tiles.Select(t => pattern.Window.IntersectionArea(t.Polygon)).ToArray();
        var groups = Tessellation.Group(tiles, cellAreas, mergeSlivers: true);
        var areas = groups.Select(g => g.Area).ToList();
        int rows = groups.Select(g => tiles[g.Host].Row).Distinct().Count();
        if (areas.Count == 0)
            return new QuadratGridSuggestion(columns, rows, 0, double.NaN, double.NaN, double.NaN, rule, false, shape);
        double total = areas.Sum();
        int n = pattern.Count;
        double min = areas.Min() * n / total;
        double below5 = areas.Count(a => a * n / total < 5) / (double)areas.Count;
        bool ok = areas.Count >= 2 && min >= 1 && below5 <= 0.2;
        return new QuadratGridSuggestion(columns, rows, areas.Count, min, (double)n / areas.Count, below5, rule, ok, shape);
    }

    private static (int, int) Shrink(int nx, int ny)
    {
        double f = Math.Sqrt((double)MaxCells / (nx * ny));
        return (Math.Max(1, (int)(nx * f)), Math.Max(1, (int)(ny * f)));
    }
}
