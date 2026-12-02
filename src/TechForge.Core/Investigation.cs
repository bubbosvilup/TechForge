namespace TechForge.Core;

public enum InvestigationMode { Manual, Assisted, Bounded }
public enum InvestigationStage { Ready, Running, AwaitingOperations, AwaitingResults, AwaitingReview, Paused, Ended, AwaitingTechnician }

public sealed record InvestigationLimits(int Rounds = 4, int Executions = 7, int Minutes = 30,
    int OutputBytes = 96000, int ReportedTokens = 24000);
public sealed record InvestigationStart(Guid ObjectiveId, InvestigationMode Mode, InvestigationLimits Limits,
    DiagnosticSelection[] Scope);
public sealed record InvestigationPermit(Guid Id, DiagnosticSelection Operation, DateTimeOffset? ClaimedAtUtc = null);
public sealed record InvestigationAnswer(Guid MessageId);
public sealed record DiagnosticCorrelation(string Model, string CallId, string Arguments);
public sealed class DiagnosticInvestigation : Entity
{
    public Guid ObjectiveId { get; init; }
    public Guid SessionId { get; set; }
    public InvestigationMode Mode { get; init; }
    public InvestigationLimits Limits { get; init; } = new();
    public DiagnosticSelection[] Scope { get; init; } = [];
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public InvestigationStage Stage { get; set; }
    public string Reason { get; set; } = "";
    public int Rounds { get; set; }
    public int Executions { get; set; }
    public int OutputBytes { get; set; }
    public long ReportedTokens { get; set; }
    public Guid[] EvidenceIds { get; init; } = [];
    public List<Guid> ResultIds { get; init; } = [];
    public List<string> Executed { get; init; } = [];
    public InvestigationPermit[] Outstanding { get; set; } = [];
    public DiagnosticSelection[] Proposed { get; set; } = [];
    public Guid? ProposalRunId { get; set; }
    public DiagnosticCorrelation? Correlation { get; set; }
    public Guid? PendingTrigger { get; set; }
    public Guid[] PendingEvidenceIds { get; set; } = [];
    public Guid? ActiveOperationId { get; set; }
    public Guid? LastResponseId { get; set; }
    public Guid? OutstandingQuestionMessageId { get; set; }
    public List<Guid> AnswerIds { get; init; } = [];
    public bool ScopeRevoked { get; set; }
}
