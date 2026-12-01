using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PointPattern_Pro.UI
{
    /// <summary>Datos de un gráfico de función resumen; serializable para guardarlo en el proyecto.</summary>
    public sealed class PlotData
    {
        public string Title { get; set; } = "";
        public string XLabel { get; set; } = "r";
        public string YLabel { get; set; } = "";
        public double[] R { get; set; } = Array.Empty<double>();
        public double[] Observed { get; set; } = Array.Empty<double>();
        public double[] Theo { get; set; } = Array.Empty<double>();
        public double[] Lower { get; set; }
        public double[] Upper { get; set; }
        public string EnvelopeLabel { get; set; } = "Envolvente";
        public string ObservedLabel { get; set; } = "Observada";
        public string TheoLabel { get; set; } = "Teórica (CSR)";
        /// <summary>Segunda curva opcional, con su propia malla (p. ej. ρ̂(z) sobre el efecto del modelo).</summary>
        public double[] ExtraR { get; set; }
        public double[] Extra { get; set; }
        public double[] ExtraLower { get; set; }
        public double[] ExtraUpper { get; set; }
        public string ExtraLabel { get; set; } = "";
        /// <summary>Histograma opcional: bordes (n + 1) y conteos (n) de las barras.</summary>
        public double[] BarEdges { get; set; }
        public double[] BarCounts { get; set; }
        public string BarLabel { get; set; } = "";
        /// <summary>Línea vertical opcional (p. ej. el valor observado en un test Monte Carlo).</summary>
        public double? Marker { get; set; }
        public string MarkerLabel { get; set; } = "";
        /// <summary>Verdadero si es un histograma (sin curvas).</summary>
        public bool IsHistogram => BarEdges != null && BarCounts != null && BarEdges.Length == BarCounts.Length + 1 && BarCounts.Length > 0;
    }

    /// <summary>
    /// Gráfico de una función resumen: la observada, la teórica bajo CSR (discontinua) y la envolvente sombreada.
    /// Se dibuja directamente con WPF (sin bibliotecas externas) y toma el color de texto del tema de ArcGIS Pro.
    /// </summary>
    public sealed class FunctionPlot : FrameworkElement
    {
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
            nameof(Data), typeof(PlotData), typeof(FunctionPlot),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner(typeof(FunctionPlot),
                new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        public PlotData Data
        {
            get => (PlotData)GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        public Brush Foreground
        {
            get => (Brush)GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        private static readonly Brush ObservedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0, 114, 189)));
        private static readonly Brush TheoBrush = Freeze(new SolidColorBrush(Color.FromRgb(217, 83, 25)));
        private static readonly Brush EnvelopeBrush = Freeze(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)));
        private static readonly Brush ExtraBrush = Freeze(new SolidColorBrush(Color.FromRgb(46, 139, 87)));
        private static readonly Brush ExtraBandBrush = Freeze(new SolidColorBrush(Color.FromArgb(50, 46, 139, 87)));
        private static readonly Brush BarBrush = Freeze(new SolidColorBrush(Color.FromArgb(150, 0, 114, 189)));
        private static readonly Brush MarkerBrush = Freeze(new SolidColorBrush(Color.FromRgb(200, 0, 0)));

        private static Brush Freeze(Brush b)
        {
            b.Freeze();
            return b;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var data = Data;
            double w = ActualWidth, h = ActualHeight;
            if (w < 80 || h < 80) return;
            var fg = Foreground ?? Brushes.Black;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            FormattedText Text(string s, double size = 11, Brush brush = null) =>
                new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush ?? fg, dpi);

            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (data == null || (data.R.Length < 2 && !data.IsHistogram))
            {
                var t = Text("Calcule una función para ver el gráfico.");
                dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
                return;
            }

            // rango de los ejes
            bool hist = data.IsHistogram;
            var all = (hist ? data.BarCounts.Append(0.0) : data.Observed.Concat(data.Theo)
                .Concat(data.Lower ?? Array.Empty<double>()).Concat(data.Upper ?? Array.Empty<double>())
                .Concat(data.Extra ?? Array.Empty<double>()).Concat(data.ExtraLower ?? Array.Empty<double>())
                .Concat(data.ExtraUpper ?? Array.Empty<double>()))
                .Where(double.IsFinite).ToList();
            if (all.Count == 0) return;
            double xmin = hist ? data.BarEdges[0] : data.R[0], xmax = hist ? data.BarEdges[^1] : data.R[^1];
            if (data.Marker is double mk && double.IsFinite(mk))
            {
                double span0 = Math.Max(xmax - xmin, 1e-12);
                if (mk < xmin) xmin = mk - 0.03 * span0;
                if (mk > xmax) xmax = mk + 0.03 * span0;
            }
            if (!(xmax > xmin)) { xmin -= 0.5; xmax += 0.5; }
            double ymin = all.Min(), ymax = all.Max();
            if (ymax - ymin < 1e-12) { ymin -= 1; ymax += 1; }
            double pad = 0.05 * (ymax - ymin);
            ymin -= pad;
            ymax += pad;
            var yTicks = Ticks(ymin, ymax, 5);
            var xTicks = Ticks(xmin, xmax, 5);

            double left = 8 + yTicks.Max(v => Text(Fmt(v)).Width) + 18;
            double top = 24, right = 10, bottom = 38;
            var plot = new Rect(left, top, Math.Max(10, w - left - right), Math.Max(10, h - top - bottom));
            double X(double v) => plot.Left + (v - xmin) / (xmax - xmin) * plot.Width;
            double Y(double v) => plot.Bottom - (v - ymin) / (ymax - ymin) * plot.Height;

            var axisPen = new Pen(fg, 1);
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1);

            // título
            var title = Text(data.Title, 12);
            dc.DrawText(title, new Point(plot.Left, 4));

            // grilla y marcas
            foreach (double v in yTicks)
            {
                if (v < ymin || v > ymax) continue;
                double y = Y(v);
                dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                var t = Text(Fmt(v), 10);
                dc.DrawText(t, new Point(plot.Left - t.Width - 4, y - t.Height / 2));
            }
            foreach (double v in xTicks)
            {
                if (v < xmin || v > xmax) continue;
                double x = X(v);
                dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
                var t = Text(Fmt(v), 10);
                dc.DrawText(t, new Point(x - t.Width / 2, plot.Bottom + 3));
            }

            dc.PushClip(new RectangleGeometry(plot));

            // envolvente sombreada (por tramos finitos)
            if (data.Lower != null && data.Upper != null)
            {
                foreach (var (a, b) in FiniteRuns(data.R.Length, k => double.IsFinite(data.Lower[k]) && double.IsFinite(data.Upper[k])))
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(new Point(X(data.R[a]), Y(data.Upper[a])), true, true);
                        for (int k = a + 1; k <= b; k++) ctx.LineTo(new Point(X(data.R[k]), Y(data.Upper[k])), true, false);
                        for (int k = b; k >= a; k--) ctx.LineTo(new Point(X(data.R[k]), Y(data.Lower[k])), true, false);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(EnvelopeBrush, null, geo);
                }
            }

            if (hist)
            {
                for (int k = 0; k < data.BarCounts.Length; k++)
                {
                    double x0 = X(data.BarEdges[k]), x1 = X(data.BarEdges[k + 1]);
                    double y0 = Y(0), y1 = Y(data.BarCounts[k]);
                    if (y1 < y0) dc.DrawRectangle(BarBrush, new Pen(fg, 0.3), new Rect(x0, y1, Math.Max(0.5, x1 - x0), y0 - y1));
                }
            }
            if (data.ExtraR != null && data.Extra != null && data.ExtraR.Length == data.Extra.Length)
            {
                if (data.ExtraLower != null && data.ExtraUpper != null)
                    foreach (var (a, b) in FiniteRuns(data.ExtraR.Length, k => double.IsFinite(data.ExtraLower[k]) && double.IsFinite(data.ExtraUpper[k])))
                    {
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(X(data.ExtraR[a]), Y(data.ExtraUpper[a])), true, true);
                            for (int k = a + 1; k <= b; k++) ctx.LineTo(new Point(X(data.ExtraR[k]), Y(data.ExtraUpper[k])), true, false);
                            for (int k = b; k >= a; k--) ctx.LineTo(new Point(X(data.ExtraR[k]), Y(data.ExtraLower[k])), true, false);
                        }
                        geo.Freeze();
                        dc.DrawGeometry(ExtraBandBrush, null, geo);
                    }
                DrawSeries(dc, data.ExtraR, data.Extra, new Pen(ExtraBrush, 2), X, Y);
            }
            if (!hist)
            {
                DrawSeries(dc, data.R, data.Theo, new Pen(TheoBrush, 1.5) { DashStyle = DashStyles.Dash }, X, Y);
                DrawSeries(dc, data.R, data.Observed, new Pen(ObservedBrush, 2), X, Y);
            }
            if (data.Marker is double m && double.IsFinite(m))
                dc.DrawLine(new Pen(MarkerBrush, 2), new Point(X(m), plot.Top), new Point(X(m), plot.Bottom));
            dc.Pop();

            dc.DrawRectangle(null, axisPen, plot);

            // etiquetas de ejes
            var xl = Text(data.XLabel, 11);
            dc.DrawText(xl, new Point(plot.Left + (plot.Width - xl.Width) / 2, plot.Bottom + 18));
            var yl = Text(data.YLabel, 11);
            dc.PushTransform(new RotateTransform(-90, 2, plot.Top + plot.Height / 2));
            dc.DrawText(yl, new Point(2 - yl.Width / 2, plot.Top + plot.Height / 2));
            dc.Pop();

            // leyenda
            var items = new List<(string Label, Brush Brush, bool Dashed, bool Box)>();
            if (hist) items.Add((data.BarLabel, BarBrush, false, true));
            else
            {
                items.Add((data.ObservedLabel, ObservedBrush, false, false));
                if (data.Theo != null && data.Theo.Any(double.IsFinite)) items.Add((data.TheoLabel, TheoBrush, true, false));
                if (data.Lower != null) items.Add((data.EnvelopeLabel, EnvelopeBrush, false, true));
            }
            if (data.Extra != null && !string.IsNullOrEmpty(data.ExtraLabel)) items.Add((data.ExtraLabel, ExtraBrush, false, false));
            if (data.Marker is double mm && double.IsFinite(mm) && !string.IsNullOrEmpty(data.MarkerLabel)) items.Add((data.MarkerLabel, MarkerBrush, false, false));
            double lx = plot.Left + 8, ly = plot.Top + 6;
            foreach (var item in items)
            {
                if (item.Box) dc.DrawRectangle(item.Brush, null, new Rect(lx, ly + 3, 20, 9));
                else dc.DrawLine(new Pen(item.Brush, 2) { DashStyle = item.Dashed ? DashStyles.Dash : DashStyles.Solid },
                                 new Point(lx, ly + 7), new Point(lx + 20, ly + 7));
                dc.DrawText(Text(item.Label, 10), new Point(lx + 26, ly));
                ly += 15;
            }
        }

        private static void DrawSeries(DrawingContext dc, double[] r, double[] y, Pen pen, Func<double, double> X, Func<double, double> Y)
        {
            foreach (var (a, b) in FiniteRuns(r.Length, k => double.IsFinite(y[k])))
            {
                if (b == a) continue;
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new Point(X(r[a]), Y(y[a])), false, false);
                    for (int k = a + 1; k <= b; k++) ctx.LineTo(new Point(X(r[k]), Y(y[k])), true, false);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
        }

        private static IEnumerable<(int, int)> FiniteRuns(int n, Func<int, bool> ok)
        {
            int start = -1;
            for (int k = 0; k <= n; k++)
            {
                bool good = k < n && ok(k);
                if (good && start < 0) start = k;
                if (!good && start >= 0) { yield return (start, k - 1); start = -1; }
            }
        }

        private static string Fmt(double v) => v.ToString("G4", CultureInfo.CurrentCulture);

        /// <summary>Marcas "redondas" (1, 2, 5 × 10ᵏ) entre a y b.</summary>
        private static List<double> Ticks(double a, double b, int target)
        {
            double span = b - a;
            double raw = span / target;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double step = new[] { 1.0, 2.0, 5.0, 10.0 }.Select(m => m * mag).First(s => s >= raw);
            var list = new List<double>();
            for (double v = Math.Ceiling(a / step) * step; v <= b + 1e-9 * span; v += step)
                list.Add(Math.Abs(v) < 1e-12 * span ? 0 : v);
            return list;
        }

        /// <summary>Guarda el gráfico como PNG al doble de resolución, con fondo blanco y texto negro.</summary>
        public static void SavePng(PlotData data, string path, int width = 900, int height = 560)
        {
            var plot = new FunctionPlot { Data = data, Foreground = Brushes.Black, Width = width, Height = height };
            plot.Measure(new Size(width, height));
            plot.Arrange(new Rect(0, 0, width, height));
            var background = new DrawingVisual();
            using (var dc = background.RenderOpen())
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            var bmp = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(background);
            bmp.Render(plot);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
    }
}

namespace PointPattern_Pro.UI
{
    /// <summary>Visible cuando el valor es falso (para mensajes de «no hay elementos»).</summary>
    public sealed class InverseBoolToVisibilityConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is Visibility v && v != Visibility.Visible;
    }
}
