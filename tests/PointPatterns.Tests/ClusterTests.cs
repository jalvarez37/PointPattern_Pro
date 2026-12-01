using PointPatterns.Interaction;
using PointPatterns.Models;

namespace PointPatterns.Tests;

/// <summary>Modelos de Cox por contraste mínimo (kppm) comparados con spatstat 3.5.</summary>
public class ClusterTests
{
    public static IEnumerable<object[]> Fits => new[]
    {
        new object[] { "thomas_K", ClusterKind.Thomas, ContrastStatistic.K },
        new object[] { "matclust_K", ClusterKind.MaternCluster, ContrastStatistic.K },
        new object[] { "lgcp_K", ClusterKind.Lgcp, ContrastStatistic.K },
        new object[] { "thomas_pcf", ClusterKind.Thomas, ContrastStatistic.Pcf },
    };

    private static double[] Values(double?[] v) => v.Select(x => x ?? double.NaN).ToArray();

    [Theory]
    [MemberData(nameof(Fits))]
    public void Theoretical_function_matches_spatstat(string name, ClusterKind kind, ContrastStatistic stat)
    {
        var e = GibbsFixture.Load("redwood").Cox![name];
        var par = e.Par.Values.ToArray();
        var th = ClusterModel.Theoretical(kind, stat, par, e.R);
        for (int k = 0; k < e.R.Length; k++)
            if (e.Fit[k] is double v && e.R[k] >= e.Rmin) Tol.Close(v, th[k], 1e-6, $"{name} r = {e.R[k]}");
    }

    [Theory]
    [MemberData(nameof(Fits))]
    public void Minimum_contrast_matches_kppm(string name, ClusterKind kind, ContrastStatistic stat)
    {
        var e = GibbsFixture.Load("redwood").Cox![name];
        var (par, value, _) = ClusterModel.FitContrast(kind, stat, e.R, Values(e.Obs), e.Lambda, e.Rmin, e.Rmax);
        // El contraste es muy plano cerca del mínimo: el valor coincide a 1e-6 y los parámetros a 1e-3.
        Assert.True(value <= e.Value * (1 + 1e-6), $"{name}: contraste {value} > {e.Value}");
        Tol.Close(e.Value, value, 1e-6, $"{name} contraste");
        var expected = e.Par.Values.ToArray();
        for (int k = 0; k < par.Length; k++) Tol.Close(expected[k], par[k], 1e-3, $"{name} par {k}");
    }

    [Fact]
    public void Full_fit_on_redwood_with_K_matches_kppm()
    {
        var f = GibbsFixture.Load("redwood");
        var e = f.Cox!["thomas_K"];
        var m = ClusterModel.Fit(f.ToPattern(), ClusterKind.Thomas);
        Assert.Equal(e.R.Length, m.Summary.R.Length);
        Tol.Close(e.Value, m.Summary.Contrast, 1e-5, "contraste");
        Tol.Close(e.Modelpar["kappa"], m.Summary.Kappa!.Value, 1e-3, "kappa");
        Tol.Close(e.Modelpar["sigma"], m.Summary.Scale, 1e-3, "sigma");
        Tol.Close(e.Modelpar["mu"], m.Summary.Mu, 1e-3, "mu");
    }

    [Fact]
    public void Matern_H_is_a_distribution()
    {
        Assert.Equal(0, ClusterModel.MaternH(0));
        Tol.Close(1, ClusterModel.MaternH(1), 1e-12, "H(1)");
        double prev = 0;
        for (double z = 0.01; z <= 1; z += 0.01)
        {
            double h = ClusterModel.MaternH(z);
            Assert.True(h >= prev);
            prev = h;
        }
    }

    [Theory]
    [InlineData(ClusterKind.Thomas)]
    [InlineData(ClusterKind.MaternCluster)]
    [InlineData(ClusterKind.Lgcp)]
    public void Simulation_has_the_right_mean_count_and_refits(ClusterKind kind)
    {
        var f = GibbsFixture.Load("redwood");
        var x = f.ToPattern();
        var m = ClusterModel.Fit(x, kind);
        var counts = new List<int>();
        var kappas = new List<double>();
        for (int s = 0; s < 200; s++)
        {
            var (pts, _) = m.Simulate(new Random(Envelopes.SeedFor(3, s)));
            counts.Add(pts.Count);
        }
        // Media 62 puntos; con cúmulos la varianza es grande: margen amplio.
        Assert.InRange(counts.Average(), 62 * 0.8, 62 * 1.2);
        for (int s = 0; s < 10; s++)
        {
            var (pts, _) = m.Simulate(new Random(Envelopes.SeedFor(4, s)));
            var y = new PointPattern(pts, x.Window);
            var fit = ClusterModel.Fit(y, kind);
            kappas.Add(fit.Summary.Scale);
        }
        double med = kappas.OrderBy(v => v).ElementAt(5);
        Assert.InRange(med, m.Summary.Scale / 2.5, m.Summary.Scale * 2.5);
    }

    [Fact]
    public void Gaussian_field_has_the_requested_variance()
    {
        var all = new List<double>();
        for (int s = 0; s < 20; s++) all.AddRange(ClusterModel.GaussianField(new Random(s), 64, 64, 1, 2.0, 3.0));
        double mean = all.Average();
        double v = all.Select(z => (z - mean) * (z - mean)).Average();
        Assert.InRange(mean, -0.3, 0.3);
        Assert.InRange(v, 1.6, 2.4);
    }
}
