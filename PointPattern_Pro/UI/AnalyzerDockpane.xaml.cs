using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PointPattern_Pro.UI
{
    /// <summary>
    /// Vista del dockpane «Analizador de patrones» (panel único). Arriba, la tira de pestañas numeradas (ListBox con
    /// WrapPanel); abajo, un hijo del Grid <c>Host</c> por paso, creado una sola vez y mostrado u ocultado. La tira
    /// permite cerrar pestañas (×), reordenarlas arrastrándolas y moverlas o cerrarlas con su menú contextual.
    /// </summary>
    public partial class AnalyzerDockpaneView : UserControl
    {
        private AnalyzerDockpaneViewModel _vm;
        private Point _dragStart;
        private StepTab _dragTab;

        public AnalyzerDockpaneView()
        {
            InitializeComponent();
            Resources["Group"] = GroupStyle();
            DataContextChanged += (_, _) => Attach(DataContext as AnalyzerDockpaneViewModel);
            Loaded += (_, _) => Attach(DataContext as AnalyzerDockpaneViewModel);
            HookStripGestures();
        }

        /// <summary>
        /// Estilo de los grupos colapsables: el Expander del tema de ArcGIS Pro (si existe) con el encabezado en negrita.
        /// Se arma en código para no fallar si el tema no define un estilo implícito para Expander.
        /// </summary>
        private Style GroupStyle()
        {
            var style = new Style(typeof(Expander), TryFindResource(typeof(Expander)) as Style);
            style.Setters.Add(new Setter(MarginProperty, new Thickness(0, 8, 0, 0)));
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            style.Setters.Add(new Setter(HeaderedContentControl.HeaderTemplateProperty, new DataTemplate { VisualTree = text }));
            return style;
        }

        private void Attach(AnalyzerDockpaneViewModel vm)
        {
            if (ReferenceEquals(vm, _vm)) return;
            if (_vm != null) _vm.PropertyChanged -= Vm_PropertyChanged;
            _vm = vm;
            if (_vm == null) return;
            _vm.PropertyChanged += Vm_PropertyChanged;
            // El constructor del ViewModel ya eligió la pestaña: se muestra al recibir el DataContext.
            ShowSelected();
        }

        private void Vm_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AnalyzerDockpaneViewModel.SelectedStep)) OnUi(ShowSelected);
        }

        private void OnUi(Action a)
        {
            if (Dispatcher.CheckAccess()) a();
            else Dispatcher.BeginInvoke(a);
        }

        /// <summary>Hace visible solo el contenido del paso activo; los demás quedan ocultos, no se destruyen.</summary>
        private void ShowSelected()
        {
            string key = _vm?.SelectedStep?.Key ?? nameof(AnalyzerTab.Data);
            bool changed = false;
            foreach (var child in Host.Children.OfType<FrameworkElement>())
            {
                var v = (child.Tag as string) == key ? Visibility.Visible : Visibility.Collapsed;
                if (child.Visibility != v)
                {
                    child.Visibility = v;
                    changed = true;
                }
            }
            if (changed) PaneScroll.ScrollToTop();
        }

        #region Tira de pestañas: ×, menú contextual y arrastre

        private void CloseTab_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is StepTab tab) _vm?.SetTabVisible(tab.Key, false);
        }

        /// <summary>La pestaña de la tira bajo el elemento indicado (o null).</summary>
        private StepTab TabAt(DependencyObject element) =>
            (ItemsControl.ContainerFromElement(StepStrip, element) as ListBoxItem)?.DataContext as StepTab;

        private void HookStripGestures()
        {
            StepStrip.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _dragStart = e.GetPosition(this);
                _dragTab = TabAt(e.OriginalSource as DependencyObject);
            };
            StepStrip.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragTab == null || !_dragTab.CanClose) return;
                var d = e.GetPosition(this) - _dragStart;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                var source = _dragTab;
                _dragTab = null;
                DragDrop.DoDragDrop(StepStrip, new DataObject("PPTab", source.Key), DragDropEffects.Move);
            };
            StepStrip.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent("PPTab") ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            StepStrip.Drop += (_, e) =>
            {
                if (_vm == null || e.Data.GetData("PPTab") is not string source) return;
                var container = ItemsControl.ContainerFromElement(StepStrip, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (container?.DataContext is not StepTab target || target.Key == source) return;
                e.Handled = true;
                var order = _vm.TabOrder.ToList();
                if (!target.CanClose)
                {
                    // Sobre «Datos» (fijo): la pestaña pasa a ser la primera después de Datos.
                    _vm.MoveTabBefore(source, order.FirstOrDefault(k => _vm.IsTabVisible(k)));
                    return;
                }
                // Se suelta sobre la mitad izquierda: va antes; sobre la derecha: va después.
                bool before = e.GetPosition(container).X < container.ActualWidth / 2;
                int idx = order.IndexOf(target.Key);
                string next = before ? target.Key : (idx + 1 < order.Count ? order[idx + 1] : null);
                if (next == source) return;
                _vm.MoveTabBefore(source, next);
            };
            // Menú contextual armado al soltar el botón derecho (la tira no tiene ContextMenu propio).
            StepStrip.PreviewMouseRightButtonUp += (_, e) =>
            {
                var tab = TabAt(e.OriginalSource as DependencyObject);
                if (_vm == null || tab == null || !tab.CanClose) return;
                var menu = new ContextMenu();
                menu.Items.Add(MenuItem("Mover a la izquierda", () => _vm?.MoveTab(tab.Key, -1)));
                menu.Items.Add(MenuItem("Mover a la derecha", () => _vm?.MoveTab(tab.Key, +1)));
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuItem("Cerrar la pestaña", () => _vm?.SetTabVisible(tab.Key, false)));
                menu.PlacementTarget = StepStrip;
                menu.IsOpen = true;
                e.Handled = true;
            };
        }

        private static MenuItem MenuItem(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            return item;
        }

        #endregion

        /// <summary>Menú «Pestañas ▾»: casillas para mostrar u ocultar cada pestaña y acciones de diseño.</summary>
        private void TabsMenu_Click(object sender, RoutedEventArgs e)
        {
            if (_vm == null || sender is not Button button) return;
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var key in _vm.TabOrder)
            {
                var def = AnalyzerDockpaneViewModel.TabDefinitions.FirstOrDefault(t => t.Key == key);
                if (def == null) continue;
                var item = new MenuItem { Header = def.Title, IsCheckable = true, IsChecked = _vm.IsTabVisible(key), StaysOpenOnClick = true };
                item.Click += (_, _) => _vm.SetTabVisible(key, item.IsChecked);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Expandir todos los grupos", () => _vm.Expanders.SetAll(true)));
            menu.Items.Add(MenuItem("Colapsar todos los grupos", () => _vm.Expanders.SetAll(false)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Restablecer diseño", _vm.ResetLayout));
            menu.IsOpen = true;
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
