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

        /// <param name="replace">Si es verdadero, quita del mapa y borra el ráster de la corrida anterior con el mismo nombre.</param>
        /// <param name="scale">Unidades del mapa por unidad del informe: la extensión se lleva a las coordenadas del mapa
        /// (los valores quedan por unidad² del informe).</param>
        /// <param name="rampName">Rampa de los estilos del sistema para el estiramiento (null = la de ArcGIS por defecto).</param>
        public static async Task<string> WriteAndAddAsync(DensityGrid grid, SpatialReference sr, string name, bool replace = false, double scale = 1,
                                                         string rampName = null)
        {
            grid = grid.Scaled(scale);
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
            if (replace && await RemoveExistingAsync(output)) ActionLog.Info("Ráster reemplazado", output);
            await RunToolAsync("conversion.ASCIIToRaster", asc, output, "FLOAT");
            await RunToolAsync("management.DefineProjection", output, sr);
            ActionLog.Info("Ráster creado", output);

            try { File.Delete(asc); } catch (IOException) { /* temporal: no es crítico */ }

            // 3. Capa en el mapa activo.
            var map = MapView.Active?.Map;
            if (map != null)
                await QueuedTask.Run(() =>
                {
                    var layer = LayerFactory.Instance.CreateLayer(new Uri(output), map, 0, name);
                    if (rampName != null && layer is RasterLayer rl) ColorRamps.ApplyToRaster(rl, ColorRamps.Find(rampName));
                });
            return output;
        }

        /// <summary>Quita del mapa las capas del ráster y lo borra de la geodatabase. Devuelve verdadero si existía.</summary>
        private static async Task<bool> RemoveExistingAsync(string output)
        {
            var map = MapView.Active?.Map;
            if (map != null)
            {
                await QueuedTask.Run(() =>
                {
                    var old = map.GetLayersAsFlattenedList().OfType<RasterLayer>().Where(l =>
                    {
                        try
                        {
                            var uri = l.GetPath();
                            return uri != null && string.Equals(Path.GetFullPath(uri.LocalPath), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase);
                        }
                        catch (Exception) { return false; }
                    }).ToList();
                    if (old.Count > 0) map.RemoveLayers(old);
                });
            }
            bool exists = await QueuedTask.Run(() =>
            {
                try
                {
                    using var gdb = new ArcGIS.Core.Data.Geodatabase(new ArcGIS.Core.Data.FileGeodatabaseConnectionPath(new Uri(Path.GetDirectoryName(output))));
                    using var raster = gdb.OpenDataset<ArcGIS.Core.Data.Raster.RasterDataset>(Path.GetFileName(output));
                    return true;
                }
                catch (Exception) { return false; }
            });
            if (!exists) return false;
            var values = Geoprocessing.MakeValueArray(output);
            var result = await Geoprocessing.ExecuteToolAsync("management.Delete", values, null, null, null, GPExecuteToolFlags.None);
            return !result.IsFailed;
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
