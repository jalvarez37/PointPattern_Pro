using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Models;
using Xunit.Abstractions;

namespace PointPatterns.Tests;

/// <summary>
/// Diagnóstico de covariable de ρ(z): la decisión «candidata para Poisson inhomogéneo» la toman los tests KS (cdf.test)
/// y Z₁ de Berman, no la banda puntual (que marcaba candidata a casi cualquier covariable).
/// </summary>
public class CovariateTestTests
{
    private readonly ITestOutputHelper _out;
    public CovariateTestTests(ITestOutputHelper output) => _out = output;

    private static readonly Window Unit = Window.Rectangle(0, 1, 0, 1);

    [Fact]
    public void Kolmogorov_distribution_matches_published_values()
    {
        // Marsaglia, Tsang y Wang (2003), ejemplo del artículo.
        Tol.Close(0.6284796154565043, CovariateTest.KolmogorovExactCdf(10, 0.274), 1e-12, "K(10, 0,274)");
        // Distribución límite: P(K > 1) = 0,26999967; P(K > 1,36) ≈ 0,0495; continuidad entre las dos series en x = 1.
        Tol.Close(0.26999967167735456, CovariateTest.KolmogorovAsymptoticUpper(1.0), 1e-9, "P(K > 1)");
        Tol.Close(0.049485876755377876, CovariateTest.KolmogorovAsymptoticUpper(1.36), 1e-9, "P(K > 1,36)");
        Tol.Close(0.9639452436648751, CovariateTest.KolmogorovAsymptoticUpper(0.5), 1e-9, "P(K > 0,5)");
        Assert.True(Math.Abs(CovariateTest.KolmogorovAsymptoticUpper(1 - 1e-9) - CovariateTest.KolmogorovAsymptoticUpper(1 + 1e-9)) < 1e-7);
        // Exacta y asintótica se acercan para n grande.
        Assert.True(Math.Abs(1 - CovariateTest.KolmogorovExactCdf(99, 0.136) - CovariateTest.KolmogorovAsymptoticUpper(Math.Sqrt(99) * 0.136)) < 0.006);
    }

    [Fact]
    public void Berman_z1_is_the_standardised_sum()
    {
        var zv = new[] { 0.0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        var zx = new[] { 5.5, 6.5, 7.5, 8.5 }; // u = 0,6…0,9, sin empates
        var t = CovariateTest.Compute(zx, zv);
        double mean = 4.5, var = zv.Sum(v => (v - mean) * (v - mean)) / zv.Length;
        Tol.Close((zx.Sum() - 4 * mean) / Math.Sqrt(4 * var), t.BermanZ1, 1e-12, "Z₁");
        Assert.Equal(mean, t.MeanInWindow, 12);
        Assert.True(t.KsExact);
        Assert.False(t.Ties);
    }

    /// <summary>Campo suave fijo, sin relación con la ubicación de puntos CSR.</summary>
    private static FunctionCovariate Field() => new("campo", u =>
        Math.Sin(7 * u.X + 1) * Math.Cos(5 * u.Y) + 0.6 * Math.Sin(11 * u.X * u.Y + 2) + 0.3 * u.Y);

    private static PointPattern Csr(Random rng, int n) =>
        new(Enumerable.Range(0, n).Select(_ => new Point2D(rng.NextDouble(), rng.NextDouble())).ToArray(), Unit);

    [Fact]
    public void Unrelated_covariate_is_not_flagged_under_csr()
    {
        // El error reportado: con la banda puntual, ~90 % de las covariables sin efecto salían «candidatas».
        var z = Field();
        var rng = new Random(20261203);
        int reps = 200, flagged = 0, bandOut = 0;
        for (int k = 0; k < reps; k++)
        {
            var r = Rhohat.Compute(Csr(rng, 150), z, pixels: 64);
            if (WorkshopReport.Rhohat(r, "m", "campo").Contains("→ Hay evidencia")) flagged++;
            if (r.Lower.Any(v => v > r.Average) || r.Upper.Any(v => v < r.Average)) bandOut++;
        }
        _out.WriteLine($"CSR: candidata {flagged}/{reps}; la banda puntual sale de la media en {bandOut}/{reps}");
        Assert.True(flagged <= 0.09 * reps, $"falsos positivos {flagged}/{reps}");
    }

    [Fact]
    public void Dependent_covariate_is_flagged()
    {
        // λ(u) ∝ exp(1,5·Z(u)) por rechazo: la covariable sí importa.
        var z = Field();
        var rng = new Random(7);
        int reps = 50, flagged = 0;
        for (int k = 0; k < reps; k++)
        {
            var pts = new List<Point2D>();
            while (pts.Count < 150)
            {
                var u = new Point2D(rng.NextDouble(), rng.NextDouble());
                if (rng.NextDouble() < Math.Exp(1.5 * (z.ValueAt(u) - 2.0))) pts.Add(u);
            }
            var r = Rhohat.Compute(new PointPattern(pts.ToArray(), Unit), z, pixels: 64);
            if (WorkshopReport.Rhohat(r, "m", "campo").Contains("→ Hay evidencia")) flagged++;
        }
        _out.WriteLine($"Dependencia real: candidata {flagged}/{reps}");
        Assert.True(flagged >= 0.9 * reps, $"potencia {flagged}/{reps}");
    }

    [Fact]
    public void Starbucks_population_is_a_candidate()
    {
        var f = WorkshopFixture.Starbucks;
        var r = Rhohat.Compute(f.ToPattern(), f.Logpop.ToCovariate("logpop"));
        var text = WorkshopReport.Rhohat(r, "km", "logpop");
        _out.WriteLine(text);
        Assert.True(r.Test.KsPValue < 0.01, $"KS p = {r.Test.KsPValue}");
        Assert.True(r.Test.BermanZ1 > 0);
        Assert.Contains("→ Hay evidencia", text);
    }
}
