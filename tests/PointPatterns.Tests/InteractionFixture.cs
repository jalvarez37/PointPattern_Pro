using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;

namespace PointPatterns.Tests;

/// <summary>Referencias de la fase 2 generadas por tools/R/generate_interaction_fixtures.R.</summary>
public sealed class InteractionFixture
{
    public static IEnumerable<object[]> All => SpatstatFixture.Names.Select(n => new object[] { n });
    public static IEnumerable<object[]> Rectangular => SpatstatFixture.RectangularNames.Select(n => new object[] { n });

    private static readonly Dictionary<string, InteractionFixture> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static InteractionFixture Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var f)) return f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "interaction_" + name + ".json");
            f = JsonSerializer.Deserialize<InteractionFixture>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException("Fixture vacío: " + name);
            Cache[name] = f;
            return f;
        }
    }

    public string Name { get; set; } = "";
    public int N { get; set; }
    public KData K { get; set; } = new();
    public LData L { get; set; } = new();
    public double RmaxK { get; set; }
    public double Boundingradius { get; set; }
    public GData G { get; set; } = new();
    public PcfData Pcf { get; set; } = new();
    public FData F { get; set; } = new();
    public JData J { get; set; } = new();
    public double RmaxF { get; set; }
    public EnvelopeData Envelope { get; set; } = new();


    public sealed class KData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Un { get; set; } = Array.Empty<double?>();
        public double?[] Border { get; set; } = Array.Empty<double?>();
        public double?[] Iso { get; set; } = Array.Empty<double?>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
    }

    public sealed class LData
    {
        public double?[] Iso { get; set; } = Array.Empty<double?>();
    }

    public sealed class PcfData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double H { get; set; }
        [JsonPropertyName("iso_weighted")] public double?[] IsoWeighted { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("trans_weighted")] public double?[] TransWeighted { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("iso_none")] public double?[] IsoNone { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("trans_none")] public double?[] TransNone { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("iso_spatstat_default")] public double?[] IsoDefault { get; set; } = Array.Empty<double?>();
    }

    public sealed class FData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Raw { get; set; } = Array.Empty<double?>();
        public double?[] Rs { get; set; } = Array.Empty<double?>();
        public double?[] Km { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("raw_exact")] public double?[] RawExact { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("rs_exact")] public double?[] RsExact { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("km_exact")] public double?[] KmExact { get; set; } = Array.Empty<double?>();
        public int Npixel { get; set; }
    }

    public sealed class GData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Raw { get; set; } = Array.Empty<double?>();
        public double?[] Rs { get; set; } = Array.Empty<double?>();
        public double?[] Km { get; set; } = Array.Empty<double?>();
    }

    public sealed class JData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Un { get; set; } = Array.Empty<double?>();
        public double?[] Rs { get; set; } = Array.Empty<double?>();
        public double?[] Km { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("un_exact")] public double?[] UnExact { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("rs_exact")] public double?[] RsExact { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("km_exact")] public double?[] KmExact { get; set; } = Array.Empty<double?>();
    }

    public sealed class TestData
    {
        public double Statistic { get; set; }
        public double P { get; set; }
    }

    public sealed class EnvelopeData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public int Nsim { get; set; }
        public SpatstatFixture.Coords[] Sims { get; set; } = Array.Empty<SpatstatFixture.Coords>();
        public double?[] Obs { get; set; } = Array.Empty<double?>();
        public double?[] Theo { get; set; } = Array.Empty<double?>();
        public double?[] Lo { get; set; } = Array.Empty<double?>();
        public double?[] Hi { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("global_lo")] public double?[] GlobalLo { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("global_hi")] public double?[] GlobalHi { get; set; } = Array.Empty<double?>();
        public TestData Dclf { get; set; } = new();
        public TestData Mad { get; set; } = new();
        [JsonPropertyName("dclf_greater")] public TestData DclfGreater { get; set; } = new();
        [JsonPropertyName("mad_greater")] public TestData MadGreater { get; set; } = new();
        [JsonPropertyName("dclf_less")] public TestData DclfLess { get; set; } = new();
        [JsonPropertyName("mad_less")] public TestData MadLess { get; set; } = new();
    }
}
