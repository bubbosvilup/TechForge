using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class EngineTests
{
    [Fact] public async Task UntrustedUnicodeLimitationsCannotOverflowOrHangSerialization()
    {
        var backend = new FixtureBackend { Limitations = Enumerable.Range(0, 32).Select(i => i + new string('漢', 256)).ToArray() };
        var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"outputBudgetBytes\":16384,\"maxSamples\":1}");
        var result = await engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(CompletionState.Partial, result.State);
        Assert.InRange(DiagnosticJson.Serialize(result, 16384).Length, 1, 16384);
        Assert.NotEmpty(result.Warnings);
    }
    [Fact] public async Task RejectedRequestsHaveBoundedErrorMessages()
    {
        var result = await Fixture.Engine().ExecuteAsync(Fixture.Snapshot, DiagnosticJson.Element(new Dictionary<string, object> { [new string('x', 4000)] = true }));
        Assert.Equal(CompletionState.Rejected, result.State);
        Assert.InRange(Assert.Single(result.Errors).Length, 1, 256);
        DiagnosticJson.Serialize(result, 16384);
    }
    private sealed class RestrictedTool(PrivilegeCategory privilege, SideEffect effect = SideEffect.PassiveObservation) : IDiagnosticTool
    {
        public ToolDescriptor Descriptor { get; } = new("test.restricted", 1, "Test", "Synthetic test only", Fixture.Json(),
            "DiagnosticResult/v1", "Windows x64", "Test policy", "Test only", effect, "Test", 1,
            "Cooperative", 1, 16384, privilege);
        public ToolParameters Validate(JsonElement input) => DiagnosticInputs.Validate(input, true, false);
        public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken token) => await Task.Delay(Timeout.Infinite, token);
    }
    [Fact] public async Task PrivilegeAndSideEffectPolicyAreEnforcedWithoutElevation()
    {
        var tool = new RestrictedTool(PrivilegeCategory.Elevated);
        var engine = new DiagnosticEngine(new([tool]), new TestEnvironment());
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(tool.Descriptor.Id, Fixture.Json())).State);
        var active = new RestrictedTool(PrivilegeCategory.StandardUser, SideEffect.SystemModifyingOperation);
        engine = new(new([active]), new TestEnvironment());
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(active.Descriptor.Id, Fixture.Json())).State);
    }
    [Fact] public async Task EngineTimeoutIsDistinctFromUserCancellation()
    {
        var tool = new RestrictedTool(PrivilegeCategory.StandardUser);
        var engine = new DiagnosticEngine(new([tool]), new TestEnvironment());
        Assert.Equal(CompletionState.TimedOut, (await engine.ExecuteAsync(tool.Descriptor.Id, Fixture.Json())).State);
    }
    [Fact] public async Task CancelledMonitoringRetainsAlreadyObservedEvidence()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        using var cts = new CancellationTokenSource();
        var input = Fixture.Json("{\"maxSamples\":600}");
        var running = engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input), cancellationToken: cts.Token);
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        var result = await running;
        Assert.Equal(CompletionState.Cancelled, result.State); Assert.NotEmpty(result.Sensors);
        Assert.NotEmpty(result.Statistics); Assert.Equal(1, backend.Disposals);
    }
    [Fact] public void SchemaAndSelectionBoundsAgree()
    {
        var ids = Enumerable.Range(0, 33).Select(_ => Guid.NewGuid().ToString()).ToArray();
        Assert.Throws<ArgumentException>(() => DiagnosticInputs.Validate(DiagnosticJson.Element(new { sensorIds = ids }), false, false));
        Assert.Throws<ArgumentException>(() => DiagnosticInputs.Validate(DiagnosticJson.Element(new { ignored = new string('x', 8192) }), false, false));
        var parameters = DiagnosticInputs.Validate(Fixture.Json("{\"intervalMilliseconds\":10000,\"durationSeconds\":300,\"maxSamples\":600,\"outputBudgetBytes\":2097152}"), false, true);
        Assert.Equal(600, parameters.MaxSamples);
    }
    [Fact] public void RegistryExportsStrictSchemasAndExplicitBoundedOrContinuousSafetyMetadata()
    {
        var registry = Fixture.Engine().Registry;
        Assert.Equal(4, registry.Descriptors.Count);
        foreach (var descriptor in registry.Descriptors)
        {
            Assert.False(descriptor.InputSchema.GetProperty("additionalProperties").GetBoolean());
            if (descriptor.Id == LiveSensorsTool.Id)
            {
                Assert.Equal(0, descriptor.TimeoutSeconds);
                Assert.Equal(SideEffect.ContinuousMonitoring, descriptor.SideEffect);
            }
            else Assert.InRange(descriptor.TimeoutSeconds, 1, 310);
            Assert.NotEmpty(descriptor.PrivilegeRequirements);
            Assert.NotEmpty(descriptor.CancellationBehavior);
            Assert.Equal("DiagnosticResult/v1", descriptor.OutputContract);
        }
        Assert.Equal(JsonValueKind.Array, registry.Export().ValueKind);
        Assert.Throws<ArgumentException>(() => registry.Get("shell"));
        Assert.Throws<ArgumentException>(() => new DiagnosticToolRegistry([new InventoryTool(new FixtureInventory()), new InventoryTool(new FixtureInventory())]));
    }
    [Theory]
    [InlineData("[]")][InlineData("{\"shell\":\"whoami\"}")][InlineData("{\"durationSeconds\":0}")]
    [InlineData("{\"durationSeconds\":301}")][InlineData("{\"intervalMilliseconds\":499}")]
    [InlineData("{\"maxSamples\":601}")][InlineData("{\"maxSamples\":\"1\"}")]
    [InlineData("{\"maxSamples\":1.5}")][InlineData("{\"maxSamples\":1,\"maxSamples\":2}")]
    [InlineData("{\"outputBudgetBytes\":100}")][InlineData("{\"hardwareCategory\":\"Firmware\"}")]
    [InlineData("{\"sensorType\":\"Control\"}")][InlineData("{\"sensorIds\":[\"secret-device-serial\"]}")]
    [InlineData("{\"hardwareIds\":null}")][InlineData("{\"approved\":true}")]
    public async Task InvalidInputNeverOpensBackend(string json)
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        var result = await engine.ExecuteAsync(Fixture.Monitor, Fixture.Json(json));
        Assert.Equal(CompletionState.Rejected, result.State); Assert.Equal(0, backend.Opens);
    }
    [Fact] public async Task InventoryAndSnapshotRejectMonitoringOnlyParameters()
    {
        var engine = Fixture.Engine();
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("hardware.inventory", Fixture.Json("{\"sensorType\":\"Load\"}"))).State);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json("{\"durationSeconds\":10}"))).State);
    }
    [Fact] public async Task UnsupportedPlatformDoesNotCollect()
    {
        var backend = new FixtureBackend(); var inventory = new FixtureInventory();
        var engine = Fixture.Engine(backend, inventory, new TestEnvironment(false));
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json())).State);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("hardware.inventory", Fixture.Json())).State);
        Assert.Equal(0, backend.Opens); Assert.Equal(0, inventory.Calls);
    }
    [Fact] public async Task MonitoringRequiresExactSingleUseApproval()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"maxSamples\":1}");
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(Fixture.Monitor, input)).State);
        var mismatched = engine.ApproveMonitoring(Fixture.Monitor, input);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(Fixture.Monitor, Fixture.Json(), mismatched)).State);
        var grant = engine.ApproveMonitoring(Fixture.Monitor, input);
        Assert.Equal(CompletionState.Completed, (await engine.ExecuteAsync(Fixture.Monitor, input, grant)).State);
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(Fixture.Monitor, input, grant)).State);
        Assert.Equal(1, backend.Opens);
    }
    [Fact] public async Task CrossEngineApprovalIsRejected()
    {
        var input = Fixture.Json();
        var approval = Fixture.Engine().ApproveMonitoring(Fixture.Monitor, input);
        Assert.Equal(CompletionState.Rejected, (await Fixture.Engine().ExecuteAsync(Fixture.Monitor, input, approval)).State);
    }
    [Fact] public async Task SnapshotRetainsTopologyIdentityProvenanceAndPrivilege()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend, environment: new TestEnvironment(true, PrivilegeCategory.Elevated));
        var result = await engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Equal(CompletionState.Completed, result.State);
        Assert.Equal(PrivilegeCategory.Elevated, result.EffectivePrivilege);
        Assert.Equal(backend.HardwareId, result.Hardware[1].ParentId);
        Assert.Equal(backend.ChildId, Assert.Single(result.Sensors).HardwareId);
        Assert.Contains(backend.Source, result.Sources);
        Assert.Equal(TimeSpan.Zero, result.StartedAt.Offset);
        Assert.True(result.CompletedAt >= result.StartedAt);
        Assert.NotEqual(Guid.Empty, result.ExecutionId);
        var second = await engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Equal(result.Sensors[0].Id, second.Sensors[0].Id);
        Assert.Equal(2, backend.Disposals);
        Assert.Null(result.RawOutput);
    }
    [Theory][InlineData("Temperature", "°C")][InlineData("Clock", "MHz")][InlineData("Frequency", "Hz")]
    [InlineData("Throughput", "B/s")][InlineData("Energy", "mWh")][InlineData("Data", "GiB")][InlineData("SmallData", "MiB")]
    [InlineData("Voltage", "V")][InlineData("Current", "A")][InlineData("Power", "W")][InlineData("Load", "%")][InlineData("Fan", "RPM")]
    public void UpstreamUnitsAreExplicit(string type, string expected) => Assert.Equal(expected, LibreHardwareMonitorBackend.UnitFor(type));
    [Fact] public void UpstreamHardwareCategoriesAreNormalized()
    {
        Assert.Equal("Gpu", LibreHardwareMonitorBackend.CategoryFor(HardwareType.GpuNvidia));
        Assert.Equal("Motherboard", LibreHardwareMonitorBackend.CategoryFor(HardwareType.SuperIO));
        Assert.Null(LibreHardwareMonitorBackend.UnitFor("Control"));
    }
    [Theory][InlineData(double.NaN)][InlineData(double.PositiveInfinity)][InlineData(double.NegativeInfinity)]
    public async Task InvalidSamplesRemainUnavailableAndSerialize(double value)
    {
        var backend = new FixtureBackend { Values = [value] };
        var result = await Fixture.Engine(backend).ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Null(result.Sensors[0].Value); Assert.Equal(MeasurementAvailability.Invalid, result.Sensors[0].Availability);
        Assert.NotEmpty(result.Findings); DiagnosticJson.Serialize(result, 1048576);
    }
    [Fact] public async Task MissingSamplesAreNotZeroOrFaults()
    {
        var result = await Fixture.Engine(new() { Values = [null] }).ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Null(Assert.Single(result.Sensors).Value);
        Assert.All(result.Findings, f => { Assert.Null(f.Threshold); Assert.Equal("Information", f.Severity); });
    }
    [Fact] public async Task HighTemperatureHasNoUniversalFaultThreshold()
    {
        var result = await Fixture.Engine(new() { Values = [120] }).ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Empty(result.Findings);
    }
    [Fact] public async Task FiltersAreAppliedAtSharedBoundary()
    {
        var result = await Fixture.Engine().ExecuteAsync(Fixture.Snapshot, Fixture.Json("{\"hardwareCategory\":\"Gpu\"}"));
        Assert.Empty(result.Sensors);
    }
    [Fact] public async Task MonitoringCalculatesStatisticsAndCountsMissingValues()
    {
        var backend = new FixtureBackend { Values = [10, null, 30] }; var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"maxSamples\":3,\"durationSeconds\":3,\"intervalMilliseconds\":500}");
        var result = await engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input));
        Assert.Equal(CompletionState.Completed, result.State);
        var stats = Assert.Single(result.Statistics);
        Assert.Equal(10, stats.Minimum); Assert.Equal(30, stats.Maximum); Assert.Equal(20, stats.Average);
        Assert.Equal(2, stats.ValidSamples); Assert.Equal(1, stats.MissingSamples); Assert.Equal(3, stats.Points.Count);
        Assert.Equal(1, backend.Disposals);
    }
    [Fact] public async Task DisappearingSensorsCountMissingAndClearCurrent()
    {
        var backend = new FixtureBackend { DisappearAfterFirst = true }; var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"maxSamples\":2,\"intervalMilliseconds\":500}");
        var result = await engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input));
        var stats = Assert.Single(result.Statistics);
        Assert.Equal(1, stats.MissingSamples); Assert.Null(stats.Current);
    }
    [Fact] public async Task DurationTerminatesNormallyAndCleansUp()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"durationSeconds\":1,\"intervalMilliseconds\":10000}");
        var result = await engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input));
        Assert.Equal(CompletionState.Completed, result.State); Assert.Equal(1, backend.Reads); Assert.Equal(1, backend.Disposals);
    }
    [Fact] public async Task CancelDuringReadReleasesResourcesAndPreventsConcurrentExecution()
    {
        var backend = new FixtureBackend { BlockRead = true }; var engine = Fixture.Engine(backend);
        using var cancellation = new CancellationTokenSource();
        var running = engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json(), cancellationToken: cancellation.Token);
        await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync("hardware.inventory", Fixture.Json())).State);
        cancellation.Cancel();
        Assert.Equal(CompletionState.Cancelled, (await running).State); Assert.Equal(1, backend.Disposals);
        backend.BlockRead = false;
        Assert.Equal(CompletionState.Completed, (await engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json())).State);
    }
    [Fact] public async Task CancelBeforeExecutionDoesNotOpenBackend()
    {
        var backend = new FixtureBackend(); using var cts = new CancellationTokenSource(); cts.Cancel();
        var result = await Fixture.Engine(backend).ExecuteAsync(Fixture.Snapshot, Fixture.Json(), cancellationToken: cts.Token);
        Assert.Equal(CompletionState.Cancelled, result.State); Assert.Equal(0, backend.Opens);
    }
    [Theory][InlineData(true)][InlineData(false)] public async Task BackendFailuresAreExplicitAndPrivate(bool onOpen)
    {
        var backend = new FixtureBackend { ThrowOnOpen = onOpen, ThrowOnRead = !onOpen };
        var result = await Fixture.Engine(backend).ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Equal(CompletionState.Failed, result.State); Assert.Single(result.Errors);
        Assert.DoesNotContain("personal", result.Errors[0]); Assert.Equal(onOpen ? 0 : 1, backend.Disposals);
    }
    [Fact] public async Task InventoryFailurePreservesPartialEvidence()
    {
        var result = await Fixture.Engine(inventory: new() { ThrowAfterEvidence = true }).ExecuteAsync("hardware.inventory", Fixture.Json());
        Assert.Equal(CompletionState.Partial, result.State); Assert.Single(result.Observations);
    }
    [Fact] public async Task OutputBudgetProducesValidBoundedJsonAndStopsAcquisition()
    {
        var backend = new FixtureBackend { ManySensors = true }; var engine = Fixture.Engine(backend);
        var input = Fixture.Json("{\"outputBudgetBytes\":16384,\"maxSamples\":600}");
        var result = await engine.ExecuteAsync(Fixture.Monitor, input, engine.ApproveMonitoring(Fixture.Monitor, input));
        var bytes = DiagnosticJson.Serialize(result, 16384);
        Assert.InRange(bytes.Length, 1, 16384); Assert.Equal(CompletionState.Partial, result.State);
        Assert.NotEmpty(result.Warnings); Assert.Equal(1, backend.Reads); Assert.Equal(1, backend.Disposals);
        using var parsed = JsonDocument.Parse(bytes); Assert.Equal("hardware.sensors.monitor", parsed.RootElement.GetProperty("toolId").GetString());
        Assert.Throws<InvalidOperationException>(() => DiagnosticJson.Serialize(result, 1));
    }
}
