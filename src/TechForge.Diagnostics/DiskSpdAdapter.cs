using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace TechForge.Diagnostics;

public static class DiskSpdIdentity
{
    public const string Version = "2.3";
    public const string ArchiveSha256 = "18609981E8B04B4F645F1FD182AD0541615FE71722DE36A9A933C54F747218A3";
    public const string Amd64Sha256 = "DD4E57E1E8CCAF5D6437938F8AAB7F17E9A1E6D8FBA8A093006B7CADF16FAEA2";
    // Hash pinning does not establish binary redistribution eligibility.
    public static bool ProductionEnabled => false;
    public const string UnavailableReason = "DiskSpd v2.3 non abilitato: revisione EULA del binario e provisioning verificato non completati; gestione file Windows con identità stabile ancora da validare. Nessun file o processo creato.";
    public static bool VerifyImage(ReadOnlySpan<byte> image, string expectedSha256)
    {
        if (image.Length is < 128 or > 16777216 || expectedSha256.Length != 64 || image[0] != 'M' || image[1] != 'Z') return false;
        int offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(image.Slice(60, 4));
        if (offset < 64 || offset > image.Length - 26 || !image.Slice(offset, 4).SequenceEqual("PE\0\0"u8) ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(offset + 4, 2)) != 0x8664 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(offset + 24, 2)) != 0x20b) return false;
        return string.Equals(Convert.ToHexString(SHA256.HashData(image)), expectedSha256, StringComparison.OrdinalIgnoreCase);
    }
}

public static class DiskSpdArguments
{
    // Internal lease path only. Never accepts tool/AI supplied paths or raw targets.
    internal static IReadOnlyList<string> Build(BenchmarkPlan plan, BenchmarkWorkload workload, string ownedFile)
    {
        BenchmarkPolicy.Plan(plan.Request);
        if (!plan.Request.Workloads.Contains(workload) || !Path.IsPathFullyQualified(ownedFile) || ownedFile.StartsWith("\\\\", StringComparison.Ordinal) ||
            !Path.GetFileName(ownedFile).StartsWith("techforge-benchmark-", StringComparison.Ordinal) || Path.GetExtension(ownedFile) != ".dat")
            throw new ArgumentException("A generated owned local file is required.");
        var shape = BenchmarkPolicy.Shape(workload);
        var args = new List<string> { "-Rxml", "-L", "-W1", "-C1", "-d" + plan.Request.DurationSeconds.ToString(CultureInfo.InvariantCulture),
            "-b" + shape.BlockBytes.ToString(CultureInfo.InvariantCulture), "-o" + shape.Queue.ToString(CultureInfo.InvariantCulture), "-t1", "-Sh",
            plan.Request.Direction == BenchmarkDirection.Read ? "-w0" : "-w100" };
        if (shape.Random) args.Add("-r");
        args.Add(ownedFile); return args;
    }
}

public static class DiskSpdXml
{
    public const int MaximumCharacters = 1048576;
    public static BenchmarkSample Parse(string xml, BenchmarkPlan plan, BenchmarkWorkload workload, int repetition)
    {
        if (xml.Length > MaximumCharacters || repetition < 1 || repetition > plan.Request.Repetitions || !plan.Request.Workloads.Contains(workload))
            throw new InvalidDataException("Invalid bounded result.");
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumCharacters, MaxCharactersFromEntities = 1 });
        var document = XDocument.Load(reader);
        if (document.Root?.Name != "Results") throw new InvalidDataException("Unexpected XML root.");
        var spans = document.Root.Elements("TimeSpan").ToArray();
        if (spans.Length != 1) throw new InvalidDataException("Exactly one measured timespan required.");
        var span = spans[0];
        double Number(XElement parent, string name)
        {
            if (parent.Elements(name).Count() != 1 || !double.TryParse(parent.Element(name)!.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v) || v < 0)
                throw new InvalidDataException("Invalid numeric measurement.");
            return v;
        }
        ulong Counter(XElement parent, string name) => parent.Elements(name).Count() == 1 && ulong.TryParse(parent.Element(name)!.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)
            ? value : throw new InvalidDataException("Invalid counter.");
        double seconds = Number(span, "TestTimeSeconds");
        if (seconds <= 0 || seconds > plan.Request.DurationSeconds + 1 || seconds < plan.Request.DurationSeconds * .9 || Number(span, "ThreadCount") != 1)
            throw new InvalidDataException("Incomplete or unexpected measurement duration/thread count.");
        var threads = span.Elements("Thread").ToArray();
        if (threads.Length != 1 || threads[0].Elements("Target").Count() != 1) throw new InvalidDataException("Unexpected result topology.");
        var target = threads[0].Element("Target")!;
        if (Counter(target, "FileSize") != (ulong)plan.FileBytes) throw new InvalidDataException("Test file size mismatch.");
        bool read = plan.Request.Direction == BenchmarkDirection.Read;
        ulong bytes = Counter(target, read ? "ReadBytes" : "WriteBytes"), count = Counter(target, read ? "ReadCount" : "WriteCount");
        if (count == 0 || bytes / (ulong)BenchmarkPolicy.Shape(workload).BlockBytes != count || bytes % (ulong)BenchmarkPolicy.Shape(workload).BlockBytes != 0 ||
            Counter(target, "IOCount") != count || Counter(target, read ? "WriteCount" : "ReadCount") != 0 || Counter(target, read ? "WriteBytes" : "ReadBytes") != 0)
            throw new InvalidDataException("Inconsistent or mixed I/O counters.");
        string latencyName = read ? "AverageReadLatencyMilliseconds" : "AverageWriteLatencyMilliseconds";
        double? mean = target.Element(latencyName) is null ? null : Number(target, latencyName);
        var percentiles = new Dictionary<double, double>();
        var latency = span.Element("Latency");
        if (latency is not null)
        {
            if (latency.Elements("Bucket").Count() > 128) throw new InvalidDataException("Too many percentile buckets.");
            foreach (var bucket in latency.Elements("Bucket"))
            {
                double p = Number(bucket, "Percentile");
                if (p > 100 || !percentiles.TryAdd(p, Number(bucket, read ? "ReadMilliseconds" : "WriteMilliseconds"))) throw new InvalidDataException("Invalid percentile.");
            }
        }
        return new(workload, repetition, seconds, bytes, count, bytes / seconds / 1000000, bytes / seconds / 1048576, count / seconds, mean, percentiles);
    }
}

// Testable integration seams. Production deliberately has no process/file implementation until
// race-resistant Windows volume/file identity leases and distribution eligibility are validated.
internal interface IBenchmarkLease : IAsyncDisposable
{
    string OwnedFile { get; }
    Task VerifyIdentityAsync(CancellationToken token);
}
internal sealed record BenchmarkPreflight(string VolumeId, string Identity, string FileSystem, long AvailableBytes,
    bool SupportedLocalTopology, StorageHealth Health, bool MediaDegradation, DateTimeOffset ObservedAt,
    IReadOnlyList<BenchmarkTemperature> Temperatures, BenchmarkDeviceLimit? DeviceLimit = null);
internal sealed record BenchmarkDeviceLimit(string Identity, double MaximumCelsius, string Source, bool ValidatedDeviceSpecific);
internal interface IBenchmarkHost
{
    bool Available { get; }
    Task<BenchmarkPreflight> PreflightAsync(string volumeId, CancellationToken token);
    Task<IBenchmarkLease> PrepareNewFileAsync(BenchmarkPlan plan, BenchmarkPreflight target, CancellationToken token);
    // Must bound streams, kill the complete tree on cancellation/deadline and await exit before returning.
    Task<string> ExecuteAsync(IBenchmarkLease lease, IReadOnlyList<string> arguments, CancellationToken token);
}
internal sealed class UnavailableBenchmarkHost : IBenchmarkHost
{
    public bool Available => false;
    public Task<BenchmarkPreflight> PreflightAsync(string volumeId, CancellationToken token) => throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
    public Task<IBenchmarkLease> PrepareNewFileAsync(BenchmarkPlan plan, BenchmarkPreflight target, CancellationToken token) => throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
    public Task<string> ExecuteAsync(IBenchmarkLease lease, IReadOnlyList<string> arguments, CancellationToken token) => throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
}
