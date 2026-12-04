using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Core.Data.Raster;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Core.Geoprocessing;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPatterns.Geometry;
using PointPatterns.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Envelope = PointPatterns.Geometry.Envelope;
using Window = PointPatterns.Geometry.Window;

namespace PointPattern_Pro.Data
{
    /// <summary>Convierte capas del mapa en covariables del núcleo (rásteres y distancias a entidades).</summary>
    internal static class CovariateLoader
    {
        /// <summary>Máximo de píxeles que se leen de un ráster (dentro de la extensión de la ventana).</summary>
        private const long MaxPixels = 40_000_000;

        /// <summary>
        /// Lee el ráster en la extensión de la ventana (más un píxel de margen). Si su sistema de coordenadas no es el
        /// de los puntos, primero lo proyecta con Project Raster (bilineal) a la geodatabase del proyecto.
        /// </summary>
        /// <param name="scale">Unidades del mapa por unidad del informe: <paramref name="window"/> viene en unidades del informe y
        /// el ráster se devuelve en esas mismas unidades.</param>
        public static async Task<RasterCovariate> ReadRasterAsync(RasterLayer layer, string name, SpatialReference sr, Window window, double scale = 1)
        {
            var (raster, rasterSr) = await QueuedTask.Run(() =>
            {
                var r = layer.GetRaster() ?? throw new InvalidOperationException($"No se pudo abrir el ráster «{layer.Name}».");
                RequireSingleBand(r, layer.Name);
                return (r, r.GetSpatialReference());
            });
            string projected = null;
            if (rasterSr != null && sr != null && !rasterSr.IsEqual(sr))
            {
                projected = Path.Combine(Project.Current.DefaultGeodatabasePath, "PP_tmp_cov_" + Covariates.CleanName(name));
                await DeleteIfExistsAsync(projected);
                var source = await QueuedTask.Run(() => layer.GetPath()?.LocalPath);
                if (string.IsNullOrEmpty(source))
                    throw new InvalidOperationException($"El ráster «{layer.Name}» está en otro sistema de coordenadas y no se encontró su ruta para proyectarlo.");
                ActionLog.Info("Covariable", $"proyectando «{layer.Name}» al sistema de los puntos ({sr.Name})");
                await RunToolAsync("management.ProjectRaster", source, projected, sr, "BILINEAR");
                raster = await QueuedTask.Run(() =>
                {
                    using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(Project.Current.DefaultGeodatabasePath)));
                    using var ds = gdb.OpenDataset<RasterDataset>(Path.GetFileName(projected));
                    return ds.CreateFullRaster();
                });
            }

            var cov = await QueuedTask.Run(() => Read(raster, name, window.Scaled(scale), layer.Name + (projected != null ? " (proyectado)" : "")));
            if (projected != null) await DeleteIfExistsAsync(projected);
            return cov.Scaled(1 / scale);
        }

        private static RasterCovariate Read(Raster raster, string name, Window window, string label)
        {
            int width = raster.GetWidth(), height = raster.GetHeight();
            var ext = raster.GetExtent();
            double cw = ext.Width / width, ch = ext.Height / height;
            var b = window.Bounds;
            int c0 = Math.Max(0, (int)Math.Floor((b.MinX - ext.XMin) / cw) - 1);
            int c1 = Math.Min(width - 1, (int)Math.Floor((b.MaxX - ext.XMin) / cw) + 1);
            int r0 = Math.Max(0, (int)Math.Floor((ext.YMax - b.MaxY) / ch) - 1); // fila 0 = arriba
            int r1 = Math.Min(height - 1, (int)Math.Floor((ext.YMax - b.MinY) / ch) + 1);
            if (c1 < c0 || r1 < r0)
                throw new InvalidOperationException($"El ráster «{label}» no se superpone con la ventana de estudio.");
            int w = c1 - c0 + 1, h = r1 - r0 + 1;
            if ((long)w * h > MaxPixels)
                throw new InvalidOperationException($"El ráster «{label}» tiene {(long)w * h:N0} píxeles dentro de la ventana (máximo {MaxPixels:N0}). " +
                                                    "Remuestréelo a un tamaño de celda mayor (Resample) antes de usarlo como covariable.");
            RequireSingleBand(raster, label);

            var block = raster.CreatePixelBlock(w, h);
            raster.Read(c0, r0, block);
            var data = block.GetPixelData(0, true);
            Array mask = null;
            try { mask = block.GetNoDataMask(0, true); } catch (Exception) { /* sin máscara */ }
            object noData = null;
            try
            {
                var nd = raster.GetNoDataValue();
                noData = nd is Array a ? (a.Length > 0 ? a.GetValue(0) : null) : nd;
            }
            catch (Exception) { /* sin valor NoData */ }
            double? ndv = noData == null ? null : Convert.ToDouble(noData, System.Globalization.CultureInfo.InvariantCulture);

            // GetPixelData devuelve [columna, fila], pero GetNoDataMask devuelve un byte[] con un bit por píxel (por
            // ejemplo en un ASCII grid): leerla como 2D fallaba con «Array was not a two-dimensional array».
            // La conversión (cualquier tipo de píxel y forma de la máscara) está en el núcleo y tiene pruebas.
            var values = PointPatterns.Spatial.PixelBlockValues.ToBottomUp(data, mask, ndv, w, h);
            if (values.All(double.IsNaN))
                throw new InvalidOperationException($"El ráster «{label}» no tiene valores (todo NoData) dentro de la ventana de estudio.");
            var e = new Envelope(ext.XMin + c0 * cw, ext.YMax - (r1 + 1) * ch, ext.XMin + (c1 + 1) * cw, ext.YMax - r0 * ch);
            return new RasterCovariate(name, e, w, h, values, $"ráster «{label}», celda {Fmt(cw)}" + (Math.Abs(cw - ch) > 1e-9 * cw ? $" × {Fmt(ch)}" : ""));
        }

        /// <summary>
        /// Una covariable es un valor por ubicación: un ráster de varias bandas (RGB, multiespectral, una pila de variables)
        /// no dice cuál usar, así que se rechaza con la explicación de cómo elegir la banda, en vez de tomar la primera en silencio.
        /// </summary>
        internal static void RequireSingleBand(Raster raster, string label)
        {
            int bands = raster.GetBandCount();
            if (bands <= 1) return;
            string names = "";
            try
            {
                var list = Enumerable.Range(0, bands).Select(i => raster.GetBand(i)?.GetDefinition()?.GetName()).Where(n => !string.IsNullOrEmpty(n)).ToList();
                if (list.Count == bands) names = $" ({string.Join(", ", list)})";
            }
            catch (Exception) { /* sin nombres de banda */ }
            ActionLog.Warning("Covariable", $"«{label}» rechazado: tiene {bands} bandas{names}");
            throw new InvalidOperationException(
                $"El ráster «{label}» tiene {bands} bandas{names}, pero una covariable necesita un solo valor por celda, así que el add-in no sabe qué banda usar. " +
                "Agregue al mapa solo la banda que representa la variable y elíjala como covariable: en el panel Catálogo, expanda el ráster y arrastre " +
                "la banda (Band_1, Band_2…) al mapa, o cree un ráster de una banda con la herramienta Extraer bandas (Extract Bands). " +
                "Si es una imagen RGB o multiespectral, calcule antes la variable que quiere usar (por ejemplo un NDVI con Calculadora ráster).");
        }

        private static string Fmt(double v) => v.ToString("G4", System.Globalization.CultureInfo.CurrentCulture);

        /// <summary>
        /// Distancia a las entidades de una capa (puntos, líneas o polígonos), en las unidades del mapa. Dentro de un
        /// polígono la distancia es 0.
        /// </summary>
        /// <param name="scale">Unidades del mapa por unidad del informe (las distancias salen en unidades del informe).</param>
        public static DistanceCovariate ReadDistance(FeatureLayer layer, string name, SpatialReference sr, double scale = 1)
        {
            double k = 1 / scale;
            var segments = new List<(Point2D, Point2D)>();
            var points = new List<Point2D>();
            var rings = new List<List<Point2D>>();
            using (var cursor = layer.Search())
            {
                while (cursor.MoveNext())
                {
                    using var feature = cursor.Current as Feature;
                    var shape = feature?.GetShape();
                    if (shape == null || shape.IsEmpty) continue;
                    if (shape.SpatialReference != null && sr != null && !shape.SpatialReference.IsEqual(sr))
                        shape = GeometryEngine.Instance.Project(shape, sr);
                    switch (shape)
                    {
                        case MapPoint p:
                            points.Add(new Point2D(p.X * k, p.Y * k));
                            break;
                        case Multipoint mp:
                            points.AddRange(mp.Points.Select(p => new Point2D(p.X * k, p.Y * k)));
                            break;
                        case Multipart part:
                        {
                            var geom = part;
                            if (geom.HasCurves)
                            {
                                double dev = Math.Max(geom.Extent.Width, geom.Extent.Height) / 10000.0;
                                geom = (Multipart)GeometryEngine.Instance.DensifyByDeviation(geom, Math.Max(dev, 1e-9));
                            }
                            foreach (var seq in geom.Parts)
                            {
                                var ring = new List<Point2D>();
                                foreach (var seg in seq)
                                {
                                    var a = new Point2D(seg.StartPoint.X * k, seg.StartPoint.Y * k);
                                    var c = new Point2D(seg.EndPoint.X * k, seg.EndPoint.Y * k);
                                    segments.Add((a, c));
                                    ring.Add(a);
                                }
                                if (geom is ArcGIS.Core.Geometry.Polygon && ring.Count >= 3) rings.Add(ring);
                            }
                            break;
                        }
                    }
                }
            }
            if (segments.Count == 0 && points.Count == 0)
                throw new InvalidOperationException($"La capa «{layer.Name}» no tiene entidades para calcular distancias.");
            Window inside = null;
            if (rings.Count > 0)
            {
                try { inside = Window.FromRings(rings); }
                catch (Exception) { inside = null; }
            }
            string kind = layer.ShapeType switch
            {
                esriGeometryType.esriGeometryPolygon => "polígonos (0 dentro)",
                esriGeometryType.esriGeometryPolyline => "líneas",
                _ => "puntos",
            };
            return new DistanceCovariate(name, segments, points, inside, $"distancia a los {kind} de «{layer.Name}»");
        }

        private static async Task DeleteIfExistsAsync(string path)
        {
            bool exists = await QueuedTask.Run(() =>
            {
                try
                {
                    using var gdb = new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(Path.GetDirectoryName(path))));
                    using var ds = gdb.OpenDataset<RasterDataset>(Path.GetFileName(path));
                    return true;
                }
                catch (Exception) { return false; }
            });
            if (!exists) return;
            var values = Geoprocessing.MakeValueArray(path);
            await Geoprocessing.ExecuteToolAsync("management.Delete", values, null, null, null, GPExecuteToolFlags.None);
        }

        private static async Task RunToolAsync(string tool, params object[] args)
        {
            var values = Geoprocessing.MakeValueArray(args);
            var result = await Geoprocessing.ExecuteToolAsync(tool, values, null, null, null, GPExecuteToolFlags.None);
            if (result.IsFailed)
                throw new InvalidOperationException($"Falló {tool}:{Environment.NewLine}" + string.Join(Environment.NewLine, result.Messages.Select(m => m.Text)));
        }
    }
}
