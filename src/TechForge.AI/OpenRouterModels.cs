using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace TechForge.AI;

public sealed record AiModel(string Id,string Name,bool Text,bool Vision,bool Structured,bool Reasoning,
    IReadOnlyDictionary<string,decimal?> Pricing,int ContextLength,DateTimeOffset RetrievedAt,bool VariableRoute=false,IReadOnlyList<string>? Endpoints=null,bool Tools=false)
{
    public bool Free => Pricing.TryGetValue("prompt",out var prompt)&&prompt==0 && Pricing.TryGetValue("completion",out var completion)&&completion==0 && Pricing.Values.All(v=>v==0);
    public string PriceDisplay => string.Join(" · ",Pricing.Select(p=>$"{p.Key}: {(p.Value is {} v?(v*(p.Key is "prompt" or "completion" or "input_cache_read" or "input_cache_write"?1_000_000:1)).ToString("0.######",CultureInfo.InvariantCulture):"sconosciuto")} USD/{(p.Key is "prompt" or "completion" or "input_cache_read" or "input_cache_write"?"1M token":p.Key)}"));
    public string Label => $"{Id} · {(Free?"gratis":"a pagamento / prezzo incerto")} · {(Vision?"vision":"testo")} · {(Structured?"schema":"no schema")}{(VariableRoute?" · modello variabile":"")}";
    public string Details => $"{Name}: {Label}\n{PriceDisplay}";
}

public interface IModelCatalogProvider
{
    Task<IReadOnlyList<AiModel>> GetModelsAsync(CancellationToken token=default);
}

// Only a catalog contract is shared with future Gemini/Ollama/explicit compatible endpoints.
// No unconfigured endpoint, credential forwarding or inferred provider fallback is permitted.
public sealed class OpenRouterModelCatalog(HttpClient http) : IModelCatalogProvider
{
    public async Task<IReadOnlyList<AiModel>> GetModelsAsync(CancellationToken token=default)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://openrouter.ai/api/v1/models");
        using var response=await http.SendAsync(request,token).ConfigureAwait(false);
        ResponsesProvider.CheckResponse(response);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        return Parse(json.RootElement,DateTimeOffset.UtcNow);
    }
    public static IReadOnlyList<AiModel> Parse(JsonElement root,DateTimeOffset fetched)
    {
        var result=new List<AiModel>();
        foreach(var m in root.GetProperty("data").EnumerateArray())
        {
            var id=m.GetProperty("id").GetString()!;
            var pricing=new Dictionary<string,decimal?>();
            if(m.TryGetProperty("pricing",out var prices))foreach(var p in prices.EnumerateObject())
                pricing[p.Name]=decimal.TryParse(p.Value.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var amount)&&amount>=0?amount:null;
            string[] Modes(string field)=>m.TryGetProperty("architecture",out var a)&&a.TryGetProperty(field,out var values)?values.EnumerateArray().Select(v=>v.GetString()??"").ToArray():[];
            var parameters=m.TryGetProperty("supported_parameters",out var supported)?supported.EnumerateArray().Select(p=>p.GetString()).ToArray():[];
            var endpoints=m.TryGetProperty("endpoints",out var ep)&&ep.ValueKind==JsonValueKind.Array?ep.EnumerateArray().Select(e=>e.GetString()??"").ToArray():null;
            result.Add(new(id,m.TryGetProperty("name",out var n)?n.GetString()??id:id,Modes("input_modalities").Contains("text")&&Modes("output_modalities").Contains("text"),Modes("input_modalities").Contains("image"),parameters.Contains("structured_outputs")&&parameters.Contains("response_format"),parameters.Contains("reasoning"),pricing,m.TryGetProperty("context_length",out var c)&&c.TryGetInt32(out var length)?length:0,fetched,id=="openrouter/free",endpoints,parameters.Contains("tools")));
        }
        // Documented virtual router may not appear in all catalog snapshots. Its capabilities are
        // selected by the service per request, and are not a promise of availability.
        if(result.All(m=>m.Id!="openrouter/free"))result.Add(new("openrouter/free","Free models router",true,true,true,false,new Dictionary<string,decimal?>{{"prompt",0},{"completion",0}},0,fetched,true));
        return result.OrderBy(m=>m.Id,StringComparer.Ordinal).ToList();
    }
    public static void ApplyCapabilities(AiSettings settings,IReadOnlyList<AiModel> models)
    {
        var conversation=Find(models,settings.Model);var memory=settings.AutomaticMemory?Find(models,settings.EffectiveMemoryModel):models.FirstOrDefault(m=>m.Id==settings.EffectiveMemoryModel)??conversation;
        settings.ModelSupportsTools=conversation.Tools&&!conversation.VariableRoute&&SelectTransport(conversation,settings.OpenRouterTransport)=="ChatCompletions";settings.ModelSupportsImages=conversation.Vision;settings.ModelSupportsStructuredOutputs=conversation.Structured;settings.ModelSupportsReasoning=conversation.Reasoning;
        settings.MemorySupportsImages=memory.Vision;settings.MemorySupportsStructuredOutputs=memory.Structured;
    }
    public static AiModel Find(IReadOnlyList<AiModel> models,string id)=>models.SingleOrDefault(m=>m.Id==id)??throw new ProviderException("model","Il modello selezionato non è più nel catalogo. Selezionarlo esplicitamente; nessun fallback.");
    public static void ValidateRequest(ProviderRequest request,IReadOnlyList<AiModel> models)
    {
        var s=request.RoutingSettings??throw new ProviderException("configuration","OpenRouter richiede una politica esplicita di prezzo e privacy.");
        var m=Find(models,request.Model);
        _=SelectTransport(m,s.OpenRouterTransport);
        if(!m.Text || request.Input.Any(i=>i.Images.Count>0)&&!m.Vision || request.JsonSchema is not null&&!m.Structured || request.ReasoningEffort.Length>0&&!m.Reasoning)
            throw new ProviderException("capability","Il catalogo non dichiara le capacità richieste per questo modello. Nessun fallback.");
        if(s.FreeOnly&&!m.Free)throw new ProviderException("price","Modalità solo gratuiti: modello a pagamento o prezzo sconosciuto. Invio bloccato.");
        foreach(var (name,limit) in new[]{("prompt",s.MaxPromptPrice/1_000_000),("completion",s.MaxCompletionPrice/1_000_000),("request",s.MaxRequestPrice),("image",s.MaxImagePrice)})
        {
            if(!m.Pricing.TryGetValue(name,out var price)) { if(name is "prompt" or "completion")throw new ProviderException("price","Prezzi mancanti: invio bloccato.");continue; }
            if(price is null || price>(s.FreeOnly?0:limit))throw new ProviderException("price","Prezzo corrente oltre il limite configurato o sconosciuto. Invio bloccato.");
        }
        // Additional charges are not configurable yet; reject positive/unknown fees rather than
        // presenting the token ceilings as an aggregate spending guarantee.
        if(m.Pricing.Any(p=>p.Key is not "prompt" and not "completion" and not "request" and not "image" && (p.Value is null || p.Value>0)))
            throw new ProviderException("price","Questo modello dichiara costi aggiuntivi non supportati dai limiti configurati.");
    }
    public static string SelectTransport(AiModel model,string configured)
    {
        var selected=configured=="Auto"?(model.Endpoints is {} e&&!e.Contains("/api/v1/chat/completions")&&e.Contains("/api/v1/responses")?"Responses":"ChatCompletions"):configured;
        var path=selected=="Responses"?"/api/v1/responses":"/api/v1/chat/completions";
        if(model.Endpoints is {} endpoints&&!endpoints.Contains(path))throw new ProviderException("capability","Il modello non dichiara il trasporto selezionato. Nessun tentativo su un altro endpoint.");
        return selected;
    }
    public static JsonObject Routing(AiSettings? settings)
    {
        var s=settings??throw new ProviderException("configuration","Politica OpenRouter mancante.");
        return new(){{"require_parameters",true},{"allow_fallbacks",false},{"data_collection",s.DenyDataCollection?"deny":"allow"},
            {"max_price",new JsonObject{{"prompt",s.FreeOnly?0:s.MaxPromptPrice},{"completion",s.FreeOnly?0:s.MaxCompletionPrice},{"request",s.FreeOnly?0:s.MaxRequestPrice},{"image",s.FreeOnly?0:s.MaxImagePrice}}}};
    }
}
