using System.Globalization;
using System.Text;
using PointPatterns.Models;
using PointPatterns.Statistics;

namespace PointPatterns.Exploration;

/// <summary>Textos de las herramientas del taller (teselas, ρ(z), ANN(k), test Monte Carlo, efecto de covariable).</summary>
public static class WorkshopReport
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    private static string N(double v, string fmt = "G4") => double.IsNaN(v) ? "—" : v.ToString(fmt, Es);

    private static string P(double p) => ExplorationReport.PValue(p);

    public static string Tessellation(TessellationTestResult r, string unit, string covariate)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CUADRANTES POR TESELAS DE UNA COVARIABLE ({r.Source}: {covariate})");
        sb.AppendLine($"  {r.Tiles.Count} teselas, {r.Count} puntos contados" + (r.PointsOutside > 0
            ? r.Source == "clases de un ráster"
                ? $" ({r.PointsOutside} no se cuentan: caen fuera del ráster, en celdas NoData o fuera de los cortes)"
                : $" ({r.PointsOutside} fuera de las teselas o en teselas sin área)"
            : ""));
        sb.AppendLine();
        int w = Math.Max(12, r.Tiles.Max(t => t.Label.Length));
        sb.AppendLine($"  {"Tesela".PadRight(w)}  Puntos   Área ({unit}²)   Intensidad (por {unit}²)   Esperado   Residuo");
        foreach (var t in r.Tiles)
            sb.AppendLine($"  {t.Label.PadRight(w)}  {t.Count,6}   {N(t.Area, "G6"),13}   {N(t.Intensity, "G4"),22}   {N(t.Expected, "0.0"),8}   {N(t.PearsonResidual, "0.00"),7}");
        sb.AppendLine($"  {"Total".PadRight(w)}  {r.Count,6}   {N(r.TotalArea, "G6"),13}   {N(r.MeanIntensity, "G4"),22}");
        sb.AppendLine();
        sb.AppendLine($"  Test χ² de CSR: χ² = {N(r.ChiSquared, "0.00")}   gl = {r.DegreesOfFreedom}   p ({ExplorationReport.AlternativeText(r.Alternative)}) = {P(r.PValue)}");
        sb.AppendLine($"  → {r.Interpretation()}.");
        var nonEmpty = r.Tiles.Where(t => t.Area > 0).ToList();
        var top = nonEmpty.OrderByDescending(t => t.Intensity).First();
        var low = nonEmpty.OrderBy(t => t.Intensity).First();
        if (top.Intensity > 0)
        {
            sb.Append($"  En lenguaje simple: la tesela «{top.Label}» tiene {N(top.Intensity)} puntos por {unit}², ");
            sb.AppendLine(low.Intensity > 0
                ? $"{N(top.Intensity / low.Intensity, "0.0")} veces la de «{low.Label}» ({N(low.Intensity)})."
                : $"mientras que «{low.Label}» no tiene ningún punto.");
        }
        if (IsMonotone(r.Tiles.Select(t => t.Intensity).ToList(), out bool increasing) && r.Tiles.Count >= 3)
            sb.AppendLine($"  La intensidad {(increasing ? "sube" : "baja")} en cada clase: indica que la covariable se relaciona con la densidad de puntos (para la forma de esa relación, use ρ(z) en la pestaña Covariable).");
        if (r.HasSmallExpectedCounts)
            sb.AppendLine("  Aviso: hay teselas con menos de 5 puntos esperados; la aproximación χ² puede ser imprecisa (junte clases).");
        sb.AppendLine("  Nota: el test supone CSR; un rechazo dice que la intensidad no es constante, no por qué.");
        return sb.ToString();
    }

    private static bool IsMonotone(List<double> v, out bool increasing)
    {
        increasing = v.Count > 1 && v[^1] > v[0];
        for (int i = 1; i < v.Count; i++)
            if (increasing ? v[i] < v[i - 1] : v[i] > v[i - 1]) return false;
        return v.Count > 1;
    }

    public static string Rhohat(RhohatResult r, string unit, string covariate)
    {
        string method = r.Method switch
        {
            RhohatMethod.Reweight => "reponderación (reweight)",
            RhohatMethod.Transform => "transformación por G(z) (transform)",
            _ => "cociente de densidades (ratio)",
        };
        var sb = new StringBuilder();
        sb.AppendLine($"INTENSIDAD EN FUNCIÓN DE UNA COVARIABLE ρ(z)  (z = {covariate})");
        sb.AppendLine($"  Método: {method}; kernel gaussiano, ancho de banda {N(r.Bandwidth)}{(r.Method == RhohatMethod.Transform ? " (en la escala de G(z))" : "")} " +
                      $"y {N(r.ReferenceBandwidth)} para la distribución de z en la ventana ({r.ReferenceCells} píxeles).");
        sb.AppendLine($"  Banda de confianza puntual al {N(100 * r.Confidence, "0")} %. Intensidad media n/|W| = {N(r.Average)} puntos por {unit}².");
        sb.AppendLine();
        sb.AppendLine($"        z      ρ̂(z) (por {unit}²)      IC inferior      IC superior");
        foreach (double z in Ticks(r.Z[0], r.Z[^1]))
            sb.AppendLine($"  {N(z, "G4"),8}   {N(r.At(z), "G4"),18}   {N(r.LowerAt(z), "G4"),14}   {N(r.UpperAt(z), "G4"),14}");
        int imax = Array.IndexOf(r.Rho, r.Rho.Max());
        sb.AppendLine();
        sb.AppendLine($"  ρ̂ máxima: {N(r.Rho[imax])} en z = {N(r.Z[imax])}.");
        if (r.Coverage is { IsComplete: false } cov)
        {
            sb.AppendLine();
            sb.AppendLine($"  ! {cov.MissingAny} de {cov.PointCount} puntos no tienen valor propio del ráster: {cov.Detail()}. Como rhohat de spatstat,");
            sb.AppendLine("    se les asignó el valor del píxel válido más cercano. Si son muchos, recorte la ventana al área del ráster o complételo.");
        }

        // La decisión la toman los tests: la banda es puntual y, recorrida en cientos de valores de z, casi siempre sale
        // de la media en algún tramo aunque z no tenga efecto (sobre todo en los extremos, con pocos píxeles).
        var t = r.Test;
        double alpha = 1 - r.Confidence;
        sb.AppendLine();
        sb.AppendLine("  ¿La intensidad depende de z? (hipótesis nula: CSR, los puntos no «prefieren» ningún valor de z)");
        sb.AppendLine($"    z media en los puntos = {N(t.MeanAtPoints)}; en la ventana = {N(t.MeanInWindow)}.");
        sb.AppendLine($"    Kolmogorov-Smirnov espacial (cdf.test): D = {N(t.KsStatistic, "0.0000")}, p = {P(t.KsPValue)}" +
                      (t.KsExact ? " (exacto)." : t.Ties ? " (asintótico; hay valores de z repetidos, p aproximado)." : " (asintótico)."));
        sb.AppendLine($"    Z₁ de Berman (berman.test): Z₁ = {N(t.BermanZ1, "0.00")}, p = {P(t.BermanPValue)}" +
                      (t.BermanZ1 > 0 ? " (los puntos tienden a valores altos de z)." : " (los puntos tienden a valores bajos de z)."));
        bool ks = t.KsPValue <= alpha, berman = t.BermanPValue <= alpha;
        sb.AppendLine(ks
            ? $"  → Hay evidencia de que la densidad de puntos depende de z (KS, p ≤ {N(alpha, "0.###")}): la covariable es candidata para un " +
              "modelo de Poisson inhomogéneo (pestaña Modelos)." +
              (!berman ? " Z₁ no rechaza: la relación puede no ser monótona; pruebe también una forma cuadrática." : "")
            : berman
            ? $"  → Indicio débil: Z₁ sugiere una tendencia monótona (p ≤ {N(alpha, "0.###")}), pero KS no la confirma. Si la incluye en un " +
              "modelo, compruebe su aporte con el test de razón de verosimilitud."
            : $"  → No hay evidencia de que la densidad dependa de z (p > {N(alpha, "0.###")}): no es candidata, salvo que haya razones " +
              "de fondo para incluirla.");
        sb.AppendLine("    Los tests suponen puntos independientes: si el patrón está agregado (K o L sobre la envolvente), los p salen " +
                      "demasiado chicos. Confirme en la pestaña Modelos (test de razón de verosimilitud, AIC y envolventes del modelo).");

        // Descripción de la curva, solo en el rango central de z (2,5 %–97,5 % de la ventana).
        var core = Enumerable.Range(0, r.Z.Length).Where(i => r.Z[i] >= r.CoreLow && r.Z[i] <= r.CoreHigh).ToList();
        var above = core.Where(i => r.Lower[i] > r.Average).ToList();
        var below = core.Where(i => r.Upper[i] < r.Average).ToList();
        if (ks)
        {
            if (above.Count > 0)
                sb.AppendLine($"  Más puntos que el promedio (la banda queda sobre la media) para z entre {N(r.Z[above.First()])} y {N(r.Z[above.Last()])}.");
            if (below.Count > 0)
                sb.AppendLine($"  Menos puntos que el promedio para z entre {N(r.Z[below.First()])} y {N(r.Z[below.Last()])}.");
        }
        else if (above.Count > 0 || below.Count > 0)
            sb.AppendLine("  La banda puntual sale de la media en algún tramo, pero sin respaldo de los tests eso es lo esperable por azar " +
                          "al mirar muchos valores de z a la vez.");
        sb.AppendLine($"  Cuidado fuera de z ∈ [{N(r.CoreLow)}; {N(r.CoreHigh)}] (el 95 % central de la ventana): allí hay pocos píxeles " +
                      "y la estimación es inestable (banda ancha).");
        return sb.ToString();
    }

    /// <summary>Valores redondos entre a y b para la tabla del informe.</summary>
    private static IEnumerable<double> Ticks(double a, double b)
    {
        double span = b - a, raw = span / 8;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double step = new[] { 1.0, 2.0, 5.0, 10.0 }.Select(m => m * mag).First(s => s >= raw);
        for (double v = Math.Ceiling(a / step) * step; v <= b + 1e-9 * span; v += step)
            yield return Math.Abs(v) < 1e-12 * span ? 0 : v;
    }

    public static string AnnCurve(AnnCurve c, string unit, int[]? highlight = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"DISTANCIA MEDIA AL VECINO DE ORDEN k, ANN(k), k = 1…{c.K.Length}");
        sb.AppendLine($"  Esperada bajo CSR (Poisson de la misma intensidad, sin efecto de borde): Γ(k + ½)/(Γ(k)·√(πλ)).");
        sb.AppendLine($"       k      ANN(k) ({unit})      CSR ({unit})     ANN/CSR");
        var show = (highlight ?? new[] { 1, 2, 3, 5, 10, 20, 50, 100, 200, 500 }).Where(k => k <= c.K.Length).Distinct().ToList();
        if (!show.Contains(c.K.Length)) show.Add(c.K.Length);
        foreach (int k in show)
            sb.AppendLine($"  {k,6}   {N(c.Observed[k - 1], "G5"),16}   {N(c.ExpectedCsr[k - 1], "G5"),13}   {N(c.Ratio(k), "0.000"),9}");
        double r1 = c.Ratio(1);
        sb.AppendLine(r1 < 1
            ? $"  → Los vecinos están más cerca que bajo CSR (ANN(1) = {N(100 * r1, "0")} % de lo esperado): indicio de agregación a escala corta."
            : $"  → Los vecinos están más lejos que bajo CSR (ANN(1) = {N(100 * r1, "0")} % de lo esperado): indicio de regularidad a escala corta.");
        sb.AppendLine("  Para k grandes los vecinos quedan cerca del borde y la curva CSR teórica deja de ser comparable; use el test");
        sb.AppendLine("  Monte Carlo (con la misma ventana) para decidir.");
        return sb.ToString();
    }

    public static string MonteCarlo(MonteCarloTestResult r, string unit)
    {
        bool ce = r.Statistic == NearestNeighbourStatistic.ClarkEvansR;
        string stat = ce ? "índice de Clark-Evans R (sin corrección de borde)" : r.Order == 1 ? "ANN, distancia media al vecino más cercano" : $"ANN de orden {r.Order}";
        string u = ce ? "" : " " + unit;
        var sb = new StringBuilder();
        sb.AppendLine($"TEST MONTE CARLO: {stat}");
        sb.AppendLine($"  Hipótesis nula: {r.NullModel}. {r.Simulations} simulaciones, semilla {r.Seed}.");
        sb.AppendLine($"  Observado: {N(r.Observed, "G6")}{u}.  Simulados: media {N(r.SimulatedMean, "G6")}{u}, percentiles 2,5 % y 97,5 %: " +
                      $"{N(r.Quantile(0.025), "G5")} y {N(r.Quantile(0.975), "G5")}{u}.");
        sb.AppendLine($"  Simulaciones con valor mayor que el observado: {r.Greater} de {r.Simulations}.");
        sb.AppendLine($"  p bilateral (taller de Gimond: min(N₊ + 1, n + 1 − N₊)/(n + 1)) = {N(r.PTwoSided, "0.0000")}");
        sb.AppendLine($"  p unilateral «observado menor» (agregación) = {N(r.PLess, "0.0000")};  «observado mayor» (regularidad) = {N(r.PGreater, "0.0000")}");
        double pmin = 1.0 / (r.Simulations + 1);
        sb.Append("  → ");
        if (r.PLess <= 0.05 && r.Observed < r.SimulatedMean)
            sb.AppendLine($"Los puntos están más cerca entre sí de lo que produciría la hipótesis nula: agregación que H0 no explica (p = {N(r.PLess, "0.000")}).");
        else if (r.PGreater <= 0.05 && r.Observed > r.SimulatedMean)
            sb.AppendLine($"Los puntos están más separados de lo que produciría la hipótesis nula: regularidad o inhibición (p = {N(r.PGreater, "0.000")}).");
        else
            sb.AppendLine("El valor observado es compatible con la hipótesis nula: el proceso simulado es uno de los que pudieron generar el patrón.");
        if (r.PTwoSided <= pmin + 1e-12)
            sb.AppendLine($"  (El p es el mínimo posible con {r.Simulations} simulaciones: {N(pmin, "0.0000")}.)");
        sb.AppendLine("  El test no identifica el proceso verdadero: solo dice si el patrón es compatible con el que se simuló.");
        return sb.ToString();
    }

    public static string Effect(EffectResult e, string unit, RhohatResult? rho)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"EFECTO DE LA COVARIABLE «{e.Covariate}» EN EL MODELO (λ̂(z) con banda ± 2 EE, como effectfun)");
        if (e.FixedValues.Count > 0)
            sb.AppendLine("  Demás covariables fijas en: " + string.Join(", ", e.FixedValues.Select(kv => $"{kv.Key} = {N(kv.Value)}")) + " (su media en la ventana).");
        if (e.Type != null) sb.AppendLine($"  Tipo: {e.Type}");
        int n = e.Z.Length;
        foreach (int i in new[] { 0, n / 4, n / 2, 3 * n / 4, n - 1 })
            sb.AppendLine($"  z = {N(e.Z[i]),10}: λ̂ = {N(e.Lambda[i]),10} por {unit}²   [{N(e.Lower[i])}; {N(e.Upper[i])}]");
        if (rho != null)
            sb.AppendLine("  En el gráfico se superpone ρ̂(z) de la pestaña Covariable: si la curva del modelo se aparta de ρ̂, la forma elegida " +
                          "(lineal, cuadrática, logaritmo) no describe bien la relación.");
        return sb.ToString();
    }

    /// <summary>Envolvente de G o F (u otra función homogénea) bajo el modelo ajustado o una hipótesis nula simulada.</summary>
    public static string FunctionEnvelope(Interaction.FunctionKind kind, Interaction.EnvelopeResult e, Interaction.GlobalTestResult? dclf,
                                          Interaction.GlobalTestResult? mad, string unit, string nullModel, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        var o = e.Options;
        string sym = Interaction.InteractionReport.Symbol(kind);
        sb.AppendLine($"ENVOLVENTE DE {sym}(r) BAJO {nullModel.ToUpper(Es)}");
        sb.AppendLine($"  {o.Simulations} simulaciones (semilla {o.Seed}); envolvente {(o.Type == Interaction.EnvelopeType.Global ? "global" : "puntual")} " +
                      "alrededor de la media de las simulaciones (no hay una teórica exacta).");
        var exc = Interaction.InteractionReport.Excursions(e, kind);
        if (exc.Count == 0) sb.AppendLine("  La función observada queda dentro de la envolvente en todo el rango.");
        foreach (var x in exc)
            sb.AppendLine($"  {(x.Above ? "Por encima" : "Por debajo")} entre {N(x.From)} y {N(x.To)} {unit}: {(x.Clustering ? "más agregación" : "más regularidad")} que la de la hipótesis nula");
        if (dclf != null || mad != null)
            sb.AppendLine("  Tests globales: " + string.Join(";  ", new[] { dclf, mad }.Where(t => t != null).Select(t => $"{t!.Name} p = {P(t.PValue)}")));
        bool reject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha || (o.Type == Interaction.EnvelopeType.Global && exc.Count > 0);
        sb.Append("  → ");
        sb.AppendLine(!reject && exc.Count == 0 ? "Los datos son compatibles con la hipótesis nula en esta función."
                    : !reject ? "Hay tramos fuera de la envolvente puntual, pero los tests globales no rechazan: indicio débil."
                    : "Los datos se apartan de la hipótesis nula a esas distancias.");
        return sb.ToString();
    }
}
