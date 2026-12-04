using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class DiagnosticSequenceTests
{
    private static SequenceContext Context() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    private static SequenceDisk Disk(bool direct = true, bool critical = false) =>
        new(Guid.NewGuid(), Guid.NewGuid().ToString("D"), "Synthetic disk", direct, critical);

    [Fact]
    public async Task InventoryExpandsDeterministicallyAndPreservesCriticalFinding()
    {
        var sequence = new DiagnosticSequence();
        var context = Context();
        var disk = Disk();
        var actual = new List<SequenceOperation>();
        var evidence = Guid.NewGuid();
        await sequence.RunAsync(context, () => true, candidate => candidate == disk, () => [disk],
            (step, _) =>
            {
                actual.Add(step.Operation);
                return Task.FromResult(new SequenceOutcome(SequenceState.Completed,
                    Evidence: evidence, Critical: step.Operation == SequenceOperation.Inspect));
            });
        Assert.Equal(context, sequence.Context);
        Assert.Equal([SequenceOperation.Inventory, SequenceOperation.StorageInventory,
            SequenceOperation.Inspect, SequenceOperation.Interpret, SequenceOperation.Temperature], actual);
        Assert.Contains(sequence.Entries, x => x.Step.Operation == SequenceOperation.Smart && x.Outcome.State == SequenceState.SafetyStopped);
        Assert.Contains(sequence.Entries, x => x.Outcome.Evidence == evidence && x.Outcome.Critical);
        Assert.Equal(SequenceState.Incomplete, sequence.State);
        Assert.Equal(sequence.Total, sequence.Entries.Count);
    }

    [Fact]
    public async Task PauseWaitsForBoundaryAndResumeRevalidatesHandleWithoutReplaying()
    {
        var sequence = new DiagnosticSequence();
        var disk = Disk();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sequence.Changed += () => { if (sequence.State == SequenceState.Paused) paused.TrySetResult(); };
        bool current = true;
        var task = sequence.RunAsync(Context(), () => true, _ => current, () => [disk],
            async (step, token) =>
            {
                if (step.Operation == SequenceOperation.StorageInventory)
                {
                    ready.SetResult();
                    await release.Task.WaitAsync(token);
                }
                return new(SequenceState.Completed);
            });
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4));
        sequence.Pause();
        Assert.Equal(SequenceState.Pausing, sequence.State);
        release.SetResult();
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(4));
        current = false;
        sequence.Resume();
        await task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Single(sequence.Entries, e => e.Step.Operation == SequenceOperation.StorageInventory);
        Assert.All(sequence.Entries.Where(e => e.Step.Disk is not null), e => Assert.Equal(SequenceState.Skipped, e.Outcome.State));
    }

    [Fact]
    public async Task LocalCancellationReleasesOperationAndPreventsDuplicateExecution()
    {
        var sequence = new DiagnosticSequence();
        var context = Context();
        int calls = 0;
        var task = sequence.RunAsync(context, () => true, _ => true, () => [],
            async (_, token) =>
            {
                calls++;
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new(SequenceState.Completed);
            });
        await sequence.RunAsync(Context(), () => true, _ => true, () => [],
            (_, _) => throw new InvalidOperationException("Duplicate"));
        sequence.Stop();
        await task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(1, calls);
        Assert.Equal(SequenceState.Cancelled, sequence.State);
        Assert.Equal(SequenceState.Cancelled, Assert.Single(sequence.Entries).Outcome.State);
    }

    [Fact]
    public async Task SessionChangeStopsIndependentStepsAndKeepsEvidence()
    {
        var sequence = new DiagnosticSequence();
        var context = Context();
        var current = context;
        var evidence = Guid.NewGuid();
        await sequence.RunAsync(context, () => context == current, _ => true, () => [],
            (_, _) =>
            {
                current = current with { Session = Guid.NewGuid() };
                return Task.FromResult(new SequenceOutcome(SequenceState.Incomplete, Evidence: evidence));
            });
        Assert.Equal(SequenceState.Interrupted, sequence.State);
        Assert.Equal(evidence, Assert.Single(sequence.Entries).Outcome.Evidence);
    }

    [Fact]
    public async Task UnavailableAndDeniedOperationsStayDistinctFromCompleted()
    {
        var sequence = new DiagnosticSequence();
        var disk = Disk(direct: false);
        await sequence.RunAsync(Context(), () => true, _ => true, () => [disk],
            (step, _) => Task.FromResult(step.Operation == SequenceOperation.Temperature
                ? new SequenceOutcome(SequenceState.Skipped, "Consenso negato.")
                : new SequenceOutcome(SequenceState.Completed)));
        Assert.Contains(sequence.Entries, e => e.Step.Operation == SequenceOperation.Smart && e.Outcome.State == SequenceState.Unavailable);
        Assert.Contains(sequence.Entries, e => e.Step.Operation == SequenceOperation.Temperature && e.Outcome.State == SequenceState.Skipped);
    }

    [Fact]
    public async Task CenterUsesRegisteredOperationsAndNeverReadsDirectlyAfterDeniedConsent()
    {
        var (_, workspace, discovery, reliability, protocol) = StorageFixture.Create();
        var inventory = new FixtureInventory();
        var driver = new FixtureBackend();
        var environment = new TestEnvironment();
        var engine = new DiagnosticEngine(new([
            new InventoryTool(inventory), new SensorsTool(driver, true), .. StorageTool.Create(workspace)
        ]), environment);
        var interaction = new PreviewOnlyInteraction();
        var storage = new Center.StorageInspectorViewModel(engine, interaction, environment);
        var view = new Center.DiagnosticCenterViewModel(engine, interaction, storage);
        await view.StartSequenceAsync();
        Assert.Equal(1, inventory.Calls);
        Assert.Equal(1, discovery.Enumerations);
        Assert.Equal(1, reliability.Reads);
        Assert.Equal(0, protocol.Reads);
        Assert.Equal(0, driver.Opens);
        Assert.Contains(view.Sequence.Entries, x => x.Step.Operation == SequenceOperation.Interpret &&
            x.Outcome.State == SequenceState.Completed);
        Assert.Contains(view.Sequence.Entries, x => x.Step.Operation == SequenceOperation.Smart &&
            x.Outcome.State == SequenceState.Skipped);
    }

    private sealed class PreviewOnlyInteraction : Center.ILocalInteraction
    {
        private int _confirmations;
        public bool ConfirmMonitoring(string scope) => ++_confirmations == 1;
        public Task ExportAsync(byte[] json) => Task.CompletedTask;
    }
}
