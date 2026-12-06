using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using TechForge.Core;
using TechForge.Diagnostics;

namespace TechForge.Workbench;

internal sealed class HardwareVerificationWindow : Window
{
    internal DiagnosticSelection? Selection { get; private set; }
    internal HardwareVerificationWindow(bool memory, MemoryAvailability? availability = null, int? processors = null)
    {
        Title = memory ? "Configura verifica memoria" : "Configura verifica CPU";
        Width = 620; Height = memory ? 650 : 440; MinWidth = 480; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(17, 29, 41)); Foreground = Brushes.White;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/TechForge.Workbench;component/WorkspaceTheme.xaml", UriKind.Absolute) });
        var root = new DockPanel { Margin = new(24) }; Content = root;
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 16, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var approve = new Button { Content = "_Conferma piano", IsDefault = true }; var cancel = new Button { Content = "_Annulla", IsCancel = true };
        buttons.Children.Add(approve); buttons.Children.Add(cancel);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; root.Children.Add(scroll);
        var panel = new StackPanel(); scroll.Content = panel;
        panel.Children.Add(new TextBlock { Text = memory ? "Suite memoria estesa" : "Verifica CPU", FontSize = 25, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = memory ? "Memoria dedicata alla prova, con budget scelto e pattern verificabili. Windows, memoria riservata e posizione dei banchi restano fuori dalla certificazione." :
            "Confronta risultati noti SHA-256, interi, matrice FP64 e SIMD. Il carico genera calore: non è una certificazione completa di CPU, alimentatore o raffreddamento.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 14) });
        TextBox Input(string label, string value)
        {
            var box = new TextBox { Text = value, MaxLength = 8, Margin = new(0, 0, 0, 8) };
            AutomationProperties.SetName(box, label.Replace("_", "")); panel.Children.Add(new Label { Content = label, Target = box, Foreground = Brushes.LightGray }); panel.Children.Add(box); return box;
        }
        TextBox? bytes = null, passes = null, workers = null, retention = null;
        var backend = new ComboBox { ItemsSource = new[] { new Choice("Virtual", "Memoria virtuale Windows"), new Choice("PhysicalPages", "Pagine fisiche non paginabili · AWE") }, SelectedIndex = 0, Margin = new(0, 4, 0, 8) };
        var patterns = new ComboBox { ItemsSource = new[] { new Choice("Standard", "Standard · 18 operazioni"), new Choice("Extended", "Estesa · 146 operazioni") }, SelectedIndex = 0, Margin = new(0, 4, 0, 8) };
        if (memory)
        {
            string budget;
            try { availability ??= WindowsVerificationMemory.Available(); budget = $"Disponibili ora: {availability.AvailableBytes / 1048576:N0} MiB · riserva sistema: {availability.ReserveBytes / 1048576:N0} MiB"; }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or PlatformNotSupportedException) { budget = "Disponibilità non determinata; verrà verificata nuovamente prima dell’allocazione."; }
            panel.Children.Add(new TextBlock { Text = budget, TextWrapping = TextWrapping.Wrap });
            bytes = Input("_Memoria da verificare (MiB)", Math.Max(16, (availability?.RecommendedMiB ?? 512) / 2).ToString(CultureInfo.InvariantCulture));
            int MaximumMemory() => ((Choice)backend.SelectedItem).Id == "PhysicalPages" ? availability?.RecommendedPhysicalMiB ?? 0 : availability?.RecommendedMiB ?? 0;
            var maximum = new Button { Content = "Usa tutta la RAM disponibile per la prova", IsEnabled = MaximumMemory() >= 16,
                ToolTip = "La modalità fisica conserva anche lo spazio necessario alle strutture di allocazione." };
            maximum.Click += (_, _) => bytes.Text = MaximumMemory().ToString(CultureInfo.InvariantCulture);
            backend.SelectionChanged += (_, _) => maximum.IsEnabled = MaximumMemory() >= 16;
            panel.Children.Add(maximum);
            passes = Input("_Passate", "2");
            panel.Children.Add(new TextBlock { Text = "Memoria: Virtual = buffer Windows; PhysicalPages = pagine fisiche non paginabili AWE. AWE richiede il diritto ‘Blocco di pagine in memoria’ già assegnato; nessun driver, modifica di policy o fallback automatico.", TextWrapping = TextWrapping.Wrap });
            AutomationProperties.SetName(backend, "Backend memoria"); panel.Children.Add(backend);
            panel.Children.Add(new TextBlock { Text = "Standard: 18 operazioni, incluse sequenze March avanti/indietro. Extended: 146 operazioni, con walking-one e walking-zero a 64 bit.", TextWrapping = TextWrapping.Wrap });
            AutomationProperties.SetName(patterns, "Pattern della verifica memoria"); panel.Children.Add(patterns);
            retention = Input("Ritenzione finale (secondi, 0 = disattivata)", "0");
        }
        else workers = Input("_Worker CPU", Math.Clamp(processors ?? Environment.ProcessorCount, 1, 256).ToString(CultureInfo.InvariantCulture));
        var duration = Input("Durata massima (_secondi, fino a 28800)", memory ? "1800" : "60");
        var errorText = new TextBlock { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap }; panel.Children.Add(errorText);
        panel.Children.Add(new TextBlock { Text = "La prova gira in un processo isolato. Puoi interromperla e continuare a chattare. Prima dell’avvio verrà salvata l’eventuale bozza e sarà richiesto il consenso per questo piano esatto. Un crash del PC resta possibile su hardware instabile.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 14, 0, 0) });
        approve.Click += (_, _) =>
        {
            try
            {
                int Number(TextBox field) => int.Parse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture);
                Selection = memory ? new("memory.verify", 1, new MemoryVerificationPlan(Number(bytes!), Number(passes!), Number(duration), ((Choice)backend.SelectedItem).Id, ((Choice)patterns.SelectedItem).Id, Number(retention!)).Json()) :
                    new("cpu.verify", 1, new CpuVerificationPlan(Number(workers!), Number(duration)).Json());
                DiagnosticRegistry.Require(Selection);
                DialogResult = true;
            }
            catch (Exception error) when (error is FormatException or OverflowException or ArgumentException)
            { Selection = null; errorText.Text = "Piano non valido: controlla quantità, passate, worker e durata. Nessuna prova avviata."; }
        };
    }
    private sealed record Choice(string Id, string Label)
    { public override string ToString() => Label; }
}
