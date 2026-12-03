using System.Windows;
using System.Windows.Media;

namespace TechForge.Diagnostics.Center;

/// <summary>Original logical illustrations; decorative packages do not describe physical slots or connections.</summary>
public sealed class ComponentIllustration : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(ComponentIllustration), new FrameworkPropertyMetadata("Cpu", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ModuleCountProperty = DependencyProperty.Register(nameof(ModuleCount), typeof(int), typeof(ComponentIllustration), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public int ModuleCount { get => (int)GetValue(ModuleCountProperty); set => SetValue(ModuleCountProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.PushTransform(new ScaleTransform(ActualWidth / 240, ActualHeight / 120));
        var edge = new Pen(Brush("#80C4B4"), 2);
        var muted = new Pen(Brush("#477D75"), 1.5);
        var gold = Brush("#B49F6B");
        switch (Kind)
        {
            case "RamModule":
                dc.DrawRoundedRectangle(Brush("#285A46"), edge, new(13, 22, 214, 70), 8, 8);
                for (int chip = 0; chip < 4; chip++)
                    dc.DrawRectangle(Brush("#142A30"), muted, new(33 + chip * 47, 36, 34, 37));
                dc.DrawRectangle(gold, null, new(27, 88, 186, 9));
                break;
            case "Cpu":
                for (int i = 0; i < 10; i++)
                {
                    double pin = 59 + i * 13;
                    dc.DrawLine(muted, new(pin, 7), new(pin, 17)); dc.DrawLine(muted, new(pin, 103), new(pin, 113));
                    dc.DrawLine(muted, new(43, 21 + i * 8.5), new(54, 21 + i * 8.5)); dc.DrawLine(muted, new(186, 21 + i * 8.5), new(197, 21 + i * 8.5));
                }
                dc.DrawRoundedRectangle(Brush("#2F4F4F"), edge, new(54, 17, 132, 86), 6, 6);
                dc.DrawRoundedRectangle(Brush("#79928B"), new Pen(Brush("#A9C3BA"), 2), new(73, 29, 94, 62), 4, 4);
                dc.DrawRectangle(Brush("#587A72"), null, new(93, 42, 54, 36));
                dc.DrawLine(new Pen(Brush("#AEC8BE"), 2), new(81, 85), new(91, 85)); break;
            case "Memory":
                int count = Math.Clamp(ModuleCount, 0, 32);
                if (count > 0)
                {
                    double width = Math.Min(38, 218d / count), gap = Math.Min(14, width * .3);
                    double left = (240 - count * width) / 2;
                    for (int i = 0; i < count; i++)
                    {
                        double x = left + i * width;
                        dc.DrawRoundedRectangle(Brush("#285A46"), edge, new(x, 6, width - gap, 103), 2, 2);
                        for (int chip = 0; chip < 4; chip++) dc.DrawRectangle(Brush("#142A30"), muted, new(x + 4, 16 + chip * 20, Math.Max(2, width - gap - 8), 13));
                        dc.DrawRectangle(gold, null, new(x + 2, 102, Math.Max(2, width - gap - 4), 9));
                    }
                }
                break;
            case "Gpu":
                dc.DrawRoundedRectangle(Brush("#235440"), edge, new(12, 14, 216, 85), 4, 4);
                dc.DrawRectangle(Brush("#11262B"), muted, new(85, 29, 68, 51));
                dc.DrawRectangle(Brush("#6B8C83"), edge, new(101, 40, 36, 28));
                for (int i = 0; i < 3; i++)
                {
                    dc.DrawRectangle(Brush("#152C32"), muted, new(28, 27 + i * 22, 38, 14));
                    dc.DrawRectangle(Brush("#152C32"), muted, new(173, 27 + i * 22, 36, 14));
                }
                break;
            case "Hdd":
                dc.DrawRoundedRectangle(Brush("#243C46"), edge, new(45, 9, 150, 103), 7, 7);
                dc.DrawEllipse(Brush("#466D71"), edge, new(112, 58), 39, 39);
                dc.DrawEllipse(Brush("#B2C7C3"), null, new(112, 58), 7, 7);
                dc.DrawLine(new Pen(gold, 4), new(170, 87), new(124, 61)); break;
            case "Nvme":
                dc.DrawRoundedRectangle(Brush("#285A46"), edge, new(16, 40, 207, 42), 4, 4);
                for (int i = 0; i < 4; i++) dc.DrawRectangle(Brush("#142A30"), muted, new(34 + i * 41, 47, 28, 27));
                dc.DrawEllipse(Brush("#172B2B"), edge, new(204, 61), 6, 6); break;
            case "SataSsd":
                dc.DrawRoundedRectangle(Brush("#273C4C"), edge, new(43, 16, 154, 90), 7, 7);
                dc.DrawRectangle(Brush("#436573"), muted, new(63, 39, 114, 39));
                dc.DrawLine(new Pen(gold, 4), new(66, 94), new(138, 94)); break;
            case "PowerSupply":
                dc.DrawRoundedRectangle(Brush("#263B47"), edge, new(49, 18, 142, 85), 7, 7);
                dc.DrawLine(new Pen(gold, 6), new(115, 38), new(101, 63));
                dc.DrawLine(new Pen(gold, 6), new(101, 63), new(135, 63));
                dc.DrawLine(new Pen(gold, 6), new(135, 63), new(122, 85)); break;
            case "Storage":
                dc.DrawRoundedRectangle(Brush("#243C46"), edge, new(45, 9, 150, 103), 7, 7);
                dc.DrawRoundedRectangle(Brush("#314F57"), muted, new(64, 28, 112, 42), 3, 3);
                dc.DrawLine(edge, new(78, 42), new(161, 42));
                dc.DrawLine(muted, new(78, 55), new(137, 55));
                dc.DrawRectangle(gold, null, new(61, 103, 55, 6)); break;
            case "Battery":
                dc.DrawRoundedRectangle(Brush("#294B46"), edge, new(25, 28, 180, 67), 7, 7);
                dc.DrawRectangle(Brush("#83ADA1"), null, new(205, 47, 11, 29));
                dc.DrawLine(edge, new(46, 60), new(69, 60)); dc.DrawLine(edge, new(57, 48), new(57, 72)); break;
            default:
                dc.DrawRoundedRectangle(Brush("#173F37"), edge, new(37, 5, 166, 110), 6, 6);
                dc.DrawRectangle(Brush("#466D61"), muted, new(58, 24, 53, 40));
                for (int i = 0; i < 3; i++) dc.DrawRectangle(Brush("#234C43"), edge, new(130 + i * 19, 22, 9, 68));
                break;
        }
        dc.Pop();
    }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
