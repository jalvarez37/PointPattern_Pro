namespace PointPatterns.Geometry;

/// <summary>
/// Geometría que necesitan las correcciones de borde de las funciones de segundo orden: qué parte de una
/// circunferencia cae dentro de la ventana (corrección isotrópica de Ripley) y el área de la ventana
/// intersecada con una copia trasladada de sí misma (corrección de traslación). Ambas son exactas.
/// </summary>
public sealed partial class Window
{
    private double? _boundingRadius;

    /// <summary>Radio del menor círculo que contiene la ventana (boundingradius de spatstat).</summary>
    public double BoundingRadius => _boundingRadius ??= IsRectangle
        ? 0.5 * Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height)
        : BoundingGeometry.MinimumEnclosingCircle(_rings.SelectMany(r => r).ToList()).Radius;

    /// <summary>Lado menor del rectángulo envolvente.</summary>
    public double ShortSide => Math.Min(Bounds.Width, Bounds.Height);

    /// <summary>Diámetro del rectángulo envolvente (su diagonal).</summary>
    public double FrameDiameter => Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height);

    /// <summary>
    /// Ángulo total (en radianes, entre 0 y 2π) de la circunferencia de centro <paramref name="c"/> y radio
    /// <paramref name="r"/> que queda dentro de la ventana. Se cortan la circunferencia y todas las aristas,
    /// y se prueba el punto medio de cada arco entre cortes consecutivos.
    /// </summary>
    public double InteriorAngle(Point2D c, double r)
    {
        if (!(r > 0)) return 2 * Math.PI;
        var angles = new List<double>();
        double r2 = r * r;
        foreach (var ring in _rings)
        {
            int n = ring.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = ring[j];
                var b = ring[i];
                double ax = a.X - c.X, ay = a.Y - c.Y;
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double qa = dx * dx + dy * dy;
                if (qa == 0) continue;
                double qb = 2 * (ax * dx + ay * dy);
                double qc = ax * ax + ay * ay - r2;
                double disc = qb * qb - 4 * qa * qc;
                if (disc < 0) continue;
                double sq = Math.Sqrt(disc);
                // raíces estables numéricamente
                double q = -0.5 * (qb + (qb >= 0 ? sq : -sq));
                double t1 = q / qa;
                double t2 = q != 0 ? qc / q : t1;
                foreach (double t in t1 == t2 ? new[] { t1 } : new[] { t1, t2 })
                {
                    if (t < 0 || t > 1) continue;
                    double px = ax + t * dx, py = ay + t * dy;
                    double th = Math.Atan2(py, px);
                    if (th < 0) th += 2 * Math.PI;
                    angles.Add(th);
                }
            }
        }
        if (angles.Count == 0)
            return Contains(new Point2D(c.X + r, c.Y)) ? 2 * Math.PI : 0;
        angles.Sort();
        double inside = 0;
        for (int k = 0; k < angles.Count; k++)
        {
            double a0 = angles[k];
            double a1 = k + 1 < angles.Count ? angles[k + 1] : angles[0] + 2 * Math.PI;
            double span = a1 - a0;
            if (span <= 0) continue;
            double mid = a0 + 0.5 * span;
            if (Contains(new Point2D(c.X + r * Math.Cos(mid), c.Y + r * Math.Sin(mid)))) inside += span;
        }
        return Math.Min(inside, 2 * Math.PI);
    }

    /// <summary>
    /// Área de W ∩ (W + v), con v = (<paramref name="dx"/>, <paramref name="dy"/>). En un rectángulo es
    /// (ancho − |dx|)(alto − |dy|). En un polígono se integra x dy (teorema de Green) a lo largo del borde
    /// de la intersección: los tramos del borde de W que caen dentro de W + v, más los tramos del borde de
    /// W + v que caen dentro de W. Los tramos compartidos (aristas superpuestas, frecuentes al trasladar en
    /// horizontal o vertical) se cuentan una vez si van en el mismo sentido y ninguna si van en sentido opuesto.
    /// </summary>
    public double OverlapWithShift(double dx, double dy)
    {
        if (IsRectangle)
        {
            double w = Bounds.Width - Math.Abs(dx), h = Bounds.Height - Math.Abs(dy);
            return w > 0 && h > 0 ? w * h : 0;
        }
        if (Math.Abs(dx) >= Bounds.Width || Math.Abs(dy) >= Bounds.Height) return 0;
        if (dx == 0 && dy == 0) return Area;

        var edges = LocalEdges();
        double eps = 1e-10 * Math.Max(Bounds.Width, Bounds.Height);
        double total = BoundaryInside(edges, 0, 0, edges, dx, dy, keepShared: true, eps)
                     + BoundaryInside(edges, dx, dy, edges, 0, 0, keepShared: false, eps);
        return Math.Clamp(total * _orientation, 0, Area);
    }

    private (double X0, double Y0, double X1, double Y1)[]? _localEdges;

    /// <summary>Aristas en coordenadas relativas a la esquina inferior izquierda (evita perder precisión con coordenadas UTM).</summary>
    private (double X0, double Y0, double X1, double Y1)[] LocalEdges()
    {
        if (_localEdges != null) return _localEdges;
        var list = new List<(double, double, double, double)>();
        double ox = Bounds.MinX, oy = Bounds.MinY;
        foreach (var ring in _rings)
        {
            int n = ring.Length;
            for (int k = 0; k < n; k++)
            {
                var a = ring[k];
                var b = ring[(k + 1) % n];
                list.Add((a.X - ox, a.Y - oy, b.X - ox, b.Y - oy));
            }
        }
        return _localEdges = list.ToArray();
    }

    /// <summary>Regla par-impar en coordenadas locales, con la ventana trasladada por (sx, sy).</summary>
    private static bool ContainsLocal((double X0, double Y0, double X1, double Y1)[] edges, double sx, double sy, double px, double py)
    {
        px -= sx;
        py -= sy;
        bool inside = false;
        foreach (var e in edges)
        {
            if ((e.Y0 > py) != (e.Y1 > py) &&
                px < (e.X1 - e.X0) * (py - e.Y0) / (e.Y1 - e.Y0) + e.X0)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>∮ x dy / 2 sobre los tramos de las aristas de P (trasladadas por p) que quedan dentro de Q (trasladada por q).</summary>
    private static double BoundaryInside((double X0, double Y0, double X1, double Y1)[] pEdges, double pdx, double pdy,
                                         (double X0, double Y0, double X1, double Y1)[] qEdges, double qdx, double qdy,
                                         bool keepShared, double eps)
    {
        double total = 0;
        var ts = new List<double>(8);
        foreach (var pe in pEdges)
        {
            double ax = pe.X0 + pdx, ay = pe.Y0 + pdy, bx = pe.X1 + pdx, by = pe.Y1 + pdy;
            double ux = bx - ax, uy = by - ay;
            double len2 = ux * ux + uy * uy;
            if (len2 == 0) continue;
            double len = Math.Sqrt(len2);
            double minX = Math.Min(ax, bx) - eps, maxX = Math.Max(ax, bx) + eps;
            double minY = Math.Min(ay, by) - eps, maxY = Math.Max(ay, by) + eps;

            ts.Clear();
            ts.Add(0);
            ts.Add(1);
            foreach (var qe in qEdges)
            {
                double cx = qe.X0 + qdx, cy = qe.Y0 + qdy, ex = qe.X1 + qdx, ey = qe.Y1 + qdy;
                if (Math.Max(cx, ex) < minX || Math.Min(cx, ex) > maxX || Math.Max(cy, ey) < minY || Math.Min(cy, ey) > maxY) continue;
                double vx = ex - cx, vy = ey - cy;
                double den = ux * vy - uy * vx;
                double wx = cx - ax, wy = cy - ay;
                double vlen = Math.Sqrt(vx * vx + vy * vy);
                if (Math.Abs(den) <= 1e-12 * len * vlen)
                {
                    // paralelas: si son colineales, los extremos de la arista de Q parten la de P
                    double dist = Math.Abs(ux * wy - uy * wx) / len;
                    if (dist > eps) continue;
                    double t0 = (wx * ux + wy * uy) / len2;
                    double t1 = ((ex - ax) * ux + (ey - ay) * uy) / len2;
                    if (t0 > 0 && t0 < 1) ts.Add(t0);
                    if (t1 > 0 && t1 < 1) ts.Add(t1);
                    continue;
                }
                double t = (wx * vy - wy * vx) / den;
                double s = (wx * uy - wy * ux) / den;
                if (t > 0 && t < 1 && s >= -1e-12 && s <= 1 + 1e-12) ts.Add(t);
            }
            ts.Sort();

            for (int k = 0; k + 1 < ts.Count; k++)
            {
                double t0 = ts[k], t1 = ts[k + 1];
                if ((t1 - t0) * len <= eps) continue;
                double tm = 0.5 * (t0 + t1);
                double mx = ax + tm * ux, my = ay + tm * uy;

                // ¿el tramo está sobre una arista de Q?
                int shared = 0;
                foreach (var qe in qEdges)
                {
                    double cx = qe.X0 + qdx, cy = qe.Y0 + qdy, ex = qe.X1 + qdx, ey = qe.Y1 + qdy;
                    double vx = ex - cx, vy = ey - cy;
                    double vl2 = vx * vx + vy * vy;
                    if (vl2 == 0) continue;
                    double sp = ((mx - cx) * vx + (my - cy) * vy) / vl2;
                    if (sp <= 0 || sp >= 1) continue;
                    double dist = Math.Abs((mx - cx) * vy - (my - cy) * vx) / Math.Sqrt(vl2);
                    if (dist > eps) continue;
                    if (Math.Abs(ux * vy - uy * vx) > 1e-9 * len * Math.Sqrt(vl2)) continue;
                    shared = ux * vx + uy * vy > 0 ? 1 : -1;
                    break;
                }
                bool include = shared != 0
                    ? keepShared && shared > 0
                    : ContainsLocal(qEdges, qdx, qdy, mx, my);
                if (!include) continue;
                double x0 = ax + t0 * ux, y0 = ay + t0 * uy;
                double x1 = ax + t1 * ux, y1 = ay + t1 * uy;
                total += 0.5 * (x0 * y1 - x1 * y0);
            }
        }
        return total;
    }
}
