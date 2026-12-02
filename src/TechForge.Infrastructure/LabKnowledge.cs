using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private static LabKnowledge? ProjectKnowledge(SqliteConnection db,SqliteTransaction tx,RepairCase item,
        TechnicalMemory? verified,TechnicalMemory[] interventions,ChatMessage[] diagnostics)
    {
        var old=ReadKnowledge(db,tx,item.Id);
        if (old?.Extraction=="operator-rejection") return old;
        var sources=new List<KnowledgeSource>();
        var memory=interventions.Concat(verified is null?[]:[verified]).Concat(item.Memory.Where(x=>
            x.State==MemoryState.Applied && x.ReviewedAtUtc.HasValue &&
            x.Evidence is MemoryEvidence.TechnicianReported or MemoryEvidence.ConfirmedFinding &&
            x.Kind is MemoryKind.DiagnosticResult or MemoryKind.TechnicianObservation or MemoryKind.ConfirmedFinding &&
            (x.SourceMessageIds.Count>0 || x.SourceAttachmentIds.Count>0))).DistinctBy(x=>x.Id).ToArray();
        foreach(var m in memory)
        {
            sources.Add(new(m.Id,"Memoria"));
            sources.AddRange(m.SourceMessageIds.Select(id=>new KnowledgeSource(id,"Messaggio")));
            sources.AddRange(m.SourceAttachmentIds.Select(id=>new KnowledgeSource(id,"Allegato")));
        }
        foreach(var test in item.Tests.Where(x=>x.Result!=DiagnosticResult.NotRun && !string.IsNullOrWhiteSpace(x.ObservedResult)))
        {
            sources.Add(new(test.Id,"Test"));
            if(test.SourceMessageId is { } message) sources.Add(new(message,"Messaggio"));
            if(test.AttachmentId is { } attachment) sources.Add(new(attachment,"Allegato"));
        }
        sources.AddRange(item.Interventions.Where(x=>!string.IsNullOrWhiteSpace(x.Description)).Select(x=>new KnowledgeSource(x.Id,"Intervento")));
        var confirmed=!string.IsNullOrWhiteSpace(item.ConfirmedFindings)||!string.IsNullOrWhiteSpace(item.ConfirmedDiagnosis)||
            item.Hypotheses.Any(x=>x.Verification==VerificationStatus.Confirmed) ||
            memory.Any(x=>x.Evidence==MemoryEvidence.ConfirmedFinding);
        sources.AddRange(item.Hypotheses.Where(x=>x.Verification==VerificationStatus.Confirmed).Select(x=>new KnowledgeSource(x.Id,"Ipotesi confermata")));
        if(confirmed && sources.Count==0)
            sources.Add(new(item.Id,"Lavorazione"));

        if (sources.Count==0 && !confirmed)
        {
            if (old is { Rejected:false }) return StoreKnowledge(db,tx,old with
                { Revision=old.Revision+1,RevisedAtUtc=DateTimeOffset.UtcNow,Rejected=true,Extraction="evidence-withdrawn" });
            return old;
        }
        sources.AddRange(diagnostics.TakeLast(12).Select(x=>new KnowledgeSource(x.Id,"Diagnostica")));
        var stableSources=sources.Distinct().OrderBy(x=>x.Kind).ThenBy(x=>x.Id).Take(100).ToArray();
        var actions=item.Interventions.Where(x=>!string.IsNullOrWhiteSpace(x.Description))
            .Select(x=>InterventionKind(x.Description)).Distinct().Order().ToArray();
        var failed=item.Tests.Count(x=>x.Result==DiagnosticResult.Failed && !string.IsNullOrWhiteSpace(x.ObservedResult));
        var classification=item.Classifications.Where(x=>x.Evidence==EvidenceKind.ConfirmedFact).OrderBy(x=>x.ClassificationId).FirstOrDefault();
        var technicalTitle=SystemClassifications.All.FirstOrDefault(x=>x.Id==classification?.ClassificationId)?.Label;
        var title=technicalTitle is null ? "Esperienza di riparazione" : $"Esperienza di riparazione · {technicalTitle}";
        var summary=string.Join('\n',new[]{
            actions.Length>0 ? "Interventi registrati · "+string.Join(", ",actions) : "",
            failed>0 ? $"Test con risultato negativo · {failed}" : "",
            confirmed ? "Riscontro confermato disponibile nel caso sorgente." : "",
            verified is not null ? "Esito verificato · "+item.Outcome :
                item.Outcome!=RepairOutcome.Unknown ? "Esito registrato · "+item.Outcome : "Esito sconosciuto.",
            "Esperienza di un singolo caso. Consultare le fonti per procedura, risultati e limiti."
        }.Where(x=>x.Length>0));
        var edited = old?.Extraction=="operator-correction";
        var strength=edited?KnowledgeStrength.Documented:verified is not null?KnowledgeStrength.VerifiedOutcome:
            confirmed?KnowledgeStrength.ConfirmedFinding:KnowledgeStrength.Documented;
        if (old is { Rejected:false } && old.Title==title && (edited||old.Summary==summary) &&
            old.Strength==strength && old.Sources.SequenceEqual(stableSources)) return old;
        var now=DateTimeOffset.UtcNow;
        return StoreKnowledge(db,tx,new(item.Id,item.Id,item.Reference,(old?.Revision??0)+1,title,edited?old!.Summary:summary,
            strength,stableSources,old?.CreatedAtUtc??now,now,edited?"operator-correction":"case-projection-v1"));
    }

    private static LabKnowledge? ReadKnowledge(SqliteConnection db,SqliteTransaction tx,Guid id)
    {
        using var command=Command(db,tx,"""
            SELECT k.Payload FROM LabKnowledgeCurrent c JOIN LabKnowledge k USING(CaseId,Revision) WHERE c.CaseId=$id
            """,("$id",id.ToString()));
        return command.ExecuteScalar() is string json?JsonSerializer.Deserialize<LabKnowledge>(json):null;
    }

    private static LabKnowledge StoreKnowledge(SqliteConnection db,SqliteTransaction tx,LabKnowledge entry)
    {
        Execute(db,tx,"INSERT INTO LabKnowledge VALUES($id,$rev,$payload)",("$id",entry.Id.ToString()),
            ("$rev",entry.Revision),("$payload",JsonSerializer.Serialize(entry)));
        Execute(db,tx,"""
            INSERT INTO LabKnowledgeCurrent VALUES($id,$rev,$visible)
            ON CONFLICT(CaseId) DO UPDATE SET Revision=excluded.Revision,Visible=excluded.Visible
            """,("$id",entry.Id.ToString()),("$rev",entry.Revision),("$visible",!entry.Rejected));
        return entry;
    }
    public Task<LabKnowledge?> GetKnowledgeAsync(Guid id,CancellationToken token=default)=>Work(db=>
    {
        using var tx=db.BeginTransaction(deferred:true);
        return ReadKnowledge(db,tx,id);
    },token);

    public Task<IReadOnlyList<LabKnowledge>> KnowledgeHistoryAsync(Guid id,CancellationToken token=default)=>Work<IReadOnlyList<LabKnowledge>>(db=>
    {
        var result=new List<LabKnowledge>();
        using var command=Command(db,null,"SELECT Payload FROM LabKnowledge WHERE CaseId=$id ORDER BY Revision DESC LIMIT 100",("$id",id.ToString()));
        using var reader=command.ExecuteReader();
        while(reader.Read()){token.ThrowIfCancellationRequested();result.Add(JsonSerializer.Deserialize<LabKnowledge>(reader.GetString(0))!);}
        return result;
    },token);

    public Task<LabKnowledge> CorrectKnowledgeAsync(KnowledgeCorrection correction,CancellationToken token=default)=>Work(db=>
    {
        var text=correction.Summary.Trim();
        if (!correction.Reject && (text.Length is <1 or >2000 || text.Contains('@')))
            throw new ArgumentException("Inserire una sintesi tecnica da 1 a 2.000 caratteri senza recapiti personali.");
        using var tx=db.BeginTransaction();
        var prior=ReadKnowledge(db,tx,correction.Id);
        if (prior is null || prior.Revision!=correction.ExpectedRevision)
            throw new StorageException("Scheda aggiornata. Ricaricare prima di correggere.");
        var edited=StoreKnowledge(db,tx,prior with { Revision=prior.Revision+1, RevisedAtUtc=DateTimeOffset.UtcNow,
            Summary=correction.Reject?prior.Summary:text, Rejected=correction.Reject,
            Strength=correction.Reject?prior.Strength:KnowledgeStrength.Documented,
            Extraction=correction.Reject?"operator-rejection":"operator-correction" });
        Execute(db,tx,"UPDATE LabSearch SET Knowledge=$text WHERE rowid=(SELECT rowid FROM Cases WHERE Id=$id)",
            ("$id",edited.Id.ToString()),("$text",edited.Rejected?"":edited.Title+"\n"+edited.Summary));
        token.ThrowIfCancellationRequested();
        tx.Commit();
        return edited;
    },token);
}
