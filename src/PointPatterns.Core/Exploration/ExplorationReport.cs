using System.Globalization;
using System.Text;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Textos de resultados en español, para el panel del add-in o un informe.</summary>
public static class ExplorationReport
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    private static string N(double v, string fmt = "G6") => v.ToString(fmt, Es);

    public static string PValue(double p) => p < 1e-4 ? "< 0,0001" : N(p, "0.0000");

    public static string AlternativeText(Alternative a) => a switch
    {
        Alternative.Clustered => "agregación",
        Alternative.Regular => "regularidad",
        _ => "bilateral",
    };

    public static string Summary(PointPattern x, int discarded, int duplicates, string unit)
    {
        var w = x.Window;
        var sb = new StringBuilder();
        sb.AppendLine("DATOS");
        sb.AppendLine($"  Puntos en la ventana: {x.Count}");
        if (discarded > 0) sb.AppendLine($"  Puntos fuera de la ventana (descartados): {discarded}");
        sb.AppendLine($"  Puntos duplicados: {duplicates}" + (duplicates > 0 ? "  (dan distancia 0 al vecino más cercano)" : ""));
        sb.AppendLine($"  Ventana: {(w.IsRectangle ? "rectángulo" : $"polígono de {w.Rings.Count} anillo(s)")}");
        sb.AppendLine($"  Área: {N(w.Area)} {unit}²   Perímetro: {N(w.Perimeter)} {unit}");
        return sb.ToString();
    }

    public static string Intensity(IntensityResult r, string unit)
    {
        var (lo, hi) = r.ConfidenceInterval95;
        var sb = new StringBuilder();
        sb.AppendLine("INTENSIDAD");
        sb.AppendLine($"  λ = n / |W| = {N(r.Intensity)} puntos por {unit}²");
        sb.AppendLine($"  Error estándar: {N(r.StandardError)}   IC 95 %: [{N(lo)}; {N(hi)}]");
        return sb.ToString();
    }

    public static string NearestNeighbour(double[] d, ClarkEvansResult ce, ClarkEvansResult? donnelly, string unit)
    {
        var sorted = d.OrderBy(v => v).ToArray();
        double Q(double p) => sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(p * (sorted.Length - 1)))];
        var sb = new StringBuilder();
        sb.AppendLine("VECINO MÁS CERCANO");
        sb.AppendLine($"  Distancia media: {N(ce.MeanObserved)} {unit}   (esperada bajo CSR: {N(ce.MeanExpected)})");
        sb.AppendLine($"  Mínima {N(sorted[0])}   mediana {N(Q(0.5))}   máxima {N(sorted[^1])}");
        sb.AppendLine();
        sb.AppendLine("ÍNDICE DE CLARK-EVANS (test Z asintótico)");
        AppendCe(sb, "Sin corrección de borde", ce);
        if (donnelly is not null) AppendCe(sb, "Corrección de Donnelly", donnelly);
        var main = donnelly ?? ce;
        sb.AppendLine($"  → {main.Interpretation()}");
        if (donnelly is null)
            sb.AppendLine("  Nota: sin corrección de borde el índice tiende a sobrestimar la regularidad cerca del borde.");
        return sb.ToString();
    }

    private static void AppendCe(StringBuilder sb, string title, ClarkEvansResult r) =>
        sb.AppendLine($"  {title}: R = {N(r.R, "0.0000")}   Z = {N(r.Z, "0.000")}   p ({AlternativeText(r.Alternative)}) = {PValue(r.PValue)}");

    public static string Quadrats(QuadratTestResult r)
    {
        var sb = new StringBuilder();
        string grid = r.Shape == QuadratShape.Square
            ? $"{r.Columns} × {r.Rows}"
            : $"{ShapeName(r.Shape)}, {r.Columns} columnas y {r.Rows} filas";
        sb.AppendLine($"TEST DE CUADRANTES ({grid}, {r.Quadrats.Count} cuadrantes dentro de la ventana)");
        int merged = r.Quadrats.Sum(q => q.MergedCells);
        if (merged > 0)
            sb.AppendLine($"  {merged} celdas del borde con menos de la mitad de su área dentro de la ventana se fusionaron con su vecina.");
        sb.AppendLine($"  χ² de Pearson = {N(r.ChiSquared, "0.000")}   gl = {r.DegreesOfFreedom}   p ({AlternativeText(r.Alternative)}) = {PValue(r.PValue)}");
        sb.AppendLine($"  Varianza/media = {N(r.VarianceMeanRatio, "0.000")}   Índice de Morisita = {N(r.MorisitaIndex, "0.000")}");
        sb.AppendLine($"  → {r.Interpretation()}");
        if (r.HasSmallExpectedCounts)
            sb.AppendLine("  Aviso: hay conteos esperados menores que 5; la aproximación χ² puede ser imprecisa. Use menos cuadrantes.");
        sb.AppendLine();
        sb.AppendLine("  Fila Col  Observado  Esperado  Residuo");
        foreach (var q in r.Quadrats.OrderByDescending(q => q.Row).ThenBy(q => q.Column))
            sb.AppendLine($"  {q.Row + 1,4} {q.Column + 1,3} {q.Observed,10} {N(q.Expected, "0.00"),9} {N(q.PearsonResidual, "0.00"),8}");
        return sb.ToString();
    }

    /// <summary>Guía genérica para leer el test de cuadrantes; no depende de los valores calculados.</summary>
    public static string QuadratGuide()
    {
        var sb = new StringBuilder();
        sb.AppendLine("CÓMO INTERPRETAR");
        sb.AppendLine("  χ² de Pearson: p < 0,05 indica que el patrón no es CSR (aleatoriedad espacial completa).");
        sb.AppendLine("    χ² > gl apunta a agregación; χ² mucho menor que gl, a regularidad (gl = n.º de cuadrantes − 1).");
        sb.AppendLine("  Varianza/media (VMR): ≈ 1 aleatorio, > 1 agregado, < 1 regular.");
        sb.AppendLine("    Su prueba de significancia es el índice de dispersión (n − 1)·VMR ~ χ²,");
        sb.AppendLine("    equivalente al χ² de Pearson cuando los cuadrantes son iguales.");
        sb.AppendLine("  Índice de Morisita (Iδ): ≈ 1 aleatorio, > 1 agregado, < 1 regular.");
        sb.AppendLine("    Es poco sensible al número de puntos (N), pero sensible al tamaño de cuadrante.");
        sb.AppendLine("  Nota: los tres resultados dependen del tamaño de cuadrante elegido; conviene comparar con otras grillas.");
        return sb.ToString();
    }

    public static string ShapeName(QuadratShape s) => s switch
    {
        QuadratShape.Hexagon => "hexágonos",
        QuadratShape.Triangle => "triángulos",
        _ => "cuadrados",
    };

    public static string QuadratGrid(QuadratGridSuggestion g, int n)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"GRILLA SUGERIDA ({ShapeName(g.Shape)}): {g.Columns} columnas × {g.Rows} filas ({g.QuadratsInWindow} cuadrantes dentro de la ventana, n = {n})");
        if (g.Shape != QuadratShape.Square)
            sb.AppendLine("  Con hexágonos y triángulos el número de columnas fija el tamaño de celda; las filas salen solas.");
        if (g.Rule == QuadratSizeRule.ChiSquaredValidity)
            sb.AppendLine("  Criterio: la grilla más fina con χ² fiable (Cochran: ningún esperado < 1 y como mucho 20 % < 5).");
        else
            sb.AppendLine("  Criterio: área de cuadrante ≈ 2|W|/n, unos 2 puntos esperados por cuadrante (Greig-Smith; Bailey y Gatrell, 1995).");
        sb.AppendLine($"  Esperados por cuadrante: media {N(g.MeanExpected, "0.00")}, mínimo {N(g.MinExpected, "0.00")}; {N(100 * g.ShareBelowFive, "0")} % menores que 5.");
        if (!g.MeetsChiSquaredRule)
            sb.AppendLine(g.Rule == QuadratSizeRule.ChiSquaredValidity
                ? "  Aviso: hay muy pocos puntos para que la aproximación χ² sea fiable con cualquier grilla."
                : "  Aviso: con esta grilla la aproximación χ² puede ser imprecisa; Morisita y varianza/media siguen siendo útiles.");
        sb.AppendLine("  Las columnas y filas se copiaron arriba. Pulse «Calcular y agregar capa al mapa» para correr el test.");
        return sb.ToString();
    }

    public static string Kernel(KernelOptions o, DensityGrid g, string unit, string? bandwidthNote, string? populationField = null)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var v in g.Values)
        {
            if (double.IsNaN(v)) continue;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        var sb = new StringBuilder();
        sb.AppendLine("DENSIDAD KERNEL");
        string kernel = KernelProfile.IsBounded(o.Kernel)
            ? $"{KernelProfile.Name(o.Kernel)} (radio de soporte {N(KernelProfile.Scale(o.Kernel, o.Sigma))} {unit})"
            : o.Kernel == KernelType.Exponential
                ? $"{KernelProfile.Name(o.Kernel)} (escala b = {N(KernelProfile.Scale(o.Kernel, o.Sigma))} {unit})"
                : KernelProfile.Name(o.Kernel);
        sb.AppendLine($"  Kernel {kernel}, σ = {N(o.Sigma)} {unit}" + (bandwidthNote is null ? "" : $" ({bandwidthNote})"));
        string edge = o.Edge switch
        {
            EdgeCorrection.Uniform => "uniforme",
            EdgeCorrection.Diggle => "de Diggle",
            _ => "ninguna",
        };
        sb.AppendLine($"  Corrección de borde: {edge}");
        sb.AppendLine($"  Grilla: {g.Columns} × {g.Rows} celdas de {N(g.CellWidth)} {unit}");
        if (populationField is null)
            sb.AppendLine($"  λ(u) entre {N(min)} y {N(max)} puntos por {unit}²   (integral ≈ {N(g.Integral(), "0.0")} puntos)");
        else
            sb.AppendLine($"  Cada punto pesa según el campo «{populationField}». Densidad entre {N(min)} y {N(max)} por {unit}²   (integral ≈ {N(g.Integral(), "0.0")}, la población total)");
        return sb.ToString();
    }
}
