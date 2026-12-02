using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed class ConversationImportService(IConversationImportStore store,IAttachmentService attachments)
{
    public async Task<ImportReport> CommitAsync(ImportCommit command,CancellationToken token=default)
    {
        var saved=await store.CommitImportAsync(command,token);
        var missing=await AttachAsync(command.BatchId,saved.Attachments,token);
        return saved.Report with{MissingAssets=saved.Report.MissingAssets+missing};
    }

    public async Task<int> ResumeAssetsAsync(Guid id,CancellationToken token=default)=>
        await AttachAsync(id,await store.PendingImportAssetsAsync(id,token),token);

    private async Task<int> AttachAsync(Guid batchId,IReadOnlyList<ImportAttachmentJob> jobs,CancellationToken token)
    {
        var missing=0;
        foreach(var job in jobs)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var bytes=await store.ReadStagedAssetAsync(batchId,job.ArchivePath,token);
                if(bytes is null){missing++;continue;}
                using var stream=new MemoryStream(bytes,false);
                var mime=Path.GetExtension(job.OriginalName).Equals(".png",StringComparison.OrdinalIgnoreCase)?"image/png":"image/jpeg";
                await attachments.ImportAsync(job.CaseId,stream,job.OriginalName,mime,$"Import:{job.MessageId}",token,job.SubmissionId);
            }
            catch(Exception ex) when(ex is ArgumentException or IOException or StorageException)
            {missing++;}
        }
        return missing;
    }
}
