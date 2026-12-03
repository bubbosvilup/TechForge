using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.AI;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class HistoricalIntelligenceTests:IAsyncLifetime
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"TechForge.Historical.Tests",Guid.NewGuid().ToString("N"));
    private SqliteRepairRepository database=null!;
    public async Task InitializeAsync()
    {
        database=new(new(){DirectoryPath=root});
        await database.InitializeAsync();
    }
    public Task DisposeAsync()
    {
        if(Directory.Exists(root))Directory.Delete(root,true);
        return Task.CompletedTask;
    }

    private async Task<RepairCase> Fixture(string model,string observed)
    {
        var item=new RepairCase{Title="Synthetic repair",Manufacturer="Synthetic brand",Model=model,
            Category=DeviceCategory.Laptop,ReportedIssue=observed,SerialNumber="FixtureSerialABC989",Outcome=RepairOutcome.NotRepaired};
        var message=item.AddTechnicianMessage("Fixture technician observation");
        item.Classifications.Add(new(){ClassificationId="hardware.storage",Evidence=EvidenceKind.ConfirmedFact});
        item.Tests.Add(new(){RepairCaseId=item.Id,Name="Synthetic SSD diagnostic",Result=DiagnosticResult.Failed,
            ObservedResult=observed,SourceMessageId=message.Id});
        item.Interventions.Add(new(){RepairCaseId=item.Id,Description="Sostituzione Fixture secret replacement label"});
        item.ChangeStatus(RepairStatus.Completed);
        return await database.SaveAsync(item);
    }

    [Fact]
    public async Task ExactModelAndErrorCombineWhileKeepingUnsuccessfulAndSanitizedSources()
    {
        var current=await Fixture("Fixture model A","SSD E826");
        var expected=await Fixture("Fixture model A","SSD E826 fixture@example.test 192.0.2.14 C:\\Users\\Synthetic\\private.txt");
        await Fixture("Fixture model B","SSD E826");
        await Fixture("Fixture model A","SSD E953");
        var service=new HistoricalContext(database);
        var results=await service.FindAsync(current,"Synthetic SSD failure E826",new(),default);
        var first=results[0];
        Assert.Equal(expected.Id,first.Reference.CaseId);
        Assert.DoesNotContain(results,x=>x.Reference.CaseId==current.Id);
        Assert.Contains("Model",first.Reasons);
        Assert.Contains("Codice errore",first.Reasons);
        Assert.Contains("NotRepaired",first.TechnicalExcerpt);
        Assert.Contains("Failed",first.TechnicalExcerpt);
        Assert.DoesNotContain("example.test",first.TechnicalExcerpt);
        Assert.DoesNotContain("192.0.2.14",first.TechnicalExcerpt);
        Assert.DoesNotContain("private.txt",first.TechnicalExcerpt);
        Assert.DoesNotContain("FixtureSerialABC989",first.TechnicalExcerpt);
        Assert.DoesNotContain(expected.Id.ToString(),first.TechnicalExcerpt);
        Assert.Contains(first.Sources,x=>x.Id==expected.Messages[0].Id);
    }

    [Fact]
    public async Task FtsExcludesRejectedAndWithdrawnEntriesAndHonorsSize()
    {
        var keep=await Fixture("Fixture A","Synthetic NVME exclusive token xtech741");
        var reject=await Fixture("Fixture B","Synthetic NVME exclusive token xtech741");
        var withdrawn=await Fixture("Fixture C","Synthetic NVME exclusive token xtech741");
        var knowledge=(await database.GetKnowledgeAsync(reject.Id))!;
        await database.CorrectKnowledgeAsync(new(knowledge.Id,knowledge.Revision,"",true));
        withdrawn.Tests.Clear();withdrawn.Interventions.Clear();
        await database.SaveAsync(withdrawn);
        var hits=await database.RetrieveAsync(new(null,"xtech741",[],new(Entries:8,Characters:3000)),default);
        Assert.Equal(keep.Id,Assert.Single(hits).Reference.CaseId);
        Assert.Empty(await database.RetrieveAsync(new(null,"xtech741",[],new(Entries:8,Characters:200)),default));
    }

    [Fact]
    public async Task RepairContextSeparatesHistoryFromCurrentEvidenceAndMemory()
    {
        var historicalCase=await Fixture("Fixture A","SSD E826");
        var current=new RepairCase{Title="Synthetic current",Model="Fixture A",ReportedIssue="SSD E826"};
        var question=current.AddTechnicianMessage("Question synthetic SSD E826");
        await database.SaveAsync(current);
        var lookup=new HistoricalContext(database);
        var attachments=new AttachmentService(database,new(){DirectoryPath=root});
        var settings=new AiSettings{Provider="OpenAI",EnableOpenAiApi=true,Model="synthetic",AutomaticMemory=false,
            ExternalConsent=true,Historical=new(Automatic:true,Entries:2,Characters:1200)};
        var context=new CaseContextService(database,attachments);
        var turn=await context.PrepareAsync(current.Id,question.Id,[],settings);
        await lookup.IncludeAsync(turn,current,[],default);
        Assert.Equal(historicalCase.Id,Assert.Single(turn.HistoricalItems).Reference.CaseId);
        Assert.Contains("PRECEDENTI STORICI",turn.ToRequest().Input[0].Text);
        Assert.DoesNotContain("PRECEDENTI STORICI",turn.ForMemory().ToRequest(true).Input[0].Text);
        Assert.DoesNotContain(historicalCase.Id.ToString(),turn.ToRequest().Input[0].Text);
        Assert.DoesNotContain(historicalCase.Messages[0].Id,turn.SourceMessages.Keys);
        var repeat=await context.PrepareAsync(current.Id,question.Id,[],settings);
        await lookup.IncludeAsync(repeat,current,turn.HistoricalItems.Select(x=>x.Reference).ToArray(),default);
        Assert.Empty(repeat.HistoricalItems);
        var constrained=await context.PrepareAsync(current.Id,question.Id,[],settings);
        constrained.EvidenceText=new string('x',settings.ContextCharacters-64);
        await lookup.IncludeAsync(constrained,current,[],default);
        Assert.Empty(constrained.HistoricalItems);
    }

    [Fact]
    public async Task LocalIntelligenceStatisticsAreDeterministicAndThreadsAreIsolated()
    {
        var item=await Fixture("Fixture A","SSD E826");
        var configuration=new AiConfiguration(new SyntheticStore());
        var intelligence=new IntelligenceEngine(database,database,database,configuration,[]);
        var thread=await database.StartIntelligenceAsync();
        var other=await database.StartIntelligenceAsync();
        await intelligence.SendAsync(thread.Id,"Quanti casi?",(_,_)=>throw new InvalidOperationException(),null);
        Assert.Empty(await database.ReadIntelligenceAsync(other.Id));
        var local=Assert.Single(await database.ReadIntelligenceAsync(thread.Id),x=>x.Role==ChatRole.System);
        Assert.Contains("Denominatore 1",local.Text);
        var source=Assert.Single(local.Sources,x=>x.Label.EndsWith(" Denominatore"));
        var result=await database.AnalyzeAsync(source.Cases!);
        Assert.Equal(item.Id,Assert.Single(result.Cases.Items).Id);
        Assert.Equal(1,(await database.AnalyzeAsync(new())).Cases.Count);
        await Assert.ThrowsAsync<ProviderException>(()=>intelligence.ReadAsync(new(IntelligenceTool.RetrieveKnowledgeEntry,Source:"P1"),[]));
    }

    [Fact]
    public async Task UnsupportedModelUsesReviewedLocalResultsWithoutAdvertisingNativeTools()
    {
        await Fixture("Fixture A","SSD E826");
        var config=new AiConfiguration(new SyntheticStore());
        await config.SaveCredentialAsync("OpenAI","synthetic-key");
        await config.SaveAsync(new(){Provider="OpenAI",EnableOpenAiApi=true,Model="synthetic",ExternalConsent=true,AutomaticMemory=false});
        var calls=0;
        using var http=new HttpClient(new RouterHandler(async request=>
        {
            calls++;
            var body=await request.Content!.ReadAsStringAsync();
            Assert.DoesNotContain("laboratory_read_v1",body);
            Assert.Contains("Denominatore",body);
            return new(HttpStatusCode.ServiceUnavailable);
        }));
        var engine=new IntelligenceEngine(database,database,database,config,[new OpenAiProvider(http)]);
        var thread=await database.StartIntelligenceAsync();
        await engine.SendAsync(thread.Id,"Quanti casi?",(review,_) =>
        {
            Assert.False(review.Native);
            Assert.Contains("Denominatore",review.Evidence);
            return Task.FromResult<IntelligenceReview?>(null);
        },null);
        Assert.Equal(0,calls);
        await Assert.ThrowsAsync<ProviderException>(()=>engine.SendAsync(thread.Id,"Quanti casi?",
            (review,_)=>Task.FromResult<IntelligenceReview?>(review),null));
        Assert.Equal(1,calls);
    }

    [Fact]
    public async Task MockedNativeRoundRequiresSecondReviewAndRefusesFurtherToolCalls()
    {
        await Fixture("Fixture A","SSD E826");
        var config=new AiConfiguration(new SyntheticStore());
        await config.SaveCredentialAsync("OpenRouter","synthetic-private-key");
        await config.SaveAsync(new(){Provider="OpenRouter",Model="vendor/model",ExternalConsent=true,AutomaticMemory=false});
        var posts=new List<string>();
        using var http=new HttpClient(new RouterHandler(async request=>
        {
            if(request.Method==HttpMethod.Get)
                return new(HttpStatusCode.OK){Content=new StringContent(OpenRouterTests.Catalog.Replace("\"reasoning\"]","\"reasoning\",\"tools\"]"),
                    Encoding.UTF8,"application/json")};
            posts.Add(await request.Content!.ReadAsStringAsync());
            var payload="""
                {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_laboratory","type":"function","function":{"name":"laboratory_read_v1","arguments":"{\"tool\":\"GetRepairStatistics\"}"}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":42,"completion_tokens":9}}
                """;
            return new(HttpStatusCode.OK){Content=new StringContent($"data: {payload}\n\ndata: [DONE]\n\n",Encoding.UTF8,"text/event-stream")};
        }));
        var engine=new IntelligenceEngine(database,database,database,config,[new OpenRouterProvider(http)]);
        var thread=await database.StartIntelligenceAsync();
        var reviewed=new List<IntelligenceReview>();
        await Assert.ThrowsAsync<ProviderException>(()=>engine.SendAsync(thread.Id,"SSD E826",(proposal,_) =>
        {
            Assert.Equal(reviewed.Count,posts.Count);
            reviewed.Add(proposal);
            return Task.FromResult<IntelligenceReview?>(proposal);
        },null));
        Assert.Equal(2,posts.Count);
        Assert.Equal(2,reviewed.Count);
        Assert.True(reviewed[1].FollowUp);
        Assert.Contains("Denominatore",reviewed[1].Evidence);
        using var wire=JsonDocument.Parse(posts[1]);
        var messages=wire.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal("call_laboratory",messages[^1].GetProperty("tool_call_id").GetString());
        Assert.Equal(0,wire.RootElement.GetProperty("provider").GetProperty("max_price").GetProperty("prompt").GetDecimal());
        Assert.False(wire.RootElement.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
        var persisted=await database.ReadIntelligenceAsync(thread.Id);
        Assert.Contains(persisted,x=>x.InputTokens==42);
        Assert.Equal(MessageCompletion.Failed,persisted[^1].Completion);
    }

    [Theory]
    [InlineData("""{"tool":"GetRepairStatistics","sql":"SELECT 1"}""")]
    [InlineData("""{"tool":"RetrieveKnowledgeEntry","source":"2dce341e-849b-4aa3-8d86-4cd699d772ae"}""")]
    [InlineData("""{"tool":"GetRepairStatistics","from":"2026-03-01","through":"2026-01-01"}""")]
    public void NativeToolRejectsSqlInvalidAliasesAndDates(string json)=>
        Assert.Throws<ProviderException>(()=>IntelligenceFunction.Parse(json));

    [Fact]
    public async Task SchemaFourPreservesKnowledgeAndOriginalCaseFromVersionThree()
    {
        var item=await Fixture("Fixture A","SSD E826");
        using(var sql=new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "techforge.db"),
            Pooling = false
        }.ToString()))
        {
            sql.Open();
            using var command=sql.CreateCommand();
            command.CommandText="DROP TABLE ImportAnalysisRuns; DROP TABLE ImportReferences; DROP TABLE ImportLinks; DROP TABLE ImportCommits; DROP TABLE ImportOriginals; DROP TABLE ImportBatches; DROP TABLE IntelligenceMessages; DROP TABLE IntelligenceThreads; DELETE FROM SchemaMigrations WHERE Version>=4; PRAGMA user_version=3;";
            command.ExecuteNonQuery();
        }
        await database.InitializeAsync();
        Assert.Equal(item.Id,(await database.GetKnowledgeAsync(item.Id))!.CaseId);
        Assert.Equal(item.Messages[0].Id,Assert.Single((await database.GetAsync(item.Id))!.Messages).Id);
        Assert.Empty(await database.ListIntelligenceAsync());
    }

    private sealed class RouterHandler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>send(request);
    }
    private sealed class SyntheticStore : IProtectedConfigurationStore
    {
        private string? value;
        public Task<string?> ReadAsync(CancellationToken token=default)=>Task.FromResult(value);
        public Task WriteAsync(string content,CancellationToken token=default){value=content;return Task.CompletedTask;}
    }
}
