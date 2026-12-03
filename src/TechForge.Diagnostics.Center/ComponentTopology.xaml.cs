using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace TechForge.Diagnostics.Center;

public partial class ComponentTopology : UserControl
{
    private IDiagramContext? _viewModel;
    private readonly List<(Button Button, ComponentPresentation Component, ComponentPresentation? Group)> _nodes = [];
    private bool _queued;
    private bool _wide;
    private const double WideThreshold = 700;
    public ComponentTopology()
    {
        InitializeComponent(); SizeChanged += (_, _) => { if (IsLoaded && _wide != (ActualWidth >= WideThreshold)) Rebuild(); }; Loaded += (_, _) => Attach(); Unloaded += (_, _) => Detach();
        DataContextChanged += (_, _) => { Detach(); if (IsLoaded) Attach(); };
    }
    private void Attach()
    {
        if (_viewModel is not null) return;
        _viewModel = DataContext as IDiagramContext;
        if (_viewModel is not null) { _viewModel.Components.CollectionChanged += OnComponentsChanged; _viewModel.PropertyChanged += OnSelectionChanged; }
        Rebuild();
    }
    private void Detach()
    {
        if (_viewModel is not null) { _viewModel.Components.CollectionChanged -= OnComponentsChanged; _viewModel.PropertyChanged -= OnSelectionChanged; }
        _viewModel = null;
    }
    private void OnComponentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_queued) return; _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsLoaded) Rebuild(); }, DispatcherPriority.DataBind);
    }
    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(IDiagramContext.SelectedComponent)) Highlight(); }
    private void Rebuild()
    {
        Board.Children.Clear(); _nodes.Clear();
        var components = _viewModel?.Components.ToArray() ?? [];
        var gpus = components.Where(c => c.Category == "Gpu").ToArray();
        var cpus = components.Where(c => c.Category == "Cpu").ToArray();
        var peripherals = components.Where(c => c.Category is not ("Cpu" or "Memory" or "Gpu" or "Motherboard")).ToArray();
        var memory = components.FirstOrDefault(c => c.Category == "Memory");
        // Additional packages/adapters add rows rather than inventing physical slots.
        _wide = ActualWidth >= WideThreshold;
        double canvasWidth = _wide ? 1000 : 760; Board.Width = canvasWidth;
        double extraCpu = Math.Max(0, cpus.Length - 1) * 205;
        const int moduleColumns = 4;
        var moduleRows = (memory?.Modules.Count + moduleColumns - 1 ?? 0) / moduleColumns;
        double graphicsTop = Math.Max(318 + extraCpu, 192 + moduleRows * 79);
        double peripheralsTop = graphicsTop + (_wide ? (gpus.Length + 1) / 2 * 110 : gpus.Length * 112);
        double height = Math.Max(405, peripheralsTop + (peripherals.Length + 1) / 2 * 153 + 28);
        Board.Height = height;
        var board = new Border { Width = canvasWidth - 4, Height = height - 4, Background = Brush("#13372F"), BorderBrush = Brush("#467B67"), BorderThickness = new(2), CornerRadius = new(20) };
        Place(board, 2, 2);
        // Board edge markings are purely illustrative and carry no inferred connection information.
        Place(new Border { Width = 8, Height = height - 62, Background = Brush("#244F42"), CornerRadius = new(4) }, 22, 30);
        var motherboard = components.FirstOrDefault(c => c.Category == "Motherboard");
        if (motherboard is not null) AddNode(motherboard, 43, 20, canvasWidth - 86, 82, false);
        else Place(new TextBlock { Text = "SCHEMA DEL COMPUTER", FontSize = 22, Foreground = Brush("#9DC1AE"), FontWeight = FontWeights.SemiBold }, 55, 35);
        for (int i = 0; i < cpus.Length; i++) AddNode(cpus[i], 57, 106 + i * 205, _wide ? 405 : 315, 205, true);
        if (memory is not null)
        {
            double left = _wide ? 510 : 390, bankWidth = canvasWidth - left - 48;
            AddNode(memory, left, 106, bankWidth, 82, false);
            for (int i = 0; i < memory.Modules.Count; i++)
                AddNode(memory.Modules[i], left + i % moduleColumns * bankWidth / moduleColumns,
                    188 + i / moduleColumns * 79, bankWidth / moduleColumns, 76, true, memory);
        }
        for (int i = 0; i < gpus.Length; i++)
        {
            bool paired = _wide && gpus.Length > 1;
            AddNode(gpus[i], paired ? 46 + i % 2 * 454 : 57, graphicsTop + (paired ? i / 2 * 110 : i * 112), paired ? 454 : canvasWidth - 115, 108, true);
        }
        double bayWidth = (canvasWidth - 108) / 2;
        for (int i = 0; i < peripherals.Length; i++)
            AddNode(peripherals[i], 46 + i % 2 * (bayWidth + 16), peripheralsTop + i / 2 * 153, bayWidth, 149, true);
        if (!components.Any(c => c.Category is "Cpu" or "Memory" or "Gpu" or "Motherboard"))
        {
            Place(new TextBlock { Text = "Il computer prende forma qui", FontSize = 30, Foreground = Brush("#E3EDE8"), FontWeight = FontWeights.SemiBold }, 67, 197);
            Place(new TextBlock { Text = "Rileva l’inventario per visualizzare i componenti.", FontSize = 22, Foreground = Brush("#A8C2B9") }, 67, 246);
        }
        Highlight();
    }
    private void AddNode(ComponentPresentation component, double x, double y, double width, double height, bool illustrated, ComponentPresentation? group = null)
    {
        var button = new Button { Style = (Style)Resources["SchematicButton"], DataContext = component, Width = width, Height = height, ToolTip = component.Model, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, component.Title + ": " + component.Model);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (group is null && component.Category is not ("Storage" or "Gpu"))
            text.Children.Add(new TextBlock { Text = component.Title, FontSize = 16, Foreground = Brush("#A8C9BB") });
        var title = new TextBlock { Text = component.Model, FontSize = component.Category == "Memory" ? 28 : 24, FontWeight = FontWeights.SemiBold, TextWrapping = component.Category == "Gpu" ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 3, 0, 3) };
        text.Children.Add(title);
        if (group is not null)
        {
            title.FontSize = 16;
            if (component.CapacityText.Length > 0) title.Text = component.CapacityText;
        }
        if (component.Category == "Cpu" && component.Essentials.FirstOrDefault() is { } cores)
            text.Children.Add(new TextBlock { Text = cores, FontSize = 16 });
        if (component.Category == "Storage")
        {
            text.Children.Add(new TextBlock { Text = component.CapacityText + "  " + component.VolumeLetters,
                FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = component.MediaLabel, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            foreach (var volume in component.Volumes.Where(volume => volume.UsageKnown).Take(2))
            {
                var usage = new ProgressBar { Height = 4, Maximum = 100, Value = volume.UsedPercent,
                    Margin = new(0, 4, 0, 0), Foreground = Brush("#84CBBD"), Background = Brush("#39544F"),
                    ToolTip = volume.Label + " · " + volume.Usage };
                AutomationProperties.SetName(usage, volume.Label + " · " + volume.Usage);
                text.Children.Add(usage);
            }
        }
        if (component.Category == "Memory") text.Children.Add(new TextBlock { Text = component.ModuleSummary, FontSize = 18, Foreground = Brush("#CADBD4") });
        var state = new TextBlock { FontSize = 15, Margin = new(0, 3, 0, 0) }; state.SetBinding(TextBlock.TextProperty, new Binding(nameof(ComponentPresentation.HealthText))); state.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ComponentPresentation.StateColor))); if (group is null && component.Category != "Motherboard") text.Children.Add(state);
        var activity = new TextBlock { FontSize = 13, Foreground = Brush("#84CBFF") };
        activity.SetBinding(TextBlock.TextProperty, new Binding(nameof(ComponentPresentation.ExecutionNotice)));
        var activityStyle = new Style(typeof(TextBlock));
        var idle = new DataTrigger { Binding = new Binding(nameof(ComponentPresentation.ExecutionNotice)), Value = "" };
        idle.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        activityStyle.Triggers.Add(idle);
        activity.Style = activityStyle;
        if (group is null && component.Category is not ("Memory" or "Motherboard")) text.Children.Add(activity);
        if (illustrated)
        {
            bool beside = component.Category is not ("Cpu" or "Memory");
            var illustration = new ComponentIllustration { Kind = group is not null ? "RamModule" : component.Illustration,
                ModuleCount = group is null ? component.Modules.Count : 1,
                Height = group is not null ? 34 : beside ? 70 : 76, Width = group is not null ? 55 : beside ? 85 : 185 };
            if (beside && group is null)
            {
                var dock = new DockPanel(); illustration.Margin = new(0, 0, 18, 0); DockPanel.SetDock(illustration, Dock.Left); dock.Children.Add(illustration); dock.Children.Add(text); button.Content = dock;
            }
            else { text.Children.Insert(0, illustration); button.Content = text; }
        }
        else button.Content = text;
        button.Click += (_, _) =>
        {
            if (_viewModel is null) return;
            _viewModel.SelectedComponent = group ?? component;
            (group ?? component).SelectedModule = group is null ? null : component;
            Highlight();
        };
        _nodes.Add((button, component, group)); Place(button, x, y);
    }
    private void Highlight()
    {
        foreach (var (button, component, group) in _nodes)
        {
            bool selected = group is null ? ReferenceEquals(component, _viewModel?.SelectedComponent) :
                ReferenceEquals(group, _viewModel?.SelectedComponent) && ReferenceEquals(component, group.SelectedModule);
            button.BorderBrush = selected ? Brush("#8FE0C7") : component.Health == ComponentHealth.Unverified
                ? Brushes.Transparent : Brush(component.StateColor);
            button.Background = selected ? Brush("#286457") : Brushes.Transparent;
        }
    }
    private void Place(UIElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); Board.Children.Add(item); }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
