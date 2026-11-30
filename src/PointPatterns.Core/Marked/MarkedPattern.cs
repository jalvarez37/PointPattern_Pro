using System.Globalization;
using PointPatterns.Geometry;

namespace PointPatterns.Marked;

/// <summary>
/// Patrón puntual con marcas categóricas (especies, tipos): cada punto tiene un tipo de una lista finita.
/// Los tipos se guardan como índices en <see cref="Types"/>, ordenados (numéricamente si todos son números).
/// </summary>
public sealed class MarkedPattern
{
    private readonly PointPattern?[] _subsets;

    public MarkedPattern(PointPattern pattern, IReadOnlyList<int> marks, IReadOnlyList<string> types)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(types);
        if (marks.Count != pattern.Count) throw new ArgumentException("Hace falta una marca por punto.");
        if (types.Count < 1) throw new ArgumentException("Hace falta al menos un tipo.");
        var counts = new int[types.Count];
        foreach (int m in marks)
        {
            if (m < 0 || m >= types.Count) throw new ArgumentException("Marca fuera de la lista de tipos.");
            counts[m]++;
        }
        Pattern = pattern;
        Marks = marks.ToArray();
        Types = types.ToArray();
        Counts = counts;
        _subsets = new PointPattern?[types.Count];
    }

    /// <summary>Crea el patrón a partir de una etiqueta por punto (los tipos son las etiquetas distintas).</summary>
    public static MarkedPattern Create(PointPattern pattern, IReadOnlyList<string> labels)
    {
        var types = SortTypes(labels.Distinct());
        var index = types.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i, StringComparer.Ordinal);
        return new MarkedPattern(pattern, labels.Select(l => index[l]).ToArray(), types);
    }

    /// <summary>Ordena los tipos: numéricamente si todos son números, si no alfabéticamente.</summary>
    public static string[] SortTypes(IEnumerable<string> labels)
    {
        var list = labels.ToList();
        bool numeric = list.All(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        return numeric
            ? list.OrderBy(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ThenBy(s => s, StringComparer.Ordinal).ToArray()
            : list.OrderBy(s => s, StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase)).ThenBy(s => s, StringComparer.Ordinal).ToArray();
    }

    public PointPattern Pattern { get; }
    public Window Window => Pattern.Window;
    public IReadOnlyList<Point2D> Points => Pattern.Points;
    public int Count => Pattern.Count;

    /// <summary>Índice del tipo de cada punto.</summary>
    public int[] Marks { get; }

    /// <summary>Nombres de los tipos.</summary>
    public string[] Types { get; }

    /// <summary>Número de puntos de cada tipo.</summary>
    public int[] Counts { get; }

    public int TypeCount => Types.Length;

    /// <summary>Intensidad λ_k = n_k / |W| del tipo k.</summary>
    public double Intensity(int type) => Counts[type] / Window.Area;

    /// <summary>Índice de un tipo por su nombre.</summary>
    public int TypeIndex(string type)
    {
        int i = Array.IndexOf(Types, type);
        if (i < 0) throw new ArgumentException($"No hay puntos del tipo «{type}».");
        return i;
    }

    /// <summary>Puntos de un tipo (subpatrón en la misma ventana).</summary>
    public PointPattern Subset(int type)
    {
        lock (_subsets)
        {
            return _subsets[type] ??= new PointPattern(
                Points.Where((_, i) => Marks[i] == type).ToList(), Window);
        }
    }

    /// <summary>Índices de los puntos de un tipo, en el orden del patrón.</summary>
    public int[] IndicesOf(int type) => Enumerable.Range(0, Count).Where(i => Marks[i] == type).ToArray();

    /// <summary>El mismo patrón con otras marcas (mismas ubicaciones y tipos).</summary>
    public MarkedPattern WithMarks(int[] marks) => new(Pattern, marks, Types);

    /// <summary>Etiquetado aleatorio: permuta las marcas entre las ubicaciones (rlabel de spatstat con permute = TRUE).</summary>
    public MarkedPattern Relabel(Random rng)
    {
        var m = (int[])Marks.Clone();
        for (int i = m.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (m[i], m[j]) = (m[j], m[i]);
        }
        return WithMarks(m);
    }
}
