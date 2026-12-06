using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using TechForge.Core;
using TechForge.Diagnostics.Center;

namespace TechForge.Workbench;

public partial class MainWindow : Window
{
    private readonly WorkbenchViewModel model = new();
    private readonly IScreenCapture screens = new Screenshot();
    private DiagnosticRunner? runner;
    private SharedDiagnosticCollector? collector;
    private Guid? runnerSession;
    private readonly List<(DiagnosticPermit Permit, DiagnosticSubmission Result)> pendingResults = [];
    private HubClient? client;
    private HubConnectionProfile? connectionProfile;
    private SessionInfo? session;
    private CaseInfo? current;
    private DiagnosticProposal? proposal;
    private readonly ConnectedDiagram diagram = new();
    private bool updatingDiagram;
    private DiagnosticInvestigation? investigation;
    private Guid? locallyGrantedInvestigation;
    private Guid? promptedReview;
    private Guid? pendingInvestigationAnswer;
    private Guid? attemptedProposal;
    private CancellationTokenSource? connection;
    private CancellationTokenSource? watch;
    private CancellationTokenSource? diagnostic, verificationDiagnostic;
    private Window? openReview;
    private (Guid Id, string Text)? pendingMessage;
    private (Guid Id, byte[] Bytes)? pendingScreenshot;
    private bool busy, closing, localOperationPending, verificationPending;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = model;
        DiagramWorkspace.DataContext = diagram;
        SizeChanged += (_, _) => ApplyWorkspaceWidth();
        diagram.StartSequence = StartSequenceAsync;
        diagram.Sequence.Changed += UpdateActions;
        diagram.Sequence.Changed += RefreshWorkspaceEvidence;
        diagram.Thermal.PropertyChanged += (_, _) => { RefreshWorkspaceEvidence(); UpdateActions(); };
        RefreshWorkspaceEvidence();
        diagram.Thermal.Collect = (_, progress, token) =>
        {
            if (session is not { Approved: true } approved || approved.ExpiresAt <= DateTimeOffset.UtcNow ||
                current is not { IsArchived: false } || current.Id != approved.CaseId)
            {
                diagram.Thermal.Status = "Autorizzazione richiesta";
                return Task.CompletedTask;
            }
            return ExecuteDiagnostics(null, explicitOperations: [new("temperature.live", 1, DiagnosticRunner.Empty)],
                thermalProgress: progress, thermalCancellation: token);
        };
        diagram.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(ConnectedDiagram.SelectedComponent) && !updatingDiagram &&
                session is { Approved: true } && current is not null && !busy && !localOperationPending && !verificationPending && diagnostic is null && verificationDiagnostic is null)
                await RunAsync((hub, token) => hub.AdvertiseAsync(AdvertisedOperations(), token));
        };
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        if (!model.CanPair)
            return;
        model.CanPair = false;
        try
        {
            connection = new();
            client = new HubClient(Endpoint.Text.Trim(), profile: connectionProfile);
            model.Status = "Connessione sicura al Hub…";
            session = await client.PairAsync(PairCode.Password, "TechForge Workbench", connection.Token);
            model.HasSession = true;
            ConnectWatch();
        }
        catch (Exception ex) when (IsOperationError(ex))
        {
            Reset();
            model.Status = Describe(ex);
        }
        finally { PairCode.Clear(); }
    }

    private void LoadProfile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Profilo Hub (*.json)|*.json", CheckFileExists = true };
        if (picker.ShowDialog(this) != true)
            return;
        try
        {
            using var stream = File.OpenRead(picker.FileName);
            if (stream.Length is < 2 or > 4096)
                throw new InvalidDataException("Dimensione profilo Hub non valida.");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var profile = HubConnectionProfile.Parse(bytes);
            if (MessageBox.Show(this, $"Verificare origine e impronta tramite un canale indipendente.\n\n{profile.DisplayName}\n{profile.Authority}\n{profile.CertificateSha256}",
                "Profilo Hub", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;
            connectionProfile = profile;
            Endpoint.Text = profile.Authority;
            model.Status = $"Profilo verificato · {profile.DisplayName}";
        }
        catch (Exception ex) when (IsOperationError(ex) || ex is UnauthorizedAccessException)
        {
            model.Status = "Impossibile leggere il profilo Hub. Controllare formato e accesso.";
        }
    }

    private void ClearProfile_Click(object sender, RoutedEventArgs e)
    {
        connectionProfile = null;
        model.Status = "Connessione con validazione HTTPS di Windows.";
    }

    private void Reconnect_Click(object sender, RoutedEventArgs e) => ConnectWatch();

    private async void ConnectWatch()
    {
        if (client is not { } hub || connection is not { } lifetime)
            return;
        watch?.Cancel();
        var watching = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        watch = watching;
        var token = watching.Token;
        try
        {
            while (true)
            {
                session = await hub.SessionAsync(token);
                token.ThrowIfCancellationRequested();
                if (session.Approved)
                    break;
                model.Status = $"In attesa di approvazione su Hub · caso {session.CaseId}";
                await Task.Delay(TimeSpan.FromSeconds(2), token);
            }

            while (!token.IsCancellationRequested)
            {
                if (session.ExpiresAt <= DateTimeOffset.UtcNow)
                    throw new HubClientException(HttpStatusCode.Unauthorized, "Sessione scaduta.");
                try
                {
                    await hub.AdvertiseAsync(AdvertisedOperations(), token);
                    Refresh(await hub.CaseAsync(token));
                    model.Status = $"Connesso · scadenza {session.ExpiresAt.ToLocalTime():HH:mm}";
                    await foreach (var update in hub.WatchAsync(token))
                    {
                        if (update.Type is "ready" or "changed")
                        {
                            Refresh(await hub.CaseAsync(token));
                            model.Streaming = "";
                            var nextProposal = await hub.ProposalAsync(token);
                            token.ThrowIfCancellationRequested();
                            ApplyProposal(nextProposal);
                            await SyncInvestigation(hub, token);
                        }
                        if (update.Progress is { } progress)
                        {
                            model.Streaming = progress.Text;
                            if (!string.IsNullOrWhiteSpace(progress.Stage))
                                model.Status = progress.Stage;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !token.IsCancellationRequested)
                {
                    DisconnectView();
                }
                token.ThrowIfCancellationRequested();
                DisconnectView();
                await Task.Delay(TimeSpan.FromSeconds(3), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsOperationError(ex))
        {
            if (!token.IsCancellationRequested)
            {
                if (ex is HubClientException { Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                    Reset();
                else
                    DisconnectView();
                model.Status = Describe(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(watch, watching))
                watch = null;
            watching.Dispose();
        }
    }

    private void Refresh(CaseInfo updated)
    {
        if (session?.CaseId != updated.Id || current is { } known && updated.Revision < known.Revision)
            return;
        if (current?.Revision != updated.Revision)
        {
            updatingDiagram = true;
            try { diagram.Load(updated.Messages, session!.Id); }
            finally { updatingDiagram = false; }
            model.Transcript.Clear();
            var summaries = DiagnosticCaseEvidence.Summaries(updated.Messages);
            foreach (var message in updated.Messages.OrderBy(x => x.Sequence))
                model.Transcript.Add(new TranscriptEntry(message, summaries.GetValueOrDefault(message.Id)));
            var previous = model.Images.ToDictionary(x => x.Id);
            model.Images.Clear();
            foreach (var attachment in updated.Attachments)
                model.Images.Add(previous.TryGetValue(attachment.Id, out var existing) ? existing : new ImageEntry(attachment));
        }
        if (updated.IsArchived)
        {
            diagram.Thermal.Stop();
            diagnostic?.Cancel();
            verificationDiagnostic?.Cancel();
        }
        current = updated;
        model.CaseTitle = $"{updated.Reference} {updated.Title}".Trim();
        UpdateActions();
    }

    private void DisconnectView()
    {
        if (verificationDiagnostic is not null)
            model.VerificationStatus = "Connessione interrotta · richiesto arresto della verifica. Risultato su Hub da verificare.";
        diagram.Sequence.Stop(interrupted: true);
        workflowCancellation?.Cancel();
        current = null;
        diagram.Load([], null);
        diagnostic?.Cancel();
        verificationDiagnostic?.Cancel();
        model.Streaming = "";
        locallyGrantedInvestigation = null;
        openReview?.Close();
        model.Status = "Connessione interrotta · riconnessione in corso";
        UpdateActions();
    }

    private void UpdateActions()
    {
        model.CanWrite = !busy && !workflowActive && !diagram.Sequence.Busy && current is { IsArchived: false };
        model.CanRunDiagnostics = model.CanWrite && !diagram.Thermal.Busy && diagnostic is null && !localOperationPending && !verificationPending && verificationDiagnostic is null;
        model.CanRunVerification = model.CanWrite && !verificationPending && verificationDiagnostic is null &&
            (!localOperationPending && diagnostic is null || diagram.Thermal.Busy);
        model.CanStartMonitoring = model.CanWrite && !diagram.Thermal.Busy && !localOperationPending && diagnostic is null;
        model.CanCancelVerification = verificationDiagnostic is not null;
        model.CanApproveProposal = model.CanRunDiagnostics && proposal is not null;
        model.CanStartInvestigation = model.CanRunDiagnostics && (investigation is null || investigation.Stage == InvestigationStage.Ended);
        model.CanManageInvestigation = current is { IsArchived: false } && investigation is { Stage: not InvestigationStage.Ended };
        model.CanAnswerInvestigation = model.CanWrite && investigation is { Stage: InvestigationStage.AwaitingTechnician }
            && investigation.SessionId == session?.Id;
        model.CanCancelAi = current is { Running: true };
        model.CanCancelDiagnostics = diagnostic is not null || verificationDiagnostic is not null;
    }

    private async Task RunAsync(Func<HubClient, CancellationToken, Task> action, bool sequence = false, bool workflow = false, bool monitoring = false)
    {
        if (busy || workflowActive && !workflow || diagram.Sequence.Busy && !sequence || client is not { } hub || current is null || connection is not { } lifetime)
            return;
        var token = lifetime.Token;
        if (!monitoring) busy = true;
        UpdateActions();
        try { await action(hub, token); }
        catch (Exception ex) when (IsOperationError(ex))
        {
            if (ReferenceEquals(hub, client))
                model.Status = Describe(ex);
            if (sequence)
            {
                if (ex is HubClientException { Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                    diagram.Sequence.Stop(interrupted: true);
                if (workflow) workflowCancellation?.Cancel();
                throw;
            }
        }
        finally
        {
            if (!monitoring) busy = false;
            _ = Dispatcher.BeginInvoke(new Action(EvaluateInvestigation));
            UpdateActions();
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async (hub, token) => { await SaveDraft(hub, token); Refresh(await hub.CaseAsync(token)); });

    private async Task<Guid?> SaveDraft(HubClient hub, CancellationToken token)
    {
        var text = model.Draft.Trim();
        if (text.Length == 0)
            return null;
        if (pendingMessage is not { } pending || pending.Text != text)
            pendingMessage = (Guid.NewGuid(), text);
        var message = await hub.SendAsync(pendingMessage.Value.Id, text, token);
        token.ThrowIfCancellationRequested();
        pendingMessage = null;
        model.Draft = "";
        return message.Id;
    }

    private async void Ask_Click(object sender, RoutedEventArgs e) => await Ask(false);
    private async void Retry_Click(object sender, RoutedEventArgs e) => await Ask(true);

    private Task Ask(bool retry) => RunAsync(async (hub, token) =>
    {
        var item = current!;
        var trigger = retry ? item.RetryTriggerId :
            await SaveDraft(hub, token) ?? item.Messages.LastOrDefault(x => x.Role == ChatRole.Technician && x.Kind != MessageKind.ImportedMessage)?.Id;
        if (trigger is null)
            throw new InvalidOperationException(retry ? "Nessuna richiesta da riprovare." : "Scrivere un messaggio per l'assistente.");
        await ReviewTurn(hub, token, trigger.Value, retry, null);
    });

    private async Task ReviewTurn(HubClient hub, CancellationToken token, Guid trigger, bool retry, Guid? investigationId,
        bool includeImages = true)
    {
        var item = current!;
        var images = includeImages ? model.Images.Where(x => x.Selected).ToArray() : [];
        if (images.Length > 8)
            throw new InvalidOperationException("Selezionare al massimo 8 immagini.");
        var review = await hub.PrepareAsync(trigger, images.Select(x => x.Id).ToArray(), retry, token, investigationId);
        if (review.CaseId != item.Id || !review.Images.ToHashSet().SetEquals(images.Select(x => x.Id)))
            throw new InvalidDataException("La revisione Hub non corrisponde alla richiesta.");
        var previews = new List<(string, byte[])>();
        foreach (var image in images)
            previews.Add((image.Name, await hub.ImageAsync(image.Id, token)));
        token.ThrowIfCancellationRequested();
        var dialog = new ReviewWindow(review, previews) { Owner = this };
        if (!ShowReview(dialog))
            return;
        await hub.ApproveAsync(review, dialog.Evidence, dialog.UserText, dialog.ImagesApproved, token);
        foreach (var image in images)
            image.Selected = false;
        model.Status = "Richiesta AI approvata.";
        Refresh(await hub.CaseAsync(token));
    }

    private async void StartInvestigation_Click(object sender, RoutedEventArgs e) => await RunAsync(async (hub, token) =>
    {
        var scope = model.Capabilities.Where(x => x.Selected).Select(x => new DiagnosticSelection(
            x.Capability.Id, x.Capability.Version, DiagnosticRunner.Empty)).ToArray();
        var options = new InvestigationOptionsWindow(scope) { Owner = this };
        if (!ShowReview(options))
            return;
        var objective = await SaveDraft(hub, token);
        if (objective is null)
            throw new InvalidOperationException("Scrivere l'obiettivo della nuova indagine.");
        var state = await hub.StartInvestigationAsync(new(objective.Value, options.Mode, options.Limits,
            options.Mode == InvestigationMode.Bounded ? scope : []), token);
        if (state.SessionId != session?.Id)
            throw new InvalidDataException("Indagine associata a un dispositivo inatteso.");
        if (state.Mode == InvestigationMode.Bounded)
            locallyGrantedInvestigation = state.Id;
        ApplyInvestigation(state);
        promptedReview = objective;
        await ReviewTurn(hub, token, objective.Value, false, state.Id);
    });

    private async void InvestigationAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action })
            return;
        if (action == "answer")
        {
            await RunAsync(async (hub, token) =>
            {
                var answer = await SaveDraft(hub, token);
                if (answer is not null)
                    pendingInvestigationAnswer = answer;
                if (pendingInvestigationAnswer is not { } saved)
                    throw new InvalidOperationException("Scrivere la risposta nel campo della conversazione.");
                ApplyInvestigation(await hub.AnswerInvestigationAsync(saved, token));
                pendingInvestigationAnswer = null;
            });
            return;
        }
        if (action == "review")
        {
            promptedReview = null;
            EvaluateInvestigation();
            return;
        }
        if (action is "revoke" or "pause" or "end")
        {
            locallyGrantedInvestigation = null;
            diagnostic?.Cancel();
            verificationDiagnostic?.Cancel();
        }
        if (client is not { } hub || connection is not { } lifetime)
            return;
        try
        {
            var updated = await hub.ChangeInvestigationAsync(action, lifetime.Token);
            if (action == "resume")
                promptedReview = null;
            ApplyInvestigation(updated);
            EvaluateInvestigation();
        }
        catch (Exception ex) when (IsOperationError(ex)) { if (ReferenceEquals(client, hub)) model.Status = Describe(ex); }
    }

    private async Task SyncInvestigation(HubClient hub, CancellationToken token)
    {
        var state = await hub.InvestigationAsync(token);
        token.ThrowIfCancellationRequested();
        ApplyInvestigation(state);
        EvaluateInvestigation();
    }

    private void ApplyInvestigation(DiagnosticInvestigation? state)
    {
        if (state?.Id != investigation?.Id || state?.Stage != InvestigationStage.AwaitingTechnician)
            pendingInvestigationAnswer = null;
        investigation = state;
        if (state is null)
            model.InvestigationText = "";
        else
        {
            var stage = state.Stage switch
            {
                InvestigationStage.Ready => "Pronta",
                InvestigationStage.Running => "Assistente in elaborazione",
                InvestigationStage.AwaitingOperations => "Proposta diagnostica",
                InvestigationStage.AwaitingResults => "Letture autorizzate in corso",
                InvestigationStage.AwaitingReview => "Risultati da revisionare",
                InvestigationStage.AwaitingTechnician => "In attesa della tua risposta",
                InvestigationStage.Paused => "In pausa",
                _ => "Terminata"
            };
            var grantEnd = session is { } device && device.ExpiresAt < state.ExpiresAtUtc ? device.ExpiresAt : state.ExpiresAtUtc;
            var grant = state.Id == locallyGrantedInvestigation && !state.ScopeRevoked &&
                state.Stage != InvestigationStage.Ended && state.ExpiresAtUtc > DateTimeOffset.UtcNow
                ? $" · Ambito autorizzato {string.Join(", ", state.Scope.Select(x => x.Id))} fino alle {grantEnd.ToLocalTime():HH:mm}"
                : "";
            model.InvestigationText = $"{stage} · turni {state.Rounds}/{state.Limits.Rounds} · letture {state.Executions}/{state.Limits.Executions}{grant}\n{state.Reason}".Trim();
            if (state.Stage is InvestigationStage.Paused or InvestigationStage.Ended)
                diagnostic?.Cancel();
                verificationDiagnostic?.Cancel();
        }
        UpdateActions();
    }

    private async void EvaluateInvestigation()
    {
        if (busy || current is null || investigation is not { } state || state.SessionId != session?.Id ||
            state.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            return;
        if (state.Stage == InvestigationStage.AwaitingOperations && state.Id == locallyGrantedInvestigation &&
            !state.ScopeRevoked && proposal is { } candidate && state.ProposalRunId == candidate.RunId &&
            attemptedProposal != candidate.RunId && candidate.Operations.All(x =>
                state.Scope.Any(y => x.Id == y.Id && x.Version == y.Version)))
        {
            attemptedProposal = candidate.RunId;
            await ExecuteDiagnostics(candidate, automatic: true);
        }
        else if (state.Stage is InvestigationStage.AwaitingReview or InvestigationStage.Ready &&
            state.PendingTrigger is { } trigger && promptedReview != trigger)
        {
            promptedReview = trigger;
            await RunAsync((hub, token) => ReviewTurn(hub, token, trigger, false, state.Id,
                includeImages: trigger == state.ObjectiveId));
        }
    }

    private async void CancelAi_Click(object sender, RoutedEventArgs e)
    {
        if (client is not { } hub || connection is not { } lifetime)
            return;
        try { await hub.CancelAiAsync(lifetime.Token); }
        catch (Exception ex) when (IsOperationError(ex)) { if (ReferenceEquals(client, hub)) model.Status = Describe(ex); }
    }

    private void ApplyProposal(DiagnosticProposal? value)
    {
        proposal = value;
        model.ProposalText = value is null ? "" : "Proposta AI · " +
            string.Join(" · ", value.Operations.Select(x => DiagnosticRegistry.Require(x).Description));
        UpdateActions();
    }

    private async void Diagnostics_Click(object sender, RoutedEventArgs e) => await ExecuteDiagnostics(null);

    private async void Proposal_Click(object sender, RoutedEventArgs e)
    {
        if (proposal is { } proposed)
            await ExecuteDiagnostics(proposed);
    }

    private DiagnosticComponentReference? SelectedDisk() =>
        diagram.StorageSnapshot is { } snapshot && diagram.SelectedComponent is { IsStorage: true } disk &&
            Guid.TryParse(disk.Id, out var diskId) ? new(snapshot, diskId) : null;

    private DiagnosticSelection[] AdvertisedOperations(DiagnosticComponentReference? planned = null) => DiagnosticRegistry.Available
        .Where(x => x.Command is null || CanRunWindowsCommands())
        .Select(x => new DiagnosticSelection(x.Id, x.Version, DiagnosticRunner.Empty))
        .Concat((planned ?? SelectedDisk()) is { } component ? DiagnosticRegistry.SelectedStorage.Select(x =>
            new DiagnosticSelection(x.Id, x.Version, DiagnosticRunner.Empty, component)) : [])
        .ToArray();

    private async void SelectedStorage_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedDisk() is { } component && sender is Button { Tag: string operation })
            await ExecuteDiagnostics(null, explicitOperations: [new(operation, 1, DiagnosticRunner.Empty, component)]);
        else
            model.Status = "Enumera lo storage e seleziona un disco.";
    }

    private async Task ExecuteDiagnostics(DiagnosticProposal? proposed, bool automatic = false, DiagnosticSelection[]? explicitOperations = null,
        IProgress<TechForge.Diagnostics.DiagnosticResult>? thermalProgress = null, CancellationToken thermalCancellation = default,
        Action<DiagnosticSubmission>? sequenceResult = null,
        Func<DiagnosticPermit, CancellationToken, Task>? workflowIntent = null)
    {
        bool configured = explicitOperations is [{ Id: "memory.verify" or "cpu.verify" }];
        bool continuous = explicitOperations is [{ Id: "temperature.live" }];
        if (configured ? verificationPending || verificationDiagnostic is not null || (localOperationPending || diagnostic is not null) && !diagram.Thermal.Busy :
            localOperationPending || diagnostic is not null || (verificationPending || verificationDiagnostic is not null) && !continuous)
        { model.Status = "Un’operazione locale incompatibile è già in preparazione o in corso."; return; }
        if (configured) verificationPending = true; else localOperationPending = true;
        UpdateActions();
        try
        {
            await RunAsync(async (hub, token) =>
            {
                if (session is not { Approved: true, CaseId: { } caseId } approved || current is not { IsArchived: false } || current.Id != caseId)
                    return;
                if (diagram.Thermal.Busy && !configured && !continuous)
                {
                    model.Status = "Ferma il monitoraggio continuo prima di avviare altre operazioni locali. La chat resta disponibile.";
                    return;
                }
                if (runnerSession != approved.Id)
                {
                    collector = new SharedDiagnosticCollector(TechForge.Diagnostics.WindowsDiagnosticComposition.Create().Engine,
                        new WindowsDiagnostics(new WmiDiagnosticSource()));
                    runner = new(collector);
                    runnerSession = approved.Id;
                }
                // The resource worker is isolated from passive monitoring, so temperatures can continue during a load test.
                var executionCollector = configured ? new SharedDiagnosticCollector(TechForge.Diagnostics.WindowsDiagnosticComposition.Create().Engine,
                    new WindowsDiagnostics(new WmiDiagnosticSource())) : collector!;
                var executionRunner = configured ? new DiagnosticRunner(executionCollector) : runner!;
                var operations = explicitOperations ?? proposed?.Operations ??
                    model.Capabilities.Where(x => x.Selected).Select(x =>
                        new DiagnosticSelection(x.Capability.Id, x.Capability.Version, DiagnosticRunner.Empty)).ToArray();
                var state = investigation is { } view && view.SessionId == approved.Id &&
                    view.Stage is InvestigationStage.Ready or InvestigationStage.AwaitingOperations ? view : null;
                if (sequenceResult is not null && state is not null) return;
                if (state?.Mode == InvestigationMode.Manual && proposed is not null)
                    operations = operations.Take(1).ToArray();
                var selected = operations.Select(DiagnosticRegistry.Require).ToArray();
                if (selected.Any(x => x.Command is not null) && (selected.Length != 1 || !CanRunWindowsCommands()))
                {
                    model.Status = "Comando non disponibile: selezionare una sola operazione e verificare i privilegi locali.";
                    return;
                }
                var plannedComponent = sequenceResult is null ? null : operations.Single().Component;
                var target = plannedComponent ?? SelectedDisk();
                if (operations.Any(x => x.Component is not null && (x.Component != target ||
                    x.Component.InventoryExecutionId != diagram.StorageSnapshot ||
                    !diagram.Components.Any(c => c.IsStorage && c.Id == x.Component.ComponentId.ToString("D")))))
                    throw new InvalidOperationException("La selezione del disco è cambiata. Richiedere una nuova proposta.");
                if (state?.Mode == InvestigationMode.Manual && selected.Length > 1)
                    throw new InvalidOperationException("In modalità manuale selezionare una sola lettura.");
                if (selected.Length == 0)
                    throw new InvalidOperationException("Selezionare almeno una capacità.");
                if (selected.Any(operation => operation.IsManualOnly) && (selected.Length != 1 || automatic || state is not null))
                    throw new InvalidOperationException("Avviare questa verifica da sola, manualmente e fuori da un’indagine in corso.");
                if (pendingResults.Count + selected.Length > 28)
                    throw new InvalidOperationException("Reinviare i risultati in attesa prima di avviare altre operazioni.");
                string? repeatReason = null;
                if (!automatic && state is not null && selected.Any(x => state.Executed.Contains(x.Id)))
                {
                    var reason = new RepeatDiagnosticWindow { Owner = this };
                    if (!ShowReview(reason))
                        return;
                    repeatReason = reason.Reason;
                }
                var requiresReview = !automatic || selected.Any(x => x.RequiresExactReview);
                var scope = string.Join("\n", selected.Select(x => x.Command is { } definition ? DescribeCommand(definition, approved.Id) : $"• {x.Description} ({x.Id} v{x.Version}, limite {x.TimeoutSeconds} s)"));
                foreach (var operation in operations.Where(operation => DiagnosticRegistry.Require(operation).IsConfiguredVerification))
                    scope += operation.Id == "memory.verify" ? DescribeMemoryPlan(TechForge.Core.MemoryVerificationPlan.Read(operation.Parameters)) :
                        $"\nCPU: {TechForge.Core.CpuVerificationPlan.Read(operation.Parameters).Workers} worker, {TechForge.Core.CpuVerificationPlan.Read(operation.Parameters).MaxSeconds} secondi.";
                if (target is not null && diagram.Components.FirstOrDefault(c => c.Id == target.ComponentId.ToString("D")) is { } disk)
                    scope += $"\nDisco: {disk.Model}";
                if (sequenceResult is not null) diagram.Sequence.Waiting();
                if (requiresReview && MessageBox.Show(this, $"Caso {model.CaseTitle}\n\nOperazioni locali con i diritti correnti. I risultati diagnostici saranno inviati a Hub. Per i comandi Windows il riepilogo richiede revisione separata.\n\n{scope}",
                    "Approvazione diagnostica", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                    return;

                if (selected.Any(x => x.IsConfiguredVerification))
                {
                    await SaveDraft(hub, token);
                    await hub.AdvertiseAsync(AdvertisedOperations(plannedComponent).Concat(operations).DistinctBy(operation => operation.Id).ToArray(), token);
                }
                else if (selected.Any(x => x.RequiresComponent || x.Command is not null))
                    await hub.AdvertiseAsync(AdvertisedOperations(plannedComponent), token);
                if (thermalCancellation.IsCancellationRequested) return;
                if (sequenceResult is not null) diagram.Sequence.Executing();
                var permits = await hub.ApproveDiagnosticsAsync(operations, proposed?.RunId, token, state?.Id, requiresReview, repeatReason);
                if (proposed is not null) ApplyProposal(null);
                if (permits.Length != operations.Length || !permits.Zip(operations).All(pair => pair.First.Operation.Matches(pair.Second)) ||
                    permits.Any(x => x.CaseId != caseId || x.SessionId != approved.Id || x.ProposalRunId != proposed?.RunId || x.InvestigationId != state?.Id ||
                        !selected.Contains(DiagnosticRegistry.Require(x.Operation))))
                    throw new InvalidDataException("Le operazioni restituite da Hub non corrispondono all'approvazione.");
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token, thermalCancellation);
                var remaining = approved.ExpiresAt - DateTimeOffset.UtcNow;
                if (remaining <= TimeSpan.Zero) return;
                cancel.CancelAfter(remaining);
                if (configured) verificationDiagnostic = cancel; else diagnostic = cancel;
                UpdateActions();
                try
                {
                    DiagnosticSubmission? sequenceSubmission = null;
                    foreach (var permit in permits)
                    {
                        token.ThrowIfCancellationRequested();
                        model.Status = $"Diagnostica · {DiagnosticRegistry.Require(permit.Operation).Description}";
                        if (!cancel.IsCancellationRequested)
                        {
                            if (state is null)
                                await hub.ClaimDiagnosticPermitAsync(permit.Id, token);
                            else
                                await hub.VerifyInvestigationPermitAsync(permit.Id, token);
                        }
                        if (workflowIntent is not null)
                        {
                            cancel.Token.ThrowIfCancellationRequested();
                            if (state is not null || session?.Id != approved.Id || current?.Id != caseId)
                                throw new InvalidOperationException("Contesto procedura cambiato.");
                            await workflowIntent(permit with { ClaimedAtUtc = DateTimeOffset.UtcNow }, cancel.Token);
                        }
                        var activeComponent = permit.Operation.Component is { } component ? diagram.Components.FirstOrDefault(c => c.Id == component.ComponentId.ToString("D")) : null;
                        if (activeComponent is not null) activeComponent.IsRunning = true;
                        DiagnosticSubmission result;
                        var scopedCollector = executionCollector;
                        try
                        {
                            result = await executionRunner.RunAsync(permit, caseId, approved.Id, true, cancel.Token,
                                thermalProgress is null && sequenceResult is null ? null : (request, ct) => scopedCollector.CollectAsync(request, thermalProgress, ct),
                                awaitBoundRelease: sequenceResult is not null,
                                command: (capability, ct) => RunReviewedCommandAsync(capability, cancel, ct));
                        }
                        finally { if (activeComponent is not null) activeComponent.IsRunning = false; }
                        token.ThrowIfCancellationRequested();
                        if (DiagnosticRegistry.Require(permit.Operation).Command is not null)
                        {
                            bool reviewed = result.Output.EnumerateObject().Any() && ReviewCommandResult();
                            lastCommandCapture = null;
                            token.ThrowIfCancellationRequested();
                            if (reviewed && session?.Id == approved.Id && current?.Id == caseId)
                                pendingResults.Add((permit, result));
                            else
                                result = result with { Output = DiagnosticRunner.Empty };
                        }
                        else pendingResults.Add((permit, result));
                        sequenceSubmission = result;
                    }
                    try { await SendPending(hub, token); }
                    catch
                    {
                        if (sequenceResult is not null) diagram.Sequence.Stop(interrupted: true);
                        throw;
                    }
                    if (sequenceSubmission is not null) sequenceResult?.Invoke(sequenceSubmission);
                }
                finally
                {
                    if (ReferenceEquals(verificationDiagnostic, cancel)) verificationDiagnostic = null;
                    if (ReferenceEquals(diagnostic, cancel)) diagnostic = null;
                    UpdateActions();
                }
            }, sequence: sequenceResult is not null, workflow: workflowIntent is not null,
                monitoring: explicitOperations?.Any(operation => operation.Id is "temperature.live" or "memory.verify" or "cpu.verify") == true);
        }
        finally { if (configured) verificationPending = false; else localOperationPending = false; UpdateActions(); }
    }

    private static string DescribeMemoryPlan(MemoryVerificationPlan plan) =>
        $"\nRAM: {plan.MemoryMiB:N0} MiB, {plan.Passes} passate, {plan.PatternSet}, {plan.Backend}, limite {plan.MaxSeconds} s, ritenzione {plan.RetentionSeconds} s. Nessuna riduzione o cambio backend automatico.";

    private async void Resubmit_Click(object sender, RoutedEventArgs e) => await RunAsync(SendPending);

    private async Task SendPending(HubClient hub, CancellationToken token)
    {
        var expired = pendingResults.RemoveAll(x => x.Permit.ExpiresAtUtc <= DateTimeOffset.UtcNow);
        foreach (var pending in pendingResults.ToArray())
        {
            await hub.SubmitDiagnosticAsync(pending.Result, token);
            token.ThrowIfCancellationRequested();
            pendingResults.Remove(pending);
        }
        model.Status = expired == 0 ? "Risultati diagnostici sincronizzati."
            : $"{expired} risultati non inviati per scadenza. Per raccoglierli di nuovo serve approvazione.";
        Refresh(await hub.CaseAsync(token));
    }

    private void CancelDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        locallyGrantedInvestigation = null;
        diagnostic?.Cancel();
        verificationDiagnostic?.Cancel();
    }

    private async void LoadImage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ImageEntry image })
            await RunAsync(async (hub, token) => image.Bitmap = ImageEntry.Decode(await hub.ImageAsync(image.Id, token)));
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e) => await RunAsync(async (hub, token) =>
    {
        var capture = pendingScreenshot;
        if (capture is null)
        {
            var choice = new CaptureChoiceWindow(screens.Displays()) { Owner = this };
            if (!ShowReview(choice))
                return;
            var bytes = await CaptureWithoutWorkbench(choice.Display, token);
            if (choice.SelectRegion)
            {
                var region = new CapturePreviewWindow(bytes, true) { Owner = this };
                if (!ShowReview(region) || region.SelectedPng is not { } cropped)
                    return;
                bytes = cropped;
            }
            capture = (Guid.NewGuid(), bytes);
        }
        var preview = new CapturePreviewWindow(capture.Value.Bytes, false) { Owner = this };
        if (!ShowReview(preview))
        {
            pendingScreenshot = null;
            return;
        }
        token.ThrowIfCancellationRequested();
        pendingScreenshot = capture;
        await hub.UploadAsync(capture.Value.Id, capture.Value.Bytes, token);
        token.ThrowIfCancellationRequested();
        pendingScreenshot = null;
        Refresh(await hub.CaseAsync(token));
    });

    private async Task<byte[]> CaptureWithoutWorkbench(DisplayArea display, CancellationToken token)
    {
        var previous = WindowState;
        WindowState = WindowState.Minimized;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(450), token);
            return ScreenshotSelection.Capture(screens, display, confirmed: true);
        }
        finally
        {
            WindowState = previous;
        }
    }

    private bool ShowReview(Window dialog)
    {
        openReview = dialog;
        try { return dialog.ShowDialog() == true; }
        finally { openReview = null; }
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code } && code.Length > 0)
        {
            try { Clipboard.SetText(code); }
            catch (System.Runtime.InteropServices.ExternalException) { model.Status = "Appunti non disponibili."; }
        }
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e) => await DisconnectAsync();

    private async Task DisconnectAsync()
    {
        var hub = client;
        Reset(disposeClient: false);
        if (hub is null)
            return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await hub.DisconnectAsync(deadline.Token); }
        catch (Exception ex) when (IsOperationError(ex))
        {
            if (client is null)
                model.Status = "Sessione locale cancellata · revoca su Hub da verificare.";
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!closing && client is not null)
        {
            e.Cancel = true;
            closing = true;
            await DisconnectAsync();
            Close();
            return;
        }
        base.OnClosing(e);
    }

    private void Reset(bool disposeClient = true)
    {
        referenceSelection?.Cancel();
        model.CatalogMatches.Clear();
        model.SelectedReference = null;
        model.ReferenceSources = "";
        model.DocumentPassages = "";
        watch?.Cancel();
        connection?.Cancel();
        connection?.Dispose();
        connection = null;
        diagnostic?.Cancel();
        verificationDiagnostic?.Cancel();
        openReview?.Close();
        if (disposeClient) client?.Dispose();
        client = null;
        session = null;
        diagram.Sequence.Stop(interrupted: true);
        workflowCancellation?.Cancel();
        current = null;
        diagram.Load([], null);
        pendingMessage = null;
        pendingScreenshot = null;
        pendingResults.Clear();
        locallyGrantedInvestigation = null;
        promptedReview = attemptedProposal = null;
        ApplyInvestigation(null);
        ApplyProposal(null);
        model.Transcript.Clear();
        model.Images.Clear();
        foreach (var capability in model.Capabilities)
            capability.Selected = false;
        model.Streaming = model.Draft = model.CaseTitle = model.VerificationStatus = "";
        model.CanPair = true;
        model.HasSession = false;
        model.Status = "Disconnesso";
        UpdateActions();
    }

    private static bool IsOperationError(Exception ex) => ex is HubClientException or HttpRequestException
        or OperationCanceledException or IOException or ArgumentException or InvalidOperationException
        or System.Text.Json.JsonException or NotSupportedException;

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException => "Connessione HTTPS non riuscita. Verificare rete e certificato del Hub.",
        OperationCanceledException => "Operazione interrotta o tempo scaduto.",
        _ => ex.Message
    };
}
