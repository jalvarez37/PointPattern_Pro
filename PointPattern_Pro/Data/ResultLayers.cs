using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Data.DDL;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Mapping;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Capas de resultados con nombre fijo en la geodatabase del proyecto: cada corrida reemplaza la
    /// clase de entidad y la capa de la corrida anterior. Todos los métodos van dentro de QueuedTask.Run.
    /// </summary>
    internal static class ResultLayers
    {
        public static FieldDescription Field(string name, FieldType type, string alias) =>
            new FieldDescription(name, type) { AliasName = alias };

        /// <summary>
        /// Quita del mapa activo las capas que apuntan a <paramref name="name"/>, vuelve a crear la clase
        /// de entidad y la llena con <paramref name="fill"/>. Devuelve la ruta completa.
        /// </summary>
        public static string Replace(string name, GeometryType geometryType, SpatialReference sr,
                                     IReadOnlyList<FieldDescription> fields, Action<FeatureClass> fill)
        {
            string gdbPath = Project.Current.DefaultGeodatabasePath;
            string output = Path.Combine(gdbPath, name);

            var map = MapView.Active?.Map;
            if (map != null)
            {
                var old = map.GetLayersAsFlattenedList().OfType<FeatureLayer>().Where(l => SamePath(l, output)).ToList();
                if (old.Count > 0) map.RemoveLayers(old);
            }

            using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
            var schema = new SchemaBuilder(gdb);
            var existing = gdb.GetDefinitions<FeatureClassDefinition>()
                .FirstOrDefault(d => string.Equals(d.GetName(), name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) schema.Delete(new FeatureClassDescription(existing));
            ActionLog.Info(existing != null ? "Capa reemplazada" : "Capa creada", output);
            schema.Create(new FeatureClassDescription(name, fields, new ShapeDescription(geometryType, sr)));
            if (!schema.Build())
                throw new InvalidOperationException(
                    $"No se pudo crear {name} (¿está abierta en otro mapa?):{Environment.NewLine}"
                    + string.Join(Environment.NewLine, schema.ErrorMessages));

            gdb.ApplyEdits(() =>
            {
                using var fc = gdb.OpenDataset<FeatureClass>(name);
                fill(fc);
            });
            return output;
        }

        /// <summary>Agrega la clase de entidad al mapa activo, justo debajo de la capa de puntos.</summary>
        public static FeatureLayer AddBelow(string path, string layerName, FeatureLayer pointLayer)
        {
            var map = MapView.Active?.Map;
            if (map == null) return null;
            if (LayerFactory.Instance.CreateLayer(new Uri(path), map, 0, layerName) is not FeatureLayer layer) return null;
            int index = pointLayer == null ? -1 : map.Layers.IndexOf(pointLayer);
            if (index >= 0) map.MoveLayer(layer, Math.Min(index + 1, map.Layers.Count - 1));
            return layer;
        }

        /// <summary>
        /// Agrega la clase de entidad al mapa activo justo encima de la capa de puntos (al principio si la capa de
        /// puntos no está en el primer nivel del mapa), para que no quede tapada por los puntos observados.
        /// </summary>
        public static FeatureLayer AddAbove(string path, string layerName, FeatureLayer pointLayer)
        {
            var map = MapView.Active?.Map;
            if (map == null) return null;
            int index = pointLayer == null ? -1 : map.Layers.IndexOf(pointLayer);
            return LayerFactory.Instance.CreateLayer(new Uri(path), map, Math.Max(0, index), layerName) as FeatureLayer;
        }

        /// <summary>Colores graduados amarillo → rojo (cortes naturales) sobre un campo numérico.</summary>
        /// <param name="ramp">Rampa de color; null = amarillo → rojo.</param>
        public static void ApplyGraduatedColors(FeatureLayer layer, string field, int features, CIMSymbolReference template, CIMColorRamp ramp = null)
        {
            var definition = new GraduatedColorsRendererDefinition
            {
                ClassificationField = field,
                ClassificationMethod = ClassificationMethod.NaturalBreaks,
                BreakCount = Math.Max(2, Math.Min(5, features)),
                ColorRamp = ramp ?? new CIMLinearContinuousColorRamp
                {
                    FromColor = CIMColor.CreateRGBColor(255, 255, 178),
                    ToColor = CIMColor.CreateRGBColor(189, 0, 38),
                    ColorSpace = new CIMICCColorSpace { URL = "Default RGB" },
                },
                SymbolTemplate = template,
            };
            try
            {
                layer.SetRenderer(layer.CreateRenderer(definition));
            }
            catch (Exception)
            {
                // Todos los valores iguales: se deja el símbolo único por defecto.
            }
        }

        private static bool SamePath(FeatureLayer layer, string path)
        {
            try
            {
                var uri = layer.GetPath();
                return uri != null && string.Equals(Path.GetFullPath(uri.LocalPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}

namespace PointPattern_Pro.Data
{
    internal static class ArcPolygons
    {
        /// <summary>
        /// Polígono de ArcGIS a partir de un anillo del núcleo. ArcGIS exige anillos exteriores en sentido
        /// horario (los antihorarios son huecos); las celdas y ventanas del núcleo vienen en sentido
        /// antihorario, así que se invierten cuando hace falta. Sin esto, el recorte con la ventana
        /// devolvía la parte de afuera en vez de la de adentro.
        /// </summary>
        public static ArcGIS.Core.Geometry.Polygon FromRing(System.Collections.Generic.IReadOnlyList<PointPatterns.Geometry.Point2D> ring,
                                                             ArcGIS.Core.Geometry.SpatialReference sr)
        {
            double s = 0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) s += ring[j].X * ring[i].Y - ring[i].X * ring[j].Y;
            var pts = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(ring,
                p => ArcGIS.Core.Geometry.MapPointBuilderEx.CreateMapPoint(p.X, p.Y, sr)));
            if (s > 0) pts.Reverse(); // antihorario → horario
            return ArcGIS.Core.Geometry.PolygonBuilderEx.CreatePolygon(pts, sr);
        }
    }
}
