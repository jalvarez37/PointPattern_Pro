using PointPatterns.Geometry;

namespace PointPatterns.Spatial;

/// <summary>
/// Árbol kd en 2D guardado en un arreglo (división por la mediana, ejes alternados).
/// Ofrece vecino más cercano (excluyendo el propio punto) y búsqueda por radio.
/// </summary>
public sealed class KdTree
{
    private readonly Point2D[] _pts;
    private readonly int[] _idx;

    public KdTree(IReadOnlyList<Point2D> points)
    {
        _pts = points.ToArray();
        _idx = Enumerable.Range(0, _pts.Length).ToArray();
        Build(0, _idx.Length, 0);
    }

    public int Count => _pts.Length;

    private void Build(int lo, int hi, int depth)
    {
        if (hi - lo <= 1) return;
        int mid = (lo + hi) >>> 1;
        bool byX = (depth & 1) == 0;
        Select(lo, hi - 1, mid, byX);
        Build(lo, mid, depth + 1);
        Build(mid + 1, hi, depth + 1);
    }

    private double Key(int i, bool byX) => byX ? _pts[_idx[i]].X : _pts[_idx[i]].Y;

    // Quickselect: deja en la posición k el elemento de rango k dentro de _idx[lo..hi],
    // con los menores o iguales a la izquierda y los mayores o iguales a la derecha.
    private void Select(int lo, int hi, int k, bool byX)
    {
        while (hi > lo)
        {
            double pivot = Key((lo + hi) >>> 1, byX);
            int i = lo, j = hi;
            while (i <= j)
            {
                while (Key(i, byX) < pivot) i++;
                while (Key(j, byX) > pivot) j--;
                if (i <= j)
                {
                    (_idx[i], _idx[j]) = (_idx[j], _idx[i]);
                    i++;
                    j--;
                }
            }
            if (k <= j) hi = j;
            else if (k >= i) lo = i;
            else return;
        }
    }

    /// <summary>
    /// Vecino más cercano al punto de índice <paramref name="self"/>, sin contarse a sí mismo.
    /// Los duplicados exactos dan distancia 0.
    /// </summary>
    public (int Index, double Distance) NearestNeighbour(int self)
    {
        int best = -1;
        double bestD2 = double.PositiveInfinity;
        Nearest(0, _idx.Length, 0, _pts[self], self, ref best, ref bestD2);
        return (best, Math.Sqrt(bestD2));
    }

    /// <summary>Punto del patrón más cercano a una ubicación cualquiera.</summary>
    public (int Index, double Distance) Nearest(Point2D q)
    {
        int best = -1;
        double bestD2 = double.PositiveInfinity;
        Nearest(0, _idx.Length, 0, q, -1, ref best, ref bestD2);
        return (best, Math.Sqrt(bestD2));
    }

    private void Nearest(int lo, int hi, int depth, Point2D q, int exclude, ref int best, ref double bestD2)
    {
        if (hi <= lo) return;
        int mid = (lo + hi) >>> 1;
        int id = _idx[mid];
        var p = _pts[id];
        if (id != exclude)
        {
            double d2 = p.DistanceSquaredTo(q);
            if (d2 < bestD2) { bestD2 = d2; best = id; }
        }
        bool byX = (depth & 1) == 0;
        double diff = byX ? q.X - p.X : q.Y - p.Y;
        if (diff < 0)
        {
            Nearest(lo, mid, depth + 1, q, exclude, ref best, ref bestD2);
            if (diff * diff < bestD2) Nearest(mid + 1, hi, depth + 1, q, exclude, ref best, ref bestD2);
        }
        else
        {
            Nearest(mid + 1, hi, depth + 1, q, exclude, ref best, ref bestD2);
            if (diff * diff < bestD2) Nearest(lo, mid, depth + 1, q, exclude, ref best, ref bestD2);
        }
    }

    /// <summary>Llama a <paramref name="visit"/> con (índice, distancia²) para cada punto a distancia ≤ r de q.</summary>
    public void Radius(Point2D q, double r, Action<int, double> visit)
    {
        Radius(0, _idx.Length, 0, q, r * r, visit);
    }

    private void Radius(int lo, int hi, int depth, Point2D q, double r2, Action<int, double> visit)
    {
        if (hi <= lo) return;
        int mid = (lo + hi) >>> 1;
        int id = _idx[mid];
        var p = _pts[id];
        double d2 = p.DistanceSquaredTo(q);
        if (d2 <= r2) visit(id, d2);
        bool byX = (depth & 1) == 0;
        double diff = byX ? q.X - p.X : q.Y - p.Y;
        if (diff <= 0 || diff * diff <= r2) Radius(lo, mid, depth + 1, q, r2, visit);
        if (diff >= 0 || diff * diff <= r2) Radius(mid + 1, hi, depth + 1, q, r2, visit);
    }
}
