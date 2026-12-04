using System.Text;
using PointPatterns.Interaction;

namespace PointPatterns.Models;

/// <summary>Textos de resultados de los modelos de Gibbs y de Cox (fase 5).</summary>
public static partial class ModelReport
{
    public static string ClusterName(ClusterKind k) => k switch
    {
        ClusterKind.Thomas => "Cox de cúmulos de Thomas",
        ClusterKind.MaternCluster => "Cox de cúmulos de Matérn",
        _ => "Cox log-gaussiano (LGCP)",
    };

    public static string GibbsName(GibbsKind k, bool multitype) => (k switch
    {
        GibbsKind.Strauss => "Gibbs de Strauss",
        GibbsKind.HardCore => "Gibbs de núcleo duro",
        GibbsKind.StraussHardCore => "Gibbs de Strauss con núcleo duro",
        _ => "Gibbs de saturación de Geyer",
    }) + (multitype ? " multitipo" : "");

    /// <summary>Informe del ajuste de un modelo de Gibbs.</summary>
    public static string DescribeGibbs(GibbsModel model, string unit, GibbsProfile? profile = null, IEnumerable<string>? extraWarnings = null)
    {
        var s = model.Summary;
        var inter = model.Interaction;
        var sb = new StringBuilder();
        sb.AppendLine($"MODELO: {GibbsName(inter.Kind, inter.IsMultitype).ToUpper(Es)}");
        sb.AppendLine($"  Tendencia (como ppm de spatstat): {s.Formula}; interacción: {s.Interaction} {unit}");
        foreach (var d in s.CovariateDescriptions) sb.AppendLine($"  Covariable {d}");
        if (s.Types != null && s.TypeCounts != null)
            sb.AppendLine("  Tipos: " + string.Join(", ", s.Types.Select((t, k) => $"{t} ({s.TypeCounts[k]})")) + $"; nivel de referencia: «{s.Types[0]}»");
        sb.AppendLine($"  Máxima pseudoverosimilitud con cuadratura de Berman-Turner ({s.QuadratureCount} puntos), {s.Iterations} iteraciones" +
                      (s.Converged ? "" : ", SIN CONVERGER"));
        int covDropped = ModelReport.CovariateDropped(s);
        if (covDropped > 0)
            sb.AppendLine($"  Puntos: {covDropped} de {s.DataCount} no tienen valor de alguna covariable y quedan fuera (vea las advertencias). " +
                          $"Corrección de borde: de los {s.DataCount - covDropped} restantes cuentan los {s.DataUsed} a más de {N(s.BorderDistance)} {unit} " +
                          "del borde (sus vecinos se buscan en todo el patrón).");
        else
            sb.AppendLine($"  Corrección de borde: solo cuentan los {s.DataUsed} de {s.DataCount} puntos a más de {N(s.BorderDistance)} {unit} del borde " +
                          "(sus vecinos se buscan en todo el patrón).");
        sb.AppendLine();

        if (profile != null)
        {
            sb.AppendLine($"PERFIL DE r (log-pseudoverosimilitud con el mismo borde, {N(profile.BorderDistance)} {unit}, para todos los r)");
            int best = Array.IndexOf(profile.R, profile.BestR);
            for (int k = 0; k < profile.R.Length; k++)
                sb.AppendLine($"  r = {N(profile.R[k]),-10} log PL = {N(profile.LogPseudoLikelihood[k], "F2"),12}{(k == best ? "   ← máximo" : "")}");
            if (best == 0 || best == profile.R.Length - 1)
                sb.AppendLine("  ! El máximo está en un extremo de la grilla: amplíe el rango de r.");
            sb.AppendLine();
        }

        sb.AppendLine("COEFICIENTES (escala log; e^θ = γ para la interacción)");
        sb.AppendLine($"  {"término",-26} {"estimado",11} {"EE",10} {"z",8} {"p",9}     {"e^est",10} {"IC 95 % de e^est",22}");
        foreach (var c in s.Coefficients)
        {
            string ci = double.IsFinite(c.StdError) ? $"{N(Math.Exp(c.Lower))} – {N(Math.Exp(c.Upper))}" : "—";
            sb.AppendLine($"  {Trim(c.Name, 26),-26} {N(c.Estimate, "G5"),11} {N(c.StdError, "G3"),10} {N(c.Z, "0.00"),8} {P(c.PValue),9} {Stars(c.PValue),-3} {N(c.Ratio, "G4"),10} {ci,22}");
        }
        sb.AppendLine("  Errores estándar de Coeurjolly y Rubak (2013), que tienen en cuenta la dependencia entre puntos cercanos.");
        ModelReport.AppendTrendFrame(sb, s, unit);
        sb.AppendLine();
        sb.AppendLine($"  log PL = {N(s.LogLikelihood, "F2")}   parámetros = {s.Parameters}   AIC (penalización de Takeuchi {N(s.AicPenalty ?? s.Parameters, "F2")}) = {N(s.Aic, "F2")}");
        sb.AppendLine();

        sb.AppendLine("INTERPRETACIÓN");
        foreach (var line in InterpretGibbs(model, unit)) AppendWrapped(sb, line, "  • ", "    ");
        sb.AppendLine();

        var warnings = GibbsWarnings(model).Concat(extraWarnings ?? Array.Empty<string>()).ToList();
        sb.AppendLine("ADVERTENCIAS");
        foreach (var w in warnings) AppendWrapped(sb, w, "  ! ", "    ");
        return sb.ToString();
    }

    private static IEnumerable<string> InterpretGibbs(GibbsModel model, string unit)
    {
        var s = model.Summary;
        var inter = model.Interaction;
        int pt = model.Design.P;
        if (model.IsStationary && !model.IsMultitype)
            yield return $"β = {N(Math.Exp(s.Coefficients[0].Estimate), "G4")} puntos por {unit}²: es la intensidad que tendría el proceso sin interacción. " +
                         "La intensidad real es menor si hay inhibición (simule el modelo para conocerla).";
        if (inter.Kind == GibbsKind.HardCore)
            yield return $"Núcleo duro: ningún par de puntos está a menos de {N(inter.MaxHardCore)} {unit}; fuera de esa distancia los puntos son independientes.";
        for (int c = 0; c < inter.Dim; c++)
        {
            var coef = s.Coefficients[pt + c];
            double g = Math.Exp(coef.Estimate);
            string pair = inter.IsMultitype ? $" entre {PairLabel(coef.Name, inter)}" : "";
            if (inter.Kind == GibbsKind.Geyer)
            {
                yield return g > 1
                    ? $"γ = {N(g)} > 1: agregación{pair}; cada vecino a ≤ {N(inter.RadiusFor(0, 0))} {unit} (hasta {N(inter.Saturation)} por punto) multiplica la densidad por {N(g)} (p = {P(coef.PValue)})."
                    : $"γ = {N(g)} < 1: inhibición{pair}; cada vecino a ≤ {N(inter.RadiusFor(0, 0))} {unit} (hasta {N(inter.Saturation)} por punto) multiplica la densidad por {N(g)} (p = {P(coef.PValue)}).";
                continue;
            }
            if (g == 0)
            {
                yield return $"γ̂ = 0{pair}: ningún par de puntos de datos está a esa distancia, así que la interacción actúa como un núcleo duro de radio r.";
                continue;
            }
            string strength = g < 0.1 ? "inhibición fuerte (casi un núcleo duro)" : g < 0.7 ? "inhibición moderada" : g <= 1 ? "inhibición débil" : "más pares cercanos que al azar";
            yield return $"γ = {N(g)}{pair}: cada par a distancia ≤ r multiplica la densidad por {N(g)}: {strength} " +
                         $"(IC 95 %: {N(Math.Exp(coef.Lower))} – {N(Math.Exp(coef.Upper))}; p = {P(coef.PValue)} frente a γ = 1, sin interacción).";
            if (g > 1 && inter.Kind == GibbsKind.Strauss)
                yield return "Con γ > 1 el modelo de Strauss no está bien definido (no existe un proceso así): para agregación use Geyer o un modelo de Cox.";
        }
    }

    private static string PairLabel(string column, ResolvedInteraction inter)
    {
        for (int a = 0; a < inter.TypeCount; a++)
            for (int b = a; b < inter.TypeCount; b++)
                if (inter.Names[inter.ColumnFor(a, b)] == column) return a == b ? $"«{inter.TypeNames![a]}» y «{inter.TypeNames[a]}»" : $"«{inter.TypeNames![a]}» y «{inter.TypeNames[b]}»";
        return column;
    }

    private static IEnumerable<string> GibbsWarnings(GibbsModel model)
    {
        var s = model.Summary;
        if (!s.Converged)
            yield return "La pseudoverosimilitud no convergió en 100 iteraciones: los coeficientes pueden no ser el máximo. Simplifique el modelo.";
        foreach (var w in ModelReport.CoverageWarnings(s)) yield return w;
        if (s.DataUsed < 0.5 * (s.DataCount - ModelReport.CovariateDropped(s)))
            yield return "La corrección de borde descarta más de la mitad de los puntos: el radio es grande para la ventana y las estimaciones son imprecisas.";
        yield return "La pseudoverosimilitud no es una verosimilitud: el AIC usa la penalización de Takeuchi y solo es comparable entre modelos " +
                     "ajustados a los mismos datos con la misma corrección de borde. La razón de verosimilitudes no se aplica.";
    }

    /// <summary>Informe del ajuste de un modelo de Cox.</summary>
    public static string DescribeCluster(ClusterModel model, string unit, IEnumerable<string>? extraWarnings = null)
    {
        var s = model.Summary;
        var sb = new StringBuilder();
        sb.AppendLine($"MODELO: {model.Name.ToUpper(Es)}");
        sb.AppendLine($"  Tendencia (intensidad de primer orden): {s.Formula}" + (model.Trend != null ? " (modelo de Poisson ajustado antes)" : $", λ = {N(s.Lambda, "G5")} puntos por {unit}²"));
        string stat = s.Statistic == ContrastStatistic.K ? (model.Trend == null ? "K" : "K inhomogénea") : (model.Trend == null ? "g" : "g inhomogénea");
        sb.AppendLine($"  Contraste mínimo sobre {stat} (q = 1/4, p = 2) para r entre {N(s.RMin)} y {N(s.RMax)} {unit}; contraste = {N(s.Contrast, "G5")}");
        sb.AppendLine();
        if (s.TrendSummary is { } t)
        {
            // Como kppm: primero se ajusta la tendencia por Poisson y luego los parámetros de agregación con ella fija.
            sb.AppendLine("TENDENCIA (log λ(u); e^β = factor sobre la intensidad; como «Fitted trend coefficients» de kppm)");
            foreach (var d in t.CovariateDescriptions) sb.AppendLine($"  Covariable {d}");
            if (t.DataUsed < t.DataCount)
                sb.AppendLine($"  Puntos con covariables: {t.DataUsed} de {t.DataCount} (los demás quedan fuera del ajuste; vea las advertencias)");
            var coefs = t.OriginalCoefficients ?? t.Coefficients;
            sb.AppendLine($"  {"término",-26} {"β",14} {"e^β",12}");
            foreach (var c in coefs)
                sb.AppendLine($"  {Trim(c.Name, 26),-26} {N(c.Estimate, "G6"),14} {N(Math.Exp(c.Estimate), "G4"),12}");
            if (t.TrendFrame != null && t.OriginalCoefficients != null)
                sb.AppendLine("  (x, y en coordenadas X, Y originales, como kppm de spatstat.)");
            sb.AppendLine();
        }
        sb.AppendLine("PARÁMETROS");
        string avg = model.Trend != null ? " (promedio en la ventana)" : "";
        switch (s.Kind)
        {
            case ClusterKind.Thomas:
                sb.AppendLine($"  κ (intensidad de padres)       = {N(s.Kappa!.Value, "G5")} por {unit}²  (un cúmulo cada {N(1 / s.Kappa.Value)} {unit}²)");
                sb.AppendLine($"  σ (desvío de los hijos)        = {N(s.Scale, "G5")} {unit}  (radio típico del cúmulo ≈ 2σ = {N(2 * s.Scale)} {unit})");
                sb.AppendLine($"  μ (hijos por padre, media)     = {N(s.Mu, "G5")}{avg}");
                break;
            case ClusterKind.MaternCluster:
                sb.AppendLine($"  κ (intensidad de padres)       = {N(s.Kappa!.Value, "G5")} por {unit}²  (un cúmulo cada {N(1 / s.Kappa.Value)} {unit}²)");
                sb.AppendLine($"  R (radio del cúmulo)           = {N(s.Scale, "G5")} {unit}");
                sb.AppendLine($"  μ (hijos por padre, media)     = {N(s.Mu, "G5")}{avg}");
                break;
            default:
                sb.AppendLine($"  σ² (varianza de log Λ)         = {N(s.Sigma2!.Value, "G5")}");
                sb.AppendLine($"  α (escala de correlación)      = {N(s.Scale, "G5")} {unit}  (la correlación cae a 5 % a 3α = {N(3 * s.Scale)} {unit})");
                sb.AppendLine($"  μ (media de log Λ)             = {N(s.Mu, "G5")}{avg}");
                break;
        }
        sb.AppendLine($"  φ = g(0) − 1 (fuerza de agregación) = {N(s.Phi, "G4")}" + (s.Psib is double ps ? $";  probabilidad de que el vecino sea hermano = {N(ps, "0.00")}" : ""));
        sb.AppendLine();
        sb.AppendLine("INTERPRETACIÓN");
        var lines = new List<string>();
        if (s.Kind != ClusterKind.Lgcp)
            lines.Add($"Los puntos forman cúmulos de unos {N(s.Mu, "G3")} puntos de media, de tamaño {(s.Kind == ClusterKind.Thomas ? $"≈ {N(2 * s.Scale)}" : N(s.Scale))} {unit}, " +
                      $"con centros al azar (uno cada {N(1 / s.Kappa!.Value)} {unit}²)" + (model.Trend != null ? ", sobre la variación de la intensidad que explica la tendencia." : "."));
        else
            lines.Add($"La intensidad fluctúa al azar alrededor de la tendencia: zonas de {N(s.Scale)} a {N(3 * s.Scale)} {unit} con más o menos puntos; " +
                      $"la varianza σ² = {N(s.Sigma2!.Value)} indica cuánto (el número de puntos cerca de un punto es e^σ² = {N(Math.Exp(s.Sigma2.Value))} veces el esperado sin agregación).");
        lines.Add(s.Phi > 1 ? "Agregación fuerte: la mayoría de los vecinos cercanos de un punto son de su mismo cúmulo."
                 : s.Phi > 0.2 ? "Agregación moderada." : "Agregación débil: el modelo está cerca de un Poisson.");
        foreach (var l in lines) AppendWrapped(sb, l, "  • ", "    ");
        sb.AppendLine();
        sb.AppendLine("ADVERTENCIAS");
        var warn = new List<string>
        {
            "El contraste mínimo no da errores estándar ni AIC; para comparar modelos de Cox use el valor del contraste (con la misma función y rango de r) " +
            "y la envolvente de L del modelo ajustado.",
            "Agregación por cúmulos e intensidad que varía en el espacio producen curvas parecidas: si hay covariables que expliquen la variación, " +
            "inclúyalas como tendencia y vuelva a ajustar.",
        };
        if (s.Kappa is double k && k * s.WindowArea < 5)
            warn.Add($"Se estiman menos de 5 cúmulos en la ventana (κ·|W| = {N(k * s.WindowArea, "G3")}): los parámetros son muy inciertos.");
        if (s.TrendSummary is { } ts)
            warn.AddRange(ModelReport.CoverageWarnings(ts));
        if (s.TrendSummary != null)
            warn.Add("Los coeficientes de la tendencia son los del Poisson ajustado antes. No se informan sus errores estándar ni valores p: " +
                     "con agregación, los del Poisson son demasiado pequeños. Para decidir si una covariable importa, compare los modelos con " +
                     "la envolvente de L de cada uno.");
        if (s.Scale > s.RMax / 2)
            warn.Add("La escala del cúmulo es grande respecto del rango de r ajustado: aumente r máximo o revise si el modelo es adecuado.");
        foreach (var w in warn.Concat(extraWarnings ?? Array.Empty<string>())) AppendWrapped(sb, w, "  ! ", "    ");
        return sb.ToString();
    }

    /// <summary>Lectura de la envolvente de L bajo un modelo de Gibbs o de Cox ajustado.</summary>
    public static string ProcessEnvelope(EnvelopeResult e, GlobalTestResult? dclf, GlobalTestResult? mad, string unit, bool inhomogeneous, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        var o = e.Options;
        sb.AppendLine($"ENVOLVENTE DEL MODELO AJUSTADO: L{(inhomogeneous ? " INHOMOGÉNEA" : "")} (corrección isotrópica)");
        sb.AppendLine($"  {o.Simulations} simulaciones del modelo (semilla {o.Seed}); envolvente {(o.Type == EnvelopeType.Global ? "global" : "puntual")} " +
                      "alrededor de la media de las simulaciones.");
        var exc = InteractionReport.Excursions(e, FunctionKind.L);
        if (exc.Count == 0) sb.AppendLine("  La función observada queda dentro de la envolvente en todo el rango.");
        foreach (var x in exc)
            sb.AppendLine($"  {(x.Above ? "Por encima" : "Por debajo")} entre {N(x.From)} y {N(x.To)} {unit}: {(x.Clustering ? "más agregación" : "más regularidad")} que la del modelo");
        if (dclf != null || mad != null)
            sb.AppendLine("  Tests globales: " + string.Join(";  ", new[] { dclf, mad }.Where(t => t != null).Select(t => $"{t!.Name} p = {P(t.PValue)}")));
        bool reject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha || (o.Type == EnvelopeType.Global && exc.Count > 0);
        sb.Append("  → ");
        sb.AppendLine(!reject && exc.Count == 0 ? "El modelo reproduce la estructura de segundo orden de los datos: es una descripción adecuada."
                    : !reject ? "Hay tramos fuera de la envolvente puntual, pero los tests globales no rechazan el modelo: indicio débil de falta de ajuste."
                    : "El modelo no reproduce la estructura de los datos a esas distancias: pruebe otro radio, otra interacción o otro tipo de modelo.");
        sb.AppendLine("  (Los parámetros se estimaron con estos mismos datos, así que el test es algo conservador.)");
        return sb.ToString();
    }
}
