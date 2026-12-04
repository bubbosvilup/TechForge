using System.Globalization;
using System.Text.Json;

namespace TechForge.Core;

public enum NotebookPower { Unknown, Ac, Battery }
public sealed record NotebookConditions(NotebookPower Power = NotebookPower.Unknown, bool ComparableEnvironmentReported = false);
public enum BaselineMetric { CpuPercent, AvailableMemoryMiB, CommitPercent, DiskBytesPerSecond }
public enum BaselineValidity { Missing, Limited, NonComparable, Comparable }
public sealed record NotebookBaseline(WorkflowScope Scope, Guid SessionId, Guid EvidenceId, DateTimeOffset AtUtc,
    string Definition, int SampleCount, NotebookConditions Conditions,
    double? CpuPercent, double? AvailableMemoryMiB, double? CommitPercent, double? DiskBytesPerSecond);
public sealed record BaselineDifference(BaselineMetric Metric, string Unit, double? Before, double? After,
    double? Absolute, double? RelativePercent);
public sealed record NotebookComparison(BaselineValidity Validity, string Limitation, IReadOnlyList<BaselineDifference> Metrics);

public static class NotebookPerformance
{
    public const string SnapshotDefinition = "windows-formatted-aggregate/v1";

    public static NotebookBaseline Capture(WorkflowScope scope, Guid session, DiagnosticSubmission result, NotebookConditions conditions)
    {
        var output = result.Output;
        return new(scope, session, result.PermitId, result.CompletedAtUtc, SnapshotDefinition, 1, conditions,
            Read(output, "CPU", "PercentProcessorTime", 100), Read(output, "Memory", "AvailableMBytes"),
            Read(output, "Memory", "PercentCommittedBytesInUse", 100), Read(output, "Disk", "DiskBytesPersec"));
    }

    public static NotebookComparison Compare(NotebookBaseline? before, NotebookBaseline? after)
    {
        BaselineValidity validity;
        string limitation;
        if (before is null || after is null)
            (validity, limitation) = (BaselineValidity.Missing, "Manca una delle due misure.");
        else if (before.Scope != after.Scope || before.SessionId != after.SessionId ||
            before.EvidenceId == after.EvidenceId || before.AtUtc > after.AtUtc ||
            before.Definition != after.Definition || before.SampleCount != after.SampleCount ||
            before.Conditions.Power != NotebookPower.Unknown && after.Conditions.Power != NotebookPower.Unknown &&
                before.Conditions.Power != after.Conditions.Power)
            (validity, limitation) = (BaselineValidity.NonComparable, "Target, sessione, misure o alimentazione non equivalenti.");
        else if (before.Conditions.Power == NotebookPower.Unknown || after.Conditions.Power == NotebookPower.Unknown ||
            !before.Conditions.ComparableEnvironmentReported || !after.Conditions.ComparableEnvironmentReported)
            (validity, limitation) = (BaselineValidity.Limited, "Condizioni di carico, sessione Windows o alimentazione non confermate.");
        else
            (validity, limitation) = (BaselineValidity.Comparable, "Istantanee confrontabili secondo le condizioni dichiarate. Le differenze non provano la causa.");

        var metrics = new[]
        {
            Metric(BaselineMetric.CpuPercent, "%", before?.CpuPercent, after?.CpuPercent),
            Metric(BaselineMetric.AvailableMemoryMiB, "MiB", before?.AvailableMemoryMiB, after?.AvailableMemoryMiB),
            Metric(BaselineMetric.CommitPercent, "%", before?.CommitPercent, after?.CommitPercent),
            Metric(BaselineMetric.DiskBytesPerSecond, "B/s", before?.DiskBytesPerSecond, after?.DiskBytesPerSecond)
        };
        if (validity == BaselineValidity.Comparable && metrics.All(m => m.Absolute is null))
            return new(BaselineValidity.Missing, "Nessun contatore in comune.", metrics);
        return new(validity, limitation, metrics);

        BaselineDifference Metric(BaselineMetric metric, string unit, double? initial, double? final)
        {
            if (initial is double first && !Valid(first, double.MaxValue)) initial = null;
            if (final is double last && !Valid(last, double.MaxValue)) final = null;
            double? delta = validity == BaselineValidity.Comparable ? final - initial : null;
            double? relative = initial is > 0 ? delta / initial * 100 : null;
            return new(metric, unit, initial, final, delta, relative is { } percent && double.IsFinite(percent) ? percent : null);
        }
    }

    private static double? Read(JsonElement output, string table, string key, double max = double.MaxValue) =>
        output.ValueKind == JsonValueKind.Object && output.TryGetProperty(table, out var rows) &&
        rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() == 1 &&
        rows[0].ValueKind == JsonValueKind.Object && rows[0].TryGetProperty(key, out var field) &&
        field.ValueKind == JsonValueKind.String &&
        double.TryParse(field.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
        Valid(number, max) ? number : null;

    private static bool Valid(double number, double max) => double.IsFinite(number) && number >= 0 && number <= max;
}
