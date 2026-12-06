using System.Text.Json;

namespace TechForge.Core;

public sealed record DiagnosticDiskEvidence(Guid Id, string Model);

public sealed record DiagnosticCaseEvidence(Guid SessionId, string Operation, string State, Guid? ExecutionId,
    IReadOnlyList<DiagnosticDiskEvidence> Disks, string? ProtocolAvailability, IReadOnlyList<string> Findings)
{
    public Guid MessageId { get; init; }
    public DiagnosticComponentReference? Component { get; init; }
    public bool Incomplete { get; init; }

    public static IEnumerable<DiagnosticCaseEvidence> Read(IEnumerable<ChatMessage> messages) =>
        messages.Where(m => m.ContentType == MessageContentType.DiagnosticResult && m.Source?.StartsWith("Workbench:", StringComparison.Ordinal) == true)
            .OrderBy(m => m.Sequence).Select(m => Parse(m.Content) is { } evidence ? evidence with { MessageId = m.Id } : null)
            .OfType<DiagnosticCaseEvidence>();

    public static IReadOnlyDictionary<Guid, string> Summaries(IEnumerable<ChatMessage> messages)
    {
        var evidence = Read(messages).ToArray();
        var inventories = evidence.Where(x => x.Operation == "storage").GroupBy(x => x.SessionId)
            .ToDictionary(g => g.Key, g => g.Last().ExecutionId);
        var summaries = new Dictionary<Guid, string>();
        var latestSession = evidence.LastOrDefault()?.SessionId;
        var historicalWarnings = new Dictionary<(Guid Session, DiagnosticComponentReference Component), string>();
        foreach (var item in evidence)
        {
            var snapshot = item.Component?.InventoryExecutionId ?? (item.Operation == "storage" ? item.ExecutionId : null);
            var stale = latestSession != item.SessionId || snapshot.HasValue && inventories.GetValueOrDefault(item.SessionId) != snapshot;
            var disks = string.Join(", ", item.Disks.Select(x => x.Model));
            var finding = item.Findings.FirstOrDefault();
            if (item.Component is { } component)
            {
                var key = (item.SessionId, component);
                var warning = item.Findings.FirstOrDefault(x => x.StartsWith("Critical ·", StringComparison.Ordinal)) ??
                    item.Findings.FirstOrDefault(x => x.StartsWith("Attention ·", StringComparison.Ordinal));
                if (historicalWarnings.TryGetValue(key, out var previous) &&
                    (warning is null || previous.StartsWith("Critical ·", StringComparison.Ordinal) &&
                        !warning.StartsWith("Critical ·", StringComparison.Ordinal)))
                    finding = $"Riscontro precedente: {previous}";
                else if (warning is not null)
                    historicalWarnings[key] = warning;
            }
            summaries[item.MessageId] = $"{item.Operation} · {item.State} · non verificato" +
                (stale ? " · storico" : "") + (item.Incomplete ? " · copertura incompleta" : "") +
                (disks.Length == 0 ? "" : $" · {disks}") +
                (item.ProtocolAvailability is null ? "" : $" · SMART {item.ProtocolAvailability}") +
                (finding is null ? "" : $" · {finding}");
        }
        return summaries;
    }

    public static DiagnosticCaseEvidence? Parse(string content)
    {
        try
        {
            using var json = JsonDocument.Parse(content);
            var root = json.RootElement;
            var session = Guid.Parse(root.GetProperty("sessionId").GetString()!);
            var selection = root.GetProperty("operation");
            var operation = selection.GetProperty("id").GetString()!;
            var output = root.GetProperty("output");
            var acquisition = Rows("Acquisition").FirstOrDefault();
            var execution = Guid.TryParse(Field(acquisition, "ExecutionId"), out var id) ? id : (Guid?)null;
            var disks = Rows("PhysicalDisks").Where(row => Guid.TryParse(Field(row, "Id"), out _))
                .Select(row => new DiagnosticDiskEvidence(Guid.Parse(Field(row, "Id")!), Field(row, "Model") ?? ""));
            var state = Field(acquisition, "State") ?? root.GetProperty("state").GetString()!;
            var availability = Field(Rows("Smart").FirstOrDefault(), "Availability");
            var command = Rows("CommandSummary").FirstOrDefault();
            var verification = Rows("Verification").FirstOrDefault();
            var findings = Rows("Findings").Select(row => Field(row, "Severity") + " · " + Field(row, "Explanation")).ToList();
            bool configured = operation is "memory.verify" or "cpu.verify";
            bool mismatch = configured && long.TryParse(Field(verification, "Mismatches"), out var differences) && differences > 0;
            if (configured)
            {
                state = root.GetProperty("state").GetString()!;
                if (verification.ValueKind == JsonValueKind.Object)
                {
                    string coverage = operation == "memory.verify"
                        ? $"RAM: {Field(verification, "AllocatedBytes")}/{Field(verification, "RequestedBytes")} byte allocati · {Field(verification, "ComparedBytes")} byte confrontati · {Field(verification, "CompletedPasses")} passate"
                        : $"CPU: {Field(verification, "CompletedOperations")} verifiche a risultato noto";
                    coverage += $" · differenze {Field(verification, "Mismatches")} · nessuna certificazione di salute hardware";
                    if (Field(verification, "UnavailableReason") is { Length: > 0 } reason) coverage += " · disponibilità: " + reason;
                    findings.Add(coverage);
                }
            }
            if (operation == "memory.events")
                findings.Add($"Metadati memoria/WHEA: {Rows("MemoryAndWheaEvents").Count()} righe nel campione, non un conteggio complessivo né una certificazione di assenza guasti");
            var interpretation = Field(command, "Interpretation");
            if (interpretation is not null)
            {
                string description = interpretation switch
                {
                    "NoProtectedFileViolation" => "Nessuna violazione riportata nei file protetti",
                    "NoComponentStoreCorruption" => "Nessun danno riportato nell’archivio componenti",
                    "RepairableComponentStore" => "Danno riparabile riportato · revisione richiesta",
                    _ => "Esito diagnostico sconosciuto"
                };
                findings.Add(description + " · codice " + (Field(command, "ExitCode") is { Length: > 0 } exit ? exit : "N/D"));
            }
            return new(session, operation, state, execution, disks.ToArray(), availability, findings)
            {
                Component = selection.TryGetProperty("component", out var component)
                    ? new(component.GetProperty("inventoryExecutionId").GetGuid(), component.GetProperty("componentId").GetGuid()) : null,
                Incomplete = state != "Completed" || mismatch || configured && Field(verification, "State") != "Completed" || interpretation == "Unknown" || Field(command, "Truncated") == "true" || Field(acquisition, "TransportTruncated") == "true" ||
                    operation == "storage.smart.read" && availability != "Available"
            };

            IEnumerable<JsonElement> Rows(string table) => output.TryGetProperty(table, out var value) && value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().ToArray() : [];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static string? Field(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
