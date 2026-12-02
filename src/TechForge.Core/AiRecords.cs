namespace TechForge.Core;

public enum MessageCompletion { Complete, Cancelled, Interrupted, Failed, Incomplete }
public enum AiRunStatus { Running, Completed, Cancelled, Interrupted, Failed, Incomplete }
public enum AiPurpose { Conversation, Memory }
public enum MemoryKind { Manufacturer, DeviceModel, OperatingSystem, Hardware, CustomerSymptom, TechnicianObservation, DiagnosticResult, ConfirmedFinding, Hypothesis, NextAction, FaultClassification, Intervention, RepairOutcome, CaseTitle }
public enum MemoryEvidence { CustomerReported, TechnicianReported, MachineCollected, Hypothesis, ConfirmedFinding, ProposedAction, VerifiedOutcome }
public enum MemoryState { Applied, NeedsReview, Conflict, Rejected, Superseded }
public sealed record WebCitation(string Url, string Title);
public sealed class TechnicalMemory : Entity
{
    public Guid RepairCaseId { get; init; }
    public MemoryKind Kind { get; init; }
    public string Value { get; init; } = "";
    public MemoryEvidence Evidence { get; init; }
    public MemoryState State { get; set; }
    public string Quote { get; init; } = "";
    public string PreviousValue { get; set; } = "";
    public List<Guid> SourceMessageIds { get; init; } = [];
    public List<Guid> SourceAttachmentIds { get; init; } = [];
    public string Provider { get; init; } = "";
    public string Model { get; init; } = "";
    public string SchemaVersion { get; init; } = "memory-1";
    public EvidenceConfidence Confidence { get; init; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public Guid? SupersedesId { get; init; }
}
public sealed class AiRun : Entity
{
    public string? ResolvedModel { get; set; }
    public Guid RepairCaseId { get; init; }
    public Guid? InvestigationId { get; init; }
    public IReadOnlyList<HistoricalReference> HistoricalSources { get; init; } = [];
    public Guid TriggerMessageId { get; init; }
    public Guid AssistantMessageId { get; init; } = Guid.NewGuid();
    public string Provider { get; init; } = "";
    public string Model { get; init; } = "";
    public AiPurpose Purpose { get; init; }
    public AiRunStatus Status { get; set; }
    public string PartialText { get; set; } = "";
    public List<Guid> SelectedAttachmentIds { get; init; } = [];
    public List<WebCitation> Citations { get; set; } = [];
    public string ErrorCode { get; set; } = "";
    public DateTimeOffset? FinishedAtUtc { get; set; }
}
public sealed record AiUsage(Guid RequestId, string Provider, string Model, AiPurpose Purpose, long? InputTokens, long? OutputTokens, long? CachedTokens, DateTimeOffset TimestampUtc, AiRunStatus Status);
public interface IAiRunStore
{
    Task<bool> TryStartAsync(AiRun run, bool retry, CancellationToken token = default);
    Task UpdateAsync(AiRun run, AiUsage? usage = null, CancellationToken token = default);
    Task<IReadOnlyList<AiRun>> ListAsync(Guid? caseId = null, CancellationToken token = default);
    Task<IReadOnlyList<AiUsage>> UsageAsync(CancellationToken token = default);
}
public interface IProtectedConfigurationStore
{
    Task<string?> ReadAsync(CancellationToken token=default);
    Task WriteAsync(string content,CancellationToken token=default);
}
