using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Data.DDL;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Exploration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Guarda los cuadrantes del test con sus estadísticas como clase de entidad en la geodatabase del
    /// proyecto y la agrega al mapa con colores graduados por intensidad observada. Si ya existía
    /// (de una corrida anterior), la capa y la clase de entidad se reemplazan.
    /// </summary>
    internal static class QuadratLayerWriter
    {
        public const string FeatureClassName = "PP_Cuadrantes";
        private const string LayerName = "Cuadrantes (intensidad observada)";
        private const string IntensityField = "Intensidad";

        public static Task<string> WriteAndAddAsync(QuadratTestResult result, LoadedPattern data, FeatureLayer pointLayer) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current.DefaultGeodatabasePath;
                string output = Path.Combine(gdbPath, FeatureClassName);
                var map = MapView.Active?.Map;

                // 1. Quitar del mapa la capa de la corrida anterior (si no, la clase de entidad queda bloqueada).
                if (map != null)
                {
                    var old = map.GetLayersAsFlattenedList().OfType<FeatureLayer>()
                        .Where(l => SamePath(l, output)).ToList();
                    if (old.Count > 0) map.RemoveLayers(old);
                }

                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
                var sr = data.SpatialReference;

                // 2. Volver a crear la clase de entidad.
                var schema = new SchemaBuilder(gdb);
                var existing = gdb.GetDefinitions<FeatureClassDefinition>()
                    .FirstOrDefault(d => string.Equals(d.GetName(), FeatureClassName, StringComparison.OrdinalIgnoreCase));
                if (existing != null) schema.Delete(new FeatureClassDescription(existing));

                string u = data.Unit;
                var fields = new List<FieldDescription>
                {
                    Field("Fila", FieldType.Integer, "Fila"),
                    Field("Columna", FieldType.Integer, "Columna"),
                    Field("Observado", FieldType.Integer, "Puntos observados"),
                    Field("Esperado", FieldType.Double, "Puntos esperados (CSR)"),
                    Field("Residuo", FieldType.Double, "Residuo de Pearson"),
                    Field("Chi2", FieldType.Double, "Contribución al χ²"),
                    Field("Area", FieldType.Double, $"Área dentro de la ventana ({u}²)"),
                    Field(IntensityField, FieldType.Double, $"Intensidad observada (puntos/{u}²)"),
                    Field("Intens_esp", FieldType.Double, $"Intensidad esperada (puntos/{u}²)"),
                };
                schema.Create(new FeatureClassDescription(FeatureClassName, fields, new ShapeDescription(GeometryType.Polygon, sr)));
                if (!schema.Build())
                    throw new InvalidOperationException(
                        $"No se pudo crear {FeatureClassName} (¿está abierta en otro mapa?):{Environment.NewLine}"
                        + string.Join(Environment.NewLine, schema.ErrorMessages));

                // 3. Un polígono por cuadrante, recortado a la ventana de estudio.
                gdb.ApplyEdits(() =>
                {
                    using var fc = gdb.OpenDataset<FeatureClass>(FeatureClassName);
                    string shapeField = fc.GetDefinition().GetShapeField();
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    foreach (var q in result.Quadrats)
                    {
                        var e = EnvelopeBuilderEx.CreateEnvelope(q.Bounds.MinX, q.Bounds.MinY, q.Bounds.MaxX, q.Bounds.MaxY, sr);
                        var shape = GeometryEngine.Instance.Clip(data.WindowPolygon, e) as Polygon;
                        if (shape == null || shape.IsEmpty) shape = PolygonBuilderEx.CreatePolygon(e, sr);
                        double residual = q.PearsonResidual;
                        buffer[shapeField] = shape;
                        buffer["Fila"] = q.Row + 1;
                        buffer["Columna"] = q.Column + 1;
                        buffer["Observado"] = q.Observed;
                        buffer["Esperado"] = q.Expected;
                        buffer["Residuo"] = residual;
                        buffer["Chi2"] = residual * residual;
                        buffer["Area"] = q.Area;
                        buffer[IntensityField] = q.Observed / q.Area;
                        buffer["Intens_esp"] = q.Expected / q.Area;
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });

                // 4. Capa en el mapa, justo debajo de la capa de puntos, con colores graduados.
                if (map != null)
                {
                    var layer = LayerFactory.Instance.CreateLayer(new Uri(output), map, 0, LayerName) as FeatureLayer;
                    if (layer != null)
                    {
                        int index = pointLayer == null ? -1 : map.Layers.IndexOf(pointLayer);
                        if (index >= 0) map.MoveLayer(layer, Math.Min(index + 1, map.Layers.Count - 1));
                        layer.SetTransparency(25);
                        ApplyRenderer(layer, result.Quadrats.Count);
                    }
                }
                return output;
            });

        private static FieldDescription Field(string name, FieldType type, string alias) =>
            new FieldDescription(name, type) { AliasName = alias };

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

        private static void ApplyRenderer(FeatureLayer layer, int quadrats)
        {
            var ramp = new CIMLinearContinuousColorRamp
            {
                FromColor = CIMColor.CreateRGBColor(255, 255, 178),
                ToColor = CIMColor.CreateRGBColor(189, 0, 38),
                ColorSpace = new CIMICCColorSpace { URL = "Default RGB" },
            };
            var outline = SymbolFactory.Instance.ConstructStroke(CIMColor.CreateRGBColor(110, 110, 110), 0.4);
            var template = SymbolFactory.Instance.ConstructPolygonSymbol(CIMColor.CreateRGBColor(255, 255, 255), SimpleFillStyle.Solid, outline);
            var definition = new GraduatedColorsRendererDefinition
            {
                ClassificationField = IntensityField,
                ClassificationMethod = ClassificationMethod.NaturalBreaks,
                BreakCount = Math.Max(2, Math.Min(5, quadrats)),
                ColorRamp = ramp,
                SymbolTemplate = template.MakeSymbolReference(),
            };
            try
            {
                layer.SetRenderer(layer.CreateRenderer(definition));
            }
            catch (Exception)
            {
                // Todos los cuadrantes con la misma intensidad: se deja el símbolo único por defecto.
            }
        }
    }
}
