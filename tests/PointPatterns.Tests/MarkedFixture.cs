using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Marked;

namespace PointPatterns.Tests;

/// <summary>Referencias de la fase 3 generadas por tools/R/generate_marked_fixtures.R.</summary>
public sealed class MarkedFixture
{
    public static readonly string[] Names = { "amacrine", "urkiola", "lansing" };
    public static IEnumerable<object[]> All => Names.Select(n => new object[] { n });

    private static readonly Dictionary<string, MarkedFixture> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static MarkedFixture Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var f)) return f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "marked_" + name + ".json");
            f = JsonSerializer.Deserialize<MarkedFixture>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException("Fixture vacío: " + name);
            Cache[name] = f;
            return f;
        }
    }

    public string Name { get; set; } = "";
    public string[] Types { get; set; } = Array.Empty<string>();
    public string I { get; set; } = "";
    public string J { get; set; } = "";
    public SpatstatFixture.WindowData Window { get; set; } = new();
    public PointsData Points { get; set; } = new();
    [JsonPropertyName("rmax_k_cross")] public double RmaxKCross { get; set; }
    [JsonPropertyName("rmax_g_cross")] public double RmaxGCross { get; set; }
    [JsonPropertyName("rmax_k_dot")] public double RmaxKDot { get; set; }
    public KData Kcross { get; set; } = new();
    [JsonPropertyName("lcross_iso")] public double?[] LcrossIso { get; set; } = Array.Empty<double?>();
    public KData Kdot { get; set; } = new();
    public PcfData Pcfcross { get; set; } = new();
    public PcfData Pcfdot { get; set; } = new();
    public GData Gcross { get; set; } = new();
    public GData Gdot { get; set; } = new();
    public MarkConnectData Markconnect { get; set; } = new();
    [JsonPropertyName("bw_relrisk")] public BandwidthData BwRelrisk { get; set; } = new();
    [JsonPropertyName("relrisk_points")] public RelriskData RelriskPoints { get; set; } = new();
    public SegregationData Segregation { get; set; } = new();
    public EnvelopeData Envelope { get; set; } = new();

    public MarkedPattern ToPattern()
    {
        var pts = Points.X.Zip(Points.Y, (x, y) => new Point2D(x, y)).ToList();
        var rings = Window.Rings.Select(r => r.X.Zip(r.Y, (x, y) => new Point2D(x, y)));
        var w = PointPatterns.Geometry.Window.FromRings(rings);
        var x = new PointPattern(pts, w);
        var index = Types.Select((t, k) => (t, k)).ToDictionary(p => p.t, p => p.k);
        return new MarkedPattern(x, Points.Marks.Select(m => index[m]).ToArray(), Types);
    }

    public sealed class PointsData
    {
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
        public string[] Marks { get; set; } = Array.Empty<string>();
    }

    public sealed class KData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Un { get; set; } = Array.Empty<double?>();
        public double?[] Border { get; set; } = Array.Empty<double?>();
        public double?[] Iso { get; set; } = Array.Empty<double?>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
    }

    public sealed class PcfData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double H { get; set; }
        public double?[] Iso { get; set; } = Array.Empty<double?>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("iso_default")] public double?[] IsoDefault { get; set; } = Array.Empty<double?>();
    }

    public sealed class GData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Raw { get; set; } = Array.Empty<double?>();
        public double?[] Rs { get; set; } = Array.Empty<double?>();
        public double?[] Km { get; set; } = Array.Empty<double?>();
    }

    public sealed class MarkConnectData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double Bw { get; set; }
        public double?[] Iso { get; set; } = Array.Empty<double?>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
        public double?[] Un { get; set; } = Array.Empty<double?>();
        public double Theo { get; set; }
        [JsonPropertyName("iso_default")] public double?[] IsoDefault { get; set; } = Array.Empty<double?>();
    }

    public sealed class BandwidthData
    {
        public double Sigma { get; set; }
        public double[] H { get; set; } = Array.Empty<double>();
        public double?[] Cv { get; set; } = Array.Empty<double?>();
    }

    public sealed class RelriskData
    {
        public double Sigma { get; set; }
        public double[][] Probs { get; set; } = Array.Empty<double[]>();
    }

    public sealed class SegregationData
    {
        public double Sigma { get; set; }
        public double Statistic { get; set; }
        public int[][] Perms { get; set; } = Array.Empty<int[]>();
        [JsonPropertyName("perm_statistic")] public double[] PermStatistic { get; set; } = Array.Empty<double>();
    }

    public sealed class EnvelopeData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public int Nsim { get; set; }
        public string[][] Sims { get; set; } = Array.Empty<string[]>();
        public double?[] Obs { get; set; } = Array.Empty<double?>();
        public double?[] Mmean { get; set; } = Array.Empty<double?>();
        public double?[] Lo { get; set; } = Array.Empty<double?>();
        public double?[] Hi { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("global_mmean")] public double?[] GlobalMmean { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("global_lo")] public double?[] GlobalLo { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("global_hi")] public double?[] GlobalHi { get; set; } = Array.Empty<double?>();
        public InteractionFixture.TestData Dclf { get; set; } = new();
        public InteractionFixture.TestData Mad { get; set; } = new();
        [JsonPropertyName("dclf_greater")] public InteractionFixture.TestData DclfGreater { get; set; } = new();
        [JsonPropertyName("mad_less")] public InteractionFixture.TestData MadLess { get; set; } = new();
    }
}
