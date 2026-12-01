
using PointPatterns.Geometry;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

public enum KernelType
{
    /// <summary>Gaussiano isotrópico; σ es su desviación estándar.</summary>
    Gaussian,
    /// <summary>
    /// Cuártico (biweight) isotrópico, k(r) = 3/(πh²)·(1 − r²/h²)² para r &lt; h. Como en spatstat,
    /// σ es la desviación estándar del kernel, así que el radio de soporte es h = σ·√8.
    /// Es el kernel que usa la herramienta Kernel Density de ArcGIS (con radio h).
    /// </summary>
    Quartic,
    /// <summary>Epanechnikov isotrópico, k(r) = 2/(πh²)·(1 − r²/h²) para r &lt; h, con h = σ·√6 (como spatstat).</summary>
    Epanechnikov,
    /// <summary>Lineal o triangular (cono), k(r) = 3/(πh²)·(1 − r/h) para r &lt; h, con h = σ·√(20/3).</summary>
    Linear,
    /// <summary>Coseno, k(r) ∝ cos(πr/2h) para r &lt; h, con h ≈ 2,499·σ.</summary>
    Cosine,
    /// <summary>Exponencial (Laplace isotrópico), k(r) = e^(−r/b)/(2πb²), con b = σ/√3; soporte no acotado.</summary>
    Exponential,
    /// <summary>
    /// Disco (uniforme en un círculo), k(r) = 1/(πR²) para r &lt; R. Como en spatstat (kernel = "disc"), σ es la
    /// desviación estándar de cada coordenada, así que el radio es R = 2σ.
    /// </summary>
    Disc,
}

/// <summary>
/// Perfiles radiales de los kernels. Todos integran 1 en el plano y se escalan para que σ sea la
/// desviación estándar de cada coordenada (E[r²] = 2σ²), la parametrización de spatstat; así el mismo σ
/// (y los mismos selectores de ancho de banda) sirve para cualquier kernel.
/// </summary>
public static class KernelProfile
{
    // Coseno: I1 = ∫₀¹ t·cos(πt/2) dt, I3 = ∫₀¹ t³·cos(πt/2) dt.
    private static readonly double CosI1 = 2 / Math.PI - 4 / (Math.PI * Math.PI);
    private static readonly double CosI3 = 2 / Math.PI - 48 / Math.Pow(Math.PI, 3) + 96 / Math.Pow(Math.PI, 4);

    /// <summary>
    /// Escala del kernel: el radio de soporte h para los kernels acotados, b para el exponencial y σ para
    /// el gaussiano.
    /// </summary>
    public static double Scale(KernelType type, double sigma) => type switch
    {
        KernelType.Gaussian => sigma,
        KernelType.Quartic => sigma * Math.Sqrt(8),
        KernelType.Epanechnikov => sigma * Math.Sqrt(6),
        KernelType.Linear => sigma * Math.Sqrt(20.0 / 3.0),
        KernelType.Cosine => sigma / Math.Sqrt(CosI3 / (2 * CosI1)),
        KernelType.Exponential => sigma / Math.Sqrt(3),
        KernelType.Disc => 2 * sigma,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>Verdadero si el kernel se anula fuera de un radio finito.</summary>
    public static bool IsBounded(KernelType type) => type is not (KernelType.Gaussian or KernelType.Exponential);

    /// <summary>Radio más allá del cual el kernel se ignora: el soporte, 8σ (gaussiano) o 20b (exponencial, masa perdida &lt; 1e-7).</summary>
    public static double Cutoff(KernelType type, double sigma) => type switch
    {
        KernelType.Gaussian => 8 * sigma,
        KernelType.Exponential => 20 * Scale(type, sigma),
        _ => Scale(type, sigma),
    };

    /// <summary>Valor del kernel a distancia r del centro.</summary>
    public static double Density(KernelType type, double sigma, double r2)
    {
        double s = Scale(type, sigma);
        if (type == KernelType.Gaussian) return Math.Exp(-r2 / (2 * s * s)) / (2 * Math.PI * s * s);
        if (type == KernelType.Exponential) return Math.Exp(-Math.Sqrt(r2) / s) / (2 * Math.PI * s * s);
        double h2 = s * s;
        if (r2 >= h2) return 0;
        double t2 = r2 / h2;
        switch (type)
        {
            case KernelType.Quartic:
                double q = 1 - t2;
                return 3 / (Math.PI * h2) * q * q;
            case KernelType.Epanechnikov:
                return 2 / (Math.PI * h2) * (1 - t2);
            case KernelType.Linear:
                return 3 / (Math.PI * h2) * (1 - Math.Sqrt(t2));
            case KernelType.Disc:
                return 1 / (Math.PI * h2);
            default: // coseno
                return Math.Cos(Math.PI / 2 * Math.Sqrt(t2)) / (2 * Math.PI * CosI1 * h2);
        }
    }

    /// <summary>Masa radial G(R): fracción del kernel dentro del círculo de radio R.</summary>
    public static double RadialMass(KernelType type, double sigma, double radius)
    {
        double s = Scale(type, sigma);
        if (type == KernelType.Gaussian) return -double.ExpM1(-radius * radius / (2 * s * s));
        if (type == KernelType.Exponential)
        {
            double x = radius / s;
            return 1 - Math.Exp(-x) * (1 + x);
        }
        double t = radius / s;
        if (t >= 1) return 1;
        double t2 = t * t;
        switch (type)
        {
            case KernelType.Quartic:
                double q = 1 - t2;
                return 1 - q * q * q;
            case KernelType.Epanechnikov:
                return 2 * t2 - t2 * t2;
            case KernelType.Linear:
                return 3 * t2 - 2 * t2 * t;
            case KernelType.Disc:
                return t2;
            default: // coseno: ∫₀ᵗ u·cos(au) du / I1, a = π/2
                double a = Math.PI / 2;
                return (t * Math.Sin(a * t) / a + (Math.Cos(a * t) - 1) / (a * a)) / CosI1;
        }
    }

    /// <summary>Nombre en español para informes y listas.</summary>
    public static string Name(KernelType type) => type switch
    {
        KernelType.Gaussian => "gaussiano",
        KernelType.Quartic => "cuártico",
        KernelType.Epanechnikov => "Epanechnikov",
        KernelType.Linear => "lineal (triangular)",
        KernelType.Cosine => "coseno",
        KernelType.Exponential => "exponencial",
        KernelType.Disc => "disco (uniforme, radio 2σ)",
        _ => type.ToString(),
    };
}

public enum EdgeCorrection
{
    /// <summary>Sin corrección de borde.</summary>
    None,
    /// <summary>Corrección uniforme: divide la estimación en u por la masa del kernel dentro de W, e(u).</summary>
    Uniform,
    /// <summary>Corrección de Diggle: pondera cada punto xⱼ por 1 / e(xⱼ).</summary>
    Diggle,
}

public sealed record KernelOptions(double Sigma, KernelType Kernel = KernelType.Gaussian, EdgeCorrection Edge = EdgeCorrection.Uniform)
{
    /// <summary>Radio de corte: el soporte de los kernels acotados, 8σ para el gaussiano (como spatstat) y 20b para el exponencial.</summary>
    public double Cutoff => KernelProfile.Cutoff(Kernel, Sigma);
}

/// <summary>Superficie de intensidad en una grilla regular. Valores NaN fuera de la ventana.</summary>
public sealed class DensityGrid
{
    internal DensityGrid(Envelope extent, int columns, int rows, double[] values)
    {
        Extent = extent;
        Columns = columns;
        Rows = rows;
        Values = values;
    }

    public Envelope Extent { get; }
    public int Columns { get; }
    public int Rows { get; }
    public double CellWidth => Extent.Width / Columns;
    public double CellHeight => Extent.Height / Rows;

    /// <summary>Valores por fila, desde la fila inferior (y mínima) hacia arriba.</summary>
    public double[] Values { get; }

    public double this[int column, int row] => Values[row * Columns + column];
    public double CellCenterX(int column) => Extent.MinX + (column + 0.5) * CellWidth;
    public double CellCenterY(int row) => Extent.MinY + (row + 0.5) * CellHeight;

    /// <summary>
    /// La misma grilla con la extensión multiplicada por <paramref name="factor"/> (para guardarla en las coordenadas del
    /// mapa); los valores no cambian.
    /// </summary>
    public DensityGrid Scaled(double factor) => factor == 1 ? this
        : new DensityGrid(new Envelope(Extent.MinX * factor, Extent.MinY * factor, Extent.MaxX * factor, Extent.MaxY * factor), Columns, Rows, Values);

    /// <summary>Integral aproximada de la superficie sobre la ventana (≈ número esperado de puntos).</summary>
    public double Integral()
    {
        double s = 0;
        foreach (var v in Values) if (!double.IsNaN(v)) s += v;
        return s * CellWidth * CellHeight;
    }
}

/// <summary>Estimación kernel de la intensidad λ(u), siguiendo a Diggle (1985) y la parametrización de spatstat.</summary>
public static class KernelDensity
{
    /// <summary>Valor del kernel en el desplazamiento (dx, dy).</summary>
    public static double Kernel(KernelType type, double sigma, double dx, double dy) =>
        KernelProfile.Density(type, sigma, dx * dx + dy * dy);

    /// <summary>
    /// Intensidad estimada en cada punto del patrón. Con <paramref name="leaveOneOut"/> (por defecto, como spatstat)
    /// cada punto se excluye de su propia estimación.
    /// </summary>
    public static double[] AtPoints(PointPattern pattern, KernelOptions options, bool leaveOneOut = true)
    {
        int n = pattern.Count;
        var pts = pattern.Points;
        var tree = pattern.Tree;
        double cutoff = options.Cutoff;
        if (leaveOneOut && n > 1)
        {
            // spatstat amplía el radio para no dejar puntos aislados sin vecinos.
            double maxNnd = NearestNeighbour.Distances(pattern).Max();
            cutoff = Math.Max(cutoff, 2 * maxNnd);
        }

        double[]? edge = options.Edge == EdgeCorrection.None ? null : EdgeWeightsAt(pattern, options, pts);
        var result = new double[n];
        Parallel.For(0, n, i =>
        {
            var p = pts[i];
            double s = 0;
            tree.Radius(p, cutoff, (j, d2) =>
            {
                if (leaveOneOut && j == i) return;
                double w = options.Edge == EdgeCorrection.Diggle ? 1 / edge![j] : 1;
                s += w * Kernel(options.Kernel, options.Sigma, pts[j].X - p.X, pts[j].Y - p.Y);
            });
            if (options.Edge == EdgeCorrection.Uniform) s /= edge![i];
            result[i] = s;
        });
        return result;
    }

    /// <summary>Superficie de intensidad en una grilla de <paramref name="columns"/> × <paramref name="rows"/> sobre el rectángulo envolvente de la ventana.</summary>
    public static DensityGrid OnGrid(PointPattern pattern, KernelOptions options, int columns, int rows, CancellationToken cancel = default,
                                     IReadOnlyList<double>? population = null) =>
        OnGrid(pattern, options, pattern.Window.Bounds, columns, rows, cancel, population);

    /// <summary>
    /// Superficie de intensidad en una grilla de celdas cuadradas de lado <paramref name="cellSize"/>, anclada en la
    /// esquina inferior izquierda de la ventana (la extensión puede sobrepasar la ventana por menos de una celda).
    /// </summary>
    /// <param name="population">Peso de cada punto (campo de población, como en Kernel Density de ArcGIS); null = 1.</param>
    public static DensityGrid OnSquareGrid(PointPattern pattern, KernelOptions options, double cellSize, CancellationToken cancel = default,
                                           IReadOnlyList<double>? population = null)
    {
        if (!(cellSize > 0)) throw new ArgumentException("El tamaño de celda debe ser positivo.");
        var b = pattern.Window.Bounds;
        int cols = Math.Max(2, (int)Math.Ceiling(b.Width / cellSize));
        int rows = Math.Max(2, (int)Math.Ceiling(b.Height / cellSize));
        if ((long)cols * rows > 25_000_000) throw new ArgumentException("La grilla supera 25 millones de celdas; aumente el tamaño de celda.");
        var ext = new Envelope(b.MinX, b.MinY, b.MinX + cols * cellSize, b.MinY + rows * cellSize);
        return OnGrid(pattern, options, ext, cols, rows, cancel, population);
    }

    /// <summary>Superficie de intensidad en una grilla de <paramref name="columns"/> × <paramref name="rows"/> sobre <paramref name="ext"/>.</summary>
    /// <param name="population">Peso de cada punto (campo de población); null = 1. La superficie integra Σ población.</param>
    public static DensityGrid OnGrid(PointPattern pattern, KernelOptions options, Envelope ext, int columns, int rows, CancellationToken cancel = default,
                                     IReadOnlyList<double>? population = null)
    {
        if (columns < 2 || rows < 2) throw new ArgumentException("La grilla debe tener al menos 2 × 2 celdas.");
        if (population != null && population.Count != pattern.Count)
            throw new ArgumentException("Hace falta un valor de población por punto.");
        var w = pattern.Window;
        double cw = ext.Width / columns, ch = ext.Height / rows;
        var pts = pattern.Points;
        var tree = pattern.Tree;
        double cutoff = options.Cutoff;

        double[]? weights = null;
        if (options.Edge == EdgeCorrection.Diggle)
            weights = EdgeWeightsAt(pattern, options, pts).Select(e => 1 / e).ToArray();

        var inside = new bool[columns * rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
                inside[r * columns + c] = w.Contains(new Point2D(ext.MinX + (c + 0.5) * cw, ext.MinY + (r + 0.5) * ch));

        var values = new double[columns * rows];
        Parallel.For(0, rows, new ParallelOptions { CancellationToken = cancel }, r =>
        {
            double y = ext.MinY + (r + 0.5) * ch;
            for (int c = 0; c < columns; c++)
            {
                int k = r * columns + c;
                if (!inside[k]) { values[k] = double.NaN; continue; }
                var u = new Point2D(ext.MinX + (c + 0.5) * cw, y);
                double s = 0;
                tree.Radius(u, cutoff, (j, d2) =>
                {
                    double wj = (weights?[j] ?? 1) * (population?[j] ?? 1);
                    s += wj * Kernel(options.Kernel, options.Sigma, pts[j].X - u.X, pts[j].Y - u.Y);
                });
                values[k] = s;
            }
        });

        if (options.Edge == EdgeCorrection.Uniform)
        {
            var centers = new Point2D[values.Length];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                    centers[r * columns + c] = new Point2D(ext.MinX + (c + 0.5) * cw, ext.MinY + (r + 0.5) * ch);
            var e = EdgeWeightsAt(pattern, options, centers);
            for (int k = 0; k < values.Length; k++)
                if (inside[k]) values[k] /= e[k];
        }
        return new DensityGrid(ext, columns, rows, values);
    }

    /// <summary>
    /// e(x): masa del kernel centrado en x que cae dentro de la ventana, para cada ubicación.
    /// Con kernel gaussiano y ventana rectangular se usa la fórmula cerrada (producto de diferencias de Φ).
    /// En cualquier otro polígono se integra de forma exacta (hasta la precisión de la cuadratura, ~1e-10)
    /// descomponiendo W en triángulos con vértice en x, uno por arista (ver <see cref="KernelMassInWindow"/>).
    /// spatstat, en cambio, convoluciona una máscara de píxeles por FFT, que puede desviarse varios puntos porcentuales.
    /// </summary>
    public static double[] EdgeWeightsAt(PointPattern pattern, KernelOptions options, IReadOnlyList<Point2D> locations)
    {
        var w = pattern.Window;
        var result = new double[locations.Count];
        if (options.Kernel == KernelType.Gaussian && w.IsRectangle)
        {
            for (int i = 0; i < result.Length; i++) result[i] = GaussianRectangleMass(w.Bounds, options.Sigma, locations[i]);
            return result;
        }
        Parallel.For(0, result.Length, i => result[i] = KernelMassInWindow(w, options, locations[i]));
        return result;
    }

    /// <summary>
    /// ∫_W k(u − x) du para un polígono cualquiera. Cada arista a→b forma con x un triángulo con signo; en
    /// coordenadas polares centradas en x, la masa del kernel isotrópico en ese triángulo es
    /// (1/2π)·∫ G(r(φ)) dφ, donde G(R) es la masa del kernel dentro del radio R y r(φ) la distancia de x a la
    /// arista en la dirección φ. La suma con signo sobre todas las aristas da la integral sobre W.
    /// </summary>
    public static double KernelMassInWindow(Window window, KernelOptions options, Point2D x)
    {
        double total = 0;
        double cutoff = options.Cutoff;
        foreach (var ring in window.Rings)
        {
            int n = ring.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
                total += TriangleMass(x, ring[j], ring[i], options, cutoff);
        }
        // Las orientaciones de los anillos se compensan como en el área: se normaliza al signo de W.
        return window.Orientation * total;
    }

    /// <summary>Masa radial G(R) = ∫ del kernel dentro del círculo de radio R.</summary>
    private static double RadialMass(KernelOptions o, double radius) => KernelProfile.RadialMass(o.Kernel, o.Sigma, radius);

    private static double TriangleMass(Point2D x, Point2D a, Point2D b, KernelOptions o, double cutoff)
    {
        double ux = a.X - x.X, uy = a.Y - x.Y;
        double vx = b.X - x.X, vy = b.Y - x.Y;
        double cross = ux * vy - uy * vx;
        double dot = ux * vx + uy * vy;
        double delta = Math.Atan2(cross, dot); // ángulo con signo que subtiende la arista desde x
        if (delta == 0) return 0;

        double ex = b.X - a.X, ey = b.Y - a.Y;
        double len = Math.Sqrt(ex * ex + ey * ey);
        if (len == 0) return 0;
        double d = Math.Abs(cross) / len; // distancia de x a la recta de la arista
        if (d < 1e-300) return 0;         // x sobre la recta: triángulo degenerado

        // Si toda la arista está más lejos que el radio de corte, G = 1 en todo el triángulo.
        if (SegmentDistance(x, a, b) >= cutoff && o.Kernel != KernelType.Gaussian)
            return delta / (2 * Math.PI);
        if (o.Kernel == KernelType.Gaussian && SegmentDistance(x, a, b) >= 12 * o.Sigma)
            return delta / (2 * Math.PI);

        // Normal unitaria desde x hacia la recta y ángulo inicial (dirección de a) respecto a ella.
        double nx = -ey / len, ny = ex / len;
        if (nx * ux + ny * uy < 0) { nx = -nx; ny = -ny; }
        double beta0 = Math.Atan2(nx * uy - ny * ux, nx * ux + ny * uy); // ángulo de a medido desde la normal
        double sgn = Math.Sign(delta);
        // A lo largo del barrido φ ∈ [0, |Δ|] el ángulo con la normal es β = β0 + sgn·φ y r = d / cos β.
        double F(double phi)
        {
            double beta = beta0 + sgn * phi;
            double c = Math.Cos(beta);
            if (c <= 0) return 1;
            return RadialMass(o, d / c);
        }
        // Con soporte acotado, el integrando cambia de forma donde la arista corta el círculo del soporte
        // (r(φ) = h); el disco además tiene ahí un quiebre en la derivada. Se integra por tramos entre esos ángulos.
        var cuts = new List<double> { 0, Math.Abs(delta) };
        if (KernelProfile.IsBounded(o.Kernel))
        {
            double h = KernelProfile.Scale(o.Kernel, o.Sigma);
            if (d < h)
            {
                double bstar = Math.Acos(d / h);
                foreach (double beta in new[] { bstar, -bstar })
                {
                    double phi = sgn * (beta - beta0);
                    if (phi > 0 && phi < Math.Abs(delta)) cuts.Add(phi);
                }
            }
        }
        cuts.Sort();
        double integral = 0;
        for (int k = 0; k + 1 < cuts.Count; k++)
            if (cuts[k + 1] > cuts[k]) integral += Adaptive(F, cuts[k], cuts[k + 1], 1e-13, 40);
        return sgn * integral / (2 * Math.PI);
    }

    private static double SegmentDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 > 0 ? ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2 : 0;
        t = Math.Clamp(t, 0, 1);
        return p.DistanceTo(new Point2D(a.X + t * dx, a.Y + t * dy));
    }

    // Gauss-Legendre de 7 puntos con subdivisión adaptativa.
    private static readonly double[] GlNodes =
    {
        0.0, 0.4058451513773972, -0.4058451513773972, 0.7415311855993945, -0.7415311855993945,
        0.9491079123427585, -0.9491079123427585,
    };

    private static readonly double[] GlWeights =
    {
        0.4179591836734694, 0.3818300505051189, 0.3818300505051189, 0.2797053914892766, 0.2797053914892766,
        0.1294849661688697, 0.1294849661688697,
    };

    private static double Gauss7(Func<double, double> f, double a, double b)
    {
        double m = 0.5 * (a + b), h = 0.5 * (b - a), s = 0;
        for (int i = 0; i < 7; i++) s += GlWeights[i] * f(m + h * GlNodes[i]);
        return s * h;
    }

    private static double Adaptive(Func<double, double> f, double a, double b, double tol, int depth)
    {
        double whole = Gauss7(f, a, b);
        double m = 0.5 * (a + b);
        double left = Gauss7(f, a, m), right = Gauss7(f, m, b);
        if (depth <= 0 || Math.Abs(left + right - whole) <= tol)
            return left + right;
        return Adaptive(f, a, m, tol / 2, depth - 1) + Adaptive(f, m, b, tol / 2, depth - 1);
    }

    private static double GaussianRectangleMass(Envelope r, double sigma, Point2D x)
    {
        double px = SpecialFunctions.NormalCdf((r.MaxX - x.X) / sigma) - SpecialFunctions.NormalCdf((r.MinX - x.X) / sigma);
        double py = SpecialFunctions.NormalCdf((r.MaxY - x.Y) / sigma) - SpecialFunctions.NormalCdf((r.MinY - x.Y) / sigma);
        return px * py;
    }
}

/// <summary>Resultado de una selección de ancho de banda por validación cruzada.</summary>
public sealed record BandwidthSelection(double Sigma, IReadOnlyList<double> Candidates, IReadOnlyList<double> Criterion, bool AtBoundary);

/// <summary>Radio de búsqueda de ArcGIS (regla de Silverman), su σ equivalente y las dos distancias que lo definen.</summary>
public sealed record SilvermanBandwidth(double SearchRadius, double Sigma, double StandardDistance, double MedianDistance);

/// <summary>Selección del ancho de banda σ.</summary>
public static class Bandwidth
{
    /// <summary>Regla de Scott por eje: σ = sd · n^(−1/6). Devuelve (σx, σy).</summary>
    public static (double SigmaX, double SigmaY) Scott(PointPattern pattern)
    {
        int n = pattern.Count;
        if (n < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        double f = Math.Pow(n, -1.0 / 6.0);
        return (StdDev(pattern.Points.Select(p => p.X)) * f, StdDev(pattern.Points.Select(p => p.Y)) * f);
    }

    /// <summary>Regla de Scott isotrópica: media geométrica de los dos ejes.</summary>
    public static double ScottIsotropic(PointPattern pattern)
    {
        var (sx, sy) = Scott(pattern);
        return Math.Sqrt(Math.Max(sx, double.Epsilon) * Math.Max(sy, double.Epsilon));
    }

    /// <summary>
    /// Regla de Silverman tal como la usa la herramienta Kernel Density de ArcGIS para el radio de búsqueda
    /// por defecto: radio = 0,9 · min(SD, √(1/ln 2) · Dm) · n^(−0,2), donde SD es la distancia estándar
    /// (con n en el denominador) y Dm la mediana de las distancias al centro medio. Ese radio es el soporte del
    /// kernel cuártico de ArcGIS, así que el σ equivalente (desviación estándar por coordenada) es radio/√8:
    /// con el kernel cuártico del add-in la superficie es la misma que la de ArcGIS.
    /// </summary>
    /// <param name="population">
    /// Campo de población opcional: como en ArcGIS, el centro medio, la distancia estándar y la mediana se
    /// ponderan por él, y n pasa a ser la suma de la población.
    /// </param>
    public static SilvermanBandwidth SilvermanArcGis(PointPattern pattern, IReadOnlyList<double>? population = null)
    {
        int count = pattern.Count;
        if (count < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        var pts = pattern.Points;
        var w = population ?? Enumerable.Repeat(1.0, count).ToArray();
        if (w.Count != count) throw new ArgumentException("Hace falta un valor de población por punto.");
        double n = w.Sum();
        if (!(n > 0)) throw new InvalidOperationException("La suma del campo de población debe ser positiva.");

        double mx = 0, my = 0;
        for (int i = 0; i < count; i++) { mx += w[i] * pts[i].X; my += w[i] * pts[i].Y; }
        mx /= n; my /= n;
        var d = new (double D, double W)[count];
        double ss = 0;
        for (int i = 0; i < count; i++)
        {
            double dx = pts[i].X - mx, dy = pts[i].Y - my;
            d[i] = (Math.Sqrt(dx * dx + dy * dy), w[i]);
            ss += w[i] * (dx * dx + dy * dy);
        }
        Array.Sort(d, (a, b) => a.D.CompareTo(b.D));
        double sd = Math.Sqrt(ss / n);
        double dm;
        if (population == null)
        {
            dm = count % 2 == 1 ? d[count / 2].D : 0.5 * (d[count / 2 - 1].D + d[count / 2].D);
        }
        else
        {
            // Mediana ponderada: la menor distancia cuyo peso acumulado alcanza la mitad del total.
            double acc = 0;
            dm = d[^1].D;
            foreach (var (dist, wt) in d)
            {
                acc += wt;
                if (acc >= n / 2) { dm = dist; break; }
            }
        }
        double radius = 0.9 * Math.Min(sd, Math.Sqrt(1 / Math.Log(2)) * dm) * Math.Pow(n, -0.2);
        if (!(radius > 0)) throw new InvalidOperationException("Todos los puntos coinciden: no se puede calcular el radio.");
        return new SilvermanBandwidth(radius, radius / Math.Sqrt(8), sd, dm);
    }

    /// <summary>
    /// Validación cruzada por verosimilitud (Loader 1999), como bw.ppl de spatstat: maximiza Σ log λ̂₋ᵢ(xᵢ)
    /// sobre una secuencia geométrica de σ entre la menor distancia al vecino más cercano y medio diámetro de W.
    /// </summary>
    public static BandwidthSelection LikelihoodCrossValidation(PointPattern pattern, int candidates = 16, KernelType kernel = KernelType.Gaussian)
    {
        var nnd = NearestNeighbour.Distances(pattern);
        double lo = nnd.Where(d => d > 0).DefaultIfEmpty(double.NaN).Min();
        double hi = pattern.Window.Diameter() / 2;
        if (double.IsNaN(lo) || !(hi > lo)) throw new InvalidOperationException("No se puede definir el rango de anchos de banda.");

        var sigmas = new double[candidates];
        var cv = new double[candidates];
        for (int i = 0; i < candidates; i++)
            sigmas[i] = lo * Math.Pow(hi / lo, candidates == 1 ? 0 : (double)i / (candidates - 1));

        for (int i = 0; i < candidates; i++)
        {
            var lam = KernelDensity.AtPoints(pattern, new KernelOptions(sigmas[i], kernel, EdgeCorrection.Uniform));
            cv[i] = lam.Sum(Math.Log);
        }
        int best = 0;
        for (int i = 1; i < candidates; i++) if (cv[i] > cv[best]) best = i;
        return new BandwidthSelection(sigmas[best], sigmas, cv, best == 0 || best == candidates - 1);
    }

    private static double StdDev(IEnumerable<double> values)
    {
        var v = values.ToArray();
        double m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Length - 1));
    }
}
