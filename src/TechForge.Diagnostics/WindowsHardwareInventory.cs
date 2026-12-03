using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace TechForge.Diagnostics;

public sealed class WindowsExecutionEnvironment : IExecutionEnvironment
{
    public bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;
    public PrivilegeCategory EffectivePrivilege
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return PrivilegeCategory.StandardUser;
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ? PrivilegeCategory.Elevated : PrivilegeCategory.StandardUser;
        }
    }
}

public sealed class WindowsHardwareInventory : IHardwareInventory
{
    private static ComponentKind Kind(string windowsClass) => windowsClass switch
    {
        "Win32_ComputerSystem" => ComponentKind.System,
        "Win32_OperatingSystem" => ComponentKind.WindowsInstallation,
        "Win32_Processor" => ComponentKind.Cpu,
        "Win32_PhysicalMemory" => ComponentKind.MemoryModule,
        "Win32_BaseBoard" => ComponentKind.Motherboard,
        "Win32_VideoController" => ComponentKind.Gpu,
        "Win32_Battery" => ComponentKind.Battery,
        "Win32_BIOS" => ComponentKind.Firmware,
        // The two inventory providers are not reconciled here. Physical disks come from storage enumeration.
        _ => ComponentKind.Unknown
    };
    private sealed record Field(string Property, string Label, string? Unit = null, double Scale = 1);
    private sealed record Query(string Category, string Class, Field[] Fields, string Scope = @"root\cimv2");
    private static readonly Query[] Queries =
    [
        new("Cpu", "Win32_Processor", [new("Manufacturer", "Manufacturer"), new("Name", "Model"),
            new("Architecture", "Architecture (Windows enumeration)"), new("NumberOfCores", "Physical cores"),
            new("NumberOfLogicalProcessors", "Logical processors"), new("LoadPercentage", "Reported processor load", "%"), new("MaxClockSpeed", "Reported maximum clock", "MHz"),
            new("CurrentClockSpeed", "Reported current clock", "MHz"), new("L2CacheSize", "L2 cache", "bytes", 1024), new("L3CacheSize", "L3 cache", "bytes", 1024)]),
        new("Memory", "Win32_ComputerSystem", [new("TotalPhysicalMemory", "Installed physical memory (OS reported)", "bytes"), new("Manufacturer", "Computer manufacturer"), new("Model", "Computer model"), new("PCSystemType", "Computer type (Windows enumeration)")]),
        new("Memory", "Win32_OperatingSystem", [new("FreePhysicalMemory", "Available physical memory", "bytes", 1024),
            new("TotalVisibleMemorySize", "OS visible physical memory", "bytes", 1024), new("Caption", "Windows edition"),
            new("Version", "Windows version"), new("BuildNumber", "Windows build")]),
        new("Memory", "Win32_PhysicalMemory", [new("Capacity", "Module capacity", "bytes"), new("SMBIOSMemoryType", "Memory type (SMBIOS enumeration)"),
            new("ConfiguredClockSpeed", "Configured memory speed (firmware reported)", "MHz"), new("Manufacturer", "Module manufacturer"),
            new("PartNumber", "Module part number"), new("DeviceLocator", "Reported slot"), new("BankLabel", "Reported bank")]),
        new("Battery", "Win32_Battery", [new("Name", "Battery model"), new("EstimatedChargeRemaining", "Reported battery charge", "%")]),
        new("Motherboard", "Win32_BaseBoard", [new("Manufacturer", "Manufacturer"), new("Product", "Model")]),
        new("Firmware", "Win32_BIOS", [new("Manufacturer", "Firmware manufacturer"), new("SMBIOSBIOSVersion", "Firmware version"), new("ReleaseDate", "Firmware release date (DMTF)")]),
        new("Gpu", "Win32_VideoController", [new("AdapterCompatibility", "GPU manufacturer"), new("Name", "GPU model"),
            new("DriverVersion", "Driver version"), new("VideoProcessor", "Video processor"), new("VideoModeDescription", "Current video mode")]),
        new("Storage", "Win32_DiskDrive", [new("Model", "Drive model"), new("Size", "Reported drive capacity", "bytes"),
            new("InterfaceType", "Reported interface"), new("MediaType", "Reported media description")]),
        new("Storage", "MSFT_PhysicalDisk", [new("FriendlyName", "Storage provider name"), new("Size", "Physical capacity", "bytes"),
            new("BusType", "Bus type (Windows enumeration)"), new("MediaType", "Media type (Windows enumeration)")], @"root\Microsoft\Windows\Storage")
    ];

    public Task CollectAsync(Action<HardwareNode> hardware, Action<Observation> observation, Action<string> limitation,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        limitation("Windows and firmware reported values may be incomplete or inaccurate. Storage provider entries are not deduplicated against Win32 drives.");
        limitation("WMI AdapterRAM is deliberately excluded: it cannot reliably represent modern GPU dedicated/shared memory. Chipset is unavailable through this collector.");
        foreach (var query in Queries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var searcher = new ManagementObjectSearcher(new ManagementScope(query.Scope),
                    new ObjectQuery($"SELECT {string.Join(',', query.Fields.Select(f => f.Property))} FROM {query.Class}"),
                    new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = false, BlockSize = 1 });
                using var results = searcher.Get();
                int count = 0;
                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (++count > 32) { limitation("Device enumeration capped at 32 entries per Windows class."); break; }
                        var node = new HardwareNode(Guid.NewGuid().ToString(), null, query.Category, $"{query.Class} #{count}", Kind(query.Class));
                        hardware(node);
                        foreach (var field in query.Fields)
                        {
                            var value = item[field.Property];
                            if (value is string text) value = string.IsNullOrWhiteSpace(text) ? null : ToolExecutionContext.Text(text.Trim());
                            if (value is not null && field.Unit is not null)
                            {
                                var numeric = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) * field.Scale;
                                value = double.IsFinite(numeric) && (field.Unit == "%" ? numeric is >= 0 and <= 100 : numeric > 0) ? numeric : null;
                            }
                            observation(new(Guid.NewGuid().ToString(), node.Id, query.Category, field.Label,
                                value is null ? null : DiagnosticJson.Element(value), field.Unit,
                                value is null ? ValueOrigin.Unavailable : ValueOrigin.Reported,
                                value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                                value is null ? EvidenceQuality.Unavailable : EvidenceQuality.ProviderReported,
                                $"Windows WMI {query.Scope}/{query.Class}.{field.Property}", DateTimeOffset.UtcNow));
                        }
                        if (query.Category == "Motherboard") Unavailable(node, "Chipset", "No reliable chipset interface in this collector.");
                        if (query.Category == "Gpu")
                        {
                            Unavailable(node, "Dedicated memory", "A dedicated DXGI collector is not implemented.");
                            Unavailable(node, "Shared memory", "A dedicated DXGI collector is not implemented.");
                        }
                    }
                }
                if (count == 0) MissingQuery(query, MeasurementAvailability.Missing);
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
            {
                limitation($"{query.Class} unavailable ({ex.GetType().Name}); other inventory queries continue.");
                MissingQuery(query, ex is UnauthorizedAccessException ? MeasurementAvailability.AccessDenied : MeasurementAvailability.Unsupported);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var firmware = new HardwareNode(Guid.NewGuid().ToString(), null, "Firmware", "Secure Boot");
        hardware(firmware);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", false);
            var value = key?.GetValue("UEFISecureBootEnabled");
            bool? enabled = value is int flag && flag is 0 or 1 ? flag == 1 : null;
            observation(new(Guid.NewGuid().ToString(), firmware.Id, "Firmware", "Reported Secure Boot state",
                enabled is null ? null : DiagnosticJson.Element(enabled), null,
                enabled is null ? ValueOrigin.Unavailable : ValueOrigin.Reported,
                enabled is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                enabled is null ? EvidenceQuality.Unavailable : EvidenceQuality.ProviderReported,
                "Windows HKLM SecureBoot/State/UEFISecureBootEnabled (read-only)", DateTimeOffset.UtcNow,
                "Windows reported state; no independent firmware verification."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        { Unavailable(firmware, "Secure Boot", "Windows state is unavailable or access denied."); }

        void Unavailable(HardwareNode node, string label, string reason) => observation(new(Guid.NewGuid().ToString(), node.Id,
            node.Category, label, null, null, ValueOrigin.Unavailable, MeasurementAvailability.Unsupported,
            EvidenceQuality.Unavailable, "Windows inventory", DateTimeOffset.UtcNow, reason));
        void MissingQuery(Query query, MeasurementAvailability availability)
        {
            var node = new HardwareNode(Guid.NewGuid().ToString(), null, query.Category, query.Class + " (unavailable)", Kind(query.Class));
            hardware(node);
            foreach (var field in query.Fields)
                observation(new(Guid.NewGuid().ToString(), node.Id, query.Category, field.Label, null, field.Unit,
                    ValueOrigin.Unavailable, availability, EvidenceQuality.Unavailable, "Windows WMI " + query.Class,
                    DateTimeOffset.UtcNow, "Windows did not provide this value."));
        }
    }, CancellationToken.None);
}
