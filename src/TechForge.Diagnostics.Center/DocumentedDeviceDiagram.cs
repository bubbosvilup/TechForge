using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TechForge.Diagnostics.Center;

public partial class ComponentTopology
{
    private bool TryRebuildDocumented(ComponentPresentation[] components)
    {
        var boards = components.Where(component => component.Category == "Motherboard").ToArray();
        var motherboard = boards.Length == 1 ? boards[0] : null;
        string? Manufacturer() => motherboard?.Evidence.FirstOrDefault(e => e.Label == "Manufacturer" &&
            e.Availability == MeasurementAvailability.Available)?.Value?.ToString();
        var profile = DeviceLayoutCatalog.FindNotebook(_viewModel?.ProductIdentity) ??
            (motherboard is null ? null : DeviceLayoutCatalog.FindBoard(Manufacturer(), motherboard.OriginalIdentifier.Length > 0
            ? motherboard.OriginalIdentifier : motherboard.Model));
        if (profile is null) return false;
        _wide = ActualWidth >= WideThreshold;

        bool notebook = profile.IdentityScope == "Notebook";
        const double left = 28;
        double top = notebook ? 115 : 165, boardWidth = notebook ? 650 : 570;
        double railLeft = notebook ? 715 : 625, railWidth = notebook ? 350 : 425;
        double boardHeight = boardWidth / profile.AspectRatio;
        var detected = components.Where(component => component.Category != "Motherboard").ToArray();
        Board.Width = 1080;
        Board.Height = Math.Max(notebook ? 620 : 900, 245 + detected.Length * 150);
        Place(new TextBlock { Text = profile.Model, Width = boardWidth, TextWrapping = TextWrapping.Wrap, FontSize = 26,
            Foreground = Brush("#E3EDF8"), FontWeight = FontWeights.SemiBold }, 28, 12);
        Place(new TextBlock { Text = "GEOMETRIA DOCUMENTATA · POSIZIONI SEMPLIFICATE", FontSize = 16, Foreground = Brush("#89BCDF") }, 28, notebook ? 58 : 85);
        Place(new TextBlock { Text = profile.Orientation, Width = boardWidth, TextWrapping = TextWrapping.Wrap,
            FontSize = 16, Foreground = Brush("#A8C2D8") }, 28, notebook ? 84 : 112);
        if (motherboard is not null) AddNode(motherboard, railLeft, 14, railWidth, notebook ? 90 : 112, false);
        Place(new Border { Width = boardWidth, Height = boardHeight, Background = Brush("#172B3B"),
            BorderBrush = Brush("#618097"), BorderThickness = new(2), CornerRadius = new(16) }, left, top);
        foreach (var part in profile.Parts)
        {
            double width = part.Width * boardWidth, height = part.Height * boardHeight;
            bool vertical = height > width * 2;
            var label = new TextBlock { Text = part.Label, Foreground = Brush("#C8DBEB"), FontSize = height < 23 ? 11 : 14,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            if (vertical) label.LayoutTransform = new RotateTransform(-90);
            var content = new Grid();
            if (part.Id == "cooling")
            {
                double diameter = Math.Min(width, height) * 0.67;
                content.Children.Add(new Ellipse { Width = diameter, Height = diameter, Stroke = Brush("#7DA5B5"),
                    StrokeThickness = 2, Fill = Brush("#122531"), Margin = new(0, -14, 0, 0) });
                for (int blade = 0; blade < 8; blade++)
                    content.Children.Add(new Ellipse { Width = diameter * 0.55, Height = diameter * 0.12, Fill = Brush("#50768A"),
                        RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new RotateTransform(blade * 45), Margin = new(0, -14, 0, 0) });
                label.FontSize = 12;
                label.VerticalAlignment = VerticalAlignment.Bottom;
                label.Margin = new(2, 0, 2, 4);
            }
            if (part.Id == "battery")
            {
                var cells = new UniformGrid { Columns = 4, Margin = new(8, 8, 8, 30) };
                for (int cell = 0; cell < 4; cell++) cells.Children.Add(new Border { Margin = new(3), CornerRadius = new(4),
                    Background = Brush("#1B3642"), BorderBrush = Brush("#34535E"), BorderThickness = new(1) });
                content.Children.Add(cells);
                label.VerticalAlignment = VerticalAlignment.Bottom;
                label.Margin = new(2, 0, 2, 8);
            }
            content.Children.Add(label);
            Place(new Border { Width = width, Height = height,
                Background = Brush(part.Id.StartsWith("sodimm-", StringComparison.Ordinal) ? "#254B43" : "#263E51"),
                BorderBrush = Brush("#7895AA"), BorderThickness = new(1), CornerRadius = new(5), Child = content,
                ToolTip = $"{part.Label} · posizione documentata; occupazione non verificata" },
                left + part.X * boardWidth, top + part.Y * boardHeight);
        }
        if (profile.VariantNotice is { } variant)
            Place(new TextBlock { Text = variant, Width = boardWidth, TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("#ACBED0"), FontSize = 17 }, left, top + boardHeight + 20);
        Place(new TextBlock { Text = "COMPONENTI RILEVATI", Foreground = Brush("#83DDC8"), FontSize = notebook ? 19 : 22, FontWeight = FontWeights.SemiBold }, railLeft + 10, notebook ? 112 : 140);
        Place(new TextBlock { Text = "Collocazione fisica non verificata\nSlot documentati ≠ moduli installati", Foreground = Brush("#ACBED0"),
            FontSize = notebook ? 16 : 18, TextWrapping = TextWrapping.Wrap, Width = railWidth - 20 }, railLeft + 10, notebook ? 145 : 178);
        double rowTop = notebook ? 195 : 245;
        foreach (var component in detected)
        {
            AddNode(component, railLeft, rowTop, railWidth, notebook ? 108 : 140, !notebook, compact: notebook);
            rowTop += notebook ? 118 : 150;
            for (int i = 0; i < component.Modules.Count; i++)
                AddNode(component.Modules[i], railLeft + i % 2 * (railWidth / 2), rowTop + i / 2 * 85, railWidth / 2 - 5, 80, true, component);
            rowTop += (component.Modules.Count + 1) / 2 * 85;
        }
        Board.Height = Math.Max(Math.Max(notebook ? 620 : 900, top + boardHeight + (profile.VariantNotice is null ? 28 : 110)), rowTop + 30);
        LayoutCaption.Text = $"Schema documentato semplificato · {profile.SourceRevision} · PDF p. {profile.PdfPage}\n" +
            "Revisione fisica non verificata · seleziona un componente per consultare i dati rilevati";
        LayoutCaption.ToolTip = profile.SourceUrl;
        return true;
    }
}
