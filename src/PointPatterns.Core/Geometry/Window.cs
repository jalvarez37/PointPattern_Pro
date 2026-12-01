namespace PointPatterns.Geometry;

/// <summary>
/// Ventana de estudio W: un polígono, posiblemente con varias partes y huecos.
/// Los anillos exteriores y los huecos deben tener orientaciones opuestas, como en
/// ArcGIS (exterior horario, huecos antihorarios) o en spatstat (al revés).
/// La pertenencia de un punto usa la regla par-impar, que no depende de la orientación.
/// </summary>
public sealed partial class Window
{
    private readonly Point2D[][] _rings;
    private readonly int _orientation;

    private Window(Point2D[][] rings, bool isRectangle)
    {
        _rings = rings;
        IsRectangle = isRectangle;
        Bounds = Envelope.Of(rings.SelectMany(r => r));
        double signed = rings.Sum(r => SignedArea(r));
        Area = Math.Abs(signed);
        _orientation = Math.Sign(signed);
        Perimeter = rings.Sum(RingLength);
        if (!(Area > 0)) throw new ArgumentException("La ventana de estudio tiene área nula.");
    }

    /// <summary>Anillos del polígono, sin repetir el vértice de cierre.</summary>
    public IReadOnlyList<IReadOnlyList<Point2D>> Rings => _rings;

    /// <summary>Verdadero si la ventana es un rectángulo alineado con los ejes.</summary>
    public bool IsRectangle { get; }

    /// <summary>+1 o −1: signo del área con signo de la suma de anillos.</summary>
    internal int Orientation => _orientation;

    public Envelope Bounds { get; }
    public double Area { get; }
    public double Perimeter { get; }

    public static Window Rectangle(double minX, double maxX, double minY, double maxY)
    {
        if (!(maxX > minX && maxY > minY)) throw new ArgumentException("Rectángulo inválido.");
        var ring = new[]
        {
            new Point2D(minX, minY), new Point2D(maxX, minY),
            new Point2D(maxX, maxY), new Point2D(minX, maxY),
        };
        return new Window(new[] { ring }, true);
    }

    public static Window Rectangle(Envelope e) => Rectangle(e.MinX, e.MaxX, e.MinY, e.MaxY);

    /// <summary>
    /// La misma ventana con las coordenadas multiplicadas por <paramref name="factor"/> (cambio de unidades, como
    /// rescale() de spatstat con 1/factor): las distancias se multiplican por el factor y las áreas por su cuadrado.
    /// </summary>
    public Window Scaled(double factor)
    {
        if (!(factor > 0)) throw new ArgumentException("El factor de escala debe ser positivo.");
        if (factor == 1) return this;
        if (IsRectangle) return Rectangle(Bounds.MinX * factor, Bounds.MaxX * factor, Bounds.MinY * factor, Bounds.MaxY * factor);
        return new Window(_rings.Select(r => r.Select(p => new Point2D(p.X * factor, p.Y * factor)).ToArray()).ToArray(), false);
    }

    /// <summary>Crea la ventana a partir de anillos. Un único anillo rectangular se reconoce como rectángulo.</summary>
    public static Window FromRings(IEnumerable<IEnumerable<Point2D>> rings)
    {
        var clean = new List<Point2D[]>();
        foreach (var ring in rings)
        {
            var pts = new List<Point2D>();
            foreach (var p in ring)
                if (pts.Count == 0 || pts[^1] != p) pts.Add(p);
            if (pts.Count > 1 && pts[0] == pts[^1]) pts.RemoveAt(pts.Count - 1);
            if (pts.Count >= 3) clean.Add(pts.ToArray());
        }
        if (clean.Count == 0) throw new ArgumentException("La ventana no tiene anillos válidos.");

        if (clean.Count == 1 && IsAxisAlignedRectangle(clean[0]))
            return Rectangle(Envelope.Of(clean[0]));
        return new Window(clean.ToArray(), false);
    }

    private static bool IsAxisAlignedRectangle(Point2D[] r)
    {
        if (r.Length != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            var a = r[i];
            var b = r[(i + 1) % 4];
            if (a.X != b.X && a.Y != b.Y) return false;
        }
        var e = Envelope.Of(r);
        return Math.Abs(Math.Abs(SignedArea(r)) - e.Area) <= 1e-12 * e.Area;
    }

    /// <summary>Verdadero si el punto está dentro de la ventana.</summary>
    public bool Contains(Point2D p)
    {
        if (!Bounds.Contains(p)) return false;
        if (IsRectangle) return true;
        bool inside = false;
        foreach (var ring in _rings)
        {
            int n = ring.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = ring[i];
                var b = ring[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) &&
                    p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
        }
        return inside;
    }

    /// <summary>Distancia de un punto al borde de la ventana.</summary>
    public double DistanceToBoundary(Point2D p)
    {
        double best = double.PositiveInfinity;
        foreach (var ring in _rings)
        {
            int n = ring.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
                best = Math.Min(best, SegmentDistance(p, ring[j], ring[i]));
        }
        return best;
    }

    /// <summary>Área de la intersección de la ventana con un rectángulo.</summary>
    public double IntersectionArea(Envelope rect)
    {
        if (IsRectangle)
        {
            double w = Math.Min(rect.MaxX, Bounds.MaxX) - Math.Max(rect.MinX, Bounds.MinX);
            double h = Math.Min(rect.MaxY, Bounds.MaxY) - Math.Max(rect.MinY, Bounds.MinY);
            return w > 0 && h > 0 ? w * h : 0.0;
        }
        // Sutherland-Hodgman: recortar cada anillo contra un rectángulo (convexo) conserva
        // el área con signo, así que la suma de los anillos recortados es el área de W ∩ rect.
        double total = 0;
        foreach (var ring in _rings)
            total += SignedArea(ClipToRect(ring, rect));
        return Math.Max(0.0, total * _orientation);
    }

    /// <summary>Área de la intersección de la ventana con un polígono convexo (hexágono, triángulo…).</summary>
    public double IntersectionArea(IReadOnlyList<Point2D> convex)
    {
        var clip = SignedArea(convex) >= 0 ? convex.ToArray() : convex.Reverse().ToArray();
        double total = 0;
        foreach (var ring in _rings)
        {
            var output = new List<Point2D>(ring);
            for (int k = 0; k < clip.Length && output.Count > 0; k++)
            {
                var a = clip[k];
                var b = clip[(k + 1) % clip.Length];
                output = ClipEdge(output, p => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) >= 0,
                                  (p, q) => IntersectLine(p, q, a, b));
            }
            total += SignedArea(output);
        }
        return Math.Max(0.0, total * _orientation);
    }

    private static Point2D IntersectLine(Point2D p, Point2D q, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double fp = dx * (p.Y - a.Y) - dy * (p.X - a.X);
        double fq = dx * (q.Y - a.Y) - dy * (q.X - a.X);
        double t = fp / (fp - fq);
        return new Point2D(p.X + t * (q.X - p.X), p.Y + t * (q.Y - p.Y));
    }

    /// <summary>Diámetro: mayor distancia entre dos vértices de la ventana.</summary>
    public double Diameter()
    {
        var v = _rings.SelectMany(r => r).ToArray();
        double best = 0;
        for (int i = 0; i < v.Length; i++)
            for (int j = i + 1; j < v.Length; j++)
                best = Math.Max(best, v[i].DistanceSquaredTo(v[j]));
        return Math.Sqrt(best);
    }

    internal static double SignedArea(IReadOnlyList<Point2D> ring)
    {
        double s = 0;
        int n = ring.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
            s += (ring[j].X * ring[i].Y) - (ring[i].X * ring[j].Y);
        return 0.5 * s;
    }

    private static double RingLength(Point2D[] ring)
    {
        double s = 0;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            s += ring[i].DistanceTo(ring[j]);
        return s;
    }

    private static double SegmentDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 > 0 ? ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2 : 0;
        t = Math.Clamp(t, 0, 1);
        return p.DistanceTo(new Point2D(a.X + t * dx, a.Y + t * dy));
    }

    private static List<Point2D> ClipToRect(IReadOnlyList<Point2D> ring, Envelope r)
    {
        var output = new List<Point2D>(ring);
        output = ClipEdge(output, p => p.X >= r.MinX, (a, b) => IntersectX(a, b, r.MinX));
        output = ClipEdge(output, p => p.X <= r.MaxX, (a, b) => IntersectX(a, b, r.MaxX));
        output = ClipEdge(output, p => p.Y >= r.MinY, (a, b) => IntersectY(a, b, r.MinY));
        output = ClipEdge(output, p => p.Y <= r.MaxY, (a, b) => IntersectY(a, b, r.MaxY));
        return output;
    }

    private static List<Point2D> ClipEdge(List<Point2D> input, Func<Point2D, bool> inside, Func<Point2D, Point2D, Point2D> intersect)
    {
        var result = new List<Point2D>(input.Count + 4);
        if (input.Count == 0) return result;
        var prev = input[^1];
        bool prevIn = inside(prev);
        foreach (var cur in input)
        {
            bool curIn = inside(cur);
            if (curIn)
            {
                if (!prevIn) result.Add(intersect(prev, cur));
                result.Add(cur);
            }
            else if (prevIn)
            {
                result.Add(intersect(prev, cur));
            }
            prev = cur;
            prevIn = curIn;
        }
        return result;
    }

    private static Point2D IntersectX(Point2D a, Point2D b, double x)
    {
        double t = (x - a.X) / (b.X - a.X);
        return new Point2D(x, a.Y + t * (b.Y - a.Y));
    }

    private static Point2D IntersectY(Point2D a, Point2D b, double y)
    {
        double t = (y - a.Y) / (b.Y - a.Y);
        return new Point2D(a.X + t * (b.X - a.X), y);
    }
}
