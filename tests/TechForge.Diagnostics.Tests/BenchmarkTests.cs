using System.IO;
using System.Text.Json;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class BenchmarkTests
{
    private static readonly string VolumeId = Guid.NewGuid().ToString();
    private static BenchmarkRequest Request() => new(VolumeId, BenchmarkProfile.Rapido, 64, 1, 3,
        [BenchmarkWorkload.Sequential1MiBQ1T1], BenchmarkDirection.Read, true, false);
    private static JsonElement Input(BenchmarkRequest? request = null)
    {
        var r = request ?? Request();
        return DiagnosticJson.Element(new { volumeId = r.VolumeId, profile = r.Profile.ToString(), fileMiB = r.FileMiB,
            repetitions = r.Repetitions, durationSeconds = r.DurationSeconds, workloads = r.Workloads.Select(w => w.ToString()),
            direction = r.Direction.ToString(), allowPreparation = r.AllowPreparation, allowUnknownHealth = r.AllowUnknownHealth });
    }
    private static string Xml(int seconds = 3) => $"<Results><TimeSpan><TestTimeSeconds>{seconds}</TestTimeSeconds><ThreadCount>1</ThreadCount><Latency><Bucket><Percentile>99</Percentile><ReadMilliseconds>0.5</ReadMilliseconds></Bucket></Latency><Thread><Target><FileSize>67108864</FileSize><IOCount>3</IOCount><ReadBytes>3145728</ReadBytes><ReadCount>3</ReadCount><WriteBytes>0</WriteBytes><WriteCount>0</WriteCount><AverageReadLatencyMilliseconds>0.25</AverageReadLatencyMilliseconds></Target></Thread></TimeSpan></Results>";
    private static BenchmarkReport Report(double multiplier = 1)
    {
        var plan = BenchmarkPolicy.Plan(Request()); var sample = DiskSpdXml.Parse(Xml(), plan, plan.Request.Workloads[0], 1);
        sample = sample with { MegabytesPerSecond = sample.MegabytesPerSecond * multiplier };
        return new(Guid.NewGuid(), plan, "Microsoft DiskSpd", "2.3", CompletionState.Completed, [sample], BenchmarkPolicy.Aggregate([sample]), [], []);
    }
    [Theory][InlineData(0)][InlineData(65)][InlineData(2048)]
    public void FileSizesOutsideExplicitSetAreRejected(int size) => Assert.Throws<ArgumentException>(() => BenchmarkPolicy.Plan(Request() with { FileMiB = size }));
    [Theory][InlineData(0, 3)][InlineData(4, 3)][InlineData(1, 0)][InlineData(1, 16)][InlineData(2, 3)]
    public void RepetitionDurationAndProfileCapsAreEnforced(int repetitions, int duration) => Assert.Throws<ArgumentException>(() => BenchmarkPolicy.Plan(Request() with { Repetitions = repetitions, DurationSeconds = duration }));
    [Fact] public void MaximumCustomProfileIsBoundedByWholeSession()
    {
        Assert.Equal(204, BenchmarkPolicy.Plan(Request() with { Profile = BenchmarkProfile.Personalizzato, Repetitions = 3, DurationSeconds = 15, Workloads = Enum.GetValues<BenchmarkWorkload>() }).MaximumMeasurementSeconds);
        var plan = BenchmarkPolicy.Plan(Request()); Assert.Equal(5, plan.MaximumMeasurementSeconds); Assert.Equal(2214592512, plan.RequiredFreeBytes);
    }
    [Fact] public void DuplicateWorkloadsAreRejected() => Assert.Throws<ArgumentException>(() => BenchmarkPolicy.Plan(Request() with { Workloads = [BenchmarkWorkload.Random4KiBQ1T1, BenchmarkWorkload.Random4KiBQ1T1] }));
    [Theory][InlineData(BenchmarkWorkload.Sequential1MiBQ8T1, "-b1048576", "-o8", false)][InlineData(BenchmarkWorkload.Random4KiBQ32T1, "-b4096", "-o32", true)]
    public void ArgumentsAreFixedAndDoNotCreateOrResizeFiles(BenchmarkWorkload workload, string block, string queue, bool random)
    {
        var plan = BenchmarkPolicy.Plan(Request() with { Workloads = [workload] });
        var args = DiskSpdArguments.Build(plan, workload, @"C:\isolated\techforge-benchmark-test.dat");
        Assert.Equal(new[] { "-Rxml", "-L", "-W1", "-C1", "-d3", block, queue, "-t1", "-Sh", "-w0" }, args.Take(10));
        Assert.Equal(random, args.Contains("-r")); Assert.DoesNotContain(args, a => a.StartsWith("-c"));
    }
    [Theory][InlineData(@"\\.\PhysicalDrive0")][InlineData(@"\\host\share\techforge-benchmark-test.dat")][InlineData(@"C:\customer.dat")][InlineData("relative.dat")]
    public void ArgumentBuilderRejectsRawNetworkAndExistingCustomerTargets(string path) => Assert.Throws<ArgumentException>(() => DiskSpdArguments.Build(BenchmarkPolicy.Plan(Request()), Request().Workloads[0], path));
    [Fact] public void XmlUnitsAndLatencyAreExplicit()
    {
        var plan = BenchmarkPolicy.Plan(Request()); var sample = DiskSpdXml.Parse(Xml(), plan, plan.Request.Workloads[0], 1);
        Assert.Equal(1.048576, sample.MegabytesPerSecond, 6); Assert.Equal(1, sample.MebibytesPerSecond); Assert.Equal(1, sample.Iops);
        Assert.Equal(.25, sample.MeanLatencyMilliseconds); Assert.Equal(.5, sample.PercentileMilliseconds[99]);
    }
    [Theory][InlineData("")][InlineData("<Results/>")][InlineData("<broken>")][InlineData("<!DOCTYPE Results [<!ENTITY x SYSTEM 'file:///secret'>]><Results>&x;</Results>")]
    public void MalformedAndUnsafeXmlNeverBecomeMeasurements(string xml) => Assert.ThrowsAny<Exception>(() => DiskSpdXml.Parse(xml, BenchmarkPolicy.Plan(Request()), Request().Workloads[0], 1));
    [Fact] public void OversizedXmlIsRejectedBeforeParsing() => Assert.Throws<InvalidDataException>(() => DiskSpdXml.Parse(new string('x', DiskSpdXml.MaximumCharacters + 1), BenchmarkPolicy.Plan(Request()), Request().Workloads[0], 1));
    [Fact] public void PartialDurationAndMixedDirectionCannotPassAsCompleted()
    {
        Assert.Throws<InvalidDataException>(() => DiskSpdXml.Parse(Xml(1), BenchmarkPolicy.Plan(Request()), Request().Workloads[0], 1));
        Assert.Throws<InvalidDataException>(() => DiskSpdXml.Parse(Xml().Replace("<WriteCount>0", "<WriteCount>1"), BenchmarkPolicy.Plan(Request()), Request().Workloads[0], 1));
    }
    [Fact] public void ComparisonUsesCompatibleCompleteResultsOnly()
    {
        var a = Report(); var b = Report(1.5); var diff = Assert.Single(BenchmarkPolicy.Compare(a, b).Differences);
        Assert.Equal(50, diff.Percent!.Value, 6); Assert.Null(BenchmarkPolicy.Compare(a, b).MaximumTemperatureDifferenceCelsius);
        Assert.Throws<ArgumentException>(() => BenchmarkPolicy.Compare(a, b with { State = CompletionState.Cancelled }));
        Assert.Throws<ArgumentException>(() => BenchmarkPolicy.Compare(a, b with { Plan = b.Plan with { Request = b.Plan.Request with { Direction = BenchmarkDirection.Write } } }));
    }
    [Fact] public void AggregationRetainsRepetitionsAndReportsPopulationVariability()
    {
        var x = Report().Repetitions[0] with { MegabytesPerSecond = 10 }; var y = x with { Repetition = 2, MegabytesPerSecond = 30 };
        var summary = Assert.Single(BenchmarkPolicy.Aggregate([x, y])); Assert.Equal(20, summary.MeanMBps); Assert.Equal(10, summary.PopulationStandardDeviationMBps);
    }
    private static BenchmarkPreflight Target() => new(VolumeId, "stable-identity", "NTFS", 4L * 1024 * 1024 * 1024, true, StorageHealth.Good, false, DateTimeOffset.UtcNow, []);
    [Theory][InlineData("identity")][InlineData("space")][InlineData("critical")][InlineData("media")][InlineData("topology")][InlineData("stale")][InlineData("filesystem")]
    public void PreflightRejectsUnsafeTargets(string failure)
    {
        var target = failure switch { "identity" => Target() with { Identity = "substituted" }, "space" => Target() with { AvailableBytes = 1 },
            "critical" => Target() with { Health = StorageHealth.Critical }, "media" => Target() with { MediaDegradation = true },
            "topology" => Target() with { SupportedLocalTopology = false }, "stale" => Target() with { ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-1) }, _ => Target() with { FileSystem = "FAT32" } };
        Assert.Throws<InvalidDataException>(() => BenchmarkWorkspace.ValidatePreflight(BenchmarkPolicy.Plan(Request()), target, "stable-identity"));
    }
    [Fact] public void UnknownHealthNeedsSeparatePermissionAndNeverOverridesCritical()
    {
        Assert.Throws<InvalidDataException>(() => BenchmarkWorkspace.ValidatePreflight(BenchmarkPolicy.Plan(Request()), Target() with { Health = StorageHealth.Unknown }));
        var plan = BenchmarkPolicy.Plan(Request() with { AllowUnknownHealth = true });
        BenchmarkWorkspace.ValidatePreflight(plan, Target() with { Health = StorageHealth.Unknown });
        Assert.Throws<InvalidDataException>(() => BenchmarkWorkspace.ValidatePreflight(plan, Target() with { Health = StorageHealth.Critical }));
    }
    [Fact] public async Task SharedBoundaryRequiresExactOneUseGrantBeforeBackend()
    {
        var storage = StorageFixture.Create().Workspace; var workspace = new BenchmarkWorkspace(storage);
        var engine = new DiagnosticEngine(new(BenchmarkTool.Create(workspace)), new TestEnvironment()); var input = Input();
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("storage.benchmark.run", input)).State);
        var approval = engine.ApproveOperation("storage.benchmark.run", input);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("storage.benchmark.run", Input(Request() with { Direction = BenchmarkDirection.Write }), approval)).State);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("storage.benchmark.run", input, approval)).State);
        Assert.Equal(5, engine.Registry.Descriptors.Count); Assert.False(DiskSpdIdentity.ProductionEnabled);
    }
    [Fact] public void StrictSchemasRejectCommandsAndPreparationCannotBeImplicit()
    {
        var tool = BenchmarkTool.Create(new(StorageFixture.Create().Workspace)).Single(t => t.Descriptor.Id.EndsWith(".run"));
        Assert.Throws<ArgumentException>(() => tool.Validate(Fixture.Json("{\"path\":\"C:\\\\\"}")));
        Assert.Throws<ArgumentException>(() => tool.Validate(Input(Request() with { AllowPreparation = false })));
        Assert.Throws<ArgumentException>(() => tool.Validate(Fixture.Json(Input().GetRawText().Replace("\"direction\":\"Read\"", "\"direction\":\"erase\""))));
    }
    [Fact] public void ExecutableVerifierRejectsWrongArchitectureAndDigest()
    {
        var image = new byte[256]; image[0] = 77; image[1] = 90; image[60] = 64; image[64] = 80; image[65] = 69; image[68] = 0x64; image[69] = 0x86; image[88] = 0x0b; image[89] = 2;
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image));
        Assert.True(DiskSpdIdentity.VerifyImage(image, hash)); Assert.False(DiskSpdIdentity.VerifyImage(image, new string('0', 64)));
        image[69] = 0; Assert.False(DiskSpdIdentity.VerifyImage(image, hash));
    }
    [Fact] public void BenchmarkUiStartsIdleWithoutEnumerationOrProcess()
    {
        var f = StorageFixture.Create(); var workspace = new BenchmarkWorkspace(f.Workspace);
        var engine = new DiagnosticEngine(new(BenchmarkTool.Create(workspace)), new TestEnvironment());
        var vm = new BenchmarkViewModel(engine, workspace, new FixtureInteraction());
        var root = new DiagnosticCenterViewModel(engine, new FixtureInteraction(), benchmark: vm); root.Navigation = "Benchmark";
        Assert.True(root.IsBenchmark); Assert.False(root.IsUpcoming); Assert.Empty(vm.Results); Assert.Empty(vm.Volumes); Assert.Equal(0, f.Discovery.Enumerations);
        Assert.Contains("non completati", vm.Detail); Assert.False(vm.IsBusy);
    }
    [Fact] public async Task PlanIsMetadataOnlyAndProductionExecutionRemainsUnavailable()
    {
        var fixture = await Pipeline();
        var plan = await fixture.Engine.ExecuteAsync("storage.benchmark.plan", Input());
        Assert.Equal(CompletionState.Completed, plan.State); Assert.NotNull(plan.Benchmark!.Plan); Assert.Equal(0, fixture.Host.Preparations);
        var production = new BenchmarkWorkspace(fixture.Storage);
        var engine = new DiagnosticEngine(new(BenchmarkTool.Create(production)), new TestEnvironment());
        var result = await engine.ExecuteAsync("storage.benchmark.run", Input(), engine.ApproveOperation("storage.benchmark.run", Input()));
        Assert.Equal(CompletionState.Failed, result.State); Assert.Contains(result.Errors, e => e.Contains("non abilitato")); Assert.Null(result.Benchmark);
        Assert.Throws<SensorBackendUnavailableException>(() => TrustedDiskSpd.Resolve());
    }
    [Fact] public async Task InjectedPipelineRetainsRealParsedRepetitionsAndCleansLease()
    {
        var fixture = await Pipeline(); var input = Input();
        var result = await fixture.Engine.ExecuteAsync("storage.benchmark.run", input, fixture.Engine.ApproveOperation("storage.benchmark.run", input));
        Assert.Equal(CompletionState.Completed, result.State); Assert.Single(result.Benchmark!.Report!.Repetitions); Assert.True(fixture.Host.Disposed);
        Assert.Empty(result.Benchmark.Report.Temperatures); Assert.Contains(result.Benchmark.Report.Limitations, l => l.Contains("Temperature"));
        var comparison = await fixture.Engine.ExecuteAsync("storage.benchmark.compare", DiagnosticJson.Element(new { beforeId = result.ExecutionId, afterId = result.ExecutionId }));
        Assert.Equal(CompletionState.Completed, comparison.State); Assert.Equal(0, comparison.Benchmark!.Comparison!.Differences[0].AbsoluteMBps);
    }
    [Fact] public async Task PartialFailurePreservesCompletedRepetitionAndDoesNotRetainSuccessfulSession()
    {
        var fixture = await Pipeline(); fixture.Host.FailOnCall = 2;
        var request = Request() with { Profile = BenchmarkProfile.Standard, Repetitions = 2 }; var input = Input(request);
        var result = await fixture.Engine.ExecuteAsync("storage.benchmark.run", input, fixture.Engine.ApproveOperation("storage.benchmark.run", input));
        Assert.Equal(CompletionState.Partial, result.State); Assert.Single(result.Benchmark!.Report!.Repetitions); Assert.True(fixture.Host.Disposed);
        Assert.Empty(fixture.Workspace.RetainedResults); Assert.Equal(CompletionState.Partial, result.Benchmark.Report.State);
    }
    [Fact] public async Task CancellationWaitsForInjectedProcessBeforeCleanupAndSharedGateRelease()
    {
        var fixture = await Pipeline(); fixture.Host.Block = true; using var cancel = new CancellationTokenSource(); var input = Input();
        var running = fixture.Engine.ExecuteAsync("storage.benchmark.run", input, fixture.Engine.ApproveOperation("storage.benchmark.run", input), cancellationToken: cancel.Token);
        await fixture.Host.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2)); cancel.Cancel();
        var result = await running.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(CompletionState.Cancelled, result.State); Assert.True(fixture.Host.ProcessStopped); Assert.True(fixture.Host.Disposed);
        Assert.Equal(CompletionState.Cancelled, result.Benchmark!.Report!.State);
    }
    [Fact] public void ThermalStopUsesOnlyValidatedDeviceSpecificLimit()
    {
        var current = Target() with { Temperatures = [new(DateTimeOffset.UtcNow, 85, "synthetic D03 field")], DeviceLimit = new("stable-identity", 80, "synthetic device specification", true) };
        Assert.Throws<InvalidDataException>(() => BenchmarkWorkspace.ValidatePreflight(BenchmarkPolicy.Plan(Request()), current));
        BenchmarkWorkspace.ValidatePreflight(BenchmarkPolicy.Plan(Request()), current with { DeviceLimit = null });
        BenchmarkWorkspace.ValidatePreflight(BenchmarkPolicy.Plan(Request()), current with { DeviceLimit = current.DeviceLimit with { ValidatedDeviceSpecific = false } });
    }
    private static async Task<(StorageWorkspace Storage, BenchmarkWorkspace Workspace, MemoryHost Host, DiagnosticEngine Engine)> Pipeline()
    {
        var storage = new StorageWorkspace(new VolumeDiscovery(), new FixtureReliability(), new FixtureProtocol(StorageProtocol.Nvme));
        await storage.EnumerateAsync(default); var host = new MemoryHost(); var workspace = new BenchmarkWorkspace(storage, host);
        return (storage, workspace, host, new(new(BenchmarkTool.Create(workspace)), new TestEnvironment()));
    }
    private sealed class VolumeDiscovery : IStorageDiscovery
    {
        public Task<StorageDiscoverySnapshot> EnumerateAsync(CancellationToken token)
        {
            var volume = new StorageVolume(VolumeId, "T:", "NTFS", 8000000000, 4000000000, 4000000000);
            var disk = StorageFixture.Disk() with { Partitions = [new(Guid.NewGuid().ToString(), 1, 0, 8000000000, [volume], "Explicit")] };
            return Task.FromResult(new StorageDiscoverySnapshot([new(disk, new(0, new string('A', 64), StorageProtocol.Nvme, true))], [volume], []));
        }
        public Task<DiscoveredStorageDisk?> RevalidateAsync(StorageAccessTarget target, CancellationToken token) => throw new NotSupportedException();
    }
    private sealed class MemoryHost : IBenchmarkHost
    {
        public bool Available => true;
        public int Preparations, Calls, FailOnCall = int.MaxValue; public bool Disposed, Block, ProcessStopped;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<BenchmarkPreflight> PreflightAsync(string id, CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult(Target()); }
        public Task<IBenchmarkLease> PrepareNewFileAsync(BenchmarkPlan plan, BenchmarkPreflight target, CancellationToken token) { Preparations++; return Task.FromResult<IBenchmarkLease>(new Lease(this)); }
        public async Task<string> ExecuteAsync(IBenchmarkLease lease, IReadOnlyList<string> args, CancellationToken token)
        {
            Calls++; Entered.TrySetResult();
            if (Calls == FailOnCall) throw new IOException("synthetic failure");
            try { if (Block) await Task.Delay(Timeout.Infinite, token); return Xml(); }
            finally { ProcessStopped = true; }
        }
        private sealed class Lease(MemoryHost owner) : IBenchmarkLease
        {
            public string OwnedFile => @"C:\synthetic\techforge-benchmark-test.dat";
            public Task VerifyIdentityAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
            public ValueTask DisposeAsync() { Assert.True(owner.ProcessStopped); owner.Disposed = true; return ValueTask.CompletedTask; }
        }
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task CleanupNeverDeletesUnknownOrReplacedFiles(bool reparse)
    {
        var files = new MemoryFiles(); var ownership = new BenchmarkFileOwnership(files, "volume");
        string name = await ownership.CreateAsync(67108864, default);
        files.Identity = files.Identity! with { FileIdentity = "replacement", IsReparsePoint = reparse };
        Assert.False(await ownership.CleanupAsync(name)); Assert.Equal(0, files.Deletes);
        await Assert.ThrowsAsync<InvalidDataException>(() => ownership.VerifyAsync(name, default));
        Assert.False(await ownership.CleanupAsync("unidentified.dat"));
    }
    [Fact] public async Task OnlyExactOwnedIdentityIsCleanedUp()
    {
        var files = new MemoryFiles(); var ownership = new BenchmarkFileOwnership(files, "volume"); string name = await ownership.CreateAsync(67108864, default);
        await ownership.VerifyAsync(name, default); Assert.True(await ownership.CleanupAsync(name)); Assert.False(await ownership.CleanupAsync(name)); Assert.Equal(1, files.Deletes);
    }
    [Fact] public async Task InterruptedPreparationDoesNotInventOwnership()
    {
        var files = new MemoryFiles { CancelCreate = true }; var ownership = new BenchmarkFileOwnership(files, "volume");
        await Assert.ThrowsAsync<OperationCanceledException>(() => ownership.CreateAsync(67108864, default)); Assert.Equal(0, files.Deletes);
    }
    [Theory][InlineData("overflow")][InlineData("exit")][InlineData("timeout")][InlineData("cancel")][InlineData("start")]
    public async Task ProcessFailuresAreBoundedAndTerminationIsAwaited(string failure)
    {
        var factory = new MemoryProcessFactory(failure); using var cancel = new CancellationTokenSource();
        var task = BenchmarkProcessSupervisor.ExecuteAsync(factory, [], TimeSpan.FromMilliseconds(failure == "timeout" ? 20 : 1000), cancel.Token);
        if (failure == "cancel") cancel.Cancel();
        await Assert.ThrowsAnyAsync<Exception>(() => task);
        if (failure != "start") { Assert.True(factory.Process.Stopped); Assert.True(factory.Process.Disposed); }
    }
    private sealed class MemoryFiles : IBenchmarkFileAccess
    {
        public BenchmarkFileIdentity? Identity; public int Deletes; public bool CancelCreate;
        public Task<BenchmarkFileIdentity> CreateNewAsync(string name, long bytes, CancellationToken token)
        {
            if (CancelCreate) throw new OperationCanceledException();
            Assert.StartsWith("techforge-benchmark-", name); Assert.DoesNotContain("/", name);
            Identity = new("volume", "file", false, bytes); return Task.FromResult(Identity);
        }
        public Task<BenchmarkFileIdentity?> InspectAsync(string name, CancellationToken token) => Task.FromResult(Identity);
        public Task DeleteExactIdentityAsync(string name, BenchmarkFileIdentity identity) { Assert.Equal(Identity, identity); Deletes++; return Task.CompletedTask; }
    }
    private sealed class MemoryProcessFactory(string failure) : IBenchmarkProcessFactory
    {
        public MemoryProcess Process { get; } = new(failure);
        public Task<IBenchmarkProcess> StartAsync(IReadOnlyList<string> args, CancellationToken token) => failure == "start" ? throw new IOException("synthetic startup") : Task.FromResult<IBenchmarkProcess>(Process);
    }
    private sealed class MemoryProcess(string failure) : IBenchmarkProcess
    {
        private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Stopped, Disposed;
        public TextReader StandardOutput => new StringReader(failure == "overflow" ? new string('x', DiskSpdXml.MaximumCharacters + 1) : "<Results/>");
        public TextReader StandardError => new StringReader("");
        public Task<int> WaitForExitAsync() => failure is "exit" or "overflow" ? Task.FromResult(1) : _exit.Task;
        public async Task TerminateTreeAndWaitAsync() { await Task.Yield(); Stopped = true; _exit.TrySetResult(-1); }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
