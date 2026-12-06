namespace TechForge.Diagnostics;

/// <summary>One approved acquisition session with bounded rolling history, never a sequence of automatic retries.</summary>
public sealed class LiveSensorsTool(IHardwareSensorBackend backend) : IDiagnosticTool
{
    public const string Id = "hardware.sensors.live";
    public ToolDescriptor Descriptor => new(Id, 1, "Monitoraggio continuo", "Read-only sensors until explicit stop, cancellation, backend failure or host shutdown; rolling history only.",
        DiagnosticInputs.Schema(false, false, live: true), "DiagnosticResult/v1", "Windows x64",
        "Standard or explicitly approved Advanced Sensors; Professional blocked", "Configured read-only backends only",
        SideEffect.ContinuousMonitoring, "Single-use exact local approval for this session; no replay or automatic restart", 0,
        "Cancellation releases the sensor session before returning; no service or background agent", 2048, 2097152);

    public ToolParameters Validate(System.Text.Json.JsonElement input)
    {
        var parameters = DiagnosticInputs.Validate(input, false, false, live: true);
        if (parameters.AccessProfile == HardwareAccessProfile.Professional ||
            parameters.AccessProfile != HardwareAccessProfile.Standard && backend is not IProfiledHardwareSensorBackend)
            throw new ArgumentException("Requested sensor profile is unavailable.");
        return parameters;
    }

    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken token)
    {
        context.AddSource(backend.Source);
        context.Limit("Continuous session; last 300 points per sensor retained. Summary statistics cover this acquisition only.");
        await using var session = backend is IProfiledHardwareSensorBackend profiled
            ? await profiled.OpenAsync(parameters, token).ConfigureAwait(false)
            : await backend.OpenAsync(token).ConfigureAwait(false);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            context.AddSnapshot(await session.ReadAsync(token).ConfigureAwait(false), statistics: true);
            await Task.Delay(parameters.IntervalMilliseconds, token).ConfigureAwait(false);
        }
    }
}
