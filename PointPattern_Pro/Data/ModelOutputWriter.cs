using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Data.DDL;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Geometry;
using PointPatterns.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;
using static PointPattern_Pro.Data.ResultLayers;

namespace PointPattern_Pro.Data
{
    /// <summary>Salidas de la fase de modelos: patrones simulados y tabla de coeficientes.</summary>
    internal static class ModelOutputWriter
    {
        public const string SimulationName = "PP_Simulacion";
        public const string CoefficientTable = "PP_Modelo_Coeficientes";

        /// <summary>
        /// Patrones simulados del modelo como PP_Simulacion (reemplaza la anterior): un punto por entidad, con el
        /// número de simulación y, en el modelo multitipo, el tipo. Con varias simulaciones, la capa se muestra
        /// filtrada a la primera (cambie la consulta de definición para ver otra). La capa se agrega encima de la capa de
        /// puntos (debajo quedaba tapada por los puntos observados) y su nombre dice qué modelo se simuló.
        /// </summary>
        /// <param name="description">Modelo simulado, para el nombre de la capa (p. ej. «Poisson inhomogéneo ~ elev»).</param>
        public static Task<string> WriteSimulationsAsync(IReadOnlyList<(List<Point2D> Points, List<int> Marks)> sims, string[] types,
                                                         SpatialReference sr, FeatureLayer pointLayer, int seed, double scale,
                                                         string description) =>
            QueuedTask.Run(() =>
            {
                var fields = new List<FieldDescription>
                {
                    Field("Simulacion", FieldType.Integer, "Número de simulación"),
                    Field("Semilla", FieldType.Integer, "Semilla de la corrida"),
                };
                if (types != null) fields.Add(new FieldDescription("Tipo", FieldType.String) { Length = 255, AliasName = "Tipo (marca)" });

                string output = Replace(SimulationName, GeometryType.Point, sr, fields, fc =>
                {
                    string shapeField = fc.GetDefinition().GetShapeField();
                    using var buffer = fc.CreateRowBuffer();
                    using var cursor = fc.CreateInsertCursor();
                    for (int s = 0; s < sims.Count; s++)
                    {
                        var (pts, marks) = sims[s];
                        for (int i = 0; i < pts.Count; i++)
                        {
                            buffer[shapeField] = MapPointBuilderEx.CreateMapPoint(pts[i].X * scale, pts[i].Y * scale, sr);
                            buffer["Simulacion"] = s + 1;
                            buffer["Semilla"] = seed;
                            if (types != null) buffer["Tipo"] = types[marks[i]];
                            cursor.Insert(buffer);
                        }
                    }
                    cursor.Flush();
                });

                var layer = AddAbove(output, SimulationLayerName(description, sims.Count), pointLayer);
                if (layer != null)
                {
                    var symbol = SymbolFactory.Instance.ConstructPointSymbol(CIMColor.CreateRGBColor(230, 120, 0), 5, SimpleMarkerStyle.Circle);
                    if (types != null)
                    {
                        try
                        {
                            var def = new UniqueValueRendererDefinition(new List<string> { "Tipo" }, symbol.MakeSymbolReference());
                            layer.SetRenderer(layer.CreateRenderer(def));
                        }
                        catch (Exception) { /* se deja el símbolo por defecto */ }
                    }
                    else
                    {
                        var renderer = layer.GetRenderer() as CIMSimpleRenderer;
                        if (renderer != null)
                        {
                            renderer.Symbol = symbol.MakeSymbolReference();
                            layer.SetRenderer(renderer);
                        }
                    }
                    if (sims.Count > 1) layer.SetDefinitionQuery("Simulacion = 1");
                }
                return output;
            });

        /// <summary>Nombre de la capa simulada: «Simulación: modelo» y, con varias, cuál se muestra.</summary>
        internal static string SimulationLayerName(string description, int count)
        {
            string name = string.IsNullOrWhiteSpace(description) ? "Patrón simulado del modelo" : "Simulación: " + description.Trim();
            if (name.Length > 120) name = name.Substring(0, 117) + "…";
            return count > 1 ? $"{name} (1 de {count})" : name;
        }

        /// <summary>Tabla PP_Modelo_Coeficientes (se reemplaza en cada ajuste) con los coeficientes y su lectura.</summary>
        public static Task<string> WriteCoefficientsAsync(PoissonFitSummary s) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current.DefaultGeodatabasePath;
                string name = CoefficientTable;
                string output = Path.Combine(gdbPath, name);
                var map = MapView.Active?.Map;
                if (map != null)
                {
                    var old = map.GetStandaloneTablesAsFlattenedList().Where(t =>
                    {
                        try { return string.Equals(Path.GetFullPath(t.GetPath().LocalPath), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase); }
                        catch (Exception) { return false; }
                    }).ToList();
                    if (old.Count > 0) map.RemoveStandaloneTables(old);
                }
                var fields = new List<FieldDescription>
                {
                    new FieldDescription("Termino", FieldType.String) { Length = 255, AliasName = "Término" },
                    Field("Beta", FieldType.Double, "Coeficiente β (escala log)"),
                    Field("EE", FieldType.Double, "Error estándar"),
                    Field("Z", FieldType.Double, "z de Wald"),
                    Field("P", FieldType.Double, "Valor p"),
                    Field("ExpBeta", FieldType.Double, "e^β (factor sobre la intensidad)"),
                    Field("ExpInferior", FieldType.Double, "e^β, límite inferior IC 95 %"),
                    Field("ExpSuperior", FieldType.Double, "e^β, límite superior IC 95 %"),
                    new FieldDescription("Formula", FieldType.String) { Length = 1024, AliasName = "Fórmula del modelo" },
                    Field("AIC", FieldType.Double, "AIC del modelo"),
                    Field("LogL", FieldType.Double, "Log-verosimilitud (o pseudoverosimilitud, en Gibbs) del modelo"),
                    Field("BetaXYOriginal", FieldType.Double, "β con X, Y originales (como spatstat; igual a β sin tendencia x, y)"),
                };
                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
                var schema = new SchemaBuilder(gdb);
                var existing = gdb.GetDefinitions<TableDefinition>().FirstOrDefault(d => string.Equals(d.GetName(), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) schema.Delete(new TableDescription(existing));
                schema.Create(new TableDescription(name, fields));
                if (!schema.Build())
                    throw new InvalidOperationException($"No se pudo crear {name}:{Environment.NewLine}" + string.Join(Environment.NewLine, schema.ErrorMessages));
                ActionLog.Info(existing != null ? "Tabla reemplazada" : "Tabla creada", output);
                gdb.ApplyEdits(() =>
                {
                    using var table = gdb.OpenDataset<Table>(name);
                    using var buffer = table.CreateRowBuffer();
                    using var cursor = table.CreateInsertCursor();
                    string formula = s.Interaction == null ? s.Formula : $"{s.Formula}; interacción: {s.Interaction}";
                    if (s.TrendFrame is { } f)
                    {
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        formula += $"; x = (X - {f.X0.ToString("G10", inv)}) / {f.Scale.ToString("G10", inv)}, y = (Y - {f.Y0.ToString("G10", inv)}) / {f.Scale.ToString("G10", inv)}";
                    }
                    for (int i = 0; i < s.Coefficients.Length; i++)
                    {
                        var c = s.Coefficients[i];
                        buffer["Termino"] = c.Name;
                        buffer["Beta"] = V(c.Estimate);
                        buffer["EE"] = V(c.StdError);
                        buffer["Z"] = V(c.Z);
                        buffer["P"] = V(c.PValue);
                        buffer["ExpBeta"] = V(c.Ratio);
                        buffer["ExpInferior"] = V(Math.Exp(c.Lower));
                        buffer["ExpSuperior"] = V(Math.Exp(c.Upper));
                        buffer["Formula"] = formula;
                        buffer["BetaXYOriginal"] = V(s.OriginalCoefficients?[i].Estimate ?? c.Estimate);
                        buffer["AIC"] = V(s.Aic);
                        buffer["LogL"] = V(s.LogLikelihood);
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });
                if (map != null) StandaloneTableFactory.Instance.CreateStandaloneTable(new Uri(output), map, 0, name);
                return output;
            });

        public const string ClusterTable = "PP_Modelo_Cox";

        /// <summary>Parámetros de un modelo de Cox como tabla PP_Modelo_Cox (reemplaza la anterior).</summary>
        public static Task<string> WriteClusterParametersAsync(string model, ClusterFitSummary s, IReadOnlyList<(string Name, double Value, string Description)> rows) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current.DefaultGeodatabasePath;
                string name = ClusterTable;
                string output = Path.Combine(gdbPath, name);
                var map = MapView.Active?.Map;
                if (map != null)
                {
                    var old = map.GetStandaloneTablesAsFlattenedList().Where(t =>
                    {
                        try { return string.Equals(Path.GetFullPath(t.GetPath().LocalPath), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase); }
                        catch (Exception) { return false; }
                    }).ToList();
                    if (old.Count > 0) map.RemoveStandaloneTables(old);
                }
                var fields = new List<FieldDescription>
                {
                    new FieldDescription("Parametro", FieldType.String) { Length = 64, AliasName = "Parámetro" },
                    Field("Valor", FieldType.Double, "Valor estimado"),
                    new FieldDescription("Descripcion", FieldType.String) { Length = 255, AliasName = "Descripción" },
                    new FieldDescription("Modelo", FieldType.String) { Length = 255, AliasName = "Modelo" },
                    new FieldDescription("Formula", FieldType.String) { Length = 1024, AliasName = "Tendencia" },
                    Field("Contraste", FieldType.Double, "Valor del contraste mínimo"),
                };
                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
                var schema = new SchemaBuilder(gdb);
                var existing = gdb.GetDefinitions<TableDefinition>().FirstOrDefault(d => string.Equals(d.GetName(), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) schema.Delete(new TableDescription(existing));
                schema.Create(new TableDescription(name, fields));
                if (!schema.Build())
                    throw new InvalidOperationException($"No se pudo crear {name}:{Environment.NewLine}" + string.Join(Environment.NewLine, schema.ErrorMessages));
                ActionLog.Info(existing != null ? "Tabla reemplazada" : "Tabla creada", output);
                gdb.ApplyEdits(() =>
                {
                    using var table = gdb.OpenDataset<Table>(name);
                    using var buffer = table.CreateRowBuffer();
                    using var cursor = table.CreateInsertCursor();
                    foreach (var (n, v, d) in rows)
                    {
                        buffer["Parametro"] = n;
                        buffer["Valor"] = V(v);
                        buffer["Descripcion"] = d;
                        buffer["Modelo"] = model;
                        buffer["Formula"] = s.Formula;
                        buffer["Contraste"] = V(s.Contrast);
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });
                if (map != null) StandaloneTableFactory.Instance.CreateStandaloneTable(new Uri(output), map, 0, name);
                return output;
            });

        private static object V(double v) => double.IsFinite(v) ? v : DBNull.Value;
    }
}
