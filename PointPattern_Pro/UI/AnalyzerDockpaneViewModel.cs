using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGIS.Desktop.Mapping.Events;
using PointPattern_Pro.Data;
using PointPatterns.Exploration;
using PointPatterns.Geometry;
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
    /// <summary>Pestañas del analizador (el número se guarda en el proyecto; el orden visible lo da el diseño).</summary>
    internal enum AnalyzerTab
    {
        NearestNeighbour = 0,
        Quadrats = 1,
        Kernel = 2,
        Interaction = 3,
        Marks = 4,
        Models = 5,
        Covariate = 6,
        Simulation = 7,
        /// <summary>Datos de entrada: siempre el primer paso. Va al final del enum para no cambiar los números guardados.</summary>
        Data = 8,
    }

    /// <summary>Una capa, o un método de geometría envolvente para la ventana, en una lista desplegable.</summary>
    internal sealed class LayerItem
    {
        public LayerItem(FeatureLayer layer, string name, BoundingMethod method = BoundingMethod.Envelope)
        {
            Layer = layer;
            Name = name;
            Method = method;
        }

        public FeatureLayer Layer { get; }
        /// <summary>Método de geometría envolvente cuando <see cref="Layer"/> es null.</summary>
        public BoundingMethod Method { get; }
        public string Name { get; }
        public override string ToString() => Name;
    }

    /// <summary>Una opción de lista desplegable con su texto en español.</summary>
    internal sealed record Choice<T>(T Value, string Name)
    {
        public override string ToString() => Name;
    }

    internal enum BandwidthMethod
    {
        Scott,
        SilvermanArcGis,
        LikelihoodCrossValidation,
        Manual,
    }

    /// <summary>Dockpane «Analizador de patrones»: datos de entrada, exploración (fase 1), interacción (fase 2), marcas (fase 3) y modelos (fase 4).</summary>
    internal partial class AnalyzerDockpaneViewModel : DockPane
    {
        private const string DockPaneId = "PointPattern_Pro_AnalyzerDockpane";

        protected AnalyzerDockpaneViewModel()
        {
            Alternatives = new[]
            {
                new Choice<Alternative>(Alternative.TwoSided, "Bilateral (distinto de CSR)"),
                new Choice<Alternative>(Alternative.Clustered, "Agregación"),
                new Choice<Alternative>(Alternative.Regular, "Regularidad"),
            };
            Kernels = new[]
            {
                new Choice<KernelType>(KernelType.Gaussian, "Gaussiano"),
                new Choice<KernelType>(KernelType.Quartic, "Cuártico (como Kernel Density de ArcGIS)"),
                new Choice<KernelType>(KernelType.Epanechnikov, "Epanechnikov"),
                new Choice<KernelType>(KernelType.Linear, "Lineal (triangular)"),
                new Choice<KernelType>(KernelType.Cosine, "Coseno"),
                new Choice<KernelType>(KernelType.Exponential, "Exponencial"),
                new Choice<KernelType>(KernelType.Disc, "Disco (uniforme en un círculo de radio 2σ, como spatstat)"),
            };
            BandwidthMethods = new[]
            {
                new Choice<BandwidthMethod>(BandwidthMethod.SilvermanArcGis, "Regla de Silverman (como Kernel Density de ArcGIS)"),
                new Choice<BandwidthMethod>(BandwidthMethod.Scott, "Regla de Scott"),
                new Choice<BandwidthMethod>(BandwidthMethod.LikelihoodCrossValidation, "Validación cruzada (verosimilitud)"),
                new Choice<BandwidthMethod>(BandwidthMethod.Manual, "Manual"),
            };
            EdgeCorrections = new[]
            {
                new Choice<EdgeCorrection>(EdgeCorrection.Uniform, "Uniforme"),
                new Choice<EdgeCorrection>(EdgeCorrection.Diggle, "Diggle"),
                new Choice<EdgeCorrection>(EdgeCorrection.None, "Ninguna"),
            };
            QuadratRules = new[]
            {
                new Choice<QuadratSizeRule>(QuadratSizeRule.ChiSquaredValidity, "Máximo de cuadrantes con χ² válido (esperados ≥ 5)"),
                new Choice<QuadratSizeRule>(QuadratSizeRule.TwiceMeanArea, "Área 2|W|/n (Greig-Smith; Bailey y Gatrell)"),
            };
            _quadratRule = QuadratRules[0];
            _alternative = Alternatives[0];
            _kernel = Kernels.First(k => k.Value == KernelType.Quartic); // como Kernel Density de ArcGIS
            _bandwidthMethod = BandwidthMethods[0];
            _edgeCorrection = EdgeCorrections[0];

            RefreshLayersCommand = new RelayCommand(RefreshLayers, () => true);
            ValidateCommand = new RelayCommand(async () => await RunAsync(AnalyzeData, HistoryValidate), CanRun);
            NearestNeighbourCommand = new RelayCommand(async () => await RunNearestNeighbourAsync(), CanRun);
            QuadratCommand = new RelayCommand(async () => await RunQuadratsAsync(), CanRun);
            SuggestGridCommand = new RelayCommand(async () => await RunAsync(SuggestGrid, HistoryGrid), CanRun);
            KernelCommand = new RelayCommand(async () => await RunKernelAsync(), CanRun);
            RefreshInteractionCorrections();
            RefreshMarkCorrections();

            ActiveMapViewChangedEvent.Subscribe(_ => RefreshLayersOnUi());
            LayersAddedEvent.Subscribe(_ => RefreshLayersOnUi());
            LayersRemovedEvent.Subscribe(_ => RefreshLayersOnUi());
            HookSteps();
        }

        /// <summary>Muestra el dockpane en la pestaña indicada.</summary>
        internal static void Show(AnalyzerTab tab)
        {
            if (FrameworkApplication.DockPaneManager.Find(DockPaneId) is not AnalyzerDockpaneViewModel pane) return;
            // Un botón de la cinta vuelve a abrir su pestaña si estaba cerrada.
            if (!pane.IsTabVisible(tab.ToString())) pane.SetTabVisible(tab.ToString(), true);
            pane.SelectedTab = (int)tab;
            // Sin capa de puntos se muestra Datos; la pestaña pedida se abre sola al elegir la capa.
            if (pane.SelectedStep?.Tab != tab)
            {
                var def = TabDefinitions.FirstOrDefault(d => d.Tab == tab);
                if (def != null) pane.Status = $"Elija una capa de puntos para abrir «{def.Title}».";
            }
            pane.Activate();
        }

        protected override Task InitializeAsync()
        {
            RefreshLayers();
            HookSettings();
            ActionLog.Info("Panel abierto", Project.Current?.URI);
            return base.InitializeAsync();
        }

        #region Datos de entrada

        public ObservableCollection<LayerItem> PointLayers { get; } = new();
        public ObservableCollection<LayerItem> WindowLayers { get; } = new();

        private LayerItem _pointLayer;
        public LayerItem PointLayer
        {
            get => _pointLayer;
            set
            {
                SetProperty(ref _pointLayer, value);
                _ = RefreshPopulationFieldsAsync(value?.Layer);
                _ = RefreshMarkFieldsAsync(value?.Layer);
            }
        }

        private const string NoPopulation = "(ninguno: cada punto cuenta 1)";

        /// <summary>Campos numéricos de la capa de puntos para usar como población (el primero es «ninguno»).</summary>
        public ObservableCollection<string> PopulationFields { get; } = new() { NoPopulation };

        private string _populationField = NoPopulation;
        public string PopulationField
        {
            get => _populationField;
            set => SetProperty(ref _populationField, value ?? NoPopulation);
        }

        private string SelectedPopulationField => _populationField == NoPopulation ? null : _populationField;

        private async Task RefreshPopulationFieldsAsync(FeatureLayer layer)
        {
            string previous = _pendingPopulation ?? _populationField;
            List<string> fields;
            try
            {
                fields = layer == null ? new List<string>() : await QueuedTask.Run(() => PatternLoader.NumericFields(layer));
            }
            catch (Exception)
            {
                fields = new List<string>();
            }
            PopulationFields.Clear();
            PopulationFields.Add(NoPopulation);
            foreach (var f in fields) PopulationFields.Add(f);
            PopulationField = PopulationFields.Contains(previous) ? previous : NoPopulation;
            if (_pendingPopulation != null && PopulationField == _pendingPopulation) _pendingPopulation = null;
        }

        private LayerItem _windowLayer;
        public LayerItem WindowLayer
        {
            get => _windowLayer;
            set
            {
                SetProperty(ref _windowLayer, value);
                NotifyPropertyChanged(nameof(WindowWarning));
                NotifyPropertyChanged(nameof(HasWindowWarning));
            }
        }

        /// <summary>Advertencia que se muestra al elegir una ventana calculada a partir de los propios puntos.</summary>
        public string WindowWarning
        {
            get
            {
                if (_windowLayer == null || _windowLayer.Layer != null) return "";
                string tight = _windowLayer.Method switch
                {
                    BoundingMethod.ConvexHull => "La envolvente convexa es la ventana más ajustada a los puntos, así que es la que más sobrestima la intensidad.",
                    BoundingMethod.RectangleByArea or BoundingMethod.RectangleByWidth => "El rectángulo mínimo toca los puntos extremos.",
                    BoundingMethod.Circle => "El círculo mínimo toca los puntos extremos.",
                    _ => "La extensión toca los puntos extremos.",
                };
                return "Atención: esta ventana se calcula a partir de los mismos puntos, por lo que su área es la mínima que los contiene. "
                       + tight + " La intensidad λ tiende a salir sobrestimada y los tests pueden inclinarse hacia la regularidad cerca del borde. "
                       + "Si conoce la región de estudio real, use una capa de polígonos.";
            }
        }

        public bool HasWindowWarning => !string.IsNullOrEmpty(WindowWarning);

        private string _lastWindowKey;

        private bool _showWindowOnMap = true;
        /// <summary>Si está marcado, la ventana calculada a partir de los puntos se agrega al mapa como PP_Ventana.</summary>
        public bool ShowWindowOnMap
        {
            get => _showWindowOnMap;
            set
            {
                SetProperty(ref _showWindowOnMap, value);
                _lastWindowKey = null;
            }
        }

        private bool _selectedOnly;
        public bool SelectedOnly
        {
            get => _selectedOnly;
            set
            {
                SetProperty(ref _selectedOnly, value);
                if (SelectedMarkField != null) _ = RefreshMarkTypesAsync();
            }
        }

        private int _selectedTab = (int)AnalyzerTab.Data; // un panel nuevo empieza en «1 · Datos»
        public int SelectedTab
        {
            get => _selectedTab;
            set => SetProperty(ref _selectedTab, value);
        }

        private void RefreshLayersOnUi()
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess()) RefreshLayers();
            else dispatcher.BeginInvoke(new Action(RefreshLayers));
        }

        private void RefreshLayers()
        {
            var map = MapView.Active?.Map;
            var layers = map?.GetLayersAsFlattenedList().OfType<FeatureLayer>().ToList() ?? new List<FeatureLayer>();
            // Las capas guardadas en el proyecto tienen prioridad hasta que aparecen en el mapa.
            string prevPoint = _pendingPointUri ?? PointLayer?.Layer?.URI;
            string prevWindow = _pendingWindowUri ?? WindowLayer?.Layer?.URI;
            var prevMethod = _pendingWindowMethod ?? (WindowLayer?.Layer == null ? WindowLayer?.Method : null);

            PointLayers.Clear();
            foreach (var l in layers.Where(l => l.ShapeType == ArcGIS.Core.CIM.esriGeometryType.esriGeometryPoint
                                             || l.ShapeType == ArcGIS.Core.CIM.esriGeometryType.esriGeometryMultipoint))
                PointLayers.Add(new LayerItem(l, l.Name));

            WindowLayers.Clear();
            // Métodos de Minimum Bounding Geometry de ArcGIS, calculados sobre los puntos.
            foreach (var m in new[] { BoundingMethod.Envelope, BoundingMethod.RectangleByArea, BoundingMethod.RectangleByWidth,
                                      BoundingMethod.ConvexHull, BoundingMethod.Circle })
                WindowLayers.Add(new LayerItem(null, $"({PatternLoader.BoundingMethodName(m)})", m));
            foreach (var l in layers.Where(l => l.ShapeType == ArcGIS.Core.CIM.esriGeometryType.esriGeometryPolygon))
                WindowLayers.Add(new LayerItem(l, l.Name));

            PointLayer = PointLayers.FirstOrDefault(i => i.Layer.URI == prevPoint) ?? PointLayers.FirstOrDefault();
            WindowLayer = WindowLayers.FirstOrDefault(i => i.Layer != null && i.Layer.URI == prevWindow)
                          ?? WindowLayers.FirstOrDefault(i => i.Layer == null && i.Method == prevMethod)
                          ?? WindowLayers[0];
            if (_pendingPointUri != null && PointLayer?.Layer?.URI == _pendingPointUri) _pendingPointUri = null;
            if (_pendingWindowUri != null && WindowLayer?.Layer?.URI == _pendingWindowUri) _pendingWindowUri = null;
            if (_pendingWindowMethod != null && WindowLayer?.Layer == null && WindowLayer?.Method == _pendingWindowMethod) _pendingWindowMethod = null;
            RefreshCovariateLayers();
        }

        #endregion

        #region Parámetros

        public IReadOnlyList<Choice<Alternative>> Alternatives { get; }
        public IReadOnlyList<Choice<KernelType>> Kernels { get; }
        public IReadOnlyList<Choice<BandwidthMethod>> BandwidthMethods { get; }
        public IReadOnlyList<Choice<EdgeCorrection>> EdgeCorrections { get; }
        public IReadOnlyList<Choice<QuadratSizeRule>> QuadratRules { get; }

        public IReadOnlyList<Choice<QuadratForm>> QuadratShapes { get; } = new[]
        {
            new Choice<QuadratForm>(QuadratForm.Square, "Cuadrados"),
            new Choice<QuadratForm>(QuadratForm.Hexagon, "Hexágonos"),
            new Choice<QuadratForm>(QuadratForm.Triangle, "Triángulos"),
            new Choice<QuadratForm>(QuadratForm.RasterClasses, "Teselas por clases de un ráster"),
            new Choice<QuadratForm>(QuadratForm.PolygonTiles, "Teselas de una capa de polígonos"),
        };

        private Choice<QuadratForm> _quadratShape;
        public Choice<QuadratForm> QuadratShapeChoice
        {
            get => _quadratShape ??= QuadratShapes[0];
            set
            {
                SetProperty(ref _quadratShape, value ?? QuadratShapes[0]);
                NotifyPropertyChanged(nameof(IsSquareQuadrat));
                NotifyPropertyChanged(nameof(IsGridQuadrat));
                NotifyPropertyChanged(nameof(IsRasterTess));
                NotifyPropertyChanged(nameof(IsPolygonTess));
            }
        }

        /// <summary>Las filas solo se eligen con cuadrados; con hexágonos y triángulos salen del tamaño de celda.</summary>
        public bool IsSquareQuadrat => QuadratShapeChoice.Value == QuadratForm.Square;

        private Choice<QuadratSizeRule> _quadratRule;
        public Choice<QuadratSizeRule> QuadratRule
        {
            get => _quadratRule;
            set => SetProperty(ref _quadratRule, value);
        }

        private Choice<Alternative> _alternative;
        public Choice<Alternative> SelectedAlternative
        {
            get => _alternative;
            set => SetProperty(ref _alternative, value);
        }

        private string _quadratColumns = "4";
        public string QuadratColumns
        {
            get => _quadratColumns;
            set => SetProperty(ref _quadratColumns, value);
        }

        private string _quadratRows = "4";
        public string QuadratRows
        {
            get => _quadratRows;
            set => SetProperty(ref _quadratRows, value);
        }

        private Choice<KernelType> _kernel;
        public Choice<KernelType> Kernel
        {
            get => _kernel;
            set => SetProperty(ref _kernel, value);
        }

        private Choice<BandwidthMethod> _bandwidthMethod;
        public Choice<BandwidthMethod> BandwidthMethodChoice
        {
            get => _bandwidthMethod;
            set
            {
                SetProperty(ref _bandwidthMethod, value);
                NotifyPropertyChanged(nameof(IsManualBandwidth));
            }
        }

        public bool IsManualBandwidth => _bandwidthMethod?.Value == BandwidthMethod.Manual;

        private string _sigma = "";
        public string Sigma
        {
            get => _sigma;
            set => SetProperty(ref _sigma, value);
        }

        private Choice<EdgeCorrection> _edgeCorrection;
        public Choice<EdgeCorrection> EdgeCorrectionChoice
        {
            get => _edgeCorrection;
            set => SetProperty(ref _edgeCorrection, value);
        }

        private string _cellSize = "";
        /// <summary>Tamaño de celda del ráster; vacío = lado mayor de la ventana / 250.</summary>
        public string CellSize
        {
            get => _cellSize;
            set => SetProperty(ref _cellSize, value);
        }

        #endregion

        #region Estado y resultados

        private bool _isBusy;
        public bool IsRunning
        {
            get => _isBusy;
            set
            {
                SetProperty(ref _isBusy, value);
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }

        private string _status = "Elija una capa de puntos y un análisis.";
        public string Status
        {
            get => _status;
            set => SetProperty(ref _status, value);
        }

        private string _results = "";
        public string Results
        {
            get => _results;
            set => SetProperty(ref _results, value);
        }

        public ICommand RefreshLayersCommand { get; }
        public ICommand ValidateCommand { get; }
        public ICommand NearestNeighbourCommand { get; }
        public ICommand QuadratCommand { get; }
        public ICommand SuggestGridCommand { get; }
        public ICommand KernelCommand { get; }
        public ICommand OpenLogCommand { get; } = new RelayCommand(() =>
        {
            try { ActionLog.Open(); }
            catch (Exception ex) { ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show("No se pudo abrir el registro: " + ex.Message); }
        }, () => true);

        private bool CanRun() => !IsRunning && PointLayer?.Layer != null;

        #endregion

        #region Ejecución

        /// <param name="usePopulation">Solo la densidad kernel usa el campo de población.</param>
        private async Task<LoadedPattern> LoadAsync(bool usePopulation = false)
        {
            Status = "Leyendo capas…";
            var pointLayer = PointLayer?.Layer;
            var windowLayer = WindowLayer?.Layer;
            var method = WindowLayer?.Method ?? BoundingMethod.Envelope;
            bool selectedOnly = SelectedOnly;
            string population = usePopulation ? SelectedPopulationField : null;
            var unit = ReportUnitChoice.Value;
            var data = await QueuedTask.Run(() => PatternLoader.Load(pointLayer, windowLayer, method, selectedOnly, population, unit: unit));

            // La ventana calculada con Minimum Bounding Geometry se muestra en el mapa (PP_Ventana),
            // solo cuando cambia: otro método, otra capa de puntos u otra selección.
            if (windowLayer == null && ShowWindowOnMap)
            {
                string key = $"{pointLayer?.URI}|{method}|{data.Pattern.Count}|{data.WindowPolygon.Area:R}";
                if (key != _lastWindowKey)
                {
                    Status = "Dibujando la ventana de estudio…";
                    await WindowLayerWriter.WriteAndAddAsync(data, pointLayer);
                    _lastWindowKey = key;
                }
            }
            return data;
        }

        private async Task RunAsync(Func<LoadedPattern, string> analysis, string name)
        {
            if (IsRunning) return;
            IsRunning = true;
            try
            {
                ActionLog.Info(name + ": inicio", DescribeParameters(name));
                var data = await LoadAsync();
                Status = "Calculando…";
                string text = await Task.Run(() => analysis(data));
                Results = Header(data) + text;
                Status = "Listo.";
                ActionLog.Info(name + ": listo", $"{data.PointLayerName}, {data.Pattern.Count} puntos, ventana {data.WindowDescription}");
                await RecordRunAsync(name, data);
            }
            catch (Exception ex)
            {
                ActionLog.Error(name, ex);
                Status = "No se pudo completar el análisis.";
                Results = "Error: " + ex.Message;
            }
            finally
            {
                IsRunning = false;
            }
        }

        private static string Header(LoadedPattern d)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Capa: {d.PointLayerName}   Ventana: {d.WindowDescription}");
            sb.AppendLine($"Sistema de coordenadas: {d.SpatialReference.Name}");
            if (d.Scale != 1) sb.AppendLine(d.UnitsDescription);
            sb.AppendLine(new string('─', 60));
            return sb.ToString();
        }

        private static string AnalyzeData(LoadedPattern d) =>
            ExplorationReport.Summary(d.Pattern, d.Discarded, d.Duplicates, d.Unit);

        private bool _drawNearestNeighbourLines = true;
        /// <summary>Si está marcado, el análisis agrega al mapa la capa de líneas al vecino más cercano.</summary>
        public bool DrawNearestNeighbourLines
        {
            get => _drawNearestNeighbourLines;
            set => SetProperty(ref _drawNearestNeighbourLines, value);
        }

        private async Task RunNearestNeighbourAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            // La curva ANN(k) y el histograma son opcionales: se borran antes de cada corrida y solo vuelven si se piden.
            ClearNearestNeighbourPlots();
            try
            {
                _mcRunSeed = null; // se sortea más adelante; no mostrar la de la corrida anterior
                string nnPath = null; ActionLog.Info(HistoryNearestNeighbour + ": inicio", DescribeParameters(HistoryNearestNeighbour));
                var alt = SelectedAlternative.Value;
                bool draw = DrawNearestNeighbourLines;
                var pointLayer = PointLayer?.Layer;
                var data = await LoadAsync();
                Status = "Calculando…";
                var x = data.Pattern;
                var (text, nnd, nn) = await Task.Run(() =>
                {
                    var d = NearestNeighbour.Distances(x);
                    var ce = ClarkEvans.Compute(x, ClarkEvansCorrection.None, alt, d);
                    var donnelly = x.Window.IsRectangle ? ClarkEvans.Compute(x, ClarkEvansCorrection.Donnelly, alt, d) : null;
                    string t = AnalyzeData(data) + Environment.NewLine
                             + ExplorationReport.Intensity(IntensityAnalysis.Compute(x), data.Unit) + Environment.NewLine
                             + ExplorationReport.NearestNeighbour(d, ce, donnelly, data.Unit);
                    return (t, d, draw ? NearestNeighbour.Indices(x) : null);
                });

                if (draw)
                {
                    Status = "Dibujando las líneas al vecino más cercano…";
                    nnPath = await NearestNeighbourLayerWriter.WriteAndAddAsync(data, nn, nnd, pointLayer);
                    text += Environment.NewLine + $"  Capa de líneas al vecino más cercano: {nnPath}" + Environment.NewLine;
                }
                var (extra, extraOutputs) = await RunNearestNeighbourExtrasAsync(data, token);
                text += extra;
                if (extraOutputs.Count > 0)
                {
                    text += Environment.NewLine + "  Tabla: " + string.Join(", ", extraOutputs) + Environment.NewLine;
                    nnPath = string.Join("; ", new[] { nnPath }.Concat(extraOutputs).Where(p => p != null));
                }
                Results = Header(data) + text;
                Status = draw ? "Listo. Las líneas se agregaron al mapa (reemplazan las anteriores)." : "Listo.";
                ActionLog.Info(HistoryNearestNeighbour + ": listo", $"{data.PointLayerName}, {data.Pattern.Count} puntos" + (nnPath == null ? "" : $"; capa {nnPath}"));
                await RecordRunAsync(HistoryNearestNeighbour, data, nnPath);
            }
            catch (OperationCanceledException)
            {
                ActionLog.Warning(HistoryNearestNeighbour, "cancelado por el usuario");
                Status = "Cálculo cancelado.";
            }
            catch (Exception ex)
            {
                ActionLog.Error(HistoryNearestNeighbour, ex);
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

        private string SuggestGrid(LoadedPattern d)
        {
            if (!IsGridQuadrat) throw new InvalidOperationException("La grilla óptima es para cuadrados, hexágonos o triángulos; con teselas, las clases las fija la covariable.");
            var g = QuadratGrid.Suggest(d.Pattern, QuadratRule.Value, ToShape(QuadratShapeChoice.Value));
            // Las cajas de texto se actualizan en el hilo de la interfaz.
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                QuadratColumns = g.Columns.ToString(CultureInfo.CurrentCulture);
                QuadratRows = g.Rows.ToString(CultureInfo.CurrentCulture);
            });
            return ExplorationReport.QuadratGrid(g, d.Pattern.Count);
        }

        private async Task RunQuadratsAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            try
            {
                if (!IsGridQuadrat)
                {
                    await RunTessellationAsync();
                    return;
                }
                ActionLog.Info(HistoryQuadrats + ": inicio", DescribeParameters(HistoryQuadrats));
                var shape = ToShape(QuadratShapeChoice.Value);
                int nx = ParseInt(QuadratColumns, "columnas");
                int ny = shape == QuadratShape.Square ? ParseInt(QuadratRows, "filas") : 0;
                var alternative = SelectedAlternative.Value;
                var pointLayer = PointLayer?.Layer;
                var data = await LoadAsync();
                Status = "Calculando…";
                var r = await Task.Run(() => QuadratTest.Compute(data.Pattern, shape, nx, ny, alternative));
                if (shape != QuadratShape.Square) QuadratRows = r.Rows.ToString(CultureInfo.CurrentCulture);

                Status = "Creando la capa de cuadrantes…";
                string path = await QuadratLayerWriter.WriteAndAddAsync(r, data, pointLayer);

                Results = Header(data) + ExplorationReport.Quadrats(r)
                          + Environment.NewLine + $"  Capa de cuadrantes: {path}" + Environment.NewLine
                          + Environment.NewLine + ExplorationReport.QuadratGuide();
                Status = "Listo. La capa de cuadrantes se agregó al mapa (reemplaza la anterior).";
                ActionLog.Info(HistoryQuadrats + ": listo", $"{r.Quadrats.Count} cuadrantes, χ² = {r.ChiSquared.ToString("G6", CultureInfo.InvariantCulture)}, p = {r.PValue.ToString("G4", CultureInfo.InvariantCulture)}; capa {path}");
                await RecordRunAsync(HistoryQuadrats, data, path);
            }
            catch (Exception ex)
            {
                ActionLog.Error(HistoryQuadrats, ex);
                Status = "No se pudo completar el análisis.";
                Results = "Error: " + ex.Message;
            }
            finally
            {
                IsRunning = false;
            }
        }

        private async Task RunKernelAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            try
            {
                ActionLog.Info(HistoryKernel + ": inicio", DescribeParameters(HistoryKernel));
                var data = await LoadAsync(usePopulation: true);
                var x = data.Pattern;
                var kernel = Kernel.Value;
                var method = BandwidthMethodChoice.Value;
                var edge = EdgeCorrectionChoice.Value;
                double? manualSigma = method == BandwidthMethod.Manual ? ParseDouble(Sigma, "σ") : null;
                double? cell = string.IsNullOrWhiteSpace(CellSize) ? null : ParseDouble(CellSize, "tamaño de celda");

                Status = method == BandwidthMethod.LikelihoodCrossValidation ? "Eligiendo el ancho de banda…" : "Calculando la superficie…";
                var (options, grid, note) = await Task.Run(() =>
                {
                    double sigma;
                    string bwNote;
                    switch (method)
                    {
                        case BandwidthMethod.LikelihoodCrossValidation:
                            var sel = Bandwidth.LikelihoodCrossValidation(x, kernel: kernel);
                            sigma = sel.Sigma;
                            bwNote = sel.AtBoundary
                                ? "validación cruzada; el óptimo quedó en el extremo del rango probado"
                                : "validación cruzada por verosimilitud";
                            break;
                        case BandwidthMethod.Manual:
                            sigma = manualSigma.Value;
                            bwNote = "manual";
                            break;
                        case BandwidthMethod.SilvermanArcGis:
                            var sv = Bandwidth.SilvermanArcGis(x, data.Population);
                            sigma = sv.Sigma;
                            string u = data.Unit;
                            bwNote = "regla de Silverman de ArcGIS: radio de búsqueda "
                                     + sv.SearchRadius.ToString("G6", CultureInfo.CurrentCulture) + $" {u} "
                                     + "(el de Kernel Density con su kernel cuártico; σ = radio/√8). "
                                     + "Distancia estándar " + sv.StandardDistance.ToString("G6", CultureInfo.CurrentCulture)
                                     + $" {u}, mediana de distancias al centro medio "
                                     + sv.MedianDistance.ToString("G6", CultureInfo.CurrentCulture) + $" {u}";
                            break;
                        default:
                            sigma = Bandwidth.ScottIsotropic(x);
                            bwNote = "regla de Scott";
                            break;
                    }
                    var opts = new KernelOptions(sigma, kernel, edge);
                    var b = x.Window.Bounds;
                    double cellSize = cell ?? Math.Max(b.Width, b.Height) / 250.0;
                    return (opts, KernelDensity.OnSquareGrid(x, opts, cellSize, population: data.Population), bwNote);
                });

                Status = "Guardando el ráster…";
                // Un ráster por tipo de kernel (PP_Densidad_Gaussiano, PP_Densidad_Disco…): se reemplaza solo el del mismo
                // tipo, así se pueden comparar kernels en el mapa. Rampa «Cold to Hot Diverging»: azul bajo, rojo alto.
                string name = KernelRasterName(kernel);
                string path = await DensityRasterWriter.WriteAndAddAsync(grid, data.SpatialReference, name, replace: true, scale: data.Scale,
                                                                        rampName: ColorRamps.ColdToHot);

                string popNote = data.Population == null ? "" :
                    (data.NullPopulation > 0 ? $"  {data.NullPopulation} entidades con «{data.PopulationField}» nulo cuentan 0." + Environment.NewLine : "")
                    + (method is BandwidthMethod.Scott or BandwidthMethod.LikelihoodCrossValidation
                        ? "  Nota: el ancho de banda de Scott y el de validación cruzada no usan la población; el de Silverman sí." + Environment.NewLine
                        : "");
                Results = Header(data) + ExplorationReport.Kernel(options, grid, data.Unit, note, data.PopulationField) + popNote
                          + $"  Ráster: {path} (reemplaza solo el anterior del mismo kernel; rampa «{ColorRamps.ColdToHot}», azul = baja, rojo = alta)" + Environment.NewLine;
                if (manualSigma == null) Sigma = options.Sigma.ToString("G6", CultureInfo.CurrentCulture);
                Status = "Listo. La superficie se agregó al mapa.";
                ActionLog.Info(HistoryKernel + ": listo", $"σ = {options.Sigma.ToString("G6", CultureInfo.InvariantCulture)}, {grid.Columns} × {grid.Rows} celdas; ráster {path}");
                await RecordRunAsync(HistoryKernel, data, path);
            }
            catch (Exception ex)
            {
                ActionLog.Error(HistoryKernel, ex);
                Status = "No se pudo completar el análisis.";
                Results = "Error: " + ex.Message;
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>Nombre del ráster de densidad según el kernel (sin tildes ni espacios).</summary>
        internal static string KernelRasterName(KernelType kernel) => "PP_Densidad_" + kernel switch
        {
            KernelType.Gaussian => "Gaussiano",
            KernelType.Quartic => "Cuartico",
            KernelType.Epanechnikov => "Epanechnikov",
            KernelType.Linear => "Lineal",
            KernelType.Cosine => "Coseno",
            KernelType.Exponential => "Exponencial",
            KernelType.Disc => "Disco",
            _ => kernel.ToString(),
        };

        private static int ParseInt(string text, string what)
        {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int v) && v > 0) return v;
            throw new FormatException($"El número de {what} debe ser un entero positivo.");
        }

        private static double ParseDouble(string text, string what)
        {
            if ((double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v)
                 || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) && v > 0)
                return v;
            throw new FormatException($"El valor de {what} debe ser un número positivo.");
        }

        #endregion
    }

    /// <summary>Botón que abre el analizador en una pestaña.</summary>
    internal abstract class ShowAnalyzerButtonBase : Button
    {
        protected abstract AnalyzerTab Tab { get; }
        protected override void OnClick() => AnalyzerDockpaneViewModel.Show(Tab);
    }

    internal class ShowAnalyzerButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Data;
    }

    internal class NearestNeighbourButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.NearestNeighbour;
    }

    internal class QuadratButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Quadrats;
    }

    internal class KernelButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Kernel;
    }
}
