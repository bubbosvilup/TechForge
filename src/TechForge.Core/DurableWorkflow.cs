namespace TechForge.Core;

public enum WorkflowStepKind { Operator, RegisteredOperation, Reboot, ManualPreparation, ManualOptimization }
public enum WorkflowState { Planned, Ready, WaitingAuthorization, Running, Paused, WaitingOperator, WaitingReboot, WaitingResume, Unknown, Completed, Incomplete, Cancelled, ManualRemaining, Failed }
public enum WorkflowStepState { Completed, Incomplete, Skipped, Failed, Unavailable, SafetyStopped, Unknown, OperatorConfirmed, ManualConfirmed, ManualPending }
public sealed record WorkflowScope(Guid TargetId, Guid CaseId, string Authority);
public sealed record WorkflowOptions(bool ScanHealth = false, bool VerifyFiles = false, PreparationOptions? Preparation = null, NotebookOptions? Notebook = null);
public sealed record WorkflowStep(string Id, string Label, WorkflowStepKind Kind, string? Operation = null, bool Optional = false);
public sealed record WorkflowPlan(string Id, int Version, string Label, IReadOnlyList<WorkflowStep> Steps);
public sealed record WorkflowReceipt(string StepId, Guid AttemptId, WorkflowStepState State, DateTimeOffset AtUtc,
    string Reason, Guid? EvidenceId = null, Guid? SessionId = null, NotebookBaseline? Baseline = null, bool RepairableComponentStore = false);
public sealed record WorkflowIntent(Guid AttemptId, Guid PermitId, Guid SessionId, DateTimeOffset AtUtc);
public sealed record WorkflowCheckpoint(Guid Id, WorkflowScope Scope, string DefinitionId, int DefinitionVersion,
    WorkflowOptions Options, string DefinitionFingerprint, long Revision, int Position, WorkflowState State, WorkflowReceipt[] Receipts,
    WorkflowIntent? Intent, string? RebootMarker, DateTimeOffset? RebootDeadline, string Reason, DateTimeOffset UpdatedAtUtc);

public interface IWorkflowCheckpointStore
{
    Task<WorkflowCheckpoint?> LoadAsync(WorkflowScope scope, CancellationToken token);
    Task SaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken token);
}

public interface IWorkflowRebootBoundary
{
    Task<string> CaptureMarkerAsync(CancellationToken token);
    Task<bool> IsSubsequentEnvironmentAsync(string marker, CancellationToken token);
}

public sealed record WorkflowResumeRegistration(Guid ExecutionId, WorkflowScope Scope, DateTimeOffset ExpiresAtUtc);

// Host extension for a temporary one-execution registration. No production implementation is registered.
public interface IWorkflowResumeRegistrar
{
    Task PrepareAsync(WorkflowResumeRegistration registration, CancellationToken token);
    Task RemoveAsync(Guid executionId, CancellationToken token);
}

public static class WorkflowCatalogue
{
    public const string WindowsPreflight = "windows-preflight";

    public static WorkflowPlan Plan(WorkflowOptions options)
    {
        if (options.Notebook is { } notebook)
        {
            if (options.Preparation is not null) throw new InvalidDataException("Selezionare una sola procedura.");
            return NotebookOptimization.Plan(notebook);
        }
        if (options.Preparation is { } preparation) return NewPcPreparation.Plan(preparation);
        var steps = new List<WorkflowStep>
        {
            new("confirm", "Conferma l’installazione Windows del target", WorkflowStepKind.Operator),
            new("inventory", "Inventario del target", WorkflowStepKind.RegisteredOperation, "system"),
            new("storage", "Inventario e stato storage riportato da Windows", WorkflowStepKind.RegisteredOperation, "storage"),
            new("check", "DISM CheckHealth", WorkflowStepKind.RegisteredOperation, "windows.dism.check")
        };
        if (options.ScanHealth) steps.Add(new("scan", "DISM ScanHealth", WorkflowStepKind.RegisteredOperation, "windows.dism.scan", true));
        if (options.VerifyFiles) steps.Add(new("verify", "SFC VerifyOnly", WorkflowStepKind.RegisteredOperation, "windows.sfc.verify", true));
        return new(WindowsPreflight, 1, "Verifica preliminare Windows", steps.AsReadOnly());
    }
}

public sealed class DurableWorkflow
{
    private readonly IWorkflowCheckpointStore _store;
    private readonly Func<WorkflowOptions, WorkflowPlan> _plan;
    private readonly TimeProvider _clock;
    private readonly IWorkflowRebootBoundary? _reboot;
    private readonly IWorkflowResumeRegistrar? _resumeRegistrar;
    private readonly SemaphoreSlim _transition = new(1, 1);
    public WorkflowCheckpoint? Current { get; private set; }

    public DurableWorkflow(IWorkflowCheckpointStore store, TimeProvider? clock = null,
        IWorkflowRebootBoundary? reboot = null, Func<WorkflowOptions, WorkflowPlan>? definition = null,
        IWorkflowResumeRegistrar? resumeRegistrar = null)
    {
        _store = store;
        _clock = clock ?? TimeProvider.System;
        _reboot = reboot;
        _resumeRegistrar = resumeRegistrar;
        _plan = definition ?? WorkflowCatalogue.Plan;
    }

    public WorkflowPlan Plan(WorkflowOptions options)
    {
        var plan = _plan(options);
        if (string.IsNullOrWhiteSpace(plan.Id) || plan.Version < 1 || plan.Steps.Count is < 1 or > 32 ||
            plan.Steps.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != plan.Steps.Count)
            throw new InvalidDataException("Definizione procedura non valida.");
        foreach (var step in plan.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || !Enum.IsDefined(step.Kind) ||
                step.Kind is not (WorkflowStepKind.RegisteredOperation or WorkflowStepKind.ManualPreparation or WorkflowStepKind.ManualOptimization) && step.Operation is not null)
                throw new InvalidDataException("Passo procedura non valido.");
            if (step.Kind == WorkflowStepKind.RegisteredOperation)
                Resolve(step);
            if (step.Kind == WorkflowStepKind.ManualPreparation)
                NewPcPreparation.Require(step.Operation);
            if (step.Kind == WorkflowStepKind.ManualOptimization) NotebookOptimization.Require(step.Operation);
        }
        return plan;
    }

    public static DiagnosticSelection Resolve(WorkflowStep step)
    {
        var operation = DiagnosticRegistry.Available.SingleOrDefault(x => x.Id == step.Operation &&
            x.Id != "temperature" && x.SideEffects is "ReadOnly" or "ActiveDiagnostic");
        if (step.Kind != WorkflowStepKind.RegisteredOperation || operation is null)
            throw new InvalidDataException("Operazione procedura non registrata.");
        return new(operation.Id, operation.Version, System.Text.Json.JsonSerializer.SerializeToElement(new { }));
    }

    public WorkflowStep? Next => Current is { } state && state.State is not (WorkflowState.Completed or WorkflowState.Incomplete or WorkflowState.Cancelled or WorkflowState.ManualRemaining or WorkflowState.Failed)
        ? Plan(state.Options).Steps.ElementAtOrDefault(state.Position) : null;

    public Task RestoreAsync(WorkflowScope scope, CancellationToken token = default) => Serialized(async () =>
    {
        var restored = await _store.LoadAsync(scope, token);
        if (restored is null) { Current = null; return; }
        Validate(restored, scope);
        Current = restored;
        if (restored.State == WorkflowState.Running)
            await CommitAsync(restored with { State = WorkflowState.Unknown, Reason = "Avvio già registrato. Verificare l’esito prima di proseguire." }, token);
        else if (restored.State == WorkflowState.WaitingAuthorization)
            await CommitAsync(restored with { State = WorkflowState.Paused, Reason = "Riapertura: serve una nuova autorizzazione." }, token);
    }, token);

    public Task StartAsync(WorkflowScope scope, WorkflowOptions options, CancellationToken token = default, Guid? replaceCompletedRun = null) => Serialized(async () =>
    {
        if (scope.CaseId == Guid.Empty || scope.TargetId == Guid.Empty || string.IsNullOrWhiteSpace(scope.Authority))
            throw new InvalidOperationException("Destinazione non valida.");
        var plan = Plan(options);
        var existing = await _store.LoadAsync(scope, token);
        // Keep a single durable journal per case on this target. Do not silently overwrite it.
        if (existing is not null && (replaceCompletedRun != existing.Id || !NewPcPreparation.CanReplace(existing)) ||
            existing is null && replaceCompletedRun is not null)
            throw new InvalidOperationException("Procedura esistente: completare o rivedere il registro prima di crearne un altro.");
        if (existing is not null) Validate(existing, scope);
        var checkpoint = new WorkflowCheckpoint(Guid.NewGuid(), scope, plan.Id, plan.Version, options, Fingerprint(plan), (existing?.Revision ?? -1) + 1, 0,
            StateFor(plan.Steps[0]), [], null, null, null, "", _clock.GetUtcNow());
        await _store.SaveAsync(checkpoint, existing?.Revision, token);
        Current = checkpoint;
    }, token);

    public Task AuthorizeAsync(CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready);
        if (Next?.Kind != WorkflowStepKind.RegisteredOperation) throw new InvalidOperationException();
        await CommitAsync(state with { State = WorkflowState.WaitingAuthorization, Reason = "Serve un nuovo permesso per il passo." }, token);
    }, token);

    public Task RecordIntentAsync(WorkflowScope scope, Guid session, DiagnosticPermit permit, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.WaitingAuthorization);
        if (scope != state.Scope || permit.Id == Guid.Empty || permit.CaseId != scope.CaseId ||
            session == Guid.Empty || permit.SessionId != session || permit.ExpiresAtUtc <= _clock.GetUtcNow() || permit.ClaimedAtUtc is null ||
            !Resolve(Next!).Matches(permit.Operation))
            throw new InvalidOperationException("Permesso non compatibile con il passo.");
        await CommitAsync(state with { State = WorkflowState.Running,
            Intent = new(Guid.NewGuid(), permit.Id, permit.SessionId, _clock.GetUtcNow()), Reason = "" }, token);
    }, token);

    public Task RecordResultAsync(DiagnosticSubmission result, bool attestedSaved, string reason,
        CancellationToken token = default, NotebookConditions? notebookConditions = null) => Serialized(async () =>
    {
        var state = Current ?? throw new InvalidOperationException();
        if (state.Receipts.Any(r => r.EvidenceId == result.PermitId)) return;
        if (state.State != WorkflowState.Running || state.Intent is not { } intent || intent.PermitId != result.PermitId)
            throw new InvalidOperationException("Risultato non associato al passo.");
        if (!attestedSaved || result.State is DiagnosticExecutionState.Cancelled or DiagnosticExecutionState.TimedOut ||
            result.State == DiagnosticExecutionState.Completed && result.Output.TryGetProperty("CommandSummary", out var summary) &&
            summary[0].GetProperty("Interpretation").GetString() == "Unknown")
        {
            var receipts = attestedSaved ? state.Receipts.Append(new(Next!.Id, intent.AttemptId, WorkflowStepState.Unknown,
                _clock.GetUtcNow(), reason, result.PermitId, intent.SessionId)).ToArray() : state.Receipts;
            await CommitAsync(state with { State = WorkflowState.Unknown, Reason = reason, Receipts = receipts }, token);
            return;
        }
        var resultState = result.State switch
        {
            DiagnosticExecutionState.Completed when Next?.Operation == "storage" && ReportsUnhealthyStorage(result.Output) => WorkflowStepState.SafetyStopped,
            DiagnosticExecutionState.Completed when IsPartialAcquisition(result.Output) => WorkflowStepState.Incomplete,
            DiagnosticExecutionState.Completed => WorkflowStepState.Completed,
            DiagnosticExecutionState.Unavailable => WorkflowStepState.Unavailable,
            _ => WorkflowStepState.Failed
        };
        if (resultState == WorkflowStepState.SafetyStopped)
            reason = "Windows segnala una criticità storage. I comandi successivi restano sospesi.";
        var baseline = resultState == WorkflowStepState.Completed && NotebookOptimization.IsBaseline(Next!)
            ? NotebookPerformance.Capture(state.Scope, intent.SessionId, result, notebookConditions ?? new())
            : null;
        if (baseline is { CpuPercent: null, AvailableMemoryMiB: null, CommitPercent: null, DiskBytesPerSecond: null })
            resultState = WorkflowStepState.Incomplete;
        var repairable = resultState == WorkflowStepState.Completed && Next!.Operation is "windows.dism.check" or "windows.dism.scan" &&
            result.Output.TryGetProperty("CommandSummary", out var reported) && reported.GetArrayLength() == 1 &&
            reported[0].GetProperty("Interpretation").GetString() == nameof(WindowsCommandInterpretation.RepairableComponentStore);
        await AdvanceAsync(state, resultState, reason, intent.AttemptId, result.PermitId, intent.SessionId, token,
            baseline: baseline, repairable: repairable);
    }, token);

    public Task ConfirmOperatorAsync(Guid session, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.WaitingOperator);
        if (session == Guid.Empty || Next?.Kind != WorkflowStepKind.Operator) throw new InvalidOperationException();
        await AdvanceAsync(state, WorkflowStepState.OperatorConfirmed,
            "Conferma del tecnico; verifica indipendente assente.", Guid.NewGuid(), null, session, token);
    }, token);

    public Task RecordManualOptimizationAsync(Guid session, bool reportedDone, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.WaitingOperator);
        if (session == Guid.Empty || Next is not { Kind: WorkflowStepKind.ManualOptimization } step)
            throw new InvalidOperationException("Intervento manuale non disponibile.");
        var operation = NotebookOptimization.Require(step.Operation);
        if (operation.Kind == NotebookOperationKind.RebootReview && !reportedDone)
        {
            await CommitAsync(state with { State = WorkflowState.Paused,
                Reason = "Riavvio pendente o non verificato. Ricontrollare prima della misura finale." }, token);
            return;
        }
        if (operation.Kind == NotebookOperationKind.RepairReview)
        {
            if (reportedDone) throw new InvalidOperationException("Riparazione non verificabile in questa procedura.");
            if (!state.Receipts.Any(r => r.RepairableComponentStore))
            {
                await AdvanceAsync(state, WorkflowStepState.Completed, "Nessuna riparazione indicata dalle evidenze utilizzabili.",
                    Guid.NewGuid(), null, session, token);
                return;
            }
        }
        await AdvanceAsync(state, reportedDone ? WorkflowStepState.ManualConfirmed : WorkflowStepState.ManualPending,
            reportedDone ? "Dichiarato dal tecnico; verifica indipendente assente." : "Intervento o verifica manuale rimanente.",
            Guid.NewGuid(), null, session, token);
    }, token);

    public Task RecordManualPreparationAsync(Guid session, bool reportedDone, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.WaitingOperator);
        if (session == Guid.Empty || Next is not { Kind: WorkflowStepKind.ManualPreparation } step)
            throw new InvalidOperationException("Intervento manuale non disponibile.");
        var definition = NewPcPreparation.Require(step.Operation);
        if (definition.Kind == PreparationOperationKind.PendingReboot && !reportedDone)
        {
            await CommitAsync(state with { State = WorkflowState.Paused,
                Reason = "Riavvio pendente o non verificato. Ricontrollare prima dei passi successivi." }, token);
            return;
        }
        if (definition.Kind == PreparationOperationKind.OfficeDeployment &&
            state.Options.Preparation?.OfficeConfigurationReviewed != true && reportedDone)
            throw new InvalidOperationException("Serve una configurazione Office approvata; nessuna attivazione verificata.");
        await AdvanceAsync(state, reportedDone ? WorkflowStepState.ManualConfirmed : WorkflowStepState.ManualPending,
            reportedDone ? definition.Kind == PreparationOperationKind.PendingReboot
                ? "Il tecnico dichiara che non risultano riavvii pendenti; verifica indipendente assente."
                : "Dichiarato dal tecnico; verifica indipendente assente." : "Intervento o verifica manuale da completare.",
            Guid.NewGuid(), null, session, token);
    }, token);

    public Task SkipAsync(Guid session, string reason, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready, WorkflowState.WaitingAuthorization, WorkflowState.Unknown);
        if (session == Guid.Empty || string.IsNullOrWhiteSpace(reason) ||
            state.State != WorkflowState.Unknown && Next?.Optional != true)
            throw new InvalidOperationException("Il passo non può essere saltato.");
        if (state.State == WorkflowState.Unknown)
        {
            var reviewed = new WorkflowReceipt(Next!.Id, Guid.NewGuid(), WorkflowStepState.Skipped,
                _clock.GetUtcNow(), reason, SessionId: session);
            await CommitAsync(state with { State = WorkflowState.Incomplete, Reason = reason,
                Receipts = state.Receipts.Append(reviewed).ToArray() }, token);
            return;
        }
        await AdvanceAsync(state, WorkflowStepState.Skipped, reason, Guid.NewGuid(), null, session, token);
    }, token);

    public Task MarkUnavailableAsync(Guid session, string reason, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready, WorkflowState.WaitingAuthorization, WorkflowState.WaitingOperator);
        if (session == Guid.Empty || Next is not { } step ||
            step.Kind != WorkflowStepKind.RegisteredOperation && step.Id != "storage-review" ||
            string.IsNullOrWhiteSpace(reason))
            throw new InvalidOperationException("Passo non disponibile.");
        await AdvanceAsync(state, WorkflowStepState.Unavailable, reason, Guid.NewGuid(), null, session, token);
    }, token);

    public Task StopNotebookForStorageAsync(Guid session, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready, WorkflowState.WaitingAuthorization, WorkflowState.WaitingOperator);
        if (state.Options.Notebook is null || session == Guid.Empty || Next is null) throw new InvalidOperationException();
        await AdvanceAsync(state, WorkflowStepState.SafetyStopped,
            "Criticità storage riportata. Proteggere i dati e rivedere il disco prima di ulteriori operazioni.",
            Guid.NewGuid(), null, session, token);
    }, token);

    public Task PauseAsync(CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready, WorkflowState.WaitingAuthorization, WorkflowState.WaitingOperator);
        await CommitAsync(state with { State = WorkflowState.Paused, Reason = "Pausa richiesta." }, token);
    }, token);

    public Task ResumeAsync(WorkflowScope scope, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Paused, WorkflowState.WaitingResume);
        if (scope != state.Scope || Next is null) throw new InvalidOperationException("Contesto di ripresa modificato.");
        await CommitAsync(state with { State = StateFor(Next), Reason = "Ripresa confermata; nessun permesso precedente riutilizzato." }, token);
    }, token);

    public Task CancelAsync(CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.Ready, WorkflowState.WaitingAuthorization, WorkflowState.WaitingOperator,
            WorkflowState.Paused, WorkflowState.Unknown, WorkflowState.WaitingReboot, WorkflowState.WaitingResume);
        if (state.RebootMarker is not null && _resumeRegistrar is not null)
            await _resumeRegistrar.RemoveAsync(state.Id, token);
        await CommitAsync(state with { State = WorkflowState.Cancelled, Reason = "Annullata dal tecnico." }, token);
    }, token);

    public Task RecoverRebootAsync(WorkflowScope scope, Guid session, CancellationToken token = default) => Serialized(async () =>
    {
        var state = Require(WorkflowState.WaitingReboot);
        if (scope != state.Scope || session == Guid.Empty || _reboot is null) throw new InvalidOperationException("Ripresa riavvio non disponibile.");
        if (state.RebootMarker is null)
        {
            var marker = await _reboot.CaptureMarkerAsync(token);
            if (string.IsNullOrEmpty(marker) || marker.Length > 128) throw new InvalidDataException("Marcatore riavvio non valido.");
            var deadline = _clock.GetUtcNow().AddHours(1);
            await CommitAsync(state with { RebootMarker = marker, RebootDeadline = deadline,
                Reason = "Confine di riavvio registrato." }, token);
            if (_resumeRegistrar is not null)
                await _resumeRegistrar.PrepareAsync(new(state.Id, state.Scope, deadline), token);
        }
        else if (state.RebootDeadline <= _clock.GetUtcNow())
        {
            if (_resumeRegistrar is not null) await _resumeRegistrar.RemoveAsync(state.Id, token);
            await CommitAsync(state with { State = WorkflowState.Incomplete, Reason = "Finestra di ripresa scaduta." }, token);
        }
        else if (await _reboot.IsSubsequentEnvironmentAsync(state.RebootMarker, token))
        {
            if (_resumeRegistrar is not null) await _resumeRegistrar.RemoveAsync(state.Id, token);
            await AdvanceAsync(state, WorkflowStepState.OperatorConfirmed, "Ambiente successivo rilevato dal provider.",
                Guid.NewGuid(), null, session, token, waitingResume: true);
        }
    }, token);

    private WorkflowCheckpoint Require(params WorkflowState[] states) =>
        Current is { } current && states.Contains(current.State) ? current : throw new InvalidOperationException("Transizione procedura non disponibile.");

    private async Task AdvanceAsync(WorkflowCheckpoint state, WorkflowStepState outcome, string reason, Guid attempt,
        Guid? evidence, Guid session, CancellationToken token, bool waitingResume = false, NotebookBaseline? baseline = null, bool repairable = false)
    {
        var plan = Plan(state.Options);
        var receipts = state.Receipts.Append(new(plan.Steps[state.Position].Id, attempt, outcome,
            _clock.GetUtcNow(), reason, evidence, session, baseline, repairable)).ToArray();
        int position = state.Position + 1;
        var next = plan.Id == NewPcPreparation.Id && !plan.Steps[state.Position].Optional && outcome == WorkflowStepState.Failed
            ? WorkflowState.Failed
            : outcome == WorkflowStepState.SafetyStopped ||
            !plan.Steps[state.Position].Optional && outcome is (WorkflowStepState.Failed or WorkflowStepState.Unavailable)
            ? WorkflowState.Incomplete
            : position == plan.Steps.Count
            ? receipts.Any(r => r.State is not (WorkflowStepState.Completed or WorkflowStepState.OperatorConfirmed or WorkflowStepState.ManualConfirmed or WorkflowStepState.ManualPending))
                ? WorkflowState.Incomplete : receipts.Any(r => r.State is WorkflowStepState.ManualConfirmed or WorkflowStepState.ManualPending)
                    ? WorkflowState.ManualRemaining : WorkflowState.Completed
            : waitingResume ? WorkflowState.WaitingResume : StateFor(plan.Steps[position]);
        if (position == plan.Steps.Count && state.Options.Notebook is not null &&
            NotebookPerformance.Compare(receipts.FirstOrDefault(r => r.StepId == NotebookOptimization.FirstBaseline)?.Baseline,
                receipts.FirstOrDefault(r => r.StepId == NotebookOptimization.LastBaseline)?.Baseline).Validity != BaselineValidity.Comparable)
            next = WorkflowState.Incomplete;
        await CommitAsync(state with { State = next, Position = position, Receipts = receipts,
            Intent = null, RebootMarker = null, RebootDeadline = null, Reason = reason }, token);
    }

    private static bool IsPartialAcquisition(System.Text.Json.JsonElement output) =>
        output.TryGetProperty("Acquisition", out var acquisition) && acquisition.GetArrayLength() > 0 &&
        (acquisition[0].TryGetProperty("State", out var state) && state.GetString() == "Partial" ||
         acquisition[0].TryGetProperty("TransportTruncated", out var truncated) && truncated.GetString() == "true");

    public static bool ReportsUnhealthyStorage(System.Text.Json.JsonElement output) =>
        output.TryGetProperty("PhysicalDisks", out var disks) && disks.EnumerateArray().Any(d =>
            d.TryGetProperty("WindowsHealth", out var health) && health.GetString() == "Unhealthy");

    private static WorkflowState StateFor(WorkflowStep step) => step.Kind switch
    {
        WorkflowStepKind.Operator or WorkflowStepKind.ManualPreparation or WorkflowStepKind.ManualOptimization => WorkflowState.WaitingOperator,
        WorkflowStepKind.Reboot => WorkflowState.WaitingReboot,
        _ => WorkflowState.Ready
    };

    private async Task CommitAsync(WorkflowCheckpoint next, CancellationToken token)
    {
        var expected = next.Revision;
        next = next with { Revision = checked(expected + 1), UpdatedAtUtc = _clock.GetUtcNow() };
        await _store.SaveAsync(next, expected, token);
        Current = next;
    }

    private async Task Serialized(Func<Task> action, CancellationToken token)
    {
        await _transition.WaitAsync(token);
        try { await action(); }
        finally { _transition.Release(); }
    }

    private static string Fingerprint(WorkflowPlan plan) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(plan)));

    private void Validate(WorkflowCheckpoint state, WorkflowScope scope)
    {
        var plan = Plan(state.Options);
        if (state.Id == Guid.Empty || state.Scope != scope || state.DefinitionId != plan.Id || state.DefinitionVersion != plan.Version || state.DefinitionFingerprint != Fingerprint(plan) ||
            (state.RebootMarker is null) != (state.RebootDeadline is null) || state.Revision < 0 || state.Position < 0 || state.Position > plan.Steps.Count || !Enum.IsDefined(state.State) ||
            state.Receipts.Length > plan.Steps.Count * 2 || state.Receipts.Any(r =>
                r.AttemptId == Guid.Empty || !Enum.IsDefined(r.State) || !plan.Steps.Any(s => s.Id == r.StepId)) ||
            state.State is WorkflowState.Running or WorkflowState.Unknown && state.Intent is null ||
            !state.Receipts.Where(r => r.State != WorkflowStepState.Unknown).Take(state.Position).Select(r => r.StepId)
                .SequenceEqual(plan.Steps.Take(state.Position).Select(s => s.Id)) ||
            state.Position == plan.Steps.Count && state.State is not (WorkflowState.Completed or WorkflowState.Incomplete or WorkflowState.Cancelled or WorkflowState.ManualRemaining or WorkflowState.Failed))
            throw new InvalidDataException("Checkpoint procedura incompatibile.");
    }
}
