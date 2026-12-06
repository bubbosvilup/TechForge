using System.Text.Json;
using System.Text.Json.Serialization;

namespace TechForge.Core;

// Exact, provider-neutral local requests. No paths, commands or machine identifiers are accepted.
public sealed record MemoryVerificationPlan(int MemoryMiB, int Passes, int MaxSeconds, string Backend, string PatternSet, int RetentionSeconds = 0)
{
    public const string Schema = """{"type":"object","additionalProperties":false,"required":["memoryMiB","passes","maxSeconds","backend","patternSet","retentionSeconds"],"properties":{"memoryMiB":{"type":"integer","minimum":16,"maximum":1048576},"passes":{"type":"integer","minimum":1,"maximum":32},"maxSeconds":{"type":"integer","minimum":1,"maximum":28800},"backend":{"enum":["Virtual","PhysicalPages"]},"patternSet":{"enum":["Standard","Extended"]},"retentionSeconds":{"type":"integer","minimum":0,"maximum":600}}}""";
    public long Bytes => MemoryMiB * 1048576L;
    public static MemoryVerificationPlan Read(JsonElement value)
    {
        VerificationJson.Keys(value, ["memoryMiB", "passes", "maxSeconds", "backend", "patternSet", "retentionSeconds"]);
        var plan = value.Deserialize<MemoryVerificationPlan>(VerificationJson.Options)!;
        if (plan.MemoryMiB is < 16 or > 1048576 || plan.Passes is < 1 or > 32 || plan.MaxSeconds is < 1 or > 28800 ||
            plan.RetentionSeconds is < 0 or > 600 || plan.RetentionSeconds >= plan.MaxSeconds ||
            plan.Backend is not ("Virtual" or "PhysicalPages") || plan.PatternSet is not ("Standard" or "Extended"))
            throw new ArgumentException("Piano memoria non valido.");
        return plan;
    }
    public JsonElement Json() => JsonSerializer.SerializeToElement(this, VerificationJson.Options);
}
public sealed record CpuVerificationPlan(int Workers, int MaxSeconds)
{
    public const string Schema = """{"type":"object","additionalProperties":false,"required":["workers","maxSeconds"],"properties":{"workers":{"type":"integer","minimum":1,"maximum":256},"maxSeconds":{"type":"integer","minimum":1,"maximum":28800}}}""";
    public static CpuVerificationPlan Read(JsonElement value)
    {
        VerificationJson.Keys(value, ["workers", "maxSeconds"]);
        var plan = value.Deserialize<CpuVerificationPlan>(VerificationJson.Options)!;
        if (plan.Workers is < 1 or > 256 || plan.MaxSeconds is < 1 or > 28800) throw new ArgumentException("Piano CPU non valido.");
        return plan;
    }
    public JsonElement Json() => JsonSerializer.SerializeToElement(this, VerificationJson.Options);
}
public sealed record VerificationWorkerRequest(Guid RequestId, MemoryVerificationPlan? Memory, CpuVerificationPlan? Cpu)
{
    public static VerificationWorkerRequest Read(JsonElement input)
    {
        VerificationJson.Keys(input, ["requestId", "memory", "cpu"]);
        if (input.GetProperty("requestId").ValueKind != JsonValueKind.String || !input.GetProperty("requestId").TryGetGuid(out var id) || id == Guid.Empty) throw new ArgumentException("Invalid request nonce.");
        var memory = input.GetProperty("memory"); var cpu = input.GetProperty("cpu");
        if ((memory.ValueKind == JsonValueKind.Null) == (cpu.ValueKind == JsonValueKind.Null)) throw new ArgumentException("Exactly one plan is required.");
        return new(id, memory.ValueKind == JsonValueKind.Null ? null : MemoryVerificationPlan.Read(memory),
            cpu.ValueKind == JsonValueKind.Null ? null : CpuVerificationPlan.Read(cpu));
    }
}
public sealed record VerificationSnapshot(Guid RequestId, string State, string Backend, long RequestedBytes,
    long AllocatedBytes, long ComparedBytes, int CompletedPasses, long CompletedOperations, long Mismatches,
    long? FirstMismatchByteOffset, bool NonPaged, string Phase, string Cleanup, string? UnavailableReason = null)
{
    public static VerificationSnapshot Read(JsonElement input)
    {
        VerificationJson.Keys(input, ["requestId", "state", "backend", "requestedBytes", "allocatedBytes", "comparedBytes", "completedPasses",
            "completedOperations", "mismatches", "firstMismatchByteOffset", "nonPaged", "phase", "cleanup", "unavailableReason"]);
        return input.Deserialize<VerificationSnapshot>(VerificationJson.Options)!;
    }
}

public static class VerificationJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, NumberHandling = JsonNumberHandling.Strict, MaxDepth = 8,
            IgnoreReadOnlyProperties = true };
    internal static void Keys(JsonElement value, string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object || value.GetRawText().Length > 2048) throw new ArgumentException("Piano non valido.");
        var keys = value.EnumerateObject().Select(property => property.Name).ToArray();
        if (keys.Length != expected.Length || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length || keys.Except(expected, StringComparer.Ordinal).Any())
            throw new ArgumentException("Sono richiesti soltanto i parametri esatti del piano.");
    }
}
