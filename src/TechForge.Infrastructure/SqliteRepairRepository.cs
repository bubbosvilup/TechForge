using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

/// <summary>Single-user aggregate store. SQLite work runs on a worker, never the UI dispatcher.</summary>
public sealed partial class SqliteRepairRepository(LocalDataOptions options) : IRepairRepository, IAiRunStore, ILaboratoryIntelligence, IHistoricalReader, IIntelligenceStore, IConversationImportStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public string DataRoot { get; } = Path.GetFullPath(options.DirectoryPath);
    private static readonly string[] ChildNames = ["Messages", "Tests", "Hypotheses", "Hardware", "Events", "Attachments", "Classifications", "Interventions", "Memory"];
    private static readonly JsonSerializerOptions MetadataJson = CreateMetadataJson();
    private static JsonSerializerOptions CreateMetadataJson()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(RepairCase)) return;
            foreach (var property in info.Properties.Where(p => ChildNames.Contains(p.Name)).ToList()) info.Properties.Remove(property);
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    private async Task<T> Work<T>(Func<SqliteConnection, T> action, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(DataRoot, "techforge.db"), ForeignKeys = true, Pooling = false, DefaultTimeout = 5 }.ToString());
                connection.Open();
                return action(connection);
            }, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or JsonException)
        { throw new StorageException("Operazione dati non riuscita. Nessuna modifica parziale è stata salvata. Verificare directory, permessi e integrità del database.", ex); }
        finally { gate.Release(); }
    }
    internal static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object? Value)[] parameters)
    {
        var command = db.CreateCommand(); command.Transaction = tx; command.CommandText = sql;
        foreach (var p in parameters) command.Parameters.AddWithValue(p.Key, p.Value ?? DBNull.Value);
        return command;
    }
    private static void Execute(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object? Value)[] parameters)
    { using var command = Command(db, tx, sql, parameters); command.ExecuteNonQuery(); }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(DataRoot);
                var probe = Path.Combine(DataRoot, $".write-check-{Guid.NewGuid():N}");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw new StorageException("La directory dati selezionata non è valida o non è scrivibile. Correggere LocalData__DirectoryPath; nessuna directory alternativa verrà usata.", ex); }
        await Work(db =>
        {
            Execute(db, null, "PRAGMA journal_mode=WAL;");
            using var tx = db.BeginTransaction();
            using var versionCommand = Command(db, tx, "PRAGMA user_version;");
            var version = Convert.ToInt32(versionCommand.ExecuteScalar());
            if (version > 5) throw new StorageException("Database creato da una versione più recente di TechForge. Aggiornare l'applicazione senza ricreare il database.");
            if (version == 0)
            {
                Execute(db, tx, """
                    CREATE TABLE SchemaMigrations(Version INTEGER PRIMARY KEY, AppliedAtUtc TEXT NOT NULL);
                    CREATE TABLE CaseNumbers(Number INTEGER PRIMARY KEY AUTOINCREMENT);
                    CREATE TABLE Cases(
                        Id TEXT PRIMARY KEY, Reference TEXT NOT NULL UNIQUE, Title TEXT NOT NULL,
                        SearchText TEXT NOT NULL, Status INTEGER NOT NULL, Priority INTEGER NOT NULL,
                        Outcome INTEGER NOT NULL, UpdatedAtUtc TEXT NOT NULL, Revision INTEGER NOT NULL,
                        Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    CREATE INDEX IX_Cases_State ON Cases(Status, Priority, UpdatedAtUtc);
                    CREATE TABLE Records(
                        Id TEXT PRIMARY KEY, CaseId TEXT NOT NULL REFERENCES Cases(Id), Kind TEXT NOT NULL,
                        Ordinal INTEGER NOT NULL, Payload TEXT NOT NULL CHECK(json_valid(Payload)),
                        UNIQUE(CaseId, Kind, Ordinal));
                    CREATE INDEX IX_Records_Case ON Records(CaseId, Kind, Ordinal);
                    CREATE TABLE Attachments(
                        Id TEXT PRIMARY KEY, CaseId TEXT NOT NULL REFERENCES Cases(Id),
                        RelativePath TEXT NOT NULL UNIQUE, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    CREATE INDEX IX_Attachments_Case ON Attachments(CaseId);
                    CREATE TABLE Events(
                        Id TEXT PRIMARY KEY, CaseId TEXT NOT NULL REFERENCES Cases(Id), Type INTEGER NOT NULL,
                        CreatedAtUtc TEXT NOT NULL, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    CREATE INDEX IX_Events_Case ON Events(CaseId, CreatedAtUtc);
                    CREATE TABLE Classifications(Id TEXT PRIMARY KEY, GroupName TEXT NOT NULL, Label TEXT NOT NULL);
                    CREATE TABLE CaseClassifications(
                        CaseId TEXT NOT NULL REFERENCES Cases(Id), ClassificationId TEXT NOT NULL REFERENCES Classifications(Id),
                        Evidence INTEGER NOT NULL, Provenance TEXT NOT NULL,
                        PRIMARY KEY(CaseId, ClassificationId));
                    CREATE INDEX IX_Classifications_Evidence ON CaseClassifications(ClassificationId, Evidence);
                    """);
                foreach (var c in SystemClassifications.All)
                    Execute(db, tx, "INSERT INTO Classifications VALUES($id,$group,$label)", ("$id", c.Id), ("$group", c.Group), ("$label", c.Label));
                Execute(db, tx, "INSERT INTO SchemaMigrations VALUES(1,$now); PRAGMA user_version=1;", ("$now", DateTimeOffset.UtcNow.ToString("O")));
            }
            if (version < 2)
            {
                Execute(db, tx, """
                    CREATE TABLE TechnicalMemory(Id TEXT PRIMARY KEY, CaseId TEXT NOT NULL REFERENCES Cases(Id), State INTEGER NOT NULL, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    CREATE INDEX IX_Memory_Case ON TechnicalMemory(CaseId, State);
                    CREATE TABLE AiRuns(Id TEXT PRIMARY KEY, CaseId TEXT NOT NULL REFERENCES Cases(Id), TriggerId TEXT NOT NULL, Purpose INTEGER NOT NULL, Status INTEGER NOT NULL, Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    CREATE UNIQUE INDEX IX_Runs_Active ON AiRuns(CaseId) WHERE Status=0;
                    CREATE INDEX IX_Runs_Trigger ON AiRuns(CaseId,TriggerId,Purpose,Status);
                    CREATE TABLE AiUsage(RequestId TEXT PRIMARY KEY REFERENCES AiRuns(Id), Payload TEXT NOT NULL CHECK(json_valid(Payload)));
                    """);
                Execute(db, tx, "INSERT INTO SchemaMigrations VALUES(2,$now); PRAGMA user_version=2;", ("$now", DateTimeOffset.UtcNow.ToString("O")));
            }
            if (version < 3) MigrateLaboratory(db, tx, cancellationToken);
            if (version < 4) MigrateIntelligence(db, tx);
            if (version < 5) MigrateImport(db, tx);
            ReconcileImportStages(db, tx, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested(); tx.Commit(); return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<RepairCase?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Work(db =>
    {
        using var tx = db.BeginTransaction(deferred: true);
        var result = Load(db, tx, id); tx.Commit(); return result;
    }, cancellationToken);

    private static RepairCase? Load(SqliteConnection db, SqliteTransaction tx, Guid id)
    {
        RepairCase item;
        using (var command = Command(db, tx, "SELECT Payload FROM Cases WHERE Id=$id", ("$id", id.ToString())))
        { var payload = command.ExecuteScalar() as string; if (payload is null) return null; item = JsonSerializer.Deserialize<RepairCase>(payload, MetadataJson)!; }
        using (var command = Command(db, tx, "SELECT Kind,Payload FROM Records WHERE CaseId=$id ORDER BY Kind,Ordinal", ("$id", id.ToString())))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                var json = reader.GetString(1);
                switch (reader.GetString(0))
                {
                    case "Message": item.Messages.Add(JsonSerializer.Deserialize<ChatMessage>(json)!); break;
                    case "Test": item.Tests.Add(JsonSerializer.Deserialize<DiagnosticTest>(json)!); break;
                    case "Hypothesis": item.Hypotheses.Add(JsonSerializer.Deserialize<DiagnosticHypothesis>(json)!); break;
                    case "Hardware": item.Hardware.Add(JsonSerializer.Deserialize<HardwareComponent>(json)!); break;
                    case "Intervention": item.Interventions.Add(JsonSerializer.Deserialize<RepairIntervention>(json)!); break;
                }
            }
        using (var command = Command(db, tx, "SELECT Payload FROM Attachments WHERE CaseId=$id ORDER BY rowid", ("$id", id.ToString())))
        using (var reader = command.ExecuteReader()) while (reader.Read()) item.Attachments.Add(JsonSerializer.Deserialize<Attachment>(reader.GetString(0))!);
        using (var command = Command(db, tx, "SELECT Payload FROM Events WHERE CaseId=$id ORDER BY CreatedAtUtc,rowid", ("$id", id.ToString())))
        using (var reader = command.ExecuteReader()) while (reader.Read()) item.Events.Add(JsonSerializer.Deserialize<CaseEvent>(reader.GetString(0))!);
        using (var command = Command(db, tx, "SELECT ClassificationId,Evidence,Provenance FROM CaseClassifications WHERE CaseId=$id", ("$id", id.ToString())))
        using (var reader = command.ExecuteReader()) while (reader.Read()) item.Classifications.Add(new CaseClassification { ClassificationId = reader.GetString(0), Evidence = (EvidenceKind)reader.GetInt32(1), Provenance = reader.GetString(2) });
        using (var command = Command(db, tx, "SELECT Payload FROM TechnicalMemory WHERE CaseId=$id ORDER BY rowid", ("$id", id.ToString())))
        using (var reader = command.ExecuteReader()) while(reader.Read())item.Memory.Add(JsonSerializer.Deserialize<TechnicalMemory>(reader.GetString(0))!);
        return item;
    }

    public Task<IReadOnlyList<RepairCase>> SearchAsync(CaseQuery query, CancellationToken cancellationToken = default) => Work<IReadOnlyList<RepairCase>>(db =>
    {
        using var tx = db.BeginTransaction(deferred: true);
        using var command = Command(db, tx, """
            SELECT Payload FROM Cases WHERE (Status=$archive)=$archived
            AND ($status IS NULL OR Status=$status) AND ($priority IS NULL OR Priority=$priority)
            AND instr(SearchText,$search)>0 ORDER BY UpdatedAtUtc DESC,Reference DESC
            """, ("$archive", (int)RepairStatus.Archived), ("$archived", query.Archived ? 1 : 0),
            ("$status", query.Status is null ? null : (int)query.Status), ("$priority", query.Priority is null ? null : (int)query.Priority), ("$search", query.Search.Trim().ToUpperInvariant()));
        var result = new List<RepairCase>(); using var reader = command.ExecuteReader();
        while (reader.Read()) { cancellationToken.ThrowIfCancellationRequested(); result.Add(JsonSerializer.Deserialize<RepairCase>(reader.GetString(0), MetadataJson)!); }
        reader.Close(); tx.Commit(); return result;
    }, cancellationToken);

    public Task<DashboardCounts> GetDashboardAsync(CancellationToken cancellationToken = default) => Work(db =>
    {
        using var command = Command(db, null, """
            SELECT COALESCE(SUM(Status NOT IN ($completed,$unrepairable,$archived)),0),
            COALESCE(SUM(Status=$diagnosis),0), COALESCE(SUM(Status IN ($customer,$parts)),0),
            COALESCE(SUM(Status IN ($completed,$unrepairable)),0) FROM Cases
            """, ("$completed", (int)RepairStatus.Completed), ("$unrepairable", (int)RepairStatus.Unrepairable), ("$archived", (int)RepairStatus.Archived),
            ("$diagnosis", (int)RepairStatus.AwaitingDiagnosis), ("$customer", (int)RepairStatus.AwaitingAuthorization), ("$parts", (int)RepairStatus.AwaitingParts));
        using var reader = command.ExecuteReader(); reader.Read(); return new DashboardCounts(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
    }, cancellationToken);

    public Task<IReadOnlyList<Classification>> GetClassificationsAsync(CancellationToken cancellationToken = default) => Work<IReadOnlyList<Classification>>(db =>
    {
        using var command = Command(db, null, "SELECT Id,GroupName,Label FROM Classifications ORDER BY GroupName,Label");
        using var reader = command.ExecuteReader(); var result = new List<Classification>();
        while (reader.Read()) result.Add(new Classification { Id = reader.GetString(0), Group = reader.GetString(1), Label = reader.GetString(2) });
        return result;
    }, cancellationToken);

    public Task<RepairCase> SaveAsync(RepairCase repairCase, CancellationToken cancellationToken = default)
    {
        var item = Clone(repairCase); item.Validate();
        return Work(db =>
        {
            using var tx = db.BeginTransaction();
            var saved = SaveCase(db, tx, item, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            tx.Commit();
            return saved;
        }, cancellationToken);
    }

    private static RepairCase SaveCase(SqliteConnection db, SqliteTransaction tx, RepairCase item, CancellationToken cancellationToken)
    {
            item.Validate();
            var old = Load(db, tx, item.Id);
            if ((old?.Revision ?? 0) != item.Revision) throw new StorageException("La lavorazione è stata modificata da un'altra operazione. Ricaricare prima di salvare; le modifiche correnti non sono state sovrascritte.");
            if (old is null)
            {
                Execute(db, tx, "INSERT INTO CaseNumbers DEFAULT VALUES;");
                using var number = Command(db, tx, "SELECT last_insert_rowid()");
                item.Reference = $"TF-{item.CreatedAtUtc:yyyy}-{Convert.ToInt64(number.ExecuteScalar()):D6}";
                AddEvent(item, CaseEventType.Created, "Lavorazione creata");
            }
            else
            {
                if (item.Reference != old.Reference) throw new ArgumentException("Il riferimento TechForge non può essere modificato.");
                // Audit records are immutable and append-only, even if a stale caller omits them.
                var additions = item.Events.Where(e => old.Events.All(o => o.Id != e.Id)).ToList();
                item.Events = old.Events.Concat(additions).ToList();
                if (item.Priority != old.Priority) AddEvent(item, CaseEventType.PriorityChanged, "Priorità aggiornata", old.Priority.ToString(), item.Priority.ToString());
                if (item.Outcome != old.Outcome) AddEvent(item, CaseEventType.OutcomeChanged, "Esito aggiornato", old.Outcome.ToString(), item.Outcome.ToString());
                if (JsonSerializer.Serialize(item, MetadataJson) != JsonSerializer.Serialize(old, MetadataJson)) AddEvent(item, CaseEventType.MetadataUpdated, "Dati lavorazione aggiornati");
            }
            ValidateChildren(item, old);
            AuditChildren(item, old);
            var nextSequence = old?.Messages.Select(m => m.Sequence).DefaultIfEmpty(0).Max() ?? 0;
            foreach (var message in item.Messages)
                if (old?.Messages.All(m => m.Id != message.Id) != false) message.Sequence = ++nextSequence;
            item.Messages = item.Messages.OrderBy(m => m.Sequence).ToList();
            item.UpdatedAtUtc = DateTimeOffset.UtcNow; item.Revision++;
            Execute(db, tx, """
                INSERT INTO Cases VALUES($id,$reference,$title,$search,$status,$priority,$outcome,$updated,$revision,$payload)
                ON CONFLICT(Id) DO UPDATE SET Title=excluded.Title,SearchText=excluded.SearchText,Status=excluded.Status,
                Priority=excluded.Priority,Outcome=excluded.Outcome,UpdatedAtUtc=excluded.UpdatedAtUtc,Revision=excluded.Revision,Payload=excluded.Payload
                """, ("$id", item.Id.ToString()), ("$reference", item.Reference), ("$title", item.Title),
                ("$search", string.Join('\n', item.Reference, item.Title, item.Manufacturer, item.Model, item.ReportedIssue).ToUpperInvariant()),
                ("$status", (int)item.Status), ("$priority", (int)item.Priority), ("$outcome", (int)item.Outcome), ("$updated", item.UpdatedAtUtc.ToString("O")),
                ("$revision", item.Revision), ("$payload", JsonSerializer.Serialize(item, MetadataJson)));
            Execute(db, tx, "DELETE FROM Records WHERE CaseId=$id; DELETE FROM Attachments WHERE CaseId=$id; DELETE FROM CaseClassifications WHERE CaseId=$id;", ("$id", item.Id.ToString()));
            SaveRecords(db, tx, item.Id, "Message", item.Messages);
            SaveRecords(db, tx, item.Id, "Test", item.Tests);
            SaveRecords(db, tx, item.Id, "Hypothesis", item.Hypotheses);
            SaveRecords(db, tx, item.Id, "Hardware", item.Hardware);
            SaveRecords(db, tx, item.Id, "Intervention", item.Interventions);
            foreach (var attachment in item.Attachments)
                Execute(db, tx, "INSERT INTO Attachments VALUES($id,$case,$path,$payload)", ("$id", attachment.Id.ToString()), ("$case", item.Id.ToString()), ("$path", attachment.RelativePath), ("$payload", JsonSerializer.Serialize(attachment)));
            foreach (var c in item.Classifications)
                Execute(db, tx, "INSERT INTO CaseClassifications VALUES($case,$id,$evidence,$source)", ("$case", item.Id.ToString()), ("$id", c.ClassificationId), ("$evidence", (int)c.Evidence), ("$source", c.Provenance));
            foreach(var memory in item.Memory)
                Execute(db,tx,"INSERT INTO TechnicalMemory VALUES($id,$case,$state,$payload) ON CONFLICT(Id) DO UPDATE SET State=excluded.State,Payload=excluded.Payload WHERE CaseId=excluded.CaseId",("$id",memory.Id.ToString()),("$case",item.Id.ToString()),("$state",(int)memory.State),("$payload",JsonSerializer.Serialize(memory)));
            foreach (var e in item.Events.Where(e => old?.Events.All(o => o.Id != e.Id) != false))
                Execute(db, tx, "INSERT INTO Events VALUES($id,$case,$type,$created,$payload)", ("$id", e.Id.ToString()), ("$case", item.Id.ToString()), ("$type", (int)e.Type), ("$created", e.CreatedAtUtc.ToString("O")), ("$payload", JsonSerializer.Serialize(e)));
            UpdateLaboratory(db, tx, item, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested(); return item;
    }
    private static void SaveRecords<T>(SqliteConnection db, SqliteTransaction tx, Guid caseId, string kind, IEnumerable<T> records) where T : Entity
    {
        var ordinal = 0;
        foreach (var item in records) Execute(db, tx, "INSERT INTO Records VALUES($id,$case,$kind,$ordinal,$payload)", ("$id", item.Id.ToString()), ("$case", caseId.ToString()), ("$kind", kind), ("$ordinal", ordinal++), ("$payload", JsonSerializer.Serialize(item)));
    }
    private static void ValidateChildren(RepairCase item, RepairCase? old)
    {
        var entities = item.Messages.Cast<Entity>().Concat(item.Tests).Concat(item.Hypotheses).Concat(item.Hardware).Concat(item.Interventions).Concat(item.Attachments).Concat(item.Events).Concat(item.Memory).ToList();
        if (entities.Any(e => e.Id == Guid.Empty || e.CreatedAtUtc.Offset != TimeSpan.Zero) || entities.Select(e => e.Id).Distinct().Count() != entities.Count)
            throw new ArgumentException("Identificatori o timestamp dei record non validi.");
        if (item.CreatedAtUtc.Offset != TimeSpan.Zero) throw new ArgumentException("Usare timestamp UTC.");
        var caseIds = item.Messages.Select(x => x.RepairCaseId).Concat(item.Tests.Select(x => x.RepairCaseId)).Concat(item.Hypotheses.Select(x => x.RepairCaseId)).Concat(item.Hardware.Select(x => x.RepairCaseId)).Concat(item.Interventions.Select(x => x.RepairCaseId)).Concat(item.Attachments.Select(x => x.RepairCaseId)).Concat(item.Events.Select(x => x.RepairCaseId));
        if (caseIds.Any(id => id != item.Id)) throw new ArgumentException("Un record appartiene a un'altra lavorazione.");
        if (old is not null && old.Messages.Any(m => item.Messages.All(n => n.Id != m.Id))) throw new ArgumentException("Le conversazioni salvate non possono essere eliminate.");
        if (old is not null && old.Messages.Any(m => JsonSerializer.Serialize(m) != JsonSerializer.Serialize(item.Messages.Single(n=>n.Id==m.Id))))
            throw new ArgumentException("I messaggi originali non possono essere sovrascritti. Aggiungere una nuova osservazione o correzione alla conversazione.");
        foreach (var a in item.Attachments) AttachmentPaths.ValidateRelative(item.Id, a.RelativePath);
        bool HasAttachment(Guid? id) => id is null || item.Attachments.Any(a => a.Id == id);
        bool HasMessage(Guid? id) => id is null || item.Messages.Any(m => m.Id == id);
        if (item.Messages.Any(m => m.AttachmentIds.Any(id => !HasAttachment(id))) ||
            item.Tests.Any(t => !HasAttachment(t.AttachmentId) || !HasMessage(t.SourceMessageId)) ||
            item.Hypotheses.Any(h => h.AttachmentIds.Any(id => !HasAttachment(id)) || h.SourceMessageIds.Any(id => !HasMessage(id))))
            throw new ArgumentException("Il riferimento sorgente deve appartenere alla stessa lavorazione. Rimuovere prima i collegamenti all'allegato.");
        if (item.Tests.Any(t => string.IsNullOrWhiteSpace(t.Name) || t.PerformedAtUtc.Offset != TimeSpan.Zero) || item.Hypotheses.Any(h => string.IsNullOrWhiteSpace(h.Description)))
            throw new ArgumentException("Inserire nome del test o descrizione dell'ipotesi e timestamp UTC validi.");
        if (item.Classifications.Any(c => c.Evidence is not EvidenceKind.SuspectedDiagnosis and not EvidenceKind.ConfirmedFact))
            throw new ArgumentException("Una classificazione deve essere sospetta o confermata.");
        if(item.Memory.Any(m=>m.RepairCaseId!=item.Id || m.SourceMessageIds.Any(id=>!HasMessage(id)) || m.SourceAttachmentIds.Any(id=>!HasAttachment(id))))
            throw new ArgumentException("Le fonti della memoria devono appartenere alla stessa lavorazione.");
        if(old is not null && old.Memory.Any(m=>item.Memory.All(n=>n.Id!=m.Id)))throw new ArgumentException("La provenienza della memoria non può essere eliminata.");
    }
    private static void AddEvent(RepairCase item, CaseEventType type, string text, string oldValue = "", string newValue = "", Guid? related = null) =>
        item.Events.Add(new CaseEvent { RepairCaseId = item.Id, Type = type, Description = text, OldValue = oldValue, NewValue = newValue, RelatedEntityId = related });
    private static void AuditChildren(RepairCase item, RepairCase? old)
    {
        foreach (var m in item.Messages.Where(m => old?.Messages.All(o => o.Id != m.Id) != false)) AddEvent(item, m.Kind == MessageKind.TechnicalNote ? CaseEventType.NoteAdded : CaseEventType.MessageAdded, "Messaggio locale aggiunto", related: m.Id);
        Audit(item.Tests, old?.Tests, CaseEventType.TestRecorded, "Test diagnostico registrato");
        Audit(item.Hypotheses, old?.Hypotheses, CaseEventType.HypothesisUpdated, "Ipotesi aggiornata");
        Audit(item.Hardware, old?.Hardware, CaseEventType.HardwareUpdated, "Hardware aggiornato");
        Audit(item.Interventions, old?.Interventions, CaseEventType.InterventionRecorded, "Intervento registrato");
        Audit(item.Memory, old?.Memory, CaseEventType.MemoryUpdated, "Memoria tecnica aggiornata");
        foreach (var a in item.Attachments.Where(a => old?.Attachments.All(o => o.Id != a.Id) != false)) AddEvent(item, CaseEventType.AttachmentAdded, "Allegato aggiunto", related: a.Id);
        foreach (var a in old?.Attachments.Where(a => item.Attachments.All(n => n.Id != a.Id)) ?? []) AddEvent(item, CaseEventType.AttachmentRemoved, "Allegato rimosso", related: a.Id);
        if (JsonSerializer.Serialize(item.Classifications) != JsonSerializer.Serialize(old?.Classifications ?? [])) AddEvent(item, CaseEventType.ClassificationUpdated, "Classificazioni aggiornate");
        void Audit<T>(List<T> current, List<T>? previous, CaseEventType type, string text) where T : Entity
        {
            foreach (var entity in current)
            {
                var before = previous?.FirstOrDefault(e => e.Id == entity.Id);
                if (before is null || JsonSerializer.Serialize(entity) != JsonSerializer.Serialize(before)) AddEvent(item, type, text, related: entity.Id);
            }
        }
    }
}
