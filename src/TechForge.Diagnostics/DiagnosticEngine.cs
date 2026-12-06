using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TechForge.Diagnostics;

public sealed class MonitoringApproval
{
    internal Guid Token { get; }
    internal MonitoringApproval(Guid token) => Token = token;
}

public sealed class DiagnosticEngine(DiagnosticToolRegistry registry, IExecutionEnvironment environment)
{
    private readonly SemaphoreSlim _execution = new(1, 1);
    private readonly object _approvalLock = new();
    private readonly Dictionary<Guid, (string Binding, DateTimeOffset Expires)> _approvals = [];
    public DiagnosticToolRegistry Registry => registry;

    // Trusted local host only: never expose this method as an AI tool or accept approval in tool JSON.
    public MonitoringApproval ApproveMonitoring(string toolId, JsonElement input)
    {
        var tool = registry.Get(toolId);
        if (tool.Descriptor.SideEffect is not (SideEffect.BoundedMonitoring or SideEffect.ContinuousMonitoring)) throw new ArgumentException("Not monitoring.");
        return ApproveSensorAccess(toolId, input);
    }

    // A nonstandard snapshot also needs a concrete local approval. This method never probes hardware.
    public MonitoringApproval ApproveSensorAccess(string toolId, JsonElement input)
        => ApproveOperation(toolId, input);

    public MonitoringApproval ApproveOperation(string toolId, JsonElement input)
    {
        var tool = registry.Get(toolId);
        var parameters = tool.Validate(input);
        if (!parameters.DirectProtocol && parameters.AccessProfile == HardwareAccessProfile.Standard && tool.Descriptor.SideEffect is not (SideEffect.BoundedMonitoring or SideEffect.ContinuousMonitoring) && tool is not BenchmarkTool { IsExecution: true } && tool is not MemoryPatternTool && tool is not HardwareVerificationTool)
            throw new ArgumentException("This operation does not require an access grant.");
        var token = Guid.NewGuid();
        lock (_approvalLock)
        {
            foreach (var expired in _approvals.Where(p => p.Value.Expires < DateTimeOffset.UtcNow).Select(p => p.Key).ToArray()) _approvals.Remove(expired);
            if (_approvals.Count >= 32) throw new InvalidOperationException("Too many pending approvals.");
            _approvals.Add(token, (Binding(toolId, parameters), DateTimeOffset.UtcNow.AddMinutes(2)));
        }
        return new(token);
    }

    public async Task<DiagnosticResult> ExecuteAsync(string toolId, JsonElement input,
        MonitoringApproval? approval = null, IProgress<DiagnosticResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.UtcNow;
        var executionId = Guid.NewGuid();
        IDiagnosticTool tool;
        ToolParameters parameters;
        try { tool = registry.Get(toolId); parameters = tool.Validate(input); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException)
        { return Rejected(toolId, executionId, started, "Invalid request: " + ex.Message); }
        if (!environment.IsSupported) return Rejected(toolId, executionId, started, "Unsupported platform; Windows x64 is required.");
        if (tool.Descriptor.RequiredPrivilege == PrivilegeCategory.Elevated && environment.EffectivePrivilege != PrivilegeCategory.Elevated)
            return Rejected(toolId, executionId, started, "Required privilege is unavailable; automatic elevation is prohibited.");
        if (tool.Descriptor.SideEffect is not (SideEffect.PassiveObservation or SideEffect.BoundedMonitoring or SideEffect.ContinuousMonitoring) && tool is not BenchmarkTool { IsExecution: true } && tool is not MemoryPatternTool && tool is not HardwareVerificationTool)
            return Rejected(toolId, executionId, started, "Operation is outside D01 safety policy.");
        if (!await _execution.WaitAsync(0, CancellationToken.None)) return Rejected(toolId, executionId, started, "Another diagnostic execution is active.");
        try
        {
            if (parameters.DirectProtocol || tool.Descriptor.SideEffect is SideEffect.BoundedMonitoring or SideEffect.ContinuousMonitoring || parameters.AccessProfile != HardwareAccessProfile.Standard || tool is BenchmarkTool { IsExecution: true } || tool is MemoryPatternTool || tool is HardwareVerificationTool)
            {
                lock (_approvalLock)
                {
                    if (approval is null || !_approvals.Remove(approval.Token, out var grant) ||
                        grant.Expires < DateTimeOffset.UtcNow || grant.Binding != Binding(toolId, parameters))
                        return Rejected(toolId, executionId, started, "Exact-operation local approval is required.");
                }
            }
            using var timeout = new CancellationTokenSource(tool.Descriptor.SideEffect == SideEffect.ContinuousMonitoring
                ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(tool.Descriptor.TimeoutSeconds));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            var context = new ToolExecutionContext(tool.Descriptor, parameters, executionId, started, environment.EffectivePrivilege, progress);
            var state = CompletionState.Completed;
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                await tool.ExecuteAsync(context, parameters, linked.Token).ConfigureAwait(false);
                linked.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            { state = cancellationToken.IsCancellationRequested ? CompletionState.Cancelled : CompletionState.TimedOut; }
            catch (OutputBudgetException) { state = CompletionState.Partial; context.Warn("Output budget reached; acquisition stopped."); }
            catch (TimeoutException) { state = CompletionState.TimedOut; context.Error("Backend deadline exceeded; owned operation cleanup awaited."); }
            catch (SensorBackendUnavailableException ex)
            { state = context.HasEvidence ? CompletionState.Partial : CompletionState.Failed; context.Error(ex.Message); }
            catch (Exception ex)
            {
                state = context.HasEvidence ? CompletionState.Partial : CompletionState.Failed;
                // Provider messages may contain identifiers or paths: retain type, not arbitrary provider text.
                context.Error("Backend failure: " + ex.GetType().Name);
            }
            return context.Result(state);
        }
        finally { _execution.Release(); }
    }

    private static string Binding(string id, ToolParameters parameters) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(id + JsonSerializer.Serialize(parameters, DiagnosticJson.Options))));

    private DiagnosticResult Rejected(string id, Guid executionId, DateTimeOffset started, string error) =>
        new(id.Length <= 128 ? id : "invalid", 1, executionId, DiagnosticJson.Element(new { }), started, DateTimeOffset.UtcNow,
            CompletionState.Rejected, environment.EffectivePrivilege, [], [], [], [], [], [], [], [ToolExecutionContext.Text(error)], []);
}

public sealed class OutputBudgetException : Exception;

public sealed class ToolExecutionContext
{
    private readonly ToolDescriptor _descriptor;
    private readonly ToolParameters _parameters;
    private readonly Guid _id;
    private readonly DateTimeOffset _started;
    private readonly PrivilegeCategory _privilege;
    private readonly IProgress<DiagnosticResult>? _progress;
    private readonly List<HardwareNode> _hardware = [];
    private readonly List<Observation> _observations = [];
    private readonly List<string> _limitations = [];
    private readonly List<string> _errors = [];
    private readonly List<string> _warnings = [];
    private readonly HashSet<string> _sources = [];
    private IReadOnlyList<BackendCapability>? _capabilities;
    private StorageReport? _storage;
    private BenchmarkOutput? _benchmark;
    private TechForge.Core.VerificationSnapshot? _verification;
    public void SetVerification(TechForge.Core.VerificationSnapshot value, bool publish)
    { _verification = value; if (publish) _progress?.Report(Result(CompletionState.Partial)); }
    public void SetBenchmark(BenchmarkOutput output) { _benchmark = output; AddSource("TechForge Benchmark/D04; Microsoft DiskSpd 2.3 typed adapter"); }
    public void PublishBenchmarkProgress() => _progress?.Report(Result(CompletionState.Partial));
    public Guid ExecutionId => _id;
    public void SetStorage(StorageReport report)
    {
        _storage = report;
        AddSource("TechForge Storage/D03; Windows reported data; protocol sources specified per field");
    }
    private readonly Dictionary<string, Series> _series = [];
    private List<SensorReading> _sensors = [];
    private int _sampleCount;
    private bool _truncated;
    internal ToolExecutionContext(ToolDescriptor descriptor, ToolParameters parameters, Guid id, DateTimeOffset started,
        PrivilegeCategory privilege, IProgress<DiagnosticResult>? progress)
    { _descriptor = descriptor; _parameters = parameters; _id = id; _started = started; _privilege = privilege; _progress = progress; }
    public bool HasEvidence => _observations.Count > 0 || _sensors.Count > 0 || _storage is not null || _benchmark is not null || _verification is not null;
    public void AddSource(string source) { if (_sources.Count < 32) _sources.Add(Text(source)); }
    public static string Text(string? text) => text is null ? "" : new string(text.Take(256).Where(c => !char.IsControl(c)).ToArray());
    public void AddHardware(HardwareNode node)
    {
        if (_hardware.Any(h => h.Id == node.Id)) return;
        if (_hardware.Count >= 128) { _truncated = true; return; }
        _hardware.Add(node with { Label = Text(node.Label), Category = Text(node.Category) });
    }
    public void AddObservation(Observation observation)
    {
        if (_observations.Count >= _descriptor.MaxObservations) throw new OutputBudgetException();
        if (observation.Value?.GetRawText().Length > 1024) throw new OutputBudgetException();
        AddSource(observation.Source);
        _observations.Add(observation with { Label = Text(observation.Label), Limitation = Text(observation.Limitation) });
    }
    public void Limit(string limitation) { if (_limitations.Count < 32 && !_limitations.Contains(limitation)) _limitations.Add(Text(limitation)); }
    public void Warn(string warning) { if (_warnings.Count < 32) _warnings.Add(Text(warning)); }
    public void Error(string error) { if (_errors.Count < 32) _errors.Add(Text(error)); }

    public void AddSnapshot(SensorSnapshot snapshot, bool statistics)
    {
        _truncated |= snapshot.IsTruncated;
        _capabilities = snapshot.BackendCapabilities?.Take(16).Select(c => c with
        {
            Reason = Text(c.Reason), Features = c.Features.Take(24).Select(Text).ToArray()
        }).ToArray();
        if (snapshot.Hardware.Take(129).Any(h => !Guid.TryParseExact(h.Id, "D", out _) || h.ParentId is not null && !Guid.TryParseExact(h.ParentId, "D", out _)) ||
            snapshot.Sensors.Take(129).Any(s => !Guid.TryParseExact(s.Id, "D", out _) || !Guid.TryParseExact(s.HardwareId, "D", out _)))
            throw new InvalidOperationException("Backend returned invalid session identities.");
        foreach (var node in snapshot.Hardware.Take(129)) AddHardware(node);
        foreach (var limitation in snapshot.Limitations.Take(32)) Limit(limitation);
        var hardwareSelection = _parameters.HardwareIds.ToHashSet();
        if (hardwareSelection.Count > 0)
            for (int depth = 0; depth < 8; depth++)
                foreach (var node in snapshot.Hardware.Take(128))
                    if (node.ParentId is not null && hardwareSelection.Contains(node.ParentId)) hardwareSelection.Add(node.Id);
        var selection = _parameters with { HardwareIds = hardwareSelection.ToArray() };
        var selected = snapshot.Sensors.Where(selection.Matches).Take(129).ToArray();
        if (selected.Length > 128) { _truncated = true; selected = selected[..128]; }
        _sensors = selected.GroupBy(s => s.Id).Select(g => Normalize(g.First())).ToList();
        foreach (var reading in _sensors) AddSource(reading.Source);
        if (statistics)
        {
            foreach (var reading in _sensors)
            {
                if (!_series.TryGetValue(reading.Id, out var series))
                {
                    if (_series.Count >= 128) { _truncated = true; continue; }
                    series = new Series(reading, _parameters.Continuous);
                    // A sensor that appears later has missing samples before discovery.
                    series.Missing = _sampleCount;
                    _series.Add(reading.Id, series);
                }
                series.Add(reading);
            }
            var present = _sensors.Select(s => s.Id).ToHashSet();
            foreach (var series in _series.Values.Where(s => !present.Contains(s.Reading.Id)))
            {
                series.Add(Normalize(series.Reading with { Value = null, Availability = MeasurementAvailability.Missing, Timestamp = DateTimeOffset.UtcNow }));
                if (_sensors.Count < 128) _sensors.Add(series.Reading);
            }
            _sampleCount++;
        }
        var result = Result(CompletionState.Partial);
        _progress?.Report(result);
        if (_truncated) throw new OutputBudgetException();
    }

    public static SensorReading Normalize(SensorReading reading)
    {
        var available = reading.Availability == MeasurementAvailability.Available;
        var valid = reading.Value is double value && double.IsFinite(value) &&
            (reading.Type != "Indicator" || value is 0 or 1) &&
            (reading.Type != "Load" || value is >= 0 and <= 100) &&
            (reading.Type is not ("Fan" or "Frequency" or "Data" or "SmallData" or "Throughput") || value >= 0);
        return reading with
        {
            Label = Text(reading.Label), Source = Text(reading.Source), Category = Text(reading.Category), Timestamp = reading.Timestamp.ToUniversalTime(),
            Type = Text(reading.Type), Unit = reading.Unit is null ? null : Text(reading.Unit), AvailabilityReason = reading.AvailabilityReason is null ? null : Text(reading.AvailabilityReason),
            Value = available && valid ? reading.Value : null,
            Origin = available && valid ? reading.Origin : ValueOrigin.Unavailable,
            Quality = available && valid ? reading.Quality : EvidenceQuality.Unavailable,
            Availability = available && !valid ? (reading.Value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Invalid) : reading.Availability
        };
    }

    public DiagnosticResult Result(CompletionState state)
    {
        var benchmark = _benchmark;
        if (benchmark?.Report is { } benchmarkReport && state is CompletionState.Cancelled or CompletionState.TimedOut or CompletionState.Failed or CompletionState.Partial)
            benchmark = benchmark with { Report = benchmarkReport with { State = state } };
        var statistics = _series.Values.Select(s => s.Export()).ToArray();
        var result = new DiagnosticResult(_descriptor.Id, _descriptor.ContractVersion, _id, DiagnosticJson.Element(_parameters),
            _started, DateTimeOffset.UtcNow, state, _privilege,
            _sources.ToArray(),
            _hardware.ToArray(), _observations.ToArray(), _sensors.ToArray(), statistics,
            ObservationAnalyzer.Analyze(_sensors), _limitations.ToArray(), _errors.ToArray(), _warnings.ToArray(),
            AccessProfile: _parameters.AccessProfile, BackendCapabilities: _capabilities, Storage: _storage, Benchmark: benchmark, Verification: _verification);
        int budget = Math.Min(_parameters.OutputBudgetBytes, _descriptor.MaxOutputBytes);
        if (JsonSerializer.SerializeToUtf8Bytes(result, DiagnosticJson.Options).Length <= budget) return result;
        if (!_parameters.Continuous) _truncated = true;
        // Never emit invalid/truncated JSON. Omit oldest points, then records, with an explicit warning.
        result = result with { Warnings = [.. result.Warnings.Take(30), "Output truncated to the requested byte budget."], State = state == CompletionState.Completed ? CompletionState.Partial : state };
        while (JsonSerializer.SerializeToUtf8Bytes(result, DiagnosticJson.Options).Length > budget)
        {
            if (result.Benchmark is not null) result = result with { Benchmark = null };
            else if (result.Storage is not null) result = result with { Storage = null };
            else if (result.Statistics.Any(s => s.Points.Count > 0))
                result = result with { Statistics = result.Statistics.Select(s => s with { Points = s.Points.Skip(Math.Max(1, s.Points.Count / 2)).ToArray() }).ToArray() };
            else if (result.Observations.Count > 0) result = result with { Observations = result.Observations.Take(result.Observations.Count / 2).ToArray() };
            else if (result.Statistics.Count > 0) result = result with { Statistics = result.Statistics.Take(result.Statistics.Count / 2).ToArray() };
            else if (result.Sensors.Count > 0) result = result with { Sensors = result.Sensors.Take(result.Sensors.Count / 2).ToArray(), Findings = [] };
            else if (result.Hardware.Count > 0) result = result with { Hardware = result.Hardware.Take(result.Hardware.Count / 2).ToArray() };
            else if (result.Findings.Count > 0) result = result with { Findings = [] };
            else if (result.Limitations.Count > 0) result = result with { Limitations = result.Limitations.Take(result.Limitations.Count / 2).ToArray() };
            else if (result.Sources.Count > 0) result = result with { Sources = result.Sources.Take(result.Sources.Count / 2).ToArray() };
            else if (result.Errors.Count > 0) result = result with { Errors = result.Errors.Take(result.Errors.Count / 2).ToArray() };
            else if (result.Warnings.Count > 1) result = result with { Warnings = [result.Warnings[^1]] };
            else if (result.BackendCapabilities?.Count > 0) result = result with { BackendCapabilities = [] };
            else throw new InvalidOperationException("Result envelope exceeds the minimum output budget.");
        }
        return result;
    }

    private sealed class Series(SensorReading initial, bool rolling)
    {
        public SensorReading Reading { get; private set; } = initial;
        private double? _min, _max;
        private double _mean;
        private int _valid;
        public int Missing { get; set; }
        private readonly Queue<SensorPoint> _points = [];
        private readonly DateTimeOffset _first = initial.Timestamp;
        public void Add(SensorReading reading)
        {
            Reading = reading;
            if (reading.Value is double value)
            {
                _valid++; _min = _min is null ? value : Math.Min(_min.Value, value);
                _max = _max is null ? value : Math.Max(_max.Value, value);
                // Weighted mean avoids overflowing the running sum.
                _mean = _mean * ((_valid - 1d) / _valid) + value / _valid;
            }
            else Missing++;
            if (rolling && _points.Count >= 300) _points.Dequeue();
            if (_points.Count < (rolling ? 300 : 600)) _points.Enqueue(new(reading.Timestamp, reading.Value, reading.Availability));
        }
        public SensorStatistics Export() => new(Reading.Id, Reading.HardwareId, Reading.Category, Reading.Type, Reading.Label,
            Reading.Unit, Reading.Value, _min, _max, _valid == 0 ? null : _mean, _valid, Missing, _first, Reading.Timestamp, _points.ToArray());
    }
}
