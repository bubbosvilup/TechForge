using LibreHardwareMonitor.Hardware;

namespace TechForge.Diagnostics;

/// <summary>
/// Compatibility boundary retained from D01, deliberately blocked. In 0.9.6 even MemoryGroup
/// attempts RAMSPDToolkit DriverManager.LoadDriver. Computer.IsGpuEnabled opens multiple vendors
/// and fan-control objects. No upstream Computer is ever constructed or opened by TechForge D02.
/// </summary>
public sealed class LibreHardwareMonitorBackend : IHardwareSensorBackend
{
    public string Source => "LibreHardwareMonitorLib/0.9.6 (blocked after access-path review)";
    public Task<IHardwareSensorSession> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromException<IHardwareSensorSession>(new InvalidOperationException(
            "LHM groups are blocked: the reviewed paths do not satisfy the configured read-only/no-driver-install policy."));
    }
    public static string? UnitFor(string sensorType) => sensorType switch
    {
        "Temperature" => "°C", "Voltage" => "V", "Current" => "A", "Power" => "W", "Clock" => "MHz",
        "Load" or "Level" => "%", "Fan" => "RPM", "Throughput" => "B/s", "Frequency" => "Hz", "Energy" => "mWh",
        "Data" => "GiB", "SmallData" => "MiB", "PcieWidth" => "lanes", _ => null
    };
    public static string CategoryFor(HardwareType type) => type.ToString() switch
    {
        "Cpu" => "Cpu", "GpuNvidia" or "GpuAmd" or "GpuIntel" => "Gpu", "Memory" => "Memory",
        "Motherboard" or "SuperIO" => "Motherboard", "Storage" => "Storage", "Network" => "Network", "Battery" => "Battery", _ => "Other"
    };
}
