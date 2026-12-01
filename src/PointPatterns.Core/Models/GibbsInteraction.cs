using System.Text.Json.Serialization;
using PointPatterns.Geometry;
using PointPatterns.Spatial;

namespace PointPatterns.Models;

/// <summary>Interacciones de los modelos de Gibbs por pares.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GibbsKind
{
    /// <summary>Strauss: cada par a distancia ≤ r multiplica la densidad por γ (0 ≤ γ ≤ 1: inhibición).</summary>
    Strauss,
    /// <summary>Núcleo duro: ningún par a distancia ≤ h.</summary>
    HardCore,
    /// <summary>Strauss con núcleo duro: ningún par a ≤ h y cada par entre h y r multiplica por γ (γ puede ser &gt; 1).</summary>
    StraussHardCore,
    /// <summary>Saturación de Geyer: como Strauss, pero cada punto cuenta a lo sumo s vecinos; admite agregación (γ &gt; 1).</summary>
    Geyer,
}

/// <summary>
/// Especificación de la interacción de un modelo de Gibbs (Baddeley, Rubak y Turner 2015, cap. 13). En un patrón
/// multitipo, la misma interacción se aplica a cada par de tipos con su propio γ (Strauss y núcleo duro
/// multitipo de spatstat, MultiStrauss, MultiHard y MultiStraussHard).
/// </summary>
public sealed record GibbsInteractionSpec
{
    public GibbsKind Kind { get; init; } = GibbsKind.Strauss;
    /// <summary>Radio de interacción r (Strauss, Strauss con núcleo duro y Geyer).</summary>
    public double R { get; init; }
    /// <summary>Distancia del núcleo duro h; null = estimada como spatstat (distancia mínima · n/(n + 1)).</summary>
    public double? HardCore { get; init; }
    /// <summary>Saturación s de Geyer.</summary>
    public double Saturation { get; init; } = 1;
    /// <summary>Radios r por par de tipos (multitipo); null = <see cref="R"/> para todos.</summary>
    public double[][]? Radii { get; init; }
    /// <summary>Núcleos duros por par de tipos (multitipo); null = <see cref="HardCore"/> (o estimados por par).</summary>
    public double[][]? HardCores { get; init; }

    public bool HasRadius => Kind != GibbsKind.HardCore;
    public bool HasHardCore => Kind is GibbsKind.HardCore or GibbsKind.StraussHardCore;

    public static GibbsInteractionSpec Strauss(double r) => new() { Kind = GibbsKind.Strauss, R = r };
    public static GibbsInteractionSpec Hard(double? h = null) => new() { Kind = GibbsKind.HardCore, HardCore = h };
    public static GibbsInteractionSpec StraussHard(double r, double? h = null) => new() { Kind = GibbsKind.StraussHardCore, R = r, HardCore = h };
    public static GibbsInteractionSpec GeyerSat(double r, double s) => new() { Kind = GibbsKind.Geyer, R = r, Saturation = s };

    /// <summary>La misma interacción con otro radio r (perfil).</summary>
    public GibbsInteractionSpec WithR(double r) => this with { R = r, Radii = null };
}

/// <summary>
/// Interacción resuelta para un patrón concreto (radios, núcleos duros y tipos fijados): calcula el
/// estadístico de cambio t(u, x), es decir, cuánto cambia el estadístico suficiente al agregar u a x. La
/// intensidad condicional de Papangelou es λ(u | x) = exp(βᵀz(u) + θᵀt(u, x)), o 0 si u viola el núcleo duro.
/// </summary>
public sealed class ResolvedInteraction
{
    private readonly double[,] _r;
    private readonly double[,] _h;
    private readonly int[,] _col;

    internal ResolvedInteraction(GibbsKind kind, int types, string[]? typeNames, double[,] r, double[,] h, double saturation)
    {
        Kind = kind;
        TypeCount = types;
        TypeNames = typeNames;
        _r = r;
        _h = h;
        Saturation = saturation;
        _col = new int[types, types];
        var names = new List<string>();
        if (kind == GibbsKind.HardCore) Dim = 0;
        else if (types == 1)
        {
            Dim = 1;
            names.Add("Interaction");
        }
        else
        {
            int c = 0;
            for (int a = 0; a < types; a++)
                for (int b = a; b < types; b++)
                {
                    _col[a, b] = _col[b, a] = c++;
                    names.Add($"mark{MakeName(typeNames![a])}x{MakeName(typeNames[b])}");
                }
            Dim = c;
        }
        Names = names.ToArray();
        double reach = 0, hard = 0;
        for (int a = 0; a < types; a++)
            for (int b = 0; b < types; b++)
            {
                reach = Math.Max(reach, kind == GibbsKind.HardCore ? h[a, b] : r[a, b]);
                hard = Math.Max(hard, h[a, b]);
            }
        InteractionRange = kind == GibbsKind.HardCore ? hard : reach;
        // Geyer: quitar un vecino de un vecino (a distancia ≤ 2r) también cambia el estadístico.
        Reach = kind == GibbsKind.Geyer ? 2 * reach : InteractionRange;
        MaxHardCore = hard;
    }

    /// <summary>Nombre de R válido (make.names): para que las columnas se llamen como en spatstat.</summary>
    private static string MakeName(string s)
    {
        var chars = s.Select(ch => char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' ? ch : '.').ToArray();
        var name = new string(chars);
        if (name.Length == 0 || char.IsDigit(name[0]) || (name[0] == '.' && name.Length > 1 && char.IsDigit(name[1]))) name = "X" + name;
        return name;
    }

    public GibbsKind Kind { get; }
    public int TypeCount { get; }
    public string[]? TypeNames { get; }
    public double Saturation { get; }
    /// <summary>Columnas del estadístico (una por par de tipos sin orden; ninguna en el núcleo duro puro).</summary>
    public int Dim { get; }
    public string[] Names { get; }
    /// <summary>Mayor distancia a la que interactúan dos puntos (r, o h en el núcleo duro).</summary>
    public double InteractionRange { get; }
    /// <summary>Alcance: distancia más allá de la cual quitar o agregar un punto no cambia λ(u | x) (2r en Geyer).</summary>
    public double Reach { get; }
    public double MaxHardCore { get; }
    public bool IsMultitype => TypeCount > 1;
    public double RadiusFor(int a, int b) => _r[a, b];
    public double HardCoreFor(int a, int b) => _h[a, b];
    public int ColumnFor(int a, int b) => _col[a, b];

    /// <summary>Resuelve la especificación para un patrón (estima el núcleo duro si no se dio).</summary>
    public static ResolvedInteraction Resolve(GibbsInteractionSpec spec, IReadOnlyList<Point2D> points, int[]? marks, string[]? types)
    {
        int k = marks == null ? 1 : types!.Length;
        var r = new double[k, k];
        var h = new double[k, k];
        if (spec.HasRadius)
        {
            for (int a = 0; a < k; a++)
                for (int b = 0; b < k; b++)
                {
                    double v = spec.Radii?[a][b] ?? spec.R;
                    if (!(v > 0)) throw new ArgumentException("El radio de interacción r debe ser positivo.");
                    r[a, b] = v;
                }
            for (int a = 0; a < k; a++)
                for (int b = 0; b < a; b++)
                    if (r[a, b] != r[b, a]) throw new ArgumentException("La matriz de radios debe ser simétrica.");
        }
        if (spec.HasHardCore)
        {
            double[,]? est = null;
            for (int a = 0; a < k; a++)
                for (int b = 0; b < k; b++)
                {
                    double? v = spec.HardCores?[a][b] ?? spec.HardCore;
                    if (v == null)
                    {
                        est ??= EstimateHardCore(points, marks, k);
                        v = est[a, b];
                    }
                    if (!(v >= 0)) throw new ArgumentException("La distancia de núcleo duro h no puede ser negativa.");
                    h[a, b] = v.Value;
                }
            if (spec.Kind == GibbsKind.StraussHardCore)
                for (int a = 0; a < k; a++)
                    for (int b = 0; b < k; b++)
                        if (h[a, b] >= r[a, b])
                            throw new ArgumentException($"El núcleo duro h = {h[a, b]:G4} debe ser menor que el radio r = {r[a, b]:G4}.");
        }
        if (spec.Kind == GibbsKind.Geyer && !(spec.Saturation > 0)) throw new ArgumentException("La saturación de Geyer debe ser positiva.");
        if (spec.Kind == GibbsKind.Geyer && k > 1) throw new ArgumentException("El modelo de Geyer multitipo no está disponible: use Strauss multitipo o un patrón sin marcas.");
        return new ResolvedInteraction(spec.Kind, k, types, r, h, spec.Saturation);
    }

    /// <summary>
    /// Núcleo duro estimado como spatstat: la menor distancia entre puntos (de cada par de tipos) por m/(m + 1),
    /// con m el número de puntos (el menor de los dos tipos), que corrige el sesgo del mínimo.
    /// </summary>
    public static double[,] EstimateHardCore(IReadOnlyList<Point2D> points, int[]? marks, int types)
    {
        var min = new double[types, types];
        var counts = new int[types];
        for (int a = 0; a < types; a++)
            for (int b = 0; b < types; b++) min[a, b] = double.PositiveInfinity;
        for (int i = 0; i < points.Count; i++) counts[marks?[i] ?? 0]++;
        var tree = new KdTree(points);
        if (marks == null)
        {
            for (int i = 0; i < points.Count; i++)
            {
                var (_, d) = tree.NearestNeighbour(i);
                if (d < min[0, 0]) min[0, 0] = d;
            }
        }
        else
        {
            // Distancia mínima entre cada par de tipos (fuerza bruta acotada por el árbol: basta el vecino más
            // cercano de cada tipo, que se busca agrandando el radio).
            for (int a = 0; a < types; a++)
                for (int b = a; b < types; b++)
                {
                    double best = double.PositiveInfinity;
                    for (int i = 0; i < points.Count; i++)
                    {
                        if (marks[i] != a) continue;
                        for (int j = 0; j < points.Count; j++)
                        {
                            if (j == i || marks[j] != b) continue;
                            double d = points[i].DistanceTo(points[j]);
                            if (d < best) best = d;
                        }
                    }
                    min[a, b] = min[b, a] = best;
                }
        }
        var h = new double[types, types];
        for (int a = 0; a < types; a++)
            for (int b = 0; b < types; b++)
            {
                double m = Math.Min(counts[a], counts[b]);
                double v = min[a, b];
                if (double.IsPositiveInfinity(v)) v = 0;
                if (v == 0 && points.Count > 1)
                    throw new InvalidOperationException("Hay puntos duplicados: un modelo con núcleo duro no los admite. Quite los duplicados o use Strauss.");
                h[a, b] = v * m / (m + 1);
            }
        return h;
    }

    /// <summary>
    /// Estadístico de cambio t(u, x) del punto u de tipo <paramref name="type"/> frente a la configuración
    /// <paramref name="x"/> sin los índices excluidos. Devuelve falso si u viola el núcleo duro (λ = 0).
    /// </summary>
    public bool Evaluate(Point2D u, int type, CellIndex x, int exclude1, int exclude2, double[] t)
    {
        Array.Clear(t, 0, Dim);
        bool ok = true;
        switch (Kind)
        {
            case GibbsKind.HardCore:
            {
                x.Within(u, MaxHardCore, exclude1, exclude2, (j, d2) =>
                {
                    double h = _h[type, x.Mark(j)];
                    if (d2 <= h * h) ok = false;
                });
                return ok;
            }
            case GibbsKind.Strauss:
            case GibbsKind.StraussHardCore:
            {
                bool hard = Kind == GibbsKind.StraussHardCore;
                x.Within(u, InteractionRange, exclude1, exclude2, (j, d2) =>
                {
                    int m = x.Mark(j);
                    double r = _r[type, m];
                    if (d2 > r * r) return;
                    if (hard)
                    {
                        double h = _h[type, m];
                        if (d2 <= h * h) ok = false;
                    }
                    t[_col[type, m]] += 1;
                });
                return ok;
            }
            case GibbsKind.Geyer:
            {
                double r = _r[0, 0], s = Saturation;
                int nu = 0;
                double sum = 0;
                x.Within(u, r, exclude1, exclude2, (j, _) =>
                {
                    nu++;
                    // Vecinos de x_j en la configuración (sin x_j ni los excluidos); al agregar u suma uno.
                    int tj = x.CountWithin(x[j], r, j, exclude1, exclude2);
                    sum += Math.Min(s, tj + 1) - Math.Min(s, tj);
                });
                t[0] = Math.Min(s, nu) + sum;
                return true;
            }
        }
        return ok;
    }

    /// <summary>Descripción para el informe, por ejemplo «Strauss, r = 0,1».</summary>
    public string Describe(Func<double, string> n)
    {
        string types = TypeCount > 1 ? " multitipo" : "";
        string R() => UniformOrMatrix(_r, n);
        string H() => UniformOrMatrix(_h, n);
        return Kind switch
        {
            GibbsKind.Strauss => $"Strauss{types}, r = {R()}",
            GibbsKind.HardCore => $"núcleo duro{types}, h = {H()}",
            GibbsKind.StraussHardCore => $"Strauss con núcleo duro{types}, r = {R()}, h = {H()}",
            GibbsKind.Geyer => $"saturación de Geyer, r = {R()}, s = {n(Saturation)}",
            _ => Kind.ToString(),
        };
    }

    private string UniformOrMatrix(double[,] m, Func<double, string> n)
    {
        int k = TypeCount;
        bool same = true;
        for (int a = 0; a < k; a++)
            for (int b = 0; b < k; b++)
                if (m[a, b] != m[0, 0]) same = false;
        if (same) return n(m[0, 0]);
        var parts = new List<string>();
        for (int a = 0; a < k; a++)
            for (int b = a; b < k; b++)
                parts.Add($"{TypeNames![a]}–{TypeNames[b]}: {n(m[a, b])}");
        return string.Join("; ", parts);
    }
}
