using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TechForge.Diagnostics.Center;

public interface ILocalInteraction
{
    bool ConfirmMonitoring(string scope);
    bool ConfirmSensorAccess(string scope) => ConfirmMonitoring(scope);
    bool ConfirmStorageAccess(string scope) => ConfirmSensorAccess(scope);
    Task ExportAsync(byte[] json);
}

public sealed partial class SensorRow : ObservableObject
{
    [ObservableProperty] private bool isGraphed;
    public required SensorReading Reading { get; set; }
    public SensorStatistics? Statistics { get; set; }
    public string HardwareLabel { get; private set; } = "";
    public void Update(SensorReading reading, SensorStatistics? statistics, string hardwareLabel)
    {
        Reading = reading; Statistics = statistics; HardwareLabel = hardwareLabel;
        foreach (var property in new[] { nameof(Reading), nameof(Statistics), nameof(Label), nameof(Category), nameof(Type), nameof(Unit), nameof(Current), nameof(Minimum), nameof(Maximum), nameof(Average), nameof(Samples), nameof(Availability), nameof(Explanation), nameof(Source), nameof(HardwareLabel), nameof(Timestamp) }) OnPropertyChanged(property);
    }
    public string Id => Reading.Id;
    public string Label => Reading.Label;
    public string Category => Reading.Category;
    public string Type => Reading.Type;
    public string Unit => Reading.Unit ?? "—";
    public string Current => Format(Reading.Value);
    public string Minimum => Format(Statistics?.Minimum);
    public string Maximum => Format(Statistics?.Maximum);
    public string Average => Format(Statistics?.Average);
    public string Samples => Statistics is null ? "—" : $"{Statistics.ValidSamples} / {Statistics.MissingSamples}";
    public string Availability => Reading.Availability switch { MeasurementAvailability.Available => "Disponibile", MeasurementAvailability.Missing => "Mancante", MeasurementAvailability.Invalid => "Non valido", MeasurementAvailability.AccessDenied => "Accesso negato", _ => "Non supportato" };
    public string Explanation => Reading.AvailabilityReason ?? (Reading.Origin == ValueOrigin.Reported ? "Dato riportato dal sistema/driver; non verificato indipendentemente." : Reading.Origin == ValueOrigin.Derived ? "Calcolo deterministico da contatori effettivamente letti." : "Lettura del provider; nessuna diagnosi di guasto.");
    public string Source => Reading.Source;
    public string HardwareId => Reading.HardwareId;
    public string Timestamp => Reading.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.CurrentCulture);
    private static string Format(double? value) => value?.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) ?? "—";
}
public sealed record InventoryBranch(string Label, IReadOnlyList<InventoryBranch> Children, string? HardwareId = null);
public sealed record SensorFilter(string Value, string Label);
public sealed record AccessProfileChoice(HardwareAccessProfile Value, string Label);

public sealed partial class DiagnosticCenterViewModel : ObservableObject, IDiagramContext
{
    private readonly DiagnosticEngine _engine;
    private readonly ILocalInteraction _interaction;
    private CancellationTokenSource? _active;
    private readonly Dictionary<string, SensorRow> _rows = [];
    private readonly HashSet<string> _graphed = [];
    private DiagnosticResult? _lastSensorResult;
    private DiagnosticResult? _lastResult;
    private DiagnosticResult? _inventory;
    private readonly SensorPresentationState _sensorPresentation = new();
    [ObservableProperty] private string inventoryNotice = "Inventario non ancora raccolto";
    private string? _hierarchyKey;
    public ObservableCollection<SensorRow> Sensors { get; } = [];
    public ThermalMode Thermal { get; }
    public DiagnosticSequence Sequence { get; } = new();
    public ObservableCollection<ComponentPresentation> Components { get; } = [];
    public ObservableCollection<SensorMetric> Metrics { get; } = [];
    [ObservableProperty] private ComponentPresentation? selectedComponent;
    public bool HasComponents => Components.Count > 0;
    public string ComputerSummary => HardwareDisplay.ComputerName(_inventory);
    public DeviceProductIdentity? ProductIdentity
    {
        get
        {
            string? Value(string label) => _inventory?.Observations.FirstOrDefault(observation =>
                observation.Label == label && observation.Availability == MeasurementAvailability.Available)?.Value?.ToString();
            return Value("Computer manufacturer") is { } manufacturer && Value("Computer model") is { } model
                ? new(manufacturer, model) : null;
        }
    }
    public bool HasInventory => _inventory?.Hardware.Count > 0;
    public string MemorySummary => Components.FirstOrDefault(c => c.Category == "Memory")?.Model ?? "";
    public string SystemSummary => string.Join(" · ", new[] { Components.FirstOrDefault(c => c.Category == "Cpu")?.Model, MemorySummary }.Where(s => !string.IsNullOrEmpty(s)));
    public IReadOnlyList<ComponentPresentation> ExternalComponents => Components.Where(c => c.Category is "Storage" or "Battery").ToArray();
    public IReadOnlyList<SensorMetric> OverviewMetrics => Metrics.Where(m => m.IsOverview).Take(8).ToArray();
    public IReadOnlyList<SensorMetric> SelectedMetrics => Metrics.Where(m => m.Category == SelectedComponent?.Category).ToArray();
    public IReadOnlyList<TelemetryGroup> SelectedTelemetryGroups => SelectedMetrics.GroupBy(m => m.DeviceId).Select(g => new TelemetryGroup("Telemetria · " + g.First().DeviceLabel, g.ToArray(), SelectedComponent?.Category != "Gpu")).ToArray();
    public string NextStep => HasInventory ? "Seleziona un componente nello schema per esaminarlo." : Storage?.Disks.Count > 0 ? "Dischi disponibili. Rileva il computer per aggiungere CPU, memoria e grafica." : "Rileva i componenti. Nessuna verifica attiva viene avviata.";
    partial void OnSelectedComponentChanged(ComponentPresentation? value)
    {
        OnPropertyChanged(nameof(SelectedMetrics)); OnPropertyChanged(nameof(SelectedTelemetryGroups));
        if (value is { IsStorage: true } && Storage is { } storage &&
            storage.Disks.FirstOrDefault(d => d.Id == value.Id) is { } disk && storage.SelectedDisk?.Id != disk.Id)
            storage.SelectedDisk = disk;
    }
    [RelayCommand] private void SelectComponent(ComponentPresentation component) => SelectedComponent = component;
    public void RefreshFreshness() { OnPropertyChanged(nameof(OverviewMetrics)); OnPropertyChanged(nameof(SelectedMetrics)); OnPropertyChanged(nameof(SelectedTelemetryGroups)); Storage?.RefreshFreshness(); foreach (var item in Components) item.RefreshFreshness(DateTimeOffset.UtcNow); }
    private void RefreshPresentation()
    {
        string? selected = SelectedComponent?.Id; string? module = SelectedComponent?.SelectedModule?.Id;
        Thermal.Invalidate();
        Components.Clear(); foreach (var item in ComponentProjector.CreateOverview(_inventory, _lastSensorResult, _sensorPresentation.Readings).Where(c => c.Category != "Storage" || Storage?.Disks.Count is not > 0).Concat(Storage?.ComponentSummaries ?? [])) { item.IsRunning |= IsBusy; Components.Add(item); }
        SelectedComponent = Components.FirstOrDefault(c => c.Id == selected) ?? Components.FirstOrDefault(c => c.Category == "Cpu") ?? Components.FirstOrDefault();
        if (SelectedComponent is not null) SelectedComponent.SelectedModule = SelectedComponent.Modules.FirstOrDefault(m => m.Id == module);
        Metrics.Clear(); foreach (var item in SensorMetric.Create(_sensorPresentation.Readings, _sensorPresentation.Hardware)) Metrics.Add(item);
        OnPropertyChanged(nameof(SystemSummary)); OnPropertyChanged(nameof(ExternalComponents)); OnPropertyChanged(nameof(OverviewMetrics)); OnPropertyChanged(nameof(SelectedMetrics)); OnPropertyChanged(nameof(SelectedTelemetryGroups)); OnPropertyChanged(nameof(HasInventory)); OnPropertyChanged(nameof(MemorySummary)); OnPropertyChanged(nameof(HasComponents)); OnPropertyChanged(nameof(ComputerSummary)); OnPropertyChanged(nameof(NextStep)); RefreshFreshness();
    }
    public ObservableCollection<InventoryBranch> Inventory { get; } = [];
    public IReadOnlyList<string> Categories { get; } = ["Tutte", .. DiagnosticInputs.Categories, "Firmware"];
    public IReadOnlyList<SensorFilter> SensorFilters { get; } = [new("Tutti", "Tutti"), new("Load", "Utilizzo"), new("Temperature", "Temperatura"), new("Clock", "Frequenza"), new("Data", "Memoria"), new("Power", "Potenza"), new("Fan", "Ventola")];
    public IReadOnlyList<string> SensorTypes { get; } = ["Tutti", .. DiagnosticInputs.Types];
    public IReadOnlyList<AccessProfileChoice> AccessProfiles { get; } = [new(HardwareAccessProfile.Standard, "Standard"), new(HardwareAccessProfile.AdvancedSensors, "Sensori avanzati"), new(HardwareAccessProfile.Professional, "Professional · bloccato")];
    [ObservableProperty] private HardwareAccessProfile accessProfile;
    [ObservableProperty] private string backendStatus = "Standard · nessuna raccolta eseguita";
    [ObservableProperty] private string backendDetails = "I requisiti sono visibili nel catalogo; nessun controllo di DLL o hardware viene eseguito all'avvio.";
    [ObservableProperty] private string? selectedHardwareId;
    public bool IsIdle => !AnyBusy;
    public string SelectedHardwareLabel => SelectedHardwareId is null ? "Tutto l'hardware nel filtro" : _lastSensorResult?.Hardware.FirstOrDefault(h => h.Id == SelectedHardwareId)?.Label ?? "Selezione hardware non più disponibile";
    [ObservableProperty] private string category = "Tutte";
    [ObservableProperty] private string sensorType = "Tutti";
    [ObservableProperty] private string search = "";
    [ObservableProperty] private string navigation = "Panoramica";
    [ObservableProperty] private string status = "Pronto. Nessuna raccolta eseguita.";
    [ObservableProperty] private string limitations = "Standard: letture Windows. Le letture GPU avanzate richiedono conferma locale. Accesso di basso livello bloccato.";
    [ObservableProperty] private string overview = "Premere Raccogli per leggere l’inventario e uno snapshot. Nessun dato hardware viene raccolto all’avvio.";
    [ObservableProperty] private string durationSeconds = "10";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MonitoringActionLabel))] private bool limitedMonitoring;
    public string MonitoringActionLabel => LimitedMonitoring ? "Avvia monitoraggio limitato" : "Avvia monitoraggio continuo";
    [ObservableProperty] private string intervalMilliseconds = "1000";
    [ObservableProperty] private string maxSamples = "600";
    [ObservableProperty] private string outputBudgetBytes = "1048576";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private IReadOnlyList<SensorStatistics> graphSeries = [];
    public bool IsHardware => Navigation == "Hardware";
    public StorageInspectorViewModel? Storage { get; }
    public bool IsStorage => Navigation == "Storage";
    public BenchmarkViewModel? Benchmark { get; }
    public bool IsBenchmark => Navigation == "Benchmark" && Benchmark is not null;
    public bool IsHardwareContext => !IsStorage && !IsBenchmark;
    public bool AnyBusy => Sequence.Busy || IsBusy || Storage?.IsBusy == true || Benchmark?.IsBusy == true;
    public bool IsOverview => Navigation == "Panoramica";
    public bool IsUpcoming => Navigation == "Benchmark" && Benchmark is null;
    public string UpcomingText => Navigation + ": modulo futuro, non disponibile in D01.";
    public string Scope => AccessProfile switch
    {
        HardwareAccessProfile.Standard => "Standard: letture Windows di CPU, memoria e temperatura storage se disponibile. Nessun driver aggiuntivo, elevazione o salvataggio automatico.",
        HardwareAccessProfile.AdvancedSensors => "Sensori avanzati: include Standard e letture GPU NVIDIA tramite driver già installato e DLL verificata. Conferma locale per ogni esecuzione; possibile risveglio GPU. Nessuna installazione o regolazione.",
        _ => "Professional bloccato: nessun percorso di basso livello con componenti fidati e compatibili è stato validato. Nessun accesso hardware verrà eseguito con questo profilo."
    };
    public DiagnosticCenterViewModel(DiagnosticEngine engine, ILocalInteraction interaction, StorageInspectorViewModel? storage = null, BenchmarkViewModel? benchmark = null, TimeProvider? thermalClock = null)
    {
        Thermal = new(thermalClock) { Collect = CollectThermalAsync };
        _engine = engine; _interaction = interaction; Storage = storage; Benchmark = benchmark; RefreshCatalog();
        Sequence.Changed += () =>
        {
            OnIsBusyChanged(IsBusy);
            Storage?.RefreshSequenceCommands();
        };
        if (Storage is not null) Storage.SequenceBusy = () => Sequence.Busy;
        if (Benchmark is not null) Benchmark.SequenceBusy = () => Sequence.Busy;
        if (Benchmark is not null) Benchmark.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(BenchmarkViewModel.IsBusy)) OnIsBusyChanged(IsBusy); };
        if (Storage is not null) Storage.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StorageInspectorViewModel.IsBusy)) OnIsBusyChanged(IsBusy); if (e.PropertyName is nameof(StorageInspectorViewModel.HealthText) or nameof(StorageInspectorViewModel.Summary)) RefreshPresentation(); };
    }
    partial void OnAccessProfileChanged(HardwareAccessProfile value)
    {
        Sequence.Stop(interrupted: true);
        _graphed.Clear(); SelectedHardwareId = null; RefreshRows(); RefreshInventory(); RefreshPresentation();
        OnPropertyChanged(nameof(Scope)); RefreshCatalog();
        OnIsBusyChanged(IsBusy);
        Status = "Profilo selezionato; nessun accesso hardware eseguito.";
    }
    partial void OnSelectedHardwareIdChanged(string? value) { RefreshRows(); OnPropertyChanged(nameof(SelectedHardwareLabel)); }
    public void SelectHardware(string? id) => SelectedHardwareId = id;
    [RelayCommand] private void ClearHardwareSelection() => SelectedHardwareId = null;
    partial void OnNavigationChanged(string value) { Thermal.Show(false); OnPropertyChanged(nameof(IsHardware)); OnPropertyChanged(nameof(IsOverview)); OnPropertyChanged(nameof(IsUpcoming)); OnPropertyChanged(nameof(UpcomingText)); OnPropertyChanged(nameof(IsStorage)); OnPropertyChanged(nameof(IsBenchmark)); OnPropertyChanged(nameof(IsHardwareContext)); }
    partial void OnCategoryChanged(string value) { RefreshRows(); RefreshInventory(); }
    partial void OnSensorTypeChanged(string value) => RefreshRows();
    partial void OnSearchChanged(string value) => RefreshRows();
    partial void OnIsBusyChanged(bool value)
    { foreach (var item in Components) item.IsRunning = Sequence.Current?.Disk?.Id == item.Id || Storage?.IsBusy == true && Storage.SelectedDisk?.Id == item.Id; OnPropertyChanged(nameof(AnyBusy)); OnPropertyChanged(nameof(IsIdle)); CollectCommand.NotifyCanExecuteChanged(); InventoryCommand.NotifyCanExecuteChanged(); AnalyzeComputerCommand.NotifyCanExecuteChanged(); SnapshotCommand.NotifyCanExecuteChanged(); StartMonitoringCommand.NotifyCanExecuteChanged(); ResetStatisticsCommand.NotifyCanExecuteChanged(); ExportCommand.NotifyCanExecuteChanged(); StopCommand.NotifyCanExecuteChanged(); }
    private bool CanStart() => !AnyBusy && AccessProfile != HardwareAccessProfile.Professional;
    private bool CanStop() => IsBusy;
    private bool CanExport() => !IsBusy && _lastResult is not null;
    [RelayCommand] private void Navigate(string target) => Navigation = target;
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task InventoryAsync()
    {
        if (AccessProfile == HardwareAccessProfile.Professional) { Status = "Professional bloccato; selezionare Standard per l'inventario Windows."; return; }
        await RunAsync(async token => Apply(await _engine.ExecuteAsync("hardware.inventory", DiagnosticJson.Element(new { }), cancellationToken: token)));
    }
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task AnalyzeComputerAsync()
    {
        var acquired = false;
        await RunAsync(async token =>
        {
            var result = await _engine.ExecuteAsync("hardware.inventory", DiagnosticJson.Element(new { }), cancellationToken: token);
            Apply(result);
            acquired = !token.IsCancellationRequested && result.State is CompletionState.Completed or CompletionState.Partial;
        });
        if (acquired && Storage is { } storage && storage.EnumerateCommand.CanExecute(null))
            await storage.EnumerateCommand.ExecuteAsync(null);
    }
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task CollectAsync() => await RunAsync(async token =>
    {
        _engine.Registry.Get("hardware.sensors.snapshot").Validate(SnapshotInput());
        Apply(await _engine.ExecuteAsync("hardware.inventory", DiagnosticJson.Element(new { }), cancellationToken: token));
        if (!token.IsCancellationRequested) await ReadSnapshotAsync(token);
    });
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task SnapshotAsync() => await RunAsync(ReadSnapshotAsync);
    private async Task ReadSnapshotAsync(CancellationToken token)
    {
        var input = SnapshotInput();
        _engine.Registry.Get("hardware.sensors.snapshot").Validate(input);
        MonitoringApproval? approval = null;
        if (AccessProfile != HardwareAccessProfile.Standard)
        {
            if (!_interaction.ConfirmSensorAccess(Scope + " Categoria: " + Category + ". Tipo: " + SensorType + ". " + SelectedHardwareLabel + ". Eseguire uno snapshot locale?")) { Status = "Accesso sensori annullato prima della raccolta."; return; }
            approval = _engine.ApproveSensorAccess("hardware.sensors.snapshot", input);
        }
        Apply(await _engine.ExecuteAsync("hardware.sensors.snapshot", input, approval, cancellationToken: token));
    }
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartMonitoringAsync()
    {
        try
        {
            var parameters = new Dictionary<string, object?>
            {
                ["accessProfile"] = AccessProfile.ToString(),
                ["hardwareCategory"] = Category is "Tutte" or "Firmware" ? null : Category,
                ["sensorType"] = SensorType == "Tutti" ? null : SensorType,
                ["hardwareIds"] = SelectedHardwareId is null ? Array.Empty<string>() : new[] { SelectedHardwareId },
                ["sensorIds"] = _graphed.Order(StringComparer.Ordinal).ToArray(),
                ["intervalMilliseconds"] = int.Parse(IntervalMilliseconds)
            };
            if (LimitedMonitoring)
            {
                parameters["durationSeconds"] = int.Parse(DurationSeconds);
                parameters["maxSamples"] = int.Parse(MaxSamples);
                parameters["outputBudgetBytes"] = int.Parse(OutputBudgetBytes);
            }
            var input = WithoutNulls(DiagnosticJson.Element(parameters));
            string tool = LimitedMonitoring ? "hardware.sensors.monitor" : "hardware.sensors.live";
            _engine.Registry.Get(tool).Validate(input);
            string duration = LimitedMonitoring ? DurationSeconds + " s" : "fino a Ferma, interruzione o chiusura dell’app; ultimi 300 punti per sensore";
            var scope = $"{Scope} Monitoraggio locale: {duration}, intervallo {IntervalMilliseconds} ms, Categoria {Category}; tipo {SensorType}; hardware {SelectedHardwareLabel}. Sensori selezionati: {_graphed.Count} (zero = tutti nel filtro). Nessun carico artificiale. Avviare?";
            if (!_interaction.ConfirmMonitoring(scope)) return;
            var approval = _engine.ApproveMonitoring(tool, input);
            await RunAsync(async token => Apply(await _engine.ExecuteAsync(tool, input, approval,
                new OrderedProgress(Apply), token)));
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        { Status = "Parametri non validi: intervallo 500–10000 ms. Per la sessione limitata: durata 1–300 s, campioni 1–600, budget 16384–2097152 byte. Scegliere una categoria sensori valida."; }
    }
    private JsonElement SnapshotInput() => WithoutNulls(DiagnosticJson.Element(new { accessProfile = AccessProfile.ToString(), hardwareCategory = Category is "Tutte" or "Firmware" ? null : Category,
        sensorType = SensorType == "Tutti" ? null : SensorType, hardwareIds = SelectedHardwareId is null ? Array.Empty<string>() : [SelectedHardwareId] }));
    private static JsonElement WithoutNulls(JsonElement input) => DiagnosticJson.Element(input.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null).ToDictionary(p => p.Name, p => p.Value));
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; Status = "Raccolta in corso…";
        using var cancellation = new CancellationTokenSource(); _active = cancellation;
        try { await action(cancellation.Token); }
        catch (Exception ex) { Status = OperatorMessage.For(ex); Limitations = ex.ToString(); }
        finally { _active = null; IsBusy = false; }
    }
    [RelayCommand(CanExecute = nameof(CanStop))] private void Stop() => _active?.Cancel();
    private async Task CollectThermalAsync(int interval, IProgress<DiagnosticResult> progress, CancellationToken token)
    {
        if (!CanStart()) { Thermal.Status = "Autorizzazione o profilo non disponibile"; return; }
        var input = DiagnosticJson.Element(new
        {
            accessProfile = AccessProfile.ToString(), sensorType = "Temperature",
            intervalMilliseconds = interval * 1000
        });
        if (!_interaction.ConfirmMonitoring($"{Scope} Temperature fino a Interrompi o alla chiusura dell’app, ogni {interval} s. Storico limitato agli ultimi 300 campioni per sensore. Avviare?"))
            return;
        token.ThrowIfCancellationRequested();
        var approval = _engine.ApproveMonitoring(LiveSensorsTool.Id, input);
        await RunAsync(async active =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(active, token);
            progress.Report(await _engine.ExecuteAsync(LiveSensorsTool.Id, input, approval, progress, linked.Token));
        });
    }

    public async Task StopAndWaitAsync()
    {
        Sequence.Stop(interrupted: true);
        Thermal.Stop();
        _active?.Cancel();
        if (Storage is not null) await Storage.StopAndWaitAsync();
        if (Benchmark is not null) await Benchmark.StopAndWaitAsync();
        while (IsBusy || Sequence.Busy) await Task.Delay(50);
    }
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void ResetStatistics()
    {
        if (_lastSensorResult is not null) _lastSensorResult = _lastSensorResult with { Statistics = [] };
        RefreshRows(); Status = "Statistiche visualizzate azzerate. Il risultato originale esportabile è conservato.";
    }
    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        if (_lastResult is null) return;
        try { await _interaction.ExportAsync(DiagnosticJson.Serialize(_lastResult, 2097152)); Status = "Esportazione JSON conclusa o annullata."; }
        catch (Exception ex) { Status = "Esportazione non riuscita: " + ex.GetType().Name; }
    }
    private void Apply(DiagnosticResult result)
    {
        _lastResult = result;
        if (result.ToolId == "hardware.inventory")
        {
            if (result.Observations.Count > 0 && (result.State == CompletionState.Completed || _inventory is null))
            { _inventory = result; InventoryNotice = "Inventario " + result.CompletedAt.ToLocalTime().ToString("dd/MM HH:mm") + (result.State == CompletionState.Completed ? "" : " · parziale"); }
            else InventoryNotice = _inventory is null ? "Inventario non disponibile: ripetere la rilevazione" : "Inventario precedente conservato · ultima rilevazione incompleta";
            RefreshInventory();
        }
        else if (result.ToolId.StartsWith("hardware.sensors.", StringComparison.Ordinal))
        {
            _sensorPresentation.Observe(result);
            if (result.Sensors.Count > 0 || _lastSensorResult is null) _lastSensorResult = result;
            RefreshRows(); RefreshInventory();
        }
        Status = result.State switch { CompletionState.Completed => "Raccolta completata", CompletionState.Partial => "Dati parziali", CompletionState.Cancelled => "Annullato; dati parziali conservati", CompletionState.TimedOut => "Tempo massimo raggiunto", CompletionState.Rejected => "Richiesta rifiutata", _ => "Raccolta non riuscita" };
        Limitations = string.Join(Environment.NewLine, result.Limitations.Concat(result.Errors).Concat(result.Warnings));
        var capabilities = result.BackendCapabilities ?? [];
        BackendStatus = $"{ProfileLabel(result.AccessProfile)} · {(result.EffectivePrivilege == PrivilegeCategory.Elevated ? "processo già elevato" : "processo utente")}" +
            (capabilities.Count > 0 ? " · " + string.Join("; ", capabilities.Where(c => c.Availability is BackendAvailability.Available or BackendAvailability.PartiallyAvailable).Select(c => c.DisplayName)) : "");
        if (capabilities.Count > 0) BackendDetails = string.Join(Environment.NewLine, capabilities.Select(c => c.DisplayName + ": " + c.Reason));
        Overview = BuildOverview(); RefreshPresentation(); ExportCommand.NotifyCanExecuteChanged();
    }
    private string BuildOverview()
    {
        var lines = new List<string>();
        foreach (var categoryName in new[] { "Cpu", "Gpu", "Memory", "Storage" })
        {
            var observations = _inventory?.Observations.Where(o => o.Category == categoryName && (o.Label.Contains("Model", StringComparison.OrdinalIgnoreCase) || o.Label.Contains("capacity", StringComparison.OrdinalIgnoreCase) || o.Label.Contains("memory", StringComparison.OrdinalIgnoreCase) || o.Label.Contains("load", StringComparison.OrdinalIgnoreCase))).Take(8) ?? [];
            lines.Add(categoryName + ": " + (observations.Any() ? string.Join("; ", observations.Select(o => o.Label + " = " + (o.Value?.ToString() ?? "non disponibile") + " " + o.Unit)) : "non raccolto / non disponibile"));
        }
        foreach (var type in new[] { "Temperature", "Load" })
        {
            var readings = _lastSensorResult?.Sensors.Where(s => s.Type == type).Take(8) ?? [];
            lines.Add(type + ": " + (readings.Any() ? string.Join("; ", readings.Select(s => s.Label + " = " + (s.Value?.ToString("0.##") ?? "non disponibile") + " " + s.Unit)) : "non disponibile nel profilo sensori attuale"));
        }
        lines.Add(BackendStatus + ". Nessuna verifica di guasti da sola temperatura o assenza di sensori.");
        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }
    private void RefreshInventory()
    {
        string key = Category + ":" + _inventory?.ExecutionId + ":" + string.Join(";", _lastSensorResult?.Hardware.Select(h => h.Id + h.ParentId + h.Label) ?? []);
        if (key == _hierarchyKey) return; _hierarchyKey = key;
        Inventory.Clear();
        if (_inventory is not null)
        foreach (var group in _inventory.Hardware.Where(h => Category == "Tutte" || h.Category == Category).GroupBy(h => h.Category))
            Inventory.Add(new(group.Key, group.Select(h => new InventoryBranch(h.Label,
                _inventory.Observations.Where(o => o.HardwareId == h.Id).Select(o => new InventoryBranch(o.Label + ": " + (o.Value?.ToString() ?? "non disponibile") + " " + o.Unit, [])).ToArray())).ToArray()));
        if (_lastSensorResult is not null)
        {
            var nodes = _lastSensorResult.Hardware;
            foreach (var root in nodes.Where(n => n.ParentId is null && (Category == "Tutte" || n.Category == Category)))
                Inventory.Add(Branch(root, new HashSet<string>(), 0));
            InventoryBranch Branch(HardwareNode node, HashSet<string> visited, int depth)
            {
                if (depth >= 8 || !visited.Add(node.Id)) return new(node.Label, [], node.Id);
                var children = nodes.Where(n => n.ParentId == node.Id).Select(n => Branch(n, new HashSet<string>(visited), depth + 1)).ToList();
                children.AddRange(_lastSensorResult.Sensors.Where(s => s.HardwareId == node.Id).GroupBy(s => s.Type)
                    .Select(g => new InventoryBranch(g.Key + $" · {g.Count()} sensori", [], node.Id)));
                return new(node.Label, children, node.Id);
            }
        }
    }
    private void RefreshRows()
    {
        if (_lastSensorResult is null) { Sensors.Clear(); GraphSeries = []; return; }
        var current = _sensorPresentation.Readings.Select(s => s.Id).ToHashSet();
        foreach (var expired in _rows.Keys.Where(k => !current.Contains(k)).ToArray()) _rows.Remove(expired);
        var visible = new List<SensorRow>();
        foreach (var reading in _sensorPresentation.Readings.Where(s => (Category == "Tutte" || s.Category == Category) &&
            IsWithinSelectedHardware(s.HardwareId) && (SensorType == "Tutti" || s.Type == SensorType) && (s.Label.Contains(Search, StringComparison.OrdinalIgnoreCase) || s.Type.Contains(Search, StringComparison.OrdinalIgnoreCase))))
        {
            if (!_rows.TryGetValue(reading.Id, out var row))
            {
            row = new SensorRow { Reading = reading, IsGraphed = _graphed.Contains(reading.Id) };
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SensorRow.IsGraphed)) return;
                if (row.IsGraphed && !_graphed.Contains(row.Id) && _graphed.Count >= 32) { row.IsGraphed = false; Status = "Selezione limitata a 32 sensori; grafici limitati ai primi 8."; return; }
                if (row.IsGraphed) _graphed.Add(row.Id); else _graphed.Remove(row.Id); RefreshGraph();
            };
            _rows[row.Id] = row;
            }
            var hardware = _sensorPresentation.Hardware.FirstOrDefault(h => h.Id == reading.HardwareId);
            var parent = _sensorPresentation.Hardware.FirstOrDefault(h => h.Id == hardware?.ParentId);
            row.Update(reading, _lastSensorResult.Statistics.FirstOrDefault(s => s.SensorId == reading.Id), parent is null ? hardware?.Label ?? reading.Category : parent.Label + " / " + hardware!.Label);
            visible.Add(row);
        }
        foreach (var row in Sensors.Where(r => !visible.Contains(r)).ToArray()) Sensors.Remove(row);
        for (int i = 0; i < visible.Count; i++)
        { int existing = Sensors.IndexOf(visible[i]); if (existing < 0) Sensors.Insert(i, visible[i]); else if (existing != i) Sensors.Move(existing, i); }
        RefreshGraph();
    }
    private void RefreshGraph() => GraphSeries = _lastSensorResult?.Statistics.Where(s => _graphed.Contains(s.SensorId)).Take(8).ToArray() ?? [];
    private bool IsWithinSelectedHardware(string id)
    {
        if (SelectedHardwareId is null) return true;
        for (int depth = 0; depth < 8; depth++)
        {
            if (id == SelectedHardwareId) return true;
            var parent = _sensorPresentation.Hardware.FirstOrDefault(h => h.Id == id)?.ParentId;
            if (parent is null) return false; id = parent;
        }
        return false;
    }
    private static string ProfileLabel(HardwareAccessProfile profile) => profile switch { HardwareAccessProfile.Standard => "Standard", HardwareAccessProfile.AdvancedSensors => "Sensori avanzati", _ => "Professional bloccato" };
    private void RefreshCatalog()
    {
        var capabilities = _engine.Registry.Descriptors.FirstOrDefault(d => d.Id == "hardware.sensors.snapshot")?.BackendCapabilities ?? [];
        BackendStatus = ProfileLabel(AccessProfile) + " · nessuna nuova raccolta eseguita";
        if (capabilities.Count > 0) BackendDetails = string.Join(Environment.NewLine, capabilities.Select(c => c.DisplayName + ": " + c.Reason));
    }

    // Deliver progress before final completion; asynchronous Post can otherwise overwrite final state
    // or mutate rows after cancellation/reset. WPF Send marshals to its dispatcher without blocking it.
    private sealed class OrderedProgress(Action<DiagnosticResult> apply) : IProgress<DiagnosticResult>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current;
        public void Report(DiagnosticResult value)
        {
            if (_context is null || ReferenceEquals(_context, SynchronizationContext.Current)) apply(value);
            else _context.Send(_ => apply(value), null);
        }
    }
}
