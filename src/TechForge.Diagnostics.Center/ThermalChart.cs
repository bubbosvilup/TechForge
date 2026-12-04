using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TechForge.Diagnostics.Center;

public sealed class ThermalChart : FrameworkElement
{
    private static readonly Brush[] Palette = [Brushes.Turquoise, Brushes.Gold, Brushes.LightSkyBlue,
        Brushes.LightPink, Brushes.PaleGreen, Brushes.Plum, Brushes.Orange, Brushes.WhiteSmoke];
    private int _intervalSeconds;
    private IReadOnlyList<(ThermalSeries Series, Brush Color)> _series = [];
    public static Brush Color(int index) => Palette[index % Palette.Length];

    public void Show(IReadOnlyList<(ThermalSeries Series, Brush Color)> series, int intervalSeconds)
    {
        _series = series;
        _intervalSeconds = intervalSeconds;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 38, 49)), null, new Rect(RenderSize));
        var points = _series.SelectMany(s => s.Series.Points).ToArray();
        var values = points.Select(p => p.Value).OfType<double>().ToArray();
        if (values.Length == 0 || ActualWidth < 145 || ActualHeight < 90)
        {
            Label(dc, "Nessun campione da mostrare", 12, 12);
            return;
        }

        double min = Math.Floor(values.Min()) - 1, max = Math.Ceiling(values.Max()) + 1;
        var end = points.Max(p => p.Timestamp);
        var start = points.Min(p => p.Timestamp);
        var seconds = Math.Max(1, (end - start).TotalSeconds);
        var area = new Rect(50, 20, ActualWidth - 68, ActualHeight - 48);
        var grid = new Pen(Brushes.SlateGray, 0.6);
        for (int i = 0; i <= 4; i++)
        {
            double y = area.Top + area.Height * i / 4;
            dc.DrawLine(grid, new Point(area.Left, y), new Point(area.Right, y));
            Label(dc, $"{max - (max - min) * i / 4:0.#}", 7, y - 7);
        }
        Label(dc, "°C", 7, 0);
        Label(dc, start.ToLocalTime().ToString("HH:mm:ss"), area.Left, area.Bottom + 4);
        Label(dc, end.ToLocalTime().ToString("HH:mm:ss"), area.Right - 46, area.Bottom + 4);
        dc.PushClip(new RectangleGeometry(area));
        foreach (var (series, brush) in _series)
        {
            Point? previous = null;
            DateTimeOffset previousAt = default;
            var pen = new Pen(brush, 1.8);
            foreach (var point in series.Points)
            {
                if (point.Value is not double value)
                {
                    previous = null;
                    continue;
                }
                var location = new Point(area.Left + area.Width * (point.Timestamp - start).TotalSeconds / seconds,
                    area.Bottom - area.Height * (value - min) / (max - min));
                if (previous is Point last && point.Timestamp - previousAt <= TimeSpan.FromSeconds(2 * _intervalSeconds)) dc.DrawLine(pen, last, location);
                else dc.DrawEllipse(brush, null, location, 2, 2);
                previous = location;
                previousAt = point.Timestamp;
            }
        }
        dc.Pop();
    }

    private void Label(DrawingContext dc, string text, double x, double y) =>
        dc.DrawText(new FormattedText(text, CultureInfo.GetCultureInfo("it-IT"), FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.LightGray, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
}
