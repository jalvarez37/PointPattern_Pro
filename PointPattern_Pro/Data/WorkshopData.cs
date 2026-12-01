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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;
using Point2D = PointPatterns.Geometry.Point2D;
using Window = PointPatterns.Geometry.Window;
using static PointPattern_Pro.Data.ResultLayers;

namespace PointPattern_Pro.Data
{
    /// <summary>Una tesela poligonal: etiqueta, su forma en el mapa (ya recortada a la ventana) y la ventana del núcleo.</summary>
    internal sealed record PolygonTile(string Label, Polygon Shape, Window Tile);

    /// <summary>Lectura y escritura de las herramientas del taller: teselas (PP_Teselas) y la tabla PP_ANN_k.</summary>
    internal static class WorkshopData
    {
        public const string TessellationClass = "PP_Teselas";
        public const string AnnTable = "PP_ANN_k";
        public const string EachPolygon = "(cada polígono por separado)";

        /// <summary>Campos de una capa de polígonos que sirven para agrupar teselas.</summary>
        public static List<string> GroupFields(FeatureLayer layer)
        {
            if (layer == null) return new List<string>();
            return layer.GetFieldDescriptions()
                .Where(f => f.Type is FieldType.String or FieldType.Integer or FieldType.SmallInteger or FieldType.BigInteger
                                   or FieldType.Double or FieldType.Single)
                .Select(f => f.Name).ToList();
        }

        /// <summary>
        /// Teselas a partir de una capa de polígonos: cada entidad se recorta a la ventana y las que comparten el valor
        /// del campo se unen. Llamar dentro de QueuedTask.Run.
        /// </summary>
        public static List<PolygonTile> ReadPolygonTiles(FeatureLayer layer, string field, LoadedPattern data)
        {
            var sr = data.SpatialReference;
            var groups = new Dictionary<string, List<Geometry>>(StringComparer.Ordinal);
            var order = new List<string>();
            using (var cursor = layer.Search())
            {
                int idx = string.IsNullOrEmpty(field) ? -1 : cursor.FindField(field);
                if (!string.IsNullOrEmpty(field) && idx < 0) throw new InvalidOperationException($"La capa «{layer.Name}» no tiene el campo «{field}».");
                while (cursor.MoveNext())
                {
                    using var feature = cursor.Current as Feature;
                    var shape = feature?.GetShape();
                    if (shape == null || shape.IsEmpty) continue;
                    if (shape.SpatialReference != null && !shape.SpatialReference.IsEqual(sr))
                        shape = GeometryEngine.Instance.Project(shape, sr);
                    var clipped = GeometryEngine.Instance.Intersection(data.WindowPolygon, shape, GeometryDimensionType.EsriGeometry2Dimension);
                    if (clipped == null || clipped.IsEmpty) continue;
                    string label;
                    if (idx < 0) label = "Polígono " + feature.GetObjectID().ToString(CultureInfo.InvariantCulture);
                    else
                    {
                        object raw = feature[idx];
                        label = raw == null || raw is DBNull ? "(nulo)"
                              : raw is IFormattable f ? f.ToString(null, CultureInfo.CurrentCulture) : raw.ToString();
                    }
                    if (!groups.TryGetValue(label, out var list)) { groups[label] = list = new List<Geometry>(); order.Add(label); }
                    list.Add(clipped);
                }
            }
            if (groups.Count == 0) throw new InvalidOperationException($"Ningún polígono de «{layer.Name}» se superpone con la ventana de estudio.");
            var tiles = new List<PolygonTile>();
            foreach (string label in order)
            {
                var parts = groups[label];
                var union = (parts.Count == 1 ? parts[0] : GeometryEngine.Instance.Union(parts)) as Polygon;
                if (union == null || union.IsEmpty || !(union.Area > 0)) continue;
                if (union.HasCurves)
                    union = (Polygon)GeometryEngine.Instance.DensifyByDeviation(union, Math.Max(union.Extent.Width, union.Extent.Height) / 10000.0);
                double k = 1 / data.Scale;
                var rings = union.Parts
                    .Select(part => part.Select(seg => new Point2D(seg.StartPoint.X * k, seg.StartPoint.Y * k)).ToList())
                    .Where(r => r.Count >= 3).ToList();
                if (rings.Count == 0) continue;
                tiles.Add(new PolygonTile(label, union, Window.FromRings(rings)));
            }
            return tiles;
        }

        /// <summary>Polígono del mapa para una clase de píxeles (anillos del núcleo en unidades del informe).</summary>
        private static Polygon ClassPolygon(PixelClassification cls, int k, SpatialReference sr, double scale)
        {
            var rings = cls.Rings(k);
            if (rings.Count == 0) return null;
            var builder = new PolygonBuilderEx(sr);
            foreach (var ring in rings)
                builder.AddPart(ring.Select(p => MapPointBuilderEx.CreateMapPoint(p.X * scale, p.Y * scale, sr)).ToList());
            var poly = builder.ToGeometry();
            return GeometryEngine.Instance.SimplifyAsFeature(poly) as Polygon ?? poly;
        }

        /// <summary>
        /// Guarda PP_Teselas (una entidad por tesela con conteo, área, intensidad, esperado y residuo) y la agrega al mapa
        /// con colores graduados por intensidad. Reemplaza la corrida anterior.
        /// </summary>
        public static Task<string> WriteTessellationAsync(TessellationTestResult result, LoadedPattern data, FeatureLayer pointLayer,
                                                         PixelClassification classes, IReadOnlyList<PolygonTile> tiles, string covariate) =>
            QueuedTask.Run(() =>
            {
                var sr = data.SpatialReference;
                string u = data.Unit;
                var fields = new List<FieldDescription>
                {
                    Field("Tesela", FieldType.String, "Tesela (clase o valor del campo)"),
                    Field("Covariable", FieldType.String, "Covariable"),
                    Field("Desde", FieldType.Double, "Corte inferior de la clase"),
                    Field("Hasta", FieldType.Double, "Corte superior de la clase"),
                    Field("Observado", FieldType.Integer, "Puntos observados"),
                    Field("Area", FieldType.Double, $"Área dentro de la ventana ({u}²)"),
                    Field("Intensidad", FieldType.Double, $"Intensidad observada (puntos/{u}²)"),
                    Field("Esperado", FieldType.Double, "Puntos esperados (CSR)"),
                    Field("Residuo", FieldType.Double, "Residuo de Pearson"),
                };
                string output = Replace(TessellationClass, GeometryType.Polygon, sr, fields, fc =>
                {
                    string shapeField = fc.GetDefinition().GetShapeField();
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    foreach (var t in result.Tiles)
                    {
                        Polygon shape = null;
                        double from = double.NaN, to = double.NaN;
                        if (classes != null)
                        {
                            int k = Array.IndexOf(classes.Labels, t.Label);
                            if (k < 0) continue;
                            shape = ClassPolygon(classes, k, sr, data.Scale);
                            from = classes.Breaks[k];
                            to = classes.Breaks[k + 1];
                        }
                        else shape = tiles?.FirstOrDefault(p => p.Label == t.Label)?.Shape;
                        if (shape == null || shape.IsEmpty) continue;
                        buffer[shapeField] = shape;
                        buffer["Tesela"] = t.Label.Length > 250 ? t.Label[..250] : t.Label;
                        buffer["Covariable"] = covariate.Length > 250 ? covariate[..250] : covariate;
                        buffer["Desde"] = double.IsFinite(from) ? from : DBNull.Value;
                        buffer["Hasta"] = double.IsFinite(to) ? to : DBNull.Value;
                        buffer["Observado"] = t.Count;
                        buffer["Area"] = t.Area;
                        buffer["Intensidad"] = t.Intensity;
                        buffer["Esperado"] = t.Expected;
                        buffer["Residuo"] = t.PearsonResidual;
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });
                var layer = AddBelow(output, "Teselas (intensidad por clase)", pointLayer);
                if (layer != null)
                {
                    layer.SetTransparency(30);
                    var outline = SymbolFactory.Instance.ConstructStroke(CIMColor.CreateRGBColor(110, 110, 110), 0.4);
                    var template = SymbolFactory.Instance.ConstructPolygonSymbol(CIMColor.CreateRGBColor(255, 255, 255), SimpleFillStyle.Solid, outline);
                    ApplyGraduatedColors(layer, "Intensidad", result.Tiles.Count, template.MakeSymbolReference());
                }
                return output;
            });

        /// <summary>Tabla PP_ANN_k: una fila por orden k con ANN observada, la esperada bajo CSR y su razón.</summary>
        public static Task<string> WriteAnnTableAsync(AnnCurve c, string unit) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current.DefaultGeodatabasePath;
                string output = Path.Combine(gdbPath, AnnTable);
                var map = MapView.Active?.Map;
                if (map != null)
                {
                    var old = map.GetStandaloneTablesAsFlattenedList().Where(t => SameTable(t, output)).ToList();
                    if (old.Count > 0) map.RemoveStandaloneTables(old);
                }
                var fields = new List<FieldDescription>
                {
                    Field("k", FieldType.Integer, "Orden del vecino k"),
                    Field("ANN", FieldType.Double, $"Distancia media al k-ésimo vecino ({unit})"),
                    Field("CSR", FieldType.Double, $"Esperada bajo CSR sin borde ({unit})"),
                    Field("Razon", FieldType.Double, "ANN / CSR"),
                };
                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
                var schema = new SchemaBuilder(gdb);
                var existing = gdb.GetDefinitions<TableDefinition>()
                    .FirstOrDefault(d => string.Equals(d.GetName(), AnnTable, StringComparison.OrdinalIgnoreCase));
                if (existing != null) schema.Delete(new TableDescription(existing));
                schema.Create(new TableDescription(AnnTable, fields));
                if (!schema.Build())
                    throw new InvalidOperationException($"No se pudo crear {AnnTable}:{Environment.NewLine}" + string.Join(Environment.NewLine, schema.ErrorMessages));
                gdb.ApplyEdits(() =>
                {
                    using var table = gdb.OpenDataset<Table>(AnnTable);
                    using var buffer = table.CreateRowBuffer();
                    using var cursor = table.CreateInsertCursor();
                    for (int i = 0; i < c.K.Length; i++)
                    {
                        buffer["k"] = c.K[i];
                        buffer["ANN"] = c.Observed[i];
                        buffer["CSR"] = c.ExpectedCsr[i];
                        buffer["Razon"] = c.Ratio(c.K[i]);
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });
                ActionLog.Info(existing != null ? "Tabla reemplazada" : "Tabla creada", output);
                if (map != null) StandaloneTableFactory.Instance.CreateStandaloneTable(new Uri(output), map, 0, AnnTable);
                return output;
            });

        private static bool SameTable(StandaloneTable table, string path)
        {
            try
            {
                var uri = table.GetPath();
                return uri != null && string.Equals(Path.GetFullPath(uri.LocalPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
