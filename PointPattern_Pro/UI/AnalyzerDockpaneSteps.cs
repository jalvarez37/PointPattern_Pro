using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Qué necesita una pestaña para poder abrirse.</summary>
    internal enum TabRequirement
    {
        /// <summary>Siempre disponible (Datos, Simulación con parámetros dados).</summary>
        None,
        /// <summary>Necesita una capa de puntos elegida en Datos.</summary>
        Points,
    }

    /// <summary>
    /// Una pestaña de la tira del panel único: número, título, ayuda y si está habilitada. Las vistas de cada paso se
    /// crean una sola vez en la vista y se muestran u ocultan; este objeto solo describe la pestaña.
    /// </summary>
    internal sealed class StepTab : PropertyChangedBase
    {
        public StepTab(TabDefinition definition) => Definition = definition;

        public TabDefinition Definition { get; }
        public AnalyzerTab Tab => Definition.Tab;
        public string Key => Definition.Key;
        public string Title => Definition.Title;

        /// <summary>Datos no se cierra ni se mueve: es siempre el paso 1.</summary>
        public bool CanClose => Tab != AnalyzerTab.Data;

        private int _number;
        public int Number
        {
            get => _number;
            set
            {
                SetProperty(ref _number, value);
                NotifyPropertyChanged(nameof(Header));
            }
        }

        public string Header => $"{Number} · {Title}";

        private bool _isEnabled = true;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                SetProperty(ref _isEnabled, value);
                NotifyPropertyChanged(nameof(ToolTip));
            }
        }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        public string ToolTip => IsEnabled
            ? Definition.Hint + (CanClose ? "\nArrastre para reordenar; clic derecho para moverla o cerrarla." : "")
            : "Elija primero una capa de puntos en «1 · Datos».";
    }

    /// <summary>
    /// Panel único con una pestaña por paso: tira de pestañas numeradas (que se reparten en filas sin reordenarse),
    /// habilitación según los datos elegidos y botón «Siguiente».
    /// </summary>
    internal partial class AnalyzerDockpaneViewModel
    {
        /// <summary>Paso fijo de los datos de entrada; siempre es el primero.</summary>
        internal static readonly TabDefinition DataDefinition =
            new(AnalyzerTab.Data, "Datos", "Capa de puntos, ventana de estudio y unidades del informe.", TabRequirement.None);

        /// <summary>Pestañas visibles, en el orden en que se muestran (Datos primero).</summary>
        public ObservableCollection<StepTab> StepTabs { get; } = new();

        private StepTab _shownStep;

        /// <summary>
        /// Pestaña que se muestra. Es <see cref="SelectedTab"/> si está visible y habilitada; si no, Datos. Así, una
        /// pestaña pedida desde la cinta (o guardada en el proyecto) sin capa de puntos se abre sola al elegirla.
        /// </summary>
        public StepTab SelectedStep
        {
            get => _shownStep;
            set
            {
                if (value == null || ReferenceEquals(value, _shownStep)) return;
                if (!value.IsEnabled)
                {
                    // Se rechaza: la tira vuelve a la pestaña anterior (después de que el ListBox termine su cambio).
                    Status = $"«{value.Title}» necesita una capa de puntos: elíjala en «1 · Datos».";
                    RunOnUi(() => NotifyPropertyChanged(nameof(SelectedStep)), deferred: true);
                    return;
                }
                SelectedTab = (int)value.Tab;
            }
        }

        public bool HasNext => NextStep != null;
        public string NextText => NextStep is StepTab s ? $"Siguiente: {s.Header} ›" : "";
        public ICommand NextCommand => _nextCommand ??= new RelayCommand(() =>
        {
            if (NextStep is StepTab s) SelectedTab = (int)s.Tab;
        }, () => HasNext);
        private ICommand _nextCommand;

        private StepTab NextStep
        {
            get
            {
                int i = _shownStep == null ? -1 : StepTabs.IndexOf(_shownStep);
                return i < 0 ? null : StepTabs.Skip(i + 1).FirstOrDefault(s => s.IsEnabled);
            }
        }

        /// <summary>Vuelve a armar la tira: Datos y las pestañas visibles en su orden, numeradas.</summary>
        private void RebuildSteps()
        {
            var wanted = new[] { DataDefinition }
                .Concat(_tabOrder.Where(IsTabVisible).Select(k => TabDefinitions.FirstOrDefault(d => d.Key == k)).Where(d => d != null))
                .ToList();
            // Se conservan los objetos existentes para no perder la selección de la tira.
            var existing = StepTabs.ToDictionary(s => s.Key);
            StepTabs.Clear();
            foreach (var def in wanted)
                StepTabs.Add(existing.TryGetValue(def.Key, out var s) ? s : new StepTab(def));
            for (int i = 0; i < StepTabs.Count; i++) StepTabs[i].Number = i + 1;
            RefreshSteps();
        }

        /// <summary>Recalcula qué pestañas están habilitadas y cuál se muestra.</summary>
        private void RefreshSteps()
        {
            if (StepTabs.Count == 0) return;
            bool hasPoints = PointLayer?.Layer != null;
            foreach (var s in StepTabs)
                s.IsEnabled = s.Definition.Requirement == TabRequirement.None || hasPoints;

            var target = StepTabs.FirstOrDefault(s => (int)s.Tab == SelectedTab && s.IsEnabled) ?? StepTabs[0];
            foreach (var s in StepTabs) s.IsSelected = ReferenceEquals(s, target);
            if (!ReferenceEquals(target, _shownStep))
            {
                _shownStep = target;
                NotifyPropertyChanged(nameof(SelectedStep));
            }
            NotifyPropertyChanged(nameof(HasNext));
            NotifyPropertyChanged(nameof(NextText));
        }

        /// <summary>Ejecuta en el hilo de la interfaz (los eventos del mapa pueden llegar desde QueuedTask).</summary>
        private static void RunOnUi(Action action, bool deferred = false)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || (!deferred && dispatcher.CheckAccess())) action();
            else dispatcher.BeginInvoke(action);
        }

        private bool _stepsHooked;

        /// <summary>Se llama desde el constructor: la tira sigue al diseño, a la capa de puntos y a la pestaña elegida.</summary>
        private void HookSteps()
        {
            if (_stepsHooked) return;
            _stepsHooked = true;
            TabLayoutChanged += () => RunOnUi(RebuildSteps);
            PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(SelectedTab) or nameof(PointLayer)) RunOnUi(RefreshSteps);
            };
            RebuildSteps();
        }
    }
}
