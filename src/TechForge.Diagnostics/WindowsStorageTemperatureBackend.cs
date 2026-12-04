using System.Management;

namespace TechForge.Diagnostics;

public sealed record StorageTemperature(string SessionKey, double? Celsius, MeasurementAvailability Availability, string? Reason, string? ComponentId = null);
public interface IStorageTemperatureApi { Task<IReadOnlyList<StorageTemperature>> ReadAsync(CancellationToken cancellationToken); }

public sealed class WindowsStorageTemperatureBackend(IStorageTemperatureApi api) : IHardwareSensorBackend
{
    private readonly IStorageTemperatureApi _api = api;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (string Node, string Sensor)> _identities = [];
    public string Source => "Windows MSFT_StorageReliabilityCounter.Temperature";
    public async Task<IHardwareSensorSession> OpenAsync(CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Storage temperature session is busy.");
        return new Session(this);
    }
    private sealed class Session(WindowsStorageTemperatureBackend owner) : IHardwareSensorSession
    {
        private readonly SemaphoreSlim _reads = new(1, 1);
        private bool _disposed;
        public async Task<SensorSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            await _reads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var values = await owner._api.ReadAsync(cancellationToken).ConfigureAwait(false);
                var nodes = new List<HardwareNode>(); var sensors = new List<SensorReading>();
                foreach (var value in values.Take(16).GroupBy(v => v.SessionKey).Where(g => g.Count() == 1).Select(g => g.Single()))
                {
                    if (!owner._identities.TryGetValue(value.SessionKey, out var identity))
                    {
                        if (owner._identities.Count >= 128) throw new InvalidOperationException("Storage identity limit.");
                        owner._identities[value.SessionKey] = identity = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
                    }
                    string hardwareId = value.ComponentId ?? identity.Node;
                    nodes.Add(new(hardwareId, null, "Storage", "Unità storage · provider Windows #" + (nodes.Count + 1)));
                    sensors.Add(ToolExecutionContext.Normalize(new(identity.Sensor, hardwareId, "Storage", "Temperature", "Temperatura storage riportata", "°C",
                        value.Celsius, value.Availability, DateTimeOffset.UtcNow, owner.Source, ValueOrigin.Reported, EvidenceQuality.ProviderReported, value.Reason)));
                }
                if (nodes.Count == 0) throw new SensorBackendUnavailableException("Il provider Windows non espone contatori di temperatura storage; nessun accesso SMART diretto.");
                return new(nodes, sensors, ["Temperatura riportata dal provider Windows; associazione all'inventario solo con identità e relazione Windows univoche. Nessun log SMART o stato di salute raccolto."]);
            }
            finally { _reads.Release(); }
        }
        public async ValueTask DisposeAsync()
        {
            await _reads.WaitAsync().ConfigureAwait(false);
            try { if (_disposed) return; _disposed = true; owner._gate.Release(); }
            finally { _reads.Release(); }
        }
    }
}

public sealed class WindowsStorageTemperatureApi(StorageWorkspace? storage = null) : IStorageTemperatureApi
{
    public Task<IReadOnlyList<StorageTemperature>> ReadAsync(CancellationToken cancellationToken) => Task.Run<IReadOnlyList<StorageTemperature>>(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        try
        {
            var targets = storage?.ThermalTargets ?? [];
            var before = targets.Length == 0 ? null : Associations(targets, cancellationToken);
            var readings = new List<(string Key, double? Temperature)>();
            using (var rows = WindowsStorageDiscovery.Query("SELECT ObjectId,Temperature FROM MSFT_StorageReliabilityCounter"))
                foreach (ManagementObject row in rows)
                {
                    using (row)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (readings.Count == 16) break;
                        string key = WindowsStorageDiscovery.Key(row.Path.Path);
                        if (key.Length == 0) continue;
                        double? temperature = row["Temperature"] is object raw
                            ? Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture) : null;
                        readings.Add((key, temperature));
                    }
                }

            var after = before?.Count > 0 ? Associations(targets, cancellationToken) : null;
            var sameInventory = ReferenceEquals(targets, storage?.ThermalTargets);
            return readings.Select(reading =>
            {
                string? componentId = null;
                if (sameInventory && before is not null && after is not null &&
                    before.TryGetValue(reading.Key, out var first) && after.TryGetValue(reading.Key, out var last) && first == last)
                    componentId = first;
                return new StorageTemperature(reading.Key + "|" + componentId, reading.Temperature,
                    reading.Temperature is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                    reading.Temperature is null ? "Il provider Windows non ha fornito la temperatura." : null, componentId);
            }).ToArray();
        }
        catch (ManagementException ex)
        {
            throw new SensorBackendUnavailableException(ex.ErrorCode switch
            {
                ManagementStatus.AccessDenied => "Il provider Windows ha negato l'accesso alla temperatura storage; nessuna elevazione.",
                ManagementStatus.InvalidClass => "La classe Windows MSFT_StorageReliabilityCounter non è disponibile su questo sistema.",
                ManagementStatus.NotSupported => "Il provider Windows non supporta l'enumerazione dei contatori temperatura; nessun accesso SMART diretto alternativo.",
                _ => "Lettura temperatura dal provider Windows non riuscita (" + ex.ErrorCode + "); nessun trasporto alternativo."
            });
        }
    }, cancellationToken);

    private static Dictionary<string, string>? Associations(DiscoveredStorageDisk[] targets, CancellationToken token)
    {
        try { return WindowsStorageDiscovery.ThermalAssociations(targets, token); }
        catch (ManagementException) { return null; }
    }
}
