using System.Text.Json.Serialization;

namespace PointPatterns.Interaction;

/// <summary>Funciones resumen de interacción.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FunctionKind
{
    /// <summary>K de Ripley.</summary>
    K,
    /// <summary>L de Besag, L(r) = √(K(r)/π).</summary>
    L,
    /// <summary>Función de correlación de pares g(r).</summary>
    Pcf,
    /// <summary>G: distribución de la distancia al vecino más cercano.</summary>
    G,
    /// <summary>F: distribución de la distancia de un punto cualquiera al punto más cercano del patrón.</summary>
    F,
    /// <summary>J = (1 − G) / (1 − F).</summary>
    J,
    /// <summary>Función de conexión de marcas p_ij(r) (patrones marcados).</summary>
    MarkConnect,
}

/// <summary>Correcciones de borde.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EdgeCorrectionKind
{
    /// <summary>Sin corrección.</summary>
    None,
    /// <summary>Borde (muestra reducida) para K y L.</summary>
    Border,
    /// <summary>Isotrópica de Ripley.</summary>
    Isotropic,
    /// <summary>Traslación de Ohser y Stoyan.</summary>
    Translate,
    /// <summary>Borde reducido (muestra reducida) para G, F y J.</summary>
    ReducedSample,
    /// <summary>Kaplan-Meier para G, F y J.</summary>
    KaplanMeier,
}

/// <summary>Corrección del sesgo de g(r) cerca de r = 0 (el kernel no puede caer en distancias negativas).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PcfZeroCorrection
{
    /// <summary>Sin corrección.</summary>
    None,
    /// <summary>Cada par con distancia menor que el semiancho se divide por la masa del kernel en r ≥ 0 (spatstat por defecto).</summary>
    Weighted,
}

/// <summary>Opciones de cálculo de una función resumen. Todo es opcional: sin opciones se usan los valores por defecto de spatstat.</summary>
public sealed record SummaryFunctionOptions
{
    /// <summary>Valores de r explícitos (empiezan en 0, crecientes y, para g, igualmente espaciados).</summary>
    public double[]? R { get; init; }

    /// <summary>r máximo; si falta, la regla de spatstat según la función.</summary>
    public double? RMax { get; init; }

    /// <summary>Correcciones a calcular; si falta, las de la función por defecto.</summary>
    public EdgeCorrectionKind[]? Corrections { get; init; }

    /// <summary>Coeficiente de Stoyan para el ancho de banda de g: semiancho h = c / √λ.</summary>
    public double Stoyan { get; init; } = 0.15;

    /// <summary>Semiancho del kernel de Epanechnikov para g; si falta, la regla de Stoyan.</summary>
    public double? PcfBandwidth { get; init; }

    public PcfZeroCorrection PcfZeroCorrection { get; init; } = PcfZeroCorrection.Weighted;

    /// <summary>Píxeles por lado de la grilla de puntos de prueba de F (spatstat usa 128).</summary>
    public int FGridSize { get; init; } = 128;
}

/// <summary>
/// Una función resumen estimada en una malla de r: la teórica bajo CSR y una estimación por corrección de borde.
/// Es serializable a JSON para guardarla, compararla o pasarla a la caja de herramientas de geoprocesamiento.
/// </summary>
public sealed record SummaryFunction
{
    public required FunctionKind Kind { get; init; }
    public required double[] R { get; init; }
    /// <summary>Valor teórico bajo CSR (proceso de Poisson homogéneo).</summary>
    public required double[] Theo { get; init; }
    public required Dictionary<EdgeCorrectionKind, double[]> Estimates { get; init; }
    /// <summary>Corrección que se usa por defecto para gráficos, envolventes y tests.</summary>
    public required EdgeCorrectionKind Preferred { get; init; }
    public int Count { get; init; }
    public double Intensity { get; init; }
    /// <summary>Semiancho del kernel (solo g).</summary>
    public double? Bandwidth { get; init; }

    public double[] this[EdgeCorrectionKind correction] =>
        Estimates.TryGetValue(correction, out var v) ? v
            : throw new KeyNotFoundException($"La corrección {correction} no se calculó para {Kind}.");

    public double[] Values => this[Preferred];

    /// <summary>Verdadero si valores altos de la función indican agregación (K, L, g, G); falso para F y J.</summary>
    public static bool HigherMeansClustering(FunctionKind kind) => kind is not (FunctionKind.F or FunctionKind.J);
}
