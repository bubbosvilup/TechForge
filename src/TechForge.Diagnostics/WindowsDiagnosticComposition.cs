namespace TechForge.Diagnostics;

public sealed record WindowsDiagnosticComposition(DiagnosticEngine Engine, BenchmarkWorkspace Benchmarks)
{
    public static WindowsDiagnosticComposition Create()
    {
        var discovery = new WindowsStorageDiscovery();
        var storage = new StorageWorkspace(discovery, discovery, new WindowsStorageProtocolReader(discovery));
        var sensors = new SensorBackendRouter(HardwareBackendCatalog.Create(
            new WindowsSystemSensorBackend(new WindowsSystemSensorApi()),
            new WindowsStorageTemperatureBackend(new WindowsStorageTemperatureApi(storage)),
            new NvidiaSensorBackend(new NvmlTelemetryFactory())));
        var benchmarks = new BenchmarkWorkspace(storage);
        var engine = new DiagnosticEngine(new([
            new InventoryTool(new WindowsHardwareInventory()),
            new SensorsTool(sensors, false),
            new SensorsTool(sensors, true),
            new LiveSensorsTool(sensors),
            new MemoryPatternTool(),
            new HardwareVerificationTool(true), new HardwareVerificationTool(false),
            .. StorageTool.Create(storage),
            .. BenchmarkTool.Create(benchmarks)
        ]), new WindowsExecutionEnvironment());
        return new(engine, benchmarks);
    }
}
