using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Qué simula la pestaña Simulación.</summary>
    internal enum SimulationKind
    {
        Parametric,
        Fitted,
    }

    /// <summary>
    /// Estado abierto/cerrado de los grupos de parámetros (Expander), por clave. Se enlaza con
    /// <c>IsExpanded="{Binding Expanders[clave]}"</c> y se guarda con los ajustes del proyecto.
    /// </summary>
    internal sealed class ExpanderStates : INotifyPropertyChanged
    {
        /// <summary>Grupos y su estado por defecto: los principales abiertos, los avanzados cerrados.</summary>
        public static readonly IReadOnlyDictionary<string, bool> Defaults = new Dictionary<string, bool>
        {
            ["data"] = true,
            ["nn_ann"] = true,
            ["nn_mc"] = true,
            ["ker_adv"] = false,
            ["int_r"] = false,
            ["int_env"] = true,
            ["mark_env"] = true,
            ["mod_cov"] = true,
            ["mod_quad"] = false,
            ["mod_diag"] = true,
            ["cov_opts"] = false,
            ["sim_params"] = true,
            ["sim_area"] = true,
            ["sim_runs"] = true,
        };

        private readonly Dictionary<string, bool> _state = new(Defaults);

        public event PropertyChangedEventHandler PropertyChanged;
        public event Action Changed;

        public bool this[string key]
        {
            get => _state.TryGetValue(key, out bool v) ? v : true;
            set
            {
                if (_state.TryGetValue(key, out bool old) && old == value) return;
                _state[key] = value;
                Raise();
            }
        }

        public void SetAll(bool expanded)
        {
            foreach (var k in _state.Keys.ToList()) _state[k] = expanded;
            Raise();
        }

        public void Reset()
        {
            foreach (var kv in Defaults) _state[kv.Key] = kv.Value;
            Raise();
        }

        public string Serialize() => string.Join(";", _state.Select(kv => kv.Key + "=" + (kv.Value ? "1" : "0")));

        public void Deserialize(string text)
        {
            foreach (var kv in Defaults) _state[kv.Key] = kv.Value;
            foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Split('=');
                if (p.Length == 2 && Defaults.ContainsKey(p[0])) _state[p[0]] = p[1] == "1";
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }

        private void Raise()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Una pestaña del analizador: su clave (nombre de <see cref="AnalyzerTab"/>), su título, una ayuda de una línea y
    /// lo que necesita para abrirse.
    /// </summary>
    internal sealed record TabDefinition(AnalyzerTab Tab, string Title, string Hint, TabRequirement Requirement)
    {
        public string Key => Tab.ToString();
    }

    /// <summary>
    /// Diseño del panel (v0.6; tira de pasos desde el panel único): pestañas que se cierran, se vuelven a abrir y se ordenan; grupos colapsables; y la
    /// pestaña Simulación, separada de Modelos.
    /// </summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        /// <summary>Pestañas en su orden por defecto (el de <see cref="AnalyzerTab"/>).</summary>
        internal static readonly IReadOnlyList<TabDefinition> TabDefinitions = new[]
        {
            new TabDefinition(AnalyzerTab.NearestNeighbour, "Vecino más cercano",
                "Intensidad λ, distancias al vecino más cercano, Clark-Evans, ANN(k) y test Monte Carlo.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Quadrats, "Cuadrantes",
                "Conteos por cuadrante o por teselas de una covariable, χ² e índice de Morisita.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Kernel, "Densidad kernel",
                "Superficie de intensidad con corrección de borde, como ráster en el mapa.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Interaction, "Interacción",
                "Funciones K, L, g, G, F y J con envolventes Monte Carlo y tests DCLF y MAD.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Marks, "Marcas",
                "Funciones cruzadas, conexión de marcas, riesgo relativo y segregación.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Models, "Modelos",
                "Ajuste de modelos de Poisson, Gibbs y Cox, diagnóstico y comparación por AIC.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Covariate, "Covariable",
                "ρ(z): intensidad en función de un ráster o de la distancia a una capa.", TabRequirement.Points),
            new TabDefinition(AnalyzerTab.Simulation, "Simulación",
                "Patrones simulados con parámetros dados o del último modelo ajustado.", TabRequirement.None),
        };

        private List<string> _tabOrder = TabDefinitions.Select(t => t.Key).ToList();
        private readonly HashSet<string> _hiddenTabs = new();

        /// <summary>Claves de las pestañas en el orden en que se muestran.</summary>
        internal IReadOnlyList<string> TabOrder => _tabOrder;
        internal bool IsTabVisible(string key) => !_hiddenTabs.Contains(key);

        /// <summary>La vista vuelve a acomodar las pestañas (orden y visibilidad).</summary>
        internal event Action TabLayoutChanged;

        private ExpanderStates _expanders;
        public ExpanderStates Expanders
        {
            get
            {
                if (_expanders == null)
                {
                    _expanders = new ExpanderStates();
                    _expanders.Changed += MarkDirty;
                }
                return _expanders;
            }
        }

        internal void SetTabVisible(string key, bool visible)
        {
            if (key == DataDefinition.Key) return; // Datos no se cierra.
            if (visible) _hiddenTabs.Remove(key);
            else _hiddenTabs.Add(key);
            if (!visible && SelectedTab == TabIndex(key))
            {
                // Se cierra la pestaña activa: se pasa a la primera visible.
                var next = _tabOrder.FirstOrDefault(k => !_hiddenTabs.Contains(k));
                if (next != null) SelectedTab = TabIndex(next);
            }
            TabLayoutChanged?.Invoke();
            MarkDirty();
        }

        internal void MoveTab(string key, int delta)
        {
            // Se mueve entre las pestañas visibles (las ocultas conservan su lugar relativo).
            var visible = _tabOrder.Where(k => !_hiddenTabs.Contains(k)).ToList();
            int i = visible.IndexOf(key), j = i + delta;
            if (i < 0 || j < 0 || j >= visible.Count) return;
            MoveTabBefore(key, delta < 0 ? visible[j] : (j + 1 < visible.Count ? visible[j + 1] : null));
        }

        /// <summary>Pone <paramref name="key"/> justo antes de <paramref name="before"/> (al final si es null).</summary>
        internal void MoveTabBefore(string key, string before)
        {
            if (key == before || !_tabOrder.Contains(key)) return;
            _tabOrder.Remove(key);
            int idx = before == null ? _tabOrder.Count : _tabOrder.IndexOf(before);
            if (idx < 0) idx = _tabOrder.Count;
            _tabOrder.Insert(idx, key);
            TabLayoutChanged?.Invoke();
            MarkDirty();
        }

        internal void ResetLayout()
        {
            _tabOrder = TabDefinitions.Select(t => t.Key).ToList();
            _hiddenTabs.Clear();
            Expanders.Reset();
            TabLayoutChanged?.Invoke();
            MarkDirty();
        }

        internal static int TabIndex(string key) => Enum.TryParse(key, out AnalyzerTab t) ? (int)t : 0;

        private string SerializeTabOrder() => string.Join(",", _tabOrder);
        private string SerializeHiddenTabs() => string.Join(",", _hiddenTabs);

        private void ApplyLayoutSettings(Func<string, string> get)
        {
            var known = TabDefinitions.Select(t => t.Key).ToList();
            var saved = (get("TabOrder") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(known.Contains).Distinct().ToList();
            // Las pestañas nuevas (que no estaban en el orden guardado) se agregan en su lugar por defecto.
            foreach (var k in known.Where(k => !saved.Contains(k))) saved.Insert(Math.Min(known.IndexOf(k), saved.Count), k);
            _tabOrder = saved;
            _hiddenTabs.Clear();
            foreach (var k in (get("HiddenTabs") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (known.Contains(k)) _hiddenTabs.Add(k);
            Expanders.Deserialize(get("Expanders"));
            // Los proyectos anteriores simulaban desde la lista Análisis de Modelos.
            string oldAnalysis = get("ModelAnalysis");
            if (oldAnalysis == nameof(ModelAnalysis.SimulateParametric)) SimulationKindChoice = SimulationKinds[0];
            else if (oldAnalysis == nameof(ModelAnalysis.Simulate)) SimulationKindChoice = SimulationKinds[1];
            if (Enum.TryParse(get("SimulationKind"), out SimulationKind sk)) SimulationKindChoice = SimulationKinds.First(c => c.Value == sk);
            TabLayoutChanged?.Invoke();
        }

        private void CollectLayoutSettings(Dictionary<string, string> d)
        {
            d["TabOrder"] = SerializeTabOrder();
            d["HiddenTabs"] = SerializeHiddenTabs();
            d["Expanders"] = Expanders.Serialize();
            d["SimulationKind"] = SimulationKindChoice.Value.ToString();
        }

        internal static string[] LayoutSettingKeys => new[] { "TabOrder", "HiddenTabs", "Expanders", "SimulationKind" };

        #region Pestaña Simulación

        public IReadOnlyList<Choice<SimulationKind>> SimulationKinds { get; } = new[]
        {
            new Choice<SimulationKind>(SimulationKind.Parametric, "Un modelo con parámetros dados (CSR, Gibbs, Cox, λ ∝ ráster)"),
            new Choice<SimulationKind>(SimulationKind.Fitted, "El último modelo ajustado (pestaña Modelos)"),
        };

        private Choice<SimulationKind> _simulationKind;
        public Choice<SimulationKind> SimulationKindChoice
        {
            get => _simulationKind ??= SimulationKinds[0];
            set
            {
                SetProperty(ref _simulationKind, value ?? SimulationKinds[0]);
                NotifyPropertyChanged(nameof(IsSimParametric));
                NotifyPropertyChanged(nameof(IsSimFitted));
                MarkDirty();
            }
        }

        public bool IsSimParametric => SimulationKindChoice.Value == SimulationKind.Parametric;
        public bool IsSimFitted => SimulationKindChoice.Value == SimulationKind.Fitted;

        public ICommand SimulateCommand => _simulateCommand ??= new RelayCommand(
            async () => await RunModelsAsync(IsSimParametric ? ModelAnalysis.SimulateParametric : ModelAnalysis.Simulate),
            () => !IsRunning);
        private ICommand _simulateCommand;

        #endregion
    }

    internal class SimulationButton : ShowAnalyzerButtonBase
    {
        protected override AnalyzerTab Tab => AnalyzerTab.Simulation;
    }
}
