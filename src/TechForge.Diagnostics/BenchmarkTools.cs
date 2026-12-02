using System.Text.Json;

namespace TechForge.Diagnostics;

public sealed class BenchmarkWorkspace
{
    private readonly StorageWorkspace _storage;
    private readonly IBenchmarkHost _host;
    private readonly Dictionary<Guid, BenchmarkReport> _results = [];
    public BenchmarkWorkspace(StorageWorkspace storage) : this(storage, new UnavailableBenchmarkHost()) { }
    internal BenchmarkWorkspace(StorageWorkspace storage, IBenchmarkHost host) { _storage = storage; _host = host; }
    public IReadOnlyList<StorageVolume> Volumes => _storage.CachedBenchmarkTargets.Select(t => t.Volume).ToArray();
    public string DescribeVolume(string id)
    {
        var target = _storage.CachedBenchmarkTargets.SingleOrDefault(t => t.Volume.Id == id);
        if (target.Volume is null) return "Volume assente, topologia non supportata o catalogo scaduto.";
        return $"{target.Disk.Model} · {target.Disk.Interface} · Windows: {target.Disk.WindowsHealth}. Metadati dell'ultima enumerazione; non costituiscono preflight fresco o SMART completo.";
    }
    public IReadOnlyList<BenchmarkReport> RetainedResults => _results.Values.ToArray();
    public bool IsBackendAvailable => _host.Available;
    public BenchmarkPlan Plan(BenchmarkRequest request)
    {
        var plan = BenchmarkPolicy.Plan(request);
        if (!Volumes.Any(v => v.Id == request.VolumeId)) throw new ArgumentException("Unknown or expired volume selection; enumerate storage explicitly.");
        return plan;
    }
    public BenchmarkComparison Compare(string before, string after) =>
        _results.TryGetValue(Guid.Parse(before), out var a) && _results.TryGetValue(Guid.Parse(after), out var b)
        ? BenchmarkPolicy.Compare(a, b) : throw new ArgumentException("Unknown retained result.");
    internal static void ValidatePreflight(BenchmarkPlan plan, BenchmarkPreflight target, string? originalIdentity = null)
    {
        if (target.VolumeId != plan.Request.VolumeId || string.IsNullOrWhiteSpace(target.Identity) || originalIdentity is not null && originalIdentity != target.Identity ||
            !target.SupportedLocalTopology || target.FileSystem is not ("NTFS" or "ReFS") || target.AvailableBytes < plan.RequiredFreeBytes ||
            target.ObservedAt > DateTimeOffset.UtcNow || DateTimeOffset.UtcNow - target.ObservedAt > TimeSpan.FromSeconds(30))
            throw new InvalidDataException("Volume identity, topology, freshness or free-space preflight failed.");
        if (target.Health == StorageHealth.Critical || target.MediaDegradation) throw new InvalidDataException("Data-preservation finding blocks benchmark.");
        if (target.Health != StorageHealth.Good && !plan.Request.AllowUnknownHealth) throw new InvalidDataException("Incomplete health requires explicit uncertainty authorization.");
        foreach (var t in target.Temperatures)
            if (!double.IsFinite(t.Celsius) || t.Timestamp > DateTimeOffset.UtcNow || DateTimeOffset.UtcNow - t.Timestamp > TimeSpan.FromSeconds(30) || string.IsNullOrWhiteSpace(t.Source))
                throw new InvalidDataException("Invalid or stale thermal observation.");
        if (target.DeviceLimit is { ValidatedDeviceSpecific: true } limit && limit.Identity == target.Identity && double.IsFinite(limit.MaximumCelsius) &&
            !string.IsNullOrWhiteSpace(limit.Source) && target.Temperatures.Any(t => t.Celsius >= limit.MaximumCelsius))
            throw new InvalidDataException("Validated device-specific thermal limit reached; local stop required.");
    }
    internal async Task ExecuteAsync(ToolExecutionContext context, BenchmarkRequest request, CancellationToken token)
    {
        var plan = Plan(request);
        if (!_host.Available) throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
        if (!request.AllowPreparation) throw new ArgumentException("Separate permission to write a preparation file is required, including read workloads.");
        var target = await _host.PreflightAsync(request.VolumeId, token).ConfigureAwait(false); ValidatePreflight(plan, target);
        var metadata = _storage.CachedBenchmarkTargets.Single(t => t.Volume.Id == request.VolumeId);
        var samples = new List<BenchmarkSample>(); var temperatures = target.Temperatures.ToList();
        BenchmarkReport Report(CompletionState state) => new(context.ExecutionId, plan, "Microsoft DiskSpd", DiskSpdIdentity.Version,
            state, samples.ToArray(), BenchmarkPolicy.Aggregate(samples), temperatures.ToArray(),
            ["Temperature: only timestamped host observations; no validated device-specific thermal stop threshold supplied. No throttling inferred.",
             "System resource counters unavailable in this adapter. No D02 blocked sensor backend opened.", "Summary: arithmetic mean and population standard deviation of completed repetitions; individual measurements retained."],
            new(request.VolumeId, metadata.Disk.Model, metadata.Disk.Interface, target.FileSystem, target.Health, target.ObservedAt,
                "Model/interface: last explicit D03 enumeration; health/filesystem: fresh authorized host preflight. Opaque volume scoped to same catalog."));
        try
        {
            await using var lease = await _host.PrepareNewFileAsync(plan, target, token).ConfigureAwait(false);
            foreach (var workload in request.Workloads)
                for (int repeat = 1; repeat <= request.Repetitions; repeat++)
                {
                    token.ThrowIfCancellationRequested();
                    var current = await _host.PreflightAsync(request.VolumeId, token).ConfigureAwait(false);
                    ValidatePreflight(plan, current, target.Identity); temperatures.AddRange(current.Temperatures.Take(8));
                    await lease.VerifyIdentityAsync(token).ConfigureAwait(false);
                    context.SetBenchmark(new(Report: Report(CompletionState.Partial), CurrentWorkload: workload.ToString(), CompletedTests: samples.Count, TotalTests: plan.WorkloadCount));
                    context.PublishBenchmarkProgress();
                    string xml = await ExecuteObservedAsync(lease, plan, workload, target.Identity, temperatures, token).ConfigureAwait(false);
                    await lease.VerifyIdentityAsync(token).ConfigureAwait(false);
                    var after = await _host.PreflightAsync(request.VolumeId, token).ConfigureAwait(false); ValidatePreflight(plan, after, target.Identity);
                    temperatures.AddRange(after.Temperatures.Take(8));
                    samples.Add(DiskSpdXml.Parse(xml, plan, workload, repeat));
                    context.SetBenchmark(new(Report: Report(CompletionState.Partial), CurrentWorkload: workload.ToString(), CompletedTests: samples.Count, TotalTests: plan.WorkloadCount));
                    context.PublishBenchmarkProgress();
                }
            token.ThrowIfCancellationRequested();
            var completed = Report(CompletionState.Completed);
            if (_results.Count >= 8) _results.Remove(_results.Keys.First());
            _results.Add(completed.ExecutionId, completed); context.SetBenchmark(new(Report: completed));
        }
        catch (OperationCanceledException) { context.SetBenchmark(new(Report: Report(CompletionState.Cancelled))); throw; }
        catch { if (samples.Count > 0) context.SetBenchmark(new(Report: Report(CompletionState.Partial))); throw; }
    }
    private async Task<string> ExecuteObservedAsync(IBenchmarkLease lease, BenchmarkPlan plan, BenchmarkWorkload workload,
        string identity, List<BenchmarkTemperature> temperatures, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var execution = _host.ExecuteAsync(lease, DiskSpdArguments.Build(plan, workload, lease.OwnedFile), stop.Token);
        try
        {
            while (!execution.IsCompleted)
            {
                var delay = Task.Delay(1000, token);
                if (await Task.WhenAny(execution, delay).ConfigureAwait(false) == execution) break;
                await delay.ConfigureAwait(false);
                var observation = await _host.PreflightAsync(plan.Request.VolumeId, token).ConfigureAwait(false);
                ValidatePreflight(plan, observation, identity);
                temperatures.AddRange(observation.Temperatures.Take(Math.Max(0, 512 - temperatures.Count)));
                await lease.VerifyIdentityAsync(token).ConfigureAwait(false);
            }
            return await execution.ConfigureAwait(false);
        }
        catch
        {
            stop.Cancel();
            try { await execution.ConfigureAwait(false); } catch { /* host guarantees termination awaited before exit */ }
            throw;
        }
    }
}

public sealed class BenchmarkTool(BenchmarkWorkspace workspace, string id) : IDiagnosticTool
{
    private const string Prefix = "storage.benchmark.";
    public bool IsExecution => id is Prefix + "run" or Prefix + "sequential" or Prefix + "random";
    public ToolDescriptor Descriptor => new(id, 1, "Benchmark storage · " + id[Prefix.Length..],
        "Bounded typed benchmark; application-local DiskSpd currently unavailable pending provisioning and file identity validation.", Schema(), "DiagnosticResult/v1", "Windows x64",
        "No elevation", DiskSpdIdentity.UnavailableReason, IsExecution ? SideEffect.ResourceIntensiveOperation : SideEffect.PassiveObservation,
        IsExecution ? "Exact one-use local approval including target, preparation writes, direction, health uncertainty and resource limits" : "Explicit metadata action only",
        300, "Cancellation waits for owned process-tree termination and file lease cleanup; outstanding OS I/O may delay completion.", 256, 1048576);
    private JsonElement Schema()
    {
        if (id == Prefix + "compare") return DiagnosticJson.Element(new { type = "object", additionalProperties = false,
            properties = new { beforeId = new { type = "string", format = "uuid" }, afterId = new { type = "string", format = "uuid" } }, required = new[] { "beforeId", "afterId" } });
        return DiagnosticJson.Element(new { type = "object", additionalProperties = false, properties = new
        {
            volumeId = new { type = "string", format = "uuid" }, profile = new { type = "string", @enum = Enum.GetNames<BenchmarkProfile>() },
            fileMiB = new { type = "integer", @enum = new[] { 64, 256, 1024 } }, repetitions = new { type = "integer", minimum = 1, maximum = 3 },
            durationSeconds = new { type = "integer", minimum = 1, maximum = 15 },
            workloads = new { type = "array", minItems = 1, maxItems = 4, uniqueItems = true, items = new { type = "string", @enum = Enum.GetNames<BenchmarkWorkload>() } },
            direction = new { type = "string", @enum = Enum.GetNames<BenchmarkDirection>() }, allowPreparation = new { type = "boolean" }, allowUnknownHealth = new { type = "boolean" }
        }, required = new[] { "volumeId", "profile", "fileMiB", "repetitions", "durationSeconds", "workloads", "direction", "allowPreparation", "allowUnknownHealth" } });
    }
    public ToolParameters Validate(JsonElement input)
    {
        bool compare = id == Prefix + "compare";
        string[] allowed = compare ? ["beforeId", "afterId"] : ["volumeId", "profile", "fileMiB", "repetitions", "durationSeconds", "workloads", "direction", "allowPreparation", "allowUnknownHealth"];
        if (input.ValueKind != JsonValueKind.Object || input.GetRawText().Length > 4096) throw new ArgumentException("Expected bounded benchmark request.");
        var seen = new HashSet<string>();
        foreach (var p in input.EnumerateObject()) if (!allowed.Contains(p.Name) || !seen.Add(p.Name)) throw new ArgumentException("Unknown/duplicate benchmark parameter.");
        if (seen.Count != allowed.Length) throw new ArgumentException("All benchmark parameters must be explicit.");
        string Id(string name) => input.GetProperty(name).ValueKind == JsonValueKind.String && Guid.TryParseExact(input.GetProperty(name).GetString(), "D", out var value) ? value.ToString("D") : throw new ArgumentException("Opaque UUID required.");
        T Choice<T>(JsonElement element) where T : struct, Enum => element.ValueKind == JsonValueKind.String && Enum.GetNames<T>().Contains(element.GetString()) && Enum.TryParse<T>(element.GetString(), out var value) ? value : throw new ArgumentException("Invalid benchmark choice.");
        int Number(string name) => input.GetProperty(name).TryGetInt32(out int value) ? value : throw new ArgumentException("Integer required.");
        bool Flag(string name) => input.GetProperty(name).ValueKind is JsonValueKind.True or JsonValueKind.False ? input.GetProperty(name).GetBoolean() : throw new ArgumentException("Boolean required.");
        BenchmarkRequest request;
        if (compare) request = new(Guid.Empty.ToString(), BenchmarkProfile.Rapido, 64, 1, 1, [], BenchmarkDirection.Read, false, false, Id("beforeId"), Id("afterId"));
        else
        {
            var workloads = input.GetProperty("workloads");
            if (workloads.ValueKind != JsonValueKind.Array || workloads.GetArrayLength() > 4) throw new ArgumentException("Bounded workloads required.");
            request = new(Id("volumeId"), Choice<BenchmarkProfile>(input.GetProperty("profile")), Number("fileMiB"), Number("repetitions"), Number("durationSeconds"),
                workloads.EnumerateArray().Select(Choice<BenchmarkWorkload>).ToArray(), Choice<BenchmarkDirection>(input.GetProperty("direction")), Flag("allowPreparation"), Flag("allowUnknownHealth"));
            BenchmarkPolicy.Plan(request);
            if (id == Prefix + "sequential" && request.Workloads.Any(w => BenchmarkPolicy.Shape(w).Random) || id == Prefix + "random" && request.Workloads.Any(w => !BenchmarkPolicy.Shape(w).Random)) throw new ArgumentException("Workload does not match tool.");
            if (IsExecution && !request.AllowPreparation) throw new ArgumentException("Preparation write permission required.");
        }
        return DiagnosticInputs.Validate(DiagnosticJson.Element(new { }), true, false) with { Benchmark = request };
    }
    public async Task ExecuteAsync(ToolExecutionContext context, ToolParameters parameters, CancellationToken cancellationToken)
    {
        var request = parameters.Benchmark!;
        if (IsExecution) await workspace.ExecuteAsync(context, request, cancellationToken).ConfigureAwait(false);
        else if (id == Prefix + "compare") context.SetBenchmark(new(Comparison: workspace.Compare(request.BeforeId!, request.AfterId!)));
        else context.SetBenchmark(new(Plan: workspace.Plan(request)));
    }
    public static IReadOnlyList<IDiagnosticTool> Create(BenchmarkWorkspace workspace) => new[] { "plan", "sequential", "random", "run", "compare" }.Select(name => (IDiagnosticTool)new BenchmarkTool(workspace, Prefix + name)).ToArray();
}
