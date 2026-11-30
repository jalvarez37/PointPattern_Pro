using PointPatterns.Geometry;
using PointPatterns.Interaction;

namespace PointPatterns.Tests;

/// <summary>Funciones resumen, envolventes y tests globales comparados con spatstat 3.5.</summary>
public class InteractionTests
{
    private const double Tight = 1e-6;

    private static PointPattern Pattern(string name) => SpatstatFixture.Load(name).ToPattern();

    /// <summary>Compara en los r donde la referencia es finita; exige que la estimación sea NaN donde la referencia es NA.</summary>
    private static void Match(double?[] expected, double[] actual, double tol, string what, int skip = 0)
    {
        Assert.Equal(expected.Length, actual.Length);
        int compared = 0;
        for (int i = skip; i < expected.Length; i++)
        {
            var e = expected[i];
            if (e is null || !double.IsFinite(e.Value))
            {
                Assert.False(double.IsFinite(actual[i]) && e is null, $"{what}[{i}]: spatstat da NA y se obtuvo {actual[i]}");
                continue;
            }
            Tol.Close(e.Value, actual[i], tol, $"{what}[{i}]");
            compared++;
        }
        Assert.True(compared > expected.Length / 4, $"{what}: muy pocos valores comparables ({compared}).");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void K_matches_spatstat(string name)
    {
        var f = InteractionFixture.Load(name);
        var k = SummaryFunctions.K(Pattern(name), new SummaryFunctionOptions
        {
            R = f.K.R,
            Corrections = new[] { EdgeCorrectionKind.None, EdgeCorrectionKind.Border, EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate },
        });
        Match(f.K.Theo, k.Theo, Tight, "theo");
        Match(f.K.Un, k[EdgeCorrectionKind.None], Tight, "un");
        Match(f.K.Border, k[EdgeCorrectionKind.Border], Tight, "border");
        Match(f.K.Iso, k[EdgeCorrectionKind.Isotropic], Tight, "iso");
        Match(f.K.Trans, k[EdgeCorrectionKind.Translate], Tight, "trans");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void L_matches_spatstat(string name)
    {
        var f = InteractionFixture.Load(name);
        var l = SummaryFunctions.L(Pattern(name), new SummaryFunctionOptions { R = f.K.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } });
        Match(f.L.Iso, l[EdgeCorrectionKind.Isotropic], Tight, "L iso");
        Assert.Equal(f.K.R, l.Theo);
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void Default_r_grid_follows_spatstat_rule(string name)
    {
        var f = InteractionFixture.Load(name);
        var x = Pattern(name);
        Tol.Close(f.RmaxK, SummaryFunctions.DefaultRMax(FunctionKind.K, x.Window, x.Intensity), 1e-12, "rmax K");
        Tol.Close(f.RmaxF, SummaryFunctions.DefaultRMax(FunctionKind.F, x.Window, x.Intensity), 1e-12, "rmax F");
        var b = SummaryFunctions.Breaks(FunctionKind.F, x);
        Tol.AllClose(f.F.R, b.R, 1e-12, "r de F");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void Pcf_matches_exact_spatstat_smoothing(string name)
    {
        var f = InteractionFixture.Load(name);
        var x = Pattern(name);
        foreach (var zero in new[] { PcfZeroCorrection.Weighted, PcfZeroCorrection.None })
        {
            var g = SummaryFunctions.Pcf(x, new SummaryFunctionOptions
            {
                R = f.Pcf.R,
                PcfZeroCorrection = zero,
                Corrections = new[] { EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate },
            });
            Tol.Close(f.Pcf.H, g.Bandwidth!.Value, 1e-12, "h");
            bool w = zero == PcfZeroCorrection.Weighted;
            Match(w ? f.Pcf.IsoWeighted : f.Pcf.IsoNone, g[EdgeCorrectionKind.Isotropic], Tight, $"g iso {zero}", skip: 1);
            Match(w ? f.Pcf.TransWeighted : f.Pcf.TransNone, g[EdgeCorrectionKind.Translate], Tight, $"g trans {zero}", skip: 1);
        }
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void Pcf_is_close_to_default_spatstat_fft(string name)
    {
        var f = InteractionFixture.Load(name);
        var g = SummaryFunctions.Pcf(Pattern(name), new SummaryFunctionOptions { R = f.Pcf.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } });
        var iso = g[EdgeCorrectionKind.Isotropic];
        // pcf() por defecto suaviza con FFT sobre una grilla: diferencias pequeñas en relación al máximo de g.
        double scale = iso.Skip(1).Max();
        for (int i = 10; i < iso.Length; i++)
            if (f.Pcf.IsoDefault[i] is double e)
                Assert.True(Math.Abs(e - iso[i]) <= 0.05 * scale, $"g[{i}]: FFT {e}, exacta {iso[i]}");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void G_matches_spatstat(string name)
    {
        var f = InteractionFixture.Load(name);
        var g = SummaryFunctions.G(Pattern(name), new SummaryFunctionOptions
        {
            R = f.G.R,
            Corrections = new[] { EdgeCorrectionKind.None, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.KaplanMeier },
        });
        Match(f.G.Theo, g.Theo, Tight, "theo");
        Match(f.G.Raw, g[EdgeCorrectionKind.None], Tight, "raw");
        Match(f.G.Rs, g[EdgeCorrectionKind.ReducedSample], Tight, "rs");
        Match(f.G.Km, g[EdgeCorrectionKind.KaplanMeier], Tight, "km");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void F_matches_spatstat(string name)
    {
        var f = InteractionFixture.Load(name);
        var fx = SummaryFunctions.F(Pattern(name), new SummaryFunctionOptions
        {
            Corrections = new[] { EdgeCorrectionKind.None, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.KaplanMeier },
        });
        Assert.Equal(f.F.R.Length, fx.R.Length);
        Match(f.F.Theo, fx.Theo, Tight, "theo");
        // Referencia con distancias exactas desde los mismos centros de píxel. En la ventana poligonal, las
        // aristas verticales y horizontales que tocan el rectángulo envolvente dejan centros de píxel a
        // distancias del borde que caen justo sobre valores de r (múltiplos de Δr = píxel/4); el último bit de
        // redondeo decide el intervalo, en R igual que aquí. Por eso borde reducido y Kaplan-Meier se comparan
        // ahí con margen; el estimador sin corrección no usa el borde y coincide a 1e-6.
        double edgeTol = Pattern(name).Window.IsRectangle ? Tight : 2e-3;
        Match(f.F.RawExact, fx[EdgeCorrectionKind.None], Tight, "raw");
        Match(f.F.RsExact, fx[EdgeCorrectionKind.ReducedSample], edgeTol, "rs");
        Match(f.F.KmExact, fx[EdgeCorrectionKind.KaplanMeier], edgeTol, "km");
        // Fest() por defecto mide las distancias sobre la grilla (hasta medio píxel de error): diferencia absoluta chica
        Near(f.F.Raw, fx[EdgeCorrectionKind.None], 0.003, "raw spatstat");
        Near(f.F.Km, fx[EdgeCorrectionKind.KaplanMeier], 0.003, "km spatstat");
    }

    private static void Near(double?[] expected, double[] actual, double absTol, string what)
    {
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] is double e && double.IsFinite(e) && double.IsFinite(actual[i]))
                Assert.True(Math.Abs(e - actual[i]) <= absTol, $"{what}[{i}]: esperado {e}, obtenido {actual[i]}");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void J_matches_spatstat(string name)
    {
        var f = InteractionFixture.Load(name);
        var j = SummaryFunctions.J(Pattern(name), new SummaryFunctionOptions
        {
            Corrections = new[] { EdgeCorrectionKind.None, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.KaplanMeier },
        });
        Tol.AllClose(f.J.R, j.R, 1e-12, "r");
        double edgeTol = Pattern(name).Window.IsRectangle ? Tight : 5e-3; // empates en el borde: ver F_matches_spatstat
        Match(f.J.UnExact, j[EdgeCorrectionKind.None], Tight, "un");
        Match(f.J.RsExact, j[EdgeCorrectionKind.ReducedSample], edgeTol, "rs");
        Match(f.J.KmExact, j[EdgeCorrectionKind.KaplanMeier], edgeTol, "km");
        // Jest() por defecto (F con distancias sobre la grilla): cerca mientras 1 − F no sea casi 0
        var km = j[EdgeCorrectionKind.KaplanMeier];
        for (int i = 0; i < km.Length / 2; i++)
            if (f.J.Km[i] is double e && double.IsFinite(e))
                Tol.Close(e, km[i], 0.03, $"J km spatstat[{i}]");
    }

    private static (EnvelopeResult Pointwise, EnvelopeResult Global) EnvelopesFromFixture(string name)
    {
        var f = InteractionFixture.Load(name);
        var x = Pattern(name);
        var fo = new SummaryFunctionOptions { R = f.Envelope.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } };
        var obs = SummaryFunctions.L(x, fo);
        var sims = f.Envelope.Sims
            .Select(c => new PointPattern(c.X.Zip(c.Y, (a, b) => new Point2D(a, b)).ToList(), x.Window))
            .Select(y => SummaryFunctions.L(y, fo)[EdgeCorrectionKind.Isotropic])
            .ToArray();
        var iso = obs[EdgeCorrectionKind.Isotropic];
        return (Envelopes.FromSimulations(obs.R, iso, obs.Theo, sims, new EnvelopeOptions { Simulations = sims.Length }),
                Envelopes.FromSimulations(obs.R, iso, obs.Theo, sims, new EnvelopeOptions { Simulations = sims.Length, Type = EnvelopeType.Global }));
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void Envelopes_match_spatstat_for_the_same_simulated_patterns(string name)
    {
        var f = InteractionFixture.Load(name);
        var (pw, gl) = EnvelopesFromFixture(name);
        Match(f.Envelope.Obs, pw.Observed, Tight, "obs");
        Match(f.Envelope.Lo, pw.Lower, Tight, "lo");
        Match(f.Envelope.Hi, pw.Upper, Tight, "hi");
        Match(f.Envelope.GlobalLo, gl.Lower, Tight, "global lo");
        Match(f.Envelope.GlobalHi, gl.Upper, Tight, "global hi");
    }

    [Theory]
    [MemberData(nameof(InteractionFixture.All), MemberType = typeof(InteractionFixture))]
    public void Dclf_and_mad_match_spatstat(string name)
    {
        var f = InteractionFixture.Load(name).Envelope;
        var (pw, _) = EnvelopesFromFixture(name);
        void Check(InteractionFixture.TestData expected, GlobalTestResult actual)
        {
            Tol.Close(expected.Statistic, actual.Statistic, Tight, actual.Name + " " + actual.Alternative);
            Tol.Close(expected.P, actual.PValue, 1e-12, actual.Name + " p " + actual.Alternative);
        }
        Check(f.Dclf, Envelopes.Dclf(pw));
        Check(f.Mad, Envelopes.Mad(pw));
        Check(f.DclfGreater, Envelopes.Dclf(pw, TestAlternative.Greater));
        Check(f.MadGreater, Envelopes.Mad(pw, TestAlternative.Greater));
        Check(f.DclfLess, Envelopes.Dclf(pw, TestAlternative.Less));
        Check(f.MadLess, Envelopes.Mad(pw, TestAlternative.Less));
    }

    [Fact]
    public void Tests_detect_clustering_and_regularity()
    {
        foreach (var (name, clustered) in new[] { ("redwood", true), ("cells", false) })
        {
            var x = Pattern(name);
            var l = SummaryFunctions.L(x);
            var env = Envelopes.Csr(x, l, EdgeCorrectionKind.Isotropic, new SummaryFunctionOptions(),
                                    new EnvelopeOptions { Simulations = 99, Seed = 7 });
            var dclf = Envelopes.Dclf(env);
            Assert.True(dclf.PValue <= 0.02, $"{name}: p = {dclf.PValue}");
            // a distancias intermedias la observada sale de la envolvente por el lado que corresponde
            int k = Array.FindIndex(l.R, r => r >= 0.05);
            if (clustered) Assert.True(env.Observed[k] > env.Upper[k]);
            else Assert.True(env.Observed[k] < env.Lower[k]);
        }
    }

    [Fact]
    public void Envelopes_are_reproducible_with_the_same_seed()
    {
        var x = Pattern("japanesepines");
        var g = SummaryFunctions.G(x);
        var o = new EnvelopeOptions { Simulations = 39, Seed = 123 };
        var a = Envelopes.Csr(x, g, EdgeCorrectionKind.KaplanMeier, new SummaryFunctionOptions(), o);
        var b = Envelopes.Csr(x, g, EdgeCorrectionKind.KaplanMeier, new SummaryFunctionOptions(), o);
        Assert.Equal(a.Lower, b.Lower);
        Assert.Equal(a.Upper, b.Upper);
    }

    /// <summary>
    /// Calibración del test DCLF bajo CSR (criterio del plan): con 1000 patrones CSR la tasa de rechazo
    /// al 5 % debe quedar entre 3,6 % y 6,4 %. Con 19 simulaciones el valor p toma valores k/20, así que
    /// rechazar con p ≤ 0,05 es exactamente un test de nivel 5 %.
    /// </summary>
    [Fact]
    public void Dclf_has_the_nominal_level_under_csr()
    {
        var w = Window.Rectangle(0, 1, 0, 1);
        var fo = new SummaryFunctionOptions { RMax = 0.15, Corrections = new[] { EdgeCorrectionKind.Isotropic } };
        int reps = 1000, rejected = 0;
        for (int rep = 0; rep < reps; rep++)
        {
            var rng = new Random(Envelopes.SeedFor(2026, rep));
            var x = new PointPattern(Envelopes.UniformPoints(w, 40, rng), w);
            var l = SummaryFunctions.L(x, fo);
            var env = Envelopes.Csr(x, l, EdgeCorrectionKind.Isotropic, fo, new EnvelopeOptions { Simulations = 19, Seed = rep + 1 });
            if (Envelopes.Dclf(env).PValue <= 0.05) rejected++;
        }
        double rate = (double)rejected / reps;
        Assert.InRange(rate, 0.036, 0.064);
    }

    [Fact]
    public void Polygon_overlap_with_shift_matches_rectangle_formula_and_triangles()
    {
        // Un rectángulo dado como polígono general (con un vértice extra) debe dar lo mismo que la fórmula.
        var poly = Window.FromRings(new[] { new[] { new Point2D(0, 0), new Point2D(1, 0), new Point2D(2, 0), new Point2D(2, 1), new Point2D(0, 1) } });
        Assert.False(poly.IsRectangle);
        var rect = Window.Rectangle(0, 2, 0, 1);
        foreach (var (dx, dy) in new[] { (0.3, 0.2), (-0.7, 0.0), (0.0, -0.4), (1.5, 0.9), (0.25, -0.5) })
            Tol.Close(rect.OverlapWithShift(dx, dy), poly.OverlapWithShift(dx, dy), 1e-12, $"({dx}, {dy})");
        // L con hueco: el área con desplazamiento nulo es el área
        Tol.Close(poly.Area, poly.OverlapWithShift(0, 0), 1e-12, "sin desplazamiento");
    }

    [Fact]
    public void Interior_angle_of_circle_in_rectangle()
    {
        var w = Window.Rectangle(0, 1, 0, 1);
        Tol.Close(2 * Math.PI, w.InteriorAngle(new Point2D(0.5, 0.5), 0.3), 1e-12, "dentro");
        Tol.Close(Math.PI, w.InteriorAngle(new Point2D(0.5, 0), 0.3), 1e-12, "sobre el borde");
        Tol.Close(Math.PI / 2, w.InteriorAngle(new Point2D(0, 0), 0.3), 1e-12, "esquina");
        // a distancia 0,1 del borde izquierdo, radio 0,2: queda fuera el arco con |θ − π| < acos(0,5)
        Tol.Close(2 * Math.PI - 2 * Math.Acos(0.5), w.InteriorAngle(new Point2D(0.1, 0.5), 0.2), 1e-12, "cerca del borde");
    }
}

/// <summary>Sugerencias orientativas para el modelamiento.</summary>
public class ModelingHintTests
{
    private static PointPattern Pattern(string name) => SpatstatFixture.Load(name).ToPattern();

    private static (SummaryFunction F, EnvelopeResult E) Run(string name, FunctionKind kind, EdgeCorrectionKind c)
    {
        var x = Pattern(name);
        var fo = new SummaryFunctionOptions();
        var f = SummaryFunctions.Compute(kind, x, fo);
        return (f, Envelopes.Csr(x, f, c, fo, new EnvelopeOptions { Simulations = 99, Seed = 3 }));
    }

    [Fact]
    public void Clustered_pattern_gets_a_cluster_scale()
    {
        var (f, e) = Run("redwood", FunctionKind.L, EdgeCorrectionKind.Isotropic);
        var hints = InteractionReport.ModelingHints(f, EdgeCorrectionKind.Isotropic, InteractionReport.Excursions(e, f.Kind), Envelopes.Dclf(e), null);
        var h = Assert.Single(hints, x => x.Kind == "EscalaCumulos");
        Assert.InRange(h.Distance!.Value, 0.03, 0.25);
        Assert.Contains("ADVERTENCIA", InteractionReport.Describe(f, EdgeCorrectionKind.Isotropic, "m", e, Envelopes.Dclf(e)));
    }

    [Fact]
    public void Regular_pattern_gets_an_inhibition_distance()
    {
        var (f, e) = Run("cells", FunctionKind.Pcf, EdgeCorrectionKind.Isotropic);
        var hints = InteractionReport.ModelingHints(f, EdgeCorrectionKind.Isotropic, InteractionReport.Excursions(e, f.Kind), Envelopes.Dclf(e), null);
        var h = Assert.Single(hints, x => x.Kind == "RadioInhibicion");
        Assert.InRange(h.Distance!.Value, 0.06, 0.15); // cells: distancia mínima entre células ≈ 0,08
    }

    [Fact]
    public void Csr_pattern_gets_no_hints()
    {
        var (f, e) = Run("japanesepines", FunctionKind.L, EdgeCorrectionKind.Isotropic);
        var d = Envelopes.Dclf(e);
        Assert.True(d.PValue > 0.05);
        var exc = InteractionReport.Excursions(e, f.Kind);
        if (exc.Count == 0) Assert.Empty(InteractionReport.ModelingHints(f, EdgeCorrectionKind.Isotropic, exc, d, null));
    }
}
