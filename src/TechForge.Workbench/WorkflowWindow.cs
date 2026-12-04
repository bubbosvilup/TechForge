using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TechForge.Workbench;

internal sealed class WorkflowWindow : Window
{
    private readonly TextBlock _header = new() { FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
    private readonly WrapPanel _actions = new();
    private readonly StackPanel _configuration = new();
    private readonly WrapPanel _preflight = new();
    private readonly WrapPanel _preparation = new();
    private readonly WrapPanel _notebook = new();
    private readonly WrapPanel _conditions = new() { Visibility = Visibility.Collapsed };
    public bool IsNotebook => _catalogue.SelectedIndex == 2;
    public CheckBox NotebookBaselines { get; } = Choice("Misure iniziali e finali", true);
    public CheckBox NotebookIntegrity { get; } = Choice("Integrità Windows", true);
    public CheckBox NotebookRepair { get; } = Choice("Valuta riparazioni", false);
    public CheckBox NotebookFilesystem { get; } = Choice("Controllo filesystem", false);
    public CheckBox NotebookCleanup { get; } = Choice("Rivedi pulizia temporanei", false);
    public CheckBox NotebookOptimize { get; } = Choice("Valuta ottimizzazione unità", false);
    public CheckBox NotebookStartup { get; } = Choice("Rivedi programmi all’avvio", true);
    public CheckBox NotebookVisual { get; } = Choice("Rivedi effetti grafici", false);
    public CheckBox NotebookPower { get; } = Choice("Rivedi modalità energetica", true);
    public CheckBox NotebookSlow { get; } = Choice("Lentezza riferita", true);
    public CheckBox SameConditions { get; } = Choice("Stessa sessione Windows e carico a riposo, senza attività in corso", false);
    public ComboBox MeasurementPower { get; } = new()
    {
        ItemsSource = new[] { "Alimentazione non nota", "Alimentatore", "Batteria" }, SelectedIndex = 0
    };
    private readonly ComboBox _catalogue = new() { ItemsSource = new[] { "Verifica preliminare Windows", "Preparazione PC nuovo", "Velocizzazione notebook" }, SelectedIndex = 0 };
    public bool IsPreparation => _catalogue.SelectedIndex == 1;
    public CheckBox Updates { get; } = Choice("Aggiornamenti Windows", true);
    public CheckBox Drivers { get; } = Choice("Verifica driver", true);
    public CheckBox Reboot { get; } = Choice("Valuta un riavvio separato", false);
    public CheckBox Chrome { get; } = Choice("Google Chrome", true);
    public CheckBox Reader { get; } = Choice("Adobe Acrobat Reader", true);
    public CheckBox DefaultBrowser { get; } = Choice("Chrome predefinito", true);
    public CheckBox OfficeReviewed { get; } = Choice("Licenza e configurazione Office già approvate", false);
    public ComboBox Office { get; } = new() { ItemsSource = new[] { "Nessuna suite", "LibreOffice", "Microsoft Office con licenza" }, SelectedIndex = 1 };
    public ComboBox UpdateCycles { get; } = new() { ItemsSource = new[] { 1, 2, 3 }, SelectedIndex = 2 };
    public event Action? ConfigurationChanged;

    private static CheckBox Choice(string text, bool selected) => new()
    {
        Content = text, IsChecked = selected, Foreground = Brushes.WhiteSmoke, Margin = new(0, 3, 12, 3)
    };
    public CheckBox Scan { get; } = new() { Content = "Aggiungi DISM ScanHealth", Margin = new(0, 0, 12, 0) };
    public CheckBox Verify { get; } = new() { Content = "Aggiungi SFC VerifyOnly" };

    public WorkflowWindow()
    {
        Background = new SolidColorBrush(Color.FromRgb(22, 32, 42));
        Foreground = Brushes.WhiteSmoke;
        Title = "Procedure · Verifica preliminare Windows";
        Width = 660;
        Height = 520;
        MinWidth = 390;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new DockPanel { Margin = new(18) };
        var top = new StackPanel();
        top.Children.Add(_header);
        _status.Foreground = Brushes.PaleTurquoise;
        top.Children.Add(_status);
        var options = _preflight;
        Scan.Foreground = Verify.Foreground = Brushes.WhiteSmoke;
        options.Children.Add(Scan);
        options.Children.Add(Verify);
        System.Windows.Automation.AutomationProperties.SetName(_catalogue, "Procedura");
        System.Windows.Automation.AutomationProperties.SetName(Office, "Suite da ufficio");
        System.Windows.Automation.AutomationProperties.SetName(UpdateCycles, "Massimo cicli Windows Update");
        _configuration.Children.Add(_catalogue);
        _configuration.Children.Add(options);
        var windows = new WrapPanel();
        var cycles = new TextBlock { Text = "Max cicli aggiornamenti", VerticalAlignment = VerticalAlignment.Center,
            Margin = new(0, 0, 5, 0) };
        foreach (var item in new UIElement[] { Updates, Drivers, Reboot, cycles, UpdateCycles }) windows.Children.Add(item);
        _preparation.Children.Add(windows);
        var software = new WrapPanel();
        foreach (var item in new UIElement[] { Chrome, Reader, DefaultBrowser, Office, OfficeReviewed }) software.Children.Add(item);
        _preparation.Children.Add(software);
        _configuration.Children.Add(_preparation);
        var notebookChoices = new[] { NotebookSlow, NotebookBaselines, NotebookIntegrity, NotebookRepair,
            NotebookFilesystem, NotebookCleanup, NotebookOptimize, NotebookStartup, NotebookVisual, NotebookPower };
        foreach (var choice in notebookChoices)
        {
            _notebook.Children.Add(choice);
            choice.Checked += (_, _) => ConfigurationChanged?.Invoke();
            choice.Unchecked += (_, _) => ConfigurationChanged?.Invoke();
        }
        _configuration.Children.Add(_notebook);
        top.Children.Add(_configuration);
        _conditions.Children.Add(MeasurementPower);
        SameConditions.ToolTip = "Conferma anche avvio recente, attività di aggiornamento e condizioni termiche comparabili.";
        _conditions.Children.Add(SameConditions);
        System.Windows.Automation.AutomationProperties.SetName(MeasurementPower, "Alimentazione durante la misura");
        top.Children.Add(_conditions);
        _catalogue.SelectionChanged += (_, _) => ConfigurationChanged?.Invoke();
        Office.SelectionChanged += (_, _) => ConfigurationChanged?.Invoke();
        UpdateCycles.SelectionChanged += (_, _) => ConfigurationChanged?.Invoke();
        foreach (var choice in new[] { Scan, Verify, Updates, Drivers, Reboot, Chrome, Reader, DefaultBrowser, OfficeReviewed })
        {
            choice.Checked += (_, _) => ConfigurationChanged?.Invoke();
            choice.Unchecked += (_, _) => ConfigurationChanged?.Invoke();
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        DockPanel.SetDock(_actions, Dock.Bottom);
        panel.Children.Add(_actions);
        panel.Children.Add(new ScrollViewer { Content = _details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = panel;
    }

    public void ShowState(string title, string status, string details, bool editing)
    {
        _header.Text = title;
        _status.Text = status;
        _details.Text = details;
        _configuration.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _preflight.Visibility = IsPreparation || IsNotebook ? Visibility.Collapsed : Visibility.Visible;
        _notebook.Visibility = IsNotebook ? Visibility.Visible : Visibility.Collapsed;
        NotebookRepair.IsEnabled = NotebookIntegrity.IsChecked == true;
        _preparation.Visibility = IsPreparation ? Visibility.Visible : Visibility.Collapsed;
        DefaultBrowser.IsEnabled = Chrome.IsChecked == true;
        OfficeReviewed.Visibility = Office.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCycles.IsEnabled = Updates.IsChecked == true;
        _actions.Children.Clear();
    }

    internal void ShowMeasurementConditions(bool visible) => _conditions.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    internal void SelectNotebook() => _catalogue.SelectedIndex = 2;

    internal void SelectPreparation() => _catalogue.SelectedIndex = 1;

    public void AddAction(string label, Func<Task> action, Action<Exception> onError)
    {
        var control = new Button { Content = label, Margin = new(0, 6, 8, 0), Padding = new(9, 5, 9, 5) };
        control.Click += async (_, _) =>
        {
            control.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { onError(ex); }
            finally { control.IsEnabled = true; }
        };
        _actions.Children.Add(control);
    }
}
