using System.Text.Json;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class NotebookOptimizationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TechForge-Notebook-" + Guid.NewGuid().ToString("N"));
    private readonly WorkflowScope _scope = new(Guid.NewGuid(), Guid.NewGuid(), "https://synthetic.invalid");
    private readonly Guid _session = Guid.NewGuid();
    private DurableWorkflow Engine() => new(new FileWorkflowCheckpointStore(_root));

    [Fact]
    public void PlansAlwaysReviewStorageAndPairTheBaselineSteps()
    {
        var plan = NotebookOptimization.Plan(new());
        Assert.Equal(plan.Steps.ToArray(), NotebookOptimization.Plan(new()).Steps.ToArray());
        Assert.Equal(2, plan.Steps.Count(NotebookOptimization.IsBaseline));
        Assert.DoesNotContain(plan.Steps, step => step.Operation == "notebook.cleanup.review");
        var explicitPlan = NotebookOptimization.Plan(new(Baselines: false, Cleanup: true, Filesystem: true));
        Assert.Contains(explicitPlan.Steps, step => step.Id == "storage-review");
        Assert.DoesNotContain(explicitPlan.Steps, NotebookOptimization.IsBaseline);
        Assert.Throws<InvalidDataException>(() => NotebookOptimization.Plan(new(Integrity: false, RepairReview: true)));
        Assert.All(explicitPlan.Steps.Where(s => s.Kind == WorkflowStepKind.ManualOptimization), step =>
        {
            Assert.False(NotebookOptimization.Require(step.Operation).ProductionAvailable);
            Assert.Throws<InvalidDataException>(() => DurableWorkflow.Resolve(step));
        });
        Assert.All(DiagnosticRegistry.BlockedRepairs, definition =>
            Assert.Throws<ArgumentException>(() => DiagnosticRegistry.Require(new(definition.Id, 1, DiagnosticRunner.Empty))));
    }

    [Fact]
    public async Task PersistsInitialBaselineAndComparesASecondAuthorizedAggregateSnapshot()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Notebook: new(Integrity: false, Startup: false, Power: false)));
        await Until(engine, NotebookOptimization.FirstBaseline);
        await Submit(engine, Counters(20, 500), new(NotebookPower.Ac, true));
        var reopened = Engine();
        await reopened.RestoreAsync(_scope);
        var first = reopened.Current!.Receipts.Single(r => r.StepId == NotebookOptimization.FirstBaseline).Baseline;
        Assert.Equal(20d, first!.CpuPercent);
        Assert.Equal(_scope, first.Scope);
        await reopened.RecordManualOptimizationAsync(_session, true);
        await Submit(reopened, Counters(10, 750), new(NotebookPower.Ac, true));
        await reopened.ConfirmOperatorAsync(_session);
        Assert.Equal(WorkflowState.ManualRemaining, reopened.Current.State);
        var final = reopened.Current.Receipts.Single(r => r.StepId == NotebookOptimization.LastBaseline).Baseline;
        var diff = NotebookPerformance.Compare(first, final);
        Assert.Equal(BaselineValidity.Comparable, diff.Validity);
        Assert.Equal(-10d, diff.Metrics.Single(m => m.Metric == BaselineMetric.CpuPercent).Absolute);
        Assert.Equal(50d, diff.Metrics.Single(m => m.Metric == BaselineMetric.AvailableMemoryMiB).RelativePercent);
    }

    [Fact]
    public async Task CriticalStorageStopsNotebookWorkflowAndNoBaselineCanStart()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Notebook: new()));
        await Until(engine, "storage");
        await Submit(engine, JsonSerializer.SerializeToElement(new { PhysicalDisks = new[] { new { WindowsHealth = "Unhealthy" } } }));
        Assert.Equal(WorkflowState.Incomplete, engine.Current!.State);
        Assert.Null(engine.Next);
        Assert.Equal(WorkflowStepState.SafetyStopped, engine.Current.Receipts[^1].State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AuthorizeAsync());
    }

    [Fact]
    public async Task UnknownStorageCanBeRejectedWithoutCreatingASmartFinding()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Notebook: new()));
        await Until(engine, "storage-review");
        Assert.Equal(WorkflowState.WaitingOperator, engine.Current!.State);
        await engine.MarkUnavailableAsync(_session, "Evidenze SMART assenti nel caso sintetico.");
        Assert.Equal(WorkflowState.Incomplete, engine.Current.State);
        Assert.Contains("SMART", engine.Current.Receipts[^1].Reason);
    }

    [Fact]
    public void ComparabilityRequiresSameScopeSessionConditionsAndDefinitions()
    {
        var sample = Sample(0, 100);
        var after = Sample(5, 200);
        var diff = NotebookPerformance.Compare(sample, after);
        Assert.Equal(BaselineValidity.Comparable, diff.Validity);
        Assert.Null(diff.Metrics[0].RelativePercent);
        Assert.Equal(5d, diff.Metrics[0].Absolute);
        Assert.Equal(BaselineValidity.NonComparable, NotebookPerformance.Compare(sample, after with { SessionId = Guid.NewGuid() }).Validity);
        Assert.Equal(BaselineValidity.NonComparable, NotebookPerformance.Compare(sample, after with { Scope = _scope with { TargetId = Guid.NewGuid() } }).Validity);
        Assert.Equal(BaselineValidity.NonComparable, NotebookPerformance.Compare(sample, after with { Definition = "different" }).Validity);
        Assert.Equal(BaselineValidity.NonComparable, NotebookPerformance.Compare(sample, after with { Conditions = new(NotebookPower.Battery, true) }).Validity);
        Assert.Equal(BaselineValidity.Limited, NotebookPerformance.Compare(sample, after with { Conditions = new() }).Validity);
        Assert.Equal(BaselineValidity.Missing, NotebookPerformance.Compare(sample, null).Validity);
    }

    [Fact]
    public async Task AggregateCollectorNeverQueriesOrAcceptsProcessOutput()
    {
        var source = new FakeWindowsSource();
        var output = await new WindowsDiagnostics(source).CollectAsync(NotebookOptimization.BaselineOperation, default);
        Assert.Equal(new[] { "CPU", "Memory", "Disk" }, source.Tables);
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), _scope.CaseId, _session,
            new(NotebookOptimization.BaselineOperation, 1, DiagnosticRunner.Empty), now, now.AddMinutes(2));
        var result = new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.StandardUser);
        DiagnosticRegistry.ValidateResult(permit, result);
        Assert.Throws<ArgumentException>(() => DiagnosticRegistry.ValidateResult(permit, result with
        { Output = JsonSerializer.SerializeToElement(new { Processes = new[] { new { Name = "synthetic" } } }) }));
    }

    [Fact]
    public void CleanupPreviewRejectsUntrackedLockedReparseAndEscapingEntries()
    {
        var reviewed = new NotebookTemporaryFile(Guid.NewGuid(), Guid.NewGuid(), "session/log-01.tmp", 512, true, false, false);
        var wrong = new[]
        {
            reviewed with { File = Guid.NewGuid(), RelativePath = "../Documents/file" },
            reviewed with { File = Guid.NewGuid(), RelativePath = "C:/file" },
            reviewed with { File = Guid.NewGuid(), RelativePath = "session/AUX.txt" },
            reviewed with { File = Guid.NewGuid(), RelativePath = "session/file", ReparsePointOrAncestor = true },
            reviewed with { File = Guid.NewGuid(), RelativePath = "session/locked", Locked = true },
            reviewed with { File = Guid.NewGuid(), RelativePath = "session/unknown", OwnedByTool = false }
        };
        Assert.Equal(reviewed, Assert.Single(NotebookCleanupPolicy.Preview(reviewed.Root, [reviewed, .. wrong])));
        Assert.False(NotebookCleanupPolicy.IsSameEligibleFile(reviewed.Root, reviewed, reviewed with { File = Guid.NewGuid() }));
        Assert.Null(NotebookCleanupPolicy.VerifiedReclaimedBytes(reviewed, true, false, 512));
        Assert.Equal(128, NotebookCleanupPolicy.VerifiedReclaimedBytes(reviewed, true, true, 128));
    }

    [Fact]
    public void ScanAndOptimizationRequireExactVolumeConsentAndMediaSupport()
    {
        var volume = new NotebookVolume(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "NTFS", true, true,
            NotebookMedia.SolidState, false, NotebookStorageSafety.ReviewedWithinScope, 1000);
        bool Eligible(NotebookVolume candidate, NotebookVolumeAction operation = NotebookVolumeAction.OnlineNtfsScan, bool authorized = true) =>
            NotebookVolumePolicy.IsEligible(candidate, candidate, operation, 100, true, authorized);
        Assert.True(Eligible(volume));
        Assert.False(Eligible(volume, authorized: false));
        Assert.False(Eligible(volume with { FileSystem = "exFAT" }));
        Assert.False(Eligible(volume with { Safety = NotebookStorageSafety.Critical }));
        Assert.False(Eligible(volume, NotebookVolumeAction.MediaAwareOptimization));
        Assert.True(Eligible(volume with { TrimSupported = true }, NotebookVolumeAction.MediaAwareOptimization));
        Assert.False(NotebookVolumePolicy.IsEligible(volume, volume with { Snapshot = Guid.NewGuid() },
            NotebookVolumeAction.OnlineNtfsScan, 100, true, true));
    }

    [Fact]
    public void StartupAndConfigurationPoliciesRejectProtectedEntriesAndOtherProfiles()
    {
        var entry = new NotebookStartupObservation(Guid.NewGuid(), "Synthetic", null, "Fixture", true, true, NotebookStartupRole.Security);
        Assert.False(NotebookConfigurationPolicy.EligibleForFutureStartupReview(entry));
        Assert.False(NotebookConfigurationPolicy.EligibleForFutureStartupReview(entry with { Role = NotebookStartupRole.Accessibility }));
        Assert.False(NotebookConfigurationPolicy.EligibleForFutureStartupReview(entry with { Role = NotebookStartupRole.Unknown }));
        Assert.True(NotebookConfigurationPolicy.EligibleForFutureStartupReview(entry with { Role = NotebookStartupRole.OrdinaryApplication }));
        var change = new NotebookPreferenceChange(Guid.NewGuid(), NotebookPreference.Animation, "On", "Off");
        Assert.True(NotebookConfigurationPolicy.CanReviewReversibleChange(change.ProfileId, change));
        Assert.False(NotebookConfigurationPolicy.CanReviewReversibleChange(Guid.NewGuid(), change));
        Assert.False(NotebookConfigurationPolicy.CanReviewReversibleChange(change.ProfileId,
            change with { Setting = NotebookPreference.PowerMode, Before = "Balanced", After = "HighPerformance" }));
    }

    private NotebookBaseline Sample(double cpu, double memory) => NotebookPerformance.Capture(_scope, _session,
        new(Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DiagnosticExecutionState.Completed,
            Counters(cpu, memory), DiagnosticPrivilege.StandardUser), new(NotebookPower.Ac, true));

    private static JsonElement Counters(double cpu, double memory) => JsonSerializer.SerializeToElement(new
    {
        CPU = new[] { new { PercentProcessorTime = cpu.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
        Memory = new[] { new { AvailableMBytes = memory.ToString(System.Globalization.CultureInfo.InvariantCulture) } }
    });

    private async Task Until(DurableWorkflow engine, string stepId)
    {
        while (engine.Next is { } step && step.Id != stepId)
        {
            if (step.Kind == WorkflowStepKind.Operator) await engine.ConfirmOperatorAsync(_session);
            else await Submit(engine, DiagnosticRunner.Empty);
        }
        Assert.Equal(stepId, engine.Next?.Id);
    }

    private async Task Submit(DurableWorkflow engine, JsonElement result, NotebookConditions? conditions = null)
    {
        await engine.AuthorizeAsync();
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), _scope.CaseId, _session, DurableWorkflow.Resolve(engine.Next!),
            now, now.AddMinutes(2), ClaimedAtUtc: now);
        await engine.RecordIntentAsync(_scope, _session, permit);
        await engine.RecordResultAsync(new(permit.Id, now, now, DiagnosticExecutionState.Completed, result,
            DiagnosticPrivilege.StandardUser), true, "Synthetic evidence", notebookConditions: conditions);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeWindowsSource : IWindowsDiagnosticSource
    {
        public List<string> Tables { get; } = [];
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public List<Dictionary<string, string>> Read(WindowsDiagnosticQuery query, CancellationToken token)
        {
            Tables.Add(query.Table);
            return [query.Fields.Split(',').ToDictionary(field => field, _ => "10")];
        }
    }
}
