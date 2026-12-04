namespace TechForge.Diagnostics;

public enum SequenceOperation { Inventory, StorageInventory, Inspect, Smart, Interpret, Temperature, WindowsIntegrity }
public enum SequenceState { Planned, Waiting, Running, Pausing, Paused, Completed, Incomplete, Skipped, Unavailable, Failed, Cancelled, Interrupted, SafetyStopped }
public sealed record SequenceContext(Guid Target, Guid? Case, Guid? Session, DateTimeOffset? Expires = null);
public sealed record SequenceDisk(Guid Snapshot, string Id, string Label, bool Direct, bool Critical);
public sealed record SequenceStep(SequenceOperation Operation, string Label, SequenceDisk? Disk = null);
public sealed record SequenceOutcome(SequenceState State, string Reason = "", Guid? Evidence = null, bool Critical = false);
public sealed record SequenceEntry(SequenceStep Step, DateTimeOffset Started, DateTimeOffset Finished, SequenceOutcome Outcome);

// The host owns validation, operation parameters, privileges, permits and evidence persistence.
public sealed class DiagnosticSequence
{
    private CancellationTokenSource? _active;
    private TaskCompletionSource? _paused;
    private bool _pauseRequested;
    private bool _interrupted;
    private readonly List<SequenceEntry> _entries = [];
    public const string Definition = "component-analysis/v1";
    public static IReadOnlyList<SequenceStep> Preview { get; } = Array.AsReadOnly(new[]
    {
        new SequenceStep(SequenceOperation.Inventory, "Identificazione hardware"),
        new SequenceStep(SequenceOperation.StorageInventory, "Inventario dischi")
    });
    public event Action? Changed;
    public Guid ExecutionId { get; private set; }
    public SequenceContext? Context { get; private set; }
    public bool Busy => _active is not null;
    public SequenceState State { get; private set; } = SequenceState.Planned;
    public SequenceStep? Current { get; private set; }
    public int Total { get; private set; }
    public IReadOnlyList<SequenceEntry> Entries => _entries.AsReadOnly();

    public static IEnumerable<SequenceStep> PlanDisks(IEnumerable<SequenceDisk> disks)
    {
        foreach (var disk in disks.OrderBy(d => d.Label, StringComparer.Ordinal).ThenBy(d => d.Id, StringComparer.Ordinal).Take(32))
        {
            yield return new(SequenceOperation.Inspect, "Contatori Windows", disk);
            yield return new(SequenceOperation.Smart, "Lettura SMART/NVMe", disk);
            yield return new(SequenceOperation.Interpret, "Analisi evidenze storage", disk);
        }
    }

    public async Task RunAsync(SequenceContext context, Func<bool> valid,
        Func<SequenceDisk, bool> currentDisk, Func<IReadOnlyList<SequenceDisk>> disks,
        Func<SequenceStep, CancellationToken, Task<SequenceOutcome>> execute, bool includeWindowsIntegrity = false)
    {
        if (Busy || !valid()) return;
        var budget = TimeSpan.FromMinutes(10);
        if (context.Expires is { } expiry && expiry - DateTimeOffset.UtcNow < budget)
            budget = expiry - DateTimeOffset.UtcNow;
        if (budget <= TimeSpan.Zero) return;
        using var cancellation = new CancellationTokenSource(budget);
        _active = cancellation;
        _pauseRequested = _interrupted = false;
        ExecutionId = Guid.NewGuid();
        Context = context;
        _entries.Clear();
        var plan = Preview.ToList();
        Total = plan.Count + (includeWindowsIntegrity ? 2 : 1);
        var critical = new HashSet<SequenceDisk>();
        var inspected = new HashSet<SequenceDisk>();
        try
        {
            for (int i = 0; i < plan.Count; i++)
            {
                if (_pauseRequested)
                {
                    _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    SetState(SequenceState.Paused);
                    await _paused.Task.WaitAsync(cancellation.Token);
                    _paused = null;
                }
                cancellation.Token.ThrowIfCancellationRequested();
                if (!valid()) { _interrupted = true; break; }
                var step = Current = plan[i];
                var started = DateTimeOffset.UtcNow;
                SequenceOutcome outcome;
                if (step.Disk is { } disk && !currentDisk(disk))
                    outcome = new(SequenceState.Skipped, "Identità o inventario non più validi.");
                else if (step.Operation == SequenceOperation.Smart && step.Disk is { } direct)
                    outcome = direct.Critical || critical.Contains(direct)
                        ? new(SequenceState.SafetyStopped, "Criticità storage: lettura diretta sospesa.")
                        : !direct.Direct ? new(SequenceState.Unavailable, "Trasporto o privilegio non disponibile.")
                        : !inspected.Contains(direct) ? new(SequenceState.Skipped, "Contatori Windows non acquisiti.")
                        : await Execute();
                else if (step.Operation == SequenceOperation.Interpret && step.Disk is { } interpretation && !inspected.Contains(interpretation))
                    outcome = new(SequenceState.Skipped, "Evidenza storage assente.");
                else outcome = await Execute();

                _entries.Add(new(step, started, DateTimeOffset.UtcNow, outcome));
                Current = null;
                if (step.Disk is { } observed)
                {
                    if (outcome.Critical) critical.Add(observed);
                    if (step.Operation == SequenceOperation.Inspect && outcome.State is SequenceState.Completed or SequenceState.Incomplete)
                        inspected.Add(observed);
                }
                if (step.Operation == SequenceOperation.StorageInventory)
                {
                    if (outcome.State is SequenceState.Completed or SequenceState.Incomplete) plan.AddRange(PlanDisks(disks()));
                    plan.Add(new(SequenceOperation.Temperature, "Temperature Standard"));
                    if (includeWindowsIntegrity) plan.Add(new(SequenceOperation.WindowsIntegrity, "Stato archivio componenti Windows"));
                    Total = plan.Count;
                }
                Changed?.Invoke();

                async Task<SequenceOutcome> Execute()
                {
                    SetState(SequenceState.Running);
                    try { return await execute(step, cancellation.Token); }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                    { return new(SequenceState.Cancelled, "Interruzione richiesta."); }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    { return new(SequenceState.Failed, "Operazione non riuscita (" + ex.GetType().Name + ")."); }
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            Current = null;
            _active = null;
            _paused = null;
            SetState(_interrupted || context.Expires <= DateTimeOffset.UtcNow ? SequenceState.Interrupted :
                cancellation.IsCancellationRequested ? SequenceState.Cancelled : SequenceState.Incomplete);
        }
    }

    public void Waiting() { if (Busy && !_pauseRequested) SetState(SequenceState.Waiting); }
    public void Executing() { if (Busy && !_pauseRequested) SetState(SequenceState.Running); }

    public void Pause()
    {
        if (!Busy || _pauseRequested) return;
        _pauseRequested = true;
        SetState(SequenceState.Pausing);
    }

    public void Resume()
    {
        if (State != SequenceState.Paused) return;
        _pauseRequested = false;
        _paused?.TrySetResult();
    }

    public void Stop(bool interrupted = false)
    {
        if (_active is null) return;
        _interrupted |= interrupted;
        _active.Cancel();
    }

    private void SetState(SequenceState state) { State = state; Changed?.Invoke(); }
}
