using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Models;

namespace PointPatterns.Tests;

/// <summary>Modelos de Poisson (ppm) y sus diagnósticos comparados con spatstat 3.5.</summary>
public class ModelTests
{
    private const double Tight = 1e-6;

    private static Dictionary<string, Covariate> BeiCovariates(ModelFixture f) => new()
    {
        ["elev"] = f.Elev!.ToCovariate("elev"),
        ["grad"] = f.Grad!.ToCovariate("grad"),
    };

    private static void MatchFit(ModelFixture.FitData e, PoissonModel m, double tol, bool checkNames = true)
    {
        var s = m.Summary;
        Assert.Equal(e.Coef.Length, s.Parameters);
        for (int c = 0; c < e.Coef.Length; c++)
        {
            if (checkNames && e.Names[c] != "log(lambda)") Assert.Equal(e.Names[c], s.Coefficients[c].Name);
            Tol.Close(e.Coef[c], s.Coefficients[c].Estimate, tol, $"{e.Formula} coef {e.Names[c]}");
            Tol.Close(e.Se[c], s.Coefficients[c].StdError, tol, $"{e.Formula} se {e.Names[c]}");
            for (int k = 0; k < e.Coef.Length; k++)
                Tol.Close(e.Vcov[c][k], s.Covariance[c][k], tol * 10, $"{e.Formula} vcov[{c},{k}]");
        }
        Tol.Close(e.Loglik, s.LogLikelihood, tol, $"{e.Formula} logLik");
        Tol.Close(e.Aic, s.Aic, tol, $"{e.Formula} AIC");
    }

    private static PoissonModelSpec Spec(SpatialTrend trend = SpatialTrend.None, bool multitype = false, bool interaction = false,
                                         params CovariateTerm[] terms) =>
        new() { Terms = terms, Trend = trend, Multitype = multitype, TypeInteraction = interaction };

    #region bei: covariables ráster

    [Fact]
    public void Bei_default_quadrature_matches_spatstat()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var q = Quadrature.Build(x);
        Assert.Equal(130, q.DummyGrid);
        Assert.Equal(f.Models["m1"].Ndummy, q.Count - q.DataCount);
        Tol.Close(f.Models["m1"].TotalWeight, q.Weights.Sum(), 1e-12, "peso total");
    }

    [Fact]
    public void Raster_lookup_uses_nearest_pixel_like_spatstat()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var elev = f.Elev!.ToCovariate("elev");
        var grad = f.Grad!.ToCovariate("grad");
        for (int i = 0; i < x.Count; i++)
        {
            Tol.Close(f.ElevAtData![i], elev.ValueAt(x.Points[i]), 1e-12, $"elev[{i}]");
            Tol.Close(f.GradAtData![i], grad.ValueAt(x.Points[i]), 1e-12, $"grad[{i}]");
        }
    }

    public static IEnumerable<object[]> BeiModels => new[]
    {
        new object[] { "m0" }, new object[] { "m1" }, new object[] { "m2" }, new object[] { "m3" }, new object[] { "m4" },
    };

    private static PoissonModelSpec BeiSpec(string model) => model switch
    {
        "m0" => Spec(),
        "m1" => Spec(terms: new[] { new CovariateTerm("elev"), new CovariateTerm("grad") }),
        "m2" => Spec(terms: new[] { new CovariateTerm("elev", TermForm.Quadratic), new CovariateTerm("grad") }),
        "m3" => Spec(SpatialTrend.Linear, terms: new[] { new CovariateTerm("elev"), new CovariateTerm("grad") }),
        "m4" => Spec(terms: new[] { new CovariateTerm("grad", TermForm.Log), new CovariateTerm("elev") }),
        _ => throw new ArgumentException(model),
    };

    [Theory]
    [MemberData(nameof(BeiModels))]
    public void Bei_models_match_ppm(string model)
    {
        var f = ModelFixture.Load("bei");
        var m = PoissonModel.Fit(f.ToPattern(), BeiSpec(model), BeiCovariates(f));
        Assert.True(m.Summary.Converged);
        MatchFit(f.Models[model], m, Tight);
        var fitted = m.FittedAtData();
        for (int i = 0; i < fitted.Length; i++) Tol.Close(f.Models[model].FittedData[i], fitted[i], Tight, $"{model} λ̂[{i}]");
    }

    [Fact]
    public void Homogeneous_model_is_n_over_area()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var m = PoissonModel.Fit(x, Spec());
        Tol.Close(x.Intensity, Math.Exp(m.Beta[0]), 1e-10, "λ");
        Tol.Close(1 / Math.Sqrt(x.Count), m.Summary.Coefficients[0].StdError, 1e-8, "se");
        Assert.True(Math.Abs(m.Summary.RawResidualTotal) < 1e-6);
    }

    [Fact]
    public void Likelihood_ratio_tests_match_anova()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var cov = BeiCovariates(f);
        var m0 = PoissonModel.Fit(x, BeiSpec("m0"), cov);
        var m1 = PoissonModel.Fit(x, BeiSpec("m1"), cov);
        var m2 = PoissonModel.Fit(x, BeiSpec("m2"), cov);
        foreach (var (e, t) in new[] { (f.LrtM0M1!, PoissonDiagnostics.Compare(m0.Summary, m1.Summary)),
                                       (f.LrtM1M2!, PoissonDiagnostics.Compare(m1.Summary, m2.Summary)) })
        {
            Assert.Equal(e.Df, t.Df);
            Tol.Close(e.Deviance, t.Deviance, 1e-5, "desviación");
            if (e.P > 1e-300) Tol.Close(e.P, t.PValue, 1e-4, "p");
        }
    }

    [Fact]
    public void Drop_one_equals_separate_fits()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var cov = BeiCovariates(f);
        var m1 = PoissonModel.Fit(x, BeiSpec("m1"), cov);
        var drops = PoissonDiagnostics.DropOne(m1);
        Assert.Equal(new[] { "elev", "grad" }, drops.Select(d => d.Term).ToArray());
        var onlyGrad = PoissonModel.Fit(x, Spec(terms: new CovariateTerm("grad")), cov);
        Tol.Close(2 * (m1.Summary.LogLikelihood - onlyGrad.Summary.LogLikelihood), drops[0].Test.Deviance, 1e-9, "sin elev");
    }

    [Fact]
    public void Model_quadrat_test_matches_spatstat()
    {
        var f = ModelFixture.Load("bei");
        var m1 = PoissonModel.Fit(f.ToPattern(), BeiSpec("m1"), BeiCovariates(f));
        var e = f.Quadrat!;
        var t = PoissonDiagnostics.QuadratTest(m1, e.Nx, e.Ny);
        // spatstat ordena las teselas por filas, de arriba hacia abajo, y de izquierda a derecha.
        for (int k = 0; k < e.Observed.Length; k++)
        {
            int rowFromTop = k / e.Nx, col = k % e.Nx;
            int mine = (e.Ny - 1 - rowFromTop) * e.Nx + col;
            Assert.Equal(e.Observed[k], t.Observed[mine]);
            // spatstat integra λ̂ sobre una imagen de píxeles; aquí se usa la cuadratura del ajuste.
            Tol.Close(e.Expected[k], t.Expected[mine], 0.02, $"esperado[{k}]");
        }
        Tol.Close(e.Statistic, t.ChiSquared, 0.05, "X²");
        Assert.Equal(e.Df, t.Df);
    }

    [Fact]
    public void Lurking_variable_plot_matches_spatstat()
    {
        var f = ModelFixture.Load("bei");
        var cov = BeiCovariates(f);
        var m1 = PoissonModel.Fit(f.ToPattern(), BeiSpec("m1"), cov);
        // lurking() de spatstat busca el píxel con nearest.pixel, que en los empates exactos (puntos de datos a
        // mitad de camino entre dos centros) elige el otro píxel que ppm(); se reproduce esa regla aquí.
        var img = f.Elev!;
        double step = (img.Xmax - img.Xmin) / img.Columns;
        var strict = new FunctionCovariate("elev", u =>
        {
            int c = Math.Clamp((int)Math.Round(1 + (u.X - img.Xmin) / step - 0.5, MidpointRounding.ToEven) - 1, 0, img.Columns - 1);
            int r = Math.Clamp((int)Math.Round(1 + (u.Y - img.Ymin) / step - 0.5, MidpointRounding.ToEven) - 1, 0, img.Rows - 1);
            return img.Values[r * img.Columns + c] ?? double.NaN;
        });
        var l = PoissonDiagnostics.Lurking(m1, strict);
        var e = f.Lurking!;
        int At(double z)
        {
            int idx = Array.BinarySearch(l.Value, z);
            return idx >= 0 ? idx : ~idx - 1;
        }
        for (int k = 0; k < e.Covariate.Length; k++)
            Assert.True(Math.Abs(e.Value[k] - l.Empirical[At(e.Covariate[k])]) <= 1e-5 * Math.Max(1, Math.Abs(e.Value[k])),
                $"residuo acumulado[{k}] en z = {e.Covariate[k]}: {e.Value[k]} frente a {l.Empirical[At(e.Covariate[k])]}");
        int compared = 0;
        for (int k = 0; k < e.TheoCovariate.Length; k++)
        {
            int i = At(e.TheoCovariate[k]);
            if (i < 0) continue;
            Assert.True(Math.Abs(e.TheoSd[k] - l.Sd[i]) <= 1e-4 * e.TheoSd.Max(), $"desvío[{k}]: {e.TheoSd[k]} frente a {l.Sd[i]}");
            compared++;
        }
        Assert.True(compared > 10, $"pocos desvíos comparados ({compared})");
    }

    [Fact]
    public void Inhomogeneous_K_and_g_match_spatstat()
    {
        var f = ModelFixture.Load("bei");
        var x = f.ToPattern();
        var lam = f.Models["m1"].FittedData;
        var e = f.Kinhom!;
        var corr = new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate };
        var k = InhomogeneousFunctions.K(x, lam, new SummaryFunctionOptions { R = e.R, Corrections = corr });
        var k0 = InhomogeneousFunctions.K(x, lam, new SummaryFunctionOptions { R = e.R, Corrections = corr }, renormalise: false);
        for (int i = 1; i < e.R.Length; i++)
        {
            Tol.Close(e.Iso[i]!.Value, k[EdgeCorrectionKind.Isotropic][i], Tight, $"Kinhom iso[{i}]");
            Tol.Close(e.Trans[i]!.Value, k[EdgeCorrectionKind.Translate][i], Tight, $"Kinhom trans[{i}]");
            Tol.Close(e.IsoRaw[i]!.Value, k0[EdgeCorrectionKind.Isotropic][i], Tight, $"Kinhom iso sin renormalizar[{i}]");
            Tol.Close(e.TransRaw[i]!.Value, k0[EdgeCorrectionKind.Translate][i], Tight, $"Kinhom trans sin renormalizar[{i}]");
        }
        var g = f.Pcfinhom!;
        var gi = InhomogeneousFunctions.Pcf(x, lam, new SummaryFunctionOptions { R = g.R, Corrections = corr });
        for (int i = 1; i < g.R.Length; i++)
        {
            Tol.Close(g.Trans[i]!.Value, gi[EdgeCorrectionKind.Translate][i], Tight, $"pcfinhom trans[{i}]");
            Tol.Close(g.Iso[i]!.Value, gi[EdgeCorrectionKind.Isotropic][i], Tight, $"pcfinhom iso[{i}]");
        }
    }

    #endregion

    #region copper: covariable de distancia

    private static DistanceCovariate CopperDistance(ModelFixture f)
    {
        var l = f.Lines!;
        var segs = Enumerable.Range(0, l.X0.Length).Select(i => (new Point2D(l.X0[i], l.Y0[i]), new Point2D(l.X1[i], l.Y1[i])));
        return new DistanceCovariate("d", segs);
    }

    [Fact]
    public void Distance_covariate_matches_distfun()
    {
        var f = ModelFixture.Load("copper");
        var x = f.ToPattern();
        var d = CopperDistance(f);
        for (int i = 0; i < x.Count; i++) Tol.Close(f.DistAtData![i], d.ValueAt(x.Points[i]), 1e-10, $"d[{i}]");
        // y en puntos arbitrarios, contra la fuerza bruta
        var rng = new Random(3);
        var b = x.Window.Bounds;
        var l = f.Lines!;
        for (int k = 0; k < 500; k++)
        {
            var u = new Point2D(b.MinX - 5 + rng.NextDouble() * (b.Width + 10), b.MinY - 5 + rng.NextDouble() * (b.Height + 10));
            double brute = Enumerable.Range(0, l.X0.Length).Min(i => DistanceCovariate.SegmentDistance(u, new Point2D(l.X0[i], l.Y0[i]), new Point2D(l.X1[i], l.Y1[i])));
            Tol.Close(brute, d.ValueAt(u), 1e-12, "distancia");
        }
    }

    [Fact]
    public void Copper_distance_models_match_ppm()
    {
        var f = ModelFixture.Load("copper");
        var x = f.ToPattern();
        var cov = new Dictionary<string, Covariate> { ["d"] = CopperDistance(f) };
        MatchFit(f.Models["m1"], PoissonModel.Fit(x, Spec(terms: new CovariateTerm("d")), cov), Tight);
        MatchFit(f.Models["m2"], PoissonModel.Fit(x, Spec(terms: new CovariateTerm("d", TermForm.Quadratic)), cov), Tight);
    }

    #endregion

    #region Multitipo

    public static IEnumerable<object[]> MultitypeData => new[] { new object[] { "amacrine" }, new object[] { "lansing" } };

    [Theory]
    [MemberData(nameof(MultitypeData))]
    public void Multitype_quadrature_replicates_dummies_per_type(string name)
    {
        var f = ModelFixture.Load(name);
        var x = f.ToMarked();
        var q = Quadrature.Build(x);
        for (int k = 0; k < x.TypeCount; k++)
        {
            Assert.Equal(f.DummyByType![k], Enumerable.Range(0, q.Count).Count(j => !q.IsData[j] && q.Marks[j] == k));
            Tol.Close(x.Window.Area, Enumerable.Range(0, q.Count).Where(j => q.Marks[j] == k).Sum(j => q.Weights[j]), 1e-12, $"peso del tipo {k}");
        }
    }

    [Theory]
    [MemberData(nameof(MultitypeData))]
    public void Multitype_models_match_ppm(string name)
    {
        var f = ModelFixture.Load(name);
        var x = f.ToMarked();
        var m0 = PoissonModel.Fit(x, Spec(multitype: true));
        var m1 = PoissonModel.Fit(x, Spec(SpatialTrend.Linear, multitype: true));
        var m2 = PoissonModel.Fit(x, new PoissonModelSpec
        {
            Multitype = true, TypeInteraction = true,
            Terms = new[] { new CovariateTerm("x") },
        }, new Dictionary<string, Covariate> { ["x"] = new FunctionCovariate("x", u => u.X) });
        MatchFit(f.Models["m0"], m0, Tight);
        MatchFit(f.Models["m1"], m1, Tight);
        MatchFit(f.Models["m2"], m2, Tight);
        var lrt = PoissonDiagnostics.Compare(m0.Summary, m1.Summary);
        Tol.Close(f.LrtM0M1!.Deviance, lrt.Deviance, 1e-5, "desviación");
        Assert.Equal(f.LrtM0M1.Df, lrt.Df);
        // λ̂ de cada punto según su tipo
        var fitted = m1.FittedAtData();
        for (int i = 0; i < fitted.Length; i++) Tol.Close(f.Models["m1"].FittedData[i], fitted[i], Tight, $"λ̂[{i}]");
    }

    #endregion

    #region Ventana poligonal

    [Fact]
    public void Polygonal_window_with_spatstat_quadrature_matches_exactly()
    {
        var f = ModelFixture.Load("letterR");
        var x = f.ToPattern();
        var qd = f.Quadrature!;
        var q = Quadrature.FromArrays(qd.X.Zip(qd.Y, (a, b) => new Point2D(a, b)).ToList(), qd.W, qd.IsData);
        var m = PoissonModel.Fit(q, x.Count, x.Window, Spec(SpatialTrend.Linear), null, null, null);
        MatchFit(f.Models["m1"], m, Tight);
    }

    [Fact]
    public void Polygonal_window_with_exact_tile_areas_is_close_to_spatstat()
    {
        var f = ModelFixture.Load("letterR");
        var x = f.ToPattern();
        var m = PoissonModel.Fit(x, Spec(SpatialTrend.Linear));
        var e = f.Models["m1"];
        // Solo se pierde el área de teselas mínimas del borde donde no cae ningún punto de la subgrilla.
        Tol.Close(x.Window.Area, m.Quadrature.Weights.Sum(), 1e-3, "peso total ≈ |W|");
        // spatstat reparte los pesos sobre una máscara de píxeles; la diferencia es de cuadratura.
        for (int c = 0; c < e.Coef.Length; c++)
            Assert.True(Math.Abs(e.Coef[c] - m.Beta[c]) < 0.1 * e.Se[c], $"coef {e.Names[c]}: {e.Coef[c]} frente a {m.Beta[c]}");
    }

    #endregion

    #region Simulación y envolventes

    [Fact]
    public void Simulated_counts_follow_the_fitted_intensity()
    {
        var f = ModelFixture.Load("bei");
        var m1 = PoissonModel.Fit(f.ToPattern(), BeiSpec("m1"), BeiCovariates(f));
        var bounds = m1.IntensityBounds();
        double expected = m1.ExpectedCount();
        var t = PoissonDiagnostics.QuadratTest(m1, 4, 2);
        var sums = new double[t.Expected.Length];
        int nsim = 40;
        double total = 0;
        for (int s = 0; s < nsim; s++)
        {
            var (pts, _) = m1.Simulate(new Random(100 + s), bounds);
            total += pts.Count;
            var b = m1.Window.Bounds;
            foreach (var p in pts)
            {
                int c = Math.Min(3, (int)((p.X - b.MinX) / (b.Width / 4)));
                int r = Math.Min(1, (int)((p.Y - b.MinY) / (b.Height / 2)));
                sums[r * 4 + c]++;
            }
        }
        double mean = total / nsim;
        Assert.True(Math.Abs(mean - expected) < 4 * Math.Sqrt(expected / nsim), $"media {mean} frente a {expected}");
        for (int k = 0; k < sums.Length; k++)
        {
            double mk = sums[k] / nsim;
            Assert.True(Math.Abs(mk - t.Expected[k]) < 5 * Math.Sqrt(t.Expected[k] / nsim), $"tesela {k}: {mk} frente a {t.Expected[k]}");
        }
    }

    [Fact]
    public void Model_envelope_of_inhomogeneous_L_runs_and_is_reproducible()
    {
        var f = ModelFixture.Load("copper");
        var x = f.ToPattern();
        var cov = new Dictionary<string, Covariate> { ["d"] = CopperDistance(f) };
        var m = PoissonModel.Fit(x, Spec(terms: new CovariateTerm("d")), cov);
        var fo = new SummaryFunctionOptions { Corrections = new[] { EdgeCorrectionKind.Isotropic } };
        var obs = ModelEnvelopes.Observed(m, x, FunctionKind.L, fo);
        var opts = new EnvelopeOptions { Simulations = 19, Seed = 7 };
        var e1 = ModelEnvelopes.Compute(m, obs, EdgeCorrectionKind.Isotropic, fo, opts);
        var e2 = ModelEnvelopes.Compute(m, obs, EdgeCorrectionKind.Isotropic, fo, opts);
        Assert.Equal(e1.Lower, e2.Lower);
        Assert.False(e1.UsesTheory);
        Assert.Contains(e1.Upper, v => double.IsFinite(v) && v > 0);
    }

    #endregion
}
