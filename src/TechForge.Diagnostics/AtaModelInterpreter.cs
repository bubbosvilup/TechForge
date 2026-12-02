using System.Buffers.Binary;
using System.Globalization;
namespace TechForge.Diagnostics;

public sealed record AtaInterpretationRule(StorageProtocol Protocol, string Vendor, string Model, string Firmware,
    byte AttributeId, string Layout, string Unit, string EvidenceSource, string HealthPolicy);

// Independently implemented narrow profile; no smartmontools database or code is incorporated.
public static class AtaModelInterpreter
{
    public const string Source = "CrystalDiskInfo/cabe686f0b09a8d0a777a24b410c0041630010ad/AtaSmart.cpp:FillSmartData,CheckDiskStatus; Language/English.lang:[Smart]";
    public static IReadOnlyList<AtaInterpretationRule> Rules { get; } = new[]
    {
        new AtaInterpretationRule(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0xC2, "byte 0; 1..99; remaining bytes uninterpreted", "°C", Source, "Observation only"),
        new(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0x09, "uint32 little endian bytes 0..3; bytes 4..5 must be zero", "h", Source, "Observation only"),
        new(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0x0C, "uint32 little endian bytes 0..3; bytes 4..5 must be zero", "cicli", Source, "Historical count only"),
        new(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0x05, "uint16 little endian bytes 0..1; remaining bytes uninterpreted", "settori", Source, "Nonzero: attention, preserve data"),
        new(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0xC5, "uint16 little endian bytes 0..1; remaining bytes uninterpreted", "settori", Source, "Nonzero: attention, preserve data"),
        new(StorageProtocol.Ata, "HGST", "HGST HTS721010A9E630", "JB0OA3J0", 0xC6, "uint16 little endian bytes 0..1; remaining bytes uninterpreted", "settori", Source, "Nonzero: attention, preserve data")
    };
    public static bool Supports(string model, string firmware) => Rules.Any(r => r.Model.Equals(model.Trim(), StringComparison.OrdinalIgnoreCase) && r.Firmware.Equals(firmware.Trim(), StringComparison.OrdinalIgnoreCase));
    public static IReadOnlyList<StorageField> Interpret(AtaDeviceIdentity identity, IReadOnlyList<AtaSmartAttribute> attributes)
    {
        if (!Supports(identity.Model, identity.Firmware) || !identity.MediaType.StartsWith("Rotating media", StringComparison.Ordinal)) return [];
        var fields = new List<StorageField>();
        foreach (var attribute in attributes)
        {
            var rule = Rules.FirstOrDefault(r => r.AttributeId == attribute.Id);
            if (rule is null || attribute.RawHex.Length != 12) continue;
            byte[] raw; try { raw = Convert.FromHexString(attribute.RawHex); } catch (FormatException) { continue; }
            ulong? value = attribute.Id switch
            {
                0xC2 => raw[0] is > 0 and < 100 ? raw[0] : null,
                0x09 or 0x0C => raw[4] == 0 && raw[5] == 0 ? BinaryPrimitives.ReadUInt32LittleEndian(raw) : null,
                _ => raw.Take(4).All(b => b == 255) ? null : BinaryPrimitives.ReadUInt16LittleEndian(raw)
            };
            string id = attribute.Id switch { 0xC2 => "temperature", 0x09 => "powerOnHours", 0x0C => "powerCycles", 0x05 => "reallocated", 0xC5 => "pending", _ => "uncorrectable" };
            string label = attribute.Id switch { 0xC2 => "Temperatura", 0x09 => "Ore di accensione", 0x0C => "Cicli di accensione", 0x05 => "Settori riallocati", 0xC5 => "Settori in attesa", _ => "Settori non correggibili" };
            fields.Add(new("ata." + id, label, value?.ToString(CultureInfo.InvariantCulture), value is null ? null : rule.Unit, value is null ? ValueOrigin.Unavailable : ValueOrigin.Derived,
                value is null ? MeasurementAvailability.Invalid : MeasurementAvailability.Available, rule.EvidenceSource + $"; ATA attribute {attribute.Id:X2}; {identity.Model}/{identity.Firmware}; {rule.Layout}",
                value is null ? "Byte non compatibili con il profilo validato. Raw originale conservato." : "Interpretazione del profilo limitato; raw e valori normalizzati originali conservati."));
        }
        return fields;
    }
}
