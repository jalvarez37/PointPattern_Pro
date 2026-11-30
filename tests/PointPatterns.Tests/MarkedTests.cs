using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Marked;

namespace PointPatterns.Tests;

/// <summary>Funciones de patrones marcados, riesgo relativo, segregación y envolventes comparados con spatstat 3.5.</summary>
public class MarkedTests
{
    private const double Tight = 1e-6;

    private static void Match(double?[] expected, double[] actual, double tol, string what, int skip = 0)
    {
        Assert.Equal(expected.Length, actual.Length);
        int compared = 0;
        for (int k = skip; k < expected.Length; k++)
        {
            var e = expected[k];
            if (e is null || !double.IsFinite(e.Value))
            {
                Assert.False(double.IsFinite(actual[k]) && e is null, $"{what}[{k}]: spatstat da NA y se obtuvo {actual[k]}");
                continue;
            }
            Tol.Close(e.Value, actual[k], tol, $"{what}[{k}]");
            compared++;
        }
        Assert.True(compared > expected.Length / 4, $"{what}: muy pocos valores comparables ({compared}).");
    }

    private static (MarkedFixture F, MarkedPattern X, int I, int J) Load(string name)
    {
        var f = MarkedFixture.Load(name);
        var x = f.ToPattern();
        return (f, x, x.TypeIndex(f.I), x.TypeIndex(f.J));
    }

    private static readonly EdgeCorrectionKind[] KCorrections =
        { EdgeCorrectionKind.None, EdgeCorrectionKind.Border, EdgeCorrectionKind.Isotropic, EdgeCorrectionKind.Translate };

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Default_r_follows_spatstat_rule(string name)
    {
        var (f, x, i, j) = Load(name);
        Tol.Close(f.RmaxKCross, CrossFunctions.DefaultRMax(CrossFunctionKind.Kcross, x, i, j), 1e-12, "K cruzada");
        Tol.Close(f.RmaxGCross, CrossFunctions.DefaultRMax(CrossFunctionKind.Gcross, x, i, j), 1e-12, "G cruzada");
        Tol.Close(f.RmaxKDot, CrossFunctions.DefaultRMax(CrossFunctionKind.Kdot, x, i, j), 1e-12, "K punto");
        Tol.AllClose(f.Gcross.R, CrossFunctions.Breaks(CrossFunctionKind.Gcross, x, i, j).R, 1e-12, "r de G cruzada");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Kcross_and_Lcross_match_spatstat(string name)
    {
        var (f, x, i, j) = Load(name);
        var k = CrossFunctions.Compute(CrossFunctionKind.Kcross, x, i, j, new CrossFunctionOptions { R = f.Kcross.R, Corrections = KCorrections });
        Match(f.Kcross.Theo, k.Theo, Tight, "theo");
        Match(f.Kcross.Un, k[EdgeCorrectionKind.None], Tight, "un");
        Match(f.Kcross.Border, k[EdgeCorrectionKind.Border], Tight, "border");
        Match(f.Kcross.Iso, k[EdgeCorrectionKind.Isotropic], Tight, "iso");
        Match(f.Kcross.Trans, k[EdgeCorrectionKind.Translate], Tight, "trans");
        var l = CrossFunctions.Compute(CrossFunctionKind.Lcross, x, i, j, new CrossFunctionOptions { R = f.Kcross.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } });
        Match(f.LcrossIso, l[EdgeCorrectionKind.Isotropic], Tight, "L iso");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Kdot_matches_spatstat(string name)
    {
        var (f, x, i, _) = Load(name);
        var k = CrossFunctions.Compute(CrossFunctionKind.Kdot, x, i, -1, new CrossFunctionOptions { R = f.Kdot.R, Corrections = KCorrections });
        Match(f.Kdot.Un, k[EdgeCorrectionKind.None], Tight, "un");
        Match(f.Kdot.Border, k[EdgeCorrectionKind.Border], Tight, "border");
        Match(f.Kdot.Iso, k[EdgeCorrectionKind.Isotropic], Tight, "iso");
        Match(f.Kdot.Trans, k[EdgeCorrectionKind.Translate], Tight, "trans");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Pcf_cross_and_dot_match_exact_spatstat_smoothing(string name)
    {
        var (f, x, i, j) = Load(name);
        foreach (var (kind, data, jj) in new[] { (CrossFunctionKind.PcfCross, f.Pcfcross, j), (CrossFunctionKind.PcfDot, f.Pcfdot, -1) })
        {
            var g = CrossFunctions.Compute(kind, x, i, jj, new CrossFunctionOptions { R = data.R });
            Tol.Close(data.H, g.Bandwidth!.Value, 1e-12, $"{kind} h");
            Match(data.Iso, g[EdgeCorrectionKind.Isotropic], Tight, $"{kind} iso", skip: 1);
            Match(data.Trans, g[EdgeCorrectionKind.Translate], Tight, $"{kind} trans", skip: 1);
            // pcfcross por defecto suaviza con FFT: diferencias pequeñas frente al máximo
            var iso = g[EdgeCorrectionKind.Isotropic];
            double scale = iso.Skip(1).Where(double.IsFinite).Max();
            for (int k = 10; k < iso.Length; k++)
                if (data.IsoDefault[k] is double e)
                    Assert.True(Math.Abs(e - iso[k]) <= 0.05 * scale, $"{kind}[{k}]: FFT {e}, exacta {iso[k]}");
        }
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Gcross_and_Gdot_match_spatstat(string name)
    {
        var (f, x, i, j) = Load(name);
        var all = new[] { EdgeCorrectionKind.None, EdgeCorrectionKind.ReducedSample, EdgeCorrectionKind.KaplanMeier };
        foreach (var (kind, data, jj) in new[] { (CrossFunctionKind.Gcross, f.Gcross, j), (CrossFunctionKind.Gdot, f.Gdot, -1) })
        {
            var g = CrossFunctions.Compute(kind, x, i, jj, new CrossFunctionOptions { R = data.R, Corrections = all });
            Match(data.Theo, g.Theo, Tight, $"{kind} theo");
            Match(data.Raw, g[EdgeCorrectionKind.None], Tight, $"{kind} raw");
            Match(data.Rs, g[EdgeCorrectionKind.ReducedSample], Tight, $"{kind} rs");
            Match(data.Km, g[EdgeCorrectionKind.KaplanMeier], Tight, $"{kind} km");
        }
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void MarkConnect_matches_exact_spatstat_smoothing(string name)
    {
        var (f, x, i, j) = Load(name);
        var p = CrossFunctions.Compute(CrossFunctionKind.MarkConnect, x, i, j, new CrossFunctionOptions { R = f.Markconnect.R });
        Tol.Close(f.Markconnect.Bw, p.Bandwidth!.Value, 1e-12, "bw");
        Tol.Close(f.Markconnect.Theo, p.Theo[0], 1e-12, "theo");
        Match(f.Markconnect.Iso, p[EdgeCorrectionKind.Isotropic], Tight, "iso");
        Match(f.Markconnect.Trans, p[EdgeCorrectionKind.Translate], Tight, "trans");
        Match(f.Markconnect.Un, p[EdgeCorrectionKind.None], Tight, "un");
        // markconnect por defecto (density con FFT) queda muy cerca
        var iso = p[EdgeCorrectionKind.Isotropic];
        for (int k = 0; k < iso.Length; k++)
            if (f.Markconnect.IsoDefault[k] is double e && double.IsFinite(iso[k]))
                Assert.True(Math.Abs(e - iso[k]) <= 0.01, $"p[{k}]: FFT {e}, exacta {iso[k]}");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Relative_risk_at_points_matches_spatstat(string name)
    {
        var (f, x, _, _) = Load(name);
        var p = RelativeRisk.AtPoints(x, f.RelriskPoints.Sigma);
        for (int t = 0; t < x.TypeCount; t++)
            for (int u = 0; u < x.Count; u++)
                Assert.True(Math.Abs(f.RelriskPoints.Probs[t][u] - p[u][t]) <= 1e-9,
                    $"p[{u}, {x.Types[t]}]: spatstat {f.RelriskPoints.Probs[t][u]}, obtenido {p[u][t]}");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Bandwidth_selection_matches_bw_relrisk(string name)
    {
        var (f, x, _, _) = Load(name);
        var sel = RelativeRisk.SelectBandwidth(x);
        Tol.AllClose(f.BwRelrisk.H, sel.Candidates, 1e-10, "h");
        for (int k = 0; k < f.BwRelrisk.H.Length; k++)
            if (f.BwRelrisk.Cv[k] is double e && double.IsFinite(e))
                Tol.Close(e, sel.Criterion[k], 1e-8, $"cv[{k}]");
        Tol.Close(f.BwRelrisk.Sigma, sel.Sigma, 1e-12, "sigma");
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Segregation_statistic_matches_spatstat(string name)
    {
        var (f, x, _, _) = Load(name);
        var s = f.Segregation;
        var pbar = x.Counts.Select(c => (double)c / x.Count).ToArray();
        var by = new double[x.TypeCount];
        Tol.Close(s.Statistic, RelativeRisk.SegregationStatistic(RelativeRisk.AtPoints(x, s.Sigma), pbar, by), 1e-9, "T");
        for (int k = 0; k < s.Perms.Length; k++)
        {
            var perm = s.Perms[k];
            var y = x.WithMarks(perm.Select(p => x.Marks[p]).ToArray());
            Tol.Close(s.PermStatistic[k], RelativeRisk.SegregationStatistic(RelativeRisk.AtPoints(y, s.Sigma), pbar, by), 1e-9, $"T perm {k}");
        }
    }

    private static (EnvelopeResult Pointwise, EnvelopeResult Global) RandomLabellingEnvelopes(MarkedFixture f, MarkedPattern x, int i, int j)
    {
        var e = f.Envelope;
        var fo = new CrossFunctionOptions { R = e.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } };
        var obs = CrossFunctions.Compute(CrossFunctionKind.Lcross, x, i, j, fo);
        var index = x.Types.Select((t, k) => (t, k)).ToDictionary(p => p.t, p => p.k);
        var sims = e.Sims.Select(m => CrossFunctions.Compute(CrossFunctionKind.Lcross, x.WithMarks(m.Select(s => index[s]).ToArray()), i, j, fo)
                                                   [EdgeCorrectionKind.Isotropic]).ToArray();
        var first = sims.Take(e.Nsim).ToArray();
        var iso = obs[EdgeCorrectionKind.Isotropic];
        var pw = Envelopes.FromSimulations(obs.R, iso, obs.Theo, first, new EnvelopeOptions { Simulations = e.Nsim }, false, null);
        var gl = Envelopes.FromSimulations(obs.R, iso, obs.Theo, first, new EnvelopeOptions { Simulations = e.Nsim, Type = EnvelopeType.Global },
                                           false, sims.Skip(e.Nsim).ToArray());
        return (pw, gl);
    }

    [Theory]
    [MemberData(nameof(MarkedFixture.All), MemberType = typeof(MarkedFixture))]
    public void Random_labelling_envelopes_and_tests_match_spatstat(string name)
    {
        var (f, x, i, j) = Load(name);
        var e = f.Envelope;
        var (pw, gl) = RandomLabellingEnvelopes(f, x, i, j);
        Match(e.Obs, pw.Observed, Tight, "obs");
        Match(e.Mmean, pw.Center, Tight, "media");
        Match(e.Lo, pw.Lower, Tight, "lo");
        Match(e.Hi, pw.Upper, Tight, "hi");
        Match(e.GlobalMmean, gl.Center, Tight, "media global");
        Match(e.GlobalLo, gl.Lower, Tight, "global lo");
        Match(e.GlobalHi, gl.Upper, Tight, "global hi");
        void Check(InteractionFixture.TestData expected, GlobalTestResult actual)
        {
            Tol.Close(expected.Statistic, actual.Statistic, Tight, actual.Name + " " + actual.Alternative);
            Tol.Close(expected.P, actual.PValue, 1e-12, actual.Name + " p " + actual.Alternative);
        }
        Check(e.Dclf, Envelopes.Dclf(pw));
        Check(e.Mad, Envelopes.Mad(pw));
        Check(e.DclfGreater, Envelopes.Dclf(pw, TestAlternative.Greater));
        Check(e.MadLess, Envelopes.Mad(pw, TestAlternative.Less));
    }

    [Fact]
    public void Pair_cache_gives_the_same_function_as_a_fresh_computation()
    {
        var (_, x, i, j) = Load("amacrine");
        var env = MarkedEnvelopes.Compute(CrossFunctionKind.MarkConnect, x, i, j,
            CrossFunctions.Compute(CrossFunctionKind.MarkConnect, x, i, j), EdgeCorrectionKind.Isotropic, new CrossFunctionOptions(),
            new EnvelopeOptions { Simulations = 5, Seed = 4 }, MarkedNullModel.RandomLabelling);
        // la primera simulación recalculada sin caché
        var y = x.Relabel(new Random(Envelopes.SeedFor(4, 0)));
        var p = CrossFunctions.Compute(CrossFunctionKind.MarkConnect, y, i, j, new CrossFunctionOptions { R = env.R, Corrections = new[] { EdgeCorrectionKind.Isotropic } });
        Tol.AllClose(p[EdgeCorrectionKind.Isotropic], env.Simulated[0], 1e-12, "p_ij");
    }

    [Fact]
    public void Random_labelling_is_reproducible_and_keeps_type_counts()
    {
        var (_, x, i, j) = Load("amacrine");
        var l = CrossFunctions.Compute(CrossFunctionKind.Lcross, x, i, j);
        var o = new EnvelopeOptions { Simulations = 19, Seed = 11, Type = EnvelopeType.Global };
        var a = MarkedEnvelopes.Compute(CrossFunctionKind.Lcross, x, i, j, l, EdgeCorrectionKind.Isotropic, new CrossFunctionOptions(), o, MarkedNullModel.RandomLabelling);
        var b = MarkedEnvelopes.Compute(CrossFunctionKind.Lcross, x, i, j, l, EdgeCorrectionKind.Isotropic, new CrossFunctionOptions(), o, MarkedNullModel.RandomLabelling);
        Assert.Equal(a.Lower, b.Lower);
        Assert.Equal(a.Upper, b.Upper);
        Assert.False(a.UsesTheory);
        var y = x.Relabel(new Random(3));
        Assert.Equal(x.Counts, y.Counts);
    }

    [Fact]
    public void Amacrine_on_and_off_cells_are_not_attracted_but_inhibit_at_short_range()
    {
        // Las células «on» y «off» de amacrine son dos capas independientes: no hay atracción cruzada
        // (Diggle 1986; Baddeley et al. 2015, sec. 14.6), y dentro de cada tipo hay inhibición.
        var (_, x, i, j) = Load("amacrine");
        var l = CrossFunctions.Compute(CrossFunctionKind.Lcross, x, i, j);
        var env = MarkedEnvelopes.Compute(CrossFunctionKind.Lcross, x, i, j, l, EdgeCorrectionKind.Isotropic, new CrossFunctionOptions(),
            new EnvelopeOptions { Simulations = 99, Seed = 1 }, MarkedNullModel.IndependentCsr);
        Assert.True(env.UsesTheory);
        Assert.True(Envelopes.Dclf(env, TestAlternative.Greater).PValue > 0.05, "no debería detectar atracción");
        // con etiquetado aleatorio sí se ve la segregación: los pares mixtos a corta distancia son más que bajo permutación
        var rl = MarkedEnvelopes.Compute(CrossFunctionKind.Lcross, x, i, j, l, EdgeCorrectionKind.Isotropic, new CrossFunctionOptions(),
            new EnvelopeOptions { Simulations = 99, Seed = 1 }, MarkedNullModel.RandomLabelling);
        Assert.True(Envelopes.Dclf(rl, TestAlternative.Greater).PValue <= 0.05, "bajo etiquetado aleatorio, más pares mixtos a corta distancia");
    }

    [Fact]
    public void Segregation_test_detects_separated_types_and_not_random_labels()
    {
        var w = Window.Rectangle(0, 1, 0, 1);
        var rng = new Random(5);
        var pts = Envelopes.UniformPoints(w, 200, rng);
        // izquierda tipo 0, derecha tipo 1: segregación fuerte
        var seg = new MarkedPattern(new PointPattern(pts, w), pts.Select(p => p.X < 0.5 ? 0 : 1).ToArray(), new[] { "a", "b" });
        var r1 = RelativeRisk.SegregationTest(seg, 0.1, 39, 1);
        Assert.True(r1.PValue <= 0.05, $"p = {r1.PValue}");
        // marcas al azar: no hay segregación
        var rnd = new MarkedPattern(new PointPattern(pts, w), pts.Select(_ => rng.Next(2)).ToArray(), new[] { "a", "b" });
        var r2 = RelativeRisk.SegregationTest(rnd, 0.1, 39, 1);
        Assert.True(r2.PValue > 0.05, $"p = {r2.PValue}");
    }

    [Fact]
    public void Probability_grids_sum_to_one_inside_the_window()
    {
        var (_, x, _, _) = Load("urkiola");
        var g = RelativeRisk.OnSquareGrid(x, 5, 5);
        int inside = 0;
        for (int k = 0; k < g.Grids[0].Values.Length; k++)
        {
            double s = g.Grids.Sum(gr => gr.Values[k]);
            if (double.IsNaN(s)) continue;
            inside++;
            Assert.InRange(s, 1 - 1e-9, 1 + 1e-9);
        }
        Assert.True(inside > 100);
    }

    [Fact]
    public void Types_are_sorted_numerically_when_labels_are_numbers()
    {
        Assert.Equal(new[] { "2", "10", "100" }, MarkedPattern.SortTypes(new[] { "100", "2", "10" }));
        Assert.Equal(new[] { "Pino", "roble" }, MarkedPattern.SortTypes(new[] { "roble", "Pino" }));
    }
}
