using System.Windows;
using System.Windows.Controls;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed class InvestigationOptionsWindow : Window
{
    private readonly ComboBox mode = new() { ItemsSource = new[] { "Manuale", "Assistita", "Autonomia limitata" }, SelectedIndex = 1 };
    public InvestigationMode Mode => (InvestigationMode)mode.SelectedIndex;
    public InvestigationLimits Limits { get; private set; } = new();

    public InvestigationOptionsWindow(DiagnosticSelection[] selected)
    {
        Title = "Avvio indagine";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(mode);
        var scope = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        panel.Children.Add(scope);
        void ScopeText() => scope.Text = Mode == InvestigationMode.Bounded
            ? "Confermi per questa indagine le letture locali seguenti, senza parametri: " +
                (selected.Length == 0 ? "nessuna selezionata" : string.Join(", ", selected.Select(x => x.Id))) +
                ". Le altre letture richiedono approvazione. Ogni invio esterno resta da revisionare."
            : "Le letture attendono conferma sul dispositivo e i risultati attendono revisione prima dell'invio.";
        mode.SelectionChanged += (_, _) => ScopeText();
        ScopeText();

        var advanced = new Expander { Header = "Limiti dell'indagine" };
        var inputs = new StackPanel();
        advanced.Content = inputs;
        panel.Children.Add(advanced);
        TextBox Limit(string label, int value)
        {
            inputs.Children.Add(new TextBlock { Text = label });
            var box = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture), MaxLength = 6 };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            inputs.Children.Add(box);
            return box;
        }
        var rounds = Limit("Turni AI (1–8)", Limits.Rounds);
        var reads = Limit("Letture (1–14)", Limits.Executions);
        var minutes = Limit("Minuti (1–120)", Limits.Minutes);
        var bytes = Limit("Byte risultati (1.024–192.000)", Limits.OutputBytes);
        var tokens = Limit("Token riportati (256–100.000)", Limits.ReportedTokens);
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var confirm = new Button { Content = "Conferma e avvia" };
        panel.Children.Add(confirm);
        panel.Children.Add(new Button { Content = "Annulla", IsCancel = true });
        confirm.Click += (_, _) =>
        {
            if (!TryValue(rounds, 1, 8, out var r) || !TryValue(reads, 1, 14, out var e) ||
                !TryValue(minutes, 1, 120, out var m) || !TryValue(bytes, 1024, 192000, out var b) ||
                !TryValue(tokens, 256, 100000, out var t) || Mode == InvestigationMode.Bounded && selected.Length == 0)
            {
                error.Text = "Controllare i limiti e selezionare almeno una capacità per l'autonomia limitata.";
                return;
            }
            Limits = new(r, e, m, b, t);
            DialogResult = true;
        };
        Content = panel;
    }

    private static bool TryValue(TextBox box, int min, int max, out int result) =>
        int.TryParse(box.Text, out result) && result >= min && result <= max;
}

internal sealed class RepeatDiagnosticWindow : Window
{
    private readonly TextBox reason = new() { MaxLength = 240 };
    public string Reason => reason.Text.Trim();

    public RepeatDiagnosticWindow()
    {
        Title = "Ripeti una lettura";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = "Che cosa è cambiato dalla lettura precedente?", TextWrapping = TextWrapping.Wrap });
        System.Windows.Automation.AutomationProperties.SetName(reason, "Motivo della ripetizione");
        panel.Children.Add(reason);
        var confirm = new Button { Content = "Continua", IsEnabled = false };
        reason.TextChanged += (_, _) => confirm.IsEnabled = Reason.Length >= 5 && !Reason.Any(char.IsControl);
        confirm.Click += (_, _) => DialogResult = true;
        panel.Children.Add(confirm);
        panel.Children.Add(new Button { Content = "Annulla", IsCancel = true });
        Content = panel;
    }
}
