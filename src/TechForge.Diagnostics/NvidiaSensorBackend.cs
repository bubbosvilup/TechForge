namespace TechForge.Diagnostics;

public sealed record VendorSensorValue(string Key, string Type, string Label, string? Unit, double? Value,
    MeasurementAvailability Availability, string? Reason, ValueOrigin Origin = ValueOrigin.Measured);
public sealed record NvidiaDeviceSample(int Index, string Name, IReadOnlyList<VendorSensorValue> Sensors);
public interface INvidiaTelemetrySession : IDisposable { IReadOnlyList<NvidiaDeviceSample> Read(CancellationToken cancellationToken); }
public interface INvidiaTelemetryFactory { INvidiaTelemetrySession Open(); }

public sealed class NvidiaSensorBackend(INvidiaTelemetryFactory factory) : IHardwareSensorBackend
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _ids = [];
    public string Source => "NVIDIA NVML documented queries/D02";
    public async Task<IHardwareSensorSession> OpenAsync(CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("NVIDIA session is busy.");
        try
        {
            var native = await Task.Run(factory.Open, cancellationToken).ConfigureAwait(false);
            return new Session(this, native);
        }
        catch { _gate.Release(); throw; }
    }
    private string Id(string key)
    {
        if (!_ids.TryGetValue(key, out var value))
        {
            if (_ids.Count >= 2048) throw new InvalidOperationException("NVIDIA identity limit reached.");
            _ids.Add(key, value = Guid.NewGuid().ToString());
        }
        return value;
    }
    private sealed class Session(NvidiaSensorBackend owner, INvidiaTelemetrySession native) : IHardwareSensorSession
    {
        private readonly SemaphoreSlim _reads = new(1, 1);
        private bool _disposed;
        public async Task<SensorSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            await _reads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var devices = await Task.Run(() => native.Read(cancellationToken), cancellationToken).ConfigureAwait(false);
                var nodes = new List<HardwareNode>(); var readings = new List<SensorReading>();
                foreach (var device in devices.Take(4))
                {
                    var key = device.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string root = owner.Id("gpu:" + key), group = owner.Id("gpu.sensors:" + key);
                    nodes.Add(new(root, null, "Gpu", ToolExecutionContext.Text(device.Name)));
                    nodes.Add(new(group, root, "Gpu", "Sensori NVIDIA"));
                    foreach (var metric in device.Sensors.Take(24))
                        readings.Add(ToolExecutionContext.Normalize(new(owner.Id(key + ":" + metric.Key), group, "Gpu", metric.Type,
                            metric.Label, metric.Unit, metric.Value, metric.Availability, DateTimeOffset.UtcNow, owner.Source + "/" + metric.Key,
                            metric.Origin, metric.Origin == ValueOrigin.Reported ? EvidenceQuality.ProviderReported : EvidenceQuality.DirectMeasurement, metric.Reason)));
                }
                if (nodes.Count == 0) throw new SensorBackendUnavailableException("NVML non espone GPU supportate. Nessun altro trasporto viene tentato.");
                return new(nodes, readings,
                    ["NVML può risvegliare la GPU e cambiare lo stato energetico osservato. Supporto GeForce/RTX limitato e dipendente dal driver.",
                     "Ventola: RPM desiderati riportati dal driver, non prova della rotazione fisica. Hotspot e tensioni GPU non disponibili in questo adapter.",
                     "Identità locali basate sull'enumerazione NVML; non correlare automaticamente GPU identiche dopo riordino/hotplug. Nessun seriale o UUID raccolto."]);
            }
            finally { _reads.Release(); }
        }
        public async ValueTask DisposeAsync()
        {
            await _reads.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_disposed) return; _disposed = true;
                try { await Task.Run(native.Dispose).ConfigureAwait(false); }
                finally { owner._gate.Release(); }
            }
            finally { _reads.Release(); }
        }
    }
}
