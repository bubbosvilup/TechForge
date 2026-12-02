using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TechForge.AI;
using TechForge.Core;
namespace TechForge.App;

public sealed partial class MainViewModel
{
    private sealed class Activity
    {
        public CancellationTokenSource Cancellation { get; }=new();
        public string Text { get; set; }="";
        public string Stage { get; set; }="Preparazione richiesta";
    }
    private readonly Dictionary<Guid,Activity> activeAi=[];
    private readonly Dictionary<Guid,string> aiNotices=[];
    public ObservableCollection<TechnicalMemory> MemoryItems { get; }=[];
    [ObservableProperty] private string aiConfigurationStatus="AI non configurata · conversazioni locali disponibili";
    [ObservableProperty] private string aiStatus="";
    [ObservableProperty] private string streamingText="";
    [ObservableProperty] private bool isAiRunning;
    [ObservableProperty] private bool reviewNextRequest;
    public bool HasActiveAiRequests=>activeAi.Count>0||aiEngine.HasActiveRequests;
    private bool CanAskAi()=>SelectedCase is {IsArchived:false} item && !activeAi.ContainsKey(item.Id)&&!aiEngine.IsRunning(item.Id);
    private bool CanCancelAi()=>SelectedCase is { } item && (activeAi.ContainsKey(item.Id)||aiEngine.IsRunning(item.Id));
    private bool CanRetryAi()=>CanAskAi()&&SelectedCase!.Messages.Any(m=>m.Role==ChatRole.Assistant&&m.Completion!=MessageCompletion.Complete);
    public void CancelAllAi(){foreach(var activity in activeAi.Values)activity.Cancellation.Cancel();aiEngine.CancelAll();}
    private void RefreshAiUi()
    {
        var id=SelectedCase?.Id;
        if(id is not null&&activeAi.TryGetValue(id.Value,out var activity)){IsAiRunning=true;StreamingText=activity.Text;AiStatus=activity.Stage;}
        else if(id is not null&&aiEngine.IsRunning(id.Value)){IsAiRunning=true;AiStatus="Richiesta AI su Hub, anche da un altro dispositivo";}
        else{IsAiRunning=false;StreamingText="";AiStatus=id is null?"":aiNotices.GetValueOrDefault(id.Value,"");}
        AskAiCommand.NotifyCanExecuteChanged();RetryAiCommand.NotifyCanExecuteChanged();CancelAiCommand.NotifyCanExecuteChanged();
    }
    private async Task RefreshAiConfigurationAsync()
    {
        try
        {
            var settings=await aiConfiguration.LoadAsync();var key=await aiConfiguration.GetCredentialAsync(settings.Provider);
            AiConfigurationStatus=(settings.Provider!="OpenAI"||settings.EnableOpenAiApi)&&settings.ExternalConsent&&!string.IsNullOrWhiteSpace(settings.Model)&&!string.IsNullOrWhiteSpace(key)?$"{settings.Provider} · {settings.Model} · API a consumo":"AI non configurata · conversazioni locali disponibili";
        }
        catch{AiConfigurationStatus="Configurazione AI non disponibile · i casi locali restano utilizzabili";}
    }
    [RelayCommand] private Task ConfigureAiAsync()=>RunAsync(async()=>
    {
        var settings=await aiConfiguration.LoadAsync();new AiSettingsWindow(settings,aiConfiguration,aiProviders).ShowDialog();await RefreshAiConfigurationAsync();
    });
    [RelayCommand(CanExecute=nameof(CanAskAi),AllowConcurrentExecutions=true)] private Task AskAiAsync()=>BeginAi(false);
    [RelayCommand(CanExecute=nameof(CanRetryAi),AllowConcurrentExecutions=true)] private Task RetryAiAsync()=>BeginAi(true);
    [RelayCommand(CanExecute=nameof(CanCancelAi))] private void CancelAi(){if(SelectedCase is { } item){aiEngine.CancelCase(item.Id);if(activeAi.TryGetValue(item.Id,out var activity))activity.Cancellation.Cancel();}}
    private async Task BeginAi(bool retry)
    {
        if(SelectedCase is not {IsArchived:false} selected||activeAi.ContainsKey(selected.Id))return;
        var caseId=selected.Id;var activity=new Activity();activeAi[caseId]=activity;RefreshAiUi();RefreshCommands();
        try
        {
            PreparedTurn? prepared=null;
            await RunAsync(async()=>
            {
                Guid trigger;
                var images=AttachmentItems.Where(a=>a.SendToAi).Select(a=>a.Attachment.Id).ToList();
                if(retry)
                {
                    var failed=(await aiRuns.ListAsync(caseId)).LastOrDefault(r=>r.Purpose==AiPurpose.Conversation&&r.Status is AiRunStatus.Failed or AiRunStatus.Cancelled or AiRunStatus.Interrupted or AiRunStatus.Incomplete);
                    trigger=failed?.TriggerMessageId??throw new ArgumentException("Nessuna richiesta fallita da riprovare.");
                }
                else if(!string.IsNullOrWhiteSpace(Draft)||images.Count>0||selected.Messages.All(m=>m.Role!=ChatRole.Technician||m.Kind==MessageKind.ImportedMessage))
                {
                    var copy=TechForge.Infrastructure.SqliteRepairRepository.Clone(selected);
                    var content=string.IsNullOrWhiteSpace(Draft)?"Analizza le immagini selezionate e suggerisci la prossima azione utile.":Draft;
                    if(string.IsNullOrWhiteSpace(Draft)&&images.Count==0)throw new ArgumentException("Scrivere un messaggio oppure selezionare un'immagine.");
                    var message=copy.AddTechnicianMessage(content,ComposerMode==ComposerMode.Note?MessageKind.TechnicalNote:MessageKind.UserMessage,ComposerMode switch{ComposerMode.Command=>MessageContentType.Command,ComposerMode.DiagnosticResult=>MessageContentType.DiagnosticResult,_=>MessageContentType.Text});
                    trigger=message.Id;var saved=await repository.SaveAsync(copy,activity.Cancellation.Token);Draft="";drafts[caseId]=("",ComposerMode.Text);await SavedAsync(saved);
                }
                else trigger=selected.Messages.Last(m=>m.Role==ChatRole.Technician&&m.Kind!=MessageKind.ImportedMessage).Id;
                prepared=await aiEngine.PrepareAsync(caseId,trigger,images,retry,activity.Cancellation.Token);
                var manualHistory=IncludeHistoricalNext;
                if ((manualHistory||prepared.Settings.Historical.Automatic) &&
                    await repository.GetAsync(caseId,activity.Cancellation.Token) is { } current)
                {
                    var previous=(await aiRuns.ListAsync(caseId,activity.Cancellation.Token))
                        .Where(x=>x.Status==AiRunStatus.Completed && x.Purpose==AiPurpose.Conversation)
                        .TakeLast(3).SelectMany(x=>x.HistoricalSources).ToArray();
                    await historical.IncludeAsync(prepared,current,manualHistory?[]:previous,activity.Cancellation.Token,manualHistory);
                    if (manualHistory && SelectedCase?.Id==caseId) IncludeHistoricalNext=false;
                    if (SelectedCase?.Id==caseId) HistoricalCards=prepared.HistoricalItems;
                }
                if(prepared.HistoricalItems.Count>0||prepared.Settings.ReviewEveryRequest||prepared.ContainsMachineEvidence||prepared.ContainsImportedEvidence||images.Count>0||ReviewNextRequest)
                {if(new OutgoingReviewWindow(prepared).ShowDialog()!=true)prepared=null;}
                else{prepared.Approved=true;prepared.ImagesReviewed=true;}
            });
            if(prepared is null)return;
            var progress=new Progress<AiProgress>(p=>
            {
                if(p.CaseId!=caseId)return;activity.Text=p.Text;activity.Stage=p.Stage;RefreshAiUi();
            });
            var result=await aiEngine.GenerateAsync(prepared,progress,activity.Cancellation.Token);
            aiNotices[caseId]=result.Notice.Length>0?result.Notice:result.Status==AiRunStatus.Completed?"Risposta AI salvata.":"Richiesta non completata. Riprova AI avvia un nuovo tentativo a consumo.";
            await RunAsync(async()=>{if(SelectedCase?.Id==caseId)await SavedAsync((await repository.GetAsync(caseId))!);else await ReloadAsync();});
        }
        catch(OperationCanceledException){aiNotices[caseId]="Richiesta annullata; il messaggio tecnico è conservato.";}
        catch(ProviderException ex){aiNotices[caseId]=ex.Message;}
        catch(StorageException ex){aiNotices[caseId]=ex.Message;}
        catch{aiNotices[caseId]="Operazione AI non riuscita. Il messaggio locale è conservato; verificare configurazione e connessione.";}
        finally{activeAi.Remove(caseId);activity.Cancellation.Dispose();RefreshAiUi();RefreshCommands();}
    }
    private sealed class MemoryEdit { public string Value { get; set; }=""; }
    [RelayCommand] private Task ReviewMemoryAsync(TechnicalMemory? memory)=>RunAsync(async()=>
    {
        if(SelectedCase is not {IsArchived:false} item||memory is null)return;
        var edit=new MemoryEdit{Value=memory.Value};
        new EditorWindow("Conferma o correggi la memoria · fonti originali conservate",edit,[new("Value","Valore proposto o correzione del tecnico",true)],async()=>
        {if(string.IsNullOrWhiteSpace(edit.Value)||edit.Value.Length>2000)throw new ArgumentException("Inserire un valore non vuoto di massimo 2000 caratteri, oppure usare Scarta.");await aiEngine.ReviewMemoryAsync(item.Id,memory.Id,true,edit.Value);await SavedAsync((await repository.GetAsync(item.Id))!);},height:410,saveLabel:"Conferma memoria").ShowDialog();await Task.CompletedTask;
    });
    [RelayCommand] private Task RejectMemoryAsync(TechnicalMemory? memory)=>RunAsync(async()=>
    {if(SelectedCase is not {IsArchived:false} item||memory is null)return;await aiEngine.ReviewMemoryAsync(item.Id,memory.Id,false);await SavedAsync((await repository.GetAsync(item.Id))!);});
    [RelayCommand] private void ShowMemorySources(TechnicalMemory? memory)
    {
        if(SelectedCase is not { } item||memory is null)return;
        var sources=string.Join("\n\n",item.Messages.Where(m=>memory.SourceMessageIds.Contains(m.Id)).Select(m=>$"{m.CreatedAtUtc:O} · {m.Role}\n{m.Content}"));
        sources+="\n\nImmagini: "+string.Join(", ",item.Attachments.Where(a=>memory.SourceAttachmentIds.Contains(a.Id)).Select(a=>a.OriginalName));
        sources+=$"\n\nCitazione estratta: {memory.Quote}\nValore precedente: {memory.PreviousValue}\nProvider/modello: {memory.Provider} / {memory.Model}\nSchema: {memory.SchemaVersion}";
        new Window{Title="Fonti locali della memoria",Owner=Application.Current.MainWindow,Style=(Style)Application.Current.FindResource(typeof(Window)),Width=720,Height=600,Content=new TextBox{Text=sources,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(20)}}.ShowDialog();
    }
    [RelayCommand] private void OpenCitation(WebCitation? citation)
    {
        if(citation is null||!Uri.TryCreate(citation.Url,UriKind.Absolute,out var uri)||uri.Scheme!="https")return;
        try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}catch{Error="Impossibile aprire la fonte web.";}
    }
    [RelayCommand] private Task ShowUsageAsync()=>RunAsync(async()=>
    {
        var usage=await aiRuns.UsageAsync();var text=string.Join("\n\n",usage.Select(u=>$"{u.TimestampUtc:O} · {u.Provider} / {u.Model} · {u.Purpose} / {u.Status}\nInput: {u.InputTokens?.ToString()??"non fornito"} · output: {u.OutputTokens?.ToString()??"non fornito"} · cache: {u.CachedTokens?.ToString()??"non fornito"}"));
        new Window{Title="Utilizzo richieste · nessuna stima monetaria",Owner=Application.Current.MainWindow,Style=(Style)Application.Current.FindResource(typeof(Window)),Width=760,Height=600,Content=new TextBox{Text=text.Length>0?text:"Nessuna richiesta registrata.",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(20)}}.ShowDialog();
    });
}
