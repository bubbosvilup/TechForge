using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TechForge.Diagnostics.Center;

public sealed partial class StorageInspectorViewModel(DiagnosticEngine engine, ILocalInteraction interaction, IExecutionEnvironment? environment = null) : ObservableObject
{
    private readonly IExecutionEnvironment _environment = environment ?? new WindowsExecutionEnvironment();
    private CancellationTokenSource? _active;
    private DiagnosticResult? _lastResult;
    private StorageInspection? _inspection;
    private readonly Dictionary<string, StorageInspection> _reports = [];
    private readonly Dictionary<Guid, StorageInspection> _previousWarnings = [];
    public ObservableCollection<DiskPresentation> DiskCards { get; } = [];
    public ObservableCollection<VolumePresentation> VolumeCards { get; } = [];
    [ObservableProperty] private DiskPresentation? selectedCard;
    partial void OnSelectedCardChanged(DiskPresentation? value) { if (SelectedDisk?.Id != value?.Evidence.Id) SelectedDisk = value?.Evidence; }
    public string PrivilegeGuidance => _environment.EffectivePrivilege == PrivilegeCategory.Elevated
        ? "Processo amministratore. La lettura diretta richiede comunque conferma locale per il disco selezionato."
        : "Processo utente. SMART ATA richiede accesso amministrativo al dispositivo: salva il lavoro, chiudi e avvia il Centro diagnostico con Esegui come amministratore. Nessuna elevazione automatica; letture senza scrittura o self-test, possibile risveglio del disco.";
    public bool HasAta => _inspection?.AtaAttributes.Count > 0;
    public bool HasNvme => _inspection?.NvmeHealthRawHex is not null;
    public bool HasFields => _inspection?.Fields.Count > 0;
    public string Temperature => FieldValue("nvme.temperature", "ata.temperature", "windows.Temperature");
    public string PowerOnHours => FieldValue("nvme.powerOnHours", "ata.powerOnHours", "windows.PowerOnHours");
    public string PowerCycles => FieldValue("nvme.powerCycles", "ata.powerCycles");
    public string Wear => FieldValue("nvme.percentageUsed", "windows.Wear");
    public string HealthText => _inspection?.OverallHealth switch { StorageHealth.Good => "✓ Nessuna criticità negli indicatori verificati", StorageHealth.Attention => "⚠ Attenzione", StorageHealth.Critical => "✖ Criticità", _ => "○ Non verificato / evidenza incompleta" };
    public string HealthColor => _inspection?.OverallHealth switch { StorageHealth.Good => "#80D6AB", StorageHealth.Attention => "#F6BD69", StorageHealth.Critical => "#FF8383", _ => "#B2BFCC" };
    public string ProtocolMessage => _inspection?.ProtocolReason ?? "SMART non raccolto. Identificazione e stato Windows non verificano l’integrità del disco.";
    public string Freshness => _inspection is null ? "Nessuna analisi" : "Osservazione: " + _inspection.ObservedAt.ToLocalTime().ToString("dd/MM HH:mm:ss") + (DateTimeOffset.UtcNow - _inspection.ObservedAt > TimeSpan.FromMinutes(5) ? " · osservazione precedente, aggiornare" : "") + " · copertura SMART limitata; prestazioni e filesystem non verificati";
    public void RefreshFreshness() => OnPropertyChanged(nameof(Freshness));
    private string FieldValue(params string[] ids)
    {
        foreach (var id in ids) if (_inspection?.Fields.FirstOrDefault(f => f.Id == id && f.Availability == MeasurementAvailability.Available && f.Value is not null) is { } field) return (double.TryParse(field.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) : field.Value) + (field.Unit switch { "hours" => " h", "count" => " cicli", "% used (not remaining life)" or "% used estimate" => " % usato", null => "", _ => " " + field.Unit });
        return "—";
    }
    public IReadOnlyList<ComponentPresentation> ComponentSummaries => Disks.Select(d =>
    {
        _reports.TryGetValue(d.Id, out var report);
        var historical = d.ContinuityId is { } continuity && d.IdentityStatus == "Matched"
            ? _previousWarnings.GetValueOrDefault(continuity) : null;
        var health = report?.OverallHealth ?? StorageHealth.Unknown;
        if (historical is { OverallHealth: StorageHealth.Attention or StorageHealth.Critical } && (int)historical.OverallHealth > (int)health)
            health = historical.OverallHealth;
        var temperature = report?.Fields.FirstOrDefault(f => f.Id is "nvme.temperature" or "ata.temperature" or "windows.Temperature" && f.Availability == MeasurementAvailability.Available && f.Value is not null);
        string? temperatureText = temperature?.Value is { } value ? "Temperatura: " + value + (temperature.Unit is null ? "" : " " + temperature.Unit) : null;
        var volumes = d.Partitions.SelectMany(p => p.Volumes).DistinctBy(v => v.Id).ToArray();
        var shared = Disks.Where(disk => disk.Id != d.Id).SelectMany(disk => disk.Partitions)
            .SelectMany(p => p.Volumes).Select(v => v.Id).ToHashSet();
        var model = new ComponentPresentation { Id = d.Id, Category = "Storage", Model = HardwareDisplay.DiskName(d.Model), OriginalIdentifier = d.Model, CapacityText = HardwareDisplay.Capacity(d.CapacityBytes),
            Volumes = volumes.Where(v => !shared.Contains(v.Id)).Select(v => new VolumePresentation(v)).ToArray(),
            VolumeLetters = string.Join(" ", volumes.Select(v => v.DriveLetter).OfType<string>()),
            MediaLabel = d.MediaType.StartsWith("HDD") ? "HDD" : d.MediaType.StartsWith("SSD") || d.MediaType.StartsWith("Solid state") ? d.Interface + " SSD" : "Supporto non determinato",
            DiagramIllustration = d.MediaType.StartsWith("HDD") ? "Hdd" : d.Interface == "NVMe" ? "Nvme" :
                d.Interface == "SATA" && d.MediaType.StartsWith("SSD") ? "SataSsd" : "Storage",
            Measurements = [new("Capacità", HardwareDisplay.Capacity(d.CapacityBytes)), new("Interfaccia", d.Interface), new("Firmware", d.Firmware ?? "—"),
                .. (report?.Fields.Where(f => f.Availability == MeasurementAvailability.Available)
                    .Take(8).Select(f => new KeyMeasurement(f.Label, $"{f.Value} {f.Unit}")) ?? [])],
            Essentials = new[] { d.Interface, temperatureText }.OfType<string>().ToArray(), Evidence = [],
            ObservedAt = report?.ObservedAt ?? _lastResult?.CompletedAt ?? DateTimeOffset.UtcNow,
            Health = health switch { StorageHealth.Good => ComponentHealth.ClearWithinScope, StorageHealth.Attention => ComponentHealth.Attention, StorageHealth.Critical => ComponentHealth.Critical, _ => ComponentHealth.Unverified },
            Scope = report is null ? "Identificazione Windows; SMART non raccolto." : "Indicatori SMART/Windows raccolti; integrità completa non verificata.",
            Findings = [.. (report?.Findings.Select(f => f.Explanation) ?? []),
                .. (historical?.Findings.Where(f => f.Severity is StorageHealth.Attention or StorageHealth.Critical)
                    .Select(f => "Riscontro precedente: " + f.Explanation) ?? [])],
            IsRunning = IsBusy && SelectedDisk?.Id == d.Id };
        return model;
    }).ToArray();
    private void NotifyDetails() { foreach (var name in new[] { nameof(HasAta), nameof(HasNvme), nameof(HasFields), nameof(Temperature), nameof(PowerOnHours), nameof(PowerCycles), nameof(Wear), nameof(HealthText), nameof(HealthColor), nameof(ProtocolMessage), nameof(Freshness) }) OnPropertyChanged(name); }
    public ObservableCollection<StorageDisk> Disks { get; } = [];
    public ObservableCollection<StorageField> Fields { get; } = [];
    public ObservableCollection<AtaSmartAttribute> AtaAttributes { get; } = [];
    public ObservableCollection<StorageFinding> Findings { get; } = [];
    [ObservableProperty] private StorageDisk? selectedDisk;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private string summary = "Nessuna raccolta eseguita. Premere Rileva dischi per leggere i metadati Windows.";
    [ObservableProperty] private string status = "Storage pronto · Standard Windows";
    [ObservableProperty] private string availability = "Le letture di protocollo richiedono una conferma locale per questo disco. Nessun avvio automatico, scrittura, self-test o benchmark.";
    [ObservableProperty] private string volumes = "Volumi non raccolti.";
    [ObservableProperty] private string rawNvme = "Nessun log NVMe raccolto.";
    public bool IsIdle => !IsBusy;
    public string Scope => "Standard: metadati, associazioni e contatori riportati da Windows. SMART/NVMe: accesso diretto opzionale con conferma locale; può risvegliare il disco. USB/RAID/Storage Spaces non supportati per accesso diretto.";
    private bool CanStart() => !IsBusy && SequenceBusy?.Invoke() != true;
    private bool CanInspect() => CanStart() && SelectedDisk is not null;
    private bool CanReadSmart() => CanInspect() && SelectedDisk!.NativeQueryStatus != "Unsupported";
    private bool CanAnalyze() => CanStart() && _inspection is not null && SelectedDisk?.Id == _inspection.Disk.Id;
    private bool CanExport() => !IsBusy && _lastResult is not null;
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIdle)); EnumerateCommand.NotifyCanExecuteChanged(); InspectCommand.NotifyCanExecuteChanged();
        AnalyzeDiskCommand.NotifyCanExecuteChanged(); ReadSmartCommand.NotifyCanExecuteChanged(); AnalyzeCommand.NotifyCanExecuteChanged(); ExportCommand.NotifyCanExecuteChanged();
    }
    partial void OnSelectedDiskChanged(StorageDisk? value)
    {
        Availability = value?.NativeQueryReason ?? "Nessun disco selezionato; nessun controllo di protocollo eseguito.";
        _inspection = value is not null && _reports.TryGetValue(value.Id, out var saved) ? saved : null;
        Fields.Clear(); AtaAttributes.Clear(); Findings.Clear();
        if (_inspection is not null) { RefreshTables(); foreach (var finding in _inspection.Findings) Findings.Add(finding); }
        RawNvme = _inspection?.NvmeHealthRawHex ?? "Nessun log NVMe per la selezione corrente.";
        Summary = value is null ? "Nessun disco selezionato." : $"{HardwareDisplay.Capacity(value.CapacityBytes)} · {value.Interface}\nFirmware {value.Firmware ?? "—"} · stato Windows: {HardwareDisplay.WindowsHealth(value.WindowsHealth)}";
        VolumeCards.Clear();
        foreach (var volume in value?.Partitions.SelectMany(p => p.Volumes).DistinctBy(v => v.Id) ?? []) VolumeCards.Add(new(volume));
        Volumes = "Rappresentazione logica delle capacità Windows; offset e disposizione fisica non stabiliti.";
        var card = DiskCards.FirstOrDefault(c => c.Evidence.Id == value?.Id);
        if (SelectedCard != card) SelectedCard = card;
        NotifyDetails();
        OnIsBusyChanged(IsBusy);
    }
    partial void OnSearchChanged(string value) => RefreshTables();
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task EnumerateAsync() => RunAsync(async token => { await EnumerateForSequenceAsync(token); });
    internal Guid? SequenceSnapshot { get; private set; }
    internal Func<bool>? SequenceBusy { get; set; }
    internal bool CanRunDirect(StorageDisk disk) => disk.NativeQueryStatus != "Unsupported" &&
        (disk.Protocol != StorageProtocol.Ata || _environment.EffectivePrivilege == PrivilegeCategory.Elevated);
    internal void RefreshSequenceCommands() => OnIsBusyChanged(IsBusy);

    internal Task<DiagnosticResult> ReadForSequenceAsync(string operation, string id, MonitoringApproval? approval,
        CancellationToken token) => ApplyForSequenceAsync(operation, id, approval, token);

    private async Task<DiagnosticResult> ApplyForSequenceAsync(string operation, string id, MonitoringApproval? approval, CancellationToken token)
    {
        var result = await engine.ExecuteAsync(operation, DiagnosticJson.Element(new { diskId = id }), approval, cancellationToken: token);
        Apply(result, preserveSelection: true);
        return result;
    }

    internal async Task<DiagnosticResult> EnumerateForSequenceAsync(CancellationToken token)
    {
        SequenceSnapshot = null;
        var result = await engine.ExecuteAsync("storage.enumerate", DiagnosticJson.Element(new { }), cancellationToken: token);
        Apply(result);
        if (result.Storage is not null)
        {
            SequenceSnapshot = result.ExecutionId;
            foreach (var report in _reports.Values.Where(report => report.Disk.ContinuityId is not null &&
                report.OverallHealth is StorageHealth.Attention or StorageHealth.Critical))
                _previousWarnings[report.Disk.ContinuityId!.Value] = report;
            var retained = result.Storage.Disks.Where(d => d.ContinuityId is not null && d.IdentityStatus == "Matched")
                .Select(d => d.ContinuityId!.Value).ToHashSet();
            foreach (var removed in _previousWarnings.Keys.Where(id => !retained.Contains(id)).ToArray())
                _previousWarnings.Remove(removed);
            SelectedDisk = null; _reports.Clear(); Disks.Clear(); DiskCards.Clear(); foreach (var disk in result.Storage.Disks) { Disks.Add(disk); DiskCards.Add(new(disk)); }
            SelectedDisk = Disks.FirstOrDefault();
            if (SelectedDisk is null) Summary = "Nessun disco enumerabile dal provider Windows. Nessun altro trasporto tentato.";
        }
        return result;
    }
    [RelayCommand(CanExecute = nameof(CanInspect))]
    private Task AnalyzeDiskAsync()
    {
        if (SelectedDisk is not { } selected) return Task.CompletedTask;
        bool privileged = _environment.EffectivePrivilege == PrivilegeCategory.Elevated;
        bool direct = selected.NativeQueryStatus != "Unsupported" && (selected.Protocol != StorageProtocol.Ata || privileged);
        var input = DiagnosticJson.Element(new { diskId = selected.Id });
        MonitoringApproval? approval = null;
        string tool = direct ? "storage.smart.read" : "storage.inspect";
        if (direct)
        {
            if (!interaction.ConfirmStorageAccess($"Analizza {selected.Model} · {HardwareDisplay.Capacity(selected.CapacityBytes)} · {selected.Interface}\nLetture Windows e SMART per questo solo disco. Possibile risveglio. Nessuna scrittura, self-test o cambio impostazioni.\n{PrivilegeGuidance}\nProcedere?")) { Status = "Autorizzazione annullata; nessuna raccolta."; return Task.CompletedTask; }
            approval = engine.ApproveOperation(tool, input);
        }
        return RunAsync(async token =>
        {
            Apply(await engine.ExecuteAsync(tool, input, approval, cancellationToken: token));
            if (!direct && selected.Protocol == StorageProtocol.Ata && !privileged) Status = "Letture Windows completate. Per SMART ATA avvia manualmente come amministratore.";
        });
    }
    [RelayCommand(CanExecute = nameof(CanInspect))]
    private Task InspectAsync() => ReadAsync(false);
    [RelayCommand(CanExecute = nameof(CanReadSmart))]
    private Task ReadSmartAsync() => ReadAsync(true);
    private Task ReadAsync(bool direct)
    {
        if (SelectedDisk is null) return Task.CompletedTask;
        if (direct && SelectedDisk.NativeQueryStatus == "Unsupported") { Status = SelectedDisk.NativeQueryReason; return Task.CompletedTask; }
        var selected = SelectedDisk; string tool = direct ? "storage.smart.read" : "storage.inspect";
        var input = DiagnosticJson.Element(new { diskId = selected.Id }); MonitoringApproval? approval = null;
        if (direct)
        {
            if (!interaction.ConfirmStorageAccess($"{PrivilegeGuidance}\nDisco: {selected.Model}\nCapacità: {HardwareDisplay.Capacity(selected.CapacityBytes)} · Interfaccia: {selected.Interface}\nOperazione: storage.smart.read. NVMe: log salute globale controller 02h. SATA: IDENTIFY + SMART READ DATA/THRESHOLDS, senza attivare SMART. Handle ATA con diritti lettura/scrittura richiesti da Windows, comunemente negati senza elevazione; nessuna elevazione automatica. Può risvegliare il disco. Nessun fallback USB/RAID o comando di modifica. Eseguire questa sola lettura?"))
            { Status = "Lettura diretta annullata prima di qualsiasi raccolta."; return Task.CompletedTask; }
            approval = engine.ApproveOperation(tool, input);
        }
        return RunAsync(async token => Apply(await engine.ExecuteAsync(tool, input, approval, cancellationToken: token)));
    }
    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private Task AnalyzeAsync() => RunAsync(async token => Apply(await engine.ExecuteAsync("storage.health.analyze", DiagnosticJson.Element(new { diskId = SelectedDisk!.Id }), cancellationToken: token)));
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (!CanStart()) return;
        IsBusy = true; Status = "Raccolta storage in corso…";
        using var cts = new CancellationTokenSource(); _active = cts;
        try { await action(cts.Token); }
        catch (Exception ex) { Status = OperatorMessage.For(ex); Availability = ex.ToString(); }
        finally { _active = null; IsBusy = false; }
    }
    [RelayCommand] private void Stop() => _active?.Cancel();
    public async Task StopAndWaitAsync() { _active?.Cancel(); while (IsBusy) await Task.Delay(50); }
    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        try { if (_lastResult is not null) await interaction.ExportAsync(DiagnosticJson.Serialize(_lastResult, 1048576)); }
        catch (Exception ex) { Status = "Esportazione non riuscita: " + ex.GetType().Name; }
    }
    private void Apply(DiagnosticResult result, bool preserveSelection = false)
    {
        _lastResult = result;
        Status = result.State switch { CompletionState.Completed => "Raccolta completata", CompletionState.Cancelled => "Annullato", CompletionState.Partial => "Dati parziali", CompletionState.Rejected => "Richiesta rifiutata", CompletionState.TimedOut => "Tempo massimo raggiunto", _ => "Storage non disponibile" };
        Availability = string.Join(Environment.NewLine, result.Errors.Concat(result.Warnings).Concat(result.Storage?.Limitations ?? []));
        if (result.Storage?.Inspection is not { } report) return;
        if (_reports.TryGetValue(report.Disk.Id, out var previous))
        {
            var retained = previous.Findings.Where(f => f.Severity is StorageHealth.Attention or StorageHealth.Critical).ToArray();
            var combined = report.Findings.Concat(retained).DistinctBy(f => (f.Id, string.Join(";", f.EvidenceReferences))).ToArray();
            var worst = combined.Select(f => f.Severity).Append(report.OverallHealth).Max();
            report = report with { OverallHealth = worst, Findings = combined };
        }
        _reports[report.Disk.Id] = report;
        if (preserveSelection && SelectedDisk?.Id != report.Disk.Id)
        {
            if (DiskCards.FirstOrDefault(c => c.Evidence.Id == report.Disk.Id) is { } updated)
                updated.UpdateEvidence(report.Disk);
            return;
        }
        _inspection = report; RefreshTables(); NotifyDetails();
        if (DiskCards.FirstOrDefault(c => c.Evidence.Id == report.Disk.Id) is { } card) { card.UpdateEvidence(report.Disk); card.State = HealthText; card.Temperature = "Temperatura: " + Temperature; }
        Findings.Clear(); foreach (var finding in report.Findings) Findings.Add(finding);
        Summary = $"{HardwareDisplay.Capacity(report.Disk.CapacityBytes)} · {report.Disk.Interface}\nFirmware {report.Disk.Firmware ?? "—"} · stato Windows: {HardwareDisplay.WindowsHealth(report.Disk.WindowsHealth)}";
        Availability += Environment.NewLine + report.ProtocolReason + Environment.NewLine + string.Join(Environment.NewLine, report.Limitations);
        RawNvme = report.NvmeHealthRawHex ?? "Log NVMe non disponibile. IDENTIFY ATA/NVMe grezzo non esportato perché contiene identificativi.";
    }
    private void RefreshTables()
    {
        Fields.Clear(); AtaAttributes.Clear(); if (_inspection is null) return;
        foreach (var field in _inspection.Fields.Where(f => f.Label.Contains(Search, StringComparison.OrdinalIgnoreCase) || f.Id.Contains(Search, StringComparison.OrdinalIgnoreCase))) Fields.Add(field);
        foreach (var attribute in _inspection.AtaAttributes.Where(a => a.Name.Contains(Search, StringComparison.OrdinalIgnoreCase) || a.Id.ToString("X2").Contains(Search, StringComparison.OrdinalIgnoreCase))) AtaAttributes.Add(attribute);
    }
}
