using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace TechForge.Workbench;

internal sealed class CaptureChoiceWindow : Window
{
    private readonly ComboBox monitors = new();
    private readonly CheckBox region = new() { Content = "Seleziona un'area nell'anteprima" };
    public DisplayArea Display => ((MonitorItem)monitors.SelectedItem).Display;
    public bool SelectRegion => region.IsChecked == true;

    public CaptureChoiceWindow(IReadOnlyList<DisplayArea> displays)
    {
        Title = "Acquisisci screenshot";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(14) };
        monitors.ItemsSource = displays.Select((display, index) => new MonitorItem(display,
            $"{(display.Primary ? "Principale" : $"Monitor {index + 1}")} · {display.Bounds.Width} × {display.Bounds.Height}")).ToArray();
        monitors.DisplayMemberPath = nameof(MonitorItem.Label);
        monitors.SelectedIndex = 0;
        panel.Children.Add(monitors);
        panel.Children.Add(region);
        var capture = new Button { Content = "Acquisisci per anteprima", IsEnabled = displays.Count > 0 };
        capture.Click += (_, _) => DialogResult = true;
        panel.Children.Add(capture);
        panel.Children.Add(new Button { Content = "Annulla", IsCancel = true });
        Content = panel;
    }

    private sealed record MonitorItem(DisplayArea Display, string Label);
}

internal sealed class CapturePreviewWindow : Window
{
    public byte[]? SelectedPng { get; private set; }

    public CapturePreviewWindow(byte[] png, bool selectRegion)
    {
        Title = selectRegion ? "Seleziona una regione" : "Anteprima screenshot";
        Width = 780;
        Height = 620;
        MinWidth = 480;
        MinHeight = 370;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel { Margin = new Thickness(12) };
        var buttons = new WrapPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        var confirm = new Button { Content = selectRegion ? "Genera anteprima della regione" : "Allega al caso",
            IsEnabled = !selectRegion };
        buttons.Children.Add(confirm);
        buttons.Children.Add(new Button { Content = "Scarta", IsCancel = true });
        var bitmap = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var ratio = Math.Min(1, Math.Min(680d / bitmap.PixelWidth, 455d / bitmap.PixelHeight));
        var width = bitmap.PixelWidth * ratio;
        var height = bitmap.PixelHeight * ratio;
        var canvas = new Canvas { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Black, ClipToBounds = true };
        canvas.Children.Add(new Image { Source = bitmap, Width = width, Height = height, Stretch = Stretch.Fill });
        layout.Children.Add(new ScrollViewer { Content = canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;

        if (!selectRegion)
        {
            confirm.Click += (_, _) => { SelectedPng = png; DialogResult = true; };
            return;
        }

        var outline = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(65, 50, 180, 230)), IsHitTestVisible = false };
        canvas.Children.Add(outline);
        Point? drag = null;
        ScreenArea region = default;
        canvas.MouseLeftButtonDown += (_, args) =>
        {
            drag = args.GetPosition(canvas);
            canvas.CaptureMouse();
            Update(drag.Value, drag.Value);
        };
        canvas.MouseMove += (_, args) => { if (drag is { } start) Update(start, args.GetPosition(canvas)); };
        canvas.MouseLeftButtonUp += (_, args) =>
        {
            if (drag is { } start)
                Update(start, args.GetPosition(canvas));
            drag = null;
            canvas.ReleaseMouseCapture();
        };
        void Update(Point start, Point end)
        {
            region = ScreenshotSelection.Region(start.X, start.Y, end.X, end.Y, width, height, bitmap.PixelWidth, bitmap.PixelHeight);
            Canvas.SetLeft(outline, region.X * ratio);
            Canvas.SetTop(outline, region.Y * ratio);
            outline.Width = region.Width * ratio;
            outline.Height = region.Height * ratio;
            confirm.IsEnabled = region.Supported && start != end;
        }
        confirm.Click += (_, _) =>
        {
            var cropped = new CroppedBitmap(bitmap, new Int32Rect(region.X, region.Y, region.Width, region.Height));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cropped));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            if (buffer.Length > 20 * 1024 * 1024)
            {
                MessageBox.Show(this, "La regione supera il limite di 20 MB.");
                return;
            }
            SelectedPng = buffer.ToArray();
            DialogResult = true;
        };
    }
}
