using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Models;
using Xunit;

namespace PointPatterns.Tests;

/// <summary>Aviso de los puntos sin valor de covariable (fuera del ráster o en celdas NoData).</summary>
public class CovariateCoverageTests
{
    // Ventana 10 × 10; el ráster cubre solo x ∈ [0, 8] (8 × 10 celdas de 1) y tiene una celda NoData (columna 2, fila 5).
    private static readonly Window W = Window.Rectangle(0, 10, 0, 10);

    private static RasterCovariate Raster(Func<int, double> valueOfColumn)
    {
        var v = new double[8 * 10];
        for (int r = 0; r < 10; r++)
            for (int c = 0; c < 8; c++)
                v[r * 8 + c] = c == 2 && r == 5 ? double.NaN : valueOfColumn(c);
        return new RasterCovariate("z", new Envelope(0, 0, 8, 10), 8, 10, v);
    }

    private static PointPattern Pattern(int n = 300)
    {
        var rng = new Random(7);
        var pts = Enumerable.Range(0, n).Select(_ => new Point2D(10 * rng.NextDouble(), 10 * rng.NextDouble())).ToList();
        pts.Add(new Point2D(2.5, 5.5)); // seguro en la celda NoData
        pts.Add(new Point2D(9.5, 1));   // seguro fuera del ráster
        return new PointPattern(pts, W);
    }

    /// <summary>El informe corta las líneas largas: se compara sin saltos ni sangrías.</summary>
    private static string Flat(string report) => System.Text.RegularExpressions.Regex.Replace(report, @"\s*\n\s*(!\s*)?", " ");

    private static (int Outside, int NoData) Expected(PointPattern x) =>
        (x.Points.Count(p => p.X > 8), x.Points.Count(p => p.X <= 8 && Math.Floor(p.X) == 2 && Math.Floor(p.Y) == 5));

    [Fact]
    public void CuentaPorCausa()
    {
        var x = Pattern();
        var z = Raster(c => c + 1);
        var cov = CovariateCoverage.Check(x.Points, new Covariate[] { z, new CoordinateCovariate(true) });
        var (outside, noData) = Expected(x);
        Assert.True(outside > 0 && noData > 0);
        var g = Assert.Single(cov.Gaps);
        Assert.Equal("z", g.Name);
        Assert.Equal(outside, g.OutsideRaster);
        Assert.Equal(noData, g.NoData);
        Assert.Equal(outside + noData, cov.MissingAny);
        Assert.Contains("fuera de la extensión del ráster", cov.Detail());
        Assert.Contains("en celdas NoData", cov.Detail());
    }

    [Fact]
    public void PoissonInformaLosPuntosDescartados()
    {
        var x = Pattern();
        var (outside, noData) = Expected(x);
        var m = PoissonModel.Fit(x, new PoissonModelSpec { Terms = new[] { new CovariateTerm("z") } },
                                 new Dictionary<string, Covariate> { ["z"] = Raster(c => c + 1) });
        var s = m.Summary;
        Assert.NotNull(s.Coverage);
        Assert.Equal(outside + noData, s.Coverage!.MissingAny);
        Assert.Equal(0, s.DataInvalidTerm);
        Assert.Equal(x.Count - outside - noData, s.DataUsed);
        string report = Flat(ModelReport.Describe(m, "m"));
        Assert.Contains("FUERA DEL AJUSTE", report);
        Assert.Contains($"«z» en {outside + noData} ({outside} fuera de la extensión del ráster, {noData} en celdas NoData)", report);
    }

    [Fact]
    public void PoissonCuentaTerminosNoFinitos()
    {
        var x = Pattern();
        var (outside, noData) = Expected(x);
        int zero = x.Points.Count(p => p.X < 1); // columna 0 vale 0: log(0) no es finito
        var m = PoissonModel.Fit(x, new PoissonModelSpec { Terms = new[] { new CovariateTerm("z", TermForm.Log) } },
                                 new Dictionary<string, Covariate> { ["z"] = Raster(c => c) });
        Assert.Equal(outside + noData, m.Summary.Coverage!.MissingAny);
        Assert.Equal(zero, m.Summary.DataInvalidTerm);
        Assert.Equal(x.Count - outside - noData - zero, m.Summary.DataUsed);
        Assert.Contains("log(z) con z ≤ 0", Flat(ModelReport.Describe(m, "m")));
    }

    [Fact]
    public void SinCovariablesNoHayAviso()
    {
        var m = PoissonModel.Fit(Pattern(), new PoissonModelSpec());
        Assert.Null(m.Summary.Coverage);
        Assert.DoesNotContain("FUERA DEL AJUSTE", ModelReport.Describe(m, "m"));
    }

    [Fact]
    public void GibbsSeparaCovariablesDeLaCorreccionDeBorde()
    {
        var x = Pattern(150);
        var (outside, noData) = Expected(x);
        var m = GibbsModel.Fit(x, new PoissonModelSpec { Terms = new[] { new CovariateTerm("z") } }, GibbsInteractionSpec.Strauss(0.3),
                               new Dictionary<string, Covariate> { ["z"] = Raster(c => c + 1) });
        Assert.Equal(outside + noData, m.Summary.Coverage!.MissingAny);
        string report = Flat(ModelReport.DescribeGibbs(m, "m"));
        Assert.Contains($"{outside + noData} de {x.Count} no tienen valor de alguna covariable", report);
        Assert.Contains("FUERA DEL AJUSTE", report);
    }

    [Fact]
    public void RhohatAvisaElReemplazoPorElPixelMasCercano()
    {
        var x = Pattern();
        var (outside, noData) = Expected(x);
        var r = Rhohat.Compute(x, Raster(c => c + 1));
        Assert.Equal(outside + noData, r.Coverage!.MissingAny);
        Assert.Contains("píxel válido más cercano", Flat(WorkshopReport.Rhohat(r, "m", "z")));
    }
}
