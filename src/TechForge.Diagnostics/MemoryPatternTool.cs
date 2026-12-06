using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace TechForge.Diagnostics;

public sealed record MemoryPatternCheck(long BufferBytes, long ComparedBytes, int CompletedPasses, int CompletedPatterns,
    int ReadbackMismatches, long? FirstMismatchByteOffset);

/// <summary>Fixed, explicitly approved read/write check of process-owned virtual memory, never a physical DIMM certification.</summary>
public sealed class MemoryPatternTool(Func<CancellationToken, Task<MemoryPatternCheck>>? execute = null) : IDiagnosticTool
{
    public const string Id = "memory.pattern.check";
    public const int BufferBytes = 64 * 1024 * 1024;
    public const int Passes = 2;
    public ToolDescriptor Descriptor => new(Id, 1, "Verifica memoria del processo · 64 MiB",
        "Writes eight deterministic patterns over two passes into a newly allocated 64 MiB private buffer and compares readback. CPU/RAM load; no reboot or physical slot identification.",
        DiagnosticInputs.Schema(true, false), "DiagnosticResult/v1", "Windows x64", "Current user; no elevation",
        "Only process-owned managed memory; allocation failure is unavailable, not a RAM fault", SideEffect.ResourceIntensiveOperation,
        "Single-use exact local approval; fixed size and patterns; never started by AI or navigation", 30,
        "Cancellation checked at bounded blocks; owned buffer cleared and released before returning", 16, 16384);
    public ToolParameters Validate(JsonElement input) => DiagnosticInputs.Validate(input, true, false) with { OutputBudgetBytes = 16384 };

    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken token)
    {
        const string scope = "Only newly allocated process virtual memory. Does not test all RAM, reserved memory, individual DIMMs or off-line stability; OS paging, CPU and caches participate.";
        context.Limit(scope);
        context.AddSource("TechForge memory-pattern/check/v1; fixed 64 MiB private managed buffer, two passes, eight patterns");
        var result = execute is null ? await Task.Run(() => CheckOwnedBuffer(token), token).ConfigureAwait(false) : await execute(token).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("D");
        context.AddHardware(new(id, null, "Memory", "Process-owned virtual memory check", ComponentKind.System));
        void Observe(string label, object? value, string? unit = null) => context.AddObservation(new(Guid.NewGuid().ToString("D"), id, "Memory",
            label, value is null ? null : DiagnosticJson.Element(value), unit, ValueOrigin.Measured,
            value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
            EvidenceQuality.DirectMeasurement, "TechForge memory-pattern/check/v1", DateTimeOffset.UtcNow, scope));
        Observe("Buffer bytes", result.BufferBytes, "bytes");
        Observe("Compared bytes across patterns", result.ComparedBytes, "bytes");
        Observe("Completed passes", result.CompletedPasses);
        Observe("Completed patterns", result.CompletedPatterns);
        Observe("Readback mismatches observed", result.ReadbackMismatches);
        Observe("First mismatch relative byte offset", result.FirstMismatchByteOffset, "bytes");
        if (result.ReadbackMismatches > 0) context.Warn("Readback mismatch observed. Check stopped; cause and physical component remain unconfirmed.");
    }

    private static MemoryPatternCheck CheckOwnedBuffer(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var buffer = new byte[BufferBytes];
        try { return MemoryPatternAlgorithm.Check(MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan()), Passes, token); }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }
}

public static class MemoryPatternAlgorithm
{
    // The injected readback transform is used only by deterministic fault fixtures, never registered in production.
    public static MemoryPatternCheck Check(Span<ulong> memory, int passes, CancellationToken token,
        Func<int, ulong, ulong>? syntheticReadback = null)
    {
        if (memory.IsEmpty || passes is < 1 or > 2) throw new ArgumentException("Invalid owned-memory check scope.");
        ulong[] patterns = [0, ulong.MaxValue, 0xAAAAAAAAAAAAAAAA, 0x5555555555555555,
            0x0101010101010101, 0x8080808080808080, 0, ulong.MaxValue];
        long compared = 0;
        int completedPatterns = 0, completedPasses = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            for (int pattern = 0; pattern < patterns.Length; pattern++)
            {
                ulong Expected(int index) => patterns[pattern] ^ (pattern >= 6 ? unchecked((ulong)index * 0x9E3779B97F4A7C15) : 0);
                for (int i = 0; i < memory.Length; i++)
                {
                    if ((i & 8191) == 0) token.ThrowIfCancellationRequested();
                    memory[i] = Expected(i);
                }
                for (int i = 0; i < memory.Length; i++)
                {
                    if ((i & 8191) == 0) token.ThrowIfCancellationRequested();
                    ulong actual = Volatile.Read(ref memory[i]);
                    if (syntheticReadback is not null) actual = syntheticReadback(i, actual);
                    compared += sizeof(ulong);
                    if (actual != Expected(i)) return new(memory.Length * (long)sizeof(ulong), compared,
                        completedPasses, completedPatterns, 1, i * (long)sizeof(ulong));
                }
                completedPatterns++;
            }
            completedPasses++;
        }
        return new(memory.Length * (long)sizeof(ulong), compared, completedPasses, completedPatterns, 0, null);
    }
}
