using PointPatterns.Geometry;
using PointPatterns.Marked;
using PointPatterns.Spatial;
using PointPatterns.Statistics;

namespace PointPatterns.Models;

/// <summary>Perfil de la pseudoverosimilitud en el radio r (profilepl de spatstat).</summary>
public sealed record GibbsProfile(double[] R, double[] LogPseudoLikelihood, double BestR, double BorderDistance);

/// <summary>
/// Modelo de Gibbs por pares ajustado por máxima pseudoverosimilitud (Besag 1975; Baddeley y Turner 2000): con la
/// cuadratura de Berman-Turner, la log-pseudoverosimilitud Σ log λ(xᵢ | x) − ∫ λ(u | x) du es la de un GLM de
/// Poisson cuyas columnas son las covariables de la tendencia y el estadístico de cambio de la interacción. Usa la
/// corrección de borde: solo cuentan los puntos (de datos y ficticios) a distancia ≥ r del borde, aunque sus
/// vecinos se busquen en todo el patrón. La varianza es la de Coeurjolly y Rubak (2013), que agrega a la inversa
/// de la información los términos de dependencia entre pares de puntos cercanos (vcov.ppm de spatstat).
/// </summary>
public sealed class GibbsModel : IPointProcessModel
{
    private GibbsModel(Design design, ResolvedInteraction interaction, Quadrature q, double[] beta, bool[] fixedZero,
                       PoissonFitSummary summary, Window window, IReadOnlyDictionary<string, Covariate> covariates,
                       IReadOnlyList<Point2D> data, int[]? marks, GibbsInteractionSpec spec)
    {
        Design = design;
        Interaction = interaction;
        Quadrature = q;
        Beta = beta;
        FixedZero = fixedZero;
        Summary = summary;
        Window = window;
        CovariateSet = covariates;
        Data = data;
        DataMarks = marks;
        InteractionSpec = spec;
    }

    internal Design Design { get; }
    public ResolvedInteraction Interaction { get; }
    public GibbsInteractionSpec InteractionSpec { get; }
    public Quadrature Quadrature { get; }
    /// <summary>Coeficientes: los de la tendencia y después los de la interacción (log γ; −∞ si γ = 0).</summary>
    public double[] Beta { get; }
    /// <summary>Columnas de interacción con γ̂ = 0 (ningún par de datos a esa distancia).</summary>
    internal bool[] FixedZero { get; }
    public PoissonFitSummary Summary { get; }
    public PoissonModelSpec TrendSpec => Design.Spec;
    public Window Window { get; }
    internal IReadOnlyDictionary<string, Covariate> CovariateSet { get; }
    internal IReadOnlyList<Point2D> Data { get; }
    internal int[]? DataMarks { get; }
    public bool IsMultitype => Interaction.IsMultitype;
    public string[]? Types => Interaction.TypeNames;
    public int TypeCount => Interaction.TypeCount;
    public bool IsStationary => TrendSpec.IsHomogeneous;
    public string Name => ModelReport.GibbsName(Interaction.Kind, IsMultitype);
    public string Formula => Summary.Formula;

    /// <summary>γ = e^θ de cada columna de la interacción.</summary>
    public double[] Gamma => Beta.Skip(Design.P).Select(Math.Exp).ToArray();

    #region Ajuste

    /// <summary>Ajusta el modelo a un patrón sin marcas.</summary>
    public static GibbsModel Fit(PointPattern x, PoissonModelSpec trend, GibbsInteractionSpec interaction,
                                 IReadOnlyDictionary<string, Covariate>? covariates = null, int? dummyGrid = null, double? borderDistance = null,
                                 CancellationToken cancel = default)
    {
        if (trend.Multitype) throw new ArgumentException("El modelo multitipo necesita un patrón marcado.");
        var inter = ResolvedInteraction.Resolve(interaction, x.Points, null, null);
        return Fit(Quadrature.Build(x, dummyGrid), x.Points, null, x.Window, trend, inter, interaction, covariates, null, borderDistance, cancel);
    }

    /// <summary>Ajusta el modelo a un patrón marcado: la tendencia lleva el tipo como factor y la interacción es multitipo.</summary>
    public static GibbsModel Fit(MarkedPattern x, PoissonModelSpec trend, GibbsInteractionSpec interaction,
                                 IReadOnlyDictionary<string, Covariate>? covariates = null, int? dummyGrid = null, double? borderDistance = null,
                                 CancellationToken cancel = default)
    {
        if (!trend.Multitype) return Fit(x.Pattern, trend, interaction, covariates, dummyGrid, borderDistance, cancel);
        var inter = ResolvedInteraction.Resolve(interaction, x.Points, x.Marks, x.Types);
        return Fit(Quadrature.Build(x, dummyGrid), x.Points, x.Marks, x.Window, trend, inter, interaction, covariates, x.Counts, borderDistance, cancel);
    }

    /// <summary>Ajuste con una cuadratura y una interacción ya resueltas.</summary>
    internal static GibbsModel Fit(Quadrature q, IReadOnlyList<Point2D> data, int[]? marks, Window window, PoissonModelSpec trend,
                                   ResolvedInteraction inter, GibbsInteractionSpec interactionSpec, IReadOnlyDictionary<string, Covariate>? covariates,
                                   int[]? typeCounts, double? borderDistance, CancellationToken cancel)
    {
        covariates ??= new Dictionary<string, Covariate>();
        var design = new Design(trend, covariates, trend.Multitype ? inter.TypeNames : null, TrendFrame.For(window));
        int nq = q.Count, pt = design.P, pi = inter.Dim, p = pt + pi;
        double rbord = borderDistance ?? inter.Reach;
        if (rbord < 0) throw new ArgumentException("La distancia de la corrección de borde no puede ser negativa.");

        var config = new CellIndex(window.Bounds, Math.Max(inter.Reach, 1e-12) / 2, data, marks);
        var rows = new double[nq][];
        var inSubset = new bool[nq];
        var possible = new bool[nq];
        var defined = new bool[nq];
        Parallel.For(0, nq, new ParallelOptions { CancellationToken = cancel }, j =>
        {
            var u = q.Points[j];
            inSubset[j] = rbord <= 0 || window.DistanceToBoundary(u) >= rbord;
            var z = design.CovariateValues(u);
            var row = new double[p];
            defined[j] = design.Row(u, q.Marks[j], z, row);
            var t = new double[Math.Max(pi, 1)];
            int self = q.IsData[j] ? q.DataIndex[j] : -1;
            possible[j] = inter.Evaluate(u, q.Marks[j], config, self, -1, t);
            for (int c = 0; c < pi; c++) row[pt + c] = t[c];
            rows[j] = row;
        });

        int dataCount = data.Count;
        var coverage = design.Covariates.Length == 0 ? null : CovariateCoverage.Check(q.DataPoints(), design.Covariates);
        int invalidTerm = Enumerable.Range(0, nq).Count(j => q.IsData[j] && !defined[j]) - (coverage?.MissingAny ?? 0);
        if (!Enumerable.Range(0, nq).Any(j => q.IsData[j] && defined[j]))
            throw new InvalidOperationException("Ningún punto de datos tiene valores de todas las covariables (¿los rásteres cubren la ventana?)" +
                                                (coverage is { IsComplete: false } ? ": " + coverage.Detail() + "." : "."));
        int dataInSubset = 0, violating = 0;
        for (int j = 0; j < nq; j++)
            if (q.IsData[j] && inSubset[j] && defined[j])
            {
                dataInSubset++;
                if (!possible[j]) violating++;
            }
        if (violating > 0)
            throw new InvalidOperationException($"{violating} puntos de datos están a menos del núcleo duro h de otro punto: con ese h el patrón observado es imposible. " +
                                                "Use un h menor que la distancia mínima entre puntos (o déjelo en automático).");
        if (dataInSubset == 0)
            throw new InvalidOperationException($"Ningún punto está a más de {rbord:G4} del borde: la corrección de borde los descarta a todos. Use un radio menor.");

        // Columnas de interacción sin ningún par de datos: γ̂ = 0 (la pseudoverosimilitud crece sin límite al bajar
        // θ). Se fija θ = −∞: los puntos de cuadratura con t > 0 tienen λ = 0 y la columna sale del GLM. Es la
        // situación de cells con un r menor que la distancia mínima entre células.
        var fixedZero = new bool[pi];
        for (int c = 0; c < pi; c++)
        {
            double dataSum = 0, dummySum = 0;
            for (int j = 0; j < nq; j++)
            {
                if (!inSubset[j] || !defined[j] || !possible[j]) continue;
                if (q.IsData[j]) dataSum += rows[j][pt + c];
                else dummySum += rows[j][pt + c];
            }
            if (dataSum == 0) fixedZero[c] = true;
        }
        var used = new bool[nq];
        for (int j = 0; j < nq; j++)
        {
            used[j] = inSubset[j] && defined[j] && possible[j];
            if (!used[j]) continue;
            for (int c = 0; c < pi; c++)
                if (fixedZero[c] && rows[j][pt + c] > 0) used[j] = false;
        }
        var free = Enumerable.Range(0, p).Where(c => c < pt || !fixedZero[c - pt]).ToArray();
        var names = design.Columns.Select(c => c.Name).Concat(inter.Names).ToArray();
        var freeRows = new double[nq][];
        for (int j = 0; j < nq; j++)
            if (used[j]) freeRows[j] = free.Select(c => rows[j][c]).ToArray();
        int pf = free.Length;
        int dataUsed = 0;
        for (int j = 0; j < nq; j++) if (used[j] && q.IsData[j]) dataUsed++;
        if (dataUsed <= pf) throw new InvalidOperationException($"El modelo tiene {pf} parámetros y solo {dataUsed} puntos lejos del borde: simplifíquelo o use un radio menor.");

        var (betaFree, _, logPl, iters, converged, maxStd) =
            PoissonModel.Irls(q.Weights, q.IsData, freeRows, used, pf, free.Select(c => names[c]).ToArray(), cancel);
        var beta = new double[p];
        for (int c = 0; c < p; c++) beta[c] = double.NegativeInfinity;
        for (int a = 0; a < pf; a++) beta[free[a]] = betaFree[a];

        // Varianza de Coeurjolly y Rubak (con la forma de vcov.ppm de spatstat, fine = FALSE).
        var (cov, penalty) = Variance(q, data, marks, design, inter, beta, free, rows, used, config, cancel);

        var covFull = new double[p][];
        for (int c = 0; c < p; c++) covFull[c] = Enumerable.Repeat(double.NaN, p).ToArray();
        for (int a = 0; a < pf; a++)
            for (int b = 0; b < pf; b++) covFull[free[a]][free[b]] = cov[a, b];
        var groups = Enumerable.Range(0, p).Select(c => c < pt ? design.Columns[c].Group : GibbsInteractionGroup).ToArray();
        var coefs = PoissonModel.Estimates(names, groups, beta, covFull);
        CoefficientEstimate[]? original = null;
        if (design.Frame != null)
        {
            var (b0, c0) = design.ToOriginal(beta, covFull);
            original = PoissonModel.Estimates(names, groups, b0, c0);
        }

        double raw = 0;
        for (int j = 0; j < nq; j++)
        {
            if (!used[j]) continue;
            double l = Math.Exp(Dot(betaFree, freeRows[j]));
            raw -= q.Weights[j] * l;
            if (q.IsData[j]) raw += 1;
        }
        double wTotal = 0, wDropped = 0;
        for (int j = 0; j < nq; j++)
        {
            if (!inSubset[j]) continue;
            wTotal += q.Weights[j];
            if (!defined[j]) wDropped += q.Weights[j];
        }

        string Num(double v) => v.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
        var summary = new PoissonFitSummary
        {
            Formula = trend.Formula,
            Spec = trend,
            Coefficients = coefs,
            Covariance = covFull,
            LogLikelihood = logPl,
            Converged = converged,
            Iterations = iters,
            DataCount = dataCount,
            DataUsed = dataUsed,
            QuadratureCount = nq,
            DummyDropped = Enumerable.Range(0, nq).Count(j => !q.IsData[j] && !used[j]),
            AreaDroppedFraction = wTotal > 0 ? wDropped / wTotal : 0,
            DummyGrid = q.DummyGrid,
            WindowArea = window.Area,
            Types = trend.Multitype ? inter.TypeNames : null,
            TypeCounts = trend.Multitype ? typeCounts : null,
            CovariateDescriptions = design.Covariates.Select(c => $"{c.Name}: {c.Description}").ToArray(),
            TrendFrame = design.Frame,
            OriginalCoefficients = original,
            MaxStandardizedCoefficient = maxStd,
            RawResidualTotal = raw,
            AicPenalty = penalty,
            Interaction = inter.Describe(Num),
            BorderDistance = rbord,
            Coverage = coverage,
            DataInvalidTerm = Math.Max(0, invalidTerm),
        };
        return new GibbsModel(design, inter, q, beta, fixedZero, summary, window, covariates, data, marks, interactionSpec);
    }

    internal const string GibbsInteractionGroup = "(interacción)";

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    /// <summary>
    /// Matriz de covarianza de θ̂ = A₁⁻¹ (A₁ + A₂ + A₃) A₁⁻¹ (Coeurjolly y Rubak 2013) y la penalización de Takeuchi
    /// tr(A₁⁻¹ (A₁ + A₂ + A₃)) para el AIC. Con mᵢ las filas del diseño en los datos lejos del borde:
    /// A₁ = Σᵢ mᵢmᵢᵀ; para cada par ordenado de datos cercanos (i, j), con m y λ evaluados sin xⱼ (o sin xᵢ),
    /// A₂ += (λ(xᵢ | x∖{xᵢ, xⱼ}) / λ(xᵢ | x∖xᵢ) − 1) · mᵢ⁻ʲ (mⱼ⁻ⁱ)ᵀ y A₃ += (mⱼ − mⱼ⁻ⁱ)(mᵢ − mᵢ⁻ʲ)ᵀ.
    /// </summary>
    private static (double[,] Cov, double Penalty) Variance(Quadrature q, IReadOnlyList<Point2D> data, int[]? marks, Design design,
        ResolvedInteraction inter, double[] beta, int[] free, double[][] rows, bool[] used, CellIndex config, CancellationToken cancel)
    {
        int pf = free.Length, pt = design.P, pi = inter.Dim, p = pt + pi;
        int n = data.Count;
        // Filas y λ de cada dato (con el patrón completo menos él mismo) y si entra en la suma (lejos del borde).
        var m = new double[n][];
        var lam = new double[n];
        var ok = new bool[n];
        for (int j = 0; j < q.Count; j++)
        {
            if (!q.IsData[j]) continue;
            int i = q.DataIndex[j];
            m[i] = rows[j];
            ok[i] = used[j];
            if (used[j]) lam[i] = Math.Exp(DotFree(beta, rows[j], free));
        }
        double[] Free(double[] row) => free.Select(c => row[c]).ToArray();

        var a1 = new double[pf, pf];
        for (int i = 0; i < n; i++)
        {
            if (!ok[i]) continue;
            var f = Free(m[i]);
            for (int a = 0; a < pf; a++)
                for (int b = 0; b < pf; b++) a1[a, b] += f[a] * f[b];
        }

        var a23 = new double[pf, pf];
        if (pi > 0 && inter.Reach > 0)
        {
            var locks = new object();
            Parallel.For(0, n, new ParallelOptions { CancellationToken = cancel }, () => new double[pf, pf], (i, _, acc) =>
            {
                if (!ok[i]) return acc;
                var zi = design.CovariateValues(data[i]);
                int mi = marks?[i] ?? 0;
                var t = new double[pi];
                var trendI = new double[pt];
                var full = new double[p];
                design.Row(data[i], mi, zi, full);
                Array.Copy(full, trendI, pt);
                var neighbours = new List<int>();
                config.Within(data[i], inter.Reach, i, -1, (j, _) => { if (ok[j]) neighbours.Add(j); });
                foreach (int j in neighbours)
                {
                    // Fila de xᵢ sin xⱼ.
                    var rowI = new double[p];
                    Array.Copy(trendI, rowI, pt);
                    inter.Evaluate(data[i], mi, config, i, j, t);
                    for (int c = 0; c < pi; c++) rowI[pt + c] = t[c];
                    // Fila de xⱼ sin xᵢ.
                    int mj = marks?[j] ?? 0;
                    var rowJ = new double[p];
                    Array.Copy(m[j], rowJ, pt);
                    inter.Evaluate(data[j], mj, config, j, i, t);
                    for (int c = 0; c < pi; c++) rowJ[pt + c] = t[c];

                    double lamIminusJ = Math.Exp(DotFree(beta, rowI, free));
                    double wt = lamIminusJ / lam[i] - 1;
                    var fi = Free(rowI);
                    var fj = Free(rowJ);
                    var di = Free(m[i]);
                    var dj = Free(m[j]);
                    for (int a = 0; a < pf; a++)
                        for (int b = 0; b < pf; b++)
                            acc[a, b] += wt * fi[a] * fj[b] + (dj[a] - fj[a]) * (di[b] - fi[b]);
                }
                return acc;
            }, acc =>
            {
                lock (locks)
                    for (int a = 0; a < pf; a++)
                        for (int b = 0; b < pf; b++) a23[a, b] += acc[a, b];
            });
        }

        var sigma = new double[pf, pf];
        for (int a = 0; a < pf; a++)
            for (int b = 0; b < pf; b++) sigma[a, b] = a1[a, b] + 0.5 * (a23[a, b] + a23[b, a]);
        if (!SymmetricMatrix.TryCholesky(a1, out var chol))
            throw new InvalidOperationException("La matriz de sensibilidad es singular: el modelo no es identificable con estos datos.");
        var u = SymmetricMatrix.Inverse(chol);
        var cov = new double[pf, pf];
        var us = Multiply(u, sigma, pf);
        var usu = Multiply(us, u, pf);
        for (int a = 0; a < pf; a++)
            for (int b = 0; b < pf; b++) cov[a, b] = 0.5 * (usu[a, b] + usu[b, a]);
        double penalty = 0;
        for (int a = 0; a < pf; a++) penalty += us[a, a];
        return (cov, penalty);
    }

    private static double DotFree(double[] beta, double[] row, int[] free)
    {
        double s = 0;
        foreach (int c in free) s += beta[c] * row[c];
        return s;
    }

    private static double[,] Multiply(double[,] a, double[,] b, int n)
    {
        var r = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int k = 0; k < n; k++)
            {
                double v = a[i, k];
                if (v == 0) continue;
                for (int j = 0; j < n; j++) r[i, j] += v * b[k, j];
            }
        return r;
    }

    /// <summary>
    /// Perfil de la pseudoverosimilitud en r: ajusta el modelo con cada radio, todos con la misma corrección de
    /// borde (el mayor alcance de la grilla, como profilepl de spatstat, así las pseudoverosimilitudes son
    /// comparables), y devuelve el mejor ajuste, también con ese borde.
    /// </summary>
    public static (GibbsModel Best, GibbsProfile Profile) FitProfile(PointPattern? x, MarkedPattern? mx, PoissonModelSpec trend,
        GibbsInteractionSpec interaction, IReadOnlyList<double> radii, IReadOnlyDictionary<string, Covariate>? covariates = null,
        int? dummyGrid = null, CancellationToken cancel = default, IProgress<int>? progress = null)
    {
        if (radii.Count == 0) throw new ArgumentException("El perfil necesita al menos un radio.");
        if (!interaction.HasRadius) throw new ArgumentException("El núcleo duro puro no tiene radio r que perfilar.");
        var pts = mx?.Points ?? x!.Points;
        var marks = trend.Multitype ? mx?.Marks : null;
        var types = trend.Multitype ? mx?.Types : null;
        var window = mx?.Window ?? x!.Window;
        var q = trend.Multitype ? Quadrature.Build(mx!, dummyGrid) : Quadrature.Build(mx?.Pattern ?? x!, dummyGrid);
        var resolved = radii.Select(r => ResolvedInteraction.Resolve(interaction.WithR(r), pts, marks, types)).ToArray();
        double rbord = resolved.Max(ri => ri.Reach);
        var ll = new double[radii.Count];
        GibbsModel? best = null;
        int bestK = -1;
        for (int k = 0; k < radii.Count; k++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var fit = Fit(q, pts, marks, window, trend, resolved[k], interaction.WithR(radii[k]), covariates, mx?.Counts, rbord, cancel);
                ll[k] = fit.Summary.LogLikelihood;
                if (best == null || ll[k] > ll[bestK])
                {
                    best = fit;
                    bestK = k;
                }
            }
            catch (InvalidOperationException) { ll[k] = double.NaN; }
            progress?.Report(k + 1);
        }
        if (best == null) throw new InvalidOperationException("No se pudo ajustar el modelo con ninguno de los radios del perfil.");
        return (best, new GibbsProfile(radii.ToArray(), ll, radii[bestK], rbord));
    }

    #endregion

    #region Modelo dado por parámetros

    /// <summary>
    /// Modelo de Gibbs estacionario con parámetros dados (para simular sin ajustar): λ(u | x) = β·γ^t(u, x), con el
    /// núcleo duro si corresponde. γ = 0 en Strauss equivale a un núcleo duro de radio r.
    /// </summary>
    public static GibbsModel FromParameters(Window window, double beta, GibbsInteractionSpec interaction, double gamma = 1)
    {
        if (!(beta > 0)) throw new ArgumentException("La intensidad β debe ser positiva.");
        if (interaction.HasHardCore && interaction.HardCore is not > 0) throw new ArgumentException("Indique la distancia de núcleo duro h (> 0).");
        if (interaction.Kind != GibbsKind.HardCore && !(gamma >= 0)) throw new ArgumentException("γ no puede ser negativo.");
        if (interaction.Kind == GibbsKind.Strauss && gamma > 1)
            throw new ArgumentException("El proceso de Strauss solo existe con γ ≤ 1 (inhibición). Para agregación use Geyer o un modelo de Cox.");
        var inter = ResolvedInteraction.Resolve(interaction, Array.Empty<Point2D>(), null, null);
        var trend = new PoissonModelSpec();
        var design = new Design(trend, new Dictionary<string, Covariate>(), null);
        int pi = inter.Dim;
        var beta0 = new double[design.P + pi];
        beta0[0] = Math.Log(beta);
        var fixedZero = new bool[pi];
        for (int c = 0; c < pi; c++)
        {
            fixedZero[c] = gamma == 0;
            beta0[design.P + c] = gamma == 0 ? double.NegativeInfinity : Math.Log(gamma);
        }
        string Num(double v) => v.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
        var summary = new PoissonFitSummary
        {
            Formula = trend.Formula,
            Spec = trend,
            Coefficients = Array.Empty<CoefficientEstimate>(),
            Covariance = Array.Empty<double[]>(),
            LogLikelihood = double.NaN,
            Converged = true,
            Iterations = 0,
            DataCount = 0,
            DataUsed = 0,
            QuadratureCount = 0,
            DummyDropped = 0,
            AreaDroppedFraction = 0,
            DummyGrid = 0,
            WindowArea = window.Area,
            CovariateDescriptions = Array.Empty<string>(),
            Interaction = inter.Describe(Num),
        };
        return new GibbsModel(design, inter, null!, beta0, fixedZero, summary, window, new Dictionary<string, Covariate>(),
                              Array.Empty<Point2D>(), null, interaction);
    }

    #endregion

    #region Intensidad condicional y simulación

    /// <summary>Término de tendencia exp(βᵀz(u)) del tipo <paramref name="type"/> (NaN donde falta una covariable).</summary>
    public double TrendAt(Point2D u, int type = 0)
    {
        var z = Design.CovariateValues(u);
        var row = new double[Design.P];
        if (!Design.Row(u, type, z, row)) return double.NaN;
        double s = 0;
        for (int c = 0; c < Design.P; c++) s += Beta[c] * row[c];
        return Math.Exp(s);
    }

    /// <summary>Intensidad condicional λ(u | x) dado el estadístico de cambio t (0 si viola el núcleo duro).</summary>
    internal double ConditionalIntensity(double trend, bool possible, double[] t)
    {
        if (!possible || !(trend > 0)) return 0;
        double s = 0;
        int pt = Design.P;
        for (int c = 0; c < Interaction.Dim; c++)
        {
            if (t[c] == 0) continue;
            if (FixedZero[c]) return 0;
            s += Beta[pt + c] * t[c];
        }
        return trend * Math.Exp(s);
    }

    /// <summary>Simula el modelo por nacimiento y muerte de Metropolis-Hastings (ver <see cref="GibbsSimulator"/>).</summary>
    public (List<Point2D> Points, List<int> Marks) Simulate(Random rng) => new GibbsSimulator(this).Run(rng);


    #endregion
}
