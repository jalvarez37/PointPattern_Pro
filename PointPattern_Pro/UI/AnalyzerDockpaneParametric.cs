using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using PointPattern_Pro.Data;
using PointPatterns.Geometry;
using PointPatterns.Interaction;
using PointPatterns.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Simulación de un modelo elegido con parámetros dados sobre un área (sin datos).</summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        private const string HistoryParametric = "Modelos: simulación con parámetros";

        public IReadOnlyList<Choice<ParametricModel>> ParametricModels { get; } = new[]
        {
            new Choice<ParametricModel>(ParametricModel.Poisson, "Aleatorio (CSR): Poisson homogéneo"),
            new Choice<ParametricModel>(ParametricModel.RasterPoisson, "Poisson inhomogéneo: λ proporcional a un ráster"),
            new Choice<ParametricModel>(ParametricModel.Strauss, "Regular: Gibbs de Strauss"),
            new Choice<ParametricModel>(ParametricModel.HardCore, "Regular: Gibbs de núcleo duro"),
            new Choice<ParametricModel>(ParametricModel.StraussHardCore, "Regular: Strauss con núcleo duro"),
            new Choice<ParametricModel>(ParametricModel.Geyer, "Regular o agregado: Gibbs de Geyer"),
            new Choice<ParametricModel>(ParametricModel.Thomas, "Agregado: Cox de Thomas"),
            new Choice<ParametricModel>(ParametricModel.Matern, "Agregado: Cox de Matérn"),
            new Choice<ParametricModel>(ParametricModel.Lgcp, "Agregado: Cox log-gaussiano (LGCP)"),
        };

        private Choice<ParametricModel> _parametricModel;
        public Choice<ParametricModel> ParametricModelChoice
        {
            get => _parametricModel ??= ParametricModels[0];
            set
            {
                SetProperty(ref _parametricModel, value ?? ParametricModels[0]);
                foreach (var n in new[] { nameof(SimNeedsIntensity), nameof(SimIntensityLabel), nameof(SimNeedsGamma), nameof(SimNeedsR),
                                          nameof(SimNeedsHardCore), nameof(SimNeedsSaturation), nameof(SimNeedsCluster), nameof(SimNeedsScale),
                                          nameof(SimScaleLabel), nameof(SimNeedsSigma2), nameof(SimModelHelp), nameof(SimNeedsRaster), nameof(SimNeedsCount) })
                    NotifyPropertyChanged(n);
            }
        }

        private ParametricModel Pm => ParametricModelChoice.Value;
        public bool SimNeedsIntensity => Pm is not (ParametricModel.Thomas or ParametricModel.Matern or ParametricModel.RasterPoisson);
        public string SimIntensityLabel => Pm switch
        {
            ParametricModel.Poisson => "λ: puntos por unidad²",
            ParametricModel.Lgcp => "λ: intensidad media por unidad²",
            _ => "β: intensidad sin interacción por unidad²",
        };
        public bool SimNeedsGamma => Pm is ParametricModel.Strauss or ParametricModel.StraussHardCore or ParametricModel.Geyer;
        public bool SimNeedsR => Pm is ParametricModel.Strauss or ParametricModel.StraussHardCore or ParametricModel.Geyer;
        public bool SimNeedsHardCore => Pm is ParametricModel.HardCore or ParametricModel.StraussHardCore;
        public bool SimNeedsSaturation => Pm == ParametricModel.Geyer;
        public bool SimNeedsCluster => Pm is ParametricModel.Thomas or ParametricModel.Matern;
        public bool SimNeedsScale => Pm is ParametricModel.Thomas or ParametricModel.Matern or ParametricModel.Lgcp;
        public bool SimNeedsSigma2 => Pm == ParametricModel.Lgcp;
        public string SimScaleLabel => Pm switch
        {
            ParametricModel.Thomas => "σ: desvío de los hijos",
            ParametricModel.Matern => "R: radio del cúmulo",
            _ => "α: escala de correlación",
        };
        public string SimModelHelp => Pm switch
        {
            ParametricModel.Poisson => "Puntos independientes y uniformes: n ~ Poisson(λ·área).",
            ParametricModel.RasterPoisson => "Puntos independientes; cada uno cae en un píxel elegido con probabilidad proporcional a su valor (y en un lugar al azar dentro de él), como rpoint(n, f = Z). El ráster debe ser ≥ 0 (use la población, no su logaritmo).",
            ParametricModel.Strauss => "Cada par a distancia ≤ r multiplica la densidad por γ (0 ≤ γ ≤ 1): γ = 1 es CSR, γ = 0 prohíbe pares a ≤ r. Hay menos de β·área puntos.",
            ParametricModel.HardCore => "Ningún par de puntos a distancia ≤ h; fuera de eso, independientes.",
            ParametricModel.StraussHardCore => "Ningún par a ≤ h, y cada par entre h y r multiplica la densidad por γ.",
            ParametricModel.Geyer => "Como Strauss, pero cada punto cuenta a lo sumo «saturación» vecinos: γ < 1 regular, γ > 1 agregado.",
            ParametricModel.Thomas => "Centros de Poisson (κ); alrededor de cada uno, Poisson(μ) puntos con desplazamiento gaussiano σ. λ = κ·μ.",
            ParametricModel.Matern => "Centros de Poisson (κ); alrededor de cada uno, Poisson(μ) puntos uniformes en un disco de radio R. λ = κ·μ.",
            _ => "La intensidad es aleatoria: log Λ es un campo gaussiano con varianza σ² y correlación e^(−d/α).",
        };

        private string _simIntensity = "";
        public string SimIntensity { get => _simIntensity; set => SetProperty(ref _simIntensity, value); }
        private string _simGamma = "0.5";
        public string SimGamma { get => _simGamma; set => SetProperty(ref _simGamma, value); }
        private string _simR = "";
        public string SimR { get => _simR; set => SetProperty(ref _simR, value); }
        private string _simHardCore = "";
        public string SimHardCore { get => _simHardCore; set => SetProperty(ref _simHardCore, value); }
        private string _simSaturation = "2";
        public string SimSaturation { get => _simSaturation; set => SetProperty(ref _simSaturation, value); }
        private string _simKappa = "";
        public string SimKappa { get => _simKappa; set => SetProperty(ref _simKappa, value); }
        private string _simMu = "";
        public string SimMu { get => _simMu; set => SetProperty(ref _simMu, value); }
        private string _simScale = "";
        public string SimScale { get => _simScale; set => SetProperty(ref _simScale, value); }
        private string _simSigma2 = "1";
        public string SimSigma2 { get => _simSigma2; set => SetProperty(ref _simSigma2, value); }

        private bool _simUseWindowLayer;
        /// <summary>Verdadero: el área es la capa de polígonos de la ventana (pestaña Datos); falso: la extensión visible del mapa.</summary>
        public bool SimUseWindowLayer
        {
            get => _simUseWindowLayer;
            set
            {
                SetProperty(ref _simUseWindowLayer, value);
                NotifyPropertyChanged(nameof(SimUseMapExtent));
            }
        }

        public bool SimUseMapExtent
        {
            get => !_simUseWindowLayer;
            set { if (value) SimUseWindowLayer = false; }
        }

        // Siempre habilitado: sin modelo ajustado, el botón explica qué falta en lugar de quedar gris sin decir por qué.
        public ICommand UseFittedParametersCommand => _useFittedParametersCommand ??= new RelayCommand(UseFittedParameters, () => true);
        private ICommand _useFittedParametersCommand;

        private string _fittedParamsText = "";
        /// <summary>Qué cargó (o por qué no cargó) el botón «Usar los parámetros del último modelo ajustado»; se muestra bajo el botón.</summary>
        public string FittedParamsText
        {
            get => _fittedParamsText;
            set
            {
                SetProperty(ref _fittedParamsText, value ?? "");
                NotifyPropertyChanged(nameof(HasFittedParamsText));
            }
        }
        public bool HasFittedParamsText => FittedParamsText.Length > 0;
        private bool _fittedParamsIsWarning;
        /// <summary>Verdadero cuando no se cargó nada: el recuadro se muestra en naranja en lugar de verde.</summary>
        public bool FittedParamsIsWarning { get => _fittedParamsIsWarning; set => SetProperty(ref _fittedParamsIsWarning, value); }

        private const string HistoryUseFitted = "Simulación: usar parámetros del último modelo";

        /// <summary>Copia los parámetros del último modelo ajustado (estacionario, sin marcas) a los campos y dice cuáles copió.</summary>
        private void UseFittedParameters()
        {
            var c = CultureInfo.CurrentCulture;
            var inv = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("G6", c);
            var model = _lastProcess;
            if (model == null)
            {
                FittedParamsIsWarning = true;
                FittedParamsText = "No se cargó nada: no hay un modelo ajustado en esta sesión de ArcGIS Pro (los modelos guardados en el proyecto "
                                   + "no se pueden reutilizar al reabrirlo). Ajuste un modelo en la pestaña Modelos y vuelva a pulsar el botón.";
                Status = "No hay un modelo ajustado en esta sesión.";
                ActionLog.Warning(HistoryUseFitted, "sin modelo ajustado en la sesión; no se cargó nada");
                return;
            }

            string unit = _lastModelData?.Unit;
            string u = string.IsNullOrEmpty(unit) ? "" : " " + unit;
            string u2 = string.IsNullOrEmpty(unit) ? " por unidad²" : $" por {unit}²";
            string source = $"«{model.Name}», {model.Formula}" + (_lastModelData?.PointLayerName is string layer ? $" (capa {layer})" : "");
            // Parámetros cargados: (etiqueta, valor, unidad). Con covariables solo se copian los parámetros que no
            // dependen del lugar (interacción o cúmulo); la intensidad varía en el espacio y queda sin tocar.
            var loaded = new List<(string Label, double Value, string Suffix)>();
            string notLoaded = null;
            ParametricModel target;
            switch (model)
            {
                case PoissonModel pm when pm.Spec.IsHomogeneous && !pm.IsMultitype:
                    target = ParametricModel.Poisson;
                    loaded.Add(("λ", Math.Exp(pm.Beta[0]), u2));
                    break;
                case GibbsModel g when !g.IsMultitype:
                    var inter = g.Interaction;
                    target = inter.Kind switch
                    {
                        GibbsKind.Strauss => ParametricModel.Strauss,
                        GibbsKind.HardCore => ParametricModel.HardCore,
                        GibbsKind.StraussHardCore => ParametricModel.StraussHardCore,
                        _ => ParametricModel.Geyer,
                    };
                    if (g.IsStationary) loaded.Add(("β", Math.Exp(g.Beta[0]), u2));
                    else notLoaded = "β (depende de las covariables)";
                    if (inter.Dim > 0) loaded.Add(("γ", g.Gamma[0], ""));
                    if (inter.Kind != GibbsKind.HardCore) loaded.Add(("r", inter.RadiusFor(0, 0), u));
                    if (inter.Kind is GibbsKind.HardCore or GibbsKind.StraussHardCore) loaded.Add(("h", inter.HardCoreFor(0, 0), u));
                    if (inter.Kind == GibbsKind.Geyer) loaded.Add(("saturación", inter.Saturation, ""));
                    break;
                case ClusterModel cm:
                    var s = cm.Summary;
                    bool trend = cm.Trend != null;
                    target = s.Kind switch
                    {
                        ClusterKind.Thomas => ParametricModel.Thomas,
                        ClusterKind.MaternCluster => ParametricModel.Matern,
                        _ => ParametricModel.Lgcp,
                    };
                    if (s.Kind == ClusterKind.Lgcp)
                    {
                        if (trend) notLoaded = "λ (depende de las covariables)";
                        else loaded.Add(("λ", s.Lambda, u2));
                        loaded.Add(("σ²", s.Sigma2!.Value, ""));
                        loaded.Add(("α", s.Scale, u));
                    }
                    else
                    {
                        if (trend) notLoaded = "κ y μ (la intensidad depende de las covariables)";
                        else
                        {
                            loaded.Add(("κ", s.Kappa!.Value, u2));
                            loaded.Add(("μ", s.Mu, ""));
                        }
                        loaded.Add((s.Kind == ClusterKind.Thomas ? "σ" : "R", s.Scale, u));
                    }
                    break;
                default:
                    string why = model.IsMultitype
                        ? "tiene tipos (marcas)"
                        : "tiene covariables o tendencia: su intensidad cambia en el espacio y no hay otro parámetro que copiar";
                    FittedParamsIsWarning = true;
                    FittedParamsText = $"No se cargó nada: el último modelo, {source}, {why}. "
                                       + "Para simularlo tal cual, elija «Qué simular: El último modelo ajustado (pestaña Modelos)».";
                    Status = "El último modelo no se puede escribir como parámetros: no se copió nada.";
                    ActionLog.Warning(HistoryUseFitted, $"no compatible ({why}): {model.Name}, {model.Formula}; no se cargó nada");
                    return;
            }

            ParametricModelChoice = ParametricModels.First(x => x.Value == target);
            foreach (var (label, value, _) in loaded)
            {
                string v = F(value);
                switch (label)
                {
                    case "λ" or "β": SimIntensity = v; break;
                    case "γ": SimGamma = v; break;
                    case "r": SimR = v; break;
                    case "h": SimHardCore = v; break;
                    case "saturación": SimSaturation = v; break;
                    case "κ": SimKappa = v; break;
                    case "μ": SimMu = v; break;
                    case "σ²": SimSigma2 = v; break;
                    default: SimScale = v; break; // σ, R o α
                }
            }

            string list = string.Join("; ", loaded.Select(p => $"{p.Label} = {F(p.Value)}{p.Suffix}")) + ".";
            FittedParamsIsWarning = notLoaded != null;
            FittedParamsText = notLoaded == null
                ? $"✓ Cargado a las {DateTime.Now:HH:mm} desde {source}.\nModelo: {ParametricModelChoice.Name}.\n{list}"
                : $"⚠ Carga parcial a las {DateTime.Now:HH:mm} desde {source}.\nModelo: {ParametricModelChoice.Name}.\n"
                  + $"Cargados: {list}\nNO cargado: {notLoaded}; el campo conserva el valor anterior y la simulación será estacionaria. "
                  + "Para simular el modelo con sus covariables, elija «Qué simular: El último modelo ajustado (pestaña Modelos)».";
            Status = notLoaded == null ? $"Parámetros copiados de: {model.Name}." : $"Carga parcial de: {model.Name} (falta {notLoaded}).";
            string detail = $"{model.Name}, {model.Formula} → {target}: "
                            + string.Join(", ", loaded.Select(p => $"{p.Label} = {p.Value.ToString("G6", inv)}"));
            if (notLoaded == null) ActionLog.Info(HistoryUseFitted, detail);
            else ActionLog.Warning(HistoryUseFitted, detail + $"; no cargado: {notLoaded}");
        }

        private ParametricSpec ReadParametricSpec()
        {
            double Opt(bool needed, string text, string what) => needed ? ParseDouble(text, what) : 0;
            var m = Pm;
            return new ParametricSpec
            {
                Model = m,
                Intensity = Opt(SimNeedsIntensity, SimIntensity, m == ParametricModel.Poisson || m == ParametricModel.Lgcp ? "λ" : "β"),
                Gamma = SimNeedsGamma ? ParseDouble(SimGamma, "γ") : 1,
                R = Opt(SimNeedsR, SimR, "r"),
                HardCore = Opt(SimNeedsHardCore, SimHardCore, "h"),
                Saturation = SimNeedsSaturation ? ParseDouble(SimSaturation, "saturación") : 1,
                Kappa = Opt(SimNeedsCluster, SimKappa, "κ"),
                Mu = Opt(SimNeedsCluster, SimMu, "μ"),
                Scale = Opt(SimNeedsScale, SimScale, SimScaleLabel.Split(':')[0]),
                Sigma2 = Opt(SimNeedsSigma2, SimSigma2, "σ²"),
                CountMode = SimCountMode.Value,
                Count = SimNeedsCount ? ParseDouble(SimCount, "número de puntos n") : 0,
            };
        }

        private async Task RunParametricSimulationAsync(CancellationToken token)
        {
            var spec = ReadParametricSpec();
            int nsim = ParseInt(ModelSimulations, "patrones simulados");
            if (nsim < 1 || nsim > 999) throw new FormatException("Simule entre 1 y 999 patrones.");
            var areaLayer = SimUseWindowLayer ? WindowLayer?.Layer : null;
            if (SimUseWindowLayer && areaLayer == null)
                throw new InvalidOperationException("Elija una capa de polígonos como ventana de estudio en la pestaña Datos, o use la extensión visible del mapa.");
            Status = "Leyendo el área…";
            var reportUnit = ReportUnitChoice.Value;
            var (window, sr, unit, description, scale) = await QueuedTask.Run(() => PatternLoader.LoadArea(areaLayer, reportUnit));
            if (spec.Model == ParametricModel.RasterPoisson)
            {
                var rl = FindLayer<RasterLayer>(SimRaster, "el ráster de la intensidad");
                Status = $"Leyendo el ráster «{SimRaster.Name}»…";
                var z = await CovariateLoader.ReadRasterAsync(rl, "Z", sr, window, scale);
                spec = spec with { Raster = new RasterCovariate(SimRaster.Name, z.Extent, z.Columns, z.Rows, z.Values, z.Description) };
            }
            var model = ParametricSimulation.Create(window, spec);
            var simulate = ParametricSimulation.Simulator(model, spec);
            _modelRunSeed = NewSeed(ModelSeed);
            int seed = _modelRunSeed.Value;
            Status = "Simulando…";
            var sims = await Task.Run(() =>
            {
                var list = new (List<Point2D>, List<int>)[nsim];
                Parallel.For(0, nsim, new ParallelOptions { CancellationToken = token }, i => list[i] = simulate(new Random(Envelopes.SeedFor(seed, i))));
                return list;
            }, token);
            Status = "Guardando PP_Simulacion…";
            string path = await ModelOutputWriter.WriteSimulationsAsync(sims, null, sr, PointLayer?.Layer, seed, scale,
                ParametricModelChoice.Name + " (parámetros dados)");

            var counts = sims.Select(s => s.Item1.Count).ToArray();
            double expected = ParametricSimulation.ExpectedCount(window, spec);
            var c = CultureInfo.CurrentCulture;
            string N(double v) => v.ToString("G4", c);
            var sb = new StringBuilder();
            sb.AppendLine("SIMULACIÓN CON PARÁMETROS DADOS");
            sb.AppendLine($"  Modelo: {ParametricSimulation.Describe(spec, unit)}");
            sb.AppendLine($"  Patrón {ParametricSimulation.Character(spec)}.");
            sb.AppendLine($"  Área: {description}, {N(window.Area)} {unit}²");
            sb.AppendLine($"  {nsim} patrón(es), semilla {seed}" + (model is GibbsModel ? $"; Metropolis-Hastings de nacimiento y muerte ({new GibbsSimulator((GibbsModel)model).Steps:N0} pasos)" : ""));
            sb.AppendLine(model is GibbsModel
                ? $"  β·área = {N(expected)} es una cota: la inhibición deja menos puntos. Simulados: "
                : $"  Puntos esperados λ·área = {N(expected)}; simulados: ");
            sb.AppendLine("    " + (nsim <= 10 ? string.Join(", ", counts) : $"media {N(counts.Average())}, mínimo {counts.Min()}, máximo {counts.Max()}"));
            sb.AppendLine($"  Capa: {path}" + (nsim > 1 ? " (filtrada a la simulación 1; cambie la consulta de definición «Simulacion = …» para ver otra)" : ""));
            sb.AppendLine("  Para comprobar el carácter del patrón, úselo como capa de puntos y calcule L con envolvente en la pestaña Interacción.");
            Results = sb.ToString();
            Status = "Listo. El patrón simulado se agregó al mapa encima de los puntos (reemplaza al anterior).";
            ActionLog.Info(HistoryParametric + ": listo", $"{ParametricSimulation.Describe(spec, unit)}; área {description}; {nsim} patrones, semilla {seed}; capa {path}");
        }

        private string DescribeParametric() =>
            $"modelo: {ParametricModelChoice.Name}; área: {(SimUseWindowLayer ? "capa de ventana" : "extensión del mapa")}; patrones: {ModelSimulations}, semilla {SeedText(_modelRunSeed, ModelSeed)}";
    }
}
