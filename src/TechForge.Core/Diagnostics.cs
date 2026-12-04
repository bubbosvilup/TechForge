using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TechForge.Core;

public enum WindowsCommandInterpretation { Unknown, NoProtectedFileViolation, NoComponentStoreCorruption, RepairableComponentStore }

public enum RegisteredWindowsCommand { DismCheckHealth, DismScanHealth, SfcVerifyOnly, DismRestoreHealth, SfcScanNow }

public sealed record WindowsCommandDefinition(RegisteredWindowsCommand Kind, string Executable,
    IReadOnlyList<string> Arguments, int TimeoutSeconds, bool Enabled)
{
    public string ExactCommand => Executable + " " + string.Join(" ", Arguments);
    public string Risk => Enabled ? "Diagnostica attiva, può scrivere log di sistema" : "Riparazione Windows bloccata";
}

public sealed record DiagnosticCapability(string Id, string Description, WindowsCommandDefinition? Command = null)
{
    [JsonIgnore] public DiagnosticComponentReference? SelectedComponent { get; init; }
    public bool RequiresComponent => Id is "storage.inspect" or "storage.smart.read" or "storage.health.analyze";
    public string EngineOperationId => Id switch
    {
        "system" => "hardware.inventory",
        "storage" => "storage.enumerate",
        "temperature" => "hardware.sensors.monitor",
        _ => Id
    };
    public int Version => 1;
    public string Platform => "Windows x64";
    public string InputSchema => """{"type":"object","properties":{},"additionalProperties":false}""";
    public string OutputSchema => """
        {"type":"object","maxProperties":10,"additionalProperties":{"type":"array","maxItems":24,"items":{"type":"object","maxProperties":16,"additionalProperties":{"type":"string","maxLength":256}}}}
        """;
    public string Privilege => Command is null ? "CurrentUser" : "Administrator";
    public string SideEffects => Command is { Enabled: false } ? "Repair" : Command is not null ? "ActiveDiagnostic" : Id == "temperature" ? "BoundedMonitoring" : "ReadOnly";
    public int TimeoutSeconds => Command?.TimeoutSeconds ?? (Id is "system" or "storage" || RequiresComponent ? 30 : 15);
    public bool AvailableOnSupportedPlatform => Command?.Enabled ?? true;
    public bool RequiresExactReview => Command is not null || RequiresComponent || Id == "temperature";
    public int MaximumOutputBytes => 24000;
    public bool RequiresLocalApproval => true;
}

public sealed record DiagnosticComponentReference(Guid InventoryExecutionId, Guid ComponentId);
public sealed record DiagnosticSelection(string Id, int Version, JsonElement Parameters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DiagnosticComponentReference? Component = null)
{
    public bool Matches(DiagnosticSelection other) => Id == other.Id && Version == other.Version && Component == other.Component && Parameters.ValueKind == JsonValueKind.Object && other.Parameters.ValueKind == JsonValueKind.Object &&
        !Parameters.EnumerateObject().Any() && !other.Parameters.EnumerateObject().Any();
}
public sealed record DiagnosticApproval(DiagnosticSelection[] Operations, bool Approved, Guid? ProposalRunId = null,
    Guid? InvestigationId = null, string? RepeatReason = null);
public sealed record DiagnosticPermit(Guid Id, Guid CaseId, Guid SessionId, DiagnosticSelection Operation,
    DateTimeOffset ApprovedAtUtc, DateTimeOffset ExpiresAtUtc, Guid? ProposalRunId = null,
    Guid? InvestigationId = null, int? OutputLimit = null, string? RepeatReason = null, DateTimeOffset? ClaimedAtUtc = null);
public sealed record DiagnosticProposal(Guid RunId, DiagnosticSelection[] Operations, DateTimeOffset ExpiresAtUtc);
public enum DiagnosticExecutionState { Completed, Unavailable, Failed, TimedOut, Cancelled }
public enum DiagnosticPrivilege { Unknown, StandardUser, Elevated }
public sealed record DiagnosticSubmission(Guid PermitId, DateTimeOffset StartedAtUtc, DateTimeOffset CompletedAtUtc,
    [property: JsonRequired] DiagnosticExecutionState State, JsonElement Output,
    [property: JsonRequired] DiagnosticPrivilege ExecutionPrivilege);

public static class DiagnosticRegistry
{
    public const string PerformanceSnapshot = "performance.snapshot";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static IReadOnlyList<DiagnosticCapability> BlockedRepairs { get; } = Array.AsReadOnly<DiagnosticCapability>(
    [
        Command("windows.dism.restore", "Ripara archivio componenti", RegisteredWindowsCommand.DismRestoreHealth,
            "dism.exe", 240, false, "/Online", "/Cleanup-Image", "/RestoreHealth"),
        Command("windows.sfc.repair", "Ripara file protetti", RegisteredWindowsCommand.SfcScanNow,
            "sfc.exe", 240, false, "/scannow")
    ]);

    private static DiagnosticCapability Command(string id, string label, RegisteredWindowsCommand kind,
        string executable, int seconds, bool enabled, params string[] arguments) =>
        new(id, label, new(kind, executable, Array.AsReadOnly(arguments), seconds, enabled));

    public static IReadOnlyList<DiagnosticCapability> Available { get; } = Array.AsReadOnly<DiagnosticCapability>(
    [
        new("system", "Sistema, CPU, memoria, scheda madre, BIOS e grafica"),
        new("storage", "Dischi, partizioni, volumi e stato riportato da Windows"),
        new(PerformanceSnapshot, "Istantanea aggregata CPU, memoria e dischi senza elenco processi"),
        new("performance", "Carico CPU, memoria, dischi e processi"),
        new("battery", "Carica, capacità di progetto e capacità a piena carica"),
        new("events", "Metadati degli errori di sistema delle ultime 24 ore"),
        new("network", "Interfacce IP, indirizzi, gateway e DNS locali"),
        new("drivers", "Dispositivi Plug and Play con errori e relativi driver"),
        new("temperature", "Temperature disponibili, profilo Standard, fino a 5 campioni in 5 secondi"),
        Command("windows.dism.check", "Controlla stato archivio componenti", RegisteredWindowsCommand.DismCheckHealth,
            "dism.exe", 45, true, "/Online", "/Cleanup-Image", "/CheckHealth"),
        Command("windows.dism.scan", "Esamina archivio componenti", RegisteredWindowsCommand.DismScanHealth,
            "dism.exe", 240, true, "/Online", "/Cleanup-Image", "/ScanHealth"),
        Command("windows.sfc.verify", "Verifica file Windows protetti", RegisteredWindowsCommand.SfcVerifyOnly,
            "sfc.exe", 240, true, "/verifyonly")
    ]);
    public static IReadOnlyList<DiagnosticCapability> SelectedStorage { get; } = Array.AsReadOnly<DiagnosticCapability>(
    [
        new("storage.inspect", "Ispeziona il disco selezionato con Windows"),
        new("storage.smart.read", "Leggi e interpreta SMART/NVMe del disco selezionato"),
        new("storage.health.analyze", "Interpreta le osservazioni già raccolte sul disco selezionato")
    ]);

    public static DiagnosticCapability Require(DiagnosticSelection operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var capability = Available.Concat(SelectedStorage).SingleOrDefault(x => x.Id == operation.Id && x.Version == operation.Version);
        if (capability is null || operation.Parameters.ValueKind != JsonValueKind.Object ||
            operation.Parameters.EnumerateObject().Any() || capability.RequiresComponent != (operation.Component is not null) ||
            operation.Component is { } component && (component.ComponentId == Guid.Empty || component.InventoryExecutionId == Guid.Empty))
            throw new ArgumentException("Capacità, versione o parametri non supportati.");
        return capability;
    }

    public static void ValidateResult(DiagnosticPermit permit, DiagnosticSubmission result)
    {
        var capability = Require(permit.Operation);
        if (result.PermitId != permit.Id || !Enum.IsDefined(result.State) || !Enum.IsDefined(result.ExecutionPrivilege) ||
            result.StartedAtUtc.Offset != TimeSpan.Zero || result.CompletedAtUtc.Offset != TimeSpan.Zero ||
            result.CompletedAtUtc < result.StartedAtUtc ||
            result.CompletedAtUtc - result.StartedAtUtc > TimeSpan.FromSeconds(capability.TimeoutSeconds + 2) ||
            result.Output.ValueKind != JsonValueKind.Object ||
            Encoding.UTF8.GetByteCount(result.Output.GetRawText()) > (permit.OutputLimit ?? capability.MaximumOutputBytes))
            throw new ArgumentException("Risultato diagnostico non valido o oltre i limiti.");
        var tables = result.Output.EnumerateObject().ToArray();
        if (tables.Length > 10 || tables.Select(t => t.Name).Distinct().Count() != tables.Length ||
            (result.State == DiagnosticExecutionState.Completed && tables.Length == 0) ||
            (capability.Command is null && result.State != DiagnosticExecutionState.Completed && tables.Length > 0) ||
            (capability.Command is not null && tables.Length > 0 && result.ExecutionPrivilege != DiagnosticPrivilege.Elevated) ||
            result.State == DiagnosticExecutionState.Completed && result.ExecutionPrivilege == DiagnosticPrivilege.Unknown)
            throw new ArgumentException("Tabelle diagnostiche non valide.");
        foreach (var table in tables)
        {
            if (table.Name.Length is < 1 or > 64 || table.Value.ValueKind != JsonValueKind.Array ||
                table.Value.GetArrayLength() > 24)
                throw new ArgumentException("Tabella diagnostica non valida.");
            foreach (var row in table.Value.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Riga diagnostica non valida.");
                var fields = row.EnumerateObject().ToArray();
                if (fields.Length > 16 || fields.Select(f => f.Name).Distinct().Count() != fields.Length ||
                    fields.Any(f => f.Name.Length is < 1 or > 64 || f.Value.ValueKind != JsonValueKind.String ||
                        f.Value.GetString()!.Length > 256))
                    throw new ArgumentException("Campi diagnostici non validi.");
            }
        }
        if (capability.Id == PerformanceSnapshot)
        {
            foreach (var table in tables)
            {
                string[] allowed = table.Name switch
                {
                    "CPU" => ["PercentProcessorTime"],
                    "Memory" => ["AvailableMBytes", "PercentCommittedBytesInUse"],
                    "Disk" => ["DiskBytesPersec", "CurrentDiskQueueLength"],
                    _ => []
                };
                if (allowed.Length == 0 || table.Value.GetArrayLength() > 1)
                    throw new ArgumentException("Contatori aggregati non validi.");
                foreach (var row in table.Value.EnumerateArray())
                    if (row.EnumerateObject().Any(field =>
                        field.Name == "Availability"
                            ? field.Value.GetString() != "Non disponibile tramite Windows" || row.EnumerateObject().Count() != 1
                            : !allowed.Contains(field.Name) || field.Value.GetString() != "Non disponibile" &&
                              !ulong.TryParse(field.Value.GetString(), System.Globalization.NumberStyles.None,
                                  System.Globalization.CultureInfo.InvariantCulture, out _)))
                        throw new ArgumentException("Valori dei contatori aggregati non validi.");
            }
        }
        if (capability.Command is not null && tables.Length > 0)
        {
            if (tables.Length != 1 || tables[0].Name != "CommandSummary" || tables[0].Value.GetArrayLength() != 1)
                throw new ArgumentException("Riepilogo comando non valido.");
            var row = tables[0].Value[0];
            string? Field(string name) => row.TryGetProperty(name, out var value) ? value.GetString() : null;
            if (row.EnumerateObject().Count() != 4 ||
                !Enum.GetNames<WindowsCommandInterpretation>().Contains(Field("Interpretation")) ||
                Field("ExitCode") is not { } exit || exit != "" && !int.TryParse(exit, out _) ||
                result.State == DiagnosticExecutionState.Completed && exit != "0" ||
                (result.State != DiagnosticExecutionState.Completed || Field("Truncated") == "true") && Field("Interpretation") != "Unknown" ||
                Field("Truncated") is not ("true" or "false") || Field("Termination") is not ("Confirmed" or "Unknown" or "NotRequested"))
                throw new ArgumentException("Campi del riepilogo comando non validi.");
        }
        if (permit.Operation.Component is { } component && result.State == DiagnosticExecutionState.Completed &&
            (!result.Output.TryGetProperty("PhysicalDisks", out var disks) || disks.GetArrayLength() != 1 ||
             !disks[0].TryGetProperty("Id", out var id) || !Guid.TryParse(id.GetString(), out var diskId) ||
             diskId != component.ComponentId))
            throw new ArgumentException("Il risultato non corrisponde al disco autorizzato.");
    }

    public static string Evidence(DiagnosticPermit permit, DiagnosticSubmission result) =>
        JsonSerializer.Serialize(new
        {
            Source = "Unverified machine observation from repair device",
            SourceMessageId = permit.Id,
            permit.CaseId, permit.SessionId, permit.Operation, permit.ApprovedAtUtc, permit.ProposalRunId, permit.InvestigationId,
            permit.RepeatReason,
            LocalApproval = true, ExecutionPrivilege = result.ExecutionPrivilege.ToString(),
            result.StartedAtUtc, result.CompletedAtUtc, State = result.State.ToString(), result.Output
        }, Json);
}
