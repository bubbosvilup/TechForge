using System.Text.Json;
using System.Text.Json.Nodes;
using TechForge.Core;

namespace TechForge.AI;

public static class IntelligenceFunction
{
    public const string Name="laboratory_read_v1";

    public static JsonArray Describe()=>new(new JsonObject
    {
        ["type"]="function",["function"]=new JsonObject
        {
            ["name"]=Name,["description"]="Una lettura locale dell'archivio. I risultati richiedono revisione prima dell'invio. Usa solo alias P mostrati.",
            ["parameters"]=new JsonObject
            {
                ["type"]="object",["additionalProperties"]=false,["required"]=new JsonArray(JsonValue.Create("tool")),
                ["properties"]=new JsonObject
                {
                    ["tool"]=new JsonObject{["type"]="string",["enum"]=new JsonArray(Enum.GetNames<IntelligenceTool>().Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray())},
                    ["query"]=new JsonObject{["type"]="string",["maxLength"]=256},
                    ["from"]=new JsonObject{["type"]="string",["format"]="date"},
                    ["through"]=new JsonObject{["type"]="string",["format"]="date"},
                    ["source"]=new JsonObject{["type"]="string",["pattern"]="^P[1-8]$"}
                }
            }
        }
    });

    public static IntelligenceArguments Parse(string arguments)
    {
        try
        {
            using var json=JsonDocument.Parse(arguments,new JsonDocumentOptions{MaxDepth=3});
            var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)throw Invalid();
            var fields=root.EnumerateObject().ToArray();
            if(fields.Any(x=>x.Name is not("tool" or "query" or "from" or "through" or "source")||x.Value.ValueKind!=JsonValueKind.String)||
                fields.Select(x=>x.Name).Distinct().Count()!=fields.Length)throw Invalid();
            string? Get(string name)=>root.TryGetProperty(name,out var v)?v.GetString():null;
            DateOnly? Date(string name)=>Get(name) is not { } raw?null:
                DateOnly.TryParseExact(raw,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date)?date:throw Invalid();
            var name=Get("tool");
            if(name is null||!Enum.GetNames<IntelligenceTool>().Contains(name))throw Invalid();
            var parsed=new IntelligenceArguments(Enum.Parse<IntelligenceTool>(name),Get("query")??"",Date("from"),Date("through"),Get("source"));
            Validate(parsed);
            return parsed;
        }
        catch(JsonException){throw Invalid();}
    }

    public static void Validate(IntelligenceArguments input)
    {
        if(!Enum.IsDefined(input.Tool)||input.Query.Length>256||input.From>input.Through||
            input.Source is not null && (input.Source.Length!=2||input.Source[0]!='P'||input.Source[1] is <'1' or >'8')||
            input.Tool is (IntelligenceTool.RetrieveKnowledgeEntry or IntelligenceTool.RetrieveRelevantSourceEvidence) && input.Source is null)
            throw Invalid();
    }
    private static ProviderException Invalid()=>new("tool","Parametri Intelligence non validi.");
}
