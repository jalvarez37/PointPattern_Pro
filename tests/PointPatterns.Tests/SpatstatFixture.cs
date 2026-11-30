using System.Text.Json;
using System.Text.Json.Serialization;
using PointPatterns.Geometry;

namespace PointPatterns.Tests;

/// <summary>Resultados de referencia de spatstat generados por tools/R/generate_fixtures.R.</summary>
public sealed class SpatstatFixture
{
    public static readonly string[] Names = { "cells", "redwood", "japanesepines", "letterR_uniform" };
    public static readonly string[] RectangularNames = { "cells", "redwood", "japanesepines" };

    public static IEnumerable<object[]> All => Names.Select(n => new object[] { n });
    public static IEnumerable<object[]> Rectangular => RectangularNames.Select(n => new object[] { n });

    private static readonly Dictionary<string, SpatstatFixture> Cache = new();

    public static SpatstatFixture Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var f)) return f;
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json");
            f = JsonSerializer.Deserialize<SpatstatFixture>(File.ReadAllText(path), Options)
                ?? throw new InvalidOperationException("Fixture vacío: " + name);
            Cache[name] = f;
            return f;
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public string Name { get; set; } = "";
    public WindowData Window { get; set; } = new();
    public Coords Points { get; set; } = new();
    public int N { get; set; }
    public double Intensity { get; set; }
    public double[] Nndist { get; set; } = Array.Empty<double>();
    public ClarkEvansData Clarkevans { get; set; } = new();
    public QuadratData[] Quadrat { get; set; } = Array.Empty<QuadratData>();
    public KernelData[] Kernel { get; set; } = Array.Empty<KernelData>();
    public PixelData Pixels { get; set; } = new();
    public BandwidthData Bandwidth { get; set; } = new();

    public PointPattern ToPattern()
    {
        var pts = Points.X.Zip(Points.Y, (x, y) => new Point2D(x, y)).ToList();
        return new PointPattern(pts, ToWindow());
    }

    public Window ToWindow()
    {
        var rings = Window.Rings.Select(r => r.X.Zip(r.Y, (x, y) => new Point2D(x, y)));
        return PointPatterns.Geometry.Window.FromRings(rings);
    }

    public sealed class Coords
    {
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
    }

    public sealed class WindowData
    {
        public string Type { get; set; } = "";
        public Coords[] Rings { get; set; } = Array.Empty<Coords>();
        public double Area { get; set; }
        public double Perimeter { get; set; }
    }

    public sealed class ClarkEvansData
    {
        public double Naive { get; set; }
        [JsonPropertyName("p_naive")] public double PNaive { get; set; }
        [JsonPropertyName("p_naive_clustered")] public double PNaiveClustered { get; set; }
        [JsonPropertyName("p_naive_regular")] public double PNaiveRegular { get; set; }
        public double? Donnelly { get; set; }
        [JsonPropertyName("p_donnelly")] public double? PDonnelly { get; set; }
    }

    public sealed class QuadratData
    {
        public int Nx { get; set; }
        public int Ny { get; set; }
        public double[] Observed { get; set; } = Array.Empty<double>();
        public double[] Expected { get; set; } = Array.Empty<double>();
        public double X2 { get; set; }
        public double Df { get; set; }
        public double P { get; set; }
    }

    public sealed class KernelData
    {
        public string Kernel { get; set; } = "";
        public double Sigma { get; set; }
        public double[] Noedge { get; set; } = Array.Empty<double>();
        [JsonPropertyName("noedge_loo")] public double[] NoedgeLoo { get; set; } = Array.Empty<double>();
        [JsonPropertyName("edge_loo")] public double[]? EdgeLoo { get; set; }
        [JsonPropertyName("edge_diggle_loo")] public double[]? EdgeDiggleLoo { get; set; }
    }

    public sealed class PixelData
    {
        public double Sigma { get; set; }
        public double[] Xcol { get; set; } = Array.Empty<double>();
        public double[] Yrow { get; set; } = Array.Empty<double>();
        public double?[] Noedge { get; set; } = Array.Empty<double?>();
        public double?[] Edge { get; set; } = Array.Empty<double?>();
    }

    public sealed class BandwidthData
    {
        public double[] Scott { get; set; } = Array.Empty<double>();
        [JsonPropertyName("scott_iso")] public double ScottIso { get; set; }
        public double Ppl { get; set; }
        [JsonPropertyName("ppl_sigma")] public double[] PplSigma { get; set; } = Array.Empty<double>();
        [JsonPropertyName("ppl_cv")] public double[] PplCv { get; set; } = Array.Empty<double>();
    }
}

internal static class Tol
{
    /// <summary>Compara con error relativo (o absoluto cuando el valor esperado es casi cero).</summary>
    public static void Close(double expected, double actual, double relTol, string? what = null)
    {
        double scale = Math.Max(Math.Abs(expected), 1e-12);
        double err = Math.Abs(actual - expected) / scale;
        Assert.True(err <= relTol || Math.Abs(actual - expected) <= 1e-12,
            $"{what}: esperado {expected:R}, obtenido {actual:R}, error relativo {err:E3} > {relTol:E1}");
    }

    public static void AllClose(IReadOnlyList<double> expected, IReadOnlyList<double> actual, double relTol, string? what = null)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++) Close(expected[i], actual[i], relTol, $"{what}[{i}]");
    }
}
