using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using TechForge.AI;
using TechForge.Core;

namespace TechForge.Mobile;

public sealed partial class HubServer
{
    private const string InvestigationRoute = DiagnosticRoute + "/investigation";

    private void MapInvestigations(WebApplication web)
    {
        web.MapGet(InvestigationRoute, async (Guid caseId, HttpContext c) =>
        {
            var device = Device(c);
            RequireRepair(device, caseId);
            var item = await Case(device, caseId, c.RequestAborted);
            var state = item.Investigation;
            if (state is null)
                return Results.NoContent();
            if (state.SessionId != device.Id && IsSessionAlive(state.SessionId))
                return Results.NoContent();
            if (state.ExpiresAtUtc <= Now && state.Stage != InvestigationStage.Ended)
                End(state, "Tempo disponibile esaurito");
            else if (state.SessionId != device.Id && state.Stage != InvestigationStage.Ended)
                Pause(state, "Sessione precedente terminata · ripresa esplicita");
            return Results.Json(state);
        });

        web.MapPost(InvestigationRoute, (Guid caseId, InvestigationStart request, HttpContext c) =>
            ChangeInvestigation(caseId, c, (item, device) =>
            {
                InvestigationPolicy.Validate(request);
                if (item.Investigation is { } previous && previous.ExpiresAtUtc > Now &&
                    previous.Stage != InvestigationStage.Ended)
                    throw new HubAccessException(409, "Chiudere o riprendere l'indagine attuale.");
                if (item.Messages.All(m => m.Id != request.ObjectiveId || m.Role != ChatRole.Technician))
                    throw new ArgumentException("Salvare prima l'obiettivo nella conversazione.");
                if (request.Scope.Any(x => !device.AdvertisedDiagnostics.Any(x.Matches)))
                    throw new ArgumentException("Ambito non pubblicizzato dal dispositivo.");
                item.Investigation = new DiagnosticInvestigation
                {
                    ObjectiveId = request.ObjectiveId, SessionId = device.Id, Mode = request.Mode,
                    Limits = request.Limits, Scope = request.Scope, ExpiresAtUtc = Now.AddMinutes(request.Limits.Minutes),
                    Stage = InvestigationStage.Ready, PendingTrigger = request.ObjectiveId,
                    EvidenceIds = item.Messages.Where(x => x.Completion == MessageCompletion.Complete)
                        .OrderByDescending(x => x.Sequence).Take(20).Select(x => x.Id).ToArray()
                };
            }));

        web.MapPost(InvestigationRoute + "/{action}", async (Guid caseId, string action, HttpContext c) =>
        {
            var response = await ChangeInvestigation(caseId, c, (item, device) =>
            {
                var state = item.Investigation ?? throw new HubAccessException(404, "Indagine non disponibile.");
                if (state.SessionId != device.Id && (action != "resume" || IsSessionAlive(state.SessionId)))
                    throw new HubAccessException(403, "Indagine associata a un altro dispositivo.");
                if (state.Stage == InvestigationStage.Ended || state.ExpiresAtUtc <= Now)
                    throw new HubAccessException(409, "Indagine terminata o scaduta.");
                switch (action)
                {
                    case "pause":
                        Pause(state, "Indagine sospesa dal tecnico");
                        break;
                    case "end":
                        End(state, "Indagine interrotta dal tecnico");
                        break;
                    case "revoke":
                        Pause(state, "Autorizzazione diagnostica revocata");
                        break;
                    case "resume":
                        if (state.SessionId == device.Id && state.Stage != InvestigationStage.Paused)
                            throw new HubAccessException(409, "Solo un'indagine sospesa può essere ripresa.");
                        if (engine.IsRunning(caseId) || (state.ActiveOperationId is { } active && tasks.ContainsKey(active)) ||
                            !InvestigationPolicy.CanContinue(state, Now))
                            throw new HubAccessException(409, "Richiesta ancora attiva o limiti esauriti.");
                        Pause(state, "");
                        state.ActiveOperationId = null;
                        state.SessionId = device.Id;
                        state.Stage = state.OutstandingQuestionMessageId.HasValue ? InvestigationStage.AwaitingTechnician :
                            state.PendingTrigger.HasValue && state.ResultIds.Contains(state.PendingTrigger.Value)
                                ? InvestigationStage.AwaitingReview : InvestigationStage.Ready;
                        break;
                    default:
                        throw new HubAccessException(404, "Operazione indagine sconosciuta.");
                }
            });
            if (action is "pause" or "end" or "revoke")
            {
                Device(c).DiagnosticProposal = null;
                engine.CancelCase(caseId);
            }
            return response;
        });

        web.MapPost(InvestigationRoute + "/answer", (Guid caseId, InvestigationAnswer answer, HttpContext c) =>
            ChangeInvestigation(caseId, c, (item, device) =>
            {
                var state = item.Investigation ?? throw new HubAccessException(404, "Indagine non disponibile.");
                RequireInvestigation(item, device, state.Id);
                var question = item.Messages.SingleOrDefault(x => x.Id == state.OutstandingQuestionMessageId);
                if (state.Stage != InvestigationStage.AwaitingTechnician || question is null ||
                    !item.Messages.Any(x => x.Id == answer.MessageId && x.Role == ChatRole.Technician && x.Sequence > question.Sequence))
                    throw new HubAccessException(409, "Salvare una risposta successiva alla domanda.");
                state.AnswerIds.Add(answer.MessageId);
                state.OutstandingQuestionMessageId = null;
                state.PendingTrigger = answer.MessageId;
                state.PendingEvidenceIds = [];
                state.Stage = InvestigationStage.Ready;
                state.Reason = "";
            }));

        web.MapPost(InvestigationRoute + "/permits/{permitId:guid}/verify",
            async (Guid caseId, Guid permitId, HttpContext c) =>
            {
                var device = Device(c);
                RequireRepair(device, caseId);
                if (!diagnosticPermits.TryGetValue(permitId, out var permit) || permit.SessionId != device.Id ||
                    permit.CaseId != caseId || permit.ExpiresAtUtc <= Now || permit.InvestigationId is not { } id)
                    throw new HubAccessException(403, "Autorizzazione scaduta.");
                await ChangeInvestigation(caseId, c, (item, authorizedDevice) =>
                {
                    if (item.Investigation is not { Stage: InvestigationStage.AwaitingResults } state ||
                        state.Id != id || state.SessionId != authorizedDevice.Id || state.ExpiresAtUtc <= Now ||
                        permit.ExpiresAtUtc <= Now ||
                        !IsCurrentComponent(item, authorizedDevice.Id, permit.Operation.Component) ||
                        permit.Operation.Component is not null && !authorizedDevice.AdvertisedDiagnostics.Any(permit.Operation.Matches) ||
                        !state.Outstanding.Any(x => x.Id == permitId && !x.ClaimedAtUtc.HasValue) ||
                        state.ResultIds.Contains(permitId))
                        throw new HubAccessException(403, "Lettura non più autorizzata.");
                    state.Outstanding = state.Outstanding.Select(x => x.Id == permitId ? x with { ClaimedAtUtc = Now } : x).ToArray();
                });
                return Results.NoContent();
            });
    }

    private bool IsSessionAlive(Guid id) => sessions.List().Any(x => x.Id == id && x.Approved);

    private async Task PauseDisconnectedInvestigation(DeviceSession device)
    {
        if (!device.IsWorkbench || device.CaseId is not { } caseId)
            return;
        await commands.WaitAsync();
        try
        {
            var item = await repository.GetAsync(caseId);
            if (item?.Investigation is not { } current || item.IsArchived || current.SessionId != device.Id ||
                current.Stage is InvestigationStage.Paused or InvestigationStage.Ended)
                return;
            if (current.Stage == InvestigationStage.Running)
                engine.CancelCase(caseId);
            await SaveInvestigation(caseId, updated =>
            {
                if (updated.Investigation is { } state && state.Id == current.Id && state.SessionId == device.Id)
                    Pause(state, "Connessione Workbench interrotta");
            }, CancellationToken.None);
            device.DiagnosticProposal = null;
        }
        catch (StorageException) { }
        catch (HubAccessException) { }
        finally { commands.Release(); }
    }

    private async Task<IResult> ChangeInvestigation(Guid caseId, HttpContext c,
        Action<RepairCase, DeviceSession> mutate)
    {
        var device = Device(c);
        RequireRepair(device, caseId);
        await commands.WaitAsync(c.RequestAborted);
        try
        {
            var saved = await SaveInvestigation(caseId, item =>
            {
                RequireRepair(device, caseId);
                mutate(item, device);
            }, c.RequestAborted);
            return Results.Json(saved.Investigation);
        }
        finally { commands.Release(); }
    }

    private async Task<RepairCase> SaveInvestigation(Guid caseId, Action<RepairCase> mutate, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            var item = await repository.GetAsync(caseId, token) ?? throw new HubAccessException(404, "Caso non disponibile.");
            if (item.IsArchived)
                throw new HubAccessException(409, "Lavorazione archiviata.");
            mutate(item);
            try { return await repository.SaveAsync(item, token); }
            catch (StorageException) when (attempt < 2) { }
        }
    }

    private static void Pause(DiagnosticInvestigation state, string reason)
    {
        if (state.Stage == InvestigationStage.AwaitingResults)
        {
            state.PendingEvidenceIds = state.Outstanding.Where(x => state.ResultIds.Contains(x.Id)).Select(x => x.Id).ToArray();
            state.PendingTrigger = state.PendingEvidenceIds.LastOrDefault() is var last && last != Guid.Empty ? last : null;
        }
        state.Stage = InvestigationStage.Paused;
        state.Reason = reason;
        state.ScopeRevoked = true;
        state.Outstanding = [];
        state.Proposed = [];
        state.Correlation = null;
        state.ProposalRunId = null;
    }

    private static void End(DiagnosticInvestigation state, string reason)
    {
        Pause(state, reason);
        state.Stage = InvestigationStage.Ended;
    }

    private DiagnosticInvestigation RequireInvestigation(RepairCase item, DeviceSession device, Guid id)
    {
        if (item.Investigation is not { } state || state.Id != id || state.SessionId != device.Id ||
            state.ExpiresAtUtc <= Now || state.Stage is InvestigationStage.Paused or InvestigationStage.Ended)
            throw new HubAccessException(409, "Indagine scaduta, sospesa o non associata al dispositivo.");
        return state;
    }

    private void ConfigureInvestigationTurn(PreparedTurn turn, DiagnosticInvestigation state, Guid trigger, DeviceSession device)
    {
        if (!InvestigationPolicy.CanContinue(state, Now) ||
            state.Stage is not (InvestigationStage.Ready or InvestigationStage.AwaitingReview) ||
            state.PendingTrigger != trigger)
            throw new HubAccessException(409, "Nessun turno in attesa oppure limite raggiunto.");
        turn.InvestigationId = state.Id;
        turn.InvestigationExpiresAtUtc = state.ExpiresAtUtc;
        turn.Settings.MaxOutputTokens = Math.Min(turn.Settings.MaxOutputTokens,
            Math.Max(256, state.Limits.ReportedTokens - (int)Math.Min(int.MaxValue, state.ReportedTokens)));
        turn.Instructions += "\nMantieni l'obiettivo originale dell'indagine. Se hai evidenza sufficiente, riassumi " +
            "le osservazioni e raccomanda il prossimo passo. Se ti serve una risposta prima di continuare, " +
            $"scrivi una domanda concreta su una riga che inizi con {InvestigationPolicy.QuestionPrefix}";
        if (state.ResultIds.Contains(trigger))
        {
            turn.DiagnosticTriggerId = trigger;
            turn.UserText += "\nInterpreta i risultati diagnostici appena acquisiti, segnala i limiti e indica il prossimo passo utile.";
            if (state.Correlation is { } correlation && turn.Settings.Provider == "OpenRouter" &&
                turn.Settings.ModelSupportsTools && turn.Settings.Model == correlation.Model)
            {
                turn.Continuation = correlation;
                turn.ProviderNotice += $"\nContinuazione della chiamata {correlation.CallId} ({correlation.Arguments}).";
            }
        }
        if (state.Executions >= state.Limits.Executions || state.OutputBytes >= state.Limits.OutputBytes ||
            state.Rounds + 1 >= state.Limits.Rounds)
            turn.DiagnosticCapabilities = [];
        else
            turn.DiagnosticCapabilities = turn.DiagnosticCapabilities.Where(x => !state.Executed.Contains(x.Id) &&
                device.AdvertisedDiagnostics.Any(y => x.Id == y.Id)).ToArray();
        if (turn.DiagnosticCapabilities.Count == 0)
            turn.Instructions += "\nIn questo turno non sono disponibili ulteriori strumenti diagnostici.";
    }

    private static void IncludeInvestigationEvidence(PreparedTurn turn, DiagnosticInvestigation state, RepairCase item)
    {
        var ids = state.PendingEvidenceIds.Append(state.ObjectiveId).ToHashSet();
        if (turn.DiagnosticTriggerId is { } trigger)
            ids.Add(trigger);
        var missing = item.Messages.Where(x => ids.Contains(x.Id) && x.Id != turn.TriggerMessageId &&
            !turn.SourceMessages.ContainsKey(x.Id)).ToArray();
        foreach (var message in missing)
            turn.EvidenceText += $"\nFonte dell'indagine {message.Id}\n" +
                PrivacyRedactor.Redact(message.Content, turn.Settings.RedactionTerms);
        if (turn.Instructions.Length + turn.UserText.Length + turn.EvidenceText.Length > turn.Settings.ContextCharacters)
            turn.ProviderNotice += "\nRidurre le evidenze nella revisione per rispettare il limite di contesto.";
    }

    private async Task FinishInvestigation(PreparedTurn turn, DeviceSession device, Guid operation, AiResult? result)
    {
        if (turn.InvestigationId is not { } id)
            return;
        await commands.WaitAsync();
        try
        {
            var current = await repository.GetAsync(turn.CaseId);
            if (current is null || current.IsArchived || current.Investigation?.ActiveOperationId != operation)
                return;
            await SaveInvestigation(turn.CaseId, item =>
            {
                if (item.Investigation is not { } state || state.Id != id || state.ActiveOperationId != operation)
                    return;
                state.ActiveOperationId = null;
                state.LastResponseId = result?.AssistantMessageId;
                state.ReportedTokens += Math.Clamp(result?.Usage?.InputTokens ?? 0, 0, 10000000) +
                    Math.Clamp(result?.Usage?.OutputTokens ?? 0, 0, 10000000);
                if (state.Stage is InvestigationStage.Paused or InvestigationStage.Ended)
                {
                    if (device.DiagnosticProposal?.RunId == result?.RequestId)
                        device.DiagnosticProposal = null;
                }
                else if (!sessions.Authorized(device, item.Id))
                    Pause(state, "Dispositivo disconnesso o revocato");
                else if (result?.Status != AiRunStatus.Completed)
                    Pause(state, result?.ErrorCode == "tool" ? "Operazione proposta non supportata" : "Richiesta AI interrotta o non disponibile");
                else if (!InvestigationPolicy.CanContinue(state, Now))
                    End(state, "Limite di tempo, turni o utilizzo raggiunto");
                else if (device.DiagnosticProposal is { } proposal && proposal.RunId == result.RequestId)
                {
                    state.Proposed = proposal.Operations;
                    state.ProposalRunId = proposal.RunId;
                    state.Correlation = result.Correlation;
                    state.Stage = InvestigationStage.AwaitingOperations;
                }
                else if (item.Messages.SingleOrDefault(x => x.Id == result.AssistantMessageId) is { } response &&
                    InvestigationPolicy.AsksTechnician(response.Content))
                {
                    state.PendingTrigger = null;
                    state.OutstandingQuestionMessageId = response.Id;
                    state.Stage = InvestigationStage.AwaitingTechnician;
                    state.Reason = "In attesa della risposta del tecnico";
                }
                else if (state.ResultIds.Count == 0 && turn.DiagnosticCapabilities.Count == 0)
                {
                    state.PendingTrigger = null;
                    state.Stage = InvestigationStage.Ready;
                    state.Reason = "Letture manuali disponibili";
                }
                else
                    End(state, "Risposta dell'assistente disponibile nella conversazione");
            }, CancellationToken.None);
        }
        finally { commands.Release(); }
    }
}
