namespace TechForge.Workbench;

internal readonly record struct ScreenArea(int X, int Y, int Width, int Height)
{
    public bool Supported => Width > 0 && Height > 0 && (long)Width * Height <= 35_000_000;
}
internal sealed record DisplayArea(ScreenArea Bounds, bool Primary);
internal interface IScreenCapture
{
    IReadOnlyList<DisplayArea> Displays();
    byte[] Capture(ScreenArea area);
}
internal static class ScreenshotSelection
{
    public static ScreenArea Region(double x1, double y1, double x2, double y2,
        double width, double height, int pixelsWide, int pixelsHigh)
    {
        if (width <= 0 || height <= 0 || pixelsWide <= 0 || pixelsHigh <= 0 ||
            new[] { x1, y1, x2, y2, width, height }.Any(value => !double.IsFinite(value)))
            return default;
        var left = (int)Math.Floor(Math.Clamp(Math.Min(x1, x2) / width, 0, 1) * pixelsWide);
        var right = (int)Math.Ceiling(Math.Clamp(Math.Max(x1, x2) / width, 0, 1) * pixelsWide);
        var top = (int)Math.Floor(Math.Clamp(Math.Min(y1, y2) / height, 0, 1) * pixelsHigh);
        var bottom = (int)Math.Ceiling(Math.Clamp(Math.Max(y1, y2) / height, 0, 1) * pixelsHigh);
        return new(left, top, right - left, bottom - top);
    }

    public static byte[] Capture(IScreenCapture source, DisplayArea selected, bool confirmed)
    {
        if (!confirmed || !selected.Bounds.Supported)
            throw new InvalidOperationException("Acquisizione non confermata o dimensione non supportata.");
        if (!source.Displays().Contains(selected))
            throw new InvalidOperationException("La configurazione dei monitor è cambiata.");
        return source.Capture(selected.Bounds);
    }
}
