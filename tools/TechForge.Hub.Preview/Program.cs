using System.Net;
using System.Net.Sockets;
using TechForge.AI;
using TechForge.Core;
using TechForge.Infrastructure;
using TechForge.Mobile;

// Explicit development harness, never included in Hub/USB app publication. No provider or real repair PC exists.
var root = Path.Combine(Path.GetTempPath(), "TechForge.Hub.SyntheticPreview", Guid.NewGuid().ToString("N"));
var data = new LocalDataOptions { DirectoryPath = root };
var events = new HubEvents();
var database = new SqliteRepairRepository(data);
IRepairRepository repository = new ObservableRepository(database, events);
await repository.InitializeAsync();
var first = new RepairCase { Title = "DATI SINTETICI · Avvio intermittente", IsTitleProvisional = true };
first.Messages.Add(new() { RepairCaseId = first.Id, Role = ChatRole.Technician,
    Content = "ANTEPRIMA SINTETICA. Il PC della lavorazione è spento e smontato. La chat comunica direttamente con questo Hub di prova.", Source = "Synthetic preview" });
await repository.SaveAsync(first);
await repository.SaveAsync(new() { Title = "DATI SINTETICI · Notebook in manutenzione", IsTitleProvisional = true });
var attachments = new AttachmentService(repository, data);
var configuration = new AiConfiguration(new PreviewSettings());
var engine = new AiEngine(repository, database, configuration, [], new(repository, attachments));
using var sessions = new DeviceSessions();
IDeviceReferenceCatalog? catalog = args.Length > 0 ? new DeviceReferenceCatalog(new() { DirectoryPath = Path.GetFullPath(args[0]) }, data) : null;
await using var server = new HubServer(repository, attachments, engine, sessions, events, deviceCatalog: catalog);
using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port;
listener.Stop();
await server.StartAsync(new() { Port = port });
var grant = sessions.CreateGrant(DeviceProfile.ChatPhoto, null);
Console.WriteLine("SYNTHETIC DEVELOPMENT PREVIEW / NO AI PROVIDERS / NO REPAIR DEVICE");
Console.WriteLine("URL=" + server.Endpoint + "/capture/");
Console.WriteLine("PAIR=" + grant.Code);
Console.WriteLine("ROOT=" + root);
Console.WriteLine("Type code for a fresh pairing code, approve for pending synthetic phone requests, stop to close this isolated preview.");
while (await Console.In.ReadLineAsync() is { } command && command != "stop")
{
    if (command == "code") Console.WriteLine("PAIR=" + sessions.CreateGrant(DeviceProfile.ChatPhoto, null).Code);
    if (command == "approve")
    {
        foreach (var device in sessions.List().Where(device => !device.Approved)) sessions.Approve(device.Id);
        Console.WriteLine("Approved pending synthetic device requests.");
    }
}
await server.StopAsync();

sealed class PreviewSettings : IProtectedConfigurationStore
{
    private string? value;
    public Task<string?> ReadAsync(CancellationToken token = default) => Task.FromResult(value);
    public Task WriteAsync(string content, CancellationToken token = default) { value = content; return Task.CompletedTask; }
}
