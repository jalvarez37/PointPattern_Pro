using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Exploration;
using System.Collections.Generic;
using System.Linq;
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
                    Field("Forma", FieldType.String, "Forma del cuadrante"),
                    Field("Fila", FieldType.Integer, "Fila"),
                    Field("Columna", FieldType.Integer, "Columna"),
                    Field("Observado", FieldType.Integer, "Puntos observados"),
                    Field("Esperado", FieldType.Double, "Puntos esperados (CSR)"),
                    Field("Residuo", FieldType.Double, "Residuo de Pearson"),
                    Field("Chi2", FieldType.Double, "Contribución al χ²"),
                    Field("Area", FieldType.Double, $"Área dentro de la ventana ({u}²)"),
                    Field(IntensityField, FieldType.Double, $"Intensidad observada (puntos/{u}²)"),
                    Field("Intens_esp", FieldType.Double, $"Intensidad esperada (puntos/{u}²)"),
                    Field("Fusionadas", FieldType.Integer, "Celdas del borde fusionadas"),
                };

                string output = Replace(FeatureClassName, GeometryType.Polygon, sr, fields, fc =>
                {
                    string shapeField = fc.GetDefinition().GetShapeField();
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    foreach (var q in result.Quadrats)
                    {
                        // Cada parte del cuadrante (más de una si se le fusionaron astillas) recortada a la ventana.
                        var parts = new List<Geometry>();
                        foreach (var ring in q.Parts)
                        {
                            var cell = ArcPolygons.FromRing(ring.Select(p => new PointPatterns.Geometry.Point2D(p.X * data.Scale, p.Y * data.Scale)).ToList(), sr);
                            var clipped = GeometryEngine.Instance.Intersection(data.WindowPolygon, cell, GeometryDimensionType.EsriGeometry2Dimension);
                            if (clipped != null && !clipped.IsEmpty) parts.Add(clipped);
                        }
                        var shape = (parts.Count == 1 ? parts[0] : parts.Count > 1 ? GeometryEngine.Instance.Union(parts) : null) as Polygon;
                        if (shape == null || shape.IsEmpty) continue;
                        double residual = q.PearsonResidual;
                        buffer[shapeField] = shape;
                        buffer["Forma"] = ExplorationReport.ShapeName(result.Shape);
                        buffer["Fusionadas"] = q.MergedCells;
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
