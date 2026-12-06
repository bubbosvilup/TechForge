using System.Text.Json;

namespace TechForge.Diagnostics;

public sealed record ToolParameters(string? HardwareCategory, string? SensorType,
    IReadOnlyList<string> HardwareIds, IReadOnlyList<string> SensorIds,
    int IntervalMilliseconds, int DurationSeconds, int MaxSamples, int OutputBudgetBytes,
    HardwareAccessProfile AccessProfile = HardwareAccessProfile.Standard,
    string? DiskId = null, bool DirectProtocol = false, BenchmarkRequest? Benchmark = null, bool Continuous = false,
    TechForge.Core.MemoryVerificationPlan? MemoryVerification = null, TechForge.Core.CpuVerificationPlan? CpuVerification = null)
{
    public bool Matches(SensorReading reading) =>
        (HardwareCategory is null || reading.Category == HardwareCategory) &&
        (SensorType is null || reading.Type == SensorType) &&
        (HardwareIds.Count == 0 || HardwareIds.Contains(reading.HardwareId)) &&
        (SensorIds.Count == 0 || SensorIds.Contains(reading.Id));
}

// Extensions register a descriptor, strict validator and executor together at the same boundary.
public interface IDiagnosticTool
{
    ToolDescriptor Descriptor { get; }
    ToolParameters Validate(JsonElement input);
    Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken cancellationToken);
}

public sealed class DiagnosticToolRegistry
{
    private readonly Dictionary<string, IDiagnosticTool> _tools;
    public DiagnosticToolRegistry(IEnumerable<IDiagnosticTool> tools)
    {
        _tools = tools.ToDictionary(t => t.Descriptor.Id, StringComparer.Ordinal);
        if (_tools.Values.Any(t => t.Descriptor.ContractVersion != 1 ||
            t.Descriptor.MaxOutputBytes is < 16384 or > 2097152 ||
            (t.Descriptor.SideEffect == SideEffect.ContinuousMonitoring
                ? t.Descriptor.TimeoutSeconds != 0 || t is not LiveSensorsTool
                : t is HardwareVerificationTool ? t.Descriptor.TimeoutSeconds != 28830 : t.Descriptor.TimeoutSeconds is < 1 or > 310) ||
            t.Descriptor.MaxObservations is < 1 or > 4096))
            throw new ArgumentException("Invalid tool contract limits.");
    }
    public IReadOnlyList<ToolDescriptor> Descriptors => _tools.Values.Select(t => t.Descriptor).ToArray();
    public IDiagnosticTool Get(string id) => _tools.TryGetValue(id, out var tool) ? tool : throw new ArgumentException("Unknown tool.");
    public JsonElement Export() => DiagnosticJson.Element(Descriptors);
}

public static class DiagnosticInputs
{
    public static readonly string[] Categories = ["Cpu", "Gpu", "Memory", "Motherboard", "Storage", "Network", "Battery", "Other"];
    public static readonly string[] Types = ["Temperature", "Voltage", "Current", "Power", "Clock", "Load", "Fan", "Throughput", "Frequency", "Energy", "Data", "SmallData", "Indicator", "PcieGeneration", "PcieWidth", "Level"];
    public static ToolParameters Validate(JsonElement input, bool inventory, bool monitor, bool live = false)
    {
        if (input.ValueKind != JsonValueKind.Object || input.GetRawText().Length > 8192) throw new ArgumentException("Expected a bounded JSON object.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in input.EnumerateObject())
        {
            if (!names.Add(property.Name)) throw new ArgumentException("Duplicate parameter.");
            if (inventory || !(property.Name is "hardwareCategory" or "sensorType" or "hardwareIds" or "sensorIds" or "accessProfile" ||
                monitor && property.Name is "intervalMilliseconds" or "durationSeconds" or "maxSamples" or "outputBudgetBytes" ||
                live && property.Name == "intervalMilliseconds"))
                throw new ArgumentException("Unknown parameter: " + property.Name);
        }
        string? Choice(string name, string[] allowed)
        {
            if (!input.TryGetProperty(name, out var value)) return null;
            if (value.ValueKind != JsonValueKind.String || !allowed.Contains(value.GetString())) throw new ArgumentException("Invalid " + name);
            return value.GetString();
        }
        string[] Ids(string name)
        {
            if (!input.TryGetProperty(name, out var value)) return [];
            if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 32) throw new ArgumentException("Invalid selection.");
            return value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String &&
                Guid.TryParseExact(v.GetString(), "D", out var identity) ? identity.ToString("D") : throw new ArgumentException("Invalid session identity.")).Distinct().ToArray();
        }
        int Number(string name, int fallback, int minimum, int maximum)
        {
            if (!input.TryGetProperty(name, out var value)) return fallback;
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number) || number < minimum || number > maximum) throw new ArgumentException("Invalid " + name);
            return number;
        }
        var parameters = new ToolParameters(Choice("hardwareCategory", Categories), Choice("sensorType", Types),
            Ids("hardwareIds"), Ids("sensorIds"), Number("intervalMilliseconds", 1000, 500, 10000),
            Number("durationSeconds", 10, 1, 300), Number("maxSamples", 30, 1, 600),
            Number("outputBudgetBytes", 1048576, 16384, 2097152),
            Enum.Parse<HardwareAccessProfile>(Choice("accessProfile", Enum.GetNames<HardwareAccessProfile>()) ?? "Standard"));
        return live ? parameters with { Continuous = true, DurationSeconds = 0, MaxSamples = 300 } : parameters;
    }

    public static JsonElement Schema(bool inventory, bool monitor, bool live = false)
    {
        var properties = new Dictionary<string, object>();
        if (!inventory)
        {
            properties["accessProfile"] = new { type = "string", @enum = Enum.GetNames<HardwareAccessProfile>(), @default = "Standard" };
            properties["hardwareCategory"] = new { type = "string", @enum = Categories };
            properties["sensorType"] = new { type = "string", @enum = Types };
            foreach (var name in new[] { "hardwareIds", "sensorIds" })
                properties[name] = new { type = "array", maxItems = 32, items = new { type = "string", format = "uuid" } };
        }
        if (monitor)
        {
            properties["intervalMilliseconds"] = new { type = "integer", minimum = 500, maximum = 10000, @default = 1000 };
            properties["durationSeconds"] = new { type = "integer", minimum = 1, maximum = 300, @default = 10 };
            properties["maxSamples"] = new { type = "integer", minimum = 1, maximum = 600, @default = 30 };
            properties["outputBudgetBytes"] = new { type = "integer", minimum = 16384, maximum = 2097152, @default = 1048576 };
        }
        if (live) properties["intervalMilliseconds"] = new { type = "integer", minimum = 500, maximum = 10000, @default = 1000 };
        return DiagnosticJson.Element(new { type = "object", additionalProperties = false, properties });
    }
}
