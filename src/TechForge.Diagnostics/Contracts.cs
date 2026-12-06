using System.Text.Json;
using System.Text.Json.Serialization;

namespace TechForge.Diagnostics;

public enum SideEffect { PassiveObservation, BoundedMonitoring, ActiveDiagnosticOperation, ResourceIntensiveOperation, SystemModifyingOperation, ContinuousMonitoring }
public enum CompletionState { Completed, Partial, Cancelled, TimedOut, Rejected, Failed }
public enum ValueOrigin { Measured, Reported, Derived, Unavailable }
public enum MeasurementAvailability { Available, Missing, Invalid, Unsupported, AccessDenied }
public enum PrivilegeCategory { StandardUser, Elevated }
public enum EvidenceQuality { ProviderReported, DirectMeasurement, Derived, Unavailable }
public enum HardwareAccessProfile { Standard, AdvancedSensors, Professional }
public enum BackendAvailability { NotProbed, Available, PartiallyAvailable, DisabledByProfile, Unavailable, Blocked }
public sealed record BackendCapability(string Id, string DisplayName, HardwareAccessProfile MinimumProfile,
    IReadOnlyList<string> Features, string PrivilegeRequirements, string DriverRequirements,
    BackendAvailability Availability, string Reason, string Source);

public sealed record ToolDescriptor(string Id, int ContractVersion, string DisplayName, string Description,
    JsonElement InputSchema, string OutputContract, string PlatformRequirements, string PrivilegeRequirements,
    string Availability, SideEffect SideEffect, string ApprovalRequirements, int TimeoutSeconds,
    string CancellationBehavior, int MaxObservations, int MaxOutputBytes,
    PrivilegeCategory RequiredPrivilege = PrivilegeCategory.StandardUser,
    IReadOnlyList<BackendCapability>? BackendCapabilities = null);

public sealed record Observation(string Id, string HardwareId, string Category, string Label,
    JsonElement? Value, string? Unit, ValueOrigin Origin, MeasurementAvailability Availability,
    EvidenceQuality Quality, string Source, DateTimeOffset Timestamp, string? Limitation = null);
public sealed record HardwareNode(string Id, string? ParentId, string Category, string Label,
    ComponentKind Kind = ComponentKind.Unknown);
public sealed record SensorReading(string Id, string HardwareId, string Category, string Type,
    string Label, string? Unit, double? Value, MeasurementAvailability Availability,
    DateTimeOffset Timestamp, string Source, ValueOrigin Origin = ValueOrigin.Measured,
    EvidenceQuality Quality = EvidenceQuality.DirectMeasurement, string? AvailabilityReason = null);
public sealed record SensorSnapshot(IReadOnlyList<HardwareNode> Hardware, IReadOnlyList<SensorReading> Sensors,
    IReadOnlyList<string> Limitations, IReadOnlyList<BackendCapability>? BackendCapabilities = null, bool IsTruncated = false);
public sealed record SensorPoint(DateTimeOffset Timestamp, double? Value, MeasurementAvailability Availability);
public sealed record SensorStatistics(string SensorId, string HardwareId, string Category, string Type,
    string Label, string? Unit, double? Current, double? Minimum, double? Maximum, double? Average,
    int ValidSamples, int MissingSamples, DateTimeOffset FirstTimestamp, DateTimeOffset LastTimestamp,
    IReadOnlyList<SensorPoint> Points);
public sealed record Finding(string Id, string Severity, IReadOnlyList<string> SensorReferences,
    double? MeasuredValue, double? Threshold, string Description, IReadOnlyList<string> Limitations,
    IReadOnlyList<string> MissingEvidence);
public sealed record DiagnosticResult(string ToolId, int ContractVersion, Guid ExecutionId,
    JsonElement ValidatedParameters, DateTimeOffset StartedAt, DateTimeOffset CompletedAt,
    CompletionState State, PrivilegeCategory EffectivePrivilege, IReadOnlyList<string> Sources,
    IReadOnlyList<HardwareNode> Hardware, IReadOnlyList<Observation> Observations,
    IReadOnlyList<SensorReading> Sensors, IReadOnlyList<SensorStatistics> Statistics,
    IReadOnlyList<Finding> Findings, IReadOnlyList<string> Limitations,
    IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings,
    JsonElement? RawOutput = null, HardwareAccessProfile AccessProfile = HardwareAccessProfile.Standard,
    IReadOnlyList<BackendCapability>? BackendCapabilities = null, StorageReport? Storage = null, BenchmarkOutput? Benchmark = null,
    TechForge.Core.VerificationSnapshot? Verification = null);

public static class DiagnosticJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }, MaxDepth = 32
    };
    public static JsonElement Element<T>(T value) => JsonSerializer.SerializeToElement(value, Options);
    public static byte[] Serialize(DiagnosticResult result, int maxBytes)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(result, Options);
        if (bytes.Length > maxBytes) throw new InvalidOperationException("Result exceeds the explicit output budget.");
        return bytes;
    }
}

public interface IHardwareInventory
{
    Task CollectAsync(Action<HardwareNode> hardware, Action<Observation> observation,
        Action<string> limitation, CancellationToken cancellationToken);
}
public interface IHardwareSensorBackend
{
    string Source { get; }
    Task<IHardwareSensorSession> OpenAsync(CancellationToken cancellationToken);
}
public interface IHardwareSensorSession : IAsyncDisposable
{
    Task<SensorSnapshot> ReadAsync(CancellationToken cancellationToken);
}
public interface IProfiledHardwareSensorBackend : IHardwareSensorBackend
{
    IReadOnlyList<BackendCapability> Describe(HardwareAccessProfile profile);
    Task<IHardwareSensorSession> OpenAsync(ToolParameters parameters, CancellationToken cancellationToken);
}
public interface IExecutionEnvironment
{
    bool IsSupported { get; }
    PrivilegeCategory EffectivePrivilege { get; }
}
