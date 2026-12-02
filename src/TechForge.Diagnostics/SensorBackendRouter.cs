namespace TechForge.Diagnostics;

public sealed record SensorBackendRegistration(BackendCapability Capability,
    IReadOnlyList<string> Categories, IHardwareSensorBackend? Backend);

/// <summary>Independent sessions; an optional failed backend never invalidates unrelated OS readings.</summary>
public sealed class SensorBackendRouter : IProfiledHardwareSensorBackend
{
    private readonly SensorBackendRegistration[] _registrations;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _capabilityLock = new();
    private readonly Dictionary<string, BackendCapability> _latest = [];
    private readonly Dictionary<string, string> _identityCategories = [];
    public SensorBackendRouter(IEnumerable<SensorBackendRegistration> registrations)
    {
        _registrations = registrations.ToArray();
        if (_registrations.Length > 16 || _registrations.Select(r => r.Capability.Id).Distinct().Count() != _registrations.Length)
            throw new ArgumentException("Duplicate or excessive backend registrations.");
    }
    public string Source => "TechForge sensor router/D02";
    public IReadOnlyList<BackendCapability> Describe(HardwareAccessProfile profile)
    {
        lock (_capabilityLock)
            return _registrations.Select(r => r.Backend is null ? r.Capability : profile < r.Capability.MinimumProfile
                ? r.Capability with { Availability = BackendAvailability.DisabledByProfile, Reason = "Questo gruppo richiede il profilo Sensori avanzati e una conferma locale." }
                : _latest.TryGetValue(r.Capability.Id, out var latest) && latest.Availability != BackendAvailability.DisabledByProfile ? latest : r.Capability).ToArray();
    }
    public Task<IHardwareSensorSession> OpenAsync(CancellationToken token) => OpenAsync(DiagnosticInputs.Validate(DiagnosticJson.Element(new { }), false, false), token);
    public async Task<IHardwareSensorSession> OpenAsync(ToolParameters parameters, CancellationToken cancellationToken)
    {
        if (parameters.AccessProfile == HardwareAccessProfile.Professional)
            throw new InvalidOperationException("Professional access is blocked; no validated low-level backend is registered.");
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Sensor router is busy.");
        var sessions = new List<(SensorBackendRegistration Registration, IHardwareSensorSession Session)>();
        var states = Describe(parameters.AccessProfile).ToDictionary(c => c.Id);
        try
        {
            HashSet<string>? selectedCategories = null;
            lock (_capabilityLock)
            {
                if (parameters.HardwareIds.Count > 0) selectedCategories = Resolve(parameters.HardwareIds);
                if (parameters.SensorIds.Count > 0)
                {
                    var sensorCategories = Resolve(parameters.SensorIds);
                    if (selectedCategories is null) selectedCategories = sensorCategories; else selectedCategories.IntersectWith(sensorCategories);
                }
                HashSet<string> Resolve(IReadOnlyList<string> ids) => ids.Select(id => _identityCategories.TryGetValue(id, out var category) ? category :
                    throw new SensorBackendUnavailableException("Selezione sensori/hardware scaduta o non raccolta: richiedere prima uno snapshot del profilo desiderato.")).ToHashSet();
            }
            foreach (var registration in _registrations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (registration.Backend is null || registration.Capability.MinimumProfile > parameters.AccessProfile) continue;
                if (parameters.HardwareCategory is not null && !registration.Categories.Contains(parameters.HardwareCategory) ||
                    selectedCategories is not null && !registration.Categories.Any(selectedCategories.Contains))
                { states[registration.Capability.Id] = registration.Capability with { Availability = BackendAvailability.DisabledByProfile, Reason = "Non richiesto dal filtro hardware di questa operazione." }; continue; }
                try
                {
                    sessions.Add((registration, await registration.Backend.OpenAsync(cancellationToken).ConfigureAwait(false)));
                    states[registration.Capability.Id] = registration.Capability with { Availability = BackendAvailability.NotProbed, Reason = "Sessione aperta; in attesa della prima lettura." };
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { states[registration.Capability.Id] = Failure(registration, ex); }
            }
            return new Session(this, sessions, states);
        }
        catch
        {
            try { foreach (var (_, session) in sessions) { try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* Continue releasing other sessions. */ } } }
            finally { _gate.Release(); }
            throw;
        }
    }
    private static BackendCapability Failure(SensorBackendRegistration registration, Exception exception) => registration.Capability with
    {
        Availability = BackendAvailability.Unavailable,
        Reason = exception is SensorBackendUnavailableException known ? ToolExecutionContext.Text(known.Message) :
            exception is UnauthorizedAccessException ? "Accesso negato; nessuna elevazione automatica." : "Gruppo non disponibile: " + exception.GetType().Name
    };
    private sealed class Session(SensorBackendRouter owner,
        List<(SensorBackendRegistration Registration, IHardwareSensorSession Session)> sessions,
        Dictionary<string, BackendCapability> states) : IHardwareSensorSession
    {
        private readonly SemaphoreSlim _reads = new(1, 1);
        private bool _disposed;
        public async Task<SensorSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            await _reads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var nodes = new List<HardwareNode>(); var sensors = new List<SensorReading>(); var limitations = new List<string>(); bool truncated = false;
                foreach (var item in sessions.ToArray())
                {
                    if (cancellationToken.IsCancellationRequested && nodes.Count > 0)
                    { limitations.Add("Raccolta interrotta: conservate le letture dei gruppi già completati."); break; }
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var result = await item.Session.ReadAsync(cancellationToken).ConfigureAwait(false);
                        truncated |= result.IsTruncated || result.Hardware.Count > 128 - nodes.Count || result.Sensors.Count > 128 - sensors.Count;
                        nodes.AddRange(result.Hardware.Take(128 - nodes.Count)); sensors.AddRange(result.Sensors.Take(128 - sensors.Count));
                        limitations.AddRange(result.Limitations.Take(8));
                        bool any = result.Sensors.Any(s => s.Availability == MeasurementAvailability.Available);
                        states[item.Registration.Capability.Id] = item.Registration.Capability with
                        {
                            Availability = any ? result.Sensors.Any(s => s.Availability != MeasurementAvailability.Available) ? BackendAvailability.PartiallyAvailable : BackendAvailability.Available : BackendAvailability.Unavailable,
                            Reason = any ? "Letture ricevute; ogni campo mantiene il proprio stato di disponibilità." : "Nessuna lettura utilizzabile; vedere i motivi dei singoli sensori."
                        };
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && nodes.Count > 0)
                    { limitations.Add("Raccolta interrotta: conservate le letture dei gruppi già completati."); break; }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        states[item.Registration.Capability.Id] = Failure(item.Registration, ex);
                        sessions.Remove(item); // Never automatically reopen/retry a failed native backend.
                        try { await item.Session.DisposeAsync().ConfigureAwait(false); }
                        catch { limitations.Add("Errore durante il rilascio del gruppo " + item.Registration.Capability.DisplayName); }
                    }
                }
                lock (owner._capabilityLock)
                {
                    foreach (var state in states.Values) owner._latest[state.Id] = state;
                    if (owner._identityCategories.Count > 4096) owner._identityCategories.Clear();
                    foreach (var node in nodes) owner._identityCategories[node.Id] = node.Category;
                    foreach (var sensor in sensors) owner._identityCategories[sensor.Id] = sensor.Category;
                }
                return new(nodes, sensors, limitations.Take(24).ToArray(), states.Values.ToArray(), truncated);
            }
            finally { _reads.Release(); }
        }
        public async ValueTask DisposeAsync()
        {
            await _reads.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_disposed) return; _disposed = true;
                Exception? failure = null;
                try
                {
                    foreach (var (_, session) in sessions)
                        try { await session.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { failure ??= ex; }
                }
                finally { owner._gate.Release(); }
                if (failure is not null) throw new InvalidOperationException("One or more backend sessions could not be released.", failure);
            }
            finally { _reads.Release(); }
        }
    }
}

public sealed class SensorBackendUnavailableException(string reason) : Exception(reason);

public static class HardwareBackendCatalog
{
    public static IReadOnlyList<SensorBackendRegistration> Create(IHardwareSensorBackend windows, IHardwareSensorBackend storage, IHardwareSensorBackend nvidia) =>
    [
        new(new("windows.system", "Processore e memoria Windows", HardwareAccessProfile.Standard,
            ["Cpu utilization", "OS-reported logical processor frequency", "Physical memory usage"], "Standard user", "Windows built-in components only",
            BackendAvailability.NotProbed, "Non ancora raccolto; nessun accesso all'avvio.", "GetSystemTimes; CallNtPowerInformation(ProcessorInformation); GlobalMemoryStatusEx"), ["Cpu", "Memory"], windows),
        new(new("windows.storage.temperature", "Temperature storage Windows", HardwareAccessProfile.Standard,
            ["Storage temperature when exposed by the Windows provider"], "Standard user; provider may deny individual queries", "Existing Windows storage provider only",
            BackendAvailability.NotProbed, "Supporto da verificare soltanto con una raccolta esplicita.", "MSFT_StorageReliabilityCounter.Temperature"), ["Storage"], storage),
        new(new("nvidia.nvml", "Sensori GPU NVIDIA", HardwareAccessProfile.AdvancedSensors,
            ["GPU temperature", "GPU/memory utilization", "Graphics/memory clocks", "GPU power", "Framebuffer memory", "Fan intended RPM", "PCIe generation/width", "Explicit thermal/power event flags"],
            "Standard user; some driver queries may deny access", "Already installed NVIDIA driver and NVIDIA-signed System32/nvml.dll; no installation",
            BackendAvailability.NotProbed, "Richiede conferma locale; presenza, firma e API verificate solo durante l'operazione.", "NVIDIA NVML documented read-only queries"), ["Gpu"], nvidia),
        new(new("lhm.memory.spd", "Memoria SPD di basso livello", HardwareAccessProfile.Professional, ["DIMM temperatures", "SPD bus access"], "Elevated and separate exact-operation authorization would be required", "RAMSPDToolkit may load a driver",
            BackendAvailability.Blocked, "Bloccato: MemoryGroup 0.9.6 chiama DriverManager.LoadDriver e accede al bus SPD.", "LHM/0.9.6 MemoryGroup"), ["Memory"], null),
        new(new("lhm.cpu", "Sensori termici ed elettrici CPU", HardwareAccessProfile.Professional, ["Package/core temperature", "Package power", "Voltage"], "Separate trusted-component and machine-specific validation required", "PawnIO modules and low-level access",
            BackendAvailability.Blocked, "Bloccato: fiducia, compatibilità e comportamento dei moduli kernel non validati per questo profilo.", "LHM/0.9.6 CpuGroup; IntelCpu; Amd17Cpu"), ["Cpu"], null),
        new(new("lhm.motherboard", "Sensori scheda madre e ventole", HardwareAccessProfile.Professional, ["Board temperature", "Fan RPM", "Voltage"], "Separate board-specific validation required", "SuperIO/EC/SMBus and PawnIO paths",
            BackendAvailability.Blocked, "Bloccato: accessi SuperIO/EC/SMBus non validati come sola lettura.", "LHM/0.9.6 MotherboardGroup"), ["Motherboard"], null),
        new(new("lhm.gpu.other", "Altre GPU e hotspot", HardwareAccessProfile.AdvancedSensors, ["AMD/Intel telemetry", "GPU hotspot"], "Vendor and device-specific validation required", "LHM combined vendor/control paths are not enabled",
            BackendAvailability.Blocked, "Non implementato: percorsi AMD/Intel e hotspot non revisionati; nessuna stima da temperatura GPU.", "LHM/0.9.6 NvidiaGroup; AmdGpuGroup; IntelGpuGroup"), ["Gpu"], null),
        new(new("lhm.storage", "Accesso diretto storage", HardwareAccessProfile.Professional, ["Direct storage temperature"], "Separate storage transport validation required", "DiskInfoToolkit direct device transports",
            BackendAvailability.Blocked, "Bloccato: letture dirette e identificativi storage fuori ambito; usare il contatore temperatura Windows se disponibile.", "LHM/0.9.6 StorageGroup"), ["Storage"], null)
    ];
}
