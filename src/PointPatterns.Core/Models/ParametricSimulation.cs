using System.Globalization;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Interaction;

namespace PointPatterns.Models;

/// <summary>Modelos que se pueden simular con parámetros dados.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParametricModel
{
    /// <summary>CSR: Poisson homogéneo de intensidad λ.</summary>
    Poisson,
    Strauss,
    HardCore,
    StraussHardCore,
    Geyer,
    Thomas,
    Matern,
    Lgcp,
    /// <summary>Poisson inhomogéneo con λ proporcional a un ráster (rpoint(n, f = Z) o rpoispp(Z) de spatstat).</summary>
    RasterPoisson,
}

/// <summary>Parámetros de un modelo para simular (solo se usan los que corresponden al modelo).</summary>
public sealed record ParametricSpec
{
    public ParametricModel Model { get; init; }
    /// <summary>λ (Poisson, LGCP: intensidad media) o β (Gibbs: intensidad sin interacción).</summary>
    public double Intensity { get; init; }
    public double Gamma { get; init; } = 1;
    public double R { get; init; }
    public double HardCore { get; init; }
    public double Saturation { get; init; } = 1;
    public double Kappa { get; init; }
    public double Mu { get; init; }
    /// <summary>σ (Thomas), R del cúmulo (Matérn) o α (LGCP).</summary>
    public double Scale { get; init; }
    public double Sigma2 { get; init; }
    /// <summary>Pasos de Metropolis-Hastings (Gibbs); null = automático.</summary>
    public int? Steps { get; init; }
    /// <summary>Ráster de la intensidad (solo <see cref="ParametricModel.RasterPoisson"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public RasterCovariate? Raster { get; init; }
    /// <summary>Número de puntos: fijo, de Poisson con media <see cref="Count"/>, o λ = ráster.</summary>
    public RasterCountMode CountMode { get; init; } = RasterCountMode.Fixed;
    /// <summary>n (fijo) o su media (Poisson con λ proporcional al ráster).</summary>
    public double Count { get; init; }
}

/// <summary>Poisson homogéneo (CSR) de intensidad λ en una ventana.</summary>
public sealed class HomogeneousPoisson : IPointProcessModel
{
    public HomogeneousPoisson(Window window, double lambda)
    {
        if (!(lambda > 0)) throw new ArgumentException("La intensidad λ debe ser positiva.");
        Window = window;
        Lambda = lambda;
    }

    public Window Window { get; }
    public double Lambda { get; }
    public string Name => "Poisson homogéneo (CSR)";
    public string Formula => "~ 1";
    public bool IsMultitype => false;
    public string[]? Types => null;

    public (List<Point2D> Points, List<int> Marks) Simulate(Random rng)
    {
        int n = Envelopes.Poisson(rng, Lambda * Window.Area);
        var pts = Envelopes.UniformPoints(Window, n, rng);
        return (pts, Enumerable.Repeat(0, pts.Count).ToList());
    }
}

/// <summary>
/// Simulación de un modelo elegido con parámetros dados sobre un área (sin datos ni ajuste): CSR, regular (Gibbs) o
/// agregado (Cox).
/// </summary>
public static class ParametricSimulation
{
    /// <summary>Mayor número esperado de puntos que se acepta simular.</summary>
    public const double MaxExpectedPoints = 2_000_000;

    public static IPointProcessModel Create(Window window, ParametricSpec p)
    {
        double expected = ExpectedCount(window, p);
        if (expected > MaxExpectedPoints)
            throw new ArgumentException($"Con esos parámetros se esperan unos {expected:N0} puntos en el área: reduzca la intensidad o el área (máximo {MaxExpectedPoints:N0}).");
        switch (p.Model)
        {
            case ParametricModel.Poisson:
                return new HomogeneousPoisson(window, p.Intensity);
            case ParametricModel.Strauss:
                RequirePositive(p.R, "el radio r");
                return GibbsModel.FromParameters(window, p.Intensity, GibbsInteractionSpec.Strauss(p.R), p.Gamma);
            case ParametricModel.HardCore:
                RequirePositive(p.HardCore, "el núcleo duro h");
                return GibbsModel.FromParameters(window, p.Intensity, GibbsInteractionSpec.Hard(p.HardCore));
            case ParametricModel.StraussHardCore:
                RequirePositive(p.R, "el radio r");
                RequirePositive(p.HardCore, "el núcleo duro h");
                return GibbsModel.FromParameters(window, p.Intensity, GibbsInteractionSpec.StraussHard(p.R, p.HardCore), p.Gamma);
            case ParametricModel.Geyer:
                RequirePositive(p.R, "el radio r");
                RequirePositive(p.Saturation, "la saturación");
                if (!(p.Gamma > 0)) throw new ArgumentException("En Geyer, γ debe ser positivo (< 1 inhibición, > 1 agregación).");
                return GibbsModel.FromParameters(window, p.Intensity, GibbsInteractionSpec.GeyerSat(p.R, p.Saturation), p.Gamma);
            case ParametricModel.Thomas:
                return ClusterModel.FromParameters(window, ClusterKind.Thomas, p.Kappa, p.Mu, p.Scale);
            case ParametricModel.Matern:
                return ClusterModel.FromParameters(window, ClusterKind.MaternCluster, p.Kappa, p.Mu, p.Scale);
            case ParametricModel.RasterPoisson:
                return new RasterIntensity(p.Raster ?? throw new ArgumentException("Elija el ráster de la intensidad."), window, p.CountMode, p.Count);
            default:
                return ClusterModel.FromLgcpParameters(window, p.Intensity, p.Sigma2, p.Scale);
        }
    }

    /// <summary>Simulador listo para usar (en Gibbs, con los pasos pedidos).</summary>
    public static Func<Random, (List<Point2D> Points, List<int> Marks)> Simulator(IPointProcessModel model, ParametricSpec p) =>
        model is GibbsModel g && p.Steps is int steps ? new GibbsSimulator(g, steps).Run : model.Simulate;

    private static void RequirePositive(double v, string what)
    {
        if (!(v > 0)) throw new ArgumentException($"Indique {what} (> 0).");
    }

    /// <summary>
    /// Número esperado de puntos: exacto en Poisson y Cox (λ·|W|); en Gibbs, β·|W| es una cota superior (la
    /// inhibición lo reduce).
    /// </summary>
    public static double ExpectedCount(Window window, ParametricSpec p) => p.Model switch
    {
        ParametricModel.Thomas or ParametricModel.Matern => p.Kappa * p.Mu * window.Area,
        ParametricModel.RasterPoisson => p.CountMode == RasterCountMode.RasterIsIntensity && p.Raster != null
            ? new RasterIntensity(p.Raster, window, RasterCountMode.RasterIsIntensity).Integral
            : p.Count,
        _ => p.Intensity * window.Area,
    };

    /// <summary>Descripción de los parámetros para el informe.</summary>
    public static string Describe(ParametricSpec p, string unit)
    {
        var c = CultureInfo.CurrentCulture;
        string N(double v) => v.ToString("G4", c);
        return p.Model switch
        {
            ParametricModel.Poisson => $"Poisson homogéneo (CSR): λ = {N(p.Intensity)} puntos por {unit}²",
            ParametricModel.Strauss => $"Gibbs de Strauss: β = {N(p.Intensity)} por {unit}², γ = {N(p.Gamma)}, r = {N(p.R)} {unit}",
            ParametricModel.HardCore => $"Gibbs de núcleo duro: β = {N(p.Intensity)} por {unit}², h = {N(p.HardCore)} {unit}",
            ParametricModel.StraussHardCore => $"Gibbs de Strauss con núcleo duro: β = {N(p.Intensity)} por {unit}², γ = {N(p.Gamma)}, r = {N(p.R)} {unit}, h = {N(p.HardCore)} {unit}",
            ParametricModel.Geyer => $"Gibbs de Geyer: β = {N(p.Intensity)} por {unit}², γ = {N(p.Gamma)}, r = {N(p.R)} {unit}, saturación = {N(p.Saturation)}",
            ParametricModel.Thomas => $"Cox de Thomas: κ = {N(p.Kappa)} padres por {unit}², μ = {N(p.Mu)} hijos por padre, σ = {N(p.Scale)} {unit}",
            ParametricModel.Matern => $"Cox de Matérn: κ = {N(p.Kappa)} padres por {unit}², μ = {N(p.Mu)} hijos por padre, R = {N(p.Scale)} {unit}",
            ParametricModel.RasterPoisson => $"Poisson inhomogéneo con λ proporcional al ráster «{p.Raster?.Name}»: " + p.CountMode switch
            {
                RasterCountMode.Fixed => $"n = {N(p.Count)} puntos fijos (como rpoint(n, f = Z))",
                RasterCountMode.PoissonMean => $"n de Poisson con media {N(p.Count)}",
                _ => "λ(u) = valor del ráster por " + unit + "² (como rpoispp(Z))",
            },
            _ => $"Cox log-gaussiano: λ = {N(p.Intensity)} por {unit}², σ² = {N(p.Sigma2)}, α = {N(p.Scale)} {unit}",
        };
    }

    /// <summary>Qué tipo de patrón produce el modelo, en lenguaje simple.</summary>
    public static string Character(ParametricSpec p) => p.Model switch
    {
        ParametricModel.Poisson => "aleatorio (CSR): los puntos son independientes",
        ParametricModel.RasterPoisson => "inhomogéneo: puntos independientes, más densos donde el ráster es alto (sin interacción entre ellos)",
        ParametricModel.Geyer when p.Gamma > 1 => "agregado: cada punto atrae a sus vecinos hasta r",
        ParametricModel.Geyer when p.Gamma < 1 => "regular: cada punto repele a sus vecinos hasta r",
        ParametricModel.Strauss or ParametricModel.HardCore or ParametricModel.StraussHardCore or ParametricModel.Geyer => "regular: los puntos se repelen",
        _ => "agregado: los puntos forman cúmulos o zonas más densas",
    };
}
