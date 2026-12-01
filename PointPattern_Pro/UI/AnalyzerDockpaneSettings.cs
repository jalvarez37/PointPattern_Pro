using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using PointPattern_Pro.Data;
using PointPatterns.Exploration;
using PointPatterns.Geometry;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace PointPattern_Pro.UI
{
    /// <summary>Guardado del estado del analizador en el proyecto y registro del historial de corridas.</summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        /// <summary>El panel, si ya se creó; null si todavía no se abrió en esta sesión.</summary>
        internal static AnalyzerDockpaneViewModel Current =>
            FrameworkApplication.DockPaneManager.IsDockPaneCreated(DockPaneId)
                ? FrameworkApplication.DockPaneManager.Find(DockPaneId) as AnalyzerDockpaneViewModel
                : null;

        /// <summary>Claves que se guardan en el proyecto.</summary>
        internal static readonly string[] SettingKeys = new[]
        {
            "PointLayer", "WindowLayer", "WindowMethod", "SelectedOnly", "ShowWindowOnMap", "SelectedTab",
            "Alternative", "DrawNearestNeighbourLines",
            "QuadratShape", "QuadratRule", "QuadratColumns", "QuadratRows",
            "PopulationField", "Kernel", "BandwidthMethod", "Sigma", "EdgeCorrection", "CellSize",
            "InteractionFunction", "InteractionCorrection", "InteractionRMax", "Stoyan", "ShowLMinusR",
            "UseEnvelope", "EnvelopeSimulations", "EnvelopeType", "EnvelopeFixedCount", "EnvelopeSeed",
            "UseGlobalTests", "InteractionAlternative", "SaveFunctionTable", "Plot",
            "MarkField", "MarkAnalysis", "MarkFunction", "MarkTypeI", "MarkTypeJ", "MarkCorrection", "MarkRMax", "MarkStoyan",
            "MarkShowLMinusR", "MarkUseEnvelope", "MarkNullModel", "MarkEnvelopeType", "MarkSimulations", "MarkSeed", "MarkFixedCount",
            "MarkGlobalTests", "MarkAlternative", "MarkSaveTable", "MarkPlot",
            "RiskType", "RiskBandwidth", "RiskSigma", "RiskCellSize", "RiskSurfaces", "RiskSegregationTest", "RiskSimulations",
            "Status", "Results",
        }.Concat(ModelSettingKeys).Concat(WorkshopSettingKeys).Concat(LayoutSettingKeys).ToArray();

        /// <summary>Propiedades cuyo cambio marca el proyecto como modificado.</summary>
        private static readonly HashSet<string> PersistedProperties = new HashSet<string>
        {
            nameof(PointLayer), nameof(WindowLayer), nameof(SelectedOnly), nameof(ShowWindowOnMap), nameof(SelectedTab),
            nameof(SelectedAlternative), nameof(DrawNearestNeighbourLines),
            nameof(QuadratShapeChoice), nameof(QuadratRule), nameof(QuadratColumns), nameof(QuadratRows),
            nameof(PopulationField), nameof(Kernel), nameof(BandwidthMethodChoice), nameof(Sigma),
            nameof(EdgeCorrectionChoice), nameof(CellSize), nameof(Results),
            nameof(InteractionFunction), nameof(InteractionCorrection), nameof(InteractionRMax), nameof(Stoyan), nameof(ShowLMinusR),
            nameof(UseEnvelope), nameof(EnvelopeSimulations), nameof(EnvelopeTypeChoice), nameof(EnvelopeFixedCount), nameof(EnvelopeSeed),
            nameof(UseGlobalTests), nameof(InteractionAlternative), nameof(SaveFunctionTable), nameof(Plot),
            nameof(MarkField), nameof(MarkAnalysisChoice), nameof(MarkFunction), nameof(MarkTypeI), nameof(MarkTypeJ), nameof(MarkCorrection),
            nameof(MarkRMax), nameof(MarkStoyan), nameof(MarkShowLMinusR), nameof(MarkUseEnvelope), nameof(MarkNullModel), nameof(MarkEnvelopeType),
            nameof(MarkSimulations), nameof(MarkSeed), nameof(MarkFixedCount), nameof(MarkGlobalTests), nameof(MarkAlternative), nameof(MarkSaveTable),
            nameof(MarkPlot), nameof(RiskType), nameof(RiskBandwidthChoice), nameof(RiskSigma), nameof(RiskCellSize), nameof(RiskSurfaces),
            nameof(RiskSegregationTest), nameof(RiskSimulations),
        }.Concat(ModelPersistedProperties).Concat(WorkshopPersistedProperties).ToHashSet();

        // Capas y campo guardados que todavía no se encontraron (el mapa puede no estar activo al abrir el proyecto).
        private string _pendingPointUri, _pendingWindowUri, _pendingPopulation;
        private BoundingMethod? _pendingWindowMethod;
        private bool _applyingSettings, _settingsHooked;

        private void HookSettings()
        {
            if (_settingsHooked) return;
            _settingsHooked = true;
            var saved = Module1.Current?.PanelSettings;
            if (saved != null && saved.Count > 0) ApplySettings(saved);
            PropertyChanged += OnPersistedPropertyChanged;
        }

        private void OnPersistedPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_applyingSettings || !PersistedProperties.Contains(e.PropertyName)) return;
            try { Project.Current?.SetDirty(true); } catch (Exception) { /* sin proyecto abierto */ }
        }

        internal Dictionary<string, string> CollectSettings()
        {
            var inv = CultureInfo.InvariantCulture;
            var d = new Dictionary<string, string>
            {
                ["PointLayer"] = PointLayer?.Layer?.URI ?? _pendingPointUri,
                ["WindowLayer"] = WindowLayer?.Layer?.URI ?? (WindowLayer == null ? _pendingWindowUri : null),
                ["WindowMethod"] = (WindowLayer?.Layer == null ? WindowLayer?.Method : null)?.ToString(),
                ["SelectedOnly"] = SelectedOnly.ToString(inv),
                ["ShowWindowOnMap"] = ShowWindowOnMap.ToString(inv),
                ["SelectedTab"] = SelectedTab.ToString(inv),
                ["Alternative"] = SelectedAlternative?.Value.ToString(),
                ["DrawNearestNeighbourLines"] = DrawNearestNeighbourLines.ToString(inv),
                ["QuadratShape"] = QuadratShapeChoice?.Value.ToString(),
                ["QuadratRule"] = QuadratRule?.Value.ToString(),
                ["QuadratColumns"] = QuadratColumns,
                ["QuadratRows"] = QuadratRows,
                ["PopulationField"] = SelectedPopulationField ?? _pendingPopulation ?? "",
                ["Kernel"] = Kernel?.Value.ToString(),
                ["BandwidthMethod"] = BandwidthMethodChoice?.Value.ToString(),
                ["Sigma"] = Sigma,
                ["EdgeCorrection"] = EdgeCorrectionChoice?.Value.ToString(),
                ["CellSize"] = CellSize,
                ["InteractionFunction"] = InteractionFunction.Value.ToString(),
                ["InteractionCorrection"] = InteractionCorrection?.Value.ToString(),
                ["InteractionRMax"] = InteractionRMax,
                ["Stoyan"] = Stoyan,
                ["ShowLMinusR"] = ShowLMinusR.ToString(inv),
                ["UseEnvelope"] = UseEnvelope.ToString(inv),
                ["EnvelopeSimulations"] = EnvelopeSimulations,
                ["EnvelopeType"] = EnvelopeTypeChoice.Value.ToString(),
                ["EnvelopeFixedCount"] = EnvelopeFixedCount.ToString(inv),
                ["EnvelopeSeed"] = EnvelopeSeed,
                ["UseGlobalTests"] = UseGlobalTests.ToString(inv),
                ["InteractionAlternative"] = InteractionAlternative.Value.ToString(),
                ["SaveFunctionTable"] = SaveFunctionTable.ToString(inv),
                ["Plot"] = SerializePlot(Plot),
                ["MarkField"] = SelectedMarkField ?? _pendingMarkField ?? "",
                ["MarkAnalysis"] = MarkAnalysisChoice.Value.ToString(),
                ["MarkFunction"] = MarkFunction.Value.ToString(),
                ["MarkTypeI"] = MarkTypeI?.Value ?? _pendingTypeI,
                ["MarkTypeJ"] = MarkTypeJ?.Value ?? _pendingTypeJ,
                ["MarkCorrection"] = MarkCorrection?.Value.ToString(),
                ["MarkRMax"] = MarkRMax,
                ["MarkStoyan"] = MarkStoyan,
                ["MarkShowLMinusR"] = MarkShowLMinusR.ToString(inv),
                ["MarkUseEnvelope"] = MarkUseEnvelope.ToString(inv),
                ["MarkNullModel"] = MarkNullModel.Value.ToString(),
                ["MarkEnvelopeType"] = MarkEnvelopeType.Value.ToString(),
                ["MarkSimulations"] = MarkSimulations,
                ["MarkSeed"] = MarkSeed,
                ["MarkFixedCount"] = MarkFixedCount.ToString(inv),
                ["MarkGlobalTests"] = MarkGlobalTests.ToString(inv),
                ["MarkAlternative"] = MarkAlternative.Value.ToString(),
                ["MarkSaveTable"] = MarkSaveTable.ToString(inv),
                ["MarkPlot"] = SerializePlot(MarkPlot),
                ["RiskType"] = RiskType?.Value ?? _pendingRiskType,
                ["RiskBandwidth"] = RiskBandwidthChoice.Value.ToString(),
                ["RiskSigma"] = RiskSigma,
                ["RiskCellSize"] = RiskCellSize,
                ["RiskSurfaces"] = RiskSurfaces.ToString(inv),
                ["RiskSegregationTest"] = RiskSegregationTest.ToString(inv),
                ["RiskSimulations"] = RiskSimulations,
                ["Status"] = Status,
                ["Results"] = Results,
            };
            CollectModelSettings(d);
            CollectWorkshopSettings(d);
            CollectLayoutSettings(d);
            return d;
        }

        internal void ApplySettings(IReadOnlyDictionary<string, string> s)
        {
            if (s == null) return;
            _applyingSettings = true;
            try
            {
                if (s.Count == 0)
                {
                    // Proyecto sin ajustes guardados: no arrastrar el informe del proyecto anterior.
                    Results = "";
                    Status = "Elija una capa de puntos y un análisis.";
                }
                string Get(string key) => s.TryGetValue(key, out var v) ? v : null;
                bool? Bool(string key) => bool.TryParse(Get(key), out bool b) ? b : null;
                Choice<T> Pick<T>(IReadOnlyList<Choice<T>> list, string key, Choice<T> current) where T : struct, Enum =>
                    Enum.TryParse(Get(key), out T v) ? list.FirstOrDefault(c => c.Value.Equals(v)) ?? current : current;

                if (Bool("SelectedOnly") is bool so) SelectedOnly = so;
                if (Bool("ShowWindowOnMap") is bool sw) ShowWindowOnMap = sw;
                if (Bool("DrawNearestNeighbourLines") is bool dn) DrawNearestNeighbourLines = dn;
                if (int.TryParse(Get("SelectedTab"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tab)) SelectedTab = tab;

                SelectedAlternative = Pick(Alternatives, "Alternative", SelectedAlternative);
                QuadratShapeChoice = Pick(QuadratShapes, "QuadratShape", QuadratShapeChoice);
                QuadratRule = Pick(QuadratRules, "QuadratRule", QuadratRule);
                Kernel = Pick(Kernels, "Kernel", Kernel);
                BandwidthMethodChoice = Pick(BandwidthMethods, "BandwidthMethod", BandwidthMethodChoice);
                EdgeCorrectionChoice = Pick(EdgeCorrections, "EdgeCorrection", EdgeCorrectionChoice);

                if (Get("QuadratColumns") is string qc) QuadratColumns = qc;
                if (Get("QuadratRows") is string qr) QuadratRows = qr;
                if (Get("Sigma") is string sg) Sigma = sg;
                if (Get("CellSize") is string cs) CellSize = cs;
                if (Get("Results") is string res) Results = res;

                // Interacción
                if (Bool("ShowLMinusR") is bool lr) ShowLMinusR = lr;
                if (Bool("UseEnvelope") is bool ue) UseEnvelope = ue;
                if (Bool("EnvelopeFixedCount") is bool fc) EnvelopeFixedCount = fc;
                if (Bool("UseGlobalTests") is bool gt) UseGlobalTests = gt;
                if (Bool("SaveFunctionTable") is bool sft) SaveFunctionTable = sft;
                InteractionAlternative = Pick(Alternatives, "InteractionAlternative", InteractionAlternative);
                EnvelopeTypeChoice = Pick(EnvelopeTypes, "EnvelopeType", EnvelopeTypeChoice);
                if (Enum.TryParse(Get("InteractionCorrection"), out PointPatterns.Interaction.EdgeCorrectionKind ic)) _pendingCorrection = ic;
                InteractionFunction = Pick(InteractionFunctions, "InteractionFunction", InteractionFunction);
                if (_pendingCorrection != null) RefreshInteractionCorrections();
                if (Get("InteractionRMax") is string irm) InteractionRMax = irm;
                if (Get("Stoyan") is string sto && !string.IsNullOrEmpty(sto)) Stoyan = sto;
                if (Get("EnvelopeSimulations") is string es && !string.IsNullOrEmpty(es)) EnvelopeSimulations = es;
                if (Get("EnvelopeSeed") is string seed) EnvelopeSeed = seed;
                Plot = DeserializePlot(Get("Plot"));

                // Marcas
                MarkAnalysisChoice = Pick(MarkAnalyses, "MarkAnalysis", MarkAnalysisChoice);
                if (Enum.TryParse(Get("MarkCorrection"), out PointPatterns.Interaction.EdgeCorrectionKind mc)) _pendingMarkCorrection = mc;
                MarkFunction = Pick(MarkFunctions, "MarkFunction", MarkFunction);
                if (_pendingMarkCorrection != null) RefreshMarkCorrections();
                MarkNullModel = Pick(MarkNullModels, "MarkNullModel", MarkNullModel);
                MarkEnvelopeType = Pick(EnvelopeTypes, "MarkEnvelopeType", MarkEnvelopeType);
                MarkAlternative = Pick(MarkAlternatives, "MarkAlternative", MarkAlternative);
                RiskBandwidthChoice = Pick(RiskBandwidths, "RiskBandwidth", RiskBandwidthChoice);
                if (Bool("MarkShowLMinusR") is bool mlr) MarkShowLMinusR = mlr;
                if (Bool("MarkUseEnvelope") is bool mue) MarkUseEnvelope = mue;
                if (Bool("MarkFixedCount") is bool mfc) MarkFixedCount = mfc;
                if (Bool("MarkGlobalTests") is bool mgt) MarkGlobalTests = mgt;
                if (Bool("MarkSaveTable") is bool mst) MarkSaveTable = mst;
                if (Bool("RiskSurfaces") is bool rs) RiskSurfaces = rs;
                if (Bool("RiskSegregationTest") is bool rst) RiskSegregationTest = rst;
                if (Get("MarkRMax") is string mrm) MarkRMax = mrm;
                if (Get("MarkStoyan") is string msto && !string.IsNullOrEmpty(msto)) MarkStoyan = msto;
                if (Get("MarkSimulations") is string msim && !string.IsNullOrEmpty(msim)) MarkSimulations = msim;
                if (Get("MarkSeed") is string mseed) MarkSeed = mseed;
                if (Get("RiskSigma") is string rsg) RiskSigma = rsg;
                if (Get("RiskCellSize") is string rcs) RiskCellSize = rcs;
                if (Get("RiskSimulations") is string rsim && !string.IsNullOrEmpty(rsim)) RiskSimulations = rsim;
                MarkPlot = DeserializePlot(Get("MarkPlot"));
                string NonEmpty(string key) => string.IsNullOrEmpty(Get(key)) ? null : Get(key);
                _pendingMarkField = NonEmpty("MarkField");
                _pendingTypeI = NonEmpty("MarkTypeI");
                _pendingTypeJ = NonEmpty("MarkTypeJ");
                _pendingRiskType = NonEmpty("RiskType");
                if (Get("Status") is string st && !string.IsNullOrEmpty(st)) Status = st + " (restaurado del proyecto)";

                // Modelos y herramientas del taller
                ApplyModelSettings(Get);
                ApplyWorkshopSettings(Get);
                ApplyLayoutSettings(Get);

                _pendingPointUri = Get("PointLayer");
                _pendingWindowUri = Get("WindowLayer");
                _pendingWindowMethod = Enum.TryParse(Get("WindowMethod"), out BoundingMethod m) ? m : null;
                string pop = Get("PopulationField");
                _pendingPopulation = string.IsNullOrEmpty(pop) ? null : pop;
                RefreshLayers();
            }
            finally
            {
                _applyingSettings = false;
            }
        }

        /// <summary>Parámetros de la corrida, en una línea legible, para el historial.</summary>
        private string DescribeParameters(string analysis)
        {
            var parts = new List<string>
            {
                "ventana: " + (WindowLayer?.Name ?? "?"),
                "solo selección: " + (SelectedOnly ? "sí" : "no"),
                "unidades: " + ReportUnitChoice.Name,
            };
            switch (analysis)
            {
                case HistoryNearestNeighbour:
                    parts.Add("alternativa: " + SelectedAlternative?.Name);
                    parts.Add("líneas en el mapa: " + (DrawNearestNeighbourLines ? "sí" : "no"));
                    parts.Add("curva ANN(k): " + (AnnCurveEnabled ? $"k hasta {AnnMaxK}" + (AnnSaveTable ? ", tabla PP_ANN_k" : "") : "no"));
                    parts.Add(McEnabled
                        ? $"test Monte Carlo: {McStatistic.Name}" + (McNeedsOrder ? $", k = {McOrder}" : "") + $", H0 {McNull.Name}"
                          + (McNeedsRaster ? $" ({McRaster?.Name})" : "") + $", {McSimulations} simulaciones, semilla {(_mcRunSeed?.ToString(CultureInfo.InvariantCulture) ?? McSeed)}"
                        : "test Monte Carlo: no");
                    break;
                case HistoryTessellation:
                    parts.Add("teselas: " + QuadratShapeChoice?.Name);
                    if (IsRasterTess)
                        parts.Add($"ráster: {TessRaster?.Name}, transformación {TessTransform.Name}, " + (IsManualBreaks ? $"cortes {TessBreaks}" : $"{TessClasses} clases por cuantiles"));
                    else parts.Add($"capa: {TessPolygonLayer?.Name}, campo {TessField}");
                    parts.Add("alternativa: " + SelectedAlternative?.Name);
                    break;
                case HistoryRho:
                    parts.Add($"covariable: {RhoCovariate?.Label}" + (RhoCovariate?.IsRaster == true ? $", transformación {RhoTransform.Name}" : ""));
                    parts.Add($"método: {RhoMethod.Name}, ajuste del ancho {RhoAdjust}, confianza {RhoConfidence}");
                    parts.Add("ráster PP_Rho: " + (RhoRaster ? "sí" : "no"));
                    break;
                case HistoryQuadrats:
                case HistoryGrid:
                    parts.Add("forma: " + QuadratShapeChoice?.Name);
                    parts.Add($"columnas: {QuadratColumns}, filas: {QuadratRows}");
                    parts.Add("criterio de grilla: " + QuadratRule?.Name);
                    parts.Add("alternativa: " + SelectedAlternative?.Name);
                    break;
                case HistoryInteraction:
                    parts.Add(DescribeInteraction());
                    break;
                case HistoryMarkCross:
                case HistoryMarkRisk:
                    parts.Add(DescribeMarks(analysis));
                    break;
                case HistoryModelFit:
                case HistoryModelCompare:
                case HistoryModelSimulate:
                case HistoryParametric:
                    parts.Add(DescribeModels(analysis));
                    break;
                case HistoryKernel:
                    parts.Add("kernel: " + Kernel?.Name);
                    parts.Add("ancho de banda: " + BandwidthMethodChoice?.Name + (string.IsNullOrEmpty(Sigma) ? "" : $" (σ = {Sigma})"));
                    parts.Add("corrección de borde: " + EdgeCorrectionChoice?.Name);
                    parts.Add("celda: " + (string.IsNullOrWhiteSpace(CellSize) ? "automática" : CellSize));
                    parts.Add("población: " + (SelectedPopulationField ?? "ninguna"));
                    break;
            }
            return string.Join("; ", parts);
        }

        private const string HistoryValidate = "Validar datos";
        private const string HistoryNearestNeighbour = "Vecino más cercano";
        private const string HistoryQuadrats = "Cuadrantes";
        private const string HistoryGrid = "Grilla óptima";
        private const string HistoryKernel = "Densidad kernel";

        /// <summary>Agrega la corrida a PP_Historial; un fallo del historial no interrumpe el análisis.</summary>
        private async Task RecordRunAsync(string analysis, LoadedPattern data, string output = null)
        {
            try
            {
                await HistoryWriter.AppendAsync(analysis, data, DescribeParameters(analysis), Results, output);
                Project.Current?.SetDirty(true);
            }
            catch (Exception ex)
            {
                ActionLog.Error("Historial", ex);
                Status += " (no se pudo guardar en el historial: " + ex.Message + ")";
            }
        }
    }
}
