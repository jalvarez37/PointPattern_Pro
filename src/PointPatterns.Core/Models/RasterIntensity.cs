using PointPatterns.Geometry;
using PointPatterns.Interaction;

namespace PointPatterns.Models;

/// <summary>Cómo se fija el número de puntos de un Poisson con λ proporcional a un ráster.</summary>
public enum RasterCountMode
{
    /// <summary>Exactamente n puntos (rpoint(n, f = Z) de spatstat).</summary>
    Fixed,
    /// <summary>n ~ Poisson(media): λ(u) = media·Z(u)/∫Z.</summary>
    PoissonMean,
    /// <summary>El ráster es la intensidad λ(u) (rpoispp(Z) de spatstat): n ~ Poisson(∫Z).</summary>
    RasterIsIntensity,
}

/// <summary>
/// Poisson inhomogéneo con intensidad proporcional a un ráster: se elige un píxel con probabilidad proporcional a su
/// valor y un lugar uniforme dentro de él (rpoint(n, f = Z) de spatstat). Solo cuentan los píxeles con datos cuyo
/// centro está en la ventana, y un punto que cae fuera de la ventana (en un píxel del borde) se vuelve a sortear, así
/// el patrón simulado queda en la misma ventana que los datos.
/// </summary>
public sealed class RasterIntensity : IPointProcessModel
{
    private readonly int[] _pixels;
    private readonly double[] _cumulative;

    public RasterIntensity(RasterCovariate raster, Window window, RasterCountMode mode, double count = 0)
    {
        Raster = raster;
        Window = window;
        Mode = mode;
        var mask = raster.MaskInside(window);
        var pixels = new List<int>();
        var cum = new List<double>();
        double total = 0;
        for (int k = 0; k < mask.Length; k++)
        {
            if (!mask[k]) continue;
            double v = raster.Values[k];
            if (v < 0) throw new ArgumentException($"El ráster «{raster.Name}» tiene valores negativos: no sirve como intensidad (use exp() o reescálelo).");
            if (!(v > 0)) continue;
            total += v;
            pixels.Add(k);
            cum.Add(total);
        }
        if (pixels.Count == 0) throw new ArgumentException($"El ráster «{raster.Name}» no tiene valores positivos dentro de la ventana.");
        _pixels = pixels.ToArray();
        _cumulative = cum.ToArray();
        Integral = total * raster.PixelArea;
        if (mode != RasterCountMode.RasterIsIntensity && !(count > 0)) throw new ArgumentException("Indique un número de puntos positivo.");
        Count = mode == RasterCountMode.RasterIsIntensity ? Integral : count;
    }

    public RasterCovariate Raster { get; }
    public Window Window { get; }
    public RasterCountMode Mode { get; }
    /// <summary>n (fijo) o la media de n.</summary>
    public double Count { get; }
    /// <summary>∫Z sobre los píxeles usados (en unidades del ráster por unidad²·área).</summary>
    public double Integral { get; }
    public int PixelCount => _pixels.Length;

    public string Name => "Poisson inhomogéneo con λ proporcional al ráster " + Raster.Name;
    public string Formula => Mode switch
    {
        RasterCountMode.Fixed => $"λ ∝ {Raster.Name}, n fijo",
        RasterCountMode.PoissonMean => $"λ ∝ {Raster.Name}, n de Poisson",
        _ => $"λ = {Raster.Name}",
    };
    public bool IsMultitype => false;
    public string[]? Types => null;

    /// <summary>Intensidad λ(u) del modelo (0 fuera de los píxeles usados).</summary>
    public double IntensityAt(Point2D u)
    {
        int k = Raster.PixelIndex(u);
        if (k < 0 || !Window.Contains(u)) return 0;
        double v = Raster.Values[k];
        // λ(u) = n·Z(u)/∫Z, que integra n en la ventana (con λ = Z cuando el ráster es la intensidad).
        return double.IsFinite(v) && v > 0 ? Count * v / Integral : 0;
    }

    public (List<Point2D> Points, List<int> Marks) Simulate(Random rng)
    {
        int n = Mode == RasterCountMode.Fixed ? (int)Math.Round(Count) : Envelopes.Poisson(rng, Count);
        var pts = Sample(n, rng);
        return (pts, Enumerable.Repeat(0, pts.Count).ToList());
    }

    /// <summary>n puntos independientes con densidad proporcional al ráster.</summary>
    public List<Point2D> Sample(int n, Random rng)
    {
        var pts = new List<Point2D>(n);
        double total = _cumulative[^1];
        int guard = 0;
        while (pts.Count < n)
        {
            double u = rng.NextDouble() * total;
            int idx = Array.BinarySearch(_cumulative, u);
            if (idx < 0) idx = ~idx;
            if (idx >= _pixels.Length) idx = _pixels.Length - 1;
            int k = _pixels[idx];
            int c = k % Raster.Columns, r = k / Raster.Columns;
            var p = new Point2D(Raster.Extent.MinX + (c + rng.NextDouble()) * Raster.CellWidth,
                                Raster.Extent.MinY + (r + rng.NextDouble()) * Raster.CellHeight);
            if (Window.Contains(p)) pts.Add(p);
            else if (++guard > 1000 * (n + 10)) throw new InvalidOperationException("No se pudieron ubicar los puntos dentro de la ventana.");
        }
        return pts;
    }
}
