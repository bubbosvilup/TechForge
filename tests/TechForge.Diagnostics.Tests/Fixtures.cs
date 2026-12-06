using System.Text.Json;
using System.IO;
using TechForge.Diagnostics.Center;

namespace TechForge.Diagnostics.Tests;

internal sealed class TestEnvironment(bool supported = true, PrivilegeCategory privilege = PrivilegeCategory.StandardUser) : IExecutionEnvironment
{
    public bool IsSupported => supported;
    public PrivilegeCategory EffectivePrivilege => privilege;
}
internal sealed class FixtureInventory : IHardwareInventory
{
    public int Calls { get; private set; }
    public bool ThrowAfterEvidence { get; set; }
    public Task CollectAsync(Action<HardwareNode> hardware, Action<Observation> observation, Action<string> limitation, CancellationToken token)
    {
        Calls++; token.ThrowIfCancellationRequested();
        var id = Guid.NewGuid().ToString(); hardware(new(id, null, "Cpu", "Synthetic CPU"));
        observation(new(Guid.NewGuid().ToString(), id, "Cpu", "Model", DiagnosticJson.Element("Synthetic processor"), null,
            ValueOrigin.Reported, MeasurementAvailability.Available, EvidenceQuality.ProviderReported, "test fixture", DateTimeOffset.UtcNow));
        if (ThrowAfterEvidence) throw new InvalidOperationException("synthetic failure");
        return Task.CompletedTask;
    }
}
internal sealed class FixtureBackend : IHardwareSensorBackend
{
    public string Source => "synthetic test fixture";
    public string HardwareId { get; } = Guid.NewGuid().ToString();
    public string ChildId { get; } = Guid.NewGuid().ToString();
    public string SensorId { get; } = Guid.NewGuid().ToString();
    public int Opens, Reads, Disposals;
    public double?[] Values { get; set; } = [10, 20, 30];
    public bool ThrowOnOpen, ThrowOnRead, BlockRead, ManySensors, DisappearAfterFirst;
    public IReadOnlyList<string> Limitations { get; set; } = ["TEST DATA ONLY"];
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<IHardwareSensorSession> OpenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Opens++;
        if (ThrowOnOpen) throw new InvalidOperationException("do not leak personal/path details");
        return Task.FromResult<IHardwareSensorSession>(new Session(this));
    }
    private sealed class Session(FixtureBackend owner) : IHardwareSensorSession
    {
        public async Task<SensorSnapshot> ReadAsync(CancellationToken token)
        {
            int index = owner.Reads++; owner.Entered.TrySetResult();
            if (owner.BlockRead) await Task.Delay(Timeout.Infinite, token);
            if (owner.ThrowOnRead) throw new IOException("synthetic error");
            double? value = owner.Values[Math.Min(index, owner.Values.Length - 1)];
            var sensors = new List<SensorReading>();
            if (!owner.DisappearAfterFirst || index == 0)
                for (int count = 0; count < (owner.ManySensors ? 128 : 1); count++)
                    sensors.Add(new(owner.ManySensors ? StableId(count) : owner.SensorId, owner.ChildId, "Cpu", "Temperature",
                        owner.ManySensors ? new string('x', 256) : "Synthetic temperature", "°C", value,
                        value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                        DateTimeOffset.UtcNow, owner.Source));
            return new([new(owner.HardwareId, null, "Cpu", "Synthetic CPU"), new(owner.ChildId, owner.HardwareId, "Cpu", "Synthetic core")], sensors, owner.Limitations);
        }
        private static string StableId(int count) => new Guid(count, 0, 0, new byte[8]).ToString();
        public ValueTask DisposeAsync() { owner.Disposals++; return ValueTask.CompletedTask; }
    }
}
internal sealed class FixtureInteraction : ILocalInteraction
{
    public bool Approve;
    public int Confirmations;
    public byte[]? Export;
    public bool ConfirmMonitoring(string scope) { Confirmations++; return Approve; }
    public Task ExportAsync(byte[] json) { Export = json; return Task.CompletedTask; }
}
internal static class Fixture
{
    public static JsonElement Json(string json = "{}") => JsonDocument.Parse(json).RootElement.Clone();
    public static DiagnosticEngine Engine(FixtureBackend? backend = null, FixtureInventory? inventory = null, IExecutionEnvironment? environment = null) =>
        new(new([new InventoryTool(inventory ?? new()), new SensorsTool(backend ?? new(), false), new SensorsTool(backend ?? new(), true), new LiveSensorsTool(backend ?? new())]), environment ?? new TestEnvironment());
    public const string Monitor = "hardware.sensors.monitor";
    public const string Snapshot = "hardware.sensors.snapshot";
}
