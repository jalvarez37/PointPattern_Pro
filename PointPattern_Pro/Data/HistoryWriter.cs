using ArcGIS.Core.Data;
using ArcGIS.Core.Data.DDL;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FieldDescription = ArcGIS.Core.Data.DDL.FieldDescription;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Historial de corridas en la tabla PP_Historial de la geodatabase del proyecto: una fila por análisis con
    /// fecha, capas, parámetros, informe completo y capa o ráster de salida. A diferencia de las capas de
    /// resultados, el historial no se reemplaza: se acumula.
    /// </summary>
    internal static class HistoryWriter
    {
        public const string TableName = "PP_Historial";
        private const int TextLength = 1_000_000;

        public static Task AppendAsync(string analysis, LoadedPattern data, string parameters, string report, string output) =>
            QueuedTask.Run(() =>
            {
                string gdbPath = Project.Current?.DefaultGeodatabasePath;
                if (string.IsNullOrEmpty(gdbPath)) return;
                using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(gdbPath)));

                bool exists = gdb.GetDefinitions<TableDefinition>()
                    .Any(d => string.Equals(d.GetName(), TableName, StringComparison.OrdinalIgnoreCase));
                if (!exists)
                {
                    var fields = new List<FieldDescription>
                    {
                        new FieldDescription("Fecha", FieldType.Date) { AliasName = "Fecha y hora" },
                        Text("Analisis", 64, "Análisis"),
                        Text("Capa", 255, "Capa de puntos"),
                        Text("Ventana", 255, "Ventana de estudio"),
                        new FieldDescription("Puntos", FieldType.Integer) { AliasName = "Puntos analizados" },
                        Text("Parametros", 4000, "Parámetros"),
                        Text("Salida", 1024, "Capa o ráster de salida"),
                        Text("Informe", TextLength, "Informe de resultados"),
                    };
                    var schema = new SchemaBuilder(gdb);
                    schema.Create(new TableDescription(TableName, fields));
                    if (!schema.Build())
                        throw new InvalidOperationException("No se pudo crear " + TableName + ": " + string.Join("; ", schema.ErrorMessages));
                }

                gdb.ApplyEdits(() =>
                {
                    using var table = gdb.OpenDataset<Table>(TableName);
                    using var buffer = table.CreateRowBuffer();
                    using var cursor = table.CreateInsertCursor();
                    buffer["Fecha"] = DateTime.Now;
                    buffer["Analisis"] = Cut(analysis, 64);
                    buffer["Capa"] = Cut(data?.PointLayerName, 255);
                    buffer["Ventana"] = Cut(data?.WindowDescription, 255);
                    buffer["Puntos"] = data?.Pattern.Count ?? 0;
                    buffer["Parametros"] = Cut(parameters, 4000);
                    buffer["Salida"] = Cut(output, 1024);
                    buffer["Informe"] = Cut(report, TextLength);
                    cursor.Insert(buffer);
                    cursor.Flush();
                    ActionLog.Info("Historial", $"{analysis} agregado a {TableName}");
                });
            });

        private static FieldDescription Text(string name, int length, string alias) =>
            new FieldDescription(name, FieldType.String) { Length = length, AliasName = alias };

        private static string Cut(string s, int max) => s == null ? null : s.Length <= max ? s : s.Substring(0, max);
    }
}
