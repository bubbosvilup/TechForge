using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using TechForge.Core;

namespace TechForge.Workbench;

public partial class MainWindow
{
    private bool workflowActive;
    private WorkflowWindow? workflowWindow;
    private CancellationTokenSource? workflowCancellation;
    private bool pauseWorkflow;
    private bool cancelWorkflow;

    private WorkflowScope? ActiveWorkflowScope(Guid target) =>
        client is { } hub && session is { Approved: true, CaseId: { } caseId } approved &&
        approved.ExpiresAt > DateTimeOffset.UtcNow && current is { IsArchived: false } item && item.Id == caseId
            ? new(target, caseId, hub.Authority) : null;

    private async void Workflows_Click(object sender, RoutedEventArgs e)
    {
        if (workflowWindow is { } opened) { opened.Activate(); return; }
        if (busy || localOperationPending || diagnostic is not null || verificationPending || verificationDiagnostic is not null || workflowActive || diagram.Sequence.Busy || diagram.Thermal.Busy || ActiveWorkflowScope(Guid.Empty) is null)
            return;
        var window = new WorkflowWindow { Owner = this };
        workflowWindow = window;
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechForge", "Workbench", "Workflows");
        FileStream? lease = null;
        try
        {
            var target = await WorkflowTargetIdentity.LoadAsync(root, CancellationToken.None);
            if (ActiveWorkflowScope(target) is not { } scope) return;
            lease = new FileStream(Path.Combine(root, "workflow-active.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var workflow = new DurableWorkflow(new FileWorkflowCheckpointStore(root));
            await workflow.RestoreAsync(scope);
            bool creatingNext = false;
            window.ConfigurationChanged += Render;
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closing += (_, args) =>
            {
                if (!workflowActive) return;
                args.Cancel = true;
                workflowCancellation?.Cancel();
            };
            window.Closed += (_, _) => closed.TrySetResult();
            Render();
            window.Show();
            await closed.Task;

            WorkflowOptions Options() => window.IsNotebook
                ? new(Notebook: new(window.NotebookBaselines.IsChecked == true, window.NotebookIntegrity.IsChecked == true,
                    window.NotebookIntegrity.IsChecked == true && window.NotebookRepair.IsChecked == true,
                    window.NotebookFilesystem.IsChecked == true, window.NotebookCleanup.IsChecked == true,
                    window.NotebookOptimize.IsChecked == true, window.NotebookStartup.IsChecked == true,
                    window.NotebookVisual.IsChecked == true, window.NotebookPower.IsChecked == true,
                    window.NotebookSlow.IsChecked == true))
                : window.IsPreparation
                ? new(Preparation: new(window.Updates.IsChecked == true, window.Drivers.IsChecked == true,
                    window.Reboot.IsChecked == true, window.Chrome.IsChecked == true, window.Reader.IsChecked == true,
                    window.Chrome.IsChecked == true && window.DefaultBrowser.IsChecked == true,
                    (PreparationOffice)window.Office.SelectedIndex,
                    window.Office.SelectedIndex == 2 && window.OfficeReviewed.IsChecked == true,
                    window.UpdateCycles.SelectedIndex + 1))
                : new(window.Scan.IsChecked == true, window.Verify.IsChecked == true);
            void Error(Exception ex)
            {
                model.Status = $"Procedura non disponibile ({ex.GetType().Name}). Riaprire per rileggere il checkpoint.";
                Render();
            }
            void Action(string label, Func<Task> action) => window.AddAction(label, action, Error);
            void CheckScope()
            {
                if (ActiveWorkflowScope(target) != scope || session is null)
                    throw new InvalidOperationException("Ricollegare lo stesso caso sullo stesso Workbench.");
            }
            void Render()
            {
                var state = creatingNext ? null : workflow.Current;
                var options = state?.Options ?? Options();
                var plan = workflow.Plan(options);
                string details = $"Caso {scope.CaseId:D} · Target locale {scope.TargetId:D}\n" +
                    string.Join("\n", plan.Steps.Select((step, index) =>
                        $"{index + 1}. {step.Label}" + (step.Optional ? " · facoltativo" : ""))) +
                    (plan.Id == NewPcPreparation.Id ? "\n\nAggiornamenti e installazioni richiedono connettività e verifica manuale. Provider automatici bloccati. Il riavvio richiede consenso a parte." : "") +
                    (options.Preparation is { Updates: true } prep ? $" Budget previsto: {prep.MaximumUpdateCycles} cicli aggiornamenti." : "") +
                    "\n\nOperazioni Windows: richiedono privilegi amministrativi e conferma per ciascun comando. Possono scrivere log." +
                    (state is null ? "" : "\n\n" + string.Join("\n", state.Receipts.Select(receipt =>
                        $"{receipt.AtUtc.ToLocalTime():dd/MM HH:mm} · {receipt.StepId} · {ReceiptLabel(receipt.State)} · {receipt.Reason}" +
                        (receipt.EvidenceId is { } evidence ? $" · Evidenza {evidence:D}" : ""))));
                if (state?.Options.Notebook is { } notebook)
                    details += (notebook.ReportedSlow ? "\n\nSintomo riferito: lentezza." : "\n\nSintomo non classificato.") +
                        "\n" + DescribeNotebookComparison(state);
                if (plan.Id == NotebookOptimization.Id)
                    details += "\n\nInventario e revisione storage obbligatori. Rivedi separatamente le evidenze SMART/NVMe disponibili nel caso. Riparazioni, pulizia e modifiche rimangono bloccate.";
                window.ShowMeasurementConditions(!workflowActive && workflow.Next is { } next && NotebookOptimization.IsBaseline(next));
                window.ShowState(plan.Label, state is null ? "Piano · seleziona i passi facoltativi" :
                    $"{WorkflowLabel(state.State)} · {state.Position}/{plan.Steps.Count}\n{workflow.Next?.Label}\n{state.Reason}", details, state is null);

                if (workflowActive)
                {
                    Action("Pausa dopo il passo", () => { pauseWorkflow = true; return Task.CompletedTask; });
                    Action("Interrompi", () => { cancelWorkflow = true; workflowCancellation?.Cancel(); return Task.CompletedTask; });
                    return;
                }
                if (state is null)
                {
                    Action("Salva e avvia procedura", async () =>
                    {
                        CheckScope();
                        await workflow.StartAsync(scope, Options(), replaceCompletedRun: creatingNext ? workflow.Current?.Id : null);
                        creatingNext = false;
                        Render();
                    });
                    if (creatingNext) Action("Torna al registro precedente", () => { creatingNext = false; Render(); return Task.CompletedTask; });
                    return;
                }
                if (state.Options.Notebook is not null &&
                    state.State is (WorkflowState.Ready or WorkflowState.WaitingAuthorization or WorkflowState.WaitingOperator) &&
                    workflow.Next?.Id is not ("confirm" or "inventory" or "storage") && HasWorkflowStorageWarning())
                {
                    Action("Concludi per criticità storage", async () =>
                    {
                        CheckScope();
                        await workflow.StopNotebookForStorageAsync(session!.Id);
                        Render();
                    });
                    return;
                }
                switch (state.State)
                {
                    case WorkflowState.WaitingOperator when workflow.Next is { Kind: WorkflowStepKind.ManualOptimization } optimization:
                        if (optimization.Operation != "notebook.repair.review")
                            Action(optimization.Operation == "notebook.reboot.review" ? "Dichiara nessun riavvio pendente" : "Registra revisione manuale", async () =>
                            { CheckScope(); await workflow.RecordManualOptimizationAsync(session!.Id, reportedDone: true); Render(); });
                        Action(optimization.Operation == "notebook.reboot.review" ? "Sospendi per verifica" : "Registra esito e azioni rimanenti", async () =>
                        { CheckScope(); await workflow.RecordManualOptimizationAsync(session!.Id, reportedDone: false); Render(); });
                        break;
                    case WorkflowState.WaitingOperator when workflow.Next is { Kind: WorkflowStepKind.ManualPreparation } manual:
                        if (manual.Operation != "prep.install.office" || state.Options.Preparation?.OfficeConfigurationReviewed == true)
                            Action(manual.Operation == "prep.update.pending-reboot" ? "Dichiara nessun riavvio pendente" : "Registra dichiarazione del tecnico", async () =>
                            {
                                CheckScope();
                                await workflow.RecordManualPreparationAsync(session!.Id, reportedDone: true);
                                Render();
                            });
                        Action(manual.Operation == "prep.update.pending-reboot" ? "Sospendi per riavvio o verifica" : "Lascia intervento da completare", async () =>
                        {
                            CheckScope();
                            await workflow.RecordManualPreparationAsync(session!.Id, reportedDone: false);
                            Render();
                        });
                        break;
                    case WorkflowState.WaitingOperator:
                        Action(workflow.Next?.Id == "storage-review" ? "Conferma spazio e riscontri" : "Confermo il controllo manuale", async () =>
                        { CheckScope(); await workflow.ConfirmOperatorAsync(session!.Id); Render(); });
                        if (workflow.Next?.Id == "storage-review")
                            Action("Blocca: spazio o riscontri non idonei", async () =>
                            {
                                CheckScope();
                                await workflow.MarkUnavailableAsync(session!.Id, "Spazio o evidenze storage insufficienti, dichiarati dal tecnico.");
                                Render();
                            });
                        break;
                    case WorkflowState.Ready:
                    case WorkflowState.WaitingAuthorization:
                        Action("Esegui passi disponibili", Dispatch);
                        if (workflow.Next?.Optional == true)
                            Action("Salta passo facoltativo", async () => { CheckScope(); await workflow.SkipAsync(session!.Id, "Passo facoltativo saltato."); Render(); });
                        break;
                    case WorkflowState.WaitingResume:
                    case WorkflowState.Paused:
                        Action("Riprendi", async () => { CheckScope(); await workflow.ResumeAsync(scope); Render(); });
                        break;
                    case WorkflowState.Unknown:
                        Action("Rivedi e chiudi con copertura incompleta", async () =>
                        {
                            CheckScope();
                            if (MessageBox.Show(window, "Il passo potrebbe essere stato eseguito. Chiudere con copertura incompleta senza ripeterlo?",
                                    "Revisione esito incerto", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                                return;
                            await workflow.SkipAsync(session!.Id, "Esito incerto rivisto dal tecnico; passo non ripetuto.");
                            Render();
                        });
                        break;
                }
                if (state.State is not (WorkflowState.Completed or WorkflowState.Incomplete or WorkflowState.Cancelled or WorkflowState.ManualRemaining or WorkflowState.Failed))
                    Action("Annulla procedura", async () => { CheckScope(); await workflow.CancelAsync(); Render(); });
                if (NewPcPreparation.CanReplace(state))
                    Action("Nuova procedura", () => { creatingNext = true; Render(); return Task.CompletedTask; });
                Action("Rivedi riepilogo per Hub", () => PublishWorkflowAsync(scope, state, window));
            }

            async Task Dispatch()
            {
                CheckScope();
                if (workflowActive || busy || localOperationPending || diagnostic is not null || verificationPending || verificationDiagnostic is not null || diagram.Sequence.Busy || diagram.Thermal.Busy ||
                    investigation is { Stage: not InvestigationStage.Ended }) return;
                if (pendingResults.Count != 0)
                {
                    model.Status = "Sincronizza prima i risultati diagnostici in attesa.";
                    return;
                }
                var measurementConditions = new NotebookConditions((NotebookPower)window.MeasurementPower.SelectedIndex,
                    window.SameConditions.IsChecked == true);
                window.MeasurementPower.SelectedIndex = 0;
                window.SameConditions.IsChecked = false;
                workflowActive = true;
                pauseWorkflow = cancelWorkflow = false;
                using var lifetime = new CancellationTokenSource();
                workflowCancellation = lifetime;
                UpdateActions();
                Render();
                try
                {
                    while (!lifetime.IsCancellationRequested && workflow.Current is { State: WorkflowState.Ready or WorkflowState.WaitingAuthorization } state &&
                        workflow.Next is { Kind: WorkflowStepKind.RegisteredOperation } step)
                    {
                        CheckScope();
                        if (state.Options.Notebook is not null && step.Id is not ("inventory" or "storage") && HasWorkflowStorageWarning())
                        {
                            await workflow.StopNotebookForStorageAsync(session!.Id);
                            break;
                        }
                        if (step.Operation?.StartsWith("windows.", StringComparison.Ordinal) == true &&
                            (!CanRunWindowsCommands() || HasWorkflowStorageWarning()))
                        {
                            string reason = HasWorkflowStorageWarning() ? "Criticità storage: comando sospeso." :
                                "Comando non disponibile: verificare i privilegi e l’esito di comandi precedenti.";
                            await workflow.MarkUnavailableAsync(session!.Id, reason);
                            model.Status = reason;
                            break;
                        }
                        if (state.State == WorkflowState.Ready) await workflow.AuthorizeAsync(lifetime.Token);
                        Render();
                        DiagnosticSubmission? result = null;
                        await ExecuteDiagnostics(null, explicitOperations: [DurableWorkflow.Resolve(step)], thermalCancellation: lifetime.Token,
                            sequenceResult: value => result = value,
                            workflowIntent: async (permit, ct) =>
                            {
                                CheckScope();
                                await workflow.RecordIntentAsync(scope, session!.Id, permit, ct);
                                Render();
                            });
                        if (result is not null && workflow.Current?.State == WorkflowState.Running)
                        {
                            bool saved = current?.Messages.Any(m => m.Id == result.PermitId &&
                                m.Source == $"Workbench:{session?.Id}" && m.ContentType == MessageContentType.DiagnosticResult) == true;
                            await workflow.RecordResultAsync(result, saved,
                                saved ? DescribeWorkflowEvidence(step.Operation, result) : "Risultato non confermato nel caso Hub.",
                                notebookConditions: NotebookOptimization.IsBaseline(step) ? measurementConditions : null);
                        }
                        else if (workflow.Current?.State == WorkflowState.Running)
                            await workflow.RestoreAsync(scope);
                        Render();
                        if (result is null || result.State != DiagnosticExecutionState.Completed || pauseWorkflow ||
                            workflow.Next is { } upcoming && NotebookOptimization.IsBaseline(upcoming)) break;
                    }

                    if (cancelWorkflow && workflow.Current?.State is WorkflowState.Ready or WorkflowState.WaitingAuthorization or WorkflowState.Unknown)
                        await workflow.CancelAsync();
                    else if (pauseWorkflow && workflow.Current?.State is WorkflowState.Ready or WorkflowState.WaitingAuthorization)
                        await workflow.PauseAsync();
                }
                finally
                {
                    if (workflow.Current?.State == WorkflowState.Running)
                    {
                        try { await workflow.RestoreAsync(scope); }
                        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
                        { model.Status = "Checkpoint di avvio conservato. Riaprire la procedura."; }
                    }
                    workflowCancellation = null;
                    workflowActive = false;
                    UpdateActions();
                    Render();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
        {
            model.Status = $"Procedura locale non disponibile ({ex.GetType().Name}). Dati esistenti conservati.";
        }
        finally
        {
            lease?.Dispose();
            workflowWindow = null;
        }
    }

    private static string DescribeWorkflowEvidence(string? operation, DiagnosticSubmission result)
    {
        const string prefix = "Osservazione Workbench non verificata.";
        if (operation == "drivers" && result.Output.TryGetProperty("DeviceErrors", out var devices))
        {
            if (devices.EnumerateArray().Any(row => row.TryGetProperty("Availability", out _)))
                return prefix + " Verifica dispositivi non disponibile.";
            var errors = devices.EnumerateArray().Count(row => row.TryGetProperty("ConfigManagerErrorCode", out _));
            return prefix + $" Dispositivi con errore riportati: {errors}. Copertura limitata.";
        }
        if (operation == "system" && result.Output.TryGetProperty("Components", out var components))
        {
            foreach (var row in components.EnumerateArray())
                if (row.TryGetProperty("Windows version", out var version) && version.GetString() is { } reported &&
                    reported.Length <= 32 && reported.All(c => char.IsAsciiDigit(c) || c == '.'))
                    return prefix + " Versione Windows riportata: " + reported + ".";
        }
        return prefix;
    }

    private bool HasWorkflowStorageWarning() =>
        diagram.Components.Any(c => c.IsStorage && c.Health == TechForge.Diagnostics.Center.ComponentHealth.Critical) ||
        current?.Messages.LastOrDefault(m => m.Source == $"Workbench:{session?.Id}" &&
            m.ContentType == MessageContentType.DiagnosticResult && DiagnosticCaseEvidence.Parse(m.Content)?.Operation == "storage") is { } storage &&
        HasUnhealthyDisk(storage.Content);

    private static bool HasUnhealthyDisk(string evidence)
    {
        using var document = System.Text.Json.JsonDocument.Parse(evidence);
        return document.RootElement.GetProperty("output").TryGetProperty("PhysicalDisks", out var disks) &&
            disks.EnumerateArray().Any(d => d.TryGetProperty("WindowsHealth", out var health) && health.GetString() == "Unhealthy");
    }

    private Task PublishWorkflowAsync(WorkflowScope scope, WorkflowCheckpoint state, Window owner)
    {
        if (ActiveWorkflowScope(scope.TargetId) != scope) return Task.CompletedTask;
        string text = $"Procedura {state.Id:D} · {state.DefinitionId} v{state.DefinitionVersion}\n" +
            $"Target {scope.TargetId:D} · Caso {scope.CaseId:D}\nStato {WorkflowLabel(state.State)} · Passi registrati {state.Position}\n{state.Reason}\n" +
            "Osservazioni Workbench non verificate. Riferimenti alle evidenze: " +
            string.Join(", ", state.Receipts.Select(x => x.EvidenceId).OfType<Guid>().Distinct()) +
            "\nRegistro: " + string.Join("; ", state.Receipts.Select(r => $"{r.StepId}: {ReceiptLabel(r.State)} ({r.Reason})"));
        if (state.Options.Notebook is not null) text += "\n" + DescribeNotebookComparison(state);
        if (MessageBox.Show(owner, text, "Salvare il riepilogo nel caso Hub?", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return Task.CompletedTask;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{state.Id:D}|{state.Revision}"));
        return RunAsync(async (hub, token) =>
        {
            if (ActiveWorkflowScope(scope.TargetId) != scope) return;
            await hub.SendAsync(new Guid(hash.AsSpan(0, 16)), text, token);
            Refresh(await hub.CaseAsync(token));
        });
    }

    private static string DescribeNotebookComparison(WorkflowCheckpoint state)
    {
        var before = state.Receipts.FirstOrDefault(x => x.StepId == NotebookOptimization.FirstBaseline)?.Baseline;
        var after = state.Receipts.FirstOrDefault(x => x.StepId == NotebookOptimization.LastBaseline)?.Baseline;
        var comparison = NotebookPerformance.Compare(before, after);
        string MetricLabel(BaselineMetric metric) => metric switch
        {
            BaselineMetric.CpuPercent => "CPU",
            BaselineMetric.AvailableMemoryMiB => "RAM disponibile",
            BaselineMetric.CommitPercent => "Memoria impegnata",
            _ => "Attività dischi"
        };
        string Value(double? number) => number?.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) ?? "N/D";
        string Metrics(BaselineDifference metric) =>
            $"{MetricLabel(metric.Metric)} ({metric.Unit}): {Value(metric.Before)} → {Value(metric.After)}" +
            (metric.Absolute is null ? " · differenza N/D" : $" · Δ {Value(metric.Absolute)}" +
                (metric.RelativePercent is { } relative ? $" ({Value(relative)}%)" : ""));
        return $"Prima/dopo · contatori aggregati Windows · letture non verificate\n{comparison.Limitation}\n" +
            string.Join("\n", comparison.Metrics.Select(Metrics));
    }

    private static string ReceiptLabel(WorkflowStepState state) => state switch
    {
        WorkflowStepState.Completed => "Eseguito",
        WorkflowStepState.Incomplete => "Copertura incompleta",
        WorkflowStepState.SafetyStopped => "Sospeso per sicurezza",
        WorkflowStepState.Skipped => "Saltato",
        WorkflowStepState.Failed => "Non riuscito",
        WorkflowStepState.Unavailable => "Non disponibile",
        WorkflowStepState.ManualPending => "Intervento manuale da completare",
        WorkflowStepState.ManualConfirmed => "Dichiarato dal tecnico · da verificare",
        WorkflowStepState.OperatorConfirmed => "Confermato dal tecnico",
        _ => "Esito incerto"
    };

    private static string WorkflowLabel(WorkflowState state) => state switch
    {
        WorkflowState.Ready => "Pronta",
        WorkflowState.WaitingAuthorization => "In attesa di autorizzazione",
        WorkflowState.Running => "In esecuzione",
        WorkflowState.Paused => "In pausa",
        WorkflowState.WaitingOperator => "In attesa del tecnico",
        WorkflowState.WaitingReboot => "In attesa di riavvio",
        WorkflowState.WaitingResume => "Ripresa disponibile",
        WorkflowState.Unknown => "Interrotta · esito incerto",
        WorkflowState.Completed => "Completata entro lo scopo verificato",
        WorkflowState.Failed => "Non riuscita",
        WorkflowState.ManualRemaining => "Completata con verifiche manuali rimanenti",
        WorkflowState.Incomplete => "Completata con copertura incompleta",
        WorkflowState.Cancelled => "Annullata",
        _ => "Pianificata"
    };
}
