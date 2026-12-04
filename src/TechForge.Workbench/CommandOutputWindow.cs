using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace TechForge.Workbench;

internal sealed class CommandOutputWindow : Window
{
    private readonly TextBox _stdout = StreamBox("Output standard");
    private readonly TextBox _stderr = StreamBox("Errori standard");
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _canClose;

    public CommandOutputWindow(string title, Action? stop)
    {
        Title = title;
        Width = 720;
        Height = 530;
        MinWidth = 390;
        MinHeight = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(22, 32, 42));
        Foreground = Brushes.WhiteSmoke;
        var panel = new DockPanel { Margin = new(16) };
        var toolbar = new WrapPanel { Margin = new(0, 8, 0, 0) };
        var button = new Button { Content = stop is null ? "Salva solo il riepilogo" : "Interrompi comando", Padding = new(12, 6, 12, 6) };
        toolbar.Children.Add(button);
        DockPanel.SetDock(toolbar, Dock.Bottom);
        panel.Children.Add(toolbar);
        DockPanel.SetDock(_status, Dock.Top);
        panel.Children.Add(_status);
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Output standard", Content = _stdout });
        tabs.Items.Add(new TabItem { Header = "Errori standard", Content = _stderr });
        panel.Children.Add(tabs);
        Content = panel;
        if (stop is null)
        {
            _canClose = true;
            button.Click += (_, _) => DialogResult = true;
            return;
        }

        var started = TimeProvider.System.GetTimestamp();
        _status.Text = "Comando in corso…";
        _timer.Tick += (_, _) => { if (button.IsEnabled) _status.Text = $"Comando in corso · {TimeProvider.System.GetElapsedTime(started):mm\\:ss}"; };
        _timer.Start();
        void Cancel()
        {
            button.IsEnabled = false;
            _status.Text = "Interruzione richiesta…";
            stop();
        }
        button.Click += (_, _) => Cancel();
        Closing += (_, args) => { if (!_canClose) { args.Cancel = true; Cancel(); } };
        Closed += (_, _) => _timer.Stop();
    }

    public void ShowOutput(bool error, string value)
    {
        if (!Dispatcher.HasShutdownStarted)
            (error ? _stderr : _stdout).Text = value;
    }

    public void Finish() => _canClose = true;

    public void Describe(CommandCapture capture)
    {
        string state = capture.State switch
        {
            TechForge.Core.DiagnosticExecutionState.Completed => "Processo completato",
            TechForge.Core.DiagnosticExecutionState.TimedOut => "Tempo massimo raggiunto",
            TechForge.Core.DiagnosticExecutionState.Cancelled => "Annullato",
            _ => "Processo non riuscito"
        };
        string meaning = capture.Interpretation switch
        {
            TechForge.Core.WindowsCommandInterpretation.NoProtectedFileViolation => "Nessuna violazione riportata nei file protetti",
            TechForge.Core.WindowsCommandInterpretation.NoComponentStoreCorruption => "Nessun danno riportato nell’archivio componenti",
            TechForge.Core.WindowsCommandInterpretation.RepairableComponentStore => "Danno riparabile riportato · revisione richiesta",
            _ => "Esito diagnostico sconosciuto"
        };
        _status.Text = $"{state} · Codice di uscita {capture.ExitCode?.ToString() ?? "N/D"}\n{meaning}" +
            (capture.Truncated ? " · Output troncato" : "") +
            (capture.TerminationConfirmed is true ? "\nUscita del processo confermata. Il lavoro di Windows potrebbe proseguire." :
                capture.TerminationConfirmed is false ? "\nTerminazione non confermata." : "") +
            "\nSolo il riepilogo viene salvato nel caso. Output ed errori restano locali.";
    }

    private static TextBox StreamBox(string name)
    {
        var box = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new("Consolas") };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }
}
