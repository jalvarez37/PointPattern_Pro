using ArcGIS.Core.Geometry;
using System;

namespace PointPattern_Pro.Data
{
    /// <summary>Unidad de longitud de los informes (distancias, áreas, intensidades, ejes, tablas y coeficientes).</summary>
    internal enum ReportUnit
    {
        /// <summary>Las del sistema de coordenadas del mapa (comportamiento anterior).</summary>
        Map,
        Meter,
        Kilometer,
        Foot,
        Mile,
    }

    /// <summary>
    /// Cambio de unidades como rescale() de spatstat: las coordenadas se dividen por <c>Scale</c> (unidades del mapa
    /// por unidad del informe) al leer los datos, y se vuelven a multiplicar al escribir capas y rásteres en el mapa.
    /// Así las distancias salen en la unidad elegida, las áreas en unidad², las intensidades en puntos por unidad² y el
    /// intercepto de los modelos cambia en −2·ln(1/Scale) (las pendientes de las covariables ráster no cambian).
    /// </summary>
    internal static class ReportUnits
    {
        public static string Abbreviation(ReportUnit u) => u switch
        {
            ReportUnit.Meter => "m",
            ReportUnit.Kilometer => "km",
            ReportUnit.Foot => "ft",
            ReportUnit.Mile => "mi",
            _ => null,
        };

        public static double MetersPer(ReportUnit u) => u switch
        {
            ReportUnit.Meter => 1,
            ReportUnit.Kilometer => 1000,
            ReportUnit.Foot => 0.3048,
            ReportUnit.Mile => 1609.344,
            _ => double.NaN,
        };

        /// <summary>Metros por unidad del sistema de coordenadas (NaN si no se conoce).</summary>
        public static double MapMetersPerUnit(SpatialReference sr)
        {
            try
            {
                double f = sr?.Unit?.ConversionFactor ?? double.NaN;
                return f > 0 ? f : double.NaN;
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        /// <summary>
        /// Factor (unidades del mapa por unidad del informe) y abreviatura de la unidad del informe. Con
        /// <see cref="ReportUnit.Map"/>, o si la unidad del mapa no se conoce, el factor es 1.
        /// </summary>
        public static (double Scale, string Unit) For(SpatialReference sr, ReportUnit unit, string mapUnit)
        {
            if (unit == ReportUnit.Map) return (1, mapUnit);
            double map = MapMetersPerUnit(sr);
            if (double.IsNaN(map))
                throw new InvalidOperationException("No se conoce la unidad del sistema de coordenadas: use «Unidades del mapa» en la pestaña Datos.");
            double scale = MetersPer(unit) / map;
            if (Math.Abs(scale - 1) < 1e-12) scale = 1;
            return (scale, Abbreviation(unit));
        }

        /// <summary>Texto para el encabezado del informe.</summary>
        public static string Describe(double scale, string unit, string mapUnit)
        {
            if (scale == 1) return $"Unidades: {unit}";
            string f = scale.ToString("G6", System.Globalization.CultureInfo.CurrentCulture);
            return $"Unidades del informe: {unit} (coordenadas del mapa en {mapUnit} ÷ {f}; áreas en {unit}², intensidades por {unit}²)";
        }
    }
}
