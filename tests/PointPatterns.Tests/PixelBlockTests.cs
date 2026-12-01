using PointPatterns.Spatial;

namespace PointPatterns.Tests;

/// <summary>Conversión del bloque de píxeles del SDK (formas y tipos que devuelve según el formato del ráster).</summary>
public class PixelBlockTests
{
    // Bloque de 3 columnas × 2 filas, fila 0 arriba:  1  2  3  /  4  ND 6
    private const int W = 3, H = 2;
    private static readonly double[] Expected = { 4, double.NaN, 6, 1, 2, 3 }; // desde la fila inferior

    private static T[,] ColRow<T>(Func<double, T> f)
    {
        double[,] v = { { 1, 4 }, { 2, -9999 }, { 3, 6 } }; // [columna, fila]
        var a = new T[W, H];
        for (int c = 0; c < W; c++) for (int r = 0; r < H; r++) a[c, r] = f(v[c, r]);
        return a;
    }

    private static void Check(double[] actual)
    {
        Assert.Equal(Expected.Length, actual.Length);
        for (int i = 0; i < Expected.Length; i++)
            if (double.IsNaN(Expected[i])) Assert.True(double.IsNaN(actual[i]), $"[{i}] debería ser NaN");
            else Assert.Equal(Expected[i], actual[i]);
    }

    [Fact]
    public void Float_block_with_bit_packed_mask_like_an_ascii_grid()
    {
        // Máscara de ASCII grid: un bit por píxel, por filas, el más significativo primero (1 = con datos).
        // Píxeles 0..5 = 1 1 1 1 0 1 → 11110100
        var mask = new byte[] { 0b11110100 };
        Check(PixelBlockValues.ToBottomUp(ColRow(v => (float)v), mask, null, W, H));
        Check(PixelBlockValues.ToBottomUp(ColRow(v => (float)v), mask, -9999, W, H));
    }

    [Fact]
    public void NoData_value_without_mask_for_every_pixel_type()
    {
        Check(PixelBlockValues.ToBottomUp(ColRow(v => v), null, -9999, W, H));
        Check(PixelBlockValues.ToBottomUp(ColRow(v => (float)v), null, -9999f, W, H));
        Check(PixelBlockValues.ToBottomUp(ColRow(v => (int)v), null, -9999, W, H));
        Check(PixelBlockValues.ToBottomUp(ColRow(v => (short)v), null, -9999, W, H));
        // Enteros sin signo: el NoData típico es el máximo del tipo.
        Check(PixelBlockValues.ToBottomUp(ColRow(v => v < 0 ? (byte)255 : (byte)v), null, 255, W, H));
        Check(PixelBlockValues.ToBottomUp(ColRow(v => v < 0 ? ushort.MaxValue : (ushort)v), null, ushort.MaxValue, W, H));
    }

    [Fact]
    public void Byte_per_pixel_and_two_dimensional_masks()
    {
        Check(PixelBlockValues.ToBottomUp(ColRow(v => v), new byte[] { 1, 1, 1, 1, 0, 1 }, null, W, H));
        var m2 = new byte[W, H] { { 1, 1 }, { 1, 0 }, { 1, 1 } };
        Check(PixelBlockValues.ToBottomUp(ColRow(v => v), m2, null, W, H));
    }

    [Fact]
    public void One_dimensional_and_transposed_data()
    {
        var rowMajor = new float[] { 1, 2, 3, 4, -9999, 6 };
        Check(PixelBlockValues.ToBottomUp(rowMajor, null, -9999, W, H));
        var rowCol = new double[H, W] { { 1, 2, 3 }, { 4, -9999, 6 } };
        Check(PixelBlockValues.ToBottomUp(rowCol, null, -9999, W, H));
    }

    [Fact]
    public void Float_nodata_is_matched_after_single_precision_rounding()
    {
        float nd = -3.4028235e38f;
        var a = new float[1, 1] { { nd } };
        Assert.True(double.IsNaN(PixelBlockValues.ToBottomUp(a, null, (double)nd, 1, 1)[0]));
        Assert.True(double.IsNaN(PixelBlockValues.ToBottomUp(new[] { float.NaN }, null, null, 1, 1)[0]));
    }
}
