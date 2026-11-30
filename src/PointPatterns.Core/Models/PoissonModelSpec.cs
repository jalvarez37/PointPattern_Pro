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

/// <summary>Una columna de la matriz de diseño.</summary>
internal sealed record DesignColumn(string Name, string Group, Func<Point2D, int, double[], double> Value);

/// <summary>
/// Construye las columnas del diseño a partir de la especificación: cada columna toma la ubicación, el tipo y
/// los valores de las covariables (en el orden de <see cref="CovariateOrder"/>).
/// </summary>
internal sealed class Design
{
    public Design(PoissonModelSpec spec, IReadOnlyDictionary<string, Covariate> covariates, IReadOnlyList<string>? types)
    {
        Spec = spec;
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
            main.Add(new DesignColumn("x", tg, (u, _, _) => u.X));
            main.Add(new DesignColumn("y", tg, (u, _, _) => u.Y));
        }
        if (spec.Trend == SpatialTrend.Quadratic)
        {
            main.Add(new DesignColumn("I(x^2)", tg, (u, _, _) => u.X * u.X));
            main.Add(new DesignColumn("I(x * y)", tg, (u, _, _) => u.X * u.Y));
            main.Add(new DesignColumn("I(y^2)", tg, (u, _, _) => u.Y * u.Y));
        }

        var cols = new List<DesignColumn> { new("(Intercept)", "(Intercept)", (_, _, _) => 1.0) };
        if (spec.Multitype)
        {
            if (types == null || types.Count < 2) throw new ArgumentException("El modelo multitipo necesita un patrón con al menos dos tipos.");
            Types = types.ToArray();
            for (int k = 1; k < types.Count; k++)
            {
                int kk = k;
                cols.Add(new DesignColumn("marks" + types[k], PoissonModelSpec.MarksGroup, (_, m, _) => m == kk ? 1.0 : 0.0));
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
                        (u, m, z) => m == kk ? f(u, m, z) : 0.0));
                }
        }
        Columns = cols.ToArray();
    }

    public PoissonModelSpec Spec { get; }
    public string[] CovariateOrder { get; }
    public Covariate[] Covariates { get; }
    public string[]? Types { get; }
    public DesignColumn[] Columns { get; }
    public int P => Columns.Length;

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
