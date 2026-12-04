using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TechForge.Diagnostics.Center;

public sealed partial class BenchmarkWorkloadChoice(BenchmarkWorkload value) : ObservableObject
{
    public BenchmarkWorkload Value { get; } = value;
    public string Label => Value switch
    {
        BenchmarkWorkload.Sequential1MiBQ8T1 => "Sequenziale 1 MiB · Q8 T1",
        BenchmarkWorkload.Sequential1MiBQ1T1 => "Sequenziale 1 MiB · Q1 T1",
        BenchmarkWorkload.Random4KiBQ32T1 => "Casuale 4 KiB · Q32 T1",
        _ => "Casuale 4 KiB · Q1 T1"
    };
    [ObservableProperty] private bool selected = true;
}
public sealed partial class BenchmarkViewModel(DiagnosticEngine engine, BenchmarkWorkspace workspace, ILocalInteraction interaction) : ObservableObject
{
    private CancellationTokenSource? _active;
    private DiagnosticResult? _last;
    public ObservableCollection<StorageVolume> Volumes { get; } = [];
    public ObservableCollection<BenchmarkSample> Results { get; } = [];
    public ObservableCollection<BenchmarkReport> Retained { get; } = [];
    public IReadOnlyList<BenchmarkProfile> Profiles { get; } = Enum.GetValues<BenchmarkProfile>();
    public IReadOnlyList<int> FileSizes { get; } = [64, 256, 1024];
    public IReadOnlyList<int> RepeatCounts { get; } = [1, 2, 3];
    public IReadOnlyList<BenchmarkDirection> Directions { get; } = Enum.GetValues<BenchmarkDirection>();
    public IReadOnlyList<BenchmarkWorkloadChoice> Workloads { get; } = Enum.GetValues<BenchmarkWorkload>().Select(w => new BenchmarkWorkloadChoice(w)).ToArray();
    [ObservableProperty] private StorageVolume? volume;
    [ObservableProperty] private BenchmarkProfile profile;
    [ObservableProperty] private int fileMiB = 64;
    [ObservableProperty] private int repetitions = 1;
    [ObservableProperty] private string durationSeconds = "3";
    [ObservableProperty] private BenchmarkDirection direction;
    [ObservableProperty] private bool allowPreparation;
    [ObservableProperty] private bool allowUnknownHealth;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string status = "Pronto. Nessun benchmark avviato.";
    [ObservableProperty] private string detail = DiskSpdIdentity.UnavailableReason;
    [ObservableProperty] private BenchmarkReport? before;
    [ObservableProperty] private BenchmarkReport? after;
    public string CacheExplanation => "Cache: I/O senza buffering Windows; write-through richiesto (-Sh). Il comportamento della cache del dispositivo non è verificato indipendentemente.";
    public string VolumeSummary => Volume is null ? "Nessun volume supportato selezionato. Nessuna salute verificata." : workspace.DescribeVolume(Volume.Id);
    partial void OnVolumeChanged(StorageVolume? value) { OnPropertyChanged(nameof(VolumeSummary)); StartCommand.NotifyCanExecuteChanged(); }
    public bool HasResults => Results.Count > 0;
    public bool CanEdit => !IsBusy;
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit)); OnPropertyChanged(nameof(HasResults)); PlanCommand.NotifyCanExecuteChanged(); StartCommand.NotifyCanExecuteChanged();
        RefreshVolumesCommand.NotifyCanExecuteChanged(); ExportCommand.NotifyCanExecuteChanged(); CompareCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged();
    }
    partial void OnProfileChanged(BenchmarkProfile value)
    {
        (FileMiB, Repetitions, DurationSeconds) = value switch
        { BenchmarkProfile.Rapido => (64, 1, "3"), BenchmarkProfile.Standard => (256, 2, "5"), BenchmarkProfile.Approfondito => (1024, 3, "10"), _ => (64, 1, "3") };
        Status = "Profilo modificato; nessun avvio automatico.";
    }
    private BenchmarkRequest Request()
    {
        if (Volume is null || !int.TryParse(DurationSeconds, out int duration)) throw new ArgumentException("Selezionare volume e durata valida.");
        return new(Volume.Id, Profile, FileMiB, Repetitions, duration, Workloads.Where(w => w.Selected).Select(w => w.Value).ToArray(), Direction, AllowPreparation, AllowUnknownHealth);
    }
    private static System.Text.Json.JsonElement Input(BenchmarkRequest r) => DiagnosticJson.Element(new
    { volumeId = r.VolumeId, profile = r.Profile.ToString(), fileMiB = r.FileMiB, repetitions = r.Repetitions, durationSeconds = r.DurationSeconds,
        workloads = r.Workloads.Select(w => w.ToString()).ToArray(), direction = r.Direction.ToString(), allowPreparation = r.AllowPreparation, allowUnknownHealth = r.AllowUnknownHealth });
    [RelayCommand(CanExecute = nameof(CanEdit))] private void RefreshVolumes()
    {
        Volumes.Clear(); foreach (var item in workspace.Volumes) Volumes.Add(item); Volume = Volumes.FirstOrDefault();
        Status = "Catalogo in memoria aggiornato. Per leggere Windows usare prima Storage → Enumera dischi.";
    }
    [RelayCommand(CanExecute = nameof(CanEdit))] private Task PlanAsync() => ExecuteAsync(false);
    internal Func<bool>? SequenceBusy { get; set; }
    private bool CanStart() => !IsBusy && Volume is not null && workspace.IsBackendAvailable;
    [RelayCommand(CanExecute = nameof(CanStart))] private Task StartAsync() => ExecuteAsync(true);
    private async Task ExecuteAsync(bool run)
    {
        if (IsBusy || SequenceBusy?.Invoke() == true) return;
        try
        {
            var input = Input(Request()); string tool = "storage.benchmark." + (run ? "run" : "plan");
            var validated = engine.Registry.Get(tool).Validate(input); var plan = workspace.Plan(validated.Benchmark!);
            MonitoringApproval? grant = null;
            if (run)
            {
                string scope = $"Volume di sessione {plan.Request.VolumeId}\n{plan.Request.Direction}; {plan.WorkloadCount} prove; file nuovo {plan.Request.FileMiB} MiB; carico massimo {plan.MaximumMeasurementSeconds} s.\nScrittura di preparazione: {plan.Request.AllowPreparation}. Salute incompleta autorizzata: {plan.Request.AllowUnknownHealth}.\n{CacheExplanation}\n{DiskSpdIdentity.UnavailableReason}";
                if (!interaction.ConfirmStorageAccess(scope)) { Status = "Operazione non autorizzata."; return; }
                grant = engine.ApproveOperation(tool, input);
            }
            IsBusy = true; _active = new(); Status = run ? "Preflight autorizzato in corso…" : "Pianificazione senza I/O…";
            var progress = new Progress<DiagnosticResult>(result =>
            {
                if (!IsBusy || result.Benchmark is not { } update) return;
                Status = $"{update.CurrentWorkload} · {update.CompletedTests}/{update.TotalTests} prove completate";
                Results.Clear(); foreach (var sample in update.Report?.Repetitions ?? []) Results.Add(sample);
            });
            _last = await engine.ExecuteAsync(tool, input, grant, progress, cancellationToken: _active.Token);
            Status = StateText(_last.State);
            Detail = _last.Benchmark?.Plan is { } p ? $"{p.WorkloadCount} prove; {p.FileBytes / 1048576} MiB; massimo {p.MaximumMeasurementSeconds} s di carico; riserva 2 GiB.\n{string.Join("\n", p.Limitations)}\n{DiskSpdIdentity.UnavailableReason}" : string.Join("\n", _last.Errors.Concat(_last.Limitations));
            Results.Clear(); foreach (var result in _last.Benchmark?.Report?.Repetitions ?? []) Results.Add(result);
            Retained.Clear(); foreach (var report in workspace.RetainedResults) Retained.Add(report);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Status = ex.Message; }
        finally { _active?.Dispose(); _active = null; IsBusy = false; }
    }
    [RelayCommand(CanExecute = nameof(CanEdit))] private async Task CompareAsync()
    {
        if (Before is null || After is null) { Status = "Selezionare due risultati conservati."; return; }
        _last = await engine.ExecuteAsync("storage.benchmark.compare", DiagnosticJson.Element(new { beforeId = Before.ExecutionId, afterId = After.ExecutionId }));
        Detail = System.Text.Json.JsonSerializer.Serialize(_last.Benchmark?.Comparison, DiagnosticJson.Options);
        Status = string.Join("\n", _last.Errors.Prepend(StateText(_last.State)));
    }
    private bool CanExport() => !IsBusy && _last is not null;
    private static string StateText(CompletionState state) => state switch
    {
        CompletionState.Completed => "Completato", CompletionState.Partial => "Risultato parziale",
        CompletionState.Cancelled => "Annullato", CompletionState.TimedOut => "Tempo limite raggiunto",
        CompletionState.Rejected => "Richiesta rifiutata", _ => "Operazione non riuscita"
    };
    [RelayCommand(CanExecute = nameof(CanExport))] private async Task ExportAsync() { if (_last is not null) await interaction.ExportAsync(DiagnosticJson.Serialize(_last, 1048576)); }
    private bool CanCancel() => IsBusy;
    [RelayCommand(CanExecute = nameof(CanCancel))] private void Cancel() => _active?.Cancel();
    public async Task StopAndWaitAsync() { _active?.Cancel(); while (IsBusy) await Task.Delay(50); }
}
