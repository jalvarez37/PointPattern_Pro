using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using System.Collections.Generic;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;
using static PointPattern_Pro.Data.ResultLayers;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Una línea por punto, hasta su vecino más cercano, guardada como PP_VecinoCercano y coloreada por
    /// distancia. Cada corrida reemplaza la anterior.
    /// </summary>
    internal static class NearestNeighbourLayerWriter
    {
        public const string FeatureClassName = "PP_VecinoCercano";
        private const string LayerName = "Vecino más cercano (distancia)";
        private const string DistanceField = "Distancia";

        public static Task<string> WriteAndAddAsync(LoadedPattern data, int[] neighbour, double[] distance, FeatureLayer pointLayer) =>
            QueuedTask.Run(() =>
            {
                var sr = data.SpatialReference;
                var pts = data.Pattern.Points;
                double s = data.Scale;
                var fields = new List<FieldDescription>
                {
                    Field("Punto", FieldType.Integer, "Punto (orden de lectura)"),
                    Field("Vecino", FieldType.Integer, "Vecino más cercano (orden de lectura)"),
                    Field(DistanceField, FieldType.Double, $"Distancia al vecino más cercano ({data.Unit})"),
                    Field("Reciproco", FieldType.SmallInteger, "Vecinos recíprocos (1 = sí)"),
                };

                string output = Replace(FeatureClassName, GeometryType.Polyline, sr, fields, fc =>
                {
                    string shapeField = fc.GetDefinition().GetShapeField();
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    for (int i = 0; i < pts.Count; i++)
                    {
                        int j = neighbour[i];
                        if (j < 0) continue;
                        var line = PolylineBuilderEx.CreatePolyline(new[]
                        {
                            MapPointBuilderEx.CreateMapPoint(pts[i].X * s, pts[i].Y * s, sr),
                            MapPointBuilderEx.CreateMapPoint(pts[j].X * s, pts[j].Y * s, sr),
                        }, sr);
                        buffer[shapeField] = line;
                        buffer["Punto"] = i + 1;
                        buffer["Vecino"] = j + 1;
                        buffer[DistanceField] = distance[i];
                        buffer["Reciproco"] = (short)(neighbour[j] == i ? 1 : 0);
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });

                var layer = AddBelow(output, LayerName, pointLayer);
                if (layer != null)
                {
                    var template = SymbolFactory.Instance.ConstructLineSymbol(CIMColor.CreateRGBColor(200, 0, 0), 1.5, SimpleLineStyle.Solid);
                    // «Cold to Hot Diverging» invertida: rojo para las distancias más cortas, azul para las más largas.
                    ApplyGraduatedColors(layer, DistanceField, pts.Count, template.MakeSymbolReference(),
                                         ColorRamps.Find(ColorRamps.ColdToHot, inverted: true));
                }
                return output;
            });
    }
}
