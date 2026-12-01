using PointPatterns.Interaction;

namespace PointPatterns.Models;

/// <summary>
/// Envolventes de bondad de ajuste de un modelo de Gibbs o de Cox: se simula el modelo ajustado y se compara la
/// función L del patrón observado con la de las simulaciones (envelope(fit, Lest) de spatstat). Si el modelo tiene
/// tendencia, se usa la L inhomogénea con la intensidad de un Poisson con esa misma tendencia ajustado a cada
/// patrón (al observado y a cada simulado), así las dos curvas se calculan igual. La referencia es la media de las
/// simulaciones: la L teórica del modelo no tiene fórmula en los de Gibbs.
/// </summary>
public static class ProcessEnvelopes
{
    /// <summary>La tendencia que se usa para la L inhomogénea (sin marcas), o null si la L es homogénea.</summary>
    public static PoissonModelSpec? EffectiveTrend(PoissonModelSpec? trend)
    {
        if (trend == null) return null;
        var t = trend with { Multitype = false, TypeInteraction = false };
        return t.IsHomogeneous ? null : t;
    }

    /// <summary>L (homogénea o inhomogénea) de un patrón, con corrección isotrópica.</summary>
    public static SummaryFunction LFunction(PointPattern x, PoissonModelSpec? trend, IReadOnlyDictionary<string, Covariate>? covariates,
                                            SummaryFunctionOptions options, CancellationToken cancel = default)
    {
        var t = EffectiveTrend(trend);
        if (t == null) return SummaryFunctions.Compute(FunctionKind.L, x, options);
        var fit = PoissonModel.Fit(x, t, covariates, null, cancel);
        var lam = ModelEnvelopes.IntensityAt(fit, x.Points);
        if (lam.Any(v => !(v > 0) || double.IsInfinity(v))) throw new InvalidOperationException("La intensidad de la tendencia no es positiva en todos los puntos.");
        return InhomogeneousFunctions.Compute(FunctionKind.L, x, lam, options);
    }

    public static EnvelopeResult Compute(IPointProcessModel model, SummaryFunction observed, PoissonModelSpec? trend,
                                         IReadOnlyDictionary<string, Covariate>? covariates, SummaryFunctionOptions functionOptions,
                                         EnvelopeOptions options, CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        const EdgeCorrectionKind corr = EdgeCorrectionKind.Isotropic;
        var fo = functionOptions with { R = observed.R, RMax = null, Corrections = new[] { corr } };
        int total = ModelEnvelopes.SimulationCount(options);
        var nan = Enumerable.Repeat(double.NaN, observed.R.Length).ToArray();
        var all = Envelopes.Simulate(rng => new PointPattern(model.Simulate(rng).Points, model.Window), y =>
        {
            if (y.Count < 3) return nan;
            try { return LFunction(y, trend, covariates, fo, cancel)[corr]; }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return nan; }
        }, options with { Simulations = total }, cancel, progress);
        var sims = all.Take(options.Simulations).ToArray();
        var meanSims = all.Skip(options.Simulations).ToArray();
        return Envelopes.FromSimulations(observed.R, observed[corr], observed.Theo, sims, options, useTheory: false,
                                         meanSims.Length > 0 ? meanSims : null);
    }

    /// <summary>
    /// Envolvente de G, F (o cualquier función homogénea) bajo el modelo ajustado: se simula el modelo (Poisson, Gibbs o
    /// Cox) y se compara la función del patrón observado con la de los simulados, con la corrección preferida de la
    /// función (Kaplan-Meier para G y F), como envelope(fit, Gest) de spatstat. La referencia es la media de las
    /// simulaciones.
    /// </summary>
    public static (SummaryFunction Observed, EnvelopeResult Envelope) Function(IPointProcessModel model, PointPattern x, FunctionKind kind,
                                                                              SummaryFunctionOptions functionOptions, EnvelopeOptions options,
                                                                              CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        var observed = SummaryFunctions.Compute(kind, x, functionOptions);
        var corr = observed.Preferred;
        var env = Envelopes.Simulated(observed, corr, functionOptions, options,
                                      rng => new PointPattern(model.Simulate(rng).Points, model.Window), cancel, progress);
        return (observed, env);
    }
}
