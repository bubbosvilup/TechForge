namespace TechForge.Diagnostics;

public enum ComponentKind
{
    Unknown, System, Motherboard, Cpu, MemoryModule, MemorySummary, Gpu, IntegratedGpu, DedicatedGpu,
    Disk, Hdd, SataSsd, NvmeSsd, Partition, Volume, Battery, PowerSupply, Cooling, WindowsInstallation, Firmware
}

public readonly record struct ComponentIdentity(Guid TargetId, Guid SessionId, Guid SnapshotId, string LocalId);

public sealed record DiagnosticComponent(ComponentIdentity Identity, ComponentKind Kind, string Label,
    IReadOnlyList<ComponentIdentity> Contains);

public static class ComponentInventory
{
    public static IReadOnlyList<DiagnosticComponent> Project(Guid targetId, Guid sessionId, DiagnosticResult snapshot)
    {
        ComponentIdentity Identity(string id) => new(targetId, sessionId, snapshot.ExecutionId, id);
        var storage = snapshot.Storage;
        if (storage is null)
        {
            var children = snapshot.Hardware.Where(node => node.ParentId is not null).ToLookup(node => node.ParentId);
            return snapshot.Hardware.Select(node => new DiagnosticComponent(Identity(node.Id), node.Kind, node.Label,
                children[node.Id].Select(child => Identity(child.Id)).ToArray())).ToArray();
        }

        var partitions = storage.Disks.SelectMany(disk => disk.Partitions).DistinctBy(partition => partition.Id).ToArray();
        return [
            .. storage.Disks.Select(disk => new DiagnosticComponent(Identity(disk.Id),
                disk.MediaType == "HDD (Windows reported)" ? ComponentKind.Hdd :
                disk.MediaType == "SSD (Windows reported)" && disk.Protocol == StorageProtocol.Nvme ? ComponentKind.NvmeSsd :
                disk.MediaType == "SSD (Windows reported)" && disk.Interface == "SATA" ? ComponentKind.SataSsd : ComponentKind.Disk,
                disk.Model, disk.Partitions.Select(partition => Identity(partition.Id)).ToArray())),
            .. partitions.Select(partition => new DiagnosticComponent(Identity(partition.Id), ComponentKind.Partition,
                $"Partizione {partition.Number}", partition.Volumes.Select(volume => Identity(volume.Id)).ToArray())),
            .. (storage.Volumes ?? []).Concat(partitions.SelectMany(partition => partition.Volumes))
                .DistinctBy(volume => volume.Id).Select(volume => new DiagnosticComponent(Identity(volume.Id),
                    ComponentKind.Volume, volume.DriveLetter ?? "Volume", []))
        ];
    }
}
