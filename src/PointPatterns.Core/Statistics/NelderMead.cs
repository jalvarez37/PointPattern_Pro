namespace PointPatterns.Statistics;

/// <summary>Minimización sin derivadas por el método símplex de Nelder y Mead (1965), con reinicios.</summary>
public static class NelderMead
{
    /// <summary>
    /// Minimiza <paramref name="f"/> desde <paramref name="start"/> con pasos iniciales <paramref name="step"/>. Se
    /// detiene cuando el símplex se achica por debajo de la tolerancia relativa en f y absoluta en x, y reinicia
    /// desde el mejor punto hasta que un reinicio ya no mejora (evita los falsos óptimos del método).
    /// </summary>
    public static (double[] X, double Value, int Evaluations) Minimize(Func<double[], double> f, double[] start, double[] step,
                                                                        double tol = 1e-12, int maxEvaluations = 20000)
    {
        var best = (double[])start.Clone();
        double bestValue = f(best);
        int evals = 1;
        for (int restart = 0; restart < 20 && evals < maxEvaluations; restart++)
        {
            var (x, v, e) = Run(f, best, step, tol, maxEvaluations - evals);
            evals += e;
            bool improved = v < bestValue - tol * (Math.Abs(bestValue) + tol);
            if (v <= bestValue)
            {
                best = x;
                bestValue = v;
            }
            if (!improved && restart > 0) break;
        }
        return (best, bestValue, evals);
    }

    private static (double[] X, double Value, int Evaluations) Run(Func<double[], double> f, double[] start, double[] step, double tol, int maxEval)
    {
        int n = start.Length;
        var pts = new double[n + 1][];
        var vals = new double[n + 1];
        pts[0] = (double[])start.Clone();
        vals[0] = f(pts[0]);
        int evals = 1;
        for (int i = 0; i < n; i++)
        {
            var p = (double[])start.Clone();
            p[i] += step[i];
            pts[i + 1] = p;
            vals[i + 1] = f(p);
            evals++;
        }
        while (evals < maxEval)
        {
            var order = Enumerable.Range(0, n + 1).OrderBy(i => vals[i]).ToArray();
            pts = order.Select(i => pts[i]).ToArray();
            vals = order.Select(i => vals[i]).ToArray();
            double spread = Math.Abs(vals[n] - vals[0]);
            double size = 0;
            for (int i = 1; i <= n; i++)
                for (int k = 0; k < n; k++) size = Math.Max(size, Math.Abs(pts[i][k] - pts[0][k]));
            if (spread <= tol * (Math.Abs(vals[0]) + tol) && size <= 1e-10) break;

            var centroid = new double[n];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++) centroid[k] += pts[i][k] / n;
            double[] Along(double t) => centroid.Select((c, k) => c + t * (pts[n][k] - c)).ToArray();

            var xr = Along(-1);
            double fr = f(xr); evals++;
            if (fr < vals[0])
            {
                var xe = Along(-2);
                double fe = f(xe); evals++;
                if (fe < fr) { pts[n] = xe; vals[n] = fe; }
                else { pts[n] = xr; vals[n] = fr; }
            }
            else if (fr < vals[n - 1])
            {
                pts[n] = xr; vals[n] = fr;
            }
            else
            {
                bool outside = fr < vals[n];
                var xc = Along(outside ? -0.5 : 0.5);
                double fc = f(xc); evals++;
                if (fc < (outside ? fr : vals[n]))
                {
                    pts[n] = xc; vals[n] = fc;
                }
                else
                {
                    for (int i = 1; i <= n; i++)
                    {
                        for (int k = 0; k < n; k++) pts[i][k] = pts[0][k] + 0.5 * (pts[i][k] - pts[0][k]);
                        vals[i] = f(pts[i]); evals++;
                    }
                }
            }
        }
        int b = Array.IndexOf(vals, vals.Min());
        return (pts[b], vals[b], evals);
    }
}
