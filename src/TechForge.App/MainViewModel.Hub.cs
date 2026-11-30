using System.Windows;
using System.Windows.Threading;
namespace TechForge.App;
public sealed partial class MainViewModel
{
    private readonly HashSet<Guid> changedHubCases=[];
    private DispatcherTimer? hubRefreshTimer;
    private void StartHubSynchronization()
    {
        hubEvents.Changed+=id=>Application.Current.Dispatcher.BeginInvoke(new Action(()=>changedHubCases.Add(id)));
        aiEngine.Progressed+=p=>Application.Current.Dispatcher.BeginInvoke(new Action(()=>
        {
            if(SelectedCase?.Id!=p.CaseId||activeAi.ContainsKey(p.CaseId))return;
            IsAiRunning=aiEngine.IsRunning(p.CaseId);StreamingText=p.Text;AiStatus=p.Stage;RefreshCommands();
        }));
        hubRefreshTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
        hubRefreshTimer.Tick+=async(_,_)=>
        {
            if(IsBusy||changedHubCases.Count==0)return;
            var changes=changedHubCases.ToArray();changedHubCases.Clear();
            await RunAsync(async()=>
            {
                await ReloadAsync();
                if(SelectedCase is {} current&&changes.Contains(current.Id))
                {
                    var selectedImages=AttachmentItems.Where(a=>a.SendToAi).Select(a=>a.Attachment.Id).ToHashSet();
                    var latest=await repository.GetAsync(current.Id);
                    if(latest is not null&&latest.Revision!=current.Revision&&SelectedCase?.Id==current.Id)
                    {
                        await DisplayAsync(latest);foreach(var a in AttachmentItems)a.SendToAi=selectedImages.Contains(a.Attachment.Id);
                    }
                }
            });
        };
        hubRefreshTimer.Start();
    }
}
