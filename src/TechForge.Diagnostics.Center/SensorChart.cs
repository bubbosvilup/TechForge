using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TechForge.Diagnostics.Center;

// Small native WPF chart: bounded to eight series and 600 points each, separate scales.
public sealed class SensorChart : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(nameof(Series),
        typeof(IReadOnlyList<SensorStatistics>), typeof(SensorChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<SensorStatistics>? Series { get => (IReadOnlyList<SensorStatistics>?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 34, 45)), null, new Rect(RenderSize));
        var series = Series?.Take(8).ToArray() ?? [];
        if (series.Length == 0) { Label(dc, "Seleziona «Grafico» nei sensori e avvia un monitoraggio. Nessun dato simulato.", new Point(12, 12)); return; }
        double width = Math.Max(1, ActualWidth / series.Length);
        for (int index = 0; index < series.Length; index++)
        {
            var item = series[index];
            var points = item.Points.TakeLast(600).ToArray();
            var valid = points.Where(p => p.Value is double v && double.IsFinite(v)).ToArray();
            if (valid.Length == 0) { Label(dc, item.Label + " · nessun dato", new Point(index * width + 8, 8)); continue; }
            double min = valid.Min(p => p.Value!.Value), max = valid.Max(p => p.Value!.Value);
            double range = max - min;
            if (!double.IsFinite(range) || range < 0.00001) range = 1;
            double x0 = index * width + 12, y0 = 45, plotWidth = Math.Max(1, width - 25), plotHeight = Math.Max(1, ActualHeight - 65);
            Label(dc, $"{item.Label} ({item.Unit})", new Point(x0, 4), Math.Max(1, width - 20));
            Label(dc, $"{min:0.##} … {max:0.##} · {points.Length} camp.", new Point(x0, 24), Math.Max(1, width - 20));
            Point? previous = null;
            var pen = new Pen(Brushes.Turquoise, 1.5);
            double seconds = points.Length > 1 ? Math.Max(0.001, (points[^1].Timestamp - points[0].Timestamp).TotalSeconds) : 1;
            foreach (var point in points)
            {
                if (point.Value is not double value || !double.IsFinite(value)) { previous = null; continue; }
                double normalized = Math.Clamp((value - min) / range, 0, 1);
                var location = new Point(x0 + Math.Clamp((point.Timestamp - points[0].Timestamp).TotalSeconds / seconds, 0, 1) * plotWidth, y0 + (1 - normalized) * plotHeight);
                if (previous is Point last) dc.DrawLine(pen, last, location);
                else dc.DrawEllipse(Brushes.Turquoise, null, location, 2, 2);
                previous = location;
            }
        }
    }
    private void Label(DrawingContext dc, string text, Point location, double? width = null)
    {
        var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.LightGray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (width is double max) { label.MaxTextWidth = max; label.MaxTextHeight = 20; label.Trimming = TextTrimming.CharacterEllipsis; }
        dc.DrawText(label, location);
    }
}
