using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Models;
using PointPatterns.Statistics;
using Xunit.Abstractions;

namespace PointPatterns.Tests;

/// <summary>
/// Herramientas del taller de Gimond (fase 6) contra spatstat, con los Starbucks de Massachusetts en km
/// (rescale(X, 1000, "km")) y el logaritmo de la población como covariable.
/// </summary>
public class WorkshopTests
{
    private readonly ITestOutputHelper _out;

    public WorkshopTests(ITestOutputHelper output) => _out = output;

    private const double Exact = 1e-6;

    private static RasterCovariate LogPop(WorkshopFixture f) => f.Logpop.ToCovariate("logpop");

    #region B1: cuadrantes por teselas

    [Fact]
    public void Tessellation_by_manual_breaks_matches_quadratcount()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var cls = CovariateTessellation.Classify(LogPop(f), x.Window, f.TessBreaks.Breaks, includeLowest: false, addInfinities: true);
        Assert.Equal(4, cls.ClassCount);
        Assert.Equal("z ≤ 4", cls.Labels[0]);
        var r = CovariateTessellation.FromRaster(x, cls);
        CheckTess(f.TessBreaks, r);
    }

    [Fact]
    public void Tessellation_by_quantiles_matches_quadratcount()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var z = LogPop(f);
        var br = CovariateTessellation.QuantileBreaks(z, x.Window, 4);
        Tol.AllClose(f.TessQuantiles.Breaks, br, 1e-12, "cuantiles");
        var cls = CovariateTessellation.Classify(z, x.Window, br, includeLowest: true, addInfinities: false);
        CheckTess(f.TessQuantiles, CovariateTessellation.FromRaster(x, cls));
    }

    [Fact]
    public void Tessellation_by_polygons_matches_quadratcount()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var tiles = f.TessPolygons.Tiles
            .Select((t, i) => ($"T{i + 1}", Window.FromRings(t.Rings.Select(r => r.X.Zip(r.Y, (a, b) => new Point2D(a, b))))))
            .ToList();
        var r = CovariateTessellation.FromTiles(x, tiles);
        CheckTess(f.TessPolygons, r);
    }

    private static void CheckTess(WorkshopFixture.TessData e, TessellationTestResult r)
    {
        Assert.Equal(e.Counts, r.Tiles.Select(t => t.Count).ToArray());
        Tol.AllClose(e.Areas, r.Tiles.Select(t => t.Area).ToArray(), Exact, "área");
        for (int k = 0; k < e.Counts.Length; k++) Tol.Close(e.Intensity[k] ?? 0, r.Tiles[k].Intensity, Exact, "intensidad");
        Tol.AllClose(e.Expected, r.Tiles.Select(t => t.Expected).ToArray(), Exact, "esperado");
        Tol.Close(e.Statistic, r.ChiSquared, Exact, "χ²");
        Assert.Equal(e.Df, r.DegreesOfFreedom);
        if (e.P > 1e-300) Tol.Close(e.P, r.PValue, 1e-5, "p");
        else Assert.True(r.PValue < 1e-200);
    }

    [Fact]
    public void Class_region_rings_enclose_the_class_area()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var z = LogPop(f);
        var cls = CovariateTessellation.Classify(z, x.Window, f.TessBreaks.Breaks, false, true);
        for (int k = 0; k < cls.ClassCount; k++)
        {
            var rings = cls.Rings(k);
            // Exteriores horarios (área con signo negativa) y huecos antihorarios: la suma con signo es −área.
            double signed = rings.Sum(r =>
            {
                double s = 0;
                for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) s += r[j].X * r[i].Y - r[i].X * r[j].Y;
                return s / 2;
            });
            Tol.Close(cls.ClassArea(k), -signed, 1e-9, $"anillos de la clase {k}");
        }
    }

    #endregion

    #region B2: rho(z)

    [Fact]
    public void Raster_interpolation_matches_interp_im()
    {
        var f = WorkshopFixture.Starbucks;
        var z = LogPop(f);
        var x = f.ToPattern();
        Tol.AllClose(f.Zx, x.Points.Select(z.InterpolateAt).ToArray(), 1e-10, "interp.im");
        var b = WorkshopFixture.Bei;
        var bf = ModelFixture.Load("bei");
        var elev = bf.Elev!.ToCovariate("elev");
        Tol.AllClose(b.Zx, bf.ToPattern().Points.Select(elev.InterpolateAt).ToArray(), 1e-10, "interp.im bei");
    }

    [Theory]
    [InlineData("ratio")]
    [InlineData("reweight")]
    [InlineData("transform")]
    public void Rhohat_matches_spatstat(string method)
    {
        var f = WorkshopFixture.Starbucks;
        var e = f.Rhohat.Single(r => r.Method == method);
        var m = Enum.Parse<RhohatMethod>(method, ignoreCase: true);
        var r = Rhohat.Compute(f.ToPattern(), LogPop(f), m);
        CheckRhohat(e, r, method);

        var b = WorkshopFixture.Bei;
        var bf = ModelFixture.Load("bei");
        var rb = Rhohat.Compute(bf.ToPattern(), bf.Elev!.ToCovariate("elev"), m);
        CheckRhohat(b.Rhohat.Single(x => x.Method == method), rb, "bei " + method);
    }

    private static void CheckRhohat(WorkshopFixture.RhohatData e, RhohatResult r, string what)
    {
        Tol.Close(e.Sigma, r.Bandwidth, Exact, what + " σ");
        Tol.Close(e.Ave, r.Average, Exact, what + " media");
        Tol.AllClose(e.Z, r.Z, 1e-12, what + " z");
        // density() de R convoluciona por FFT: en las colas, donde ρ̂ es ~1e-13, domina su error de redondeo
        // (~1e-16 del máximo, que en la varianza se vuelve ~1e-10 al tomar la raíz). Se exige 1e-6 relativo donde el
        // valor supera el 1 % del máximo de la curva, y error absoluto ≤ 1e-8 del máximo en el resto.
        Near(e.Rho, r.Rho, Exact, what + " ρ");
        Near(e.Var, r.Variance, Exact, what + " var");
        Near(e.Hi, r.Upper, Exact, what + " hi");
        Near(e.Lo, r.Lower, Exact, what + " lo");
    }

    private static void Near(double[] expected, double[] actual, double tol, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        double scale = expected.Max(Math.Abs);
        for (int i = 0; i < expected.Length; i++)
        {
            double err = Math.Abs(expected[i] - actual[i]);
            Assert.True(err <= tol * Math.Max(Math.Abs(expected[i]), 1e-2 * scale),
                $"{what}[{i}]: esperado {expected[i]:R}, obtenido {actual[i]:R}");
        }
    }

    #endregion

    #region B3 y B4: vecino de orden k

    [Fact]
    public void Nndist_of_order_k_matches_spatstat()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        foreach (var e in f.NndistK)
            Tol.AllClose(e.D, NearestNeighbourOrder.Distances(x, e.K), Exact, $"nndist k={e.K}");
        var curve = NearestNeighbourOrder.Curve(x, x.Count - 1);
        Tol.AllClose(f.Ann, curve.Observed, Exact, "ANN(k)");
        Tol.Close(1 / (2 * Math.Sqrt(x.Intensity)), curve.ExpectedCsr[0], 1e-12, "E[D1]");
        foreach (int k in new[] { 1, 2, 10, 100 })
            Tol.Close(f.Ann[k - 1], NearestNeighbourOrder.MeanDistance(x, k), Exact, $"media k={k}");
    }

    [Fact]
    public void Expected_kth_neighbour_distance_matches_simulation()
    {
        // E[D_k] = Γ(k + ½)/(Γ(k)·√(πλ)) en el plano: se comprueba en un toro (sin borde) simulado.
        var rng = new Random(11);
        const int n = 4000;
        var pts = Enumerable.Range(0, n).Select(_ => new Point2D(rng.NextDouble(), rng.NextDouble())).ToList();
        var copies = new List<Point2D>();
        foreach (int dx in new[] { -1, 0, 1 })
            foreach (int dy in new[] { -1, 0, 1 })
                copies.AddRange(pts.Select(p => new Point2D(p.X + dx, p.Y + dy)));
        var big = new PointPattern(copies, Window.Rectangle(-1, 2, -1, 2));
        int center = 4 * n; // los originales son la copia (0, 0)
        foreach (int k in new[] { 1, 5, 20 })
        {
            double s = 0;
            for (int i = 0; i < n; i++) s += big.Tree.KNearestDistances(center + i, k)[k - 1];
            double obs = s / n, exp = NearestNeighbourOrder.ExpectedCsr(k, n);
            Assert.True(Math.Abs(obs / exp - 1) < 0.03, $"k = {k}: {obs} frente a {exp}");
        }
    }

    [Fact]
    public void Clark_evans_statistic_matches_spatstat()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        Tol.Close(f.ClarkEvansNone, MonteCarloNearestNeighbour.Statistic(x, NearestNeighbourStatistic.ClarkEvansR, 1), Exact, "R");
        Tol.Close(f.Ann[1], MonteCarloNearestNeighbour.Statistic(x, NearestNeighbourStatistic.MeanDistance, 2), Exact, "ANN k=2");
    }

    [Fact]
    public void Monte_carlo_p_values_follow_the_workshop_formula()
    {
        double[] sims = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19 };
        var r = MonteCarloNearestNeighbour.Evaluate(NearestNeighbourStatistic.MeanDistance, 1, 17.5, sims, 1, "CSR");
        Assert.Equal(2, r.Greater);
        Tol.Close(3.0 / 20, r.PTwoSided, 1e-12, "bilateral");   // min(2 + 1, 20 − 2) / 20
        Tol.Close(3.0 / 20, r.PGreater, 1e-12, "mayor");
        Tol.Close(18.0 / 20, r.PLess, 1e-12, "menor");
        var low = MonteCarloNearestNeighbour.Evaluate(NearestNeighbourStatistic.MeanDistance, 1, 0.5, sims, 1, "CSR");
        Tol.Close(1.0 / 20, low.PTwoSided, 1e-12, "bilateral bajo"); // min(19 + 1, 20 − 19) / 20
        Tol.Close(1.0 / 20, low.PLess, 1e-12, "menor bajo");
    }

    [Fact]
    public void Monte_carlo_ann_test_has_nominal_size_under_csr()
    {
        // Calibración: con datos CSR, el test bilateral al 5 % (99 simulaciones) rechaza ≈ 5 % de las veces.
        var w = Window.Rectangle(0, 1, 0, 1);
        int reject = 0;
        const int reps = 400;
        for (int rep = 0; rep < reps; rep++)
        {
            var rng = new Random(1000 + rep);
            var x = new PointPattern(Interaction.Envelopes.UniformPoints(w, 60, rng), w);
            var r = MonteCarloNearestNeighbour.Run(x, NearestNeighbourStatistic.MeanDistance, 1,
                Interaction.Envelopes.Csr(x, fixedCount: true), 99, 5000 + rep, "CSR");
            // bilateral al 5 %: cada cola al 2,5 % (p ≤ 0,025 con la fórmula del taller)
            if (r.PTwoSided <= 0.025) reject++;
        }
        double rate = (double)reject / reps;
        Assert.True(rate is > 0.02 and < 0.09, $"tasa de rechazo {rate:P1}");
    }

    #endregion

    #region B9: kernel de disco

    [Fact]
    public void Disc_kernel_matches_spatstat()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        foreach (var d in f.Disc)
        {
            var o = new KernelOptions(d.Sigma, KernelType.Disc, EdgeCorrection.None);
            Tol.AllClose(d.Noedge, KernelDensity.AtPoints(x, o, leaveOneOut: false), Exact, $"disco σ={d.Sigma}");
            // e(x) exacto: la referencia usa un polígono de 32768 lados para el disco (error relativo < 1e-7).
            var e = KernelDensity.EdgeWeightsAt(x, new KernelOptions(d.Sigma, KernelType.Disc, EdgeCorrection.Uniform), x.Points);
            Tol.AllClose(d.EdgeMass, e, 2e-6, $"e(x) disco σ={d.Sigma}");

            // Superficie: spatstat discretiza puntos y kernel en píxeles (FFT); se compara máximo e integral con la
            // tolerancia de 5 % de las pruebas de kernel.
            var g = d.Grid;
            var grid = KernelDensity.OnGrid(x, new KernelOptions(d.Sigma, KernelType.Disc, EdgeCorrection.Uniform),
                new Envelope(g.Xmin, g.Ymin, g.Xmax, g.Ymax), g.Columns, g.Rows);
            double max = grid.Values.Where(v => !double.IsNaN(v)).Max();
            Assert.True(Math.Abs(max / d.GridMax - 1) < 0.05, $"máximo {max} frente a {d.GridMax}");
            Assert.True(Math.Abs(grid.Integral() / d.GridIntegral - 1) < 0.05, $"integral {grid.Integral()} frente a {d.GridIntegral}");
        }
        Tol.Close(1.0, KernelProfile.RadialMass(KernelType.Disc, 2, 4), 1e-15, "masa total");
        Tol.Close(1 / (Math.PI * 16), KernelProfile.Density(KernelType.Disc, 2, 1), 1e-15, "altura 1/(πR²)");
    }

    #endregion

    #region B6: Poisson con λ proporcional a un ráster

    [Fact]
    public void Raster_poisson_places_points_in_proportion_to_the_raster()
    {
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var pop = f.Pop.ToCovariate("pop");
        var model = new RasterIntensity(pop, x.Window, RasterCountMode.Fixed, 171);
        var cls = CovariateTessellation.Classify(LogPop(f), x.Window, new[] { 4.0, 6.0, 8.0 }, false, true);
        // Masa esperada de cada clase: Σ pop en sus píxeles / Σ pop.
        var mass = new double[cls.ClassCount];
        for (int k = 0; k < cls.ClassOf.Length; k++)
            if (cls.ClassOf[k] >= 0 && pop.Values[k] > 0) mass[cls.ClassOf[k]] += pop.Values[k];
        double tot = mass.Sum();
        var counts = new double[cls.ClassCount];
        var rng = new Random(3);
        const int reps = 200;
        for (int i = 0; i < reps; i++)
        {
            var (pts, _) = model.Simulate(rng);
            Assert.Equal(171, pts.Count);
            Assert.All(pts, p => Assert.True(x.Window.Contains(p)));
            foreach (var p in pts) { int c = cls.ClassAt(p); if (c >= 0) counts[c]++; }
        }
        double n = reps * 171.0;
        for (int k = 0; k < mass.Length; k++)
        {
            double e = n * mass[k] / tot, sd = Math.Sqrt(n * mass[k] / tot * (1 - mass[k] / tot));
            Assert.True(Math.Abs(counts[k] - e) <= 5 * sd + 0.02 * e, $"clase {k}: {counts[k]} frente a {e:F0}");
        }

        var pois = new RasterIntensity(pop, x.Window, RasterCountMode.PoissonMean, 171);
        double mean = Enumerable.Range(0, 400).Average(i => pois.Simulate(new Random(100 + i)).Points.Count);
        Assert.True(Math.Abs(mean - 171) < 4 * Math.Sqrt(171.0 / 400), $"media {mean}");
        var asIs = new RasterIntensity(pop, x.Window, RasterCountMode.RasterIsIntensity);
        Tol.Close(asIs.Integral, asIs.Count, 1e-12, "∫Z");
        Tol.Close(171 * pop.Values[pop.PixelIndex(x.Points[0])] / model.Integral, model.IntensityAt(x.Points[0]), 1e-12, "λ(u)");
    }

    #endregion

    #region B7: efecto de una covariable

    [Fact]
    public void Effect_function_matches_effectfun()
    {
        var bf = ModelFixture.Load("bei");
        var b = WorkshopFixture.Bei;
        var x = bf.ToPattern();
        var cov = new Dictionary<string, Covariate> { ["elev"] = bf.Elev!.ToCovariate("elev"), ["grad"] = bf.Grad!.ToCovariate("grad") };
        var fixedGrad = new Dictionary<string, double> { ["grad"] = b.GradMean };
        foreach (var (form, e) in new[] { (TermForm.Linear, b.Linear), (TermForm.Quadratic, b.Quadratic) })
        {
            var spec = new PoissonModelSpec { Terms = new[] { new CovariateTerm("elev", form), new CovariateTerm("grad") } };
            var m = PoissonModel.Fit(x, spec, cov);
            Tol.AllClose(e.Coef, m.Beta, Exact, form + " β");
            var r = m.Effect("elev", fixedGrad);
            Tol.AllClose(e.Z, r.Z, 1e-12, form + " z");
            Tol.AllClose(e.Lambda, r.Lambda, Exact, form + " λ");
            Tol.AllClose(e.Se, r.StdError, 1e-5, form + " EE");
            Tol.AllClose(e.Hi, r.Upper, 1e-5, form + " hi");
            Tol.AllClose(e.Lo, r.Lower, 1e-5, form + " lo");
            Assert.Equal(b.GradMean, r.FixedValues["grad"]);
        }
    }

    #endregion

    #region B8: envolventes de G y F bajo el modelo ajustado

    [Fact]
    public void Model_G_envelope_test_is_calibrated_and_detects_clustering()
    {
        var w = Window.Rectangle(0, 1, 0, 1);
        var spec = new PoissonModelSpec();
        int reject = 0;
        const int reps = 200;
        for (int rep = 0; rep < reps; rep++)
        {
            var rng = new Random(70 + rep);
            var x = new PointPattern(Interaction.Envelopes.UniformPoints(w, Interaction.Envelopes.Poisson(rng, 60), rng), w);
            var m = PoissonModel.Fit(x, spec);
            var (_, env) = ProcessEnvelopes.Function(m, x, Interaction.FunctionKind.G, new Interaction.SummaryFunctionOptions(),
                new Interaction.EnvelopeOptions { Simulations = 19, Seed = 900 + rep });
            if (Interaction.Envelopes.Dclf(env).PValue <= 0.05) reject++;
        }
        double rate = (double)reject / reps;
        Assert.True(rate is > 0.01 and < 0.11, $"tasa de rechazo DCLF con G: {rate:P1}");

        // Un patrón de Thomas muy agregado se rechaza bajo el Poisson ajustado, con G y con F.
        var thomas = ClusterModel.FromParameters(w, ClusterKind.Thomas, 10, 10, 0.02);
        var y = new PointPattern(thomas.Simulate(new Random(5)).Points, w);
        var my = PoissonModel.Fit(y, spec);
        foreach (var kind in new[] { Interaction.FunctionKind.G, Interaction.FunctionKind.F })
        {
            var (obs, env) = ProcessEnvelopes.Function(my, y, kind, new Interaction.SummaryFunctionOptions(),
                new Interaction.EnvelopeOptions { Simulations = 39, Seed = 1 });
            Assert.Equal(Interaction.EdgeCorrectionKind.KaplanMeier, obs.Preferred);
            Assert.True(Interaction.Envelopes.Dclf(env).PValue <= 0.05, $"{kind}: DCLF no rechaza");
            Assert.True(Interaction.Envelopes.Mad(env).PValue <= 0.05, $"{kind}: MAD no rechaza");
        }
    }

    #endregion

    #region B5: unidades del informe

    [Fact]
    public void Rescaling_units_changes_intercept_by_two_log_factor_and_keeps_slopes()
    {
        // m → km: factor 1/1000. Como rescale() de spatstat: β₀ pasa a β₀ − 2·ln(factor), las pendientes de las
        // covariables ráster no cambian y las de x, y se dividen por el factor.
        var bf = ModelFixture.Load("bei");
        var x = bf.ToPattern();
        const double f = 0.001;
        // Covariable suave (sin empates de píxel que el redondeo pueda resolver distinto al reescalar).
        static double Z(Point2D u) => Math.Sin(u.X / 200) + Math.Cos(u.Y / 90);
        var spec = new PoissonModelSpec { Terms = new[] { new CovariateTerm("elev") }, Trend = SpatialTrend.Linear };
        var m = PoissonModel.Fit(x, spec, new Dictionary<string, Covariate> { ["elev"] = new FunctionCovariate("elev", Z) });
        var ms = PoissonModel.Fit(x.Scaled(f), spec,
            new Dictionary<string, Covariate> { ["elev"] = new FunctionCovariate("elev", u => Z(new Point2D(u.X / f, u.Y / f))) });
        // En coordenadas originales (las del ajuste están centradas y reescaladas, y no cambian con la unidad).
        var b = m.OriginalCoordinateCoefficients().Beta;
        var bs = ms.OriginalCoordinateCoefficients().Beta;
        Tol.Close(b[0] - 2 * Math.Log(f), bs[0], 1e-7, "β₀");
        Tol.Close(b[1], bs[1], 1e-6, "elev");
        Tol.Close(b[2] / f, bs[2], 1e-6, "x");
        Tol.Close(b[3] / f, bs[3], 1e-6, "y");
        Tol.Close(m.Beta[2], ms.Beta[2], 1e-6, "x centrada");
        Tol.Close(m.Summary.LogLikelihood - x.Count * 2 * Math.Log(f), ms.Summary.LogLikelihood, 1e-9, "logL");

        // ANN en km y ρ̂ en puntos por km²
        var sw = WorkshopFixture.Starbucks;
        var xs = sw.ToPattern();
        Tol.Close(NearestNeighbourOrder.MeanDistance(xs, 2) / f, NearestNeighbourOrder.MeanDistance(xs.Scaled(1 / f), 2), 1e-12, "ANN");
        var z = LogPop(sw);
        var r1 = Rhohat.Compute(xs, z);
        var r2 = Rhohat.Compute(xs.Scaled(1 / f), z.Scaled(1 / f));
        Tol.Close(r1.Rho[300] * f * f, r2.Rho[300], 1e-9, "ρ̂ por unidad²");
    }

    #endregion

    #region Valores del taller (los que informa el add-in con los Starbucks en km)

    [Fact]
    public void Workshop_values_with_the_starbucks_data()
    {
        const int seed = 20261201;
        var f = WorkshopFixture.Starbucks;
        var x = f.ToPattern();
        var logpop = LogPop(f);
        var pop = f.Pop.ToCovariate("pop");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string N(double v) => v.ToString("G6", inv);

        var cls = CovariateTessellation.Classify(logpop, x.Window, new[] { 4.0, 6.0, 8.0 }, false, true);
        var t = CovariateTessellation.FromRaster(x, cls);
        foreach (var tile in t.Tiles) _out.WriteLine($"tesela {tile.Label}: n = {tile.Count}, área = {N(tile.Area)} km², λ = {N(tile.Intensity)} por km²");
        _out.WriteLine($"χ² = {N(t.ChiSquared)}, gl = {t.DegreesOfFreedom}, p = {t.PValue:E3}");

        var rho = Rhohat.Compute(x, logpop);
        for (int z = 4; z <= 10; z++)
            _out.WriteLine($"ρ̂({z}) = {N(rho.At(z))} [{N(rho.LowerAt(z))}; {N(rho.UpperAt(z))}]");
        _out.WriteLine($"ρ̂: σ = {N(rho.Bandwidth)}, media = {N(rho.Average)}");

        foreach (int k in new[] { 1, 2, 10, 100 })
            _out.WriteLine($"ANN({k}) = {N(NearestNeighbourOrder.MeanDistance(x, k))} km");

        var csr = MonteCarloNearestNeighbour.Run(x, NearestNeighbourStatistic.MeanDistance, 1, Interaction.Envelopes.Csr(x, true), 599, seed, "CSR");
        var model = new RasterIntensity(pop, x.Window, RasterCountMode.Fixed, x.Count);
        var inh = MonteCarloNearestNeighbour.Run(x, NearestNeighbourStatistic.MeanDistance, 1,
            rng => new PointPattern(model.Simulate(rng).Points, x.Window), 599, seed, "pop");
        _out.WriteLine($"MC CSR: obs {N(csr.Observed)}, media sim {N(csr.SimulatedMean)}, N+ = {csr.Greater}, p bilateral = {N(csr.PTwoSided)}");
        _out.WriteLine($"MC λ∝pop: obs {N(inh.Observed)}, media sim {N(inh.SimulatedMean)}, N+ = {inh.Greater}, p bilateral = {N(inh.PTwoSided)}, p menor = {N(inh.PLess)}");
        Assert.Equal(1.0 / 600, csr.PTwoSided, 12); // el ANN observado (3,28 km) es mucho menor que bajo CSR

        var b = x.Window.Bounds;
        var disc = KernelDensity.OnSquareGrid(x, new KernelOptions(50, KernelType.Disc, EdgeCorrection.Uniform), Math.Max(b.Width, b.Height) / 250);
        double dmax = disc.Values.Where(v => !double.IsNaN(v)).Max();
        _out.WriteLine($"Kernel de disco σ = 50 km (R = 100 km), borde uniforme: máximo {N(dmax)} por km²; spatstat (77 × 150 píxeles): {N(f.Disc.Single(d => d.Sigma == 50).GridMax)}");
    }

    #endregion
}
