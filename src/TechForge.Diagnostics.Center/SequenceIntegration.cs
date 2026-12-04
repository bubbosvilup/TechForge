using CommunityToolkit.Mvvm.Input;

namespace TechForge.Diagnostics.Center;

public sealed partial class DiagnosticCenterViewModel
{
    private readonly Guid _sequenceTarget = Guid.NewGuid();

    [RelayCommand]
    public async Task StartSequenceAsync()
    {
        if (!CanStart() || Thermal.Busy) return;
        if (!_interaction.ConfirmMonitoring("Piano: identifica hardware e dischi, poi verifica i contatori Windows e valuta SMART/NVMe per ciascun disco. Le letture dirette e le temperature richiedono conferma. Avviare?"))
            return;
        await Sequence.RunAsync(new(_sequenceTarget, null, null),
            () => AccessProfile != HardwareAccessProfile.Professional,
            disk => Storage?.SequenceSnapshot == disk.Snapshot && Storage.Disks.Any(d => d.Id == disk.Id && d.IdentityStatus != "Ambiguous"),
            () => Storage?.SequenceSnapshot is { } snapshot
                ? Storage.Disks.Select(d => new SequenceDisk(snapshot, d.Id, d.Model, Storage.CanRunDirect(d),
                    Storage.ComponentSummaries.Any(c => c.Id == d.Id && c.Health == ComponentHealth.Critical))).ToArray()
                : [],
            RunSequenceStepAsync);
    }

    private async Task<SequenceOutcome> RunSequenceStepAsync(SequenceStep step, CancellationToken token)
    {
        var input = DiagnosticJson.Element(new { });
        DiagnosticResult result;
        if (step.Operation == SequenceOperation.Inventory)
        {
            result = await _engine.ExecuteAsync("hardware.inventory", input, cancellationToken: token);
            Apply(result);
        }
        else if (step.Operation == SequenceOperation.Temperature)
        {
            const string tool = "hardware.sensors.monitor";
            input = DiagnosticJson.Element(new { sensorType = "Temperature", intervalMilliseconds = 1000, durationSeconds = 5, maxSamples = 5 });
            Sequence.Waiting();
            if (!_interaction.ConfirmMonitoring("Letture Standard delle temperature disponibili: massimo 5 campioni in 5 secondi. Procedere?"))
                return new(SequenceState.Skipped, "Consenso negato.");
            token.ThrowIfCancellationRequested();
            Sequence.Executing();
            result = await _engine.ExecuteAsync(tool, input, _engine.ApproveMonitoring(tool, input), cancellationToken: token);
        }
        else if (Storage is not { } storage)
            return new(SequenceState.Unavailable, "Workspace storage non disponibile.");
        else if (step.Operation == SequenceOperation.StorageInventory)
        {
            result = await storage.EnumerateForSequenceAsync(token);
            RefreshPresentation();
        }
        else if (step.Disk is { } disk)
        {
            var tool = step.Operation switch
            {
                SequenceOperation.Inspect => "storage.inspect",
                SequenceOperation.Smart => "storage.smart.read",
                _ => "storage.health.analyze"
            };
            MonitoringApproval? approval = null;
            if (step.Operation == SequenceOperation.Smart)
            {
                Sequence.Waiting();
                if (!_interaction.ConfirmStorageAccess($"Disco {disk.Label} ({disk.Id}). Lettura SMART/NVMe esatta, possibile risveglio. Procedere?"))
                    return new(SequenceState.Skipped, "Consenso negato.");
                token.ThrowIfCancellationRequested();
                approval = _engine.ApproveOperation(tool, DiagnosticJson.Element(new { diskId = disk.Id }));
                Sequence.Executing();
            }
            result = await storage.ReadForSequenceAsync(tool, disk.Id, approval, token);
            RefreshPresentation();
        }
        else return new(SequenceState.Unavailable, "Componente assente.");

        var state = result.State switch
        {
            CompletionState.Completed => SequenceState.Completed,
            CompletionState.Partial => SequenceState.Incomplete,
            CompletionState.Cancelled => SequenceState.Cancelled,
            CompletionState.Rejected => SequenceState.Unavailable,
            _ => SequenceState.Failed
        };
        if (state == SequenceState.Completed && (step.Operation == SequenceOperation.Temperature &&
            !result.Sensors.Any(s => s.Availability == MeasurementAvailability.Available) ||
            step.Operation == SequenceOperation.Smart && result.Storage?.Inspection?.ProtocolAvailability != MeasurementAvailability.Available))
            state = SequenceState.Incomplete;
        var inspection = result.Storage?.Inspection;
        return new(state, inspection?.Findings.FirstOrDefault()?.Explanation ?? result.Errors.FirstOrDefault() ?? "",
            result.ExecutionId, inspection?.OverallHealth == StorageHealth.Critical);
    }
}
