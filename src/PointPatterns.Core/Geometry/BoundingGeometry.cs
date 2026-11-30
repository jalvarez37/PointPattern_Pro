namespace PointPatterns.Geometry;

/// <summary>
/// Métodos de la herramienta Minimum Bounding Geometry de ArcGIS para construir una ventana de
/// estudio a partir de los propios puntos.
/// </summary>
public enum BoundingMethod
{
    /// <summary>Rectángulo alineado con los ejes (ENVELOPE).</summary>
    Envelope,

    /// <summary>Rectángulo, con cualquier orientación, de área mínima (RECTANGLE_BY_AREA).</summary>
    RectangleByArea,

    /// <summary>Rectángulo, con cualquier orientación, de ancho mínimo (RECTANGLE_BY_WIDTH).</summary>
    RectangleByWidth,

    /// <summary>Envolvente convexa (CONVEX_HULL).</summary>
    ConvexHull,

    /// <summary>Círculo mínimo que contiene a todos los puntos (CIRCLE).</summary>
    Circle,
}

/// <summary>Geometrías envolventes mínimas de un conjunto de puntos.</summary>
public static class BoundingGeometry
{
    /// <summary>Vértices del polígono con que se aproxima el círculo.</summary>
    public const int CircleVertices = 128;

    /// <summary>Anillo (sin repetir el vértice de cierre, en sentido antihorario) que envuelve los puntos.</summary>
    public static IReadOnlyList<Point2D> Ring(IReadOnlyList<Point2D> points, BoundingMethod method)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2) throw new ArgumentException("Se necesitan al menos 2 puntos.");
        var ring = method switch
        {
            BoundingMethod.Envelope => EnvelopeRing(Geometry.Envelope.Of(points)),
            BoundingMethod.RectangleByArea => MinimumRectangle(points, byArea: true),
            BoundingMethod.RectangleByWidth => MinimumRectangle(points, byArea: false),
            BoundingMethod.ConvexHull => ConvexHull(points),
            BoundingMethod.Circle => CircleRing(MinimumEnclosingCircle(points), CircleVertices),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };
        if (ring.Count < 3 || Math.Abs(SignedArea(ring)) <= 0)
            throw new InvalidOperationException("Los puntos están alineados: la geometría envolvente no tiene área.");
        return ring;
    }

    /// <summary>Ventana de estudio con el método indicado.</summary>
    public static Window Window(IReadOnlyList<Point2D> points, BoundingMethod method) =>
        method == BoundingMethod.Envelope
            ? Geometry.Window.Rectangle(Geometry.Envelope.Of(points))
            : Geometry.Window.FromRings(new[] { Ring(points, method) });

    /// <summary>Envolvente convexa por la cadena monótona de Andrew, antihoraria, sin puntos colineales.</summary>
    public static IReadOnlyList<Point2D> ConvexHull(IReadOnlyList<Point2D> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToArray();
        if (p.Length < 3) return p;
        var hull = new Point2D[2 * p.Length];
        int k = 0;
        for (int i = 0; i < p.Length; i++)
        {
            while (k >= 2 && Cross(hull[k - 2], hull[k - 1], p[i]) <= 0) k--;
            hull[k++] = p[i];
        }
        for (int i = p.Length - 2, t = k + 1; i >= 0; i--)
        {
            while (k >= t && Cross(hull[k - 2], hull[k - 1], p[i]) <= 0) k--;
            hull[k++] = p[i];
        }
        return hull.Take(k - 1).ToArray();
    }

    /// <summary>
    /// Rectángulo mínimo por calibres rotatorios: el óptimo tiene un lado sobre una arista de la
    /// envolvente convexa, así que basta probar cada arista.
    /// </summary>
    public static IReadOnlyList<Point2D> MinimumRectangle(IReadOnlyList<Point2D> points, bool byArea)
    {
        var hull = ConvexHull(points);
        if (hull.Count < 3) return hull;

        double bestScore = double.PositiveInfinity;
        Point2D[] best = Array.Empty<Point2D>();
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Count];
            double len = a.DistanceTo(b);
            if (len == 0) continue;
            double ux = (b.X - a.X) / len, uy = (b.Y - a.Y) / len; // dirección de la arista
            double vx = -uy, vy = ux;                              // normal hacia el interior

            double minU = double.PositiveInfinity, maxU = double.NegativeInfinity, maxV = double.NegativeInfinity, minV = double.PositiveInfinity;
            foreach (var q in hull)
            {
                double du = (q.X - a.X) * ux + (q.Y - a.Y) * uy;
                double dv = (q.X - a.X) * vx + (q.Y - a.Y) * vy;
                minU = Math.Min(minU, du); maxU = Math.Max(maxU, du);
                minV = Math.Min(minV, dv); maxV = Math.Max(maxV, dv);
            }
            double w = maxU - minU, h = maxV - minV;
            // Por área: el menor w·h. Por ancho: el menor lado corto; a igualdad, el de menor área.
            double score = byArea ? w * h : Math.Min(w, h) + 1e-12 * w * h / Math.Max(w, h);
            if (score < bestScore)
            {
                bestScore = score;
                Point2D At(double u, double v) => new(a.X + u * ux + v * vx, a.Y + u * uy + v * vy);
                best = new[] { At(minU, minV), At(maxU, minV), At(maxU, maxV), At(minU, maxV) };
            }
        }
        return best;
    }

    /// <summary>Círculo mínimo que contiene los puntos (algoritmo de Welzl, versión iterativa con orden aleatorio fijo).</summary>
    public static (Point2D Center, double Radius) MinimumEnclosingCircle(IReadOnlyList<Point2D> points)
    {
        var p = points.Distinct().ToArray();
        new Random(12345).Shuffle(p);
        var c = (Center: p[0], Radius: 0.0);
        for (int i = 1; i < p.Length; i++)
        {
            if (Inside(c, p[i])) continue;
            c = (p[i], 0.0);
            for (int j = 0; j < i; j++)
            {
                if (Inside(c, p[j])) continue;
                c = Circle2(p[i], p[j]);
                for (int k = 0; k < j; k++)
                {
                    if (Inside(c, p[k])) continue;
                    c = Circle3(p[i], p[j], p[k]) ?? c;
                }
            }
        }
        return c;
    }

    /// <summary>
    /// Polígono regular circunscrito al círculo (radio r / cos(π/m)), para que ningún punto del
    /// círculo quede fuera de la ventana.
    /// </summary>
    public static IReadOnlyList<Point2D> CircleRing((Point2D Center, double Radius) c, int vertices)
    {
        double r = c.Radius / Math.Cos(Math.PI / vertices);
        var ring = new Point2D[vertices];
        for (int i = 0; i < vertices; i++)
        {
            double t = 2 * Math.PI * i / vertices;
            ring[i] = new Point2D(c.Center.X + r * Math.Cos(t), c.Center.Y + r * Math.Sin(t));
        }
        return ring;
    }

    private static Point2D[] EnvelopeRing(Envelope e) => new[]
    {
        new Point2D(e.MinX, e.MinY), new Point2D(e.MaxX, e.MinY),
        new Point2D(e.MaxX, e.MaxY), new Point2D(e.MinX, e.MaxY),
    };

    private static bool Inside((Point2D Center, double Radius) c, Point2D p) =>
        c.Center.DistanceTo(p) <= c.Radius * (1 + 1e-12) + 1e-12;

    private static (Point2D, double) Circle2(Point2D a, Point2D b)
    {
        var m = new Point2D((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        return (m, m.DistanceTo(a));
    }

    private static (Point2D, double)? Circle3(Point2D a, Point2D b, Point2D c)
    {
        double bx = b.X - a.X, by = b.Y - a.Y, cx = c.X - a.X, cy = c.Y - a.Y;
        double d = 2 * (bx * cy - by * cx);
        if (d == 0) return null;
        double b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
        var center = new Point2D(a.X + (cy * b2 - by * c2) / d, a.Y + (bx * c2 - cx * b2) / d);
        return (center, center.DistanceTo(a));
    }

    private static double Cross(Point2D o, Point2D a, Point2D b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    private static double SignedArea(IReadOnlyList<Point2D> r)
    {
        double s = 0;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) s += r[j].X * r[i].Y - r[i].X * r[j].Y;
        return s / 2;
    }
}
