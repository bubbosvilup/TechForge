using System.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace TechForge.Diagnostics.Center;

public partial class App : Application
{
    private ServiceProvider? _services;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var services = new ServiceCollection();
        services.AddSingleton<IHardwareInventory, WindowsHardwareInventory>();
        services.AddSingleton<IWindowsSystemSensorApi, WindowsSystemSensorApi>();
        services.AddSingleton<IStorageTemperatureApi, WindowsStorageTemperatureApi>();
        services.AddSingleton<INvidiaTelemetryFactory, NvmlTelemetryFactory>();
        services.AddSingleton<WindowsSystemSensorBackend>();
        services.AddSingleton<WindowsStorageTemperatureBackend>();
        services.AddSingleton<NvidiaSensorBackend>();
        services.AddSingleton<IHardwareSensorBackend>(s => new SensorBackendRouter(HardwareBackendCatalog.Create(
            s.GetRequiredService<WindowsSystemSensorBackend>(), s.GetRequiredService<WindowsStorageTemperatureBackend>(), s.GetRequiredService<NvidiaSensorBackend>())));
        services.AddSingleton<IExecutionEnvironment, WindowsExecutionEnvironment>();
        services.AddSingleton<WindowsStorageDiscovery>();
        services.AddSingleton<IStorageDiscovery>(s => s.GetRequiredService<WindowsStorageDiscovery>());
        services.AddSingleton<IStorageReliabilityReader>(s => s.GetRequiredService<WindowsStorageDiscovery>());
        services.AddSingleton<IStorageProtocolReader, WindowsStorageProtocolReader>();
        services.AddSingleton<StorageWorkspace>();
        services.AddSingleton<BenchmarkWorkspace>();
        services.AddSingleton<DiagnosticToolRegistry>(s => new([
            new InventoryTool(s.GetRequiredService<IHardwareInventory>()),
            new SensorsTool(s.GetRequiredService<IHardwareSensorBackend>(), false),
            new SensorsTool(s.GetRequiredService<IHardwareSensorBackend>(), true),
            .. StorageTool.Create(s.GetRequiredService<StorageWorkspace>()),
            .. BenchmarkTool.Create(s.GetRequiredService<BenchmarkWorkspace>())]));
        services.AddSingleton<DiagnosticEngine>();
        services.AddSingleton<ILocalInteraction, LocalInteraction>();
        services.AddSingleton<DiagnosticCenterViewModel>();
        services.AddSingleton<StorageInspectorViewModel>();
        services.AddSingleton<BenchmarkViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();
        _services.GetRequiredService<MainWindow>().Show();
    }
    protected override void OnExit(ExitEventArgs e) { _services?.Dispose(); base.OnExit(e); }
}
