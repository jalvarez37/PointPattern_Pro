using PointPatterns.Geometry;
using PointPatterns.Models;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Estimador de ρ(z) (rhohat de spatstat).</summary>
public enum RhohatMethod
{
    /// <summary>Cociente de densidades kernel: f̂(z) / (|W|·ĝ(z)), con f de los valores en los puntos y g en la ventana.</summary>
    Ratio,
    /// <summary>Repondera cada punto por 1/(|W|·ĝ(zᵢ)) y suaviza.</summary>
    Reweight,
    /// <summary>Transforma z por su distribución en la ventana, G(z), suaviza en [0, 1] y vuelve.</summary>
    Transform,
}

/// <summary>ρ̂(z) en una grilla de valores de la covariable, con su varianza y banda de confianza puntual.</summary>
public sealed record RhohatResult
{
    public required RhohatMethod Method { get; init; }
    public required string Covariate { get; init; }
    public required double[] Z { get; init; }
    public required double[] Rho { get; init; }
    public required double[] Variance { get; init; }
    public required double[] Lower { get; init; }
    public required double[] Upper { get; init; }
    /// <summary>Intensidad media n/|W| (la línea de referencia: ρ constante = CSR).</summary>
    public required double Average { get; init; }
    /// <summary>Ancho de banda del suavizado de los valores en los puntos (en la escala de z, o de G(z) con «transform»).</summary>
    public required double Bandwidth { get; init; }
    /// <summary>Ancho de banda de la distribución de z en la ventana.</summary>
    public required double ReferenceBandwidth { get; init; }
    public required double Confidence { get; init; }
    public required int Count { get; init; }
    public required double Area { get; init; }
    /// <summary>Valores de la covariable en los puntos.</summary>
    public required double[] AtPoints { get; init; }
    /// <summary>Cuantos píxeles (o celdas) describen la distribución de z en la ventana.</summary>
    public required int ReferenceCells { get; init; }
    /// <summary>
    /// Tests KS y Z₁ de Berman de que ρ no depende de z (bajo CSR). Es lo que decide si la covariable es candidata:
    /// la banda de confianza es puntual y, evaluada en cientos de valores de z, casi siempre se aparta de la media en
    /// algún tramo por puro azar.
    /// </summary>
    public required CovariateTestResult Test { get; init; }
    /// <summary>Cuantiles 2,5 % y 97,5 % de z en la ventana: fuera de ese rango hay pocos píxeles y ρ̂ es inestable.</summary>
    public required double CoreLow { get; init; }
    public required double CoreHigh { get; init; }
    /// <summary>
    /// Puntos fuera del ráster o en celdas NoData (null con covariables que no son rásteres). Como en rhohat de
    /// spatstat, no se descartan: toman el valor del píxel válido más cercano.
    /// </summary>
    public CovariateCoverage? Coverage { get; init; }

    /// <summary>ρ̂ interpolado linealmente en z (constante fuera del rango).</summary>
    public double At(double z) => BinnedDensity.Approx(Z, Rho, z);
    public double LowerAt(double z) => BinnedDensity.Approx(Z, Lower, z);
    public double UpperAt(double z) => BinnedDensity.Approx(Z, Upper, z);
}

/// <summary>
/// Intensidad como función de una covariable, ρ(z) = λ(u) cuando Z(u) = z, estimada sin modelo paramétrico
/// (Baddeley, Chang, Song y Turner 2012), como rhohat(X, Z) de spatstat con el suavizado kernel por defecto:
/// densidades gaussianas por binning lineal (density() de R) con anchos bw.nrd0, banda de confianza puntual
/// ρ̂ ± z_{(1+c)/2}·√Var. A diferencia de spatstat no se agrega ruido aleatorio a los valores (jitter = FALSE), así el
/// resultado es reproducible.
/// </summary>
public static class Rhohat
{
    /// <summary>
    /// ρ̂(z) para una covariable ráster: z en los puntos por interpolación entre centros de píxel (interp.im), y la
    /// distribución de z en la ventana con los píxeles con datos cuyo centro está dentro de W.
    /// </summary>
    public static RhohatResult Compute(PointPattern x, RasterCovariate z, RhohatMethod method = RhohatMethod.Ratio,
                                       double adjust = 1, double confidence = 0.95, int n = 512)
    {
        var mask = z.MaskInside(x.Window);
        var zvalues = z.Values.Where((_, k) => mask[k]).ToArray();
        if (zvalues.Length < 2) throw new InvalidOperationException($"El ráster «{z.Name}» no tiene píxeles con datos dentro de la ventana.");
        var zx = x.Points.Select(z.InterpolateAt).ToArray();
        if (zx.Any(double.IsNaN)) throw new InvalidOperationException($"El ráster «{z.Name}» no tiene valores en algunos puntos.");
        return Compute(zx, zvalues, x.Window.Area, z.Name, method, adjust, confidence, n) with
        {
            Coverage = CovariateCoverage.Check(x.Points, new[] { z }),
        };
    }

    /// <summary>
    /// ρ̂(z) para una covariable dada como función (distancia, coordenada): la distribución de z en la ventana se
    /// toma en una grilla de <paramref name="pixels"/> × <paramref name="pixels"/> celdas (como as.im de spatstat).
    /// </summary>
    public static RhohatResult Compute(PointPattern x, Covariate z, RhohatMethod method = RhohatMethod.Ratio,
                                       double adjust = 1, double confidence = 0.95, int n = 512, int pixels = 128)
    {
        if (z is RasterCovariate rc) return Compute(x, rc, method, adjust, confidence, n);
        var b = x.Window.Bounds;
        var centers = new List<Point2D>();
        for (int r = 0; r < pixels; r++)
            for (int c = 0; c < pixels; c++)
            {
                var u = new Point2D(b.MinX + (c + 0.5) * b.Width / pixels, b.MinY + (r + 0.5) * b.Height / pixels);
                if (x.Window.Contains(u)) centers.Add(u);
            }
        var zvalues = z.ValuesAt(centers).Where(double.IsFinite).ToArray();
        var zx = z.ValuesAt(x.Points);
        if (zx.Any(v => !double.IsFinite(v))) throw new InvalidOperationException($"La covariable «{z.Name}» no tiene valor en algunos puntos.");
        return Compute(zx, zvalues, x.Window.Area, z.Name, method, adjust, confidence, n);
    }

    /// <summary>Núcleo del estimador (rhohatCalc de spatstat con suavizado kernel y referencia de Lebesgue).</summary>
    /// <param name="zx">Valores de la covariable en los puntos.</param>
    /// <param name="zvalues">Valores en la ventana (un valor por píxel de igual área).</param>
    /// <param name="area">|W|.</param>
    public static RhohatResult Compute(double[] zx, double[] zvalues, double area, string covariate, RhohatMethod method,
                                       double adjust = 1, double confidence = 0.95, int n = 512)
    {
        if (zx.Length < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");
        if (zvalues.Length < 2) throw new InvalidOperationException("La covariable no tiene suficientes valores en la ventana.");
        if (!(adjust > 0)) throw new ArgumentException("El factor de ajuste del ancho de banda debe ser positivo.");
        double denom = area;
        double kappa = zx.Length / denom;
        double from = Math.Min(zx.Min(), zvalues.Min()), to = Math.Max(zx.Max(), zvalues.Max());
        if (!(to > from)) throw new InvalidOperationException("La covariable es constante: ρ(z) no se puede estimar.");
        double crit = SpecialFunctions.NormalQuantile((1 + confidence) / 2);

        // Distribución de z en la ventana (pesos λ/Σλ con λ constante).
        double bwRef = BinnedDensity.Nrd0(zvalues) * adjust;
        var wref = Enumerable.Repeat(1.0 / zvalues.Length, zvalues.Length).ToArray();
        var ghat = BinnedDensity.Estimate(zvalues, wref, bwRef, from, to, n);
        var xxx = ghat.X;
        double G(double v) => BinnedDensity.Approx(ghat.X, ghat.Y, v);

        double[] yyy, vvv;
        double sigma;
        double sqrt2 = Math.Sqrt(2);
        switch (method)
        {
            case RhohatMethod.Ratio:
            {
                double bw = BinnedDensity.Nrd0(zx) * adjust;
                var fhat = BinnedDensity.Unnormalised(zx, null, bw, from, to, n);
                var fstar = BinnedDensity.Unnormalised(zx, null, BinnedDensity.Nrd0(zx) * adjust / sqrt2, from, to, n);
                sigma = fhat.Bandwidth;
                double cst = 1 / (2 * sigma * Math.Sqrt(Math.PI));
                yyy = new double[n];
                vvv = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double gx = denom * G(xxx[i]);
                    yyy[i] = BinnedDensity.Approx(fhat.X, fhat.Y, xxx[i]) / gx;
                    vvv[i] = cst * BinnedDensity.Approx(fstar.X, fstar.Y, xxx[i]) / (gx * gx);
                }
                break;
            }
            case RhohatMethod.Reweight:
            {
                var wt = zx.Select(v => 1 / (denom * G(v))).ToArray();
                double bw = BinnedDensity.Nrd0(zx) * adjust;
                var rhat = BinnedDensity.Unnormalised(zx, wt, bw, from, to, n);
                var rstar = BinnedDensity.Unnormalised(zx, wt.Select(w => w * w).ToArray(), BinnedDensity.Nrd0(zx) * adjust / sqrt2, from, to, n);
                sigma = rhat.Bandwidth;
                double cst = 1 / (2 * sigma * Math.Sqrt(Math.PI));
                yyy = xxx.Select(v => BinnedDensity.Approx(rhat.X, rhat.Y, v)).ToArray();
                vvv = xxx.Select(v => cst * BinnedDensity.Approx(rstar.X, rstar.Y, v)).ToArray();
                break;
            }
            default:
            {
                // G(z): distribución acumulada de z en la ventana, en la grilla de ĝ.
                double total = ghat.Y.Sum();
                var cum = new double[n];
                double acc = 0;
                for (int i = 0; i < n; i++) { acc += ghat.Y[i]; cum[i] = acc / total; }
                double Gcdf(double v) => BinnedDensity.Approx(ghat.X, cum, v);
                var gzx = zx.Select(Gcdf).ToArray();
                double bw = BinnedDensity.Nrd0(gzx) * adjust;
                var qhat = BinnedDensity.Unnormalised(gzx, null, bw, 0, 1, n);
                var one = BinnedDensity.Estimate(BinnedDensity.Seq(0, 1, 512), null, qhat.Bandwidth, 0, 1, n);
                var qstar = BinnedDensity.Unnormalised(gzx, null, BinnedDensity.Nrd0(gzx) * adjust / sqrt2, 0, 1, n);
                sigma = qhat.Bandwidth;
                double cst = 1 / (2 * sigma * Math.Sqrt(Math.PI));
                yyy = new double[n];
                vvv = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double g = Gcdf(xxx[i]);
                    double d = denom * BinnedDensity.Approx(one.X, one.Y, g);
                    yyy[i] = BinnedDensity.Approx(qhat.X, qhat.Y, g) / d;
                    vvv[i] = cst * BinnedDensity.Approx(qstar.X, qstar.Y, g) / (d * d);
                }
                break;
            }
        }
        var sd = vvv.Select(Math.Sqrt).ToArray();
        var zs = (double[])zvalues.Clone();
        Array.Sort(zs);
        return new RhohatResult
        {
            Method = method,
            Covariate = covariate,
            Z = xxx,
            Rho = yyy,
            Variance = vvv,
            Lower = yyy.Select((y, i) => y - crit * sd[i]).ToArray(),
            Upper = yyy.Select((y, i) => y + crit * sd[i]).ToArray(),
            Average = kappa,
            Bandwidth = sigma,
            ReferenceBandwidth = bwRef,
            Confidence = confidence,
            Count = zx.Length,
            Area = area,
            AtPoints = zx,
            ReferenceCells = zvalues.Length,
            Test = CovariateTest.Compute(zx, zvalues),
            CoreLow = Quantile(zs, 0.025),
            CoreHigh = Quantile(zs, 0.975),
        };
    }

    /// <summary>Cuantil de tipo 7 (el de quantile() de R) de un arreglo ordenado.</summary>
    private static double Quantile(double[] sorted, double p)
    {
        double h = (sorted.Length - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    /// <summary>
    /// Superficie ρ̂(Z(u)) (predict.rhohat de spatstat): en cada píxel del ráster con datos dentro de la ventana.
    /// </summary>
    public static DensityGrid Predict(RhohatResult rho, RasterCovariate z, Window window)
    {
        var mask = z.MaskInside(window);
        var values = new double[z.Values.Length];
        for (int k = 0; k < values.Length; k++) values[k] = mask[k] ? rho.At(z.Values[k]) : double.NaN;
        return new DensityGrid(z.Extent, z.Columns, z.Rows, values);
    }

    /// <summary>ρ̂(Z(u)) en una grilla de celdas cuadradas de lado <paramref name="cellSize"/> (covariables dadas como función).</summary>
    public static DensityGrid Predict(RhohatResult rho, Covariate z, Window window, double cellSize, CancellationToken cancel = default)
    {
        if (z is RasterCovariate rc) return Predict(rho, rc, window);
        var b = window.Bounds;
        int nx = Math.Max(1, (int)Math.Ceiling(b.Width / cellSize));
        int ny = Math.Max(1, (int)Math.Ceiling(b.Height / cellSize));
        var ext = new Envelope(b.MinX, b.MinY, b.MinX + nx * cellSize, b.MinY + ny * cellSize);
        var values = new double[nx * ny];
        Parallel.For(0, ny, new ParallelOptions { CancellationToken = cancel }, r =>
        {
            for (int c = 0; c < nx; c++)
            {
                var u = new Point2D(ext.MinX + (c + 0.5) * cellSize, ext.MinY + (r + 0.5) * cellSize);
                double v = window.Contains(u) ? z.ValueAt(u) : double.NaN;
                values[r * nx + c] = double.IsFinite(v) ? rho.At(v) : double.NaN;
            }
        });
        return new DensityGrid(ext, nx, ny, values);
    }
}
