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
        internal static readonly string[] SettingKeys =
        {
            "PointLayer", "WindowLayer", "WindowMethod", "SelectedOnly", "ShowWindowOnMap", "SelectedTab",
            "Alternative", "DrawNearestNeighbourLines",
            "QuadratShape", "QuadratRule", "QuadratColumns", "QuadratRows",
            "PopulationField", "Kernel", "BandwidthMethod", "Sigma", "EdgeCorrection", "CellSize",
            "InteractionFunction", "InteractionCorrection", "InteractionRMax", "Stoyan", "ShowLMinusR",
            "UseEnvelope", "EnvelopeSimulations", "EnvelopeType", "EnvelopeFixedCount", "EnvelopeSeed",
            "UseGlobalTests", "InteractionAlternative", "SaveFunctionTable", "Plot",
            "Status", "Results",
        };

        /// <summary>Propiedades cuyo cambio marca el proyecto como modificado.</summary>
        private static readonly HashSet<string> PersistedProperties = new()
        {
            nameof(PointLayer), nameof(WindowLayer), nameof(SelectedOnly), nameof(ShowWindowOnMap), nameof(SelectedTab),
            nameof(SelectedAlternative), nameof(DrawNearestNeighbourLines),
            nameof(QuadratShapeChoice), nameof(QuadratRule), nameof(QuadratColumns), nameof(QuadratRows),
            nameof(PopulationField), nameof(Kernel), nameof(BandwidthMethodChoice), nameof(Sigma),
            nameof(EdgeCorrectionChoice), nameof(CellSize), nameof(Results),
            nameof(InteractionFunction), nameof(InteractionCorrection), nameof(InteractionRMax), nameof(Stoyan), nameof(ShowLMinusR),
            nameof(UseEnvelope), nameof(EnvelopeSimulations), nameof(EnvelopeTypeChoice), nameof(EnvelopeFixedCount), nameof(EnvelopeSeed),
            nameof(UseGlobalTests), nameof(InteractionAlternative), nameof(SaveFunctionTable), nameof(Plot),
        };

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
            return new Dictionary<string, string>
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
                ["Plot"] = SerializePlot(),
                ["Status"] = Status,
                ["Results"] = Results,
            };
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
                RestorePlot(Get("Plot"));
                if (Get("Status") is string st && !string.IsNullOrEmpty(st)) Status = st + " (restaurado del proyecto)";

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
            };
            switch (analysis)
            {
                case HistoryNearestNeighbour:
                    parts.Add("alternativa: " + SelectedAlternative?.Name);
                    parts.Add("líneas en el mapa: " + (DrawNearestNeighbourLines ? "sí" : "no"));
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
