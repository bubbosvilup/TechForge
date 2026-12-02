namespace TechForge.Core;

public sealed record ImportAsset(string Name,string? ArchivePath,string? SourcePointer=null);
public sealed record ImportMessage(string SourceId,string? ParentId,string? SourceRole,DateTimeOffset? SourceAtUtc,
    string Text,ImportAsset[] Assets,string? BranchNodeId=null);
public sealed record ImportConversation(string SourceId,string Title,DateTimeOffset? SourceAtUtc,
    ImportMessage[] Messages,int OtherNodes=0,string? Notice=null)
{
    public int MessageCount=>Messages.Length;
    public int AssetCount=>Messages.Sum(x=>x.Assets.Length);
    public bool Technical=>Messages.Take(100).Any(x=>ImportTerms.Technical(x.Text));
}
public static class ImportTerms
{
    private static readonly string[] Terms=["ripar","diagnostic","driver","ssd","bios","errore","failed","hardware","battery","batteria","motherboard","scheda madre","boot","avvio"];
    public static bool Technical(string text)=>Terms.Any(x=>text.Contains(x,StringComparison.OrdinalIgnoreCase));
}

public sealed record ImportBatch(Guid Id,string FileName,string Format,string SourceHash,DateTimeOffset StagedAtUtc,
    ImportConversation[] Conversations,int CommitCount=0);
public sealed record ImportedProvenance(Guid BatchId,string SourceFormat,string SourceHash,string ConversationId,
    string MessageId,string? ParentId,string? SourceRole,DateTimeOffset? SourceAtUtc,DateTimeOffset ImportedAtUtc,ImportAsset[] Assets,
    string? SourceTitle=null,DateTimeOffset? SourceConversationAtUtc=null,string? BranchNodeId=null);
public sealed record ImportAssociation(string ConversationId,int Start,int End,Guid? ExistingCaseId=null,
    string? NewTitle=null,bool ReferenceOnly=false,DateTimeOffset? ConfirmedReceiptUtc=null,
    bool IncludeAssets=false,Guid? DestinationId=null,int? ReportedEvidenceIndex=null,DateTimeOffset? KnownRepairAtUtc=null,
    DateTimeOffset? KnownOutcomeAtUtc=null);
public sealed record ImportCommit(Guid RequestId,Guid BatchId,ImportAssociation[] Associations);
public sealed record ImportedDestination(Guid Id,string Title,bool ReferenceOnly,int Added,int Duplicates);
public sealed record ImportReport(ImportedDestination[] Destinations,int MissingAssets=0,int ConflictingDuplicates=0);
public sealed record TechnicalImportReference(Guid Id,string Title,DateTimeOffset ImportedAtUtc,ImportMessage[] Messages,
    string SourceConversationId,Guid BatchId,string? SourceTitle=null,DateTimeOffset? SourceConversationAtUtc=null,
    string? SourceHash=null,string? SourceFormat=null);
public sealed record ImportAttachmentJob(Guid CaseId,Guid MessageId,Guid SubmissionId,string OriginalName,string ArchivePath);
public sealed record ImportSaved(ImportReport Report,ImportAttachmentJob[] Attachments);
public sealed record ImportAnalysisUsage(Guid Id,Guid BatchId,DateTimeOffset AtUtc,string Provider,string Model,
    string State,long? InputTokens=null,long? OutputTokens=null);
public interface IConversationImportStore
{
    Task StoreImportAsync(ImportBatch batch,byte[]? original,IReadOnlyDictionary<string,byte[]> assets,CancellationToken token);
    Task<IReadOnlyList<ImportBatch>> ListImportsAsync(CancellationToken token=default);
    Task<ImportBatch?> GetImportAsync(Guid id,CancellationToken token=default);
    Task<int> CountImportedSourcesAsync(string conversationId,CancellationToken token=default);
    Task DiscardImportAsync(Guid id,CancellationToken token=default);
    Task<ImportSaved> CommitImportAsync(ImportCommit command,CancellationToken token=default);
    Task<byte[]?> ReadStagedAssetAsync(Guid batchId,string archivePath,CancellationToken token=default);
    Task<IReadOnlyList<ImportAttachmentJob>> PendingImportAssetsAsync(Guid batchId,CancellationToken token=default);
    Task RecordImportAnalysisAsync(ImportAnalysisUsage usage,CancellationToken token=default);
    Task<IReadOnlyList<TechnicalImportReference>> SearchImportReferencesAsync(string query,CancellationToken token=default);
    Task<TechnicalImportReference?> GetImportReferenceAsync(Guid id,CancellationToken token=default);
}
