using System.Text.Json;

namespace TechForge.Diagnostics;

public sealed class StorageWorkspace(IStorageDiscovery discovery, IStorageReliabilityReader reliability, IStorageProtocolReader protocols)
{
    private readonly Dictionary<string, DiscoveredStorageDisk> _disks = [];
    private readonly Dictionary<string, StorageInspection> _evidence = [];
    private readonly Dictionary<string, StorageFinding[]> _historicalFindings = [];
    private IReadOnlyList<StorageVolume> _volumes = [];
    private DiscoveredStorageDisk[] _thermalTargets = [];
    internal DiscoveredStorageDisk[] ThermalTargets => Volatile.Read(ref _thermalTargets);
    public IReadOnlyList<StorageVolume> CachedVolumes => _volumes;
    internal IReadOnlyList<(StorageVolume Volume, StorageDisk Disk)> CachedBenchmarkTargets => _volumes
        .Where(v => v.DriveLetter is { Length: 2 } && v.FileSystem is "NTFS" or "ReFS")
        .Select(v => (Volume: v, Disks: _disks.Values.Where(d => d.Target.SupportsNativeProtocol &&
            d.Disk.Partitions.Any(p => p.Volumes.Any(x => x.Id == v.Id))).ToArray()))
        .Where(x => x.Disks.Length == 1).Select(x => (x.Volume, x.Disks[0].Disk)).ToArray();
    public async Task<StorageReport> EnumerateAsync(CancellationToken token)
    {
        Volatile.Write(ref _thermalTargets, []);
        var discovered = await discovery.EnumerateAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var previous = _disks.Values.ToLookup(d => d.Target.ProviderIdentity);
        var priorFindings = _historicalFindings.ToDictionary(x => x.Key, x => x.Value);
        foreach (var (id, inspection) in _evidence)
            priorFindings[id] = inspection.Findings.Where(f => f.Severity is StorageHealth.Attention or StorageHealth.Critical).ToArray();
        var identityCounts = discovered.Disks.ToLookup(d => d.Target.ProviderIdentity);
        _disks.Clear(); _evidence.Clear(); _historicalFindings.Clear();
        _volumes = discovered.Volumes.Take(64).ToArray();
        foreach (var item in discovered.Disks.Take(32))
        {
            var id = Guid.NewGuid().ToString();
            var providerIdentity = item.Target.ProviderIdentity;
            var unique = providerIdentity is not null && identityCounts[providerIdentity].Count() == 1;
            var match = unique && previous[providerIdentity].Count() == 1 ? previous[providerIdentity].Single() : null;
            var continuity = unique ? match?.Disk.ContinuityId ?? Guid.NewGuid() : (Guid?)null;
            var status = providerIdentity is null ? "SnapshotOnly" : !unique || previous[providerIdentity].Count() > 1
                ? "Ambiguous" : match is null ? "New" : "Matched";
            if (match is not null && priorFindings.TryGetValue(match.Disk.Id, out var findings))
                _historicalFindings[id] = findings;
            _disks.Add(id, item with { Disk = item.Disk with { Id = id, ContinuityId = continuity, IdentityStatus = status } });
        }
        Volatile.Write(ref _thermalTargets, _disks.Values.Where(d => d.Disk.ContinuityId is not null).ToArray());
        return new(_disks.Values.Select(d => d.Disk).ToArray(), null,
            [.. discovered.Limitations.Take(20), "Enumerazione limitata a 32 dischi. Identità di sessione rinnovate a ogni enumerazione; nessuna corrispondenza fisica dedotta per RAID/Storage Spaces."], discovered.Volumes.Take(64).ToArray());
    }
    public StorageInspection Analyze(string id)
    {
        if (!_disks.ContainsKey(id) || !_evidence.TryGetValue(id, out var evidence)) throw new SensorBackendUnavailableException("Nessuna evidenza di ispezione per questo disco di sessione; eseguire prima storage.inspect.");
        return StorageHealthAnalyzer.Analyze(evidence);
    }
    public async Task<StorageInspection> InspectAsync(string id, bool direct, Guid executionId, CancellationToken token, Action<StorageInspection>? partial = null)
    {
        if (!_disks.TryGetValue(id, out var selected)) throw new SensorBackendUnavailableException("Disco sconosciuto o sessione scaduta; enumerare di nuovo.");
        if (string.IsNullOrEmpty(selected.Target.Fingerprint))
            throw new SensorBackendUnavailableException("Identità del disco insufficiente per avviare un'ispezione mirata.");
        var current = await discovery.RevalidateAsync(selected.Target, token).ConfigureAwait(false);
        if (current is null) { _disks.Remove(id); _evidence.Remove(id); throw new SensorBackendUnavailableException("Disco rimosso o identità/topologia cambiata; nessun accesso diretto eseguito."); }
        var previousFindings = (_evidence.TryGetValue(id, out var previousEvidence) ? previousEvidence.Findings :
            _historicalFindings.GetValueOrDefault(id) ?? []).Where(f => f.Severity is StorageHealth.Attention or StorageHealth.Critical)
            .Select(f => f with { Explanation = f.Explanation.StartsWith("Riscontro precedente", StringComparison.Ordinal) ? f.Explanation : "Riscontro precedente conservato; questa lettura non ne conferma la risoluzione. " + f.Explanation }).ToArray();
        var fields = new List<StorageField>
        {
            new("windows.health", "Salute riportata Windows", current.Disk.WindowsHealth, null, ValueOrigin.Reported, MeasurementAvailability.Available, "Windows MSFT_Disk.HealthStatus"),
            new("windows.operationalStatus", "Stato operativo Windows", current.Disk.OperationalStatus, null, ValueOrigin.Reported, MeasurementAvailability.Available, "Windows MSFT_Disk.OperationalStatus")
        }; var limits = current.Disk.Limitations.ToList();
        try { fields.AddRange(await reliability.ReadAsync(selected.Target, token).ConfigureAwait(false)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { limits.Add(ex is UnauthorizedAccessException ? "Contatori Windows: accesso negato dal provider." : "Contatori Windows non disponibili: errore del provider; nessuna associazione dedotta."); limits.Add("Reliability technical detail: " + ex.GetType().Name + ": " + ex.Message); }
        var attributes = new List<AtaSmartAttribute>(); string? raw = null; var reportedDisk = current.Disk with { MediaType = selected.Disk.MediaType, Partitions = selected.Disk.Partitions, Id = id,
            ContinuityId = selected.Disk.ContinuityId, IdentityStatus = selected.Disk.IdentityStatus };
        var availability = MeasurementAvailability.Unsupported; string reason = "Lettura di protocollo non richiesta; i contatori Windows non costituiscono una tabella SMART completa.";
        if (direct)
        {
            var interim = StorageHealthAnalyzer.Analyze(new StorageInspection(reportedDisk, selected.Target.Protocol, "Windows storage management/D03 (protocol pending)",
                DateTimeOffset.UtcNow, executionId, fields.ToArray(), [], null, MeasurementAvailability.Missing, "Lettura di protocollo non completata; nessun esito diretto disponibile.", StorageHealth.Unknown, previousFindings, limits.ToArray()));
            _evidence[id] = interim; partial?.Invoke(interim);
            try
            {
                var protocol = await protocols.ReadAsync(selected.Target, token).ConfigureAwait(false);
                availability = protocol.Availability; reason = protocol.Reason; limits.AddRange(protocol.Limitations);
                if (availability == MeasurementAvailability.Available)
                {
                    if (protocol.Protocol != selected.Target.Protocol) throw new InvalidDataException("Protocol response mismatch.");
                    if (protocol.Protocol == StorageProtocol.Nvme && protocol.SmartData is not null)
                    { fields.AddRange(StorageBinaryParser.NvmeHealth(protocol.SmartData)); raw = Convert.ToHexString(protocol.SmartData); }
                    else if (protocol.Protocol == StorageProtocol.Ata && protocol.SmartData is not null)
                    {
                        if (protocol.Identify is null) throw new InvalidDataException("Missing ATA identify.");
                        var identify = StorageBinaryParser.AtaIdentify(protocol.Identify);
                        if (!identify.SmartEnabled) throw new InvalidDataException("ATA SMART not enabled or identify invalid.");
                        fields.Add(new("ata.model", "Modello ATA IDENTIFY", identify.Model, null, ValueOrigin.Reported, MeasurementAvailability.Available, "ATA IDENTIFY (serial words excluded)"));
                        fields.Add(new("ata.firmware", "Firmware ATA IDENTIFY", identify.Firmware, null, ValueOrigin.Reported, MeasurementAvailability.Available, "ATA IDENTIFY (serial words excluded)"));
                        if (identify.MediaType != "Unknown") reportedDisk = reportedDisk with { MediaType = identify.MediaType };
                        byte[]? thresholds = protocol.Thresholds;
                        try { attributes.AddRange(StorageBinaryParser.AtaSmart(protocol.SmartData, thresholds)); }
                        catch (InvalidDataException) when (thresholds is not null)
                        { attributes.AddRange(StorageBinaryParser.AtaSmart(protocol.SmartData, null)); limits.Add("Soglie ATA non valide: scartate, attributi conservati senza soglia."); }
                        fields.AddRange(AtaModelInterpreter.Interpret(identify, attributes));
                    }
                    else throw new InvalidDataException("No expected protocol payload.");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                availability = ex is UnauthorizedAccessException ? MeasurementAvailability.AccessDenied : ex is InvalidDataException ? MeasurementAvailability.Invalid : MeasurementAvailability.Unsupported;
                reason = ex is UnauthorizedAccessException ? "Accesso SMART non consentito. Questa verifica richiede privilegi amministrativi. Nessuna elevazione automatica." : ex is InvalidDataException ? "Dati SMART non validi; nessuna interpretazione applicata." : "Lettura SMART non supportata o dispositivo non disponibile.";
                limits.Add("Protocol technical detail: " + ex.GetType().Name + ": " + ex.Message);
            }
            var after = await discovery.RevalidateAsync(selected.Target, token).ConfigureAwait(false);
            if (after is null) { _disks.Remove(id); _evidence.Remove(id); throw new SensorBackendUnavailableException("Disco rimosso/cambiato durante la lettura; dati non attribuibili scartati."); }
        }
        limits.Add("Partizioni e capacità volumi riferite all'ultima enumerazione esplicita, non aggiornate dalla lettura SMART.");
        var inspection = new StorageInspection(reportedDisk with { Id = id, Partitions = selected.Disk.Partitions }, selected.Target.Protocol,
            direct ? "Windows protocol query allowlist/D03" : "Windows storage management/D03", DateTimeOffset.UtcNow, executionId,
            fields.Take(80).ToArray(), attributes, raw, availability, reason, StorageHealth.Unknown, previousFindings, limits.Take(24).ToArray());
        inspection = StorageHealthAnalyzer.Analyze(inspection); _evidence[id] = inspection;
        return inspection;
    }
}

public static class StorageHealthAnalyzer
{
    public static StorageInspection Analyze(StorageInspection evidence)
    {
        var findings = evidence.Findings.Where(f => f.Severity is StorageHealth.Attention or StorageHealth.Critical).ToList(); StorageHealth health = findings.Select(f => f.Severity).DefaultIfEmpty(StorageHealth.Unknown).Max();
        string? Value(string id) => evidence.Fields.FirstOrDefault(f => f.Id == id && f.Availability == MeasurementAvailability.Available)?.Value;
        System.Numerics.BigInteger? Number(string id) => System.Numerics.BigInteger.TryParse(Value(id), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
        void Finding(string id, StorageHealth severity, string field, string explanation, bool preserve = false)
        { findings.Add(new(id, severity, [evidence.SourceExecutionId + "/" + evidence.Disk.Id + "/" + field], Value(field), evidence.Fields.FirstOrDefault(f => f.Id == field)?.Source ?? evidence.Backend, explanation, preserve)); if ((int)severity > (int)health) health = severity; }
        if (evidence.Protocol == StorageProtocol.Nvme && evidence.ProtocolAvailability == MeasurementAvailability.Available)
        {
            string[] coverage = ["nvme.criticalWarning", "nvme.mediaErrors", "nvme.percentageUsed", "nvme.availableSpare", "nvme.spareThreshold"];
            if (health == StorageHealth.Unknown && coverage.All(id => Number(id) is { } value && value >= 0)) health = StorageHealth.Good;
            if (Number("nvme.criticalWarning") is { } critical && (critical & 0x3f) != 0)
                Finding("nvme.criticalWarning", StorageHealth.Critical, "nvme.criticalWarning", "Il controller riporta condizioni critiche nel bitfield; non è una diagnosi di guasto confermata.", true);
            if (Number("nvme.criticalWarning") is { } unknown && (unknown & 0xc0) != 0)
                Finding("nvme.unknownWarningBits", StorageHealth.Attention, "nvme.criticalWarning", "Il bitfield contiene bit non interpretati da questo contratto; significato e copertura da verificare.");
            if (Number("nvme.mediaErrors") is { } errors && errors > 0) Finding("nvme.mediaErrors", StorageHealth.Attention, "nvme.mediaErrors", "Errori di integrità media riportati. Dare priorità alla conservazione dei dati prima di attività intensive.", true);
            if (Number("nvme.percentageUsed") is { } used && used >= 100) Finding("nvme.endurance", StorageHealth.Attention, "nvme.percentageUsed", "Endurance stimata consumata secondo il produttore; non indica una durata residua esatta.", true);
            if (Number("nvme.availableSpare") is { } spare && Number("nvme.spareThreshold") is { } threshold && spare < threshold) Finding("nvme.spare", StorageHealth.Attention, "nvme.availableSpare", "Riserva riportata inferiore alla soglia del dispositivo.", true);
        }
        if (evidence.Protocol == StorageProtocol.Ata && evidence.ProtocolAvailability == MeasurementAvailability.Available)
        {
            // All three media indicators plus valid normalized threshold coverage are needed for a clear-within-scope result.
            string[] media = ["ata.reallocated", "ata.pending", "ata.uncorrectable"];
            if (media.All(id => Number(id) == 0) && new byte[] { 0x05, 0xC5, 0xC6 }.All(id => evidence.AtaAttributes.Any(a => a.Id == id && a.Current > 0 && a.Threshold is not null)) && health == StorageHealth.Unknown)
                health = StorageHealth.Good;
            foreach (string field in media)
                if (Number(field) is { } count && count > 0) Finding(field, StorageHealth.Attention, field, "Indicatore media SMART non nullo nel profilo supportato. Conservare i dati e verificare l’evoluzione; non è una percentuale di salute.", true);
        }
        foreach (var attribute in evidence.AtaAttributes.Where(a => a.Status == "ReportedThresholdExceeded"))
        {
            var severity = (attribute.Flags & 1) != 0 ? StorageHealth.Critical : StorageHealth.Attention;
            findings.Add(new("ata.threshold", severity, [evidence.SourceExecutionId + "/" + evidence.Disk.Id + "/ata." + attribute.Id],
                attribute.Current.ToString(System.Globalization.CultureInfo.InvariantCulture), attribute.Source,
                $"Attributo {attribute.Id:X2}: valore normalizzato {attribute.Current} <= soglia riportata {attribute.Threshold}. Raw vendor-specific non interpretato; conservare i dati prima di attività intensive.", true));
            if ((int)severity > (int)health) health = severity;
        }
        if (evidence.Disk.WindowsHealth is "Warning" or "Unhealthy") Finding("windows.reportedHealth", evidence.Disk.WindowsHealth == "Unhealthy" ? StorageHealth.Critical : StorageHealth.Attention,
            "windows.health", "Windows riporta uno stato di attenzione/errore; copertura e causa da verificare.", true);
        if (Number("windows.Wear") is { } wear && wear >= 100) Finding("windows.wear", StorageHealth.Attention, "windows.Wear", "Indicatore di usura Windows al limite stimato; nessuna percentuale arbitraria di salute residua.", true);
        if (health == StorageHealth.Unknown) findings.Add(new("storage.coverage.incomplete", StorageHealth.Unknown, [evidence.SourceExecutionId + "/" + evidence.Disk.Id], null, evidence.Backend,
            "Copertura insufficiente per classificare il disco come buono. Dati mancanti non equivalgono a zero errori.", false));
        return evidence with { OverallHealth = health, Findings = findings.DistinctBy(f => (f.Id, string.Join(";", f.EvidenceReferences))).OrderByDescending(f => f.Severity).Take(40).ToArray() };
    }
}

public sealed class StorageTool(StorageWorkspace workspace, string id) : IDiagnosticTool
{
    public ToolDescriptor Descriptor => new(id, 1, id switch { "storage.enumerate" => "Enumera storage", "storage.inspect" => "Ispeziona disco", "storage.smart.read" => "Leggi SMART", _ => "Analizza evidenza storage" },
        "Bounded read-only storage evidence. Standard by default; exact local approval for any direct protocol query. No arbitrary paths/commands.", Schema(), "DiagnosticResult/v1", "Windows x64",
        "Windows queries may be denied; ATA handle requires read/write rights, commonly elevation. Never elevate automatically.",
        "Windows management; native NVMe query and native ATA read allowlists only; USB/RAID/Storage Spaces direct access blocked", SideEffect.PassiveObservation,
        "Explicit action; storage.smart.read or directProtocol=true requires an exact disk/request-bound local grant", 30,
        "Cooperative between synchronous native queries; native calls cannot be forcibly terminated.", 2048, 1048576);
    private JsonElement Schema()
    {
        var props = new Dictionary<string, object>();
        if (id != "storage.enumerate") props["diskId"] = new { type = "string", format = "uuid" };
        if (id == "storage.inspect") props["directProtocol"] = new { type = "boolean", @default = false };
        return DiagnosticJson.Element(new { type = "object", additionalProperties = false, properties = props, required = id == "storage.enumerate" ? Array.Empty<string>() : ["diskId"] });
    }
    public ToolParameters Validate(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || input.GetRawText().Length > 1024) throw new ArgumentException("Expected bounded storage request.");
        var seen = new HashSet<string>();
        foreach (var property in input.EnumerateObject())
            if (!seen.Add(property.Name) || !(id != "storage.enumerate" && property.Name == "diskId" || id == "storage.inspect" && property.Name == "directProtocol")) throw new ArgumentException("Unknown or duplicate storage parameter.");
        string? disk = null;
        if (id != "storage.enumerate")
        {
            if (!input.TryGetProperty("diskId", out var value) || value.ValueKind != JsonValueKind.String || !Guid.TryParseExact(value.GetString(), "D", out var guid)) throw new ArgumentException("Opaque session diskId required.");
            disk = guid.ToString("D");
        }
        bool direct = id == "storage.smart.read";
        if (input.TryGetProperty("directProtocol", out var flag))
        { if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("Expected boolean directProtocol."); direct = flag.GetBoolean(); }
        return DiagnosticInputs.Validate(DiagnosticJson.Element(new { }), true, false) with { DiskId = disk, DirectProtocol = direct };
    }
    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken cancellationToken)
    {
        if (id == "storage.enumerate") context.SetStorage(await workspace.EnumerateAsync(cancellationToken).ConfigureAwait(false));
        else
        {
            var inspection = id == "storage.health.analyze" ? workspace.Analyze(parameters.DiskId!) :
                await workspace.InspectAsync(parameters.DiskId!, parameters.DirectProtocol, context.ExecutionId, cancellationToken,
                    partial => context.SetStorage(new([partial.Disk], partial, ["Evidenza Windows parziale; lettura di protocollo non completata."]))).ConfigureAwait(false);
            context.SetStorage(new([inspection.Disk], inspection, ["Osservazioni riportate, non esito di riparazione verificato. Nessun invio esterno o salvataggio automatico."]));
        }
    }
    public static IReadOnlyList<IDiagnosticTool> Create(StorageWorkspace workspace) => new[] { "storage.enumerate", "storage.inspect", "storage.smart.read", "storage.health.analyze" }.Select(id => (IDiagnosticTool)new StorageTool(workspace, id)).ToArray();
}
