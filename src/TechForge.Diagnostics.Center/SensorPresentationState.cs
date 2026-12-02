namespace TechForge.Diagnostics.Center;

/// <summary>Session-only presentation cache. Raw execution results and provider identities remain distinct.</summary>
public sealed class SensorPresentationState
{
    private readonly Dictionary<string, (SensorReading Reading, Guid ExecutionId)> _readings = [];
    private readonly Dictionary<string, HardwareNode> _hardware = [];
    public IReadOnlyList<SensorReading> Readings => _readings.Values.Select(x => x.Reading).ToArray();
    public IReadOnlyList<HardwareNode> Hardware => _hardware.Values.ToArray();
    public Guid? SourceExecution(string sensorId) => _readings.TryGetValue(sensorId, out var value) ? value.ExecutionId : null;
    public void Observe(DiagnosticResult result)
    {
        if (!result.ToolId.StartsWith("hardware.sensors.", StringComparison.Ordinal)) return;
        foreach (var node in result.Hardware) _hardware[node.Id] = node;
        foreach (var reading in result.Sensors)
            if (!_readings.TryGetValue(reading.Id, out var previous) || reading.Timestamp >= previous.Reading.Timestamp) _readings[reading.Id] = (reading, result.ExecutionId);
    }
}
