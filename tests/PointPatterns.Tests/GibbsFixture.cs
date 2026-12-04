using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Marked;

namespace PointPatterns.Tests;

/// <summary>Referencias de la fase 5 generadas por tools/R/generate_gibbs_fixtures.R.</summary>
public sealed class GibbsFixture
{
    private static readonly Dictionary<string, GibbsFixture> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static GibbsFixture Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var f)) return f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "gibbs_" + name + ".json");
            f = JsonSerializer.Deserialize<GibbsFixture>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException("Fixture vacío: " + name);
            Cache[name] = f;
            return f;
        }
    }

    public ModelFixture.PointsData Points { get; set; } = new();
    public string[]? Marks { get; set; }
    public string[]? Types { get; set; }
    public SpatstatFixture.WindowData Window { get; set; } = new();
    public Dictionary<string, GibbsFit> Models { get; set; } = new();
    public ProfileData? Profile { get; set; }
    public Dictionary<string, CoxFit>? Cox { get; set; }
    /// <summary>Coeficientes de la tendencia de kppm (bei).</summary>
    public TrendData? Trend { get; set; }

    public sealed class TrendData
    {
        public string[] Names { get; set; } = Array.Empty<string>();
        public double[] Coef { get; set; } = Array.Empty<double>();
    }

    public Window ToWindow() =>
        PointPatterns.Geometry.Window.FromRings(Window.Rings.Select(r => r.X.Zip(r.Y, (x, y) => new Point2D(x, y))));

    public PointPattern ToPattern() => new(Points.X.Zip(Points.Y, (x, y) => new Point2D(x, y)).ToList(), ToWindow());

    public MarkedPattern ToMarked()
    {
        var x = ToPattern();
        var index = Types!.Select((t, k) => (t, k)).ToDictionary(p => p.t, p => p.k);
        return new MarkedPattern(x, Marks!.Select(m => index[m]).ToArray(), Types!);
    }

    public sealed class GibbsFit
    {
        public string[] Names { get; set; } = Array.Empty<string>();
        public double?[] Coef { get; set; } = Array.Empty<double?>();
        public double?[] Se { get; set; } = Array.Empty<double?>();
        public double?[][] Vcov { get; set; } = Array.Empty<double?[]>();
        public double Logpl { get; set; }
        public double Aic { get; set; }
        public double Rbord { get; set; }
        public double? Hc { get; set; }
        public double[][]? Hradii { get; set; }
    }

    public sealed class ProfileData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double[] Logpl { get; set; } = Array.Empty<double>();
        public double Best { get; set; }
        public GibbsFit Fit { get; set; } = new();
    }

    public sealed class CoxFit
    {
        public string Statistic { get; set; } = "";
        public Dictionary<string, double> Par { get; set; } = new();
        public Dictionary<string, double?> Modelpar { get; set; } = new();
        public double Value { get; set; }
        public double Rmin { get; set; }
        public double Rmax { get; set; }
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Obs { get; set; } = Array.Empty<double?>();
        public double?[] Fit { get; set; } = Array.Empty<double?>();
        public double Lambda { get; set; }
        /// <summary>Media de mu sobre la ventana (con tendencia, mu es una imagen).</summary>
        [JsonPropertyName("mu_mean")] public double? MuMean { get; set; }
    }
}
