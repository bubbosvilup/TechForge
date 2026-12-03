using System.Windows;
using System.Windows.Controls;

namespace TechForge.Diagnostics.Center;

/// <summary>Diagram-focused composition with stacked details at narrow widths.</summary>
public sealed class AdaptiveOverviewPanel : Panel
{
    public const double StackedThreshold = 1080;
    public const double Gap = 24;
    public const double DiagramFraction = .68;
    public bool IsStacked { get; private set; }
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1200;
        IsStacked = width < StackedThreshold;
        if (InternalChildren.Count != 2) return new(width, 0);
        if (IsStacked)
        {
            foreach (UIElement child in InternalChildren) child.Measure(new(width, double.PositiveInfinity));
            return new(width, InternalChildren[0].DesiredSize.Height + Gap + InternalChildren[1].DesiredSize.Height);
        }
        double left = (width - Gap) * DiagramFraction, right = width - Gap - left;
        InternalChildren[0].Measure(new(left, double.PositiveInfinity)); InternalChildren[1].Measure(new(right, double.PositiveInfinity));
        return new(width, Math.Max(InternalChildren[0].DesiredSize.Height, InternalChildren[1].DesiredSize.Height));
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return finalSize;
        if (IsStacked)
        {
            double height = InternalChildren[0].DesiredSize.Height;
            InternalChildren[0].Arrange(new(0, 0, finalSize.Width, height));
            InternalChildren[1].Arrange(new(0, height + Gap, finalSize.Width, InternalChildren[1].DesiredSize.Height));
        }
        else
        {
            double left = (finalSize.Width - Gap) * DiagramFraction;
            InternalChildren[0].Arrange(new(0, 0, left, InternalChildren[0].DesiredSize.Height));
            InternalChildren[1].Arrange(new(left + Gap, 0, finalSize.Width - Gap - left, InternalChildren[1].DesiredSize.Height));
        }
        return finalSize;
    }
}
