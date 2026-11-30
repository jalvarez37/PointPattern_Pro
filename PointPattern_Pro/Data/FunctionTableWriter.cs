using ArcGIS.Core.Data;
using ArcGIS.Core.Data.DDL;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Interaction;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Tabla independiente PP_Funcion_&lt;K, L, g, G, F o J&gt; en la geodatabase del proyecto, con una fila por r:
    /// la función observada con la corrección elegida, la teórica, la envolvente y las demás correcciones
    /// calculadas. Cada corrida de la misma función reemplaza su tabla, y la tabla se agrega al mapa para poder
    /// hacer gráficos nativos de ArcGIS Pro sobre ella.
    /// </summary>
    internal static class FunctionTableWriter
    {
        public static string TableName(FunctionKind kind) => "PP_Funcion_" + InteractionReport.Symbol(kind);

        private static string FieldName(EdgeCorrectionKind c) => c switch
        {
            EdgeCorrectionKind.Isotropic => "Isotropica",
            EdgeCorrectionKind.Translate => "Traslacion",
            EdgeCorrectionKind.Border => "Borde",
            EdgeCorrectionKind.ReducedSample => "BordeReducido",
            EdgeCorrectionKind.KaplanMeier => "KaplanMeier",
            _ => "SinCorreccion",
        };

        /// <param name="tableName">Nombre de la tabla; por defecto PP_Funcion_&lt;símbolo&gt;.</param>
        /// <param name="symbol">Símbolo de la función para los alias (p. ej. «L cruzada off→on»).</param>
        public static Task<string> WriteAndAddAsync(SummaryFunction f, EdgeCorrectionKind correction, EnvelopeResult envelope,
                                                    string tableName = null, string symbol = null) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current.DefaultGeodatabasePath;
                string name = tableName ?? TableName(f.Kind);
                symbol ??= InteractionReport.Symbol(f.Kind);
                string output = Path.Combine(gdbPath, name);

                var map = MapView.Active?.Map;
                if (map != null)
                {
                    var old = map.GetStandaloneTablesAsFlattenedList().Where(t => SamePath(t, output)).ToList();
                    if (old.Count > 0) map.RemoveStandaloneTables(old);
                }

                var others = f.Estimates.Keys.Where(c => c != correction).ToList();
                var fields = new List<FieldDescription>
                {
                    ResultLayers.Field("r", FieldType.Double, "Distancia r"),
                    ResultLayers.Field("Observada", FieldType.Double, $"{symbol} observada ({InteractionReport.CorrectionName(correction)})"),
                    ResultLayers.Field("Teorica", FieldType.Double, f.Kind == FunctionKind.MarkConnect ? "Teórica con marcas independientes" : "Teórica bajo CSR"),
                };
                bool mean = envelope != null && !envelope.UsesTheory;
                if (mean) fields.Add(ResultLayers.Field("MediaSim", FieldType.Double, "Media de las simulaciones (referencia)"));
                if (envelope != null)
                {
                    fields.Add(ResultLayers.Field("Inferior", FieldType.Double, "Envolvente inferior"));
                    fields.Add(ResultLayers.Field("Superior", FieldType.Double, "Envolvente superior"));
                }
                foreach (var c in others)
                    fields.Add(ResultLayers.Field(FieldName(c), FieldType.Double, "Corrección " + InteractionReport.CorrectionName(c)));

                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));
                var schema = new SchemaBuilder(gdb);
                var existing = gdb.GetDefinitions<TableDefinition>()
                    .FirstOrDefault(d => string.Equals(d.GetName(), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) schema.Delete(new TableDescription(existing));
                schema.Create(new TableDescription(name, fields));
                if (!schema.Build())
                    throw new InvalidOperationException($"No se pudo crear {name} (¿está abierta en otro mapa?):{Environment.NewLine}"
                                                        + string.Join(Environment.NewLine, schema.ErrorMessages));
                ActionLog.Info(existing != null ? "Tabla reemplazada" : "Tabla creada", output);

                var obs = f[correction];
                gdb.ApplyEdits(() =>
                {
                    using var table = gdb.OpenDataset<Table>(name);
                    using var buffer = table.CreateRowBuffer();
                    using var cursor = table.CreateInsertCursor();
                    for (int k = 0; k < f.R.Length; k++)
                    {
                        buffer["r"] = f.R[k];
                        buffer["Observada"] = Value(obs[k]);
                        buffer["Teorica"] = Value(f.Theo[k]);
                        if (mean) buffer["MediaSim"] = Value(envelope.Center[k]);
                        if (envelope != null)
                        {
                            buffer["Inferior"] = Value(envelope.Lower[k]);
                            buffer["Superior"] = Value(envelope.Upper[k]);
                        }
                        foreach (var c in others) buffer[FieldName(c)] = Value(f[c][k]);
                        cursor.Insert(buffer);
                    }
                    cursor.Flush();
                });

                if (map != null)
                    StandaloneTableFactory.Instance.CreateStandaloneTable(new Uri(output), map, 0, name);
                return output;
            });

        private static object Value(double v) => double.IsFinite(v) ? v : DBNull.Value;

        private static bool SamePath(StandaloneTable table, string path)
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
