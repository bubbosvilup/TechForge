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
        var options = new WrapPanel();
        Scan.Foreground = Verify.Foreground = Brushes.WhiteSmoke;
        options.Children.Add(Scan);
        options.Children.Add(Verify);
        top.Children.Add(options);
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
        Scan.Visibility = Verify.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _actions.Children.Clear();
    }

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
