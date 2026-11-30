namespace TechForge.Core;

public sealed record CaseQuery(string Search = "", RepairStatus? Status = null, RepairPriority? Priority = null, bool Archived = false);
public sealed record DashboardCounts(int Active, int AwaitingDiagnosis, int Waiting, int Completed);

public interface IRepairRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RepairCase>> SearchAsync(CaseQuery query, CancellationToken cancellationToken = default);
    Task<RepairCase?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<RepairCase> SaveAsync(RepairCase repairCase, CancellationToken cancellationToken = default);
    Task<DashboardCounts> GetDashboardAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Classification>> GetClassificationsAsync(CancellationToken cancellationToken = default);
}

public interface IAttachmentService
{
    Task<Attachment> ImportAsync(Guid caseId, Stream stream, string originalName, string? declaredMediaType, string source, CancellationToken cancellationToken = default, Guid? submissionId = null);
    Task<byte[]> ReadVerifiedAsync(Guid caseId, Guid attachmentId, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid caseId, Guid attachmentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ReconcileAsync(CancellationToken cancellationToken = default);
}

public sealed class StorageException(string message, Exception? inner = null) : Exception(message, inner);
