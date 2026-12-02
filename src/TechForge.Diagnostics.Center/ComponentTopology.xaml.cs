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
    private DiagnosticCenterViewModel? _viewModel;
    private readonly List<(Button Button, ComponentPresentation Component)> _nodes = [];
    private bool _queued;
    private bool _wide;
    public ComponentTopology()
    {
        InitializeComponent(); SizeChanged += (_, _) => { if (IsLoaded && _wide != (ActualWidth >= 900)) Rebuild(); }; Loaded += (_, _) => Attach(); Unloaded += (_, _) => Detach();
        DataContextChanged += (_, _) => { Detach(); if (IsLoaded) Attach(); };
    }
    private void Attach()
    {
        if (_viewModel is not null) return;
        _viewModel = DataContext as DiagnosticCenterViewModel;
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
    { if (e.PropertyName == nameof(DiagnosticCenterViewModel.SelectedComponent)) Highlight(); }
    private void Rebuild()
    {
        Board.Children.Clear(); _nodes.Clear();
        var components = _viewModel?.Components.ToArray() ?? [];
        var gpus = components.Where(c => c.Category == "Gpu").ToArray();
        var cpus = components.Where(c => c.Category == "Cpu").ToArray();
        // Additional packages/adapters add rows rather than inventing physical slots.
        _wide = ActualWidth >= 900;
        double canvasWidth = _wide ? 1000 : 760; Board.Width = canvasWidth;
        double extraCpu = Math.Max(0, cpus.Length - 1) * 205;
        double height = 510 + (_wide ? Math.Max(0, (gpus.Length + 1) / 2 - 1) * 140 : Math.Max(0, gpus.Length - 1) * 120) + extraCpu;
        Board.Height = height;
        var board = new Border { Width = canvasWidth - 4, Height = height - 4, Background = Brush("#13372F"), BorderBrush = Brush("#467B67"), BorderThickness = new(2), CornerRadius = new(20) };
        Place(board, 2, 2);
        // Board edge markings are purely illustrative and carry no inferred connection information.
        Place(new Border { Width = 8, Height = height - 62, Background = Brush("#244F42"), CornerRadius = new(4) }, 22, 30);
        var motherboard = components.FirstOrDefault(c => c.Category == "Motherboard");
        if (motherboard is not null) AddNode(motherboard, 43, 20, canvasWidth - 86, 82, false);
        else Place(new TextBlock { Text = "SCHEMA DEL COMPUTER", FontSize = 22, Foreground = Brush("#9DC1AE"), FontWeight = FontWeights.SemiBold }, 55, 35);
        for (int i = 0; i < cpus.Length; i++) AddNode(cpus[i], 57, 106 + i * 205, _wide ? 405 : 315, 205, true);
        var memory = components.FirstOrDefault(c => c.Category == "Memory");
        if (memory is not null) AddNode(memory, _wide ? 594 : 403, 106, _wide ? 346 : 299, 235, true);
        for (int i = 0; i < gpus.Length; i++)
        {
            bool paired = _wide && gpus.Length > 1;
            AddNode(gpus[i], paired ? 46 + i % 2 * 454 : 57, 355 + extraCpu + (paired ? i / 2 * 140 : i * 120), paired ? 454 : canvasWidth - 115, paired ? 137 : 120, true);
        }
        if (!components.Any(c => c.Category is "Cpu" or "Memory" or "Gpu" or "Motherboard"))
        {
            Place(new TextBlock { Text = "Il computer prende forma qui", FontSize = 30, Foreground = Brush("#E3EDE8"), FontWeight = FontWeights.SemiBold }, 67, 197);
            Place(new TextBlock { Text = "Rileva l’inventario per visualizzare i componenti.", FontSize = 22, Foreground = Brush("#A8C2B9") }, 67, 246);
        }
        Highlight();
    }
    private void AddNode(ComponentPresentation component, double x, double y, double width, double height, bool illustrated)
    {
        var button = new Button { Style = (Style)Resources["SchematicButton"], DataContext = component, Width = width, Height = height, ToolTip = component.Model, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, component.Title + ": " + component.Model);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = component.Title, FontSize = 16, Foreground = Brush("#A8C9BB") });
        var title = new TextBlock { Text = component.Model, FontSize = component.Category == "Memory" ? 28 : 24, FontWeight = FontWeights.SemiBold, TextWrapping = component.Category == "Gpu" ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 3, 0, 3) };
        text.Children.Add(title);
        if (component.Category == "Memory") text.Children.Add(new TextBlock { Text = component.ModuleSummary, FontSize = 18, Foreground = Brush("#CADBD4") });
        var state = new TextBlock { FontSize = 15, Margin = new(0, 3, 0, 0) }; state.SetBinding(TextBlock.TextProperty, new Binding(nameof(ComponentPresentation.HealthText))); state.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ComponentPresentation.StateColor))); if (component.Category != "Motherboard") text.Children.Add(state);
        if (illustrated)
        {
            var illustration = new ComponentIllustration { Kind = component.Category, ModuleCount = component.Modules.Count, Height = component.Category == "Gpu" ? 83 : 102, Width = component.Category == "Gpu" ? (_wide ? 120 : 166) : 225 };
            if (component.Category == "Gpu")
            {
                var dock = new DockPanel(); illustration.Margin = new(0, 0, 18, 0); DockPanel.SetDock(illustration, Dock.Left); dock.Children.Add(illustration); dock.Children.Add(text); button.Content = dock;
            }
            else { text.Children.Insert(0, illustration); button.Content = text; }
        }
        else button.Content = text;
        button.Click += (_, _) => { if (_viewModel is not null) _viewModel.SelectedComponent = component; };
        _nodes.Add((button, component)); Place(button, x, y);
    }
    private void Highlight()
    {
        foreach (var (button, component) in _nodes)
        {
            bool selected = component.Id == _viewModel?.SelectedComponent?.Id;
            button.BorderBrush = selected ? Brush("#8FE0C7") : Brushes.Transparent;
            button.Background = selected ? Brush("#204C41") : Brushes.Transparent;
        }
    }
    private void Place(UIElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); Board.Children.Add(item); }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
}
