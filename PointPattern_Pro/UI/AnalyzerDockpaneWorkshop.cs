using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPattern_Pro.Data;
using PointPatterns;
using PointPatterns.Exploration;
using PointPatterns.Interaction;
using PointPatterns.Models;
using PointPatterns.Statistics;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Forma de los cuadrantes: grillas regulares o teselas definidas por una covariable.</summary>
    internal enum QuadratForm
    {
        Square,
        Hexagon,
        Triangle,
        RasterClasses,
        PolygonTiles,
    }

    internal enum TessBreakMode
    {
        Manual,
        Quantiles,
    }

    /// <summary>Transformación de una covariable ráster antes de usarla.</summary>
    internal enum CovTransform
    {
        None,
        Log,
    }

    /// <summary>Hipótesis nula del test Monte Carlo del vecino más cercano.</summary>
    internal enum McNullModel
    {
        CsrFixed,
        CsrPoisson,
        RasterFixed,
        RasterPoisson,
        FittedModel,
    }

    /// <summary>Hipótesis nula de las envolventes de la pestaña Interacción.</summary>
    internal enum EnvelopeNull
    {
        Csr,
        Raster,
    }

    /// <summary>Función de la envolvente del modelo ajustado.</summary>
    internal enum ModelEnvelopeFunction
    {
        L,
        G,
        F,
    }

    /// <summary>Una capa del mapa (por URI) en una lista desplegable.</summary>
    internal sealed record LayerRef(string Uri, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Herramientas del taller de Gimond (v0.6): unidades del informe, cuadrantes por teselas de una covariable, ANN de
    /// orden k y test Monte Carlo, ρ(z), Poisson con λ proporcional a un ráster, efecto de covariable y envolventes de G
    /// y F del modelo.
    /// </summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryTessellation = "Cuadrantes por teselas";
        private const string HistoryRho = "Covariable: ρ(z)";

        #region Unidades del informe

        public IReadOnlyList<Choice<ReportUnit>> ReportUnitList { get; } = new[]
        {
            new Choice<ReportUnit>(ReportUnit.Map, "Las del mapa (sin cambio)"),
            new Choice<ReportUnit>(ReportUnit.Kilometer, "Kilómetros (km)"),
            new Choice<ReportUnit>(ReportUnit.Meter, "Metros (m)"),
            new Choice<ReportUnit>(ReportUnit.Mile, "Millas (mi)"),
            new Choice<ReportUnit>(ReportUnit.Foot, "Pies (ft)"),
        };

        private Choice<ReportUnit> _reportUnit;
        public Choice<ReportUnit> ReportUnitChoice
        {
            get => _reportUnit ??= ReportUnitList[0];
            set => SetProperty(ref _reportUnit, value ?? ReportUnitList[0]);
        }

        #endregion

        #region Capas del mapa

        public ObservableCollection<LayerRef> RasterLayerRefs { get; } = new();
        public ObservableCollection<LayerRef> PolygonLayerRefs { get; } = new();

        // URI guardadas (en el proyecto o antes de refrescar) para volver a elegir la misma capa.
        private string _tessRasterUri, _tessPolygonUri, _mcRasterUri, _envRasterUri, _simRasterUri, _rhoCovariateUri;

        private void RefreshWorkshopLayers()
        {
            var map = MapView.Active?.Map;
            var rasters = new List<LayerRef>();
            var polygons = new List<LayerRef>();
            if (map != null)
                foreach (var l in map.GetLayersAsFlattenedList())
                {
                    if (l.Name.StartsWith("PP_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (l is RasterLayer rl) rasters.Add(new LayerRef(rl.URI, rl.Name));
                    else if (l is FeatureLayer fl && fl.ShapeType == ArcGIS.Core.CIM.esriGeometryType.esriGeometryPolygon)
                        polygons.Add(new LayerRef(fl.URI, fl.Name));
                }
            string tr = _tessRasterUri, tp = _tessPolygonUri, mr = _mcRasterUri, er = _envRasterUri, sr = _simRasterUri, rc = _rhoCovariateUri;
            RasterLayerRefs.Clear();
            foreach (var r in rasters) RasterLayerRefs.Add(r);
            PolygonLayerRefs.Clear();
            foreach (var p in polygons) PolygonLayerRefs.Add(p);
            TessRaster = Pick(RasterLayerRefs, tr);
            TessPolygonLayer = Pick(PolygonLayerRefs, tp);
            McRaster = Pick(RasterLayerRefs, mr);
            EnvelopeRaster = Pick(RasterLayerRefs, er);
            SimRaster = Pick(RasterLayerRefs, sr);
            // Una capa guardada que todavía no está en el mapa se sigue recordando.
            if (tr != null && TessRaster?.Uri != tr) _tessRasterUri = tr;
            if (tp != null && TessPolygonLayer?.Uri != tp) _tessPolygonUri = tp;
            if (mr != null && McRaster?.Uri != mr) _mcRasterUri = mr;
            if (er != null && EnvelopeRaster?.Uri != er) _envRasterUri = er;
            if (sr != null && SimRaster?.Uri != sr) _simRasterUri = sr;
            RhoCovariate = ModelCovariates.FirstOrDefault(c => c.Uri == rc) ?? ModelCovariates.FirstOrDefault(c => c.IsRaster) ?? ModelCovariates.FirstOrDefault();
            if (rc != null && RhoCovariate?.Uri != rc) _rhoCovariateUri = rc; // la capa guardada todavía no está en el mapa
        }

        private static LayerRef Pick(IEnumerable<LayerRef> list, string uri) =>
            list.FirstOrDefault(l => l.Uri == uri) ?? list.FirstOrDefault();

        private static T FindLayer<T>(LayerRef r, string what) where T : Layer
        {
            if (r == null) throw new InvalidOperationException($"Elija {what}.");
            var map = MapView.Active?.Map ?? throw new InvalidOperationException("Abra el mapa con las capas.");
            return map.GetLayersAsFlattenedList().OfType<T>().FirstOrDefault(l => l.URI == r.Uri)
                   ?? throw new InvalidOperationException($"La capa «{r.Name}» ya no está en el mapa activo.");
        }

        /// <summary>Lee un ráster del mapa en las unidades del informe, opcionalmente con logaritmo natural (valores ≤ 0 = sin datos).</summary>
        private async Task<RasterCovariate> LoadRasterAsync(LayerRef r, string name, LoadedPattern data, CovTransform transform, PointPatterns.Geometry.Window window = null)
        {
            var layer = FindLayer<RasterLayer>(r, "un ráster");
            Status = $"Leyendo el ráster «{r.Name}»…";
            var z = await CovariateLoader.ReadRasterAsync(layer, name, data?.SpatialReference ?? await QueuedTask.Run(() => layer.GetSpatialReference()),
                                                          window ?? data.Pattern.Window, data?.Scale ?? 1);
            return transform == CovTransform.Log ? LogRaster(z, name) : z;
        }

        private static RasterCovariate LogRaster(RasterCovariate z, string name)
        {
            var v = z.Values.Select(x => x > 0 ? Math.Log(x) : double.NaN).ToArray();
            int dropped = z.Values.Count(x => !double.IsNaN(x) && !(x > 0));
            if (v.All(double.IsNaN)) throw new InvalidOperationException($"El ráster «{z.Name}» no tiene valores positivos: no se puede tomar el logaritmo.");
            if (dropped > 0) ActionLog.Warning("Covariable", $"log({z.Name}): {dropped} píxeles con valor ≤ 0 quedan sin datos");
            return new RasterCovariate(name, z.Extent, z.Columns, z.Rows, v, "log de " + z.Description);
        }

        public IReadOnlyList<Choice<CovTransform>> CovTransforms { get; } = new[]
        {
            new Choice<CovTransform>(CovTransform.None, "Ninguna (el valor del ráster)"),
            new Choice<CovTransform>(CovTransform.Log, "Logaritmo natural, log(Z)"),
        };

        #endregion

        #region Cuadrantes por teselas (B1)

        public bool IsGridQuadrat => QuadratShapeChoice.Value is QuadratForm.Square or QuadratForm.Hexagon or QuadratForm.Triangle;
        public bool IsRasterTess => QuadratShapeChoice.Value == QuadratForm.RasterClasses;
        public bool IsPolygonTess => QuadratShapeChoice.Value == QuadratForm.PolygonTiles;

        private static QuadratShape ToShape(QuadratForm f) => f switch
        {
            QuadratForm.Hexagon => QuadratShape.Hexagon,
            QuadratForm.Triangle => QuadratShape.Triangle,
            _ => QuadratShape.Square,
        };

        private LayerRef _tessRaster;
        public LayerRef TessRaster
        {
            get => _tessRaster;
            set
            {
                SetProperty(ref _tessRaster, value);
                if (value != null) _tessRasterUri = value.Uri;
            }
        }

        private Choice<CovTransform> _tessTransform;
        public Choice<CovTransform> TessTransform { get => _tessTransform ??= CovTransforms[0]; set => SetProperty(ref _tessTransform, value ?? CovTransforms[0]); }

        public IReadOnlyList<Choice<TessBreakMode>> TessBreakModes { get; } = new[]
        {
            new Choice<TessBreakMode>(TessBreakMode.Manual, "Cortes manuales"),
            new Choice<TessBreakMode>(TessBreakMode.Quantiles, "N clases por cuantiles (igual número de píxeles)"),
        };

        private Choice<TessBreakMode> _tessBreakMode;
        public Choice<TessBreakMode> TessBreakModeChoice
        {
            get => _tessBreakMode ??= TessBreakModes[0];
            set
            {
                SetProperty(ref _tessBreakMode, value ?? TessBreakModes[0]);
                NotifyPropertyChanged(nameof(IsManualBreaks));
            }
        }

        public bool IsManualBreaks => TessBreakModeChoice.Value == TessBreakMode.Manual;

        private string _tessBreaks = "4; 6; 8";
        /// <summary>Cortes separados por punto y coma (se agregan −∞ y +∞).</summary>
        public string TessBreaks { get => _tessBreaks; set => SetProperty(ref _tessBreaks, value); }

        private string _tessClasses = "4";
        public string TessClasses { get => _tessClasses; set => SetProperty(ref _tessClasses, value); }

        private LayerRef _tessPolygonLayer;
        public LayerRef TessPolygonLayer
        {
            get => _tessPolygonLayer;
            set
            {
                SetProperty(ref _tessPolygonLayer, value);
                if (value != null) _tessPolygonUri = value.Uri;
                _ = RefreshTessFieldsAsync();
            }
        }

        public ObservableCollection<string> TessFields { get; } = new() { WorkshopData.EachPolygon };

        private string _tessField = WorkshopData.EachPolygon;
        private string _pendingTessField;
        public string TessField { get => _tessField; set => SetProperty(ref _tessField, value ?? WorkshopData.EachPolygon); }

        private async Task RefreshTessFieldsAsync()
        {
            string previous = _pendingTessField ?? _tessField;
            List<string> fields;
            try
            {
                var layer = _tessPolygonLayer == null ? null
                    : MapView.Active?.Map?.GetLayersAsFlattenedList().OfType<FeatureLayer>().FirstOrDefault(l => l.URI == _tessPolygonLayer.Uri);
                fields = layer == null ? new List<string>() : await QueuedTask.Run(() => WorkshopData.GroupFields(layer));
            }
            catch (Exception) { fields = new List<string>(); }
            TessFields.Clear();
            TessFields.Add(WorkshopData.EachPolygon);
            foreach (var f in fields) TessFields.Add(f);
            TessField = TessFields.Contains(previous) ? previous : WorkshopData.EachPolygon;
            if (_pendingTessField != null && TessField == _pendingTessField) _pendingTessField = null;
        }

        private static double[] ParseCuts(string text)
        {
            var parts = (text ?? "").Split(new[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<double>();
            foreach (var p in parts)
            {
                if (double.TryParse(p, NumberStyles.Float, CultureInfo.CurrentCulture, out double v)
                    || double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    list.Add(v);
                else throw new FormatException($"No se entiende el corte «{p}». Escriba los cortes separados por punto y coma, por ejemplo 4; 6; 8.");
            }
            if (list.Count == 0) throw new FormatException("Escriba al menos un corte (separados por punto y coma), por ejemplo 4; 6; 8.");
            return list.ToArray();
        }

        private async Task RunTessellationAsync()
        {
            var form = QuadratShapeChoice.Value;
            var alternative = SelectedAlternative.Value;
            var pointLayer = PointLayer?.Layer;
            ActionLog.Info(HistoryTessellation + ": inicio", DescribeParameters(HistoryTessellation));
            var data = await LoadAsync();
            var x = data.Pattern;
            TessellationTestResult r;
            PixelClassification classes = null;
            List<PolygonTile> tiles = null;
            string covariate;
            if (form == QuadratForm.RasterClasses)
            {
                var transform = TessTransform.Value;
                var z = await LoadRasterAsync(TessRaster, "Z", data, transform);
                covariate = (transform == CovTransform.Log ? $"log({TessRaster.Name})" : TessRaster.Name);
                bool manual = IsManualBreaks;
                double[] cuts = manual ? ParseCuts(TessBreaks) : null;
                int nclass = manual ? 0 : ParseInt(TessClasses, "clases");
                if (!manual && nclass < 2) throw new FormatException("Use al menos 2 clases.");
                Status = "Clasificando píxeles y contando puntos…";
                (r, classes) = await Task.Run(() =>
                {
                    var br = manual ? cuts : CovariateTessellation.QuantileBreaks(z, x.Window, nclass);
                    var c = CovariateTessellation.Classify(z, x.Window, br, includeLowest: !manual, addInfinities: manual);
                    return (CovariateTessellation.FromRaster(x, c, alternative), c);
                });
                if (!manual)
                    covariate += " (cuantiles: " + string.Join("; ", classes.Breaks.Select(b => b.ToString("G4", CultureInfo.CurrentCulture))) + ")";
            }
            else
            {
                var layer = FindLayer<FeatureLayer>(TessPolygonLayer, "una capa de polígonos");
                string field = TessField == WorkshopData.EachPolygon ? null : TessField;
                Status = "Recortando los polígonos a la ventana…";
                tiles = await QueuedTask.Run(() => WorkshopData.ReadPolygonTiles(layer, field, data));
                covariate = $"capa «{TessPolygonLayer.Name}»" + (field == null ? "" : $", campo «{field}»");
                var t = tiles;
                r = await Task.Run(() => CovariateTessellation.FromTiles(x, t.Select(p => (p.Label, p.Tile)).ToList(), alternative));
            }

            Status = "Creando PP_Teselas…";
            string path = await WorkshopData.WriteTessellationAsync(r, data, pointLayer, classes, tiles, covariate);
            Results = Header(data) + WorkshopReport.Tessellation(r, data.Unit, covariate)
                      + Environment.NewLine + $"  Capa de teselas: {path}" + Environment.NewLine;
            Status = "Listo. La capa de teselas se agregó al mapa (reemplaza la anterior).";
            ActionLog.Info(HistoryTessellation + ": listo", $"{r.Tiles.Count} teselas, χ² = {r.ChiSquared.ToString("G6", CultureInfo.InvariantCulture)}, " +
                           $"p = {r.PValue.ToString("G4", CultureInfo.InvariantCulture)}; " +
                           string.Join(", ", r.Tiles.Select(t => $"{t.Label}: {t.Count} / {t.Area.ToString("G6", CultureInfo.InvariantCulture)}")) + $"; capa {path}");
            await RecordRunAsync(HistoryTessellation, data, path);
        }

        #endregion

        #region ANN(k) y test Monte Carlo (B3, B4)

        private bool _annCurve;
        public bool AnnCurveEnabled { get => _annCurve; set => SetProperty(ref _annCurve, value); }

        private string _annMaxK = "100";
        public string AnnMaxK { get => _annMaxK; set => SetProperty(ref _annMaxK, value); }

        private bool _annSaveTable = true;
        public bool AnnSaveTable { get => _annSaveTable; set => SetProperty(ref _annSaveTable, value); }

        private bool _mcEnabled;
        public bool McEnabled { get => _mcEnabled; set => SetProperty(ref _mcEnabled, value); }

        public IReadOnlyList<Choice<NearestNeighbourStatistic>> McStatistics { get; } = new[]
        {
            new Choice<NearestNeighbourStatistic>(NearestNeighbourStatistic.MeanDistance, "ANN de orden k (distancia media al k-ésimo vecino)"),
            new Choice<NearestNeighbourStatistic>(NearestNeighbourStatistic.ClarkEvansR, "Índice de Clark-Evans R"),
        };

        private Choice<NearestNeighbourStatistic> _mcStatistic;
        public Choice<NearestNeighbourStatistic> McStatistic
        {
            get => _mcStatistic ??= McStatistics[0];
            set
            {
                SetProperty(ref _mcStatistic, value ?? McStatistics[0]);
                NotifyPropertyChanged(nameof(McNeedsOrder));
            }
        }

        public bool McNeedsOrder => McStatistic.Value == NearestNeighbourStatistic.MeanDistance;

        private string _mcOrder = "1";
        public string McOrder { get => _mcOrder; set => SetProperty(ref _mcOrder, value); }

        public IReadOnlyList<Choice<McNullModel>> McNullModels { get; } = new[]
        {
            new Choice<McNullModel>(McNullModel.CsrFixed, "CSR con el mismo número de puntos (como rpoint del taller)"),
            new Choice<McNullModel>(McNullModel.CsrPoisson, "CSR con número de puntos de Poisson"),
            new Choice<McNullModel>(McNullModel.RasterFixed, "λ proporcional a un ráster, n fijo (rpoint(n, f = Z))"),
            new Choice<McNullModel>(McNullModel.RasterPoisson, "λ proporcional a un ráster, n de Poisson"),
            new Choice<McNullModel>(McNullModel.FittedModel, "El último modelo ajustado (pestaña Modelos)"),
        };

        private Choice<McNullModel> _mcNull;
        public Choice<McNullModel> McNull
        {
            get => _mcNull ??= McNullModels[0];
            set
            {
                SetProperty(ref _mcNull, value ?? McNullModels[0]);
                NotifyPropertyChanged(nameof(McNeedsRaster));
            }
        }

        public bool McNeedsRaster => McNull.Value is McNullModel.RasterFixed or McNullModel.RasterPoisson;

        private LayerRef _mcRaster;
        public LayerRef McRaster
        {
            get => _mcRaster;
            set
            {
                SetProperty(ref _mcRaster, value);
                if (value != null) _mcRasterUri = value.Uri;
            }
        }

        private string _mcSimulations = "599";
        public string McSimulations { get => _mcSimulations; set => SetProperty(ref _mcSimulations, value); }

        private string _mcSeed = "";
        public string McSeed { get => _mcSeed; set => SetProperty(ref _mcSeed, value); }

        private int? _mcRunSeed;

        private PlotData _annPlot;
        public PlotData AnnPlot
        {
            get => _annPlot;
            set
            {
                SetProperty(ref _annPlot, value);
                NotifyPropertyChanged(nameof(HasAnnPlot));
            }
        }

        public bool HasAnnPlot => _annPlot != null && _annPlot.R.Length > 1;

        private PlotData _mcPlot;
        public PlotData McPlot
        {
            get => _mcPlot;
            set
            {
                SetProperty(ref _mcPlot, value);
                NotifyPropertyChanged(nameof(HasMcPlot));
            }
        }

        public bool HasMcPlot => _mcPlot != null && _mcPlot.IsHistogram;

        public ICommand SaveAnnPlotCommand => _saveAnnPlot ??= new RelayCommand(() => SavePlotAs(AnnPlot), () => HasAnnPlot);
        private ICommand _saveAnnPlot;
        public ICommand SaveMcPlotCommand => _saveMcPlot ??= new RelayCommand(() => SavePlotAs(McPlot), () => HasMcPlot);
        private ICommand _saveMcPlot;

        /// <summary>
        /// Parte del análisis de vecino más cercano que agregan las herramientas del taller: curva ANN(k) y test Monte
        /// Carlo. Devuelve el texto del informe y las salidas.
        /// </summary>
        private async Task<(string Text, List<string> Outputs)> RunNearestNeighbourExtrasAsync(LoadedPattern data, CancellationToken token)
        {
            var sb = new StringBuilder();
            var outputs = new List<string>();
            var x = data.Pattern;
            if (AnnCurveEnabled)
            {
                int k = Math.Min(ParseInt(AnnMaxK, "orden k máximo"), Math.Min(x.Count - 1, NearestNeighbourOrder.MaxOrder));
                Status = $"Distancias a los vecinos de orden 1 a {k}…";
                var curve = await Task.Run(() => NearestNeighbourOrder.Curve(x, k, token), token);
                sb.AppendLine().Append(WorkshopReport.AnnCurve(curve, data.Unit));
                AnnPlot = new PlotData
                {
                    Title = "ANN(k): distancia media al k-ésimo vecino",
                    XLabel = "Orden del vecino k",
                    YLabel = $"ANN(k) ({data.Unit})",
                    R = curve.K.Select(v => (double)v).ToArray(),
                    Observed = curve.Observed,
                    ObservedLabel = "Observada",
                    Theo = curve.ExpectedCsr,
                    TheoLabel = "Esperada bajo CSR (sin borde)",
                };
                if (AnnSaveTable)
                {
                    Status = "Guardando PP_ANN_k…";
                    outputs.Add(await WorkshopData.WriteAnnTableAsync(curve, data.Unit));
                }
            }
            if (McEnabled)
            {
                var stat = McStatistic.Value;
                int order = stat == NearestNeighbourStatistic.MeanDistance ? ParseInt(McOrder, "orden k") : 1;
                if (order > x.Count - 1) throw new FormatException($"El orden k debe ser menor que el número de puntos ({x.Count}).");
                int nsim = ParseInt(McSimulations, "simulaciones");
                if (nsim < 19) throw new FormatException("Use al menos 19 simulaciones (el taller usa 599).");
                _mcRunSeed = NewSeed(McSeed);
                int seed = _mcRunSeed.Value;
                Func<Random, PointPattern> simulate;
                string nullText;
                switch (McNull.Value)
                {
                    case McNullModel.CsrPoisson:
                        simulate = Envelopes.Csr(x, fixedCount: false);
                        nullText = "CSR con número de puntos de Poisson (media n observado)";
                        break;
                    case McNullModel.RasterFixed:
                    case McNullModel.RasterPoisson:
                    {
                        var z = await LoadRasterAsync(McRaster, "Z", data, CovTransform.None);
                        bool fixedN = McNull.Value == McNullModel.RasterFixed;
                        var model = new RasterIntensity(z, x.Window, fixedN ? RasterCountMode.Fixed : RasterCountMode.PoissonMean, x.Count);
                        simulate = rng => new PointPattern(model.Simulate(rng).Points, x.Window);
                        nullText = $"Poisson inhomogéneo con λ proporcional al ráster «{McRaster.Name}», " + (fixedN ? $"n = {x.Count} fijo" : $"n de Poisson con media {x.Count}");
                        break;
                    }
                    case McNullModel.FittedModel:
                    {
                        var model = _lastProcess ?? throw new InvalidOperationException("Ajuste antes un modelo en la pestaña Modelos (en esta sesión).");
                        simulate = rng => new PointPattern(model.Simulate(rng).Points, x.Window);
                        nullText = $"el último modelo ajustado: {model.Name} ({model.Formula})";
                        break;
                    }
                    default:
                        simulate = Envelopes.Csr(x, fixedCount: true);
                        nullText = $"CSR con n = {x.Count} puntos fijos";
                        break;
                }
                var progress = new Progress<int>(d => { if (IsRunning) Status = $"Test Monte Carlo: simulando… {d} de {nsim}"; });
                var r = await Task.Run(() => MonteCarloNearestNeighbour.Run(x, stat, order, simulate, nsim, seed, nullText, token, progress), token);
                sb.AppendLine().Append(WorkshopReport.MonteCarlo(r, data.Unit));
                McPlot = BuildHistogram(r, data.Unit);
                ActionLog.Info("Test Monte Carlo", $"{stat} k={order}: observado {r.Observed.ToString("G6", CultureInfo.InvariantCulture)}, " +
                               $"N₊ = {r.Greater}, p bilateral = {r.PTwoSided.ToString("G4", CultureInfo.InvariantCulture)}, {nsim} sim., semilla {seed}; H0 {nullText}");
            }
            return (sb.ToString(), outputs);
        }

        /// <summary>Quita la curva ANN(k) y el histograma del test Monte Carlo de una corrida anterior.</summary>
        private void ClearNearestNeighbourPlots()
        {
            AnnPlot = null;
            McPlot = null;
        }

        /// <summary>Quita el gráfico del modelo (envolvente, perfil, variable al acecho) y el de efecto de un ajuste anterior.</summary>
        private void ClearModelPlots()
        {
            ModelPlot = null;
            EffectPlot = null;
        }

        private static PlotData BuildHistogram(MonteCarloTestResult r, string unit)
        {
            var v = r.Simulated.Where(double.IsFinite).ToArray();
            double lo = Math.Min(v.Min(), r.Observed), hi = Math.Max(v.Max(), r.Observed);
            if (!(hi > lo)) { lo -= 0.5; hi += 0.5; }
            int bins = Math.Clamp((int)Math.Ceiling(Math.Sqrt(v.Length)), 10, 40);
            var edges = Enumerable.Range(0, bins + 1).Select(i => lo + (hi - lo) * i / bins).ToArray();
            var counts = new double[bins];
            foreach (double s in v) counts[Math.Min(bins - 1, (int)((s - lo) / (hi - lo) * bins))]++;
            bool ce = r.Statistic == NearestNeighbourStatistic.ClarkEvansR;
            string name = ce ? "R de Clark-Evans" : r.Order == 1 ? "ANN" : $"ANN de orden {r.Order}";
            return new PlotData
            {
                Title = $"{name}: {r.Simulations} simulaciones bajo H0 y el valor observado",
                XLabel = ce ? "R" : $"{name} ({unit})",
                YLabel = "Simulaciones",
                R = new[] { lo, hi },
                BarEdges = edges,
                BarCounts = counts,
                BarLabel = "Valores simulados bajo H0",
                Marker = r.Observed,
                MarkerLabel = $"Observado (p bilateral = {r.PTwoSided.ToString("0.000", CultureInfo.CurrentCulture)})",
            };
        }

        #endregion

        #region Pestaña Covariable: ρ(z) (B2)

        private CovariateItem _rhoCovariate;
        public CovariateItem RhoCovariate
        {
            get => _rhoCovariate;
            set
            {
                SetProperty(ref _rhoCovariate, value);
                if (value != null) _rhoCovariateUri = value.Uri;
                NotifyPropertyChanged(nameof(RhoIsRaster));
            }
        }

        public bool RhoIsRaster => _rhoCovariate?.IsRaster ?? true;

        private Choice<CovTransform> _rhoTransform;
        public Choice<CovTransform> RhoTransform { get => _rhoTransform ??= CovTransforms[0]; set => SetProperty(ref _rhoTransform, value ?? CovTransforms[0]); }

        public IReadOnlyList<Choice<RhohatMethod>> RhoMethods { get; } = new[]
        {
            new Choice<RhohatMethod>(RhohatMethod.Ratio, "Cociente de densidades (ratio, por defecto)"),
            new Choice<RhohatMethod>(RhohatMethod.Reweight, "Reponderación (reweight)"),
            new Choice<RhohatMethod>(RhohatMethod.Transform, "Transformación por G(z) (transform)"),
        };

        private Choice<RhohatMethod> _rhoMethod;
        public Choice<RhohatMethod> RhoMethod { get => _rhoMethod ??= RhoMethods[0]; set => SetProperty(ref _rhoMethod, value ?? RhoMethods[0]); }

        private string _rhoAdjust = "1";
        public string RhoAdjust { get => _rhoAdjust; set => SetProperty(ref _rhoAdjust, value); }

        private string _rhoConfidence = 0.95.ToString(CultureInfo.CurrentCulture);
        public string RhoConfidence { get => _rhoConfidence; set => SetProperty(ref _rhoConfidence, value); }

        private bool _rhoRaster = true;
        public bool RhoRaster { get => _rhoRaster; set => SetProperty(ref _rhoRaster, value); }

        private PlotData _rhoPlot;
        public PlotData RhoPlot
        {
            get => _rhoPlot;
            set
            {
                SetProperty(ref _rhoPlot, value);
                NotifyPropertyChanged(nameof(HasRhoPlot));
            }
        }

        public bool HasRhoPlot => _rhoPlot != null && _rhoPlot.R.Length > 1;

        public ICommand RhoCommand => _rhoCommand ??= new RelayCommand(async () => await RunRhoAsync(), CanRun);
        private ICommand _rhoCommand;
        public ICommand SaveRhoPlotCommand => _saveRhoPlot ??= new RelayCommand(() => SavePlotAs(RhoPlot), () => HasRhoPlot);
        private ICommand _saveRhoPlot;

        /// <summary>Último ρ̂(z) calculado (para superponerlo al efecto de la covariable en el modelo).</summary>
        private RhohatResult _lastRho;
        private string _lastRhoUri;
        private CovTransform _lastRhoTransform;

        private async Task RunRhoAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            RhoPlot = null;
            try
            {
                ActionLog.Info(HistoryRho + ": inicio", DescribeParameters(HistoryRho));
                var item = RhoCovariate ?? throw new InvalidOperationException("Elija una covariable (un ráster o una capa para la distancia).");
                var method = RhoMethod.Value;
                double adjust = ParseDouble(RhoAdjust, "factor del ancho de banda");
                double conf = ParseDouble(RhoConfidence, "nivel de confianza");
                if (conf >= 1) conf /= 100;
                if (!(conf > 0 && conf < 1)) throw new FormatException("El nivel de confianza debe estar entre 0 y 1 (por ejemplo 0,95).");
                var transform = item.IsRaster ? RhoTransform.Value : CovTransform.None;
                bool raster = RhoRaster;
                var data = await LoadAsync();
                var x = data.Pattern;
                Covariate z;
                string name;
                if (item.IsRaster)
                {
                    z = await LoadRasterAsync(new LayerRef(item.Uri, item.LayerName), item.Key, data, transform);
                    name = transform == CovTransform.Log ? $"log({item.LayerName})" : item.LayerName;
                }
                else
                {
                    var fl = FindLayer<FeatureLayer>(new LayerRef(item.Uri, item.LayerName), "una capa");
                    z = await QueuedTask.Run(() => CovariateLoader.ReadDistance(fl, item.Key, data.SpatialReference, data.Scale));
                    name = $"distancia a «{item.LayerName}» ({data.Unit})";
                }
                Status = "Estimando ρ(z)…";
                var b = x.Window.Bounds;
                var (rho, grid) = await Task.Run(() =>
                {
                    var r = Rhohat.Compute(x, z, method, adjust, conf);
                    var g = raster ? Rhohat.Predict(r, z, x.Window, Math.Max(b.Width, b.Height) / 250.0, token) : null;
                    return (r, g);
                }, token);
                string path = null;
                if (grid != null)
                {
                    if (Math.Abs(grid.CellWidth - grid.CellHeight) > 1e-9 * grid.CellWidth)
                        ActionLog.Warning(HistoryRho, "el ráster tiene celdas no cuadradas: PP_Rho no se guarda");
                    else
                    {
                        Status = "Guardando PP_Rho…";
                        path = await DensityRasterWriter.WriteAndAddAsync(grid, data.SpatialReference, "PP_Rho", replace: true, scale: data.Scale);
                    }
                }
                _lastRho = rho;
                _lastRhoUri = item.Uri;
                _lastRhoTransform = transform;
                RhoPlot = new PlotData
                {
                    Title = $"ρ̂(z): intensidad frente a {name}",
                    XLabel = name,
                    YLabel = $"ρ̂(z) (puntos por {data.Unit}²)",
                    R = rho.Z,
                    Observed = rho.Rho,
                    ObservedLabel = "ρ̂(z)",
                    Theo = rho.Z.Select(_ => rho.Average).ToArray(),
                    TheoLabel = "Intensidad media n/|W|",
                    Lower = rho.Lower,
                    Upper = rho.Upper,
                    EnvelopeLabel = $"Banda de confianza al {(100 * conf).ToString("0", CultureInfo.CurrentCulture)} %",
                };
                Results = Header(data) + WorkshopReport.Rhohat(rho, data.Unit, name)
                          + (path == null ? "" : Environment.NewLine + $"  Ráster ρ̂(Z(u)): {path}" + Environment.NewLine);
                Status = path == null ? "Listo." : "Listo. PP_Rho se agregó al mapa (reemplaza el anterior).";
                if (rho.Coverage is { IsComplete: false } cov)
                {
                    Status += $" ATENCIÓN: {cov.MissingAny} de {cov.PointCount} puntos caen fuera del ráster o en NoData (vea el informe).";
                    ActionLog.Warning(HistoryRho, $"{cov.MissingAny} de {cov.PointCount} puntos sin valor propio del ráster (se usó el píxel válido más cercano): {cov.Detail()}");
                }
                var inv = CultureInfo.InvariantCulture;
                ActionLog.Info(HistoryRho + ": listo", $"{name}, {method}, σ = {rho.Bandwidth.ToString("G6", inv)}; ρ̂ en z = " +
                    string.Join(", ", Enumerable.Range(0, 7).Select(i => rho.Z[0] + (rho.Z[^1] - rho.Z[0]) * i / 6)
                        .Select(v => $"{v.ToString("G4", inv)}: {rho.At(v).ToString("G4", inv)}")) + (path == null ? "" : $"; ráster {path}"));
                await RecordRunAsync(HistoryRho, data, path);
            }
            catch (OperationCanceledException)
            {
                ActionLog.Warning(HistoryRho, "cancelado por el usuario");
                Status = "Cálculo cancelado.";
            }
            catch (Exception ex)
            {
                ActionLog.Error(HistoryRho, ex);
                Status = "No se pudo completar el análisis.";
                Results = "Error: " + ex.Message;
            }
            finally
            {
                _cancel?.Dispose();
                _cancel = null;
                IsRunning = false;
            }
        }

        #endregion

        #region Efecto de covariable y envolventes de G y F del modelo (B7, B8)

        private bool _modelEffect;
        public bool ModelEffect { get => _modelEffect; set => SetProperty(ref _modelEffect, value); }

        private PlotData _effectPlot;
        public PlotData EffectPlot
        {
            get => _effectPlot;
            set
            {
                SetProperty(ref _effectPlot, value);
                NotifyPropertyChanged(nameof(HasEffectPlot));
            }
        }

        public bool HasEffectPlot => _effectPlot != null && _effectPlot.R.Length > 1;
        public ICommand SaveEffectPlotCommand => _saveEffectPlot ??= new RelayCommand(() => SavePlotAs(EffectPlot), () => HasEffectPlot);
        private ICommand _saveEffectPlot;

        public IReadOnlyList<Choice<ModelEnvelopeFunction>> ModelEnvelopeFunctions { get; } = new[]
        {
            new Choice<ModelEnvelopeFunction>(ModelEnvelopeFunction.L, "L (inhomogénea si hay covariables)"),
            new Choice<ModelEnvelopeFunction>(ModelEnvelopeFunction.G, "G, vecino más cercano"),
            new Choice<ModelEnvelopeFunction>(ModelEnvelopeFunction.F, "F, espacio vacío"),
        };

        private Choice<ModelEnvelopeFunction> _modelEnvelopeFunction;
        public Choice<ModelEnvelopeFunction> ModelEnvelopeFunctionChoice
        {
            get => _modelEnvelopeFunction ??= ModelEnvelopeFunctions[0];
            set => SetProperty(ref _modelEnvelopeFunction, value ?? ModelEnvelopeFunctions[0]);
        }

        /// <summary>
        /// Efecto de la covariable elegida en el modelo de Poisson ajustado, con ρ̂(z) superpuesto si se calculó para la
        /// misma capa (y la misma escala: valor o logaritmo).
        /// </summary>
        private (EffectResult Effect, PlotData Plot) BuildEffect(PoissonModel m, string key, string unit)
        {
            var item = ModelCovariates.FirstOrDefault(c => c.Key == key);
            var term = m.Spec.Terms.FirstOrDefault(t => t.Covariate == key)
                       ?? throw new InvalidOperationException($"Para el gráfico de efecto elija una covariable marcada en el modelo; «{key}» no está en el modelo.");
            var e = m.Effect(key);
            bool logScale = term.Form == TermForm.Log;
            double[] zx = logScale ? e.Z.Select(v => v > 0 ? Math.Log(v) : double.NaN).ToArray() : e.Z;
            var ok = Enumerable.Range(0, zx.Length).Where(i => double.IsFinite(zx[i])).ToArray();
            RhohatResult rho = null;
            if (_lastRho != null && item != null && _lastRhoUri == item.Uri
                && (_lastRhoTransform == CovTransform.Log) == logScale)
                rho = _lastRho;
            string label = item?.LayerName ?? key;
            var plot = new PlotData
            {
                Title = $"Efecto de {(logScale ? $"log({label})" : label)} en el modelo: λ̂(z) ± 2 EE",
                XLabel = logScale ? $"log({label})" : label,
                YLabel = $"λ̂ (puntos por {unit}²)",
                R = ok.Select(i => zx[i]).ToArray(),
                Observed = ok.Select(i => e.Lambda[i]).ToArray(),
                ObservedLabel = "λ̂(z) del modelo",
                Theo = ok.Select(_ => double.NaN).ToArray(),
                Lower = ok.Select(i => e.Lower[i]).ToArray(),
                Upper = ok.Select(i => e.Upper[i]).ToArray(),
                EnvelopeLabel = "± 2 errores estándar",
                ExtraR = rho?.Z,
                Extra = rho?.Rho,
                ExtraLabel = rho == null ? "" : "ρ̂(z) sin modelo (pestaña Covariable)",
            };
            return (e, plot);
        }

        private static PlotData BuildFunctionEnvelopePlot(SummaryFunction f, EnvelopeResult env, string unit, string model)
        {
            string sym = InteractionReport.Symbol(f.Kind);
            return new PlotData
            {
                Title = $"{sym}(r) bajo el modelo ajustado: {model}",
                XLabel = $"r ({unit})",
                YLabel = $"{sym}(r)",
                R = f.R.ToArray(),
                Observed = env.Observed,
                Theo = env.Center,
                TheoLabel = "Media de las simulaciones del modelo",
                Lower = env.Lower,
                Upper = env.Upper,
                EnvelopeLabel = $"Envolvente {(env.Options.Type == EnvelopeType.Global ? "global" : "puntual")} ({env.Options.Simulations} sim. del modelo)",
            };
        }

        #endregion

        #region Guardado en el proyecto

        internal static string[] WorkshopSettingKeys => new[]
        {
            "ReportUnit", "TessRaster", "TessTransform", "TessBreakMode", "TessBreaks", "TessClasses", "TessPolygonLayer", "TessField",
            "AnnCurve", "AnnMaxK", "AnnSaveTable", "McEnabled", "McStatistic", "McOrder", "McNull", "McRaster", "McSimulations", "McSeed",
            "AnnPlot", "McPlot", "RhoCovariate", "RhoTransform", "RhoMethod", "RhoAdjust", "RhoConfidence", "RhoRaster", "RhoPlot",
            "ModelEffect", "EffectPlot", "ModelEnvelopeFunction", "EnvelopeNull", "EnvelopeRaster", "SimRaster", "SimCountMode", "SimCount",
        };

        private static string[] WorkshopPersistedProperties => new[]
        {
            nameof(ReportUnitChoice), nameof(TessRaster), nameof(TessTransform), nameof(TessBreakModeChoice), nameof(TessBreaks), nameof(TessClasses),
            nameof(TessPolygonLayer), nameof(TessField), nameof(AnnCurveEnabled), nameof(AnnMaxK), nameof(AnnSaveTable), nameof(McEnabled),
            nameof(McStatistic), nameof(McOrder), nameof(McNull), nameof(McRaster), nameof(McSimulations), nameof(McSeed), nameof(AnnPlot),
            nameof(McPlot), nameof(RhoCovariate), nameof(RhoTransform), nameof(RhoMethod), nameof(RhoAdjust), nameof(RhoConfidence),
            nameof(RhoRaster), nameof(RhoPlot), nameof(ModelEffect), nameof(EffectPlot), nameof(ModelEnvelopeFunctionChoice),
            nameof(EnvelopeNullChoice), nameof(EnvelopeRaster), nameof(SimRaster), nameof(SimCountMode), nameof(SimCount),
        };

        private void CollectWorkshopSettings(Dictionary<string, string> d)
        {
            var inv = CultureInfo.InvariantCulture;
            d["ReportUnit"] = ReportUnitChoice.Value.ToString();
            d["TessRaster"] = _tessRasterUri ?? "";
            d["TessTransform"] = TessTransform.Value.ToString();
            d["TessBreakMode"] = TessBreakModeChoice.Value.ToString();
            d["TessBreaks"] = TessBreaks;
            d["TessClasses"] = TessClasses;
            d["TessPolygonLayer"] = _tessPolygonUri ?? "";
            d["TessField"] = _pendingTessField ?? TessField;
            d["AnnCurve"] = AnnCurveEnabled.ToString(inv);
            d["AnnMaxK"] = AnnMaxK;
            d["AnnSaveTable"] = AnnSaveTable.ToString(inv);
            d["McEnabled"] = McEnabled.ToString(inv);
            d["McStatistic"] = McStatistic.Value.ToString();
            d["McOrder"] = McOrder;
            d["McNull"] = McNull.Value.ToString();
            d["McRaster"] = _mcRasterUri ?? "";
            d["McSimulations"] = McSimulations;
            d["McSeed"] = McSeed;
            d["AnnPlot"] = SerializePlot(AnnPlot);
            d["McPlot"] = SerializePlot(McPlot);
            d["RhoCovariate"] = _rhoCovariateUri ?? "";
            d["RhoTransform"] = RhoTransform.Value.ToString();
            d["RhoMethod"] = RhoMethod.Value.ToString();
            d["RhoAdjust"] = RhoAdjust;
            d["RhoConfidence"] = RhoConfidence;
            d["RhoRaster"] = RhoRaster.ToString(inv);
            d["RhoPlot"] = SerializePlot(RhoPlot);
            d["ModelEffect"] = ModelEffect.ToString(inv);
            d["EffectPlot"] = SerializePlot(EffectPlot);
            d["ModelEnvelopeFunction"] = ModelEnvelopeFunctionChoice.Value.ToString();
            d["EnvelopeNull"] = EnvelopeNullChoice.Value.ToString();
            d["EnvelopeRaster"] = _envRasterUri ?? "";
            d["SimRaster"] = _simRasterUri ?? "";
            d["SimCountMode"] = SimCountMode.Value.ToString();
            d["SimCount"] = SimCount;
        }

        private void ApplyWorkshopSettings(Func<string, string> get)
        {
            bool? Bool(string key) => bool.TryParse(get(key), out bool b) ? b : null;
            Choice<T> Pick<T>(IReadOnlyList<Choice<T>> list, string key, Choice<T> current) where T : struct, Enum =>
                Enum.TryParse(get(key), out T v) ? list.FirstOrDefault(c => c.Value.Equals(v)) ?? current : current;
            string NonEmpty(string key) => string.IsNullOrEmpty(get(key)) ? null : get(key);

            ReportUnitChoice = Pick(ReportUnitList, "ReportUnit", ReportUnitChoice);
            TessTransform = Pick(CovTransforms, "TessTransform", TessTransform);
            TessBreakModeChoice = Pick(TessBreakModes, "TessBreakMode", TessBreakModeChoice);
            if (get("TessBreaks") is string tb && tb.Length > 0) TessBreaks = tb;
            if (get("TessClasses") is string tc && tc.Length > 0) TessClasses = tc;
            if (Bool("AnnCurve") is bool ac) AnnCurveEnabled = ac;
            if (get("AnnMaxK") is string ak && ak.Length > 0) AnnMaxK = ak;
            if (Bool("AnnSaveTable") is bool ast) AnnSaveTable = ast;
            if (Bool("McEnabled") is bool me) McEnabled = me;
            McStatistic = Pick(McStatistics, "McStatistic", McStatistic);
            if (get("McOrder") is string mo && mo.Length > 0) McOrder = mo;
            McNull = Pick(McNullModels, "McNull", McNull);
            if (get("McSimulations") is string ms && ms.Length > 0) McSimulations = ms;
            if (get("McSeed") is string msd) McSeed = msd;
            AnnPlot = DeserializePlot(get("AnnPlot"));
            McPlot = DeserializePlot(get("McPlot"));
            RhoTransform = Pick(CovTransforms, "RhoTransform", RhoTransform);
            RhoMethod = Pick(RhoMethods, "RhoMethod", RhoMethod);
            if (get("RhoAdjust") is string ra && ra.Length > 0) RhoAdjust = ra;
            if (get("RhoConfidence") is string rcf && rcf.Length > 0) RhoConfidence = rcf;
            if (Bool("RhoRaster") is bool rr) RhoRaster = rr;
            RhoPlot = DeserializePlot(get("RhoPlot"));
            if (Bool("ModelEffect") is bool mef) ModelEffect = mef;
            EffectPlot = DeserializePlot(get("EffectPlot"));
            ModelEnvelopeFunctionChoice = Pick(ModelEnvelopeFunctions, "ModelEnvelopeFunction", ModelEnvelopeFunctionChoice);
            EnvelopeNullChoice = Pick(EnvelopeNulls, "EnvelopeNull", EnvelopeNullChoice);
            SimCountMode = Pick(SimCountModes, "SimCountMode", SimCountMode);
            if (get("SimCount") is string sc) SimCount = sc;
            _tessRasterUri = NonEmpty("TessRaster");
            _tessPolygonUri = NonEmpty("TessPolygonLayer");
            _pendingTessField = NonEmpty("TessField");
            _mcRasterUri = NonEmpty("McRaster");
            _envRasterUri = NonEmpty("EnvelopeRaster");
            _simRasterUri = NonEmpty("SimRaster");
            _rhoCovariateUri = NonEmpty("RhoCovariate");
            _lastRho = null;
        }

        #endregion

        #region Hipótesis nula de las envolventes (B6) y simulación con un ráster

        public IReadOnlyList<Choice<EnvelopeNull>> EnvelopeNulls { get; } = new[]
        {
            new Choice<EnvelopeNull>(EnvelopeNull.Csr, "CSR (Poisson homogéneo)"),
            new Choice<EnvelopeNull>(EnvelopeNull.Raster, "Poisson inhomogéneo: λ proporcional a un ráster"),
        };

        private Choice<EnvelopeNull> _envelopeNull;
        public Choice<EnvelopeNull> EnvelopeNullChoice
        {
            get => _envelopeNull ??= EnvelopeNulls[0];
            set
            {
                SetProperty(ref _envelopeNull, value ?? EnvelopeNulls[0]);
                NotifyPropertyChanged(nameof(EnvelopeNeedsRaster));
            }
        }

        public bool EnvelopeNeedsRaster => EnvelopeNullChoice.Value == EnvelopeNull.Raster;

        private LayerRef _envelopeRaster;
        public LayerRef EnvelopeRaster
        {
            get => _envelopeRaster;
            set
            {
                SetProperty(ref _envelopeRaster, value);
                if (value != null) _envRasterUri = value.Uri;
            }
        }

        private LayerRef _simRaster;
        public LayerRef SimRaster
        {
            get => _simRaster;
            set
            {
                SetProperty(ref _simRaster, value);
                if (value != null) _simRasterUri = value.Uri;
            }
        }

        public IReadOnlyList<Choice<RasterCountMode>> SimCountModes { get; } = new[]
        {
            new Choice<RasterCountMode>(RasterCountMode.Fixed, "n fijo (rpoint(n, f = Z))"),
            new Choice<RasterCountMode>(RasterCountMode.PoissonMean, "n aleatorio de Poisson con media n"),
            new Choice<RasterCountMode>(RasterCountMode.RasterIsIntensity, "El ráster es λ (rpoispp(Z)); n no se usa"),
        };

        private Choice<RasterCountMode> _simCountMode;
        public Choice<RasterCountMode> SimCountMode
        {
            get => _simCountMode ??= SimCountModes[0];
            set
            {
                SetProperty(ref _simCountMode, value ?? SimCountModes[0]);
                NotifyPropertyChanged(nameof(SimNeedsCount));
            }
        }

        public bool SimNeedsCount => SimNeedsRaster && SimCountMode.Value != RasterCountMode.RasterIsIntensity;

        private string _simCount = "100";
        public string SimCount { get => _simCount; set => SetProperty(ref _simCount, value); }

        public bool SimNeedsRaster => ParametricModelChoice.Value == ParametricModel.RasterPoisson;

        #endregion
    }

    internal class CovariateButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Covariate;
    }
}
