namespace TechForge.Diagnostics;

public enum StorageProtocol { Unknown, Ata, Nvme, Usb, Unsupported }
public enum StorageHealth { Unknown, Good, Attention, Critical }
public sealed record StorageVolume(string Id, string? DriveLetter, string? FileSystem, ulong? TotalBytes, ulong? AvailableBytes, ulong? UsedBytes);
public sealed record StoragePartition(string Id, uint Number, ulong? OffsetBytes, ulong? SizeBytes,
    IReadOnlyList<StorageVolume> Volumes, string AssociationStatus);
public sealed record StorageDisk(string Id, string Model, string? Manufacturer, string? Firmware, ulong? CapacityBytes,
    string Interface, StorageProtocol Protocol, string MediaType, uint? LogicalSectorBytes, uint? PhysicalSectorBytes,
    string PartitionStyle, string OperationalStatus, string WindowsHealth, IReadOnlyList<StoragePartition> Partitions,
    IReadOnlyList<string> Limitations, string NativeQueryStatus = "NotProbed", string NativeQueryReason = "Richiede autorizzazione locale; nessuna verifica di protocollo eseguita.",
    Guid? ContinuityId = null, string IdentityStatus = "SnapshotOnly");
public sealed record StorageField(string Id, string Label, string? Value, string? Unit, ValueOrigin Origin,
    MeasurementAvailability Availability, string Source, string? Reason = null);
public sealed record AtaSmartAttribute(byte Id, string Name, byte Current, byte Worst, byte? Threshold,
    string RawHex, string RawUnsignedDecimal, string Interpretation, string Status, string Source, ushort Flags);
public sealed record AtaDeviceIdentity(string Model, string Firmware, bool SmartEnabled, string MediaType);
public sealed record StorageFinding(string Id, StorageHealth Severity, IReadOnlyList<string> EvidenceReferences,
    string? ObservedValue, string Source, string Explanation, bool PrioritizeDataPreservation, ValueOrigin Origin = ValueOrigin.Derived);
public sealed record StorageInspection(StorageDisk Disk, StorageProtocol Protocol, string Backend,
    DateTimeOffset ObservedAt, Guid SourceExecutionId, IReadOnlyList<StorageField> Fields,
    IReadOnlyList<AtaSmartAttribute> AtaAttributes, string? NvmeHealthRawHex,
    MeasurementAvailability ProtocolAvailability, string ProtocolReason,
    StorageHealth OverallHealth, IReadOnlyList<StorageFinding> Findings, IReadOnlyList<string> Limitations);
public sealed record StorageReport(IReadOnlyList<StorageDisk> Disks, StorageInspection? Inspection,
    IReadOnlyList<string> Limitations, IReadOnlyList<StorageVolume>? Volumes = null);

// Acquisition-only identities are never included in the exported evidence records above.
public sealed record StorageAccessTarget(uint DiskNumber, string Fingerprint, StorageProtocol Protocol, bool SupportsNativeProtocol = false,
    string? ProviderIdentity = null);
public sealed record DiscoveredStorageDisk(StorageDisk Disk, StorageAccessTarget Target);
public sealed record StorageDiscoverySnapshot(IReadOnlyList<DiscoveredStorageDisk> Disks, IReadOnlyList<StorageVolume> Volumes, IReadOnlyList<string> Limitations);
public interface IStorageDiscovery
{
    Task<StorageDiscoverySnapshot> EnumerateAsync(CancellationToken cancellationToken);
    Task<DiscoveredStorageDisk?> RevalidateAsync(StorageAccessTarget target, CancellationToken cancellationToken);
}
public interface IStorageReliabilityReader
{
    Task<IReadOnlyList<StorageField>> ReadAsync(StorageAccessTarget target, CancellationToken cancellationToken);
}
public sealed record StorageProtocolData(StorageProtocol Protocol, byte[]? Identify, byte[]? SmartData,
    byte[]? Thresholds, MeasurementAvailability Availability, string Reason, IReadOnlyList<string> Limitations);
public interface IStorageProtocolReader
{
    Task<StorageProtocolData> ReadAsync(StorageAccessTarget target, CancellationToken cancellationToken);
}
