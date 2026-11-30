using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TechForge.Core;
namespace TechForge.AI;

public sealed class OpenAiProvider(HttpClient http) : ResponsesProvider(http,"OpenAI",new Uri("https://api.openai.com/v1/"));
internal sealed class OpenRouterResponsesProvider(HttpClient http) : ResponsesProvider(http,"OpenRouter",new Uri("https://openrouter.ai/api/v1/"));

public abstract class ResponsesProvider(HttpClient http,string id,Uri baseUri) : IAiProvider
{
    public string Id => id;
    public ProviderCapabilities Capabilities(AiSettings s)=>new(s.ModelSupportsImages,s.ModelSupportsStructuredOutputs,s.ModelSupportsReasoning,id=="OpenAI",false);
    public async Task<string> TestConnectionAsync(AiSettings settings,string credential,CancellationToken token=default)
    {
        if(id=="OpenRouter")
        {
            using var authentication=new HttpRequestMessage(HttpMethod.Get,new Uri(baseUri,"key"));authentication.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
            using var authenticated=await http.SendAsync(authentication,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);CheckStatus(authenticated.StatusCode);
        }
        using var request=new HttpRequestMessage(HttpMethod.Get,new Uri(baseUri,"models"));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        CheckResponse(response);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        var found=json.RootElement.GetProperty("data").EnumerateArray().Any(m=>m.GetProperty("id").GetString()==settings.Model);
        if(!found)throw new ProviderException("model","Credenziali accettate, ma il modello non è presente nel catalogo accessibile.");
        return "Catalogo raggiungibile e modello trovato. Nessuna inferenza eseguita; compatibilità e credito richiedono una richiesta reale.";
    }
    public async IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string credential,[EnumeratorCancellation] CancellationToken token=default)
    {
        var inputs=new JsonArray();
        foreach(var input in request.Input)
        {
            var content=new JsonArray(new JsonObject{{"type","input_text"},{"text",input.Text}});
            foreach(var image in input.Images)content.Add(new JsonObject{{"type","input_image"},{"image_url",$"data:{image.MediaType};base64,{Convert.ToBase64String(image.Bytes)}"},{"detail","auto"}});
            inputs.Add(new JsonObject{{"role",input.Role},{"content",content}});
        }
        var body=new JsonObject{{"model",request.Model},{"instructions",request.Instructions},{"input",inputs},{"stream",true},{"store",false},{"max_output_tokens",request.MaxOutputTokens}};
        if(request.ReasoningEffort.Length>0)body["reasoning"]=new JsonObject{{"effort",request.ReasoningEffort}};
        if(request.WebSearch)
        {
            if(id!="OpenAI")throw new ProviderException("capability","Ricerca web non supportata da questo adapter.");
            body["tools"]=new JsonArray(new JsonObject{{"type","web_search"}});
        }
        if(request.JsonSchema is not null)body["text"]=new JsonObject{{"format",new JsonObject{{"type","json_schema"},{"name","techforge_memory_v1"},{"strict",true},{"schema",request.JsonSchema.DeepClone()}}}};
        // Require the selected OpenRouter route to support requested parameters; no model fallbacks.
        if(id=="OpenRouter")body["provider"]=OpenRouterModelCatalog.Routing(request.RoutingSettings);
        using var message=new HttpRequestMessage(HttpMethod.Post,new Uri(baseUri,"responses"));
        message.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
        message.Content=new StringContent(body.ToJsonString(),Encoding.UTF8,"application/json");
        using var response=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        CheckResponse(response);
        if(response.Content.Headers.ContentType?.MediaType!="text/event-stream")throw new ProviderException("protocol","Il provider non ha restituito un flusso SSE valido.");
        await using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader=new StreamReader(stream);
        var data=new StringBuilder();var terminal=false;
        while(await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if(line.Length>2_000_000)throw new ProviderException("limit","Evento del provider troppo grande.");
            if(line.Length!=0)
            {
                if(line.StartsWith("data:",StringComparison.Ordinal)){if(data.Length>0)data.Append('\n');data.Append(line.AsSpan(5).TrimStart());}
                if(data.Length>2_000_000)throw new ProviderException("limit","Evento del provider troppo grande.");
                continue;
            }
            if(data.Length==0)continue;var payload=data.ToString();data.Clear();
            if(payload=="[DONE]")break;
            using var json=JsonDocument.Parse(payload);var root=json.RootElement;
            var type=root.TryGetProperty("type",out var t)?t.GetString():"";
            if(type=="response.output_text.delta")yield return new(root.GetProperty("delta").GetString()??"");
            else if(type=="response.refusal.delta")yield return new(root.GetProperty("delta").GetString()??"");
            else if(type is "response.failed" or "error")throw new ProviderException("provider","Il provider ha rifiutato o interrotto la richiesta. Controllare modello, credito e limiti; nessun tentativo automatico effettuato.");
            else if(type is "response.completed" or "response.incomplete")
            {
                var r=root.GetProperty("response");
                ProviderUsage? usage=null;
                if(r.TryGetProperty("usage",out var u)&&u.ValueKind==JsonValueKind.Object)
                    usage=new(Number(u,"input_tokens"),Number(u,"output_tokens"),u.TryGetProperty("input_tokens_details",out var details)?Number(details,"cached_tokens"):null);
                var citations=new List<WebCitation>();
                if(r.TryGetProperty("output",out var output))foreach(var item in output.EnumerateArray())
                {
                    if(item.TryGetProperty("type",out var itemType)&&itemType.GetString()=="function_call")throw new ProviderException("tool","Il modello ha richiesto uno strumento non disponibile. Nessuna operazione eseguita.");
                    if(item.TryGetProperty("content",out var contents))foreach(var c in contents.EnumerateArray())
                        if(c.TryGetProperty("annotations",out var annotations))foreach(var a in annotations.EnumerateArray())
                            if(a.TryGetProperty("type",out var at)&&at.GetString()=="url_citation" && a.TryGetProperty("url",out var url) && Uri.TryCreate(url.GetString(),UriKind.Absolute,out var uri) && uri.Scheme=="https")
                                citations.Add(new(uri.AbsoluteUri,a.TryGetProperty("title",out var title)?title.GetString()??uri.Host:uri.Host));
                }
                terminal=true;yield return new(Terminal:true,Complete:type=="response.completed",Usage:usage,Citations:citations,ResolvedModel:r.TryGetProperty("model",out var model)?model.GetString():null);break;
            }
        }
        if(!terminal)throw new ProviderException("interrupted","Flusso interrotto prima della conferma finale del provider.");
    }
    private static long? Number(JsonElement item,string name)=>item.ValueKind==JsonValueKind.Object && item.TryGetProperty(name,out var p)&&p.TryGetInt64(out var n)?n:null;
    internal static void CheckStatus(HttpStatusCode code)
    {
        if((int)code is >=200 and <300)return;
        throw code switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden=>new ProviderException("authentication","Credenziali non valide o accesso al modello negato."),
            HttpStatusCode.TooManyRequests=>new ProviderException("rate_limit","Limite richieste o credito disponibile esaurito. Verificare l'account; riprovare solo esplicitamente."),
            HttpStatusCode.PaymentRequired=>new ProviderException("credits","Credito del provider insufficiente."),
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound=>new ProviderException("model_or_request","Modello o funzionalità non compatibile con la richiesta. Verificare capacità e configurazione."),
            _=>new ProviderException("http","Servizio AI temporaneamente non disponibile. Nessun tentativo automatico effettuato.")
        };
    }
    internal static void CheckResponse(HttpResponseMessage response)
    {
        if(response.StatusCode==HttpStatusCode.TooManyRequests)
        {
            var after=response.Headers.RetryAfter;
            var delay=after?.Delta??(after?.Date-DateTimeOffset.UtcNow);
            var hint=delay is {} d&&d.TotalSeconds>0?$" Attendere almeno {Math.Ceiling(Math.Min(d.TotalSeconds,86400))} secondi.":"";
            throw new ProviderException("rate_limit","Limite richieste del provider raggiunto."+hint+" Nessun retry o fallback automatico; riprovare esplicitamente.");
        }
        CheckStatus(response.StatusCode);
    }
}
