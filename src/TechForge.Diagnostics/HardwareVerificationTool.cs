using System.Text.Json;
using TechForge.Core;

namespace TechForge.Diagnostics;

public sealed class HardwareVerificationTool(bool memory,
    Func<VerificationWorkerRequest, IProgress<VerificationSnapshot>?, CancellationToken, Task<VerificationSnapshot>>? execute = null) : IDiagnosticTool
{
    public ToolDescriptor Descriptor => new(memory ? "memory.verify.suite" : "cpu.verify.suite", 1,
        memory ? "Suite memoria estesa" : "Verifica CPU a risultati noti",
        "Exact locally reviewed resource test in a disposable application-owned Windows worker. No other-process memory access, user-file writes, kernel driver or reboot.",
        JsonDocument.Parse(memory ? MemoryVerificationPlan.Schema : CpuVerificationPlan.Schema).RootElement.Clone(),
        "DiagnosticResult/v1", "Windows x64", "Current user; physical pages additionally require an already assigned SeLockMemoryPrivilege",
        "Explicit configured suite; locked physical allocation never falls back to virtual memory", SideEffect.ResourceIntensiveOperation,
        "One-use exact local plan approval. Excluded from AI execution and investigations.", 28830,
        "Cooperative stop followed by verified owned-worker termination; Windows job kills worker on parent exit", 16, 16384);
    public ToolParameters Validate(JsonElement input) => DiagnosticInputs.Validate(DiagnosticJson.Element(new { }), true, false) with
    {
        MemoryVerification = memory ? MemoryVerificationPlan.Read(input) : null,
        CpuVerification = memory ? null : CpuVerificationPlan.Read(input), OutputBudgetBytes = 16384
    };
    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken token)
    {
        context.AddSource("TechForge isolated verification worker/v1; Windows-owned memory APIs / known computational vectors");
        context.Limit(memory ? "Only allocated process pages. PhysicalPages uses nonpaged AWE pages; virtual mode can page. OS/reserved RAM and DIMM location are not certified." :
            "Known SHA-256, integer, FP64 matrix and SIMD results only. CPU load is not complete instruction, GPU, VRAM or PSU coverage; thermal protection is not guaranteed.");
        if (memory) context.Limit("CPU-cache bypass, individual DRAM cells/rows, ECC injection and complete memory-controller coverage are not established by this suite.");
        var request = new VerificationWorkerRequest(context.ExecutionId, parameters.MemoryVerification, parameters.CpuVerification);
        var result = await (execute ?? VerificationWorkerHost.RunAsync)(request, new Inline(snapshot => context.SetVerification(snapshot, true)), token);
        VerificationWorkerHost.Validate(request, result);
        context.SetVerification(result, false);
        if (result.Mismatches > 0) context.Warn("Readback/computation mismatch observed; physical cause remains unconfirmed.");
        if (result.State == "TimedOut") throw new TimeoutException("Verification deadline reached; worker exit awaited.");
        if (result.State == "Cancelled") throw new OperationCanceledException(token);
        if (result.State != "Completed") throw new InvalidOperationException("Verification unavailable or incomplete: " + result.UnavailableReason);
    }
    private sealed class Inline(Action<VerificationSnapshot> report) : IProgress<VerificationSnapshot>
    { public void Report(VerificationSnapshot value) => report(value); }
}
