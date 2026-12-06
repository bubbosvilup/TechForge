using System.IO;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class HardwareVerificationTests
{
    private static MemoryVerificationPlan Plan(string set = "Standard") => new(16, 2, 60, "Virtual", set);

    [Theory]
    [InlineData("Standard", 36)]
    [InlineData("Extended", 292)]
    public void SyntheticRegionReceivesEveryApprovedSweepIncludingMarchAndWalkingBits(string set, int operations)
    {
        using var region = new SyntheticMemory(65539);
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan(set), region, _ => { }, CancellationToken.None);
        Assert.Equal("Completed", result.State);
        Assert.Equal(operations, result.CompletedOperations);
        Assert.Equal(2, result.CompletedPasses);
        Assert.Equal(region.Bytes * operations, result.ComparedBytes);
        Assert.Equal(0, result.Mismatches);
        Assert.Null(result.FirstMismatchByteOffset);
        Assert.All(region.Words, word => Assert.Equal(VerificationAlgorithms.Expected(set == "Standard" ? 17 : 145, 0, 1), word));
    }

    [Theory]
    [InlineData(0, 56)] // corrupt first all-zero compare
    [InlineData(13, 56)] // ascending March read/write
    [InlineData(15, 56)] // descending March read/write
    [InlineData(18, 56)] // walking one
    [InlineData(82, 56)] // walking zero
    public void SyntheticReadbackFaultStopsAtFirstRelativeOffset(int operation, long offset)
    {
        using var region = new SyntheticMemory(32) { CorruptAtCall = operation < 13 ? operation * 2 + 2 :
            operation < 18 ? 26 + operation - 12 : 31 + (operation - 18) * 2 + 2 };
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan("Extended"), region, _ => { }, CancellationToken.None);
        Assert.Equal(1, result.Mismatches);
        Assert.Equal(offset, result.FirstMismatchByteOffset);
        Assert.Equal(operation, result.CompletedOperations);
        Assert.Equal("MismatchObserved", result.Phase);
    }

    [Fact]
    public void CancellationBeforeAllocationSweepDoesNotModifyFixture()
    {
        using var stop = new CancellationTokenSource(); stop.Cancel();
        using var region = new SyntheticMemory(32);
        Array.Fill(region.Words, 42UL);
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan(), region, _ => { }, stop.Token);
        Assert.Equal("Cancelled", result.State);
        Assert.Equal(0, result.ComparedBytes);
        Assert.All(region.Words, word => Assert.Equal(42UL, word));
    }

    [Fact]
    public void RetentionStopPreservesCoverageWithoutPretendingRetentionWasCompared()
    {
        using var stop = new CancellationTokenSource();
        using var region = new SyntheticMemory(32);
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan() with { Passes = 1, RetentionSeconds = 1 }, region,
            snapshot => { if (snapshot.Phase == "Retention") stop.Cancel(); }, stop.Token);
        Assert.Equal("Cancelled", result.State);
        Assert.Equal(18, result.CompletedOperations);
        Assert.Equal(region.Bytes * 18, result.ComparedBytes);
    }

    [Fact]
    public void RetentionComparesTheLastPatternAgainAndDetectsDecay()
    {
        using var region = new SyntheticMemory(32);
        bool corrupted = false;
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan() with { Passes = 1, RetentionSeconds = 1 }, region,
            snapshot => { if (snapshot.Phase == "Retention" && !corrupted) { region.Words[7] ^= 1UL; corrupted = true; } }, CancellationToken.None);
        Assert.Equal(1, result.Mismatches);
        Assert.Equal(56, result.FirstMismatchByteOffset);
        Assert.Equal("RetentionMismatchObserved", result.Phase);
    }

    [Fact]
    public void KnownCpuVectorsHaveDeterministicExpectedAnswers() => Assert.True(VerificationAlgorithms.CpuKnownVectors());

    [Fact]
    public void AddressPatternFindsSyntheticAliasedWindowsThatConstantPatternsCannotDistinguish()
    {
        using var region = new AliasedMemory();
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan() with { Passes = 1 }, region, _ => { }, CancellationToken.None);
        Assert.Equal(8, result.CompletedOperations);
        Assert.Equal(1, result.Mismatches);
        Assert.Equal(0, result.FirstMismatchByteOffset);
    }

    [Fact]
    public void SuccessfulRetentionAddsOneWholeRegionComparison()
    {
        using var region = new SyntheticMemory(32);
        var result = VerificationAlgorithms.Memory(Guid.NewGuid(), Plan() with { Passes = 1, RetentionSeconds = 1 }, region, _ => { }, CancellationToken.None);
        Assert.Equal("Completed", result.State);
        Assert.Equal(19, result.CompletedOperations);
        Assert.Equal(19 * region.Bytes, result.ComparedBytes);
    }

    [Fact]
    public void MemoryBudgetRetainsOperatingSystemReserveAndDoesNotClaimReservedRam()
    {
        Assert.Equal(512L * 1048576, new MemoryAvailability(4096L * 1048576, 1024L * 1048576).ReserveBytes);
        Assert.Equal(512, new MemoryAvailability(4096L * 1048576, 1024L * 1048576).RecommendedMiB);
        var physical = new MemoryAvailability(4096L * 1048576, 1024L * 1048576);
        long bytes = physical.RecommendedPhysicalMiB * 1048576L;
        Assert.True(bytes + bytes / Environment.SystemPageSize * IntPtr.Size <= physical.AvailableBytes - physical.ReserveBytes);
        bytes += 1048576;
        Assert.True(bytes + bytes / Environment.SystemPageSize * IntPtr.Size > physical.AvailableBytes - physical.ReserveBytes);
        Assert.Equal(0, new MemoryAvailability(32768L * 1048576, 1024L * 1048576).RecommendedMiB);
        Assert.Throws<ArgumentException>(() => WindowsVerificationMemory.Allocate(Plan() with { Backend = "Kernel" }));
    }

    [Fact]
    public async Task ExactApprovalCannotBeReusedForLargerBudgetOrPhysicalAccess()
    {
        int calls = 0;
        var tool = new HardwareVerificationTool(true, (request, _, _) =>
        { calls++; return Task.FromResult(Complete(request)); });
        var engine = new DiagnosticEngine(new([tool]), new TestEnvironment());
        var plan = Plan();
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(tool.Descriptor.Id, plan.Json())).State);
        var grant = engine.ApproveOperation(tool.Descriptor.Id, plan.Json());
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(tool.Descriptor.Id, (plan with { MemoryMiB = 32 }).Json(), grant)).State);
        grant = engine.ApproveOperation(tool.Descriptor.Id, plan.Json());
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(tool.Descriptor.Id, (plan with { Backend = "PhysicalPages" }).Json(), grant)).State);
        grant = engine.ApproveOperation(tool.Descriptor.Id, plan.Json());
        var result = await engine.ExecuteAsync(tool.Descriptor.Id, plan.Json(), grant);
        Assert.Equal(CompletionState.Completed, result.State);
        Assert.NotNull(result.Verification);
        Assert.Empty(result.Observations);
        Assert.Equal(1, calls);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(tool.Descriptor.Id, plan.Json(), grant)).State);
    }

    [Fact]
    public async Task UnavailablePhysicalMemoryNeverFallsBackAndRetainsReason()
    {
        int calls = 0;
        var tool = new HardwareVerificationTool(true, (request, _, _) =>
        {
            calls++;
            return Task.FromResult(new VerificationSnapshot(request.RequestId, "Unavailable", "PhysicalPages", request.Memory!.Bytes,
                0, 0, 0, 0, 0, null, false, "NotStarted", "ProcessExit", "LockMemoryPrivilegeUnavailable"));
        });
        var engine = new DiagnosticEngine(new([tool]), new TestEnvironment());
        var input = (Plan() with { Backend = "PhysicalPages" }).Json();
        var result = await engine.ExecuteAsync(tool.Descriptor.Id, input, engine.ApproveOperation(tool.Descriptor.Id, input));
        Assert.Equal(CompletionState.Partial, result.State);
        Assert.Equal("LockMemoryPrivilegeUnavailable", result.Verification!.UnavailableReason);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ProtocolRejectsForeignNonceForgedCoverageUnalignedFaultAndRegressions()
    {
        var request = new VerificationWorkerRequest(Guid.NewGuid(), Plan(), null);
        var good = Complete(request);
        VerificationWorkerHost.Validate(request, good);
        foreach (var bad in new[] { good with { RequestId = Guid.NewGuid() }, good with { AllocatedBytes = good.AllocatedBytes - 8 },
            good with { ComparedBytes = 0 }, good with { CompletedOperations = 0 }, good with { NonPaged = true },
            good with { Mismatches = 1, FirstMismatchByteOffset = 3 }, good with { Mismatches = 1 }, good with { State = "Healthy" },
            good with { Cleanup = "Unknown" }, good with { State = "Running", CompletedPasses = 33 } })
            Assert.Throws<InvalidDataException>(() => VerificationWorkerHost.Validate(request, bad));
        Assert.Throws<InvalidDataException>(() => VerificationWorkerHost.Validate(request, good with { State = "Running", ComparedBytes = 8 }, good));
    }

    [Fact]
    public async Task RealOwnedWorkerVerifiesOnlySixteenMiBAndConfirmsExit()
    {
        Assert.True(File.Exists(VerificationWorkerHost.WorkerPath));
        var request = new VerificationWorkerRequest(Guid.NewGuid(), Plan() with { Passes = 1 }, null);
        var result = await VerificationWorkerHost.RunAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("Completed", result.State);
        Assert.Equal(16L * 1048576, result.AllocatedBytes);
        Assert.Equal(18 * result.AllocatedBytes, result.ComparedBytes);
        Assert.Equal("ProcessExit", result.Cleanup);
        Assert.False(result.NonPaged);
    }

    [Fact]
    public async Task RealSingleCpuWorkerCompletesOneSecondAndIsReleasedBeforeNextRequest()
    {
        var request = new VerificationWorkerRequest(Guid.NewGuid(), null, new(1, 1));
        var result = await VerificationWorkerHost.RunAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("Completed", result.State);
        Assert.True(result.CompletedOperations > 0);
        Assert.Equal("ProcessExit", result.Cleanup);
    }

    [Fact]
    public async Task RealWorkerCancellationReleasesOwnedMemoryAndPreservesPartialCoverage()
    {
        using var stop = new CancellationTokenSource();
        var request = new VerificationWorkerRequest(Guid.NewGuid(), Plan() with { Passes = 32, RetentionSeconds = 10 }, null);
        var progress = new Inline(value => { if (value.CompletedOperations > 0) stop.Cancel(); });
        var result = await VerificationWorkerHost.RunAsync(request, progress, stop.Token).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("Cancelled", result.State);
        Assert.True(result.ComparedBytes > 0);
        Assert.Equal("ProcessExit", result.Cleanup);
    }

    [Fact]
    public async Task WorkbenchBridgeAwaitsCancellationCleanupAndRetainsScopedTypedEvidence()
    {
        bool released = false;
        var tool = new HardwareVerificationTool(true, async (request, progress, token) =>
        {
            var partial = Complete(request) with { State = "Running", CompletedPasses = 0, CompletedOperations = 1,
                ComparedBytes = request.Memory!.Bytes, Cleanup = "Pending" };
            progress?.Report(partial);
            try { await Task.Delay(Timeout.Infinite, token); } catch (OperationCanceledException) { }
            await Task.Delay(20); // deterministic cleanup boundary, never leave ownership behind a timeout.
            released = true;
            return partial with { State = "Cancelled", Cleanup = "ProcessExit" };
        });
        var collector = new SharedDiagnosticCollector(new(new([tool]), new TestEnvironment()), new NoAcquisition());
        var runner = new DiagnosticRunner(collector);
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new("memory.verify", 1, Plan().Json()), now,
            now.AddSeconds(1));
        var result = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, CancellationToken.None);
        Assert.True(released);
        Assert.Equal(DiagnosticExecutionState.TimedOut, result.State);
        var summary = result.Output.GetProperty("Verification")[0];
        Assert.Equal("Cancelled", summary.GetProperty("State").GetString());
        Assert.Equal("ProcessExit", summary.GetProperty("Cleanup").GetString());
        Assert.Equal("1", summary.GetProperty("CompletedOperations").GetString());
        DiagnosticRegistry.ValidateResult(permit, result);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, CancellationToken.None));
    }

    [Fact]
    public void FirstCpuMismatchIsAcceptedEvenBeforeAnySuccessfulIteration()
    {
        var request = new VerificationWorkerRequest(Guid.NewGuid(), null, new(1, 1));
        VerificationWorkerHost.Validate(request, new(request.RequestId, "Completed", "Compute", 0, 0, 0, 0, 0, 1, null,
            false, "MismatchObserved", "ProcessExit"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopBeforeFirstWorkerFrameRetainsCancellationOrDeadlineState(bool deadline)
    {
        bool released = false;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tool = new HardwareVerificationTool(true, async (_, _, token) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { released = true; }
            throw new InvalidOperationException("Unreachable synthetic executor.");
        });
        var collector = new SharedDiagnosticCollector(new(new([tool]), new TestEnvironment()), new NoAcquisition());
        var runner = new DiagnosticRunner(collector, deadline ? TimeSpan.FromMilliseconds(100) : null);
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new("memory.verify", 1, Plan().Json()), now, now.AddMinutes(1));
        using var stop = new CancellationTokenSource();
        var pending = runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, stop.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (!deadline) stop.Cancel();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(released);
        Assert.Equal(deadline ? DiagnosticExecutionState.TimedOut : DiagnosticExecutionState.Cancelled, result.State);
        Assert.Empty(result.Output.EnumerateObject());
    }

    private static VerificationSnapshot Complete(VerificationWorkerRequest request)
    {
        var plan = request.Memory!;
        long operations = plan.Passes * VerificationAlgorithms.MemoryOperations(plan.PatternSet) + (plan.RetentionSeconds > 0 ? 1 : 0);
        return new(request.RequestId, "Completed", plan.Backend, plan.Bytes, plan.Bytes, plan.Bytes * operations,
            plan.Passes, operations, 0, null, plan.Backend == "PhysicalPages", "PlannedPatternsCompleted", "ProcessExit");
    }
    private sealed class Inline(Action<VerificationSnapshot> report) : IProgress<VerificationSnapshot>
    { public void Report(VerificationSnapshot value) => report(value); }
    private sealed class NoAcquisition : IDiagnosticCollector
    {
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public Task<System.Text.Json.JsonElement> CollectAsync(string capability, CancellationToken token) => throw new InvalidOperationException("Unexpected supplementary acquisition.");
    }
    private sealed class SyntheticMemory(int words) : IVerificationMemory
    {
        public ulong[] Words { get; } = new ulong[words];
        public int CorruptAtCall { get; init; } = -1;
        private int calls;
        public long Bytes => Words.LongLength * 8;
        public bool NonPaged => false;
        public Span<ulong> Window(long wordOffset, int length)
        { if (++calls == CorruptAtCall) Words[7] ^= 1UL; return Words.AsSpan(checked((int)wordOffset), length); }
        public void Dispose() { }
    }
    private sealed class AliasedMemory : IVerificationMemory
    {
        private readonly ulong[] aliased = new ulong[65536];
        public long Bytes => 65536 * 16;
        public bool NonPaged => false;
        public Span<ulong> Window(long wordOffset, int words) => aliased.AsSpan((int)(wordOffset % aliased.Length), words);
        public void Dispose() { }
    }
}
