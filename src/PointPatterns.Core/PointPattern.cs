using PointPatterns.Geometry;
using PointPatterns.Spatial;

namespace PointPatterns;

/// <summary>Patrón puntual: un conjunto de puntos observados dentro de una ventana de estudio.</summary>
public sealed class PointPattern
{
    private KdTree? _tree;

    public PointPattern(IReadOnlyList<Point2D> points, Window window)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(window);
        Points = points;
        Window = window;
    }

    public IReadOnlyList<Point2D> Points { get; }
    public Window Window { get; }
    public int Count => Points.Count;

    /// <summary>Intensidad media λ = n / |W|.</summary>
    public double Intensity => Count / Window.Area;

    /// <summary>Índice espacial (se construye una sola vez).</summary>
    public KdTree Tree => _tree ??= new KdTree(Points);

    /// <summary>El patrón con las coordenadas (y la ventana) multiplicadas por <paramref name="factor"/> (cambio de unidades).</summary>
    public PointPattern Scaled(double factor) => factor == 1 ? this
        : new PointPattern(Points.Select(p => new Point2D(p.X * factor, p.Y * factor)).ToList(), Window.Scaled(factor));

    /// <summary>Crea un patrón descartando los puntos que caen fuera de la ventana.</summary>
    public static PointPattern Create(IEnumerable<Point2D> points, Window window, out int discarded)
    {
        var inside = new List<Point2D>();
        discarded = 0;
        foreach (var p in points)
        {
            if (window.Contains(p)) inside.Add(p);
            else discarded++;
        }
        return new PointPattern(inside, window);
    }

    /// <summary>Número de puntos que repiten exactamente las coordenadas de un punto anterior.</summary>
    public int CountDuplicates()
    {
        var seen = new HashSet<Point2D>();
        int dup = 0;
        foreach (var p in Points)
            if (!seen.Add(p)) dup++;
        return dup;
    }
}
