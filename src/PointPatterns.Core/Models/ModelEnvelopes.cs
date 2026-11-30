using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Marked;

namespace PointPatterns.Models;

/// <summary>
/// Envolventes de un modelo de Poisson ajustado: se simula el modelo, se vuelve a ajustar a cada patrón
/// simulado (así la envolvente incluye el error de estimar λ) y se calcula la misma función inhomogénea con la
/// λ̂ de cada ajuste (envelope(fit, Linhom) de spatstat con update = TRUE). Si el patrón observado queda
/// dentro, la variación de la intensidad explicada por el modelo basta para describir los datos; si queda por
/// encima, hay agregación que el modelo de Poisson no explica (candidato a un modelo de Cox, fase 5); por
/// debajo, inhibición (candidato a Gibbs).
/// </summary>
public static class ModelEnvelopes
{
    /// <summary>La referencia es la media de las simulaciones (use.theory = FALSE): la global usa un segundo grupo para estimarla.</summary>
    public static int SimulationCount(EnvelopeOptions options) =>
        options.Type == EnvelopeType.Global ? 2 * options.Simulations : options.Simulations;

    /// <summary>Patrón simulado del modelo (con sus marcas si es multitipo).</summary>
    public static (PointPattern Pattern, MarkedPattern? Marked) SimulatePattern(PoissonModel model, Random rng, double[]? bounds = null)
    {
        var (pts, marks) = model.Simulate(rng, bounds);
        var y = new PointPattern(pts, model.Window);
        return (y, model.IsMultitype ? new MarkedPattern(y, marks, model.Types!) : null);
    }

    /// <summary>λ̂ total del modelo en los puntos de un patrón.</summary>
    public static double[] IntensityAt(PoissonModel model, IReadOnlyList<Point2D> points)
    {
        var l = new double[points.Count];
        Parallel.For(0, l.Length, i => l[i] = model.TotalIntensity(points[i]));
        return l;
    }

    /// <summary>Función inhomogénea del patrón observado con la λ̂ del modelo.</summary>
    public static SummaryFunction Observed(PoissonModel model, PointPattern x, FunctionKind kind, SummaryFunctionOptions options, bool renormalise = true) =>
        InhomogeneousFunctions.Compute(kind, x, IntensityAt(model, x.Points), options, renormalise);

    /// <summary>Envolvente de la función inhomogénea bajo el modelo ajustado.</summary>
    public static EnvelopeResult Compute(PoissonModel model, SummaryFunction observed, EdgeCorrectionKind correction, SummaryFunctionOptions functionOptions,
                                         EnvelopeOptions options, bool refit = true, bool renormalise = true,
                                         CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        var fo = functionOptions with { R = observed.R, RMax = null, Corrections = new[] { correction } };
        var bounds = model.IntensityBounds();
        int nd = model.Quadrature.DummyGrid > 0 ? model.Quadrature.DummyGrid : Quadrature.DefaultGrid(model.Summary.DataCount);
        int total = SimulationCount(options);
        var nan = Enumerable.Repeat(double.NaN, observed.R.Length).ToArray();
        var all = Envelopes.Simulate(rng => SimulatePattern(model, rng, bounds), sim =>
        {
            var (y, ym) = sim;
            if (y.Count < 3) return nan;
            try
            {
                var fit = !refit ? model
                    : ym != null ? PoissonModel.Fit(ym, model.Spec, model.CovariateSet, nd, cancel)
                    : PoissonModel.Fit(y, model.Spec, model.CovariateSet, nd, cancel);
                var lam = IntensityAt(fit, y.Points);
                if (lam.Any(v => !(v > 0) || double.IsInfinity(v))) return nan;
                return InhomogeneousFunctions.Compute(observed.Kind, y, lam, fo, renormalise)[correction];
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return nan; }
        }, options with { Simulations = total }, cancel, progress);
        var sims = all.Take(options.Simulations).ToArray();
        var meanSims = all.Skip(options.Simulations).ToArray();
        return Envelopes.FromSimulations(observed.R, observed[correction], observed.Theo, sims, options, useTheory: false,
                                         meanSims.Length > 0 ? meanSims : null);
    }
}
