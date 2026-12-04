using System.Text.Json;
using System.Text.Json.Nodes;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class NewPcPreparationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TechForge-NewPc-" + Guid.NewGuid().ToString("N"));
    private readonly WorkflowScope _scope = new(Guid.NewGuid(), Guid.NewGuid(), "https://synthetic.invalid");
    private readonly Guid _session = Guid.NewGuid();
    private DurableWorkflow Engine() => new(new FileWorkflowCheckpointStore(_root));

    [Fact]
    public void DefaultsProduceDeterministicGatedPlanAndExclusiveOfficeChoice()
    {
        var defaultPlan = NewPcPreparation.Plan(new());
        Assert.Equal(defaultPlan.Steps.ToArray(), NewPcPreparation.Plan(new()).Steps.ToArray());
        Assert.Contains(defaultPlan.Steps, step => step.Operation == "prep.install.libreoffice");
        Assert.DoesNotContain(defaultPlan.Steps, step => step.Operation is "prep.install.office" or "prep.reboot");
        var office = NewPcPreparation.Plan(new(Updates: false, Chrome: false, ChromeDefault: false,
            Office: PreparationOffice.LicensedMicrosoftOffice));
        Assert.Contains(office.Steps, step => step.Operation == "prep.install.office");
        Assert.DoesNotContain(office.Steps, step => step.Operation is "prep.install.libreoffice" or "prep.browser.chrome" or "prep.update.install");
        Assert.Throws<InvalidDataException>(() => NewPcPreparation.Plan(new(Chrome: false)));
        Assert.Throws<InvalidDataException>(() => NewPcPreparation.Plan(new(MaximumUpdateCycles: 4)));
        Assert.All(defaultPlan.Steps.Where(s => s.Kind == WorkflowStepKind.ManualPreparation), step =>
        {
            Assert.False(NewPcPreparation.Require(step.Operation).ProductionAvailable);
            Assert.Throws<InvalidDataException>(() => DurableWorkflow.Resolve(step));
        });
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public async Task PreparationReopensAndRecordsManualWorkWithoutClaimingDeliveryReady()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Preparation: new()));
        await RunUntilAsync(engine, "prep.update.pending-reboot");
        await engine.RecordManualPreparationAsync(_session, reportedDone: false);
        Assert.Equal(WorkflowState.Paused, engine.Current!.State);
        var resumed = Engine();
        await resumed.RestoreAsync(_scope);
        await resumed.ResumeAsync(_scope);
        Assert.Equal("prep.update.pending-reboot", resumed.Next!.Id);
        await resumed.RecordManualPreparationAsync(_session, reportedDone: true);
        await RunUntilAsync(resumed);
        Assert.Equal(WorkflowState.ManualRemaining, resumed.Current!.State);
        Assert.Contains(resumed.Current.Receipts, item => item.StepId == "prep.install.chrome" && item.State == WorkflowStepState.ManualPending);
        Assert.Single(resumed.Current.Receipts, item => item.StepId == "inventory");
        Assert.All(resumed.Current.Receipts.Where(r => r.StepId.StartsWith("prep.", StringComparison.Ordinal)),
            item => Assert.Null(item.EvidenceId));
    }

    [Fact]
    public async Task InsufficientOrUnverifiedStorageStopsThePlanBeforeMaintenance()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Preparation: new()));
        await RunUntilAsync(engine, "storage-review");
        await engine.MarkUnavailableAsync(_session, "Synthetic insufficient space");
        Assert.Equal(WorkflowState.Incomplete, engine.Current!.State);
        Assert.DoesNotContain(engine.Current.Receipts, item => item.StepId == "check");
    }

    [Fact]
    public async Task OfficeWithoutReviewedConfigurationCannotRecordInstallation()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Preparation: new(Updates: false, Office: PreparationOffice.LicensedMicrosoftOffice)));
        await RunUntilAsync(engine, "prep.install.office");
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.RecordManualPreparationAsync(_session, reportedDone: true));
        await engine.RecordManualPreparationAsync(_session, reportedDone: false);
        Assert.Equal(WorkflowStepState.ManualPending, engine.Current!.Receipts[^1].State);
    }

    [Fact]
    public async Task SupportsLegacyJournalAndArchivesOnlyAnExplicitResolvedRun()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new());
        var original = Directory.GetFiles(_root, "*.json").Single();
        var legacy = JsonNode.Parse(await File.ReadAllTextAsync(original))!.AsObject();
        legacy["Options"]!.AsObject().Remove("Preparation");
        await File.WriteAllTextAsync(original, legacy.ToJsonString());
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Null(restored.Current!.Options.Preparation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.StartAsync(_scope,
            new(Preparation: new()), replaceCompletedRun: restored.Current.Id));
        await restored.CancelAsync();
        var previousId = restored.Current.Id;
        await Assert.ThrowsAsync<InvalidOperationException>(() => restored.StartAsync(_scope, new(Preparation: new())));
        await restored.StartAsync(_scope, new(Preparation: new()), replaceCompletedRun: previousId);
        Assert.NotEqual(previousId, restored.Current!.Id);
        var archive = Assert.Single(Directory.GetFiles(_root, "*.archived"));
        Assert.Equal(previousId, JsonSerializer.Deserialize<WorkflowCheckpoint>(await File.ReadAllTextAsync(archive))!.Id);
        var reopened = Engine();
        await reopened.RestoreAsync(_scope);
        Assert.Equal(NewPcPreparation.Id, reopened.Current!.DefinitionId);
    }

    [Fact]
    public async Task RequiredDiagnosticFailureIsDistinctFromIncompleteAndCancelled()
    {
        var engine = Engine();
        await engine.StartAsync(_scope, new(Preparation: new()));
        await engine.ConfirmOperatorAsync(_session);
        await engine.AuthorizeAsync();
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), _scope.CaseId, _session, DurableWorkflow.Resolve(engine.Next!),
            now, now.AddMinutes(2), ClaimedAtUtc: now);
        await engine.RecordIntentAsync(_scope, _session, permit);
        await engine.RecordResultAsync(new(permit.Id, now, now, DiagnosticExecutionState.Failed,
            JsonSerializer.SerializeToElement(new { }), DiagnosticPrivilege.StandardUser), true, "Synthetic failure");
        var restored = Engine();
        await restored.RestoreAsync(_scope);
        Assert.Equal(WorkflowState.Failed, restored.Current!.State);
        Assert.Null(restored.Next);
        Assert.Equal(WorkflowStepState.Failed, restored.Current.Receipts[^1].State);
    }

    [Theory]
    [InlineData(false, true, true, 1000)]
    [InlineData(true, false, true, 1000)]
    [InlineData(true, true, false, 1000)]
    [InlineData(true, true, true, 10)]
    public void FutureReadinessPolicyRejectsUnreviewedOrInsufficientPrerequisites(bool policy, bool admin, bool reviewed, int free) =>
        Assert.False(PreparationProviderPolicy.IsReady(new(policy, true, admin, false, reviewed, free, 100, false)));

    [Fact]
    public async Task FakeUpdateProviderRejectsChangedSelectionAndNeverRepeatsPartialOrRebootOutcomes()
    {
        var eligible = new PreparationUpdate(new(Guid.NewGuid(), 1), PreparationUpdateClass.Security, true, false, true);
        IPreparationWindowsUpdates provider = new FakeUpdates(eligible);
        Assert.True(PreparationProviderPolicy.IsReady(await provider.ReadinessAsync(default)));
        var discovered = await provider.DiscoverAsync(default);
        var approved = PreparationProviderPolicy.Eligible(discovered);
        Assert.Equal(eligible.Identity, Assert.Single(approved));
        Assert.False(PreparationProviderPolicy.SelectionMatches([eligible.Identity with { Revision = 2 }], discovered));
        Assert.True(PreparationProviderPolicy.SelectionMatches(approved, discovered));
        Assert.Equal(PreparationProviderState.Completed, (await provider.DownloadAsync(approved, default)).State);
        var installed = await provider.InstallAsync(approved, default);
        Assert.Equal(PreparationProviderState.Partial, installed.State);
        Assert.True(installed.RebootRequired);
        var verified = await provider.IsInstalledAsync(eligible.Identity, default);
        Assert.False(PreparationProviderPolicy.CanStartAnotherCycle(1, 3, installed, verified));
        Assert.False(PreparationProviderPolicy.CanStartAnotherCycle(3, 3, new(PreparationProviderState.Completed, false), true));
        Assert.True(PreparationProviderPolicy.CanStartAnotherCycle(2, 3, new(PreparationProviderState.Completed, false), true));
    }

    [Fact]
    public async Task FakeInstallerRequiresExactPackageAndIndependentRegistration()
    {
        var definition = NewPcPreparation.Require("prep.install.chrome");
        var candidate = new PreparationPackageCandidate("Google.Chrome", "winget", "Google LLC", "123.4", true, true, true, true);
        Assert.True(PreparationProviderPolicy.PackageMatches(definition, candidate));
        Assert.False(PreparationProviderPolicy.PackageMatches(definition, candidate with { PackageId = "Other.Package" }));
        Assert.False(PreparationProviderPolicy.PackageMatches(definition, candidate with { Version = "1 --override" }));
        Assert.False(PreparationProviderPolicy.PackageMatches(definition, candidate with { SignatureVerified = false }));
        IPreparationInstaller provider = new FakeInstaller();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.InstallAsync(candidate, cancellation.Token));
        var result = await provider.InstallAsync(candidate, default);
        Assert.False(PreparationProviderPolicy.ConfirmedInstallation(result, await provider.VerifyRegistrationAsync(candidate, default)));
        Assert.False(PreparationProviderPolicy.ConfirmedInstallation(new(PreparationProviderState.Unknown, false), true));
        IPreparationInstaller registered = new FakeInstaller(registered: true);
        Assert.True(PreparationProviderPolicy.ConfirmedInstallation(await registered.InstallAsync(candidate, default),
            await registered.VerifyRegistrationAsync(candidate, default)));
    }

    private async Task RunUntilAsync(DurableWorkflow engine, string? stopId = null)
    {
        while (engine.Next is { } step && step.Id != stopId)
        {
            if (step.Kind == WorkflowStepKind.Operator) await engine.ConfirmOperatorAsync(_session);
            else if (step.Kind == WorkflowStepKind.ManualPreparation)
                await engine.RecordManualPreparationAsync(_session, reportedDone: step.Operation == "prep.update.pending-reboot");
            else
            {
                await engine.AuthorizeAsync();
                var now = DateTimeOffset.UtcNow;
                var permit = new DiagnosticPermit(Guid.NewGuid(), _scope.CaseId, _session, DurableWorkflow.Resolve(step),
                    now, now.AddMinutes(2), ClaimedAtUtc: now);
                await engine.RecordIntentAsync(_scope, _session, permit);
                await engine.RecordResultAsync(new(permit.Id, now, now, DiagnosticExecutionState.Completed,
                    JsonSerializer.SerializeToElement(new { }), DiagnosticPrivilege.Elevated), true, "Synthetic result");
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeUpdates(PreparationUpdate eligible) : IPreparationWindowsUpdates
    {
        public Task<PreparationReadiness> ReadinessAsync(CancellationToken token) =>
            Task.FromResult(new PreparationReadiness(true, true, true, false, true, 1000, 100, false));
        public Task<IReadOnlyList<PreparationUpdate>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PreparationUpdate>>([eligible,
                eligible with { Identity = new(Guid.NewGuid(), 1), Classification = PreparationUpdateClass.Firmware },
                eligible with { Identity = new(Guid.NewGuid(), 1), Optional = true },
                eligible with { Identity = new(Guid.NewGuid(), 1), AgreementsAccepted = false }]);
        public Task<PreparationProviderResult> DownloadAsync(IReadOnlyList<UpdateIdentity> reviewed, CancellationToken token) =>
            Task.FromResult(new PreparationProviderResult(PreparationProviderState.Completed, false));
        public Task<PreparationProviderResult> InstallAsync(IReadOnlyList<UpdateIdentity> reviewed, CancellationToken token) =>
            Task.FromResult(new PreparationProviderResult(PreparationProviderState.Partial, true));
        public Task<bool> IsInstalledAsync(UpdateIdentity identity, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class FakeInstaller(bool registered = false) : IPreparationInstaller
    {
        public Task<PreparationProviderResult> InstallAsync(PreparationPackageCandidate package, CancellationToken token) =>
            token.IsCancellationRequested ? Task.FromCanceled<PreparationProviderResult>(token) :
            Task.FromResult(new PreparationProviderResult(PreparationProviderState.Completed, false));
        public Task<bool> VerifyRegistrationAsync(PreparationPackageCandidate package, CancellationToken token) => Task.FromResult(registered);
    }
}
