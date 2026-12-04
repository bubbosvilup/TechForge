using System.Text.Json;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class WorkbenchBridgeTests
{
    [Fact]
    public async Task ReconciliationRenewsHandlesAndOnlyMatchesUniqueProviderIdentities()
    {
        var (engine, _, discovery, _, _) = StorageFixture.Create();
        DiscoveredStorageDisk Disk(uint number, string? identity) =>
            new(StorageFixture.Disk(), discovery.Target with { DiskNumber = number, ProviderIdentity = identity });
        async Task<IReadOnlyList<StorageDisk>> Enumerate(params DiscoveredStorageDisk[] disks)
        {
            discovery.Inventory = disks;
            return (await engine.ExecuteAsync("storage.enumerate", Fixture.Json())).Storage!.Disks;
        }
        var first = await Enumerate(Disk(0, "test-A"), Disk(1, "test-B"), Disk(2, null));
        var refreshed = await Enumerate(Disk(0, "test-B"), Disk(1, "test-A"), Disk(2, "replacement"));
        Assert.Equal(first[0].ContinuityId, refreshed[1].ContinuityId);
        Assert.Equal(first[1].ContinuityId, refreshed[0].ContinuityId);
        Assert.NotEqual(first[0].Id, refreshed[1].Id);
        Assert.Null(first[2].ContinuityId);
        Assert.Equal("New", refreshed[2].IdentityStatus);
        var ambiguous = await Enumerate(Disk(0, "test-A"), Disk(1, "test-A"));
        Assert.All(ambiguous, disk => { Assert.Null(disk.ContinuityId); Assert.Equal("Ambiguous", disk.IdentityStatus); });
    }

    [Fact]
    public async Task SelectedSmartUsesOnlyTheDiskFromTheCurrentBoundInventory()
    {
        var (engine, _, _, reliability, protocol) = StorageFixture.Create();
        var runner = new DiagnosticRunner(new SharedDiagnosticCollector(engine, new RejectSupplementary()));
        var inventory = Permit("storage");
        var result = await runner.RunAsync(inventory, inventory.CaseId, inventory.SessionId, true, default);
        var snapshot = result.Output.GetProperty("Acquisition")[0].GetProperty("ExecutionId").GetGuid();
        var disk = result.Output.GetProperty("PhysicalDisks")[0].GetProperty("Id").GetGuid();
        var smart = new DiagnosticSelection("storage.smart.read", 1, DiagnosticRunner.Empty, new(snapshot, disk));
        var permit = inventory with { Id = Guid.NewGuid(), Operation = smart };
        var wrong = permit with { Id = Guid.NewGuid(), Operation = smart with { Component = new(snapshot, Guid.NewGuid()) } };
        Assert.Equal(DiagnosticExecutionState.Unavailable,
            (await runner.RunAsync(wrong, wrong.CaseId, wrong.SessionId, true, default)).State);
        Assert.Equal(0, protocol.Reads);
        var inspected = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        Assert.Equal(DiagnosticExecutionState.Completed, inspected.State);
        Assert.Equal("Available", inspected.Output.GetProperty("Smart")[0].GetProperty("Availability").GetString());
        Assert.Equal(1, protocol.Reads);
        Assert.Equal(1, reliability.Reads);
        var analysis = permit with { Id = Guid.NewGuid(), Operation = smart with { Id = "storage.health.analyze" } };
        Assert.Equal(DiagnosticExecutionState.Completed,
            (await runner.RunAsync(analysis, analysis.CaseId, analysis.SessionId, true, default)).State);
        Assert.Equal(1, protocol.Reads);
        await runner.RunAsync(inventory with { Id = Guid.NewGuid() }, inventory.CaseId, inventory.SessionId, true, default);
        Assert.Equal(DiagnosticExecutionState.Unavailable,
            (await runner.RunAsync(permit with { Id = Guid.NewGuid() }, permit.CaseId, permit.SessionId, true, default)).State);
        Assert.Equal(1, protocol.Reads);
    }

    [Fact]
    public async Task StorageAliasUsesSharedEngineAndDoesNotAccompanyEnumerationWithSmart()
    {
        var (engine, _, discovery, _, protocol) = StorageFixture.Create();
        var runner = new DiagnosticRunner(new SharedDiagnosticCollector(engine, new RejectSupplementary()));
        var permit = Permit("storage");
        var result = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        DiagnosticRegistry.ValidateResult(permit, result);
        Assert.Equal(DiagnosticExecutionState.Completed, result.State);
        Assert.Equal("Healthy", result.Output.GetProperty("PhysicalDisks")[0].GetProperty("WindowsHealth").GetString());
        Assert.Contains("non acquisito", result.Output.GetProperty("Smart")[0].GetProperty("Availability").GetString());
        Assert.Equal(1, discovery.Enumerations);
        Assert.Equal(0, protocol.Reads);
        Assert.DoesNotContain(discovery.Target.Fingerprint, result.Output.GetRawText());
    }

    [Fact]
    public async Task InventoryAliasUsesOnlyTheBoundRunAndRetainsPartialState()
    {
        var inventory = new FixtureInventory { ThrowAfterEvidence = true };
        var engine = new DiagnosticEngine(new([new InventoryTool(inventory)]), new TestEnvironment());
        var runner = new DiagnosticRunner(new SharedDiagnosticCollector(engine, new RejectSupplementary()));
        var permit = Permit("system");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(permit, permit.CaseId, Guid.NewGuid(), true, default));
        var result = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        Assert.Equal("Partial", result.Output.GetProperty("Acquisition")[0].GetProperty("State").GetString());
        Assert.Equal("Synthetic processor", result.Output.GetProperty("Components")[0].GetProperty("Model").GetString());
        Assert.Equal(1, inventory.Calls);
    }

    [Fact]
    public async Task MonitoringRequiresLocalApprovalAndProjectsOnlyBoundedSummaries()
    {
        var fixture = new FixtureBackend();
        var engine = new DiagnosticEngine(new([new SensorsTool(fixture, true)]), new TestEnvironment());
        var runner = new DiagnosticRunner(new SharedDiagnosticCollector(engine, new RejectSupplementary()));
        var permit = Permit("temperature");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(permit, permit.CaseId, permit.SessionId, false, default));
        Assert.Equal(0, fixture.Opens);
        var result = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        Assert.Equal(DiagnosticExecutionState.Completed, result.State);
        var summary = result.Output.GetProperty("TemperatureSummary")[0];
        Assert.False(summary.TryGetProperty("Points", out _));
        Assert.InRange(fixture.Reads, 1, 5);
        Assert.Equal(1, fixture.Disposals);
        DiagnosticRegistry.ValidateResult(permit, result);
    }

    [Fact]
    public async Task ThermalProgressStaysLocalAndCancellationWaitsForRelease()
    {
        var fixture = new FixtureBackend();
        var engine = new DiagnosticEngine(new([new SensorsTool(fixture, true)]), new TestEnvironment());
        var collector = new SharedDiagnosticCollector(engine, new RejectSupplementary());
        var runner = new DiagnosticRunner(collector);
        var permit = Permit("temperature");
        using var cancellation = new CancellationTokenSource();
        var firstSample = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new SignalProgress(firstSample);
        Task<JsonElement> Collect(DiagnosticPermit request, CancellationToken token) =>
            collector.CollectAsync(request, progress, token);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(permit, Guid.NewGuid(), permit.SessionId, true, cancellation.Token, Collect));
        Assert.Equal(0, fixture.Opens);
        var pending = runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, cancellation.Token, Collect);
        await firstSample.Task.WaitAsync(TimeSpan.FromSeconds(4));
        cancellation.Cancel();
        var stopped = await pending.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(DiagnosticExecutionState.Cancelled, stopped.State);
        Assert.Empty(stopped.Output.EnumerateObject());
        Assert.Equal(1, fixture.Opens);
        Assert.Equal(1, fixture.Disposals);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default, Collect));
    }

    [Fact]
    public void ThermalStorageAssociationsRequireUnambiguousInventoryAndFreshFingerprint()
    {
        var (_, _, discovery, _, _) = StorageFixture.Create();
        var first = new DiscoveredStorageDisk(StorageFixture.Disk() with { Id = "a" },
            discovery.Target with { ProviderIdentity = "first", Fingerprint = "original" });
        var second = first with { Disk = first.Disk with { Id = "b" },
            Target = first.Target with { ProviderIdentity = "second", Fingerprint = "other" } };
        var current = new[] { ("device-2", (string?)"first", "original"), ("device-1", (string?)"second", "other") };
        var links = new[] { ("device-1", "counter-x"), ("device-2", "counter-y") };
        var matches = WindowsStorageDiscovery.MatchThermalAssociations([first, second], current, links);
        Assert.Equal("a", matches["counter-y"]);
        Assert.Equal("b", matches["counter-x"]);
        current[0] = ("device-2", "first", "replacement");
        Assert.DoesNotContain("counter-y", WindowsStorageDiscovery.MatchThermalAssociations([first], current, links));
        current[0] = ("device-2", "second", "other");
        Assert.Empty(WindowsStorageDiscovery.MatchThermalAssociations([second], current, links));
        Assert.Empty(WindowsStorageDiscovery.MatchThermalAssociations(
            [first with { Target = first.Target with { ProviderIdentity = null } }], current, links));
    }

    private sealed class SignalProgress(TaskCompletionSource signal) : IProgress<TechForge.Diagnostics.DiagnosticResult>
    {
        public void Report(TechForge.Diagnostics.DiagnosticResult value) => signal.TrySetResult();
    }

    [Fact]
    public async Task ComponentIdentitySeparatesTargetsSnapshotsAndIdenticalDevices()
    {
        var (engine, _, _, _, _) = StorageFixture.Create();
        var snapshot = await engine.ExecuteAsync("storage.enumerate", Fixture.Json());
        var disk = snapshot.Storage!.Disks[0];
        var both = snapshot with { Storage = snapshot.Storage with { Disks = [disk, disk with { Id = Guid.NewGuid().ToString() }] } };
        var target = Guid.NewGuid();
        var session = Guid.NewGuid();
        var components = ComponentInventory.Project(target, session, both);
        Assert.Equal(2, components.Count);
        Assert.Equal(components[0].Label, components[1].Label);
        Assert.NotEqual(components[0].Identity, components[1].Identity);
        Assert.NotEqual(components[0].Identity, ComponentInventory.Project(Guid.NewGuid(), session, both)[0].Identity);
        Assert.NotEqual(components[0].Identity,
            ComponentInventory.Project(target, session, both with { ExecutionId = Guid.NewGuid() })[0].Identity);
    }

    [Fact]
    public void RunningOrCancellationPreservesCriticalFindingWithinTheOriginalIdentity()
    {
        var component = new ComponentIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "disk");
        var critical = new StorageFinding("critical", StorageHealth.Critical, [], null, "Synthetic", "Synthetic warning", false);
        var original = new ComponentDiagnosticObservation(component, Guid.NewGuid(), DateTimeOffset.UtcNow,
            ComponentCoverage.Partial, [critical]);
        var newer = original with { ExecutionId = Guid.NewGuid(), ObservedAt = original.ObservedAt.AddSeconds(1),
            Coverage = ComponentCoverage.Unavailable, Findings = [] };
        var running = ComponentDiagnosticState.Project(component, ComponentExecutionState.Running, [original]);
        var cancelled = ComponentDiagnosticState.Project(component, ComponentExecutionState.Cancelled, [newer, original]);
        Assert.Equal(ComponentFindingState.Critical, running.Finding);
        Assert.Equal(ComponentFindingState.Critical, cancelled.Finding);
        Assert.Equal(ComponentCoverage.Unavailable, cancelled.Coverage);
        Assert.Equal(new[] { original, newer }, cancelled.History);
        Assert.Equal(ComponentFindingState.Unknown,
            ComponentDiagnosticState.Project(component with { TargetId = Guid.NewGuid() }, ComponentExecutionState.Idle, [original]).Finding);
    }

    [Fact]
    public async Task SequenceDispatchUsesExactWorkbenchInventoryAndRejectsCrossCasePermits()
    {
        var (engine, _, _, reliability, protocol) = StorageFixture.Create();
        var collector = new SharedDiagnosticCollector(engine, new RejectSupplementary());
        var runner = new DiagnosticRunner(collector);
        var inventory = Permit("storage");
        var enumerated = await runner.RunAsync(inventory, inventory.CaseId, inventory.SessionId, true, default);
        var snapshot = enumerated.Output.GetProperty("Acquisition")[0].GetProperty("ExecutionId").GetGuid();
        var id = enumerated.Output.GetProperty("PhysicalDisks")[0].GetProperty("Id").GetGuid();
        var inspect = new DiagnosticSelection("storage.inspect", 1, DiagnosticRunner.Empty, new(snapshot, id));
        var wrong = inventory with { Id = Guid.NewGuid(), CaseId = Guid.NewGuid(), Operation = inspect };
        Assert.Equal(DiagnosticExecutionState.Unavailable, (await runner.RunAsync(wrong, wrong.CaseId,
            wrong.SessionId, true, default, collector.CollectAsync, awaitBoundRelease: true)).State);
        var expired = inventory with { Id = Guid.NewGuid(), ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1), Operation = inspect };
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(expired, expired.CaseId,
            expired.SessionId, true, default, collector.CollectAsync, awaitBoundRelease: true));
        Assert.Equal(0, reliability.Reads);
        var permitted = inventory with { Id = Guid.NewGuid(), Operation = inspect };
        var result = await runner.RunAsync(permitted, permitted.CaseId, permitted.SessionId, true, default,
            collector.CollectAsync, awaitBoundRelease: true);
        Assert.Equal(DiagnosticExecutionState.Completed, result.State);
        Assert.Equal(permitted.Id, result.PermitId);
        Assert.Equal(1, reliability.Reads);
        Assert.Equal(0, protocol.Reads);
    }

    private static DiagnosticPermit Permit(string capability) => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        new(capability, 1, DiagnosticRunner.Empty), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1));

    private sealed class RejectSupplementary : IDiagnosticCollector
    {
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public Task<JsonElement> CollectAsync(string capability, CancellationToken token) =>
            throw new InvalidOperationException("The legacy collector must not receive this operation.");
    }
}
