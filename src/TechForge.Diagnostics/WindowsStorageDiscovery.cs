using System.Management;
using System.Security.Cryptography;
using System.Text;

namespace TechForge.Diagnostics;

// Metadata queries only; no volume file access, physical handles or mutating WMI methods.
public sealed class WindowsStorageDiscovery : IStorageDiscovery, IStorageReliabilityReader
{
    private const string Scope = @"root\Microsoft\Windows\Storage";
    public Task<StorageDiscoverySnapshot> EnumerateAsync(CancellationToken token) => Task.Run(() => Collect(token), token);
    public Task<DiscoveredStorageDisk?> RevalidateAsync(StorageAccessTarget target, CancellationToken token) => Task.Run(() =>
    {
        using var rows = Query("SELECT Number,UniqueId,Model,Manufacturer,FirmwareVersion,Size,BusType,LogicalSectorSize,PhysicalSectorSize,PartitionStyle,OperationalStatus,HealthStatus FROM MSFT_Disk WHERE Number=" + target.DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (ManagementObject row in rows)
        {
            using (row)
            {
                token.ThrowIfCancellationRequested();
                var disk = Disk(row, []);
                return disk.Target.Fingerprint == target.Fingerprint && disk.Target.Protocol == target.Protocol ? disk : null;
            }
        }
        return null;
    }, token);

    private static StorageDiscoverySnapshot Collect(CancellationToken token)
    {
        var limits = new List<string>();
        var volumes = new Dictionary<string, StorageVolume>(StringComparer.OrdinalIgnoreCase);
        var partitions = new List<(uint DiskNumber, string Key, uint Number, ulong? Size)>();
        var associations = new List<(string Partition, string Volume)>();
        var physical = new List<(string Id, ulong? Size, ulong? Bus, string Media)>();
        try
        {
            using var rows = Query("SELECT UniqueId,Size,BusType,MediaType FROM MSFT_PhysicalDisk");
            foreach (ManagementObject row in rows) using (row)
            {
                token.ThrowIfCancellationRequested(); if (physical.Count >= 64) break;
                physical.Add((row["UniqueId"]?.ToString() ?? "", Number(row["Size"]), Number(row["BusType"]), Number(row["MediaType"]) switch { 3 => "HDD (Windows reported)", 4 => "SSD (Windows reported)", 5 => "SCM (Windows reported)", _ => "Unknown" }));
            }
        }
        catch (ManagementException ex) { limits.Add("Tipo media non disponibile: " + ex.ErrorCode); }
        try
        {
            using var rows = Query("SELECT ObjectId,DriveLetter,FileSystem,Size,SizeRemaining FROM MSFT_Volume");
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    token.ThrowIfCancellationRequested(); if (volumes.Count >= 64) { limits.Add("Volumi limitati a 64."); break; }
                    ulong? total = Number(row["Size"]), free = Number(row["SizeRemaining"]);
                    if (free > total) { free = null; limits.Add("Capacità volume incoerente; spazio disponibile/usato non determinato."); }
                    string? letter = row["DriveLetter"]?.ToString();
                    if (letter?.Length == 1 && char.IsAsciiLetter(letter[0])) letter = char.ToUpperInvariant(letter[0]) + ":"; else letter = null;
                    volumes[Key(row.Path.Path)] = new(Guid.NewGuid().ToString(), letter, Text(row["FileSystem"]), total, free,
                        total is not null && free is not null ? total - free : null);
                }
            }
        }
        catch (ManagementException ex) { limits.Add("Enumerazione volumi non disponibile: " + ex.ErrorCode); }
        try
        {
            using var rows = Query("SELECT ObjectId,DiskNumber,PartitionNumber,Size FROM MSFT_Partition");
            foreach (ManagementObject row in rows)
                using (row) { token.ThrowIfCancellationRequested(); if (partitions.Count >= 128) break; if (Number(row["DiskNumber"]) is ulong disk && disk <= uint.MaxValue && Number(row["PartitionNumber"]) is ulong number && number <= uint.MaxValue) partitions.Add(((uint)disk, Key(row.Path.Path), (uint)number, Number(row["Size"]))); }
            using var links = Query("SELECT Partition,Volume FROM MSFT_PartitionToVolume");
            foreach (ManagementObject row in links)
                using (row) { token.ThrowIfCancellationRequested(); if (associations.Count >= 128) break; associations.Add((Key(row["Partition"]?.ToString()), Key(row["Volume"]?.ToString()))); }
        }
        catch (ManagementException ex) { limits.Add("Associazioni partizione/volume non disponibili: " + ex.ErrorCode + "; nessuna associazione dedotta dalla lettera."); }
        using var disks = Query("SELECT Number,UniqueId,Model,Manufacturer,FirmwareVersion,Size,BusType,LogicalSectorSize,PhysicalSectorSize,PartitionStyle,OperationalStatus,HealthStatus FROM MSFT_Disk");
        var result = new List<DiscoveredStorageDisk>();
        foreach (ManagementObject row in disks)
        {
            using (row)
            {
                token.ThrowIfCancellationRequested(); if (result.Count >= 32) break;
                uint number = checked((uint)(Number(row["Number"]) ?? throw new InvalidDataException("Missing Windows disk number.")));
                var linked = StorageTopologyMapper.Map(number, partitions, associations, volumes);
                var disk = Disk(row, linked);
                string localId = row["UniqueId"]?.ToString() ?? "";
                var media = physical.Where(p => localId.Length > 0 && p.Id.Equals(localId, StringComparison.OrdinalIgnoreCase) && p.Size == disk.Disk.CapacityBytes && p.Bus == Number(row["BusType"])).ToArray();
                if (disk.Target.Protocol != StorageProtocol.Unsupported && media.Length == 1) disk = disk with { Disk = disk.Disk with { MediaType = media[0].Media } };
                result.Add(disk);
            }
        }
        return new(result, volumes.Values.ToArray(), limits);
    }
    private static DiscoveredStorageDisk Disk(ManagementObject row, IReadOnlyList<StoragePartition> partitions)
    {
        uint number = checked((uint)(Number(row["Number"]) ?? throw new InvalidDataException("Missing disk number.")));
        ulong bus = Number(row["BusType"]) ?? 0;
        var protocol = bus switch { 17 => StorageProtocol.Nvme, 3 or 11 => StorageProtocol.Ata, 7 => StorageProtocol.Usb, _ => StorageProtocol.Unsupported };
        string busName = bus switch { 3 => "ATA", 11 => "SATA", 17 => "NVMe", 7 => "USB", 8 => "RAID", 14 => "Virtual", 15 => "File-backed virtual", 16 => "Storage Spaces", _ => "Windows BusType " + bus };
        // UniqueId stays only inside the private acquisition fingerprint, never in the evidence record.
        var (fingerprint, providerIdentity) = DiskIdentity(row);
        var disk = new StorageDisk("", Text(row["Model"]) ?? "Modello non disponibile", Text(row["Manufacturer"]), Text(row["FirmwareVersion"]), Number(row["Size"]),
            busName, protocol, "Unknown; no rotational/SSD assumption", UInt(row["LogicalSectorSize"]), UInt(row["PhysicalSectorSize"]),
            Number(row["PartitionStyle"]) switch { 0 => "RAW", 1 => "MBR", 2 => "GPT", _ => "Unknown" },
            Number(row["OperationalStatus"])?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Unknown",
            Number(row["HealthStatus"]) switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => "Unknown" }, partitions,
            ["Windows-reported disk object: may represent a virtual/RAID logical device, not a physical member. Associations are OS-level only.", "Media type requires unique Windows identity/size/bus correlation or ATA IDENTIFY. Partition byte offsets are not queried; no model-based inference."]);
        bool native = bus is 11 or 17 && fingerprint.Length == 64;
        disk = disk with { NativeQueryStatus = native ? "RequiresLocalApproval" : "Unsupported",
            NativeQueryReason = native ? "Percorso Windows nativo previsto; supporto reale da verificare solo con lettura autorizzata. Possibile risveglio del dispositivo." : "Bus non revisionato (USB/RAID/virtual/ATA parallelo) o identità locale mancante. Nessun passthrough o fallback." };
        return new(disk, new(number, fingerprint, protocol, native, providerIdentity));
    }
    public Task<IReadOnlyList<StorageField>> ReadAsync(StorageAccessTarget target, CancellationToken token) => Task.Run<IReadOnlyList<StorageField>>(() =>
    {
        string[] fields = ["Temperature", "PowerOnHours", "Wear", "ReadErrorsTotal", "ReadErrorsCorrected", "ReadErrorsUncorrected", "WriteErrorsTotal", "WriteErrorsCorrected", "WriteErrorsUncorrected"];
        var result = new List<StorageField>();
        string? diskKey = null;
        using (var disks = Query("SELECT Number FROM MSFT_Disk WHERE Number=" + target.DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            foreach (ManagementObject disk in disks) using (disk) { token.ThrowIfCancellationRequested(); diskKey = Key(disk.Path.Path); break; }
        var counterLinks = new List<(string Disk, string Counter)>();
        using (var links = Query("SELECT Disk,StorageReliabilityCounter FROM MSFT_DiskToStorageReliabilityCounter"))
            foreach (ManagementObject link in links) using (link)
            {
                token.ThrowIfCancellationRequested(); if (counterLinks.Count >= 128) throw new InvalidDataException("Reliability association limit exceeded; no counters attributed.");
                counterLinks.Add((Key(link["Disk"]?.ToString()), Key(link["StorageReliabilityCounter"]?.ToString())));
            }
        string? counterKey = StorageReliabilityAssociation.UniqueCounter(diskKey, counterLinks);
        using var rows = Query("SELECT ObjectId," + string.Join(',', fields) + " FROM MSFT_StorageReliabilityCounter");
        foreach (ManagementObject row in rows)
        {
            using (row)
            {
                token.ThrowIfCancellationRequested();
                if (counterKey is null || !counterKey.Equals(Key(row.Path.Path), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var name in fields)
                {
                    ulong? value = Number(row[name]);
                    result.Add(new("windows." + name, name, value?.ToString(System.Globalization.CultureInfo.InvariantCulture), name == "Temperature" ? "°C" : name == "PowerOnHours" ? "hours" : name == "Wear" ? "% used estimate" : "count",
                        value is null ? ValueOrigin.Unavailable : ValueOrigin.Reported, value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                        "Windows MSFT_StorageReliabilityCounter", value is null ? "Il provider non riporta questo contatore." : null));
                }
                return result;
            }
        }
        return fields.Select(name => new StorageField("windows." + name, name, null, null, ValueOrigin.Unavailable, MeasurementAvailability.Unsupported,
            "Windows MSFT_StorageReliabilityCounter", "Nessuna associazione univoca al disco selezionato esposta dal provider.")).ToArray();
    }, token);
    internal static Dictionary<string, string> ThermalAssociations(DiscoveredStorageDisk[] targets, CancellationToken token)
    {
        var disks = new List<(string Key, string? ProviderIdentity, string Fingerprint)>();
        using (var rows = Query("SELECT Number,UniqueId,Size,BusType FROM MSFT_Disk"))
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    token.ThrowIfCancellationRequested();
                    if (disks.Count == 32) return new(StringComparer.OrdinalIgnoreCase);
                    var identity = DiskIdentity(row);
                    disks.Add((Key(row.Path.Path), identity.ProviderIdentity, identity.Fingerprint));
                }
            }

        var links = new List<(string Disk, string Counter)>();
        using (var rows = Query("SELECT Disk,StorageReliabilityCounter FROM MSFT_DiskToStorageReliabilityCounter"))
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    token.ThrowIfCancellationRequested();
                    if (links.Count == 128) return new(StringComparer.OrdinalIgnoreCase);
                    links.Add((Key(row["Disk"]?.ToString()), Key(row["StorageReliabilityCounter"]?.ToString())));
                }
            }
        return MatchThermalAssociations(targets, disks, links);
    }

    internal static Dictionary<string, string> MatchThermalAssociations(DiscoveredStorageDisk[] targets,
        IReadOnlyList<(string Key, string? ProviderIdentity, string Fingerprint)> disks,
        IReadOnlyList<(string Disk, string Counter)> links)
    {
        var byIdentity = disks.ToLookup(d => d.ProviderIdentity);
        var matches = new List<(string Counter, string Id)>();
        foreach (var target in targets)
        {
            if (target.Target.ProviderIdentity is not { } identity || target.Target.Fingerprint.Length == 0) continue;
            var candidates = byIdentity[identity];
            if (candidates.Count() != 1) continue;
            var disk = candidates.Single();
            if (disk.Fingerprint != target.Target.Fingerprint) continue;
            if (StorageReliabilityAssociation.UniqueCounter(disk.Key, links) is { } counter)
                matches.Add((counter, target.Disk.Id));
        }
        return matches.GroupBy(m => m.Counter, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Id, StringComparer.OrdinalIgnoreCase);
    }

    private static (string Fingerprint, string? ProviderIdentity) DiskIdentity(ManagementBaseObject row)
    {
        var number = Number(row["Number"]);
        var bus = Number(row["BusType"]) ?? 0;
        string identity = row["UniqueId"]?.ToString() ?? "";
        bool meaningful = identity.Length >= 8 && !identity.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
            identity.Any(c => char.IsAsciiLetterOrDigit(c) && c != '0');
        if (number is null || !meaningful) return ("", null);
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(number + "|" + identity + "|" + row["Size"] + "|" + bus)));
        string? provider = bus is 11 or 17 ? Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(identity + "|" + row["Size"] + "|" + bus))) : null;
        return (fingerprint, provider);
    }

    internal static ManagementObjectCollection Query(string query)
    {
        using var searcher = new ManagementObjectSearcher(new ManagementScope(Scope), new ObjectQuery(query),
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = false, BlockSize = 1 });
        return searcher.Get();
    }
    internal static string Key(string? path) => string.IsNullOrEmpty(path) ? "" : new ManagementPath(path).RelativePath;
    private static string? Text(object? value) => value is string text && !string.IsNullOrWhiteSpace(text) ? ToolExecutionContext.Text(text.Trim()) : null;
    private static ulong? Number(object? value) => value is not null && ulong.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out var number) ? number : null;
    private static uint? UInt(object? value) => Number(value) is ulong number && number is > 0 and <= uint.MaxValue ? (uint)number : null;
}

internal static class StorageTopologyMapper
{
    public static IReadOnlyList<StoragePartition> Map(uint diskNumber, IReadOnlyList<(uint DiskNumber, string Key, uint Number, ulong? Size)> partitions,
        IReadOnlyList<(string Partition, string Volume)> associations, IReadOnlyDictionary<string, StorageVolume> volumes) => partitions.Where(p => p.DiskNumber == diskNumber).Take(128).Select(p =>
    {
        var refs = associations.Where(a => a.Partition.Equals(p.Key, StringComparison.OrdinalIgnoreCase)).Select(a => a.Volume).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var mapped = refs.Where(volumes.ContainsKey).Select(k => volumes[k]).ToArray();
        bool spans = refs.Any(v => associations.Where(a => a.Volume.Equals(v, StringComparison.OrdinalIgnoreCase)).Select(a => a.Partition).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1);
        return new StoragePartition(Guid.NewGuid().ToString(), p.Number, null, p.Size, mapped,
            spans ? "MultiplePartitionVolume; physical backing unknown" : mapped.Length == 1 ? "WindowsReported" : mapped.Length > 1 ? "MultipleWindowsAssociations" : "Unavailable; no guessed mapping");
    }).ToArray();
}

internal static class StorageReliabilityAssociation
{
    public static string? UniqueCounter(string? diskKey, IReadOnlyList<(string Disk, string Counter)> links)
    {
        if (string.IsNullOrEmpty(diskKey)) return null;
        var counters = links.Where(l => l.Disk.Equals(diskKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(l.Counter)).Select(l => l.Counter).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (counters.Length != 1) return null;
        return links.Where(l => l.Counter.Equals(counters[0], StringComparison.OrdinalIgnoreCase)).All(l => l.Disk.Equals(diskKey, StringComparison.OrdinalIgnoreCase)) ? counters[0] : null;
    }
}
