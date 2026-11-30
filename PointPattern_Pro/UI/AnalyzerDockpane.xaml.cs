using System.Windows.Controls;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>Vista del dockpane «Analizador de patrones».</summary>
    public partial class AnalyzerDockpaneView : UserControl
    {
        public AnalyzerDockpaneView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// El cuadro de resultados tiene su propio ScrollViewer (para la barra horizontal) y se quedaría
        /// con la rueda del ratón; la pasamos al panel para que el desplazamiento vertical funcione sobre él.
        /// </summary>
        private void Results_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            PaneScroll.ScrollToVerticalOffset(PaneScroll.VerticalOffset - e.Delta / 3.0);
        }
    }
}
