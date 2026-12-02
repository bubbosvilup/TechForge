namespace TechForge.Diagnostics.Center;

public sealed record TelemetryGroup(string Label, IReadOnlyList<SensorMetric> Metrics, bool IsSystem);

public sealed record SensorMetric(string Label, string Value, string Explanation)
{
    public string Category { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceLabel { get; init; } = "";
    public string Detail { get; init; } = "";
    public string SemanticKey { get; init; } = "";
    public bool IsOverview { get; init; }
    public IReadOnlyList<SensorReading> Evidence { get; init; } = [];
    public string Freshness => Evidence.Count == 0 ? "Nessuna lettura disponibile" : (DateTimeOffset.UtcNow - Evidence.Min(s => s.Timestamp) > TimeSpan.FromMinutes(5) ? "◷ Letture precedenti · " : "") + Evidence.Min(s => s.Timestamp).ToLocalTime().ToString("HH:mm:ss");
    public static IReadOnlyList<SensorMetric> Create(DiagnosticResult? result) => Create(result?.Sensors ?? [], result?.Hardware ?? []);
    public static IReadOnlyList<SensorMetric> Create(IReadOnlyList<SensorReading> readings, IReadOnlyList<HardwareNode> hardware)
    {
        var metrics = new List<SensorMetric>();
        string Value(SensorReading? reading) => reading?.Availability == MeasurementAvailability.Available ? HardwareDisplay.Measurement(reading.Value, reading.Unit) : "—";
        foreach (var pair in new[] { ("Cpu", "Load", "Utilizzo CPU"), ("Cpu", "Temperature", "Temperatura CPU"), ("Memory", "Load", "Utilizzo RAM") })
        {
            var candidates = readings.Where(s => s.Category == pair.Item1 && s.Type == pair.Item2).ToArray();
            // Never average different utilization scopes or count missing data as zero.
            if (candidates.Length == 0) continue;
            if (candidates.Length == 1)
            {
                var sensor = candidates[0];
                metrics.Add(new(pair.Item3, Value(sensor), sensor.AvailabilityReason ?? "Ultima lettura del provider") { Category = pair.Item1, DeviceId = sensor.HardwareId, DeviceLabel = "Sistema", SemanticKey = pair.Item2, IsOverview = sensor.Availability == MeasurementAvailability.Available, Evidence = [sensor] });
            }
            else foreach (var sensor in candidates) metrics.Add(new(sensor.Label, Value(sensor), sensor.AvailabilityReason ?? "Ambito del sensore originale") { Category = pair.Item1, DeviceId = sensor.HardwareId, DeviceLabel = Root(sensor.HardwareId)?.Label ?? "Sistema", Evidence = [sensor] });
        }
        var clocks = readings.Where(s => s.Category == "Cpu" && s.Type == "Clock" && s.Unit == "MHz" && s.Availability == MeasurementAvailability.Available && s.Value is > 0).ToArray();
        if (clocks.Length > 0) metrics.Add(new("Frequenza riportata CPU", HardwareDisplay.Measurement(clocks.Average(s => s.Value!.Value), "MHz"), "Media delle frequenze riportate disponibili; non è il clock misurato indipendentemente")
        { Category = "Cpu", DeviceId = clocks[0].HardwareId, DeviceLabel = "Sistema", SemanticKey = "clock", Detail = $"{HardwareDisplay.Measurement(clocks.Min(s => s.Value), "MHz")} – {HardwareDisplay.Measurement(clocks.Max(s => s.Value), "MHz")} · {clocks.Length} letture", Evidence = clocks });
        var gpuGroups = readings.Where(s => s.Category == "Gpu").GroupBy(s => Root(s.HardwareId)?.Id ?? s.HardwareId).ToArray();
        for (int i = 0; i < gpuGroups.Length; i++)
        {
            var group = gpuGroups[i];
            string device = $"GPU {i + 1} · {HardwareDisplay.Name(Root(group.First().HardwareId)?.Label)}";
            SensorReading? Find(string key) => group.FirstOrDefault(s => s.Source.EndsWith("/" + key, StringComparison.Ordinal));
            var memory = new[] { Find("memory.total"), Find("memory.used"), Find("memory.free") }.OfType<SensorReading>().ToArray();
            if (memory.Length > 0)
            {
                metrics.Add(new("VRAM", $"{Value(Find("memory.used"))} / {Value(Find("memory.total"))}", "Valori framebuffer riportati dal driver")
                { Category = "Gpu", DeviceId = group.Key, DeviceLabel = device, SemanticKey = "memory", Detail = "Disponibile: " + Value(Find("memory.free")), Evidence = memory, IsOverview = memory.Any(s => s.Availability == MeasurementAvailability.Available) });
            }
            foreach (var sensor in group.Where(s => !memory.Contains(s)))
            {
                string key = sensor.Source[(sensor.Source.LastIndexOf('/') + 1)..];
                string label = key switch { "temperature" => "Temperatura core GPU", "hotspot" => "Hotspot GPU", "load" => "Utilizzo GPU", "memory.activity" => "Utilizzo controller memoria", _ => sensor.Label };
                metrics.Add(new(label, Value(sensor), sensor.AvailabilityReason ?? "Lettura del provider") { Category = "Gpu", DeviceId = group.Key, DeviceLabel = device, SemanticKey = key, Evidence = [sensor], IsOverview = key is "temperature" or "load" && sensor.Availability == MeasurementAvailability.Available });
            }
        }
        foreach (var reading in readings.Where(s => s.Category == "Storage" && s.Type == "Temperature"))
            metrics.Add(new("Temperatura disco", Value(reading), reading.AvailabilityReason ?? "Lettura del provider") { Category = "Storage", DeviceId = reading.HardwareId, DeviceLabel = Root(reading.HardwareId)?.Label ?? "Storage", Evidence = [reading] });
        return metrics;

        HardwareNode? Root(string id)
        {
            var node = hardware.FirstOrDefault(h => h.Id == id); var visited = new HashSet<string>();
            for (int depth = 0; node?.ParentId is not null && depth < 8 && visited.Add(node.Id); depth++)
            { var parent = hardware.FirstOrDefault(h => h.Id == node.ParentId); if (parent is null) break; node = parent; }
            return node;
        }
    }
}
public static class OperatorMessage
{
    public static string For(Exception exception) => exception switch
    {
        OperationCanceledException => "Verifica interrotta. I dati già raccolti restano disponibili.",
        UnauthorizedAccessException => "Accesso SMART non consentito. Questa verifica richiede privilegi amministrativi.",
        SensorBackendUnavailableException => "Dato non disponibile. Consultare i dettagli tecnici e aggiornare la selezione.",
        ArgumentException or FormatException or OverflowException => "Configurazione non valida. Controllare i parametri della verifica.",
        _ => "Verifica non completata. Consultare i dettagli tecnici."
    };
}
