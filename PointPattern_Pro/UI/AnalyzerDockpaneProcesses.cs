using PointPattern_Pro.Data;
using PointPatterns;
using PointPatterns.Exploration;
using PointPatterns.Statistics;
using PointPatterns.Interaction;
using PointPatterns.Marked;
using PointPatterns.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PointPattern_Pro.UI
{
    /// <summary>Estructura de dependencia entre puntos del modelo (fase 5).</summary>
    internal enum ModelStructure
    {
        Poisson,
        Strauss,
        HardCore,
        StraussHardCore,
        Geyer,
        Thomas,
        Matern,
        Lgcp,
    }

    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryProcessFit = "Modelos: ajuste de Gibbs o Cox";

        public IReadOnlyList<Choice<ModelStructure>> ModelStructures { get; } = new[]
        {
            new Choice<ModelStructure>(ModelStructure.Poisson, "Ninguna: puntos independientes (Poisson)"),
            new Choice<ModelStructure>(ModelStructure.Strauss, "Gibbs de Strauss: inhibición hasta r"),
            new Choice<ModelStructure>(ModelStructure.HardCore, "Gibbs de núcleo duro: distancia mínima h"),
            new Choice<ModelStructure>(ModelStructure.StraussHardCore, "Gibbs de Strauss con núcleo duro"),
            new Choice<ModelStructure>(ModelStructure.Geyer, "Gibbs de Geyer: inhibición o agregación hasta r"),
            new Choice<ModelStructure>(ModelStructure.Thomas, "Cox de Thomas: cúmulos gaussianos"),
            new Choice<ModelStructure>(ModelStructure.Matern, "Cox de Matérn: cúmulos en discos"),
            new Choice<ModelStructure>(ModelStructure.Lgcp, "Cox log-gaussiano (LGCP)"),
        };

        public IReadOnlyList<Choice<ContrastStatistic>> CoxStatistics { get; } = new[]
        {
            new Choice<ContrastStatistic>(ContrastStatistic.K, "K de Ripley (estable, recomendada)"),
            new Choice<ContrastStatistic>(ContrastStatistic.Pcf, "Correlación de pares g(r)"),
        };

        private Choice<ModelStructure> _modelStructure;
        public Choice<ModelStructure> ModelStructureChoice
        {
            get => _modelStructure ??= ModelStructures[0];
            set
            {
                SetProperty(ref _modelStructure, value ?? ModelStructures[0]);
                NotifyPropertyChanged(nameof(IsPoissonStructure));
                NotifyPropertyChanged(nameof(IsGibbsStructure));
                NotifyPropertyChanged(nameof(IsCoxStructure));
                NotifyPropertyChanged(nameof(NeedsRadius));
                NotifyPropertyChanged(nameof(NeedsHardCore));
                NotifyPropertyChanged(nameof(NeedsSaturation));
                NotifyPropertyChanged(nameof(ModelEnvelopeText));
                NotifyPropertyChanged(nameof(ModelStructureHint));
            }
        }

        public bool IsPoissonStructure => ModelStructureChoice.Value == ModelStructure.Poisson;
        public bool IsGibbsStructure => ModelStructureChoice.Value is ModelStructure.Strauss or ModelStructure.HardCore or ModelStructure.StraussHardCore or ModelStructure.Geyer;
        public bool IsCoxStructure => ModelStructureChoice.Value is ModelStructure.Thomas or ModelStructure.Matern or ModelStructure.Lgcp;
        public bool NeedsRadius => ModelStructureChoice.Value is ModelStructure.Strauss or ModelStructure.StraussHardCore or ModelStructure.Geyer;
        public bool NeedsHardCore => ModelStructureChoice.Value is ModelStructure.HardCore or ModelStructure.StraussHardCore;
        public bool NeedsSaturation => ModelStructureChoice.Value == ModelStructure.Geyer;
        public string ModelEnvelopeText => IsPoissonStructure ? "Envolvente del modelo (L inhomogénea, G o F)" : "Envolvente del modelo ajustado (L, G o F; bondad de ajuste)";

        private string _modelRadius = "";
        /// <summary>Radio r: un valor, o vacío para elegirlo por perfil de pseudoverosimilitud.</summary>
        public string ModelRadius { get => _modelRadius; set => SetProperty(ref _modelRadius, value); }

        private string _modelHardCore = "";
        public string ModelHardCore { get => _modelHardCore; set => SetProperty(ref _modelHardCore, value); }

        private string _modelSaturation = "2";
        public string ModelSaturation { get => _modelSaturation; set => SetProperty(ref _modelSaturation, value); }

        private Choice<ContrastStatistic> _coxStatistic;
        public Choice<ContrastStatistic> CoxStatistic { get => _coxStatistic ??= CoxStatistics[0]; set => SetProperty(ref _coxStatistic, value ?? CoxStatistics[0]); }

        private string _coxRMax = "";
        public string CoxRMax { get => _coxRMax; set => SetProperty(ref _coxRMax, value); }

        /// <summary>Sugerencia de la pestaña Interacción (escala de cúmulos o radio de inhibición) para esta capa.</summary>
        public string ModelStructureHint
        {
            get
            {
                var note = _interactionNote;
                if (note == null || note.PointLayerUri != PointLayer?.Layer?.URI)
                    return "Sugerencia: calcule antes L con envolvente en la pestaña Interacción; sus pistas (radio de inhibición o escala de cúmulos) aparecen aquí.";
                var sb = new StringBuilder($"Interacción ({note.Function}): {note.Conclusion}");
                if (note.Hints.Length > 0) sb.Append(" " + string.Join(" ", note.Hints));
                return sb.ToString();
            }
        }

        /// <summary>Distancia sugerida por la pestaña Interacción para el tipo de pista pedido.</summary>
        private double? HintDistance(params string[] kinds)
        {
            var note = _interactionNote;
            if (note?.HintKinds == null || note.HintDistances == null || note.PointLayerUri != PointLayer?.Layer?.URI) return null;
            for (int k = 0; k < note.HintKinds.Length && k < note.HintDistances.Length; k++)
                if (kinds.Contains(note.HintKinds[k]) && note.HintDistances[k] is double d && d > 0) return d;
            return null;
        }

        private IPointProcessModel _lastProcess;
        private ClusterModel _lastCluster;

        #region Ajuste de Gibbs y Cox

        private async Task RunProcessFitAsync(CancellationToken token)
        {
            var structure = ModelStructureChoice.Value;
            bool inhom = IsInhomogeneousModel;
            bool multitype = ModelMultitype;
            if (multitype && SelectedMarkField == null)
                throw new InvalidOperationException("Para el modelo multitipo, elija el campo de marca (especie o tipo) en la pestaña Marcas.");
            if (multitype && IsCoxStructure)
                throw new InvalidOperationException("Los modelos de Cox multitipo no están disponibles: desmarque «Multitipo» o use un modelo de Gibbs (Strauss multitipo).");
            var chosen = inhom ? ModelCovariates.Where(c => c.IsSelected).ToList() : new List<CovariateItem>();
            var trendKind = inhom ? ModelTrend.Value : SpatialTrend.None;
            if (inhom && chosen.Count == 0 && trendKind == SpatialTrend.None)
                throw new InvalidOperationException("El modelo inhomogéneo necesita al menos una covariable o una tendencia en x, y (o elija el homogéneo).");
            var spec = new PoissonModelSpec
            {
                Terms = chosen.Select(c => new CovariateTerm(c.Key, c.Form.Value)).ToArray(),
                Trend = trendKind,
                Multitype = multitype,
                TypeInteraction = multitype && ModelTypeInteraction && (chosen.Count > 0 || trendKind != SpatialTrend.None),
            };
            int? nd = string.IsNullOrWhiteSpace(ModelDummyGrid) ? null : ParseInt(ModelDummyGrid, "puntos de la grilla de cuadratura");
            if (nd is < 8) throw new FormatException("Use una grilla de cuadratura de al menos 8 × 8.");
            double? radius = NeedsRadius && !string.IsNullOrWhiteSpace(ModelRadius) ? ParseDouble(ModelRadius, "radio r") : null;
            double? hard = NeedsHardCore && !string.IsNullOrWhiteSpace(ModelHardCore) ? ParseDouble(ModelHardCore, "núcleo duro h") : null;
            double sat = NeedsSaturation ? ParseDouble(ModelSaturation, "saturación") : 1;
            double? coxRMax = IsCoxStructure && !string.IsNullOrWhiteSpace(CoxRMax) ? ParseDouble(CoxRMax, "r máximo") : null;
            var stat = CoxStatistic.Value;
            bool envelope = ModelEnvelope;
            int nsim = envelope ? ParseInt(ModelEnvelopeSimulations, "simulaciones") : 0;
            if (envelope && nsim < 19) throw new FormatException("Use al menos 19 simulaciones (con 19, el nivel de un test global es 5 %).");
            _modelRunSeed = envelope ? NewSeed(ModelSeed) : null;
            var envOptions = envelope ? new EnvelopeOptions { Simulations = nsim, Type = ModelEnvelopeType.Value, Seed = _modelRunSeed.Value } : null;
            bool tests = envelope && ModelGlobalTests;
            bool saveTable = ModelSaveTable;
            var envFn = ModelEnvelopeFunctionChoice.Value;
            bool intensity = ModelIntensityRaster && IsCoxStructure && inhom;
            double? cell = string.IsNullOrWhiteSpace(ModelCellSize) ? null : ParseDouble(ModelCellSize, "tamaño de celda");

            LoadedPattern data;
            MarkedPattern mx = null;
            if (multitype) (data, mx) = await LoadMarkedAsync();
            else data = await LoadAsync();
            var x = data.Pattern;
            var covariates = await LoadCovariatesAsync(chosen, data);
            var modelCovariates = chosen.ToDictionary(c => c.Key, c => covariates[c.Key]);
            var b = x.Window.Bounds;
            double cellSize = cell ?? Math.Max(b.Width, b.Height) / 250.0;

            // Radios del perfil: alrededor de la pista de la pestaña Interacción, o hasta 1/4 del lado menor.
            double minSide = Math.Min(b.Width, b.Height);
            double? hint = structure == ModelStructure.Geyer
                ? HintDistance("EscalaCumulos", "RadioCumulos", "RadioInhibicion")
                : HintDistance("RadioInhibicion", "NucleoDuro");
            double[] profileRadii = null;
            if (NeedsRadius && radius == null)
            {
                double top = hint is double hv ? Math.Min(2 * hv, minSide / 4) : minSide / 8;
                double from = top / 12;
                profileRadii = Enumerable.Range(1, 12).Select(k => from * k).ToArray();
            }
            if (structure == ModelStructure.StraussHardCore && hard == null && radius == null)
            {
                // Con h estimado, los radios del perfil deben superarlo.
                double h0 = ResolvedInteraction.EstimateHardCore(x.Points, null, 1)[0, 0];
                profileRadii = profileRadii.Where(r => r > h0 * 1.05).ToArray();
                if (profileRadii.Length == 0) throw new InvalidOperationException("Todos los radios del perfil son menores que el núcleo duro: escriba un r.");
            }

            var gibbsSpec = structure switch
            {
                ModelStructure.Strauss => GibbsInteractionSpec.Strauss(radius ?? 0),
                ModelStructure.HardCore => GibbsInteractionSpec.Hard(hard),
                ModelStructure.StraussHardCore => GibbsInteractionSpec.StraussHard(radius ?? 0, hard),
                ModelStructure.Geyer => GibbsInteractionSpec.GeyerSat(radius ?? 0, sat),
                _ => null,
            };
            var coxKind = structure switch
            {
                ModelStructure.Thomas => ClusterKind.Thomas,
                ModelStructure.Matern => ClusterKind.MaternCluster,
                _ => ClusterKind.Lgcp,
            };

            int total = envOptions == null ? 0 : ModelEnvelopes.SimulationCount(envOptions);
            var progress = new Progress<int>(d => { if (IsRunning) Status = $"Envolvente: simulando el modelo… {d} de {total}"; });
            var profileProgress = new Progress<int>(d => { if (IsRunning && profileRadii != null) Status = $"Perfil de r: {d} de {profileRadii.Length} radios…"; });
            Status = gibbsSpec != null ? "Ajustando el modelo de Gibbs…" : "Ajustando el modelo de Cox…";

            var r = await Task.Run(() =>
            {
                GibbsModel gibbs = null;
                GibbsProfile profile = null;
                ClusterModel cox = null;
                PoissonModel trendFit = null;
                if (gibbsSpec != null)
                {
                    if (profileRadii != null)
                        (gibbs, profile) = GibbsModel.FitProfile(multitype ? null : x, mx, spec, gibbsSpec, profileRadii, modelCovariates, nd, token, profileProgress);
                    else gibbs = mx != null && multitype ? GibbsModel.Fit(mx, spec, gibbsSpec, modelCovariates, nd, null, token)
                                                         : GibbsModel.Fit(x, spec, gibbsSpec, modelCovariates, nd, null, token);
                }
                else
                {
                    if (!spec.IsHomogeneous) trendFit = PoissonModel.Fit(x, spec, modelCovariates, nd, token);
                    cox = ClusterModel.Fit(x, coxKind, stat, trendFit, coxRMax, token);
                }
                token.ThrowIfCancellationRequested();
                IPointProcessModel model = (IPointProcessModel)gibbs ?? cox;
                DensityGrid grid = intensity && trendFit != null ? trendFit.IntensityGrid(cellSize, -1, token) : null;
                SummaryFunction obs = null;
                EnvelopeResult env = null;
                GlobalTestResult dclf = null, mad = null;
                if (envOptions != null && envFn != ModelEnvelopeFunction.L)
                {
                    (obs, env) = ProcessEnvelopes.Function(model, x, envFn == ModelEnvelopeFunction.G ? FunctionKind.G : FunctionKind.F,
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
                    obs = ProcessEnvelopes.LFunction(x, spec, modelCovariates, fo, token);
                    env = ProcessEnvelopes.Compute(model, obs, spec, modelCovariates, fo, envOptions, token, progress);
                    if (tests)
                    {
                        dclf = Envelopes.Dclf(env);
                        mad = Envelopes.Mad(env);
                    }
                }
                return (gibbs, profile, cox, model, grid, obs, env, dclf, mad);
            }, token);

            var outputs = new List<string>();
            if (r.grid != null)
            {
                Status = "Guardando PP_Intensidad_Cox…";
                outputs.Add(await DensityRasterWriter.WriteAndAddAsync(r.grid, data.SpatialReference, "PP_Intensidad_Cox", replace: true, scale: data.Scale));
            }
            if (saveTable)
            {
                Status = "Guardando la tabla de parámetros…";
                if (r.gibbs != null) outputs.Add(await ModelOutputWriter.WriteCoefficientsAsync(r.gibbs.Summary));
                else outputs.Add(await ModelOutputWriter.WriteClusterParametersAsync(r.cox.Name, r.cox.Summary, ClusterRows(r.cox.Summary)));
            }
            if (r.env != null)
            {
                Status = "Guardando la tabla de la función del modelo…";
                string sym = InteractionReport.Symbol(r.obs.Kind);
                outputs.Add(envFn == ModelEnvelopeFunction.L
                    ? await FunctionTableWriter.WriteAndAddAsync(r.obs, EdgeCorrectionKind.Isotropic, r.env, "PP_Funcion_L_Modelo", "L del modelo")
                    : await FunctionTableWriter.WriteAndAddAsync(r.obs, r.obs.Preferred, r.env, $"PP_Funcion_{sym}_Modelo", $"{sym} del modelo"));
            }

            var warnings = new List<string>();
            var note = _interactionNote;
            if (note != null && note.PointLayerUri == PointLayer?.Layer?.URI)
                warnings.Add($"Interacción ({note.Function}, bajo CSR): «{note.Conclusion}»" + (note.Hints.Length > 0 ? " Pistas: " + string.Join(" ", note.Hints) : ""));
            if (r.gibbs != null && radius != null && NeedsRadius)
                warnings.Add("El radio r se fijó a mano: deje el campo vacío para elegirlo por perfil de pseudoverosimilitud.");
            if (r.profile != null && hint is double hd)
                warnings.Add($"El perfil se calculó entre {N(r.profile.R[0])} y {N(r.profile.R[^1])} {data.Unit}, alrededor de la distancia sugerida por la pestaña Interacción ({N(hd)} {data.Unit}).");

            var report = new StringBuilder(multitype ? MarkHeader(data, mx) : Header(data));
            report.Append(r.gibbs != null ? ModelReport.DescribeGibbs(r.gibbs, data.Unit, r.profile, warnings)
                                          : ModelReport.DescribeCluster(r.cox, data.Unit, warnings));
            if (r.env != null)
                report.AppendLine().Append(envFn == ModelEnvelopeFunction.L
                    ? ModelReport.ProcessEnvelope(r.env, r.dclf, r.mad, data.Unit, ProcessEnvelopes.EffectiveTrend(spec) != null)
                    : WorkshopReport.FunctionEnvelope(r.obs.Kind, r.env, r.dclf, r.mad, data.Unit, "el modelo ajustado: " + r.model.Name));
            if (outputs.Count > 0)
            {
                report.AppendLine().AppendLine("SALIDAS (se reemplazan en cada ajuste)");
                foreach (var o in outputs) report.AppendLine("  " + o);
            }
            Results = report.ToString();

            ModelPlot = r.env != null ? (envFn == ModelEnvelopeFunction.L ? BuildProcessEnvelopePlot(r.obs, r.env, data.Unit, r.model.Name)
                                                                        : BuildFunctionEnvelopePlot(r.obs, r.env, data.Unit, r.model.Name))
                      : r.profile != null ? BuildProfilePlot(r.profile, data.Unit)
                      : r.cox != null ? BuildContrastPlot(r.cox.Summary, data.Unit)
                      : null;

            string key = DataKey(data, multitype);
            string label = r.gibbs != null ? $"{r.gibbs.Summary.Formula}, {r.gibbs.Summary.Interaction}" : $"{r.cox.Name} {r.cox.Summary.Formula} ({(stat == ContrastStatistic.K ? "K" : "g")})";
            _fittedModels.RemoveAll(e => e.DataKey == key && e.Label == label);
            _fittedModels.Add(r.gibbs != null
                ? new FittedModelEntry(label, key, r.gibbs.Summary, DateTime.Now)
                : new FittedModelEntry(label, key, null, DateTime.Now) { Cluster = r.cox.Summary });
            _lastModel = null;
            _lastProcess = r.model;
            _lastCluster = r.cox;
            _lastModelData = data;
            LastModelText = $"Último modelo: {r.model.Name}, {label} ({DataLabel(data, multitype)}).";
            MarkDirty();
            Status = (outputs.Count > 0 ? "Listo. Las salidas se agregaron al mapa (reemplazan las anteriores)." : "Listo.") +
                     CoverageNotice(r.gibbs?.Summary ?? r.cox?.Summary.TrendSummary, HistoryProcessFit);

            var inv = CultureInfo.InvariantCulture;
            string summary = r.gibbs != null
                ? $"{label}: logPL = {r.gibbs.Summary.LogLikelihood.ToString("G8", inv)}, AIC = {r.gibbs.Summary.Aic.ToString("G8", inv)}, " +
                  string.Join(", ", r.gibbs.Summary.Coefficients.Select(c => $"{c.Name} = {c.Estimate.ToString("G6", inv)} (EE {c.StdError.ToString("G3", inv)})")) +
                  TrendFrameLog(r.gibbs.Summary)
                : $"{label}: " + string.Join(", ", r.cox.Summary.ParameterNames.Zip(r.cox.Summary.Parameters, (n, v) => $"{n} = {v.ToString("G6", inv)}")) +
                  $", contraste {r.cox.Summary.Contrast.ToString("G6", inv)}" +
                  (r.cox.Summary.TrendSummary is { } ts
                      ? "; tendencia " + string.Join(", ", (ts.OriginalCoefficients ?? ts.Coefficients).Select(c => $"{c.Name} = {c.Estimate.ToString("G6", inv)}"))
                      : "");
            summary += (r.env == null ? "" : $"; envolvente {envFn} {nsim} sim., semilla {_modelRunSeed}")
                     + (r.dclf == null ? "" : $", DCLF p = {r.dclf.PValue.ToString("G4", inv)}, MAD p = {r.mad.PValue.ToString("G4", inv)}")
                     + (outputs.Count == 0 ? "" : "; salidas " + string.Join(", ", outputs));
            ActionLog.Info(HistoryProcessFit + ": listo", summary);
            await RecordRunAsync(HistoryModelFit, data, outputs.Count == 0 ? null : string.Join("; ", outputs));
        }

        private static IReadOnlyList<(string, double, string)> ClusterRows(ClusterFitSummary s)
        {
            var rows = new List<(string, double, string)>();
            switch (s.Kind)
            {
                case ClusterKind.Thomas:
                    rows.Add(("kappa", s.Kappa!.Value, "Intensidad de padres"));
                    rows.Add(("sigma", s.Scale, "Desvío de los hijos alrededor del padre"));
                    rows.Add(("mu", s.Mu, "Hijos por padre (media)"));
                    break;
                case ClusterKind.MaternCluster:
                    rows.Add(("kappa", s.Kappa!.Value, "Intensidad de padres"));
                    rows.Add(("R", s.Scale, "Radio del cúmulo"));
                    rows.Add(("mu", s.Mu, "Hijos por padre (media)"));
                    break;
                default:
                    rows.Add(("sigma2", s.Sigma2!.Value, "Varianza del campo gaussiano"));
                    rows.Add(("alpha", s.Scale, "Escala de la covarianza exponencial"));
                    rows.Add(("mu", s.Mu, "Media de log Λ"));
                    break;
            }
            rows.Add(("lambda", s.Lambda, "Intensidad media n/|W|"));
            rows.Add(("phi", s.Phi, "Fuerza de agregación g(0) − 1"));
            if (s.TrendSummary is { } t)
                foreach (var c in t.OriginalCoefficients ?? t.Coefficients)
                    rows.Add(("beta " + c.Name, c.Estimate, "Coeficiente de la tendencia en log λ (X, Y originales)"));
            return rows;
        }

        private static PlotData BuildProcessEnvelopePlot(SummaryFunction f, EnvelopeResult env, string unit, string model)
        {
            double[] T(double[] v) => v?.Select((y, k) => y - f.R[k]).ToArray();
            return new PlotData
            {
                Title = $"L(r) − r bajo el modelo ajustado: {model}",
                XLabel = $"r ({unit})",
                YLabel = "L(r) − r",
                R = f.R.ToArray(),
                Observed = T(env.Observed),
                Theo = T(env.Center),
                TheoLabel = "Media de las simulaciones del modelo",
                Lower = T(env.Lower),
                Upper = T(env.Upper),
                EnvelopeLabel = $"Envolvente {(env.Options.Type == EnvelopeType.Global ? "global" : "puntual")} ({env.Options.Simulations} sim. del modelo)",
            };
        }

        private static PlotData BuildProfilePlot(GibbsProfile p, string unit)
        {
            var ok = Enumerable.Range(0, p.R.Length).Where(k => double.IsFinite(p.LogPseudoLikelihood[k])).ToArray();
            return new PlotData
            {
                Title = "Perfil de la log-pseudoverosimilitud en el radio r",
                XLabel = $"r ({unit})",
                YLabel = "log PL",
                R = ok.Select(k => p.R[k]).ToArray(),
                Observed = ok.Select(k => p.LogPseudoLikelihood[k]).ToArray(),
                ObservedLabel = "log PL",
                Theo = ok.Select(k => p.LogPseudoLikelihood.Where(double.IsFinite).Max()).ToArray(),
                TheoLabel = $"Máximo (r = {p.BestR.ToString("G4", CultureInfo.CurrentCulture)})",
            };
        }

        private static PlotData BuildContrastPlot(ClusterFitSummary s, string unit)
        {
            bool k = s.Statistic == ContrastStatistic.K;
            var idx = Enumerable.Range(0, s.R.Length).Where(i => s.R[i] >= s.RMin && s.R[i] <= s.RMax && double.IsFinite(s.Observed[i])).ToArray();
            // K se muestra como L(r) − r para que se lea a simple vista.
            double T(double v, double r) => k ? Math.Sqrt(Math.Max(v, 0) / Math.PI) - r : v;
            return new PlotData
            {
                Title = k ? "L(r) − r observada y la del modelo ajustado" : "g(r) observada y la del modelo ajustado",
                XLabel = $"r ({unit})",
                YLabel = k ? "L(r) − r" : "g(r)",
                R = idx.Select(i => s.R[i]).ToArray(),
                Observed = idx.Select(i => T(s.Observed[i], s.R[i])).ToArray(),
                Theo = idx.Select(i => T(s.Fitted[i], s.R[i])).ToArray(),
                TheoLabel = "Modelo ajustado",
            };
        }

        #endregion

        #region Simulación de Gibbs y Cox

        private async Task RunProcessSimulateAsync(IPointProcessModel model, CancellationToken token)
        {
            var data = _lastModelData;
            int nsim = ParseInt(ModelSimulations, "patrones simulados");
            if (nsim > 999) throw new FormatException("Simule a lo sumo 999 patrones a la vez.");
            _modelRunSeed = NewSeed(ModelSeed);
            int seed = _modelRunSeed.Value;
            Status = "Simulando el modelo…";
            var sims = await Task.Run(() =>
            {
                var list = new (List<PointPatterns.Geometry.Point2D>, List<int>)[nsim];
                Parallel.For(0, nsim, new ParallelOptions { CancellationToken = token }, i =>
                    list[i] = model.Simulate(new Random(Envelopes.SeedFor(seed, i))));
                return list;
            }, token);
            Status = "Guardando PP_Simulacion…";
            string path = await ModelOutputWriter.WriteSimulationsAsync(sims, model.IsMultitype ? model.Types : null, data.SpatialReference, PointLayer?.Layer, seed, data.Scale,
                $"{model.Name} {model.Formula}");

            var sb = new StringBuilder(Header(data));
            sb.AppendLine($"SIMULACIÓN DEL MODELO: {model.Name.ToUpper(CultureInfo.CurrentCulture)} ({model.Formula})");
            sb.AppendLine($"  {nsim} patrón(es), semilla {seed}; " + (model is GibbsModel
                ? "nacimiento y muerte de Metropolis-Hastings (cadena de Markov; cada patrón parte de un Poisson y da muchos pasos)."
                : model is ClusterModel c && c.Kind == ClusterKind.Lgcp ? "campo gaussiano por incrustación circulante y Poisson condicional."
                : "padres de Poisson e hijos alrededor de cada uno."));
            var counts = sims.Select(s => s.Item1.Count).ToArray();
            sb.AppendLine($"  Puntos observados: {data.Pattern.Count}; simulados: " + (nsim <= 10 ? string.Join(", ", counts) : $"media {N(counts.Average())}, mínimo {counts.Min()}, máximo {counts.Max()}"));
            sb.AppendLine($"  Capa: {path}" + (nsim > 1 ? " (filtrada a la simulación 1; cambie la consulta de definición «Simulacion = …» para ver otra)" : ""));
            sb.AppendLine("  Compare los simulados con el patrón observado: si se ven claramente distintos, el modelo no capta algo de los datos.");
            Results = sb.ToString();
            Status = "Listo. El patrón simulado se agregó al mapa encima de los puntos (reemplaza al anterior).";
            ActionLog.Info(HistoryModelSimulate + ": listo", $"{model.Name}, {nsim} patrones, semilla {seed}; capa {path}");
            await RecordRunAsync(HistoryModelSimulate, data, path);
        }

        #endregion
    }
}
