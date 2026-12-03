using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TechForge.Diagnostics.Center;

public static class HardwareDisplay
{
    public static string Capacity(double? bytes, bool binary = false)
    {
        if (bytes is null || !double.IsFinite(bytes.Value) || bytes < 0) return "—";
        string[] units = binary ? ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"] : ["B", "kB", "MB", "GB", "TB", "PB", "EB"];
        double value = bytes.Value, divisor = binary ? 1024 : 1000; int index = 0;
        while (value >= divisor && index < units.Length - 1) { value /= divisor; index++; }
        return value.ToString("0.##", CultureInfo.GetCultureInfo("it-IT")) + " " + units[index];
    }
    public static string MemoryType(int? code) => code switch
    {
        null => "Tipo non disponibile", 0 or 2 => "Tipo sconosciuto", 18 => "DDR", 19 => "DDR2", 20 => "DDR2 FB-DIMM",
        24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5",
        _ => $"Tipo non riconosciuto ({code})"
    };
    public static bool IsUsefulName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string key = Regex.Replace(value, @"[^a-zA-Z0-9]", "").ToUpperInvariant();
        return key is not ("SYSTEMPRODUCTNAME" or "SYSTEMMANUFACTURER" or "DEFAULTSTRING" or "TOBEFILLEDBYOEM" or "OEM" or "UNKNOWN" or "NOTSPECIFIED" or "NOTAPPLICABLE" or "NONE");
    }
    public static string Name(string? value) => IsUsefulName(value) ? string.Join(' ', value!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "Non disponibile";
    public static string ProcessorName(string? value)
    {
        if (!IsUsefulName(value)) return "Processore non identificato";
        string name = Regex.Replace(value!, @"^\s*\d+(?:st|nd|rd|th)\s+Gen\s+", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"\((?:R|TM)\)|[®™]", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"\s+@\s*[\d.,]+\s*[GM]Hz.*$", "", RegexOptions.IgnoreCase);
        return Name(name);
    }
    public static string DiskName(string? value) => Name(Regex.Replace(value ?? "", @"\s+(?:SCSI Disk Device|ATA Device|Disk Device)$", "", RegexOptions.IgnoreCase));
    public static string ComputerName(DiagnosticResult? inventory)
    {
        string? Value(string label) => inventory?.Observations.FirstOrDefault(o => o.Label == label && o.Availability == MeasurementAvailability.Available)?.Value?.ToString();
        if (IsUsefulName(Value("Computer model"))) return Name(Value("Computer model"));
        var board = inventory?.Observations.FirstOrDefault(o => o.Category == "Motherboard" && o.Label == "Model" && o.Availability == MeasurementAvailability.Available)?.Value?.ToString();
        return IsUsefulName(board) ? Name(board) : inventory is null ? "Il tuo computer, a colpo d’occhio" : "Computer rilevato";
    }
    public static string WindowsHealth(string value) => value switch { "Healthy" => "Nessuna criticità riportata da Windows", "Warning" => "Attenzione riportata da Windows", "Unhealthy" => "Criticità riportata da Windows", _ => "Non determinato" };
    public static string Category(string value) => value switch { "Cpu" => "Processore", "Gpu" => "Grafica", "Memory" => "Memoria", "Motherboard" => "Scheda madre", "Firmware" => "Firmware", "Storage" => "Disco", "Battery" => "Batteria", "PowerSupply" => "Alimentazione", "WindowsInstallation" => "Sistema operativo", _ => "Componente" };
    public static string Measurement(double? value, string? unit) => value is null || !double.IsFinite(value.Value) ? "—" : value.Value.ToString("0.##", CultureInfo.GetCultureInfo("it-IT")) + (string.IsNullOrEmpty(unit) ? "" : " " + unit);
    public static string CpuFrequency(IEnumerable<SensorReading> readings)
    {
        var values = readings.Where(s => s.Category == "Cpu" && s.Type == "Clock" && s.Unit == "MHz" && s.Availability == MeasurementAvailability.Available && s.Value is > 0).Select(s => s.Value!.Value).ToArray();
        return values.Length == 0 ? "Frequenza non disponibile" : $"Frequenza riportata: {Measurement(values.Average(), "MHz")} · {values.Min():0}–{values.Max():0} MHz";
    }
}

public sealed record KeyMeasurement(string Label, string Value);

public enum ComponentHealth { Unverified, ClearWithinScope, Attention, Critical }
public sealed partial class ComponentPresentation : ObservableObject
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Model { get; init; }
    public required IReadOnlyList<string> Essentials { get; init; }
    public required IReadOnlyList<Observation> Evidence { get; init; }
    public required DateTimeOffset ObservedAt { get; init; }
    public IReadOnlyList<ComponentPresentation> Modules { get; init; } = [];
    public IReadOnlyList<KeyMeasurement> Measurements { get; init; } = [];
    public string ModuleSummary { get; init; } = "";
    public string CapacityText { get; init; } = "";
    public string MediaLabel { get; init; } = "";
    public string VolumeLetters { get; init; } = "";
    public IReadOnlyList<VolumePresentation> Volumes { get; init; } = [];
    public IReadOnlyList<string> Findings { get; init; } = [];
    public bool IsStorage => Category == "Storage";
    public string? DiagramIllustration { get; init; }
    public string Illustration => DiagramIllustration ?? Category;
    public string OriginalIdentifier { get; init; } = "";
    public string SourceDescription { get; init; } = "Inventario Windows";
    [ObservableProperty] private ComponentPresentation? selectedModule;
    public bool HasModules => Modules.Count > 0;
    public bool HasMeasurements => Measurements.Count > 0;
    public ComponentHealth Health { get; init; }
    public string Scope { get; init; } = "Identificazione riportata dal sistema. Integrità e stabilità non verificate.";
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private bool isStale;
    public string Title => HardwareDisplay.Category(Category);
    public string Summary => string.Join(Environment.NewLine, Essentials);
    public string HealthText => Health switch { ComponentHealth.Critical => "✖ Criticità", ComponentHealth.Attention => "⚠ Attenzione", ComponentHealth.ClearWithinScope => "✓ Nessuna criticità nella verifica eseguita", _ => "○ Non verificato" };
    public string StateColor => Health switch { ComponentHealth.Critical => "#FF8383", ComponentHealth.Attention => "#F6BD69", ComponentHealth.ClearWithinScope => "#80D6AB", _ => "#B2BFCC" };
    public string AvailabilityNotice => Evidence.Count == 0 || Evidence.Any(o => o.Availability == MeasurementAvailability.Available) ? "" : Evidence.Any(o => o.Availability == MeasurementAvailability.AccessDenied) ? "◇ Accesso ai dati negato" : Evidence.All(o => o.Availability == MeasurementAvailability.Unsupported) ? "◇ Dati non supportati" : "◇ Dati non disponibili";
    public string ExecutionNotice => IsRunning ? "↻ Verifica in corso" : IsStale ? "◷ Osservazioni precedenti" : "";
    public string ExecutionText => IsRunning ? "↻ Verifica in corso" : IsStale ? "◷ Osservazioni precedenti · aggiornare" : "Ultima osservazione: " + ObservedAt.ToLocalTime().ToString("dd/MM HH:mm:ss");
    public string IconGeometry => Category switch
    {
        "Memory" => "M1,6 H39 V22 H1 Z M6,10 H12 V18 H6 Z M17,10 H23 V18 H17 Z M28,10 H34 V18 H28 Z M5,22 V27 M11,22 V27 M17,22 V27 M23,22 V27 M29,22 V27 M35,22 V27",
        "Storage" => "M4,1 H36 V29 H4 Z M20,5 A10,10 0 1 1 19.9,5 M20,15 L31,23 M8,25 H12",
        "Gpu" => "M1,5 H37 V25 H1 Z M11,9 A7,7 0 1 1 10.9,9 M28,9 V21 M32,9 V21 M5,25 V29 M10,25 V29 M15,25 V29",
        "Battery" => "M1,6 H35 V25 H1 Z M35,11 H39 V20 H35 M8,10 V21 M14,10 V21 M20,10 V21",
        "Motherboard" => "M1,1 H39 V29 H1 Z M6,6 H21 V20 H6 Z M27,5 V24 M33,5 V24 M5,25 H21",
        _ => "M8,3 H32 V27 H8 Z M13,8 H27 V22 H13 Z M2,8 H8 M2,15 H8 M2,22 H8 M32,8 H38 M32,15 H38 M32,22 H38 M14,0 V3 M26,0 V3 M14,27 V30 M26,27 V30"
    };
    partial void OnIsRunningChanged(bool value) { OnPropertyChanged(nameof(ExecutionText)); OnPropertyChanged(nameof(ExecutionNotice)); }
    partial void OnIsStaleChanged(bool value) { OnPropertyChanged(nameof(ExecutionText)); OnPropertyChanged(nameof(ExecutionNotice)); }
    public void RefreshFreshness(DateTimeOffset now) => IsStale = now - ObservedAt > TimeSpan.FromMinutes(5);
}

public static class ComponentProjector
{
    public static IReadOnlyList<ComponentPresentation> CreateOverview(DiagnosticResult? inventory, DiagnosticResult? sensors, IReadOnlyList<SensorReading>? retainedReadings = null)
    {
        var source = Create(inventory, sensors, retainedReadings);
        var result = source.Where(c => c.Category != "Memory").ToList();
        if (inventory?.Observations.FirstOrDefault(o => o.Label == "Computer type (Windows enumeration)" &&
            o.Availability == MeasurementAvailability.Available && o.Value?.ToString() == "1") is { } desktop)
            result.Add(new() { Id = $"power:{desktop.HardwareId}", Category = "PowerSupply", Model = "Alimentatore non identificato",
                Essentials = ["Modello e potenza non disponibili"], Evidence = [], ObservedAt = desktop.Timestamp,
                Scope = "Rappresentazione dell’alimentazione. Nessuna osservazione sull’alimentatore." });
        var memoryEvidence = inventory?.Observations.Where(o => o.Category == "Memory" && o.Label is not ("Computer model" or "Computer manufacturer" or "Computer type (Windows enumeration)")).ToArray() ?? [];
        var modules = source.Where(c => c.Category == "Memory" && c.Evidence.Any(o => o.Label == "Module capacity") && c.Evidence.Any(o => o.Availability == MeasurementAvailability.Available && o.Label is "Module capacity" or "Module manufacturer" or "Reported slot" or "Module part number")).ToArray();
        if (memoryEvidence.Length == 0) return result;
        double? Value(Observation? observation) => observation?.Availability == MeasurementAvailability.Available && observation.Value is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
        var capacities = modules.Select(m => Value(m.Evidence.FirstOrDefault(o => o.Label == "Module capacity"))).ToArray();
        double? total = capacities.Length > 0 && capacities.All(c => c is > 0) ? capacities.Sum(c => c!.Value) : null;
        var types = modules.Select(m => m.Evidence.FirstOrDefault(o => o.Label == "Memory type (SMBIOS enumeration)" && o.Availability == MeasurementAvailability.Available)?.Value?.ToString()).Distinct().ToArray();
        string type = types.Length == 1 && int.TryParse(types[0], out int code) ? HardwareDisplay.MemoryType(code) : modules.Length > 0 ? "Tipi non uniformi o non disponibili" : "";
        string breakdown = modules.Length == 0 ? "Moduli fisici non riportati" : capacities.All(c => c is > 0) && capacities.Distinct().Count() == 1
            ? $"{modules.Length} × {HardwareDisplay.Capacity(capacities[0], true)}" : $"{modules.Length} moduli riportati · capacità miste o incomplete";
        double? installed = Value(memoryEvidence.FirstOrDefault(o => o.Label == "Installed physical memory (OS reported)"));
        double? visible = Value(memoryEvidence.FirstOrDefault(o => o.Label == "OS visible physical memory"));
        double? free = Value(memoryEvidence.FirstOrDefault(o => o.Label == "Available physical memory"));
        var speeds = modules.Select(m => Value(m.Evidence.FirstOrDefault(o => o.Label == "Configured memory speed (firmware reported)"))).ToArray();
        string speed = speeds.Length > 0 && speeds.All(v => v is > 0) ? string.Join(" / ", speeds.Distinct().Select(v => HardwareDisplay.Measurement(v, "MHz"))) : "—";
        string model = total is not null ? HardwareDisplay.Capacity(total, true) + (string.IsNullOrEmpty(type) ? "" : " " + type) : installed is not null ? HardwareDisplay.Capacity(installed, true) + " riportati dal sistema" : "Memoria da identificare";
        var group = new ComponentPresentation
        {
            Id = modules.FirstOrDefault()?.Id ?? memoryEvidence[0].HardwareId, Category = "Memory", Model = model, Modules = modules, ModuleSummary = breakdown,
            Essentials = [breakdown, "Configurata riportata: " + speed], Evidence = memoryEvidence,
            ObservedAt = memoryEvidence.Max(o => o.Timestamp),
            Measurements = [new("Installata (moduli)", HardwareDisplay.Capacity(total, true)), new("Visibile al sistema", HardwareDisplay.Capacity(visible, true)), new("Disponibile al sistema", HardwareDisplay.Capacity(free, true)), new("Configurata riportata", speed)],
            Scope = "Moduli fisici e contatori del sistema conservano identità e fonti distinte. Integrità RAM non verificata."
        };
        result.Insert(Math.Min(1, result.Count), group);
        return result;
    }

    // No identity join between WMI and sensor providers: category aggregates are explicitly labelled.
    public static IReadOnlyList<ComponentPresentation> Create(DiagnosticResult? inventory, DiagnosticResult? sensors, IReadOnlyList<SensorReading>? retainedReadings = null)
    {
        if (inventory is null) return [];
        var result = new List<ComponentPresentation>();
        foreach (var node in inventory.Hardware)
        {
            var evidence = inventory.Observations.Where(o => o.HardwareId == node.Id || node.Category == "Motherboard" && o.Category == "Firmware").ToArray();
            // Avoid duplicate provider disks; storage inventory remains available in the evidence export.
            if (node.Category == "Storage" && evidence.Any(o => o.Source.Contains("MSFT_PhysicalDisk"))) continue;
            if (node.Category is "Firmware") continue;
            string? Text(string label) => evidence.FirstOrDefault(o => o.Label == label && o.Availability == MeasurementAvailability.Available)?.Value?.ToString();
            double? Number(string label) => double.TryParse(Text(label), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
            var lines = new List<string>();
            string model = HardwareDisplay.Name(Text("Model") ?? Text("GPU model") ?? Text("Drive model"));
            if (node.Kind == ComponentKind.WindowsInstallation && Text("Windows edition") is { } edition)
                result.Add(new() { Id = $"os:{node.Id}", Category = "WindowsInstallation", Model = edition,
                    Essentials = [Text("Windows build") is { } build ? $"Build {build}" : "Build non disponibile"],
                    Evidence = evidence, ObservedAt = inventory.CompletedAt });
            switch (node.Category)
            {
                case "Cpu":
                    model = HardwareDisplay.ProcessorName(Text("Model"));
                    lines.Add($"{Text("Physical cores") ?? "—"} core / {Text("Logical processors") ?? "—"} thread");
                    lines.Add("Utilizzo riportato: " + HardwareDisplay.Measurement(Number("Reported processor load"), "%"));
                    lines.Add("Sistema · " + HardwareDisplay.CpuFrequency(retainedReadings ?? sensors?.Sensors ?? [])); break;
                case "Memory":
                    if (evidence.Any(o => o.Label == "Module capacity"))
                    {
                        model = HardwareDisplay.Capacity(Number("Module capacity"), true) + " · " + HardwareDisplay.MemoryType((int?)Number("Memory type (SMBIOS enumeration)"));
                        lines.Add(HardwareDisplay.Name(Text("Module manufacturer")));
                        lines.Add("Configurata riportata: " + HardwareDisplay.Measurement(Number("Configured memory speed (firmware reported)"), "MHz"));
                        lines.Add("Posizione riportata: " + (Text("Reported slot") ?? "—"));
                    }
                    else if (evidence.Any(o => o.Label == "Installed physical memory (OS reported)"))
                    { model = HardwareDisplay.Capacity(Number("Installed physical memory (OS reported)"), true); lines.Add("Memoria fisica riportata dal sistema"); }
                    else continue;
                    break;
                case "Storage":
                    model = HardwareDisplay.DiskName(Text("Drive model"));
                    lines.Add("Interfaccia non determinata dall’inventario"); break;
                case "Gpu":
                    lines.Add("Temperatura e memoria: consultare le letture disponibili"); break;
                case "Motherboard": lines.Add(HardwareDisplay.Name(Text("Manufacturer"))); lines.Add("Firmware: " + (Text("Firmware version") ?? "—")); break;
                case "Battery":
                    if (!evidence.Any(o => o.Availability == MeasurementAvailability.Available)) continue;
                    model = HardwareDisplay.Name(Text("Battery model")); lines.Add("Batteria riportata dal sistema"); break;
                default: continue;
            }
            result.Add(new() { Id = node.Id, Category = node.Category, Model = model, Essentials = lines, Evidence = evidence,
                ObservedAt = evidence.Select(o => o.Timestamp).DefaultIfEmpty(inventory.CompletedAt).Max(),
                OriginalIdentifier = Text("Model") ?? Text("GPU model") ?? Text("Drive model") ?? "",
                CapacityText = node.Category switch { "Storage" => HardwareDisplay.Capacity(Number("Reported drive capacity")),
                    "Memory" => HardwareDisplay.Capacity(Number("Module capacity"), true), _ => "" },
                Measurements = node.Category switch
                {
                    "Cpu" => [new("Core / thread", $"{Text("Physical cores") ?? "—"} / {Text("Logical processors") ?? "—"}"), new("Utilizzo riportato", HardwareDisplay.Measurement(Number("Reported processor load"), "%")), new("Clock riportato", HardwareDisplay.Measurement(Number("Reported current clock"), "MHz"))],
                    "Gpu" => [new("Driver", Text("Driver version") ?? "—"), new("Modalità video", Text("Current video mode") ?? "—")],
                    "Motherboard" => [new("Produttore", HardwareDisplay.Name(Text("Manufacturer"))), new("Firmware", Text("Firmware version") ?? "—")],
                    _ => []
                }
            });
        }
        return result;
    }
}

public sealed record VolumePresentation(StorageVolume Evidence)
{
    public string Label => $"{Evidence.DriveLetter ?? "Senza lettera"} · {Evidence.FileSystem ?? "Filesystem non disponibile"} · {HardwareDisplay.Capacity(Evidence.TotalBytes)}";
    public string Usage => $"Usato {HardwareDisplay.Capacity(Evidence.UsedBytes)} · disponibile {HardwareDisplay.Capacity(Evidence.AvailableBytes)}";
    public double UsedPercent => Evidence.TotalBytes is > 0 && Evidence.UsedBytes is { } used && used <= Evidence.TotalBytes ? 100d * used / Evidence.TotalBytes.Value : 0;
    public bool UsageKnown => Evidence.TotalBytes is > 0 && Evidence.UsedBytes is { } used && used <= Evidence.TotalBytes;
}
public sealed partial class DiskPresentation(StorageDisk Evidence) : ObservableObject
{
    public StorageDisk Evidence { get; private set; } = Evidence;
    public void UpdateEvidence(StorageDisk evidence)
    {
        if (evidence.Id != Evidence.Id) throw new ArgumentException("Disk evidence identity mismatch.", nameof(evidence));
        Evidence = evidence; OnPropertyChanged(nameof(Media)); OnPropertyChanged(nameof(Model)); OnPropertyChanged(nameof(Description)); OnPropertyChanged(nameof(Capacity));
    }
    [ObservableProperty] private string state = "○ Non verificato";
    [ObservableProperty] private string temperature = "Temperatura: —";
    public string Model => HardwareDisplay.DiskName(Evidence.Model);
    public string Capacity => HardwareDisplay.Capacity(Evidence.CapacityBytes);
    public string StateColor => State.StartsWith("✓") ? "#80D6AB" : State.StartsWith("✖") ? "#FF8383" : State.StartsWith("⚠") ? "#F6BD69" : "#B2BFCC";
    partial void OnStateChanged(string value) => OnPropertyChanged(nameof(StateColor));
    public string Description => $"{HardwareDisplay.Capacity(Evidence.CapacityBytes)} · {Evidence.Interface}";
    public string Media => (Evidence.MediaType.StartsWith("HDD") || Evidence.MediaType.StartsWith("Rotating media")) ? "Disco meccanico" : (Evidence.MediaType.StartsWith("SSD") || Evidence.MediaType.StartsWith("Solid state")) ? "Unità a stato solido" : "Tipo supporto non determinato";
}
