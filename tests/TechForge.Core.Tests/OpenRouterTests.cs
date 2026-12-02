using System.Net;
using System.Text;
using System.Text.Json;
using TechForge.AI;
using TechForge.Core;
using Xunit;
namespace TechForge.Core.Tests;

public sealed class OpenRouterTests
{
    public const string Catalog="""
        {"data":[
        {"id":"vendor/model","name":"Synthetic free vision","architecture":{"input_modalities":["text","image"],"output_modalities":["text"]},"context_length":8192,"pricing":{"prompt":"0","completion":"0","request":"0","image":"0"},"supported_parameters":["response_format","structured_outputs","reasoning"]},
        {"id":"vendor/memory","name":"Synthetic text memory","architecture":{"input_modalities":["text"],"output_modalities":["text"]},"pricing":{"prompt":"0","completion":"0"},"supported_parameters":["response_format","structured_outputs"]},
        {"id":"vendor/paid","name":"Synthetic paid text","architecture":{"input_modalities":["text"],"output_modalities":["text"]},"pricing":{"prompt":"0.000001","completion":"0.000002"},"supported_parameters":[]},
        {"id":"vendor/unknown:free","architecture":{"input_modalities":["text"],"output_modalities":["text"]},"pricing":{"prompt":"0"},"supported_parameters":[]},
        {"id":"vendor/fee","architecture":{"input_modalities":["text"],"output_modalities":["text"]},"pricing":{"prompt":"0","completion":"0","request":"0.01"},"supported_parameters":[]}
        ]}
        """;
    private static IReadOnlyList<AiModel> Models(){using var json=JsonDocument.Parse(Catalog);return OpenRouterModelCatalog.Parse(json.RootElement,DateTimeOffset.UtcNow);}
    private static ProviderRequest Request(string model="vendor/model",AiSettings? settings=null)=>new(model,"Synthetic instructions",[new("user","Synthetic test",[])],512,"",false,RoutingSettings:settings??new());
    [Fact] public void SafeDefaultsAndOptionalOpenAiGuard()
    {
        var s=new AiSettings();Assert.Equal("OpenRouter",s.Provider);Assert.True(s.FreeOnly);Assert.False(s.EnableOpenAiApi);Assert.Equal("Auto",s.OpenRouterTransport);
        s.Provider="OpenAI";s.Model="synthetic";s.AutomaticMemory=false;Assert.Throws<ArgumentException>(s.Validate);s.EnableOpenAiApi=true;s.Validate();
    }
    [Fact] public void TransportSelectionUsesAdvertisedEndpointsBeforeSendingAnything()
    {
        var model=Models()[0] with{Endpoints=["/api/v1/chat/completions"]};Assert.Equal("ChatCompletions",OpenRouterModelCatalog.SelectTransport(model,"Auto"));
        Assert.Throws<ProviderException>(()=>OpenRouterModelCatalog.SelectTransport(model,"Responses"));
        Assert.Equal("Responses",OpenRouterModelCatalog.SelectTransport(model with{Endpoints=["/api/v1/responses"]},"Auto"));
    }
    [Fact] public void DiscoveryUsesCapabilitiesPricesNotNamesAndAddsExplicitVariableRouter()
    {
        var models=Models();Assert.True(OpenRouterModelCatalog.Find(models,"vendor/model").Vision);Assert.True(OpenRouterModelCatalog.Find(models,"vendor/memory").Structured);
        Assert.False(OpenRouterModelCatalog.Find(models,"vendor/unknown:free").Free);Assert.False(OpenRouterModelCatalog.Find(models,"vendor/fee").Free);
        var paid=OpenRouterModelCatalog.Find(models,"vendor/paid");Assert.Contains("1 USD/1M token",paid.PriceDisplay);Assert.False(paid.Free);
        Assert.True(OpenRouterModelCatalog.Find(models,"openrouter/free").VariableRoute);
    }
    [Theory][InlineData("vendor/paid")][InlineData("vendor/unknown:free")][InlineData("vendor/fee")][InlineData("missing")]
    public void FreeOnlyFailsClosed(string model)=>Assert.Throws<ProviderException>(()=>OpenRouterModelCatalog.ValidateRequest(Request(model),Models()));
    [Fact] public void PaidSelectionNeedsExplicitAdequateLimits()
    {
        var s=new AiSettings{FreeOnly=false,MaxPromptPrice=1,MaxCompletionPrice=2};OpenRouterModelCatalog.ValidateRequest(Request("vendor/paid",s),Models());s.MaxPromptPrice=0.99m;
        Assert.Throws<ProviderException>(()=>OpenRouterModelCatalog.ValidateRequest(Request("vendor/paid",s),Models()));
    }
    [Fact] public void CapabilityChecksRejectUnsupportedImagesAndStructuredOutput()
    {
        var image=new AiImage(Guid.NewGuid(),"image/png",[1,2,3]);
        Assert.Throws<ProviderException>(()=>OpenRouterModelCatalog.ValidateRequest(Request("vendor/memory") with{Input=[new("user","",[image])]},Models()));
        Assert.Throws<ProviderException>(()=>OpenRouterModelCatalog.ValidateRequest(Request("vendor/paid",new(){FreeOnly=false}) with{JsonSchema=MemorySchema.Create()},Models()));
    }
    [Fact] public void SeparateMemoryModelOmitsUnsentImagesAndDoesNotInheritReasoning()
    {
        var s=new AiSettings{Model="vendor/model",MemoryModel="vendor/memory",ReasoningEffort="high"};OpenRouterModelCatalog.ApplyCapabilities(s,Models());
        var turn=new PreparedTurn{CaseId=Guid.NewGuid(),TriggerMessageId=Guid.NewGuid(),Settings=s,Instructions="",EvidenceText="",UserText="",Images=[new(Guid.NewGuid(),"image/png",[1])],SourceMessages=new Dictionary<Guid,string>()};
        var memory=turn.ForMemory();Assert.Empty(memory.Images);var request=memory.ToRequest(true);Assert.Equal("vendor/memory",request.Model);Assert.Empty(request.ReasoningEffort);Assert.NotNull(request.JsonSchema);Assert.Single(turn.Images);
    }
    [Fact] public async Task ChatStreamsUsageActualModelAndStrictPricePrivacyPolicy()
    {
        string? body=null;var gets=0;var posts=0;
        var provider=new OpenRouterProvider(new HttpClient(new Handler(async r=>
        {
            if(r.Method==HttpMethod.Get){gets++;Assert.Null(r.Headers.Authorization);return Json(Catalog);}
            posts++;Assert.EndsWith("/chat/completions",r.RequestUri!.AbsolutePath);body=await r.Content!.ReadAsStringAsync();return Sse("""
                : keepalive

                data: {"model":"vendor/resolved","choices":[{"delta":{"content":"Synthetic answer"},"finish_reason":null}]}

                data: {"model":"vendor/resolved","choices":[{"delta":{},"finish_reason":"stop"}]}

                data: {"choices":[],"usage":{"prompt_tokens":12,"completion_tokens":4,"prompt_tokens_details":{"cached_tokens":2}}}

                data: [DONE]

                """);
        })));
        var events=new List<ProviderEvent>();await foreach(var e in provider.StreamAsync(Request() with{JsonSchema=MemorySchema.Create()},"synthetic-key"))events.Add(e);
        Assert.Equal(1,gets);Assert.Equal(1,posts);Assert.Equal("Synthetic answer",events[0].Delta);Assert.True(events[^1].Complete);Assert.Equal("vendor/resolved",events[^1].ResolvedModel);Assert.Equal(2,events[^1].Usage!.CachedTokens);
        using var json=JsonDocument.Parse(body!);var p=json.RootElement.GetProperty("provider");Assert.False(p.GetProperty("allow_fallbacks").GetBoolean());Assert.True(p.GetProperty("require_parameters").GetBoolean());Assert.Equal("deny",p.GetProperty("data_collection").GetString());Assert.Equal(0,p.GetProperty("max_price").GetProperty("prompt").GetDecimal());Assert.Contains("json_schema",body);
    }
    [Fact] public async Task PriceChangeBlocksPostAndDoesNotChooseAnotherModel()
    {
        var posts=0;var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>{if(r.Method==HttpMethod.Post)posts++;return Task.FromResult(Json(Catalog.Replace("\"prompt\":\"0\"","\"prompt\":\"0.001\"")));})));
        var e=await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(Request(),"synthetic-key")){};});Assert.Equal("price",e.Code);Assert.Equal(0,posts);
    }
    [Fact] public async Task CatalogOutageFailsClosedBeforeInference()
    {
        var posts=0;var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>{if(r.Method==HttpMethod.Post)posts++;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));})));
        await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(Request(),"synthetic-key")){};});Assert.Equal(0,posts);
    }
    [Fact] public async Task ConnectionTestAuthenticatesKeyAndReportsExistingBudgetWithoutInference()
    {
        var count=0;var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>
        {
            count++;Assert.Equal(HttpMethod.Get,r.Method);
            if(r.RequestUri!.AbsolutePath.EndsWith("/key")){Assert.Equal("synthetic-key",r.Headers.Authorization!.Parameter);return Task.FromResult(Json("{\"data\":{\"limit\":5,\"limit_remaining\":3}}"));}
            Assert.Null(r.Headers.Authorization);return Task.FromResult(Json(Catalog));
        })));
        var message=await provider.TestConnectionAsync(new(){Model="vendor/model",MemoryModel="vendor/memory"},"synthetic-key");
        Assert.Equal(2,count);Assert.Contains("5",message);Assert.Contains("3",message);Assert.Contains("Nessuna inferenza",message);
    }
    [Fact] public async Task RateLimitSurfacesRetryAfterWithoutRetry()
    {
        var posts=0;var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>
        {
            if(r.Method==HttpMethod.Get)return Task.FromResult(Json(Catalog));posts++;
            var response=new HttpResponseMessage(HttpStatusCode.TooManyRequests);response.Headers.RetryAfter=new(TimeSpan.FromSeconds(17));return Task.FromResult(response);
        })));
        var error=await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(Request(),"synthetic-key")){};});Assert.Equal("rate_limit",error.Code);Assert.Contains("17",error.Message);Assert.Equal(1,posts);
    }
    [Theory][InlineData(429,"rate_limit")][InlineData(402,"credits")][InlineData(401,"authentication")]
    public async Task ChatFailuresNeverRetryOrFallback(int status,string code)
    {
        var posts=0;var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>{if(r.Method==HttpMethod.Get)return Task.FromResult(Json(Catalog));posts++;return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status){Content=new StringContent("secret not echoed")});})));
        var e=await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(Request(),"synthetic-key")){};});Assert.Equal(code,e.Code);Assert.DoesNotContain("secret",e.Message);Assert.Equal(1,posts);
    }
    [Theory][InlineData("length",false)][InlineData("stop",true)]
    public async Task ChatFinishReasonMustConfirmCompletion(string reason,bool complete)
    {
        var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>Task.FromResult(r.Method==HttpMethod.Get?Json(Catalog):Sse($"data: {{\"choices\":[{{\"delta\":{{}},\"finish_reason\":\"{reason}\"}}]}}\n\ndata: [DONE]\n\n")))));
        ProviderEvent? terminal=null;await foreach(var e in provider.StreamAsync(Request(),"synthetic-key"))terminal=e;Assert.Equal(complete,terminal!.Complete);
    }
    [Fact] public async Task ChatMissingDoneIsInterrupted()
    {
        var provider=new OpenRouterProvider(new HttpClient(new Handler(r=>Task.FromResult(r.Method==HttpMethod.Get?Json(Catalog):Sse("data: {\"choices\":[{\"delta\":{\"content\":\"partial\"},\"finish_reason\":\"stop\"}]}\n\n")))));
        await Assert.ThrowsAsync<ProviderException>(async()=>{await foreach(var _ in provider.StreamAsync(Request(),"synthetic-key")){};});
    }
    [Theory]
    [InlineData("system", true)]
    [InlineData("unknown", false)]
    public async Task DiagnosticToolCallIsParsedOnlyAfterTerminalConfirmation(string id, bool valid)
    {
        var posts = 0;
        var catalog = Catalog.Replace("\"reasoning\"]", "\"reasoning\",\"tools\"]");
        var first = JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = new { tool_calls = new[] { new { index = 0, id = "call_synthetic", type = "function",
                function = new { name = "propose_workbench_diagnostics", arguments = "{\"capabilities\":[" } } } } } }
        });
        var second = JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = new { tool_calls = new[] { new { index = 0,
                function = new { arguments = "\"" + id + "\"]}" } } } }, finish_reason = "tool_calls" } }
        });
        var provider = new OpenRouterProvider(new HttpClient(new Handler(async r =>
        {
            if (r.Method == HttpMethod.Get)
                return Json(catalog);
            posts++;
            using var request = JsonDocument.Parse(await r.Content!.ReadAsStringAsync());
            var root = request.RootElement;
            Assert.Equal("propose_workbench_diagnostics", root.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
            var policy = root.GetProperty("provider");
            Assert.Equal("deny", policy.GetProperty("data_collection").GetString());
            Assert.Equal(0, policy.GetProperty("max_price").GetProperty("request").GetDecimal());
            Assert.False(policy.GetProperty("allow_fallbacks").GetBoolean());
            return Sse($"data: {first}\n\ndata: {second}\n\ndata: [DONE]");
        })));
        var input = Request() with { DiagnosticCapabilities = [DiagnosticRegistry.Available[0]] };
        ProviderEvent? terminal = null;
        async Task Consume()
        {
            await foreach (var e in provider.StreamAsync(input, "synthetic-key"))
                terminal = e;
        }

        if (valid)
        {
            await Consume();
            Assert.True(terminal!.Complete);
            Assert.Equal("system", Assert.Single(terminal.DiagnosticProposals!).Id);
        }
        else
            Assert.Equal("tool", (await Assert.ThrowsAsync<ProviderException>(Consume)).Code);
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task ToolsRequireFreshModelSupportWhileOrdinaryChatStillWorks()
    {
        var posts = 0;
        var provider = new OpenRouterProvider(new HttpClient(new Handler(async r =>
        {
            if (r.Method == HttpMethod.Get)
                return Json(Catalog);
            posts++;
            using var request = JsonDocument.Parse(await r.Content!.ReadAsStringAsync());
            Assert.False(request.RootElement.TryGetProperty("tools", out _));
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"Synthetic\",\"tool_calls\":[]},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]");
        })));
        var error = await Assert.ThrowsAsync<ProviderException>(async () =>
        {
            await foreach (var _ in provider.StreamAsync(Request() with { DiagnosticCapabilities = [DiagnosticRegistry.Available[0]] }, "synthetic-key")) { }
        });
        Assert.Equal("capability", error.Code);
        Assert.Equal(0, posts);
        var events = new List<ProviderEvent>();
        await foreach (var e in provider.StreamAsync(Request(), "synthetic-key"))
            events.Add(e);
        Assert.True(events[^1].Complete);
        Assert.Null(events[^1].DiagnosticProposals);
        Assert.Equal(1, posts);
    }

    private static HttpResponseMessage Json(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
    private static HttpResponseMessage Sse(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body.Replace("\r\n","\n").TrimEnd()+"\n\n",Encoding.UTF8,"text/event-stream")};
    private sealed class Handler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send):HttpMessageHandler
    {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>send(request);}
}
