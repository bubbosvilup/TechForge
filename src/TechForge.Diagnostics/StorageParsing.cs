using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace TechForge.Diagnostics;

public static class StorageBinaryParser
{
    public static IReadOnlyList<StorageField> NvmeHealth(ReadOnlySpan<byte> data)
    {
        if (data.Length != 512 || data.IndexOfAnyExcept((byte)0) < 0 || data.IndexOfAnyExcept((byte)255) < 0)
            throw new InvalidDataException("Invalid NVMe health log length or empty/sentinel response.");
        if (data[3] > 100 || data[4] > 100) throw new InvalidDataException("Invalid NVMe spare percentage.");
        var result = new List<StorageField>();
        Add("nvme.criticalWarning", "Critical Warning", data[0].ToString(CultureInfo.InvariantCulture), "bitfield");
        Temperature("nvme.temperature", "Temperatura composita", BinaryPrimitives.ReadUInt16LittleEndian(data[1..3]));
        Add("nvme.availableSpare", "Riserva disponibile", data[3].ToString(CultureInfo.InvariantCulture), "%");
        Add("nvme.spareThreshold", "Soglia riserva", data[4].ToString(CultureInfo.InvariantCulture), "%");
        Add("nvme.percentageUsed", "Usura stimata dal controller", data[5].ToString(CultureInfo.InvariantCulture), "% used (not remaining life)");
        string[] names = ["Data Units Read", "Data Units Written", "Host Read Commands", "Host Write Commands", "Controller Busy Time", "Power Cycles", "Power-On Hours", "Unsafe Shutdowns", "Media and Data Integrity Errors", "Error Information Log Entries"];
        string[] keys = ["dataUnitsRead", "dataUnitsWritten", "hostReadCommands", "hostWriteCommands", "busyTime", "powerCycles", "powerOnHours", "unsafeShutdowns", "mediaErrors", "errorLogEntries"];
        for (int i = 0; i < 10; i++)
        {
            var value = new BigInteger(data.Slice(32 + i * 16, 16), isUnsigned: true, isBigEndian: false);
            Add("nvme." + keys[i], names[i], value.ToString(CultureInfo.InvariantCulture), i < 2 ? "1000 × 512 bytes (rounded up)" : i == 4 ? "minutes" : i == 6 ? "hours" : "count");
            if (i < 2) Add("nvme." + keys[i] + ".representedBytes", names[i] + " · byte rappresentati", (value * 512000).ToString(CultureInfo.InvariantCulture), "bytes (rounded source)", ValueOrigin.Derived);
        }
        Add("nvme.warningTemperatureTime", "Tempo temperatura di avvertimento", BinaryPrimitives.ReadUInt32LittleEndian(data[192..]).ToString(CultureInfo.InvariantCulture), "minutes");
        Add("nvme.criticalTemperatureTime", "Tempo temperatura critica", BinaryPrimitives.ReadUInt32LittleEndian(data[196..]).ToString(CultureInfo.InvariantCulture), "minutes");
        for (int i = 0; i < 8; i++) Temperature("nvme.temperatureSensor" + (i + 1), "Sensore temperatura " + (i + 1), BinaryPrimitives.ReadUInt16LittleEndian(data[(200 + i * 2)..]));
        return result;
        void Add(string id, string label, string value, string unit, ValueOrigin origin = ValueOrigin.Reported) => result.Add(new(id, label, value, unit, origin, MeasurementAvailability.Available, "NVMe SMART/Health Log 02h"));
        void Temperature(string id, string label, ushort kelvin)
        {
            bool valid = kelvin is > 0 and < ushort.MaxValue;
            result.Add(new(id, label, valid ? (kelvin - 273.15).ToString("0.##", CultureInfo.InvariantCulture) : null, "°C",
                valid ? ValueOrigin.Reported : ValueOrigin.Unavailable, valid ? MeasurementAvailability.Available : MeasurementAvailability.Missing,
                "NVMe SMART/Health Log 02h", valid ? null : "Sensore non implementato o temperatura non riportata."));
        }
    }
    public static IReadOnlyList<AtaSmartAttribute> AtaSmart(ReadOnlySpan<byte> data, byte[]? thresholds)
    {
        ValidateAtaSector(data);
        var limits = new Dictionary<byte, byte>();
        if (thresholds is not null)
        {
            ValidateAtaSector(thresholds);
            for (int i = 0; i < 30; i++)
            {
                int offset = 2 + i * 12; byte id = thresholds[offset]; if (id == 0) continue;
                if (!limits.TryAdd(id, thresholds[offset + 1])) throw new InvalidDataException("Duplicate ATA threshold identifier.");
            }
        }
        var result = new List<AtaSmartAttribute>(); var ids = new HashSet<byte>();
        for (int i = 0; i < 30; i++)
        {
            var record = data.Slice(2 + i * 12, 12); byte id = record[0]; if (id == 0) continue;
            if (id == 255 || !ids.Add(id)) throw new InvalidDataException("Invalid or duplicate ATA attribute identifier.");
            byte? threshold = limits.TryGetValue(id, out byte limit) ? limit : null;
            var raw = record.Slice(5, 6); ulong decimalValue = 0; for (int b = 0; b < 6; b++) decimalValue |= (ulong)raw[b] << (8 * b);
            var name = id switch { 5 => "Reallocated Sector Count (common ID)", 9 => "Power-On Hours (common ID)", 12 => "Power Cycle Count (common ID)", 194 => "Temperature (common ID)", 197 => "Current Pending Sector (common ID)", 198 => "Offline Uncorrectable (common ID)", 199 => "UltraDMA CRC Errors (common ID)", _ => "Vendor-specific / unknown" };
            string status = threshold is > 0 && record[3] > 0 ? record[3] <= threshold ? "ReportedThresholdExceeded" : "AboveReportedThreshold" : "Unknown";
            result.Add(new(id, name, record[3], record[4], threshold, Convert.ToHexString(raw), decimalValue.ToString(CultureInfo.InvariantCulture),
                "Raw bytes retained in wire order. No validated vendor/model profile; decimal is an unsigned byte representation, not a count/unit diagnosis.",
                status, "ATA SMART READ DATA / READ THRESHOLDS", BinaryPrimitives.ReadUInt16LittleEndian(record[1..3])));
        }
        if (result.Count == 0) throw new InvalidDataException("ATA SMART table has no attributes.");
        return result;
    }
    private static void ValidateAtaSector(ReadOnlySpan<byte> data)
    {
        if (data.Length != 512 || BinaryPrimitives.ReadUInt16LittleEndian(data) is 0 or ushort.MaxValue) throw new InvalidDataException("Invalid ATA SMART sector.");
        int sum = 0; foreach (var b in data) sum += b;
        if ((sum & 255) != 0) throw new InvalidDataException("ATA SMART sector checksum failed.");
    }
    public static AtaDeviceIdentity AtaIdentify(ReadOnlySpan<byte> data)
    {
        if (data.Length != 512 || data.IndexOfAnyExcept((byte)0) < 0 || data.IndexOfAnyExcept((byte)255) < 0 || (data[1] & 0x80) != 0) throw new InvalidDataException("Invalid ATA identify response.");
        // The serial-number words are deliberately not decoded, exported or retained.
        string model = AtaString(data.Slice(54, 40)), firmware = AtaString(data.Slice(46, 8));
        ushort support = BinaryPrimitives.ReadUInt16LittleEndian(data[164..]);
        ushort enabled = BinaryPrimitives.ReadUInt16LittleEndian(data[170..]);
        bool valid = (BinaryPrimitives.ReadUInt16LittleEndian(data[166..]) & 0xc000) == 0x4000 && (BinaryPrimitives.ReadUInt16LittleEndian(data[174..]) & 0xc000) == 0x4000;
        if (data[510] == 0xa5) { int sum = 0; foreach (var b in data) sum += b; if ((sum & 255) != 0) throw new InvalidDataException("ATA identify checksum failed."); }
        ushort rotation = BinaryPrimitives.ReadUInt16LittleEndian(data[434..]);
        string media = rotation == 1 ? "Solid state (ATA IDENTIFY word 217)" : rotation is >= 0x401 and <= 0xfffe ? "Rotating media (ATA IDENTIFY word 217)" : "Unknown";
        return new(model, firmware, valid && (support & 1) != 0 && (enabled & 1) != 0, media);
    }
    private static string AtaString(ReadOnlySpan<byte> bytes)
    {
        Span<byte> value = stackalloc byte[bytes.Length]; for (int i = 0; i < bytes.Length; i += 2) { value[i] = bytes[i + 1]; value[i + 1] = bytes[i]; }
        return ToolExecutionContext.Text(Encoding.ASCII.GetString(value).Trim());
    }
}
