using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Spatial;
using PointPatterns.Statistics;

namespace PointPatterns.Models;

/// <summary>
/// Diagnóstico y comparación de modelos de Poisson ajustados (Baddeley, Rubak y Turner 2015, cap. 11):
/// razón de verosimilitudes, test de cuadrantes del modelo, residuos suavizados y variable al acecho.
/// </summary>
public static class PoissonDiagnostics
{
    /// <summary>Razón de verosimilitudes entre un modelo y otro que lo contiene (anova.ppm con test = "LRT").</summary>
    public static LikelihoodRatioTest Compare(PoissonFitSummary reduced, PoissonFitSummary full)
    {
        int df = full.Parameters - reduced.Parameters;
        double dev = 2 * (full.LogLikelihood - reduced.LogLikelihood);
        double p = df > 0 ? SpecialFunctions.ChiSquaredUpper(Math.Max(dev, 0), df) : double.NaN;
        return new LikelihoodRatioTest(reduced.Formula, full.Formula, dev, df, p, full.Aic - reduced.Aic);
    }

    /// <summary>
    /// Quita cada grupo de términos (una covariable con todos sus términos, la tendencia, el tipo o la
    /// interacción tipo × covariables) y compara con el modelo completo: drop1 de R con test = "LRT".
    /// </summary>
    public static IReadOnlyList<(string Term, LikelihoodRatioTest Test)> DropOne(PoissonModel model, CancellationToken cancel = default)
    {
        var result = new List<(string, LikelihoodRatioTest)>();
        foreach (var g in model.Spec.DroppableGroups())
        {
            cancel.ThrowIfCancellationRequested();
            var reduced = model.Refit(model.Spec.Without(g), cancel);
            result.Add((g, Compare(reduced.Summary, model.Summary)));
        }
        return result;
    }

    /// <summary>
    /// Test χ² de cuadrantes del modelo ajustado: conteos observados frente a los esperados ∫_T λ̂ en cada
    /// tesela de una grilla columnas × filas sobre el rectángulo envolvente (recortada a W), con
    /// gl = teselas − parámetros. La integral se calcula con la misma cuadratura del ajuste; spatstat la
    /// calcula sobre una imagen de píxeles de λ̂, así que los esperados difieren en torno al 1 %.
    /// </summary>
    public static ModelQuadratTest QuadratTest(PoissonModel model, int columns, int rows)
    {
        if (columns < 1 || rows < 1) throw new ArgumentException("La grilla necesita al menos una columna y una fila.");
        var w = model.Window;
        var b = w.Bounds;
        double dx = b.Width / columns, dy = b.Height / rows;
        int nt = columns * rows;
        var obs = new int[nt];
        var exp = new double[nt];
        var q = model.Quadrature;
        int Tile(Point2D u)
        {
            int c = Quadrature.TileIndex(u.X, b.MinX, b.Width, columns);
            int r = Quadrature.TileIndex(u.Y, b.MinY, b.Height, rows);
            return r * columns + c;
        }
        for (int j = 0; j < q.Count; j++)
        {
            int t = Tile(q.Points[j]);
            if (q.IsData[j]) obs[t]++;
            if (model.Used[j]) exp[t] += q.Weights[j] * model.FittedAtQuadrature[j];
        }
        var tiles = new List<Envelope>();
        var o = new List<int>();
        var e = new List<double>();
        for (int t = 0; t < nt; t++)
        {
            int r = t / columns, c = t % columns;
            var rect = new Envelope(b.MinX + c * dx, b.MinY + r * dy, b.MinX + (c + 1) * dx, b.MinY + (r + 1) * dy);
            if (w.IntersectionArea(rect) <= 0 && obs[t] == 0) continue;
            tiles.Add(rect);
            o.Add(obs[t]);
            e.Add(exp[t]);
        }
        // Como spatstat, los esperados se reescalan para sumar lo mismo que los observados (con intercepto ya
        // coinciden casi exactamente).
        double so = o.Sum(), se = e.Sum();
        if (se > 0) for (int t = 0; t < e.Count; t++) e[t] *= so / se;
        double chi = 0;
        int small = 0;
        for (int t = 0; t < o.Count; t++)
        {
            if (e[t] > 0) chi += (o[t] - e[t]) * (o[t] - e[t]) / e[t];
            if (e[t] < 5) small++;
        }
        int df = o.Count - model.Summary.Parameters;
        double p = df > 0 ? SpecialFunctions.ChiSquaredUpper(chi, df) : double.NaN;
        return new ModelQuadratTest(columns, rows, o.ToArray(), e.ToArray(), tiles.ToArray(), chi, df, p, small);
    }

    /// <summary>
    /// Gráfico de variable al acecho (lurking de spatstat con residuos crudos y la varianza que descuenta la
    /// estimación de los parámetros): residuo acumulado A(z) = n(x: Z ≤ z) − ∫_{Z ≤ z} λ̂, con
    /// Var A(z) ≈ ∫_{Z≤z} λ̂ − b(z)ᵀ I⁻¹ b(z), b(z) = ∫_{Z≤z} λ̂·x(u) du. Una curva que sale de ±2 desvíos indica
    /// que el modelo no capta bien el efecto de Z (falta un término, o la forma no es la correcta).
    /// </summary>
    public static LurkingResult Lurking(PoissonModel model, Covariate covariate)
    {
        var q = model.Quadrature;
        int p = model.Summary.Parameters;
        var idx = new List<int>();
        var z = new double[q.Count];
        Parallel.For(0, q.Count, j => z[j] = model.Used[j] ? covariate.ValueAt(q.Points[j]) : double.NaN);
        for (int j = 0; j < q.Count; j++) if (!double.IsNaN(z[j])) idx.Add(j);
        idx.Sort((a, c) => z[a].CompareTo(z[c]));

        var cov = model.CovarianceMatrix;
        var values = new List<double>();
        var emp = new List<double>();
        var sds = new List<double>();
        double cum = 0, cumMass = 0;
        var bvec = new double[p];
        int k = 0;
        while (k < idx.Count)
        {
            double zk = z[idx[k]];
            while (k < idx.Count && z[idx[k]] == zk)
            {
                int j = idx[k];
                double m = q.Weights[j] * model.FittedAtQuadrature[j];
                cum += (q.IsData[j] ? 1 : 0) - m;
                cumMass += m;
                var row = model.Rows[j];
                for (int c = 0; c < p; c++) bvec[c] += m * row[c];
                k++;
            }
            values.Add(zk);
            emp.Add(cum);
            double v = cumMass - SymmetricMatrix.QuadraticForm(cov, bvec);
            sds.Add(Math.Sqrt(Math.Max(v, 0)));
        }
        double worst = 0, at = double.NaN;
        for (int i = 0; i < values.Count; i++)
        {
            if (!(sds[i] > 0)) continue;
            double ratio = Math.Abs(emp[i]) / sds[i];
            if (ratio > worst) { worst = ratio; at = values[i]; }
        }
        return new LurkingResult(covariate.Name, values.ToArray(), emp.ToArray(), sds.ToArray(), worst, at);
    }

    /// <summary>Reduce un gráfico de variable al acecho a lo sumo <paramref name="maxPoints"/> valores (para dibujarlo y guardarlo).</summary>
    public static LurkingResult Thin(LurkingResult l, int maxPoints = 600)
    {
        int n = l.Value.Length;
        if (n <= maxPoints) return l;
        var keep = Enumerable.Range(0, maxPoints).Select(i => (int)Math.Round((double)i * (n - 1) / (maxPoints - 1))).Distinct().ToArray();
        return l with
        {
            Value = keep.Select(i => l.Value[i]).ToArray(),
            Empirical = keep.Select(i => l.Empirical[i]).ToArray(),
            Sd = keep.Select(i => l.Sd[i]).ToArray(),
        };
    }

    /// <summary>
    /// Residuos suavizados (diagnose.ppm, tipo "smooth"): s(u) = Σⱼ k_σ(u − uⱼ) mⱼ / e(u), con mⱼ la masa del
    /// residuo en cada punto de cuadratura (crudo: 1{dato} − wⱼλ̂ⱼ; Pearson: 1{dato}/√λ̂ⱼ − wⱼ√λ̂ⱼ), kernel
    /// gaussiano y corrección de borde uniforme e(u) = ∫_W k_σ(u − v) dv. En el crudo, s(u) &gt; 0 donde hay más
    /// puntos que los que el modelo predice (en puntos por unidad de área).
    /// </summary>
    public static DensityGrid SmoothedResiduals(PoissonModel model, double sigma, double cellSize, bool pearson = false,
                                                CancellationToken cancel = default)
    {
        if (!(sigma > 0)) throw new ArgumentException("σ debe ser positivo.");
        var q = model.Quadrature;
        var pts = new List<Point2D>();
        var mass = new List<double>();
        for (int j = 0; j < q.Count; j++)
        {
            if (!model.Used[j]) continue;
            double l = model.FittedAtQuadrature[j];
            double m = pearson
                ? (q.IsData[j] ? 1 / Math.Sqrt(l) : 0) - q.Weights[j] * Math.Sqrt(l)
                : (q.IsData[j] ? 1 : 0) - q.Weights[j] * l;
            pts.Add(q.Points[j]);
            mass.Add(m);
        }
        var tree = new KdTree(pts);
        var w = model.Window;
        var b = w.Bounds;
        int nx = Math.Max(1, (int)Math.Ceiling(b.Width / cellSize));
        int ny = Math.Max(1, (int)Math.Ceiling(b.Height / cellSize));
        var ext = new Envelope(b.MinX, b.MinY, b.MinX + nx * cellSize, b.MinY + ny * cellSize);
        var cells = new List<Point2D>();
        var cellIndex = new List<int>();
        for (int r = 0; r < ny; r++)
            for (int c = 0; c < nx; c++)
            {
                var u = new Point2D(ext.MinX + (c + 0.5) * cellSize, ext.MinY + (r + 0.5) * cellSize);
                if (!w.Contains(u)) continue;
                cells.Add(u);
                cellIndex.Add(r * nx + c);
            }
        var opts = new KernelOptions(sigma, KernelType.Gaussian, EdgeCorrection.Uniform);
        var edge = KernelDensity.EdgeWeightsAt(new PointPattern(Array.Empty<Point2D>(), w), opts, cells);
        var values = new double[nx * ny];
        Array.Fill(values, double.NaN);
        double cutoff = 8 * sigma, s2 = 2 * sigma * sigma, norm = 1 / (2 * Math.PI * sigma * sigma);
        Parallel.For(0, cells.Count, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            double s = 0;
            tree.Radius(cells[i], cutoff, (j, d2) => s += mass[j] * Math.Exp(-d2 / s2));
            values[cellIndex[i]] = edge[i] > 0 ? s * norm / edge[i] : double.NaN;
        });
        return new DensityGrid(ext, nx, ny, values);
    }
}
