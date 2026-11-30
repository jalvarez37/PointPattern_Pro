using PointPatterns.Geometry;
using PointPatterns.Spatial;
using PointPatterns.Statistics;

namespace PointPatterns.Tests;

public class WindowTests
{
    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void AreaPerimeterAndContainment_MatchSpatstat(string name)
    {
        var f = SpatstatFixture.Load(name);
        var w = f.ToWindow();
        Tol.Close(f.Window.Area, w.Area, 1e-12, "área");
        Tol.Close(f.Window.Perimeter, w.Perimeter, 1e-12, "perímetro");
        Assert.Equal(f.Window.Type == "rectangle", w.IsRectangle);
        var pattern = f.ToPattern();
        Assert.All(pattern.Points, p => Assert.True(w.Contains(p)));
    }

    [Theory]
    [MemberData(nameof(SpatstatFixture.All), MemberType = typeof(SpatstatFixture))]
    public void IntersectionAreas_OfAGrid_SumToWindowArea(string name)
    {
        var w = SpatstatFixture.Load(name).ToWindow();
        var b = w.Bounds;
        double total = 0;
        int nx = 7, ny = 5;
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
                total += w.IntersectionArea(new Envelope(
                    b.MinX + i * b.Width / nx, b.MinY + j * b.Height / ny,
                    b.MinX + (i + 1) * b.Width / nx, b.MinY + (j + 1) * b.Height / ny));
        Tol.Close(w.Area, total, 1e-12, "suma de áreas recortadas");
    }

    [Fact]
    public void PolygonWithHole_ExcludesTheHole()
    {
        var outer = new[] { new Point2D(0, 0), new Point2D(0, 10), new Point2D(10, 10), new Point2D(10, 0) };
        var hole = new[] { new Point2D(4, 4), new Point2D(6, 4), new Point2D(6, 6), new Point2D(4, 6) };
        var w = Window.FromRings(new[] { outer, hole });
        Assert.False(w.IsRectangle);
        Assert.Equal(96, w.Area, 12);
        Assert.False(w.Contains(new Point2D(5, 5)));
        Assert.True(w.Contains(new Point2D(1, 1)));
        Assert.Equal(1, w.DistanceToBoundary(new Point2D(5, 3)), 12);
        Assert.Equal(4 - 2 * 2 * 0.25, w.IntersectionArea(new Envelope(3, 3, 5, 5)), 12);
    }
}

public class KdTreeTests
{
    [Fact]
    public void NearestAndRadius_MatchBruteForce()
    {
        var rng = new Random(12345);
        var pts = Enumerable.Range(0, 500).Select(_ => new Point2D(rng.NextDouble() * 100, rng.NextDouble() * 50)).ToList();
        pts.Add(pts[10]); // duplicado exacto
        var tree = new KdTree(pts);

        for (int i = 0; i < pts.Count; i++)
        {
            double brute = double.PositiveInfinity;
            for (int j = 0; j < pts.Count; j++)
                if (j != i) brute = Math.Min(brute, pts[i].DistanceTo(pts[j]));
            Assert.Equal(brute, tree.NearestNeighbour(i).Distance, 12);
        }
        Assert.Equal(0, tree.NearestNeighbour(10).Distance);

        for (int k = 0; k < 50; k++)
        {
            var q = new Point2D(rng.NextDouble() * 100, rng.NextDouble() * 50);
            double r = rng.NextDouble() * 15;
            var found = new List<int>();
            tree.Radius(q, r, (j, _) => found.Add(j));
            var expected = Enumerable.Range(0, pts.Count).Where(j => pts[j].DistanceTo(q) <= r).ToList();
            Assert.Equal(expected, found.OrderBy(j => j).ToList());
        }
    }
}

public class SpecialFunctionTests
{
    [Theory]
    [InlineData(0.0, 0.5)]
    [InlineData(1.959963984540054, 0.975)]
    [InlineData(-1.0, 0.15865525393145707)]
    [InlineData(-5.0, 2.866515718791939e-07)]
    [InlineData(3.0, 0.9986501019683699)]
    public void NormalCdf_KnownValues(double z, double expected) =>
        Tol.Close(expected, SpecialFunctions.NormalCdf(z), 1e-12, "Φ");

    [Theory]
    [InlineData(3.84145882069412, 1, 0.05)]
    [InlineData(18.307038053275146, 10, 0.05)]
    [InlineData(2.0, 7, 0.95984036873010159)]
    [InlineData(100.0, 30, 1.8568023365102387e-09)]
    public void ChiSquaredUpper_KnownValues(double x, double df, double expected) =>
        Tol.Close(expected, SpecialFunctions.ChiSquaredUpper(x, df), 1e-9, "χ²");
}

public class BoundingGeometryTests
{
    private static readonly PointPatterns.Geometry.Point2D[] Diamond =
    {
        new(0, 0), new(2, 2), new(4, 0), new(2, -2), new(2, 0), new(1, 0.5),
    };

    private static double Area(IReadOnlyList<PointPatterns.Geometry.Point2D> r)
    {
        double s = 0;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) s += r[j].X * r[i].Y - r[i].X * r[j].Y;
        return Math.Abs(s / 2);
    }

    [Fact]
    public void ConvexHull_KeepsOnlyExtremePoints()
    {
        var h = PointPatterns.Geometry.BoundingGeometry.ConvexHull(Diamond);
        Assert.Equal(4, h.Count);
        Assert.Equal(8, Area(h), 9);
    }

    [Fact]
    public void RectangleByArea_OfDiamondIsTheRotatedSquare()
    {
        // El rombo es un cuadrado girado 45°: su rectángulo mínimo es él mismo (área 8), no la extensión (área 16).
        var r = PointPatterns.Geometry.BoundingGeometry.MinimumRectangle(Diamond, byArea: true);
        Assert.Equal(8, Area(r), 9);
    }

    [Fact]
    public void RectangleByWidth_MinimisesTheShortSide()
    {
        // Rectángulo largo y fino girado 30°.
        double c = Math.Cos(Math.PI / 6), s = Math.Sin(Math.PI / 6);
        var pts = new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 1.0), (0.0, 1.0), (5.0, 0.5) }
            .Select(p => new PointPatterns.Geometry.Point2D(p.Item1 * c - p.Item2 * s, p.Item1 * s + p.Item2 * c)).ToArray();
        var r = PointPatterns.Geometry.BoundingGeometry.MinimumRectangle(pts, byArea: false);
        var sides = new[] { r[0].DistanceTo(r[1]), r[1].DistanceTo(r[2]) };
        Assert.Equal(1, sides.Min(), 9);
        Assert.Equal(10, sides.Max(), 9);
    }

    [Fact]
    public void Circle_ContainsAllPointsAndIsMinimal()
    {
        var (center, radius) = PointPatterns.Geometry.BoundingGeometry.MinimumEnclosingCircle(Diamond);
        Assert.Equal(2, center.X, 9);
        Assert.Equal(0, center.Y, 9);
        Assert.Equal(2, radius, 9);
    }

    [Theory]
    [InlineData(PointPatterns.Geometry.BoundingMethod.Envelope)]
    [InlineData(PointPatterns.Geometry.BoundingMethod.RectangleByArea)]
    [InlineData(PointPatterns.Geometry.BoundingMethod.RectangleByWidth)]
    [InlineData(PointPatterns.Geometry.BoundingMethod.ConvexHull)]
    [InlineData(PointPatterns.Geometry.BoundingMethod.Circle)]
    public void Window_ContainsEveryPoint(PointPatterns.Geometry.BoundingMethod method)
    {
        var rnd = new Random(7);
        var pts = Enumerable.Range(0, 300).Select(_ => new PointPatterns.Geometry.Point2D(rnd.NextDouble() * 5, rnd.NextDouble() * 2 + rnd.NextDouble())).ToArray();
        var w = PointPatterns.Geometry.BoundingGeometry.Window(pts, method);
        Assert.True(w.Area > 0);
        // Los puntos del borde pueden quedar a un lado u otro por redondeo; ninguno lejos de la ventana.
        Assert.All(pts, p => Assert.True(w.Contains(p) || w.DistanceToBoundary(p) < 1e-9));
    }

    [Fact]
    public void CollinearPoints_HaveNoArea()
    {
        var pts = new[] { new PointPatterns.Geometry.Point2D(0, 0), new(1, 1), new(2, 2) };
        Assert.Throws<InvalidOperationException>(() => PointPatterns.Geometry.BoundingGeometry.Ring(pts, PointPatterns.Geometry.BoundingMethod.ConvexHull));
    }
}
