using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PointPattern_Pro.UI
{
    /// <summary>
    /// Vista del dockpane «Analizador de patrones». Además del desplazamiento de los resultados, acomoda las pestañas
    /// según el diseño del ViewModel: orden, pestañas cerradas (con la × de su encabezado o el menú «Pestañas ▾»),
    /// arrastre del encabezado para reordenar y menú contextual (mover a la izquierda o a la derecha, cerrar).
    /// </summary>
    public partial class AnalyzerDockpaneView : UserControl
    {
        private AnalyzerDockpaneViewModel _vm;
        private bool _syncing;
        private Point _dragStart;
        private TabItem _dragTab;

        public AnalyzerDockpaneView()
        {
            InitializeComponent();
            Resources["Group"] = GroupStyle();
            foreach (var tab in Tabs.Items.OfType<TabItem>().ToList()) DecorateHeader(tab);
            DataContextChanged += (_, _) => Attach(DataContext as AnalyzerDockpaneViewModel);
            Tabs.SelectionChanged += Tabs_SelectionChanged;
            Loaded += (_, _) => Attach(DataContext as AnalyzerDockpaneViewModel);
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
            if (_vm != null)
            {
                _vm.TabLayoutChanged -= ApplyLayout;
                _vm.PropertyChanged -= Vm_PropertyChanged;
            }
            _vm = vm;
            if (_vm == null) return;
            _vm.TabLayoutChanged += ApplyLayout;
            _vm.PropertyChanged += Vm_PropertyChanged;
            ApplyLayout();
        }

        private static string Key(TabItem t) => t.Tag as string;

        private void Vm_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AnalyzerDockpaneViewModel.SelectedTab)) OnUi(SelectFromViewModel);
        }

        private void OnUi(Action a)
        {
            if (Dispatcher.CheckAccess()) a();
            else Dispatcher.BeginInvoke(a);
        }

        /// <summary>Reordena y muestra u oculta las pestañas según el ViewModel.</summary>
        private void ApplyLayout() => OnUi(() =>
        {
            if (_vm == null) return;
            _syncing = true;
            try
            {
                var tabs = Tabs.Items.OfType<TabItem>().ToList();
                var ordered = _vm.TabOrder.Select(k => tabs.FirstOrDefault(t => Key(t) == k)).Where(t => t != null)
                                 .Concat(tabs.Where(t => !_vm.TabOrder.Contains(Key(t)))).ToList();
                for (int i = 0; i < ordered.Count; i++)
                {
                    int current = Tabs.Items.IndexOf(ordered[i]);
                    if (current != i)
                    {
                        Tabs.Items.RemoveAt(current);
                        Tabs.Items.Insert(i, ordered[i]);
                    }
                    ordered[i].Visibility = _vm.IsTabVisible(Key(ordered[i])) ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            finally
            {
                _syncing = false;
            }
            SelectFromViewModel();
        });

        private void SelectFromViewModel()
        {
            if (_vm == null) return;
            string key = ((AnalyzerTab)_vm.SelectedTab).ToString();
            var tab = Tabs.Items.OfType<TabItem>().FirstOrDefault(t => Key(t) == key && t.Visibility == Visibility.Visible)
                      ?? Tabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Visibility == Visibility.Visible);
            if (tab == null || ReferenceEquals(Tabs.SelectedItem, tab)) return;
            _syncing = true;
            try { Tabs.SelectedItem = tab; }
            finally { _syncing = false; }
            if (Key(tab) != key) _vm.SelectedTab = AnalyzerDockpaneViewModel.TabIndex(Key(tab));
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing || _vm == null || !ReferenceEquals(e.OriginalSource, Tabs)) return;
            if (Tabs.SelectedItem is TabItem t && Key(t) != null) _vm.SelectedTab = AnalyzerDockpaneViewModel.TabIndex(Key(t));
        }

        #region Encabezados: ×, menú contextual y arrastre

        private void DecorateHeader(TabItem tab)
        {
            string title = tab.Header as string ?? Key(tab);
            var close = new Button
            {
                Content = "×",
                Padding = new Thickness(3, -2, 3, 0),
                Margin = new Thickness(6, 0, 0, 0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12,
                Focusable = false,
                Cursor = Cursors.Hand,
                ToolTip = "Cerrar la pestaña (se vuelve a abrir desde «Pestañas ▾» o con su botón de la cinta)",
            };
            close.Click += (_, e) =>
            {
                e.Handled = true;
                _vm?.SetTabVisible(Key(tab), false);
            };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            header.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(close);
            tab.Header = header;
            tab.ToolTip = "Arrastre el encabezado para reordenar; clic derecho para moverla o cerrarla.";

            var menu = new ContextMenu();
            menu.Items.Add(MenuItem("Mover a la izquierda", () => _vm?.MoveTab(Key(tab), -1)));
            menu.Items.Add(MenuItem("Mover a la derecha", () => _vm?.MoveTab(Key(tab), +1)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Cerrar la pestaña", () => _vm?.SetTabVisible(Key(tab), false)));
            header.ContextMenu = menu;

            header.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _dragStart = e.GetPosition(this);
                _dragTab = tab;
            };
            header.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragTab != tab) return;
                var d = e.GetPosition(this) - _dragStart;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                _dragTab = null;
                DragDrop.DoDragDrop(header, new DataObject("PPTab", Key(tab)), DragDropEffects.Move);
            };
            tab.AllowDrop = true;
            tab.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent("PPTab") ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            tab.Drop += (_, e) =>
            {
                if (_vm == null || e.Data.GetData("PPTab") is not string source || source == Key(tab)) return;
                // Se suelta sobre la mitad izquierda: va antes; sobre la derecha: va después.
                bool before = e.GetPosition(tab).X < tab.ActualWidth / 2;
                var order = _vm.TabOrder.ToList();
                int idx = order.IndexOf(Key(tab));
                string target = before ? Key(tab) : (idx + 1 < order.Count ? order[idx + 1] : null);
                if (target == source) return;
                _vm.MoveTabBefore(source, target);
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
