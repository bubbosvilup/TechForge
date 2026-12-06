using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed record WindowsDiagnosticQuery(string Table, string Class, string Fields, string Filter = "",
    string Namespace = @"root\cimv2");

internal interface IWindowsDiagnosticSource
{
    DiagnosticPrivilege GetExecutionPrivilege();
    List<Dictionary<string, string>> Read(WindowsDiagnosticQuery query, CancellationToken token);
}

internal sealed class WindowsDiagnostics(IWindowsDiagnosticSource source, TimeProvider? time = null) : IDiagnosticCollector
{
    // A provider can block inside COM. Never start overlapping work while an abandoned query drains.
    private readonly SemaphoreSlim worker = new(1, 1);

    public DiagnosticPrivilege GetExecutionPrivilege() => source.GetExecutionPrivilege();

    public Task<JsonElement> CollectAsync(string capability, CancellationToken token) => Task.Run(async () =>
    {
        await worker.WaitAsync(token);
        try { return Collect(capability, token); }
        finally { worker.Release(); }
    }, token);

    private static readonly WindowsDiagnosticQuery[] Aggregates =
    [
        new("CPU", "Win32_PerfFormattedData_PerfOS_Processor", "PercentProcessorTime", "Name='_Total'"),
        new("Memory", "Win32_PerfFormattedData_PerfOS_Memory", "AvailableMBytes,PercentCommittedBytesInUse"),
        new("Disk", "Win32_PerfFormattedData_PerfDisk_PhysicalDisk", "DiskBytesPersec,CurrentDiskQueueLength", "Name='_Total'")
    ];

    private WindowsDiagnosticQuery[] Queries(string id) => id switch
    {
        DiagnosticRegistry.PerformanceSnapshot => Aggregates,
        "performance" => [
            .. Aggregates,
            new("Processes", "Win32_PerfFormattedData_PerfProc_Process", "Name,PercentProcessorTime,WorkingSetPrivate",
                "Name <> '_Total' AND Name <> 'Idle' AND (PercentProcessorTime >= 5 OR WorkingSetPrivate >= 268435456)")],
        "battery" => [
            new("Battery", "Win32_Battery", "EstimatedChargeRemaining,BatteryStatus"),
            new("DesignCapacity", "BatteryStaticData", "DesignedCapacity", Namespace: @"root\wmi"),
            new("FullChargeCapacity", "BatteryFullChargedCapacity", "FullChargedCapacity", Namespace: @"root\wmi")],
        "events" => [new("SystemErrors", "Win32_NTLogEvent", "EventCode,SourceName,TimeGenerated",
            "LogFile='System' AND EventType=1 AND TimeGenerated >= '" +
            (time ?? TimeProvider.System).GetUtcNow().AddDays(-1).ToString("yyyyMMddHHmmss.ffffff'+000'", CultureInfo.InvariantCulture) + "'")],
        "memory.events" => [new("MemoryAndWheaEvents", "Win32_NTLogEvent", "EventCode,SourceName,TimeGenerated,RecordNumber,Type",
            "LogFile='System' AND (SourceName='Microsoft-Windows-MemoryDiagnostics-Results' OR SourceName='Microsoft-Windows-WHEA-Logger') AND TimeGenerated >= '" +
            (time ?? TimeProvider.System).GetUtcNow().AddDays(-60).ToString("yyyyMMddHHmmss.ffffff'+000'", CultureInfo.InvariantCulture) + "'")],
        "network" => [new("IpInterfaces", "Win32_NetworkAdapterConfiguration",
            "Index,Description,DHCPEnabled,IPAddress,IPSubnet,DefaultIPGateway,DNSServerSearchOrder", "IPEnabled=True")],
        "drivers" => [new("DeviceErrors", "Win32_PnPEntity", "Name,Manufacturer,Service,ConfigManagerErrorCode,PNPDeviceID",
            "ConfigManagerErrorCode <> 0")],
        _ => throw new ArgumentException("Capacità non registrata.")
    };

    private JsonElement Collect(string id, CancellationToken token)
    {
        var tables = new Dictionary<string, List<Dictionary<string, string>>>();
        foreach (var query in Queries(id))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                tables[query.Table] = source.Read(query, token);
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                tables[query.Table] = [new() { ["Availability"] = "Non disponibile tramite Windows" }];
            }
        }
        if (id == "drivers")
            AttachDriverMetadata(tables, token);
        // Retain a row only when it fits the output budget, including JSON escaping.
        while (JsonSerializer.SerializeToUtf8Bytes(tables).Length > 24000)
        {
            var largest = tables.Values.MaxBy(x => x.Count)!;
            largest.RemoveAt(largest.Count - 1);
        }
        return JsonSerializer.SerializeToElement(tables);
    }

    private void AttachDriverMetadata(Dictionary<string, List<Dictionary<string, string>>> tables, CancellationToken token)
    {
        // Device IDs are used only for the in-memory join and are removed from the exported result.
        var problemDevices = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in tables["DeviceErrors"])
            if (row.Remove("PNPDeviceID", out var id) && id != "Non disponibile")
                problemDevices[id] = row;

        foreach (var (id, row) in problemDevices)
        {
            token.ThrowIfCancellationRequested();
            // The input is a local WMI value. Limit it to standard PnP ID characters and escape WQL backslashes.
            if (id.Length > 256 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '\\' or '&' or '_' or '-' or '{' or '}' or '.' or '#'))
                continue;
            try
            {
                var driver = source.Read(new("Driver", "Win32_PnPSignedDriver",
                    "DriverVersion,DriverDate,DriverProviderName,IsSigned",
                    "DeviceID='" + id.Replace(@"\", @"\\", StringComparison.Ordinal) + "'"), token).FirstOrDefault();
                foreach (var field in new[] { "DriverVersion", "DriverDate", "DriverProviderName", "IsSigned" })
                    row[field] = driver?.GetValueOrDefault(field) ?? "Non disponibile";
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                row["DriverAvailability"] = "Non disponibile tramite Windows";
            }
        }
    }
}
