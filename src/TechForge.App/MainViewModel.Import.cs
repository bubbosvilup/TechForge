using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TechForge.AI;
using TechForge.Core;

namespace TechForge.App;

public sealed record ImportDraft(ImportAssociation Association,string Label);
public sealed class ImportReviewEdit(string evidence)
{
    public string Evidence {get;set;}=evidence;
}

public sealed partial class MainViewModel
{
    private CancellationTokenSource? importCancellation;
    private ImportCommit? pendingImportCommit;
    private ImportBatch? activeImportContent;
    [ObservableProperty] private IReadOnlyList<ImportBatch> importBatches=[];
    [ObservableProperty] private ImportBatch? selectedImportBatch;
    [ObservableProperty] private IReadOnlyList<ImportConversation> importConversations=[];
    [ObservableProperty] private ImportConversation? selectedImportConversation;
    [ObservableProperty] private IReadOnlyList<RepairCase> importTargets=[];
    [ObservableProperty] private RepairCase? importTarget;
    [ObservableProperty] private IReadOnlyList<ImportedDestination> importedDestinations=[];
    [ObservableProperty] private IReadOnlyList<ImportAnalysisProposal> importProposals=[];
    [ObservableProperty] private IReadOnlyList<TechnicalImportReference> importReferences=[];
    [ObservableProperty] private TechnicalImportReference? selectedImportReference;
    [ObservableProperty] private string importSearch="";
    [ObservableProperty] private string referenceSearch="";
    [ObservableProperty] private DateTime? importFrom;
    [ObservableProperty] private DateTime? importThrough;
    [ObservableProperty] private bool technicalImportsOnly;
    [ObservableProperty] private bool importAsReference;
    [ObservableProperty] private bool includeImportedAssets;
    [ObservableProperty] private string importTitle="";
    [ObservableProperty] private DateTime? importReceipt;
    [ObservableProperty] private DateTime? importKnownRepairDate;
    [ObservableProperty] private DateTime? importKnownOutcomeDate;
    [ObservableProperty] private int importStart=1;
    [ObservableProperty] private int importEnd=1;
    [ObservableProperty] private int? importEvidenceIndex;
    [ObservableProperty] private string importPreview="";
    [ObservableProperty] private string importStatus="";
    [ObservableProperty] private int importProgress;
    [ObservableProperty] private bool importWorking;
    public ObservableCollection<ImportDraft> ImportPlan {get;}=[];

    partial void OnSelectedImportBatchChanged(ImportBatch? value)
    {
        ImportPlan.Clear();
        pendingImportCommit=null;
        ImportProposals=[];
        activeImportContent=null;
        FilterImports();
        if(value is not null)_=LoadSelectedImportAsync(value.Id);
    }

    private async Task LoadSelectedImportAsync(Guid id)
    {
        try
        {
            var content=await importStore.GetImportAsync(id);
            if(SelectedImportBatch?.Id!=id)return;
            activeImportContent=content;
            FilterImports();
        }
        catch(Exception ex){if(SelectedImportBatch?.Id==id)ImportStatus=ex.Message;}
    }
    partial void OnSelectedImportConversationChanged(ImportConversation? value)
    {
        ImportStart=1;ImportEnd=Math.Max(1,value?.MessageCount??0);ImportTitle=value?.Title[..Math.Min(200,value.Title.Length)]??"";
        ImportEvidenceIndex=null;ImportProposals=[];
        PreviewImportRange();
    }
    partial void OnImportSearchChanged(string value)=>FilterImports();
    partial void OnImportFromChanged(DateTime? value)=>FilterImports();
    partial void OnImportThroughChanged(DateTime? value)=>FilterImports();
    partial void OnTechnicalImportsOnlyChanged(bool value)=>FilterImports();

    private void FilterImports()
    {
        var current=SelectedImportConversation?.SourceId;
        ImportConversations=(activeImportContent?.Conversations??[]).Where(x=>
            (!TechnicalImportsOnly||x.Technical) &&
            (ImportSearch.Length==0||x.Title.Contains(ImportSearch,StringComparison.OrdinalIgnoreCase)||
                x.Messages.Any(m=>m.Text.Contains(ImportSearch,StringComparison.OrdinalIgnoreCase))) &&
            (!ImportFrom.HasValue||x.SourceAtUtc?.UtcDateTime.Date>=ImportFrom.Value.Date) &&
            (!ImportThrough.HasValue||x.SourceAtUtc?.UtcDateTime.Date<=ImportThrough.Value.Date)).ToArray();
        SelectedImportConversation=ImportConversations.FirstOrDefault(x=>x.SourceId==current)??ImportConversations.FirstOrDefault();
    }

    private Task LoadImportWorkspaceAsync()=>RunAsync(async()=>
    {
        await ReloadImportBatches(SelectedImportBatch?.Id,CancellationToken.None);
        ImportTargets=await repository.SearchAsync(new());
    });

    private async Task ReloadImportBatches(Guid? selected,CancellationToken token)
    {
        ImportBatches=await importStore.ListImportsAsync(token);
        SelectedImportBatch=ImportBatches.FirstOrDefault(x=>x.Id==selected)??ImportBatches.FirstOrDefault();
    }

    [RelayCommand] private Task PickImportFileAsync()=>RunImportAsync(async token=>
    {
        var picker=new OpenFileDialog{Filter="Conversazioni e documenti|*.zip;*.json;*.html;*.htm;*.md;*.txt;*.pdf",CheckFileExists=true};
        if(picker.ShowDialog()!=true)return;
        await using var stream=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        var batch=await importParser.StageAsync(Path.GetFileName(picker.FileName),stream,importStore,
            new Progress<int>(value=>ImportProgress=value),token);
        var repeated=ImportBatches.Any(x=>x.SourceHash==batch.SourceHash);
        await ReloadImportBatches(batch.Id,token);
        ImportStatus=repeated?"Sorgente identica a uno staging già presente. I duplicati verranno confrontati al commit.":
            $"{batch.Conversations.Length} conversazioni o documenti nello staging locale.";
    });
    [RelayCommand] private void CancelImport()=>importCancellation?.Cancel();
    [RelayCommand] private Task CheckImportDuplicatesAsync()=>RunImportAsync(async token=>
    {
        if(SelectedImportConversation is not { } conversation)return;
        var count=await importStore.CountImportedSourcesAsync(conversation.SourceId,token);
        ImportStatus=$"{count} identificatori di questa conversazione già archiviati. Le divergenze vengono controllate al commit.";
    });

    [RelayCommand] private void PreviewImportRange()
    {
        if(SelectedImportConversation is not { } conversation){ImportPreview="";return;}
        var rows=conversation.Messages.Select((message,i)=>(message,i)).Where(x=>x.i+1>=ImportStart&&x.i+1<=ImportEnd).Take(100);
        ImportPreview=(conversation.Notice??"")+$"\nNodi fuori dal ramo selezionato: {conversation.OtherNodes}.\n"+
            string.Join("\n\n",rows.Select(x=>$"{x.i+1} · {x.message.SourceRole??"ruolo ignoto"} · "+
                $"{x.message.SourceAtUtc?.ToString("u")??"data ignota"}\n"+
                x.message.Text[..Math.Min(x.message.Text.Length,1200)]+
                (x.message.Assets.Length>0?$"\nAllegati: {x.message.Assets.Count(a=>a.ArchivePath is not null)}/{x.message.Assets.Length} disponibili":"")));
    }

    [RelayCommand] private void ResetImportTarget()=>ImportTarget=null;

    [RelayCommand] private void QueueImportRange()
    {
        if(ImportWorking||SelectedImportConversation is not { } source||ImportStart<1||ImportEnd<ImportStart||ImportEnd>source.MessageCount)
        {ImportStatus="Selezionare una conversazione e un intervallo valido.";return;}
        var newCase=ImportTarget is null&&!ImportAsReference;
        DateTimeOffset? UtcDate(DateTime? date)=>newCase&&date.HasValue?
            new DateTimeOffset(DateTime.SpecifyKind(date.Value.Date,DateTimeKind.Utc)):null;
        AddPlan(new(source.SourceId,ImportStart,ImportEnd,ImportAsReference?null:ImportTarget?.Id,ImportTitle,
            ImportAsReference,UtcDate(ImportReceipt),IncludeImportedAssets,Guid.NewGuid(),
            ImportAsReference?null:ImportEvidenceIndex,UtcDate(ImportKnownRepairDate),UtcDate(ImportKnownOutcomeDate)),source.Title);
    }

    [RelayCommand] private void QueueTechnicalImports()
    {
        if(ImportWorking)return;
        foreach(var source in ImportConversations.Where(x=>x.Technical&&x.MessageCount>0).Take(Math.Max(0,100-ImportPlan.Count)))
            AddPlan(new(source.SourceId,1,source.MessageCount,NewTitle:source.Title[..Math.Min(200,source.Title.Length)],
                DestinationId:Guid.NewGuid()),source.Title);
    }

    private void AddPlan(ImportAssociation association,string title)
    {
        if(ImportPlan.Count>=100){ImportStatus="Massimo 100 associazioni per commit.";return;}
        pendingImportCommit=null;
        var target=association.ReferenceOnly?"riferimento":association.ExistingCaseId is { } id?
            ImportTargets.FirstOrDefault(x=>x.Id==id)?.Reference??"caso esistente":"nuovo caso";
        ImportPlan.Add(new(association,$"{title} · {association.Start}–{association.End} → {target}"));
    }

    [RelayCommand] private void RemoveImportDraft(ImportDraft? draft)
    {
        if(!ImportWorking&&draft is not null){ImportPlan.Remove(draft);pendingImportCommit=null;}
    }

    [RelayCommand] private Task CommitImportPlanAsync()=>RunImportAsync(async token=>
    {
        if(SelectedImportBatch is not { } batch||ImportPlan.Count==0)return;
        if(!Confirm($"Confermare le {ImportPlan.Count} associazioni elencate? I messaggi saranno conservati come evidenza importata."))return;
        pendingImportCommit??=new(Guid.NewGuid(),batch.Id,ImportPlan.Select(x=>x.Association).ToArray());
        var report=await importService.CommitAsync(pendingImportCommit,token);
        foreach(var target in report.Destinations.Where(x=>!x.ReferenceOnly&&x.Added>0))
            hubEvents.Publish(new("changed",target.Id));
        ImportedDestinations=report.Destinations;
        ImportStatus=$"{report.Destinations.Sum(x=>x.Added)} messaggi aggiunti · {report.Destinations.Sum(x=>x.Duplicates)} duplicati · "+
            $"{report.ConflictingDuplicates} divergenze conservate · {report.MissingAssets} allegati indisponibili.";
        ImportPlan.Clear();pendingImportCommit=null;
        ImportTargets=await repository.SearchAsync(new(),token);
    });

    [RelayCommand] private Task ResumeImportAssetsAsync()=>RunImportAsync(async token=>
    {
        if(SelectedImportBatch is not { } batch)return;
        var failed=await importService.ResumeAssetsAsync(batch.Id,token);
        ImportStatus=failed==0?"Nessun allegato in attesa.":$"{failed} allegati restano indisponibili.";
    });

    [RelayCommand] private Task DiscardImportBatchAsync()=>RunImportAsync(async token=>
    {
        if(SelectedImportBatch is not { } batch||!Confirm("Rimuovere lo staging e gli allegati non ancora importati? I commit salvati restano disponibili."))return;
        await importStore.DiscardImportAsync(batch.Id,token);
        await ReloadImportBatches(null,token);
        ImportStatus="Staging rimosso.";
    });

    [RelayCommand] private Task AnalyzeImportRangeAsync()=>RunImportAsync(async token=>
    {
        if(SelectedImportBatch is not { } batch||SelectedImportConversation is not { } conversation)return;
        var review=await importAnalysis.PrepareAsync(batch.Id,conversation.SourceId,ImportStart,ImportEnd,token);
        var editor=new ImportReviewEdit(review.Evidence);
        var accepted=false;
        new EditorWindow("Rivedi analisi di importazione",editor,[new("Evidence","Testo selezionato e riferimenti",true)],
            ()=>{accepted=true;return Task.CompletedTask;},saveLabel:"Approva invio",
            description:$"{review.Settings.Provider} · {review.Settings.EffectiveMemoryModel} · Solo gratuiti: {review.Settings.FreeOnly}\n"+
                $"Tetti unitari USD: {review.Settings.MaxPromptPrice} / {review.Settings.MaxCompletionPrice}; richiesta {review.Settings.MaxRequestPrice}.\n"+
                "Controlla nomi, credenziali e informazioni private. Nessun allegato sarà incluso.\n"+ImportAnalysisService.Instructions).ShowDialog();
        if(!accepted)return;
        var result=await importAnalysis.AnalyzeApprovedAsync(review,editor.Evidence,accepted,token);
        if(SelectedImportBatch?.Id==batch.Id&&SelectedImportConversation?.SourceId==conversation.SourceId)
            ImportProposals=result;
        ImportStatus="Proposte da verificare. Nessuna associazione applicata.";
    });
    [RelayCommand] private void UseImportProposal(ImportAnalysisProposal? proposal)
    {
        if(proposal is null||ImportWorking)return;
        ImportStart=proposal.Start;ImportEnd=proposal.End;
        if(proposal.Kind=="title")ImportTitle=proposal.Summary[..Math.Min(200,proposal.Summary.Length)];
        PreviewImportRange();
    }

    [RelayCommand] private Task OpenImportedDestinationAsync(ImportedDestination? destination)=>
        destination is {ReferenceOnly:false}?OpenLabSourceCase(destination.Id):Task.CompletedTask;
    [RelayCommand] private Task SearchImportReferencesAsync()=>RunAsync(async()=>
        ImportReferences=await importStore.SearchImportReferencesAsync(ReferenceSearch));
    [RelayCommand] private void ShowImportReference()
    {
        if(SelectedImportReference is { } draft)
            ShowLabText(draft.Title,string.Join("\n\n",draft.Messages.Take(100).Select(x=>x.Text)));
    }

    private async Task RunImportAsync(Func<CancellationToken,Task> action)
    {
        if(ImportWorking)return;
        using var cancel=new CancellationTokenSource();
        importCancellation=cancel;ImportWorking=true;ImportProgress=0;
        try{await action(cancel.Token);}
        catch(OperationCanceledException){ImportStatus="Operazione annullata. I commit completati e gli allegati in attesa restano recuperabili.";}
        catch(Exception ex){ImportStatus=ex.Message;}
        finally{importCancellation=null;ImportWorking=false;}
    }
}
