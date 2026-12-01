using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Models;

namespace PointPatterns.Tests;

/// <summary>Modelos de Gibbs (ppm con interacción, profilepl) comparados con spatstat 3.5.</summary>
public class GibbsTests
{
    private static readonly PoissonModelSpec Stationary = new();

    private static void Match(GibbsFixture.GibbsFit e, GibbsModel m, double tol, string what, bool checkVcov = true)
    {
        var s = m.Summary;
        Assert.Equal(e.Coef.Length, s.Parameters);
        for (int c = 0; c < e.Coef.Length; c++)
        {
            Assert.Equal(e.Names[c], s.Coefficients[c].Name);
            Tol.Close(e.Coef[c]!.Value, s.Coefficients[c].Estimate, tol, $"{what} coef {e.Names[c]}");
            if (!checkVcov) continue;
            Tol.Close(e.Se[c]!.Value, s.Coefficients[c].StdError, tol * 10, $"{what} se {e.Names[c]}");
            for (int k = 0; k < e.Coef.Length; k++)
                Tol.Close(e.Vcov[c][k]!.Value, s.Covariance[c][k], tol * 100, $"{what} vcov[{c},{k}]");
        }
        Tol.Close(e.Logpl, s.LogLikelihood, tol, $"{what} logPL");
        Tol.Close(e.Rbord, s.BorderDistance, 1e-12, $"{what} rbord");
        if (checkVcov) Tol.Close(e.Aic, s.Aic, tol * 10, $"{what} AIC");
    }

    [Fact]
    public void Strauss_on_cells_matches_ppm()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.Strauss(0.1));
        Match(f.Models["strauss"], m, 1e-6, "Strauss");
        Assert.True(m.Gamma[0] < 0.01);
    }

    [Fact]
    public void Strauss_with_trend_matches_ppm()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), new PoissonModelSpec { Trend = SpatialTrend.None, Terms = new[] { new CovariateTerm("x") } },
                               GibbsInteractionSpec.Strauss(0.1), new Dictionary<string, Covariate> { ["x"] = new CoordinateCovariate(true) });
        var e = f.Models["strauss_x"];
        Assert.Equal(e.Coef.Length, m.Summary.Parameters);
        for (int c = 0; c < e.Coef.Length; c++)
        {
            Tol.Close(e.Coef[c]!.Value, m.Summary.Coefficients[c].Estimate, 1e-6, $"coef {e.Names[c]}");
            Tol.Close(e.Se[c]!.Value, m.Summary.Coefficients[c].StdError, 1e-5, $"se {e.Names[c]}");
        }
        Tol.Close(e.Logpl, m.Summary.LogLikelihood, 1e-6, "logPL");
        Tol.Close(e.Aic, m.Summary.Aic, 1e-5, "AIC");
    }

    [Fact]
    public void Hardcore_with_estimated_distance_matches_ppm()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.Hard());
        var e = f.Models["hardcore"];
        Tol.Close(e.Hc!.Value, m.Interaction.HardCoreFor(0, 0), 1e-12, "h");
        Match(e, m, 1e-6, "Hardcore");
    }

    [Fact]
    public void StraussHard_matches_ppm()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.StraussHard(0.1, 0.05));
        Match(f.Models["strausshard"], m, 1e-6, "StraussHard");
    }

    [Fact]
    public void Strauss_below_minimum_distance_gives_gamma_zero()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.Strauss(0.07));
        var e = f.Models["strauss_small"];
        // spatstat se detiene en θ ≈ −32 (γ ≈ 1e-14); aquí γ̂ = 0 exacto y la pseudoverosimilitud es su supremo.
        Assert.Equal(0, m.Gamma[0]);
        Assert.True(m.Summary.LogLikelihood >= e.Logpl - 1e-6);
        Tol.Close(e.Logpl, m.Summary.LogLikelihood, 1e-6, "logPL");
        Tol.Close(e.Coef[0]!.Value, m.Summary.Coefficients[0].Estimate, 1e-6, "intercepto");
    }

    [Fact]
    public void Geyer_on_redwood_matches_ppm()
    {
        var f = GibbsFixture.Load("redwood");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.GeyerSat(0.05, 2));
        Match(f.Models["geyer"], m, 1e-6, "Geyer");
        Assert.True(m.Gamma[0] > 1);
    }

    [Fact]
    public void MultiStrauss_on_amacrine_matches_ppm()
    {
        var f = GibbsFixture.Load("amacrine");
        var m = GibbsModel.Fit(f.ToMarked(), new PoissonModelSpec { Multitype = true }, GibbsInteractionSpec.Strauss(0.04));
        Match(f.Models["multistrauss"], m, 1e-6, "MultiStrauss");
    }

    [Fact]
    public void MultiHard_on_amacrine_matches_ppm()
    {
        var f = GibbsFixture.Load("amacrine");
        var m = GibbsModel.Fit(f.ToMarked(), new PoissonModelSpec { Multitype = true }, GibbsInteractionSpec.Hard());
        var e = f.Models["multihard"];
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
                Tol.Close(e.Hradii![a][b], m.Interaction.HardCoreFor(a, b), 1e-12, $"h[{a},{b}]");
        Match(e, m, 1e-6, "MultiHard");
    }

    [Fact]
    public void Profile_over_r_matches_profilepl()
    {
        var f = GibbsFixture.Load("cells");
        var p = f.Profile!;
        var (best, prof) = GibbsModel.FitProfile(f.ToPattern(), null, Stationary, GibbsInteractionSpec.Strauss(0.1), p.R);
        Tol.Close(p.Best, prof.BestR, 1e-12, "mejor r");
        for (int k = 0; k < p.R.Length; k++) Tol.Close(p.Logpl[k], prof.LogPseudoLikelihood[k], 1e-6, $"logPL r = {p.R[k]}");
        Match(p.Fit, best, 1e-6, "perfil", checkVcov: false);
    }

    [Fact]
    public void Simulated_strauss_respects_interaction_and_count()
    {
        var f = GibbsFixture.Load("cells");
        var m = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.Hard(0.08));
        var counts = new List<int>();
        for (int s = 0; s < 20; s++)
        {
            var (pts, _) = m.Simulate(new Random(Envelopes.SeedFor(5, s)));
            counts.Add(pts.Count);
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++)
                    Assert.True(pts[i].DistanceTo(pts[j]) > 0.08, "par a menos del núcleo duro");
        }
        double mean = counts.Average();
        Assert.InRange(mean, 25, 60);

        // Ajustar el modelo a sus propias simulaciones devuelve parámetros parecidos.
        var st = GibbsModel.Fit(f.ToPattern(), Stationary, GibbsInteractionSpec.Strauss(0.1));
        var est = new List<double>();
        for (int s = 0; s < 10; s++)
        {
            var (pts, _) = st.Simulate(new Random(Envelopes.SeedFor(9, s)));
            var y = new PointPattern(pts, st.Window);
            est.Add(GibbsModel.Fit(y, Stationary, GibbsInteractionSpec.Strauss(0.1)).Summary.Coefficients[0].Estimate);
        }
        Assert.InRange(est.Average(), st.Beta[0] - 1.5, st.Beta[0] + 1.5);
    }
}
