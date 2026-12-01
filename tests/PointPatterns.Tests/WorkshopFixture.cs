using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Models;

namespace PointPatterns.Tests;

/// <summary>
/// Referencias de la fase 6 (taller de Gimond: Starbucks de Massachusetts, en km) generadas por
/// tools/R/generate_workshop_fixtures.R.
/// </summary>
public sealed class WorkshopFixture
{
    private static readonly Dictionary<string, object> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static T LoadFile<T>(string file)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(file, out var f)) return (T)f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
            var v = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? throw new InvalidOperationException("Fixture vacío: " + file);
            Cache[file] = v!;
            return v;
        }
    }

    public static WorkshopFixture Starbucks => LoadFile<WorkshopFixture>("workshop_starbucks.json");
    public static BeiEffect Bei => LoadFile<BeiEffect>("workshop_bei.json");

    public ModelFixture.PointsData Points { get; set; } = new();
    public SpatstatFixture.WindowData Window { get; set; } = new();
    public ModelFixture.ImageData Logpop { get; set; } = new();
    public ModelFixture.ImageData Pop { get; set; } = new();
    [JsonPropertyName("tess_breaks")] public TessData TessBreaks { get; set; } = new();
    [JsonPropertyName("tess_quantiles")] public TessData TessQuantiles { get; set; } = new();
    [JsonPropertyName("tess_polygons")] public TessData TessPolygons { get; set; } = new();
    public double[] Zx { get; set; } = Array.Empty<double>();
    public RhohatData[] Rhohat { get; set; } = Array.Empty<RhohatData>();
    public double[] Ann { get; set; } = Array.Empty<double>();
    [JsonPropertyName("nndist_k")] public NndistData[] NndistK { get; set; } = Array.Empty<NndistData>();
    [JsonPropertyName("clarkevans_none")] public double ClarkEvansNone { get; set; }
    public DiscData[] Disc { get; set; } = Array.Empty<DiscData>();
    public EffectData Effect { get; set; } = new();

    public Window ToWindow() =>
        PointPatterns.Geometry.Window.FromRings(Window.Rings.Select(r => r.X.Zip(r.Y, (x, y) => new Point2D(x, y))));

    public PointPattern ToPattern() => new(Points.X.Zip(Points.Y, (x, y) => new Point2D(x, y)).ToList(), ToWindow());

    public sealed class TessData
    {
        public int[] Counts { get; set; } = Array.Empty<int>();
        public double[] Areas { get; set; } = Array.Empty<double>();
        public double?[] Intensity { get; set; } = Array.Empty<double?>();
        public double[] Expected { get; set; } = Array.Empty<double>();
        public double Statistic { get; set; }
        public int Df { get; set; }
        public double P { get; set; }
        public double[] Breaks { get; set; } = Array.Empty<double>();
        public SpatstatFixture.WindowData[] Tiles { get; set; } = Array.Empty<SpatstatFixture.WindowData>();
    }

    public sealed class RhohatData
    {
        public string Method { get; set; } = "";
        public double[] Z { get; set; } = Array.Empty<double>();
        public double[] Rho { get; set; } = Array.Empty<double>();
        public double[] Var { get; set; } = Array.Empty<double>();
        public double[] Hi { get; set; } = Array.Empty<double>();
        public double[] Lo { get; set; } = Array.Empty<double>();
        public double Ave { get; set; }
        public double Sigma { get; set; }
    }

    public sealed class NndistData
    {
        public int K { get; set; }
        public double[] D { get; set; } = Array.Empty<double>();
    }

    public sealed class DiscData
    {
        public double Sigma { get; set; }
        public double[] Noedge { get; set; } = Array.Empty<double>();
        [JsonPropertyName("edge_mass")] public double[] EdgeMass { get; set; } = Array.Empty<double>();
        public ModelFixture.ImageData Grid { get; set; } = new();
        [JsonPropertyName("grid_max")] public double GridMax { get; set; }
        [JsonPropertyName("grid_integral")] public double GridIntegral { get; set; }
    }

    public sealed class EffectData
    {
        public double[] Coef { get; set; } = Array.Empty<double>();
        public double[] Z { get; set; } = Array.Empty<double>();
        public double[] Lambda { get; set; } = Array.Empty<double>();
        public double[] Se { get; set; } = Array.Empty<double>();
        public double[] Hi { get; set; } = Array.Empty<double>();
        public double[] Lo { get; set; } = Array.Empty<double>();
    }

    public sealed class BeiEffect
    {
        [JsonPropertyName("grad_mean")] public double GradMean { get; set; }
        public EffectData Linear { get; set; } = new();
        public EffectData Quadratic { get; set; } = new();
        public RhohatData[] Rhohat { get; set; } = Array.Empty<RhohatData>();
        public double[] Zx { get; set; } = Array.Empty<double>();
    }
}
