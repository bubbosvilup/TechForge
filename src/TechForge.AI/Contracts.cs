using System.Text.Json.Nodes;
using TechForge.Core;
namespace TechForge.AI;

public sealed record ProviderCapabilities(bool Images,bool StructuredMemory,bool Reasoning,bool WebSearch,bool ToolCalls);
public sealed class AiSettings
{
    public string Provider { get; set; } = "OpenRouter";
    public string Model { get; set; } = "";
    public string MemoryModel { get; set; } = "";
    public string EffectiveMemoryModel => string.IsNullOrWhiteSpace(MemoryModel)?Model:MemoryModel;
    public bool EnableOpenAiApi { get; set; }
    public bool FreeOnly { get; set; } = true;
    public string OpenRouterTransport { get; set; } = "Auto";
    public decimal MaxPromptPrice { get; set; } = 1;
    public decimal MaxCompletionPrice { get; set; } = 2;
    public decimal MaxRequestPrice { get; set; }
    public decimal MaxImagePrice { get; set; }
    public bool DenyDataCollection { get; set; } = true;
    public bool MemorySupportsImages { get; set; }
    public bool MemorySupportsStructuredOutputs { get; set; }
    public HistoricalPolicy Historical { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HistoricalAutomatic { get=>Historical.Automatic; set=>Historical=Historical with { Automatic=value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int HistoricalEntries { get=>Historical.Entries; set=>Historical=Historical with { Entries=value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int HistoricalCharacters { get=>Historical.Characters; set=>Historical=Historical with { Characters=value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int HistoricalMinimumScore { get=>Historical.MinimumScore; set=>Historical=Historical with { MinimumScore=value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HistoricalPreferVerified { get=>Historical.PreferVerified; set=>Historical=Historical with { PreferVerified=value }; }
    public bool ExternalConsent { get; set; }
    public bool ReviewEveryRequest { get; set; } = true;
    public bool AutomaticMemory { get; set; } = true;
    public bool ModelSupportsTools { get; set; }
    public bool ModelSupportsImages { get; set; }
    public bool ModelSupportsStructuredOutputs { get; set; }
    public bool ModelSupportsReasoning { get; set; }
    public bool EnableWebSearch { get; set; }
    public int MaxOutputTokens { get; set; } = 2048;
    public int ContextCharacters { get; set; } = 32000;
    public int TimeoutSeconds { get; set; } = 180;
    public string ReasoningEffort { get; set; } = "";
    public string Preferences { get; set; } = "";
    public string AdditionalInstructions { get; set; } = "";
    public string RedactionTerms { get; set; } = "";
    public void Validate()
    {
        if(Historical is not { Entries:>=1 and <=8,Characters:>=200 and <=10000,MinimumScore:>=1 and <=40 })
            throw new ArgumentException("Impostazioni dei precedenti storici non valide.");
        if(Provider is not "OpenAI" and not "OpenRouter")throw new ArgumentException("Provider non supportato.");
        if(Provider=="OpenAI"&&!EnableOpenAiApi)throw new ArgumentException("L'integrazione API OpenAI è inattiva. Per usarla occorre abilitarla esplicitamente; non usa ChatGPT Plus.");
        if(OpenRouterTransport is not "Auto" and not "ChatCompletions" and not "Responses")throw new ArgumentException("Trasporto OpenRouter non valido.");
        if(MemoryModel.Length>200 || MaxPromptPrice<0 || MaxCompletionPrice<0 || MaxRequestPrice<0 || MaxImagePrice<0)throw new ArgumentException("Modello memoria o limiti prezzo non validi.");
        if(string.IsNullOrWhiteSpace(Model) || Model.Length>200)throw new ArgumentException("Specificare un modello valido del provider selezionato.");
        if(MaxOutputTokens is <256 or >32000 || ContextCharacters is <4000 or >250000 || TimeoutSeconds is <15 or >900)throw new ArgumentException("Limiti non validi: risposta 256–32000 token, contesto 4000–250000 caratteri, timeout 15–900 secondi.");
        if(ReasoningEffort is not "" and not "low" and not "medium" and not "high")throw new ArgumentException("Reasoning: vuoto, low, medium oppure high.");
        if(ReasoningEffort.Length>0 && !ModelSupportsReasoning)throw new ArgumentException("Confermare che il modello supporta il reasoning oppure lasciare il controllo vuoto.");
        if(EnableWebSearch && Provider!="OpenAI")throw new ArgumentException("La ricerca web integrata è disponibile solo nell'adapter OpenAI e su modelli/account compatibili.");
        if(AutomaticMemory && !(Provider=="OpenRouter"?MemorySupportsStructuredOutputs:ModelSupportsStructuredOutputs))throw new ArgumentException("La memoria automatica richiede un modello memoria con Structured Outputs. Aggiornare il catalogo o disattivarla.");
    }
}
public interface IAiConfiguration
{
    Task<AiSettings> LoadAsync(CancellationToken token=default);
    Task SaveAsync(AiSettings settings,CancellationToken token=default);
    Task<string?> GetCredentialAsync(string provider,CancellationToken token=default);
    Task SaveCredentialAsync(string provider,string credential,CancellationToken token=default);
}
public sealed record AiImage(Guid AttachmentId,string MediaType,byte[] Bytes);
public sealed record AiInput(string Role,string Text,IReadOnlyList<AiImage> Images);
public sealed record ProviderRequest(string Model,string Instructions,IReadOnlyList<AiInput> Input,int MaxOutputTokens,string ReasoningEffort,bool WebSearch,JsonObject? JsonSchema=null,AiSettings? RoutingSettings=null,IReadOnlyList<DiagnosticCapability>? DiagnosticCapabilities=null,DiagnosticCorrelation? Continuation=null,bool IntelligenceTools=false,DiagnosticCorrelation? IntelligenceContinuation=null);
public sealed record ProviderUsage(long? InputTokens,long? OutputTokens,long? CachedTokens);
public sealed record ProviderEvent(string Delta="",bool Terminal=false,bool Complete=false,ProviderUsage? Usage=null,IReadOnlyList<WebCitation>? Citations=null,string? ResolvedModel=null,IReadOnlyList<DiagnosticCapability>? DiagnosticProposals=null,DiagnosticCorrelation? Correlation=null,IntelligenceArguments? IntelligenceCall=null);
public sealed class ProviderException(string code,string message) : Exception(message) { public string Code { get; }=code; }
public interface IAiProvider
{
    string Id { get; }
    ProviderCapabilities Capabilities(AiSettings settings);
    Task<string> TestConnectionAsync(AiSettings settings,string credential,CancellationToken token=default);
    IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string credential,CancellationToken token=default);
}
public sealed record CapabilityDefinition(string Id,string Version,string Description,string InputSchema,string OutputSchema,string Platform,string Privilege,string SideEffects,bool Available,int TimeoutSeconds,int MaxOutputCharacters,bool RequiresApproval);
public static class CapabilityRegistry
{
    // Evidence is already reconstructed locally, without exposing a shell or a callable model tool.
    public static IReadOnlyList<CapabilityDefinition> Definitions { get; } = [new("case.evidence.read","1","Ricostruzione delle evidenze della sola lavorazione selezionata","{\"type\":\"object\"}","{\"type\":\"object\"}","Hub","CurrentUser","ReadOnly",true,5,250000,false)];
    public static IReadOnlyList<CapabilityDefinition> ModelCallable { get; } = [];
}
