using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Statistics;

namespace PointPatterns.Models;

/// <summary>Modelos de Cox (procesos agregados).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClusterKind
{
    /// <summary>Thomas: padres de Poisson y una cantidad de Poisson de hijos con desplazamiento gaussiano de desvío σ.</summary>
    Thomas,
    /// <summary>Cúmulos de Matérn: hijos uniformes en un disco de radio R alrededor de cada padre.</summary>
    MaternCluster,
    /// <summary>Log-gaussiano de Cox: log Λ(u) es un campo gaussiano con covarianza exponencial σ²·e^(−d/α).</summary>
    Lgcp,
}

/// <summary>Función resumen que se ajusta por contraste mínimo.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContrastStatistic
{
    K,
    /// <summary>Función de correlación de pares g(r).</summary>
    Pcf,
}

/// <summary>Resumen serializable de un modelo de Cox ajustado.</summary>
public sealed record ClusterFitSummary
{
    public required ClusterKind Kind { get; init; }
    public required ContrastStatistic Statistic { get; init; }
    /// <summary>Fórmula de la tendencia (intensidad de primer orden), como kppm de spatstat.</summary>
    public required string Formula { get; init; }
    /// <summary>Parámetros en la forma de spatstat: Thomas (kappa, sigma2), Matérn (kappa, R), LGCP (sigma2, alpha).</summary>
    public required double[] Parameters { get; init; }
    public required string[] ParameterNames { get; init; }
    /// <summary>Intensidad de padres κ (no existe en el LGCP).</summary>
    public double? Kappa { get; init; }
    /// <summary>Escala del cúmulo: σ (Thomas), R (Matérn) o α (LGCP).</summary>
    public required double Scale { get; init; }
    /// <summary>Varianza σ² del campo gaussiano (LGCP).</summary>
    public double? Sigma2 { get; init; }
    /// <summary>
    /// Hijos por padre (Thomas, Matérn) o media de log Λ (LGCP), como mu de spatstat. Con tendencia, mu varía en el
    /// espacio y este es su promedio sobre la ventana (el de la imagen mu de kppm).
    /// </summary>
    public required double Mu { get; init; }
    /// <summary>Intensidad media λ = n/|W|.</summary>
    public required double Lambda { get; init; }
    /// <summary>Fuerza de agregación φ = g(0) − 1.</summary>
    public required double Phi { get; init; }
    /// <summary>Probabilidad de que el vecino de un punto sea su hermano, φ/(1 + φ) (no en el LGCP).</summary>
    public double? Psib { get; init; }
    public required double Contrast { get; init; }
    public required double RMin { get; init; }
    public required double RMax { get; init; }
    public double Q { get; init; } = 0.25;
    public double P { get; init; } = 2;
    public required int Evaluations { get; init; }
    public required int DataCount { get; init; }
    public required double WindowArea { get; init; }
    public double[] R { get; init; } = Array.Empty<double>();
    public double[] Observed { get; init; } = Array.Empty<double>();
    public double[] Fitted { get; init; } = Array.Empty<double>();
    /// <summary>Modelo de Poisson de la tendencia (coeficientes de log λ), como el componente po de kppm; null si es estacionario.</summary>
    public PoissonFitSummary? TrendSummary { get; init; }
    public bool IsStationary => Formula == "~ 1";
}

/// <summary>
/// Modelos de Cox de cúmulos (Thomas, Matérn) y log-gaussiano ajustados por contraste mínimo (Diggle y Gratton 1984;
/// kppm de spatstat con method = "mincon"): se eligen los parámetros que minimizan la media de
/// |T(r)^q − T̂(r)^q|^p sobre r ∈ [rmin, rmax], con T la función K o g teórica del modelo y T̂ la observada
/// (q = 1/4, p = 2). Con tendencia, la intensidad de primer orden es la de un modelo de Poisson ajustado antes, y
/// la función observada es la inhomogénea con esa intensidad. Se minimiza por Nelder-Mead en escala logarítmica.
/// </summary>
public sealed class ClusterModel : IPointProcessModel
{
    private double[]? _bounds;

    private ClusterModel(ClusterFitSummary summary, Window window, PoissonModel? trend, int dataCount)
    {
        Summary = summary;
        Window = window;
        Trend = trend;
        DataCount = dataCount;
    }

    public ClusterFitSummary Summary { get; }
    public Window Window { get; }
    /// <summary>Modelo de Poisson de la intensidad de primer orden (null si es estacionario).</summary>
    public PoissonModel? Trend { get; }
    public int DataCount { get; }
    public ClusterKind Kind => Summary.Kind;
    public bool IsMultitype => false;
    public string[]? Types => null;
    public string Formula => Summary.Formula;
    public string Name => ModelReport.ClusterName(Summary.Kind) + (Trend == null ? "" : " con tendencia");

    #region Modelo dado por parámetros

    /// <summary>
    /// Thomas o Matérn con parámetros dados: κ padres por unidad de área, μ hijos por padre y escala σ (Thomas) o
    /// R (Matérn); la intensidad es λ = κ·μ.
    /// </summary>
    public static ClusterModel FromParameters(Window window, ClusterKind kind, double kappa, double mu, double scale)
    {
        if (kind == ClusterKind.Lgcp) throw new ArgumentException("Para el LGCP use FromLgcpParameters.");
        if (!(kappa > 0) || !(mu > 0) || !(scale > 0)) throw new ArgumentException("κ, μ y la escala deben ser positivos.");
        double lambda = kappa * mu;
        double phi = kind == ClusterKind.Thomas ? 1 / (4 * Math.PI * kappa * scale * scale) : 1 / (Math.PI * scale * scale * kappa);
        var summary = new ClusterFitSummary
        {
            Kind = kind,
            Statistic = ContrastStatistic.K,
            Formula = "~ 1",
            Parameters = kind == ClusterKind.Thomas ? new[] { kappa, scale * scale } : new[] { kappa, scale },
            ParameterNames = kind == ClusterKind.Thomas ? new[] { "kappa", "sigma2" } : new[] { "kappa", "R" },
            Kappa = kappa,
            Scale = scale,
            Mu = mu,
            Lambda = lambda,
            Phi = phi,
            Psib = phi / (1 + phi),
            Contrast = double.NaN,
            RMin = 0,
            RMax = 0,
            Evaluations = 0,
            DataCount = 0,
            WindowArea = window.Area,
        };
        return new ClusterModel(summary, window, null, 0);
    }

    /// <summary>LGCP con intensidad media λ, varianza σ² de log Λ y escala α de la covarianza exponencial.</summary>
    public static ClusterModel FromLgcpParameters(Window window, double lambda, double sigma2, double alpha)
    {
        if (!(lambda > 0) || !(sigma2 > 0) || !(alpha > 0)) throw new ArgumentException("λ, σ² y α deben ser positivos.");
        var summary = new ClusterFitSummary
        {
            Kind = ClusterKind.Lgcp,
            Statistic = ContrastStatistic.K,
            Formula = "~ 1",
            Parameters = new[] { sigma2, alpha },
            ParameterNames = new[] { "sigma2", "alpha" },
            Sigma2 = sigma2,
            Scale = alpha,
            Mu = Math.Log(lambda) - sigma2 / 2,
            Lambda = lambda,
            Phi = Math.Exp(sigma2) - 1,
            Contrast = double.NaN,
            RMin = 0,
            RMax = 0,
            Evaluations = 0,
            DataCount = 0,
            WindowArea = window.Area,
        };
        return new ClusterModel(summary, window, null, 0);
    }

    #endregion

    #region Funciones teóricas

    /// <summary>Valor de la función teórica K o g del modelo en cada r (parámetros en la forma de spatstat).</summary>
    public static double[] Theoretical(ClusterKind kind, ContrastStatistic stat, double[] par, IReadOnlyList<double> r)
    {
        var y = new double[r.Count];
        switch (kind)
        {
            case ClusterKind.Thomas:
            {
                double kappa = par[0], s2 = par[1];
                for (int k = 0; k < y.Length; k++)
                {
                    double e = Math.Exp(-r[k] * r[k] / (4 * s2));
                    y[k] = stat == ContrastStatistic.K ? Math.PI * r[k] * r[k] + (1 - e) / kappa : 1 + e / (4 * Math.PI * kappa * s2);
                }
                break;
            }
            case ClusterKind.MaternCluster:
            {
                double kappa = par[0], R = par[1];
                for (int k = 0; k < y.Length; k++)
                {
                    double z = r[k] / (2 * R);
                    if (stat == ContrastStatistic.K) y[k] = Math.PI * r[k] * r[k] + MaternH(z) / kappa;
                    else
                    {
                        double g0 = 1 / (Math.PI * R * R * kappa);
                        y[k] = z >= 1 ? 1 : 1 + g0 * (2 / Math.PI) * (Math.Acos(z) - z * Math.Sqrt(1 - z * z));
                    }
                }
                break;
            }
            case ClusterKind.Lgcp:
            {
                double s2 = par[0], alpha = par[1];
                double G(double d) => Math.Exp(s2 * Math.Exp(-d / alpha));
                if (stat == ContrastStatistic.Pcf)
                {
                    for (int k = 0; k < y.Length; k++) y[k] = G(r[k]);
                    break;
                }
                // K(r) = ∫₀ʳ 2πs·g(s) ds, acumulada con Gauss-Legendre de 10 puntos en cada tramo.
                double acc = 0, prev = 0;
                for (int k = 0; k < y.Length; k++)
                {
                    double a = prev, b = r[k];
                    if (b > a)
                    {
                        // Tramos de a lo sumo α/4 para seguir la curvatura de g cerca de 0.
                        // Más allá de 40α, g − 1 < e^(−40)·σ²: basta un tramo.
                        int pieces = a >= 40 * alpha ? 1 : (int)Math.Clamp(Math.Ceiling((b - a) / (alpha / 4)), 1, 64);
                        double h = (b - a) / pieces;
                        for (int s = 0; s < pieces; s++)
                            acc += GaussLegendre(t => 2 * Math.PI * t * G(t), a + s * h, a + (s + 1) * h);
                    }
                    y[k] = acc;
                    prev = Math.Max(prev, b);
                }
                break;
            }
        }
        return y;
    }

    /// <summary>
    /// Probabilidad de que dos puntos uniformes en un disco de radio R estén a distancia ≤ 2Rz:
    /// H(z) = (16/π)·∫₀ᶻ t·(arccos t − t·√(1 − t²)) dt, en forma cerrada (1 para z ≥ 1).
    /// </summary>
    public static double MaternH(double z)
    {
        if (z <= 0) return 0;
        if (z >= 1) return 1;
        double s = Math.Sqrt(1 - z * z);
        double v = (2 * z * z - 1) / 4 * Math.Acos(z) - z * s / 4 - Math.Asin(z) / 8 + z * s * (1 - 2 * z * z) / 8 + Math.PI / 8;
        return 16 / Math.PI * v;
    }

    private static readonly double[] GlX =
    {
        -0.9739065285171717, -0.8650633666889845, -0.6794095682990244, -0.4333953941292472, -0.1488743389816312,
        0.1488743389816312, 0.4333953941292472, 0.6794095682990244, 0.8650633666889845, 0.9739065285171717,
    };
    private static readonly double[] GlW =
    {
        0.0666713443086881, 0.1494513491505806, 0.2190863625159820, 0.2692667193099963, 0.2955242247147529,
        0.2955242247147529, 0.2692667193099963, 0.2190863625159820, 0.1494513491505806, 0.0666713443086881,
    };

    private static double GaussLegendre(Func<double, double> f, double a, double b)
    {
        double m = (a + b) / 2, h = (b - a) / 2, s = 0;
        for (int i = 0; i < GlX.Length; i++) s += GlW[i] * f(m + h * GlX[i]);
        return s * h;
    }

    #endregion

    #region Ajuste

    /// <summary>Valor del contraste (media de |T^q − T̂^q|^p sobre r ∈ [rmin, rmax]).</summary>
    public static double Contrast(ClusterKind kind, ContrastStatistic stat, double[] par, IReadOnlyList<double> r, IReadOnlyList<double> observed,
                                  double rmin, double rmax, double q = 0.25, double p = 2)
    {
        var idx = Enumerable.Range(0, r.Count).Where(k => r[k] >= rmin && r[k] <= rmax && double.IsFinite(observed[k])).ToArray();
        var rr = idx.Select(k => r[k]).ToArray();
        var th = Theoretical(kind, stat, par, rr);
        double s = 0;
        for (int a = 0; a < idx.Length; a++) s += Math.Pow(Math.Abs(Math.Pow(th[a], q) - Math.Pow(observed[idx[a]], q)), p);
        return s / idx.Length;
    }

    /// <summary>Minimiza el contraste dada la función observada. Devuelve los parámetros en la forma de spatstat.</summary>
    public static (double[] Parameters, double Value, int Evaluations) FitContrast(ClusterKind kind, ContrastStatistic stat, IReadOnlyList<double> r,
        IReadOnlyList<double> observed, double lambda, double rmin, double rmax, double q = 0.25, double p = 2)
    {
        var idx = Enumerable.Range(0, r.Count).Where(k => r[k] >= rmin && r[k] <= rmax && double.IsFinite(observed[k])).ToArray();
        if (idx.Length < 3) throw new InvalidOperationException("Hay muy pocos valores de r para ajustar el modelo: aumente r máximo.");
        var rr = idx.Select(k => r[k]).ToArray();
        var obsq = idx.Select(k => Math.Pow(observed[k], q)).ToArray();
        // Parámetros internos: logaritmo de (κ, σ) para Thomas, (κ, R) para Matérn y (σ², α) para LGCP.
        double[] ToPar(double[] t) => kind switch
        {
            ClusterKind.Thomas => new[] { Math.Exp(t[0]), Math.Exp(2 * t[1]) },
            _ => new[] { Math.Exp(t[0]), Math.Exp(t[1]) },
        };
        double F(double[] t)
        {
            if (t.Any(v => !double.IsFinite(v) || Math.Abs(v) > 700)) return double.MaxValue;
            var th = Theoretical(kind, stat, ToPar(t), rr);
            double s = 0;
            for (int a = 0; a < rr.Length; a++)
            {
                double d = Math.Pow(Math.Abs(Math.Pow(th[a], q) - obsq[a]), p);
                if (!double.IsFinite(d)) return double.MaxValue;
                s += d;
            }
            return s / rr.Length;
        }
        double span = rmax - Math.Max(rmin, 0);
        var scales = new[] { span / 100, span / 40, span / 15, span / 6, span / 2.5 };
        var firsts = kind == ClusterKind.Lgcp ? new[] { 0.1, 0.5, 1.0, 2.0, 4.0 } : new[] { lambda * 2, lambda, lambda / 3, lambda / 10, lambda / 30, lambda / 100 };
        var starts = new List<(double[] T, double V)>();
        foreach (var a in firsts)
            foreach (var s in scales)
            {
                var t = new[] { Math.Log(a), Math.Log(s) };
                starts.Add((t, F(t)));
            }
        int evals = starts.Count;
        double[]? best = null;
        double bestV = double.MaxValue;
        foreach (var (t, _) in starts.OrderBy(s => s.V).Take(4))
        {
            var (x, v, e) = NelderMead.Minimize(F, t, new[] { 0.5, 0.5 }, 1e-14);
            evals += e;
            if (v < bestV) { bestV = v; best = x; }
        }
        return (ToPar(best!), bestV, evals);
    }

    /// <summary>
    /// Ajusta el modelo a un patrón. Sin <paramref name="trend"/> es estacionario (K o g homogéneas con corrección
    /// isotrópica); con él, la intensidad de primer orden es la del Poisson y se usan K o g inhomogéneas.
    /// </summary>
    public static ClusterModel Fit(PointPattern x, ClusterKind kind, ContrastStatistic stat = ContrastStatistic.K, PoissonModel? trend = null,
                                   double? rmax = null, CancellationToken cancel = default)
    {
        if (x.Count < 3) throw new InvalidOperationException("Se necesitan al menos 3 puntos para ajustar un modelo de Cox.");
        var fkind = stat == ContrastStatistic.K ? FunctionKind.K : FunctionKind.Pcf;
        var corr = stat == ContrastStatistic.K ? EdgeCorrectionKind.Isotropic : EdgeCorrectionKind.Translate;
        var options = new SummaryFunctionOptions { RMax = rmax, Corrections = new[] { corr } };
        SummaryFunction f;
        if (trend == null) f = SummaryFunctions.Compute(fkind, x, options);
        else
        {
            var lam = ModelEnvelopes.IntensityAt(trend, x.Points);
            if (lam.Any(v => !(v > 0) || !double.IsFinite(v)))
                throw new InvalidOperationException("La intensidad del modelo de tendencia no es positiva en todos los puntos.");
            f = InhomogeneousFunctions.Compute(fkind, x, lam, options);
        }
        cancel.ThrowIfCancellationRequested();
        var obs = f[corr];
        double rMin = stat == ContrastStatistic.K ? 0 : f.R.First(v => v > 0);
        double rMax = f.R[^1];
        double lambda = x.Count / x.Window.Area;
        // Con tendencia, promedios de λ(u) y de log λ(u) sobre la ventana (cuadratura del Poisson), para mu.
        double meanLambda = lambda, meanLogLambda = Math.Log(lambda);
        if (trend != null)
        {
            var q = trend.Quadrature;
            double w = 0, sl = 0, sll = 0;
            for (int j = 0; j < q.Count; j++)
            {
                double l = trend.FittedAtQuadrature[j];
                if (!(l > 0) || !double.IsFinite(l)) continue;
                w += q.Weights[j];
                sl += q.Weights[j] * l;
                sll += q.Weights[j] * Math.Log(l);
            }
            if (w > 0)
            {
                meanLambda = sl / w;
                meanLogLambda = sll / w;
            }
        }
        var (par, value, evals) = FitContrast(kind, stat, f.R, obs, lambda, rMin, rMax);
        var fitted = Theoretical(kind, stat, par, f.R);
        double phi, scale, mu;
        double? kappa = null, sigma2 = null, psib = null;
        switch (kind)
        {
            case ClusterKind.Thomas:
                kappa = par[0];
                scale = Math.Sqrt(par[1]);
                phi = 1 / (4 * Math.PI * par[0] * par[1]);
                mu = meanLambda / par[0];
                psib = phi / (1 + phi);
                break;
            case ClusterKind.MaternCluster:
                kappa = par[0];
                scale = par[1];
                phi = 1 / (Math.PI * par[1] * par[1] * par[0]);
                mu = meanLambda / par[0];
                psib = phi / (1 + phi);
                break;
            default:
                sigma2 = par[0];
                scale = par[1];
                phi = Math.Exp(par[0]) - 1;
                mu = meanLogLambda - par[0] / 2;
                break;
        }
        var summary = new ClusterFitSummary
        {
            Kind = kind,
            Statistic = stat,
            Formula = trend?.Summary.Formula ?? "~ 1",
            Parameters = par,
            ParameterNames = kind switch
            {
                ClusterKind.Thomas => new[] { "kappa", "sigma2" },
                ClusterKind.MaternCluster => new[] { "kappa", "R" },
                _ => new[] { "sigma2", "alpha" },
            },
            Kappa = kappa,
            Scale = scale,
            Sigma2 = sigma2,
            Mu = mu,
            Lambda = lambda,
            Phi = phi,
            Psib = psib,
            Contrast = value,
            RMin = rMin,
            RMax = rMax,
            Evaluations = evals,
            DataCount = x.Count,
            WindowArea = x.Window.Area,
            R = f.R.ToArray(),
            Observed = obs.ToArray(),
            Fitted = fitted,
            TrendSummary = trend?.Summary,
        };
        return new ClusterModel(summary, x.Window, trend, x.Count);
    }

    #endregion

    #region Simulación

    private double LambdaAt(Point2D u) => Trend == null ? Summary.Lambda : Trend.TotalIntensity(u);

    private double LambdaMax() => Trend == null ? Summary.Lambda : (_bounds ??= Trend.IntensityBounds())[0];

    /// <summary>
    /// Simula el modelo. Thomas y Matérn: padres de Poisson(κ) en la ventana agrandada (4σ o R), hijos de Poisson
    /// alrededor de cada uno y, con tendencia, adelgazados por λ(u)/λ_máx. LGCP: campo gaussiano en una grilla por
    /// incrustación circulante (Dietrich y Newsam 1997) y Poisson con intensidad λ(u)·e^(Z(u) − σ²/2) en cada píxel.
    /// </summary>
    public (List<Point2D> Points, List<int> Marks) Simulate(Random rng)
    {
        var pts = Kind == ClusterKind.Lgcp ? SimulateLgcp(rng) : SimulateCluster(rng);
        return (pts, Enumerable.Repeat(0, pts.Count).ToList());
    }

    private List<Point2D> SimulateCluster(Random rng)
    {
        var s = Summary;
        double kappa = s.Kappa!.Value, scale = s.Scale;
        double lmax = LambdaMax();
        double muMax = lmax / kappa;
        double grow = Kind == ClusterKind.Thomas ? 4 * scale : scale;
        var b = Window.Bounds;
        var ext = new Envelope(b.MinX - grow, b.MinY - grow, b.MaxX + grow, b.MaxY + grow);
        int np = Envelopes.Poisson(rng, kappa * ext.Area);
        var result = new List<Point2D>();
        for (int i = 0; i < np; i++)
        {
            var c = new Point2D(ext.MinX + rng.NextDouble() * ext.Width, ext.MinY + rng.NextDouble() * ext.Height);
            int nc = Envelopes.Poisson(rng, muMax);
            for (int j = 0; j < nc; j++)
            {
                Point2D u;
                if (Kind == ClusterKind.Thomas) u = new Point2D(c.X + scale * Normal(rng), c.Y + scale * Normal(rng));
                else
                {
                    double rr = scale * Math.Sqrt(rng.NextDouble()), th = 2 * Math.PI * rng.NextDouble();
                    u = new Point2D(c.X + rr * Math.Cos(th), c.Y + rr * Math.Sin(th));
                }
                if (!Window.Contains(u)) continue;
                if (Trend != null)
                {
                    double l = LambdaAt(u);
                    if (!(l > 0) || rng.NextDouble() * lmax >= l) continue;
                }
                result.Add(u);
            }
        }
        return result;
    }

    private List<Point2D> SimulateLgcp(Random rng)
    {
        var s = Summary;
        double s2 = s.Sigma2!.Value, alpha = s.Scale;
        var b = Window.Bounds;
        const int side = 128;
        double cell = Math.Max(b.Width, b.Height) / side;
        int nx = Math.Max(1, (int)Math.Ceiling(b.Width / cell)), ny = Math.Max(1, (int)Math.Ceiling(b.Height / cell));
        var z = GaussianField(rng, nx, ny, cell, s2, alpha);
        var result = new List<Point2D>();
        for (int r = 0; r < ny; r++)
            for (int c = 0; c < nx; c++)
            {
                var centre = new Point2D(b.MinX + (c + 0.5) * cell, b.MinY + (r + 0.5) * cell);
                double l = LambdaAt(centre);
                if (!(l > 0)) l = Trend == null ? s.Lambda : 0;
                double mean = l * Math.Exp(z[r * nx + c] - s2 / 2) * cell * cell;
                int n = Envelopes.Poisson(rng, mean);
                for (int k = 0; k < n; k++)
                {
                    var u = new Point2D(b.MinX + (c + rng.NextDouble()) * cell, b.MinY + (r + rng.NextDouble()) * cell);
                    if (Window.Contains(u)) result.Add(u);
                }
            }
        return result;
    }

    /// <summary>Campo gaussiano estacionario de media 0 y covarianza σ²·e^(−d/α) en una grilla nx × ny.</summary>
    public static double[] GaussianField(Random rng, int nx, int ny, double cell, double sigma2, double alpha)
    {
        int m1 = Fft.NextPowerOfTwo(2 * ny), m2 = Fft.NextPowerOfTwo(2 * nx);
        int m = m1 * m2;
        var re = new double[m];
        var im = new double[m];
        for (int i = 0; i < m1; i++)
            for (int j = 0; j < m2; j++)
            {
                double dy = Math.Min(i, m1 - i) * cell, dx = Math.Min(j, m2 - j) * cell;
                re[i * m2 + j] = sigma2 * Math.Exp(-Math.Sqrt(dx * dx + dy * dy) / alpha);
            }
        Fft.Transform2D(re, im, m1, m2);
        var wr = new double[m];
        var wi = new double[m];
        for (int k = 0; k < m; k++)
        {
            double sd = Math.Sqrt(Math.Max(re[k], 0) / m);
            wr[k] = sd * Normal(rng);
            wi[k] = sd * Normal(rng);
        }
        Fft.Transform2D(wr, wi, m1, m2);
        var z = new double[nx * ny];
        for (int i = 0; i < ny; i++)
            for (int j = 0; j < nx; j++) z[i * nx + j] = wr[i * m2 + j];
        return z;
    }

    private static double Normal(Random rng)
    {
        double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    #endregion
}
