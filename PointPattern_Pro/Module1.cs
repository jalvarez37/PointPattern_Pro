using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using PointPattern_Pro.UI;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PointPattern_Pro
{
    internal class Module1 : Module
    {
        private static Module1 _this = null;

        /// <summary>Instancia única del módulo.</summary>
        public static Module1 Current => _this ??= (Module1)FrameworkApplication.FindModule("PointPattern_Pro_Module");

        /// <summary>
        /// Estado del analizador guardado en el proyecto (.aprx): capas, ventana, parámetros de cada pestaña y
        /// último informe. Se lee al abrir el proyecto y se escribe al guardarlo.
        /// </summary>
        internal Dictionary<string, string> PanelSettings { get; private set; } = new();

        protected override Task OnReadSettingsAsync(ModuleSettingsReader settings)
        {
            var values = new Dictionary<string, string>();
            if (settings != null)
                foreach (string key in AnalyzerDockpaneViewModel.SettingKeys)
                    if (settings.Get(key) is string v) values[key] = v;
            PanelSettings = values;
            Data.ActionLog.Info("Proyecto abierto", values.Count > 0 ? $"se restauraron {values.Count} ajustes del analizador" : "sin ajustes guardados del analizador");
            // Si el panel ya está abierto (cambio de proyecto), se restaura de inmediato.
            var pane = AnalyzerDockpaneViewModel.Current;
            if (pane != null)
            {
                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.CheckAccess()) pane.ApplySettings(values);
                else dispatcher.BeginInvoke(new System.Action(() => pane.ApplySettings(values)));
            }
            return Task.CompletedTask;
        }

        protected override Task OnWriteSettingsAsync(ModuleSettingsWriter settings)
        {
            var pane = AnalyzerDockpaneViewModel.Current;
            if (pane != null) PanelSettings = pane.CollectSettings();
            foreach (var kv in PanelSettings)
                if (kv.Value != null) settings.Add(kv.Key, kv.Value);
            Data.ActionLog.Info("Proyecto guardado", "ajustes y último informe del analizador guardados en el proyecto");
            return Task.CompletedTask;
        }

        protected override bool CanUnload() => true;
    }
}
