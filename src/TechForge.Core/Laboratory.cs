namespace TechForge.Core;

public enum LabDimension
{
    Month, Device, Manufacturer, Model, OperatingSystem, ConfirmedFault, SuspectedFault,
    Component, Intervention, Outcome, Lifecycle, Capability, Verification, Metric, Duration
}

public sealed record LabFilter(LabDimension Dimension, string Key);
public sealed record LabQuery(DateOnly? From = null, DateOnly? Through = null, string Search = "",
    string Symptom = "", IReadOnlyList<LabFilter>? Filters = null, int Page = 0);
public sealed record LabCase(Guid Id, string Reference, string Title, RepairStatus Status, RepairOutcome Outcome);
public sealed record LabMetric(string Key, string Label, string Definition, long Count, long? Denominator = null,
    double? CalendarDays = null, string? DenominatorKey = null)
{
    public LabFilter Source => new(LabDimension.Metric, Key);
}
public sealed record LabBucket(LabDimension Dimension, string Key, string Label, long Cases, long Occurrences)
{
    public LabFilter Source => new(Dimension, Key);
}
public sealed record LabPage<T>(long Count, IReadOnlyList<T> Items)
{
    public const int Size = 30;
}
public sealed record LabAnalytics(IReadOnlyList<LabMetric> Metrics, IReadOnlyList<LabBucket> Buckets, LabPage<LabCase> Cases);
public sealed record LabPattern(string Label,RepairOutcome Outcome,long Cases,IReadOnlyList<LabFilter> Sources);
public enum KnowledgeStrength { Documented, ConfirmedFinding, VerifiedOutcome }
public sealed record KnowledgeSource(Guid Id, string Kind);
public sealed record LabKnowledge(Guid Id, Guid CaseId, string Reference, int Revision, string Title, string Summary,
    KnowledgeStrength Strength, IReadOnlyList<KnowledgeSource> Sources, DateTimeOffset CreatedAtUtc,
    DateTimeOffset RevisedAtUtc, string Extraction, bool Rejected = false)
{
    public int SourceCaseCount => 1;
    public string VerificationLabel => Strength switch
    {
        KnowledgeStrength.VerifiedOutcome => "Esito verificato",
        KnowledgeStrength.ConfirmedFinding => "Riscontro confermato",
        _ => "Esperienza documentata · da verificare"
    };
}
public sealed record KnowledgeCorrection(Guid Id, int ExpectedRevision, string Summary, bool Reject);

// Only registered in the desktop operator composition root. Never register as a repair-device transport tool.
public interface ILaboratoryReader
{
    Task<LabAnalytics> AnalyzeAsync(LabQuery query, CancellationToken token = default);
    Task<LabPage<LabKnowledge>> SearchKnowledgeAsync(LabQuery query, CancellationToken token = default);
    Task<IReadOnlyList<LabPattern>> SearchPatternsAsync(LabQuery query, CancellationToken token = default);
    Task<LabKnowledge?> GetKnowledgeAsync(Guid id, CancellationToken token = default);
}

public interface ILaboratoryIntelligence : ILaboratoryReader
{
    Task<IReadOnlyList<LabKnowledge>> KnowledgeHistoryAsync(Guid id, CancellationToken token = default);
    Task<LabKnowledge> CorrectKnowledgeAsync(KnowledgeCorrection correction, CancellationToken token = default);
}

// An optional future provider adapter must consume a reviewed, sanitized technical candidate.
public interface IKnowledgeEnricher
{
    Task<string?> SuggestSummaryAsync(LabKnowledge reviewedCandidate, CancellationToken token = default);
}
