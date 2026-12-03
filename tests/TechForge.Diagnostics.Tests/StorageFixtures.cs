using System.Buffers.Binary;
using TechForge.Diagnostics.Center;

namespace TechForge.Diagnostics.Tests;

internal static class StorageFixture
{
    public static StorageDisk Disk(string id = "", StorageProtocol protocol = StorageProtocol.Nvme) => new(id, "Synthetic disk", "Synthetic vendor", "TEST1", 1000000000,
        protocol.ToString(), protocol, "Unknown", 512, 4096, "GPT", "2", "Healthy", [], []);
    public static byte[] Nvme()
    {
        var data = new byte[512]; data[3] = 100; data[4] = 10;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(1), 300);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(200), 310);
        data[32] = 1; data[112] = 3; data[128] = 5; return data;
    }
    public static byte[] Ata(bool threshold = false)
    {
        var data = new byte[512]; data[0] = 1; data[2] = 5;
        if (threshold) data[3] = 36;
        else { data[3] = 1; data[5] = 100; data[6] = 95; data[7] = 2; }
        Checksum(data); return data;
    }
    public static void Checksum(byte[] bytes) { bytes[511] = 0; bytes[511] = unchecked((byte)-bytes.Sum(b => b)); }
    public static byte[] Identify(bool enabled = true)
    {
        var data = new byte[512]; data[0] = 0x40; data[164] = 1; data[170] = enabled ? (byte)1 : (byte)0;
        data[167] = 0x40; data[175] = 0x40;
        // Sensitive fixture text remains only in acquisition data and must never reach tool JSON.
        System.Text.Encoding.ASCII.GetBytes("SECRET-SERIAL-FIXTURE").CopyTo(data, 20);
        return data;
    }
    public static (DiagnosticEngine Engine, StorageWorkspace Workspace, FixtureDiscovery Discovery, FixtureReliability Reliability, FixtureProtocol Protocol) Create(StorageProtocol protocol = StorageProtocol.Nvme)
    {
        var discovery = new FixtureDiscovery(protocol); var reliability = new FixtureReliability(); var reader = new FixtureProtocol(protocol);
        var workspace = new StorageWorkspace(discovery, reliability, reader);
        var registry = new DiagnosticToolRegistry(StorageTool.Create(workspace));
        return (new(registry, new TestEnvironment()), workspace, discovery, reliability, reader);
    }
    public static async Task<string> Enumerate(DiagnosticEngine engine) => (await engine.ExecuteAsync("storage.enumerate", Fixture.Json())).Storage!.Disks[0].Id;
}
internal sealed class FixtureDiscovery(StorageProtocol protocol) : IStorageDiscovery
{
    public int Enumerations, Revalidations;
    public IReadOnlyList<DiscoveredStorageDisk>? Inventory { get; set; }
    public bool Removed;
    public int RemoveOnRevalidation { get; set; } = int.MaxValue;
    public StorageAccessTarget Target { get; } = new(0, new string('A', 64), protocol, true);
    public Task<StorageDiscoverySnapshot> EnumerateAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Enumerations++;
        return Task.FromResult(new StorageDiscoverySnapshot(Inventory ?? [new(StorageFixture.Disk(protocol: protocol), Target)], [], []));
    }
    public Task<DiscoveredStorageDisk?> RevalidateAsync(StorageAccessTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Revalidations++;
        return Task.FromResult(Removed || Revalidations >= RemoveOnRevalidation ? null : new DiscoveredStorageDisk(StorageFixture.Disk(protocol: protocol), Target));
    }
}
internal sealed class FixtureReliability : IStorageReliabilityReader
{
    public int Reads;
    public Task<IReadOnlyList<StorageField>> ReadAsync(StorageAccessTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Reads++;
        return Task.FromResult<IReadOnlyList<StorageField>>([new("windows.Temperature", "Temperature", "42", "°C", ValueOrigin.Reported, MeasurementAvailability.Available, "Synthetic Windows counter")]);
    }
}
internal sealed class FixtureProtocol(StorageProtocol protocol) : IStorageProtocolReader
{
    public int Reads;
    public bool Block;
    public byte[]? OverrideData { get; set; }
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task<StorageProtocolData> ReadAsync(StorageAccessTarget target, CancellationToken token)
    {
        Reads++; Entered.TrySetResult(); if (Block) await Task.Delay(Timeout.Infinite, token);
        token.ThrowIfCancellationRequested();
        return new(protocol, protocol == StorageProtocol.Ata ? StorageFixture.Identify() : null,
            OverrideData ?? (protocol == StorageProtocol.Nvme ? StorageFixture.Nvme() : StorageFixture.Ata()), protocol == StorageProtocol.Ata ? StorageFixture.Ata(true) : null,
            MeasurementAvailability.Available, "Synthetic protocol fixture only", []);
    }
}
internal sealed class FixtureStorageHandles : IStorageHandleFactory
{
    public int Opens, Disposals;
    public List<StorageReadQuery> Queries { get; } = [];
    public bool SmartEnabled = true;
    public IStorageReadHandle Open(StorageAccessTarget target) { Opens++; return new Handle(this); }
    private sealed class Handle(FixtureStorageHandles owner) : IStorageReadHandle
    {
        public byte[] Read(StorageReadQuery query)
        {
            owner.Queries.Add(query);
            return query switch { StorageReadQuery.AtaIdentify => StorageFixture.Identify(owner.SmartEnabled), StorageReadQuery.NvmeHealth => StorageFixture.Nvme(), StorageReadQuery.AtaSmartThresholds => StorageFixture.Ata(true), _ => StorageFixture.Ata() };
        }
        public void Dispose() => owner.Disposals++;
    }
}
