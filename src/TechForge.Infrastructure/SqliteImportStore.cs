using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private static void MigrateImport(SqliteConnection db,SqliteTransaction tx)
    {
        Execute(db,tx,"""
            CREATE TABLE ImportBatches(Id TEXT PRIMARY KEY, Payload TEXT NOT NULL CHECK(json_valid(Payload)), Original BLOB);
            CREATE TABLE ImportOriginals(Hash TEXT PRIMARY KEY, Original BLOB NOT NULL);
            CREATE TABLE ImportCommits(Id TEXT PRIMARY KEY, BatchId TEXT NOT NULL, Fingerprint TEXT NOT NULL, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
            CREATE INDEX IX_ImportCommits_Batch ON ImportCommits(BatchId);
            CREATE TABLE ImportLinks(
                DestinationId TEXT NOT NULL, SourceKey TEXT NOT NULL, SourceMessage TEXT NOT NULL,
                MessageId TEXT NOT NULL, ContentHash TEXT NOT NULL,
                PRIMARY KEY(DestinationId,SourceKey,SourceMessage));
            CREATE INDEX IX_ImportLinks_Source ON ImportLinks(SourceKey,SourceMessage);
            CREATE TABLE ImportReferences(Id TEXT PRIMARY KEY, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
            CREATE TABLE ImportAnalysisRuns(Id TEXT PRIMARY KEY, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
            INSERT INTO SchemaMigrations VALUES(5,$now);
            PRAGMA user_version=5;
            """,("$now",DateTimeOffset.UtcNow.ToString("O")));
    }

    private string AssetDirectory(Guid batchId)=>Path.Combine(DataRoot,"Imports","Staged",batchId.ToString("N"));
    public Task RecordImportAnalysisAsync(ImportAnalysisUsage usage,CancellationToken token=default)=>Work(db=>
    {
        var sql=usage.State=="Running"?"INSERT INTO ImportAnalysisRuns VALUES($id,$payload)":
            "UPDATE ImportAnalysisRuns SET Payload=$payload WHERE Id=$id";
        Execute(db,null,sql,("$id",usage.Id.ToString()),("$payload",JsonSerializer.Serialize(usage)));
        return true;
    },token);
    private static string AssetFile(string archivePath)=>ConversationImportParser.HashText(archivePath)+".asset";

    private string SafeAssetDirectory(Guid id)
    {
        var path=AssetDirectory(id);
        DirectoryInfo? parent=new DirectoryInfo(path);
        while(parent is not null && !string.Equals(parent.FullName,DataRoot,StringComparison.OrdinalIgnoreCase))
        {
            if(parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Directory staging con collegamenti non ammessa.");
            parent=parent.Parent;
        }
        return path;
    }

    public async Task StoreImportAsync(ImportBatch batch,byte[]? original,IReadOnlyDictionary<string,byte[]> assets,CancellationToken token)
    {
        if(batch.Id==Guid.Empty||batch.Conversations.Length==0)throw new ArgumentException("Staging non valido.");
        var payload=JsonSerializer.Serialize(batch);
        if(System.Text.Encoding.UTF8.GetByteCount(payload)>96*1024*1024)throw new InvalidDataException("Staging oltre il limite.");
        await Work(db=>
        {
            using var tx=db.BeginTransaction();
            using var count=Command(db,tx,"SELECT COUNT(*) FROM ImportBatches");
            if(Convert.ToInt32(count.ExecuteScalar())>=8)throw new InvalidOperationException("Rimuovere uno staging prima di continuare (massimo otto).");
            var directory=SafeAssetDirectory(batch.Id);
            var created=false;
            try
            {
                if(assets.Count>0)
                {
                    if(Directory.Exists(directory))throw new IOException("Directory di staging già esistente.");
                    Directory.CreateDirectory(directory);
                    created=true;
                    foreach(var (path,bytes) in assets)
                    {
                        token.ThrowIfCancellationRequested();
                        using var output=new FileStream(Path.Combine(directory,AssetFile(path)),FileMode.CreateNew);
                        output.Write(bytes);
                    }
                }
                Execute(db,tx,"INSERT INTO ImportBatches VALUES($id,$payload,$original)",("$id",batch.Id.ToString()),
                    ("$payload",payload),("$original",original));
                token.ThrowIfCancellationRequested();
                tx.Commit();
            }
            catch
            {
                if(created)RemoveStagedFiles(directory);
                throw;
            }
            return true;
        },token);
    }

    public Task<IReadOnlyList<ImportBatch>> ListImportsAsync(CancellationToken token=default)=>Work<IReadOnlyList<ImportBatch>>(db=>
    {
        using var command=Command(db,null,"SELECT json_set(Payload,'$.Conversations',json('[]')) FROM ImportBatches ORDER BY rowid DESC LIMIT 8");
        using var reader=command.ExecuteReader();
        var result=new List<ImportBatch>();
        while(reader.Read()){token.ThrowIfCancellationRequested();result.Add(JsonSerializer.Deserialize<ImportBatch>(reader.GetString(0))!);}
        return result;
    },token);

    public Task<ImportBatch?> GetImportAsync(Guid id,CancellationToken token=default)=>Work(db=>
    {
        using var command=Command(db,null,"SELECT Payload FROM ImportBatches WHERE Id=$id",("$id",id.ToString()));
        return command.ExecuteScalar() is string content?JsonSerializer.Deserialize<ImportBatch>(content):null;
    },token);

    public Task DiscardImportAsync(Guid id,CancellationToken token=default)=>Work(db=>
    {
        Execute(db,null,"DELETE FROM ImportBatches WHERE Id=$id",("$id",id.ToString()));
        RemoveStagedFiles(SafeAssetDirectory(id));
        return true;
    },token);

    private static string ImportSourceKey(string id)=>(id.StartsWith("document:",StringComparison.Ordinal)?"file:":"chatgpt:")+id;

    public Task<int> CountImportedSourcesAsync(string conversationId,CancellationToken token=default)=>Work(db=>
    {
        using var select=Command(db,null,"SELECT COUNT(DISTINCT SourceMessage) FROM ImportLinks WHERE SourceKey=$key",
            ("$key",ImportSourceKey(conversationId)));
        return Convert.ToInt32(select.ExecuteScalar());
    },token);

    private static void RemoveStagedFiles(string directory)
    {
        if(!Directory.Exists(directory))return;
        foreach(var file in Directory.EnumerateFiles(directory,"*.asset"))File.Delete(file);
        if(!Directory.EnumerateFileSystemEntries(directory).Any())Directory.Delete(directory);
    }

    private void ReconcileImportStages(SqliteConnection db,SqliteTransaction tx,CancellationToken token)
    {
        var staging=Path.GetDirectoryName(SafeAssetDirectory(Guid.Empty))!;
        if(!Directory.Exists(staging))return;
        foreach(var path in Directory.EnumerateDirectories(staging))
        {
            token.ThrowIfCancellationRequested();
            if(!Guid.TryParseExact(Path.GetFileName(path),"N",out var id))continue;
            using var query=Command(db,tx,"SELECT 1 FROM ImportBatches WHERE Id=$id",("$id",id.ToString()));
            if(query.ExecuteScalar() is null && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                RemoveStagedFiles(path);
        }
    }

    public Task<IReadOnlyList<ImportAttachmentJob>> PendingImportAssetsAsync(Guid batchId,CancellationToken token=default)=>
        Work<IReadOnlyList<ImportAttachmentJob>>(db=>
    {
        using var select=Command(db,null,"""
            SELECT Payload FROM ImportCommits
            WHERE BatchId=$id AND EXISTS(SELECT 1 FROM ImportBatches WHERE Id=$id)
            """,("$id",batchId.ToString()));
        using var reader=select.ExecuteReader();
        var result=new List<ImportAttachmentJob>();
        while(reader.Read())
        {
            token.ThrowIfCancellationRequested();
            result.AddRange(JsonSerializer.Deserialize<ImportSaved>(reader.GetString(0))!.Attachments);
        }
        reader.Close();
        return result.Where(job=>
        {
            using var exists=Command(db,null,"SELECT 1 FROM Attachments WHERE Id=$id",("$id",job.SubmissionId.ToString()));
            return exists.ExecuteScalar() is null;
        }).ToArray();
    },token);

    public Task<byte[]?> ReadStagedAssetAsync(Guid batchId,string archivePath,CancellationToken token=default)=>Work(db=>
    {
        using var query=Command(db,null,"SELECT 1 FROM ImportBatches WHERE Id=$id",("$id",batchId.ToString()));
        if(query.ExecuteScalar() is null)return null;
        var path=Path.Combine(SafeAssetDirectory(batchId),AssetFile(archivePath));
        if(!File.Exists(path))return null;
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)||new FileInfo(path).Length>ConversationImportParser.EntryLimit)
            throw new IOException("Allegato staging non valido.");
        return File.ReadAllBytes(path);
    },token);

    public Task<IReadOnlyList<TechnicalImportReference>> SearchImportReferencesAsync(string query,CancellationToken token=default)=>Work<IReadOnlyList<TechnicalImportReference>>(db=>
    {
        if(query.Length>256)throw new ArgumentException("Ricerca troppo lunga.");
        using var command=Command(db,null,"SELECT Payload FROM ImportReferences WHERE instr(lower(Payload),lower($q))>0 OR $q='' ORDER BY rowid DESC LIMIT 30",("$q",query));
        using var reader=command.ExecuteReader();
        var result=new List<TechnicalImportReference>();
        while(reader.Read()){token.ThrowIfCancellationRequested();result.Add(JsonSerializer.Deserialize<TechnicalImportReference>(reader.GetString(0))!);}
        return result;
    },token);

    public Task<TechnicalImportReference?> GetImportReferenceAsync(Guid id,CancellationToken token=default)=>Work(db=>
    {
        using var select=Command(db,null,"SELECT Payload FROM ImportReferences WHERE Id=$id",("$id",id.ToString()));
        return select.ExecuteScalar() is string content?JsonSerializer.Deserialize<TechnicalImportReference>(content):null;
    },token);

    public Task<ImportSaved> CommitImportAsync(ImportCommit command,CancellationToken token=default)=>Work(db=>
    {
        if(command.RequestId==Guid.Empty||command.Associations is not {Length:>0 and <=100})
            throw new ArgumentException("Confermare da 1 a 100 associazioni.");
        var fingerprint=ConversationImportParser.HashText(JsonSerializer.Serialize(command));
        using var tx=db.BeginTransaction();
        using(var replay=Command(db,tx,"SELECT Fingerprint,Payload FROM ImportCommits WHERE Id=$id",("$id",command.RequestId.ToString())))
        using(var reader=replay.ExecuteReader())
        {
            if(reader.Read())
            {
                if(reader.GetString(0)!=fingerprint)throw new StorageException("Identificatore di importazione già usato.");
                return JsonSerializer.Deserialize<ImportSaved>(reader.GetString(1))!;
            }
        }
        using var staged=Command(db,tx,"SELECT Payload,Original FROM ImportBatches WHERE Id=$id",("$id",command.BatchId.ToString()));
        ImportBatch batch;
        byte[]? original;
        using(var reader=staged.ExecuteReader())
        {
            if(!reader.Read())throw new ArgumentException("Staging non disponibile.");
            batch=JsonSerializer.Deserialize<ImportBatch>(reader.GetString(0))!;
            original=reader.IsDBNull(1)?null:(byte[])reader.GetValue(1);
        }
        var destinations=new List<ImportedDestination>();
        var jobs=new List<ImportAttachmentJob>();
        var missing=0;
        var conflicts=0;
        var retainCompleteDocument=false;
        var now=DateTimeOffset.UtcNow;
        bool InvalidDate(DateTimeOffset? value)=>value is { } date&&(date.Offset!=TimeSpan.Zero||date>now);
        foreach(var requested in command.Associations)
        {
            token.ThrowIfCancellationRequested();
            var source=batch.Conversations.SingleOrDefault(x=>x.SourceId==requested.ConversationId);
            var dates=new[]{requested.ConfirmedReceiptUtc,requested.KnownRepairAtUtc,requested.KnownOutcomeAtUtc};
            if(source is null||requested.Start<1||requested.End<requested.Start||requested.End>source.Messages.Length||
                dates.Any(InvalidDate)||requested.ReferenceOnly&&requested.ExistingCaseId.HasValue||
                (requested.ReferenceOnly||requested.ExistingCaseId.HasValue)&&dates.Any(date=>date.HasValue))
                throw new ArgumentException("Intervallo, data o destinazione non validi.");
            var id=requested.ExistingCaseId??requested.DestinationId??Guid.NewGuid();
            if(id==Guid.Empty)throw new ArgumentException("Destinazione non valida.");
            var title=requested.NewTitle?.Trim();
            if(string.IsNullOrWhiteSpace(title))title="Conversazione importata";
            if(title.Length>200)throw new ArgumentException("Titolo oltre 200 caratteri.");

            var sourceKey=ImportSourceKey(source.SourceId);
            var selected=source.Messages[(requested.Start-1)..requested.End];
            var caseItem=requested.ReferenceOnly?null:Load(db,tx,id);
            if(caseItem?.IsArchived==true||requested.ExistingCaseId.HasValue&&caseItem is null)
                throw new ArgumentException("Lavorazione assente o archiviata.");
            if(caseItem is not null&&requested.ExistingCaseId is null)
                throw new ArgumentException("La nuova destinazione è già in uso.");
            var accepted=new List<(ImportMessage Source,Guid Id)>();
            Guid? duplicateDestination=null;
            foreach(var message in selected)
            {
                var hash=ConversationImportParser.HashText($"{message.SourceRole}\n{message.SourceAtUtc:O}\n{message.Text}");
                using var find=Command(db,tx,"""
                    SELECT DestinationId,ContentHash FROM ImportLinks
                    WHERE SourceKey=$source AND SourceMessage=$message AND ($any=1 OR DestinationId=$destination)
                    ORDER BY DestinationId LIMIT 1
                    """,("$source",sourceKey),("$message",message.SourceId),
                    ("$any",!requested.ExistingCaseId.HasValue),("$destination",id.ToString()));
                using(var reader=find.ExecuteReader())
                {
                    if(reader.Read())
                    {
                        duplicateDestination??=Guid.Parse(reader.GetString(0));
                        if(reader.GetString(1)!=hash)conflicts++;
                        continue;
                    }
                }
                var messageId=Guid.NewGuid();
                Execute(db,tx,"INSERT INTO ImportLinks VALUES($destination,$source,$message,$id,$hash)",("$destination",id.ToString()),
                    ("$source",sourceKey),("$message",message.SourceId),("$id",messageId.ToString()),("$hash",hash));
                accepted.Add((message,messageId));
            }
            if(accepted.Count==0)
            {
                using var actual=Command(db,tx,"SELECT Title FROM Cases WHERE Id=$id",("$id",(duplicateDestination??id).ToString()));
                var priorTitle=actual.ExecuteScalar() as string;
                destinations.Add(new(duplicateDestination??id,priorTitle??title,priorTitle is null,0,selected.Length));
                continue;
            }

            if(requested.ReferenceOnly)
            {
                var reference=new TechnicalImportReference(id,title,now,accepted.Select(x=>x.Source).ToArray(),source.SourceId,batch.Id,
                    source.Title,source.SourceAtUtc,batch.SourceHash,batch.Format);
                Execute(db,tx,"INSERT INTO ImportReferences VALUES($id,$payload)",("$id",id.ToString()),("$payload",JsonSerializer.Serialize(reference)));
            }
            else
            {
                caseItem??=new RepairCase{Id=id,Title=title,IsTitleProvisional=true,CreatedByImport=true,
                    ConfirmedReceiptAtUtc=requested.ConfirmedReceiptUtc,ImportedRepairAtUtc=requested.KnownRepairAtUtc,
                    ImportedOutcomeAtUtc=requested.KnownOutcomeAtUtc};
                foreach(var (message,messageId) in accepted)
                {
                    caseItem.Messages.Add(new ChatMessage{Id=messageId,RepairCaseId=id,CreatedAtUtc=now,
                        Content=message.Text,Kind=MessageKind.ImportedMessage,ContentType=MessageContentType.ImportedContent,
                        Role=message.SourceRole switch{"user"=>ChatRole.Technician,"assistant"=>ChatRole.Assistant,_=>ChatRole.System},
                        Source="Import", Imported=new(batch.Id,batch.Format,batch.SourceHash,source.SourceId,message.SourceId,
                            message.ParentId,message.SourceRole,message.SourceAtUtc,now,message.Assets,source.Title,source.SourceAtUtc,message.BranchNodeId)});
                    foreach(var asset in message.Assets)
                    {
                        if(asset.ArchivePath is null){missing++;continue;}
                        if(requested.IncludeAssets)
                            jobs.Add(new(id,messageId,Guid.NewGuid(),asset.Name,asset.ArchivePath));
                    }
                }
                if(requested.ReportedEvidenceIndex is { } evidenceIndex)
                {
                    if(evidenceIndex<requested.Start||evidenceIndex>requested.End||source.Messages[evidenceIndex-1].SourceRole!="user")
                        throw new ArgumentException("Scegliere una dichiarazione del tecnico nel segmento selezionato.");
                    var evidence=accepted.SingleOrDefault(x=>x.Source.SourceId==source.Messages[evidenceIndex-1].SourceId);
                    if(evidence.Id!=Guid.Empty)
                    {
                        var excerpt=evidence.Source.Text[..Math.Min(1200,evidence.Source.Text.Length)];
                        caseItem.Memory.Add(new TechnicalMemory{RepairCaseId=id,Kind=MemoryKind.DiagnosticResult,
                            Evidence=MemoryEvidence.TechnicianReported,Value=excerpt,Quote=excerpt,State=MemoryState.Applied,
                            SourceMessageIds=[evidence.Id],ReviewedAtUtc=now,Provider="Import operator",Model=""});
                    }
                }
                SaveCase(db,tx,caseItem,token);
                title=caseItem.Title;
            }
            if(requested.Start==1&&requested.End==source.MessageCount)retainCompleteDocument=true;
            destinations.Add(new(id,title,requested.ReferenceOnly,accepted.Count,selected.Length-accepted.Count));
        }
        if(original is not null&&retainCompleteDocument)
            Execute(db,tx,"INSERT OR IGNORE INTO ImportOriginals VALUES($hash,$original)",("$hash",batch.SourceHash),("$original",original));
        var result=new ImportSaved(new(destinations.ToArray(),missing,conflicts),jobs.ToArray());
        Execute(db,tx,"INSERT INTO ImportCommits VALUES($id,$batch,$fingerprint,$payload)",("$id",command.RequestId.ToString()),("$batch",batch.Id.ToString()),
            ("$fingerprint",fingerprint),("$payload",JsonSerializer.Serialize(result)));
        Execute(db,tx,"UPDATE ImportBatches SET Payload=$payload WHERE Id=$id",("$id",batch.Id.ToString()),
            ("$payload",JsonSerializer.Serialize(batch with{CommitCount=batch.CommitCount+1})));
        token.ThrowIfCancellationRequested();
        tx.Commit();
        return result;
    },token);
}
