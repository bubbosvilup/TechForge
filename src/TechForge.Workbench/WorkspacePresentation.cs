using System.Windows;
using TechForge.Diagnostics.Center;

namespace TechForge.Workbench;

public partial class MainWindow
{
    private bool? compactWorkspace;
    private async void WorkspaceInventory_Click(object sender, RoutedEventArgs e) =>
        await ExecuteDiagnostics(null, explicitOperations: [new("system", 1, DiagnosticRunner.Empty), new("storage", 1, DiagnosticRunner.Empty)]);
    private void ApplyWorkspaceWidth()
    {
        bool compact = ActualWidth < 1200;
        if (compactWorkspace == compact) return;
        compactWorkspace = compact;
        WorkspaceShell.ColumnDefinitions[0].Width = new GridLength(compact ? 176 : 216);
        WorkspaceShell.ColumnDefinitions[4].Width = new GridLength(compact ? 300 : 364);
    }

    // These controls reuse the existing case/session-bound execution path.
    // Opening the workspace, selecting a tab or selecting a component never collects data.
    private async void WorkspaceMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (!model.CanStartMonitoring || diagram.Sequence.Busy || diagram.Thermal.Busy) return;
        diagram.Thermal.Show(true);
        await diagram.Thermal.StartAsync();
    }

    private void WorkspaceStopMonitor_Click(object sender, RoutedEventArgs e) => diagram.Thermal.Stop();
    private void WorkspaceThermalOverlay_Click(object sender, RoutedEventArgs e) =>
        diagram.Thermal.Show(!diagram.Thermal.IsVisible);
    private async void WorkspaceSequence_Click(object sender, RoutedEventArgs e) => await StartSequenceAsync();
    private async void WorkspaceMemoryCheck_Click(object sender, RoutedEventArgs e) =>
        await ExecuteDiagnostics(null, explicitOperations: [new("memory.pattern", 1, DiagnosticRunner.Empty)]);
    private async void WorkspaceConfiguredVerification_Click(object sender, RoutedEventArgs e)
    {
        if (!model.CanRunVerification || sender is not System.Windows.Controls.Button { Tag: string kind }) return;
        var dialog = new HardwareVerificationWindow(kind == "Memory") { Owner = this };
        if (!ShowReview(dialog) || dialog.Selection is not { } operation) return;
        var caseId = current?.Id; var sessionId = session?.Id;
        bool observed = false;
        model.VerificationStatus = "Piano configurato · nessuna prova ancora avviata.";
        var progress = new Progress<TechForge.Diagnostics.DiagnosticResult>(result =>
        {
            if (current?.Id != caseId || session?.Id != sessionId) return;
            observed = true;
            if (result.Verification is not { } value)
            { model.VerificationStatus = "Verifica non completata · nessun riepilogo del processo disponibile."; return; }
            model.VerificationStatus = DescribeVerification(value);
        });
        await ExecuteDiagnostics(null, explicitOperations: [operation], thermalProgress: progress);
        if (!observed && current?.Id == caseId && session?.Id == sessionId)
            model.VerificationStatus = "Nessuna prova avviata o nessun riepilogo ricevuto · controlla lo stato della lavorazione.";
    }
    private static string DescribeVerification(TechForge.Core.VerificationSnapshot value)
    {
        string state = value.State switch { "Running" => "In corso", "Completed" => "Piano terminato", "Cancelled" => "Interrotta", "TimedOut" => "Limite raggiunto", "Unavailable" => "Non disponibile", _ => "Non completata" };
        if (value.State == "Completed" && value.Mismatches > 0) state = "Prova fermata al primo errore di confronto";
        string phase = value.Phase switch
        {
            "Starting" => "Preparazione", "SolidAndCheckerboard" => "Pattern fissi e alternati", "AddressPattern" => "Pattern di indirizzo",
            "DeterministicRandomAndInverse" => "Dati pseudo-casuali e inversi", "MarchAscendingAndDescending" => "Sequenze March avanti e indietro",
            "WalkingOne" => "Bit a uno mobile", "WalkingZero" => "Bit a zero mobile", "Retention" => "Ritenzione finale",
            "KnownVectors" or "KnownVectorsStopped" => "Calcoli a risultato noto", "PlannedPatternsCompleted" => "Operazioni previste terminate",
            "MismatchObserved" or "RetentionMismatchObserved" => "Differenza rilevata: causa da verificare", "Interrupted" => "Arresto richiesto",
            "NotStarted" => "Prova non avviata", _ => "Prova incompleta"
        };
        string reason = value.UnavailableReason switch
        {
            "LockMemoryPrivilegeUnavailable" => "Diritto AWE non disponibile; nessun passaggio alla memoria virtuale.",
            "InsufficientMemory" => "Memoria disponibile insufficiente con la riserva prevista per Windows.",
            "WorkerUnavailable" => "Processo diagnostico non presente nell’app.", "NativeAllocationUnavailable" => "Windows non ha concesso l’allocazione richiesta.",
            "ProtocolRejected" => "Riepilogo del processo rifiutato perché incoerente.", "WorkerExitedWithoutAcceptedResult" => "Processo terminato senza un riepilogo valido.",
            "WorkerFailure" => "Errore nel processo diagnostico.", _ => ""
        };
        string coverage = value.Backend == "Compute" ? $"verifiche di calcolo {value.CompletedOperations:N0}" :
            $"allocati {value.AllocatedBytes / 1048576:N0}/{value.RequestedBytes / 1048576:N0} MiB · confrontati {value.ComparedBytes / 1048576:N0} MiB · passate {value.CompletedPasses} · operazioni {value.CompletedOperations:N0}";
        return $"{state} · {phase}\n{coverage} · differenze {value.Mismatches}\n{reason}".TrimEnd();
    }
    private void WorkspaceStopVerification_Click(object sender, RoutedEventArgs e) => verificationDiagnostic?.Cancel();
    private void WorkspacePauseSequence_Click(object sender, RoutedEventArgs e) => diagram.Sequence.Pause();
    private void WorkspaceResumeSequence_Click(object sender, RoutedEventArgs e) => diagram.Sequence.Resume();
    private void WorkspaceStopSequence_Click(object sender, RoutedEventArgs e) => diagram.Sequence.Stop();

    private void RefreshWorkspaceEvidence()
    {
        var thermal = diagram.Thermal;
        WorkspaceThermalChart.Show(thermal.Series.Take(8)
            .Select((series, index) => (series, ThermalChart.Color(index))).ToArray(), thermal.IntervalSeconds);
        WorkspaceSensorLegend.ItemsSource = thermal.Series.Select(series =>
            $"{series.Statistics.Label} · {ThermalSeries.Format(thermal.IsCurrent(series.Reading) ? series.Reading?.Value : null)} · " +
            $"{thermal.Availability(series)} · {series.Range} · {series.Reading?.Source}").ToArray();

        var sequence = diagram.Sequence;
        WorkspaceSequenceStatus.Text = sequence.ExecutionId == Guid.Empty
            ? "Nessuna analisi avviata. Ogni operazione segue il consenso locale e i permessi del caso."
            : $"{ComponentTopology.SequenceLabel(sequence.State)} · {sequence.Entries.Count}/{sequence.Total} operazioni";
        WorkspaceSequenceLog.Text = sequence.Entries.Count == 0
            ? "Nessuna operazione registrata. La cronologia originale del caso resta nella chat."
            : string.Join("\n\n", sequence.Entries.Select(entry =>
                $"{entry.Finished.ToLocalTime():HH:mm:ss} · {entry.Step.Label} · {entry.Step.Disk?.Label}\n" +
                $"{ComponentTopology.SequenceLabel(entry.Outcome.State)} · {entry.Outcome.Reason}\n" +
                $"Riferimento evidenza: {entry.Outcome.Evidence}"));
    }
}
