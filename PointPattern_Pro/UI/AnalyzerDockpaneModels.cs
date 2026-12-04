using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPattern_Pro.Data;
using PointPatterns;
using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Marked;
using PointPatterns.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    internal enum ModelAnalysis
    {
        Fit,
        Compare,
        Simulate,
        SimulateParametric,
    }

    internal enum ModelKind
    {
        Homogeneous,
        Inhomogeneous,
    }

    /// <summary>Una capa del mapa que puede entrar al modelo como covariable.</summary>
    internal sealed class CovariateItem : PropertyChangedBase
    {
        public CovariateItem(string uri, string layerName, bool isRaster, string key, string kindText)
        {
            Uri = uri;
            LayerName = layerName;
            IsRaster = isRaster;
            Key = key;
            Label = $"{kindText}: {layerName}";
            _form = Forms[0];
        }

        public string Uri { get; }
        public string LayerName { get; }
        public bool IsRaster { get; }
        /// <summary>Nombre de la covariable en los coeficientes.</summary>
        public string Key { get; }
        public string Label { get; }

        public static IReadOnlyList<Choice<TermForm>> Forms { get; } = new[]
        {
            new Choice<TermForm>(TermForm.Linear, "Lineal"),
            new Choice<TermForm>(TermForm.Quadratic, "Cuadrática"),
            new Choice<TermForm>(TermForm.Log, "Logaritmo"),
        };

        public IReadOnlyList<Choice<TermForm>> FormChoices => Forms;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                SetProperty(ref _isSelected, value);
                Changed?.Invoke();
            }
        }

        private Choice<TermForm> _form;
        public Choice<TermForm> Form
        {
            get => _form;
            set
            {
                SetProperty(ref _form, value ?? Forms[0]);
                Changed?.Invoke();
            }
        }

        public event Action Changed;
    }

    /// <summary>Lo que la pestaña Interacción concluyó sobre una capa, para conectarlo con el modelamiento.</summary>
    internal sealed record InteractionNote(string PointLayerUri, string Function, string Conclusion, string[] Hints)
    {
        /// <summary>Tipo de cada pista (EscalaCumulos, RadioInhibicion, NucleoDuro…) y su distancia, para proponer r.</summary>
        public string[] HintKinds { get; init; }
        public double?[] HintDistances { get; init; }
    }

    /// <summary>Pestaña «Modelos» (fase 4): modelos de Poisson homogéneo, inhomogéneo y multitipo.</summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryModelFit = "Modelos: ajuste de Poisson";
        private const string HistoryModelCompare = "Modelos: comparación";
        private const string HistoryModelSimulate = "Modelos: simulación";
        private const string LurkingX = "(coordenada x)";
        private const string LurkingY = "(coordenada y)";

        public IReadOnlyList<Choice<ModelAnalysis>> ModelAnalyses { get; } = new[]
        {
            new Choice<ModelAnalysis>(ModelAnalysis.Fit, "Ajustar un modelo"),
            new Choice<ModelAnalysis>(ModelAnalysis.Compare, "Comparar los modelos ajustados (AIC)"),
            // Las simulaciones están en la pestaña Simulación.
        };

        public IReadOnlyList<Choice<ModelKind>> ModelKinds { get; } = new[]
        {
            new Choice<ModelKind>(ModelKind.Inhomogeneous, "Poisson inhomogéneo (covariables o tendencia)"),
            new Choice<ModelKind>(ModelKind.Homogeneous, "Poisson homogéneo (intensidad constante)"),
        };

        public IReadOnlyList<Choice<SpatialTrend>> ModelTrends { get; } = new[]
        {
            new Choice<SpatialTrend>(SpatialTrend.None, "Ninguna"),
            new Choice<SpatialTrend>(SpatialTrend.Linear, "Lineal en x, y (un plano)"),
            new Choice<SpatialTrend>(SpatialTrend.Quadratic, "Cuadrática en x, y"),
        };

        #region Parámetros

        private Choice<ModelAnalysis> _modelAnalysis;
        public Choice<ModelAnalysis> ModelAnalysisChoice
        {
            get => _modelAnalysis ??= ModelAnalyses[0];
            set
            {
                SetProperty(ref _modelAnalysis, value ?? ModelAnalyses[0]);
                NotifyPropertyChanged(nameof(IsModelFit));
                NotifyPropertyChanged(nameof(IsModelCompare));
                NotifyPropertyChanged(nameof(IsModelSimulate));
                NotifyPropertyChanged(nameof(IsModelSimulateParametric));
                NotifyPropertyChanged(nameof(IsAnyModelSimulation));
                NotifyPropertyChanged(nameof(ModelCommandText));
            }
        }

        public bool IsModelFit => ModelAnalysisChoice.Value == ModelAnalysis.Fit;
        public bool IsModelCompare => ModelAnalysisChoice.Value == ModelAnalysis.Compare;
        public bool IsModelSimulate => ModelAnalysisChoice.Value == ModelAnalysis.Simulate;
        public bool IsModelSimulateParametric => ModelAnalysisChoice.Value == ModelAnalysis.SimulateParametric;
        public bool IsAnyModelSimulation => IsModelSimulate || IsModelSimulateParametric;
        public string ModelCommandText => ModelAnalysisChoice.Value switch
        {
            ModelAnalysis.Compare => "Comparar",
            ModelAnalysis.Simulate => "Simular",
            ModelAnalysis.SimulateParametric => "Simular",
            _ => "Ajustar",
        };

        private Choice<ModelKind> _modelKind;
        public Choice<ModelKind> ModelKindChoice
        {
            get => _modelKind ??= ModelKinds[0];
            set
            {
                SetProperty(ref _modelKind, value ?? ModelKinds[0]);
                NotifyPropertyChanged(nameof(IsInhomogeneousModel));
            }
        }

        public bool IsInhomogeneousModel => ModelKindChoice.Value == ModelKind.Inhomogeneous;

        private bool _modelMultitype;
        /// <summary>El tipo (campo de marca de la pestaña Marcas) entra como factor.</summary>
        public bool ModelMultitype
        {
            get => _modelMultitype;
            set => SetProperty(ref _modelMultitype, value);
        }

        private bool _modelTypeInteraction;
        public bool ModelTypeInteraction
        {
            get => _modelTypeInteraction;
            set => SetProperty(ref _modelTypeInteraction, value);
        }

        /// <summary>Texto junto a la casilla multitipo: el campo de marca elegido, o cómo elegirlo.</summary>
        public string ModelMarkFieldText => SelectedMarkField == null
            ? "Elija el campo de marca (especie o tipo) en la pestaña Marcas para habilitarlo."
            : $"Campo de marca: «{SelectedMarkField}» (pestaña Marcas).";

        public bool CanModelMultitype => SelectedMarkField != null;

        public ObservableCollection<CovariateItem> ModelCovariates { get; } = new();

        private bool _hasModelCovariates;
        public bool HasModelCovariates { get => _hasModelCovariates; set => SetProperty(ref _hasModelCovariates, value); }

        private Choice<SpatialTrend> _modelTrend;
        public Choice<SpatialTrend> ModelTrend
        {
            get => _modelTrend ??= ModelTrends[0];
            set => SetProperty(ref _modelTrend, value ?? ModelTrends[0]);
        }

        private string _modelDummyGrid = "";
        public string ModelDummyGrid { get => _modelDummyGrid; set => SetProperty(ref _modelDummyGrid, value); }

        private bool _modelDropOne = true;
        public bool ModelDropOne { get => _modelDropOne; set => SetProperty(ref _modelDropOne, value); }

        private bool _modelIntensityRaster = true;
        public bool ModelIntensityRaster { get => _modelIntensityRaster; set => SetProperty(ref _modelIntensityRaster, value); }

        private bool _modelPerTypeRasters;
        public bool ModelPerTypeRasters { get => _modelPerTypeRasters; set => SetProperty(ref _modelPerTypeRasters, value); }

        private string _modelCellSize = "";
        public string ModelCellSize { get => _modelCellSize; set => SetProperty(ref _modelCellSize, value); }

        private bool _modelResidualRaster;
        public bool ModelResidualRaster { get => _modelResidualRaster; set => SetProperty(ref _modelResidualRaster, value); }

        private string _modelResidualSigma = "";
        public string ModelResidualSigma { get => _modelResidualSigma; set => SetProperty(ref _modelResidualSigma, value); }

        private bool _modelQuadratTest = true;
        public bool ModelQuadratTest { get => _modelQuadratTest; set => SetProperty(ref _modelQuadratTest, value); }

        private string _modelQuadratColumns = "4";
        public string ModelQuadratColumns { get => _modelQuadratColumns; set => SetProperty(ref _modelQuadratColumns, value); }

        private string _modelQuadratRows = "4";
        public string ModelQuadratRows { get => _modelQuadratRows; set => SetProperty(ref _modelQuadratRows, value); }

        private bool _modelLurking;
        public bool ModelLurking { get => _modelLurking; set => SetProperty(ref _modelLurking, value); }

        public ObservableCollection<string> LurkingCovariates { get; } = new() { LurkingX, LurkingY };

        private string _modelLurkingCovariate = LurkingX;
        public string ModelLurkingCovariate { get => _modelLurkingCovariate; set => SetProperty(ref _modelLurkingCovariate, value ?? LurkingX); }

        private bool _modelEnvelope;
        public bool ModelEnvelope { get => _modelEnvelope; set => SetProperty(ref _modelEnvelope, value); }

        private string _modelEnvelopeSimulations = "99";
        public string ModelEnvelopeSimulations { get => _modelEnvelopeSimulations; set => SetProperty(ref _modelEnvelopeSimulations, value); }

        private Choice<EnvelopeType> _modelEnvelopeType;
        public Choice<EnvelopeType> ModelEnvelopeType { get => _modelEnvelopeType ??= EnvelopeTypes[0]; set => SetProperty(ref _modelEnvelopeType, value); }

        private bool _modelGlobalTests = true;
        public bool ModelGlobalTests { get => _modelGlobalTests; set => SetProperty(ref _modelGlobalTests, value); }

        private string _modelSeed = "";
        public string ModelSeed { get => _modelSeed; set => SetProperty(ref _modelSeed, value); }

        private bool _modelSaveTable = true;
        public bool ModelSaveTable { get => _modelSaveTable; set => SetProperty(ref _modelSaveTable, value); }

        private string _modelSimulations = "1";
        public string ModelSimulations { get => _modelSimulations; set => SetProperty(ref _modelSimulations, value); }

        private PlotData _modelPlot;
        public PlotData ModelPlot
        {
            get => _modelPlot;
            set
            {
                SetProperty(ref _modelPlot, value);
                NotifyPropertyChanged(nameof(HasModelPlot));
            }
        }

        public bool HasModelPlot => _modelPlot != null && _modelPlot.R.Length > 1;

        private string _lastModelText = "Todavía no se ajustó ningún modelo en esta sesión.";
        /// <summary>Descripción del último modelo ajustado (el que se simula).</summary>
        public string LastModelText { get => _lastModelText; set => SetProperty(ref _lastModelText, value); }

        public ICommand ModelCommand => _modelCommand ??= new RelayCommand(async () => await RunModelsAsync(), CanRunModel);
        private ICommand _modelCommand;

        private bool CanRunModel() => !IsRunning && (ModelAnalysisChoice.Value is ModelAnalysis.Compare or ModelAnalysis.SimulateParametric || PointLayer?.Layer != null);

        public ICommand SaveModelPlotCommand => _saveModelPlotCommand ??= new RelayCommand(() => SavePlotAs(ModelPlot), () => HasModelPlot);
        private ICommand _saveModelPlotCommand;

        public ICommand RefreshCovariatesCommand => _refreshCovariatesCommand ??= new RelayCommand(RefreshCovariateLayers, () => true);
        private ICommand _refreshCovariatesCommand;

        public ICommand ClearModelsCommand => _clearModelsCommand ??= new RelayCommand(() =>
        {
            _fittedModels.Clear();
            Status = "Se vació la lista de modelos ajustados.";
            MarkDirty();
        }, () => !IsRunning && _fittedModels.Count > 0);
        private ICommand _clearModelsCommand;

        #endregion

        #region Covariables

        // Covariables guardadas en el proyecto (URI → forma) que todavía no aparecieron en el mapa.
        private Dictionary<string, TermForm> _pendingCovariates;

        private void RefreshCovariateLayers()
        {
            var map = MapView.Active?.Map;
            var selected = _pendingCovariates ?? ModelCovariates.Where(c => c.IsSelected).ToDictionary(c => c.Uri, c => c.Form.Value);
            var items = new List<CovariateItem>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string Unique(string key)
            {
                string k = key;
                for (int i = 2; !used.Add(k); i++) k = key + "_" + i;
                return k;
            }
            if (map != null)
            {
                var pointUri = PointLayer?.Layer?.URI;
                foreach (var l in map.GetLayersAsFlattenedList())
                {
                    if (l.Name.StartsWith("PP_", StringComparison.OrdinalIgnoreCase)) continue; // salidas del propio add-in
                    if (l is RasterLayer rl)
                        items.Add(new CovariateItem(rl.URI, rl.Name, true, Unique(Covariates.CleanName(rl.Name)), "Ráster"));
                    else if (l is FeatureLayer fl && fl.URI != pointUri)
                    {
                        string kind = fl.ShapeType switch
                        {
                            ArcGIS.Core.CIM.esriGeometryType.esriGeometryPolyline => "Distancia a líneas",
                            ArcGIS.Core.CIM.esriGeometryType.esriGeometryPolygon => "Distancia a polígonos",
                            ArcGIS.Core.CIM.esriGeometryType.esriGeometryPoint or ArcGIS.Core.CIM.esriGeometryType.esriGeometryMultipoint => "Distancia a puntos",
                            _ => null,
                        };
                        if (kind == null) continue;
                        items.Add(new CovariateItem(fl.URI, fl.Name, false, Unique("dist_" + Covariates.CleanName(fl.Name)), kind));
                    }
                }
            }
            foreach (var c in ModelCovariates) c.Changed -= OnCovariateChanged;
            ModelCovariates.Clear();
            foreach (var c in items)
            {
                if (selected.TryGetValue(c.Uri, out var form))
                {
                    c.Form = CovariateItem.Forms.First(f => f.Value == form);
                    c.IsSelected = true;
                }
                c.Changed += OnCovariateChanged;
                ModelCovariates.Add(c);
            }
            if (_pendingCovariates != null && _pendingCovariates.Keys.All(k => items.Any(i => i.Uri == k))) _pendingCovariates = null;
            HasModelCovariates = ModelCovariates.Count > 0;
            RefreshLurkingChoices();
            RefreshEffectChoices();
            RefreshWorkshopLayers();
        }

        private void OnCovariateChanged()
        {
            RefreshLurkingChoices();
            RefreshEffectChoices();
            MarkDirty();
        }

        /// <summary>Covariables marcadas para el modelo (las que admiten gráfico de efecto).</summary>
        public ObservableCollection<string> EffectCovariates { get; } = new();

        private string _modelEffectCovariate;
        public string ModelEffectCovariate { get => _modelEffectCovariate; set => SetProperty(ref _modelEffectCovariate, value); }

        private void RefreshEffectChoices()
        {
            string prev = _modelEffectCovariate;
            var wanted = ModelCovariates.Where(c => c.IsSelected).Select(c => c.Key).ToList();
            if (!EffectCovariates.SequenceEqual(wanted))
            {
                EffectCovariates.Clear();
                foreach (var w in wanted) EffectCovariates.Add(w);
            }
            ModelEffectCovariate = EffectCovariates.Contains(prev) ? prev : EffectCovariates.FirstOrDefault();
        }

        private void RefreshLurkingChoices()
        {
            string prev = _modelLurkingCovariate;
            var wanted = new List<string>();
            wanted.AddRange(ModelCovariates.Where(c => c.IsSelected).Select(c => c.Key));
            wanted.AddRange(ModelCovariates.Where(c => !c.IsSelected).Select(c => c.Key));
            wanted.Add(LurkingX);
            wanted.Add(LurkingY);
            if (LurkingCovariates.SequenceEqual(wanted)) return;
            LurkingCovariates.Clear();
            foreach (var w in wanted) LurkingCovariates.Add(w);
            ModelLurkingCovariate = LurkingCovariates.Contains(prev) ? prev : LurkingCovariates[0];
        }

        private void MarkDirty()
        {
            if (_applyingSettings) return;
            try { ArcGIS.Desktop.Core.Project.Current?.SetDirty(true); } catch (Exception) { /* sin proyecto */ }
        }

        /// <summary>Lee las capas elegidas (y, para la variable al acecho, una no elegida) como covariables del núcleo.</summary>
        private async Task<Dictionary<string, Covariate>> LoadCovariatesAsync(IEnumerable<CovariateItem> items, LoadedPattern data)
        {
            var result = new Dictionary<string, Covariate>();
            var map = MapView.Active?.Map ?? throw new InvalidOperationException("Abra un mapa con las capas de covariables.");
            foreach (var item in items)
            {
                var layer = map.GetLayersAsFlattenedList().FirstOrDefault(l => l.URI == item.Uri)
                            ?? throw new InvalidOperationException($"La capa «{item.LayerName}» ya no está en el mapa activo.");
                Status = $"Leyendo la covariable «{item.LayerName}»…";
                if (layer is RasterLayer rl)
                    result[item.Key] = await CovariateLoader.ReadRasterAsync(rl, item.Key, data.SpatialReference, data.Pattern.Window, data.Scale);
                else if (layer is FeatureLayer fl)
                    result[item.Key] = await QueuedTask.Run(() => CovariateLoader.ReadDistance(fl, item.Key, data.SpatialReference, data.Scale));
            }
            return result;
        }

        #endregion

        #region Estado de la sesión

        private PoissonModel _lastModel;
        private LoadedPattern _lastModelData;
        private readonly List<FittedModelEntry> _fittedModels = new();
        private InteractionNote _interactionNote;
        private int? _modelRunSeed;

        private string DataKey(LoadedPattern d, bool multitype) =>
            $"{PointLayer?.Layer?.URI}|{WindowLayer?.Name}|{SelectedOnly}|{d.Pattern.Count}|{(multitype ? d.MarkField : "")}";

        private static string DataLabel(LoadedPattern d, bool multitype) =>
            $"capa «{d.PointLayerName}», ventana {d.WindowDescription}, {d.Pattern.Count} puntos" + (multitype ? $", marca «{d.MarkField}»" : "");

        private static readonly JsonSerializerOptions ModelJson = new()
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private string SerializeModelList()
        {
            try { return JsonSerializer.Serialize(_fittedModels, ModelJson); }
            catch (Exception) { return ""; }
        }

        private void DeserializeModelList(string json)
        {
            _fittedModels.Clear();
            if (string.IsNullOrEmpty(json)) return;
            try { _fittedModels.AddRange(JsonSerializer.Deserialize<List<FittedModelEntry>>(json, ModelJson) ?? new List<FittedModelEntry>()); }
            catch (Exception ex) { ActionLog.Warning("Modelos", "no se pudo restaurar la lista de modelos: " + ex.Message); }
        }

        private static string SerializeNote(InteractionNote n) => n == null ? "" : JsonSerializer.Serialize(n);

        private static InteractionNote DeserializeNote(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return JsonSerializer.Deserialize<InteractionNote>(json); }
            catch (Exception) { return null; }
        }

        /// <summary>Lo llama la pestaña Interacción al terminar, para conectar sus sugerencias con los modelos.</summary>
        private void RememberInteraction(string layerUri, FunctionKind kind, string conclusion, IReadOnlyList<InteractionReport.ModelingHint> hints, string unit)
        {
            _interactionNote = new InteractionNote(layerUri, InteractionReport.Symbol(kind), conclusion, hints.Select(h => h.Text(unit)).ToArray())
            {
                HintKinds = hints.Select(h => h.Kind).ToArray(),
                HintDistances = hints.Select(h => h.Distance).ToArray(),
            };
            NotifyPropertyChanged(nameof(ModelStructureHint));
        }

        #endregion

        #region Ejecución

        /// <param name="forced">Análisis pedido desde otra pestaña (Simulación); null = el elegido en Modelos.</param>
        private async Task RunModelsAsync(ModelAnalysis? forced = null)
        {
            if (IsRunning) return;
            IsRunning = true;
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            var analysis = forced ?? ModelAnalysisChoice.Value;
            // Un ajuste nuevo reemplaza los gráficos del anterior: los que no se pidan esta vez no deben quedar a la vista.
            if (analysis == ModelAnalysis.Fit) ClearModelPlots();
            string history = analysis switch
            {
                ModelAnalysis.Compare => HistoryModelCompare,
                ModelAnalysis.Simulate => HistoryModelSimulate,
                ModelAnalysis.SimulateParametric => HistoryParametric,
                _ => HistoryModelFit,
            };
            // La semilla de la corrida anterior no debe aparecer en el «inicio» de esta (se elige al simular).
            _modelRunSeed = null;
            try
            {
                ActionLog.Info(history + ": inicio", DescribeParameters(history));
                switch (analysis)
                {
                    case ModelAnalysis.Compare: await RunCompareAsync(); break;
                    case ModelAnalysis.Simulate: await RunSimulateAsync(token); break;
                    case ModelAnalysis.SimulateParametric: await RunParametricSimulationAsync(token); break;
                    default: await RunFitAsync(token); break;
                }
            }
            catch (OperationCanceledException)
            {
                ActionLog.Warning(history, "cancelado por el usuario");
                Status = "Cálculo cancelado.";
            }
            catch (Exception ex)
            {
                ActionLog.Error(history, ex);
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

        private async Task RunFitAsync(CancellationToken token)
        {
            if (!IsPoissonStructure)
            {
                await RunProcessFitAsync(token);
                return;
            }
            // Parámetros
            bool inhom = IsInhomogeneousModel;
            bool multitype = ModelMultitype;
            if (multitype && SelectedMarkField == null)
                throw new InvalidOperationException("Para el modelo multitipo, elija el campo de marca (especie o tipo) en la pestaña Marcas.");
            var chosen = inhom ? ModelCovariates.Where(c => c.IsSelected).ToList() : new List<CovariateItem>();
            var trend = inhom ? ModelTrend.Value : SpatialTrend.None;
            if (inhom && chosen.Count == 0 && trend == SpatialTrend.None)
                throw new InvalidOperationException("El modelo inhomogéneo necesita al menos una covariable o una tendencia en x, y (o elija el Poisson homogéneo).");
            var spec = new PoissonModelSpec
            {
                Terms = chosen.Select(c => new CovariateTerm(c.Key, c.Form.Value)).ToArray(),
                Trend = trend,
                Multitype = multitype,
                TypeInteraction = multitype && ModelTypeInteraction && (chosen.Count > 0 || trend != SpatialTrend.None),
            };
            int? nd = string.IsNullOrWhiteSpace(ModelDummyGrid) ? null : ParseInt(ModelDummyGrid, "puntos de la grilla de cuadratura");
            if (nd is < 8) throw new FormatException("Use una grilla de cuadratura de al menos 8 × 8.");
            bool dropOne = ModelDropOne;
            bool intensity = ModelIntensityRaster;
            bool perType = multitype && ModelPerTypeRasters;
            double? cell = string.IsNullOrWhiteSpace(ModelCellSize) ? null : ParseDouble(ModelCellSize, "tamaño de celda");
            bool residuals = ModelResidualRaster;
            double? sigmaRes = residuals && !string.IsNullOrWhiteSpace(ModelResidualSigma) ? ParseDouble(ModelResidualSigma, "σ de los residuos") : null;
            bool quadrat = ModelQuadratTest;
            int qc = quadrat ? ParseInt(ModelQuadratColumns, "columnas") : 0, qr = quadrat ? ParseInt(ModelQuadratRows, "filas") : 0;
            bool lurking = ModelLurking;
            string lurkName = ModelLurkingCovariate;
            bool envelope = ModelEnvelope;
            int nsim = envelope ? ParseInt(ModelEnvelopeSimulations, "simulaciones") : 0;
            if (envelope && nsim < 19) throw new FormatException("Use al menos 19 simulaciones (con 19, el nivel de un test global es 5 %).");
            _modelRunSeed = envelope ? NewSeed(ModelSeed) : null;
            var envOptions = envelope ? new EnvelopeOptions { Simulations = nsim, Type = ModelEnvelopeType.Value, Seed = _modelRunSeed.Value } : null;
            bool tests = envelope && ModelGlobalTests;
            bool saveTable = ModelSaveTable;
            var envFn = ModelEnvelopeFunctionChoice.Value;
            bool effect = ModelEffect;
            string effectKey = ModelEffectCovariate;

            // Datos
            LoadedPattern data;
            MarkedPattern mx = null;
            if (multitype) (data, mx) = await LoadMarkedAsync();
            else data = await LoadAsync();
            var x = data.Pattern;

            // Covariables (las del modelo y, si hace falta, la de la variable al acecho)
            var toLoad = chosen.ToList();
            var lurkItem = lurking ? ModelCovariates.FirstOrDefault(c => c.Key == lurkName) : null;
            if (lurkItem != null && !toLoad.Contains(lurkItem)) toLoad.Add(lurkItem);
            var covariates = await LoadCovariatesAsync(toLoad, data);
            var modelCovariates = chosen.ToDictionary(c => c.Key, c => covariates[c.Key]);
            Covariate lurkCov = !lurking ? null
                : lurkName == LurkingX ? new CoordinateCovariate(true)
                : lurkName == LurkingY ? new CoordinateCovariate(false)
                : covariates.TryGetValue(lurkName, out var lc) ? lc
                : throw new InvalidOperationException($"No se encontró la covariable «{lurkName}» para la variable al acecho.");

            var b = x.Window.Bounds;
            double cellSize = cell ?? Math.Max(b.Width, b.Height) / 250.0;
            double sigma = sigmaRes ?? Math.Min(b.Width, b.Height) / 8.0;
            int total = envOptions == null ? 0 : ModelEnvelopes.SimulationCount(envOptions);
            var progress = new Progress<int>(d => { if (IsRunning) Status = $"Envolvente: simulando y reajustando el modelo… {d} de {total}"; });

            Status = "Ajustando el modelo…";
            var r = await Task.Run(() =>
            {
                var m = mx != null ? PoissonModel.Fit(mx, spec, modelCovariates, nd, token) : PoissonModel.Fit(x, spec, modelCovariates, nd, token);
                token.ThrowIfCancellationRequested();
                LikelihoodRatioTest vsHom = null;
                if (!spec.IsHomogeneous)
                {
                    var hom = m.Refit(spec with { Terms = Array.Empty<CovariateTerm>(), Trend = SpatialTrend.None, TypeInteraction = false }, token);
                    vsHom = PoissonDiagnostics.Compare(hom.Summary, m.Summary);
                }
                var drops = dropOne && !spec.IsHomogeneous ? PoissonDiagnostics.DropOne(m, token) : null;
                var qt = quadrat ? PoissonDiagnostics.QuadratTest(m, qc, qr) : null;
                var lk = lurkCov != null ? PoissonDiagnostics.Lurking(m, lurkCov) : null;
                token.ThrowIfCancellationRequested();
                var grids = new List<(string Name, DensityGrid Grid)>();
                if (intensity)
                {
                    grids.Add(("PP_Intensidad_Poisson", m.IntensityGrid(cellSize, -1, token)));
                    if (perType)
                    {
                        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PP_Intensidad_Poisson" };
                        for (int k = 0; k < m.TypeCount; k++)
                            grids.Add((RasterName("PP_Intensidad_", m.Types[k], used), m.IntensityGrid(cellSize, k, token)));
                    }
                }
                DensityGrid res = residuals ? PoissonDiagnostics.SmoothedResiduals(m, sigma, cellSize, false, token) : null;
                SummaryFunction obs = null;
                EnvelopeResult env = null;
                GlobalTestResult dclf = null, mad = null;
                if (envOptions != null && envFn != ModelEnvelopeFunction.L)
                {
                    (obs, env) = ProcessEnvelopes.Function(m, x, envFn == ModelEnvelopeFunction.G ? FunctionKind.G : FunctionKind.F,
                                                           new SummaryFunctionOptions(), envOptions, token, progress);
                    if (tests)
                    {
                        dclf = Envelopes.Dclf(env);
                        mad = Envelopes.Mad(env);
                    }
                }
                else if (envOptions != null)
                {
                    var fo = new SummaryFunctionOptions { Corrections = new[] { EdgeCorrectionKind.Isotropic } };
                    obs = ModelEnvelopes.Observed(m, x, FunctionKind.L, fo);
                    env = ModelEnvelopes.Compute(m, obs, EdgeCorrectionKind.Isotropic, fo, envOptions, true, true, token, progress);
                    if (tests)
                    {
                        dclf = Envelopes.Dclf(env);
                        mad = Envelopes.Mad(env);
                    }
                }
                return (m, vsHom, drops, qt, lk, grids, res, obs, env, dclf, mad);
            }, token);
            var model = r.m;

            // Salidas en la geodatabase
            var outputs = new List<string>();
            foreach (var (name, grid) in r.grids)
            {
                token.ThrowIfCancellationRequested();
                Status = $"Guardando {name}…";
                outputs.Add(await DensityRasterWriter.WriteAndAddAsync(grid, data.SpatialReference, name, replace: true, scale: data.Scale));
            }
            if (r.res != null)
            {
                Status = "Guardando PP_Residuos_Poisson…";
                outputs.Add(await DensityRasterWriter.WriteAndAddAsync(r.res, data.SpatialReference, "PP_Residuos_Poisson", replace: true, scale: data.Scale));
            }
            string coefPath = null;
            if (saveTable)
            {
                Status = "Guardando la tabla de coeficientes…";
                coefPath = await ModelOutputWriter.WriteCoefficientsAsync(model.Summary);
                outputs.Add(coefPath);
            }
            string envPath = null;
            if (r.env != null)
            {
                Status = "Guardando la tabla de la función del modelo…";
                string sym = InteractionReport.Symbol(r.obs.Kind);
                envPath = envFn == ModelEnvelopeFunction.L
                    ? await FunctionTableWriter.WriteAndAddAsync(r.obs, EdgeCorrectionKind.Isotropic, r.env, "PP_Funcion_Linhom", "L inhomogénea")
                    : await FunctionTableWriter.WriteAndAddAsync(r.obs, r.obs.Preferred, r.env, $"PP_Funcion_{sym}_Modelo", $"{sym} del modelo");
                outputs.Add(envPath);
            }

            // Informe
            var warnings = new List<string>();
            int dummyGrid = model.Quadrature.DummyGrid;
            double spacing = Math.Max(b.Width, b.Height) / Math.Max(dummyGrid, 1);
            foreach (var rc in modelCovariates.Values.OfType<RasterCovariate>())
                if (rc.CellWidth < spacing / 2)
                    warnings.Add($"La grilla de cuadratura (un ficticio cada ≈ {N(spacing)} {data.Unit}) es más gruesa que los píxeles de «{rc.Name}» " +
                                 $"({N(rc.CellWidth)} {data.Unit}): la integral de λ puede perder detalle. Pruebe una grilla de ficticios de " +
                                 $"{Math.Min(400, (int)Math.Ceiling(Math.Max(b.Width, b.Height) / rc.CellWidth / 2))} o más y compare los coeficientes.");
            var note = _interactionNote;
            if (note != null && note.PointLayerUri == PointLayer?.Layer?.URI)
            {
                var sb = new StringBuilder($"Interacción ({note.Function}, bajo CSR): «{note.Conclusion}»");
                if (!spec.IsHomogeneous)
                    sb.Append(" Bajo CSR, una intensidad que varía en el espacio también produce curvas de «agregación»: " +
                              (r.env == null ? "active la envolvente de L inhomogénea para saber cuánta queda una vez descontada la variación que explica este modelo."
                                             : "la envolvente de L inhomogénea (abajo) dice cuánta queda una vez descontada la variación que explica este modelo."));
                if (note.Hints.Length > 0)
                    sb.Append(" Sugerencias de esa pestaña (orientativas; pruebe un modelo de Gibbs o de Cox en «Interacción entre puntos»): " + string.Join(" ", note.Hints));
                warnings.Add(sb.ToString());
            }

            var report = new StringBuilder(multitype ? MarkHeader(data, mx) : Header(data));
            report.Append(ModelReport.Describe(model, data.Unit, r.drops, r.vsHom, warnings));
            if (r.qt != null) report.AppendLine().Append(ModelReport.QuadratTest(r.qt));
            if (r.lk != null) report.AppendLine().Append(ModelReport.Lurking(r.lk));
            if (r.env != null)
                report.AppendLine().Append(envFn == ModelEnvelopeFunction.L
                    ? ModelReport.Envelope(r.obs, r.env, EdgeCorrectionKind.Isotropic, r.dclf, r.mad, data.Unit)
                    : WorkshopReport.FunctionEnvelope(r.obs.Kind, r.env, r.dclf, r.mad, data.Unit, "el modelo ajustado"));
            if (effect)
            {
                var (eff, effPlot) = BuildEffect(model, effectKey, data.Unit);
                report.AppendLine().Append(WorkshopReport.Effect(eff, data.Unit, effPlot.Extra != null ? _lastRho : null));
                EffectPlot = effPlot;
            }
            if (r.res != null)
                report.AppendLine().AppendLine($"RESIDUOS SUAVIZADOS (kernel gaussiano σ = {N(sigma)} {data.Unit}): PP_Residuos_Poisson")
                      .AppendLine("  Positivo: más puntos que los que predice el modelo (por unidad de área); negativo: menos. Zonas extensas con el mismo")
                      .AppendLine("  signo indican una covariable que falta o una forma mal elegida. Varían con σ: no es un test.");
            if (outputs.Count > 0)
            {
                report.AppendLine().AppendLine("SALIDAS (se reemplazan en cada ajuste)");
                foreach (var o in outputs) report.AppendLine("  " + o);
            }
            Results = report.ToString();

            // Gráfico: la envolvente si se calculó; si no, la variable al acecho.
            ModelPlot = r.env != null ? (envFn == ModelEnvelopeFunction.L ? BuildModelEnvelopePlot(r.obs, r.env, data.Unit)
                                                                        : BuildFunctionEnvelopePlot(r.obs, r.env, data.Unit, model.Summary.Formula))
                      : r.lk != null ? BuildLurkingPlot(PoissonDiagnostics.Thin(r.lk))
                      : null;

            // Lista de modelos de la sesión y último modelo (para simular)
            string key = DataKey(data, multitype);
            _fittedModels.RemoveAll(e => e.DataKey == key && e.Label == model.Summary.Formula);
            _fittedModels.Add(new FittedModelEntry(model.Summary.Formula, key, model.Summary, DateTime.Now));
            _lastModel = model;
            _lastProcess = model;
            _lastCluster = null;
            _lastModelData = data;
            LastModelText = $"Último modelo: {ModelReport.ModelName(spec)}, {model.Summary.Formula} ({DataLabel(data, multitype)}); AIC = {N(model.Summary.Aic)}.";
            MarkDirty();
            Status = (outputs.Count > 0 ? "Listo. Las salidas se agregaron al mapa (reemplazan las anteriores)." : "Listo.") + CoverageNotice(model.Summary, HistoryModelFit);

            var inv = CultureInfo.InvariantCulture;
            string summary = $"{model.Summary.Formula}: logL = {model.Summary.LogLikelihood.ToString("G8", inv)}, AIC = {model.Summary.Aic.ToString("G8", inv)}, "
                             + string.Join(", ", model.Summary.Coefficients.Select(c => $"{c.Name} = {c.Estimate.ToString("G6", inv)} (EE {c.StdError.ToString("G3", inv)})"))
                             + TrendFrameLog(model.Summary)
                             + (r.env == null ? "" : $"; envolvente {(envFn == ModelEnvelopeFunction.L ? "Linhom" : envFn.ToString())} {nsim} sim., semilla {_modelRunSeed}")
                             + (r.dclf == null ? "" : $", DCLF p = {r.dclf.PValue.ToString("G4", inv)}, MAD p = {r.mad.PValue.ToString("G4", inv)}")
                             + (outputs.Count == 0 ? "" : "; salidas " + string.Join(", ", outputs));
            ActionLog.Info(HistoryModelFit + ": listo", summary);
            await RecordRunAsync(HistoryModelFit, data, outputs.Count == 0 ? null : string.Join("; ", outputs));
        }

        private static string N(double v) => v.ToString("G4", CultureInfo.CurrentCulture);

        /// <summary>
        /// Si el ajuste descartó puntos por covariables sin valor (fuera del ráster o NoData) o por términos no finitos,
        /// lo deja en el registro y devuelve un aviso para la barra de estado (el detalle va en las advertencias del informe).
        /// </summary>
        internal static string CoverageNotice(PoissonFitSummary s, string action)
        {
            if (s == null) return "";
            int missing = s.Coverage?.MissingAny ?? 0, dropped = missing + s.DataInvalidTerm;
            if (dropped == 0) return "";
            ActionLog.Warning(action, $"{dropped} de {s.DataCount} puntos fuera del ajuste" +
                                      (missing > 0 ? $"; sin valor de covariable: {s.Coverage.Detail()}" : "") +
                                      (s.DataInvalidTerm > 0 ? $"; {s.DataInvalidTerm} con término no finito (log de z ≤ 0)" : ""));
            return $" ATENCIÓN: {dropped} de {s.DataCount} puntos quedaron fuera del ajuste por covariables sin valor (vea ADVERTENCIAS).";
        }

        /// <summary>Coordenadas de la tendencia en x, y y coeficientes en X, Y originales, para el registro.</summary>
        internal static string TrendFrameLog(PoissonFitSummary s)
        {
            if (s.TrendFrame is not { } f) return "";
            var inv = CultureInfo.InvariantCulture;
            string text = $"; tendencia con x = (X - {f.X0.ToString("R", inv)}) / {f.Scale.ToString("R", inv)}, y = (Y - {f.Y0.ToString("R", inv)}) / {f.Scale.ToString("R", inv)}";
            if (s.OriginalCoefficients is { } o)
                text += "; en coordenadas originales: " + string.Join(", ", o.Where((c, i) => c.Estimate != s.Coefficients[i].Estimate)
                                                                                .Select(c => $"{c.Name} = {c.Estimate.ToString("G8", inv)}"));
            return text;
        }

        private static string RasterName(string prefix, string type, HashSet<string> used)
        {
            var normalized = type.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (char ch in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '_');
            }
            string core = sb.ToString().Trim('_');
            if (core.Length == 0) core = "tipo";
            if (core.Length > 40) core = core[..40];
            string name = prefix + core, candidate = name;
            for (int k = 2; !used.Add(candidate); k++) candidate = name + "_" + k;
            return candidate;
        }

        private static PlotData BuildModelEnvelopePlot(SummaryFunction f, EnvelopeResult env, string unit)
        {
            double[] T(double[] v) => v?.Select((y, k) => y - f.R[k]).ToArray();
            return new PlotData
            {
                Title = "L inhomogénea − r con la intensidad del modelo, corrección isotrópica",
                XLabel = $"r ({unit})",
                YLabel = "L_inhom(r) − r",
                R = f.R.ToArray(),
                Observed = T(env.Observed),
                Theo = T(env.Center),
                TheoLabel = "Media de las simulaciones del modelo",
                Lower = T(env.Lower),
                Upper = T(env.Upper),
                EnvelopeLabel = $"Envolvente {(env.Options.Type == EnvelopeType.Global ? "global" : "puntual")} ({env.Options.Simulations} sim. del modelo)",
            };
        }

        private static PlotData BuildLurkingPlot(LurkingResult l) => new()
        {
            Title = $"Variable al acecho: residuo crudo acumulado frente a {l.Covariate}",
            XLabel = l.Covariate,
            YLabel = "Residuo acumulado",
            R = l.Value.ToArray(),
            Observed = l.Empirical.ToArray(),
            ObservedLabel = "Residuo acumulado",
            Theo = new double[l.Value.Length],
            TheoLabel = "Esperado (0)",
            Lower = l.Sd.Select(s => -2 * s).ToArray(),
            Upper = l.Sd.Select(s => 2 * s).ToArray(),
            EnvelopeLabel = "±2 desvíos",
        };

        private Task RunCompareAsync()
        {
            var sb = new StringBuilder();
            if (_fittedModels.Count == 0)
            {
                sb.AppendLine("Todavía no hay modelos ajustados. Ajuste dos o más modelos a la misma capa (por ejemplo, el homogéneo y uno con");
                sb.AppendLine("covariables) y vuelva a comparar.");
            }
            string lastKey = _fittedModels.LastOrDefault()?.DataKey;
            foreach (var g in _fittedModels.GroupBy(m => m.DataKey).OrderByDescending(g => g.Key == lastKey))
            {
                var parts = g.Key.Split('|');
                sb.AppendLine($"DATOS: {(parts.Length > 3 ? $"{parts[3]} puntos, ventana {parts[1]}" : g.Key)}" + (parts.Length > 4 && parts[4].Length > 0 ? $", multitipo por «{parts[4]}»" : ""));
                sb.Append(ModelReport.Comparison(g.ToList()));
                sb.AppendLine();
            }
            Results = sb.ToString();
            Status = "Listo.";
            ActionLog.Info(HistoryModelCompare + ": listo", $"{_fittedModels.Count} modelos en la lista");
            return RecordRunAsync(HistoryModelCompare, _lastModelData);
        }

        private async Task RunSimulateAsync(CancellationToken token)
        {
            if (_lastModel == null && _lastProcess != null)
            {
                await RunProcessSimulateAsync(_lastProcess, token);
                return;
            }
            var model = _lastModel ?? throw new InvalidOperationException("Ajuste primero un modelo en esta sesión (la simulación usa el último modelo ajustado).");
            var data = _lastModelData;
            int nsim = ParseInt(ModelSimulations, "patrones simulados");
            if (nsim > 999) throw new FormatException("Simule a lo sumo 999 patrones a la vez.");
            _modelRunSeed = NewSeed(ModelSeed);
            int seed = _modelRunSeed.Value;
            Status = "Simulando el modelo…";
            var sims = await Task.Run(() =>
            {
                var bounds = model.IntensityBounds();
                var list = new (List<Point2D>, List<int>)[nsim];
                Parallel.For(0, nsim, new ParallelOptions { CancellationToken = token }, i =>
                    list[i] = model.Simulate(new Random(Envelopes.SeedFor(seed, i)), bounds));
                return list;
            }, token);
            Status = "Guardando PP_Simulacion…";
            string path = await ModelOutputWriter.WriteSimulationsAsync(sims, model.IsMultitype ? model.Types : null, data.SpatialReference, PointLayer?.Layer, seed, data.Scale,
                $"{model.Name} {model.Summary.Formula}");

            var sb = new StringBuilder(Header(data));
            sb.AppendLine($"SIMULACIÓN DEL MODELO {model.Summary.Formula}");
            sb.AppendLine($"  {nsim} patrón(es), semilla {seed}; Poisson {(model.Spec.IsHomogeneous ? "homogéneo" : "inhomogéneo por adelgazamiento (Lewis-Shedler)")}.");
            double expected = model.ExpectedCount();
            var counts = sims.Select(s => s.Item1.Count).ToArray();
            sb.AppendLine($"  Puntos esperados ∫λ̂ = {N(expected)}; simulados: " + (nsim <= 10 ? string.Join(", ", counts) : $"media {N(counts.Average())}, mínimo {counts.Min()}, máximo {counts.Max()}"));
            if (model.IsMultitype)
                for (int k = 0; k < model.TypeCount; k++)
                    sb.AppendLine($"    {model.Types[k]}: esperados {N(model.ExpectedCount(k))}, en la simulación 1: {sims[0].Item2.Count(m => m == k)}");
            sb.AppendLine($"  Capa: {path}" + (nsim > 1 ? " (filtrada a la simulación 1; cambie la consulta de definición «Simulacion = …» para ver otra)" : ""));
            sb.AppendLine("  Comparar el patrón observado con varios simulados es una forma visual de juzgar el modelo: si los simulados");
            sb.AppendLine("  se ven claramente distintos (más uniformes o con cúmulos que no aparecen), el modelo no capta algo de los datos.");
            Results = sb.ToString();
            Status = "Listo. El patrón simulado se agregó al mapa encima de los puntos (reemplaza al anterior).";
            ActionLog.Info(HistoryModelSimulate + ": listo", $"{model.Summary.Formula}, {nsim} patrones, semilla {seed}; capa {path}");
            await RecordRunAsync(HistoryModelSimulate, data, path);
        }

        private string DescribeModels(string analysis)
        {
            var parts = new List<string>();
            if (analysis == HistoryModelFit)
            {
                parts.Add("modelo: " + ModelKindChoice.Name);
                parts.Add("interacción: " + ModelStructureChoice.Name);
                if (NeedsRadius) parts.Add("r: " + (string.IsNullOrWhiteSpace(ModelRadius) ? "por perfil" : ModelRadius));
                if (NeedsHardCore) parts.Add("h: " + (string.IsNullOrWhiteSpace(ModelHardCore) ? "estimado" : ModelHardCore));
                if (NeedsSaturation) parts.Add("saturación: " + ModelSaturation);
                if (IsCoxStructure) parts.Add($"contraste sobre {CoxStatistic.Name}, r máximo {(string.IsNullOrWhiteSpace(CoxRMax) ? "automático" : CoxRMax)}");
                parts.Add("multitipo: " + (ModelMultitype ? $"sí (campo «{SelectedMarkField}»" + (ModelTypeInteraction ? ", con interacción tipo × covariables)" : ")") : "no"));
                if (IsInhomogeneousModel)
                {
                    var sel = ModelCovariates.Where(c => c.IsSelected).Select(c => $"{c.Key} ({c.Form.Name.ToLowerInvariant()}, {c.Label})").ToList();
                    parts.Add("covariables: " + (sel.Count == 0 ? "ninguna" : string.Join(", ", sel)));
                    parts.Add("tendencia: " + ModelTrend.Name);
                }
                parts.Add("grilla de cuadratura: " + (string.IsNullOrWhiteSpace(ModelDummyGrid) ? "automática" : ModelDummyGrid));
                parts.Add("sin cada término: " + (ModelDropOne ? "sí" : "no"));
                parts.Add("ráster de intensidad: " + (ModelIntensityRaster ? "sí" + (ModelPerTypeRasters ? ", uno por tipo" : "") : "no")
                          + ", celda " + (string.IsNullOrWhiteSpace(ModelCellSize) ? "automática" : ModelCellSize));
                parts.Add("residuos suavizados: " + (ModelResidualRaster ? "sí, σ " + (string.IsNullOrWhiteSpace(ModelResidualSigma) ? "automático" : ModelResidualSigma) : "no"));
                parts.Add("test de cuadrantes: " + (ModelQuadratTest ? $"{ModelQuadratColumns} × {ModelQuadratRows}" : "no"));
                parts.Add("variable al acecho: " + (ModelLurking ? ModelLurkingCovariate : "no"));
                parts.Add("gráfico de efecto: " + (ModelEffect ? ModelEffectCovariate ?? "(ninguna)" : "no"));
                parts.Add(ModelEnvelope
                    ? $"envolvente del modelo con {ModelEnvelopeFunctionChoice.Name}: {ModelEnvelopeType.Name}, {ModelEnvelopeSimulations} simulaciones, semilla {SeedText(_modelRunSeed, ModelSeed)}, tests {(ModelGlobalTests ? "sí" : "no")}"
                    : "sin envolvente");
            }
            else if (analysis == HistoryModelSimulate)
            {
                parts.Add($"modelo: {(_lastProcess != null ? _lastProcess.Name + " " + _lastProcess.Formula : "(ninguno)")}");
                parts.Add($"patrones: {ModelSimulations}, semilla {SeedText(_modelRunSeed, ModelSeed)}");
            }
            else if (analysis == HistoryParametric) parts.Add(DescribeParametric());
            else parts.Add($"{_fittedModels.Count} modelos en la lista");
            return string.Join("; ", parts);
        }

        #endregion

        #region Guardado en el proyecto

        // Propiedades calculadas (no campos): los inicializadores estáticos de otros archivos parciales las usan.
        internal static string[] ModelSettingKeys => new[]
        {
            "ModelAnalysis", "ModelKind", "ModelMultitype", "ModelTypeInteraction", "ModelCovariates", "ModelTrend", "ModelDummyGrid",
            "ModelDropOne", "ModelIntensityRaster", "ModelPerTypeRasters", "ModelCellSize", "ModelResidualRaster", "ModelResidualSigma",
            "ModelQuadratTest", "ModelQuadratColumns", "ModelQuadratRows", "ModelLurking", "ModelLurkingCovariate", "ModelEnvelope",
            "ModelEnvelopeSimulations", "ModelEnvelopeType", "ModelSeed", "ModelGlobalTests", "ModelSaveTable", "ModelSimulations",
            "ModelPlot", "ModelList", "InteractionNote", "ModelStructure", "ModelRadius", "ModelHardCore", "ModelSaturation",
            "CoxStatistic", "CoxRMax", "ParametricModel", "SimIntensity", "SimGamma", "SimR", "SimHardCore", "SimSaturation",
            "SimKappa", "SimMu", "SimScale", "SimSigma2", "SimUseWindowLayer",
        };

        private static string[] ModelPersistedProperties => new[]
        {
            nameof(ModelAnalysisChoice), nameof(ModelKindChoice), nameof(ModelMultitype), nameof(ModelTypeInteraction), nameof(ModelTrend),
            nameof(ModelDummyGrid), nameof(ModelDropOne), nameof(ModelIntensityRaster), nameof(ModelPerTypeRasters), nameof(ModelCellSize),
            nameof(ModelResidualRaster), nameof(ModelResidualSigma), nameof(ModelQuadratTest), nameof(ModelQuadratColumns), nameof(ModelQuadratRows),
            nameof(ModelLurking), nameof(ModelLurkingCovariate), nameof(ModelEnvelope), nameof(ModelEnvelopeSimulations), nameof(ModelEnvelopeType),
            nameof(ModelSeed), nameof(ModelGlobalTests), nameof(ModelSaveTable), nameof(ModelSimulations), nameof(ModelPlot),
            nameof(ModelStructureChoice), nameof(ModelRadius), nameof(ModelHardCore), nameof(ModelSaturation), nameof(CoxStatistic), nameof(CoxRMax),
            nameof(ParametricModelChoice), nameof(SimIntensity), nameof(SimGamma), nameof(SimR), nameof(SimHardCore), nameof(SimSaturation),
            nameof(SimKappa), nameof(SimMu), nameof(SimScale), nameof(SimSigma2), nameof(SimUseWindowLayer),
        };

        private void CollectModelSettings(Dictionary<string, string> d)
        {
            var inv = CultureInfo.InvariantCulture;
            string covs = _pendingCovariates != null
                ? string.Join("\n", _pendingCovariates.Select(kv => kv.Key + "\t" + kv.Value))
                : string.Join("\n", ModelCovariates.Where(c => c.IsSelected).Select(c => c.Uri + "\t" + c.Form.Value));
            d["ModelAnalysis"] = ModelAnalysisChoice.Value.ToString();
            d["ModelKind"] = ModelKindChoice.Value.ToString();
            d["ModelMultitype"] = ModelMultitype.ToString(inv);
            d["ModelTypeInteraction"] = ModelTypeInteraction.ToString(inv);
            d["ModelCovariates"] = covs;
            d["ModelTrend"] = ModelTrend.Value.ToString();
            d["ModelDummyGrid"] = ModelDummyGrid;
            d["ModelDropOne"] = ModelDropOne.ToString(inv);
            d["ModelIntensityRaster"] = ModelIntensityRaster.ToString(inv);
            d["ModelPerTypeRasters"] = ModelPerTypeRasters.ToString(inv);
            d["ModelCellSize"] = ModelCellSize;
            d["ModelResidualRaster"] = ModelResidualRaster.ToString(inv);
            d["ModelResidualSigma"] = ModelResidualSigma;
            d["ModelQuadratTest"] = ModelQuadratTest.ToString(inv);
            d["ModelQuadratColumns"] = ModelQuadratColumns;
            d["ModelQuadratRows"] = ModelQuadratRows;
            d["ModelLurking"] = ModelLurking.ToString(inv);
            d["ModelLurkingCovariate"] = ModelLurkingCovariate;
            d["ModelEnvelope"] = ModelEnvelope.ToString(inv);
            d["ModelEnvelopeSimulations"] = ModelEnvelopeSimulations;
            d["ModelEnvelopeType"] = ModelEnvelopeType.Value.ToString();
            d["ModelSeed"] = ModelSeed;
            d["ModelGlobalTests"] = ModelGlobalTests.ToString(inv);
            d["ModelSaveTable"] = ModelSaveTable.ToString(inv);
            d["ModelSimulations"] = ModelSimulations;
            d["ModelPlot"] = SerializePlot(ModelPlot);
            d["ModelList"] = SerializeModelList();
            d["InteractionNote"] = SerializeNote(_interactionNote);
            d["ModelStructure"] = ModelStructureChoice.Value.ToString();
            d["ModelRadius"] = ModelRadius;
            d["ModelHardCore"] = ModelHardCore;
            d["ModelSaturation"] = ModelSaturation;
            d["CoxStatistic"] = CoxStatistic.Value.ToString();
            d["CoxRMax"] = CoxRMax;
            d["ParametricModel"] = ParametricModelChoice.Value.ToString();
            d["SimIntensity"] = SimIntensity;
            d["SimGamma"] = SimGamma;
            d["SimR"] = SimR;
            d["SimHardCore"] = SimHardCore;
            d["SimSaturation"] = SimSaturation;
            d["SimKappa"] = SimKappa;
            d["SimMu"] = SimMu;
            d["SimScale"] = SimScale;
            d["SimSigma2"] = SimSigma2;
            d["SimUseWindowLayer"] = SimUseWindowLayer.ToString(inv);
        }

        private void ApplyModelSettings(Func<string, string> get)
        {
            bool? Bool(string key) => bool.TryParse(get(key), out bool b) ? b : null;
            Choice<T> Pick<T>(IReadOnlyList<Choice<T>> list, string key, Choice<T> current) where T : struct, Enum =>
                Enum.TryParse(get(key), out T v) ? list.FirstOrDefault(c => c.Value.Equals(v)) ?? current : current;

            ModelAnalysisChoice = Pick(ModelAnalyses, "ModelAnalysis", ModelAnalysisChoice);
            ModelKindChoice = Pick(ModelKinds, "ModelKind", ModelKindChoice);
            ModelTrend = Pick(ModelTrends, "ModelTrend", ModelTrend);
            ModelEnvelopeType = Pick(EnvelopeTypes, "ModelEnvelopeType", ModelEnvelopeType);
            ModelStructureChoice = Pick(ModelStructures, "ModelStructure", ModelStructureChoice);
            CoxStatistic = Pick(CoxStatistics, "CoxStatistic", CoxStatistic);
            if (get("ModelRadius") is string mr) ModelRadius = mr;
            if (get("ModelHardCore") is string mh) ModelHardCore = mh;
            if (get("ModelSaturation") is string msat && msat.Length > 0) ModelSaturation = msat;
            if (get("CoxRMax") is string crm) CoxRMax = crm;
            ParametricModelChoice = Pick(ParametricModels, "ParametricModel", ParametricModelChoice);
            if (get("SimIntensity") is string si) SimIntensity = si;
            if (get("SimGamma") is string sgm && sgm.Length > 0) SimGamma = sgm;
            if (get("SimR") is string sr) SimR = sr;
            if (get("SimHardCore") is string sh) SimHardCore = sh;
            if (get("SimSaturation") is string ss && ss.Length > 0) SimSaturation = ss;
            if (get("SimKappa") is string sk) SimKappa = sk;
            if (get("SimMu") is string smu) SimMu = smu;
            if (get("SimScale") is string ssc) SimScale = ssc;
            if (get("SimSigma2") is string ss2 && ss2.Length > 0) SimSigma2 = ss2;
            if (Bool("SimUseWindowLayer") is bool suw) SimUseWindowLayer = suw;
            if (Bool("ModelMultitype") is bool mm) ModelMultitype = mm;
            if (Bool("ModelTypeInteraction") is bool mti) ModelTypeInteraction = mti;
            if (Bool("ModelDropOne") is bool mdo) ModelDropOne = mdo;
            if (Bool("ModelIntensityRaster") is bool mir) ModelIntensityRaster = mir;
            if (Bool("ModelPerTypeRasters") is bool mpt) ModelPerTypeRasters = mpt;
            if (Bool("ModelResidualRaster") is bool mrr) ModelResidualRaster = mrr;
            if (Bool("ModelQuadratTest") is bool mqt) ModelQuadratTest = mqt;
            if (Bool("ModelLurking") is bool ml) ModelLurking = ml;
            if (Bool("ModelEnvelope") is bool me) ModelEnvelope = me;
            if (Bool("ModelGlobalTests") is bool mgt) ModelGlobalTests = mgt;
            if (Bool("ModelSaveTable") is bool mst) ModelSaveTable = mst;
            if (get("ModelDummyGrid") is string dg) ModelDummyGrid = dg;
            if (get("ModelCellSize") is string cs) ModelCellSize = cs;
            if (get("ModelResidualSigma") is string rs) ModelResidualSigma = rs;
            if (get("ModelQuadratColumns") is string qc && qc.Length > 0) ModelQuadratColumns = qc;
            if (get("ModelQuadratRows") is string qr && qr.Length > 0) ModelQuadratRows = qr;
            if (get("ModelEnvelopeSimulations") is string es && es.Length > 0) ModelEnvelopeSimulations = es;
            if (get("ModelSeed") is string sd) ModelSeed = sd;
            if (get("ModelSimulations") is string ms && ms.Length > 0) ModelSimulations = ms;
            ModelPlot = DeserializePlot(get("ModelPlot"));
            DeserializeModelList(get("ModelList"));
            _interactionNote = DeserializeNote(get("InteractionNote"));
            _lastModel = null;
            _lastProcess = null;
            _lastCluster = null;
            _lastModelData = null;
            LastModelText = _fittedModels.Count > 0
                ? $"Hay {_fittedModels.Count} modelos guardados para comparar. Para simular, vuelva a ajustar el modelo en esta sesión."
                : "Todavía no se ajustó ningún modelo en esta sesión.";

            var pending = new Dictionary<string, TermForm>();
            foreach (var line in (get("ModelCovariates") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split('\t');
                if (p.Length == 2 && Enum.TryParse(p[1], out TermForm f)) pending[p[0]] = f;
            }
            _pendingCovariates = pending;
            if (get("ModelLurkingCovariate") is string lc && lc.Length > 0) _modelLurkingCovariate = lc;
        }

        #endregion
    }

    internal class ModelFitButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Models;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.ModelAnalysisChoice = pane.ModelAnalyses[0];
        }
    }

    internal class ModelCompareButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Models;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.ModelAnalysisChoice = pane.ModelAnalyses[1];
        }
    }

    internal class ModelSimulateParametricButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Simulation;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.SimulationKindChoice = pane.SimulationKinds[0];
        }
    }

    internal class ModelSimulateButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Simulation;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.SimulationKindChoice = pane.SimulationKinds[1];
        }
    }
}
