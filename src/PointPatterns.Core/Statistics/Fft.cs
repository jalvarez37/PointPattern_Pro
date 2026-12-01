namespace PointPatterns.Statistics;

/// <summary>Transformada rápida de Fourier compleja de base 2 (Cooley-Tukey iterativa), en 1 y 2 dimensiones.</summary>
public static class Fft
{
    /// <summary>Transformada directa (sin normalizar) en el lugar; la longitud debe ser potencia de 2.</summary>
    public static void Transform(double[] re, double[] im)
    {
        int n = re.Length;
        if ((n & (n - 1)) != 0) throw new ArgumentException("La longitud de la FFT debe ser una potencia de 2.");
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    double ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    /// <summary>Transformada 2D directa en el lugar de una grilla rows × cols guardada por filas.</summary>
    public static void Transform2D(double[] re, double[] im, int rows, int cols)
    {
        var r = new double[cols];
        var i = new double[cols];
        for (int row = 0; row < rows; row++)
        {
            Array.Copy(re, row * cols, r, 0, cols);
            Array.Copy(im, row * cols, i, 0, cols);
            Transform(r, i);
            Array.Copy(r, 0, re, row * cols, cols);
            Array.Copy(i, 0, im, row * cols, cols);
        }
        var cr = new double[rows];
        var ci = new double[rows];
        for (int col = 0; col < cols; col++)
        {
            for (int row = 0; row < rows; row++) { cr[row] = re[row * cols + col]; ci[row] = im[row * cols + col]; }
            Transform(cr, ci);
            for (int row = 0; row < rows; row++) { re[row * cols + col] = cr[row]; im[row * cols + col] = ci[row]; }
        }
    }

    public static int NextPowerOfTwo(int n)
    {
        int p = 1;
        while (p < n) p <<= 1;
        return p;
    }
}
