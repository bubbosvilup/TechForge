using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace TechForge.Workbench;

internal sealed partial class Screenshot : IScreenCapture
{
    private delegate int MonitorCallback(nint monitor, nint dc, nint rectangle, nint data);
    [DllImport("user32.dll")] private static extern int EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Bounds, WorkArea; public int Flags; }

    public IReadOnlyList<DisplayArea> Displays()
    {
        var areas = new List<DisplayArea>();
        if (EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info) != 0)
            {
                var bounds = info.Bounds;
                areas.Add(new(new(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top),
                    (info.Flags & 1) != 0));
            }
            return 1;
        }, 0) == 0)
            throw new InvalidOperationException("Monitor non disponibili.");
        return areas.OrderByDescending(x => x.Primary).ToArray();
    }
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleBitmap(nint dc, int width, int height);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint value);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint value);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial int BitBlt(nint target, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, uint operation);

    public byte[] Capture(ScreenArea area)
    {
        if (!area.Supported)
            throw new InvalidOperationException("Dimensione schermo non supportata.");
        var width = area.Width;
        var height = area.Height;
        var screen = GetDC(0);
        if (screen == 0)
            throw new InvalidOperationException("Schermo non disponibile.");
        var target = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        try
        {
            if (target == 0 || bitmap == 0)
                throw new InvalidOperationException("Acquisizione schermo non disponibile.");
            var old = SelectObject(target, bitmap);
            if (old == 0 || old == -1)
                throw new InvalidOperationException("Acquisizione schermo non disponibile.");
            try
            {
                if (BitBlt(target, 0, 0, width, height, screen, area.X, area.Y, 0x00CC0020) == 0)
                    throw new InvalidOperationException("Acquisizione schermo non riuscita.");
                var captured = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(captured));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                if (buffer.Length > 20 * 1024 * 1024)
                    throw new InvalidOperationException("Screenshot oltre il limite di 20 MB.");
                return buffer.ToArray();
            }
            finally { SelectObject(target, old); }
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (target != 0) DeleteDC(target);
            ReleaseDC(0, screen);
        }
    }
}
