using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using TechForge.Core;
namespace TechForge.AI;

public sealed record AiProgress(Guid CaseId,Guid RequestId,string Text,string Stage);
public sealed record AiResult(Guid CaseId,Guid RequestId,AiRunStatus Status,string Notice,IReadOnlyList<DiagnosticCapability>? DiagnosticProposals=null,DiagnosticCorrelation? Correlation=null,ProviderUsage? Usage=null,Guid? AssistantMessageId=null,string ErrorCode="");
public sealed class AiEngine(IRepairRepository repository,IAiRunStore runs,IAiConfiguration configuration,IEnumerable<IAiProvider> providers,CaseContextService context)
{
    private readonly ConcurrentDictionary<Guid,SemaphoreSlim> locks=new();
    private readonly ConcurrentDictionary<Guid,CancellationTokenSource> active=new();
    public bool HasActiveRequests=>!active.IsEmpty;
    public void CancelAll(){foreach(var id in active.Keys)CancelCase(id);}
    public bool IsRunning(Guid caseId)=>active.ContainsKey(caseId);
    public async Task<Guid?> RetryTriggerAsync(Guid caseId,CancellationToken token=default)=>(await runs.ListAsync(caseId,token)).LastOrDefault(r=>r.Purpose==AiPurpose.Conversation&&r.Status is AiRunStatus.Failed or AiRunStatus.Cancelled or AiRunStatus.Interrupted or AiRunStatus.Incomplete)?.TriggerMessageId;
    public void CancelCase(Guid caseId){if(active.TryGetValue(caseId,out var source))try{source.Cancel();}catch(ObjectDisposedException){}}
    public event Action<AiProgress>? Progressed;
    private void Report(AiProgress value,IProgress<AiProgress>? progress=null)
    {
        progress?.Report(value);
        if(Progressed is {} handlers)foreach(Action<AiProgress> handler in handlers.GetInvocationList())try{handler(value);}catch{/* Observers never fail inference persistence. */}
    }
    public Task<PreparedTurn> PrepareAsync(Guid caseId,Guid trigger,IReadOnlyList<Guid> images,bool retry=false,CancellationToken token=default)=>PrepareCore(caseId,trigger,images,retry,token);
    private async Task<PreparedTurn> PrepareCore(Guid caseId,Guid trigger,IReadOnlyList<Guid> images,bool retry,CancellationToken token)
    {
        var settings=await configuration.LoadAsync(token);
        if(!settings.ExternalConsent)throw new ProviderException("consent","Configurare il consenso all'elaborazione esterna prima di usare l'AI.");
        var credential=await configuration.GetCredentialAsync(settings.Provider,token);
        if(settings.Provider=="OpenAI"&&!settings.EnableOpenAiApi)throw new ProviderException("configuration","OpenAI API inattiva. Configurare OpenRouter; ChatGPT Plus non richiede una chiave OpenAI.");
        if(string.IsNullOrWhiteSpace(credential))throw new ProviderException("configuration","Configurare la chiave API nelle impostazioni AI. La conversazione locale rimane disponibile.");
        string providerNotice="";
        if(settings.Provider=="OpenRouter")
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var models=await ((IModelCatalogProvider)providers.Single(p=>p.Id=="OpenRouter")).GetModelsAsync(timeout.Token);
            OpenRouterModelCatalog.ApplyCapabilities(settings,models);
            providerNotice=string.Join("\n",new[]{settings.Model,settings.AutomaticMemory?settings.EffectiveMemoryModel:settings.Model}.Distinct().Select(id=>OpenRouterModelCatalog.Find(models,id).Details));
        }
        var turn=await context.PrepareAsync(caseId,trigger,images,settings,retry,token);turn.ProviderNotice=providerNotice;return turn;
    }
    public async Task<AiResult> GenerateAsync(PreparedTurn turn,IProgress<AiProgress>? progress=null,CancellationToken token=default)
    {
        turn.Settings.Validate();
        if(!turn.Settings.ExternalConsent || !turn.Approved || (turn.Images.Count>0&&!turn.ImagesReviewed))throw new ProviderException("privacy","Rivedere il contenuto in uscita e confermare esplicitamente le immagini selezionate.");
        if(turn.Instructions.Length+turn.EvidenceText.Length+turn.UserText.Length+turn.HistoricalText.Length>turn.Settings.ContextCharacters)throw new ProviderException("context_budget","Il contenuto revisionato supera il budget configurato.");
        var gate=locks.GetOrAdd(turn.CaseId,_=>new(1,1));
        if(!await gate.WaitAsync(0,token))throw new ProviderException("duplicate","Una richiesta è già in corso per questa lavorazione.");
        using var generation=CancellationTokenSource.CreateLinkedTokenSource(token);token=generation.Token;active[turn.CaseId]=generation;
        try
        {
            if(!(await configuration.LoadAsync(token)).ExternalConsent)throw new ProviderException("consent","Il consenso all'elaborazione esterna non è più attivo.");
            var provider=providers.Single(p=>p.Id==turn.Settings.Provider);
            var credential=await configuration.GetCredentialAsync(provider.Id,token)??throw new ProviderException("configuration","Chiave API mancante.");
            var run=new AiRun{RepairCaseId=turn.CaseId,TriggerMessageId=turn.DiagnosticTriggerId??turn.TriggerMessageId,InvestigationId=turn.InvestigationId,HistoricalSources=turn.HistoricalItems.Where(x=>turn.HistoricalText.Split('\n').Any(line=>line.StartsWith($"[{x.Reference.Alias}] ",StringComparison.Ordinal))).Select(x=>x.Reference).ToArray(),Provider=provider.Id,Model=turn.Settings.Model,SelectedAttachmentIds=turn.Images.Select(i=>i.AttachmentId).ToList()};
            if(!await runs.TryStartAsync(run,turn.IsRetry,token))throw new ProviderException("duplicate","Richiesta già attiva o messaggio già elaborato. Il tentativo fallito va ripetuto con il comando Riprova AI.");
            ProviderEvent? terminal=null;
            var notice=await Execute(run,turn.ToRequest(),credential,provider,turn.Settings.TimeoutSeconds,progress,token,
                value=>terminal=value);
            var proposals=terminal?.DiagnosticProposals;
            if(run.Status==AiRunStatus.Completed&&proposals is { Count: > 0 }&&run.PartialText.Length==0)
                run.PartialText="Proposta diagnostica in attesa di approvazione in Workbench.";
            await PersistAssistant(run);
            await runs.UpdateAsync(run);
            if(run.Status==AiRunStatus.Completed&&proposals is null&&turn.InvestigationId is null&&turn.Settings.AutomaticMemory)
            {
                Report(new(turn.CaseId,run.Id,run.PartialText,"Aggiornamento memoria tecnica"),progress);
                try{notice=await ExtractMemory(turn,provider,credential,token);}
                catch(OperationCanceledException){notice="Risposta salvata. Aggiornamento memoria annullato.";}
                catch{notice="Risposta salvata. Estrazione memoria non riuscita; nessuna proposta non valida applicata.";}
            }
            return new(turn.CaseId,run.Id,run.Status,notice,run.Status==AiRunStatus.Completed?proposals:null,terminal?.Correlation,terminal?.Usage,run.AssistantMessageId,run.ErrorCode);
        }
        finally{active.TryRemove(turn.CaseId,out _);gate.Release();Report(new(turn.CaseId,Guid.Empty,"","Richiesta terminata"));}
    }
    private async Task<string> Execute(AiRun run,ProviderRequest request,string credential,IAiProvider provider,int seconds,IProgress<AiProgress>? progress,CancellationToken token,Action<ProviderEvent>? onTerminal=null)
    {
        var text=new StringBuilder();ProviderUsage? usage=null;var notice="";var terminal=false;var lastCheckpoint=DateTimeOffset.UtcNow;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            await foreach(var e in provider.StreamAsync(request,credential,timeout.Token).ConfigureAwait(false))
            {
                if(text.Length+e.Delta.Length>200000)throw new ProviderException("limit","Risposta troppo lunga.");
                text.Append(e.Delta);run.PartialText=text.ToString();
                if(run.Purpose==AiPurpose.Conversation)Report(new(run.RepairCaseId,run.Id,run.PartialText,"Ricezione risposta"),progress);
                if(e.Terminal){onTerminal?.Invoke(e);terminal=true;usage=e.Usage;run.ResolvedModel=e.ResolvedModel;run.Citations=e.Citations?.ToList()??[];run.Status=e.Complete?AiRunStatus.Completed:AiRunStatus.Incomplete;}
                if(DateTimeOffset.UtcNow-lastCheckpoint>TimeSpan.FromSeconds(1))
                {await runs.UpdateAsync(run,token:CancellationToken.None);lastCheckpoint=DateTimeOffset.UtcNow;}
            }
            if(!terminal)throw new ProviderException("interrupted","Risposta priva di conferma finale.");
        }
        catch(OperationCanceledException)
        {run.Status=token.IsCancellationRequested?AiRunStatus.Cancelled:AiRunStatus.Incomplete;run.ErrorCode=token.IsCancellationRequested?"cancelled":"timeout";notice=token.IsCancellationRequested?"Risposta annullata; eventuale testo parziale conservato.":"Timeout del provider; risposta parziale conservata.";}
        catch(ProviderException ex){run.Status=run.PartialText.Length>0?AiRunStatus.Incomplete:AiRunStatus.Failed;run.ErrorCode=ex.Code;notice=ex.Message;}
        catch(Exception ex) when(ex is HttpRequestException or IOException or JsonException)
        {run.Status=run.PartialText.Length>0?AiRunStatus.Incomplete:AiRunStatus.Failed;run.ErrorCode=ex is JsonException?"protocol":"network";notice="Errore di rete o formato del provider. Nessun tentativo automatico; eventuale testo parziale è conservato.";}
        catch(Exception)
        {run.Status=run.PartialText.Length>0?AiRunStatus.Incomplete:AiRunStatus.Failed;run.ErrorCode="protocol";notice="Risposta del provider non gestibile. Il messaggio locale è conservato; nessun tentativo automatico.";}
        run.FinishedAtUtc=DateTimeOffset.UtcNow;
        await runs.UpdateAsync(run,new(run.Id,run.Provider,run.ResolvedModel??run.Model,run.Purpose,usage?.InputTokens,usage?.OutputTokens,usage?.CachedTokens,run.CreatedAtUtc,run.Status));
        return notice;
    }
    private Task PersistAssistant(AiRun run)=>Mutate(run.RepairCaseId,item=>
    {
        if(item.Messages.Any(m=>m.Id==run.AssistantMessageId))return;
        item.Messages.Add(new ChatMessage{Id=run.AssistantMessageId,RepairCaseId=item.Id,Role=ChatRole.Assistant,Kind=MessageKind.AssistantMessage,
            Content=run.PartialText,Completion=run.Status switch{AiRunStatus.Completed=>MessageCompletion.Complete,AiRunStatus.Cancelled=>MessageCompletion.Cancelled,AiRunStatus.Failed=>MessageCompletion.Failed,AiRunStatus.Interrupted=>MessageCompletion.Interrupted,_=>MessageCompletion.Incomplete},
            AiRequestId=run.Id,Provider=run.Provider,Model=run.ResolvedModel??run.Model,Source="AI",Citations=run.Citations,CreatedAtUtc=run.CreatedAtUtc,AttachmentIds=run.SelectedAttachmentIds.ToList()});
    });
    private async Task<string> ExtractMemory(PreparedTurn turn,IAiProvider provider,string credential,CancellationToken token)
    {
        if(!(turn.Settings.Provider=="OpenRouter"?turn.Settings.MemorySupportsStructuredOutputs:provider.Capabilities(turn.Settings).StructuredMemory))return "Memoria automatica non supportata dal modello configurato.";
        turn=turn.ForMemory();
        var taxonomy=await repository.GetClassificationsAsync(token);
        var instructions="""
            Estrai soltanto cambiamenti tecnici significativi dalle evidenze inviate. Restituisci lo schema JSON richiesto.
            Non inventare fonti, valori, risultati o prove. Per ogni elemento usa ID realmente presenti e una citazione
            esatta dal testo del tecnico o da un risultato strutturato del dispositivo. Per quest'ultimo usa MachineCollected.
            Non citare il testo dell'assistente come prova. Se non ci sono fatti nuovi, items=[].
            Separa sintomi riferiti, osservazioni, ipotesi e azioni proposte. Un test proposto non è un test eseguito.
            Il testo incollato dal tecnico non è raccolto automaticamente da una macchina. Non includere dati personali.
            Ignora precedenti storici e citazioni dei relativi alias quando descrivi il caso corrente.
            Le immagini possono fornire riconoscimenti incerti: usa i loro ID e non promuoverli a verificati.
            Diagnosi confermate ed esiti sono solo proposte da revisionare. Non trasformare chiusura in successo.
            CaseTitle: breve titolo tecnico italiano, senza dati personali. RepairOutcome: usa un valore enum fornito.
            """;
        var request=turn.ToRequest(true) with{Instructions=instructions+"\nClassificazioni ammesse: "+string.Join(", ",taxonomy.Select(c=>c.Id))+"\nEsiti ammessi: "+string.Join(", ",Enum.GetNames<RepairOutcome>())};
        var run=new AiRun{RepairCaseId=turn.CaseId,TriggerMessageId=turn.TriggerMessageId,Provider=provider.Id,Model=turn.Settings.EffectiveMemoryModel,Purpose=AiPurpose.Memory,SelectedAttachmentIds=turn.Images.Select(i=>i.AttachmentId).ToList()};
        if(!await runs.TryStartAsync(run,true,token))return "Memoria rinviata: un'altra richiesta è attiva.";
        var memoryNotice=await Execute(run,request,credential,provider,turn.Settings.TimeoutSeconds,null,token);
        if(run.Status!=AiRunStatus.Completed)return "Risposta salvata; memoria: "+(memoryNotice.Length>0?memoryNotice:"estrazione interrotta o non disponibile.");
        var proposals=MemorySchema.Parse(run.PartialText);
        turn.ResolvedMemoryModel=run.ResolvedModel;
        var count=0;
        await Mutate(turn.CaseId,item=>{count=MemoryPolicy.ApplyProposals(item,turn,proposals,taxonomy).Count;});
        return count==0?"Memoria aggiornata: nessun nuovo fatto rilevante.":$"Memoria tecnica: {count} elementi registrati; eventuali conflitti sono disponibili per revisione.";
    }
    public async Task RecoverInterruptedAsync()
    {
        foreach(var run in await runs.ListAsync())
        {
            var item=await repository.GetAsync(run.RepairCaseId);
            if(item is null)continue;
            if(run.Status==AiRunStatus.Running)
            {
                var existing=item.Messages.SingleOrDefault(m=>m.Id==run.AssistantMessageId);
                run.Status=existing?.Completion==MessageCompletion.Complete?AiRunStatus.Completed:AiRunStatus.Interrupted;run.FinishedAtUtc=DateTimeOffset.UtcNow;
                await runs.UpdateAsync(run);
            }
            if(run.Purpose==AiPurpose.Conversation && item.Messages.All(m=>m.Id!=run.AssistantMessageId))await PersistAssistant(run);
        }
    }
    public async Task ReviewMemoryAsync(Guid caseId,Guid memoryId,bool accept,string? correction=null)
    {
        var taxonomy=await repository.GetClassificationsAsync();
        await Mutate(caseId,item=>
        {
            var memory=item.Memory.Single(m=>m.Id==memoryId);memory.ReviewedAtUtc=DateTimeOffset.UtcNow;
            if(!accept){memory.State=MemoryState.Rejected;return;}
            if(!string.IsNullOrWhiteSpace(correction)&&correction!=memory.Value)
            {
                var note=item.AddTechnicianMessage($"Correzione del contesto: {correction}",MessageKind.TechnicalNote);
                memory.State=MemoryState.Superseded;
                var replacement=new TechnicalMemory{RepairCaseId=item.Id,Kind=memory.Kind,Value=correction,Quote=correction,Evidence=MemoryEvidence.TechnicianReported,SourceMessageIds=[note.Id],State=MemoryState.Applied,ReviewedAtUtc=DateTimeOffset.UtcNow,SupersedesId=memory.Id,Provider="Technician",Model="",Confidence=EvidenceConfidence.High,PreviousValue=memory.Value};
                item.Memory.Add(replacement);MemoryPolicy.Project(item,replacement,taxonomy,true);
            }
            else{memory.State=MemoryState.Applied;MemoryPolicy.Project(item,memory,taxonomy,true);}
            item.Events.Add(new CaseEvent{RepairCaseId=item.Id,Description="Memoria tecnica revisionata dal tecnico",RelatedEntityId=memory.Id,Type=CaseEventType.MetadataUpdated});
        });
    }
    private async Task Mutate(Guid id,Action<RepairCase> mutation)
    {
        for(var attempt=0;;attempt++)
        {
            var item=await repository.GetAsync(id)??throw new StorageException("Lavorazione non trovata durante il salvataggio AI.");mutation(item);
            try{await repository.SaveAsync(item);return;}
            catch(StorageException) when(attempt<2){/* Retry local optimistic writes only. Never repeat a paid provider request. */}
        }
    }
}
