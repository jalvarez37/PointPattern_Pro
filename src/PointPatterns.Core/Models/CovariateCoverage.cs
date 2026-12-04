using System.Globalization;
using PointPatterns.Geometry;

namespace PointPatterns.Models;

/// <summary>Puntos en que una covariable no tiene valor, separados por causa.</summary>
/// <param name="Name">Nombre de la covariable.</param>
/// <param name="OutsideRaster">Puntos fuera de la extensión del ráster.</param>
/// <param name="NoData">Puntos dentro del ráster pero en un píxel sin datos (NoData).</param>
/// <param name="Undefined">Puntos sin valor de una covariable que no es un ráster.</param>
public sealed record CovariateGap(string Name, int OutsideRaster, int NoData, int Undefined)
{
    /// <summary>Puntos sin valor de esta covariable.</summary>
    public int Missing => OutsideRaster + NoData + Undefined;
}

/// <summary>
/// Cuántos puntos del patrón no tienen valor de cada covariable (fuera del ráster o en celdas NoData). El ajuste de
/// los modelos los descarta, como ppm de spatstat; este resumen es para avisarlo con números.
/// </summary>
public sealed record CovariateCoverage
{
    /// <summary>Puntos revisados.</summary>
    public required int PointCount { get; init; }
    /// <summary>Puntos a los que les falta el valor de al menos una covariable.</summary>
    public required int MissingAny { get; init; }
    /// <summary>Una entrada por covariable con algún punto sin valor (las completas no aparecen).</summary>
    public required IReadOnlyList<CovariateGap> Gaps { get; init; }

    public bool IsComplete => MissingAny == 0;

    /// <summary>Revisa el valor de cada covariable en cada punto (con la misma regla que el ajuste: píxel más cercano).</summary>
    public static CovariateCoverage Check(IReadOnlyList<Point2D> points, IEnumerable<Covariate> covariates)
    {
        var missingAny = new bool[points.Count];
        var gaps = new List<CovariateGap>();
        foreach (var cov in covariates)
        {
            int outside = 0, noData = 0, undefined = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var u = points[i];
                if (cov is RasterCovariate rc)
                {
                    int k = rc.PixelIndex(u);
                    if (k < 0) outside++;
                    else if (double.IsNaN(rc.Values[k])) noData++;
                    else continue;
                }
                else if (double.IsNaN(cov.ValueAt(u))) undefined++;
                else continue;
                missingAny[i] = true;
            }
            if (outside + noData + undefined > 0) gaps.Add(new CovariateGap(cov.Name, outside, noData, undefined));
        }
        return new CovariateCoverage { PointCount = points.Count, MissingAny = missingAny.Count(m => m), Gaps = gaps };
    }

    /// <summary>Detalle por covariable, por ejemplo «elev» en 12 (8 fuera del ráster, 4 en celdas NoData).</summary>
    public string Detail()
    {
        static string Part(CovariateGap g)
        {
            var causes = new List<string>();
            if (g.OutsideRaster > 0) causes.Add($"{g.OutsideRaster} fuera de la extensión del ráster");
            if (g.NoData > 0) causes.Add($"{g.NoData} en celdas NoData");
            if (g.Undefined > 0) causes.Add($"{g.Undefined} sin valor");
            return $"«{g.Name}» en {g.Missing} ({string.Join(", ", causes)})";
        }
        return string.Join("; ", Gaps.Select(Part));
    }

    /// <summary>Aviso para el informe de un modelo: cuántos puntos quedaron fuera del ajuste y por qué.</summary>
    public string FitWarning() =>
        $"{MissingAny} de {PointCount} puntos ({Pct(MissingAny, PointCount)}) quedaron FUERA DEL AJUSTE porque alguna covariable no tiene valor en ellos: " +
        $"{Detail()}. El modelo describe solo los puntos restantes. Para usarlos todos, recorte la ventana al área cubierta por los rásteres " +
        "o complete los rásteres (por ejemplo, rellenando los NoData con Estadísticas focales o Nibble).";

    internal static string Pct(int part, int total) =>
        total > 0 ? (100.0 * part / total).ToString(part * 1000 < total ? "0.##" : "0.#", CultureInfo.GetCultureInfo("es-CO")) + " %" : "—";
}
