using System.Runtime.InteropServices;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class AdvancedBackendTests
{
    [Fact] public void RepeatedMaximumTopologyDoesNotFalselyExhaustTheNodeBudget()
    {
        var tool = Fixture.Engine().Registry.Get(Fixture.Snapshot);
        var context = new ToolExecutionContext(tool.Descriptor, tool.Validate(Fixture.Json()), Guid.NewGuid(), DateTimeOffset.UtcNow, PrivilegeCategory.StandardUser, null);
        var nodes = Enumerable.Range(0, 128).Select(i => new HardwareNode(Guid.NewGuid().ToString(), null, "Cpu", "Synthetic node " + i)).ToArray();
        var snapshot = new SensorSnapshot(nodes, [], []);
        context.AddSnapshot(snapshot, false); context.AddSnapshot(snapshot, false);
        var result = context.Result(CompletionState.Completed);
        Assert.Equal(128, result.Hardware.Count); Assert.Equal(CompletionState.Completed, result.State); Assert.Empty(result.Warnings);
    }
    [Fact] public async Task InventoryOnlyUiCommandDoesNotActivateAnySensorBackend()
    {
        var fixture = AdvancedFixture.Create(); var vm = new DiagnosticCenterViewModel(fixture.Engine, new FixtureInteraction());
        await vm.InventoryCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.Inventory); Assert.Empty(vm.Sensors);
        Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Storage.Reads); Assert.Equal(0, fixture.Nvidia.Opens);
        vm.AccessProfile = HardwareAccessProfile.Professional; Assert.False(vm.CollectCommand.CanExecute(null)); Assert.False(vm.StartMonitoringCommand.CanExecute(null));
    }
    [Fact] public async Task RouterCancellationRetainsCompletedGroupsAndDisposesEverySession()
    {
        var first = new FixtureBackend(); var second = new FixtureBackend { BlockRead = true };
        var registrations = new[]
        {
            new SensorBackendRegistration(new("test.first", "First", HardwareAccessProfile.Standard, [], "Test", "None", BackendAvailability.NotProbed, "Test", "Fixture"), ["Cpu"], first),
            new SensorBackendRegistration(new("test.second", "Second", HardwareAccessProfile.Standard, [], "Test", "None", BackendAvailability.NotProbed, "Test", "Fixture"), ["Cpu"], second)
        };
        var router = new SensorBackendRouter(registrations);
        var session = await router.OpenAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var read = session.ReadAsync(cts.Token);
        await second.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cts.Cancel();
        var result = await read; Assert.Single(result.Sensors); Assert.Equal(first.SensorId, result.Sensors[0].Id);
        await session.DisposeAsync(); await session.DisposeAsync(); Assert.Equal(1, first.Disposals); Assert.Equal(1, second.Disposals);
        await using var reopened = await router.OpenAsync(CancellationToken.None);
    }
    [Fact] public async Task NativeSessionGateAndCancellationReleaseOnlyTheOwnedSession()
    {
        var factory = new FakeNvidiaFactory(); var backend = new NvidiaSensorBackend(factory);
        var session = await backend.OpenAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => backend.OpenAsync(CancellationToken.None));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReadAsync(cts.Token));
        await session.DisposeAsync(); await session.DisposeAsync();
        Assert.Equal(1, factory.Libraries[0].Disposals); Assert.Equal(1, factory.Libraries[0].ShutdownCalls);
        await using var reopened = await backend.OpenAsync(CancellationToken.None); Assert.Equal(2, factory.Opens);
    }
    [Fact] public async Task NvidiaFlagsBecomeReportedInformationFindingsWithoutFaultInference()
    {
        var fixture = AdvancedFixture.Create(); var input = Fixture.Json("{\"accessProfile\":\"AdvancedSensors\",\"hardwareCategory\":\"Gpu\"}");
        var result = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, input, fixture.Engine.ApproveSensorAccess(Fixture.Snapshot, input));
        Assert.Contains(result.Findings, f => f.Id == "gpu.reported.event.sw.thermal" && f.MeasuredValue == 1 && f.Severity == "Information");
        Assert.All(result.Findings, f => Assert.DoesNotContain("defective", f.Description));
        Assert.All(result.Sensors.Where(s => s.Type == "Indicator"), s => Assert.Equal(ValueOrigin.Reported, s.Origin));
    }
    [Fact] public async Task UppercaseGuidSelectionsAreCanonicalized()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        var result = await engine.ExecuteAsync(Fixture.Snapshot, DiagnosticJson.Element(new { sensorIds = new[] { backend.SensorId.ToUpperInvariant() } }));
        Assert.Single(result.Sensors);
    }
    [Fact] public void CatalogAndUiConstructionNeverProbeNativeHardwareOrTrust()
    {
        var fixture = AdvancedFixture.Create();
        var vm = new DiagnosticCenterViewModel(fixture.Engine, new FixtureInteraction());
        fixture.Engine.Registry.Export(); vm.AccessProfile = HardwareAccessProfile.AdvancedSensors;
        Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Storage.Reads); Assert.Equal(0, fixture.Nvidia.Opens);
        Assert.Contains("conferma", vm.Scope, StringComparison.OrdinalIgnoreCase);
    }
    [Fact] public async Task LegacyLhmBackendIsBlockedBeforeCreatingAnyUpstreamComputer()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => new LibreHardwareMonitorBackend().OpenAsync(CancellationToken.None));
    }
    [Fact] public async Task DefaultStandardReadsWindowsOnlyAndKeepsModulesIndependent()
    {
        var fixture = AdvancedFixture.Create(); fixture.Storage.Denied = true;
        var result = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json());
        Assert.Equal(CompletionState.Completed, result.State); Assert.Equal(HardwareAccessProfile.Standard, result.AccessProfile);
        Assert.Equal(0, fixture.Nvidia.Opens); Assert.Contains(result.Sensors, s => s.Type == "Clock" && s.Value == 3200);
        Assert.Equal(80, result.Sensors.Single(s => s.Label.StartsWith("Utilizzo CPU")).Value);
        Assert.Equal(75, result.Sensors.Single(s => s.Label.StartsWith("Utilizzo memoria")).Value);
        Assert.Contains(result.BackendCapabilities!, c => c.Id == "windows.storage.temperature" && c.Availability == BackendAvailability.Unavailable);
        Assert.Contains(result.BackendCapabilities!, c => c.Id == "nvidia.nvml" && c.Availability == BackendAvailability.DisabledByProfile);
        Assert.DoesNotContain("synthetic-local-index", System.Text.Encoding.UTF8.GetString(DiagnosticJson.Serialize(result, 2097152)));
    }
    [Fact] public async Task AdvancedSnapshotNeedsExactOneUseGrantBeforeAnyRead()
    {
        var fixture = AdvancedFixture.Create(); var input = Fixture.Json("{\"accessProfile\":\"AdvancedSensors\",\"hardwareCategory\":\"Gpu\"}");
        Assert.Equal(CompletionState.Rejected, (await fixture.Engine.ExecuteAsync(Fixture.Snapshot, input)).State);
        Assert.Equal(0, fixture.Nvidia.Opens); Assert.Equal(0, fixture.Windows.Reads);
        var grant = fixture.Engine.ApproveSensorAccess(Fixture.Snapshot, input);
        var result = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, input, grant);
        Assert.Equal(HardwareAccessProfile.AdvancedSensors, result.AccessProfile);
        Assert.Equal(1, fixture.Nvidia.Opens); Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Storage.Reads);
        Assert.Contains(result.Sensors, s => s.Type == "Power" && s.Unit == "W" && s.Value == 125);
        Assert.Contains(result.Sensors, s => s.Type == "Temperature" && s.Value == 71);
        Assert.Contains(result.Hardware, h => h.ParentId is not null);
        Assert.Equal(CompletionState.Rejected, (await fixture.Engine.ExecuteAsync(Fixture.Snapshot, input, grant)).State);
        Assert.All(fixture.Nvidia.Libraries, l => { Assert.Equal(1, l.ShutdownCalls); Assert.Equal(1, l.Disposals); });
    }
    [Fact] public async Task StandardMonitoringGrantCannotAuthorizeAdvancedOperation()
    {
        var fixture = AdvancedFixture.Create();
        var grant = fixture.Engine.ApproveMonitoring(Fixture.Monitor, Fixture.Json("{\"maxSamples\":1}"));
        var result = await fixture.Engine.ExecuteAsync(Fixture.Monitor, Fixture.Json("{\"maxSamples\":1,\"accessProfile\":\"AdvancedSensors\"}"), grant);
        Assert.Equal(CompletionState.Rejected, result.State); Assert.Equal(0, fixture.Nvidia.Opens); Assert.Equal(0, fixture.Windows.Reads);
    }
    [Fact] public async Task ProfessionalAndUnknownProfilesDoNotAccessAnyBackend()
    {
        var fixture = AdvancedFixture.Create();
        foreach (var profile in new[] { "Professional", "professional", "Admin", "1" })
            Assert.Equal(CompletionState.Rejected, (await fixture.Engine.ExecuteAsync(Fixture.Snapshot, DiagnosticJson.Element(new { accessProfile = profile }))).State);
        Assert.Equal(0, fixture.Nvidia.Opens); Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Storage.Reads);
        Assert.Contains(fixture.Engine.Registry.Descriptors.SelectMany(d => d.BackendCapabilities ?? []), c => c.Id == "lhm.cpu" && c.Availability == BackendAvailability.Blocked);
    }
    [Fact] public async Task OptionalGpuFailureRetainsStandardEvidenceWithoutFallbackOrRetry()
    {
        var fixture = AdvancedFixture.Create(); fixture.Nvidia.Unavailable = true;
        var input = Fixture.Json("{\"accessProfile\":\"AdvancedSensors\",\"maxSamples\":2,\"intervalMilliseconds\":500}");
        var result = await fixture.Engine.ExecuteAsync(Fixture.Monitor, input, fixture.Engine.ApproveMonitoring(Fixture.Monitor, input));
        Assert.NotEmpty(result.Sensors); Assert.Equal(1, fixture.Nvidia.Opens);
        Assert.Contains(result.BackendCapabilities!, c => c.Id == "nvidia.nvml" && c.Availability == BackendAvailability.Unavailable && c.Reason.Contains("Synthetic"));
        Assert.All(result.Statistics, s => Assert.InRange(s.ValidSamples + s.MissingSamples, 1, 2));
    }
    [Fact] public async Task ParentHardwareSelectionIncludesDescendantSensorsAtSharedBoundary()
    {
        var backend = new FixtureBackend(); var engine = Fixture.Engine(backend);
        var result = await engine.ExecuteAsync(Fixture.Snapshot, DiagnosticJson.Element(new { hardwareIds = new[] { backend.HardwareId } }));
        Assert.Single(result.Sensors); Assert.Equal(backend.ChildId, result.Sensors[0].HardwareId);
    }
    [Fact] public async Task KnownCpuSelectionDoesNotOpenAdvancedGpuOrStorage()
    {
        var fixture = AdvancedFixture.Create();
        var initial = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, Fixture.Json("{\"hardwareCategory\":\"Cpu\"}"));
        var id = initial.Hardware.Single(h => h.Category == "Cpu").Id;
        var input = DiagnosticJson.Element(new { accessProfile = "AdvancedSensors", hardwareIds = new[] { id } });
        var result = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, input, fixture.Engine.ApproveSensorAccess(Fixture.Snapshot, input));
        Assert.NotEmpty(result.Sensors); Assert.All(result.Sensors, s => Assert.Equal("Cpu", s.Category));
        Assert.Equal(0, fixture.Nvidia.Opens); Assert.Equal(0, fixture.Storage.Reads);
    }
    [Fact] public async Task UnknownSelectionIsNotAnExcuseToProbeAllBackends()
    {
        var fixture = AdvancedFixture.Create();
        var result = await fixture.Engine.ExecuteAsync(Fixture.Snapshot, DiagnosticJson.Element(new { sensorIds = new[] { Guid.NewGuid().ToString() } }));
        Assert.Equal(CompletionState.Failed, result.State); Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Nvidia.Opens);
    }
    [Theory][InlineData(true, false)][InlineData(false, true)] public async Task MissingOrInconsistentWindowsValuesRemainNull(bool missing, bool inconsistent)
    {
        var api = new FixtureSystemApi { Missing = missing, InvalidMemory = inconsistent }; var backend = new WindowsSystemSensorBackend(api);
        await using var session = await backend.OpenAsync(CancellationToken.None);
        var result = await session.ReadAsync(CancellationToken.None);
        Assert.All(result.Sensors.Where(s => s.Category == "Memory"), s => { Assert.Null(s.Value); Assert.Equal(ValueOrigin.Unavailable, s.Origin); });
    }
    [Fact] public void CpuCounterResetAndMissingBaselineDoNotProduceInventedLoad()
    {
        Assert.Null(WindowsSystemSensorBackend.Utilization(null, new(1, 2, 3)));
        Assert.Null(WindowsSystemSensorBackend.Utilization(new(2, 5, 5), new(1, 2, 3)));
        Assert.Null(WindowsSystemSensorBackend.Utilization(new(1, 2, 3), new(1, 2, 3)));
        Assert.Equal(0, WindowsSystemSensorBackend.Utilization(new(0, 0, 0), new(10, 10, 0)));
    }
    [Fact] public async Task NvidiaQueryAdapterNormalizesUnitsAndPreservesReportedFlags()
    {
        using var native = new NvmlNativeSession(new FakeNvmlLibrary());
        var gpu = Assert.Single(native.Read(CancellationToken.None));
        Assert.Equal(125, gpu.Sensors.Single(s => s.Key == "power").Value);
        Assert.Equal(8, gpu.Sensors.Single(s => s.Key == "memory.total").Value);
        Assert.Equal(1800, gpu.Sensors.Single(s => s.Key == "fan.0").Value);
        Assert.Equal(ValueOrigin.Reported, gpu.Sensors.Single(s => s.Key == "fan.0").Origin);
        Assert.Equal(1, gpu.Sensors.Single(s => s.Key == "event.sw.thermal").Value);
        Assert.Equal(0, gpu.Sensors.Single(s => s.Key == "event.hw.thermal").Value);
        Assert.Null(gpu.Sensors.Single(s => s.Key == "hotspot").Value);
        Assert.Null(gpu.Sensors.Single(s => s.Key == "voltage").Value);
        Assert.Equal(12, Marshal.SizeOf<NvmlNativeSession.TemperatureInfo>());
        Assert.Equal(12, Marshal.SizeOf<NvmlNativeSession.FanInfo>());
    }
    [Fact] public void NvmlErrorsAndUnsupportedFlagsNeverTurnIntoZeroMeasurements()
    {
        var library = new FakeNvmlLibrary { TemperatureStatus = 3, MemoryStatus = 4, SupportedMask = 0 };
        using var native = new NvmlNativeSession(library); var gpu = native.Read(CancellationToken.None)[0];
        Assert.All(gpu.Sensors.Where(s => s.Key.StartsWith("memory.") && s.Type == "Data"), s => { Assert.Null(s.Value); Assert.Equal(MeasurementAvailability.AccessDenied, s.Availability); });
        Assert.Null(gpu.Sensors.Single(s => s.Key == "temperature").Value); Assert.Equal(0, library.LegacyTemperatureCalls);
        Assert.All(gpu.Sensors.Where(s => s.Type == "Indicator"), s => Assert.Null(s.Value));
        Assert.DoesNotContain(library.Requested, n => n.Contains("Set") || n.Contains("Serial") || n.Contains("UUID") || n.Contains("Process"));
    }
    [Fact] public void MissingModernTemperatureSymbolUsesOnlyPublishedLegacyAbi()
    {
        var library = new FakeNvmlLibrary(); library.Missing.Add("nvmlDeviceGetTemperatureV");
        using var native = new NvmlNativeSession(library);
        Assert.Equal(70, native.Read(CancellationToken.None)[0].Sensors.Single(s => s.Key == "temperature").Value);
        Assert.Equal(1, library.LegacyTemperatureCalls);
    }
    [Fact] public void NvmlInitializationAndShutdownFailuresReleaseLibrary()
    {
        var failing = new FakeNvmlLibrary { InitStatus = 9 };
        Assert.Throws<SensorBackendUnavailableException>(() => new NvmlNativeSession(failing)); Assert.Equal(1, failing.Disposals); Assert.Equal(0, failing.ShutdownCalls);
        var shutdown = new FakeNvmlLibrary { ShutdownStatus = 1 }; var native = new NvmlNativeSession(shutdown);
        Assert.Throws<InvalidOperationException>(native.Dispose); Assert.Equal(1, shutdown.Disposals); native.Dispose(); Assert.Equal(1, shutdown.ShutdownCalls);
    }
    [Fact] public async Task FilteredRowsKeepSelectionAndIdentityAcrossSearchChanges()
    {
        var vm = new DiagnosticCenterViewModel(Fixture.Engine(), new FixtureInteraction { Approve = true }) { LimitedMonitoring = true, MaxSamples = "1" };
        await vm.StartMonitoringCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.Sensors); row.IsGraphed = true;
        vm.Search = "hidden"; Assert.Empty(vm.Sensors); Assert.Single(vm.GraphSeries);
        vm.Search = ""; Assert.Same(row, Assert.Single(vm.Sensors)); Assert.True(vm.Sensors[0].IsGraphed);
    }
    [Fact] public async Task UiNonstandardSnapshotCannotSkipConfirmationAndProfessionalCollectIsBlocked()
    {
        var fixture = AdvancedFixture.Create(); var interaction = new FixtureInteraction();
        var vm = new DiagnosticCenterViewModel(fixture.Engine, interaction) { AccessProfile = HardwareAccessProfile.AdvancedSensors };
        await vm.SnapshotCommand.ExecuteAsync(null); Assert.Equal(0, fixture.Nvidia.Opens); Assert.Equal(1, interaction.Confirmations);
        vm.AccessProfile = HardwareAccessProfile.Professional; await vm.CollectCommand.ExecuteAsync(null);
        Assert.Equal(0, fixture.Windows.Reads); Assert.Equal(0, fixture.Nvidia.Opens);
    }
}
