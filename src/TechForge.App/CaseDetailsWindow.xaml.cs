using System.Windows;
namespace TechForge.App;
public partial class CaseDetailsWindow : Window
{
    public CaseDetailsWindow(MainViewModel viewModel)
    {
        InitializeComponent(); DataContext = viewModel;
        Owner = Application.Current.MainWindow;
        Closing += (_, e) => { if (viewModel.IsBusy) e.Cancel = true; };
    }
}
