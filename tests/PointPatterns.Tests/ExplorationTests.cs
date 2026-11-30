using PointPatterns.Exploration;
using PointPatterns.Statistics;

namespace PointPatterns.Tests;

/// <summary>
/// Validación contra spatstat. Tolerancias del plan: estimadores deterministas ≤ 1e-6 relativo.
/// Las cantidades que spatstat calcula sobre una máscara de píxeles se comparan con tolerancias
/// más amplias, documentadas en cada prueba.
/// </summary>
public class ExplorationTests
{
    private const double Exact = 1e-6;

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void Intensity_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var r = IntensityAnalysis.Compute(f.ToPattern());
        Assert.Equal(f.N, r.Count);
        Tol.Close(f.Intensity, r.Intensity, Exact, "λ");
        Tol.Close(Math.Sqrt(f.N) / f.Window.Area, r.StandardError, Exact, "EE");
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void NearestNeighbourDistances_MatchSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        Tol.AllClose(f.Nndist, NearestNeighbour.Distances(f.ToPattern()), Exact, "nndist");
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void ClarkEvans_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        var two = ClarkEvans.Compute(x);
        Tol.Close(f.Clarkevans.Naive, two.R, Exact, "R");
        Tol.Close(f.Clarkevans.PNaive, two.PValue, Exact, "p bilateral");
        Tol.Close(f.Clarkevans.PNaiveClustered, ClarkEvans.Compute(x, alternative: Alternative.Clustered).PValue, Exact, "p agregación");
        Tol.Close(f.Clarkevans.PNaiveRegular, ClarkEvans.Compute(x, alternative: Alternative.Regular).PValue, Exact, "p regularidad");

        if (f.Clarkevans.Donnelly is double rd)
        {
            var d = ClarkEvans.Compute(x, ClarkEvansCorrection.Donnelly);
            Tol.Close(rd, d.R, Exact, "R Donnelly");
            Tol.Close(f.Clarkevans.PDonnelly!.Value, d.PValue, Exact, "p Donnelly");
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => ClarkEvans.Compute(x, ClarkEvansCorrection.Donnelly));
        }
    }

    [Fact]
    public void ClarkEvans_ClassifiesReferencePatterns()
    {
        Assert.Equal("Regularidad significativa", ClarkEvans.Compute(SpatstatFixture.Load("cells").ToPattern()).Interpretation());
        Assert.Equal("Agregación significativa", ClarkEvans.Compute(SpatstatFixture.Load("redwood").ToPattern()).Interpretation());
        Assert.StartsWith("No se rechaza", ClarkEvans.Compute(SpatstatFixture.Load("japanesepines").ToPattern()).Interpretation());
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void QuadratTest_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        foreach (var q in f.Quadrat)
        {
            var r = QuadratTest.Compute(x, q.Nx, q.Ny);
            Assert.Equal((int)q.Df, r.DegreesOfFreedom);
            Tol.Close(q.X2, r.ChiSquared, Exact, $"X² {q.Nx}x{q.Ny}");
            Tol.Close(q.P, r.PValue, Exact, $"p {q.Nx}x{q.Ny}");

            // spatstat ordena los cuadrantes de otra forma: se comparan los pares (observado, esperado) ordenados.
            var expected = q.Observed.Zip(q.Expected).OrderBy(t => t.First).ThenBy(t => t.Second).ToList();
            var actual = r.Quadrats.Select(t => ((double)t.Observed, t.Expected)).OrderBy(t => t.Item1).ThenBy(t => t.Expected).ToList();
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].First, actual[i].Item1);
                Tol.Close(expected[i].Second, actual[i].Expected, Exact, "esperado");
            }
        }
    }

    [Fact]
    public void QuadratTest_MorisitaIndex_FollowsDefinition()
    {
        var x = SpatstatFixture.Load("redwood").ToPattern();
        var r = QuadratTest.Compute(x, 4, 4);
        int n = x.Count, q = r.Quadrats.Count;
        double expected = q * r.Quadrats.Sum(t => t.Observed * (t.Observed - 1.0)) / (n * (n - 1.0));
        Assert.Equal(expected, r.MorisitaIndex, 12);
        Assert.True(r.MorisitaIndex > 1, "redwood está agregado");
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void KernelAtPoints_WithoutEdgeCorrection_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        foreach (var k in f.Kernel)
        {
            var type = k.Kernel == "gaussian" ? KernelType.Gaussian : KernelType.Quartic;
            var opts = new KernelOptions(k.Sigma, type, EdgeCorrection.None);
            Tol.AllClose(k.Noedge, KernelDensity.AtPoints(x, opts, leaveOneOut: false), Exact, $"{k.Kernel} σ={k.Sigma}");
            Tol.AllClose(k.NoedgeLoo, KernelDensity.AtPoints(x, opts, leaveOneOut: true), Exact, $"{k.Kernel} σ={k.Sigma} loo");
        }
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void KernelAtPoints_WithEdgeCorrection_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        // Ventana rectangular: spatstat usa la masa gaussiana exacta. Ventana poligonal: la referencia de e(x)
        // se calcula en R con integrate() (ver tools/R/generate_fixtures.R; la FFT de spatstat sobre píxeles se
        // desvía del valor real). En ambos casos se exige la tolerancia estricta.
        const double tol = Exact;
        foreach (var k in f.Kernel.Where(k => k.EdgeLoo is not null))
        {
            Tol.AllClose(k.EdgeLoo!, KernelDensity.AtPoints(x, new KernelOptions(k.Sigma, KernelType.Gaussian, EdgeCorrection.Uniform)), tol, $"uniforme σ={k.Sigma}");
            Tol.AllClose(k.EdgeDiggleLoo!, KernelDensity.AtPoints(x, new KernelOptions(k.Sigma, KernelType.Gaussian, EdgeCorrection.Diggle)), tol, $"Diggle σ={k.Sigma}");
        }
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void KernelGrid_MatchesSpatstatImage(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        int cols = f.Pixels.Xcol.Length, rows = f.Pixels.Yrow.Length;
        var noedge = KernelDensity.OnGrid(x, new KernelOptions(f.Pixels.Sigma, KernelType.Gaussian, EdgeCorrection.None), cols, rows);
        var edge = KernelDensity.OnGrid(x, new KernelOptions(f.Pixels.Sigma, KernelType.Gaussian, EdgeCorrection.Uniform), cols, rows);

        for (int c = 0; c < cols; c++) Tol.Close(f.Pixels.Xcol[c], noedge.CellCenterX(c), 1e-9, "xcol");
        for (int r = 0; r < rows; r++) Tol.Close(f.Pixels.Yrow[r], noedge.CellCenterY(r), 1e-9, "yrow");

        // spatstat discretiza los puntos al centro de su píxel antes de convolucionar por FFT; nosotros sumamos
        // el kernel exacto en cada celda. Con 64 × 64 píxeles la diferencia máxima, relativa al máximo de la
        // superficie, queda por debajo de 5 %; la comparación exacta se hace en los puntos (pruebas anteriores).
        CompareImage(f.Pixels.Noedge, noedge, 0.05, "sin borde");
        CompareImage(f.Pixels.Edge, edge, 0.05, "con borde");
    }

    private static void CompareImage(double?[] expected, DensityGrid actual, double tol, string what)
    {
        Assert.Equal(expected.Length, actual.Values.Length);
        double max = expected.Where(v => v.HasValue).Max(v => v!.Value);
        int insideMismatch = 0;
        double worst = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            bool e = expected[i].HasValue, a = !double.IsNaN(actual.Values[i]);
            if (e != a) { insideMismatch++; continue; }
            if (e) worst = Math.Max(worst, Math.Abs(expected[i]!.Value - actual.Values[i]) / max);
        }
        // Algunos píxeles del borde pueden clasificarse distinto (centro exactamente sobre el contorno).
        Assert.True(insideMismatch <= expected.Length / 200, $"{what}: {insideMismatch} píxeles con distinta pertenencia a W");
        Assert.True(worst <= tol, $"{what}: diferencia máxima relativa {worst:P2}");
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void ScottBandwidth_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        var (sx, sy) = Bandwidth.Scott(x);
        Tol.Close(f.Bandwidth.Scott[0], sx, Exact, "σx");
        Tol.Close(f.Bandwidth.Scott[1], sy, Exact, "σy");
        Tol.Close(f.Bandwidth.ScottIso, Bandwidth.ScottIsotropic(x), Exact, "σ iso");
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void LikelihoodCrossValidation_MatchesSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var x = f.ToPattern();
        var sel = Bandwidth.LikelihoodCrossValidation(x);
        Tol.AllClose(f.Bandwidth.PplSigma, sel.Candidates, Exact, "σ candidatos");
        // En la ventana poligonal el criterio de referencia usa e(x) integrado con integrate() en R.
        Tol.AllClose(f.Bandwidth.PplCv, sel.Criterion, Exact, "criterio");
        Tol.Close(f.Bandwidth.Ppl, sel.Sigma, Exact, "σ elegido");
    }

    [Theory]
    [InlineData(KernelType.Gaussian)]
    [InlineData(KernelType.Quartic)]
    [InlineData(KernelType.Epanechnikov)]
    [InlineData(KernelType.Linear)]
    [InlineData(KernelType.Cosine)]
    public void KernelMassInPolygon_MatchesSymmetryAndClosedForm(KernelType kernel)
    {
        // Un rectángulo con un vértice colineal extra no se reconoce como rectángulo: fuerza la integración por aristas.
        var ring = new[]
        {
            new Geometry.Point2D(0, 0), new Geometry.Point2D(5, 0), new Geometry.Point2D(10, 0),
            new Geometry.Point2D(10, 6), new Geometry.Point2D(0, 6),
        };
        var w = Geometry.Window.FromRings(new[] { ring });
        Assert.False(w.IsRectangle);
        // Con σ = 0,3 los demás bordes quedan a 10σ o más: masas 1, 1/2 y 1/4 por simetría.
        var narrow = new KernelOptions(0.3, kernel);
        Assert.Equal(1.0, KernelDensity.KernelMassInWindow(w, narrow, new Geometry.Point2D(5, 3)), 10);
        Assert.Equal(0.5, KernelDensity.KernelMassInWindow(w, narrow, new Geometry.Point2D(5, 0)), 10);
        Assert.Equal(0.25, KernelDensity.KernelMassInWindow(w, narrow, new Geometry.Point2D(10, 6)), 10);
        Assert.Equal(0.5, KernelDensity.KernelMassInWindow(w, narrow, new Geometry.Point2D(0, 3)), 10);

        var o = new KernelOptions(0.7, kernel);

        if (kernel == KernelType.Gaussian)
        {
            // Contra la fórmula cerrada de la ventana rectangular: Φ en x por Φ en y.
            var rect = Geometry.Window.Rectangle(0, 10, 0, 6);
            var pattern = new PointPattern(new[] { new Geometry.Point2D(1, 1) }, rect);
            var rng = new Random(7);
            var locs = Enumerable.Range(0, 200).Select(_ => new Geometry.Point2D(rng.NextDouble() * 12 - 1, rng.NextDouble() * 8 - 1)).ToArray();
            var exact = KernelDensity.EdgeWeightsAt(pattern, o, locs);
            for (int i = 0; i < locs.Length; i++)
                Assert.Equal(exact[i], KernelDensity.KernelMassInWindow(w, o, locs[i]), 10);
        }
    }

    [Theory]
    [InlineData(KernelType.Gaussian)]
    [InlineData(KernelType.Quartic)]
    [InlineData(KernelType.Epanechnikov)]
    [InlineData(KernelType.Linear)]
    [InlineData(KernelType.Cosine)]
    [InlineData(KernelType.Exponential)]
    public void Kernels_IntegrateToOneWithStandardDeviationSigma(KernelType kernel)
    {
        // Integración radial numérica: ∫ k(r)·2πr dr = 1 y ∫ r²·k(r)·2πr dr = 2σ² (σ por coordenada).
        const double sigma = 1.7;
        double R = KernelProfile.Cutoff(kernel, sigma);
        int m = 200_000;
        double h = R / m, mass = 0, second = 0;
        for (int i = 0; i <= m; i++)
        {
            double r = i * h;
            double w = (i == 0 || i == m) ? 1 : (i % 2 == 1 ? 4 : 2);
            double f = KernelProfile.Density(kernel, sigma, r * r) * 2 * Math.PI * r;
            mass += w * f;
            second += w * f * r * r;
        }
        mass *= h / 3;
        second *= h / 3;
        Assert.Equal(1.0, mass, 5);
        Assert.Equal(2 * sigma * sigma, second, 3);

        // La masa radial cerrada coincide con la integral numérica a mitad del corte.
        double half = R / 2, num = 0;
        h = half / m;
        for (int i = 0; i <= m; i++)
        {
            double r = i * h;
            double w = (i == 0 || i == m) ? 1 : (i % 2 == 1 ? 4 : 2);
            num += w * KernelProfile.Density(kernel, sigma, r * r) * 2 * Math.PI * r;
        }
        Assert.Equal(num * h / 3, KernelProfile.RadialMass(kernel, sigma, half), 7);
    }

    [Theory]
    [InlineData(KernelType.Epanechnikov)]
    [InlineData(KernelType.Linear)]
    [InlineData(KernelType.Cosine)]
    [InlineData(KernelType.Exponential)]
    public void NewKernels_UniformCorrectionIsUnbiasedForUniformIntensity(KernelType kernel)
    {
        // Con corrección uniforme, la superficie de una grilla regular de puntos se mantiene cerca de λ también en el borde.
        var pts = new List<Geometry.Point2D>();
        for (int i = 0; i < 40; i++)
            for (int j = 0; j < 40; j++)
                pts.Add(new Geometry.Point2D((i + 0.5) / 40, (j + 0.5) / 40));
        var x = new PointPattern(pts, Geometry.Window.Rectangle(0, 1, 0, 1));
        var g = KernelDensity.OnGrid(x, new KernelOptions(0.08, kernel, EdgeCorrection.Uniform), 20, 20);
        foreach (var v in g.Values) Assert.InRange(v / 1600.0, 0.9, 1.1);
    }

    [Fact]
    public void KernelMassInPolygon_HandlesHoles()
    {
        var outer = new[] { new Geometry.Point2D(0, 0), new Geometry.Point2D(0, 20), new Geometry.Point2D(20, 20), new Geometry.Point2D(20, 0) };
        var hole = new[] { new Geometry.Point2D(8, 8), new Geometry.Point2D(12, 8), new Geometry.Point2D(12, 12), new Geometry.Point2D(8, 12) };
        var w = Geometry.Window.FromRings(new[] { outer, hole });
        var o = new KernelOptions(1.0);
        // Centro del hueco: la masa es 1 menos la del cuadrado de lado 4 (fórmula cerrada).
        double inHole = Math.Pow(SpecialFunctions.NormalCdf(2) - SpecialFunctions.NormalCdf(-2), 2);
        Assert.Equal(1 - inHole, KernelDensity.KernelMassInWindow(w, o, new Geometry.Point2D(10, 10)), 10);
    }
}

public class QuadratGridTests
{
    private static PointPattern UniformSquare(int n, int seed = 1)
    {
        var rnd = new Random(seed);
        var pts = Enumerable.Range(0, n).Select(_ => new PointPatterns.Geometry.Point2D(rnd.NextDouble(), rnd.NextDouble())).ToList();
        return new PointPattern(pts, PointPatterns.Geometry.Window.Rectangle(0, 1, 0, 1));
    }

    [Fact]
    public void ChiSquaredRule_PicksFinestGridWithExpectedCountsAtLeastFive()
    {
        // 100 puntos en el cuadrado unidad: 4 × 4 da 6,25 esperados; 5 × 5 daría 4 (< 5 en todos).
        var s = QuadratGrid.Suggest(UniformSquare(100), QuadratSizeRule.ChiSquaredValidity);
        Assert.Equal(4, s.Columns);
        Assert.Equal(4, s.Rows);
        Assert.True(s.MeetsChiSquaredRule);
        Assert.Equal(6.25, s.MinExpected, 9);
    }

    [Fact]
    public void TwiceMeanAreaRule_UsesSideSqrtTwoAOverN()
    {
        // lado = √(2/100) ≈ 0,1414 → 1/0,1414 ≈ 7,07 → 7 × 7.
        var s = QuadratGrid.Suggest(UniformSquare(100), QuadratSizeRule.TwiceMeanArea);
        Assert.Equal(7, s.Columns);
        Assert.Equal(7, s.Rows);
    }

    [Fact]
    public void ChiSquaredRule_KeepsCellsSquareOnElongatedWindow()
    {
        var rnd = new Random(3);
        var pts = Enumerable.Range(0, 400).Select(_ => new PointPatterns.Geometry.Point2D(4 * rnd.NextDouble(), rnd.NextDouble())).ToList();
        var x = new PointPattern(pts, PointPatterns.Geometry.Window.Rectangle(0, 4, 0, 1));
        var s = QuadratGrid.Suggest(x, QuadratSizeRule.ChiSquaredValidity);
        Assert.True(s.MeetsChiSquaredRule);
        Assert.Equal(4 * s.Rows, s.Columns);
        Assert.Equal(64, s.QuadratsInWindow); // 16 × 4: 6,25 esperados; 20 × 5 daría 4.
    }

    [Fact]
    public void ChiSquaredRule_FallsBackWhenTooFewPoints()
    {
        var s = QuadratGrid.Suggest(UniformSquare(6), QuadratSizeRule.ChiSquaredValidity);
        Assert.False(s.MeetsChiSquaredRule);
        Assert.True(s.QuadratsInWindow >= 2);
    }

    [Theory]
    [InlineData(QuadratShape.Hexagon)]
    [InlineData(QuadratShape.Triangle)]
    public void TiledQuadrats_CoverTheWindowAndCountEveryPoint(QuadratShape shape)
    {
        var x = UniformSquare(500, 11);
        foreach (int cols in new[] { 3, 5, 9 })
        {
            var r = QuadratTest.Compute(x, shape, cols, 0);
            Assert.Equal(1.0, r.Quadrats.Sum(q => q.Area), 9);          // la teselación cubre W sin huecos ni solapes
            Assert.Equal(500, r.Quadrats.Sum(q => q.Observed));          // cada punto en una sola celda
            Assert.Equal(500, r.Quadrats.Sum(q => q.Expected), 9);
            Assert.Equal(shape, r.Shape);
        }
    }

    [Fact]
    public void TiledQuadrats_WorkOnIrregularWindow()
    {
        var f = SpatstatFixture.Load("letterR_uniform");
        var x = f.ToPattern();
        var r = QuadratTest.Compute(x, QuadratShape.Hexagon, 5, 0);
        Assert.Equal(x.Window.Area, r.Quadrats.Sum(q => q.Area), 6);
        Assert.Equal(x.Count, r.Quadrats.Sum(q => q.Observed));
    }

    [Theory]
    [InlineData(QuadratShape.Hexagon)]
    [InlineData(QuadratShape.Triangle)]
    public void TiledSuggestion_MeetsCochranAndIsTheFinest(QuadratShape shape)
    {
        var x = UniformSquare(400, 5);
        var s = QuadratGrid.Suggest(x, QuadratSizeRule.ChiSquaredValidity, shape);
        Assert.True(s.MeetsChiSquaredRule);
        Assert.Equal(shape, s.Shape);
        var finer = QuadratGrid.EvaluateTiled(x, shape, s.Columns + 1, QuadratSizeRule.ChiSquaredValidity);
        Assert.True(!finer.MeetsChiSquaredRule || finer.QuadratsInWindow <= s.QuadratsInWindow);
    }

    [Fact]
    public void TiledSuggestion_TwiceMeanAreaGivesAboutTwoPointsPerCell()
    {
        var s = QuadratGrid.Suggest(UniformSquare(400, 5), QuadratSizeRule.TwiceMeanArea, QuadratShape.Hexagon);
        Assert.InRange(s.MeanExpected, 1.4, 2.8); // las celdas recortadas del borde bajan la media
    }
}

public class SilvermanArcGisTests
{
    [Fact]
    public void SearchRadius_FollowsArcGisFormula()
    {
        // Centro medio (1, 1); SD = √(8/5); Dm = √2; √(1/ln 2)·Dm > SD, así que manda SD.
        var pts = new[] { new PointPatterns.Geometry.Point2D(0, 0), new(2, 0), new(0, 2), new(2, 2), new(1, 1) };
        var x = new PointPattern(pts, PointPatterns.Geometry.Window.Rectangle(-1, 3, -1, 3));
        var s = Bandwidth.SilvermanArcGis(x);
        Assert.Equal(Math.Sqrt(1.6), s.StandardDistance, 12);
        Assert.Equal(Math.Sqrt(2), s.MedianDistance, 12);
        double expected = 0.9 * Math.Sqrt(1.6) * Math.Pow(5, -0.2);
        Assert.Equal(expected, s.SearchRadius, 12);
        Assert.Equal(expected / Math.Sqrt(8), s.Sigma, 12);
        // Con el kernel cuártico, el radio de soporte del add-in es el radio de búsqueda de ArcGIS.
        Assert.Equal(s.SearchRadius, KernelProfile.Scale(KernelType.Quartic, s.Sigma), 12);
    }

    [Fact]
    public void SearchRadius_UsesMedianTermWhenSmaller()
    {
        // Un punto muy alejado infla SD pero no la mediana.
        var pts = Enumerable.Range(0, 9).Select(i => new PointPatterns.Geometry.Point2D(i % 3, i / 3)).Append(new(100, 100)).ToArray();
        var x = new PointPattern(pts, PointPatterns.Geometry.Window.Rectangle(-1, 101, -1, 101));
        var s = Bandwidth.SilvermanArcGis(x);
        Assert.True(Math.Sqrt(1 / Math.Log(2)) * s.MedianDistance < s.StandardDistance);
        Assert.Equal(0.9 * Math.Sqrt(1 / Math.Log(2)) * s.MedianDistance * Math.Pow(10, -0.2), s.SearchRadius, 12);
    }
}

public class PopulationFieldTests
{
    private static (PointPattern Weighted, double[] W, PointPattern Repeated) Patterns()
    {
        var rnd = new Random(21);
        var pts = Enumerable.Range(0, 30).Select(_ => new PointPatterns.Geometry.Point2D(rnd.NextDouble() * 10, rnd.NextDouble() * 6)).ToArray();
        var w = pts.Select((_, i) => (double)(1 + i % 3)).ToArray(); // pesos enteros 1, 2, 3
        var win = PointPatterns.Geometry.Window.Rectangle(0, 10, 0, 6);
        var repeated = pts.SelectMany((p, i) => Enumerable.Repeat(p, (int)w[i])).ToArray();
        return (new PointPattern(pts, win), w, new PointPattern(repeated, win));
    }

    [Theory]
    [InlineData(KernelType.Quartic, EdgeCorrection.Uniform)]
    [InlineData(KernelType.Gaussian, EdgeCorrection.Diggle)]
    [InlineData(KernelType.Epanechnikov, EdgeCorrection.None)]
    public void IntegerPopulation_EqualsRepeatingPoints(KernelType kernel, EdgeCorrection edge)
    {
        var (x, w, rep) = Patterns();
        var o = new KernelOptions(0.8, kernel, edge);
        var a = KernelDensity.OnGrid(x, o, 25, 15, population: w);
        var b = KernelDensity.OnGrid(rep, o, 25, 15);
        Tol.AllClose(b.Values, a.Values, 1e-12, "densidad");
    }

    [Fact]
    public void Silverman_WithPopulationUsesItsSumAndWeights()
    {
        var (x, w, rep) = Patterns();
        var a = Bandwidth.SilvermanArcGis(x, w);
        var b = Bandwidth.SilvermanArcGis(rep);
        Assert.Equal(b.StandardDistance, a.StandardDistance, 10);
        Assert.Equal(b.MedianDistance, a.MedianDistance, 10); // total 60: mediana ponderada = el dato 30.º, como el par central sin ponderar si coinciden
        Assert.Equal(0.9 * Math.Min(a.StandardDistance, Math.Sqrt(1 / Math.Log(2)) * a.MedianDistance) * Math.Pow(w.Sum(), -0.2), a.SearchRadius, 12);
    }
}
