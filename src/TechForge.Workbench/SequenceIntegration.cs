using System.Windows;
using TechForge.Core;
using TechForge.Diagnostics;
using TechForge.Diagnostics.Center;

namespace TechForge.Workbench;

public partial class MainWindow
{
    private async Task StartSequenceAsync()
    {
        if (busy || localOperationPending || diagnostic is not null || verificationPending || verificationDiagnostic is not null || workflowActive || diagram.Sequence.Busy || diagram.Thermal.Busy ||
            session is not { Approved: true, CaseId: { } caseId } approved ||
            current is not { IsArchived: false } || current.Id != caseId ||
            investigation is { Stage: not InvestigationStage.Ended }) return;

        if (MessageBox.Show(this, "Piano: identifica hardware e dischi, poi verifica i contatori Windows e valuta SMART/NVMe per ciascun disco. Quando disponibile: controllo DISM senza riparazione. Le operazioni richiedono permessi collegati al caso. Avviare?",
            "Analizza componenti", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        bool Valid() => !closing && client is not null && session is { Approved: true } active &&
            active.Id == approved.Id && active.ExpiresAt > DateTimeOffset.UtcNow &&
            current is { IsArchived: false } connected && connected.Id == caseId &&
            investigation is null or { Stage: InvestigationStage.Ended };
        await diagram.Sequence.RunAsync(new(approved.Id, caseId, approved.Id, approved.ExpiresAt), Valid,
            disk => diagram.StorageSnapshot == disk.Snapshot && diagram.DiskTransports.ContainsKey(disk.Id) && !diagram.AmbiguousDisks.Contains(disk.Id),
            () => diagram.StorageSnapshot is { } snapshot
                ? diagram.Components.Where(c => c.IsStorage && diagram.DiskTransports.ContainsKey(c.Id))
                    .Select(c => new SequenceDisk(snapshot, c.Id, c.Model,
                        diagram.DiskTransports[c.Id] is "NVMe" or "SATA", c.Health == ComponentHealth.Critical)).ToArray()
                : [], RunSequenceStepAsync, includeWindowsIntegrity: CanRunWindowsCommands());
    }

    private async Task<SequenceOutcome> RunSequenceStepAsync(SequenceStep step, CancellationToken token)
    {
        string operation = step.Operation switch
        {
            SequenceOperation.Inventory => "system",
            SequenceOperation.StorageInventory => "storage",
            SequenceOperation.Inspect => "storage.inspect",
            SequenceOperation.Smart => "storage.smart.read",
            SequenceOperation.Interpret => "storage.health.analyze",
            SequenceOperation.WindowsIntegrity => "windows.dism.check",
            _ => "temperature"
        };
        var component = step.Disk is { } disk
            ? new DiagnosticComponentReference(disk.Snapshot, Guid.Parse(disk.Id)) : null;
        var selection = new DiagnosticSelection(operation, 1, DiagnosticRunner.Empty, component);
        DiagnosticSubmission? result = null;
        await ExecuteDiagnostics(null, explicitOperations: [selection], thermalCancellation: token,
            sequenceResult: submission => result = submission);
        if (result is null)
            return new(token.IsCancellationRequested ? SequenceState.Cancelled : SequenceState.Skipped,
                "Operazione non eseguita: consenso, permesso o connessione non disponibili.");
        var state = result.State switch
        {
            DiagnosticExecutionState.Completed => SequenceState.Completed,
            DiagnosticExecutionState.Cancelled => SequenceState.Cancelled,
            DiagnosticExecutionState.Unavailable => SequenceState.Unavailable,
            _ => SequenceState.Failed
        };
        if (result.Output.TryGetProperty("Acquisition", out var acquisition) && acquisition.GetArrayLength() > 0 &&
            acquisition[0].TryGetProperty("State", out var coverage) && coverage.GetString() == "Partial")
            state = SequenceState.Incomplete;
        if (state == SequenceState.Completed && step.Operation == SequenceOperation.Smart &&
            result.Output.TryGetProperty("Smart", out var smart) && smart.GetArrayLength() > 0 &&
            smart[0].TryGetProperty("Availability", out var availability) && availability.GetString() != "Available")
            state = SequenceState.Incomplete;
        if (state == SequenceState.Completed && step.Operation == SequenceOperation.Temperature &&
            (!result.Output.TryGetProperty("TemperatureSummary", out var temperatures) ||
             !temperatures.EnumerateArray().Any(row => row.TryGetProperty("ValidSamples", out var samples) &&
                int.TryParse(samples.GetString(), out int count) && count > 0)))
            state = SequenceState.Unavailable;
        if (step.Operation == SequenceOperation.WindowsIntegrity)
        {
            if (!result.Output.TryGetProperty("CommandSummary", out var command))
                return new(state == SequenceState.Completed ? SequenceState.Incomplete : state, "Riepilogo comando non salvato.");
            var interpretation = command[0].GetProperty("Interpretation").GetString();
            return new(interpretation == "Unknown" && state == SequenceState.Completed ? SequenceState.Incomplete : state,
                "Riepilogo comando Windows non verificato.", result.PermitId);
        }
        var observed = component is not null ? diagram.Components.FirstOrDefault(c => c.Id == component.ComponentId.ToString("D")) : null;
        return new(state, observed?.Findings.LastOrDefault() ?? "Evidenza Workbench non verificata.", result.PermitId,
            observed?.Health == ComponentHealth.Critical);
    }

    private async void SaveSequenceSummary_Click(object sender, RoutedEventArgs e)
    {
        var sequence = diagram.Sequence;
        if (sequence.Busy || sequence.Context is not { } context || current is not { IsArchived: false } connected ||
            connected.Id != context.Case || session?.Id != context.Session || sequence.Entries.Count == 0) return;

        var evidence = sequence.Entries.Select(e => e.Outcome.Evidence).OfType<Guid>().Distinct().ToArray();
        var counts = string.Join(", ", sequence.Entries.GroupBy(e => e.Outcome.State)
            .Select(g => $"{ComponentTopology.SequenceLabel(g.Key)}: {g.Count()}"));
        var text = $"Analisi componenti {sequence.ExecutionId:D}\nOsservazioni Workbench non verificate. Copertura parziale.\n" +
            $"Passi registrati: {sequence.Entries.Count}/{sequence.Total}. {counts}.\n" +
            $"Riferimenti alle operazioni: {string.Join(", ", evidence)}";
        if (MessageBox.Show(this, text + "\n\nSalvare questo riepilogo nel caso corrente?", "Riepilogo diagnostico",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await RunAsync(async (hub, token) =>
        {
            if (current?.Id != context.Case || session is not { Approved: true } active || active.Id != context.Session || active.ExpiresAt <= DateTimeOffset.UtcNow)
                return;
            await hub.SendAsync(sequence.ExecutionId, text, token);
            Refresh(await hub.CaseAsync(token));
        });
    }
}
