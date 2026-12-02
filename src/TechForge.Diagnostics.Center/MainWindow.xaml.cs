using System.ComponentModel;
using System.Windows;

namespace TechForge.Diagnostics.Center;

public partial class MainWindow : Window
{
    private readonly DiagnosticCenterViewModel _viewModel;
    private bool _canClose;
    private readonly System.Windows.Threading.DispatcherTimer _freshness = new() { Interval = TimeSpan.FromSeconds(30) };
    public MainWindow(DiagnosticCenterViewModel viewModel)
    { InitializeComponent(); DataContext = _viewModel = viewModel; Closing += OnClosing; _freshness.Tick += (_, _) => _viewModel.RefreshFreshness(); _freshness.Start(); Closed += (_, _) => _freshness.Stop(); }
    private void OnHardwareSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is InventoryBranch { HardwareId: not null } branch) _viewModel.SelectHardware(branch.HardwareId);
    }
    private void OnConfigureMonitoring(object sender, RoutedEventArgs e) => new MonitoringSettingsWindow(_viewModel) { Owner = this }.ShowDialog();
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_canClose || !_viewModel.AnyBusy) return;
        e.Cancel = true; IsEnabled = false;
        await _viewModel.StopAndWaitAsync();
        _canClose = true; Close();
    }
}
