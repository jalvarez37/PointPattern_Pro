namespace PointPatterns.Spatial;

/// <summary>
/// Conversión de un bloque de píxeles leído de un ráster (PixelBlock del SDK de ArcGIS Pro) a los valores que usa el
/// núcleo: un arreglo por filas desde la fila inferior, con NaN donde no hay datos. No depende de ArcGIS, así se prueba
/// fuera de Pro.
/// <para>
/// Formatos que acepta, porque el SDK no es uniforme entre formatos y tipos de píxel:
/// <list type="bullet">
/// <item>Datos: arreglo de 2 dimensiones [columna, fila] (lo que devuelve GetPixelData), también [fila, columna] si las
/// dimensiones lo delatan, o de 1 dimensión por filas; de cualquier tipo numérico (byte, enteros con o sin signo,
/// float, double).</item>
/// <item>Máscara de NoData (1 = con datos, 0 = sin datos): null; 2 dimensiones; 1 dimensión con un byte por píxel; o
/// 1 dimensión empaquetada en bits por filas, el bit más significativo primero (lo que devuelve GetNoDataMask, por
/// ejemplo con un ASCII grid).</item>
/// </list>
/// La fila 0 del bloque es la de arriba (y máxima).
/// </para>
/// </summary>
public static class PixelBlockValues
{
    public static double[] ToBottomUp(Array data, Array? mask, double? noData, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (width < 1 || height < 1) throw new ArgumentException("El bloque de píxeles está vacío.");
        if (data.Length < (long)width * height)
            throw new ArgumentException($"El bloque tiene {data.Length} valores y se esperaban {width} × {height}.");
        Func<int, int, double> value = Reader(data, width, height);
        Func<int, int, bool> valid = MaskReader(mask, width, height);
        float? ndf = noData is double nd && nd >= float.MinValue && nd <= float.MaxValue ? (float)nd : null;

        var result = new double[width * height];
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                double v = value(col, row);
                bool missing = !valid(col, row) || !double.IsFinite(v)
                               || (noData.HasValue && (v == noData.Value || (ndf.HasValue && (float)v == ndf.Value)));
                result[(height - 1 - row) * width + col] = missing ? double.NaN : v;
            }
        return result;
    }

    private static Func<int, int, double> Reader(Array data, int width, int height)
    {
        if (data.Rank == 1)
        {
            return data switch
            {
                float[] f => (c, r) => f[r * width + c],
                double[] d => (c, r) => d[r * width + c],
                _ => (c, r) => Convert.ToDouble(data.GetValue(r * width + c), System.Globalization.CultureInfo.InvariantCulture),
            };
        }
        if (data.Rank != 2) throw new ArgumentException($"El bloque de píxeles tiene {data.Rank} dimensiones.");
        // GetPixelData devuelve [columna, fila]; si las dimensiones solo encajan al revés, se transpone.
        bool transposed = data.GetLength(0) != width && data.GetLength(0) == height && data.GetLength(1) == width;
        if (!transposed && (data.GetLength(0) < width || data.GetLength(1) < height))
            throw new ArgumentException($"El bloque mide {data.GetLength(0)} × {data.GetLength(1)} y se esperaban {width} × {height}.");
        return (data, transposed) switch
        {
            (float[,] f, false) => (c, r) => f[c, r],
            (float[,] f, true) => (c, r) => f[r, c],
            (double[,] d, false) => (c, r) => d[c, r],
            (double[,] d, true) => (c, r) => d[r, c],
            (_, false) => (c, r) => Convert.ToDouble(data.GetValue(c, r), System.Globalization.CultureInfo.InvariantCulture),
            _ => (c, r) => Convert.ToDouble(data.GetValue(r, c), System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    private static Func<int, int, bool> MaskReader(Array? mask, int width, int height)
    {
        if (mask == null || mask.Length == 0) return (_, _) => true;
        long n = (long)width * height;
        if (mask.Rank == 2)
        {
            bool transposed = mask.GetLength(0) != width && mask.GetLength(0) == height && mask.GetLength(1) == width;
            return transposed ? (c, r) => NonZero(mask.GetValue(r, c)) : (c, r) => NonZero(mask.GetValue(c, r));
        }
        if (mask.Rank != 1) return (_, _) => true;
        if (mask.Length >= n) return (c, r) => NonZero(mask.GetValue(r * width + c));
        if (mask.Length >= (n + 7) / 8)
        {
            // Un bit por píxel, por filas, el más significativo primero.
            var bytes = new byte[mask.Length];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(mask.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
            return (c, r) =>
            {
                long k = (long)r * width + c;
                return (bytes[k >> 3] & (0x80 >> (int)(k & 7))) != 0;
            };
        }
        // Tamaño desconocido: no se usa la máscara (el valor NoData sigue descartando píxeles).
        return (_, _) => true;
    }

    private static bool NonZero(object? v) => v switch
    {
        null => true,
        bool b => b,
        _ => Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) != 0,
    };
}
