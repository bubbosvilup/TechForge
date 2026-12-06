using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TechForge.Core;

namespace TechForge.AI;

internal sealed class DiagnosticToolCall(IReadOnlyList<DiagnosticCapability> available)
{
    internal const string Name = "propose_workbench_diagnostics";
    private readonly StringBuilder name = new();
    private readonly StringBuilder arguments = new();
    private string? callId;

    public static JsonArray Describe(IReadOnlyList<DiagnosticCapability> capabilities) => DescribeAllowed(capabilities.Where(capability => !capability.IsManualOnly).ToArray());

    private static JsonArray DescribeAllowed(IReadOnlyList<DiagnosticCapability> capabilities) =>
        new(new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = Name,
                ["description"] = "Propone operazioni registrate locali. Proponi un comando Windows singolarmente. L'esecuzione richiede approvazione sul dispositivo. " +
                    string.Join(" | ", capabilities.Select(x => $"{x.Id} v{x.Version}: {x.Description}")),
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["capabilities"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["minItems"] = 1, ["maxItems"] = capabilities.Count,
                            ["items"] = new JsonObject
                            {
                                ["type"] = "string",
                                ["enum"] = new JsonArray(capabilities.Select(x => (JsonNode?)JsonValue.Create(x.Id)).ToArray())
                            }
                        }
                    },
                    ["required"] = new JsonArray(JsonValue.Create("capabilities")),
                    ["additionalProperties"] = false
                }
            }
        });

    public void Append(JsonElement calls)
    {
        if (calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() > 1)
            throw Invalid();
        foreach (var call in calls.EnumerateArray())
        {
            if (call.ValueKind != JsonValueKind.Object || !call.TryGetProperty("index", out var index) ||
                index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out var number) || number != 0 ||
                call.TryGetProperty("type", out var type) && type.ValueKind != JsonValueKind.Null &&
                    (type.ValueKind != JsonValueKind.String || type.GetString() != "function"))
                throw Invalid();
            if (call.TryGetProperty("id", out var id) && id.ValueKind != JsonValueKind.Null)
            {
                if (id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 and <= 128 } value ||
                    callId is not null && callId != value)
                    throw Invalid();
                callId = value;
            }
            if (!call.TryGetProperty("function", out var function) || function.ValueKind == JsonValueKind.Null)
                continue;
            if (function.ValueKind != JsonValueKind.Object)
                throw Invalid();
            AppendField(function, "name", name, Name.Length);
            AppendField(function, "arguments", arguments, 512);
        }
    }

    private static void AppendField(JsonElement function, string key, StringBuilder buffer, int limit)
    {
        if (!function.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
            return;
        if (value.ValueKind != JsonValueKind.String || buffer.Length + value.GetString()!.Length > limit)
            throw Invalid();
        buffer.Append(value.GetString());
    }

    public string NamedArguments(string expected) => callId is not null && name.ToString() == expected
        ? arguments.ToString() : throw Invalid();

    public DiagnosticCorrelation Correlation(string model) => new(model, callId!, arguments.ToString());

    public DiagnosticCapability[] Complete()
    {
        if (callId is null || name.ToString() != Name)
            throw Invalid();
        try
        {
            using var json = JsonDocument.Parse(arguments.ToString(), new JsonDocumentOptions { MaxDepth = 4 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1 ||
                !root.TryGetProperty("capabilities", out var ids) || ids.ValueKind != JsonValueKind.Array ||
                ids.GetArrayLength() < 1 || ids.GetArrayLength() > available.Count)
                throw Invalid();
            var selected = ids.EnumerateArray().Select(id =>
                id.ValueKind == JsonValueKind.String ? available.SingleOrDefault(x => x.Id == id.GetString()) : null).ToArray();
            if (selected.Any(x => x is null || x.IsManualOnly) || selected.Distinct().Count() != selected.Length ||
                selected.Length > 1 && selected.Any(x => x?.Command is not null))
                throw Invalid();
            return selected.Select(x => x!).ToArray();
        }
        catch (JsonException) { throw Invalid(); }
    }

    private static ProviderException Invalid() =>
        new("tool", "Proposta diagnostica del provider non valida. Nessuna operazione eseguita.");
}
