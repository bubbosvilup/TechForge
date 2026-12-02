namespace TechForge.Core;

public sealed record HistoricalPolicy(bool Automatic=false,int Entries=4,int Characters=2500,int MinimumScore=5,bool PreferVerified=true);
public sealed record HistoricalQuery(Guid? ExcludeCaseId,string Question,IReadOnlyList<LabFilter> Signals,HistoricalPolicy Policy,Guid? TargetCaseId=null,DateOnly? From=null,DateOnly? Through=null,IReadOnlyList<LabFilter>? ExactFilters=null,bool SymptomOnly=false);
public sealed record HistoricalReference(Guid KnowledgeId,int Revision,Guid CaseId,string Alias);
public sealed record HistoricalEvidence(HistoricalReference Reference,string Title,int Score,
    IReadOnlyList<string> Reasons,KnowledgeStrength Strength,string TechnicalExcerpt,IReadOnlyList<KnowledgeSource> Sources);
public interface IHistoricalReader
{
    Task<IReadOnlyList<HistoricalEvidence>> RetrieveAsync(HistoricalQuery query,CancellationToken token=default);
}

// Future local embeddings may suggest IDs. Candidates must still pass authoritative filtering and sanitization.
public interface ILocalSemanticCandidates
{
    Task<IReadOnlyList<Guid>> FindAsync(string technicalQuery,int limit,CancellationToken token=default);
}

public enum IntelligenceTool { SearchHistoricalRepairs, SearchKnowledge, RetrieveKnowledgeEntry, GetRepairStatistics,
    FindSimilarSymptoms, RetrieveRelevantSourceEvidence, GetRecurringPatterns }
public sealed record IntelligenceArguments(IntelligenceTool Tool,string Query="",DateOnly? From=null,DateOnly? Through=null,
    string? Source=null,LabFilter[]? Filters=null);
public sealed record IntelligenceSource(string Label,Guid? CaseId=null,HistoricalReference? Historical=null,LabQuery? Cases=null,
    Guid? ImportReferenceId=null);
public sealed record IntelligenceResult(string Text,IReadOnlyList<IntelligenceSource> Sources);
public sealed record IntelligenceMessage(Guid Id,Guid ThreadId,DateTimeOffset CreatedAtUtc,ChatRole Role,string Text,
    IReadOnlyList<IntelligenceSource> Sources,MessageCompletion Completion=MessageCompletion.Complete,
    string Provider="",string Model="",long? InputTokens=null,long? OutputTokens=null);
public sealed record IntelligenceThread(Guid Id,DateTimeOffset CreatedAtUtc);
public interface IIntelligenceStore
{
    Task<IReadOnlyList<IntelligenceThread>> ListIntelligenceAsync(CancellationToken token=default);
    Task<IntelligenceThread> StartIntelligenceAsync(CancellationToken token=default);
    Task<IReadOnlyList<IntelligenceMessage>> ReadIntelligenceAsync(Guid threadId,CancellationToken token=default);
    Task AppendIntelligenceAsync(IntelligenceMessage message,CancellationToken token=default);
}
