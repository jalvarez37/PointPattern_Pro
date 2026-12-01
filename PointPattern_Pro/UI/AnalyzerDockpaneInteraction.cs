using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using PointPattern_Pro.Data;
using PointPatterns.Interaction;
using PointPatterns.Statistics;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Pestaña «Interacción» (fase 2): funciones resumen, envolventes Monte Carlo y tests globales.</summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryInteraction = "Interacción";

        public IReadOnlyList<Choice<FunctionKind>> InteractionFunctions { get; } = new[]
        {
            new Choice<FunctionKind>(FunctionKind.L, "L de Besag (recomendada)"),
            new Choice<FunctionKind>(FunctionKind.K, "K de Ripley"),
            new Choice<FunctionKind>(FunctionKind.Pcf, "g(r), correlación de pares"),
            new Choice<FunctionKind>(FunctionKind.G, "G, vecino más cercano"),
            new Choice<FunctionKind>(FunctionKind.F, "F, espacio vacío"),
            new Choice<FunctionKind>(FunctionKind.J, "J = (1 − G) / (1 − F)"),
        };

        public IReadOnlyList<Choice<EnvelopeType>> EnvelopeTypes { get; } = new[]
        {
            new Choice<EnvelopeType>(EnvelopeType.Global, "Global (test sobre todo el rango de r)"),
            new Choice<EnvelopeType>(EnvelopeType.Pointwise, "Puntual (mínimo y máximo en cada r)"),
        };

        public ObservableCollection<Choice<EdgeCorrectionKind>> InteractionCorrections { get; } = new();

        private Choice<FunctionKind> _interactionFunction;
        public Choice<FunctionKind> InteractionFunction
        {
            get => _interactionFunction ??= InteractionFunctions[0];
            set
            {
                SetProperty(ref _interactionFunction, value);
                RefreshInteractionCorrections();
                NotifyPropertyChanged(nameof(IsPcf));
                NotifyPropertyChanged(nameof(IsLFunction));
            }
        }

        public bool IsPcf => InteractionFunction.Value == FunctionKind.Pcf;
        public bool IsLFunction => InteractionFunction.Value == FunctionKind.L;

        private Choice<EdgeCorrectionKind> _interactionCorrection;
        public Choice<EdgeCorrectionKind> InteractionCorrection
        {
            get => _interactionCorrection;
            set => SetProperty(ref _interactionCorrection, value);
        }

        private void RefreshInteractionCorrections()
        {
            var previous = _pendingCorrection ?? _interactionCorrection?.Value;
            InteractionCorrections.Clear();
            foreach (var c in SummaryFunctions.AvailableCorrections(InteractionFunction.Value))
                InteractionCorrections.Add(new Choice<EdgeCorrectionKind>(c, CorrectionLabel(c)));
            InteractionCorrection = InteractionCorrections.FirstOrDefault(c => c.Value == previous) ?? InteractionCorrections[0];
            _pendingCorrection = null;
        }

        private EdgeCorrectionKind? _pendingCorrection;

        private static string CorrectionLabel(EdgeCorrectionKind c) => c switch
        {
            EdgeCorrectionKind.Isotropic => "Isotrópica de Ripley (recomendada)",
            EdgeCorrectionKind.Translate => "Traslación",
            EdgeCorrectionKind.Border => "Borde (muestra reducida)",
            EdgeCorrectionKind.KaplanMeier => "Kaplan-Meier (recomendada)",
            EdgeCorrectionKind.ReducedSample => "Borde reducido",
            _ => "Ninguna",
        };

        private string _interactionRMax = "";
        /// <summary>r máximo; vacío = regla de spatstat.</summary>
        public string InteractionRMax
        {
            get => _interactionRMax;
            set => SetProperty(ref _interactionRMax, value);
        }

        private string _stoyan = 0.15.ToString(CultureInfo.CurrentCulture);
        public string Stoyan
        {
            get => _stoyan;
            set => SetProperty(ref _stoyan, value);
        }

        private bool _showLMinusR = true;
        public bool ShowLMinusR
        {
            get => _showLMinusR;
            set => SetProperty(ref _showLMinusR, value);
        }

        private bool _useEnvelope = true;
        public bool UseEnvelope
        {
            get => _useEnvelope;
            set => SetProperty(ref _useEnvelope, value);
        }

        private string _envelopeSimulations = "199";
        public string EnvelopeSimulations
        {
            get => _envelopeSimulations;
            set => SetProperty(ref _envelopeSimulations, value);
        }

        private Choice<EnvelopeType> _envelopeType;
        public Choice<EnvelopeType> EnvelopeTypeChoice
        {
            get => _envelopeType ??= EnvelopeTypes[0];
            set => SetProperty(ref _envelopeType, value);
        }

        private bool _envelopeFixedCount;
        public bool EnvelopeFixedCount
        {
            get => _envelopeFixedCount;
            set => SetProperty(ref _envelopeFixedCount, value);
        }

        private string _envelopeSeed = "";
        /// <summary>Semilla; vacío = una nueva en cada corrida (queda en el informe y en el historial).</summary>
        public string EnvelopeSeed
        {
            get => _envelopeSeed;
            set => SetProperty(ref _envelopeSeed, value);
        }

        private bool _useGlobalTests = true;
        public bool UseGlobalTests
        {
            get => _useGlobalTests;
            set => SetProperty(ref _useGlobalTests, value);
        }

        private Choice<Alternative> _interactionAlternative;
        public Choice<Alternative> InteractionAlternative
        {
            get => _interactionAlternative ??= Alternatives[0];
            set => SetProperty(ref _interactionAlternative, value);
        }

        private bool _saveFunctionTable = true;
        public bool SaveFunctionTable
        {
            get => _saveFunctionTable;
            set => SetProperty(ref _saveFunctionTable, value);
        }

        private PlotData _plot;
        public PlotData Plot
        {
            get => _plot;
            set
            {
                SetProperty(ref _plot, value);
                NotifyPropertyChanged(nameof(HasPlot));
            }
        }

        public bool HasPlot => _plot != null && _plot.R.Length > 1;

        private CancellationTokenSource _cancel;
        private int? _runSeed;

        public ICommand InteractionCommand => _interactionCommand ??= new RelayCommand(async () => await RunInteractionAsync(), CanRun);
        private ICommand _interactionCommand;

        public ICommand CancelCommand => _cancelCommand ??= new RelayCommand(() => _cancel?.Cancel(), () => IsRunning && _cancel != null);
        private ICommand _cancelCommand;

        public ICommand SavePlotCommand => _savePlotCommand ??= new RelayCommand(() => SavePlotAs(Plot), () => HasPlot);
        private ICommand _savePlotCommand;

        private void SavePlotAs(PlotData plot)
        {
            try
            {
                string stem = new string((plot?.Title ?? "funcion").Split(':')[0].Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Imagen PNG (*.png)|*.png",
                    FileName = "PP_" + stem + ".png",
                    InitialDirectory = Project.Current?.HomeFolderPath ?? "",
                };
                if (dlg.ShowDialog() != true) return;
                FunctionPlot.SavePng(plot, dlg.FileName);
                Status = "Gráfico guardado en " + dlg.FileName;
                ActionLog.Info("Gráfico guardado", dlg.FileName);
            }
            catch (Exception ex)
            {
                ActionLog.Error("Guardar gráfico", ex);
                ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show("No se pudo guardar el gráfico: " + ex.Message);
            }
        }

        private static TestAlternative ToTestAlternative(Alternative a, FunctionKind kind)
        {
            bool higher = SummaryFunction.HigherMeansClustering(kind);
            return a switch
            {
                Alternative.Clustered => higher ? TestAlternative.Greater : TestAlternative.Less,
                Alternative.Regular => higher ? TestAlternative.Less : TestAlternative.Greater,
                _ => TestAlternative.TwoSided,
            };
        }

        private async Task RunInteractionAsync()
        {
            if (IsRunning) return;
            IsRunning = true;
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            Plot = null;
            try
            {
                var kind = InteractionFunction.Value;
                var correction = InteractionCorrection?.Value ?? SummaryFunctions.AvailableCorrections(kind)[0];
                double? rmax = string.IsNullOrWhiteSpace(InteractionRMax) ? null : ParseDouble(InteractionRMax, "r máximo");
                double stoyan = kind == FunctionKind.Pcf ? ParseDouble(Stoyan, "coeficiente de Stoyan") : 0.15;
                bool useEnvelope = UseEnvelope;
                int nsim = useEnvelope ? ParseInt(EnvelopeSimulations, "simulaciones") : 0;
                if (useEnvelope && nsim < 19) throw new FormatException("Use al menos 19 simulaciones (con 19, el nivel de un test global es 5 %).");
                _runSeed = null;
                if (useEnvelope)
                {
                    if (string.IsNullOrWhiteSpace(EnvelopeSeed)) _runSeed = Random.Shared.Next(1, int.MaxValue);
                    else if (int.TryParse(EnvelopeSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)) _runSeed = s;
                    else throw new FormatException("La semilla debe ser un número entero.");
                }
                var envOptions = useEnvelope
                    ? new EnvelopeOptions { Simulations = nsim, Type = EnvelopeTypeChoice.Value, FixedCount = EnvelopeFixedCount, Seed = _runSeed.Value }
                    : null;
                bool tests = useEnvelope && UseGlobalTests;
                var alternative = ToTestAlternative(InteractionAlternative.Value, kind);
                bool lMinusR = ShowLMinusR;
                bool save = SaveFunctionTable;
                bool rasterNull = useEnvelope && EnvelopeNullChoice.Value == EnvelopeNull.Raster;
                var envRaster = EnvelopeRaster;
                bool fixedCount = EnvelopeFixedCount;

                ActionLog.Info(HistoryInteraction + ": inicio", DescribeParameters(HistoryInteraction));
                var data = await LoadAsync();
                var x = data.Pattern;
                PointPatterns.Models.RasterIntensity nullModel = null;
                if (rasterNull)
                {
                    var z = await LoadRasterAsync(envRaster, "Z", data, CovTransform.None);
                    nullModel = new PointPatterns.Models.RasterIntensity(z, x.Window,
                        fixedCount ? PointPatterns.Models.RasterCountMode.Fixed : PointPatterns.Models.RasterCountMode.PoissonMean, x.Count);
                }

                // La traslación en ventanas poligonales intersecta polígonos por cada par: solo si se pide.
                var corrections = SummaryFunctions.AvailableCorrections(kind)
                    .Where(c => c == correction || c != EdgeCorrectionKind.Translate || x.Window.IsRectangle)
                    .ToArray();
                var fo = new SummaryFunctionOptions { RMax = rmax, Stoyan = stoyan, Corrections = corrections };

                Status = $"Calculando {InteractionReport.Symbol(kind)}(r)…";
                int totalSims = rasterNull && envOptions?.Type == EnvelopeType.Global ? 2 * nsim : nsim;
                var progress = new Progress<int>(d => { if (IsRunning) Status = $"Simulando patrones bajo la hipótesis nula… {d} de {totalSims}"; });
                var (f, env, dclf, mad) = await Task.Run(() =>
                {
                    var f = SummaryFunctions.Compute(kind, x, fo);
                    token.ThrowIfCancellationRequested();
                    EnvelopeResult env = null;
                    GlobalTestResult dclf = null, mad = null;
                    if (envOptions != null)
                    {
                        env = nullModel == null
                            ? Envelopes.Csr(x, f, correction, fo, envOptions, token, progress)
                            : Envelopes.Simulated(f, correction, fo, envOptions,
                                                  rng => new PointPatterns.PointPattern(nullModel.Simulate(rng).Points, x.Window), token, progress);
                        if (tests)
                        {
                            dclf = Envelopes.Dclf(env, alternative);
                            mad = Envelopes.Mad(env, alternative);
                        }
                    }
                    return (f, env, dclf, mad);
                }, token);

                string report = InteractionReport.Describe(f, correction, data.Unit, env, dclf, mad, lMinusR && kind == FunctionKind.L);
                if (nullModel != null)
                    report = $"HIPÓTESIS NULA DE LA ENVOLVENTE: Poisson inhomogéneo con λ proporcional al ráster «{envRaster.Name}» " +
                             (fixedCount ? $"(n = {x.Count} fijo, como rpoint(n, f = Z))" : $"(n de Poisson con media {x.Count})") + "." + Environment.NewLine +
                             "  La referencia de la envolvente y de los tests es la media de las simulaciones (no la curva CSR). Si la función" + Environment.NewLine +
                             "  observada queda dentro, la agregación que se ve bajo CSR se explica por la variación de la intensidad con el ráster." + Environment.NewLine +
                             Environment.NewLine + report;
                Plot = BuildPlot(f, correction, env, data.Unit, lMinusR);

                string path = null;
                if (save)
                {
                    Status = "Guardando la tabla de la función…";
                    path = await FunctionTableWriter.WriteAndAddAsync(f, correction, env);
                    report += Environment.NewLine + $"  Tabla de la función: {path}" + Environment.NewLine;
                }
                Results = Header(data) + report;
                Status = save ? "Listo. La tabla de la función se agregó al mapa (reemplaza la anterior)." : "Listo.";

                var inv = CultureInfo.InvariantCulture;
                string summary = $"{InteractionReport.Symbol(kind)} ({correction}), {f.R.Length} valores de r hasta {f.R[^1].ToString("G6", inv)}"
                                 + (env == null ? "" : $"; envolvente {env.Options.Type} de {nsim} simulaciones, semilla {env.Options.Seed}")
                                 + (dclf == null ? "" : $"; DCLF p = {dclf.PValue.ToString("G4", inv)}, MAD p = {mad.PValue.ToString("G4", inv)}")
                                 + (path == null ? "" : $"; tabla {path}");
                var exc = env == null ? Array.Empty<EnvelopeExcursion>() : InteractionReport.Excursions(env, kind);
                var hints = InteractionReport.ModelingHints(f, correction, exc, dclf, mad);
                if (nullModel == null)
                    RememberInteraction(PointLayer?.Layer?.URI, kind,
                        InteractionReport.Conclusion(f, f[correction], env, exc, dclf, mad, data.Unit, 0.05), hints, data.Unit);
                if (hints.Count > 0)
                    summary += "; sugerencias (orientativas): " + string.Join(", ", hints.Select(h =>
                        h.Kind + (h.Distance is double d ? " ≈ " + d.ToString("G4", inv) : "")));
                ActionLog.Info(HistoryInteraction + ": listo", summary);
                await RecordRunAsync(HistoryInteraction, data, path);
            }
            catch (OperationCanceledException)
            {
                ActionLog.Warning(HistoryInteraction, "cancelado por el usuario");
                Status = "Cálculo cancelado.";
            }
            catch (Exception ex)
            {
                ActionLog.Error(HistoryInteraction, ex);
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

        private static PlotData BuildPlot(SummaryFunction f, EdgeCorrectionKind correction, EnvelopeResult env, string unit, bool lMinusR)
        {
            bool shift = f.Kind == FunctionKind.L && lMinusR;
            double[] T(double[] v) => v == null ? null : shift ? v.Select((y, i) => y - f.R[i]).ToArray() : v.ToArray();
            string sym = InteractionReport.Symbol(f.Kind);
            string ylabel = shift ? "L(r) − r" : $"{sym}(r)";
            return new PlotData
            {
                Title = $"{ylabel}: {InteractionReport.FunctionName(f.Kind)}, corrección {InteractionReport.CorrectionName(correction)}",
                XLabel = $"r ({unit})",
                YLabel = ylabel,
                R = f.R.ToArray(),
                Observed = T(f[correction]),
                Theo = T(f.Theo),
                Lower = T(env?.Lower),
                Upper = T(env?.Upper),
                EnvelopeLabel = env == null ? "" :
                    $"Envolvente {(env.Options.Type == EnvelopeType.Global ? "global" : "puntual")} ({env.Options.Simulations} sim.)",
            };
        }

        private static readonly JsonSerializerOptions PlotJson = new()
        {
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private static string SerializePlot(PlotData plot) => plot == null ? "" : JsonSerializer.Serialize(plot, PlotJson);

        private static PlotData DeserializePlot(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return JsonSerializer.Deserialize<PlotData>(json, PlotJson); }
            catch (Exception) { return null; }
        }

        private string DescribeInteraction()
        {
            var parts = new List<string>
            {
                "función: " + InteractionFunction.Name,
                "corrección: " + InteractionCorrection?.Name,
                "r máximo: " + (string.IsNullOrWhiteSpace(InteractionRMax) ? "automático" : InteractionRMax),
            };
            if (IsPcf) parts.Add("coeficiente de Stoyan: " + Stoyan);
            if (UseEnvelope)
            {
                parts.Add("hipótesis nula: " + EnvelopeNullChoice.Name + (EnvelopeNeedsRaster ? $" ({EnvelopeRaster?.Name})" : ""));
                parts.Add($"envolvente: {EnvelopeTypeChoice.Name}, {EnvelopeSimulations} simulaciones"
                          + (EnvelopeFixedCount ? ", n fijo" : ", Poisson")
                          + $", semilla {(_runSeed?.ToString(CultureInfo.InvariantCulture) ?? EnvelopeSeed)}");
                parts.Add("tests DCLF y MAD: " + (UseGlobalTests ? "sí" : "no"));
                parts.Add("alternativa: " + InteractionAlternative.Name);
            }
            else parts.Add("sin envolventes");
            return string.Join("; ", parts);
        }
    }

    internal class InteractionButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Interaction;
    }

    internal class EnvelopeButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Interaction;

        protected override void OnClick()
        {
            base.OnClick();
            if (AnalyzerDockpaneViewModel.Current is AnalyzerDockpaneViewModel pane)
            {
                pane.UseEnvelope = true;
                pane.UseGlobalTests = true;
            }
        }
    }
}
