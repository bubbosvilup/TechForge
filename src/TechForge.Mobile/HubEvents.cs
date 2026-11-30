using System.Collections.Concurrent;
using System.Threading.Channels;
using TechForge.AI;
using TechForge.Core;
namespace TechForge.Mobile;

public sealed record HubEvent(string Type,Guid CaseId,long Revision=0,AiProgress? Progress=null);
public sealed class HubEvents
{
    private readonly ConcurrentDictionary<Guid,(Guid Case,Channel<HubEvent> Channel)> listeners=new();
    public event Action<Guid>? Changed;
    public void Publish(HubEvent value)
    {
        foreach(var listener in listeners.Values)if(listener.Case==value.CaseId)listener.Channel.Writer.TryWrite(value);
        if(value.Type=="changed"&&Changed is {} handlers)foreach(Action<Guid> handler in handlers.GetInvocationList())try{handler(value.CaseId);}catch{/* Observers cannot fail a durable save. */}
    }
    public (Guid Id,ChannelReader<HubEvent> Reader) Subscribe(Guid caseId)
    {
        var id=Guid.NewGuid();var channel=Channel.CreateBounded<HubEvent>(new BoundedChannelOptions(32){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true});listeners[id]=(caseId,channel);return(id,channel.Reader);
    }
    public void Unsubscribe(Guid id){if(listeners.TryRemove(id,out var listener))listener.Channel.Writer.TryComplete();}
}
public sealed class ObservableRepository(IRepairRepository inner,HubEvents events):IRepairRepository
{
    public Task InitializeAsync(CancellationToken token=default)=>inner.InitializeAsync(token);
    public Task<IReadOnlyList<RepairCase>> SearchAsync(CaseQuery query,CancellationToken token=default)=>inner.SearchAsync(query,token);
    public Task<RepairCase?> GetAsync(Guid id,CancellationToken token=default)=>inner.GetAsync(id,token);
    public async Task<RepairCase> SaveAsync(RepairCase item,CancellationToken token=default){var saved=await inner.SaveAsync(item,token).ConfigureAwait(false);events.Publish(new("changed",saved.Id,saved.Revision));return saved;}
    public Task<DashboardCounts> GetDashboardAsync(CancellationToken token=default)=>inner.GetDashboardAsync(token);
    public Task<IReadOnlyList<Classification>> GetClassificationsAsync(CancellationToken token=default)=>inner.GetClassificationsAsync(token);
}
