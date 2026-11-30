using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Marked;
using PointPatterns.Models;

namespace PointPatterns.Tests;

/// <summary>Referencias de la fase 4 generadas por tools/R/generate_model_fixtures.R.</summary>
public sealed class ModelFixture
{
    private static readonly Dictionary<string, ModelFixture> Cache = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static ModelFixture Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var f)) return f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "models_" + name + ".json");
            f = JsonSerializer.Deserialize<ModelFixture>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException("Fixture vacío: " + name);
            Cache[name] = f;
            return f;
        }
    }

    public PointsData Points { get; set; } = new();
    public string[]? Marks { get; set; }
    public string[]? Types { get; set; }
    public SpatstatFixture.WindowData Window { get; set; } = new();
    public Dictionary<string, FitData> Models { get; set; } = new();
    public ImageData? Elev { get; set; }
    public ImageData? Grad { get; set; }
    [JsonPropertyName("elev_at_data")] public double[]? ElevAtData { get; set; }
    [JsonPropertyName("grad_at_data")] public double[]? GradAtData { get; set; }
    public LinesData? Lines { get; set; }
    [JsonPropertyName("dist_at_data")] public double[]? DistAtData { get; set; }
    [JsonPropertyName("dummy_by_type")] public int[]? DummyByType { get; set; }
    [JsonPropertyName("lrt_m1_m2")] public LrtData? LrtM1M2 { get; set; }
    [JsonPropertyName("lrt_m0_m1")] public LrtData? LrtM0M1 { get; set; }
    public LurkingData? Lurking { get; set; }
    public QuadratData? Quadrat { get; set; }
    public KinhomData? Kinhom { get; set; }
    public PcfinhomData? Pcfinhom { get; set; }
    public QuadratureData? Quadrature { get; set; }

    public Window ToWindow() =>
        PointPatterns.Geometry.Window.FromRings(Window.Rings.Select(r => r.X.Zip(r.Y, (x, y) => new Point2D(x, y))));

    public PointPattern ToPattern() => new(Points.X.Zip(Points.Y, (x, y) => new Point2D(x, y)).ToList(), ToWindow());

    public MarkedPattern ToMarked()
    {
        var x = ToPattern();
        var index = Types!.Select((t, k) => (t, k)).ToDictionary(p => p.t, p => p.k);
        return new MarkedPattern(x, Marks!.Select(m => index[m]).ToArray(), Types!);
    }

    public sealed class PointsData
    {
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
    }

    public sealed class FitData
    {
        public string Formula { get; set; } = "";
        public string[] Names { get; set; } = Array.Empty<string>();
        public double[] Coef { get; set; } = Array.Empty<double>();
        public double[] Se { get; set; } = Array.Empty<double>();
        public double[][] Vcov { get; set; } = Array.Empty<double[]>();
        public double Loglik { get; set; }
        public double Aic { get; set; }
        [JsonPropertyName("fitted_data")] public double[] FittedData { get; set; } = Array.Empty<double>();
        public int Ndata { get; set; }
        public int Ndummy { get; set; }
        [JsonPropertyName("total_weight")] public double TotalWeight { get; set; }
    }

    public sealed class ImageData
    {
        public double Xmin { get; set; }
        public double Xmax { get; set; }
        public double Ymin { get; set; }
        public double Ymax { get; set; }
        public int Columns { get; set; }
        public int Rows { get; set; }
        public double?[] Values { get; set; } = Array.Empty<double?>();

        public RasterCovariate ToCovariate(string name) => new(name, new Envelope(Xmin, Ymin, Xmax, Ymax), Columns, Rows,
            Values.Select(v => v ?? double.NaN).ToArray());
    }

    public sealed class LinesData
    {
        public double[] X0 { get; set; } = Array.Empty<double>();
        public double[] Y0 { get; set; } = Array.Empty<double>();
        public double[] X1 { get; set; } = Array.Empty<double>();
        public double[] Y1 { get; set; } = Array.Empty<double>();
    }

    public sealed class LrtData
    {
        public double Deviance { get; set; }
        public int Df { get; set; }
        public double P { get; set; }
    }

    public sealed class LurkingData
    {
        public double[] Covariate { get; set; } = Array.Empty<double>();
        public double[] Value { get; set; } = Array.Empty<double>();
        [JsonPropertyName("theo_covariate")] public double[] TheoCovariate { get; set; } = Array.Empty<double>();
        [JsonPropertyName("theo_sd")] public double[] TheoSd { get; set; } = Array.Empty<double>();
    }

    public sealed class QuadratData
    {
        public int Nx { get; set; }
        public int Ny { get; set; }
        public int[] Observed { get; set; } = Array.Empty<int>();
        public double[] Expected { get; set; } = Array.Empty<double>();
        public double Statistic { get; set; }
        public int Df { get; set; }
        public double P { get; set; }
    }

    public sealed class KinhomData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Iso { get; set; } = Array.Empty<double?>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("iso_raw")] public double?[] IsoRaw { get; set; } = Array.Empty<double?>();
        [JsonPropertyName("trans_raw")] public double?[] TransRaw { get; set; } = Array.Empty<double?>();
    }

    public sealed class PcfinhomData
    {
        public double[] R { get; set; } = Array.Empty<double>();
        public double?[] Trans { get; set; } = Array.Empty<double?>();
        public double?[] Iso { get; set; } = Array.Empty<double?>();
    }

    public sealed class QuadratureData
    {
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
        public double[] W { get; set; } = Array.Empty<double>();
        [JsonPropertyName("is_data")] public bool[] IsData { get; set; } = Array.Empty<bool>();
    }
}
