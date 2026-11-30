using PointPatterns.Geometry;

namespace PointPatterns.Spatial;

/// <summary>
/// Índice de celdas regulares para búsquedas por radio en una configuración que cambia (agregar y quitar
/// puntos), como la de una simulación de Metropolis-Hastings. Cada punto lleva un tipo (0 sin marcas).
/// Al quitar un punto, el último toma su índice (los índices no son estables).
/// </summary>
public sealed class CellIndex
{
    private readonly Envelope _ext;
    private readonly double _cell;
    private readonly int _nx, _ny;
    private readonly List<int>[] _cells;
    private readonly List<Point2D> _pts = new();
    private readonly List<int> _marks = new();
    private readonly List<int> _cellOf = new();
    private readonly List<int> _slot = new();

    /// <param name="extent">Rectángulo donde caen (casi todos) los puntos; los de afuera van a la celda del borde.</param>
    /// <param name="cellSize">Lado de la celda: conviene el mayor radio de búsqueda.</param>
    public CellIndex(Envelope extent, double cellSize)
    {
        _ext = extent;
        double span = Math.Max(extent.Width, extent.Height);
        if (!(cellSize > 0)) cellSize = span > 0 ? span : 1;
        // A lo sumo ~4 millones de celdas, aunque el radio sea muy chico.
        cellSize = Math.Max(cellSize, span / 2048);
        _cell = cellSize;
        _nx = Math.Max(1, (int)Math.Ceiling(extent.Width / cellSize));
        _ny = Math.Max(1, (int)Math.Ceiling(extent.Height / cellSize));
        _cells = new List<int>[_nx * _ny];
    }

    public CellIndex(Envelope extent, double cellSize, IReadOnlyList<Point2D> points, IReadOnlyList<int>? marks = null) : this(extent, cellSize)
    {
        for (int i = 0; i < points.Count; i++) Add(points[i], marks?[i] ?? 0);
    }

    public int Count => _pts.Count;
    public Point2D this[int i] => _pts[i];
    public int Mark(int i) => _marks[i];
    public IReadOnlyList<Point2D> Points => _pts;
    public IReadOnlyList<int> Marks => _marks;

    private int Col(double x) => Math.Clamp((int)Math.Floor((x - _ext.MinX) / _cell), 0, _nx - 1);
    private int Row(double y) => Math.Clamp((int)Math.Floor((y - _ext.MinY) / _cell), 0, _ny - 1);

    public int Add(Point2D p, int mark = 0)
    {
        int c = Row(p.Y) * _nx + Col(p.X);
        var list = _cells[c] ??= new List<int>(4);
        int id = _pts.Count;
        _pts.Add(p);
        _marks.Add(mark);
        _cellOf.Add(c);
        _slot.Add(list.Count);
        list.Add(id);
        return id;
    }

    /// <summary>Quita el punto <paramref name="id"/>; el último punto pasa a tener ese índice.</summary>
    public void RemoveAt(int id)
    {
        Unlink(id);
        int last = _pts.Count - 1;
        if (id != last)
        {
            _pts[id] = _pts[last];
            _marks[id] = _marks[last];
            _cellOf[id] = _cellOf[last];
            _slot[id] = _slot[last];
            _cells[_cellOf[id]][_slot[id]] = id;
        }
        _pts.RemoveAt(last);
        _marks.RemoveAt(last);
        _cellOf.RemoveAt(last);
        _slot.RemoveAt(last);
    }

    private void Unlink(int id)
    {
        var list = _cells[_cellOf[id]];
        int s = _slot[id];
        int lastInCell = list[^1];
        list[s] = lastInCell;
        _slot[lastInCell] = s;
        list.RemoveAt(list.Count - 1);
    }

    /// <summary>
    /// Llama a <paramref name="visit"/>(índice, distancia²) para cada punto a distancia ≤ r de u, salvo los
    /// índices <paramref name="exclude1"/> y <paramref name="exclude2"/> (−1 para no excluir).
    /// </summary>
    public void Within(Point2D u, double r, int exclude1, int exclude2, Action<int, double> visit)
    {
        double r2 = r * r;
        int c0 = Col(u.X - r), c1 = Col(u.X + r), r0 = Row(u.Y - r), r1 = Row(u.Y + r);
        for (int row = r0; row <= r1; row++)
            for (int col = c0; col <= c1; col++)
            {
                var list = _cells[row * _nx + col];
                if (list == null) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int id = list[k];
                    if (id == exclude1 || id == exclude2) continue;
                    double d2 = _pts[id].DistanceSquaredTo(u);
                    if (d2 <= r2) visit(id, d2);
                }
            }
    }

    /// <summary>Número de puntos a distancia ≤ r de u, salvo los excluidos.</summary>
    public int CountWithin(Point2D u, double r, int exclude1 = -1, int exclude2 = -1, int exclude3 = -1)
    {
        double r2 = r * r;
        int n = 0;
        int c0 = Col(u.X - r), c1 = Col(u.X + r), r0 = Row(u.Y - r), r1 = Row(u.Y + r);
        for (int row = r0; row <= r1; row++)
            for (int col = c0; col <= c1; col++)
            {
                var list = _cells[row * _nx + col];
                if (list == null) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int id = list[k];
                    if (id == exclude1 || id == exclude2 || id == exclude3) continue;
                    if (_pts[id].DistanceSquaredTo(u) <= r2) n++;
                }
            }
        return n;
    }
}
