using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Exploration;
using System.Collections.Generic;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;
using static PointPattern_Pro.Data.ResultLayers;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Guarda los cuadrantes del test con sus estadísticas como PP_Cuadrantes, recortados a la ventana,
    /// y los agrega al mapa con colores graduados por intensidad observada (reemplaza la corrida anterior).
    /// </summary>
    internal static class QuadratLayerWriter
    {
        public const string FeatureClassName = "PP_Cuadrantes";
        private const string LayerName = "Cuadrantes (intensidad observada)";
        private const string IntensityField = "Intensidad";

        public static Task<string> WriteAndAddAsync(QuadratTestResult result, LoadedPattern data, FeatureLayer pointLayer) =>
            QueuedTask.Run(() =>
            {
                var sr = data.SpatialReference;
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

                string output = Replace(FeatureClassName, GeometryType.Polygon, sr, fields, fc =>
                {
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

                var layer = AddBelow(output, LayerName, pointLayer);
                if (layer != null)
                {
                    layer.SetTransparency(25);
                    var outline = SymbolFactory.Instance.ConstructStroke(CIMColor.CreateRGBColor(110, 110, 110), 0.4);
                    var template = SymbolFactory.Instance.ConstructPolygonSymbol(CIMColor.CreateRGBColor(255, 255, 255), SimpleFillStyle.Solid, outline);
                    ApplyGraduatedColors(layer, IntensityField, result.Quadrats.Count, template.MakeSymbolReference());
                }
                return output;
            });
    }
}
