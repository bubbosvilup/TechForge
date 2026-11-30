using System.Windows;
using TechForge.Mobile;
namespace TechForge.App;
public partial class MainWindow : Window
{
    private bool scrollPending;
    private HubTray? tray;
    private HubControlWindow? controls;
    private readonly HubServer server;
    private readonly DeviceSessions sessions;
    public MainWindow(MainViewModel viewModel,HubServer server,DeviceSessions sessions)
    {
        this.server=server;this.sessions=sessions;
        InitializeComponent(); DataContext = viewModel;
        SourceInitialized+=(_,_)=>{try{tray=new HubTray(this,()=>OpenHubControls(this,new RoutedEventArgs()));}catch(Exception ex){viewModel.Error=ex.Message;}};
        Closed+=(_,_)=>tray?.Dispose();
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized&&server.Running&&tray is not null)Hide();};
        viewModel.ConversationEntries.CollectionChanged += (_, _) =>
        {
            if (scrollPending) return;
            scrollPending = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                ConversationScroll.ScrollToEnd(); scrollPending = false;
            }));
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedCase) && viewModel.SelectedCase is not null)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => MessageComposer.Focus()));
        };
        Closing += async (_, e) =>
        {
            if(server.IsTransitioning){e.Cancel=true;MessageBox.Show("Attendere il completamento dell'avvio/arresto Hub.","TechForge");return;}
            if(viewModel.HasActiveAiRequests){e.Cancel=true;viewModel.CancelAllAi();MessageBox.Show("Annullamento delle richieste AI avviato. Attendere il salvataggio dei risultati parziali, poi chiudere nuovamente.","TechForge");}
            else if (viewModel.IsBusy) { e.Cancel = true; MessageBox.Show("Attendere il completamento dell'operazione dati.","TechForge"); }
            else if (viewModel.HasUnsavedDrafts && MessageBox.Show("Sono presenti bozze di note non salvate. Uscire e scartarle?", "TechForge", MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true;
            if(!e.Cancel&&server.Running)
            {
                e.Cancel=true;
                var choice=MessageBox.Show("Hub e attivo. SI: continua nell'area di notifica. NO: arresta Hub, revoca i dispositivi ed esci. ANNULLA: resta nella finestra.","TechForge Hub",MessageBoxButton.YesNoCancel);
                if(choice==MessageBoxResult.Yes&&tray is not null)Hide();
                else if(choice==MessageBoxResult.No){try{await server.StopAsync();Close();}catch(Exception ex){MessageBox.Show(ex.Message,"Arresto Hub");}}
            }
        };
    }
    private void OpenHubControls(object sender,RoutedEventArgs e)
    {
        if(controls is not null){controls.Show();controls.Activate();return;}
        controls=new HubControlWindow(server,sessions,()=>((MainViewModel)DataContext).SelectedCase?.Id);controls.Closed+=(_,_)=>controls=null;controls.Show();
    }
    private async void AttachmentsDrop(object sender, DragEventArgs e)
    {
        if (DataContext is MainViewModel { IsBusy:false } vm && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        { e.Handled = true; await vm.ImportFilesAsync(files); }
    }
}
