using PointPatterns.Geometry;
using PointPatterns.Spatial;

namespace PointPatterns.Models;

/// <summary>Un modelo puntual ajustado que se puede simular (Poisson, Gibbs o Cox).</summary>
public interface IPointProcessModel
{
    Window Window { get; }
    /// <summary>Nombre del modelo en lenguaje simple.</summary>
    string Name { get; }
    string Formula { get; }
    bool IsMultitype { get; }
    string[]? Types { get; }
    /// <summary>Un patrón simulado del modelo en la ventana, con el tipo de cada punto (0 sin marcas).</summary>
    (List<Point2D> Points, List<int> Marks) Simulate(Random rng);
}

/// <summary>
/// Simulación de un modelo de Gibbs por nacimiento y muerte de Metropolis-Hastings (Geyer y Møller 1994;
/// Møller y Waagepetersen 2004, cap. 7): en cada paso se propone, con probabilidad 1/2, agregar un punto
/// uniforme (de un tipo al azar) o quitar uno de los existentes, y se acepta con probabilidad
/// min(1, λ(u | x)·|D|·K/(n + 1)) o min(1, n/(|D|·K·λ(xᵢ | x∖xᵢ))). Tras muchos pasos, la configuración sigue la
/// distribución del modelo. Si el modelo es estacionario se simula en el rectángulo envolvente agrandado en
/// 2 alcances y se recorta a la ventana (así los puntos cerca del borde tienen vecinos afuera, como en los datos,
/// igual que rmh de spatstat); con covariables, la tendencia solo existe dentro de la ventana y se simula en ella.
/// </summary>
public sealed class GibbsSimulator
{
    private readonly GibbsModel _model;

    public GibbsSimulator(GibbsModel model, int? steps = null)
    {
        _model = model;
        // Sin datos (modelo dado por parámetros) se toma β·|W| como tamaño de referencia.
        double n = model.Data.Count > 0 ? model.Data.Count : Math.Min(model.TrendAt(Center(model.Window), 0) * model.Window.Area, 1e6);
        Steps = steps ?? (int)Math.Min(20_000_000, Math.Max(200_000, 100 * n));
    }

    private static Point2D Center(Window w) => new(w.Bounds.MinX + w.Bounds.Width / 2, w.Bounds.MinY + w.Bounds.Height / 2);

    /// <summary>Pasos de Metropolis-Hastings (por defecto el mayor entre 200 000 y 100 por punto observado).</summary>
    public int Steps { get; }

    public (List<Point2D> Points, List<int> Marks) Run(Random rng)
    {
        var m = _model;
        var inter = m.Interaction;
        var w = m.Window;
        bool stationary = m.IsStationary;
        int k = m.TypeCount;
        var b = w.Bounds;
        double grow = stationary ? 2 * inter.Reach : 0;
        var rect = new Envelope(b.MinX - grow, b.MinY - grow, b.MaxX + grow, b.MaxY + grow);
        double area = rect.Area;
        bool InDomain(Point2D u) => stationary ? rect.Contains(u) : w.Contains(u);

        var constTrend = new double[k];
        if (stationary)
            for (int ty = 0; ty < k; ty++) constTrend[ty] = m.TrendAt(new Point2D(b.MinX + b.Width / 2, b.MinY + b.Height / 2), ty);
        double Trend(Point2D u, int type)
        {
            if (!InDomain(u)) return 0;
            double v = stationary ? constTrend[type] : m.TrendAt(u, type);
            return double.IsFinite(v) ? v : 0;
        }

        var x = new CellIndex(rect, Math.Max(inter.Reach, 1e-12) / 2);
        var t = new double[Math.Max(inter.Dim, 1)];
        // Estado inicial: Poisson con la densidad observada (los conflictos de núcleo duro se resuelven solos:
        // un punto imposible se quita siempre que se propone su muerte).
        double rate = m.Data.Count > 0 ? m.Data.Count / Math.Max(w.Area, 1e-300) : Math.Max(constTrend[0], 0) / 2;
        int n0 = Interaction.Envelopes.Poisson(rng, rate * area);
        for (int i = 0; i < n0; i++)
        {
            var u = new Point2D(rect.MinX + rng.NextDouble() * rect.Width, rect.MinY + rng.NextDouble() * rect.Height);
            if (InDomain(u)) x.Add(u, rng.Next(k));
        }

        for (int step = 0; step < Steps; step++)
        {
            if (rng.NextDouble() < 0.5)
            {
                var u = new Point2D(rect.MinX + rng.NextDouble() * rect.Width, rect.MinY + rng.NextDouble() * rect.Height);
                int type = rng.Next(k);
                double tr = Trend(u, type);
                double ratio;
                if (tr <= 0) ratio = 0;
                else
                {
                    bool ok = inter.Evaluate(u, type, x, -1, -1, t);
                    ratio = m.ConditionalIntensity(tr, ok, t) * area * k / (x.Count + 1);
                }
                if (ratio >= 1 || rng.NextDouble() < ratio) x.Add(u, type);
            }
            else
            {
                int n = x.Count;
                if (n == 0) continue;
                int i = rng.Next(n);
                var u = x[i];
                int type = x.Mark(i);
                bool ok = inter.Evaluate(u, type, x, i, -1, t);
                double lam = m.ConditionalIntensity(Trend(u, type), ok, t);
                double ratio = lam <= 0 ? double.PositiveInfinity : n / (area * k * lam);
                if (ratio >= 1 || rng.NextDouble() < ratio) x.RemoveAt(i);
            }
        }

        var pts = new List<Point2D>();
        var marks = new List<int>();
        for (int i = 0; i < x.Count; i++)
        {
            if (!w.Contains(x[i])) continue;
            pts.Add(x[i]);
            marks.Add(x.Mark(i));
        }
        return (pts, marks);
    }
}
