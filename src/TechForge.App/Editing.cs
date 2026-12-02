using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TechForge.Core;

namespace TechForge.App;

public sealed record Choice<T>(T Value, string Label);
public static class Italian
{
    public static Choice<RepairStatus>[] Statuses { get; } = [new(RepairStatus.AwaitingDiagnosis,"Da diagnosticare"),new(RepairStatus.Diagnosing,"In diagnostica"),new(RepairStatus.InRepair,"In riparazione"),new(RepairStatus.AwaitingAuthorization,"In attesa del cliente"),new(RepairStatus.AwaitingParts,"In attesa di ricambi"),new(RepairStatus.Testing,"In collaudo"),new(RepairStatus.Completed,"Risolto"),new(RepairStatus.Unrepairable,"Non riparabile"),new(RepairStatus.Archived,"Archiviato")];
    public static Choice<RepairPriority>[] Priorities { get; } = [new(RepairPriority.Low,"Bassa"),new(RepairPriority.Normal,"Normale"),new(RepairPriority.High,"Alta"),new(RepairPriority.Urgent,"Urgente")];
    public static Choice<RepairOutcome>[] Outcomes { get; } = [new(RepairOutcome.Unknown,"Sconosciuto"),new(RepairOutcome.Repaired,"Riparato"),new(RepairOutcome.PartiallyResolved,"Parzialmente risolto"),new(RepairOutcome.NotRepaired,"Non riparato"),new(RepairOutcome.CustomerDeclined,"Cliente non autorizza"),new(RepairOutcome.NoFaultReproduced,"Difetto non riprodotto"),new(RepairOutcome.InterventionCancelled,"Intervento annullato")];
    public static Choice<DeviceCategory>[] Categories { get; } = [new(DeviceCategory.Desktop,"Desktop"),new(DeviceCategory.Laptop,"Portatile"),new(DeviceCategory.Workstation,"Workstation"),new(DeviceCategory.Other,"Altro")];
    public static Choice<DiagnosticResult>[] Results { get; } = [new(DiagnosticResult.NotRun,"Non eseguito"),new(DiagnosticResult.Passed,"Superato"),new(DiagnosticResult.Failed,"Fallito"),new(DiagnosticResult.Inconclusive,"Inconcludente")];
    public static Choice<EvidenceConfidence>[] Confidence { get; } = [new(EvidenceConfidence.Unknown,"Sconosciuta"),new(EvidenceConfidence.Low,"Bassa"),new(EvidenceConfidence.Medium,"Media"),new(EvidenceConfidence.High,"Alta")];
    public static Choice<EvidenceKind>[] Evidence { get; } = [new(EvidenceKind.UnverifiedObservation,"Osservazione da verificare"),new(EvidenceKind.SuspectedDiagnosis,"Ipotesi"),new(EvidenceKind.ConfirmedFact,"Fatto confermato"),new(EvidenceKind.VerifiedOutcome,"Esito verificato")];
    public static Choice<VerificationStatus>[] Verification { get; } = [new(VerificationStatus.Unverified,"Da verificare"),new(VerificationStatus.Supported,"Supportata"),new(VerificationStatus.Rejected,"Respinta"),new(VerificationStatus.Confirmed,"Confermata")];
    public static string Status(RepairStatus value) => Statuses.First(c=>c.Value==value).Label;
    public static string Priority(RepairPriority value) => Priorities.First(c=>c.Value==value).Label;
}
public sealed record Field(string Path, string Label, bool Multiline = false, System.Collections.IEnumerable? Choices = null);
public sealed class ItalianLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value switch
    {
        MessageKind.TechnicalNote => "Nota tecnica · osservazione da verificare",
        MessageKind.UserMessage => "Messaggio utente", MessageKind.AssistantMessage => "Messaggio assistente", MessageKind.ImportedMessage => "Messaggio importato",
        DiagnosticResult result => Italian.Results.First(c=>c.Value==result).Label,
        RepairOutcome outcome => Italian.Outcomes.First(c=>c.Value==outcome).Label,
        EvidenceConfidence confidence => Italian.Confidence.First(c=>c.Value==confidence).Label,
        EvidenceKind evidence => Italian.Evidence.First(c=>c.Value==evidence).Label,
        VerificationStatus verification => Italian.Verification.First(c=>c.Value==verification).Label,
        MemoryState state => state switch{MemoryState.Applied=>"Registrato",MemoryState.NeedsReview=>"Da verificare",MemoryState.Conflict=>"Conflitto · valore precedente conservato",MemoryState.Rejected=>"Scartato",_=>"Superato da correzione"},
        MemoryEvidence evidence => evidence switch{MemoryEvidence.CustomerReported=>"Riferito dal cliente",MemoryEvidence.TechnicianReported=>"Riferito dal tecnico · non verificato automaticamente",MemoryEvidence.MachineCollected=>"Origine macchina",MemoryEvidence.Hypothesis=>"Ipotesi non verificata",MemoryEvidence.ConfirmedFinding=>"Riscontro da confermare",MemoryEvidence.ProposedAction=>"Azione proposta",_=>"Esito da confermare"},
        MemoryKind kind => kind switch{MemoryKind.Manufacturer=>"Produttore",MemoryKind.DeviceModel=>"Modello",MemoryKind.OperatingSystem=>"Sistema operativo",MemoryKind.Hardware=>"Hardware riferito",MemoryKind.CustomerSymptom=>"Sintomo riferito",MemoryKind.TechnicianObservation=>"Osservazione tecnico",MemoryKind.DiagnosticResult=>"Risultato riferito",MemoryKind.ConfirmedFinding=>"Riscontro da confermare",MemoryKind.Hypothesis=>"Ipotesi",MemoryKind.NextAction=>"Prossima azione",MemoryKind.FaultClassification=>"Classificazione sospetta",MemoryKind.Intervention=>"Intervento riferito",MemoryKind.RepairOutcome=>"Esito proposto",_=>"Titolo"},
        string text => Italian.Statuses.Select(c=>(c.Value.ToString(),c.Label)).Concat(Italian.Priorities.Select(c=>(c.Value.ToString(),c.Label))).Concat(Italian.Outcomes.Select(c=>(c.Value.ToString(),c.Label))).FirstOrDefault(c=>c.Item1==text).Label ?? text,
        _ => value?.ToString() ?? ""
    };
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
public sealed class CaseEdit(RepairCase item)
{
    public RepairCase Case { get; } = item;
    public RepairStatus Status { get; set; } = item.Status;
}

/// <summary>Reusable bound editor; a failed save retains the draft.</summary>
public sealed class EditorWindow : Window
{
    private bool saving;
    public EditorWindow(string title, object draft, IEnumerable<Field> fields, Func<Task> save, double height = 780, string saveLabel = "Salva", string? description = null)
    {
        Title = title; Width = height < 450 ? 580 : 740; Height = height; MinWidth = 540; MinHeight = Math.Min(450, height);
        Owner = Application.Current.MainWindow; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)FindResource(typeof(Window)); DataContext = draft;
        var root = new DockPanel { Margin = new Thickness(24) }; Content = root;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var error = new TextBlock { Foreground = Brushes.Salmon, Margin = new Thickness(0, 10, 0, 14) };
        DockPanel.SetDock(error, Dock.Bottom); root.Children.Add(error);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; root.Children.Add(scroll);
        var form = new StackPanel(); scroll.Content = form;
        if(description is not null) form.Children.Add(new TextBlock{Text=description,TextWrapping=TextWrapping.Wrap});
        var controls = new List<Control>();
        foreach (var field in fields)
        {
            form.Children.Add(new TextBlock { Text = field.Label, Margin = new Thickness(0, 12, 0, 6), Foreground = (Brush)FindResource("Muted") });
            Control control;
            var binding = new Binding(field.Path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnExceptions = true };
            if (field.Choices is not null)
            {
                var combo = new ComboBox { ItemsSource = field.Choices, DisplayMemberPath = "Label", SelectedValuePath = "Value", MinHeight = 36 };
                combo.SetBinding(ComboBox.SelectedValueProperty, binding); control = combo;
            }
            else
            {
                var input = new TextBox { AcceptsReturn = field.Multiline, TextWrapping = TextWrapping.Wrap, MinHeight = field.Multiline ? 78 : 36, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                input.SetBinding(TextBox.TextProperty, binding); control = input;
            }
            System.Windows.Automation.AutomationProperties.SetName(control, field.Label);
            controls.Add(control); form.Children.Add(control);
        }
        var confirm = new Button { Content = saveLabel, IsDefault = true, Background = (Brush)FindResource("Accent") };
        var cancel = new Button { Content = "Annulla", IsCancel = true };
        buttons.Children.Add(confirm); buttons.Children.Add(cancel);
        confirm.Click += async (_, _) =>
        {
            if (controls.Any(Validation.GetHasError)) { error.Text = "Correggere i campi evidenziati. Identificatori e date devono essere validi."; return; }
            saving = true; root.IsEnabled = false; error.Text = "";
            try { await save(); saving = false; DialogResult = true; }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { saving = false; root.IsEnabled = true; }
        };
        Closing += (_, e) => { if (saving) e.Cancel = true; };
    }
}
