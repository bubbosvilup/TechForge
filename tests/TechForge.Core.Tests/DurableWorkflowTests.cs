using System.Text.Json;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class DurableWorkflowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TechForge-Workflow-" + Guid.NewGuid().ToString("N"));
    private readonly WorkflowScope _scope = new(Guid.NewGuid(), Guid.NewGuid(), "https://synthetic.invalid");
    private readonly Guid _session = Guid.NewGuid();
    private readonly FakeClock _clock = new();
    private DurableWorkflow Engine(IWorkflowRebootBoundary? reboot = null, Func<WorkflowOptions, WorkflowPlan>? definition = null) =>
        new(new FileWorkflowCheckpointStore(_root), _clock, reboot, definition, reboot as IWorkflowResumeRegistrar);

    [Fact]
    public void PlanIsDeterministicAndUsesExistingRegisteredOperations()
    {
        var engine = Engine();
        var plain = engine.Plan(new());
        Assert.Equal(plain.Steps.ToArray(), engine.Plan(new()).Steps.ToArray());
        var expanded = engine.Plan(new(true, true));
        Assert.Equal(6, expanded.Steps.Count);
        Assert.Equal(new[] { "system", "storage", "windows.dism.check", "windows.dism.scan", "windows.sfc.verify" },
            expanded.Steps.Where(s => s.Operation is not null).Select(s => DiagnosticRegistry.Require(DurableWorkflow.Resolve(s)).Id));
        Assert.Throws<InvalidDataException>(() => DurableWorkflow.Resolve(new("fake", "blocked", WorkflowStepKind.RegisteredOperation, "windows.dism.restore")));
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task ReopeningAfterDurableCompletionResumesAtNextStepWithoutReplay()
    {
        var engine = await StartAsync();
        var inventory = await IntentAsync(engine);
        await engine.RecordResultAsync(Result(inventory), true, "Synthetic evidence");
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal("storage", restored.Next!.Id);
        Assert.Equal(inventory.Id, restored.Current!.Receipts[1].EvidenceId);
        var revision = restored.Current.Revision;
        await restored.RecordResultAsync(Result(inventory), true, "Duplicate delivery");
        Assert.Equal(revision, restored.Current.Revision);
        await restored.PauseAsync();
        var resumed = Engine();
        await resumed.RestoreAsync(_scope);
        await Assert.ThrowsAsync<InvalidOperationException>(() => resumed.ResumeAsync(_scope with { TargetId = Guid.NewGuid() }));
        await resumed.ResumeAsync(_scope);
        Assert.Equal("storage", resumed.Next!.Id);
        Assert.Equal(WorkflowState.Ready, resumed.Current!.State);
    }

    [Fact]
    public async Task DurableIntentWithoutResultNeverRepeatsAndCanBeReviewed()
    {
        var engine = await StartAsync();
        var permit = await IntentAsync(engine);
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal(WorkflowState.Unknown, restored.Current!.State);
        Assert.Equal(permit.Id, restored.Current.Intent!.PermitId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.AuthorizeAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.ResumeAsync(_scope));
        await restored.SkipAsync(_session, "Reviewed on synthetic target");
        Assert.Equal(WorkflowState.Incomplete, restored.Current!.State);
        Assert.Equal(WorkflowStepState.Skipped, restored.Current.Receipts[^1].State);
    }

    [Fact]
    public async Task LostBeforeIntentRequiresNewApprovalAcrossSessions()
    {
        var engine = await StartAsync();
        await engine.AuthorizeAsync();
        var old = Permit(engine);
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal(WorkflowState.Paused, restored.Current!.State);
        Assert.Null(restored.Current.Intent);
        await restored.ResumeAsync(_scope);
        await restored.AuthorizeAsync();
        _clock.Advance(TimeSpan.FromMinutes(3));
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.RecordIntentAsync(_scope, old.SessionId, old));
        var newSession = Guid.NewGuid();
        var fresh = Permit(restored) with { SessionId = newSession };
        await restored.RecordIntentAsync(_scope, newSession, fresh);
        await restored.RecordResultAsync(Result(fresh), true, "Synthetic");
        Assert.Equal(newSession, restored.Current!.Receipts[^1].SessionId);
    }

    [Fact]
    public async Task IntentRejectsWrongTargetCaseOperationAndUnclaimedPermit()
    {
        var engine = await StartAsync();
        await engine.AuthorizeAsync();
        var permit = Permit(engine);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordIntentAsync(_scope with { TargetId = Guid.NewGuid() }, _session, permit));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordIntentAsync(_scope, _session, permit with { CaseId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordIntentAsync(_scope, _session, permit with { ClaimedAtUtc = null }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordIntentAsync(_scope, _session, permit with { Operation = permit.Operation with { Id = "storage" } }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordIntentAsync(_scope, Guid.NewGuid(), permit));
        Assert.Null(engine.Current!.Intent);
        var other = Engine();
        await other.RestoreAsync(_scope with { CaseId = Guid.NewGuid() });
        Assert.Null(other.Current);
    }

    [Fact]
    public async Task StaleWriterAndModifiedDefinitionCannotOverwriteCheckpoint()
    {
        var first = await StartAsync();
        var duplicate = Engine();
        await duplicate.RestoreAsync(_scope);
        await first.AuthorizeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => duplicate.AuthorizeAsync());
        var changed = Engine(definition: options => WorkflowCatalogue.Plan(options) with { Label = "Changed same version" });
        await Assert.ThrowsAsync<InvalidDataException>(() => changed.RestoreAsync(_scope));
        var stillPresent = Engine();
        await stillPresent.RestoreAsync(_scope);
        Assert.Equal(WorkflowState.Paused, stillPresent.Current!.State);
    }

    [Fact]
    public async Task RequiredUnavailableStopsAndOptionalUnavailablePreservesIncompleteCoverage()
    {
        var engine = await StartAsync();
        await engine.MarkUnavailableAsync(_session, "Synthetic prerequisite missing");
        Assert.Equal(WorkflowState.Incomplete, engine.Current!.State);
        Assert.Equal(WorkflowStepState.Unavailable, engine.Current.Receipts[^1].State);
        var other = Engine(definition: _ => new("synthetic-optional", 1, "Optional",
            [new("optional", "Optional", WorkflowStepKind.RegisteredOperation, "system", true),
             new("required", "Required", WorkflowStepKind.RegisteredOperation, "storage")]));
        await other.StartAsync(_scope with { CaseId = Guid.NewGuid() }, new());
        await other.MarkUnavailableAsync(_session, "Optional unavailable");
        Assert.Equal("required", other.Next!.Id);
        Assert.Equal(WorkflowState.Ready, other.Current!.State);
        var next = await IntentAsync(other);
        await other.RecordResultAsync(Result(next), true, "Synthetic");
        Assert.Equal(WorkflowState.Incomplete, other.Current.State);
    }

    [Fact]
    public async Task CriticalStorageDurablyStopsWindowsCommandDispatch()
    {
        var engine = await StartAsync();
        var inventory = await IntentAsync(engine);
        await engine.RecordResultAsync(Result(inventory), true, "Synthetic hardware");
        var storage = await IntentAsync(engine);
        var critical = JsonSerializer.SerializeToElement(new { PhysicalDisks = new[] { new { WindowsHealth = "Unhealthy" } } });
        await engine.RecordResultAsync(Result(storage) with { Output = critical }, true, "Synthetic storage");
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal(WorkflowState.Incomplete, restored.Current!.State);
        Assert.Equal(WorkflowStepState.SafetyStopped, restored.Current.Receipts[^1].State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.AuthorizeAsync());
    }

    [Fact]
    public async Task SimulatedRebootRequiresChangedEnvironmentAndExplicitResume()
    {
        static WorkflowPlan RebootPlan(WorkflowOptions _) => new("synthetic-reboot", 1, "Synthetic reboot",
            [new("inventory", "Inventory", WorkflowStepKind.RegisteredOperation, "system"),
             new("restart", "Reboot", WorkflowStepKind.Reboot),
             new("storage", "Storage", WorkflowStepKind.RegisteredOperation, "storage")]);
        var reboot = new FakeReboot();
        var initial = Engine(reboot, RebootPlan);
        await initial.StartAsync(_scope, new());
        var inventory = await IntentAsync(initial);
        await initial.RecordResultAsync(Result(inventory), true, "Synthetic inventory");
        Assert.Equal(WorkflowState.WaitingReboot, initial.Current!.State);
        await initial.RecoverRebootAsync(_scope, _session);
        Assert.NotNull(initial.Current.RebootMarker);
        Assert.Equal(initial.Current.Id, reboot.Registration!.ExecutionId);
        Assert.Equal(_scope, reboot.Registration.Scope);
        var reopened = Engine(reboot, RebootPlan);
        await reopened.RestoreAsync(_scope);
        await reopened.RecoverRebootAsync(_scope, _session);
        Assert.Equal(WorkflowState.WaitingReboot, reopened.Current!.State);
        reboot.Current = "boot-B";
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.RecoverRebootAsync(_scope with { TargetId = Guid.NewGuid() }, _session));
        await reopened.RecoverRebootAsync(_scope, Guid.NewGuid());
        Assert.Equal(WorkflowState.WaitingResume, reopened.Current.State);
        Assert.Null(reboot.Registration);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.AuthorizeAsync());
        await reopened.ResumeAsync(_scope);
        var storage = await IntentAsync(reopened);
        Assert.NotEqual(inventory.Id, storage.Id);
        await reopened.RecordResultAsync(Result(storage), true, "Synthetic storage");
        Assert.Equal(WorkflowState.Completed, reopened.Current.State);
        Assert.Equal(new[] { "inventory", "restart", "storage" }, reopened.Current.Receipts.Select(r => r.StepId));
    }

    [Fact]
    public async Task LeftoverDraftDoesNotReplaceLastDurableCheckpoint()
    {
        var engine = await StartAsync();
        var original = Directory.GetFiles(_root, "*.json").Single();
        var orphan = original + ".orphan.tmp";
        await File.WriteAllTextAsync(orphan, "{ incomplete write");
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal(engine.Current!.Revision, restored.Current!.Revision);
        Assert.Equal("inventory", restored.Next!.Id);
        Assert.True(File.Exists(orphan));
    }

    [Fact]
    public async Task SimulatedRebootRegistrationExpiresWithoutAuthorizingAResume()
    {
        static WorkflowPlan RebootPlan(WorkflowOptions _) => new("synthetic-expiry", 1, "Synthetic reboot",
            [new("reboot", "Reboot", WorkflowStepKind.Reboot)]);
        var reboot = new FakeReboot();
        var engine = Engine(reboot, RebootPlan);
        await engine.StartAsync(_scope, new());
        await engine.RecoverRebootAsync(_scope, _session);
        Assert.NotNull(reboot.Registration);
        _clock.Advance(TimeSpan.FromHours(2));
        reboot.Current = "boot-B";
        var reopened = Engine(reboot, RebootPlan);
        await reopened.RestoreAsync(_scope);
        await reopened.RecoverRebootAsync(_scope, _session);
        Assert.Equal(WorkflowState.Incomplete, reopened.Current!.State);
        Assert.Null(reboot.Registration);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.ResumeAsync(_scope));
    }

    private async Task<DurableWorkflow> StartAsync()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new());
        await engine.ConfirmOperatorAsync(_session);
        return engine;
    }

    private async Task<DiagnosticPermit> IntentAsync(DurableWorkflow engine)
    {
        await engine.AuthorizeAsync();
        var permit = Permit(engine);
        await engine.RecordIntentAsync(engine.Current!.Scope, _session, permit);
        return permit;
    }

    private DiagnosticPermit Permit(DurableWorkflow engine) => new(Guid.NewGuid(), engine.Current!.Scope.CaseId, _session,
        DurableWorkflow.Resolve(engine.Next!), _clock.GetUtcNow(), _clock.GetUtcNow().AddMinutes(2), ClaimedAtUtc: _clock.GetUtcNow());

    private static DiagnosticSubmission Result(DiagnosticPermit permit) => new(permit.Id, permit.ApprovedAtUtc,
        permit.ApprovedAtUtc, DiagnosticExecutionState.Completed, JsonSerializer.SerializeToElement(new { }), DiagnosticPrivilege.StandardUser);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _time = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _time;
        public void Advance(TimeSpan amount) => _time += amount;
    }

    private sealed class FakeReboot : IWorkflowRebootBoundary, IWorkflowResumeRegistrar
    {
        public string Current { get; set; } = "boot-A";
        public WorkflowResumeRegistration? Registration { get; private set; }
        public Task PrepareAsync(WorkflowResumeRegistration registration, CancellationToken token)
        {
            Registration = registration;
            return Task.CompletedTask;
        }
        public Task RemoveAsync(Guid executionId, CancellationToken token)
        {
            if (Registration?.ExecutionId == executionId) Registration = null;
            return Task.CompletedTask;
        }
        public Task<string> CaptureMarkerAsync(CancellationToken token) => Task.FromResult(Current);
        public Task<bool> IsSubsequentEnvironmentAsync(string marker, CancellationToken token) => Task.FromResult(Current != marker);
    }
}
