using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TechForge.AI;
using TechForge.Core;

namespace TechForge.App;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? intelligenceCancellation;
    [ObservableProperty] private IReadOnlyList<IntelligenceThread> intelligenceThreads=[];
    [ObservableProperty] private IntelligenceThread? selectedIntelligenceThread;
    [ObservableProperty] private IReadOnlyList<IntelligenceMessage> intelligenceMessages=[];
    [ObservableProperty] private string intelligenceQuestion="";
    [ObservableProperty] private string intelligenceStreaming="";
    [ObservableProperty] private string intelligenceStatus="";
    [ObservableProperty] private bool intelligenceWorking;
    [ObservableProperty] private IReadOnlyList<HistoricalEvidence> historicalCards=[];
    [ObservableProperty] private bool includeHistoricalNext;
    [ObservableProperty] private IReadOnlyList<HistoricalReference> priorHistoricalSources=[];
    [ObservableProperty] private string historicalStatus="";

    partial void OnSelectedIntelligenceThreadChanged(IntelligenceThread? value)=>_=ReadIntelligenceThread(value);

    private Task ReloadIntelligenceAsync()=>RunAsync(async()=>
    {
        var selected=SelectedIntelligenceThread?.Id;
        IntelligenceThreads=await intelligenceStore.ListIntelligenceAsync();
        if(Page=="Intelligence")
            SelectedIntelligenceThread=IntelligenceThreads.FirstOrDefault(x=>x.Id==selected)??IntelligenceThreads.FirstOrDefault();
    });

    private async Task ReadIntelligenceThread(IntelligenceThread? thread)
    {
        try
        {
            var messages=thread is null?[]:await intelligenceStore.ReadIntelligenceAsync(thread.Id);
            if(SelectedIntelligenceThread?.Id==thread?.Id) IntelligenceMessages=messages;
        }
        catch(Exception ex){IntelligenceStatus=ex.Message;}
    }

    [RelayCommand] private Task StartIntelligenceThreadAsync()=>RunAsync(async()=>
    {
        if(IntelligenceWorking)return;
        var thread=await intelligenceStore.StartIntelligenceAsync();
        IntelligenceThreads=await intelligenceStore.ListIntelligenceAsync();
        SelectedIntelligenceThread=IntelligenceThreads.FirstOrDefault(x=>x.Id==thread.Id);
    });

    [RelayCommand] private Task SendIntelligenceAsync()=>RunIntelligenceAsync(false);
    [RelayCommand] private Task SearchIntelligenceLocallyAsync()=>RunIntelligenceAsync(true);
    [RelayCommand] private void CancelIntelligence()=>intelligenceCancellation?.Cancel();

    private async Task RunIntelligenceAsync(bool localOnly)
    {
        if(IntelligenceWorking||string.IsNullOrWhiteSpace(IntelligenceQuestion))return;
        using var cancel=new CancellationTokenSource();
        intelligenceCancellation=cancel;
        IntelligenceWorking=true;
        var question=IntelligenceQuestion;
        var token=cancel.Token;
        IntelligenceStatus="Ricerca locale…";
        try
        {
            var thread=SelectedIntelligenceThread;
            if(thread is null)
            {
                thread=await intelligenceStore.StartIntelligenceAsync(token);
                IntelligenceThreads=await intelligenceStore.ListIntelligenceAsync(token);
                SelectedIntelligenceThread=IntelligenceThreads.FirstOrDefault(x=>x.Id==thread.Id);
            }
            if(localOnly)
            {
                var arguments=IntelligenceEngine.Interpret(question);
                await intelligenceStore.AppendIntelligenceAsync(new(Guid.NewGuid(),thread.Id,DateTimeOffset.UtcNow,ChatRole.Technician,question,[]),token);
                await intelligence.SaveLocal(thread.Id,await intelligence.ReadAsync(arguments,[],token),token);
            }
            else
                await intelligence.SendAsync(thread.Id,question,ReviewIntelligence,new Progress<string>(text=>
                {
                    if(SelectedIntelligenceThread?.Id==thread.Id&&IntelligenceWorking) IntelligenceStreaming=text;
                }),token);
            if(IntelligenceQuestion==question)IntelligenceQuestion="";
            IntelligenceStatus="Cronologia locale aggiornata.";
        }
        catch(OperationCanceledException){IntelligenceStatus="Operazione interrotta. Risultati locali conservati.";}
        catch(Exception ex){IntelligenceStatus=ex.Message;}
        finally
        {
            IntelligenceWorking=false;
            intelligenceCancellation=null;
            IntelligenceStreaming="";
            await ReadIntelligenceThread(SelectedIntelligenceThread);
        }
    }

    private async Task<IntelligenceReview?> ReviewIntelligence(IntelligenceReview review,CancellationToken token)
    {
        await ReadIntelligenceThread(SelectedIntelligenceThread);
        token.ThrowIfCancellationRequested();
        var draft=new IntelligenceReviewEdit(review);
        IntelligenceReview? approved=null;
        new EditorWindow(review.FollowUp?"Rivedi risultato dello strumento":"Rivedi richiesta Intelligence",draft,
            [new("Question","Domanda",true),new("Evidence","Evidenze locali e alias",true)],()=>
            {
                approved=review with { Question=draft.Question,Evidence=draft.Evidence };
                return Task.CompletedTask;
            },saveLabel:"Approva invio",description:review.Provider+" · "+review.Model+"\n"+review.Pricing+"\n"+review.Instructions+"\n"+review.ProtocolContext+
                (review.Native?"\nIl modello può proporre una lettura locale. Un secondo invio richiederà approvazione.":"")).ShowDialog();
        return approved;
    }

    [RelayCommand] private Task OpenIntelligenceSourceAsync(IntelligenceSource? source)
    {
        if(source?.ImportReferenceId is { } referenceId)return RunAsync(async()=>
        {
            var reference=await importStore.GetImportReferenceAsync(referenceId);
            if(reference is not null)ShowLabText(reference.Title,string.Join("\n\n",reference.Messages.Take(100).Select(x=>x.Text)));
        });
        if(source?.Cases is { } query)
        {
            LabFrom=query.From?.ToDateTime(TimeOnly.MinValue);LabThrough=query.Through?.ToDateTime(TimeOnly.MinValue);
            LabSearch=query.Search;LabSymptom=query.Symptom;LabFilters.Clear();
            foreach(var filter in query.Filters??[])LabFilters.Add(new(filter,filter.Key));
            if(Page=="Analytics")return SearchLaboratoryAsync();
            Page="Analytics";
            return Task.CompletedTask;
        }
        return source?.CaseId is { } id?OpenLabSourceCase(id):Task.CompletedTask;
    }

    [RelayCommand] private Task OpenHistoricalCaseAsync(HistoricalReference? reference)=>
        reference is null?Task.CompletedTask:OpenLabSourceCase(reference.CaseId);

    [RelayCommand] private Task ShowHistoricalRevisionAsync(HistoricalReference? reference)=>RunAsync(async()=>
    {
        if(reference is null)return;
        var entry=(await laboratory.KnowledgeHistoryAsync(reference.KnowledgeId)).SingleOrDefault(x=>x.Revision==reference.Revision);
        if(entry is not null)ShowLabText($"Precedente {reference.Alias} · revisione {reference.Revision}",entry.Summary);
    });

    [RelayCommand] private Task ShowHistoricalAsync()=>RunAsync(async()=>
    {
        if(SelectedCase is not { } item)return;
        var settings=await aiConfiguration.LoadAsync();
        var hits=await historical.FindAsync(item,Draft,settings.Historical,CancellationToken.None);
        if(SelectedCase?.Id!=item.Id)return;
        HistoricalCards=hits;
        HistoricalStatus=hits.Count==0?"Nessun precedente pertinente.":"Precedenti locali · verifica pertinenza e differenze.";
        var previous=(await aiRuns.ListAsync(item.Id)).LastOrDefault(x=>x.HistoricalSources.Count>0);
        if(SelectedCase?.Id==item.Id) PriorHistoricalSources=previous?.HistoricalSources??[];
    });
}

public sealed class IntelligenceReviewEdit(IntelligenceReview review)
{
    public string Question {get;set;}=review.Question;
    public string Evidence {get;set;}=review.Evidence;
}
