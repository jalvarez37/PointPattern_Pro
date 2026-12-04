using System.Globalization;
using System.Text;
using PointPatterns.Interaction;

namespace PointPatterns.Models;

/// <summary>Un modelo ajustado en la sesión, para la tabla de comparación.</summary>
public sealed record FittedModelEntry(string Label, string DataKey, PoissonFitSummary? Summary, DateTime Fitted)
{
    /// <summary>Modelo de Cox (sin AIC: se ajusta por contraste mínimo). Summary es null en ese caso.</summary>
    public ClusterFitSummary? Cluster { get; init; }
}

/// <summary>Textos de resultados de la fase de modelos, en español.</summary>
public static partial class ModelReport
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    private static string N(double v, string fmt = "G4") =>
        double.IsNaN(v) ? "—" : double.IsPositiveInfinity(v) ? "∞" : double.IsNegativeInfinity(v) ? "−∞" : v.ToString(fmt, Es);

    private static string P(double p) => double.IsNaN(p) ? "—" : p < 1e-4 ? "< 0,0001" : N(p, "0.0000");

    private static string Stars(double p) => p < 0.001 ? "***" : p < 0.01 ? "**" : p < 0.05 ? "*" : p < 0.1 ? "." : "";

    /// <summary>Nombre del modelo en lenguaje simple.</summary>
    public static string ModelName(PoissonModelSpec s) =>
        s.Multitype
            ? (s.IsHomogeneous ? "Poisson multitipo homogéneo (una intensidad constante por tipo)" :
               s.TypeInteraction ? "Poisson multitipo inhomogéneo, cada tipo con su respuesta a las covariables" :
               "Poisson multitipo inhomogéneo (misma forma espacial, distinto nivel por tipo)")
            : s.IsHomogeneous ? "Poisson homogéneo (CSR)" : "Poisson inhomogéneo";

    /// <summary>Informe del ajuste: coeficientes, interpretación, comparación y advertencias.</summary>
    public static string Describe(PoissonModel model, string unit, IReadOnlyList<(string Term, LikelihoodRatioTest Test)>? drops = null,
                                  LikelihoodRatioTest? versusHomogeneous = null, IEnumerable<string>? extraWarnings = null)
    {
        var s = model.Summary;
        var spec = model.Spec;
        var sb = new StringBuilder();
        sb.AppendLine($"MODELO: {ModelName(spec).ToUpper(Es)}");
        sb.AppendLine($"  Fórmula (como ppm de spatstat): {s.Formula}");
        sb.AppendLine($"  log λ(u) es lineal en los términos; λ en puntos por {unit}².");
        foreach (var d in s.CovariateDescriptions) sb.AppendLine($"  Covariable {d}");
        sb.AppendLine($"  Puntos: {s.DataUsed}" + (s.DataUsed < s.DataCount ? $" de {s.DataCount} (los demás no tienen valor de alguna covariable)" : ""));
        if (s.Types != null && s.TypeCounts != null)
            sb.AppendLine("  Tipos: " + string.Join(", ", s.Types.Select((t, k) => $"{t} ({s.TypeCounts[k]})")) + $"; nivel de referencia: «{s.Types[0]}»");
        sb.AppendLine($"  Cuadratura de Berman-Turner: {s.QuadratureCount} puntos" +
                      (s.DummyGrid > 0 ? $" (datos + grilla de {s.DummyGrid} × {s.DummyGrid} ficticios{(spec.Multitype ? " por tipo" : "")})" : ""));
        sb.AppendLine($"  Máxima verosimilitud por IRLS: {s.Iterations} iteraciones{(s.Converged ? "" : ", SIN CONVERGER")}");
        sb.AppendLine();

        sb.AppendLine("COEFICIENTES (escala log; e^β = factor sobre la intensidad)");
        sb.AppendLine($"  {"término",-26} {"β",11} {"EE",10} {"z",8} {"p",9}     {"e^β",10} {"IC 95 % de e^β",22}");
        foreach (var c in s.Coefficients)
        {
            string ci = $"{N(Math.Exp(c.Lower))} – {N(Math.Exp(c.Upper))}";
            sb.AppendLine($"  {Trim(c.Name, 26),-26} {N(c.Estimate, "G5"),11} {N(c.StdError, "G3"),10} {N(c.Z, "0.00"),8} {P(c.PValue),9} {Stars(c.PValue),-3} {N(c.Ratio, "G4"),10} {ci,22}");
        }
        sb.AppendLine("  Significación: *** p < 0,001  ** p < 0,01  * p < 0,05  . p < 0,1 (test de Wald)");
        AppendTrendFrame(sb, s, unit);
        sb.AppendLine();
        sb.AppendLine($"  log L = {N(s.LogLikelihood, "F2")}   parámetros = {s.Parameters}   AIC = {N(s.Aic, "F2")}");
        sb.AppendLine($"  Puntos esperados ∫λ̂ = {N(model.ExpectedCount(), "F1")} (observados {s.DataUsed}); residuo crudo total = {N(s.RawResidualTotal, "G3")}");
        sb.AppendLine();

        sb.AppendLine("INTERPRETACIÓN");
        foreach (var line in Interpret(model, unit)) AppendWrapped(sb, line, "  • ", "    ");
        sb.AppendLine();

        if (versusHomogeneous != null || drops is { Count: > 0 })
        {
            sb.AppendLine("COMPARACIÓN DE MODELOS (razón de verosimilitudes; ΔAIC < 0 favorece al modelo más completo)");
            if (versusHomogeneous != null)
                sb.AppendLine($"  Frente al Poisson {(spec.Multitype ? "multitipo homogéneo" : "homogéneo")}: desviación = {N(versusHomogeneous.Deviance, "F2")}, " +
                              $"gl = {versusHomogeneous.Df}, p = {P(versusHomogeneous.PValue)}, ΔAIC = {N(versusHomogeneous.DeltaAic, "F1")}");
            if (drops != null)
                foreach (var (term, t) in drops)
                    sb.AppendLine($"  Sin {TermLabel(term),-24} desviación = {N(t.Deviance, "F2"),9}, gl = {t.Df}, p = {P(t.PValue)} {Stars(t.PValue),-3} ΔAIC al quitarlo = {N(-t.DeltaAic, "F1")}");
            if (drops != null && drops.Any(d => d.Test.PValue > 0.05))
                sb.AppendLine("  Un término con p > 0,05 (y ΔAIC al quitarlo < 2) no mejora el ajuste de forma clara: puede simplificar el modelo.");
            sb.AppendLine();
        }

        var warnings = Warnings(model, unit).Concat(extraWarnings ?? Array.Empty<string>()).ToList();
        sb.AppendLine("ADVERTENCIAS");
        foreach (var w in warnings) AppendWrapped(sb, w, "  ! ", "    ");
        return sb.ToString();
    }

    private static string TermLabel(string group) => group switch
    {
        PoissonModelSpec.TrendGroup => "la tendencia x, y",
        PoissonModelSpec.MarksGroup => "el tipo",
        PoissonModelSpec.InteractionGroup => "la interacción tipo × cov.",
        _ => group,
    };

    private static IEnumerable<string> Interpret(PoissonModel model, string unit)
    {
        var s = model.Summary;
        var spec = model.Spec;
        var coefs = s.Coefficients;
        if (spec.IsHomogeneous && !spec.Multitype)
        {
            var c = coefs[0];
            yield return $"Intensidad constante λ = {N(c.Ratio, "G5")} puntos por {unit}² (IC 95 %: {N(Math.Exp(c.Lower), "G4")} – {N(Math.Exp(c.Upper), "G4")}), " +
                         "igual a n/|W|. Es el modelo de referencia (CSR) contra el que se comparan los demás.";
            yield break;
        }
        foreach (var c in coefs.Skip(1))
        {
            if (c.Group == PoissonModelSpec.MarksGroup)
            {
                string type = c.Name.StartsWith("marks", StringComparison.Ordinal) ? c.Name[5..] : c.Name;
                yield return $"Tipo «{type}»: su intensidad es {N(c.Ratio)} veces la de «{s.Types?[0]}» en el mismo lugar" +
                             (spec.TypeInteraction ? " cuando las covariables valen 0" : "") + $" (p = {P(c.PValue)}).";
                continue;
            }
            if (c.Group == PoissonModelSpec.InteractionGroup)
            {
                yield return $"{c.Name}: diferencia de pendiente de ese tipo respecto del de referencia (e^β = {N(c.Ratio)}, p = {P(c.PValue)}).";
                continue;
            }
            if (c.Group == PoissonModelSpec.TrendGroup) continue;
            if (c.Name.StartsWith("I(", StringComparison.Ordinal)) continue;
            var term = spec.Terms.FirstOrDefault(t => t.Covariate == c.Group);
            if (term == null) continue;
            if (term.Form == TermForm.Log)
            {
                yield return $"{c.Group}: λ es proporcional a {c.Group}^{N(c.Estimate, "G3")}; si {c.Group} se duplica, la intensidad se multiplica por {N(Math.Pow(2, c.Estimate))} (p = {P(c.PValue)}).";
            }
            else if (term.Form == TermForm.Quadratic)
            {
                var q = coefs.FirstOrDefault(k => k.Name == $"I({c.Group}^2)");
                if (q == null) continue;
                double opt = -c.Estimate / (2 * q.Estimate);
                yield return q.Estimate < 0
                    ? $"{c.Group}: efecto cuadrático con un máximo de intensidad en {c.Group} ≈ {N(opt)} (término cuadrático p = {P(q.PValue)}); lejos de ese valor la intensidad baja."
                    : $"{c.Group}: efecto cuadrático con un mínimo de intensidad en {c.Group} ≈ {N(opt)} (término cuadrático p = {P(q.PValue)}).";
            }
            else
            {
                string dir = c.Estimate > 0 ? "aumenta" : "disminuye";
                yield return $"{c.Group}: por cada unidad más, la intensidad se multiplica por {N(c.Ratio, "G5")} (IC 95 %: {N(Math.Exp(c.Lower), "G4")} – {N(Math.Exp(c.Upper), "G4")}); " +
                             $"{dir} con {c.Group} (p = {P(c.PValue)})." + (c.PValue > 0.05 ? " El efecto no es significativo al 5 %." : "");
            }
        }
        if (spec.Trend != SpatialTrend.None)
        {
            var tr = coefs.Where(k => k.Group == PoissonModelSpec.TrendGroup).ToList();
            yield return $"Tendencia espacial ({(spec.Trend == SpatialTrend.Linear ? "plano" : "superficie cuadrática")} en x, y): absorbe la variación de la intensidad que " +
                         $"no explican las covariables. Sus coeficientes ({string.Join(", ", tr.Select(k => $"{k.Name} p = {P(k.PValue)}"))}) se leen mejor en el ráster de intensidad que como números.";
        }
    }

    /// <summary>Puntos de datos que el ajuste descartó por covariables sin valor o términos no finitos, con el detalle por covariable.</summary>
    internal static IEnumerable<string> CoverageWarnings(PoissonFitSummary s)
    {
        if (s.Coverage is { IsComplete: false } c) yield return c.FitWarning();
        if (s.DataInvalidTerm > 0)
            yield return $"{s.DataInvalidTerm} puntos tienen un valor de covariable que su término no admite (por ejemplo log(z) con z ≤ 0) " +
                         "y también quedaron fuera del ajuste.";
    }

    /// <summary>Puntos de datos descartados por covariables (sin valor o término no finito).</summary>
    internal static int CovariateDropped(PoissonFitSummary s) => (s.Coverage?.MissingAny ?? 0) + s.DataInvalidTerm;

    private static IEnumerable<string> Warnings(PoissonModel model, string unit)
    {
        var s = model.Summary;
        var spec = model.Spec;
        if (!s.Converged)
            yield return "El ajuste no convergió en 100 iteraciones: los coeficientes pueden no ser el máximo de la verosimilitud. Simplifique el modelo.";
        if (s.MaxStandardizedCoefficient > 15)
            yield return "Hay un coeficiente enorme en relación con la variación de su covariable: puede haber separación (una zona sin ningún punto " +
                         "que el modelo lleva a intensidad 0). Los errores estándar no son fiables; revise esa covariable.";
        foreach (var w in CoverageWarnings(s)) yield return w;
        if (s.Coverage == null && s.DataUsed < s.DataCount)
            yield return $"{s.DataCount - s.DataUsed} puntos quedaron fuera del ajuste porque alguna covariable no tiene valor en ellos (fuera del ráster o NoData).";
        if (s.AreaDroppedFraction > 0.005)
            yield return $"El {N(100 * s.AreaDroppedFraction, "0.#")} % del área de la ventana no tiene valores de covariables: el modelo describe solo el resto. " +
                         "Recorte la ventana o complete los rásteres.";
        if (!spec.IsHomogeneous || spec.Multitype)
            yield return "Los errores estándar, los p-valores y el AIC suponen puntos independientes (proceso de Poisson). Si queda agregación que las " +
                         "covariables no explican, son demasiado optimistas (p-valores muy chicos). Compruébelo con la envolvente de L inhomogénea del modelo.";
        if (spec.Terms.Count > 0)
            yield return "Cada coeficiente es el cambio de log λ por unidad de su covariable, así que depende de la unidad (metros, grados, %). " +
                         "Una asociación con una covariable no prueba que la cause: puede deberse a otra variable correlacionada.";
        if (spec.Trend != SpatialTrend.None)
            yield return "La tendencia en x, y describe la forma de la intensidad pero no la explica, y fuera de la ventana no tiene sentido extrapolarla. " +
                         "Con covariables y tendencia juntas, parte del efecto de cada covariable puede pasar a la tendencia.";
        if (spec.Multitype && s.TypeCounts != null)
        {
            var few = s.Types!.Where((t, k) => s.TypeCounts[k] < 10).ToList();
            if (few.Count > 0)
                yield return $"Tipos con menos de 10 puntos ({string.Join(", ", few)}): sus coeficientes son muy inciertos" +
                             (spec.TypeInteraction ? ", y con interacción tipo × covariable cada uno estima su propia pendiente con muy pocos datos." : ".");
        }
    }

    /// <summary>
    /// Nota sobre las coordenadas de la tendencia en x, y y los coeficientes en coordenadas originales (como ppm de
    /// spatstat, que no centra x, y).
    /// </summary>
    internal static void AppendTrendFrame(StringBuilder sb, PoissonFitSummary s, string unit)
    {
        if (s.TrendFrame is not { } f) return;
        sb.AppendLine($"  Tendencia: x, y son las coordenadas X, Y centradas y reescaladas para que el ajuste sea estable:");
        sb.AppendLine($"    x = (X − {N(f.X0, "0.###")}) / {N(f.Scale, "0.###")},  y = (Y − {N(f.Y0, "0.###")}) / {N(f.Scale, "0.###")}  (X, Y en {unit}; x, y entre −1 y 1).");
        sb.AppendLine("    El intercepto es log λ en el centro de la ventana (con las covariables en 0). λ̂, log L, AIC y los demás");
        sb.AppendLine("    coeficientes no dependen de esta elección.");
        if (s.OriginalCoefficients is not { } o) return;
        var changed = o.Where((c, i) => i < s.Coefficients.Length && c.Estimate != s.Coefficients[i].Estimate).ToList();
        if (changed.Count == 0) return;
        sb.AppendLine("  Los mismos coeficientes en coordenadas X, Y originales (como ppm de spatstat):");
        foreach (var c in changed)
            sb.AppendLine($"    {Trim(c.Name, 26),-26} {N(c.Estimate, "G6"),14}   EE {N(c.StdError, "G3")}");
    }

    /// <summary>Texto del test de cuadrantes del modelo.</summary>
    public static string QuadratTest(ModelQuadratTest t)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"TEST DE CUADRANTES DEL MODELO ({t.Columns} × {t.Rows} teselas)");
        sb.AppendLine($"  χ² = {N(t.ChiSquared, "F2")}, gl = {t.Df}, p = {P(t.PValue)}");
        sb.AppendLine($"  Compara los conteos observados con los esperados ∫λ̂ en cada tesela. Un p chico indica que el modelo no reproduce " );
        sb.AppendLine("  bien dónde están los puntos (falta una covariable, o hay agregación). Teselas con más diferencia (observado − esperado):");
        var order = Enumerable.Range(0, t.Observed.Length).OrderByDescending(k => Math.Abs(t.Observed[k] - t.Expected[k]) / Math.Sqrt(Math.Max(t.Expected[k], 1e-9))).Take(5);
        foreach (int k in order)
            sb.AppendLine($"    tesela {k + 1}: observado {t.Observed[k]}, esperado {N(t.Expected[k], "F1")}, residuo de Pearson {N((t.Observed[k] - t.Expected[k]) / Math.Sqrt(Math.Max(t.Expected[k], 1e-9)), "F2")}");
        if (t.Df < 1) sb.AppendLine("  ! Hay tantas teselas como parámetros o menos: use una grilla más fina.");
        if (t.SmallExpected > 0)
            sb.AppendLine($"  ! {t.SmallExpected} teselas tienen menos de 5 puntos esperados: la aproximación χ² es dudosa; use una grilla más gruesa.");
        return sb.ToString();
    }

    /// <summary>Texto del gráfico de variable al acecho.</summary>
    public static string Lurking(LurkingResult l)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"VARIABLE AL ACECHO: {l.Covariate}");
        sb.AppendLine("  Residuo crudo acumulado A(z) = n(Z ≤ z) − ∫_{Z ≤ z} λ̂, con banda de ±2 desvíos (descontando la estimación de los parámetros).");
        if (l.MaxAbsRatio > 2)
            sb.AppendLine($"  → La curva sale de la banda (hasta {N(l.MaxAbsRatio, "F1")} desvíos, cerca de {l.Covariate} = {N(l.AtValue)}): el modelo no capta bien " +
                          $"el efecto de {l.Covariate}. Si no está en el modelo, agréguela; si está, pruebe la forma cuadrática o logarítmica.");
        else
            sb.AppendLine($"  → La curva queda dentro de ±2 desvíos (máximo {N(l.MaxAbsRatio, "F1")}): no hay señal de que falte un efecto de {l.Covariate}.");
        sb.AppendLine("  Una pendiente positiva en un tramo indica más puntos que los predichos para esos valores de la covariable; negativa, menos.");
        return sb.ToString();
    }

    /// <summary>Lectura de la envolvente de la función inhomogénea bajo el modelo.</summary>
    public static string Envelope(SummaryFunction f, EnvelopeResult e, EdgeCorrectionKind correction, GlobalTestResult? dclf, GlobalTestResult? mad,
                                  string unit, double alpha = 0.05)
    {
        var sb = new StringBuilder();
        var o = e.Options;
        string sym = f.Kind == FunctionKind.Pcf ? "g" : f.Kind.ToString();
        sb.AppendLine($"ENVOLVENTE DEL MODELO AJUSTADO: {sym} INHOMOGÉNEA ({InteractionReport.CorrectionName(correction)})");
        sb.AppendLine($"  {o.Simulations} simulaciones del modelo, cada una vuelta a ajustar (semilla {o.Seed}); envolvente {(o.Type == EnvelopeType.Global ? "global" : "puntual")} " +
                      "alrededor de la media de las simulaciones.");
        var exc = InteractionReport.Excursions(e, f.Kind);
        if (exc.Count == 0) sb.AppendLine("  La función observada queda dentro de la envolvente en todo el rango.");
        foreach (var x in exc)
            sb.AppendLine($"  {(x.Above ? "Por encima" : "Por debajo")} entre {N(x.From)} y {N(x.To)} {unit}: {(x.Clustering ? "agregación" : "inhibición")} no explicada por el modelo");
        if (dclf != null || mad != null)
            sb.AppendLine("  Tests globales: " + string.Join(";  ", new[] { dclf, mad }.Where(t => t != null)
                .Select(t => $"{t!.Name} p = {P(t.PValue)}")) + $" (r de {N((dclf ?? mad)!.RMin)} a {N((dclf ?? mad)!.RMax)} {unit})");
        bool reject = (dclf?.PValue ?? 1) <= alpha || (mad?.PValue ?? 1) <= alpha || (o.Type == EnvelopeType.Global && exc.Count > 0);
        bool clustered = exc.Any(x => x.Clustering) || (exc.Count == 0 && MeanAbove(e));
        sb.Append("  → ");
        if (!reject && exc.Count == 0)
            sb.AppendLine("El modelo de Poisson explica la estructura de segundo orden: una vez considerada la variación de la intensidad, los puntos se comportan como independientes.");
        else if (!reject)
            sb.AppendLine("Hay tramos fuera de la envolvente puntual pero los tests globales no rechazan el modelo: indicio débil. Confírmelo con la envolvente global.");
        else if (clustered)
            sb.AppendLine("Queda agregación que las covariables no explican: los puntos se agrupan más de lo que predice el modelo de Poisson. " +
                          "Los errores estándar del ajuste están subestimados. Candidatos: un modelo de Cox (Thomas o Matérn) con estas covariables, " +
                          "o una covariable que falta. Ajústelo eligiendo un modelo de Cox en «Interacción entre puntos».");
        else
            sb.AppendLine("Hay inhibición (regularidad) que el modelo no explica: los puntos se repelen. Candidato: un modelo de Gibbs de Strauss " +
                          "con estas covariables, en «Interacción entre puntos».");
        return sb.ToString();
    }

    private static bool MeanAbove(EnvelopeResult e)
    {
        double s = 0;
        for (int k = 1; k < e.R.Length; k++)
        {
            double d = e.Observed[k] - e.Center[k];
            if (double.IsFinite(d)) s += d;
        }
        return s > 0;
    }

    /// <summary>Tabla de modelos ajustados a los mismos datos, ordenados por AIC, con pesos de Akaike.</summary>
    public static string Comparison(IReadOnlyList<FittedModelEntry> models)
    {
        var sb = new StringBuilder();
        var cox = models.Where(m => m.Summary == null && m.Cluster != null).ToList();
        models = models.Where(m => m.Summary != null).ToList();
        if (models.Count == 0 && cox.Count == 0)
        {
            sb.AppendLine("Todavía no hay modelos ajustados en esta sesión para estos datos.");
            return sb.ToString();
        }
        if (models.Count == 0)
        {
            sb.Append(CoxComparison(cox));
            return sb.ToString();
        }
        var ordered = models.OrderBy(m => m.Summary!.Aic).ToList();
        double best = ordered[0].Summary!.Aic;
        var weights = ordered.Select(m => Math.Exp(-0.5 * (m.Summary!.Aic - best))).ToArray();
        double sw = weights.Sum();
        sb.AppendLine($"COMPARACIÓN DE {models.Count} MODELOS AJUSTADOS A LOS MISMOS DATOS (ordenados por AIC)");
        sb.AppendLine($"  {"#",2} {"modelo",-44} {"p",3} {"log L",12} {"AIC",12} {"ΔAIC",8} {"peso",6}");
        for (int i = 0; i < ordered.Count; i++)
        {
            var m = ordered[i];
            sb.AppendLine($"  {i + 1,2} {Trim(m.Label, 44),-44} {m.Summary!.Parameters,3} {N(m.Summary.LogLikelihood, "F2"),12} {N(m.Summary.Aic, "F2"),12} " +
                          $"{N(m.Summary.Aic - best, "F1"),8} {N(weights[i] / sw, "0.00"),6}");
        }
        sb.AppendLine("  ΔAIC < 2: apoyo comparable al mejor; 4–7: bastante menos; > 10: prácticamente ninguno. El peso de Akaike es la");
        sb.AppendLine("  probabilidad relativa de que cada modelo sea el mejor de la lista.");
        // Razón de verosimilitudes entre pares anidados (los coeficientes del menor están todos en el mayor)
        var nested = new List<string>();
        for (int i = 0; i < models.Count; i++)
            for (int j = 0; j < models.Count; j++)
            {
                if (i == j) continue;
                var a = models[i].Summary!;
                var b = models[j].Summary!;
                if (a.IsPseudoLikelihood || b.IsPseudoLikelihood) continue;
                if (a.Parameters >= b.Parameters) continue;
                var an = a.Coefficients.Select(c => c.Name).ToHashSet();
                if (!an.IsSubsetOf(b.Coefficients.Select(c => c.Name))) continue;
                var t = PoissonDiagnostics.Compare(a, b);
                nested.Add($"  {Trim(models[i].Label, 30)} ⊂ {Trim(models[j].Label, 30)}: desviación {N(t.Deviance, "F2")}, gl {t.Df}, p = {P(t.PValue)}");
            }
        if (nested.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("RAZÓN DE VEROSIMILITUDES ENTRE MODELOS ANIDADOS (p chico: el término extra mejora el ajuste)");
            foreach (var l in nested) sb.AppendLine(l);
        }
        sb.AppendLine();
        sb.AppendLine("  ! El AIC y la razón de verosimilitudes suponen independencia (Poisson): con agregación no explicada favorecen");
        sb.AppendLine("    modelos demasiado complejos. Solo se comparan modelos ajustados a la misma capa, ventana y selección.");
        if (models.Any(m => m.Summary!.IsPseudoLikelihood))
        {
            sb.AppendLine("  ! En los modelos de Gibbs, log L es la log-pseudoverosimilitud y el AIC usa la penalización de Takeuchi; con la corrección");
            sb.AppendLine("    de borde cuentan menos puntos, así que comparar su AIC con el de un Poisson es solo orientativo.");
        }
        if (cox.Count > 0) sb.AppendLine().Append(CoxComparison(cox));
        return sb.ToString();
    }

    private static string CoxComparison(IReadOnlyList<FittedModelEntry> cox)
    {
        var sb = new StringBuilder();
        sb.AppendLine("MODELOS DE COX (contraste mínimo: no tienen AIC; el contraste solo se compara con la misma función y el mismo rango de r)");
        foreach (var g in cox.GroupBy(m => (m.Cluster!.Statistic, m.Cluster.RMax)))
        {
            sb.AppendLine($"  Sobre {(g.Key.Statistic == ContrastStatistic.K ? "K" : "g")}, r hasta {N(g.Key.RMax)}:");
            foreach (var m in g.OrderBy(m => m.Cluster!.Contrast))
                sb.AppendLine($"    {Trim(m.Label, 60),-60} contraste = {N(m.Cluster!.Contrast, "G5")}");
        }
        sb.AppendLine("  Un contraste menor ajusta mejor esa función, pero no penaliza la complejidad: decida con la envolvente de L de cada modelo.");
        return sb.ToString();
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    private static void AppendWrapped(StringBuilder sb, string text, string first, string rest, int width = 110)
    {
        var line = new StringBuilder(first);
        foreach (var word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > width && line.Length > first.Length)
            {
                sb.AppendLine(line.ToString().TrimEnd());
                line.Clear().Append(rest);
            }
            line.Append(word).Append(' ');
        }
        sb.AppendLine(line.ToString().TrimEnd());
    }
}
