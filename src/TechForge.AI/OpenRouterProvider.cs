using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TechForge.Core;
namespace TechForge.AI;

public sealed class OpenRouterProvider(HttpClient http) : IAiProvider,IModelCatalogProvider
{
    private readonly OpenRouterModelCatalog catalog=new(http);
    private readonly OpenRouterResponsesProvider responses=new(http);
    public string Id=>"OpenRouter";
    public ProviderCapabilities Capabilities(AiSettings s)=>new(s.ModelSupportsImages,s.ModelSupportsStructuredOutputs,s.ModelSupportsReasoning,false,s.ModelSupportsTools);
    public Task<IReadOnlyList<AiModel>> GetModelsAsync(CancellationToken token=default)=>catalog.GetModelsAsync(token);
    public async Task<string> TestConnectionAsync(AiSettings settings,string credential,CancellationToken token=default)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://openrouter.ai/api/v1/key");request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
        using var response=await http.SendAsync(request,token).ConfigureAwait(false);ResponsesProvider.CheckResponse(response);
        using var key=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        var models=await GetModelsAsync(token);OpenRouterModelCatalog.ApplyCapabilities(settings,models);settings.Validate();
        Check(settings.Model,false);if(settings.AutomaticMemory)Check(settings.EffectiveMemoryModel,true);
        var data=key.RootElement.GetProperty("data");
        var remaining=data.TryGetProperty("limit_remaining",out var balance)&&balance.ValueKind!=JsonValueKind.Null?balance.ToString():"non disponibile / senza limite";
        var limit=data.TryGetProperty("limit",out var ceiling)&&ceiling.ValueKind!=JsonValueKind.Null?ceiling.ToString():"nessun limite della chiave";
        return $"Autenticazione valida; modelli e politica verificati. Limite chiave USD: {limit}; residuo: {remaining}. Nessuna inferenza eseguita; disponibilità e rate limit non garantiti.";
        void Check(string model,bool memory)=>OpenRouterModelCatalog.ValidateRequest(new(model,"",[],settings.MaxOutputTokens,"",false,memory?MemorySchema.Create():null,settings),models);
    }
    public async IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string credential,[EnumeratorCancellation] CancellationToken token=default)
    {
        // Fresh before EVERY inference, including memory and explicit retries. Fail closed on outage.
        var models=await GetModelsAsync(token).ConfigureAwait(false);OpenRouterModelCatalog.ValidateRequest(request,models);
        var model=OpenRouterModelCatalog.Find(models,request.Model);
        var transport=OpenRouterModelCatalog.SelectTransport(model,request.RoutingSettings!.OpenRouterTransport);
        if(request.DiagnosticCapabilities is { Count: > 0 } &&
            (transport!="ChatCompletions" || !model.Tools || model.VariableRoute || request.JsonSchema is not null))
            throw new ProviderException("capability","Il supporto alle proposte diagnostiche è cambiato. Preparare una nuova revisione.");
        if (request.Continuation is { } continuation &&
            (transport != "ChatCompletions" || !model.Tools || model.VariableRoute || continuation.Model != request.Model))
            throw new ProviderException("capability","La continuazione diagnostica richiede il modello e il trasporto approvati.");
        if ((request.IntelligenceTools || request.IntelligenceContinuation is not null) &&
            (transport!="ChatCompletions" || !model.Tools || model.VariableRoute || request.JsonSchema is not null ||
             request.DiagnosticCapabilities is { Count: > 0 } || request.Continuation is not null ||
             request.IntelligenceContinuation is { } intelligence && intelligence.Model!=request.Model))
            throw new ProviderException("capability","Strumenti Intelligence non disponibili per il modello e trasporto selezionati.");
        var stream=transport=="Responses"?responses.StreamAsync(request,credential,token):Chat(request,credential,token);
        await foreach(var e in stream.WithCancellation(token).ConfigureAwait(false))yield return e;
    }
    private async IAsyncEnumerable<ProviderEvent> Chat(ProviderRequest request,string credential,[EnumeratorCancellation] CancellationToken token)
    {
        if(request.WebSearch)throw new ProviderException("capability","Ricerca web non supportata da questo adapter.");
        var messages=new JsonArray(new JsonObject{{"role","system"},{"content",request.Instructions}});
        foreach(var input in (request.Continuation??request.IntelligenceContinuation) is null ? request.Input : request.Input.Skip(1))
        {
            var content=new JsonArray(new JsonObject{{"type","text"},{"text",input.Text}});
            foreach(var image in input.Images)content.Add(new JsonObject{{"type","image_url"},{"image_url",new JsonObject{{"url",$"data:{image.MediaType};base64,{Convert.ToBase64String(image.Bytes)}"}}}});
            messages.Add(new JsonObject{{"role",input.Role},{"content",content}});
        }
        if ((request.Continuation??request.IntelligenceContinuation) is { } continuation)
        {
            messages.Add(new JsonObject
            {
                ["role"] = "assistant",
                ["tool_calls"] = new JsonArray(new JsonObject
                {
                    ["id"] = continuation.CallId, ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = request.IntelligenceContinuation is null?DiagnosticToolCall.Name:IntelligenceFunction.Name, ["arguments"] = continuation.Arguments }
                })
            });
            messages.Add(new JsonObject
            {
                ["role"] = "tool", ["tool_call_id"] = continuation.CallId, ["content"] = request.Input[0].Text
            });
        }
        var body=new JsonObject{{"model",request.Model},{"messages",messages},{"stream",true},{"max_tokens",request.MaxOutputTokens},{"stream_options",new JsonObject{{"include_usage",true}}},{"provider",OpenRouterModelCatalog.Routing(request.RoutingSettings)}};
        var available = request.DiagnosticCapabilities ?? [];
        DiagnosticToolCall? tool = null;
        if (request.IntelligenceTools || request.IntelligenceContinuation is not null)
            body["tools"] = IntelligenceFunction.Describe();
        if (available.Count > 0)
            body["tools"] = DiagnosticToolCall.Describe(available);
        if(request.ReasoningEffort.Length>0)body["reasoning"]=new JsonObject{{"effort",request.ReasoningEffort}};
        if(request.JsonSchema is not null)body["response_format"]=new JsonObject{{"type","json_schema"},{"json_schema",new JsonObject{{"name","techforge_memory_v1"},{"strict",true},{"schema",request.JsonSchema.DeepClone()}}}};
        using var message=new HttpRequestMessage(HttpMethod.Post,"https://openrouter.ai/api/v1/chat/completions");message.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
        message.Content=new StringContent(body.ToJsonString(),Encoding.UTF8,"application/json");
        using var response=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);ResponsesProvider.CheckResponse(response);
        if(response.Content.Headers.ContentType?.MediaType!="text/event-stream")throw new ProviderException("protocol","Il provider non ha restituito un flusso SSE valido.");
        await using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);using var reader=new StreamReader(stream);
        var data=new StringBuilder();string? finish=null;string? model=null;ProviderUsage? usage=null;var done=false;
        var replayRequiresReasoning=false;
        while(await reader.ReadLineAsync(token).ConfigureAwait(false) is {} line)
        {
            if(line.Length>2_000_000)throw new ProviderException("limit","Evento del provider troppo grande.");
            if(line.Length>0){if(line.StartsWith("data:",StringComparison.Ordinal)){if(data.Length>0)data.Append('\n');data.Append(line.AsSpan(5).TrimStart());}if(data.Length>2_000_000)throw new ProviderException("limit","Evento del provider troppo grande.");continue;}
            if(data.Length==0)continue;var payload=data.ToString();data.Clear();
            if(payload=="[DONE]"){done=true;break;}
            using var json=JsonDocument.Parse(payload);var root=json.RootElement;
            if(root.TryGetProperty("error",out _))throw new ProviderException("provider","OpenRouter ha interrotto la richiesta. Nessun fallback o tentativo automatico.");
            if(root.TryGetProperty("model",out var resolved))model=resolved.GetString();
            if(root.TryGetProperty("usage",out var u)&&u.ValueKind==JsonValueKind.Object)usage=new(Number(u,"prompt_tokens"),Number(u,"completion_tokens"),u.TryGetProperty("prompt_tokens_details",out var details)?Number(details,"cached_tokens"):null);
            if(root.TryGetProperty("choices",out var choices))foreach(var choice in choices.EnumerateArray())
            {
                if(choice.TryGetProperty("finish_reason",out var reason)&&reason.ValueKind==JsonValueKind.String)finish=reason.GetString();
                if(!choice.TryGetProperty("delta",out var delta))continue;
                if (delta.TryGetProperty("reasoning_details", out var reasoning) &&
                    reasoning.ValueKind != JsonValueKind.Null &&
                    (reasoning.ValueKind != JsonValueKind.Array || reasoning.GetArrayLength() > 0))
                    replayRequiresReasoning=true;
                if (delta.TryGetProperty("function_call", out var legacy) && legacy.ValueKind != JsonValueKind.Null)
                    throw new ProviderException("tool","Strumento non disponibile. Nessuna operazione eseguita.");
                if (delta.TryGetProperty("tool_calls", out var calls) && calls.ValueKind != JsonValueKind.Null &&
                    (calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() > 0))
                {
                    if (available.Count == 0 && !request.IntelligenceTools)
                        throw new ProviderException("tool","Strumento non disponibile. Nessuna operazione eseguita.");
                    (tool ??= new DiagnosticToolCall(available)).Append(calls);
                }
                if(delta.TryGetProperty("content",out var text)&&text.ValueKind==JsonValueKind.String)yield return new(text.GetString()??"");
                if(delta.TryGetProperty("refusal",out var refusal)&&refusal.ValueKind==JsonValueKind.String)yield return new(refusal.GetString()??"");
            }
        }
        if(!done||finish is null)throw new ProviderException("interrupted","Flusso interrotto prima della conferma finale.");
        if (finish == "tool_calls" && tool is not null)
        {
            if (request.IntelligenceTools)
            {
                var call=IntelligenceFunction.Parse(tool.NamedArguments(IntelligenceFunction.Name));
                yield return new(Terminal:true,Complete:true,Usage:usage,ResolvedModel:model,IntelligenceCall:call,
                    Correlation:replayRequiresReasoning?null:tool.Correlation(request.Model));
                yield break;
            }
            yield return new(Terminal:true,Complete:true,Usage:usage,ResolvedModel:model,DiagnosticProposals:tool.Complete(),
                Correlation:replayRequiresReasoning?null:tool.Correlation(request.Model));
            yield break;
        }
        if (finish is "tool_calls" or "function_call" || tool is not null)
            throw new ProviderException("tool","Proposta diagnostica incompleta. Nessuna operazione eseguita.");
        yield return new(Terminal:true,Complete:finish=="stop",Usage:usage,ResolvedModel:model);
    }
    private static long? Number(JsonElement item,string name)=>item.ValueKind==JsonValueKind.Object&&item.TryGetProperty(name,out var p)&&p.TryGetInt64(out var n)?n:null;
}
