using System.Text.Json.Serialization;
using PointPatterns.Geometry;

namespace PointPatterns.Models;

/// <summary>Forma en que una covariable entra en el predictor lineal log λ.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TermForm
{
    /// <summary>β·Z: la intensidad se multiplica por e^β por cada unidad de Z.</summary>
    Linear,
    /// <summary>β₁·Z + β₂·Z²: permite un óptimo (máximo o mínimo) de la intensidad en un valor de Z.</summary>
    Quadratic,
    /// <summary>β·log Z: la intensidad es proporcional a Z^β (Z debe ser positiva).</summary>
    Log,
}

/// <summary>Tendencia espacial en las coordenadas.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpatialTrend
{
    None,
    /// <summary>log λ = … + β_x·x + β_y·y.</summary>
    Linear,
    /// <summary>Polinomio de grado 2: x, y, x², x·y, y² (polynom(x, y, 2) de spatstat).</summary>
    Quadratic,
}

/// <summary>Un término de covariable del modelo.</summary>
public sealed record CovariateTerm(string Covariate, TermForm Form = TermForm.Linear);

/// <summary>
/// Especificación de un modelo de Poisson log-lineal: log λ(u) = β₀ + Σ βₖ·Zₖ(u) (+ tendencia en x, y).
/// En el modelo multitipo el tipo entra como factor (un nivel de intensidad por tipo) y, si se pide, cada
/// tipo tiene su propia respuesta a las covariables (interacción tipo × covariable).
/// </summary>
public sealed record PoissonModelSpec
{
    public IReadOnlyList<CovariateTerm> Terms { get; init; } = Array.Empty<CovariateTerm>();
    public SpatialTrend Trend { get; init; } = SpatialTrend.None;
    /// <summary>El tipo (marca) entra como factor.</summary>
    public bool Multitype { get; init; }
    /// <summary>Cada tipo con su propia pendiente para cada covariable y la tendencia (marks * Z en spatstat).</summary>
    public bool TypeInteraction { get; init; }

    public bool IsHomogeneous => Terms.Count == 0 && Trend == SpatialTrend.None;

    /// <summary>Fórmula al estilo de spatstat, para el informe y el historial.</summary>
    public string Formula
    {
        get
        {
            var parts = new List<string>();
            foreach (var t in Terms)
                parts.Add(t.Form switch
                {
                    TermForm.Quadratic => $"{t.Covariate} + I({t.Covariate}^2)",
                    TermForm.Log => $"log({t.Covariate})",
                    _ => t.Covariate,
                });
            if (Trend == SpatialTrend.Linear) parts.Add("x + y");
            if (Trend == SpatialTrend.Quadratic) parts.Add("polynom(x, y, 2)");
            string cov = string.Join(" + ", parts);
            if (Multitype)
            {
                if (parts.Count == 0) return "~ marks";
                return TypeInteraction && parts.Count > 0 ? $"~ marks * ({cov})" : $"~ marks + {cov}";
            }
            return parts.Count == 0 ? "~ 1" : "~ " + cov;
        }
    }

    /// <summary>El mismo modelo sin un grupo de términos (para comparar por razón de verosimilitudes).</summary>
    internal PoissonModelSpec Without(string group)
    {
        if (group == TrendGroup) return this with { Trend = SpatialTrend.None };
        if (group == MarksGroup) return this with { Multitype = false, TypeInteraction = false };
        if (group == InteractionGroup) return this with { TypeInteraction = false };
        return this with { Terms = Terms.Where(t => t.Covariate != group).ToArray() };
    }

    internal const string TrendGroup = "(tendencia x, y)";
    internal const string MarksGroup = "(tipo)";
    internal const string InteractionGroup = "(tipo × covariables)";

    /// <summary>Grupos de términos que se pueden quitar uno a uno, respetando la jerarquía.</summary>
    internal IEnumerable<string> DroppableGroups()
    {
        bool interaction = Multitype && TypeInteraction && (Terms.Count > 0 || Trend != SpatialTrend.None);
        if (interaction)
        {
            // Con interacción, primero se prueba la interacción; los efectos principales quedan.
            yield return InteractionGroup;
            yield break;
        }
        foreach (var t in Terms) yield return t.Covariate;
        if (Trend != SpatialTrend.None) yield return TrendGroup;
        if (Multitype) yield return MarksGroup;
    }
}

/// <summary>
/// Sistema de coordenadas en que entra la tendencia en x, y: x = (X − X0)/Scale, y = (Y − Y0)/Scale, con (X0, Y0) el
/// centro del rectángulo envolvente de la ventana y Scale la mitad de su lado mayor (x, y quedan en [−1, 1]). Con
/// coordenadas proyectadas (UTM: X ≈ 5·10⁵, Y ≈ 4,5·10⁶) las columnas X, X², X·Y, Y² son casi colineales y su
/// suma tiene una cancelación catastrófica; centradas y reescaladas el ajuste y la predicción son estables. El modelo
/// es el mismo (polynom(x, y, 2) de spatstat en otra base): cambian el intercepto y los coeficientes de x, y, no λ̂,
/// log L ni los de las covariables. <see cref="PoissonModel.OriginalCoordinateCoefficients"/> da los de spatstat.
/// </summary>
public sealed record TrendFrame(double X0, double Y0, double Scale)
{
    /// <summary>El sistema de una ventana.</summary>
    public static TrendFrame For(Window window)
    {
        var b = window.Bounds;
        double s = Math.Max(b.Width, b.Height) / 2;
        return new TrendFrame((b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2, s > 0 ? s : 1);
    }

    /// <summary>Sin cambio (coordenadas originales).</summary>
    public static TrendFrame Identity { get; } = new(0, 0, 1);

    public double X(Point2D u) => (u.X - X0) / Scale;
    public double Y(Point2D u) => (u.Y - Y0) / Scale;
}

/// <summary>Monomio de la tendencia en x, y que calcula una columna (None si no es de la tendencia).</summary>
internal enum TrendTerm { None, X, Y, XX, XY, YY }

/// <summary>Una columna de la matriz de diseño.</summary>
internal sealed record DesignColumn(string Name, string Group, Func<Point2D, int, double[], double> Value)
{
    public TrendTerm Trend { get; init; }
    /// <summary>Tipo cuya columna indicadora multiplica a esta (−1: ninguno, la columna es un efecto principal).</summary>
    public int TypeFactor { get; init; } = -1;
}

/// <summary>
/// Construye las columnas del diseño a partir de la especificación: cada columna toma la ubicación, el tipo y
/// los valores de las covariables (en el orden de <see cref="CovariateOrder"/>).
/// </summary>
internal sealed class Design
{
    public Design(PoissonModelSpec spec, IReadOnlyDictionary<string, Covariate> covariates, IReadOnlyList<string>? types, TrendFrame? frame = null)
    {
        Spec = spec;
        Frame = spec.Trend == SpatialTrend.None ? null : frame ?? TrendFrame.Identity;
        var fr = Frame ?? TrendFrame.Identity;
        var order = new List<string>();
        foreach (var t in spec.Terms)
        {
            if (!covariates.ContainsKey(t.Covariate)) throw new ArgumentException($"Falta la covariable «{t.Covariate}».");
            if (!order.Contains(t.Covariate)) order.Add(t.Covariate);
        }
        CovariateOrder = order.ToArray();
        Covariates = order.Select(n => covariates[n]).ToArray();

        var main = new List<DesignColumn>();
        foreach (var t in spec.Terms)
        {
            int k = order.IndexOf(t.Covariate);
            string n = t.Covariate;
            switch (t.Form)
            {
                case TermForm.Linear:
                    main.Add(new DesignColumn(n, n, (_, _, z) => z[k]));
                    break;
                case TermForm.Quadratic:
                    main.Add(new DesignColumn(n, n, (_, _, z) => z[k]));
                    main.Add(new DesignColumn($"I({n}^2)", n, (_, _, z) => z[k] * z[k]));
                    break;
                case TermForm.Log:
                    main.Add(new DesignColumn($"log({n})", n, (_, _, z) => z[k] > 0 ? Math.Log(z[k]) : double.NaN));
                    break;
            }
        }
        string tg = PoissonModelSpec.TrendGroup;
        if (spec.Trend != SpatialTrend.None)
        {
            main.Add(new DesignColumn("x", tg, (u, _, _) => fr.X(u)) { Trend = TrendTerm.X });
            main.Add(new DesignColumn("y", tg, (u, _, _) => fr.Y(u)) { Trend = TrendTerm.Y });
        }
        if (spec.Trend == SpatialTrend.Quadratic)
        {
            main.Add(new DesignColumn("I(x^2)", tg, (u, _, _) => fr.X(u) * fr.X(u)) { Trend = TrendTerm.XX });
            main.Add(new DesignColumn("I(x * y)", tg, (u, _, _) => fr.X(u) * fr.Y(u)) { Trend = TrendTerm.XY });
            main.Add(new DesignColumn("I(y^2)", tg, (u, _, _) => fr.Y(u) * fr.Y(u)) { Trend = TrendTerm.YY });
        }

        var cols = new List<DesignColumn> { new("(Intercept)", "(Intercept)", (_, _, _) => 1.0) };
        if (spec.Multitype)
        {
            if (types == null || types.Count < 2) throw new ArgumentException("El modelo multitipo necesita un patrón con al menos dos tipos.");
            Types = types.ToArray();
            for (int k = 1; k < types.Count; k++)
            {
                int kk = k;
                cols.Add(new DesignColumn("marks" + types[k], PoissonModelSpec.MarksGroup, (_, m, _) => m == kk ? 1.0 : 0.0) { TypeFactor = kk });
            }
        }
        cols.AddRange(main);
        if (spec.Multitype && spec.TypeInteraction)
        {
            foreach (var c in main)
                for (int k = 1; k < types!.Count; k++)
                {
                    int kk = k;
                    var f = c.Value;
                    cols.Add(new DesignColumn($"marks{types[k]}:{c.Name}", PoissonModelSpec.InteractionGroup,
                        (u, m, z) => m == kk ? f(u, m, z) : 0.0) { Trend = c.Trend, TypeFactor = kk });
                }
        }
        Columns = cols.ToArray();
    }

    public PoissonModelSpec Spec { get; }
    /// <summary>Coordenadas de la tendencia en x, y (null sin tendencia).</summary>
    public TrendFrame? Frame { get; }
    public string[] CovariateOrder { get; }
    public Covariate[] Covariates { get; }
    public string[]? Types { get; }
    public DesignColumn[] Columns { get; }
    public int P => Columns.Length;

    /// <summary>
    /// Matriz M (P × P) que pasa de las columnas en coordenadas originales a las de <see cref="Frame"/>: fila' = M·fila.
    /// Así log λ = β'ᵀ·fila' = (Mᵀβ')ᵀ·fila, y los coeficientes en coordenadas originales son β = Mᵀβ' con covarianza
    /// Mᵀ V' M. Cada monomio en x' = (X − X0)/s, y' = (Y − Y0)/s se desarrolla en los monomios de X, Y del mismo
    /// grupo (efecto principal, o interacción con un tipo) y en su «portador» (el intercepto o la indicadora del tipo).
    /// </summary>
    public double[,] ToOriginalMatrix()
    {
        int p = P;
        var m = new double[p, p];
        for (int c = 0; c < p; c++) m[c, c] = 1;
        if (Frame == null) return m;
        double x0 = Frame.X0, y0 = Frame.Y0, s = Frame.Scale, s2 = s * s;
        for (int c = 0; c < p; c++)
        {
            var col = Columns[c];
            if (col.Trend == TrendTerm.None) continue;
            int type = col.TypeFactor;
            int Find(TrendTerm t) => Array.FindIndex(Columns, k => k.Trend == t && k.TypeFactor == type);
            int carrier = type < 0 ? 0 : Array.FindIndex(Columns, k => k.Trend == TrendTerm.None && k.TypeFactor == type && k.Group == PoissonModelSpec.MarksGroup);
            int ix = Find(TrendTerm.X), iy = Find(TrendTerm.Y);
            m[c, c] = 0;
            switch (col.Trend)
            {
                case TrendTerm.X:
                    m[c, ix] = 1 / s; m[c, carrier] = -x0 / s; break;
                case TrendTerm.Y:
                    m[c, iy] = 1 / s; m[c, carrier] = -y0 / s; break;
                case TrendTerm.XX:
                    m[c, c] = 1 / s2; m[c, ix] = -2 * x0 / s2; m[c, carrier] = x0 * x0 / s2; break;
                case TrendTerm.XY:
                    m[c, c] = 1 / s2; m[c, ix] = -y0 / s2; m[c, iy] = -x0 / s2; m[c, carrier] = x0 * y0 / s2; break;
                case TrendTerm.YY:
                    m[c, c] = 1 / s2; m[c, iy] = -2 * y0 / s2; m[c, carrier] = y0 * y0 / s2; break;
            }
        }
        return m;
    }

    /// <summary>
    /// Coeficientes y covarianza en coordenadas originales a partir de los del ajuste (las columnas que siguen a las
    /// <see cref="P"/> del diseño, como las de interacción de Gibbs, no cambian). Un coeficiente −∞ fijo se deja igual.
    /// </summary>
    public (double[] Beta, double[][] Cov) ToOriginal(double[] beta, double[][] cov)
    {
        int p = P, n = beta.Length;
        var m = ToOriginalMatrix();
        double M(int a, int b) => a < p && b < p ? m[a, b] : a == b ? 1 : 0;
        var b0 = new double[n];
        for (int i = 0; i < n; i++)
        {
            if (i >= p) { b0[i] = beta[i]; continue; }
            double v = 0;
            for (int k = 0; k < p; k++) if (m[k, i] != 0) v += m[k, i] * beta[k];
            b0[i] = v;
        }
        var c0 = new double[n][];
        for (int i = 0; i < n; i++)
        {
            c0[i] = new double[n];
            for (int j = 0; j < n; j++)
            {
                double v = 0;
                for (int a = 0; a < n; a++)
                {
                    double ma = M(a, i);
                    if (ma == 0) continue;
                    for (int b = 0; b < n; b++)
                    {
                        double mb = M(b, j);
                        if (mb != 0) v += ma * cov[a][b] * mb;
                    }
                }
                c0[i][j] = v;
            }
        }
        return (b0, c0);
    }

    /// <summary>Valores de las covariables en u (NaN si alguna no está definida).</summary>
    public double[] CovariateValues(Point2D u)
    {
        var z = new double[Covariates.Length];
        for (int k = 0; k < z.Length; k++) z[k] = Covariates[k].ValueAt(u);
        return z;
    }

    /// <summary>Fila del diseño; devuelve falso si algún valor no es finito.</summary>
    public bool Row(Point2D u, int type, double[] z, double[] row)
    {
        for (int c = 0; c < Columns.Length; c++)
        {
            double v = Columns[c].Value(u, type, z);
            if (!double.IsFinite(v)) return false;
            row[c] = v;
        }
        return true;
    }
}
