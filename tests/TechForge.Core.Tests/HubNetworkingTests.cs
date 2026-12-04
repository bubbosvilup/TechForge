using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.AI;
using TechForge.Core;
using TechForge.Infrastructure;
using TechForge.Mobile;
using Xunit;
namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests:IAsyncLifetime
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"TechForge.Network.Tests",Guid.NewGuid().ToString("N"));
    private readonly Clock clock=new();
    private readonly HubEvents events=new();
    private readonly FakeAi provider=new();
    private DeviceSessions sessions=null!;
    private SqliteRepairRepository database=null!;
    private IRepairRepository repository=null!;
    private AttachmentService attachments=null!;
    private AiConfiguration configuration=null!;
    private AiEngine engine=null!;
    private HubServer server=null!;
    private HubNetworkOptions options=null!;
    private RepairCase first=null!,second=null!;
    private HttpClient anonymous=null!;
    private readonly List<HttpClient> clients=[];
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static readonly byte[] Png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    public async Task InitializeAsync()
    {
        sessions=new(clock);database=new(new(){DirectoryPath=root});repository=new ObservableRepository(database,events);attachments=new(repository,new(){DirectoryPath=root});
        configuration=new(new Store());await configuration.SaveCredentialAsync("OpenAI","synthetic-not-a-real-key");await configuration.SaveAsync(new(){Provider="OpenAI",EnableOpenAiApi=true,Model="synthetic",AutomaticMemory=false,ExternalConsent=true});
        engine=new(repository,database,configuration,[provider],new(repository,attachments));server=new(repository,attachments,engine,sessions,events,clock);
        await repository.InitializeAsync();first=await repository.SaveAsync(new(){Title="Synthetic repair A"});second=await repository.SaveAsync(new(){Title="Synthetic unrelated B"});
        options=new(){Port=FreePort()};await server.StartAsync(options);anonymous=Client();
    }
    private static int FreePort(){using var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();return ((IPEndPoint)socket.LocalEndpoint).Port;}
    private HttpClient Client(){var c=new HttpClient(new HttpClientHandler{UseCookies=true,AllowAutoRedirect=false}){BaseAddress=new Uri(server.Endpoint),Timeout=TimeSpan.FromSeconds(10)};c.DefaultRequestHeaders.Add("Origin",server.Endpoint);clients.Add(c);return c;}
    private async Task<(HttpClient Client,Guid Session)> Pair(DeviceProfile profile=DeviceProfile.Technician,Guid? caseId=null,bool approve=true)
    {
        var c=Client();var grant=sessions.CreateGrant(profile,caseId);using var response=await c.PostAsJsonAsync("/api/pair",new PairRequest(grant.Code,"Synthetic browser"));response.EnsureSuccessStatusCode();
        Assert.Contains("httponly",string.Join(";",response.Headers.GetValues("Set-Cookie")).ToLowerInvariant());Assert.Contains("samesite=strict",string.Join(";",response.Headers.GetValues("Set-Cookie")).ToLowerInvariant());
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var id=json.RootElement.GetProperty("id").GetGuid();if(approve)sessions.Approve(id);
        using var session=await c.GetAsync("/api/session");using var data=JsonDocument.Parse(await session.Content.ReadAsStringAsync());c.DefaultRequestHeaders.Add("X-TechForge-CSRF",data.RootElement.GetProperty("csrf").GetString());return(c,id);
    }
    [Fact]
    public async Task SelectedStorageGrantRejectsOtherSessionAndStaleInventory()
    {
        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}/diagnostics";
        var empty = JsonSerializer.SerializeToElement(new { });
        var disk = Guid.NewGuid();
        async Task<DiagnosticPermit> Approve(DiagnosticSelection operation)
        {
            using var approval = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
            approval.EnsureSuccessStatusCode();
            return Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        }
        async Task<Guid> PublishInventory()
        {
            var permit = await Approve(new("storage", 1, empty));
            var snapshot = Guid.NewGuid();
            var now = clock.GetUtcNow();
            var output = JsonSerializer.SerializeToElement(new { Acquisition = new[] { new { ExecutionId = snapshot.ToString() } },
                PhysicalDisks = new[] { new { Id = disk.ToString(), Model = "Synthetic disk" } } });
            using var saved = await client.PostAsJsonAsync(route + "/result",
                new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.StandardUser));
            saved.EnsureSuccessStatusCode();
            return snapshot;
        }
        var operation = new DiagnosticSelection("storage.smart.read", 1, empty, new(await PublishInventory(), disk));
        using var foreign = await other.PostAsJsonAsync(route + "/capabilities", new[] { operation });
        Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
        using var advertised = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation });
        advertised.EnsureSuccessStatusCode();
        var permit = await Approve(operation);
        await PublishInventory();
        using var stale = await client.PostAsJsonAsync($"{route}/permits/{permit.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
    }

    [Fact]
    public async Task DiagnosticsRequireCaseScopedApprovalAndPersistUnverifiedIdempotentEvidence()
    {
        var (client, session) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, first.Id);
        var (technician, _) = await Pair();
        var route = $"/api/cases/{first.Id}/diagnostics";
        var operation = new DiagnosticSelection("system", 1, JsonSerializer.SerializeToElement(new { }));
        using var forbidden = await technician.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var unapproved = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], false));
        Assert.Equal(HttpStatusCode.BadRequest, unapproved.StatusCode);
        using var badVersion = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation with { Version = 99 } });
        Assert.Equal(HttpStatusCode.BadRequest, badVersion.StatusCode);
        using var advertised = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation });
        Assert.Equal(HttpStatusCode.NoContent, advertised.StatusCode);
        using var noProposal = await client.GetAsync(route + "/proposal");
        Assert.Equal(HttpStatusCode.NoContent, noProposal.StatusCode);
        using var approval = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
        approval.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        Assert.Equal(first.Id, permit.CaseId);
        Assert.Equal(session, permit.SessionId);
        var claimPath = route + $"/permits/{permit.Id}/claim";
        using var wrongClaim = await other.PostAsJsonAsync(claimPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, wrongClaim.StatusCode);
        using var claimed = await client.PostAsJsonAsync(claimPath, new { });
        Assert.Equal(HttpStatusCode.NoContent, claimed.StatusCode);
        using var duplicateClaim = await client.PostAsJsonAsync(claimPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, duplicateClaim.StatusCode);
        var now = clock.GetUtcNow();
        var output = JsonSerializer.SerializeToElement(new { Windows = new[] { new { Caption = "Synthetic Windows" } } });
        var result = new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.StandardUser);

        using var crossCase = await client.PostAsJsonAsync($"/api/cases/{second.Id}/diagnostics/result", result);
        Assert.Equal(HttpStatusCode.Forbidden, crossCase.StatusCode);
        using var crossSession = await other.PostAsJsonAsync(route + "/result", result);
        Assert.Equal(HttpStatusCode.Forbidden, crossSession.StatusCode);
        using var saved = await client.PostAsJsonAsync(route + "/result", result);
        saved.EnsureSuccessStatusCode();
        using var replay = await client.PostAsJsonAsync(route + "/result", result);
        replay.EnsureSuccessStatusCode();
        using var changed = await client.PostAsJsonAsync(route + "/result", result with { CompletedAtUtc = now.AddSeconds(1) });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        var message = Assert.Single((await repository.GetAsync(first.Id))!.Messages);
        Assert.Equal(permit.Id, message.Id);
        Assert.Equal(ChatRole.System, message.Role);
        Assert.Equal(MessageContentType.DiagnosticResult, message.ContentType);
        Assert.Equal(EvidenceKind.UnverifiedObservation, message.Evidence);
        Assert.Equal($"Workbench:{session}", message.Source);

        var trigger = await Message(client, "Interpret the synthetic diagnosis evidence");
        var review = await Prepare(client, trigger.Id);
        Assert.Contains(message.Id.ToString(), review.EvidenceText);
        Assert.Contains("Synthetic Windows", review.EvidenceText);

        sessions.Revoke(session);
        using var revoked = await client.PostAsJsonAsync(route + "/result", result);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }
    [Fact]
    public async Task LaboratoryIntelligenceIsNotExposedToRepairSessions()
    {
        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        foreach(var route in new[]{"/api/analytics","/api/knowledge","/api/intelligence","/api/import","/api/historical","/api/laboratory","/api/cases"})
        {
            using var response = await client.GetAsync(route);
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
        }
    }

    private async Task<ChatMessage> Message(HttpClient c,string text="Synthetic technician observation",Guid? submission=null)
    {
        using var r=await c.PostAsJsonAsync($"/api/cases/{first.Id}/messages",new MessageRequest(submission??Guid.NewGuid(),text));r.EnsureSuccessStatusCode();return(await r.Content.ReadFromJsonAsync<ChatMessage>())!;
    }
    private async Task<OutgoingReview> Prepare(HttpClient c,Guid message,bool retry=false)
    {
        using var r=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/prepare",new PrepareRequest(message,[],retry));r.EnsureSuccessStatusCode();return(await r.Content.ReadFromJsonAsync<OutgoingReview>())!;
    }
    private static ApproveRequest Approve(OutgoingReview r)=>new(r.ReviewId,r.EvidenceText,r.UserText,true);
    private static async Task Wait(Func<Task<bool>> condition){for(var i=0;i<100;i++){if(await condition())return;await Task.Delay(25);}Assert.Fail("Expected condition did not complete.");}
    [Fact] public async Task ServerLifecycleBindsLoopbackAndNeverStartsAnotherDataStore()
    {
        Assert.StartsWith("http://127.0.0.1:",server.Endpoint);Assert.True(server.Running);using var rootPage=await anonymous.GetAsync("/");Assert.Equal(HttpStatusCode.OK,rootPage.StatusCode);
        Assert.Contains("no-store",rootPage.Headers.CacheControl!.ToString());Assert.Contains("script-src 'self'",rootPage.Headers.GetValues("Content-Security-Policy").Single());
        await server.StartAsync(new(){Port=FreePort()});Assert.EndsWith(":"+options.Port,server.Endpoint);
        await server.StopAsync();Assert.False(server.Running);Assert.Empty(sessions.List());await server.StartAsync(options);Assert.True(server.Running);
    }
    [Theory][InlineData("/api/cases")][InlineData("/api/session")][InlineData("/api/events?caseId=00000000-0000-0000-0000-000000000000")]
    public async Task UnauthorizedRequestsAreRejected(string path){using var response=await anonymous.GetAsync(path);Assert.Equal(HttpStatusCode.Unauthorized,response.StatusCode);}
    [Fact] public async Task PairingRequiresApprovalAndIsOneTime()
    {
        var c=Client();var grant=sessions.CreateGrant(DeviceProfile.Repair,first.Id);
        using var response=await c.PostAsJsonAsync("/api/pair",new PairRequest(grant.Code,"Synthetic repair PC"));response.EnsureSuccessStatusCode();
        using var blocked=await c.GetAsync($"/api/cases/{first.Id}");Assert.Equal(HttpStatusCode.Unauthorized,blocked.StatusCode);
        using var replay=await anonymous.PostAsJsonAsync("/api/pair",new PairRequest(grant.Code,"Replay"));Assert.Equal(HttpStatusCode.Forbidden,replay.StatusCode);
        var pending=Assert.Single(sessions.List());Assert.False(pending.Approved);sessions.Approve(pending.Id);using var allowed=await c.GetAsync($"/api/cases/{first.Id}");Assert.Equal(HttpStatusCode.OK,allowed.StatusCode);
    }
    [Fact] public async Task PairingAndApprovedSessionExpire()
    {
        var grant=sessions.CreateGrant(DeviceProfile.Technician,null);clock.Advance(TimeSpan.FromMinutes(3));
        using var expired=await anonymous.PostAsJsonAsync("/api/pair",new PairRequest(grant.Code,"Expired"));Assert.Equal(HttpStatusCode.Forbidden,expired.StatusCode);
        var(c,_)=await Pair(DeviceProfile.Repair,first.Id);clock.Advance(TimeSpan.FromHours(5));using var request=await c.GetAsync($"/api/cases/{first.Id}");Assert.Equal(HttpStatusCode.Unauthorized,request.StatusCode);
    }
    [Fact] public async Task PairingAttemptsAreRateLimited()
    {
        for(var i=0;i<5;i++){using var r=await anonymous.PostAsJsonAsync("/api/pair",new PairRequest("wrong","Synthetic"));Assert.Equal(HttpStatusCode.Forbidden,r.StatusCode);}
        using var limited=await anonymous.PostAsJsonAsync("/api/pair",new PairRequest("wrong","Synthetic"));Assert.Equal(HttpStatusCode.TooManyRequests,limited.StatusCode);
    }
    [Fact] public async Task RepairSessionCannotEnumerateCreateOrAccessAnotherCase()
    {
        var(c,_)=await Pair(DeviceProfile.Repair,first.Id);using var own=await c.GetAsync($"/api/cases/{first.Id}");Assert.Equal(HttpStatusCode.OK,own.StatusCode);
        using var list=await c.GetAsync("/api/cases");Assert.Equal(HttpStatusCode.Forbidden,list.StatusCode);
        using var other=await c.GetAsync($"/api/cases/{second.Id}");Assert.Equal(HttpStatusCode.Forbidden,other.StatusCode);
        using var create=await c.PostAsJsonAsync("/api/cases",new CreateCaseRequest(Guid.NewGuid(),"Unauthorized"));Assert.Equal(HttpStatusCode.Forbidden,create.StatusCode);
        using var otherMessage=await c.PostAsJsonAsync($"/api/cases/{second.Id}/messages",new MessageRequest(Guid.NewGuid(),"Unauthorized"));Assert.Equal(HttpStatusCode.Forbidden,otherMessage.StatusCode);
    }
    [Fact] public async Task CrossCaseAttachmentsAndFilesystemAreNotExposed()
    {
        var image=await attachments.ImportAsync(second.Id,new MemoryStream(Png),"synthetic.png","image/png","Test");var(c,_)=await Pair(DeviceProfile.Repair,first.Id);
        using var cross=await c.GetAsync($"/api/cases/{second.Id}/attachments/{image.Id}");Assert.Equal(HttpStatusCode.Forbidden,cross.StatusCode);
        using var disguised=await c.GetAsync($"/api/cases/{first.Id}/attachments/{image.Id}");Assert.Equal(HttpStatusCode.NotFound,disguised.StatusCode);
        foreach(var path in new[]{"/techforge.db","/Attachments/test.png","/api/provider","/Settings/ai-hub.dpapi"}){using var r=await c.GetAsync(path);Assert.Equal(HttpStatusCode.NotFound,r.StatusCode);}
        var body=await c.GetStringAsync($"/api/cases/{first.Id}");Assert.DoesNotContain("relativePath",body);Assert.DoesNotContain("synthetic-not-a-real-key",body);
    }
    [Fact] public async Task RevocationAndDisconnectImmediatelyRejectSubsequentRequests()
    {
        var(c,id)=await Pair();sessions.Revoke(id);using var revoked=await c.GetAsync("/api/cases");Assert.Equal(HttpStatusCode.Unauthorized,revoked.StatusCode);
        var(other,_)=await Pair();using var disconnect=await other.PostAsJsonAsync("/api/disconnect",new{});Assert.Equal(HttpStatusCode.NoContent,disconnect.StatusCode);
        using var after=await other.GetAsync("/api/cases");Assert.Equal(HttpStatusCode.Unauthorized,after.StatusCode);
    }
    [Fact] public async Task OriginHostAndCsrfAreChecked()
    {
        var(c,_)=await Pair();c.DefaultRequestHeaders.Remove("X-TechForge-CSRF");using var noCsrf=await c.PostAsJsonAsync($"/api/cases/{first.Id}/messages",new MessageRequest(Guid.NewGuid(),"Synthetic"));Assert.Equal(HttpStatusCode.Forbidden,noCsrf.StatusCode);
        c.DefaultRequestHeaders.Remove("Origin");c.DefaultRequestHeaders.Add("Origin","https://hostile.invalid");using var origin=await c.GetAsync("/api/cases");Assert.Equal(HttpStatusCode.Forbidden,origin.StatusCode);
        using var request=new HttpRequestMessage(HttpMethod.Get,"/");request.Headers.Host="hostile.invalid";using var host=await anonymous.SendAsync(request);Assert.Equal(HttpStatusCode.Forbidden,host.StatusCode);
    }
    [Fact] public async Task DuplicateAndConcurrentMessagesUseAuthoritativeSequences()
    {
        var(c,_)=await Pair();var(d,_)=await Pair();var id=Guid.NewGuid();var a=await Message(c,submission:id);var b=await Message(d,submission:id);Assert.Equal(a.Id,b.Id);Assert.Equal(a.Sequence,b.Sequence);
        using var mismatch=await c.PostAsJsonAsync($"/api/cases/{first.Id}/messages",new MessageRequest(id,"Different payload"));Assert.Equal(HttpStatusCode.Conflict,mismatch.StatusCode);
        await Task.WhenAll(Message(c,"Synthetic concurrent C"),Message(d,"Synthetic concurrent D"));
        var saved=(await repository.GetAsync(first.Id))!;Assert.Equal(3,saved.Messages.Count);Assert.Equal(new long[]{1,2,3},saved.Messages.Select(m=>m.Sequence));
        var desktop=await repository.GetAsync(first.Id);desktop!.AddTechnicianMessage("Synthetic desktop message");await repository.SaveAsync(desktop);
        var view=await c.GetStringAsync($"/api/cases/{first.Id}");Assert.Contains("Synthetic desktop message",view);
    }
    [Fact] public async Task CaseCreationIsDurablyIdempotent()
    {
        var(c,_)=await Pair();var request=new CreateCaseRequest(Guid.NewGuid(),"Synthetic photographed order");
        using var one=await c.PostAsJsonAsync("/api/cases",request);one.EnsureSuccessStatusCode();using var two=await c.PostAsJsonAsync("/api/cases",request);two.EnsureSuccessStatusCode();
        Assert.Equal(3,(await repository.SearchAsync(new())).Count);
    }
    [Fact] public async Task InvalidUploadsAreRejectedAndOriginalImageUploadIsIdempotent()
    {
        var(c,_)=await Pair();var id=Guid.NewGuid();
        async Task<HttpResponseMessage> Upload(byte[] bytes,string name="synthetic.png",Guid? submission=null)
        {
            var content=new ByteArrayContent(bytes);content.Headers.ContentType=new("image/png");using var request=new HttpRequestMessage(HttpMethod.Post,$"/api/cases/{first.Id}/attachments"){Content=content};request.Headers.Add("X-File-Name",Uri.EscapeDataString(name));request.Headers.Add("X-Submission-Id",(submission??id).ToString());return await c.SendAsync(request);
        }
        using var bad=await Upload(new byte[50]);Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
        using var extension=await Upload(Png,"synthetic.heic");Assert.Equal(HttpStatusCode.BadRequest,extension.StatusCode);
        using var path=await Upload(Png,"../synthetic.png");Assert.Equal(HttpStatusCode.BadRequest,path.StatusCode);
        using var firstUpload=await Upload(Png);firstUpload.EnsureSuccessStatusCode();using var replay=await Upload(Png);replay.EnsureSuccessStatusCode();
        var saved=(await repository.GetAsync(first.Id))!;Assert.Single(saved.Attachments);Assert.Equal(Png,await attachments.ReadVerifiedAsync(first.Id,id));Assert.Equal(0,provider.Calls);
        using var image=await c.GetAsync($"/api/cases/{first.Id}/attachments/{id}");image.EnsureSuccessStatusCode();Assert.Equal(Png,await image.Content.ReadAsByteArrayAsync());
    }
    [Fact] public async Task RealtimeSubscriptionAndDeliveryAreCaseScopedAndRevocable()
    {
        var(c,id)=await Pair(DeviceProfile.Repair,first.Id);
        using var forbidden=await c.GetAsync($"/api/events?caseId={second.Id}");Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
        using var request=new HttpRequestMessage(HttpMethod.Get,$"/api/events?caseId={first.Id}");using var stream=await c.SendAsync(request,HttpCompletionOption.ResponseHeadersRead);stream.EnsureSuccessStatusCode();
        using var reader=new StreamReader(await stream.Content.ReadAsStreamAsync());Assert.Contains("ready",(await reader.ReadLineAsync())!);await reader.ReadLineAsync();
        events.Publish(new("changed",second.Id,999));await Message(c);
        var line=await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));Assert.Contains(first.Id.ToString(),line);Assert.DoesNotContain(second.Id.ToString(),line);
        sessions.Revoke(id);using var revoked=await c.GetAsync($"/api/cases/{first.Id}");Assert.Equal(HttpStatusCode.Unauthorized,revoked.StatusCode);
        Assert.Contains("event: revoked",await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(3)));
    }
    [Fact] public async Task ReconnectionReadsDurableHistoryWithoutReplaySubmission()
    {
        var(c,_)=await Pair();await Message(c,"Synthetic before reconnect");
        using(var response=await c.GetAsync($"/api/cases/{first.Id}")){Assert.Contains("Synthetic before reconnect",await response.Content.ReadAsStringAsync());}
        var desktop=(await repository.GetAsync(first.Id))!;desktop.AddTechnicianMessage("Synthetic while disconnected");await repository.SaveAsync(desktop);
        var restored=await c.GetStringAsync($"/api/cases/{first.Id}");Assert.Contains("Synthetic before reconnect",restored);Assert.Contains("Synthetic while disconnected",restored);Assert.Equal(2,(await repository.GetAsync(first.Id))!.Messages.Count);
    }
    [Fact] public async Task WebAiUsesExistingEngineAndApprovalCannotBeReplayedOrStolen()
    {
        var(c,_)=await Pair();var(d,_)=await Pair();var message=await Message(c);var review=await Prepare(c,message.Id);Assert.Contains("OpenAI API opzionale a consumo",review.Prices);Assert.DoesNotContain("SOLO GRATUITI",review.Prices);
        using var stolen=await d.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));Assert.Equal(HttpStatusCode.Conflict,stolen.StatusCode);Assert.Equal(0,provider.Calls);
        using var result=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));Assert.Equal(HttpStatusCode.Accepted,result.StatusCode);
        using var replay=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));Assert.Equal(HttpStatusCode.Conflict,replay.StatusCode);
        await Wait(async()=> (await repository.GetAsync(first.Id))!.Messages.Any(m=>m.Role==ChatRole.Assistant));Assert.Equal(1,provider.Calls);Assert.Single(await database.UsageAsync());
        var again=await Prepare(c,message.Id);using var duplicate=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(again));Assert.Equal(HttpStatusCode.Accepted,duplicate.StatusCode);
        await Task.Delay(100);Assert.Equal(1,provider.Calls);Assert.Single((await repository.GetAsync(first.Id))!.Messages,m=>m.Role==ChatRole.Assistant);
    }
    [Fact] public async Task ReviewPrivacyAndCancellationAreEnforcedThroughWeb()
    {
        var(c,_)=await Pair();var message=await Message(c,"Synthetic password=private-value user@example.com observation");var review=await Prepare(c,message.Id);
        Assert.DoesNotContain("private-value",review.UserText);Assert.DoesNotContain("user@example.com",review.UserText);
        provider.Wait=true;using var start=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));start.EnsureSuccessStatusCode();await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var cancel=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/cancel",new{});cancel.EnsureSuccessStatusCode();
        await Wait(async()=> (await database.ListAsync()).Any(r=>r.Status==AiRunStatus.Cancelled));Assert.Equal(1,provider.Calls);
    }
    [Fact] public async Task StopCancelsWebWorkAndInvalidatesSessionsAndGrants()
    {
        var(c,_)=await Pair();provider.Wait=true;var review=await Prepare(c,(await Message(c)).Id);
        using var start=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));start.EnsureSuccessStatusCode();await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var grant=sessions.CreateGrant(DeviceProfile.Technician,null);await server.StopAsync();Assert.False(server.Running);Assert.Empty(sessions.List());Assert.All(await database.ListAsync(),r=>Assert.Equal(AiRunStatus.Cancelled,r.Status));
        await server.StartAsync(options);using var previous=await c.GetAsync("/api/cases");Assert.Equal(HttpStatusCode.Unauthorized,previous.StatusCode);
        using var code=await anonymous.PostAsJsonAsync("/api/pair",new PairRequest(grant.Code,"Old code"));Assert.Equal(HttpStatusCode.Forbidden,code.StatusCode);
    }
    [Fact] public async Task OpenRouterFreeOnlyIsEnforcedAfterBrowserApprovalBeforeAnyInferencePost()
    {
        await server.StopAsync();var posts=0;
        var router=new OpenRouterProvider(new HttpClient(new RouterHandler(r=>
        {
            if(r.Method==HttpMethod.Post)posts++;
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(OpenRouterTests.Catalog,Encoding.UTF8,"application/json")};
        })));
        await configuration.SaveCredentialAsync("OpenRouter","synthetic-router-key");await configuration.SaveAsync(new(){Model="vendor/paid",AutomaticMemory=false,ExternalConsent=true,FreeOnly=true});
        engine=new(repository,database,configuration,[router],new(repository,attachments));server=new(repository,attachments,engine,sessions,events,clock);await server.StartAsync(options);
        var(c,_)=await Pair();var review=await Prepare(c,(await Message(c)).Id);using var approved=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));approved.EnsureSuccessStatusCode();
        await Wait(async()=> (await database.ListAsync()).Any(r=>r.Status==AiRunStatus.Failed));Assert.Equal(0,posts);Assert.Equal("price",Assert.Single(await database.ListAsync()).ErrorCode);Assert.Single((await repository.GetAsync(first.Id))!.Messages,m=>m.Role==ChatRole.Technician);
    }
    [Fact] public async Task RevocationCancelsAnInProgressWebInference()
    {
        var(c,id)=await Pair();provider.Wait=true;var review=await Prepare(c,(await Message(c)).Id);using var start=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));start.EnsureSuccessStatusCode();await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        sessions.Revoke(id);await Wait(async()=> (await database.ListAsync()).Any(r=>r.Status==AiRunStatus.Cancelled));
    }
    [Fact]
    public async Task WorkbenchProposalNeedsOutgoingConsentAndLocalApprovalInTheOriginatingSession()
    {
        await server.StopAsync();
        var posts = 0;
        using var http = new HttpClient(new RouterHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(OpenRouterTests.Catalog.Replace("\"reasoning\"]", "\"reasoning\",\"tools\"]"),
                        Encoding.UTF8, "application/json")
                };
            Interlocked.Increment(ref posts);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_synthetic","type":"function","function":{"name":"propose_workbench_diagnostics","arguments":"{\"capabilities\":[\"system\"]}"}}]},"finish_reason":"tool_calls"}]}

                    data: [DONE]


                    """, Encoding.UTF8, "text/event-stream")
            };
        }));
        await configuration.SaveCredentialAsync("OpenRouter", "synthetic-router-key");
        var settings = new AiSettings { Model = "vendor/model", AutomaticMemory = false };
        await configuration.SaveAsync(settings);
        engine = new(repository, database, configuration, [new OpenRouterProvider(http)], new(repository, attachments));
        server = new(repository, attachments, engine, sessions, events, clock);
        await server.StartAsync(options);

        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}";
        var operation = new DiagnosticSelection("system", 1, JsonSerializer.SerializeToElement(new { }));
        using var advertised = await client.PostAsJsonAsync(route + "/diagnostics/capabilities", new[] { operation });
        advertised.EnsureSuccessStatusCode();
        var trigger = await Message(client);
        using var noConsent = await client.PostAsJsonAsync(route + "/ai/prepare", new PrepareRequest(trigger.Id, []));
        Assert.Equal(HttpStatusCode.Conflict, noConsent.StatusCode);
        Assert.Equal(0, posts);
        settings.ExternalConsent = true;
        await configuration.SaveAsync(settings);
        var review = await Prepare(client, trigger.Id);
        Assert.Contains("system v1", review.Instructions);
        Assert.Equal(0, posts);
        using var approved = await client.PostAsJsonAsync(route + "/ai/approve", Approve(review));
        approved.EnsureSuccessStatusCode();
        await Wait(async () =>
        {
            using var response = await client.GetAsync(route + "/diagnostics/proposal");
            return response.StatusCode == HttpStatusCode.OK;
        });
        var proposal = (await client.GetFromJsonAsync<DiagnosticProposal>(route + "/diagnostics/proposal"))!;
        Assert.Equal("system", Assert.Single(proposal.Operations).Id);
        using var invisible = await other.GetAsync(route + "/diagnostics/proposal");
        Assert.Equal(HttpStatusCode.NoContent, invisible.StatusCode);
        using var stolen = await other.PostAsJsonAsync(route + "/diagnostics/approve", new DiagnosticApproval([operation], true, proposal.RunId));
        Assert.Equal(HttpStatusCode.Conflict, stolen.StatusCode);
        using var declined = await client.PostAsJsonAsync(route + "/diagnostics/approve", new DiagnosticApproval([operation], false, proposal.RunId));
        Assert.Equal(HttpStatusCode.BadRequest, declined.StatusCode);
        using var localApproval = await client.PostAsJsonAsync(route + "/diagnostics/approve", new DiagnosticApproval([operation], true, proposal.RunId));
        localApproval.EnsureSuccessStatusCode();
        Assert.Equal(proposal.RunId, Assert.Single((await localApproval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!).ProposalRunId);
        Assert.Equal(1, posts);
        Assert.DoesNotContain((await repository.GetAsync(first.Id))!.Messages, x => x.ContentType == MessageContentType.DiagnosticResult);
    }
    [Fact]
    public async Task CommandClaimsAreTargetBoundRevocableAndPersistOnlyReviewedSummary()
    {
        var (client, session) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, second.Id);
        var path = $"/api/cases/{first.Id}/diagnostics";
        var operation = new DiagnosticSelection("windows.dism.check", 1, JsonSerializer.SerializeToElement(new { }));
        using var advertised = await client.PostAsJsonAsync(path + "/capabilities", new[] { operation });
        advertised.EnsureSuccessStatusCode();
        async Task<DiagnosticPermit> ApproveCommand()
        {
            using var approval = await client.PostAsJsonAsync(path + "/approve", new DiagnosticApproval([operation], true));
            approval.EnsureSuccessStatusCode();
            return Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        }
        var permit = await ApproveCommand();
        var claimPath = path + $"/permits/{permit.Id}/claim";
        var output = JsonSerializer.SerializeToElement(new
        {
            CommandSummary = new[] { new { ExitCode = "0", Interpretation = "Unknown", Truncated = "false", Termination = "NotRequested" } }
        });
        var result = new DiagnosticSubmission(permit.Id, permit.ApprovedAtUtc, permit.ApprovedAtUtc,
            DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.Elevated);
        using var unclaimed = await client.PostAsJsonAsync(path + "/result", result);
        Assert.Equal(HttpStatusCode.Forbidden, unclaimed.StatusCode);
        using var wrongCase = await other.PostAsJsonAsync($"/api/cases/{second.Id}/diagnostics/permits/{permit.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, wrongCase.StatusCode);
        using var claim = await client.PostAsJsonAsync(claimPath, new { });
        Assert.Equal(HttpStatusCode.NoContent, claim.StatusCode);
        using var replay = await client.PostAsJsonAsync(claimPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
        using var submitted = await client.PostAsJsonAsync(path + "/result", result);
        submitted.EnsureSuccessStatusCode();
        using var retry = await client.PostAsJsonAsync(path + "/result", result);
        retry.EnsureSuccessStatusCode();
        var saved = Assert.Single((await repository.GetAsync(first.Id))!.Messages, message => message.Id == permit.Id);
        Assert.Contains("Unverified machine observation", saved.Content);
        Assert.DoesNotContain("Stdout", saved.Content);
        var revoked = await ApproveCommand();
        sessions.Revoke(session);
        using var denied = await client.PostAsJsonAsync(path + $"/permits/{revoked.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task ReviewedWorkflowSummaryUsesExistingCaseScopedIdempotentMessageRoute()
    {
        var (workbench, _) = await Pair(DeviceProfile.Repair, first.Id);
        var (otherTarget, _) = await Pair(DeviceProfile.Repair, second.Id);
        var submission = Guid.NewGuid();
        var reference = Guid.NewGuid();
        string text = $"Procedura sintetica v1 · Osservazioni Workbench non verificate · Evidenza {reference:D}";
        using var rejected = await otherTarget.PostAsJsonAsync($"/api/cases/{first.Id}/messages", new MessageRequest(submission, text));
        Assert.False(rejected.IsSuccessStatusCode);
        var saved = await Message(workbench, text, submission);
        var duplicate = await Message(workbench, text, submission);
        Assert.Equal(saved.Id, duplicate.Id);
        Assert.Contains(reference.ToString("D"), saved.Content);
        Assert.Single((await repository.GetAsync(first.Id))!.Messages, m => m.Id == saved.Id);
        Assert.DoesNotContain((await repository.GetAsync(second.Id))!.Messages, m => m.Id == saved.Id);
    }

    [Fact] public async Task WebCannotBypassConsentOrImageApprovalOrPricePolicy()
    {
        var(c,_)=await Pair();var message=await Message(c);var s=await configuration.LoadAsync();s.ExternalConsent=false;await configuration.SaveAsync(s);
        using var denied=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/prepare",new PrepareRequest(message.Id,[]));Assert.Equal(HttpStatusCode.Conflict,denied.StatusCode);Assert.Equal(0,provider.Calls);
        s.ExternalConsent=true;s.ModelSupportsImages=true;await configuration.SaveAsync(s);var image=await attachments.ImportAsync(first.Id,new MemoryStream(Png),"synthetic.png","image/png","Test");
        using var prepared=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/prepare",new PrepareRequest(message.Id,[image.Id]));prepared.EnsureSuccessStatusCode();var review=(await prepared.Content.ReadFromJsonAsync<OutgoingReview>())!;
        using var noImages=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review) with{ImagesApproved=false});Assert.Equal(HttpStatusCode.BadRequest,noImages.StatusCode);Assert.Equal(0,provider.Calls);
    }
    [Fact] public async Task ReviewExpiresAndCannotBeMovedToAnotherCase()
    {
        var(c,_)=await Pair();var review=await Prepare(c,(await Message(c)).Id);
        using var moved=await c.PostAsJsonAsync($"/api/cases/{second.Id}/ai/approve",Approve(review));Assert.Equal(HttpStatusCode.Conflict,moved.StatusCode);Assert.Equal(0,provider.Calls);
        clock.Advance(TimeSpan.FromMinutes(6));using var expired=await c.PostAsJsonAsync($"/api/cases/{first.Id}/ai/approve",Approve(review));Assert.Equal(HttpStatusCode.Conflict,expired.StatusCode);Assert.Equal(0,provider.Calls);
    }
    [Fact] public async Task PortConflictReportsFailureAndDoesNotStopOriginalServer()
    {
        await using var other=new HubServer(repository,attachments,engine,new(),events);await Assert.ThrowsAnyAsync<IOException>(()=>other.StartAsync(options));Assert.False(other.Running);Assert.True(server.Running);using var response=await anonymous.GetAsync("/");response.EnsureSuccessStatusCode();
    }
    [Theory][InlineData("0.0.0.0")][InlineData("192.168.1.1")][InlineData("8.8.8.8")]
    public void DefaultConfigurationRejectsNonLoopbackBindings(string address)=>Assert.Throws<ArgumentException>(()=>new HubNetworkOptions{BindAddress=address}.ValidateAddress());
    [Fact] public void LanNeedsExplicitCertificateAndHostnameValidation()
    {
        Assert.Throws<ArgumentException>(()=>new HubNetworkOptions{EnableLan=true}.LoadCertificate());
        using var rsa=RSA.Create(2048);var request=new CertificateRequest("CN=synthetic.invalid",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);var san=new SubjectAlternativeNameBuilder();san.AddDnsName("synthetic.invalid");request.CertificateExtensions.Add(san.Build());
        using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(1));
        Assert.Throws<ArgumentException>(()=>HubNetworkOptions.ValidateCertificate(cert,"different.invalid",DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(()=>HubNetworkOptions.ValidateCertificate(cert,"synthetic.invalid",DateTimeOffset.UtcNow.AddDays(2)));
        using var publicOnly=X509CertificateLoader.LoadCertificate(cert.Export(X509ContentType.Cert));Assert.Throws<ArgumentException>(()=>HubNetworkOptions.ValidateCertificate(publicOnly,"synthetic.invalid",DateTimeOffset.UtcNow));
    }
    [Fact] public async Task StaticClientNeverInterpretsUntrustedHtmlOrStoresCredentials()
    {
        var script=await anonymous.GetStringAsync("/app.js");Assert.DoesNotContain("innerHTML",script);Assert.DoesNotContain("localStorage",script);Assert.DoesNotContain("eval(",script);Assert.Contains("textContent",script);Assert.Contains("history.replaceState",script);
        var(c,_)=await Pair();await Message(c,"<script>alert('synthetic')</script>");var history=await c.GetStringAsync($"/api/cases/{first.Id}");Assert.Contains("application/json",(await c.GetAsync($"/api/cases/{first.Id}")).Content.Headers.ContentType!.ToString());Assert.Contains("synthetic",history);
    }
    public async Task DisposeAsync(){foreach(var client in clients)client.Dispose();await server.DisposeAsync();sessions.Dispose();SqliteConnection.ClearAllPools();if(Directory.Exists(root))Directory.Delete(root,true);}
    private sealed class Clock:TimeProvider{private DateTimeOffset now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>now;public void Advance(TimeSpan value)=>now+=value;}
    private sealed class RouterHandler(Func<HttpRequestMessage,HttpResponseMessage> respond):HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(respond(request));}
    private sealed class Store:IProtectedConfigurationStore{private string? value;public Task<string?> ReadAsync(CancellationToken token=default)=>Task.FromResult(value);public Task WriteAsync(string content,CancellationToken token=default){value=content;return Task.CompletedTask;}}
    private sealed class FakeAi:IAiProvider
    {
        public string Id=>"OpenAI";public int Calls;public bool Wait;public string Reply="Synthetic response";public TaskCompletionSource Started { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProviderCapabilities Capabilities(AiSettings s)=>new(true,true,false,false,false);
        public Task<string> TestConnectionAsync(AiSettings s,string key,CancellationToken token=default)=>Task.FromResult("synthetic");
        public async IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string key,[EnumeratorCancellation]CancellationToken token=default)
        {Interlocked.Increment(ref Calls);yield return new(Reply);Started.TrySetResult();if(Wait)await Task.Delay(Timeout.Infinite,token);yield return new(Terminal:true,Complete:true,Usage:new(5,3,0));}
    }
}
