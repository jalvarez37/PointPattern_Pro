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
        Polygon WindowPolygon);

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
        public static LoadedPattern Load(FeatureLayer pointLayer, FeatureLayer windowLayer, BoundingMethod boundingMethod, bool selectedOnly)
        {
            if (pointLayer == null) throw new InvalidOperationException("Elija una capa de puntos.");
            if (pointLayer.ShapeType != esriGeometryType.esriGeometryPoint && pointLayer.ShapeType != esriGeometryType.esriGeometryMultipoint)
                throw new InvalidOperationException("La capa de puntos debe tener geometría de punto o multipunto.");

            var sr = pointLayer.GetSpatialReference();
            if (sr == null || !sr.IsProjected)
                throw new InvalidOperationException(
                    "La capa de puntos debe estar en un sistema de coordenadas proyectado (las distancias y áreas se miden en el plano). " +
                    "Proyéctela antes, por ejemplo con la herramienta Proyectar.");

            var points = ReadPoints(pointLayer, sr, selectedOnly && pointLayer.SelectionCount > 0);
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
                windowPolygon = PolygonBuilderEx.CreatePolygon(ring.Select(p => MapPointBuilderEx.CreateMapPoint(p.X, p.Y, sr)), sr);
                windowDescription = BoundingMethodName(boundingMethod);
                pattern = new PointPattern(points, window);
                discarded = 0;
            }
            else
            {
                (window, windowPolygon) = ReadWindow(windowLayer, sr);
                windowDescription = $"capa «{windowLayer.Name}»";
                pattern = PointPattern.Create(points, window, out discarded);
            }

            if (pattern.Count < 2) throw new InvalidOperationException("Menos de 2 puntos caen dentro de la ventana de estudio.");

            return new LoadedPattern(pattern, discarded, pattern.CountDuplicates(), sr, UnitAbbreviation(sr),
                pointLayer.Name, windowDescription, windowPolygon);
        }

        private static List<Point2D> ReadPoints(FeatureLayer layer, SpatialReference sr, bool selectionOnly)
        {
            var result = new List<Point2D>();
            using RowCursor cursor = selectionOnly ? layer.GetSelection().Search(null, true) : layer.Search();
            while (cursor.MoveNext())
            {
                using var feature = cursor.Current as Feature;
                var shape = feature?.GetShape();
                if (shape == null || shape.IsEmpty) continue;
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
            }
            return result;
        }

        private static (Window, Polygon) ReadWindow(FeatureLayer layer, SpatialReference sr)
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

        private static string UnitAbbreviation(SpatialReference sr)
        {
            string name = sr.Unit?.Name ?? "";
            if (name.IndexOf("Kilometer", StringComparison.OrdinalIgnoreCase) >= 0) return "km";
            if (name.IndexOf("Meter", StringComparison.OrdinalIgnoreCase) >= 0) return "m";
            if (name.IndexOf("Foot", StringComparison.OrdinalIgnoreCase) >= 0) return "ft";
            return string.IsNullOrEmpty(name) ? "unidades" : name;
        }
    }
}
