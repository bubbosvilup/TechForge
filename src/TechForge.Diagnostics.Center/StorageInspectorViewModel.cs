using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TechForge.Diagnostics.Center;

public sealed partial class StorageInspectorViewModel(DiagnosticEngine engine, ILocalInteraction interaction) : ObservableObject
{
    private CancellationTokenSource? _active;
    private DiagnosticResult? _lastResult;
    private StorageInspection? _inspection;
    public ObservableCollection<StorageDisk> Disks { get; } = [];
    public ObservableCollection<StorageField> Fields { get; } = [];
    public ObservableCollection<AtaSmartAttribute> AtaAttributes { get; } = [];
    public ObservableCollection<StorageFinding> Findings { get; } = [];
    [ObservableProperty] private StorageDisk? selectedDisk;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private string summary = "Nessuna raccolta eseguita. Premere Enumera dischi per leggere i metadati Windows.";
    [ObservableProperty] private string status = "Storage pronto · Standard Windows";
    [ObservableProperty] private string availability = "Le letture di protocollo richiedono una conferma locale per questo disco. Nessun avvio automatico, scrittura, self-test o benchmark.";
    [ObservableProperty] private string volumes = "Volumi non raccolti.";
    [ObservableProperty] private string rawNvme = "Nessun log NVMe raccolto.";
    public bool IsIdle => !IsBusy;
    public string Scope => "Standard: metadati, associazioni e contatori riportati da Windows. SMART/NVMe: accesso diretto opzionale con conferma locale; può risvegliare il disco. USB/RAID/Storage Spaces non supportati per accesso diretto.";
    private bool CanStart() => !IsBusy;
    private bool CanInspect() => !IsBusy && SelectedDisk is not null;
    private bool CanReadSmart() => CanInspect() && SelectedDisk!.NativeQueryStatus != "Unsupported";
    private bool CanAnalyze() => !IsBusy && _inspection is not null && SelectedDisk?.Id == _inspection.Disk.Id;
    private bool CanExport() => !IsBusy && _lastResult is not null;
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIdle)); EnumerateCommand.NotifyCanExecuteChanged(); InspectCommand.NotifyCanExecuteChanged();
        ReadSmartCommand.NotifyCanExecuteChanged(); AnalyzeCommand.NotifyCanExecuteChanged(); ExportCommand.NotifyCanExecuteChanged();
    }
    partial void OnSelectedDiskChanged(StorageDisk? value)
    {
        Availability = value?.NativeQueryReason ?? "Nessun disco selezionato; nessun controllo di protocollo eseguito.";
        _inspection = null; Fields.Clear(); AtaAttributes.Clear(); Findings.Clear(); RawNvme = "Nessun log NVMe per la selezione corrente.";
        Summary = value is null ? "Nessun disco selezionato." : $"{value.Model}\nCapacità: {value.CapacityBytes?.ToString() ?? "non disponibile"} byte · Interfaccia: {value.Interface}\nFirmware: {value.Firmware ?? "non disponibile"} · Settori L/P: {value.LogicalSectorBytes?.ToString() ?? "?"}/{value.PhysicalSectorBytes?.ToString() ?? "?"} byte\nStato Windows: {value.WindowsHealth} (riportato) · Salute analizzata: sconosciuta. Premere Ispezione Windows o SMART/NVMe.";
        Volumes = value is null ? "" : string.Join(Environment.NewLine, value.Partitions.Select(p => $"Partizione {p.Number}: {p.SizeBytes?.ToString() ?? "?"} byte · {p.AssociationStatus}\n" +
            string.Join(Environment.NewLine, p.Volumes.Select(v => $"  {v.DriveLetter ?? "senza lettera"} · {v.FileSystem ?? "filesystem non disponibile"} · totale {v.TotalBytes?.ToString() ?? "?"}, usato {v.UsedBytes?.ToString() ?? "?"}, disponibile {v.AvailableBytes?.ToString() ?? "?"} byte"))));
        OnIsBusyChanged(IsBusy);
    }
    partial void OnSearchChanged(string value) => RefreshTables();
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task EnumerateAsync() => RunAsync(async token =>
    {
        var result = await engine.ExecuteAsync("storage.enumerate", DiagnosticJson.Element(new { }), cancellationToken: token);
        Apply(result);
        if (result.Storage is not null)
        {
            SelectedDisk = null; Disks.Clear(); foreach (var disk in result.Storage.Disks) Disks.Add(disk);
            SelectedDisk = Disks.FirstOrDefault();
            if (SelectedDisk is null) Summary = "Nessun disco enumerabile dal provider Windows. Nessun altro trasporto tentato.";
        }
    });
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
            if (!interaction.ConfirmStorageAccess($"Disco: {selected.Model}\nSessione: {selected.Id}\nCapacità: {selected.CapacityBytes} byte · Interfaccia: {selected.Interface}\nOperazione: storage.smart.read. NVMe: log salute globale controller 02h. SATA: IDENTIFY + SMART READ DATA/THRESHOLDS, senza attivare SMART. Handle ATA con diritti lettura/scrittura richiesti da Windows, comunemente negati senza elevazione; nessuna elevazione automatica. Può risvegliare il disco. Nessun fallback USB/RAID o comando di modifica. Eseguire questa sola lettura?"))
            { Status = "Lettura diretta annullata prima di qualsiasi raccolta."; return Task.CompletedTask; }
            approval = engine.ApproveOperation(tool, input);
        }
        return RunAsync(async token => Apply(await engine.ExecuteAsync(tool, input, approval, cancellationToken: token)));
    }
    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private Task AnalyzeAsync() => RunAsync(async token => Apply(await engine.ExecuteAsync("storage.health.analyze", DiagnosticJson.Element(new { diskId = SelectedDisk!.Id }), cancellationToken: token)));
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; Status = "Raccolta storage in corso…";
        using var cts = new CancellationTokenSource(); _active = cts;
        try { await action(cts.Token); }
        catch (Exception ex) { Status = "Operazione non riuscita: " + ex.GetType().Name; }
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
    private void Apply(DiagnosticResult result)
    {
        _lastResult = result;
        Status = result.State switch { CompletionState.Completed => "Raccolta completata", CompletionState.Cancelled => "Annullato", CompletionState.Partial => "Dati parziali", CompletionState.Rejected => "Richiesta rifiutata", CompletionState.TimedOut => "Tempo massimo raggiunto", _ => "Storage non disponibile" };
        Availability = string.Join(Environment.NewLine, result.Errors.Concat(result.Warnings).Concat(result.Storage?.Limitations ?? []));
        if (result.Storage?.Inspection is not { } report) return;
        _inspection = report; RefreshTables();
        Findings.Clear(); foreach (var finding in report.Findings) Findings.Add(finding);
        string? Value(string id) => report.Fields.FirstOrDefault(f => f.Id == id && f.Availability == MeasurementAvailability.Available)?.Value;
        string health = report.OverallHealth switch { StorageHealth.Good => "Buono (copertura protocollo limitata)", StorageHealth.Attention => "Attenzione", StorageHealth.Critical => "Critico riportato", _ => "Sconosciuto / evidenza incompleta" };
        Summary = $"{report.Disk.Model}\n{report.Disk.CapacityBytes?.ToString() ?? "?"} byte · {report.Disk.Interface} · Firmware {report.Disk.Firmware ?? "non disponibile"}\nSalute: {health} · Windows: {report.Disk.WindowsHealth}\nTemperatura: {Value("nvme.temperature") ?? Value("windows.Temperature") ?? "non disponibile"} °C\nOre: {Value("nvme.powerOnHours") ?? Value("windows.PowerOnHours") ?? "non disponibili"} · Cicli: {Value("nvme.powerCycles") ?? "non disponibili"}\nUsura stimata usata: {Value("nvme.percentageUsed") ?? Value("windows.Wear") ?? "non disponibile"} (non vita residua esatta)\nFonte: {report.Backend} · Campione UTC: {report.ObservedAt:u}";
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
