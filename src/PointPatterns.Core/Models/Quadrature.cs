using PointPatterns.Geometry;
using PointPatterns.Marked;

namespace PointPatterns.Models;

/// <summary>
/// Esquema de cuadratura de Berman y Turner (1992): los puntos de datos más puntos ficticios, cada uno con
/// un peso w_j tal que Σ w_j f(u_j) aproxima ∫_W f(u) du. Con él, la log-verosimilitud de Poisson
/// Σ log λ(x_i) − ∫ λ se convierte en la de un GLM de Poisson ponderado (Baddeley y Turner 2000).
/// </summary>
public sealed class Quadrature
{
    internal Quadrature(Point2D[] points, double[] weights, bool[] isData, int[] marks, int[] dataIndex, int dummyGrid, int tileGrid, int typeCount)
    {
        Points = points;
        Weights = weights;
        IsData = isData;
        Marks = marks;
        DataIndex = dataIndex;
        DummyGrid = dummyGrid;
        TileGrid = tileGrid;
        TypeCount = typeCount;
    }

    /// <summary>Ubicaciones u_j (primero los datos, después los ficticios).</summary>
    public Point2D[] Points { get; }
    public double[] Weights { get; }
    public bool[] IsData { get; }
    /// <summary>Tipo de cada punto de cuadratura (0 si el patrón no es multitipo).</summary>
    public int[] Marks { get; }
    /// <summary>Para los puntos de datos, su índice en el patrón; −1 para los ficticios.</summary>
    public int[] DataIndex { get; }
    /// <summary>Lado de la grilla de puntos ficticios (nd × nd).</summary>
    public int DummyGrid { get; }
    /// <summary>Lado de la grilla de teselas que reparte los pesos (ntile × ntile).</summary>
    public int TileGrid { get; }
    public int TypeCount { get; }
    public int Count => Points.Length;
    /// <summary>Ubicaciones de los puntos de datos (sin los ficticios).</summary>
    public Point2D[] DataPoints() => Points.Where((_, j) => IsData[j]).ToArray();
    public int DataCount => IsData.Count(d => d);

    /// <summary>
    /// Lado por defecto de la grilla de puntos ficticios (default.n.tiling de spatstat): el mayor entre 32 y
    /// 10·⌈2√n/10⌉, así que hay unos 4 ficticios por cada punto de datos.
    /// </summary>
    public static int DefaultGrid(int n) => Math.Max(32, 10 * (int)Math.Ceiling(2 * Math.Sqrt(n) / 10.0));

    /// <summary>
    /// Esquema por defecto para un patrón sin marcas: ficticios en los centros de una grilla nd × nd sobre el
    /// rectángulo envolvente (los que caen en W), más las esquinas del rectángulo que están en W, y pesos por
    /// conteo: cada tesela de la grilla reparte su área dentro de W, |T ∩ W|, en partes iguales entre los
    /// puntos (datos y ficticios) que contiene.
    /// </summary>
    public static Quadrature Build(PointPattern x, int? dummyGrid = null) =>
        Build(x.Points, null, 1, x.Window, dummyGrid ?? DefaultGrid(x.Count));

    /// <summary>
    /// Esquema para un patrón multitipo, como el de spatstat: para cada tipo k, los ficticios son los de la
    /// grilla más los puntos de datos de los otros tipos (marcados con k), y los pesos se reparten por tipo.
    /// Así Σ_j w_j = |W| para cada tipo.
    /// </summary>
    public static Quadrature Build(MarkedPattern x, int? dummyGrid = null) =>
        Build(x.Points, x.Marks, x.TypeCount, x.Window, dummyGrid ?? DefaultGrid(x.Count));

    private static Quadrature Build(IReadOnlyList<Point2D> data, int[]? dataMarks, int types, Window w, int nd)
    {
        if (nd < 2) throw new ArgumentException("La grilla de cuadratura necesita al menos 2 × 2 puntos.");
        var b = w.Bounds;
        double dx = b.Width / nd, dy = b.Height / nd;
        var grid = new List<Point2D>(nd * nd + 4);
        for (int j = 0; j < nd; j++)
            for (int i = 0; i < nd; i++)
            {
                var p = new Point2D(b.MinX + (i + 0.5) * dx, b.MinY + (j + 0.5) * dy);
                if (w.IsRectangle || w.Contains(p)) grid.Add(p);
            }
        foreach (var c in new[] { new Point2D(b.MinX, b.MinY), new Point2D(b.MaxX, b.MinY), new Point2D(b.MaxX, b.MaxY), new Point2D(b.MinX, b.MaxY) })
            if (w.IsRectangle || w.Contains(c)) grid.Add(c);
        if (!w.IsRectangle) AddPointsInUncoveredTiles(grid, w, nd);

        var pts = new List<Point2D>();
        var isData = new List<bool>();
        var marks = new List<int>();
        var dataIndex = new List<int>();
        for (int i = 0; i < data.Count; i++)
        {
            pts.Add(data[i]);
            isData.Add(true);
            marks.Add(dataMarks?[i] ?? 0);
            dataIndex.Add(i);
        }
        for (int k = 0; k < types; k++)
        {
            foreach (var g in grid)
            {
                pts.Add(g);
                isData.Add(false);
                marks.Add(k);
                dataIndex.Add(-1);
            }
            if (dataMarks == null) continue;
            for (int i = 0; i < data.Count; i++)
            {
                if (dataMarks[i] == k) continue;
                pts.Add(data[i]);
                isData.Add(false);
                marks.Add(k);
                dataIndex.Add(-1);
            }
        }

        var weights = CountingWeights(pts, marks, types, w, nd);
        return new Quadrature(pts.ToArray(), weights, isData.ToArray(), marks.ToArray(), dataIndex.ToArray(), nd, nd, types);
    }

    /// <summary>
    /// En una ventana poligonal, una tesela del borde puede tocar W sin que su centro caiga dentro: su área
    /// quedaría sin repartir. Se agrega un ficticio en un punto de T ∩ W (el primero de una subgrilla 8 × 8).
    /// </summary>
    private static void AddPointsInUncoveredTiles(List<Point2D> grid, Window w, int nt)
    {
        var b = w.Bounds;
        double dx = b.Width / nt, dy = b.Height / nt;
        var covered = new bool[nt * nt];
        foreach (var p in grid)
        {
            int c = TileIndex(p.X, b.MinX, b.Width, nt);
            int r = TileIndex(p.Y, b.MinY, b.Height, nt);
            covered[r * nt + c] = true;
        }
        var extra = new Point2D?[nt * nt];
        Parallel.For(0, nt * nt, t =>
        {
            if (covered[t]) return;
            int r = t / nt, c = t % nt;
            var rect = new Envelope(b.MinX + c * dx, b.MinY + r * dy, b.MinX + (c + 1) * dx, b.MinY + (r + 1) * dy);
            if (w.IntersectionArea(rect) <= 0) return;
            for (int a = 0; a < 8 && extra[t] == null; a++)
                for (int k = 0; k < 8; k++)
                {
                    var p = new Point2D(rect.MinX + (k + 0.5) * dx / 8, rect.MinY + (a + 0.5) * dy / 8);
                    if (w.Contains(p)) { extra[t] = p; break; }
                }
        });
        foreach (var p in extra) if (p is Point2D q) grid.Add(q);
    }

    /// <summary>Pesos por conteo: |T ∩ W| / (puntos del mismo tipo en la tesela T).</summary>
    private static double[] CountingWeights(IReadOnlyList<Point2D> pts, IReadOnlyList<int> marks, int types, Window w, int nt)
    {
        var b = w.Bounds;
        double dx = b.Width / nt, dy = b.Height / nt;
        var tile = new int[pts.Count];
        var counts = new int[types, nt * nt];
        for (int j = 0; j < pts.Count; j++)
        {
            int c = TileIndex(pts[j].X, b.MinX, b.Width, nt);
            int r = TileIndex(pts[j].Y, b.MinY, b.Height, nt);
            tile[j] = r * nt + c;
            counts[marks[j], tile[j]]++;
        }
        var area = new double[nt * nt];
        Parallel.For(0, nt * nt, t =>
        {
            int r = t / nt, c = t % nt;
            var rect = new Envelope(b.MinX + c * dx, b.MinY + r * dy, b.MinX + (c + 1) * dx, b.MinY + (r + 1) * dy);
            area[t] = w.IsRectangle ? dx * dy : w.IntersectionArea(rect);
        });
        var weights = new double[pts.Count];
        for (int j = 0; j < pts.Count; j++) weights[j] = area[tile[j]] / counts[marks[j], tile[j]];
        return weights;
    }

    /// <summary>
    /// Tesela (desde 0) de una coordenada en una grilla de n intervalos cerrados por la derecha, ⌈n·(v − min)/ancho⌉,
    /// como grid1index de spatstat: un punto justo sobre un corte queda en la tesela de la izquierda (o de abajo).
    /// </summary>
    internal static int TileIndex(double v, double min, double width, int n) =>
        Math.Clamp((int)Math.Ceiling(n * (v - min) / width), 1, n) - 1;

    /// <summary>Esquema dado explícitamente (por ejemplo, el mismo que usó spatstat en una prueba).</summary>
    public static Quadrature FromArrays(IReadOnlyList<Point2D> points, IReadOnlyList<double> weights, IReadOnlyList<bool> isData,
                                        IReadOnlyList<int>? marks = null, int typeCount = 1)
    {
        int n = points.Count;
        if (weights.Count != n || isData.Count != n) throw new ArgumentException("Hace falta un peso y un indicador por punto.");
        var dataIndex = new int[n];
        int next = 0;
        for (int j = 0; j < n; j++) dataIndex[j] = isData[j] ? next++ : -1;
        return new Quadrature(points.ToArray(), weights.ToArray(), isData.ToArray(), marks?.ToArray() ?? new int[n], dataIndex, 0, 0, typeCount);
    }
}
