using PointPatterns.Geometry;

namespace PointPatterns.Models;

/// <summary>
/// Covariable espacial Z(u): un valor en cada ubicación de la ventana. Devuelve NaN donde no está definida
/// (fuera del ráster o en celdas sin datos); esas ubicaciones se excluyen del ajuste, como hace spatstat.
/// </summary>
public abstract class Covariate
{
    protected Covariate(string name) => Name = Covariates.CleanName(name);

    /// <summary>Nombre que aparece en los coeficientes (sin espacios).</summary>
    public string Name { get; }

    /// <summary>Descripción para el informe (origen y unidad).</summary>
    public virtual string Description => Name;

    public abstract double ValueAt(Point2D u);

    /// <summary>Valores en muchas ubicaciones, en paralelo.</summary>
    public double[] ValuesAt(IReadOnlyList<Point2D> locations)
    {
        var v = new double[locations.Count];
        Parallel.For(0, v.Length, i => v[i] = ValueAt(locations[i]));
        return v;
    }
}

/// <summary>Covariable dada por una función (pruebas y usos programáticos).</summary>
public sealed class FunctionCovariate : Covariate
{
    private readonly Func<Point2D, double> _f;
    private readonly string _description;

    public FunctionCovariate(string name, Func<Point2D, double> f, string? description = null) : base(name)
    {
        _f = f;
        _description = description ?? name;
    }

    public override string Description => _description;
    public override double ValueAt(Point2D u) => _f(u);
}

/// <summary>
/// Covariable ráster (imagen de píxeles): el valor en u es el del píxel cuyo centro está más cerca de u
/// (como ppm() de spatstat). A diferencia de spatstat, un píxel sin datos no se reemplaza por el
/// píxel válido más cercano: la ubicación queda sin valor y se excluye del ajuste.
/// </summary>
public sealed class RasterCovariate : Covariate
{
    /// <param name="extent">Extensión del ráster (bordes exteriores de los píxeles).</param>
    /// <param name="values">Valores por fila desde la fila inferior (y mínima); NaN = sin datos.</param>
    public RasterCovariate(string name, Envelope extent, int columns, int rows, double[] values, string? description = null) : base(name)
    {
        if (columns < 1 || rows < 1) throw new ArgumentException("El ráster no tiene píxeles.");
        if (values.Length != columns * rows) throw new ArgumentException("El número de valores no coincide con las dimensiones del ráster.");
        Extent = extent;
        Columns = columns;
        Rows = rows;
        Values = values;
        CellWidth = extent.Width / columns;
        CellHeight = extent.Height / rows;
        _description = description ?? $"ráster {name}";
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        int valid = 0;
        foreach (double v in values)
        {
            if (double.IsNaN(v)) continue;
            valid++;
            if (v < min) min = v;
            if (v > max) max = v;
        }
        Min = valid > 0 ? min : double.NaN;
        Max = valid > 0 ? max : double.NaN;
    }

    private readonly string _description;
    public override string Description => _description;
    public Envelope Extent { get; }
    public int Columns { get; }
    public int Rows { get; }
    public double[] Values { get; }
    public double CellWidth { get; }
    public double CellHeight { get; }
    public double Min { get; }
    public double Max { get; }

    public override double ValueAt(Point2D u)
    {
        double fx = (u.X - Extent.MinX) / CellWidth - 0.5;
        double fy = (u.Y - Extent.MinY) / CellHeight - 0.5;
        if (!(fx >= -0.5 && fx <= Columns - 0.5 && fy >= -0.5 && fy <= Rows - 0.5)) return double.NaN;
        // En un empate exacto entre dos píxeles se toma el de índice par (contando desde 0), como hace ppm().
        int c = Math.Clamp((int)Math.Round(fx, MidpointRounding.ToEven), 0, Columns - 1);
        int r = Math.Clamp((int)Math.Round(fy, MidpointRounding.ToEven), 0, Rows - 1);
        return Values[r * Columns + c];
    }

    /// <summary>El mismo ráster con la extensión multiplicada por <paramref name="factor"/> (cambio de unidades); los valores no cambian.</summary>
    public RasterCovariate Scaled(double factor) => factor == 1 ? this
        : new RasterCovariate(Name, new Envelope(Extent.MinX * factor, Extent.MinY * factor, Extent.MaxX * factor, Extent.MaxY * factor),
                              Columns, Rows, Values, _description);

    /// <summary>Área de un píxel.</summary>
    public double PixelArea => CellWidth * CellHeight;

    /// <summary>Centro del píxel (columna, fila desde abajo).</summary>
    public Point2D PixelCenter(int column, int row) =>
        new(Extent.MinX + (column + 0.5) * CellWidth, Extent.MinY + (row + 0.5) * CellHeight);

    /// <summary>Píxel cuyo centro está más cerca de u (con la regla de empates de <see cref="ValueAt"/>), o −1 fuera del ráster.</summary>
    public int PixelIndex(Point2D u)
    {
        double fx = (u.X - Extent.MinX) / CellWidth - 0.5;
        double fy = (u.Y - Extent.MinY) / CellHeight - 0.5;
        if (!(fx >= -0.5 && fx <= Columns - 0.5 && fy >= -0.5 && fy <= Rows - 0.5)) return -1;
        int c = Math.Clamp((int)Math.Round(fx, MidpointRounding.ToEven), 0, Columns - 1);
        int r = Math.Clamp((int)Math.Round(fy, MidpointRounding.ToEven), 0, Rows - 1);
        return r * Columns + c;
    }

    /// <summary>
    /// Píxel válido (según <paramref name="valid"/>) más cercano a u: primero entre los píxeles a ±2 filas y columnas
    /// del que contiene a u (como nearest.valid.pixel de spatstat), si no, en anillos cada vez mayores. −1 si no hay.
    /// </summary>
    public int NearestValidPixel(Point2D u, Func<int, bool> valid)
    {
        double fx = (u.X - Extent.MinX) / CellWidth - 0.5;
        double fy = (u.Y - Extent.MinY) / CellHeight - 0.5;
        int c0 = Math.Clamp((int)Math.Round(fx, MidpointRounding.ToEven), 0, Columns - 1);
        int r0 = Math.Clamp((int)Math.Round(fy, MidpointRounding.ToEven), 0, Rows - 1);
        int maxRing = Math.Max(Columns, Rows);
        int best = -1;
        double bestD = double.PositiveInfinity;
        for (int ring = 0; ring <= maxRing; ring++)
        {
            for (int r = r0 - ring; r <= r0 + ring; r++)
            {
                if (r < 0 || r >= Rows) continue;
                bool edge = r == r0 - ring || r == r0 + ring;
                for (int c = c0 - ring; c <= c0 + ring; c += edge ? 1 : Math.Max(1, 2 * ring))
                {
                    if (c < 0 || c >= Columns) continue;
                    int k = r * Columns + c;
                    if (!valid(k)) continue;
                    double d = PixelCenter(c, r).DistanceSquaredTo(u);
                    if (d < bestD) { bestD = d; best = k; }
                }
            }
            // Se completa el anillo 2 (la búsqueda local de spatstat) antes de aceptar; después, el primer anillo con un válido.
            if (best >= 0 && ring >= 2) break;
        }
        return best;
    }

    /// <summary>
    /// Valor interpolado en u entre los centros de los píxeles, como interp.im de spatstat (interpolación lineal en
    /// los dos triángulos de cada celda de centros). Los vecinos sin datos se reemplazan por el valor del píxel que
    /// contiene a u. Si ese píxel no tiene datos (o u está fuera del ráster), se usa el píxel válido más cercano
    /// (safelookup). NaN si el ráster no tiene ningún valor.
    /// </summary>
    public double InterpolateAt(Point2D u)
    {
        int own = PixelIndex(u);
        if (own < 0 || double.IsNaN(Values[own]))
        {
            int k = NearestValidPixel(u, i => !double.IsNaN(Values[i]));
            return k < 0 ? double.NaN : Values[k];
        }
        double fallback = Values[own];
        double xx = (u.X - (Extent.MinX + CellWidth / 2)) / CellWidth;
        double yy = (u.Y - (Extent.MinY + CellHeight / 2)) / CellHeight;
        double xl = Math.Floor(xx), yl = Math.Floor(yy);
        int c = (int)xl, r = (int)yl;
        double dx = xx - xl, dy = yy - yl;
        double V(int cc, int rr)
        {
            if (cc < 0 || cc >= Columns || rr < 0 || rr >= Rows) return fallback;
            double v = Values[rr * Columns + cc];
            return double.IsNaN(v) ? fallback : v;
        }
        return dx + dy <= 1
            ? (1 - dx - dy) * V(c, r) + dx * V(c + 1, r) + dy * V(c, r + 1)
            : (dx + dy - 1) * V(c + 1, r + 1) + (1 - dx) * V(c, r + 1) + (1 - dy) * V(c + 1, r);
    }

    /// <summary>Píxeles con datos cuyo centro está dentro de la ventana (la máscara de spatstat Z[W]).</summary>
    public bool[] MaskInside(Window window)
    {
        var mask = new bool[Values.Length];
        Parallel.For(0, Rows, r =>
        {
            for (int c = 0; c < Columns; c++)
            {
                int k = r * Columns + c;
                mask[k] = !double.IsNaN(Values[k]) && window.Contains(PixelCenter(c, r));
            }
        });
        return mask;
    }
}

/// <summary>
/// Distancia a un conjunto de entidades (puntos, líneas o bordes de polígonos), como distfun de spatstat.
/// Con <c>zeroInsidePolygons</c>, la distancia vale 0 dentro de los polígonos.
/// </summary>
public sealed class DistanceCovariate : Covariate
{
    private readonly (Point2D A, Point2D B)[] _segments;
    private readonly Point2D[] _points;
    private readonly Window? _polygons;
    private readonly SegmentIndex _index;
    private readonly string _description;

    public DistanceCovariate(string name, IEnumerable<(Point2D A, Point2D B)> segments, IEnumerable<Point2D>? points = null,
                             Window? polygonsForInside = null, string? description = null) : base(name)
    {
        _segments = segments.ToArray();
        _points = points?.ToArray() ?? Array.Empty<Point2D>();
        if (_segments.Length == 0 && _points.Length == 0) throw new ArgumentException("La capa de distancia no tiene entidades.");
        _polygons = polygonsForInside;
        _index = new SegmentIndex(_segments, _points);
        _description = description ?? $"distancia a {name}";
    }

    public override string Description => _description;
    public int SegmentCount => _segments.Length;
    public int PointCount => _points.Length;

    public override double ValueAt(Point2D u)
    {
        if (_polygons != null && _polygons.Contains(u)) return 0;
        return _index.Nearest(u);
    }

    /// <summary>Distancia de un punto a un segmento.</summary>
    internal static double SegmentDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 > 0 ? ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2 : 0;
        t = Math.Clamp(t, 0, 1);
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>
    /// Índice de cubetas regulares sobre los segmentos y puntos: la búsqueda recorre anillos de celdas
    /// alrededor de u hasta que la distancia del anillo supera la mejor distancia encontrada.
    /// </summary>
    private sealed class SegmentIndex
    {
        private readonly (Point2D A, Point2D B)[] _segs;
        private readonly Point2D[] _pts;
        private readonly List<int>[] _cells;
        private readonly double _minX, _minY, _size;
        private readonly int _nx, _ny;

        public SegmentIndex((Point2D A, Point2D B)[] segs, Point2D[] pts)
        {
            _segs = segs;
            _pts = pts;
            var all = segs.SelectMany(s => new[] { s.A, s.B }).Concat(pts).ToList();
            var e = Envelope.Of(all);
            double w = Math.Max(e.Width, 1e-9), h = Math.Max(e.Height, 1e-9);
            int items = segs.Length + pts.Length;
            int target = Math.Clamp((int)Math.Sqrt(items) * 2, 1, 512);
            _size = Math.Max(w, h) / target;
            _nx = Math.Max(1, (int)Math.Ceiling(w / _size));
            _ny = Math.Max(1, (int)Math.Ceiling(h / _size));
            _minX = e.MinX;
            _minY = e.MinY;
            _cells = new List<int>[_nx * _ny];
            for (int s = 0; s < segs.Length; s++)
            {
                var (a, b) = segs[s];
                int c0 = Cx(Math.Min(a.X, b.X)), c1 = Cx(Math.Max(a.X, b.X));
                int r0 = Cy(Math.Min(a.Y, b.Y)), r1 = Cy(Math.Max(a.Y, b.Y));
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                        (_cells[r * _nx + c] ??= new List<int>()).Add(s);
            }
            for (int k = 0; k < pts.Length; k++)
                (_cells[Cy(pts[k].Y) * _nx + Cx(pts[k].X)] ??= new List<int>()).Add(segs.Length + k);
        }

        private int Cx(double x) => Math.Clamp((int)Math.Floor((x - _minX) / _size), 0, _nx - 1);
        private int Cy(double y) => Math.Clamp((int)Math.Floor((y - _minY) / _size), 0, _ny - 1);

        public double Nearest(Point2D u)
        {
            // celda de u (aunque esté fuera de la extensión) y distancia a la extensión
            double fx = (u.X - _minX) / _size, fy = (u.Y - _minY) / _size;
            int cx = (int)Math.Floor(fx), cy = (int)Math.Floor(fy);
            double best = double.PositiveInfinity;
            int maxRing = Math.Max(_nx, _ny) + Math.Max(Math.Abs(cx), Math.Abs(cy)) + 2;
            for (int ring = 0; ring <= maxRing; ring++)
            {
                // distancia mínima posible a celdas de este anillo
                double ringDist = (ring - 1) * _size;
                if (ringDist > best) break;
                for (int r = cy - ring; r <= cy + ring; r++)
                {
                    if (r < 0 || r >= _ny) continue;
                    bool edgeRow = r == cy - ring || r == cy + ring;
                    for (int c = cx - ring; c <= cx + ring; c += edgeRow ? 1 : Math.Max(1, 2 * ring))
                    {
                        if (c < 0 || c >= _nx) continue;
                        var list = _cells[r * _nx + c];
                        if (list == null) continue;
                        foreach (int k in list)
                        {
                            double d = k < _segs.Length ? SegmentDistance(u, _segs[k].A, _segs[k].B) : u.DistanceTo(_pts[k - _segs.Length]);
                            if (d < best) best = d;
                        }
                    }
                }
            }
            return best;
        }
    }
}

/// <summary>Coordenada x o y como covariable (para la tendencia espacial).</summary>
public sealed class CoordinateCovariate : Covariate
{
    public CoordinateCovariate(bool isX) : base(isX ? "x" : "y") => IsX = isX;
    public bool IsX { get; }
    public override string Description => IsX ? "coordenada x" : "coordenada y";
    public override double ValueAt(Point2D u) => IsX ? u.X : u.Y;
}

public static class Covariates
{
    /// <summary>Nombre apto para coeficientes: letras, dígitos y guiones bajos.</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Z";
        var chars = name.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' ? ch : '_').ToArray();
        return new string(chars);
    }
}
