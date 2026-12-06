using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Text.Json;
using TechForge.AI;
using TechForge.Core;

namespace TechForge.Mobile;

public sealed partial class HubServer
{
    private readonly ConcurrentDictionary<Guid, DiagnosticPermit> diagnosticPermits = new();
    private const string DiagnosticRoute = "/api/cases/{caseId:guid}/diagnostics";

    private void MapDiagnostics(WebApplication web)
    {
        web.MapPost(DiagnosticRoute + "/capabilities", async (Guid caseId, DiagnosticSelection[] input, HttpContext context) =>
        {
            var device = Device(context);
            RequireRepair(device, caseId);
            var item = await Case(device, caseId, context.RequestAborted);
            if (input.Length > DiagnosticRegistry.Available.Count + DiagnosticRegistry.SelectedStorage.Count + DiagnosticRegistry.ConfiguredTests.Count)
                throw new ArgumentException("Troppe capacità.");
            foreach (var operation in input)
                DiagnosticRegistry.Require(operation);
            if (input.Select(x => x.Id).Distinct().Count() != input.Length)
                throw new ArgumentException("Capacità duplicata.");
            if (input.Where(x => x.Component is not null).Select(x => x.Component).Distinct().Count() > 1 ||
                input.Any(x => !IsCurrentComponent(item, device.Id, x.Component)))
                throw new HubAccessException(409, "Selezione del disco non disponibile nell'inventario corrente.");
            device.AdvertisedDiagnostics = input;
            return Results.NoContent();
        });
        web.MapGet(DiagnosticRoute + "/proposal", async (Guid caseId, HttpContext context) =>
        {
            var device = Device(context);
            RequireRepair(device, caseId);
            await Case(device, caseId, context.RequestAborted);
            return device.DiagnosticProposal is { } proposal && proposal.ExpiresAtUtc > Now
                ? Results.Json(proposal) : Results.NoContent();
        });
        web.MapPost(DiagnosticRoute + "/approve", async (Guid caseId, DiagnosticApproval input, HttpContext context) =>
        {
            var device = Device(context);
            RequireRepair(device, caseId);
            if ((!input.Approved && input.InvestigationId is null) || input.Operations is not { Length: >= 1 } ||
                input.Operations.Length > DiagnosticRegistry.Available.Count)
                throw new ArgumentException("Confermare le operazioni esatte sul dispositivo.");
            foreach (var operation in input.Operations)
                if (DiagnosticRegistry.Require(operation).RequiresExactReview && !input.Approved)
                    throw new HubAccessException(403, "Confermare il monitoraggio sul dispositivo di riparazione.");
            if (input.Operations.Length != 1 && input.Operations.Any(x => DiagnosticRegistry.Require(x).Command is not null))
                throw new ArgumentException("Confermare il comando Windows singolarmente.");
            if (input.Operations.Select(x => x.Id).Distinct().Count() != input.Operations.Length)
                throw new ArgumentException("Operazione duplicata.");

            await commands.WaitAsync(context.RequestAborted);
            try
            {
                var item = await Case(device, caseId, context.RequestAborted);
                if (item.IsArchived)
                    throw new HubAccessException(409, "Riaprire la conversazione archiviata.");
                if (input.Operations.Any(x => DiagnosticRegistry.Require(x).RequiresExactReview && x.Id != "temperature" &&
                    (!device.AdvertisedDiagnostics.Any(x.Matches) || !IsCurrentComponent(item, device.Id, x.Component))))
                    throw new HubAccessException(409, "Selezione del disco scaduta o modificata.");
                var now = Now;
                var investigation = input.InvestigationId is { } id ? RequireInvestigation(item, device, id) : null;
                if (investigation is null && item.Investigation is { } active && active.SessionId == device.Id &&
                    active.ExpiresAtUtc > now && active.Stage is not (InvestigationStage.Paused or InvestigationStage.Ended))
                    throw new HubAccessException(409, "Associare la lettura all'indagine o sospendere l'indagine attiva.");
                if (investigation is not null)
                {
                    if (investigation.Stage == InvestigationStage.AwaitingOperations && input.ProposalRunId != investigation.ProposalRunId ||
                        !input.Approved && (input.ProposalRunId is null || investigation.SessionId != device.Id))
                        throw new HubAccessException(403, "Confermare le letture associate all'indagine.");
                    InvestigationPolicy.RequireOperations(investigation, input.Operations, input.Approved, now, input.RepeatReason?.Trim());
                }
                if (input.RepeatReason is { Length: > 240 } || input.RepeatReason?.Any(char.IsControl) == true)
                    throw new ArgumentException("Motivazione della ripetizione non valida.");
                if (input.ProposalRunId is { } run &&
                    (device.DiagnosticProposal is not { } proposal || proposal.RunId != run ||
                    proposal.ExpiresAtUtc <= now || input.Operations.Any(x =>
                        !proposal.Operations.Any(x.Matches))))
                    throw new HubAccessException(409, "La proposta non è più disponibile per questa sessione.");
                foreach (var entry in diagnosticPermits)
                    if (entry.Value.ExpiresAtUtc <= now)
                        diagnosticPermits.TryRemove(entry.Key, out _);
                if (diagnosticPermits.Values.Count(x => x.SessionId == device.Id) + input.Operations.Length > 28)
                    throw new HubAccessException(429, "Troppe operazioni diagnostiche in attesa.");
                RequireRepair(device, caseId);
                if (input.Operations.Any(x => DiagnosticRegistry.Require(x).IsManualOnly) &&
                    (input.Operations.Length != 1 || !input.Approved || input.ProposalRunId is not null || investigation is not null))
                    throw new HubAccessException(403, "Questa operazione richiede un avvio manuale singolo e un consenso locale esplicito.");
                var expiry = input.Operations.Any(x => DiagnosticRegistry.Require(x).IsContinuousMonitoring || DiagnosticRegistry.Require(x).IsConfiguredVerification)
                    ? device.ExpiresAt : investigation is null ? now.AddMinutes(5) : new[] { now.AddMinutes(5), investigation.ExpiresAtUtc }.Min();
                var outputLimit = investigation is null ? (int?)null :
                    Math.Min(24000, (investigation.Limits.OutputBytes - investigation.OutputBytes) / input.Operations.Length);
                if (outputLimit is < 2)
                    throw new HubAccessException(409, "Limite risultati esaurito.");
                var permits = input.Operations.Select(x => new DiagnosticPermit(Guid.NewGuid(), caseId,
                    device.Id, x, now, expiry, input.ProposalRunId, investigation?.Id, outputLimit,
                    investigation?.Executed.Contains(x.Id) == true ? input.RepeatReason?.Trim() : null)).ToArray();
                if (investigation is not null)
                {
                    investigation.Stage = InvestigationStage.AwaitingResults;
                    investigation.Outstanding = permits.Select(p => new InvestigationPermit(p.Id, p.Operation)).ToArray();
                    if (investigation.Proposed.Length != permits.Length)
                        investigation.Correlation = null;
                    investigation.Executions += permits.Length;
                    investigation.Executed.AddRange(permits.Select(p => p.Operation.Id));
                    RequireRepair(device, caseId);
                    await repository.SaveAsync(item, context.RequestAborted);
                }
                foreach (var permit in permits)
                    diagnosticPermits[permit.Id] = permit;
                if (input.ProposalRunId is not null)
                    device.DiagnosticProposal = null;
                return Results.Json(permits);
            }
            finally
            {
                commands.Release();
            }
        });

        web.MapPost(DiagnosticRoute + "/permits/{permitId:guid}/claim", async (Guid caseId, Guid permitId, HttpContext context) =>
        {
            var device = Device(context);
            RequireRepair(device, caseId);
            await commands.WaitAsync(context.RequestAborted);
            try
            {
                var item = await Case(device, caseId, context.RequestAborted);
                RequireRepair(device, caseId);
                var now = Now;
                if (item.IsArchived || !diagnosticPermits.TryGetValue(permitId, out var permit) ||
                    permit.CaseId != caseId || permit.SessionId != device.Id || permit.ExpiresAtUtc <= now ||
                    permit.InvestigationId is not null || permit.ClaimedAtUtc is not null ||
                    !IsCurrentComponent(item, device.Id, permit.Operation.Component) ||
                    (permit.Operation.Component is not null || DiagnosticRegistry.Require(permit.Operation).Command is not null || DiagnosticRegistry.Require(permit.Operation).IsConfiguredVerification) && !device.AdvertisedDiagnostics.Any(permit.Operation.Matches) ||
                    item.Messages.Any(message => message.Id == permitId) ||
                    !diagnosticPermits.TryUpdate(permitId, permit with { ClaimedAtUtc = now }, permit))
                    throw new HubAccessException(403, "Autorizzazione diagnostica non più disponibile.");
                return Results.NoContent();
            }
            finally { commands.Release(); }
        });

        web.MapPost(DiagnosticRoute + "/result", async (Guid caseId, DiagnosticSubmission input, HttpContext context) =>
        {
            var device = Device(context);
            RequireRepair(device, caseId);
            if (!diagnosticPermits.TryGetValue(input.PermitId, out var permit) ||
                permit.CaseId != caseId || permit.SessionId != device.Id || permit.ExpiresAtUtc <= Now ||
                DiagnosticRegistry.Require(permit.Operation).RequiresExactReview && permit.InvestigationId is null &&
                permit.ClaimedAtUtc is null && (input.State != DiagnosticExecutionState.Cancelled || DiagnosticRegistry.Require(permit.Operation).Command is not null))
                throw new HubAccessException(403, "Autorizzazione diagnostica scaduta o non associata alla sessione.");
            if (input.StartedAtUtc < permit.ApprovedAtUtc.AddMinutes(-2) ||
                input.CompletedAtUtc > Now.AddMinutes(2))
                throw new ArgumentException("Orari diagnostici incompatibili con l'approvazione.");
            DiagnosticRegistry.ValidateResult(permit, input);
            var evidence = DiagnosticRegistry.Evidence(permit, input);
            var source = $"Workbench:{device.Id}";

            await commands.WaitAsync(context.RequestAborted);
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    var item = await Case(device, caseId, context.RequestAborted);
                    var existing = item.Messages.SingleOrDefault(x => x.Id == permit.Id);
                    if (existing is not null)
                    {
                        if (existing.Source != source || existing.Content != evidence)
                            throw new HubAccessException(409, "Identificatore diagnostico già usato.");
                        return Results.Json(existing);
                    }
                    if (permit.ExpiresAtUtc <= Now || item.IsArchived)
                        throw new HubAccessException(409, "Autorizzazione scaduta o conversazione archiviata.");
                    if (permit.InvestigationId is { } id)
                    {
                        var state = RequireInvestigation(item, device, id);
                        if (state.Stage != InvestigationStage.AwaitingResults || !state.Outstanding.Any(x => x.Id == permit.Id &&
                            (x.ClaimedAtUtc.HasValue || input.State == DiagnosticExecutionState.Cancelled)))
                            throw new HubAccessException(409, "Risultato non atteso dall'indagine.");
                        state.ResultIds.Add(permit.Id);
                        state.OutputBytes += System.Text.Encoding.UTF8.GetByteCount(input.Output.GetRawText());
                        if (state.Outstanding.All(x => state.ResultIds.Contains(x.Id)))
                        {
                            state.PendingTrigger = permit.Id;
                            state.Stage = InvestigationStage.AwaitingReview;
                            state.Reason = "Risultati disponibili · revisione prima dell'invio esterno";
                            state.PendingEvidenceIds = state.Outstanding.Select(x => x.Id).ToArray();
                            state.Outstanding = [];
                            if (input.State == DiagnosticExecutionState.Cancelled)
                                Pause(state, "Letture annullate dal tecnico");
                        }
                    }
                    item.Messages.Add(new ChatMessage
                    {
                        Id = permit.Id, RepairCaseId = caseId, Source = source, Content = evidence,
                        AiRequestId = permit.ProposalRunId, Role = ChatRole.System, Kind = MessageKind.TechnicalNote,
                        ContentType = MessageContentType.DiagnosticResult, Evidence = EvidenceKind.UnverifiedObservation
                    });
                    RequireRepair(device, caseId);
                    try
                    {
                        var saved = await repository.SaveAsync(item, context.RequestAborted);
                        return Results.Json(saved.Messages.Single(x => x.Id == permit.Id));
                    }
                    catch (StorageException) when (attempt < 2) { }
                }
            }
            finally
            {
                commands.Release();
            }
        });
    }

    private static void PrepareDiagnosticTools(PreparedTurn turn, DeviceSession device)
    {
        if (device.Profile != DeviceProfile.Repair || device.AdvertisedDiagnostics.Length == 0)
            return;
        if (!turn.Settings.ModelSupportsTools || turn.Settings.Provider != "OpenRouter")
        {
            turn.ProviderNotice += "\nProposte diagnostiche strutturate non disponibili. Usa le capacità manuali in Workbench.";
            return;
        }
        turn.DiagnosticCapabilities = device.AdvertisedDiagnostics.Where(x => !DiagnosticRegistry.Require(x).IsManualOnly).Select(x =>
            DiagnosticRegistry.Require(x) with { SelectedComponent = x.Component }).ToArray();
        turn.Instructions += "\nPuoi proporre una sola selezione di letture diagnostiche con lo strumento Workbench. " +
            "Il tecnico deve approvare sul dispositivo. Nessun risultato è disponibile prima dell'esecuzione. " +
            "Capacità offerte al provider: " + string.Join(" | ", turn.DiagnosticCapabilities.Select(x => $"{x.Id} v{x.Version}: {x.Description}"));
    }

    private void PublishDiagnosticProposal(PreparedTurn turn, DeviceSession device, AiResult result)
    {
        if (result.DiagnosticProposals is not { Count: > 0 } proposed ||
            result.CaseId != turn.CaseId || device.Profile != DeviceProfile.Repair || !sessions.Authorized(device, turn.CaseId))
            return;
        var empty = JsonSerializer.SerializeToElement(new Dictionary<string, string>());
        var operations = proposed.Select(x => new DiagnosticSelection(x.Id, x.Version, empty,
            turn.DiagnosticCapabilities.SingleOrDefault(y => y.Id == x.Id && y.Version == x.Version)?.SelectedComponent)).ToArray();
        if (operations.DistinctBy(x => x.Id).Count() != operations.Length || operations.Any(x =>
            !turn.DiagnosticCapabilities.Any(y => x.Id == y.Id && x.Version == y.Version) ||
            !device.AdvertisedDiagnostics.Any(x.Matches)))
            return;
        device.DiagnosticProposal = new(result.RequestId, operations, Now.AddMinutes(5));
    }

    private void RequireRepair(DeviceSession device, Guid caseId)
    {
        sessions.Require(device, caseId);
        if (device.Profile != DeviceProfile.Repair || device.CaseId != caseId)
            throw new HubAccessException(403, "Sessione di riparazione richiesta per la diagnostica.");
    }

    private static bool IsCurrentComponent(RepairCase item, Guid session, DiagnosticComponentReference? component)
    {
        if (component is null) return true;
        var inventory = DiagnosticCaseEvidence.Read(item.Messages)
            .Where(x => x.SessionId == session && x.Operation == "storage").LastOrDefault();
        return inventory is not null && inventory.ExecutionId == component.InventoryExecutionId &&
            inventory.Disks.Any(x => x.Id == component.ComponentId);
    }
}
