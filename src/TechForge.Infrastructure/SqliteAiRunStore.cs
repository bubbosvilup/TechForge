using System.Text.Json;
using TechForge.Core;
namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    public Task<bool> TryStartAsync(AiRun run,bool retry,CancellationToken token=default)=>Work(db=>
    {
        using var tx=db.BeginTransaction();
        var item=Load(db,tx,run.RepairCaseId) ?? throw new ArgumentException("Lavorazione non trovata.");
        if(item.IsArchived || item.Messages.All(m=>m.Id!=run.TriggerMessageId || ((m.Role!=ChatRole.Technician || m.Kind==MessageKind.ImportedMessage) && !(m.Role==ChatRole.System && m.ContentType==MessageContentType.DiagnosticResult && item.Investigation is { } investigation && investigation.Id==run.InvestigationId && investigation.ResultIds.Contains(m.Id)))))throw new ArgumentException("Messaggio sorgente o stato della lavorazione non valido.");
        if(run.SelectedAttachmentIds.Any(id=>item.Attachments.All(a=>a.Id!=id)))throw new ArgumentException("Immagine della richiesta non associata alla lavorazione.");
        using var query=Command(db,tx,"SELECT Payload FROM AiRuns WHERE CaseId=$case",("$case",run.RepairCaseId.ToString()));
        var previous=new List<AiRun>();using(var reader=query.ExecuteReader())while(reader.Read())previous.Add(JsonSerializer.Deserialize<AiRun>(reader.GetString(0))!);
        if(previous.Any(r=>r.Status==AiRunStatus.Running))return false;
        if(run.Purpose==AiPurpose.Conversation)
        {
            var attempts=previous.Where(r=>r.Purpose==AiPurpose.Conversation && r.TriggerMessageId==run.TriggerMessageId).ToList();
            if(attempts.Any(r=>r.Status==AiRunStatus.Completed) || (attempts.Count>0 && !retry))return false;
        }
        Execute(db,tx,"INSERT INTO AiRuns VALUES($id,$case,$trigger,$purpose,$status,$payload)",("$id",run.Id.ToString()),("$case",run.RepairCaseId.ToString()),("$trigger",run.TriggerMessageId.ToString()),("$purpose",(int)run.Purpose),("$status",(int)run.Status),("$payload",JsonSerializer.Serialize(run)));
        token.ThrowIfCancellationRequested();tx.Commit();return true;
    },token);
    public Task UpdateAsync(AiRun run,AiUsage? usage=null,CancellationToken token=default)=>Work(db=>
    {
        using var tx=db.BeginTransaction();
        using var update=Command(db,tx,"UPDATE AiRuns SET Status=$status,Payload=$payload WHERE Id=$id AND CaseId=$case",("$id",run.Id.ToString()),("$case",run.RepairCaseId.ToString()),("$status",(int)run.Status),("$payload",JsonSerializer.Serialize(run)));
        if(update.ExecuteNonQuery()!=1)throw new StorageException("Richiesta AI non trovata nella lavorazione.");
        if(usage is not null)
        {
            if(usage.RequestId!=run.Id)throw new ArgumentException("Utilizzo non associato alla richiesta.");
            Execute(db,tx,"INSERT INTO AiUsage VALUES($id,$payload) ON CONFLICT(RequestId) DO UPDATE SET Payload=excluded.Payload",("$id",run.Id.ToString()),("$payload",JsonSerializer.Serialize(usage)));
        }
        token.ThrowIfCancellationRequested();tx.Commit();return true;
    },token);
    public Task<IReadOnlyList<AiRun>> ListAsync(Guid? caseId=null,CancellationToken token=default)=>Work<IReadOnlyList<AiRun>>(db=>
    {
        using var query=Command(db,null,"SELECT Payload FROM AiRuns WHERE $case IS NULL OR CaseId=$case ORDER BY rowid",("$case",caseId?.ToString()));
        using var reader=query.ExecuteReader();var result=new List<AiRun>();while(reader.Read())result.Add(JsonSerializer.Deserialize<AiRun>(reader.GetString(0))!);return result;
    },token);
    public Task<IReadOnlyList<AiUsage>> UsageAsync(CancellationToken token=default)=>Work<IReadOnlyList<AiUsage>>(db=>
    {
        using var query=Command(db,null,"SELECT Payload FROM AiUsage ORDER BY rowid DESC LIMIT 100");
        using var reader=query.ExecuteReader();var result=new List<AiUsage>();while(reader.Read())result.Add(JsonSerializer.Deserialize<AiUsage>(reader.GetString(0))!);return result;
    },token);
}
