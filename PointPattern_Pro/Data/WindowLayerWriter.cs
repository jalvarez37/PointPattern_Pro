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
    /// <summary>Ventana de estudio calculada a partir de los puntos, como PP_Ventana (reemplaza la anterior).</summary>
    internal static class WindowLayerWriter
    {
        public const string FeatureClassName = "PP_Ventana";
        private const string LayerName = "Ventana de estudio";

        public static Task<string> WriteAndAddAsync(LoadedPattern data, FeatureLayer pointLayer) =>
            QueuedTask.Run(() =>
            {
                var w = data.Pattern.Window;
                var fields = new List<FieldDescription>
                {
                    Field("Metodo", FieldType.String, "Método"),
                    Field("Area", FieldType.Double, $"Área ({data.Unit}²)"),
                    Field("Perimetro", FieldType.Double, $"Perímetro ({data.Unit})"),
                    Field("Puntos", FieldType.Integer, "Puntos"),
                    Field("Intensidad", FieldType.Double, $"Intensidad (puntos/{data.Unit}²)"),
                };

                string output = Replace(FeatureClassName, GeometryType.Polygon, data.SpatialReference, fields, fc =>
                {
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    buffer[fc.GetDefinition().GetShapeField()] = data.WindowPolygon;
                    buffer["Metodo"] = data.WindowDescription;
                    buffer["Area"] = w.Area;
                    buffer["Perimetro"] = w.Perimeter;
                    buffer["Puntos"] = data.Pattern.Count;
                    buffer["Intensidad"] = data.Pattern.Intensity;
                    cursor.Insert(buffer);
                    cursor.Flush();
                });

                var layer = AddBelow(output, LayerName, pointLayer);
                if (layer != null)
                {
                    // Solo el contorno, para no tapar las demás capas.
                    var outline = SymbolFactory.Instance.ConstructStroke(CIMColor.CreateRGBColor(0, 92, 230), 2, SimpleLineStyle.Dash);
                    var symbol = SymbolFactory.Instance.ConstructPolygonSymbol(CIMColor.NoColor(), SimpleFillStyle.Null, outline);
                    if (layer.GetRenderer() is CIMSimpleRenderer renderer)
                    {
                        renderer.Symbol = symbol.MakeSymbolReference();
                        layer.SetRenderer(renderer);
                    }
                }
                return output;
            });
    }
}
