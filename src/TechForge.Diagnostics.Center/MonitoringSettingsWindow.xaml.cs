using System.Windows;
namespace TechForge.Diagnostics.Center;
public partial class MonitoringSettingsWindow : Window
{
    public MonitoringSettingsWindow(DiagnosticCenterViewModel viewModel) { InitializeComponent(); DataContext = viewModel; }
}
