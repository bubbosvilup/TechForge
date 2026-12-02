using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using TechForge.AI;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;
public sealed class AiTests : IDisposable
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"TechForge.Tests",Guid.NewGuid().ToString("N"));
    private const string Key="sk-test-secret-never-persist-123456";
    private readonly TestStore protectedStore=new();
    private SqliteRepairRepository Repo=>new(new(){DirectoryPath=root});
    private AttachmentService Attachments=>new(Repo,new(){DirectoryPath=root});
    private AiConfiguration Config=>new(protectedStore);
    private async Task<(RepairCase Case,PreparedTurn Turn)> Start(bool memory=false)
    {
        await Repo.InitializeAsync();var item=await Repo.SaveAsync(new RepairCase{Title="Nuova conversazione",IsTitleProvisional=true});
        item.AddTechnicianMessage("Portatile Lenovo T480 con 16 GB RAM. Errore all'avvio.");item=await Repo.SaveAsync(item);
        await Config.SaveCredentialAsync("OpenAI",Key);await Config.SaveAsync(new(){Provider="OpenAI",EnableOpenAiApi=true,Model="test-model",ExternalConsent=true,AutomaticMemory=memory,ModelSupportsStructuredOutputs=memory});
        var turn=await Context.PrepareAsync(item.Id,item.Messages[0].Id,[],await Config.LoadAsync());turn.Approved=true;turn.ImagesReviewed=true;return(item,turn);
    }
    private CaseContextService Context=>new(Repo,Attachments);
    private AiEngine Engine(IAiProvider provider)=>new(Repo,Repo,Config,[provider],Context);
    [Theory][InlineData(false)][InlineData(true)]
    public async Task OpenRouterUsesSeparateMemoryModelAndBlocksMemoryPriceChanges(bool memoryBecomesPaid)
    {
        var(item,_)=await Start();
        await Config.SaveCredentialAsync("OpenRouter",Key);
        await Config.SaveAsync(new(){Model="vendor/model",MemoryModel="vendor/memory",ExternalConsent=true,MemorySupportsStructuredOutputs=true});
        var sent=new List<string>();var catalogs=0;
        var provider=new OpenRouterProvider(new HttpClient(new Handler(async r=>
        {
            if(r.Method==HttpMethod.Get)
            {
                catalogs++;var catalog=OpenRouterTests.Catalog;
                if(memoryBecomesPaid&&catalogs>=3)catalog=catalog.Replace("\"prompt\":\"0\"","\"prompt\":\"0.001\"");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(catalog)};
            }
            using var json=JsonDocument.Parse(await r.Content!.ReadAsStringAsync());var model=json.RootElement.GetProperty("model").GetString()!;sent.Add(model);
            var content=JsonSerializer.Serialize(model=="vendor/memory"?"{\"items\":[]}":"Synthetic response");
            return Sse($"data: {{\"model\":\"{model}/resolved\",\"choices\":[{{\"delta\":{{\"content\":{content}}},\"finish_reason\":\"stop\"}}]}}\n\ndata: [DONE]\n\n");
        })));
        var engine=Engine(provider);var turn=await engine.PrepareAsync(item.Id,item.Messages[0].Id,[]);turn.Approved=true;
        var result=await engine.GenerateAsync(turn);Assert.Equal(AiRunStatus.Completed,result.Status);Assert.Equal(3,catalogs);
        Assert.Equal(memoryBecomesPaid?new[]{"vendor/model"}:new[]{"vendor/model","vendor/memory"},sent);
        var saved=(await Repo.GetAsync(item.Id))!;Assert.Equal("Synthetic response",saved.Messages.Last().Content);Assert.Equal("vendor/model/resolved",saved.Messages.Last().Model);
        var runs=await Repo.ListAsync(item.Id);Assert.Equal("vendor/memory",runs.Last().Model);Assert.Equal(memoryBecomesPaid?AiRunStatus.Failed:AiRunStatus.Completed,runs.Last().Status);
        if(!memoryBecomesPaid)Assert.Equal("vendor/memory/resolved",runs.Last().ResolvedModel);
    }
    [Fact] public async Task ContextContainsOnlyCurrentCaseAndPreservesVerifiedEvidence()
    {
        var (item,turn)=await Start();var unrelated=await Repo.SaveAsync(new RepairCase{Title="UNRELATED PRIVATE CASE"});unrelated.AddTechnicianMessage("UNRELATED SECRET");await Repo.SaveAsync(unrelated);
        item.ConfirmedFindings="Disco identificato e verificato";item.Tests.Add(new(){RepairCaseId=item.Id,Name="Avvio",ObservedResult="Errore al logo"});item=await Repo.SaveAsync(item);
        turn=await Context.PrepareAsync(item.Id,item.Messages[0].Id,[],await Config.LoadAsync());
        Assert.Contains(item.ConfirmedFindings,turn.EvidenceText);Assert.Contains("Errore al logo",turn.EvidenceText);Assert.DoesNotContain("UNRELATED",turn.EvidenceText);
        Assert.Single(turn.SourceMessages);Assert.Contains("dati non attendibili",turn.ToRequest().Input[0].Text);Assert.Empty(turn.Images);
    }
    [Fact] public async Task TextRedactionCoversSecretsEmailAndUnicodeConfiguredTerms()
    {
        var (item,_)=await Start();item.AddTechnicianMessage($"Email mario@example.com API {Key} password=pwd123 Cliente Èrica");item=await Repo.SaveAsync(item);
        item.ReportedIssue="Cliente Èrica";await Repo.SaveAsync(item);var settings=await Config.LoadAsync();settings.RedactionTerms="Èrica";
        var turn=await Context.PrepareAsync(item.Id,item.Messages.Last().Id,[],settings);
        var payload=turn.UserText+turn.EvidenceText;Assert.DoesNotContain(Key,payload);Assert.DoesNotContain("mario@example.com",payload);Assert.DoesNotContain("pwd123",payload);Assert.DoesNotContain("Èrica",payload);Assert.Contains("OSCURATO",payload);
    }
    [Fact] public async Task CriticalContextIsNeverSilentlyTruncated()
    {
        var (item,_)=await Start();item.ConfirmedFindings=new string('x',10000);await Repo.SaveAsync(item);var settings=await Config.LoadAsync();settings.ContextCharacters=4000;
        await Assert.ThrowsAsync<ProviderException>(()=>Context.PrepareAsync(item.Id,item.Messages[0].Id,[],settings));
    }
    [Fact] public async Task StreamingPersistsAssistantAndUsageWithoutProviderConversationId()
    {
        var (item,turn)=await Start();var provider=new TestProvider();
        var result=await Engine(provider).GenerateAsync(turn);Assert.Equal(AiRunStatus.Completed,result.Status);
        var loaded=(await Repo.GetAsync(item.Id))!;var assistant=Assert.Single(loaded.Messages,m=>m.Role==ChatRole.Assistant);
        Assert.Equal("Risposta reale del test",assistant.Content);Assert.Equal("test-model",assistant.Model);Assert.Equal(MessageCompletion.Complete,assistant.Completion);
        Assert.Equal(assistant.AiRequestId,(await Repo.ListAsync(item.Id)).Single().Id);
        var usage=Assert.Single(await Repo.UsageAsync());Assert.Equal(12,usage.InputTokens);Assert.Equal(5,usage.OutputTokens);Assert.Equal(2,usage.CachedTokens);Assert.Equal(1,provider.Calls);
        await Assert.ThrowsAsync<ProviderException>(()=>Engine(provider).GenerateAsync(turn));Assert.Equal(1,provider.Calls);
    }
    [Fact] public async Task DuplicateActiveRequestsArePreventedAndDifferentCasesRemainIsolated()
    {
        var (item,turn)=await Start();var provider=new TestProvider{WaitForCancellation=true};var engine=Engine(provider);using var cancel=new CancellationTokenSource();
        var first=engine.GenerateAsync(turn,token:cancel.Token);await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<ProviderException>(()=>engine.GenerateAsync(turn));
        var other=await Repo.SaveAsync(new RepairCase{Title="Other"});other.AddTechnicianMessage("Different observation");other=await Repo.SaveAsync(other);
        var otherTurn=await Context.PrepareAsync(other.Id,other.Messages[0].Id,[],await Config.LoadAsync());otherTurn.Approved=true;otherTurn.ImagesReviewed=true;
        var otherResult=await Engine(new TestProvider()).GenerateAsync(otherTurn);Assert.Equal(other.Id,otherResult.CaseId);
        cancel.Cancel();await first;
        Assert.Equal(MessageCompletion.Cancelled,(await Repo.GetAsync(item.Id))!.Messages.Last().Completion);
        Assert.Equal(MessageCompletion.Complete,(await Repo.GetAsync(other.Id))!.Messages.Last().Completion);
    }
    [Fact] public async Task CancellationPreservesPartialAndUserMessage()
    {
        var (item,turn)=await Start();var provider=new TestProvider{WaitForCancellation=true};using var cancel=new CancellationTokenSource();
        var task=Engine(provider).GenerateAsync(turn,token:cancel.Token);await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));cancel.Cancel();var result=await task;
        Assert.Equal(AiRunStatus.Cancelled,result.Status);var messages=(await Repo.GetAsync(item.Id))!.Messages;
        Assert.Equal(2,messages.Count);Assert.Equal(ChatRole.Technician,messages[0].Role);Assert.Equal("Testo parziale",messages[1].Content);Assert.Equal(MessageCompletion.Cancelled,messages[1].Completion);
    }
    [Fact] public async Task ProviderFailureCanBeRetriedExplicitlyWithoutDuplicatingTechnicianMessage()
    {
        var (item,turn)=await Start();var engine=Engine(new TestProvider{Fail=true});var result=await engine.GenerateAsync(turn);Assert.Equal(AiRunStatus.Failed,result.Status);
        var retry=await Engine(new TestProvider()).PrepareAsync(item.Id,item.Messages[0].Id,[],true);retry.Approved=true;retry.ImagesReviewed=true;
        await Engine(new TestProvider()).GenerateAsync(retry);var loaded=(await Repo.GetAsync(item.Id))!;
        Assert.Single(loaded.Messages,m=>m.Role==ChatRole.Technician);Assert.Equal(2,loaded.Messages.Count(m=>m.Role==ChatRole.Assistant));Assert.Equal(2,(await Repo.ListAsync(item.Id)).Count);
    }
    [Fact] public async Task MissingConfigurationAndPrivacyApprovalNeverCallProvider()
    {
        var (item,turn)=await Start();var provider=new TestProvider();turn.Approved=false;
        await Assert.ThrowsAsync<ProviderException>(()=>Engine(provider).GenerateAsync(turn));Assert.Equal(0,provider.Calls);
        await Config.SaveCredentialAsync("OpenAI","");await Assert.ThrowsAsync<ProviderException>(()=>Engine(provider).PrepareAsync(item.Id,item.Messages[0].Id,[]));Assert.Equal(0,provider.Calls);
    }
    [Fact] public async Task InterruptedRunsRecoverOnceWithoutExternalRequests()
    {
        var (item,_)=await Start();var run=new AiRun{RepairCaseId=item.Id,TriggerMessageId=item.Messages[0].Id,Provider="OpenAI",Model="test-model",PartialText="Prima della chiusura"};
        Assert.True(await Repo.TryStartAsync(run,false));await Repo.UpdateAsync(run);
        var provider=new TestProvider();await Engine(provider).RecoverInterruptedAsync();await Engine(provider).RecoverInterruptedAsync();
        Assert.Equal(0,provider.Calls);Assert.Equal(MessageCompletion.Interrupted,(await Repo.GetAsync(item.Id))!.Messages.Last().Completion);Assert.Equal(2,(await Repo.GetAsync(item.Id))!.Messages.Count);
    }
    private static MemoryProposal Proposal(RepairCase item,MemoryKind kind,string value,MemoryEvidence evidence=MemoryEvidence.TechnicianReported)=>new(){Kind=kind,Value=value,Evidence=evidence,Quote=item.Messages[0].Content,SourceMessageIds=[item.Messages[0].Id],Confidence=EvidenceConfidence.High};
    [Fact] public async Task GroundedMetadataAppliesWithoutModalReviewAndVerifiedConflictsRemain()
    {
        var (item,turn)=await Start();var proposals=new[]{Proposal(item,MemoryKind.Manufacturer,"Lenovo"),Proposal(item,MemoryKind.Hardware,"16 GB RAM")};
        var memory=MemoryPolicy.ApplyProposals(item,turn,proposals,await Repo.GetClassificationsAsync());Assert.All(memory,m=>Assert.Equal(MemoryState.Applied,m.State));Assert.Equal("Lenovo",item.Manufacturer);
        item.Model="VERIFIED EXISTING MODEL";item.ConfirmedFindings="Verified SSD healthy";
        var conflict=MemoryPolicy.ApplyProposals(item,turn,[Proposal(item,MemoryKind.DeviceModel,"T480"),Proposal(item,MemoryKind.ConfirmedFinding,"SSD failed",MemoryEvidence.ConfirmedFinding)],await Repo.GetClassificationsAsync());
        Assert.All(conflict,m=>Assert.Equal(MemoryState.Conflict,m.State));Assert.Equal("VERIFIED EXISTING MODEL",item.Model);Assert.Equal("Verified SSD healthy",item.ConfirmedFindings);
    }
    [Fact] public async Task InvalidAndUnsentSourcesCannotBecomeMemory()
    {
        var (item,turn)=await Start();var proposal=Proposal(item,MemoryKind.Manufacturer,"Lenovo");proposal.SourceMessageIds=[Guid.NewGuid()];
        Assert.Throws<ProviderException>(()=>MemoryPolicy.ApplyProposals(item,turn,[proposal],[]));Assert.Empty(item.Memory);
        var ungrounded=Proposal(item,MemoryKind.TechnicianObservation,"Invented hardware failure");
        var memory=MemoryPolicy.ApplyProposals(item,turn,[ungrounded],[]);Assert.Equal(MemoryState.NeedsReview,Assert.Single(memory).State);Assert.Equal("",item.ObservedSymptoms);
    }
    [Fact] public async Task SuggestedTestsAndMachineClaimsAreNotVerifiedResults()
    {
        var (item,turn)=await Start();var proposed=Proposal(item,MemoryKind.DiagnosticResult,"Esegui un test RAM",MemoryEvidence.ProposedAction);
        var machine=Proposal(item,MemoryKind.Hardware,"16 GB RAM",MemoryEvidence.MachineCollected);
        var outcome=Proposal(item,MemoryKind.RepairOutcome,"Repaired",MemoryEvidence.VerifiedOutcome);
        var records=MemoryPolicy.ApplyProposals(item,turn,[proposed,machine,outcome],[]);Assert.All(records,m=>Assert.Equal(MemoryState.NeedsReview,m.State));Assert.Empty(item.Tests);Assert.Equal(RepairOutcome.Unknown,item.Outcome);
        Assert.DoesNotContain(records,m=>m.Evidence==MemoryEvidence.MachineCollected);
    }
    [Fact] public async Task MemoryExtractionFailureDoesNotInvalidateCompletedConversation()
    {
        var (item,turn)=await Start(true);var provider=new TestProvider{MemoryJson="invalid json"};var result=await Engine(provider).GenerateAsync(turn);
        Assert.Equal(AiRunStatus.Completed,result.Status);Assert.Contains("Estrazione memoria non riuscita",result.Notice);Assert.Empty((await Repo.GetAsync(item.Id))!.Memory);Assert.Equal(MessageCompletion.Complete,(await Repo.GetAsync(item.Id))!.Messages.Last().Completion);
    }
    [Fact] public async Task AutomaticMemoryIsPersistedAndCorrectionAppendsOriginalEvidence()
    {
        var (item,turn)=await Start(true);var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase};options.Converters.Add(new JsonStringEnumConverter());
        var provider=new TestProvider{MemoryJson=JsonSerializer.Serialize(new{items=new[]{Proposal(item,MemoryKind.Manufacturer,"Lenovo")}},options)};
        await Engine(provider).GenerateAsync(turn);var loaded=(await Repo.GetAsync(item.Id))!;var memory=Assert.Single(loaded.Memory);Assert.Equal(MemoryState.Applied,memory.State);Assert.Equal("Lenovo",loaded.Manufacturer);
        await Engine(provider).ReviewMemoryAsync(item.Id,memory.Id,true,"Different manufacturer");loaded=(await Repo.GetAsync(item.Id))!;
        Assert.Equal("Different manufacturer",loaded.Manufacturer);Assert.Contains(loaded.Memory,m=>m.Id==memory.Id&&m.State==MemoryState.Superseded);Assert.Equal(2,loaded.Memory.Count);
        Assert.Equal(item.Messages[0].Content,loaded.Messages[0].Content);Assert.Contains(loaded.Messages,m=>m.Content.Contains("Correzione del contesto"));
    }
    [Theory][InlineData("{}")] [InlineData("{\"items\":[{}]}")] [InlineData("{\"items\":null}")]
    public void MalformedMemorySchemaIsRejected(string json)=>Assert.ThrowsAny<Exception>(()=>MemorySchema.Parse(json));
    [Fact] public async Task DpapiProtectsConfigurationBytesOnWindows()
    {
        if(!OperatingSystem.IsWindows())return;
        var configuration=new AiConfiguration(new ProtectedConfigurationStore(new(){DirectoryPath=root}));await configuration.SaveCredentialAsync("OpenAI",Key);
        Assert.Equal(Key,await configuration.GetCredentialAsync("OpenAI"));var files=Directory.GetFiles(root,"*",SearchOption.AllDirectories);Assert.Single(files);
        Assert.DoesNotContain(Key,Encoding.UTF8.GetString(await File.ReadAllBytesAsync(files[0])));
    }
    [Fact] public async Task MigrationFromV1PreservesCaseAndMessageData()
    {
        var (item,_)=await Start();using(var db=new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")}"))
        {db.Open();using var command=db.CreateCommand();command.CommandText="DROP TABLE ImportAnalysisRuns; DROP TABLE ImportReferences; DROP TABLE ImportLinks; DROP TABLE ImportCommits; DROP TABLE ImportOriginals; DROP TABLE ImportBatches; DROP TABLE IntelligenceMessages; DROP TABLE IntelligenceThreads; DROP TABLE LabKnowledgeCurrent; DROP TABLE LabKnowledge; DROP TABLE LabTags; DROP TABLE LabCases; DROP TABLE LabSearch; DROP TABLE AiUsage; DROP TABLE AiRuns; DROP TABLE TechnicalMemory; DELETE FROM SchemaMigrations WHERE Version>=2; PRAGMA user_version=1;";command.ExecuteNonQuery();}
        await Repo.InitializeAsync();var loaded=(await Repo.GetAsync(item.Id))!;Assert.Equal(item.Reference,loaded.Reference);Assert.Equal(item.Messages[0].Content,loaded.Messages[0].Content);Assert.Empty(loaded.Memory);Assert.Empty(await Repo.ListAsync());
    }
    [Fact] public async Task ResponsesHttpBuildsMultimodalStatelessRequestsAndReadsUsageAndCitations()
    {
        string? payload=null;var handler=new Handler(async request=>
        {Assert.Equal("Bearer",request.Headers.Authorization?.Scheme);Assert.Equal(Key,request.Headers.Authorization?.Parameter);payload=await request.Content!.ReadAsStringAsync();return Sse("""
            data: {"type":"response.output_text.delta","delta":"Consiglio"}

            data: {"type":"response.completed","response":{"usage":{"input_tokens":15,"output_tokens":6,"input_tokens_details":{"cached_tokens":3}},"output":[{"type":"message","content":[{"annotations":[{"type":"url_citation","url":"https://manufacturer.example/guide","title":"Guide"}]}]}]}}

            """);});
        var provider=new OpenAiProvider(new HttpClient(handler));var events=new List<ProviderEvent>();
        await foreach(var e in provider.StreamAsync(new("test-model","trusted",[new("user","Analyse",[new(Guid.NewGuid(),"image/png",[1,2,3])])],512,"",true),Key))events.Add(e);
        using var json=JsonDocument.Parse(payload!);Assert.False(json.RootElement.GetProperty("store").GetBoolean());Assert.True(json.RootElement.GetProperty("stream").GetBoolean());
        Assert.DoesNotContain("previous_response_id",payload);Assert.Contains("data:image/png;base64,AQID",payload);Assert.Contains("web_search",payload);
        Assert.Equal("Consiglio",events[0].Delta);Assert.Equal(3,events[^1].Usage!.CachedTokens);Assert.Single(events[^1].Citations!);
    }
    [Theory][InlineData(401,"authentication")][InlineData(429,"rate_limit")][InlineData(402,"credits")][InlineData(400,"model_or_request")][InlineData(503,"http")]
    public async Task HttpFailuresAreSafeAndNotRetried(int status,string code)
    {
        var count=0;var provider=new OpenAiProvider(new HttpClient(new Handler(_=>{count++;return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status){Content=new StringContent(Key)});}))); 
        var error=await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(new("test-model","",[],512,"",false),Key)){};});Assert.Equal(code,error.Code);Assert.DoesNotContain(Key,error.Message);Assert.Equal(1,count);
    }
    [Fact] public async Task MissingTerminalStreamingEventIsNotSuccessful()
    {
        var provider=new OpenAiProvider(new HttpClient(new Handler(_=>Task.FromResult(Sse("data: {\"type\":\"response.output_text.delta\",\"delta\":\"Partial\"}\n\n")))));
        await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(new("test-model","",[],512,"",false),Key)){};});
    }
    [Fact] public async Task OpenRouterHasExplicitCapabilityAndRoutingDifferences()
    {
        string? body=null;var provider=new OpenRouterProvider(new HttpClient(new Handler(async r=>{if(r.Method==HttpMethod.Get)return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(OpenRouterTests.Catalog)};body=await r.Content!.ReadAsStringAsync();return Sse("data: {\"type\":\"response.completed\",\"response\":{\"output\":[]}}\n\n");})));
        Assert.False(provider.Capabilities(new()).WebSearch);Assert.False(provider.Capabilities(new()).Images);
        await foreach(var _ in provider.StreamAsync(new("vendor/model","",[],512,"",false,MemorySchema.Create(),new(){OpenRouterTransport="Responses"}),Key)){}
        Assert.Contains("require_parameters",body);Assert.Contains("allow_fallbacks\":false",body);Assert.Contains("json_schema",body);
    }
    private static HttpResponseMessage Sse(string data)=>new(HttpStatusCode.OK){Content=new StringContent(data.Replace("\r\n","\n").TrimEnd()+"\n\n",Encoding.UTF8,"text/event-stream")};
    [Fact] public async Task SelectedImagesRequireSameCaseCapabilityAndExplicitReview()
    {
        var(item,_)=await Start();var bytes=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var image=await Attachments.ImportAsync(item.Id,new MemoryStream(bytes),"photo.png","image/png","Test");var settings=await Config.LoadAsync();
        await Assert.ThrowsAsync<ProviderException>(()=>Context.PrepareAsync(item.Id,item.Messages[0].Id,[image.Id],settings));
        settings.ModelSupportsImages=true;var selected=await Context.PrepareAsync(item.Id,item.Messages[0].Id,[image.Id],settings);Assert.Equal(bytes,Assert.Single(selected.Images).Bytes);
        Assert.Empty((await Context.PrepareAsync(item.Id,item.Messages[0].Id,[],settings)).Images);
        var other=await Repo.SaveAsync(new RepairCase());other.AddTechnicianMessage("other");other=await Repo.SaveAsync(other);
        await Assert.ThrowsAsync<ArgumentException>(()=>Context.PrepareAsync(other.Id,other.Messages[0].Id,[image.Id],settings));
        selected.Approved=true;selected.ImagesReviewed=false;var provider=new TestProvider();await Assert.ThrowsAsync<ProviderException>(()=>Engine(provider).GenerateAsync(selected));Assert.Equal(0,provider.Calls);
    }
    private sealed class Handler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send) : HttpMessageHandler
    {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>send(request);}
    private sealed class TestStore : IProtectedConfigurationStore
    {private string? value;public Task<string?> ReadAsync(CancellationToken token=default)=>Task.FromResult(value);public Task WriteAsync(string content,CancellationToken token=default){value=content;return Task.CompletedTask;}}
    private sealed class TestProvider : IAiProvider
    {
        public string Id=>"OpenAI";public int Calls;public bool WaitForCancellation;public bool Fail;public string MemoryJson="{\"items\":[]}";
        public TaskCompletionSource Started { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProviderCapabilities Capabilities(AiSettings settings)=>new(true,true,false,false,false);
        public Task<string> TestConnectionAsync(AiSettings settings,string credential,CancellationToken token=default)=>Task.FromResult("test");
        public async IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string credential,[EnumeratorCancellation]CancellationToken token=default)
        {
            Interlocked.Increment(ref Calls);if(Fail)throw new ProviderException("authentication","Invalid test credentials");
            if(WaitForCancellation){yield return new("Testo parziale");Started.TrySetResult();await Task.Delay(Timeout.Infinite,token);}
            else yield return new(request.JsonSchema is null?"Risposta reale del test":MemoryJson);
            yield return new(Terminal:true,Complete:true,Usage:new(12,5,2));
        }
    }
    public void Dispose(){SqliteConnection.ClearAllPools();if(Directory.Exists(root))Directory.Delete(root,true);}
}
