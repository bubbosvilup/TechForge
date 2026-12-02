namespace TechForge.Diagnostics;

public sealed class InventoryTool(IHardwareInventory inventory) : IDiagnosticTool
{
    public ToolDescriptor Descriptor { get; } = new("hardware.inventory", 1, "Inventario hardware", "Read-only Windows hardware inventory; excludes serial numbers.",
        DiagnosticInputs.Schema(true, false), "DiagnosticResult/v1", "Windows x64", "Standard user; individual queries may be denied.",
        "Available on Windows x64", SideEffect.PassiveObservation, "Explicit collect action", 30,
        "Cooperative between bounded Windows queries; native calls cannot be forcibly interrupted.", 2048, 1048576);
    public ToolParameters Validate(System.Text.Json.JsonElement input) => DiagnosticInputs.Validate(input, true, false);
    public Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken cancellationToken) =>
        inventory.CollectAsync(context.AddHardware, context.AddObservation, context.Limit, cancellationToken);
}

public sealed class SensorsTool(IHardwareSensorBackend backend, bool monitor) : IDiagnosticTool
{
    public ToolDescriptor Descriptor => new(monitor ? "hardware.sensors.monitor" : "hardware.sensors.snapshot", 1,
        monitor ? "Monitoraggio sensori" : "Snapshot sensori", "Read actual sensors through the configured backend; no generated load or controls.",
        DiagnosticInputs.Schema(false, monitor), "DiagnosticResult/v1", "Windows x64",
        "Standard: documented Windows reads. Advanced: explicit local authorization and trusted NVIDIA driver. Professional: blocked pending validation.", "Per-backend capabilities; catalog never probes hardware",
        monitor ? SideEffect.BoundedMonitoring : SideEffect.PassiveObservation,
        monitor ? "Single-use exact-request local approval, expires after two minutes" : "Explicit collect action; nonstandard profile requires an exact-request local grant",
        monitor ? 310 : 15, "Cooperative reads; cancellation releases the session before returning.", 2048, 2097152,
        BackendCapabilities: (backend as IProfiledHardwareSensorBackend)?.Describe(HardwareAccessProfile.Standard));
    public ToolParameters Validate(System.Text.Json.JsonElement input)
    {
        var parameters = DiagnosticInputs.Validate(input, false, monitor);
        if (parameters.AccessProfile == HardwareAccessProfile.Professional)
            throw new ArgumentException("Professional access is blocked: no low-level backend has a validated read-only path and trusted compatible component policy.");
        if (parameters.AccessProfile != HardwareAccessProfile.Standard && backend is not IProfiledHardwareSensorBackend)
            throw new ArgumentException("The configured backend has no reviewed nonstandard profile.");
        return parameters;
    }
    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken cancellationToken)
    {
        context.AddSource(backend.Source);
        await using var session = backend is IProfiledHardwareSensorBackend profiled
            ? await profiled.OpenAsync(parameters, cancellationToken).ConfigureAwait(false)
            : await backend.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var duration = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (monitor) duration.CancelAfter(TimeSpan.FromSeconds(parameters.DurationSeconds));
        try
        {
            for (int count = 0; count < (monitor ? parameters.MaxSamples : 1); count++)
            {
                duration.Token.ThrowIfCancellationRequested();
                context.AddSnapshot(await session.ReadAsync(duration.Token).ConfigureAwait(false), monitor);
                if (!monitor || count + 1 == parameters.MaxSamples) break;
                await Task.Delay(parameters.IntervalMilliseconds, duration.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && duration.IsCancellationRequested)
        { /* Reaching the explicitly requested duration is normal completion. */ }
    }
}

public static class ObservationAnalyzer
{
    public static IReadOnlyList<Finding> Analyze(IReadOnlyList<SensorReading> readings) => readings
        .Where(s => s.Availability != MeasurementAvailability.Available).Take(32)
        .Select(s => new Finding("sensor.evidence.unavailable", "Information", [s.Id], null, null,
            "The sensor has no usable measurement; no hardware fault is inferred.",
            ["No universal thermal threshold is applied."], [s.Type + " measurement"]))
        .Concat(readings.Where(s => s.Type == "Indicator" && s.Availability == MeasurementAvailability.Available && s.Value == 1 &&
                s.Source.StartsWith("NVIDIA NVML documented queries/D02/event.", StringComparison.Ordinal))
            .Select(s => new Finding("gpu.reported." + s.Source.Split('/')[^1], "Information", [s.Id], 1, 1,
                "The NVIDIA driver reports an active clock limitation event: " + s.Label,
                ["A reported clock limitation is not a hardware defect diagnosis; no temperature threshold or probability is inferred."],
                ["Workload and repair context; independent verification if a fault is suspected."])))
        .Take(32).ToArray();
}
