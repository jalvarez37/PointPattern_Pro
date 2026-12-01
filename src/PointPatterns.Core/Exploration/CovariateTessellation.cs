using System.Globalization;
using PointPatterns.Geometry;
using PointPatterns.Models;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Una tesela: su etiqueta, el conteo, el área dentro de la ventana y el conteo esperado bajo CSR.</summary>
public sealed record TessellationTile(string Label, int Count, double Area, double Expected)
{
    /// <summary>Intensidad observada n_k / |A_k| (intensity(quadratcount(X, tess = E)) de spatstat).</summary>
    public double Intensity => Area > 0 ? Count / Area : double.NaN;
    public double PearsonResidual => (Count - Expected) / Math.Sqrt(Expected);
}

/// <summary>Conteos por tesela y test χ² de CSR (quadrat.test(X, tess = E) de spatstat).</summary>
public sealed record TessellationTestResult(
    IReadOnlyList<TessellationTile> Tiles,
    double ChiSquared,
    int DegreesOfFreedom,
    double PValue,
    Alternative Alternative,
    int Count,
    int PointsOutside,
    string Source)
{
    public double TotalArea => Tiles.Sum(t => t.Area);
    public double MeanIntensity => Count / TotalArea;
    public bool HasSmallExpectedCounts => Tiles.Any(t => t.Expected < 5);

    public string Interpretation(double alpha = 0.05)
    {
        if (PValue >= alpha) return "No se rechaza CSR: la intensidad no cambia de una tesela a otra más de lo que cambiaría por azar";
        return "Se rechaza CSR: la intensidad cambia entre teselas (la covariable se asocia con la densidad de puntos)";
    }
}

/// <summary>
/// Clasificación de los píxeles de un ráster en clases por intervalos (cut(Z, breaks) de spatstat): solo cuentan los
/// píxeles con datos cuyo centro está dentro de la ventana. Cada clase es una tesela formada por sus píxeles.
/// </summary>
public sealed class PixelClassification
{
    internal PixelClassification(RasterCovariate raster, int[] classOf, double[] breaks, bool includeLowest, string[] labels, int[] pixelCounts)
    {
        Raster = raster;
        ClassOf = classOf;
        Breaks = breaks;
        IncludeLowest = includeLowest;
        Labels = labels;
        PixelCounts = pixelCounts;
    }

    public RasterCovariate Raster { get; }
    /// <summary>Clase de cada píxel (por filas desde abajo); −1 = fuera de W, sin datos o fuera de los intervalos.</summary>
    public int[] ClassOf { get; }
    /// <summary>Cortes, incluidos los extremos (pueden ser ±∞).</summary>
    public double[] Breaks { get; }
    public bool IncludeLowest { get; }
    public string[] Labels { get; }
    public int[] PixelCounts { get; }
    public int ClassCount => Labels.Length;
    public double ClassArea(int k) => PixelCounts[k] * Raster.PixelArea;

    /// <summary>
    /// Clase de un punto: la del píxel que lo contiene; si ese píxel no tiene clase, la del píxel con clase más
    /// cercano (como tileindex de spatstat con una teselación de imagen).
    /// </summary>
    public int ClassAt(Point2D u)
    {
        int k = Raster.PixelIndex(u);
        if (k >= 0 && ClassOf[k] >= 0) return ClassOf[k];
        int near = Raster.NearestValidPixel(u, i => ClassOf[i] >= 0);
        return near < 0 ? -1 : ClassOf[near];
    }

    /// <summary>
    /// Contorno de la región de una clase: anillos cerrados formados por los bordes de sus píxeles, con el interior a
    /// la derecha (exteriores en sentido horario y huecos antihorarios, como espera ArcGIS). Los vértices colineales se
    /// eliminan.
    /// </summary>
    public List<List<Point2D>> Rings(int cls)
    {
        int nc = Raster.Columns, nr = Raster.Rows;
        bool In(int c, int r) => c >= 0 && c < nc && r >= 0 && r < nr && ClassOf[r * nc + c] == cls;
        // Aristas dirigidas entre vértices de la grilla (i, j), i = columna de esquina, j = fila de esquina.
        var outgoing = new Dictionary<long, List<(long To, int Dir)>>();
        long Key(int i, int j) => (long)j * (nc + 1) + i;
        void Add(int i0, int j0, int i1, int j1, int dir)
        {
            long a = Key(i0, j0);
            if (!outgoing.TryGetValue(a, out var list)) outgoing[a] = list = new List<(long, int)>(1);
            list.Add((Key(i1, j1), dir));
        }
        // Direcciones en sentido horario: 0 arriba, 1 derecha, 2 abajo, 3 izquierda.
        for (int r = 0; r < nr; r++)
            for (int c = 0; c < nc; c++)
            {
                if (!In(c, r)) continue;
                if (!In(c - 1, r)) Add(c, r, c, r + 1, 0);         // lado izquierdo, hacia arriba
                if (!In(c, r + 1)) Add(c, r + 1, c + 1, r + 1, 1); // lado superior, hacia la derecha
                if (!In(c + 1, r)) Add(c + 1, r + 1, c + 1, r, 2); // lado derecho, hacia abajo
                if (!In(c, r - 1)) Add(c + 1, r, c, r, 3);         // lado inferior, hacia la izquierda
            }

        var rings = new List<List<Point2D>>();
        Point2D P(long key) => new(Raster.Extent.MinX + (key % (nc + 1)) * Raster.CellWidth,
                                   Raster.Extent.MinY + (key / (nc + 1)) * Raster.CellHeight);
        while (outgoing.Count > 0)
        {
            var startKey = outgoing.Keys.First();
            var (next0, dir0) = Take(outgoing, startKey, -1);
            var keys = new List<long> { startKey };
            var dirs = new List<int> { dir0 };
            long cur = next0;
            int dir = dir0;
            while (cur != startKey)
            {
                var (nk, nd) = Take(outgoing, cur, dir);
                keys.Add(cur);
                dirs.Add(nd);
                cur = nk;
                dir = nd;
            }
            // Se quitan los vértices donde no cambia la dirección.
            var ring = new List<Point2D>();
            int m = keys.Count;
            for (int t = 0; t < m; t++)
            {
                int prevDir = dirs[(t - 1 + m) % m];
                if (dirs[t] != prevDir) ring.Add(P(keys[t]));
            }
            if (ring.Count >= 3) rings.Add(ring);
        }
        return rings;
    }

    /// <summary>
    /// Saca una arista que sale de <paramref name="from"/>. Si hay dos (píxeles que se tocan en diagonal), se prefiere
    /// girar a la derecha respecto a la dirección de llegada, así cada anillo rodea un solo componente.
    /// </summary>
    private static (long To, int Dir) Take(Dictionary<long, List<(long To, int Dir)>> outgoing, long from, int incoming)
    {
        var list = outgoing[from];
        int pick = 0;
        if (list.Count > 1 && incoming >= 0)
        {
            int[] pref = { (incoming + 1) % 4, incoming, (incoming + 3) % 4 };
            foreach (int want in pref)
            {
                int idx = list.FindIndex(e => e.Dir == want);
                if (idx >= 0) { pick = idx; break; }
            }
        }
        var e = list[pick];
        list.RemoveAt(pick);
        if (list.Count == 0) outgoing.Remove(from);
        return e;
    }
}

/// <summary>
/// Cuadrantes cuyas celdas son teselas definidas por una covariable: las clases de un ráster (cortes manuales o
/// cuantiles) o los polígonos de una capa agrupados por un campo. Para cada tesela se cuentan los puntos, el área
/// dentro de la ventana y la intensidad, y se aplica el test χ² de CSR con conteos esperados proporcionales al área.
/// Es la forma de mirar, sin modelo, si la densidad de puntos sube o baja con la covariable (taller de Gimond).
/// </summary>
public static class CovariateTessellation
{
    /// <summary>Cuantiles (tipo 7 de R) de los valores de los píxeles con datos dentro de la ventana.</summary>
    public static double[] QuantileBreaks(RasterCovariate z, Window window, int classes)
    {
        if (classes < 2) throw new ArgumentException("Use al menos 2 clases.");
        var mask = z.MaskInside(window);
        var v = z.Values.Where((_, k) => mask[k]).ToArray();
        if (v.Length == 0) throw new InvalidOperationException("El ráster no tiene píxeles con datos dentro de la ventana.");
        Array.Sort(v);
        var br = new double[classes + 1];
        for (int i = 0; i <= classes; i++) br[i] = BinnedDensity.Quantile7(v, (double)i / classes);
        return br;
    }

    /// <summary>
    /// Clasifica los píxeles por intervalos cerrados a la derecha (a, b], como cut() de R. Con
    /// <paramref name="includeLowest"/> el primer intervalo incluye su extremo inferior. Los cortes se ordenan; si
    /// <paramref name="addInfinities"/>, se agregan −∞ y +∞ en los extremos (cortes manuales).
    /// </summary>
    public static PixelClassification Classify(RasterCovariate z, Window window, IEnumerable<double> cuts, bool includeLowest, bool addInfinities)
    {
        var br = cuts.Where(c => !double.IsNaN(c)).Distinct().OrderBy(c => c).ToList();
        if (addInfinities)
        {
            if (!double.IsNegativeInfinity(br.FirstOrDefault(double.NaN))) br.Insert(0, double.NegativeInfinity);
            if (!double.IsPositiveInfinity(br.LastOrDefault(double.NaN))) br.Add(double.PositiveInfinity);
        }
        if (br.Count < 2) throw new ArgumentException("Hacen falta al menos dos cortes distintos.");
        var breaks = br.ToArray();
        int classes = breaks.Length - 1;
        var mask = z.MaskInside(window);
        var classOf = new int[z.Values.Length];
        var counts = new int[classes];
        for (int k = 0; k < classOf.Length; k++)
        {
            classOf[k] = -1;
            if (!mask[k]) continue;
            int c = Bin(breaks, z.Values[k], includeLowest);
            classOf[k] = c;
            if (c >= 0) counts[c]++;
        }
        var labels = Enumerable.Range(0, classes).Select(i => Label(breaks, i, includeLowest)).ToArray();
        return new PixelClassification(z, classOf, breaks, includeLowest, labels, counts);
    }

    /// <summary>Intervalo (b_i, b_{i+1}] que contiene v; −1 si ninguno.</summary>
    private static int Bin(double[] b, double v, bool includeLowest)
    {
        int lo = 0, hi = b.Length - 1;
        if (v < b[0] || v > b[hi]) return -1;
        if (v == b[0]) return includeLowest ? 0 : -1;
        // menor i con v ≤ b[i+1]
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >>> 1;
            if (v <= b[mid]) hi = mid; else lo = mid;
        }
        return lo;
    }

    private static string Fmt(double v) => double.IsNegativeInfinity(v) ? "−∞" : double.IsPositiveInfinity(v) ? "∞"
        : v.ToString("G4", CultureInfo.CurrentCulture);

    private static string Label(double[] b, int i, bool includeLowest)
    {
        double a = b[i], c = b[i + 1];
        bool closedLow = includeLowest && i == 0;
        if (double.IsNegativeInfinity(a)) return $"z ≤ {Fmt(c)}";
        if (double.IsPositiveInfinity(c)) return closedLow ? $"z ≥ {Fmt(a)}" : $"z > {Fmt(a)}";
        return closedLow ? $"{Fmt(a)} ≤ z ≤ {Fmt(c)}" : $"{Fmt(a)} < z ≤ {Fmt(c)}";
    }

    /// <summary>Conteos, áreas (píxeles × área de píxel) y test χ² por clase de píxeles.</summary>
    public static TessellationTestResult FromRaster(PointPattern x, PixelClassification classes, Alternative alternative = Alternative.TwoSided)
    {
        var counts = new int[classes.ClassCount];
        int outside = 0;
        foreach (var p in x.Points)
        {
            int c = classes.ClassAt(p);
            if (c >= 0) counts[c]++;
            else outside++;
        }
        var areas = Enumerable.Range(0, classes.ClassCount).Select(classes.ClassArea).ToArray();
        return Finish(classes.Labels, counts, areas, x.Count - outside, outside, alternative, "clases de un ráster");
    }

    /// <summary>
    /// Conteos y test χ² con teselas poligonales ya recortadas a la ventana (las que comparten etiqueta se suman).
    /// Cada punto cuenta en la primera tesela que lo contiene, como tileindex de spatstat.
    /// </summary>
    public static TessellationTestResult FromTiles(PointPattern x, IReadOnlyList<(string Label, Window Tile)> tiles, Alternative alternative = Alternative.TwoSided)
    {
        if (tiles.Count == 0) throw new ArgumentException("No hay teselas dentro de la ventana.");
        var labels = tiles.Select(t => t.Label).Distinct().ToArray();
        var index = labels.Select((l, i) => (l, i)).ToDictionary(p => p.l, p => p.i);
        var counts = new int[labels.Length];
        var areas = new double[labels.Length];
        foreach (var (label, tile) in tiles) areas[index[label]] += tile.Area;
        int outside = 0;
        foreach (var p in x.Points)
        {
            int hit = -1;
            foreach (var (label, tile) in tiles)
                if (tile.Contains(p)) { hit = index[label]; break; }
            if (hit >= 0) counts[hit]++;
            else outside++;
        }
        return Finish(labels, counts, areas, x.Count - outside, outside, alternative, "polígonos de una capa");
    }

    private static TessellationTestResult Finish(string[] labels, int[] counts, double[] areas, int n, int outside, Alternative alternative, string source)
    {
        var keep = Enumerable.Range(0, labels.Length).Where(k => areas[k] > 0).ToArray();
        if (keep.Length < 2) throw new InvalidOperationException("Menos de 2 teselas tienen área dentro de la ventana: cambie los cortes o las clases.");
        double total = keep.Sum(k => areas[k]);
        int counted = keep.Sum(k => counts[k]);
        var tiles = keep.Select(k => new TessellationTile(labels[k], counts[k], areas[k], counted * areas[k] / total)).ToList();
        double x2 = tiles.Sum(t => (t.Count - t.Expected) * (t.Count - t.Expected) / t.Expected);
        int df = tiles.Count - 1;
        double upper = SpecialFunctions.ChiSquaredUpper(x2, df);
        double lower = SpecialFunctions.ChiSquaredCdf(x2, df);
        double p = alternative switch
        {
            Alternative.Clustered => upper,
            Alternative.Regular => lower,
            _ => Math.Min(1, 2 * Math.Min(upper, lower)),
        };
        return new TessellationTestResult(tiles, x2, df, p, alternative, counted, outside + (n - counted), source);
    }
}
