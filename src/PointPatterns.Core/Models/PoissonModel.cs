using System.Text.Json.Serialization;
using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Marked;
using PointPatterns.Statistics;

namespace PointPatterns.Models;

/// <summary>Un coeficiente estimado con su error estándar, test de Wald e intervalo de confianza al 95 %.</summary>
public sealed record CoefficientEstimate(string Name, string Group, double Estimate, double StdError, double Z, double PValue,
                                         double Lower, double Upper)
{
    /// <summary>e^β: factor por el que se multiplica la intensidad por cada unidad de la columna.</summary>
    public double Ratio => Math.Exp(Estimate);
}

/// <summary>Resumen serializable de un ajuste (lo que se guarda, se informa y se compara).</summary>
public sealed record PoissonFitSummary
{
    public required string Formula { get; init; }
    public required PoissonModelSpec Spec { get; init; }
    public required CoefficientEstimate[] Coefficients { get; init; }
    /// <summary>Matriz de covarianza de los coeficientes (inversa de la información de Fisher).</summary>
    public required double[][] Covariance { get; init; }
    /// <summary>Log-verosimilitud maximizada (aproximación de Berman-Turner: Σ log λ(xᵢ) − Σ wⱼ λ(uⱼ)).</summary>
    public required double LogLikelihood { get; init; }
    public int Parameters => Coefficients.Length;
    /// <summary>
    /// AIC = −2 log L + 2p. En los modelos de Gibbs, log L es la log-pseudoverosimilitud y la penalización es la
    /// de Takeuchi, tr(A₁⁻¹Σ) (<see cref="AicPenalty"/>), como AIC.ppm de spatstat.
    /// </summary>
    public double Aic => -2 * LogLikelihood + 2 * (AicPenalty ?? Parameters);
    /// <summary>Penalización del AIC si no es el número de parámetros (modelos de Gibbs: Takeuchi).</summary>
    public double? AicPenalty { get; init; }
    /// <summary>Interacción de un modelo de Gibbs (null en los de Poisson).</summary>
    public string? Interaction { get; init; }
    /// <summary>Distancia de la corrección de borde de la pseudoverosimilitud (0 sin corrección).</summary>
    public double BorderDistance { get; init; }
    /// <summary>Verdadero si log L es una log-pseudoverosimilitud (modelo de Gibbs).</summary>
    public bool IsPseudoLikelihood => Interaction != null;
    public required bool Converged { get; init; }
    public required int Iterations { get; init; }
    /// <summary>Puntos de datos del patrón.</summary>
    public required int DataCount { get; init; }
    /// <summary>Puntos de datos usados (los demás tienen alguna covariable sin valor).</summary>
    public required int DataUsed { get; init; }
    public required int QuadratureCount { get; init; }
    /// <summary>Puntos ficticios descartados por covariables sin valor.</summary>
    public required int DummyDropped { get; init; }
    /// <summary>Fracción del área de la ventana (peso de cuadratura) con covariables sin valor.</summary>
    public required double AreaDroppedFraction { get; init; }
    public required int DummyGrid { get; init; }
    public required double WindowArea { get; init; }
    public string[]? Types { get; init; }
    public int[]? TypeCounts { get; init; }
    public required string[] CovariateDescriptions { get; init; }
    /// <summary>
    /// Coordenadas en que entran x, y en la tendencia (null sin tendencia). Los coeficientes de x, y y el intercepto
    /// están en ese sistema; <see cref="OriginalCoefficients"/> los da en coordenadas originales, como spatstat.
    /// </summary>
    public TrendFrame? TrendFrame { get; init; }
    /// <summary>Coeficientes en coordenadas originales (null sin tendencia, porque coinciden con <see cref="Coefficients"/>).</summary>
    public CoefficientEstimate[]? OriginalCoefficients { get; init; }
    /// <summary>Mayor coeficiente estandarizado (|β|·desvío de la columna): valores enormes indican separación o un modelo degenerado.</summary>
    public double MaxStandardizedCoefficient { get; init; }
    public double RawResidualTotal { get; init; }
    public double PearsonResidualTotal { get; init; }
    /// <summary>Puntos de datos sin valor de alguna covariable, por covariable y causa (null sin covariables).</summary>
    public CovariateCoverage? Coverage { get; init; }
    /// <summary>
    /// Puntos de datos con valor de todas las covariables pero cuyo término no es finito (por ejemplo log(z) con z ≤ 0):
    /// también quedan fuera del ajuste.
    /// </summary>
    public int DataInvalidTerm { get; init; }
}

/// <summary>Comparación de dos modelos anidados por razón de verosimilitudes.</summary>
public sealed record LikelihoodRatioTest(string Reduced, string Full, double Deviance, int Df, double PValue, double DeltaAic);

/// <summary>Contraste χ² de cuadrantes del modelo ajustado (quadrat.test de spatstat sobre un ppm).</summary>
public sealed record ModelQuadratTest(int Columns, int Rows, int[] Observed, double[] Expected, Envelope[] Tiles, double ChiSquared, int Df,
                                      double PValue, int SmallExpected);

/// <summary>Gráfico de variable al acecho (lurking variable plot): residuo crudo acumulado frente a una covariable.</summary>
/// <summary>Efecto de una covariable: λ̂(z) con su error estándar y la banda λ̂ ± 2·EE (effectfun de spatstat).</summary>
public sealed record EffectResult(string Covariate, double[] Z, double[] Lambda, double[] StdError, double[] Lower, double[] Upper,
                                  IReadOnlyDictionary<string, double> FixedValues, string? Type);

public sealed record LurkingResult(string Covariate, double[] Value, double[] Empirical, double[] Sd, double MaxAbsRatio, double AtValue);

/// <summary>
/// Modelo de Poisson log-lineal ajustado por máxima verosimilitud con la cuadratura de Berman-Turner y
/// mínimos cuadrados iterativamente reponderados (Baddeley y Turner 2000; Baddeley, Rubak y Turner 2015,
/// cap. 9). Sin covariables es el Poisson homogéneo: λ = n/|W|.
/// </summary>
public sealed class PoissonModel : IPointProcessModel
{
    private PoissonModel(Design design, Quadrature q, double[] beta, double[,] cov, PoissonFitSummary summary,
                         bool[] used, double[][] rows, double[] lambda, Window window, IReadOnlyDictionary<string, Covariate> covariates)
    {
        Design = design;
        Quadrature = q;
        Beta = beta;
        CovarianceMatrix = cov;
        Summary = summary;
        Used = used;
        Rows = rows;
        FittedAtQuadrature = lambda;
        Window = window;
        CovariateSet = covariates;
    }

    internal Design Design { get; }
    public Quadrature Quadrature { get; }
    /// <summary>
    /// Coeficientes β en la escala original de las covariables; los de la tendencia en x, y (y el intercepto) en las
    /// coordenadas centradas y reescaladas de <see cref="PoissonFitSummary.TrendFrame"/>.
    /// </summary>
    public double[] Beta { get; }
    internal double[,] CovarianceMatrix { get; }
    public PoissonFitSummary Summary { get; }
    public PoissonModelSpec Spec => Design.Spec;
    public Window Window { get; }
    internal IReadOnlyDictionary<string, Covariate> CovariateSet { get; }
    /// <summary>Puntos de cuadratura usados en el ajuste (covariables definidas).</summary>
    internal bool[] Used { get; }
    internal double[][] Rows { get; }
    /// <summary>λ̂ en cada punto de cuadratura (NaN en los no usados).</summary>
    public double[] FittedAtQuadrature { get; }
    public bool IsMultitype => Spec.Multitype;
    public string Name => ModelReport.ModelName(Spec);
    public string Formula => Summary.Formula;
    private double[]? _bounds;
    (List<Point2D> Points, List<int> Marks) IPointProcessModel.Simulate(Random rng) => Simulate(rng, _bounds ??= IntensityBounds());
    public string[]? Types => Design.Types;
    public int TypeCount => Design.Types?.Length ?? 1;

    #region Ajuste

    /// <summary>Ajusta el modelo a un patrón sin marcas con la cuadratura por defecto (o una grilla nd × nd).</summary>
    public static PoissonModel Fit(PointPattern x, PoissonModelSpec spec, IReadOnlyDictionary<string, Covariate>? covariates = null,
                                   int? dummyGrid = null, CancellationToken cancel = default)
    {
        if (spec.Multitype) throw new ArgumentException("El modelo multitipo necesita un patrón marcado.");
        return Fit(Quadrature.Build(x, dummyGrid), x.Count, x.Window, spec, covariates, null, null, cancel);
    }

    /// <summary>Ajusta el modelo a un patrón marcado (multitipo si <see cref="PoissonModelSpec.Multitype"/>).</summary>
    public static PoissonModel Fit(MarkedPattern x, PoissonModelSpec spec, IReadOnlyDictionary<string, Covariate>? covariates = null,
                                   int? dummyGrid = null, CancellationToken cancel = default)
    {
        if (!spec.Multitype) return Fit(x.Pattern, spec, covariates, dummyGrid, cancel);
        return Fit(Quadrature.Build(x, dummyGrid), x.Count, x.Window, spec, covariates, x.Types, x.Counts, cancel);
    }

    /// <summary>Ajusta el modelo con un esquema de cuadratura dado.</summary>
    public static PoissonModel Fit(Quadrature q, int dataCount, Window window, PoissonModelSpec spec,
                                   IReadOnlyDictionary<string, Covariate>? covariates, IReadOnlyList<string>? types, IReadOnlyList<int>? typeCounts,
                                   CancellationToken cancel = default)
    {
        covariates ??= new Dictionary<string, Covariate>();
        var design = new Design(spec, covariates, spec.Multitype ? types : null, TrendFrame.For(window));
        int n = q.Count, p = design.P;

        // Filas del diseño en cada punto de cuadratura; se descartan las que tienen covariables sin valor.
        var rows = new double[n][];
        var used = new bool[n];
        Parallel.For(0, n, new ParallelOptions { CancellationToken = cancel }, j =>
        {
            var z = design.CovariateValues(q.Points[j]);
            var row = new double[p];
            if (design.Row(q.Points[j], q.Marks[j], z, row))
            {
                rows[j] = row;
                used[j] = true;
            }
        });
        int dataUsed = 0, dummyDropped = 0;
        double wTotal = 0, wDropped = 0;
        for (int j = 0; j < n; j++)
        {
            wTotal += q.Weights[j];
            if (!used[j]) wDropped += q.Weights[j];
            if (q.IsData[j]) { if (used[j]) dataUsed++; }
            else if (!used[j]) dummyDropped++;
        }
        var coverage = design.Covariates.Length == 0 ? null : CovariateCoverage.Check(q.DataPoints(), design.Covariates);
        int invalidTerm = Enumerable.Range(0, n).Count(j => q.IsData[j] && !used[j]) - (coverage?.MissingAny ?? 0);
        if (dataUsed == 0)
            throw new InvalidOperationException("Ningún punto de datos tiene valores de todas las covariables (¿los rásteres cubren la ventana?)" +
                                                (coverage is { IsComplete: false } ? ": " + coverage.Detail() + "." : "."));
        if (dataUsed <= p) throw new InvalidOperationException($"El modelo tiene {p} parámetros y solo {dataUsed} puntos con covariables: simplifíquelo.");

        var (beta, cov, logL, iters, converged, maxStd) = Irls(q.Weights, q.IsData, rows, used, p, design.Columns.Select(c => c.Name).ToArray(), cancel);

        var lambda = new double[n];
        for (int j = 0; j < n; j++) lambda[j] = used[j] ? Math.Exp(Dot(beta, rows[j])) : double.NaN;

        double raw = 0, pearson = 0;
        for (int j = 0; j < n; j++)
        {
            if (!used[j]) continue;
            double l = lambda[j];
            raw -= q.Weights[j] * l;
            pearson -= q.Weights[j] * Math.Sqrt(l);
            if (q.IsData[j])
            {
                raw += 1;
                pearson += 1 / Math.Sqrt(l);
            }
        }

        var names = design.Columns.Select(c => c.Name).ToArray();
        var groups = design.Columns.Select(c => c.Group).ToArray();
        var covJagged = Enumerable.Range(0, p).Select(i => Enumerable.Range(0, p).Select(k => cov[i, k]).ToArray()).ToArray();
        var coefs = Estimates(names, groups, beta, covJagged);
        CoefficientEstimate[]? original = null;
        if (design.Frame != null)
        {
            var (b0, c0) = design.ToOriginal(beta, covJagged);
            original = Estimates(names, groups, b0, c0);
        }

        var summary = new PoissonFitSummary
        {
            Formula = spec.Formula,
            Spec = spec,
            Coefficients = coefs,
            Covariance = covJagged,
            LogLikelihood = logL,
            Converged = converged,
            Iterations = iters,
            DataCount = dataCount,
            DataUsed = dataUsed,
            QuadratureCount = n,
            DummyDropped = dummyDropped,
            AreaDroppedFraction = wTotal > 0 ? wDropped / wTotal : 0,
            DummyGrid = q.DummyGrid,
            WindowArea = window.Area,
            Types = spec.Multitype ? types?.ToArray() : null,
            TypeCounts = spec.Multitype ? typeCounts?.ToArray() : null,
            CovariateDescriptions = design.Covariates.Select(c => $"{c.Name}: {c.Description}").ToArray(),
            TrendFrame = design.Frame,
            OriginalCoefficients = original,
            MaxStandardizedCoefficient = maxStd,
            RawResidualTotal = raw,
            PearsonResidualTotal = pearson,
            Coverage = coverage,
            DataInvalidTerm = Math.Max(0, invalidTerm),
        };
        return new PoissonModel(design, q, beta, cov, summary, used, rows, lambda, window, covariates);
    }

    /// <summary>Estimaciones con test de Wald e IC al 95 % (EE NaN si el coeficiente está fijo en −∞).</summary>
    internal static CoefficientEstimate[] Estimates(string[] names, string[] groups, double[] beta, double[][] cov)
    {
        var coefs = new CoefficientEstimate[beta.Length];
        for (int c = 0; c < beta.Length; c++)
        {
            double se = Math.Sqrt(Math.Max(cov[c][c], 0));
            if (double.IsNegativeInfinity(beta[c]) || double.IsNaN(cov[c][c])) se = double.NaN;
            double zv = beta[c] / se;
            double pv = double.IsFinite(zv) ? 2 * SpecialFunctions.NormalCdf(-Math.Abs(zv)) : double.NaN;
            coefs[c] = new CoefficientEstimate(names[c], groups[c], beta[c], se, zv, pv,
                                               beta[c] - 1.959963984540054 * se, beta[c] + 1.959963984540054 * se);
        }
        return coefs;
    }

    /// <summary>
    /// Coeficientes y covarianza en coordenadas originales (como ppm de spatstat). Sin tendencia en x, y coinciden con
    /// <see cref="Beta"/>; con tendencia, el ajuste usa x, y centradas y reescaladas (<see cref="TrendFrame"/>) y aquí se
    /// pasan a la base de X, Y.
    /// </summary>
    public (double[] Beta, double[][] Cov) OriginalCoordinateCoefficients() =>
        Design.ToOriginal(Beta, Summary.Covariance);

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    /// <summary>
    /// Newton-Raphson (equivalente a IRLS con enlace logarítmico) sobre columnas estandarizadas, con reducción
    /// del paso si la verosimilitud baja. Devuelve β y su covarianza en la escala original.
    /// </summary>
    internal static (double[] Beta, double[,] Cov, double LogL, int Iterations, bool Converged, double MaxStd) Irls(
        double[] weights, bool[] isData, double[][] rows, bool[] used, int p, string[] names, CancellationToken cancel)
    {
        int n = weights.Length;
        var idx = Enumerable.Range(0, n).Where(j => used[j]).ToArray();
        int m = idx.Length;

        // Estandarización de las columnas (salvo el intercepto) para un sistema bien condicionado.
        var mean = new double[p];
        var sd = new double[p];
        sd[0] = 1;
        for (int c = 1; c < p; c++)
        {
            double s = 0, s2 = 0;
            foreach (int j in idx) { s += rows[j][c]; }
            double mu = s / m;
            foreach (int j in idx) { double d = rows[j][c] - mu; s2 += d * d; }
            double sdev = Math.Sqrt(s2 / m);
            if (!(sdev > 0))
                throw new InvalidOperationException($"La columna «{names[c]}» es constante en la ventana: no se puede estimar su efecto.");
            mean[c] = mu;
            sd[c] = sdev;
        }
        var xs = new double[m][];
        var w = new double[m];
        var y = new bool[m];
        for (int a = 0; a < m; a++)
        {
            int j = idx[a];
            var row = new double[p];
            row[0] = 1;
            for (int c = 1; c < p; c++) row[c] = (rows[j][c] - mean[c]) / sd[c];
            xs[a] = row;
            w[a] = weights[j];
            y[a] = isData[j];
        }
        int nData = y.Count(v => v);
        double wSum = w.Sum();

        var beta = new double[p];
        beta[0] = Math.Log(nData / wSum);

        double LogL(double[] b, double[] eta)
        {
            double s = 0;
            for (int a = 0; a < m; a++)
            {
                double e = Dot(b, xs[a]);
                eta[a] = e;
                if (y[a]) s += e;
                s -= w[a] * Math.Exp(Math.Min(e, 700));
            }
            return s;
        }

        var etaBuf = new double[m];
        double ll = LogL(beta, etaBuf);
        bool converged = false;
        int iter = 0;
        double[,] chol = new double[p, p];
        for (iter = 1; iter <= 100; iter++)
        {
            cancel.ThrowIfCancellationRequested();
            var (grad, hess) = GradHess(xs, w, y, etaBuf, p);
            if (!SymmetricMatrix.TryCholesky(hess, out chol))
                throw new InvalidOperationException("Las columnas del modelo son colineales (o una covariable casi no varía): quite alguna covariable o término.");
            var step = SymmetricMatrix.Solve(chol, grad);
            double t = 1;
            double newLl = double.NegativeInfinity;
            var nb = new double[p];
            var newEta = new double[m];
            for (int half = 0; half < 40; half++)
            {
                for (int c = 0; c < p; c++) nb[c] = beta[c] + t * step[c];
                newLl = LogL(nb, newEta);
                if (newLl >= ll - 1e-12 * Math.Abs(ll)) break;
                t /= 2;
            }
            double change = newLl - ll;
            beta = nb;
            etaBuf = newEta;
            double maxStep = step.Max(Math.Abs) * t;
            ll = newLl;
            if (Math.Abs(change) < 1e-11 * (Math.Abs(ll) + 1) && maxStep < 1e-7)
            {
                converged = true;
                break;
            }
        }
        // Información de Fisher en el óptimo.
        var (_, h) = GradHess(xs, w, y, etaBuf, p);
        if (!SymmetricMatrix.TryCholesky(h, out chol))
            throw new InvalidOperationException("La matriz de información es singular: el modelo no es identificable con estos datos.");
        var covS = SymmetricMatrix.Inverse(chol);

        // Vuelta a la escala original: β_raw = A·β_s.
        var a0 = new double[p, p];
        a0[0, 0] = 1;
        for (int c = 1; c < p; c++)
        {
            a0[0, c] = -mean[c] / sd[c];
            a0[c, c] = 1 / sd[c];
        }
        var raw = new double[p];
        for (int i = 0; i < p; i++)
            for (int k = 0; k < p; k++) raw[i] += a0[i, k] * beta[k];
        var cov = new double[p, p];
        for (int i = 0; i < p; i++)
            for (int k = 0; k < p; k++)
            {
                double s = 0;
                for (int u = 0; u < p; u++)
                {
                    if (a0[i, u] == 0) continue;
                    for (int v = 0; v < p; v++) s += a0[i, u] * covS[u, v] * a0[k, v];
                }
                cov[i, k] = s;
            }
        double maxStd = 0;
        for (int c = 1; c < p; c++) maxStd = Math.Max(maxStd, Math.Abs(beta[c]));
        return (raw, cov, ll, Math.Min(iter, 100), converged, maxStd);
    }

    private static (double[] Grad, double[,] Hess) GradHess(double[][] xs, double[] w, bool[] y, double[] eta, int p)
    {
        int m = xs.Length;
        int chunks = Math.Max(1, Math.Min(Environment.ProcessorCount, m / 2000));
        var grads = new double[chunks][];
        var hesses = new double[chunks][,];
        Parallel.For(0, chunks, ch =>
        {
            var g = new double[p];
            var h = new double[p, p];
            int from = (int)((long)m * ch / chunks), to = (int)((long)m * (ch + 1) / chunks);
            for (int a = from; a < to; a++)
            {
                double mu = w[a] * Math.Exp(Math.Min(eta[a], 700));
                var x = xs[a];
                double r = (y[a] ? 1 : 0) - mu;
                for (int i = 0; i < p; i++)
                {
                    g[i] += x[i] * r;
                    double xm = x[i] * mu;
                    for (int k = 0; k <= i; k++) h[i, k] += xm * x[k];
                }
            }
            grads[ch] = g;
            hesses[ch] = h;
        });
        var grad = new double[p];
        var hess = new double[p, p];
        for (int ch = 0; ch < chunks; ch++)
            for (int i = 0; i < p; i++)
            {
                grad[i] += grads[ch][i];
                for (int k = 0; k <= i; k++) hess[i, k] += hesses[ch][i, k];
            }
        for (int i = 0; i < p; i++)
            for (int k = 0; k < i; k++) hess[k, i] = hess[i, k];
        return (grad, hess);
    }

    /// <summary>El mismo esquema de cuadratura y covariables con otra especificación (para comparar modelos anidados).</summary>
    public PoissonModel Refit(PoissonModelSpec spec, CancellationToken cancel = default) =>
        Fit(Quadrature, Summary.DataCount, Window, spec, CovariateSet, Summary.Types ?? Types, Summary.TypeCounts, cancel);

    #endregion

    #region Predicción

    /// <summary>Intensidad ajustada λ̂(u) del tipo <paramref name="type"/>; NaN donde alguna covariable no tiene valor.</summary>
    public double Intensity(Point2D u, int type = 0)
    {
        var z = Design.CovariateValues(u);
        var row = new double[Design.P];
        return Design.Row(u, type, z, row) ? Math.Exp(Dot(Beta, row)) : double.NaN;
    }

    /// <summary>Intensidad total Σ_k λ̂_k(u) (igual a λ̂(u) sin marcas).</summary>
    public double TotalIntensity(Point2D u)
    {
        if (!IsMultitype) return Intensity(u);
        var z = Design.CovariateValues(u);
        var row = new double[Design.P];
        double s = 0;
        for (int k = 0; k < TypeCount; k++)
        {
            if (!Design.Row(u, k, z, row)) return double.NaN;
            s += Math.Exp(Dot(Beta, row));
        }
        return s;
    }

    /// <summary>
    /// Superficie de intensidad ajustada en una grilla de celdas cuadradas (NaN fuera de W o sin covariables).
    /// <paramref name="type"/> = −1 da la intensidad total.
    /// </summary>
    public DensityGrid IntensityGrid(double cellSize, int type = -1, CancellationToken cancel = default)
    {
        var b = Window.Bounds;
        int nx = Math.Max(1, (int)Math.Ceiling(b.Width / cellSize));
        int ny = Math.Max(1, (int)Math.Ceiling(b.Height / cellSize));
        var ext = new Envelope(b.MinX, b.MinY, b.MinX + nx * cellSize, b.MinY + ny * cellSize);
        var values = new double[nx * ny];
        Parallel.For(0, ny, new ParallelOptions { CancellationToken = cancel }, r =>
        {
            for (int c = 0; c < nx; c++)
            {
                var u = new Point2D(ext.MinX + (c + 0.5) * cellSize, ext.MinY + (r + 0.5) * cellSize);
                values[r * nx + c] = !Window.Contains(u) ? double.NaN : type < 0 ? TotalIntensity(u) : Intensity(u, type);
            }
        });
        return new DensityGrid(ext, nx, ny, values);
    }

    /// <summary>
    /// Efecto de una covariable (effectfun(fit, "Z", se.fit = TRUE) de spatstat): λ̂ en una secuencia de
    /// <paramref name="nvalues"/> valores de Z que cubre su rango, con las demás covariables fijas, y su error estándar
    /// por el método delta, EE(λ̂) = λ̂·√(mᵀ V m). La banda es λ̂ ± 2·EE, como spatstat.
    /// </summary>
    /// <param name="fixedValues">Valor de las demás covariables; las que falten se fijan en su media en la ventana
    /// (spatstat exige darlas).</param>
    /// <param name="range">Rango de Z; por defecto, el del ráster completo o el de Z en los puntos de cuadratura.</param>
    /// <param name="location">Lugar para los términos de tendencia en x, y (por defecto, el centro de masa de W).</param>
    public EffectResult Effect(string covariate, IReadOnlyDictionary<string, double>? fixedValues = null, int nvalues = 256, int type = 0,
                               (double Min, double Max)? range = null, Point2D? location = null)
    {
        int idx = Array.IndexOf(Design.CovariateOrder, covariate);
        if (idx < 0) throw new ArgumentException($"La covariable «{covariate}» no está en el modelo.");
        if (nvalues < 2) throw new ArgumentException("Se necesitan al menos 2 valores.");
        var q = Quadrature;
        var cov = Design.Covariates;
        // Medias de las covariables (y de x, y) en la ventana, ponderadas por los pesos de cuadratura.
        var mean = new double[cov.Length];
        double sw = 0, sx = 0, sy = 0;
        double zmin = double.PositiveInfinity, zmax = double.NegativeInfinity;
        for (int j = 0; j < q.Count; j++)
        {
            if (!Used[j] || (IsMultitype && q.Marks[j] != 0)) continue;
            var zj = Design.CovariateValues(q.Points[j]);
            double w = q.Weights[j];
            sw += w;
            sx += w * q.Points[j].X;
            sy += w * q.Points[j].Y;
            for (int k = 0; k < cov.Length; k++) mean[k] += w * zj[k];
            zmin = Math.Min(zmin, zj[idx]);
            zmax = Math.Max(zmax, zj[idx]);
        }
        for (int k = 0; k < cov.Length; k++) mean[k] /= sw;
        var fixedUsed = new Dictionary<string, double>();
        var zvec = new double[cov.Length];
        for (int k = 0; k < cov.Length; k++)
        {
            if (k == idx) continue;
            string name = Design.CovariateOrder[k];
            zvec[k] = fixedValues != null && fixedValues.TryGetValue(name, out double v) ? v : mean[k];
            fixedUsed[name] = zvec[k];
        }
        var (lo, hi) = range ?? (cov[idx] is RasterCovariate rc && double.IsFinite(rc.Min) ? (rc.Min, rc.Max) : (zmin, zmax));
        var loc = location ?? new Point2D(sx / sw, sy / sw);
        var zs = Statistics.BinnedDensity.Seq(lo, hi, nvalues);
        int p = Design.P;
        var row = new double[p];
        var lam = new double[nvalues];
        var se = new double[nvalues];
        for (int i = 0; i < nvalues; i++)
        {
            zvec[idx] = zs[i];
            if (!Design.Row(loc, type, zvec, row)) { lam[i] = se[i] = double.NaN; continue; }
            double eta = Dot(Beta, row), v = 0;
            for (int a = 0; a < p; a++)
                for (int b = 0; b < p; b++) v += row[a] * CovarianceMatrix[a, b] * row[b];
            lam[i] = Math.Exp(eta);
            se[i] = lam[i] * Math.Sqrt(Math.Max(0, v));
        }
        return new EffectResult(covariate, zs, lam, se, lam.Select((l, i) => l - 2 * se[i]).ToArray(),
                                lam.Select((l, i) => l + 2 * se[i]).ToArray(), fixedUsed, IsMultitype ? Types![type] : null);
    }

    /// <summary>λ̂ en los puntos de datos (en el orden del patrón).</summary>
    public double[] FittedAtData()
    {
        var q = Quadrature;
        var result = new double[Summary.DataCount];
        Array.Fill(result, double.NaN);
        for (int j = 0; j < q.Count; j++)
            if (q.IsData[j] && q.DataIndex[j] >= 0) result[q.DataIndex[j]] = FittedAtQuadrature[j];
        return result;
    }

    /// <summary>Número esperado de puntos: ∫_W λ̂ (por la cuadratura), total o por tipo.</summary>
    public double ExpectedCount(int type = -1)
    {
        double s = 0;
        var q = Quadrature;
        for (int j = 0; j < q.Count; j++)
            if (Used[j] && (type < 0 || q.Marks[j] == type)) s += q.Weights[j] * FittedAtQuadrature[j];
        return s;
    }

    #endregion

    #region Simulación

    /// <summary>
    /// Cota superior de λ̂ en W para simular por adelgazamiento: el máximo en los puntos de cuadratura y en una
    /// grilla fina, con un margen del 10 %.
    /// </summary>
    public double[] IntensityBounds()
    {
        var max = new double[TypeCount];
        var q = Quadrature;
        for (int j = 0; j < q.Count; j++)
            if (Used[j] && FittedAtQuadrature[j] > max[q.Marks[j]]) max[q.Marks[j]] = FittedAtQuadrature[j];
        var b = Window.Bounds;
        const int g = 200;
        var locks = new object();
        Parallel.For(0, g, r =>
        {
            var local = new double[TypeCount];
            for (int c = 0; c < g; c++)
            {
                var u = new Point2D(b.MinX + (c + 0.5) * b.Width / g, b.MinY + (r + 0.5) * b.Height / g);
                if (!Window.Contains(u)) continue;
                for (int k = 0; k < TypeCount; k++)
                {
                    double l = Intensity(u, k);
                    if (l > local[k]) local[k] = l;
                }
            }
            lock (locks) for (int k = 0; k < TypeCount; k++) max[k] = Math.Max(max[k], local[k]);
        });
        return max.Select(v => v * 1.1).ToArray();
    }

    /// <summary>
    /// Simula el modelo ajustado (Poisson inhomogéneo por adelgazamiento de Lewis y Shedler). Devuelve los puntos
    /// y el tipo de cada uno (0 sin marcas).
    /// </summary>
    public (List<Point2D> Points, List<int> Marks) Simulate(Random rng, double[]? bounds = null)
    {
        bounds ??= IntensityBounds();
        var b = Window.Bounds;
        var pts = new List<Point2D>();
        var marks = new List<int>();
        for (int k = 0; k < TypeCount; k++)
        {
            double lmax = bounds[k];
            if (!(lmax > 0)) continue;
            int n = Envelopes.Poisson(rng, lmax * b.Area);
            for (int i = 0; i < n; i++)
            {
                var u = new Point2D(b.MinX + rng.NextDouble() * b.Width, b.MinY + rng.NextDouble() * b.Height);
                double v = rng.NextDouble();
                if (!Window.Contains(u)) continue;
                double l = Intensity(u, k);
                if (double.IsNaN(l) || v * lmax >= l) continue;
                pts.Add(u);
                marks.Add(k);
            }
        }
        return (pts, marks);
    }

    #endregion
}
