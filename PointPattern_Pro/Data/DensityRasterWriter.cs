using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Core.Geoprocessing;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Exploration;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PointPattern_Pro.Data
{
    /// <summary>Guarda una superficie de densidad como ráster en la geodatabase del proyecto y la agrega al mapa.</summary>
    internal static class DensityRasterWriter
    {
        private const double NoData = -9999;

        public static async Task<string> WriteAndAddAsync(DensityGrid grid, SpatialReference sr, string name)
        {
            if (Math.Abs(grid.CellWidth - grid.CellHeight) > 1e-9 * grid.CellWidth)
                throw new InvalidOperationException("El ráster necesita celdas cuadradas.");

            // 1. Grilla ASCII de Esri en una carpeta temporal (la fila superior va primero).
            string folder = Path.Combine(Path.GetTempPath(), "PointPattern_Pro");
            Directory.CreateDirectory(folder);
            string asc = Path.Combine(folder, name + ".asc");
            var inv = CultureInfo.InvariantCulture;
            using (var w = new StreamWriter(asc, false, new UTF8Encoding(false)))
            {
                w.WriteLine($"ncols {grid.Columns}");
                w.WriteLine($"nrows {grid.Rows}");
                w.WriteLine("xllcorner " + grid.Extent.MinX.ToString("R", inv));
                w.WriteLine("yllcorner " + grid.Extent.MinY.ToString("R", inv));
                w.WriteLine("cellsize " + grid.CellWidth.ToString("R", inv));
                w.WriteLine("NODATA_value " + NoData.ToString(inv));
                var line = new StringBuilder();
                for (int r = grid.Rows - 1; r >= 0; r--)
                {
                    line.Clear();
                    for (int c = 0; c < grid.Columns; c++)
                    {
                        if (c > 0) line.Append(' ');
                        double v = grid[c, r];
                        line.Append(double.IsNaN(v) ? NoData.ToString(inv) : v.ToString("G9", inv));
                    }
                    w.WriteLine(line.ToString());
                }
            }

            // 2. Conversión a ráster de geodatabase y definición de la proyección.
            string gdb = Project.Current.DefaultGeodatabasePath;
            string output = Path.Combine(gdb, name);
            await RunToolAsync("conversion.ASCIIToRaster", asc, output, "FLOAT");
            await RunToolAsync("management.DefineProjection", output, sr);
            ActionLog.Info("Ráster creado", output);

            try { File.Delete(asc); } catch (IOException) { /* temporal: no es crítico */ }

            // 3. Capa en el mapa activo.
            var map = MapView.Active?.Map;
            if (map != null)
                await QueuedTask.Run(() => LayerFactory.Instance.CreateLayer(new Uri(output), map, 0, name));
            return output;
        }

        private static async Task RunToolAsync(string tool, params object[] args)
        {
            var values = Geoprocessing.MakeValueArray(args);
            var result = await Geoprocessing.ExecuteToolAsync(tool, values, null, null, null, GPExecuteToolFlags.None);
            if (result.IsFailed)
            {
                string messages = string.Join(Environment.NewLine, result.Messages.Select(m => m.Text));
                throw new InvalidOperationException($"Falló {tool}:{Environment.NewLine}{messages}");
            }
        }
    }
}
