using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPattern_Pro.Data;
using PointPatterns.Exploration;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Marked;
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
    internal enum MarkAnalysis
    {
        CrossFunction,
        RelativeRisk,
    }

    internal enum RiskBandwidth
    {
        CrossValidation,
        Scott,
        Manual,
    }

    /// <summary>Pestaña «Marcas» (fase 3): patrones marcados con marcas categóricas.</summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryMarkCross = "Marcas: funciones cruzadas";
        private const string HistoryMarkRisk = "Marcas: riesgo relativo y segregación";
        private const string NoMarkField = "(elija un campo)";
        private const string AllTypes = "(todos los tipos)";

        public IReadOnlyList<Choice<MarkAnalysis>> MarkAnalyses { get; } = new[]
        {
            new Choice<MarkAnalysis>(MarkAnalysis.CrossFunction, "Funciones cruzadas y conexión de marcas"),
            new Choice<MarkAnalysis>(MarkAnalysis.RelativeRisk, "Riesgo relativo y test de segregación"),
        };

        public IReadOnlyList<Choice<CrossFunctionKind>> MarkFunctions { get; } = new[]
        {
            new Choice<CrossFunctionKind>(CrossFunctionKind.Lcross, "L cruzada (recomendada)"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.Kcross, "K cruzada"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.PcfCross, "g cruzada, correlación de pares"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.Gcross, "G cruzada, vecino más cercano de tipo j"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.MarkConnect, "Conexión de marcas p_ij(r)"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.Ldot, "L punto (tipo i contra todos)"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.Kdot, "K punto (tipo i contra todos)"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.PcfDot, "g punto (tipo i contra todos)"),
            new Choice<CrossFunctionKind>(CrossFunctionKind.Gdot, "G punto (tipo i contra todos)"),
        };

        public IReadOnlyList<Choice<MarkedNullModel>> MarkNullModels { get; } = new[]
        {
            new Choice<MarkedNullModel>(MarkedNullModel.RandomLabelling, "Etiquetado aleatorio (permutar marcas)"),
            new Choice<MarkedNullModel>(MarkedNullModel.IndependentCsr, "CSR independiente de cada tipo"),
        };

        public IReadOnlyList<Choice<Alternative>> MarkAlternatives { get; } = new[]
        {
            new Choice<Alternative>(Alternative.TwoSided, "Bilateral"),
            new Choice<Alternative>(Alternative.Clustered, "Atracción (asociación positiva)"),
            new Choice<Alternative>(Alternative.Regular, "Repulsión o segregación"),
        };

        public IReadOnlyList<Choice<RiskBandwidth>> RiskBandwidths { get; } = new[]
        {
            new Choice<RiskBandwidth>(RiskBandwidth.CrossValidation, "Validación cruzada (bw.relrisk)"),
            new Choice<RiskBandwidth>(RiskBandwidth.Scott, "Regla de Scott (todos los puntos)"),
            new Choice<RiskBandwidth>(RiskBandwidth.Manual, "Manual"),
        };

        #region Campo de marca y tipos

        public ObservableCollection<string> MarkFields { get; } = new() { NoMarkField };

        private string _markField = NoMarkField;
        public string MarkField
        {
            get => _markField;
            set
            {
                SetProperty(ref _markField, value ?? NoMarkField);
                NotifyPropertyChanged(nameof(CanModelMultitype));
                NotifyPropertyChanged(nameof(ModelMarkFieldText));
                _ = RefreshMarkTypesAsync();
            }
        }

        private string SelectedMarkField => _markField == NoMarkField ? null : _markField;

        /// <summary>Tipos del campo de marca con su número de puntos («nombre (n)»).</summary>
        public ObservableCollection<Choice<string>> MarkTypes { get; } = new();
        public ObservableCollection<Choice<string>> RiskTypes { get; } = new();

        private Choice<string> _markTypeI, _markTypeJ, _riskType;
        public Choice<string> MarkTypeI { get => _markTypeI; set => SetProperty(ref _markTypeI, value); }
        public Choice<string> MarkTypeJ { get => _markTypeJ; set => SetProperty(ref _markTypeJ, value); }
        public Choice<string> RiskType { get => _riskType; set => SetProperty(ref _riskType, value); }

        private string _markTypesSummary = "";
        public string MarkTypesSummary { get => _markTypesSummary; set => SetProperty(ref _markTypesSummary, value); }

        private string _pendingMarkField, _pendingTypeI, _pendingTypeJ, _pendingRiskType;

        private async Task RefreshMarkFieldsAsync(FeatureLayer layer)
        {
            string previous = _pendingMarkField ?? _markField;
            List<string> fields;
            try { fields = layer == null ? new List<string>() : await QueuedTask.Run(() => PatternLoader.CategoryFields(layer)); }
            catch (Exception) { fields = new List<string>(); }
            MarkFields.Clear();
            MarkFields.Add(NoMarkField);
            foreach (var f in fields) MarkFields.Add(f);
            MarkField = MarkFields.Contains(previous) ? previous : NoMarkField;
            if (_pendingMarkField != null && MarkField == _pendingMarkField) _pendingMarkField = null;
        }

        private async Task RefreshMarkTypesAsync()
        {
            var layer = PointLayer?.Layer;
            string field = SelectedMarkField;
            bool selected = SelectedOnly;
            string prevI = _pendingTypeI ?? _markTypeI?.Value, prevJ = _pendingTypeJ ?? _markTypeJ?.Value, prevR = _pendingRiskType ?? _riskType?.Value;
            List<(string Value, int Count)> counts;
            try { counts = field == null ? new List<(string, int)>() : await QueuedTask.Run(() => PatternLoader.MarkCounts(layer, field, selected)); }
            catch (Exception ex)
            {
                ActionLog.Error("Leer tipos de marca", ex);
                counts = new List<(string, int)>();
            }
            MarkTypes.Clear();
            RiskTypes.Clear();
            RiskTypes.Add(new Choice<string>(AllTypes, AllTypes));
            foreach (var (v, n) in counts)
            {
                var c = new Choice<string>(v, $"{v} ({n})");
                MarkTypes.Add(c);
                RiskTypes.Add(c);
            }
            MarkTypeI = MarkTypes.FirstOrDefault(c => c.Value == prevI) ?? MarkTypes.FirstOrDefault();
            MarkTypeJ = MarkTypes.FirstOrDefault(c => c.Value == prevJ) ?? MarkTypes.FirstOrDefault(c => c != MarkTypeI) ?? MarkTypes.FirstOrDefault();
            RiskType = RiskTypes.FirstOrDefault(c => c.Value == prevR) ?? RiskTypes[0];
            if (counts.Count > 0) { _pendingTypeI = _pendingTypeJ = _pendingRiskType = null; }
            MarkTypesSummary = field == null ? "Elija el campo que guarda la especie o el tipo de cada punto."
                : counts.Count == 0 ? "El campo no tiene valores (o todos son nulos)."
                : counts.Count > MaxTypes ? $"El campo tiene {(counts.Count > 500 ? "más de 500" : counts.Count.ToString(CultureInfo.CurrentCulture))} valores distintos: no parece una marca categórica."
                : counts.Count == 1 ? "El campo tiene un solo tipo: hacen falta al menos dos."
                : $"{counts.Count} tipos, {counts.Sum(c => c.Count)} puntos con marca" + (selected && layer?.SelectionCount > 0 ? " (selección)" : "") + ".";
        }

        private const int MaxTypes = 50;

        #endregion

        #region Parámetros

        private Choice<MarkAnalysis> _markAnalysis;
        public Choice<MarkAnalysis> MarkAnalysisChoice
        {
            get => _markAnalysis ??= MarkAnalyses[0];
            set
            {
                SetProperty(ref _markAnalysis, value);
                NotifyPropertyChanged(nameof(IsCrossAnalysis));
                NotifyPropertyChanged(nameof(IsRiskAnalysis));
            }
        }

        public bool IsCrossAnalysis => MarkAnalysisChoice.Value == MarkAnalysis.CrossFunction;
        public bool IsRiskAnalysis => MarkAnalysisChoice.Value == MarkAnalysis.RelativeRisk;

        private Choice<CrossFunctionKind> _markFunction;
        public Choice<CrossFunctionKind> MarkFunction
        {
            get => _markFunction ??= MarkFunctions[0];
            set
            {
                SetProperty(ref _markFunction, value);
                RefreshMarkCorrections();
                NotifyPropertyChanged(nameof(NeedsTypeJ));
                NotifyPropertyChanged(nameof(IsMarkPcf));
                NotifyPropertyChanged(nameof(IsMarkL));
            }
        }

        public bool NeedsTypeJ => !CrossFunctions.IsDot(MarkFunction.Value);
        public bool IsMarkPcf => CrossFunctions.BaseKind(MarkFunction.Value) == FunctionKind.Pcf;
        public bool IsMarkL => CrossFunctions.BaseKind(MarkFunction.Value) == FunctionKind.L;

        public ObservableCollection<Choice<EdgeCorrectionKind>> MarkCorrections { get; } = new();

        private Choice<EdgeCorrectionKind> _markCorrection;
        public Choice<EdgeCorrectionKind> MarkCorrection { get => _markCorrection; set => SetProperty(ref _markCorrection, value); }
        private EdgeCorrectionKind? _pendingMarkCorrection;

        private void RefreshMarkCorrections()
        {
            var previous = _pendingMarkCorrection ?? _markCorrection?.Value;
            MarkCorrections.Clear();
            foreach (var c in CrossFunctions.AvailableCorrections(MarkFunction.Value))
                MarkCorrections.Add(new Choice<EdgeCorrectionKind>(c, CorrectionLabel(c)));
            MarkCorrection = MarkCorrections.FirstOrDefault(c => c.Value == previous) ?? MarkCorrections[0];
            _pendingMarkCorrection = null;
        }

        private string _markRMax = "";
        public string MarkRMax { get => _markRMax; set => SetProperty(ref _markRMax, value); }

        private string _markStoyan = 0.15.ToString(CultureInfo.CurrentCulture);
        public string MarkStoyan { get => _markStoyan; set => SetProperty(ref _markStoyan, value); }

        private bool _markShowLMinusR = true;
        public bool MarkShowLMinusR { get => _markShowLMinusR; set => SetProperty(ref _markShowLMinusR, value); }

        private bool _markUseEnvelope = true;
        public bool MarkUseEnvelope { get => _markUseEnvelope; set => SetProperty(ref _markUseEnvelope, value); }

        private Choice<MarkedNullModel> _markNullModel;
        public Choice<MarkedNullModel> MarkNullModel
        {
            get => _markNullModel ??= MarkNullModels[0];
            set
            {
                SetProperty(ref _markNullModel, value);
                NotifyPropertyChanged(nameof(IsIndependentCsr));
            }
        }

        public bool IsIndependentCsr => MarkNullModel.Value == MarkedNullModel.IndependentCsr;

        private Choice<EnvelopeType> _markEnvelopeType;
        public Choice<EnvelopeType> MarkEnvelopeType { get => _markEnvelopeType ??= EnvelopeTypes[0]; set => SetProperty(ref _markEnvelopeType, value); }

        private string _markSimulations = "199";
        public string MarkSimulations { get => _markSimulations; set => SetProperty(ref _markSimulations, value); }

        private string _markSeed = "";
        public string MarkSeed { get => _markSeed; set => SetProperty(ref _markSeed, value); }

        private bool _markFixedCount;
        public bool MarkFixedCount { get => _markFixedCount; set => SetProperty(ref _markFixedCount, value); }

        private bool _markGlobalTests = true;
        public bool MarkGlobalTests { get => _markGlobalTests; set => SetProperty(ref _markGlobalTests, value); }

        private Choice<Alternative> _markAlternative;
        public Choice<Alternative> MarkAlternative { get => _markAlternative ??= MarkAlternatives[0]; set => SetProperty(ref _markAlternative, value); }

        private bool _markSaveTable = true;
        public bool MarkSaveTable { get => _markSaveTable; set => SetProperty(ref _markSaveTable, value); }

        private Choice<RiskBandwidth> _riskBandwidth;
        public Choice<RiskBandwidth> RiskBandwidthChoice
        {
            get => _riskBandwidth ??= RiskBandwidths[0];
            set
            {
                SetProperty(ref _riskBandwidth, value);
                NotifyPropertyChanged(nameof(IsManualRiskSigma));
            }
        }

        public bool IsManualRiskSigma => RiskBandwidthChoice.Value == RiskBandwidth.Manual;

        private string _riskSigma = "";
        public string RiskSigma { get => _riskSigma; set => SetProperty(ref _riskSigma, value); }

        private string _riskCellSize = "";
        public string RiskCellSize { get => _riskCellSize; set => SetProperty(ref _riskCellSize, value); }

        private bool _riskSurfaces = true;
        public bool RiskSurfaces { get => _riskSurfaces; set => SetProperty(ref _riskSurfaces, value); }

        private bool _riskSegregationTest = true;
        public bool RiskSegregationTest { get => _riskSegregationTest; set => SetProperty(ref _riskSegregationTest, value); }

        private string _riskSimulations = "99";
        public string RiskSimulations { get => _riskSimulations; set => SetProperty(ref _riskSimulations, value); }

        private PlotData _markPlot;
        public PlotData MarkPlot
        {
            get => _markPlot;
            set
            {
                SetProperty(ref _markPlot, value);
                NotifyPropertyChanged(nameof(HasMarkPlot));
            }
        }

        public bool HasMarkPlot => _markPlot != null && _markPlot.R.Length > 1;

        public ICommand MarkCommand => _markCommand ??= new RelayCommand(async () => await RunMarksAsync(), CanRun);
        private ICommand _markCommand;

        public ICommand SaveMarkPlotCommand => _saveMarkPlotCommand ??= new RelayCommand(() => SavePlotAs(MarkPlot), () => HasMarkPlot);
        private ICommand _saveMarkPlotCommand;

        #endregion

        #region Ejecución

        private int NewSeed(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Random.Shared.Next(1, int.MaxValue);
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)) return s;
            throw new FormatException("La semilla debe ser un número entero.");
        }

        /// <summary>Semilla para el log y el historial: la de la corrida si ya se sorteó; si no, la escrita en el campo, o «al azar» si está vacío.</summary>
        private static string SeedText(int? run, string field) =>
            run?.ToString(CultureInfo.InvariantCulture) ?? (string.IsNullOrWhiteSpace(field) ? "al azar" : field.Trim());

        private int? _markRunSeed;

        private async Task<(LoadedPattern Data, MarkedPattern X)> LoadMarkedAsync()
        {
            string field = SelectedMarkField ?? throw new InvalidOperationException("Elija el campo de marca (especie o tipo) en la pestaña Marcas.");
            Status = "Leyendo capas…";
            var pointLayer = PointLayer?.Layer;
            var windowLayer = WindowLayer?.Layer;
            var method = WindowLayer?.Method ?? BoundingMethod.Envelope;
            bool selectedOnly = SelectedOnly;
            var unit = ReportUnitChoice.Value;
            var data = await QueuedTask.Run(() => PatternLoader.Load(pointLayer, windowLayer, method, selectedOnly, markField: field, unit: unit));
            if (windowLayer == null && ShowWindowOnMap)
            {
                string key = $"{pointLayer?.URI}|{method}|{data.Pattern.Count}|{data.WindowPolygon.Area:R}";
                if (key != _lastWindowKey)
                {
                    await WindowLayerWriter.WriteAndAddAsync(data, pointLayer);
                    _lastWindowKey = key;
                }
            }
            var x = MarkedPattern.Create(data.Pattern, data.Marks);
            if (x.TypeCount > MaxTypes)
                throw new InvalidOperationException($"El campo «{field}» tiene {x.TypeCount} valores distintos. Las marcas deben ser categóricas " +
                                                    $"(a lo sumo {MaxTypes} tipos); las marcas numéricas no están incluidas en esta versión.");
            if (x.TypeCount < 2) throw new InvalidOperationException($"El campo «{field}» tiene un solo tipo dentro de la ventana; hacen falta al menos dos.");
            return (data, x);
        }

        private static int TypeOf(MarkedPattern x, Choice<string> choice, string role)
        {
            if (choice == null) throw new InvalidOperationException($"Elija el tipo {role}.");
            int k = Array.IndexOf(x.Types, choice.Value);
            if (k < 0) throw new InvalidOperationException($"No hay puntos del tipo «{choice.Value}» dentro de la ventana (o en la selección).");
            return k;
        }

        private string MarkHeader(LoadedPattern d, MarkedPattern x)
        {
            var sb = new StringBuilder(Header(d));
            sb.AppendLine($"Marca: campo «{d.MarkField}», {x.TypeCount} tipos, {x.Count} puntos dentro de la ventana"
                          + (d.NullMarks > 0 ? $" ({d.NullMarks} entidades con marca nula se descartaron)" : "")
                          + (d.Discarded > 0 ? $"; {d.Discarded} puntos fuera de la ventana" : ""));
            sb.AppendLine();
            return sb.ToString();
        }

        private async Task RunMarksAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            string history = IsCrossAnalysis ? HistoryMarkCross : HistoryMarkRisk;
            try
            {
                _markRunSeed = null; // se sortea más adelante; no mostrar la de la corrida anterior
                ActionLog.Info(history + ": inicio", DescribeParameters(history));
                if (IsCrossAnalysis) await RunCrossAsync(token);
                else await RunRiskAsync(token);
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

        private async Task RunCrossAsync(CancellationToken token)
        {
            MarkPlot = null;
            var kind = MarkFunction.Value;
            var correction = MarkCorrection?.Value ?? CrossFunctions.AvailableCorrections(kind)[0];
            double? rmax = string.IsNullOrWhiteSpace(MarkRMax) ? null : ParseDouble(MarkRMax, "r máximo");
            double stoyan = IsMarkPcf ? ParseDouble(MarkStoyan, "coeficiente de Stoyan") : 0.15;
            bool useEnvelope = MarkUseEnvelope;
            int nsim = useEnvelope ? ParseInt(MarkSimulations, "simulaciones") : 0;
            if (useEnvelope && nsim < 19) throw new FormatException("Use al menos 19 simulaciones (con 19, el nivel de un test global es 5 %).");
            _markRunSeed = useEnvelope ? NewSeed(MarkSeed) : null;
            var model = MarkNullModel.Value;
            var envOptions = useEnvelope
                ? new EnvelopeOptions { Simulations = nsim, Type = MarkEnvelopeType.Value, FixedCount = MarkFixedCount, Seed = _markRunSeed.Value }
                : null;
            bool tests = useEnvelope && MarkGlobalTests;
            var alternative = MarkAlternative.Value switch
            {
                Alternative.Clustered => TestAlternative.Greater,
                Alternative.Regular => TestAlternative.Less,
                _ => TestAlternative.TwoSided,
            };
            bool lMinusR = MarkShowLMinusR;
            bool save = MarkSaveTable;

            var (data, x) = await LoadMarkedAsync();
            int i = TypeOf(x, MarkTypeI, "i");
            int j = CrossFunctions.IsDot(kind) ? -1 : TypeOf(x, MarkTypeJ, "j");
            if (j == i && kind != CrossFunctionKind.MarkConnect)
                throw new InvalidOperationException("Elija dos tipos distintos (o una función «punto» para comparar un tipo con todos).");

            var corrections = CrossFunctions.AvailableCorrections(kind)
                .Where(c => c == correction || c != EdgeCorrectionKind.Translate || x.Window.IsRectangle)
                .ToArray();
            var fo = new CrossFunctionOptions { RMax = rmax, Stoyan = stoyan, Corrections = corrections };
            int total = envOptions == null ? 0 : MarkedEnvelopes.SimulationCount(envOptions, model, kind);
            Status = $"Calculando {MarkedReport.FunctionName(kind)}…";
            var progress = new Progress<int>(d => { if (IsRunning) Status = $"Simulando ({MarkedReport.NullModelName(model)})… {d} de {total}"; });
            var (f, env, dclf, mad) = await Task.Run(() =>
            {
                var f = CrossFunctions.Compute(kind, x, i, j, fo);
                token.ThrowIfCancellationRequested();
                EnvelopeResult env = null;
                GlobalTestResult dclf = null, mad = null;
                if (envOptions != null)
                {
                    env = MarkedEnvelopes.Compute(kind, x, i, j, f, correction, fo, envOptions, model, token, progress);
                    if (tests)
                    {
                        dclf = Envelopes.Dclf(env, alternative);
                        mad = Envelopes.Mad(env, alternative);
                    }
                }
                return (f, env, dclf, mad);
            }, token);

            bool shift = CrossFunctions.BaseKind(kind) == FunctionKind.L && lMinusR;
            string report = MarkedReport.DescribeCross(kind, x, i, j, f, correction, data.Unit, env, model, dclf, mad, shift);
            string ti = x.Types[i], tj = j < 0 ? null : x.Types[j];
            MarkPlot = BuildMarkPlot(kind, ti, tj, f, correction, env, data.Unit, shift);

            string path = null;
            if (save)
            {
                Status = "Guardando la tabla de la función…";
                string table = "PP_Funcion_" + MarkedReport.Symbol(kind);
                path = await FunctionTableWriter.WriteAndAddAsync(f, correction, env, table, MarkedReport.Label(kind, ti, tj));
                report += Environment.NewLine + $"  Tabla de la función: {path} (se reemplaza en cada corrida de {MarkedReport.Symbol(kind)})" + Environment.NewLine;
            }
            Results = MarkHeader(data, x) + report;
            Status = save ? "Listo. La tabla de la función se agregó al mapa (reemplaza la anterior)." : "Listo.";

            var inv = CultureInfo.InvariantCulture;
            string summary = $"{MarkedReport.Symbol(kind)} {ti}→{tj ?? "todos"} ({correction}), {f.R.Length} valores de r hasta {f.R[^1].ToString("G6", inv)}"
                             + (env == null ? "" : $"; envolvente {env.Options.Type} bajo {model}, {nsim} simulaciones, semilla {env.Options.Seed}")
                             + (dclf == null ? "" : $"; DCLF p = {dclf.PValue.ToString("G4", inv)}, MAD p = {mad.PValue.ToString("G4", inv)}")
                             + (path == null ? "" : $"; tabla {path}");
            ActionLog.Info(HistoryMarkCross + ": listo", summary);
            await RecordRunAsync(HistoryMarkCross, data, path);
        }

        private static PlotData BuildMarkPlot(CrossFunctionKind kind, string ti, string tj, SummaryFunction f, EdgeCorrectionKind correction,
                                              EnvelopeResult env, string unit, bool shift)
        {
            double[] T(double[] v) => v == null ? null : shift ? v.Select((y, k) => y - f.R[k]).ToArray() : v.ToArray();
            string label = MarkedReport.Label(kind, ti, tj);
            string ylabel = shift ? label.Replace("(r)", "(r) − r") : label;
            bool mean = env is { UsesTheory: false };
            return new PlotData
            {
                Title = $"{ylabel}: {MarkedReport.FunctionName(kind)}, {InteractionReport.CorrectionName(correction)}",
                XLabel = $"r ({unit})",
                YLabel = ylabel,
                R = f.R.ToArray(),
                Observed = T(f[correction]),
                Theo = T(mean ? env.Center : f.Theo),
                TheoLabel = mean ? "Media de las simulaciones" : kind == CrossFunctionKind.MarkConnect ? "Marcas independientes (p_i·p_j)" : "Teórica (CSR independiente)",
                Lower = T(env?.Lower),
                Upper = T(env?.Upper),
                EnvelopeLabel = env == null ? "" :
                    $"Envolvente {(env.Options.Type == EnvelopeType.Global ? "global" : "puntual")} ({env.Options.Simulations} sim., {(mean ? "etiq. aleatorio" : "CSRI")})",
            };
        }

        private async Task RunRiskAsync(CancellationToken token)
        {
            var method = RiskBandwidthChoice.Value;
            double? manual = method == RiskBandwidth.Manual ? ParseDouble(RiskSigma, "σ") : null;
            double? cell = string.IsNullOrWhiteSpace(RiskCellSize) ? null : ParseDouble(RiskCellSize, "tamaño de celda");
            bool surfaces = RiskSurfaces;
            bool test = RiskSegregationTest;
            int nsim = test ? ParseInt(RiskSimulations, "simulaciones") : 0;
            if (test && nsim < 19) throw new FormatException("Use al menos 19 simulaciones para el test de segregación.");
            if (!surfaces && !test) throw new InvalidOperationException("Marque las superficies de probabilidad, el test de segregación o ambos.");
            _markRunSeed = test ? NewSeed(MarkSeed) : null;
            string riskType = RiskType?.Value ?? AllTypes;

            var (data, x) = await LoadMarkedAsync();
            int only = riskType == AllTypes ? -1 : TypeOf(x, RiskType, "del riesgo relativo");

            Status = method == RiskBandwidth.CrossValidation ? "Eligiendo el ancho de banda por validación cruzada…" : "Calculando…";
            var progress = new Progress<int>(d => { if (IsRunning) Status = $"Test de segregación: etiquetado aleatorio {d} de {nsim}…"; });
            int seed = _markRunSeed ?? 0;
            var (sigma, note, selection, grids, result) = await Task.Run(() =>
            {
                double sigma;
                string note;
                BandwidthSelection sel = null;
                switch (method)
                {
                    case RiskBandwidth.Manual:
                        sigma = manual.Value;
                        note = "manual";
                        break;
                    case RiskBandwidth.Scott:
                        sigma = Bandwidth.ScottIsotropic(x.Pattern);
                        note = "regla de Scott sobre todos los puntos";
                        break;
                    default:
                        sel = RelativeRisk.SelectBandwidth(x, cancel: token);
                        sigma = sel.Sigma;
                        note = "validación cruzada de verosimilitud, bw.relrisk";
                        break;
                }
                token.ThrowIfCancellationRequested();
                TypeProbabilityGrids grids = null;
                if (surfaces)
                {
                    var b = x.Window.Bounds;
                    grids = RelativeRisk.OnSquareGrid(x, sigma, cell ?? Math.Max(b.Width, b.Height) / 250.0, token);
                }
                SegregationTestResult res = test ? RelativeRisk.SegregationTest(x, sigma, nsim, seed, token, progress) : null;
                return (sigma, note, sel, grids, res);
            }, token);

            var paths = new List<string>();
            if (grids != null)
            {
                var types = only >= 0 ? new[] { only } : Enumerable.Range(0, x.TypeCount).ToArray();
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (int t in types)
                {
                    token.ThrowIfCancellationRequested();
                    string name = RiskRasterName(x.Types[t], used);
                    Status = $"Guardando {name}…";
                    paths.Add(await DensityRasterWriter.WriteAndAddAsync(grids.Grids[t], data.SpatialReference, name, replace: true, scale: data.Scale));
                }
            }
            if (method != RiskBandwidth.Manual) RiskSigma = sigma.ToString("G6", CultureInfo.CurrentCulture);

            string report = MarkedReport.DescribeRisk(x, sigma, note, data.Unit, grids, result, selection);
            if (paths.Count > 0)
                report += Environment.NewLine + "  Superficies de probabilidad (se reemplazan en cada corrida):" + Environment.NewLine
                          + string.Join(Environment.NewLine, paths.Select(p => "    " + p)) + Environment.NewLine;
            Results = MarkHeader(data, x) + report;
            Status = paths.Count > 0 ? "Listo. Las superficies se agregaron al mapa (reemplazan las anteriores)." : "Listo.";

            var inv = CultureInfo.InvariantCulture;
            string summary = $"σ = {sigma.ToString("G6", inv)} ({note})"
                             + (result == null ? "" : $"; segregación T = {result.Statistic.ToString("G6", inv)}, p = {result.PValue.ToString("G4", inv)}, {nsim} simulaciones, semilla {seed}")
                             + (paths.Count == 0 ? "" : "; rásteres " + string.Join(", ", paths));
            ActionLog.Info(HistoryMarkRisk + ": listo", summary);
            await RecordRunAsync(HistoryMarkRisk, data, paths.Count == 0 ? null : string.Join("; ", paths));
        }

        /// <summary>PP_Riesgo_&lt;tipo&gt; con solo letras, dígitos y guiones bajos (sin tildes), único dentro de la corrida.</summary>
        private static string RiskRasterName(string type, HashSet<string> used)
        {
            var normalized = type.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (char ch in normalized)
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '_');
            }
            string core = sb.ToString().Trim('_');
            if (core.Length == 0) core = "tipo";
            if (core.Length > 40) core = core[..40];
            string name = "PP_Riesgo_" + core, candidate = name;
            for (int k = 2; !used.Add(candidate); k++) candidate = name + "_" + k;
            return candidate;
        }

        private string DescribeMarks(string analysis)
        {
            var parts = new List<string> { "campo de marca: " + (SelectedMarkField ?? "ninguno") };
            if (analysis == HistoryMarkCross)
            {
                parts.Add("función: " + MarkFunction.Name);
                parts.Add("tipo i: " + MarkTypeI?.Value + (NeedsTypeJ ? ", tipo j: " + MarkTypeJ?.Value : ""));
                parts.Add("corrección: " + MarkCorrection?.Name);
                parts.Add("r máximo: " + (string.IsNullOrWhiteSpace(MarkRMax) ? "automático" : MarkRMax));
                if (IsMarkPcf) parts.Add("coeficiente de Stoyan: " + MarkStoyan);
                if (MarkUseEnvelope)
                {
                    parts.Add($"envolvente: {MarkEnvelopeType.Name}, {MarkSimulations} simulaciones, modelo nulo: {MarkNullModel.Name}"
                              + (IsIndependentCsr ? (MarkFixedCount ? ", n fijo" : ", Poisson") : "")
                              + $", semilla {SeedText(_markRunSeed, MarkSeed)}");
                    parts.Add("tests DCLF y MAD: " + (MarkGlobalTests ? "sí" : "no") + ", alternativa: " + MarkAlternative.Name);
                }
                else parts.Add("sin envolventes");
            }
            else
            {
                parts.Add("tipo: " + (RiskType?.Value ?? AllTypes));
                parts.Add("ancho de banda: " + RiskBandwidthChoice.Name + (string.IsNullOrEmpty(RiskSigma) ? "" : $" (σ = {RiskSigma})"));
                parts.Add("celda: " + (string.IsNullOrWhiteSpace(RiskCellSize) ? "automática" : RiskCellSize));
                parts.Add("superficies: " + (RiskSurfaces ? "sí" : "no"));
                parts.Add(RiskSegregationTest
                    ? $"test de segregación: {RiskSimulations} simulaciones, semilla {SeedText(_markRunSeed, MarkSeed)}"
                    : "sin test de segregación");
            }
            return string.Join("; ", parts);
        }

        #endregion
    }

    internal class CrossFunctionsButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Marks;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.MarkAnalysisChoice = pane.MarkAnalyses[0];
        }
    }

    internal class RelativeRiskButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Marks;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
                pane.MarkAnalysisChoice = pane.MarkAnalyses[1];
        }
    }
}
