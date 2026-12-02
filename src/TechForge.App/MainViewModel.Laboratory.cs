using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TechForge.Core;

namespace TechForge.App;

public sealed record LabDimensionChoice(LabDimension Dimension,string Label);
public sealed record LabMetricView(LabMetric Metric)
{
    public string Value => Metric.Key=="duration" ? (Metric.CalendarDays is { } days?$"{days:N1} giorni":"—") :
        Metric.Denominator is { } denominator ? (denominator==0?"—":$"{(double)Metric.Count/denominator:P1} · {Metric.Count}/{denominator}") :
        Metric.Count.ToString("N0");
    public LabFilter? Denominator => Metric.DenominatorKey is { } key?new(LabDimension.Metric,key):null;
}
public sealed record LabBar(LabBucket Bucket,double Maximum,string Label);
public sealed record ActiveLabFilter(LabFilter Filter,string Label);
public sealed class KnowledgeEdit(string text) { public string Summary { get; set; }=text; }

public sealed partial class MainViewModel
{
    private CancellationTokenSource? labQueryCancel;
    private IReadOnlyList<LabBucket> latestLabBuckets=[];
    [ObservableProperty] private DateTime? labFrom;
    [ObservableProperty] private DateTime? labThrough;
    [ObservableProperty] private string labSearch="";
    [ObservableProperty] private string labSymptom="";
    [ObservableProperty] private int labPageNumber;
    [ObservableProperty] private string labStatus="";
    [ObservableProperty] private bool labCanNext;
    [ObservableProperty] private bool labCanPrevious;
    [ObservableProperty] private IReadOnlyList<LabMetricView> labMetrics=[];
    [ObservableProperty] private IReadOnlyList<LabBar> labBars=[];
    [ObservableProperty] private IReadOnlyList<LabCase> labCases=[];
    [ObservableProperty] private IReadOnlyList<LabKnowledge> labKnowledge=[];
    [ObservableProperty] private IReadOnlyList<LabPattern> labPatterns=[];
    [ObservableProperty] private LabKnowledge? selectedLabKnowledge;
    [ObservableProperty] private LabDimensionChoice? selectedLabDimension;
    public ObservableCollection<ActiveLabFilter> LabFilters { get; }=[];
    public IReadOnlyList<LabDimensionChoice> LabDimensions { get; }=
    [
        new(LabDimension.Month,"Ricevute per mese"), new(LabDimension.Device,"Categoria dispositivo"),
        new(LabDimension.Manufacturer,"Produttore"),new(LabDimension.Model,"Modello"),new(LabDimension.OperatingSystem,"Sistema operativo"),
        new(LabDimension.ConfirmedFault,"Classificazioni confermate"),new(LabDimension.SuspectedFault,"Classificazioni sospette"),
        new(LabDimension.Component,"Componenti"),new(LabDimension.Intervention,"Interventi"),
        new(LabDimension.Outcome,"Esito registrato"),new(LabDimension.Lifecycle,"Stato"),
        new(LabDimension.Capability,"Capacità diagnostica"),new(LabDimension.Verification,"Stato dell'evidenza"),
        new(LabDimension.Duration,"Durata di calendario")
    ];

    partial void OnSelectedLabDimensionChanged(LabDimensionChoice? value)=>UpdateBars();

    private void UpdateBars()
    {
        var dimension=SelectedLabDimension?.Dimension??LabDimension.Month;
        var rows=latestLabBuckets.Where(x=>x.Dimension==dimension).ToArray();
        var max=rows.Select(x=>x.Cases).DefaultIfEmpty(1).Max();
        LabBars=rows.Select(x=>new LabBar(x,max,DisplayBucket(x))).ToArray();
    }

    private static string DisplayBucket(LabBucket item)=>item.Dimension switch
    {
        LabDimension.Device when Enum.TryParse<DeviceCategory>(item.Key,out var category)=>
            Italian.Categories.First(x=>Equals(x.Value,category)).Label,
        LabDimension.Outcome when Enum.TryParse<RepairOutcome>(item.Key,out var outcome)=>
            Italian.Outcomes.First(x=>Equals(x.Value,outcome)).Label,
        LabDimension.Lifecycle when Enum.TryParse<RepairStatus>(item.Key,out var status)=>status==RepairStatus.Completed?"Conclusa":Italian.Status(status),
        LabDimension.Capability=>DiagnosticRegistry.Available.FirstOrDefault(x=>x.Id==item.Key)?.Description??item.Label,
        _=>item.Label
    };

    [RelayCommand] private Task SearchLaboratoryAsync(){LabPageNumber=0;return RefreshLaboratoryAsync();}
    [RelayCommand] private Task NextLabPageAsync(){if(LabCanNext) LabPageNumber++;return RefreshLaboratoryAsync();}
    [RelayCommand] private Task PreviousLabPageAsync(){if(LabCanPrevious) LabPageNumber--;return RefreshLaboratoryAsync();}
    [RelayCommand] private Task ResetLaboratoryAsync()
    {
        LabFrom=LabThrough=null;LabSearch=LabSymptom="";LabFilters.Clear();
        return SearchLaboratoryAsync();
    }
    [RelayCommand] private Task RemoveLabFilterAsync(ActiveLabFilter? filter)
    {
        if(filter is not null) LabFilters.Remove(filter);
        return SearchLaboratoryAsync();
    }
    [RelayCommand] private Task SelectLabBucketAsync(LabBar? bar)=>bar is null?Task.CompletedTask:AddLabFilter(bar.Bucket.Source,bar.Label);
    [RelayCommand] private Task SelectLabMetricAsync(LabMetricView? view)=>view is null?Task.CompletedTask:AddLabFilter(view.Metric.Source,view.Metric.Label);
    [RelayCommand] private Task SelectLabDenominatorAsync(LabMetricView? view)=>view?.Denominator is { } filter?
        AddLabFilter(filter,"Esiti nel denominatore"):Task.CompletedTask;

    private Task AddLabFilter(LabFilter filter,string label)
    {
        if(LabFilters.All(x=>x.Filter!=filter)) LabFilters.Add(new(filter,label));
        return SearchLaboratoryAsync();
    }

    private async Task RefreshLaboratoryAsync()
    {
        labQueryCancel?.Cancel();
        using var request=new CancellationTokenSource();
        labQueryCancel=request;
        var page=Page;
        SelectedLabDimension??=LabDimensions[0];
        LabStatus="Lettura archivio locale…";
        LabCanNext=LabCanPrevious=false;
        var query=new LabQuery(LabFrom is { } from?DateOnly.FromDateTime(from):null,
            LabThrough is { } through?DateOnly.FromDateTime(through):null,LabSearch,LabSymptom,LabFilters.Select(x=>x.Filter).ToArray(),LabPageNumber);
        try
        {
            var analytics=await laboratory.AnalyzeAsync(page=="Knowledge Base"
                ?query with { Filters=[..query.Filters!,new(LabDimension.Metric,"knowledge")] }:query,request.Token);
            var knowledge=page=="Knowledge Base"?await laboratory.SearchKnowledgeAsync(query,request.Token):null;
            var patterns=knowledge is null?[]:await laboratory.SearchPatternsAsync(query,request.Token);
            if(request.IsCancellationRequested||Page!=page) return;
            LabMetrics=analytics.Metrics.Select(x=>new LabMetricView(x)).ToArray();
            latestLabBuckets=analytics.Buckets;
            UpdateBars();
            LabCases=analytics.Cases.Items;
            LabKnowledge=knowledge?.Items??[];
            LabPatterns=patterns;
            SelectedLabKnowledge=null;
            var count=knowledge?.Count??analytics.Cases.Count;
            LabCanPrevious=LabPageNumber>0;
            LabCanNext=(LabPageNumber+1)*LabPage<LabCase>.Size<count;
            if(count==0)
                LabStatus=page=="Knowledge Base"?"Nessuna scheda per questi filtri. La conoscenza emerge dai riscontri e interventi salvati.":"Nessuna lavorazione per questi filtri.";
            else
                LabStatus=$"{count:N0} risultati · pagina {LabPageNumber+1}";
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested){ }
        catch(Exception ex){if(!request.IsCancellationRequested&&Page==page) LabStatus=ex.Message;}
        finally { if(ReferenceEquals(request,labQueryCancel)) labQueryCancel=null; }
    }

    [RelayCommand] private Task OpenLabCaseAsync(LabCase? row)=>row is null?Task.CompletedTask:OpenLabSourceCase(row.Id);
    [RelayCommand] private Task OpenKnowledgeCaseAsync(LabKnowledge? row)=>row is null?Task.CompletedTask:OpenLabSourceCase(row.CaseId);
    [RelayCommand] private void OpenLabPattern(LabPattern? pattern)
    {
        if(pattern is null)return;
        foreach(var filter in pattern.Sources.Where(filter=>LabFilters.All(x=>x.Filter!=filter)))
        {
            var label=latestLabBuckets.FirstOrDefault(x=>x.Source==filter)?.Label??
                LabMetrics.FirstOrDefault(x=>x.Metric.Source==filter)?.Metric.Label??filter.Key;
            LabFilters.Add(new(filter,label));
        }
        Page="Analytics";
    }

    private Task OpenLabSourceCase(Guid id)=>RunAsync(async()=>
    {
        var source=await repository.GetAsync(id);
        if(source is not null) await OpenConversationAsync(new CaseRow(source));
    });

    [RelayCommand] private Task InspectKnowledgeSourceAsync(KnowledgeSource? reference)=>RunAsync(async()=>
    {
        if(reference is null || SelectedLabKnowledge is not { } entry) return;
        var source=await repository.GetAsync(entry.CaseId);
        if(source is null) return;
        if(source.Attachments.Any(x=>x.Id==reference.Id))
        {
            await OpenConversationAsync(new CaseRow(source));
            SelectedAttachment=AttachmentItems.FirstOrDefault(x=>x.Attachment.Id==reference.Id);
            await PreviewAttachmentAsync();
            return;
        }
        var message=source.Messages.FirstOrDefault(x=>x.Id==reference.Id)?.Content;
        var test=source.Tests.FirstOrDefault(x=>x.Id==reference.Id);
        var action=source.Interventions.FirstOrDefault(x=>x.Id==reference.Id);
        var text=message??(test is not null?test.Name+"\n"+test.ObservedResult:null)??
            (action is not null?action.Description+"\n"+action.Result:null)??
            source.Memory.FirstOrDefault(x=>x.Id==reference.Id)?.Value;
        if(text is null) { await OpenLabSourceCase(source.Id); return; }
        ShowLabText(reference.Kind+" · "+source.Reference,text);
    });

    [RelayCommand] private Task ShowLabKnowledgeHistoryAsync(LabKnowledge? entry)=>RunAsync(async()=>
    {
        if(entry is null)return;
        var history=await laboratory.KnowledgeHistoryAsync(entry.Id);
        var text=string.Join("\n\n",history.Select(revision=>
            $"Revisione {revision.Revision} · {revision.RevisedAtUtc.UtcDateTime:g} UTC\n"+
            (revision.Rejected?"Scheda ritirata\n":"")+revision.Summary));
        ShowLabText("Revisioni · "+entry.Reference,text);
    });

    private static void ShowLabText(string title,string text)
    {
        var preview=new Window{Title=title,Owner=Application.Current.MainWindow,
            Style=(Style)Application.Current.FindResource(typeof(Window)),
            Width=650,Height=420,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new System.Windows.Controls.TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,Margin=new Thickness(14)}};
        preview.ShowDialog();
    }

    [RelayCommand] private Task EditLabKnowledgeAsync(LabKnowledge? entry)=>RunAsync(()=>
    {
        if(entry is null) return Task.CompletedTask;
        var draft=new KnowledgeEdit(entry.Summary);
        new EditorWindow("Correggi sintesi derivata",draft,[new(nameof(KnowledgeEdit.Summary),"Sintesi tecnica senza dati personali",true)],async()=>
        {
            await laboratory.CorrectKnowledgeAsync(new(entry.Id,entry.Revision,draft.Summary,false));
            await RefreshLaboratoryAsync();
        }).ShowDialog();
        return Task.CompletedTask;
    });

    [RelayCommand] private Task RejectLabKnowledgeAsync(LabKnowledge? entry)=>RunAsync(async()=>
    {
        if(entry is null||!Confirm("Scartare questa scheda derivata? Le fonti e le revisioni restano disponibili.")) return;
        await laboratory.CorrectKnowledgeAsync(new(entry.Id,entry.Revision,"",true));
        await RefreshLaboratoryAsync();
    });
}
