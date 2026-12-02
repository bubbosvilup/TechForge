using System.Text;

namespace TechForge.Diagnostics.Tests;

internal sealed class FixtureSystemApi : IWindowsSystemSensorApi
{
    public int Reads;
    public bool Missing, InvalidMemory;
    public WindowsSystemSample Read()
    {
        Reads++;
        return new(Missing ? null : new CpuTimes((ulong)Reads * 20, (ulong)Reads * 60, (ulong)Reads * 40),
            Missing ? null : 8UL * 1073741824, Missing ? null : InvalidMemory ? 16UL * 1073741824 : 2UL * 1073741824,
            Missing ? [] : [3200, null], ["Synthetic Windows API fixture only"]);
    }
}
internal sealed class FixtureStorageApi : IStorageTemperatureApi
{
    public int Reads;
    public bool Denied;
    public Task<IReadOnlyList<StorageTemperature>> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Reads++;
        if (Denied) throw new UnauthorizedAccessException();
        return Task.FromResult<IReadOnlyList<StorageTemperature>>([new("synthetic-local-index", 42, MeasurementAvailability.Available, null)]);
    }
}
internal sealed class FakeNvmlLibrary : INvmlLibrary
{
    public HashSet<string> Missing { get; } = [];
    public List<string> Requested { get; } = [];
    public int InitCalls, ShutdownCalls, LegacyTemperatureCalls, Disposals;
    public int InitStatus { get; set; }
    public int TemperatureStatus { get; set; }
    public int MemoryStatus { get; set; }
    public int ShutdownStatus { get; set; }
    public ulong SupportedMask { get; set; } = 0xe4;
    public ulong EventMask { get; set; } = 0x24;
    public T? Export<T>(string name) where T : Delegate
    {
        Requested.Add(name);
        return Missing.Contains(name) ? null : GetType().GetMethod(name)?.CreateDelegate<T>(this);
    }
    public int nvmlInit_v2() { InitCalls++; return InitStatus; }
    public int nvmlShutdown() { ShutdownCalls++; return ShutdownStatus; }
    public int nvmlDeviceGetCount_v2(out uint count) { count = 1; return 0; }
    public int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device) { device = new IntPtr(1); return 0; }
    public int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint size) { name.Append("SYNTHETIC NVIDIA GPU"); return 0; }
    public int nvmlDeviceGetTemperatureV(IntPtr device, ref NvmlNativeSession.TemperatureInfo info) { info.Temperature = 71; return TemperatureStatus; }
    public int nvmlDeviceGetTemperature(IntPtr device, uint type, out uint value) { LegacyTemperatureCalls++; value = 70; return 0; }
    public int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlNativeSession.Utilization value) { value = new() { Gpu = 40, Memory = 25 }; return 0; }
    public int nvmlDeviceGetClockInfo(IntPtr device, uint type, out uint value) { value = type == 0 ? 1750u : 7000u; return 0; }
    public int nvmlDeviceGetPowerUsage(IntPtr device, out uint value) { value = 125000; return 0; }
    public int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlNativeSession.Memory value) { value = new() { Total = 8UL << 30, Used = 2UL << 30, Free = 6UL << 30 }; return MemoryStatus; }
    public int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr device, out uint value) { value = 4; return 0; }
    public int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint value) { value = 16; return 0; }
    public int nvmlDeviceGetFanSpeedRPM(IntPtr device, ref NvmlNativeSession.FanInfo info) { info.Speed = 1800; return 0; }
    public int nvmlDeviceGetCurrentClocksEventReasons(IntPtr device, out ulong value) { value = EventMask; return 0; }
    public int nvmlDeviceGetSupportedClocksEventReasons(IntPtr device, out ulong value) { value = SupportedMask; return 0; }
    public void Dispose() => Disposals++;
}
internal sealed class FakeNvidiaFactory : INvidiaTelemetryFactory
{
    public int Opens;
    public bool Unavailable;
    public List<FakeNvmlLibrary> Libraries { get; } = [];
    public INvidiaTelemetrySession Open()
    {
        Opens++;
        if (Unavailable) throw new SensorBackendUnavailableException("Synthetic trust/compatibility rejection; no native DLL loaded.");
        var library = new FakeNvmlLibrary(); Libraries.Add(library); return new NvmlNativeSession(library);
    }
}
internal static class AdvancedFixture
{
    public static (DiagnosticEngine Engine, FixtureSystemApi Windows, FixtureStorageApi Storage, FakeNvidiaFactory Nvidia) Create()
    {
        var windows = new FixtureSystemApi(); var storage = new FixtureStorageApi(); var nvidia = new FakeNvidiaFactory();
        var router = new SensorBackendRouter(HardwareBackendCatalog.Create(new WindowsSystemSensorBackend(windows), new WindowsStorageTemperatureBackend(storage), new NvidiaSensorBackend(nvidia)));
        var registry = new DiagnosticToolRegistry([new InventoryTool(new FixtureInventory()), new SensorsTool(router, false), new SensorsTool(router, true)]);
        return (new DiagnosticEngine(registry, new TestEnvironment()), windows, storage, nvidia);
    }
}
