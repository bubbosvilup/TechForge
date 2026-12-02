using System.Text.Json;

namespace TechForge.Diagnostics;

public enum BenchmarkProfile { Rapido, Standard, Approfondito, Personalizzato }
public enum BenchmarkWorkload { Sequential1MiBQ8T1, Sequential1MiBQ1T1, Random4KiBQ32T1, Random4KiBQ1T1 }
public enum BenchmarkDirection { Read, Write }
public sealed record BenchmarkRequest(string VolumeId, BenchmarkProfile Profile, int FileMiB, int Repetitions,
    int DurationSeconds, IReadOnlyList<BenchmarkWorkload> Workloads, BenchmarkDirection Direction,
    bool AllowPreparation, bool AllowUnknownHealth, string? BeforeId = null, string? AfterId = null);
public sealed record BenchmarkPlan(BenchmarkRequest Request, int WorkloadCount, int MaximumMeasurementSeconds,
    long FileBytes, long RequiredFreeBytes, string CachePolicy, IReadOnlyList<string> Limitations);
public sealed record BenchmarkSample(BenchmarkWorkload Workload, int Repetition, double EffectiveSeconds,
    ulong Bytes, ulong Operations, double MegabytesPerSecond, double MebibytesPerSecond, double Iops,
    double? MeanLatencyMilliseconds, IReadOnlyDictionary<double, double> PercentileMilliseconds);
public sealed record BenchmarkSummary(BenchmarkWorkload Workload, double MeanMBps, double MinimumMBps,
    double MaximumMBps, double PopulationStandardDeviationMBps);
public sealed record BenchmarkTemperature(DateTimeOffset Timestamp, double Celsius, string Source);
public sealed record BenchmarkReport(Guid ExecutionId, BenchmarkPlan Plan, string Backend, string BackendVersion,
    CompletionState State, IReadOnlyList<BenchmarkSample> Repetitions, IReadOnlyList<BenchmarkSummary> Summaries,
    IReadOnlyList<BenchmarkTemperature> Temperatures, IReadOnlyList<string> Limitations,
    BenchmarkTargetEvidence? Target = null)
{
    public BenchmarkTemperature? InitialTemperature => Temperatures.OrderBy(t => t.Timestamp).FirstOrDefault();
    public BenchmarkTemperature? FinalTemperature => Temperatures.OrderBy(t => t.Timestamp).LastOrDefault();
    public double? MaximumTemperatureCelsius => Temperatures.Count == 0 ? null : Temperatures.Max(t => t.Celsius);
}
public sealed record BenchmarkTargetEvidence(string VolumeId, string Model, string Interface, string FileSystem,
    StorageHealth Health, DateTimeOffset PreflightObservedAt, string MetadataSource);
public sealed record BenchmarkDifference(BenchmarkWorkload Workload, double AbsoluteMBps, double? Percent,
    double BeforeVariabilityMBps, double AfterVariabilityMBps);
public sealed record BenchmarkComparison(Guid Before, Guid After, IReadOnlyList<BenchmarkDifference> Differences,
    double? MaximumTemperatureDifferenceCelsius, string Interpretation);
public sealed record BenchmarkOutput(BenchmarkPlan? Plan = null, BenchmarkReport? Report = null, BenchmarkComparison? Comparison = null,
    string? CurrentWorkload = null, int CompletedTests = 0, int TotalTests = 0);

public static class BenchmarkPolicy
{
    public const string CachePolicy = "UnbufferedWriteThrough (-Sh); OS cache bypass, hardware write-through requested; device behavior not independently verified";
    public static BenchmarkPlan Plan(BenchmarkRequest request)
    {
        if (!Guid.TryParseExact(request.VolumeId, "D", out _) || !Enum.IsDefined(request.Profile) || !Enum.IsDefined(request.Direction) ||
            request.FileMiB is not (64 or 256 or 1024) || request.Repetitions is < 1 or > 3 || request.DurationSeconds is < 1 or > 15 ||
            request.Workloads.Count is < 1 or > 4 || request.Workloads.Distinct().Count() != request.Workloads.Count || request.Workloads.Any(w => !Enum.IsDefined(w)))
            throw new ArgumentException("Invalid bounded benchmark configuration.");
        var limits = request.Profile switch
        {
            BenchmarkProfile.Rapido => (64, 1, 3),
            BenchmarkProfile.Standard => (256, 2, 5),
            BenchmarkProfile.Approfondito => (1024, 3, 10),
            _ => (1024, 3, 15)
        };
        if (request.FileMiB > limits.Item1 || request.Repetitions > limits.Item2 || request.DurationSeconds > limits.Item3)
            throw new ArgumentException("Profile resource ceiling exceeded.");
        int tests = request.Workloads.Count * request.Repetitions;
        int seconds = tests * (request.DurationSeconds + 2); // explicit one-second warmup and cooldown
        if (seconds > 240) throw new ArgumentException("Session exceeds 240 seconds of generated load.");
        long bytes = request.FileMiB * 1048576L;
        return new(request, tests, seconds, bytes, bytes + 2L * 1024 * 1024 * 1024, CachePolicy,
            ["Preparazione: scrittura di un nuovo file anche per letture. Nessuna stima garantita dei byte scritti dal carico: dipendono dalla velocità del dispositivo.",
             "Limite sessione 300 secondi inclusa preparazione; arresto attende il processo e le I/O del sistema operativo.",
             "Nessuna equivalenza numerica CrystalDiskMark; nessuna verifica dell'integrità dei dati."]);
    }
    public static (int BlockBytes, int Queue, bool Random) Shape(BenchmarkWorkload workload) => workload switch
    {
        BenchmarkWorkload.Sequential1MiBQ8T1 => (1048576, 8, false),
        BenchmarkWorkload.Sequential1MiBQ1T1 => (1048576, 1, false),
        BenchmarkWorkload.Random4KiBQ32T1 => (4096, 32, true),
        BenchmarkWorkload.Random4KiBQ1T1 => (4096, 1, true),
        _ => throw new ArgumentException("Unsupported workload.")
    };
    public static IReadOnlyList<BenchmarkSummary> Aggregate(IEnumerable<BenchmarkSample> samples) => samples.GroupBy(s => s.Workload).Select(g =>
    {
        var values = g.Select(s => s.MegabytesPerSecond).ToArray(); double mean = values.Average();
        return new BenchmarkSummary(g.Key, mean, values.Min(), values.Max(), Math.Sqrt(values.Average(v => (v - mean) * (v - mean))));
    }).ToArray();
    public static BenchmarkComparison Compare(BenchmarkReport before, BenchmarkReport after)
    {
        var a = before.Plan.Request; var b = after.Plan.Request;
        if (before.State != CompletionState.Completed || after.State != CompletionState.Completed ||
            before.Backend != after.Backend || before.BackendVersion != after.BackendVersion || a.VolumeId != b.VolumeId ||
            a.FileMiB != b.FileMiB || a.Repetitions != b.Repetitions || a.DurationSeconds != b.DurationSeconds || a.Direction != b.Direction ||
            before.Plan.CachePolicy != after.Plan.CachePolicy || !a.Workloads.Order().SequenceEqual(b.Workloads.Order()) ||
            before.Repetitions.Count != before.Plan.WorkloadCount || after.Repetitions.Count != after.Plan.WorkloadCount)
            throw new ArgumentException("Incompatible or incomplete benchmark results.");
        var differences = BenchmarkPolicy.Aggregate(before.Repetitions).Select(x =>
        {
            var y = BenchmarkPolicy.Aggregate(after.Repetitions).Single(s => s.Workload == x.Workload);
            return new BenchmarkDifference(x.Workload, y.MeanMBps - x.MeanMBps, x.MeanMBps == 0 ? null : (y.MeanMBps / x.MeanMBps - 1) * 100,
                x.PopulationStandardDeviationMBps, y.PopulationStandardDeviationMBps);
        }).ToArray();
        return new(before.ExecutionId, after.ExecutionId, differences,
            before.Temperatures.Count == 0 || after.Temperatures.Count == 0 ? null : after.Temperatures.Max(t => t.Celsius) - before.Temperatures.Max(t => t.Celsius),
            "Differenza osservata; condizioni di sistema non controllate. Prestazioni basse non dimostrano guasto, riparazione riuscita o integrità dei dati.");
    }
}
