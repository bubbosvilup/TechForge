using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using TechForge.Core;

namespace TechForge.Workbench;

public partial class MainWindow
{
    private bool commandOutcomeUncertain;
    private CommandCapture? lastCommandCapture;

    private bool CanRunWindowsCommands() => !commandOutcomeUncertain && NativeWindowsCommandProcessFactory.IsSupported &&
        new WmiDiagnosticSource().GetExecutionPrivilege() == DiagnosticPrivilege.Elevated;

    private static string DescribeCommand(WindowsCommandDefinition definition, Guid target) =>
        $"{Path.Combine(Environment.SystemDirectory, definition.Executable)} {string.Join(" ", definition.Arguments)}\n" +
        $"Directory: {Environment.SystemDirectory}\nDestinazione: questo Workbench · sessione {target:D}\n" +
        $"Richiede amministratore. {definition.Risk}. Limite {definition.TimeoutSeconds} s. " +
        "Output locale limitato. Solo riepilogo strutturato dopo revisione.";

    private async Task<(DiagnosticExecutionState State, JsonElement Output)> RunReviewedCommandAsync(
        DiagnosticCapability capability, CancellationTokenSource stop, CancellationToken token)
    {
        lastCommandCapture = null;
        if (!CanRunWindowsCommands() || capability.Command is not { Enabled: true })
            return (DiagnosticExecutionState.Unavailable, DiagnosticRunner.Empty);
        token.ThrowIfCancellationRequested();

        var output = new CommandOutputWindow(capability.Description, stop.Cancel) { Owner = this };
        output.Show();
        var report = new Progress<(bool Error, string Value)>(part => output.ShowOutput(part.Error, part.Value));
        try
        {
            var executor = new WindowsCommandExecution(new NativeWindowsCommandProcessFactory());
            CommandCapture capture;
            try { capture = await Task.Run(() => executor.ExecuteAsync(capability, report, token), token); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                capture = new(DiagnosticExecutionState.Failed, null, "", "Avvio o acquisizione non riusciti.",
                    false, null, WindowsCommandInterpretation.Unknown);
            }
            lastCommandCapture = capture;
            commandOutcomeUncertain |= capture.TerminationConfirmed is not null;
            var summary = new
            {
                CommandSummary = new[] { new
                {
                    ExitCode = capture.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "",
                    Interpretation = capture.Interpretation.ToString(),
                    Truncated = capture.Truncated ? "true" : "false",
                    Termination = capture.TerminationConfirmed switch { true => "Confirmed", false => "Unknown", _ => "NotRequested" }
                } }
            };
            return (capture.State, JsonSerializer.SerializeToElement(summary));
        }
        finally { output.Finish(); output.Close(); }
    }

    private bool ReviewCommandResult()
    {
        if (lastCommandCapture is not { } capture) return false;
        lastCommandCapture = null;
        var review = new CommandOutputWindow("Rivedi risultato del comando", null) { Owner = this };
        review.ShowOutput(false, capture.Output);
        review.ShowOutput(true, capture.Error);
        review.Describe(capture);
        return ShowReview(review);
    }

    private void CustomCommand_Click(object sender, RoutedEventArgs e)
    {
        var review = new Window
        {
            Owner = this, Title = "Revisione comandi personalizzati", Width = 590, Height = 410,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new StackPanel { Margin = new(18) };
        body.Children.Add(new TextBlock
        {
            Text = $"Destinazione prevista: questo Workbench · sessione {session?.Id}\n" +
                "Bozza locale. Esecuzione non disponibile. Indica eseguibile, argomenti o script, directory, scopo, privilegi, effetti, durata e trattamento dell’output.",
            TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 10)
        });
        var draft = new TextBox { AcceptsReturn = true, Height = 250, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 4000 };
        System.Windows.Automation.AutomationProperties.SetName(draft, "Bozza comando locale");
        body.Children.Add(draft);
        review.Content = body;
        ShowReview(review);
    }
}
