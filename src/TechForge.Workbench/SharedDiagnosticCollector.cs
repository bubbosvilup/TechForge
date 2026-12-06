using System.Globalization;
using System.Text.Json;
using TechForge.Core;
using TechForge.Diagnostics;

namespace TechForge.Workbench;

// Keep the existing Workbench wire contract while sharing native acquisition with Center.
internal sealed class SharedDiagnosticCollector(DiagnosticEngine engine, IDiagnosticCollector supplementary) : IDiagnosticCollector, IPermitDiagnosticCollector
{
    private (Guid Case, Guid Session, Guid Snapshot, Dictionary<Guid, (string Interface, string NativeStatus)> Disks)? inventory;

    public DiagnosticPrivilege GetExecutionPrivilege() => supplementary.GetExecutionPrivilege();

    public Task<JsonElement> CollectAsync(string capability, CancellationToken token) =>
        ExecuteAsync(DiagnosticRegistry.Available.Single(x => x.Id == capability), null, token);

    public Task<JsonElement> CollectAsync(DiagnosticPermit permit, CancellationToken token) =>
        CollectAsync(permit, null, token);

    internal async Task<JsonElement> CollectAsync(DiagnosticPermit permit, IProgress<TechForge.Diagnostics.DiagnosticResult>? thermalProgress, CancellationToken token)
    {
        var operation = DiagnosticRegistry.Require(permit.Operation);
        var component = permit.Operation.Component;
        if (component is not null && (inventory is not { } current || current.Case != permit.CaseId ||
            current.Session != permit.SessionId || current.Snapshot != component.InventoryExecutionId ||
            !current.Disks.ContainsKey(component.ComponentId)))
            return DiagnosticRunner.Empty;
        if (operation.Id == "storage") inventory = null;
        string? directUnavailable = null;
        if (operation.Id == "storage.smart.read" && component is not null && inventory is { } known)
        {
            var disk = known.Disks[component.ComponentId];
            directUnavailable = disk.NativeStatus == "Unsupported" ? "Trasporto SMART non supportato." :
                disk.Interface == "SATA" && GetExecutionPrivilege() != DiagnosticPrivilege.Elevated
                    ? "SMART ATA richiede privilegi amministrativi. È disponibile la lettura Windows." : null;
        }
        var output = await ExecuteAsync(operation, component, token, directUnavailable, thermalProgress, permit.Operation.Parameters);
        if (operation.Id == "storage" && output.TryGetProperty("PhysicalDisks", out var disks))
            inventory = (permit.CaseId, permit.SessionId,
                Guid.Parse(output.GetProperty("Acquisition")[0].GetProperty("ExecutionId").GetString()!),
                disks.EnumerateArray().ToDictionary(d => Guid.Parse(d.GetProperty("Id").GetString()!),
                    d => (d.GetProperty("Interface").GetString()!, d.GetProperty("NativeQueryStatus").GetString()!)));
        return output;
    }

    private async Task<JsonElement> ExecuteAsync(DiagnosticCapability operation, DiagnosticComponentReference? component, CancellationToken token,
        string? directUnavailable = null, IProgress<TechForge.Diagnostics.DiagnosticResult>? thermalProgress = null, JsonElement? configuredInput = null)
    {
        if (operation.EngineOperationId == operation.Id && component is null)
            return await supplementary.CollectAsync(operation.Id, token);

        var monitoring = operation.SideEffects is "BoundedMonitoring" or "ContinuousMonitoring";
        var parameters = operation.IsConfiguredVerification ? configuredInput ?? throw new ArgumentException("Exact verification plan required.") : operation.IsContinuousMonitoring
            ? DiagnosticJson.Element(new { accessProfile = "Standard", sensorType = "Temperature", intervalMilliseconds = 1000 }) : monitoring
            ? DiagnosticJson.Element(new { accessProfile = "Standard", sensorType = "Temperature", intervalMilliseconds = 1000, durationSeconds = 5, maxSamples = 5 })
            : component is null ? DiagnosticRunner.Empty : DiagnosticJson.Element(new { diskId = component.ComponentId.ToString("D") });
        // The runner reaches this adapter only after the Workbench has approved the exact wire operation.
        var engineOperation = directUnavailable is null ? operation.EngineOperationId : "storage.inspect";
        var grant = monitoring || operation.IsConfiguredVerification || engineOperation is "storage.smart.read" or MemoryPatternTool.Id ? engine.ApproveOperation(engineOperation, parameters) : null;
        var progress = monitoring || operation.IsConfiguredVerification ? thermalProgress : null;
        var result = await engine.ExecuteAsync(engineOperation, parameters, grant, progress, token);
        progress?.Report(result);
        if (!operation.PreservesPartialEvidence) token.ThrowIfCancellationRequested();
        if (result.State is not (CompletionState.Completed or CompletionState.Partial) &&
            !(operation.PreservesPartialEvidence && (result.Sensors.Count > 0 || result.Verification is not null)))
            return DiagnosticRunner.Empty;

        var tables = new Dictionary<string, List<Dictionary<string, string>>>();
        var truncated = false;
        void Add(string table, Dictionary<string, string> row)
        {
            if (!tables.TryGetValue(table, out var rows))
                tables[table] = rows = [];
            if (rows.Count == 24)
            {
                truncated = true;
                return;
            }
            rows.Add(row);
            if (JsonSerializer.SerializeToUtf8Bytes(tables).Length > operation.MaximumOutputBytes)
            {
                rows.RemoveAt(rows.Count - 1);
                truncated = true;
            }
        }

        Add("Acquisition", new() { ["ExecutionId"] = result.ExecutionId.ToString(), ["State"] = result.State.ToString(),
            ["TransportTruncated"] = "false", ["Errors"] = result.Errors.Count.ToString(CultureInfo.InvariantCulture),
            ["Source"] = Bounded(string.Join(", ", result.Sources)) });
        if (result.Verification is { } verification)
        {
            Add("Verification", new() { ["RequestId"] = verification.RequestId.ToString("D"), ["State"] = verification.State,
                ["Backend"] = verification.Backend, ["RequestedBytes"] = verification.RequestedBytes.ToString(CultureInfo.InvariantCulture),
                ["AllocatedBytes"] = verification.AllocatedBytes.ToString(CultureInfo.InvariantCulture), ["ComparedBytes"] = verification.ComparedBytes.ToString(CultureInfo.InvariantCulture),
                ["CompletedPasses"] = verification.CompletedPasses.ToString(CultureInfo.InvariantCulture), ["CompletedOperations"] = verification.CompletedOperations.ToString(CultureInfo.InvariantCulture),
                ["Mismatches"] = verification.Mismatches.ToString(CultureInfo.InvariantCulture), ["FirstMismatchByteOffset"] = verification.FirstMismatchByteOffset?.ToString(CultureInfo.InvariantCulture) ?? "",
                ["NonPaged"] = verification.NonPaged ? "true" : "false", ["Phase"] = verification.Phase,
                ["Cleanup"] = verification.Cleanup, ["UnavailableReason"] = verification.UnavailableReason ?? "" });
        }
        else if (result.Storage is { } storage)
        {
            foreach (var disk in storage.Disks)
            {
                Add("PhysicalDisks", new() { ["Id"] = disk.Id, ["Model"] = Bounded(disk.Model),
                    ["CapacityBytes"] = Number(disk.CapacityBytes), ["MediaType"] = Bounded(disk.MediaType),
                    ["WindowsHealth"] = Bounded(disk.WindowsHealth), ["Firmware"] = Bounded(disk.Firmware),
                    ["Interface"] = Bounded(disk.Interface), ["NativeQueryStatus"] = Bounded(disk.NativeQueryStatus),
                    ["ContinuityId"] = disk.ContinuityId?.ToString("D") ?? "", ["IdentityStatus"] = disk.IdentityStatus });
                foreach (var partition in disk.Partitions)
                    Add("Partitions", new() { ["Id"] = partition.Id, ["DiskId"] = disk.Id,
                        ["SizeBytes"] = Number(partition.SizeBytes),
                        ["VolumeIds"] = Bounded(string.Join(", ", partition.Volumes.Select(v => v.Id))) });
            }
            foreach (var volume in storage.Volumes ?? storage.Disks.SelectMany(d => d.Partitions).SelectMany(p => p.Volumes).DistinctBy(v => v.Id))
                Add("Volumes", new() { ["Id"] = volume.Id, ["DriveLetter"] = Bounded(volume.DriveLetter),
                    ["FileSystem"] = Bounded(volume.FileSystem), ["CapacityBytes"] = Number(volume.TotalBytes),
                    ["FreeBytes"] = Number(volume.AvailableBytes), ["UsedBytes"] = Number(volume.UsedBytes) });
            if (storage.Inspection is { } inspection)
            {
                Add("Smart", new() { ["Availability"] = inspection.ProtocolAvailability.ToString(),
                    ["Reason"] = Bounded(directUnavailable ?? inspection.ProtocolReason), ["ObservedAtUtc"] = inspection.ObservedAt.ToString("O"),
                    ["Source"] = Bounded(inspection.Backend) });
                foreach (var finding in inspection.Findings.OrderByDescending(f => f.Severity))
                    Add("Findings", new() { ["Id"] = finding.Id, ["Severity"] = finding.Severity.ToString(),
                        ["Explanation"] = Bounded(finding.Explanation), ["Source"] = Bounded(finding.Source) });
                foreach (var field in inspection.Fields)
                    Add("StorageObservations", new() { ["Label"] = Bounded(field.Label), ["Value"] = Bounded(field.Value),
                        ["Unit"] = Bounded(field.Unit), ["Availability"] = field.Availability.ToString(), ["Source"] = Bounded(field.Source) });
            }
            else Add("Smart", new() { ["Availability"] = "SMART non acquisito durante l'enumerazione." });
        }
        else if (monitoring)
        {
            foreach (var sensor in result.Statistics)
                Add("TemperatureSummary", new() { ["ComponentId"] = sensor.HardwareId, ["Sensor"] = Bounded(sensor.Label),
                    ["Unit"] = Bounded(sensor.Unit), ["Current"] = sensor.Current?.ToString(CultureInfo.InvariantCulture) ?? "",
                    ["Minimum"] = sensor.Minimum?.ToString(CultureInfo.InvariantCulture) ?? "",
                    ["Maximum"] = sensor.Maximum?.ToString(CultureInfo.InvariantCulture) ?? "",
                    ["ValidSamples"] = sensor.ValidSamples.ToString(CultureInfo.InvariantCulture),
                    ["MissingSamples"] = sensor.MissingSamples.ToString(CultureInfo.InvariantCulture) });
            if (result.Statistics.Count == 0)
                Add("TemperatureSummary", new() { ["Availability"] = "Nessuna temperatura disponibile nel profilo Standard." });
        }
        else
        {
            foreach (var node in result.Hardware)
            {
                var row = new Dictionary<string, string> { ["ComponentId"] = node.Id, ["Category"] = node.Kind.ToString(), ["Label"] = Bounded(node.Label) };
                foreach (var observation in result.Observations.Where(o => o.HardwareId == node.Id).Take(13))
                    row.TryAdd(observation.Label, Bounded(observation.Value?.ToString() ?? observation.Availability.ToString()));
                Add("Components", row);
            }
        }
        if (truncated)
            tables["Acquisition"][0]["TransportTruncated"] = "true";
        return JsonSerializer.SerializeToElement(tables);
    }

    private static string Number(ulong? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static string Bounded(string? value) => value is { Length: > 256 } ? value[..256] : value ?? "";
}
