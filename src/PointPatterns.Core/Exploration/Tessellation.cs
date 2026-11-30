using PointPatterns.Geometry;

namespace PointPatterns.Exploration;

/// <summary>Forma de los cuadrantes.</summary>
public enum QuadratShape
{
    Square,
    Hexagon,
    Triangle,
}

/// <summary>Una celda de la teselación: su columna, su fila y su polígono convexo (antihorario).</summary>
public sealed record TessellationCell(int Column, int Row, IReadOnlyList<Point2D> Polygon)
{
    public Envelope Bounds { get; } = Envelope.Of(Polygon);
}

/// <summary>
/// Teselaciones regulares que cubren el rectángulo envolvente de la ventana. El tamaño de celda se fija
/// con el número de columnas a lo ancho:
/// <list type="bullet">
/// <item>Cuadrados (en realidad rectángulos): <c>columns × rows</c> exactos, como quadratcount de spatstat.</item>
/// <item>Hexágonos con vértice arriba: ancho √3·s = W / columnas; las filas salen solas.</item>
/// <item>Triángulos equiláteros, alternando hacia arriba y hacia abajo: lado = W / columnas.</item>
/// </list>
/// </summary>
public static class Tessellation
{
    public static IReadOnlyList<TessellationCell> Cells(Envelope b, QuadratShape shape, int columns, int rows)
    {
        if (columns < 1) throw new ArgumentException("El número de columnas debe ser positivo.");
        return shape switch
        {
            QuadratShape.Square => Squares(b, columns, Math.Max(1, rows)),
            QuadratShape.Hexagon => Hexagons(b, columns),
            QuadratShape.Triangle => Triangles(b, columns),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    /// <summary>Lado de la celda que tiene el área indicada.</summary>
    public static double SideForArea(QuadratShape shape, double area) => shape switch
    {
        QuadratShape.Hexagon => Math.Sqrt(2 * area / (3 * Math.Sqrt(3))),
        QuadratShape.Triangle => Math.Sqrt(4 * area / Math.Sqrt(3)),
        _ => Math.Sqrt(area),
    };

    /// <summary>Ancho horizontal que ocupa una columna de celdas de lado s.</summary>
    public static double ColumnWidth(QuadratShape shape, double side) => shape switch
    {
        QuadratShape.Hexagon => Math.Sqrt(3) * side,
        _ => side,
    };

    /// <summary>Breaks de spatstat: el último corte es exactamente el máximo.</summary>
    internal static double[] Breaks(double min, double max, int n)
    {
        var br = new double[n + 1];
        for (int i = 0; i <= n; i++) br[i] = min + (max - min) * i / n;
        br[n] = max;
        return br;
    }

    private static List<TessellationCell> Squares(Envelope b, int nx, int ny)
    {
        var xb = Breaks(b.MinX, b.MaxX, nx);
        var yb = Breaks(b.MinY, b.MaxY, ny);
        var cells = new List<TessellationCell>(nx * ny);
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                cells.Add(new TessellationCell(i, j, new[]
                {
                    new Point2D(xb[i], yb[j]), new Point2D(xb[i + 1], yb[j]),
                    new Point2D(xb[i + 1], yb[j + 1]), new Point2D(xb[i], yb[j + 1]),
                }));
        return cells;
    }

    private static List<TessellationCell> Hexagons(Envelope b, int columns)
    {
        double w = b.Width / columns;     // ancho de un hexágono (entre lados verticales)
        double s = w / Math.Sqrt(3);      // lado
        double dy = 1.5 * s;              // separación vertical entre filas
        int rows = (int)Math.Ceiling(b.Height / dy) + 1;
        var cells = new List<TessellationCell>();
        for (int r = 0; r <= rows; r++)
        {
            double cy = b.MinY + r * dy;
            double offset = (r % 2 == 1) ? w / 2 : 0; // filas impares desplazadas medio hexágono
            for (int c = -1; c <= columns; c++)
            {
                double cx = b.MinX + c * w + offset;
                var poly = new Point2D[6];
                for (int k = 0; k < 6; k++)
                {
                    double t = Math.PI / 6 + k * Math.PI / 3; // vértice arriba: 30°, 90°, …
                    poly[k] = new Point2D(cx + s * Math.Cos(t), cy + s * Math.Sin(t));
                }
                var cell = new TessellationCell(c + 1, r, poly);
                if (Overlaps(cell.Bounds, b)) cells.Add(cell);
            }
        }
        return Renumber(cells);
    }

    private static List<TessellationCell> Triangles(Envelope b, int columns)
    {
        double s = b.Width / columns;
        double h = s * Math.Sqrt(3) / 2;
        int rows = (int)Math.Ceiling(b.Height / h);
        var cells = new List<TessellationCell>();
        for (int r = 0; r < Math.Max(1, rows); r++)
        {
            double y0 = b.MinY + r * h, y1 = y0 + h;
            for (int i = -1; i <= 2 * columns; i++)
            {
                double x = b.MinX + i * s / 2;
                bool up = ((i + r) % 2 + 2) % 2 == 0;
                Point2D[] poly = up
                    ? new[] { new Point2D(x, y0), new Point2D(x + s, y0), new Point2D(x + s / 2, y1) }
                    : new[] { new Point2D(x + s / 2, y0), new Point2D(x + s, y1), new Point2D(x, y1) };
                var cell = new TessellationCell(i + 1, r, poly);
                if (Overlaps(cell.Bounds, b)) cells.Add(cell);
            }
        }
        return Renumber(cells);
    }

    /// <summary>Columnas y filas desde 0 contando solo las celdas que quedaron.</summary>
    private static List<TessellationCell> Renumber(List<TessellationCell> cells)
    {
        if (cells.Count == 0) return cells;
        int c0 = cells.Min(c => c.Column), r0 = cells.Min(c => c.Row);
        return cells.Select(c => c with { Column = c.Column - c0, Row = c.Row - r0 }).ToList();
    }

    private static bool Overlaps(Envelope a, Envelope b) =>
        a.MaxX > b.MinX && a.MinX < b.MaxX && a.MaxY > b.MinY && a.MinY < b.MaxY;

    /// <summary>Fracción mínima de su área que una celda debe conservar dentro de la ventana para no fusionarse.</summary>
    public const double SliverFraction = 0.5;

    /// <summary>
    /// Agrupa las celdas que intersectan la ventana. Con hexágonos y triángulos, las celdas del borde que
    /// conservan menos de la mitad de su área (astillas) se fusionan con la vecina, de lado compartido,
    /// con más área dentro de la ventana; así ningún cuadrante queda con un conteo esperado diminuto.
    /// Devuelve, para cada grupo, la celda anfitriona, sus miembros y el área total dentro de la ventana.
    /// </summary>
    public static List<(int Host, List<int> Members, double Area)> Group(IReadOnlyList<TessellationCell> tiles, double[] areas, bool mergeSlivers)
    {
        int m = tiles.Count;
        var owner = Enumerable.Range(0, m).ToArray();
        if (mergeSlivers)
        {
            var full = tiles.Select(t => Math.Abs(PolygonArea(t.Polygon))).ToArray();
            bool Sliver(int k) => areas[k] > 0 && areas[k] < SliverFraction * full[k];
            for (int k = 0; k < m; k++)
            {
                if (!Sliver(k)) continue;
                int best = -1;
                bool bestSliver = true;
                double bestArea = -1;
                double tol = 1e-6 * Math.Sqrt(full[k]);
                for (int j = 0; j < m; j++)
                {
                    if (j == k || areas[j] <= 0 || !SharesEdge(tiles[k], tiles[j], tol)) continue;
                    bool js = Sliver(j);
                    // Preferir una vecina que no sea astilla; entre iguales, la de más área.
                    if (best < 0 || (bestSliver && !js) || (bestSliver == js && areas[j] > bestArea))
                    {
                        best = j; bestSliver = js; bestArea = areas[j];
                    }
                }
                if (best >= 0 && !(bestSliver && areas[best] < areas[k])) owner[k] = best;
            }
        }

        int Root(int k)
        {
            var seen = new HashSet<int>();
            while (owner[k] != k && seen.Add(k)) k = owner[k];
            return k;
        }

        var groups = new Dictionary<int, (List<int> Members, double Area)>();
        for (int k = 0; k < m; k++)
        {
            if (areas[k] <= 0) continue;
            int r = Root(k);
            if (!groups.TryGetValue(r, out var g)) g = (new List<int>(), 0);
            g.Members.Add(k);
            groups[r] = (g.Members, g.Area + areas[k]);
        }
        return groups.OrderBy(g => g.Key).Select(g => (g.Key, g.Value.Members, g.Value.Area)).ToList();
    }

    private static bool SharesEdge(TessellationCell a, TessellationCell b, double tol)
    {
        var ea = a.Bounds;
        var eb = b.Bounds;
        if (ea.MaxX < eb.MinX - tol || eb.MaxX < ea.MinX - tol || ea.MaxY < eb.MinY - tol || eb.MaxY < ea.MinY - tol) return false;
        int shared = 0;
        foreach (var p in a.Polygon)
            foreach (var q in b.Polygon)
                if (Math.Abs(p.X - q.X) <= tol && Math.Abs(p.Y - q.Y) <= tol) { shared++; break; }
        return shared >= 2;
    }

    private static double PolygonArea(IReadOnlyList<Point2D> r)
    {
        double s = 0;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) s += r[j].X * r[i].Y - r[i].X * r[j].Y;
        return s / 2;
    }

    /// <summary>Verdadero si p está dentro (o sobre el borde) del polígono convexo antihorario.</summary>
    internal static bool ContainsConvex(IReadOnlyList<Point2D> poly, Point2D p, double eps)
    {
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var c = poly[(i + 1) % poly.Count];
            double cross = (c.X - a.X) * (p.Y - a.Y) - (c.Y - a.Y) * (p.X - a.X);
            if (cross < -eps) return false;
        }
        return true;
    }
}
