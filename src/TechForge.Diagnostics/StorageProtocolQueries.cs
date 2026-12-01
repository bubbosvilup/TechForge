using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TechForge.Diagnostics;

internal enum StorageReadQuery { NvmeHealth, AtaIdentify, AtaSmartData, AtaSmartThresholds }
internal static class StorageReadPolicy
{
    public const uint StorageQueryProperty = 0x002d1400, AtaPassThrough = 0x0004d02c;
    public static (uint Ioctl, int InputLength, byte[] Buffer) Build(StorageReadQuery query)
    {
        if (query == StorageReadQuery.NvmeHealth)
        {
            var bytes = new byte[560];
            U32(bytes, 0, 49); // StorageAdapterProtocolSpecificProperty: global controller health log, 512 bytes.
            U32(bytes, 8, 3); U32(bytes, 12, 2); U32(bytes, 16, 2); U32(bytes, 20, 0xffffffff);
            U32(bytes, 24, 40); U32(bytes, 28, 512);
            return (StorageQueryProperty, bytes.Length, bytes);
        }
        if (query is not (StorageReadQuery.AtaIdentify or StorageReadQuery.AtaSmartData or StorageReadQuery.AtaSmartThresholds)) throw new ArgumentOutOfRangeException(nameof(query));
        var buffer = new byte[560]; BinaryPrimitives.WriteUInt16LittleEndian(buffer, 48); BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(2), 3);
        U32(buffer, 8, 512); U32(buffer, 12, 3); BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(24), 48);
        buffer[41] = 1; buffer[45] = 0xa0;
        if (query == StorageReadQuery.AtaIdentify) buffer[46] = 0xec;
        else { buffer[40] = query == StorageReadQuery.AtaSmartData ? (byte)0xd0 : (byte)0xd1; buffer[42] = 1; buffer[43] = 0x4f; buffer[44] = 0xc2; buffer[46] = 0xb0; }
        return (AtaPassThrough, 48, buffer); // Microsoft requires synchronous ATA data-in input to contain just the header.
    }
    public static byte[] Payload(StorageReadQuery query, ReadOnlySpan<byte> response, int returned)
    {
        if (returned < 48 || returned > response.Length || response.Length > 560) throw new InvalidDataException("Invalid protocol response length.");
        if (query == StorageReadQuery.NvmeHealth)
        {
            if (U32(response, 0) != 48 || U32(response, 4) != 48 || U32(response, 8) != 3 || U32(response, 12) != 2 || U32(response, 16) != 2)
                throw new InvalidDataException("Invalid NVMe descriptor/protocol/log identifiers.");
            uint offset = U32(response, 24), length = U32(response, 28);
            if (offset < 40 || offset > 512 || length != 512 || (ulong)8 + offset + length > (ulong)returned) throw new InvalidDataException("Invalid NVMe payload range.");
            return response.Slice(checked(8 + (int)offset), 512).ToArray();
        }
        if (BinaryPrimitives.ReadUInt16LittleEndian(response) != 48 || U32(response, 8) != 512 || (response[46] & 0xa9) != 0 || response[46] == 0)
            throw new InvalidDataException("ATA task-file status/length failure.");
        ulong dataOffset = BinaryPrimitives.ReadUInt64LittleEndian(response[24..]);
        if (dataOffset < 48 || dataOffset > 560 || dataOffset + 512 > (ulong)returned) throw new InvalidDataException("ATA payload out of bounds.");
        return response.Slice((int)dataOffset, 512).ToArray();
    }
    private static void U32(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
}

internal interface IStorageReadHandle : IDisposable { byte[] Read(StorageReadQuery query); }
internal interface IStorageHandleFactory { IStorageReadHandle Open(StorageAccessTarget target); }

public sealed class WindowsStorageProtocolReader : IStorageProtocolReader
{
    private readonly IStorageDiscovery _discovery;
    private readonly IStorageHandleFactory _factory;
    public WindowsStorageProtocolReader(IStorageDiscovery discovery) : this(discovery, new WindowsStorageHandleFactory()) { }
    internal WindowsStorageProtocolReader(IStorageDiscovery discovery, IStorageHandleFactory factory) { _discovery = discovery; _factory = factory; }
    public async Task<StorageProtocolData> ReadAsync(StorageAccessTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!target.SupportsNativeProtocol || target.Protocol is not (StorageProtocol.Ata or StorageProtocol.Nvme) || target.Fingerprint.Length != 64)
            return new(target.Protocol, null, null, null, MeasurementAvailability.Unsupported, "USB/RAID/Storage Spaces/virtual o identità non verificabile: accesso diretto bloccato; nessun tentativo passthrough.", []);
        if (await _discovery.RevalidateAsync(target, token).ConfigureAwait(false) is null) throw new SensorBackendUnavailableException("Disco rimosso o cambiato prima dell'apertura.");
        return await Task.Run(async () =>
        {
            using var handle = _factory.Open(target);
            // Revalidate after opening too; the handle is never exposed outside this fixed read-only adapter.
            if (await _discovery.RevalidateAsync(target, token).ConfigureAwait(false) is null) throw new SensorBackendUnavailableException("Identità disco cambiata durante l'apertura; nessuna query inviata.");
            token.ThrowIfCancellationRequested();
            if (target.Protocol == StorageProtocol.Nvme)
                return new StorageProtocolData(target.Protocol, null, handle.Read(StorageReadQuery.NvmeHealth), null, MeasurementAvailability.Available,
                    "Log NVMe globale 02h tramite Windows STORAGE_QUERY_PROPERTY; nessuna query alternativa.", ["La lettura può risvegliare il dispositivo. Nessun Identify NVMe completo (contiene identificativi sensibili) viene esportato."]);
            var identify = handle.Read(StorageReadQuery.AtaIdentify); token.ThrowIfCancellationRequested();
            if (!StorageBinaryParser.AtaIdentify(identify).SmartEnabled)
                return new StorageProtocolData(target.Protocol, null, null, null, MeasurementAvailability.Unsupported, "SMART non supportato/abilitato secondo IDENTIFY; nessun comando di attivazione inviato.", []);
            var smart = handle.Read(StorageReadQuery.AtaSmartData); token.ThrowIfCancellationRequested();
            byte[]? thresholds = null; var limits = new List<string>();
            try { thresholds = handle.Read(StorageReadQuery.AtaSmartThresholds); }
            catch (Exception ex) when (ex is Win32Exception or InvalidDataException) { limits.Add("Soglie ATA non disponibili: " + ex.GetType().Name + "; nessun retry/fallback."); }
            return new StorageProtocolData(target.Protocol, identify, smart, thresholds, MeasurementAvailability.Available,
                "ATA IDENTIFY + SMART READ DATA / READ THRESHOLDS; nessuna scrittura o self-test.", limits);
        }, token).ConfigureAwait(false);
    }
}

internal sealed class WindowsStorageHandleFactory : IStorageHandleFactory
{
    public IStorageReadHandle Open(StorageAccessTarget target)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || target.DiskNumber > 4095 || target.Protocol is not (StorageProtocol.Ata or StorageProtocol.Nvme)) throw new PlatformNotSupportedException();
        // Generated from validated OS enumeration, never from tool input. NVMe property IOCTL is FILE_ANY_ACCESS.
        string path = @"\\.\PhysicalDrive" + target.DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        uint rights = target.Protocol == StorageProtocol.Ata ? 0xc0000000u : 0u;
        var handle = CreateFileW(path, rights, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        { int error = Marshal.GetLastWin32Error(); handle.Dispose(); if (error == 5) throw new UnauthorizedAccessException(); throw new Win32Exception(error); }
        return new Handle(handle, target.Protocol);
    }
    private sealed class Handle(SafeFileHandle handle, StorageProtocol protocol) : IStorageReadHandle
    {
        public byte[] Read(StorageReadQuery query)
        {
            if (protocol == StorageProtocol.Nvme && query != StorageReadQuery.NvmeHealth || protocol == StorageProtocol.Ata && query == StorageReadQuery.NvmeHealth) throw new InvalidOperationException("Query does not match the authorized protocol.");
            var request = StorageReadPolicy.Build(query); var response = new byte[request.Buffer.Length];
            if (!DeviceIoControl(handle, request.Ioctl, request.Buffer, request.InputLength, response, response.Length, out int returned, IntPtr.Zero))
            { int error = Marshal.GetLastWin32Error(); if (error == 5) throw new UnauthorizedAccessException(); throw new Win32Exception(error); }
            return StorageReadPolicy.Payload(query, response, returned);
        }
        public void Dispose() => handle.Dispose();
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle handle, uint code,
        byte[] input, int inputLength, [Out] byte[] output, int outputLength, out int returned, IntPtr overlapped);
}
