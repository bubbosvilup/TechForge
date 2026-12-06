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
    public static readonly DependencyProperty DiagramOnlyProperty = DependencyProperty.Register(
        nameof(DiagramOnly), typeof(bool), typeof(ComponentTopology),
        new PropertyMetadata(false, (sender, _) => ((ComponentTopology)sender).RefreshPresentationMode()));
    public bool DiagramOnly { get => (bool)GetValue(DiagramOnlyProperty); set => SetValue(DiagramOnlyProperty, value); }
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(nameof(Zoom), typeof(double),
        typeof(ComponentTopology), new PropertyMetadata(1d, (sender, _) => ((ComponentTopology)sender).RefreshPresentationMode()),
        value => value is double zoom && double.IsFinite(zoom) && zoom is >= 1 and <= 3);
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    private void RefreshPresentationMode()
    {
        if (Operations is null) return;
        Operations.Visibility = SequenceLog.Visibility = DiagramOnly ? Visibility.Collapsed : Visibility.Visible;
        double height = Math.Max(80, ActualHeight - Math.Max(42, LayoutCaption.DesiredSize.Height));
        DiagramViewport.MaxHeight = DiagramOnly ? height : double.PositiveInfinity;
        DiagramViewport.HorizontalScrollBarVisibility = DiagramViewport.VerticalScrollBarVisibility =
            DiagramOnly ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Schematic.MaxHeight = DiagramOnly ? height * Zoom : double.PositiveInfinity;
        Schematic.MaxWidth = DiagramOnly ? Math.Max(80, ActualWidth) * Zoom : double.PositiveInfinity;
        RefreshThermal();
    }
    private IDiagramContext? _viewModel;
    private readonly List<(Button Button, ComponentPresentation Component, ComponentPresentation? Group)> _nodes = [];
    private readonly List<(ComponentPresentation Component, StackPanel Overview, TextBlock Temperature)> _labels = [];
    private readonly Dictionary<string, (CheckBox Choice, TextBlock Detail, Brush Color)> _legend = [];
    private bool _queued;
    private bool _wide;
    private const double WideThreshold = 700;
    public ComponentTopology()
    {
        InitializeComponent(); SizeChanged += (_, _) => { RefreshPresentationMode(); if (IsLoaded && _wide != (ActualWidth >= WideThreshold)) Rebuild(); }; Loaded += (_, _) => Attach(); Unloaded += (_, _) => Detach();
        LayoutCaption.SizeChanged += (_, _) => RefreshPresentationMode();
        DataContextChanged += (_, _) => { Detach(); if (IsLoaded) Attach(); };
    }
    private void Attach()
    {
        if (_viewModel is not null) return;
        _viewModel = DataContext as IDiagramContext;
        if (_viewModel is not null) { _viewModel.Components.CollectionChanged += OnComponentsChanged; _viewModel.PropertyChanged += OnSelectionChanged; _viewModel.Thermal.PropertyChanged += ThermalChanged; _viewModel.Sequence.Changed += RefreshSequence; }
        Rebuild();
    }
    private void Detach()
    {
        if (_viewModel is not null) { _viewModel.Components.CollectionChanged -= OnComponentsChanged; _viewModel.PropertyChanged -= OnSelectionChanged; _viewModel.Thermal.PropertyChanged -= ThermalChanged; _viewModel.Sequence.Changed -= RefreshSequence; _viewModel.Thermal.Show(false); }
        _viewModel = null; Legend.Children.Clear(); _legend.Clear();
    }
    private void OnComponentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_queued) return; _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; if (IsLoaded) Rebuild(); }, DispatcherPriority.DataBind);
    }
    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(IDiagramContext.SelectedComponent)) { Highlight(); RefreshThermal(); } }
    private void Rebuild()
    {
        Board.Children.Clear(); _nodes.Clear(); _labels.Clear();
        var components = _viewModel?.Components.ToArray() ?? [];
        LayoutCaption.Text = "Schema logico · posizioni illustrative";
        LayoutCaption.ToolTip = null;
        if (TryRebuildDocumented(components)) { Highlight(); RefreshThermal(); RefreshSequence(); return; }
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
        Highlight(); RefreshThermal(); RefreshSequence();
    }
    private void AddNode(ComponentPresentation component, double x, double y, double width, double height, bool illustrated, ComponentPresentation? group = null, bool compact = false)
    {
        var button = new Button { Style = (Style)Resources["SchematicButton"], DataContext = component, Width = width, Height = height, ToolTip = component.Model, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, component.Title + ": " + component.Model);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (group is null && component.Category is not ("Storage" or "Gpu"))
            text.Children.Add(new TextBlock { Text = component.Title, FontSize = compact ? 14 : 16, Foreground = Brush("#A8C9BB") });
        var title = new TextBlock { Text = component.Model, FontSize = compact ? 20 : component.Category == "Memory" ? 28 : 24, FontWeight = FontWeights.SemiBold, TextWrapping = component.Category == "Gpu" ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 3, 0, 3) };
        text.Children.Add(title);
        if (group is not null)
        {
            title.FontSize = 16;
            if (component.CapacityText.Length > 0) title.Text = component.CapacityText;
        }
        if (component.Category == "Cpu" && component.Essentials.FirstOrDefault() is { } cores)
            text.Children.Add(new TextBlock { Text = cores, FontSize = compact ? 13 : 16 });
        if (component.Category == "Storage")
        {
            if (component.CapacityText.Length > 0 || component.VolumeLetters.Length > 0) text.Children.Add(new TextBlock { Text = component.CapacityText + "  " + component.VolumeLetters,
                FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis });
            if (component.MediaLabel.Length > 0) text.Children.Add(new TextBlock { Text = component.MediaLabel, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            foreach (var volume in component.Volumes.Where(volume => volume.UsageKnown).Take(2))
            {
                var usage = new ProgressBar { Height = 4, Maximum = 100, Value = volume.UsedPercent,
                    Margin = new(0, 4, 0, 0), Foreground = Brush("#84CBBD"), Background = Brush("#39544F"),
                    ToolTip = volume.Label + " · " + volume.Usage };
                AutomationProperties.SetName(usage, volume.Label + " · " + volume.Usage);
                text.Children.Add(usage);
            }
        }
        if (component.Category == "Memory" && component.ModuleSummary.Length > 0) text.Children.Add(new TextBlock { Text = component.ModuleSummary, FontSize = compact ? 13 : 18, Foreground = Brush("#CADBD4") });
        var overview = text;
        text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(overview);
        var thermal = new StackPanel { Visibility = Visibility.Collapsed };
        var peers = group?.Modules ?? _viewModel?.Components.ToArray() ?? [];
        bool duplicate = component.Category is "Gpu" or "Storage" &&
            peers.Count(c => c.Category == component.Category && c.Model == component.Model) > 1;
        string identifier = duplicate ? $"{component.Model} · {component.Id[..Math.Min(6, component.Id.Length)]}" : component.Model;
        thermal.Children.Add(new TextBlock { Text = identifier, FontSize = group is null ? 15 : 10,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Foreground = Brush("#A8C9BB") });
        var temperature = new TextBlock { FontSize = group is not null ? 13 : height <= 82 ? 18 : 31, FontWeight = FontWeights.SemiBold };
        thermal.Children.Add(temperature);
        text.Children.Add(thermal);
        _labels.Add((component, overview, temperature));
        var state = new TextBlock { FontSize = compact ? 13 : 15, Margin = new(0, 3, 0, 0) }; state.SetBinding(TextBlock.TextProperty, new Binding(nameof(ComponentPresentation.HealthText))); state.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ComponentPresentation.StateColor))); if (group is null && component.Category != "Motherboard") text.Children.Add(state);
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
                Height = group is not null ? 21 : beside ? 70 : 76, Width = group is not null ? 55 : beside ? 85 : 185 };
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
            Highlight(); RefreshThermal();
        };
        _nodes.Add((button, component, group)); Place(button, x, y);
    }
    private async void SequenceStart_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is { } viewModel) await viewModel.StartSequenceAsync();
    }

    private void SequencePause_Click(object sender, RoutedEventArgs e) => _viewModel?.Sequence.Pause();
    private void SequenceResume_Click(object sender, RoutedEventArgs e) => _viewModel?.Sequence.Resume();
    private void SequenceStop_Click(object sender, RoutedEventArgs e) => _viewModel?.Sequence.Stop();

    private void RefreshSequence()
    {
        if (_viewModel is not { } context) return;
        var sequence = context.Sequence;
        SequenceStart.IsEnabled = !sequence.Busy && !context.Thermal.Busy;
        SequencePause.IsEnabled = sequence.Busy && sequence.State is not (SequenceState.Paused or SequenceState.Pausing);
        SequenceResume.IsEnabled = sequence.State == SequenceState.Paused;
        SequenceStop.IsEnabled = sequence.Busy;
        SequenceStatus.Text = sequence.ExecutionId == Guid.Empty ? "Identificazione → Storage → Temperature Standard" :
            $"{SequenceLabel(sequence.State)} · {sequence.Entries.Count}/{sequence.Total} operazioni" +
            (sequence.Current is { } current ? $" · {current.Label}{(current.Disk is { } disk ? " · " + disk.Label : "")}" : "");
        var completed = sequence.Entries.Count(e => e.Outcome.State == SequenceState.Completed);
        var detected = string.Join(", ", context.Components.Take(16).Select(c => c.Model));
        SequenceEntries.Text = (sequence.Context is { } source
            ? $"{SequenceLabel(sequence.State)} · Analisi {sequence.ExecutionId:D}\nDestinazione {source.Target:D}{(source.Case is { } caseId ? $" · Caso {caseId} · Sessione {source.Session}" : " · Centro Diagnostico")}\n" +
                $"Componenti nel diagramma: {detected}\n{completed} completate · {sequence.Entries.Count - completed} con copertura incompleta, saltate o interrotte\n\n"
            : "") + string.Join("\n", sequence.Entries.Select(e =>
                $"{e.Started.ToLocalTime():HH:mm:ss}–{e.Finished.ToLocalTime():HH:mm:ss} · {e.Step.Label} · {e.Step.Disk?.Label} · " +
                $"{SequenceLabel(e.Outcome.State)} · {e.Outcome.Reason} · {e.Outcome.Evidence}")) +
            "\n\nFuori copertura: integrità RAM/VRAM, stabilità CPU/GPU, alimentatore, benchmark e riparazioni. Per approfondire, seleziona il componente e consulta le verifiche disponibili.";
        Start.IsEnabled = !sequence.Busy && !context.Thermal.Busy && context.Thermal.Collect is not null;
    }

    internal static string SequenceLabel(SequenceState state) => state switch
    {
        SequenceState.Waiting => "In attesa di autorizzazione",
        SequenceState.Running => "In corso",
        SequenceState.Pausing => "Pausa dopo l’operazione corrente",
        SequenceState.Paused => "In pausa",
        SequenceState.Completed => "Completata",
        SequenceState.Incomplete => "Completata con copertura incompleta",
        SequenceState.Skipped => "Saltata",
        SequenceState.Unavailable => "Non disponibile",
        SequenceState.Failed => "Non riuscita",
        SequenceState.Cancelled => "Annullata",
        SequenceState.Interrupted => "Interrotta",
        SequenceState.SafetyStopped => "Sospesa per sicurezza",
        _ => "Pianificata"
    };

    private void Overview_Click(object sender, RoutedEventArgs e) => _viewModel?.Thermal.Show(false);
    private void Temperatures_Click(object sender, RoutedEventArgs e) => _viewModel?.Thermal.Show(true);
    private void Stop_Click(object sender, RoutedEventArgs e) => _viewModel?.Thermal.Stop();
    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel?.Thermal is not { } mode || Interval.SelectedItem is not ComboBoxItem { Tag: string interval }) return;
        mode.IntervalSeconds = int.Parse(interval, System.Globalization.CultureInfo.InvariantCulture);
        await mode.StartAsync();
    }

    private void ThermalChanged(object? sender, PropertyChangedEventArgs e) => RefreshThermal();

    private void RefreshThermal()
    {
        if (_viewModel is null) return;
        var mode = _viewModel.Thermal;
        var visibility = mode.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        ThermalDetails.Visibility = DiagramOnly ? Visibility.Collapsed : visibility;
        ThermalStatus.Visibility = Start.Visibility = Stop.Visibility = Interval.Visibility = visibility;
        Overview.IsEnabled = mode.IsVisible;
        Temperatures.IsEnabled = !mode.IsVisible;
        Start.IsEnabled = !_viewModel.Sequence.Busy && !mode.Busy && mode.Collect is not null;
        SequenceStart.IsEnabled = !_viewModel.Sequence.Busy && !mode.Busy;
        Stop.IsEnabled = mode.Running;
        Interval.IsEnabled = mode.CanChangeInterval && !mode.Busy;
        ThermalStatus.Text = mode.Summary + (mode.IsRemoteEvidence ? " · osservazioni Workbench non verificate" : "");
        var components = _viewModel.Components.SelectMany(c => c.Modules.Prepend(c)).ToArray();
        foreach (var (component, overview, label) in _labels)
        {
            overview.Visibility = mode.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            ((StackPanel)label.Parent).Visibility = visibility;
            if (!mode.IsVisible) continue;
            var sensors = mode.For(component, components);
            var current = sensors.FirstOrDefault(s => mode.IsCurrent(s.Reading));
            label.Text = current is not null ? ThermalSeries.Format(current.Reading?.Value) :
                sensors.Any(s => s.LastSuccessful is not null) ? "N/D · precedente" : "N/D";
            AutomationProperties.SetName(label, component.Model + " · " + label.Text);
            label.ToolTip = current is not null ? current.Statistics.Label :
                sensors.Count > 0 ? mode.Availability(sensors[0]) : MissingSensor(component);
        }
        if (!mode.IsVisible) return;
        var selected = _viewModel.SelectedComponent;
        selected = selected?.SelectedModule ?? selected;
        ThermalSelection.Text = selected is null ? "Seleziona un componente per vedere i sensori associati." :
            selected.Model + " · " + SelectionText(selected, mode, components);

        var ids = mode.Series.Select(s => s.Statistics.SensorId).ToHashSet();
        foreach (var id in _legend.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            Legend.Children.Remove((UIElement)_legend[id].Choice.Parent);
            _legend.Remove(id);
        }
        foreach (var sensor in mode.Series)
        {
            var id = sensor.Statistics.SensorId;
            if (!_legend.TryGetValue(id, out var item))
            {
                var choice = new CheckBox { IsChecked = _legend.Count < 4, VerticalAlignment = VerticalAlignment.Top };
                var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C6D9D4") };
                var row = new StackPanel { Margin = new(0, 0, 0, 6) };
                row.Children.Add(choice);
                row.Children.Add(detail);
                Legend.Children.Add(row);
                var color = ThermalChart.Color(mode.Series.ToList().IndexOf(sensor));
                choice.Foreground = color;
                choice.Checked += (_, _) => UpdateChart(mode);
                choice.Unchecked += (_, _) => UpdateChart(mode);
                _legend.Add(id, item = (choice, detail, color));
            }
            var owner = components.FirstOrDefault(c => mode.For(c, components).Contains(sensor));
            item.Choice.Content = $"{sensor.Statistics.Label} · {owner?.Model ?? "componente non associato"} · {id[..Math.Min(id.Length, 8)]}";
            item.Detail.Text = $"{ThermalSeries.Format(mode.IsCurrent(sensor.Reading) ? sensor.Reading?.Value : null)} · " +
                $"{mode.Availability(sensor)} · {sensor.Range}\n{sensor.Reading?.Source} · " +
                $"Ultima lettura: {ThermalSeries.Format(sensor.LastSuccessful?.Value)} · {sensor.LastSuccessful?.Timestamp.ToLocalTime().ToString("HH:mm:ss") ?? "N/D"}";
        }
        UpdateChart(mode);
    }

    private void UpdateChart(ThermalMode mode) => History.Show(mode.Series
        .Where(s => _legend.TryGetValue(s.Statistics.SensorId, out var item) && item.Choice.IsChecked == true)
        .Select(s => (s, _legend[s.Statistics.SensorId].Color)).ToArray(), mode.IntervalSeconds);

    private static string SelectionText(ComponentPresentation selected, ThermalMode mode, ComponentPresentation[] components)
    {
        var sensors = mode.For(selected, components);
        return sensors.Count == 0 ? MissingSensor(selected) : string.Join("\n", sensors.Select(s =>
            $"{s.Statistics.Label} · {ThermalSeries.Format(mode.IsCurrent(s.Reading) ? s.Reading?.Value : null)} · {mode.Availability(s)} · {s.Range} · {s.Reading?.Source} · {s.LastSuccessful?.Timestamp.ToLocalTime():HH:mm:ss}"));
    }

    private static string MissingSensor(ComponentPresentation component) =>
        component.Category is "Gpu" or "Storage" ? "N/D · nessun sensore associato" : "N/D · sensore non supportato";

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
