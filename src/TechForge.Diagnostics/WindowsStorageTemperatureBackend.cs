using System.Management;

namespace TechForge.Diagnostics;

public sealed record StorageTemperature(string SessionKey, double? Celsius, MeasurementAvailability Availability, string? Reason);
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
                foreach (var value in values.Take(16))
                {
                    if (!owner._identities.TryGetValue(value.SessionKey, out var identity))
                    {
                        if (owner._identities.Count >= 128) throw new InvalidOperationException("Storage identity limit.");
                        owner._identities[value.SessionKey] = identity = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
                    }
                    nodes.Add(new(identity.Node, null, "Storage", "Unità storage · provider Windows #" + (nodes.Count + 1)));
                    sensors.Add(ToolExecutionContext.Normalize(new(identity.Sensor, identity.Node, "Storage", "Temperature", "Temperatura storage riportata", "°C",
                        value.Celsius, value.Availability, DateTimeOffset.UtcNow, owner.Source, ValueOrigin.Reported, EvidenceQuality.ProviderReported, value.Reason)));
                }
                if (nodes.Count == 0) throw new SensorBackendUnavailableException("Il provider Windows non espone contatori di temperatura storage; nessun accesso SMART diretto.");
                return new(nodes, sensors, ["Temperatura riportata dal provider Windows; identità locali non correlate automaticamente all'inventario. Nessun log SMART o stato di salute raccolto."]);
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

public sealed class WindowsStorageTemperatureApi : IStorageTemperatureApi
{
    public Task<IReadOnlyList<StorageTemperature>> ReadAsync(CancellationToken cancellationToken) => Task.Run<IReadOnlyList<StorageTemperature>>(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        try
        {
        using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\Microsoft\Windows\Storage"),
            new ObjectQuery("SELECT DeviceId,Temperature FROM MSFT_StorageReliabilityCounter"),
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = false, BlockSize = 1 });
        using var values = searcher.Get();
        var result = new List<StorageTemperature>();
        foreach (ManagementObject value in values)
        {
            using (value)
            {
                cancellationToken.ThrowIfCancellationRequested(); if (result.Count >= 16) break;
                // Internal DeviceId associates samples; never return it or collect serials/unique IDs.
                string? key = value["DeviceId"]?.ToString();
                if (string.IsNullOrEmpty(key)) continue;
                double? temperature = value["Temperature"] is object raw ? Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture) : null;
                result.Add(new(key, temperature, temperature is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                    temperature is null ? "Il provider Windows non ha fornito la temperatura." : null));
            }
        }
        return result;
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
}
