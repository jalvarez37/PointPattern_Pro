using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Mapping;
using PointPatterns;
using PointPatterns.Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PointPattern_Pro.Data
{
    /// <summary>Patrón leído desde ArcGIS Pro, con lo necesario para informar al usuario.</summary>
    internal sealed record LoadedPattern(
        PointPattern Pattern,
        int Discarded,
        int Duplicates,
        SpatialReference SpatialReference,
        string Unit,
        string PointLayerName,
        string WindowDescription,
        Polygon WindowPolygon,
        string PopulationField = null,
        IReadOnlyList<double> Population = null,
        int NullPopulation = 0,
        string MarkField = null,
        IReadOnlyList<string> Marks = null,
        int NullMarks = 0,
        double Scale = 1,
        string MapUnit = null)
    {
        /// <summary>Encabezado de unidades del informe.</summary>
        public string UnitsDescription => ReportUnits.Describe(Scale, Unit, MapUnit ?? Unit);
    }

    /// <summary>Convierte capas de ArcGIS Pro en tipos del núcleo. Todos los métodos deben llamarse dentro de QueuedTask.Run.</summary>
    internal static class PatternLoader
    {
        public static string BoundingMethodName(BoundingMethod method) => method switch
        {
            BoundingMethod.Envelope => "envolvente (extensión de los puntos)",
            BoundingMethod.RectangleByArea => "rectángulo de área mínima",
            BoundingMethod.RectangleByWidth => "rectángulo de ancho mínimo",
            BoundingMethod.ConvexHull => "envolvente convexa",
            BoundingMethod.Circle => "círculo mínimo",
            _ => method.ToString(),
        };

        /// <param name="windowLayer">Capa de polígonos de la ventana; si es null, la ventana es la geometría envolvente de los puntos.</param>
        /// <param name="boundingMethod">Método de geometría envolvente cuando no hay capa de ventana.</param>
        /// <param name="populationField">Campo numérico de población (opcional): un peso por punto; los nulos cuentan 0.</param>
        /// <param name="markField">Campo de marca categórica (opcional): las entidades con marca nula se descartan.</param>
        /// <param name="unit">Unidad de los informes: las coordenadas se dividen por el factor (unidades del mapa por unidad).</param>
        public static LoadedPattern Load(FeatureLayer pointLayer, FeatureLayer windowLayer, BoundingMethod boundingMethod, bool selectedOnly,
                                         string populationField = null, string markField = null, ReportUnit unit = ReportUnit.Map)
        {
            if (pointLayer == null) throw new InvalidOperationException("Elija una capa de puntos.");
            if (pointLayer.ShapeType != esriGeometryType.esriGeometryPoint && pointLayer.ShapeType != esriGeometryType.esriGeometryMultipoint)
                throw new InvalidOperationException("La capa de puntos debe tener geometría de punto o multipunto.");

            var sr = pointLayer.GetSpatialReference();
            if (sr == null || !sr.IsProjected)
                throw new InvalidOperationException(
                    "La capa de puntos debe estar en un sistema de coordenadas proyectado (las distancias y áreas se miden en el plano). " +
                    "Proyéctela antes, por ejemplo con la herramienta Proyectar.");

            var (points, values, nulls, marks, nullMarks) = ReadPoints(pointLayer, sr, selectedOnly && pointLayer.SelectionCount > 0, populationField, markField);
            if (points.Count < 2) throw new InvalidOperationException("Se necesitan al menos 2 puntos.");

            Window window;
            Polygon windowPolygon;
            string windowDescription;
            PointPattern pattern;
            int discarded;
            if (windowLayer == null)
            {
                // Geometría envolvente mínima de los puntos (como Minimum Bounding Geometry de ArcGIS).
                // Todos los puntos quedan dentro por construcción; los del borde no se descartan por redondeo.
                var ring = BoundingGeometry.Ring(points, boundingMethod);
                window = BoundingGeometry.Window(points, boundingMethod);
                windowPolygon = ArcPolygons.FromRing(ring, sr);
                windowDescription = BoundingMethodName(boundingMethod);
                pattern = new PointPattern(points, window);
                discarded = 0;
            }
            else
            {
                (window, windowPolygon) = ReadWindow(windowLayer, sr);
                windowDescription = $"capa «{windowLayer.Name}»";
                // Se filtran a mano para conservar la población de cada punto que queda dentro.
                var keptPoints = new List<Point2D>();
                var keptValues = values == null ? null : new List<double>();
                var keptMarks = marks == null ? null : new List<string>();
                for (int i = 0; i < points.Count; i++)
                {
                    if (!window.Contains(points[i])) continue;
                    keptPoints.Add(points[i]);
                    keptValues?.Add(values[i]);
                    keptMarks?.Add(marks[i]);
                }
                discarded = points.Count - keptPoints.Count;
                pattern = new PointPattern(keptPoints, window);
                values = keptValues;
                marks = keptMarks;
            }

            if (pattern.Count < 2) throw new InvalidOperationException("Menos de 2 puntos caen dentro de la ventana de estudio.");

            if (values != null && !(values.Sum() > 0))
                throw new InvalidOperationException($"La suma del campo «{populationField}» dentro de la ventana debe ser positiva.");

            string mapUnit = UnitAbbreviation(sr);
            var (scale, reportUnit) = ReportUnits.For(sr, unit, mapUnit);
            if (scale != 1) pattern = pattern.Scaled(1 / scale);
            return new LoadedPattern(pattern, discarded, pattern.CountDuplicates(), sr, reportUnit,
                pointLayer.Name, windowDescription, windowPolygon, values == null ? null : populationField, values, nulls,
                marks == null ? null : markField, marks, nullMarks, scale, mapUnit);
        }

        private static (List<Point2D> Points, List<double> Values, int Nulls, List<string> Marks, int NullMarks) ReadPoints(
            FeatureLayer layer, SpatialReference sr, bool selectionOnly, string populationField, string markField)
        {
            var result = new List<Point2D>();
            var values = string.IsNullOrEmpty(populationField) ? null : new List<double>();
            var marks = string.IsNullOrEmpty(markField) ? null : new List<string>();
            int nulls = 0, nullMarks = 0;
            using RowCursor cursor = selectionOnly ? layer.GetSelection().Search(null, true) : layer.Search();
            int fieldIndex = values == null ? -1 : cursor.FindField(populationField);
            if (values != null && fieldIndex < 0)
                throw new InvalidOperationException($"La capa de puntos no tiene el campo «{populationField}».");
            int markIndex = marks == null ? -1 : cursor.FindField(markField);
            if (marks != null && markIndex < 0)
                throw new InvalidOperationException($"La capa de puntos no tiene el campo «{markField}».");
            while (cursor.MoveNext())
            {
                using var feature = cursor.Current as Feature;
                var shape = feature?.GetShape();
                if (shape == null || shape.IsEmpty) continue;
                string mark = null;
                if (marks != null)
                {
                    mark = MarkText(feature[markIndex]);
                    if (mark == null) { nullMarks++; continue; }
                }
                double value = 1;
                if (values != null)
                {
                    object raw = feature[fieldIndex];
                    if (raw == null || raw is DBNull) { value = 0; nulls++; }
                    else value = Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture);
                    if (value < 0 || double.IsNaN(value))
                        throw new InvalidOperationException($"El campo «{populationField}» tiene valores negativos; la población debe ser ≥ 0.");
                }
                int before = result.Count;
                if (shape.SpatialReference != null && !shape.SpatialReference.IsEqual(sr))
                    shape = GeometryEngine.Instance.Project(shape, sr);
                switch (shape)
                {
                    case MapPoint p:
                        result.Add(new Point2D(p.X, p.Y));
                        break;
                    case Multipoint mp:
                        foreach (var p in mp.Points) result.Add(new Point2D(p.X, p.Y));
                        break;
                }
                // En un multipunto cada parte lleva la población de la entidad.
                if (values != null) for (int k = before; k < result.Count; k++) values.Add(value);
                if (marks != null) for (int k = before; k < result.Count; k++) marks.Add(mark);
            }
            return (result, values, nulls, marks, nullMarks);
        }

        /// <summary>Texto de una marca; null si el valor es nulo o vacío.</summary>
        private static string MarkText(object raw)
        {
            if (raw == null || raw is DBNull) return null;
            string s = raw is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : raw.ToString();
            s = s?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }

        /// <summary>Campos que sirven como marca categórica: texto y enteros.</summary>
        public static List<string> CategoryFields(FeatureLayer layer)
        {
            if (layer == null) return new List<string>();
            return layer.GetFieldDescriptions()
                .Where(f => f.Type is FieldType.String or FieldType.Integer or FieldType.SmallInteger or FieldType.BigInteger)
                .Select(f => f.Name)
                .ToList();
        }

        /// <summary>Valores distintos del campo de marca con su número de entidades (los nulos no cuentan).</summary>
        public static List<(string Value, int Count)> MarkCounts(FeatureLayer layer, string field, bool selectedOnly)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (layer == null || string.IsNullOrEmpty(field)) return new List<(string, int)>();
            using RowCursor cursor = selectedOnly && layer.SelectionCount > 0 ? layer.GetSelection().Search(null, true) : layer.Search();
            int idx = cursor.FindField(field);
            if (idx < 0) return new List<(string, int)>();
            while (cursor.MoveNext())
            {
                using var row = cursor.Current;
                string m = MarkText(row[idx]);
                if (m == null) continue;
                counts[m] = counts.TryGetValue(m, out int c) ? c + 1 : 1;
                if (counts.Count > 500) break; // claramente no es categórico
            }
            var order = PointPatterns.Marked.MarkedPattern.SortTypes(counts.Keys);
            return order.Select(k => (k, counts[k])).ToList();
        }

        /// <summary>Campos numéricos de la capa que sirven como población.</summary>
        public static List<string> NumericFields(FeatureLayer layer)
        {
            if (layer == null) return new List<string>();
            return layer.GetFieldDescriptions()
                .Where(f => f.Type is FieldType.Integer or FieldType.SmallInteger or FieldType.BigInteger
                                   or FieldType.Double or FieldType.Single)
                .Select(f => f.Name)
                .ToList();
        }

        /// <summary>
        /// Área donde simular un modelo: los polígonos de una capa (unidos) o, si no hay capa, la extensión visible del
        /// mapa activo. Exige coordenadas proyectadas. Llamar dentro de QueuedTask.Run.
        /// </summary>
        public static (Window Window, SpatialReference Sr, string Unit, string Description, double Scale) LoadArea(FeatureLayer polygonLayer, ReportUnit unit = ReportUnit.Map)
        {
            if (polygonLayer != null)
            {
                var sr = polygonLayer.GetSpatialReference();
                if (sr == null || !sr.IsProjected)
                    throw new InvalidOperationException("La capa del área debe estar en un sistema de coordenadas proyectado (las distancias se miden en el plano).");
                var (w, _) = ReadWindow(polygonLayer, sr);
                var (s, u) = ReportUnits.For(sr, unit, UnitAbbreviation(sr));
                return (w.Scaled(1 / s), sr, u, $"capa «{polygonLayer.Name}»", s);
            }
            var view = MapView.Active ?? throw new InvalidOperationException("Abra un mapa: el área es la extensión visible del mapa activo.");
            var ext = view.Extent;
            var msr = ext.SpatialReference ?? view.Map.SpatialReference;
            if (msr == null || !msr.IsProjected)
                throw new InvalidOperationException("El mapa debe estar en un sistema de coordenadas proyectado para simular sobre su extensión (o elija una capa de polígonos).");
            if (!(ext.Width > 0) || !(ext.Height > 0)) throw new InvalidOperationException("La extensión del mapa está vacía.");
            var (ms, mu) = ReportUnits.For(msr, unit, UnitAbbreviation(msr));
            return (Window.Rectangle(ext.XMin, ext.XMax, ext.YMin, ext.YMax).Scaled(1 / ms), msr, mu, "extensión visible del mapa", ms);
        }

        internal static (Window, Polygon) ReadWindow(FeatureLayer layer, SpatialReference sr)
        {
            if (layer.ShapeType != esriGeometryType.esriGeometryPolygon)
                throw new InvalidOperationException("La ventana de estudio debe ser una capa de polígonos.");

            var polygons = new List<Geometry>();
            using (RowCursor cursor = layer.Search())
            {
                while (cursor.MoveNext())
                {
                    using var feature = cursor.Current as Feature;
                    var shape = feature?.GetShape();
                    if (shape == null || shape.IsEmpty) continue;
                    if (shape.SpatialReference != null && !shape.SpatialReference.IsEqual(sr))
                        shape = GeometryEngine.Instance.Project(shape, sr);
                    polygons.Add(shape);
                }
            }
            if (polygons.Count == 0) throw new InvalidOperationException("La capa de ventana no tiene polígonos.");

            var union = (polygons.Count == 1 ? polygons[0] : GeometryEngine.Instance.Union(polygons)) as Polygon
                        ?? throw new InvalidOperationException("No se pudo unir la ventana de estudio.");
            if (union.HasCurves)
            {
                // Las curvas se aproximan por segmentos con una desviación de 1/10 000 del tamaño de la ventana.
                double dev = Math.Max(union.Extent.Width, union.Extent.Height) / 10000.0;
                union = (Polygon)GeometryEngine.Instance.DensifyByDeviation(union, dev);
            }

            var rings = union.Parts
                .Select(part => part.Select(seg => new Point2D(seg.StartPoint.X, seg.StartPoint.Y)).ToList())
                .Where(r => r.Count >= 3)
                .ToList();
            return (Window.FromRings(rings), union);
        }

        internal static string UnitAbbreviation(SpatialReference sr)
        {
            string name = sr.Unit?.Name ?? "";
            if (name.IndexOf("Kilometer", StringComparison.OrdinalIgnoreCase) >= 0) return "km";
            if (name.IndexOf("Meter", StringComparison.OrdinalIgnoreCase) >= 0) return "m";
            if (name.IndexOf("Foot", StringComparison.OrdinalIgnoreCase) >= 0) return "ft";
            return string.IsNullOrEmpty(name) ? "unidades" : name;
        }
    }
}
