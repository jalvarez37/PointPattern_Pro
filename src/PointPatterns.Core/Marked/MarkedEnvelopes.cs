using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Interaction;

namespace PointPatterns.Marked;

/// <summary>Hipótesis nula de las envolventes de patrones marcados.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MarkedNullModel
{
    /// <summary>
    /// Etiquetado aleatorio: las ubicaciones quedan fijas y las marcas se permutan entre ellas. Pregunta si los
    /// tipos se reparten al azar entre los puntos existentes, sin suponer nada sobre el patrón conjunto.
    /// </summary>
    RandomLabelling,
    /// <summary>CSR independiente (CSRI): cada tipo es un proceso de Poisson homogéneo, independiente de los demás.</summary>
    IndependentCsr,
}

/// <summary>Envolventes Monte Carlo de las funciones de patrones marcados, sobre el motor de envolventes de la fase 2.</summary>
public static class MarkedEnvelopes
{
    /// <summary>
    /// Simulaciones que hacen falta: con etiquetado aleatorio la envolvente global, igual que spatstat
    /// (use.theory = FALSE), usa un segundo grupo de simulaciones para estimar la media.
    /// </summary>
    public static int SimulationCount(EnvelopeOptions options, MarkedNullModel model, CrossFunctionKind kind) =>
        UsesTheory(model, kind) || options.Type != EnvelopeType.Global ? options.Simulations : 2 * options.Simulations;

    /// <summary>
    /// La referencia es la teórica solo bajo CSRI y para K, L, g y G. Bajo etiquetado aleatorio la función esperada
    /// no es πr² (depende del patrón conjunto) y se usa la media de las simulaciones; p_ij tampoco tiene una
    /// teórica exacta con número de puntos aleatorio.
    /// </summary>
    public static bool UsesTheory(MarkedNullModel model, CrossFunctionKind kind) =>
        model == MarkedNullModel.IndependentCsr && kind != CrossFunctionKind.MarkConnect;

    /// <summary>Simulador del modelo nulo.</summary>
    public static Func<Random, MarkedPattern> Simulator(MarkedPattern x, MarkedNullModel model, bool fixedCount)
    {
        if (model == MarkedNullModel.RandomLabelling) return rng => x.Relabel(rng);
        var w = x.Window;
        return rng =>
        {
            var pts = new List<Point2D>();
            var marks = new List<int>();
            for (int t = 0; t < x.TypeCount; t++)
            {
                int n = fixedCount ? x.Counts[t] : Envelopes.Poisson(rng, x.Counts[t]);
                pts.AddRange(Envelopes.UniformPoints(w, n, rng));
                for (int k = 0; k < n; k++) marks.Add(t);
            }
            return new MarkedPattern(new PointPattern(pts, w), marks, x.Types);
        };
    }

    /// <summary>
    /// Envolvente de una función de patrones marcados: simula el modelo nulo, evalúa la misma función con la
    /// misma malla de r y la misma corrección y arma la envolvente.
    /// </summary>
    public static EnvelopeResult Compute(CrossFunctionKind kind, MarkedPattern x, int i, int j, SummaryFunction observed,
                                         EdgeCorrectionKind correction, CrossFunctionOptions functionOptions, EnvelopeOptions options,
                                         MarkedNullModel model, CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        var fo = functionOptions with { R = observed.R, RMax = null, Corrections = new[] { correction } };
        // En el etiquetado aleatorio los pares y sus pesos de borde son los mismos en todas las simulaciones.
        MarkedPairCache? cache = null;
        if (model == MarkedNullModel.RandomLabelling && CrossFunctions.BaseKind(kind) != FunctionKind.G)
        {
            var breaks = DistanceBreaks.FromR(observed.R);
            cache = MarkedPairCache.Build(x.Pattern, CrossFunctions.PairRange(kind, x, i, j, fo, breaks));
        }

        int total = SimulationCount(options, model, kind);
        var all = Envelopes.Simulate(Simulator(x, model, options.FixedCount),
            y => Statistic(kind, y, i, j, fo, correction, cache), options with { Simulations = total }, cancel, progress);
        bool theory = UsesTheory(model, kind);
        var sims = all.Take(options.Simulations).ToArray();
        var meanSims = all.Skip(options.Simulations).ToArray();
        return Envelopes.FromSimulations(observed.R, observed[correction], observed.Theo, sims, options, theory,
                                         meanSims.Length > 0 ? meanSims : null);
    }

    /// <summary>Valores de la función en un patrón simulado; NaN si falta algún tipo.</summary>
    private static double[] Statistic(CrossFunctionKind kind, MarkedPattern y, int i, int j, CrossFunctionOptions fo,
                                      EdgeCorrectionKind correction, MarkedPairCache? cache)
    {
        bool ok = y.Counts[i] > 0 && (CrossFunctions.IsDot(kind) ? y.Count >= 2 : y.Counts[j] > 0);
        if (!ok) return Enumerable.Repeat(double.NaN, fo.R!.Length).ToArray();
        return CrossFunctions.Compute(kind, y, i, j, fo, cache)[correction];
    }
}
