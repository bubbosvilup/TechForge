using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TechForge.Core;
using TechForge.Infrastructure;
using TechForge.AI;
using TechForge.Mobile;

namespace TechForge.App;

public sealed record CaseRow(RepairCase Case)
{
    public Guid Id => Case.Id;
    public string Label => $"{Case.Reference}\n{Case.Title}";
    public string Detail => $"{Italian.Status(Case.Status)} · {Italian.Priority(Case.Priority)}";
}
public sealed partial class AttachmentItem(Attachment attachment, BitmapSource? thumbnail, string error) : ObservableObject
{
    public Attachment Attachment { get; }=attachment;
    public BitmapSource? Thumbnail { get; }=thumbnail;
    public string Error { get; }=error;
    [ObservableProperty] private bool sendToAi;
    public string Label => Attachment.OriginalName;
    public string Detail => $"{Attachment.MediaType} · {Attachment.SizeBytes:N0} byte · {Attachment.Source}";
}
public sealed record ClassificationRow(Classification Classification, CaseClassification? Assignment)
{
    public string Label => $"{Classification.Group} / {Classification.Label}";
}

public sealed partial class MainViewModel(IRepairRepository repository, IAttachmentService attachments, LocalDataOptions options, AiEngine aiEngine, IAiConfiguration aiConfiguration, IAiRunStore aiRuns, IEnumerable<IAiProvider> aiProviders, HubEvents hubEvents, ILaboratoryIntelligence laboratory, HistoricalContext historical, IntelligenceEngine intelligence, IIntelligenceStore intelligenceStore, IConversationImportStore importStore, ConversationImportParser importParser, ConversationImportService importService, ImportAnalysisService importAnalysis) : ObservableObject
{
    public string[] Navigation { get; } = ["Conversazioni", "Archivio", "Dashboard", "Analytics", "Knowledge Base", "Intelligence", "Importa conversazioni", "Dispositivi", "Impostazioni"];
    public string[] AdvancedTabs { get; } = ["Diagnostica", "Hardware", "Cronologia", "Report"];
    public Choice<ComposerMode>[] ComposerModes { get; } = [new(ComposerMode.Text,"Messaggio"),new(ComposerMode.Note,"Nota locale"),new(ComposerMode.Command,"Comando / codice"),new(ComposerMode.DiagnosticResult,"Risultato diagnostico")];
    public Choice<RepairStatus?>[] StatusFilters { get; } = [new(null,"Tutti gli stati"), .. Italian.Statuses.Select(c => new Choice<RepairStatus?>(c.Value,c.Label))];
    public Choice<RepairPriority?>[] PriorityFilters { get; } = [new(null,"Tutte le priorità"), .. Italian.Priorities.Select(c => new Choice<RepairPriority?>(c.Value,c.Label))];
    public ObservableCollection<CaseRow> Cases { get; } = [];
    public ObservableCollection<CaseRow> RecentCases { get; } = [];
    public ObservableCollection<ChatMessage> Messages { get; } = [];
    public ObservableCollection<object> ConversationEntries { get; } = [];
    public ObservableCollection<CaseEvent> Events { get; } = [];
    public ObservableCollection<DiagnosticTest> Tests { get; } = [];
    public ObservableCollection<DiagnosticHypothesis> Hypotheses { get; } = [];
    public ObservableCollection<HardwareComponent> Hardware { get; } = [];
    public ObservableCollection<RepairIntervention> Interventions { get; } = [];
    public ObservableCollection<AttachmentItem> AttachmentItems { get; } = [];
    public ObservableCollection<ClassificationRow> Classifications { get; } = [];
    private readonly Dictionary<Guid, (string Text, ComposerMode Mode)> drafts = [];
    private int loadGeneration;
    private int busyOperations;
    private bool changingPageAfterSave;
    private bool synchronizingSelection;
    [ObservableProperty] private string page = "Conversazioni";
    [ObservableProperty] private string tab = "Diagnostica";
    [ObservableProperty] private bool isContextVisible = true;
    [ObservableProperty] private ComposerMode composerMode;
    [ObservableProperty] private CaseRow? selectedSummary;
    [ObservableProperty] private RepairCase? selectedCase;
    [ObservableProperty] private string draft = "";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private RepairStatus? statusFilter;
    [ObservableProperty] private RepairPriority? priorityFilter;
    [ObservableProperty] private string error = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private DashboardCounts counts = new(0,0,0,0);
    [ObservableProperty] private DiagnosticTest? selectedTest;
    [ObservableProperty] private DiagnosticHypothesis? selectedHypothesis;
    [ObservableProperty] private HardwareComponent? selectedHardware;
    [ObservableProperty] private RepairIntervention? selectedIntervention;
    [ObservableProperty] private AttachmentItem? selectedAttachment;
    public string DataDirectory { get; } = Path.GetFullPath(options.DirectoryPath);
    public bool HasUnsavedDrafts => !string.IsNullOrWhiteSpace(Draft) || drafts.Values.Any(s => !string.IsNullOrWhiteSpace(s.Text));
    private bool CanEdit() => SelectedCase is { IsArchived:false } item && !activeAi.ContainsKey(item.Id);
    private bool CanFinish() => CanEdit() && SelectedCase?.Status is not RepairStatus.Completed and not RepairStatus.Unrepairable;
    private bool HasCase() => SelectedCase is not null;
    private bool CanReopen() => SelectedCase?.Status is RepairStatus.Archived or RepairStatus.Completed or RepairStatus.Unrepairable;
    private bool CanSaveNote() => CanEdit() && !string.IsNullOrWhiteSpace(Draft);
    private bool CanEditTest() => CanEdit() && SelectedTest is not null;
    private bool CanEditHypothesis() => CanEdit() && SelectedHypothesis is not null;
    private bool CanEditHardware() => CanEdit() && SelectedHardware is not null;
    private bool CanEditIntervention() => CanEdit() && SelectedIntervention is not null;
    private bool CanPreview() => SelectedAttachment is not null;
    private bool CanRemoveAttachment() => CanEdit() && SelectedAttachment is not null;
    private bool CanClassify(ClassificationRow? row) => CanEdit() && row is not null;
    private bool CanRemoveClassification(ClassificationRow? row) => CanEdit() && row?.Assignment is not null;
    private void RefreshCommands()
    {
        foreach (var command in new IRelayCommand[] { EditCaseCommand,ArchiveCommand,ReopenCommand,SaveNoteCommand,AddTestCommand,EditTestCommand,AddHypothesisCommand,EditHypothesisCommand,AddHardwareCommand,EditHardwareCommand,AddInterventionCommand,EditInterventionCommand,PickAttachmentsCommand,PasteImageCommand,PreviewAttachmentCommand,RemoveAttachmentCommand,ClassifyCommand,RemoveClassificationCommand,FinishCommand,OpenDetailsCommand,CorrectContextCommand,RemoveInlineAttachmentCommand,AskAiCommand,RetryAiCommand,CancelAiCommand }) command.NotifyCanExecuteChanged();
    }
    partial void OnDraftChanged(string value) => SaveNoteCommand.NotifyCanExecuteChanged();
    partial void OnSelectedTestChanged(DiagnosticTest? value) => EditTestCommand.NotifyCanExecuteChanged();
    partial void OnSelectedHypothesisChanged(DiagnosticHypothesis? value) => EditHypothesisCommand.NotifyCanExecuteChanged();
    partial void OnSelectedHardwareChanged(HardwareComponent? value) => EditHardwareCommand.NotifyCanExecuteChanged();
    partial void OnSelectedInterventionChanged(RepairIntervention? value) => EditInterventionCommand.NotifyCanExecuteChanged();
    partial void OnSelectedAttachmentChanged(AttachmentItem? value) { PreviewAttachmentCommand.NotifyCanExecuteChanged();RemoveAttachmentCommand.NotifyCanExecuteChanged(); }
    public string CaseHeading => SelectedCase is null ? "Apri una conversazione" : $"{SelectedCase.Title}";
    public string CaseSubtitle => SelectedCase is null ? "Un titolo, un'osservazione o una fotografia: inizia da qui." : $"{SelectedCase.Reference} · {Italian.Status(SelectedCase.Status)}";
    public string Context
    {
        get
        {
            if (SelectedCase is not { } item) return "Apri una conversazione per vedere il contesto disponibile.";
            var sections = new List<string>();
            Add("Dispositivo", $"{item.Manufacturer} {item.Model}".Trim(), string.Join('\n',item.Hardware.Select(h=>$"{h.Type}: {h.Description}")));
            Add("Sintomi riferiti",item.ReportedIssue);
            Add("Osservazioni del tecnico",item.ObservedSymptoms);
            Add("Riscontri confermati",item.ConfirmedFindings,item.ConfirmedDiagnosis);
            Add("Ipotesi e verifica",item.CurrentHypothesis,string.Join('\n',item.Hypotheses.Select(h=>$"{h.Description} ({Italian.Verification.First(v=>v.Value==h.Verification).Label})")));
            Add("Risultati registrati",string.Join('\n',item.Tests.TakeLast(3).Select(t=>$"{t.Name}: {Italian.Results.First(r=>r.Value==t.Result).Label}\n{t.ObservedResult}")));
            Add("Prossima azione",item.NextAction);
            if (item.Outcome != RepairOutcome.Unknown || item.Status is RepairStatus.Completed or RepairStatus.Unrepairable or RepairStatus.Archived)
                Add("Esito dichiarato",Italian.Outcomes.First(c=>c.Value==item.Outcome).Label);
            return sections.Count > 0 ? string.Join("\n\n",sections) : "Nessun contesto strutturato ancora. Descrivi ciò che osservi nella conversazione: compilare i dettagli è facoltativo.";
            void Add(string heading, params string[] values)
            {
                var content = string.Join('\n',values.Where(v=>!string.IsNullOrWhiteSpace(v)));
                if(content.Length>0)sections.Add($"{heading}\n{content}");
            }
        }
    }
    public string PageDescription => Page switch
    {


        "Dispositivi" => "Aprire Hub / dispositivi per avviare il server, associare smartphone o PC alla lavorazione corrente e revocare sessioni. Per LAN occorrono HTTPS e fiducia certificati configurati esplicitamente.",
        "Impostazioni" => $"Directory dati effettiva:\n{DataDirectory}\n\nDatabase: techforge.db\nAllegati originali: Attachments / identificatore lavorazione\n\nConfigurazione: LocalData__DirectoryPath prima dell'avvio. Le chiavi AI sono protette solo su questo Hub. Server e browser disponibili da Hub / dispositivi; LAN richiede HTTPS configurato. Report PDF e backup cifrati non disponibili.",
        _ => ""
    };
    public async Task InitializeAsync()
    {
        await repository.InitializeAsync();
        await aiEngine.RecoverInterruptedAsync();
        var warnings = await attachments.ReconcileAsync();
        await ReloadAsync();
        if (Cases.FirstOrDefault() is { } first)
        {
            synchronizingSelection = true; SelectedSummary = first; synchronizingSelection = false;
            await DisplayAsync(await repository.GetAsync(first.Id));
        }
        if (warnings.Count > 0) Error = string.Join("\n", warnings);
        await RefreshAiConfigurationAsync();
        StartHubSynchronization();
    }
    public async Task RunAsync(Func<Task> action)
    {
        busyOperations++; IsBusy = true; Error = "";
        try { await action(); }
        catch (OperationCanceledException) { Error = "Operazione annullata. Le modifiche non confermate non sono state salvate."; }
        catch (Exception ex) { Error = ex.Message; }
        finally { busyOperations--; IsBusy = busyOperations > 0; }
    }
    partial void OnPageChanged(string value)
    {
        OnPropertyChanged(nameof(PageDescription));
        if(value=="Importa conversazioni") _=LoadImportWorkspaceAsync();
        if(value=="Intelligence") _=ReloadIntelligenceAsync();
        if (value is "Analytics" or "Knowledge Base") { LabPageNumber=0; _=RefreshLaboratoryAsync(); }
        if (!changingPageAfterSave && value is "Conversazioni" or "Archivio") _ = RunAsync(async () =>
        {
            await ReloadAsync();
            var next = Cases.FirstOrDefault(c=>c.Id==SelectedCase?.Id) ?? Cases.FirstOrDefault();
            synchronizingSelection = true; SelectedSummary = next; synchronizingSelection = false;
            await DisplayAsync(next is null ? null : await repository.GetAsync(next.Id));
        });
    }
    partial void OnSelectedSummaryChanged(CaseRow? value)
    {
        if (synchronizingSelection) return;
        var generation = ++loadGeneration;
        if (SelectedCase is not null) drafts[SelectedCase.Id] = (Draft, ComposerMode);
        HistoricalCards=[]; PriorHistoricalSources=[]; HistoricalStatus=""; IncludeHistoricalNext=false; SelectedCase = null; ClearDetails();
        if (value is null) return;
        _ = RunAsync(async () =>
        {
            var item = await repository.GetAsync(value.Id);
            if (generation != loadGeneration) return;
            changingPageAfterSave = true;
            try { Page = item?.IsArchived == true ? "Archivio" : "Conversazioni"; } finally { changingPageAfterSave = false; }
            await DisplayAsync(item);
        });
    }
    partial void OnSelectedCaseChanged(RepairCase? value) { OnPropertyChanged(nameof(CaseHeading)); OnPropertyChanged(nameof(CaseSubtitle)); OnPropertyChanged(nameof(Context)); RefreshAiUi(); RefreshCommands(); }
    private void ClearDetails()
    {
        Messages.Clear(); ConversationEntries.Clear(); MemoryItems.Clear(); Tests.Clear(); Hypotheses.Clear(); Events.Clear(); Hardware.Clear(); Interventions.Clear(); AttachmentItems.Clear(); Classifications.Clear(); Draft = "";
        SelectedTest = null; SelectedHypothesis = null; SelectedHardware = null; SelectedIntervention = null; SelectedAttachment = null;
    }
    private async Task DisplayAsync(RepairCase? item)
    {
        if (SelectedCase is not null) drafts[SelectedCase.Id] = (Draft, ComposerMode);
        if(SelectedCase?.Id!=item?.Id) { HistoricalCards=[]; PriorHistoricalSources=[]; HistoricalStatus=""; IncludeHistoricalNext=false; }
        ClearDetails(); SelectedCase = item;
        if (item is null) return;
        var restored = drafts.GetValueOrDefault(item.Id, ("", ComposerMode.Text));
        Draft = restored.Item1; ComposerMode = restored.Item2;
        Fill(Messages,item.Messages); Fill(Tests,item.Tests); Fill(Hypotheses,item.Hypotheses); Fill(Events,item.Events);
        Fill(Hardware,item.Hardware); Fill(Interventions,item.Interventions);
        var taxonomy=await repository.GetClassificationsAsync();if(!ReferenceEquals(SelectedCase,item))return;
        foreach (var c in taxonomy) Classifications.Add(new(c,item.Classifications.FirstOrDefault(x=>x.ClassificationId==c.Id)));
        foreach (var a in item.Attachments)
        {
            try { var bitmap=await DecodeAsync(await attachments.ReadVerifiedAsync(item.Id,a.Id),160);if(!ReferenceEquals(SelectedCase,item))return;AttachmentItems.Add(new(a,bitmap,"")); }
            catch (Exception ex) { AttachmentItems.Add(new(a,null,ex.Message)); }
        }
        RebuildConversation(item);
        Fill(MemoryItems,item.Memory.Where(m=>m.State is not MemoryState.Superseded and not MemoryState.Rejected).TakeLast(12).Reverse());
        RefreshAiUi();
    }
    private void RebuildConversation(RepairCase item)
    {
        var linked = item.Messages.SelectMany(m=>m.AttachmentIds).ToHashSet();
        var diagnostics = DiagnosticCaseEvidence.Summaries(item.Messages);
        var extras = new List<(DateTimeOffset At,object Item)>();
        extras.AddRange(AttachmentItems.Where(a=>!linked.Contains(a.Attachment.Id)).Select(a=>(a.Attachment.CreatedAtUtc,(object)a)));
        extras.AddRange(item.Tests.Select(t=>(t.CreatedAtUtc,(object)new DiagnosticCard(t))));
        extras.AddRange(item.Events.Where(e=>e.Type is CaseEventType.Created or CaseEventType.Completed or CaseEventType.Reopened or CaseEventType.Archived).Select(e=>(e.CreatedAtUtc,(object)new ConversationEvent(e))));
        var queue = new Queue<(DateTimeOffset At,object Item)>(extras.OrderBy(x=>x.At));
        foreach (var message in item.Messages.OrderBy(m=>m.Sequence))
        {
            while(queue.TryPeek(out var next) && next.At<=message.CreatedAtUtc) ConversationEntries.Add(queue.Dequeue().Item);
            ConversationEntries.Add(new MessageView(message,AttachmentItems.Where(a=>message.AttachmentIds.Contains(a.Attachment.Id)).ToList(),
                diagnostics.GetValueOrDefault(message.Id)));
        }
        while(queue.Count>0)ConversationEntries.Add(queue.Dequeue().Item);
    }
    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items) { target.Clear(); foreach(var item in items) target.Add(item); }
    private async Task ReloadAsync()
    {
        var selectedId = SelectedCase?.Id;
        var summaries = await repository.SearchAsync(new(SearchText,StatusFilter,PriorityFilter,Page=="Archivio"));
        synchronizingSelection = true;
        try { Fill(Cases,summaries.Select(c=>new CaseRow(c))); SelectedSummary = Cases.FirstOrDefault(c=>c.Id==selectedId); }
        finally { synchronizingSelection = false; }
        Counts = await repository.GetDashboardAsync();
        var all = (await repository.SearchAsync(new())).Concat(await repository.SearchAsync(new(Archived:true)));
        Fill(RecentCases,all.OrderByDescending(c=>c.UpdatedAtUtc).Take(12).Select(c=>new CaseRow(c)));
    }
    private async Task SavedAsync(RepairCase saved)
    {
        await ReloadAsync();
        synchronizingSelection = true; SelectedSummary = Cases.FirstOrDefault(c=>c.Id==saved.Id); synchronizingSelection = false;
        await DisplayAsync(await repository.GetAsync(saved.Id));
    }
    [RelayCommand] private Task SearchAsync() => RunAsync(async () => { await ReloadAsync(); });
    [RelayCommand] private Task NewCaseAsync() => RunAsync(() =>
    {
        var item = new RepairCase { Title = "Nuova conversazione", IsTitleProvisional=true };
        new EditorWindow("Nuova conversazione",item,[new("Title","Titolo provvisorio")],async () =>
        {
            var saved = await repository.SaveAsync(item);
            changingPageAfterSave = true;
            try { Page = "Conversazioni"; SearchText = ""; StatusFilter = null; PriorityFilter = null; } finally { changingPageAfterSave = false; }
            await SavedAsync(saved);
        },height:300,saveLabel:"Inizia conversazione").ShowDialog();
        return Task.CompletedTask;
    });
    [RelayCommand] private void ToggleContext() => IsContextVisible = !IsContextVisible;
    [RelayCommand(CanExecute=nameof(HasCase))] private void OpenDetails()
    {
        Tab = "Diagnostica"; new CaseDetailsWindow(this).ShowDialog();
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task CorrectContextAsync() => RunAsync(() =>
    {
        var item = SqliteRepairRepository.Clone(SelectedCase!);
        new EditorWindow("Correggi contesto · tutto facoltativo",item,[new("Manufacturer","Produttore"),new("Model","Modello"),new("ReportedIssue","Sintomi riferiti",true),new("ObservedSymptoms","Osservazioni del tecnico",true),new("ConfirmedFindings","Riscontri confermati",true),new("CurrentHypothesis","Ipotesi da verificare",true),new("ConfirmedDiagnosis","Diagnosi confermata",true),new("NextAction","Prossima azione",true)],async()=>await SavedAsync(await repository.SaveAsync(item))).ShowDialog();
        return Task.CompletedTask;
    });
    [RelayCommand(CanExecute=nameof(CanFinish))] private Task FinishAsync() => RunAsync(() =>
    {
        var item = SqliteRepairRepository.Clone(SelectedCase!); var edit = new FinishCaseEdit { Outcome = item.Outcome };
        new EditorWindow("Concludi intervento · l'esito resta una scelta esplicita",edit,[new("Outcome","Esito (può restare sconosciuto)",Choices:Italian.Outcomes)],async()=>
        {
            item.Outcome = edit.Outcome; item.ChangeStatus(RepairStatus.Completed);
            await SavedAsync(await repository.SaveAsync(item));
        },height:330,saveLabel:"Conferma conclusione").ShowDialog(); return Task.CompletedTask;
    });
    [RelayCommand] private void CopyCode(string? text)
    {
        try { if(!string.IsNullOrEmpty(text))Clipboard.SetText(text); }
        catch(Exception ex){Error=$"Impossibile copiare il comando: {ex.Message}";}
    }
    [RelayCommand] private Task PreviewInlineAttachmentAsync(AttachmentItem? item)
    {
        SelectedAttachment = item; return item is null ? Task.CompletedTask : PreviewAttachmentAsync();
    }
    private bool CanRemoveInlineAttachment(AttachmentItem? item) => CanEdit() && item is not null;
    [RelayCommand(CanExecute=nameof(CanRemoveInlineAttachment))] private Task RemoveInlineAttachmentAsync(AttachmentItem? item)
    {
        SelectedAttachment = item; return item is null ? Task.CompletedTask : RemoveAttachmentAsync();
    }
    [RelayCommand] private Task OpenConversationAsync(CaseRow? row) => RunAsync(async () =>
    {
        if(row is null)return;
        changingPageAfterSave = true;
        try { Page = row.Case.IsArchived ? "Archivio" : "Conversazioni"; SearchText = ""; StatusFilter = null; PriorityFilter = null; } finally { changingPageAfterSave = false; }
        await SavedAsync(row.Case);
    });
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task EditCaseAsync() => RunAsync(async () => { if (SelectedCase is { IsArchived:false }) await EditCaseCoreAsync(SqliteRepairRepository.Clone(SelectedCase)); });
    private Task EditCaseCoreAsync(RepairCase item)
    {
        var originalTitle=item.Title;
        var edit = new CaseEdit(item);
        Field[] fields = [new("Case.Title","Titolo *"),new("Case.OriginalWorkOrderReference","Riferimento originale laboratorio (facoltativo)"),new("Case.Category","Categoria dispositivo",Choices:Italian.Categories),new("Case.Manufacturer","Produttore"),new("Case.Model","Modello"),new("Case.SerialNumber","Numero di serie (facoltativo)"),new("Case.OperatingSystem","Sistema operativo (facoltativo)"),new("Case.ReportedIssue","Problema segnalato dal cliente",true),new("Case.ObservedSymptoms","Sintomi osservati dal tecnico",true),new("Case.ConfirmedFindings","Riscontri tecnici confermati",true),new("Case.CurrentHypothesis","Ipotesi diagnostica corrente (da verificare)",true),new("Case.ConfirmedDiagnosis","Diagnosi confermata",true),new("Case.NextAction","Prossima azione consigliata",true),new("Case.Priority","Priorità",Choices:Italian.Priorities),new("Status","Stato",Choices:Italian.Statuses.Where(c=>c.Value!=RepairStatus.Archived).ToArray()),new("Case.Outcome","Esito finale indipendente dallo stato",Choices:Italian.Outcomes),new("Case.TechnicalNotes","Note tecniche generali",true)];
        new EditorWindow(item.Revision==0 ? "Nuova lavorazione" : $"Modifica {item.Reference}",edit,fields, async () =>
        {
            item.Validate();
            if(item.Title!=originalTitle)item.IsTitleProvisional=false;
            if (edit.Status != item.Status)
            {
                if (!Confirm($"Cambiare lo stato in «{Italian.Status(edit.Status)}»? L'esito di riparazione rimane quello scelto esplicitamente.")) throw new ArgumentException("Cambio stato annullato.");
                item.ChangeStatus(edit.Status);
            }
            var saved = await repository.SaveAsync(item);
            changingPageAfterSave = true;
            try { Page = "Conversazioni"; } finally { changingPageAfterSave = false; }
            await SavedAsync(saved);
        }).ShowDialog();
        return Task.CompletedTask;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task ArchiveAsync() => RunAsync(async () =>
    {
        if (SelectedCase is not { IsArchived:false } item || !Confirm($"Archiviare {item.Reference}? Tutti i dati saranno conservati.")) return;
        var copy = SqliteRepairRepository.Clone(item); copy.ChangeStatus(RepairStatus.Archived); await repository.SaveAsync(copy); SelectedSummary=null; SelectedCase=null; ClearDetails(); await ReloadAsync();
    });
    [RelayCommand(CanExecute=nameof(CanReopen))] private Task ReopenAsync() => RunAsync(async () =>
    {
        if (SelectedCase is not { } item || !Confirm($"Riaprire {item.Reference} in diagnostica? L'esito e la cronologia precedenti saranno conservati.")) return;
        var copy=SqliteRepairRepository.Clone(item); copy.Reopen(); await SavedAsync(await repository.SaveAsync(copy));
    });
    [RelayCommand(CanExecute=nameof(CanSaveNote))] private Task SaveNoteAsync() => RunAsync(async () =>
    {
        if (SelectedCase is not {IsArchived:false} item) throw new ArgumentException("Selezionare una lavorazione aperta.");
        if (string.IsNullOrWhiteSpace(Draft)) throw new ArgumentException("Scrivere una nota o un messaggio prima di salvare.");
        var copy=SqliteRepairRepository.Clone(item);
        copy.AddTechnicianMessage(Draft, ComposerMode == ComposerMode.Note ? MessageKind.TechnicalNote : MessageKind.UserMessage,
            ComposerMode switch { ComposerMode.Command => MessageContentType.Command, ComposerMode.DiagnosticResult => MessageContentType.DiagnosticResult, _ => MessageContentType.Text });
        var saved=await repository.SaveAsync(copy); Draft=""; drafts[item.Id] = ("", ComposerMode.Text); await SavedAsync(saved);
    });
    private Task EditChildAsync<T>(T? existing, Func<RepairCase,T> create, Func<RepairCase,List<T>> list, string title, Field[] fields) where T:Entity => RunAsync(() =>
    {
        if (SelectedCase is not {IsArchived:false} current) throw new ArgumentException("Selezionare una lavorazione aperta.");
        var copy=SqliteRepairRepository.Clone(current); var target=existing is null ? create(copy) : list(copy).Single(x=>x.Id==existing.Id);
        if(existing is null)list(copy).Add(target);
        new EditorWindow(title,target,fields,async()=>await SavedAsync(await repository.SaveAsync(copy))).ShowDialog(); return Task.CompletedTask;
    });
    private static Field[] TestFields => [new("Name","Nome del test *"),new("Procedure","Procedura o comando",true),new("PerformedAtUtc","Data e ora UTC (es. 2026-11-30T18:00:00+00:00)"),new("ObservedResult","Risultato osservato",true),new("Interpretation","Interpretazione tecnica (non equivale a prova di guasto)",true),new("Result","Esito del test",Choices:Italian.Results),new("Confidence","Confidenza dell'evidenza",Choices:Italian.Confidence),new("AttachmentId","ID allegato sorgente (facoltativo, stessa lavorazione)"),new("SourceMessageId","ID messaggio sorgente (facoltativo, stessa lavorazione)"),new("Notes","Note",true)];
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task AddTestAsync()=>EditChildAsync<DiagnosticTest>(null,c=>new(){RepairCaseId=c.Id},c=>c.Tests,"Nuovo test diagnostico",TestFields);
    [RelayCommand(CanExecute=nameof(CanEditTest))] private Task EditTestAsync()=>SelectedTest is null ? Task.CompletedTask : EditChildAsync(SelectedTest,c=>new DiagnosticTest{RepairCaseId=c.Id},c=>c.Tests,"Modifica test diagnostico",TestFields);
    private static Field[] HypothesisFields => [new("Description","Descrizione ipotesi *",true),new("SupportingEvidence","Evidenze a favore",true),new("ContradictoryEvidence","Evidenze contrarie",true),new("SourceReferences","Riferimenti sorgente (test, note, documenti)",true),new("Verification","Stato di verifica",Choices:Italian.Verification),new("Evidence","Tipo evidenza",Choices:Italian.Evidence)];
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task AddHypothesisAsync()=>EditChildAsync<DiagnosticHypothesis>(null,c=>new(){RepairCaseId=c.Id},c=>c.Hypotheses,"Nuova ipotesi",HypothesisFields);
    [RelayCommand(CanExecute=nameof(CanEditHypothesis))] private Task EditHypothesisAsync()=>SelectedHypothesis is null ? Task.CompletedTask : EditChildAsync(SelectedHypothesis,c=>new DiagnosticHypothesis{RepairCaseId=c.Id},c=>c.Hypotheses,"Modifica ipotesi",HypothesisFields);
    private static Field[] HardwareFields => [new("Type","Tipo componente *"),new("Description","Descrizione",true),new("Evidence","Tipo evidenza",Choices:Italian.Evidence)];
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task AddHardwareAsync()=>EditChildAsync<HardwareComponent>(null,c=>new(){RepairCaseId=c.Id},c=>c.Hardware,"Nuovo componente",HardwareFields);
    [RelayCommand(CanExecute=nameof(CanEditHardware))] private Task EditHardwareAsync()=>SelectedHardware is null ? Task.CompletedTask : EditChildAsync(SelectedHardware,c=>new HardwareComponent{RepairCaseId=c.Id},c=>c.Hardware,"Modifica componente",HardwareFields);
    private static Field[] InterventionFields => [new("Description","Intervento eseguito *",true),new("Result","Risultato dell'intervento",true)];
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task AddInterventionAsync()=>EditChildAsync<RepairIntervention>(null,c=>new(){RepairCaseId=c.Id},c=>c.Interventions,"Nuovo intervento",InterventionFields);
    [RelayCommand(CanExecute=nameof(CanEditIntervention))] private Task EditInterventionAsync()=>SelectedIntervention is null ? Task.CompletedTask : EditChildAsync(SelectedIntervention,c=>new RepairIntervention{RepairCaseId=c.Id},c=>c.Interventions,"Modifica intervento",InterventionFields);
    [RelayCommand(CanExecute=nameof(CanClassify))] private Task ClassifyAsync(ClassificationRow? row)=>RunAsync(() =>
    {
        if(SelectedCase is not {IsArchived:false} current || row is null)return Task.CompletedTask;
        var copy=SqliteRepairRepository.Clone(current); var assignment=copy.Classifications.FirstOrDefault(x=>x.ClassificationId==row.Classification.Id) ?? new CaseClassification{ClassificationId=row.Classification.Id};
        if(!copy.Classifications.Contains(assignment))copy.Classifications.Add(assignment);
        new EditorWindow(row.Label,assignment,[new("Evidence","Classificazione del guasto",Choices:Italian.Evidence.Where(c=>c.Value is EvidenceKind.SuspectedDiagnosis or EvidenceKind.ConfirmedFact).ToArray()),new("Provenance","Evidenze e riferimenti sorgente",true)],async()=>await SavedAsync(await repository.SaveAsync(copy))).ShowDialog();return Task.CompletedTask;
    });
    [RelayCommand(CanExecute=nameof(CanRemoveClassification))] private Task RemoveClassificationAsync(ClassificationRow? row)=>RunAsync(async()=>
    {
        if(SelectedCase is not {IsArchived:false} current || row?.Assignment is null || !Confirm("Rimuovere l'associazione di classificazione? La cronologia sarà conservata."))return;
        var copy=SqliteRepairRepository.Clone(current);copy.Classifications.RemoveAll(x=>x.ClassificationId==row.Classification.Id);await SavedAsync(await repository.SaveAsync(copy));
    });
    public Task ImportFilesAsync(IEnumerable<string> paths)=>RunAsync(async()=>
    {
        var id=SelectedCase?.Id ?? throw new ArgumentException("Selezionare prima la lavorazione destinataria.");
        var errors=new List<string>();var count=0;
        foreach(var path in paths)
        {
            try { await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,FileOptions.Asynchronous); await attachments.ImportAsync(id,stream,Path.GetFileName(path),null,"Desktop");count++; }
            catch(Exception ex){errors.Add($"{Path.GetFileName(path)}: {ex.Message}");}
        }
        await SavedAsync((await repository.GetAsync(id))!);
        if(errors.Count>0)Error=$"Importati {count} allegati.\n"+string.Join("\n",errors);
    });
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task PickAttachmentsAsync()
    {
        if(SelectedCase is null){Error="Selezionare la lavorazione destinataria.";return Task.CompletedTask;}
        var dialog=new OpenFileDialog{Filter="Immagini supportate|*.png;*.jpg;*.jpeg",Multiselect=true,Title=$"Allegati per {SelectedCase.Reference}"};
        return dialog.ShowDialog()==true ? ImportFilesAsync(dialog.FileNames) : Task.CompletedTask;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task PasteImageAsync()=>RunAsync(async()=>
    {
        var id=SelectedCase?.Id ?? throw new ArgumentException("Selezionare la lavorazione destinataria.");
        if(!Clipboard.ContainsImage())throw new ArgumentException("Gli appunti non contengono un'immagine.");
        var bitmap=Clipboard.GetImage(); var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=new MemoryStream();encoder.Save(stream);stream.Position=0;
        await attachments.ImportAsync(id,stream,$"appunti-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.png","image/png","Clipboard");
        await SavedAsync((await repository.GetAsync(id))!);
    });
    [RelayCommand(CanExecute=nameof(CanPreview))] private Task PreviewAttachmentAsync()=>RunAsync(async()=>
    {
        if(SelectedCase is null || SelectedAttachment is null)return;
        var bitmap=await DecodeAsync(await attachments.ReadVerifiedAsync(SelectedCase.Id,SelectedAttachment.Attachment.Id),0);
        new Window{Title=SelectedAttachment.Label,Owner=Application.Current.MainWindow,Style=(Style)Application.Current.FindResource(typeof(Window)),Width=900,Height=700,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new System.Windows.Controls.Image{Source=bitmap,Stretch=System.Windows.Media.Stretch.Uniform,Margin=new Thickness(16)}}.ShowDialog();
    });
    [RelayCommand(CanExecute=nameof(CanRemoveAttachment))] private Task RemoveAttachmentAsync()=>RunAsync(async()=>
    {
        if(SelectedCase is null || SelectedAttachment is null || !Confirm($"Rimuovere definitivamente «{SelectedAttachment.Label}» dalla lavorazione?"))return;
        var id=SelectedCase.Id;await attachments.RemoveAsync(id,SelectedAttachment.Attachment.Id);await SavedAsync((await repository.GetAsync(id))!);
    });
    [RelayCommand] private void OpenDataDirectory()
    {
        try { var info=new ProcessStartInfo("explorer.exe"){UseShellExecute=true};info.ArgumentList.Add(DataDirectory);Process.Start(info); }
        catch(Exception ex){Error=$"Impossibile aprire la directory dati: {ex.Message}";}
    }
    private static bool Confirm(string message)=>MessageBox.Show(message,"Conferma TechForge",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    private static Task<BitmapSource> DecodeAsync(byte[] bytes,int width)=>Task.Run<BitmapSource>(()=>
    {
        using var stream=new MemoryStream(bytes);var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
        if(width>0)bitmap.DecodePixelWidth=width;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();return bitmap;
    });
}
