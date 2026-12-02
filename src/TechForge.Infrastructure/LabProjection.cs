using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private static void MigrateLaboratory(SqliteConnection db, SqliteTransaction tx, CancellationToken token)
    {
        Execute(db, tx, """
            CREATE TABLE LabCases(
                CaseId TEXT PRIMARY KEY REFERENCES Cases(Id), Received TEXT NOT NULL, Finished INTEGER NOT NULL,
                DurationDays REAL, DeviceKnown INTEGER NOT NULL, VerifiedOutcome INTEGER NOT NULL,
                VerifiedIntervention INTEGER NOT NULL);
            CREATE INDEX IX_LabCases_Received ON LabCases(Received,CaseId);
            CREATE TABLE LabTags(CaseId TEXT NOT NULL REFERENCES LabCases(CaseId), Dimension INTEGER NOT NULL,
                Key TEXT NOT NULL, Label TEXT NOT NULL, Occurrences INTEGER NOT NULL, PRIMARY KEY(CaseId,Dimension,Key));
            CREATE INDEX IX_LabTags_Facet ON LabTags(Dimension,Key,CaseId);
            CREATE VIRTUAL TABLE LabSearch USING fts5(Technical, Symptoms, Knowledge, tokenize='unicode61 remove_diacritics 2');
            CREATE TABLE LabKnowledge(CaseId TEXT NOT NULL REFERENCES Cases(Id), Revision INTEGER NOT NULL,
                Payload TEXT NOT NULL CHECK(json_valid(Payload)), PRIMARY KEY(CaseId,Revision));
            CREATE TABLE LabKnowledgeCurrent(CaseId TEXT PRIMARY KEY, Revision INTEGER NOT NULL, Visible INTEGER NOT NULL,
                FOREIGN KEY(CaseId,Revision) REFERENCES LabKnowledge(CaseId,Revision));
            """);
        Execute(db, tx, "INSERT INTO SchemaMigrations VALUES(3,$now); PRAGMA user_version=3;",
            ("$now", DateTimeOffset.UtcNow.ToString("O")));
        string? after = null;
        while (true)
        {
            var ids = new List<string>();
            using (var command = Command(db, tx, "SELECT Id FROM Cases WHERE $after IS NULL OR Id>$after ORDER BY Id LIMIT 100", ("$after", after)))
            using (var reader = command.ExecuteReader())
                while (reader.Read()) ids.Add(reader.GetString(0));
            if (ids.Count == 0) break;
            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                UpdateLaboratory(db, tx, Load(db, tx, Guid.Parse(id))!, token);
            }
            after = ids[^1];
        }
    }

    private static void UpdateLaboratory(SqliteConnection db, SqliteTransaction tx, RepairCase item, CancellationToken token)
    {
        var key = item.Id.ToString();
        var finished = item.Status is RepairStatus.Archived or RepairStatus.Completed or RepairStatus.Unrepairable;
        var receipt=item.CreatedByImport?item.ConfirmedReceiptAtUtc:item.CreatedAtUtc;
        var duration=!item.CreatedByImport && finished && receipt is { } start && item.CompletedAtUtc is { } end && end>=start?
            (end-start).TotalDays:(double?)null;
        var verified = item.Outcome == RepairOutcome.Unknown ? null : item.Memory.FirstOrDefault(x =>
            x.Kind == MemoryKind.RepairOutcome && x.State == MemoryState.Applied && x.ReviewedAtUtc.HasValue &&
            x.Evidence == MemoryEvidence.VerifiedOutcome && x.Value == item.Outcome.ToString() &&
            (x.SourceMessageIds.Count > 0 || x.SourceAttachmentIds.Count > 0));
        var verifiedInterventions = item.Memory.Where(x => x.Kind == MemoryKind.Intervention && x.State == MemoryState.Applied &&
            x.Evidence == MemoryEvidence.ConfirmedFinding && x.ReviewedAtUtc.HasValue &&
            (x.SourceMessageIds.Count > 0 || x.SourceAttachmentIds.Count > 0)).ToArray();
        Execute(db, tx, """
            INSERT INTO LabCases VALUES($id,$received,$finished,$duration,$device,$verified,$intervention)
            ON CONFLICT(CaseId) DO UPDATE SET Received=excluded.Received,Finished=excluded.Finished,
                DurationDays=excluded.DurationDays,DeviceKnown=excluded.DeviceKnown,VerifiedOutcome=excluded.VerifiedOutcome,
                VerifiedIntervention=excluded.VerifiedIntervention
            """, ("$id",key), ("$received",(receipt?.UtcDateTime.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"")),
            ("$finished",finished), ("$duration",duration), ("$device",!string.IsNullOrWhiteSpace(item.Manufacturer)&&!string.IsNullOrWhiteSpace(item.Model)),
            ("$verified",verified is not null), ("$intervention",verifiedInterventions.Length>0));

        var tags = new List<(LabDimension Dimension,string Key,string Label)>();
        void Tag(LabDimension dimension, string value, string? label = null)
        {
            if (value.Length != 0) tags.Add((dimension,value,label ?? value));
        }
        void TechnicalTag(LabDimension dimension,string value)
        {
            var label=TechnicalLabel(value,item.SerialNumber);
            if (label.Length>0) Tag(dimension,label.ToUpperInvariant(),label);
        }
        if(receipt is { } received) Tag(LabDimension.Month,received.UtcDateTime.ToString("yyyy-MM",CultureInfo.InvariantCulture));
        Tag(LabDimension.Device,item.Category.ToString());
        Tag(LabDimension.Outcome,item.Outcome.ToString());
        Tag(LabDimension.Lifecycle,item.Status.ToString());
        if(duration is { } elapsed)
        {
            var band=elapsed switch
            {
                <1 => ("01","Meno di 1 giorno"),
                <3 => ("02","Da 1 a meno di 3 giorni"),
                <7 => ("03","Da 3 a meno di 7 giorni"),
                <30 => ("04","Da 7 a meno di 30 giorni"),
                _ => ("05","30 giorni o più")
            };
            Tag(LabDimension.Duration,band.Item1,band.Item2);
        }
        TechnicalTag(LabDimension.Manufacturer,item.Manufacturer);
        TechnicalTag(LabDimension.Model,item.Model);
        TechnicalTag(LabDimension.OperatingSystem,item.OperatingSystem);
        foreach (var classification in item.Classifications)
        {
            var label=SystemClassifications.All.FirstOrDefault(x=>x.Id==classification.ClassificationId)?.Label ?? classification.ClassificationId;
            Tag(classification.Evidence==EvidenceKind.ConfirmedFact?LabDimension.ConfirmedFault:LabDimension.SuspectedFault,
                classification.ClassificationId,label);
            Tag(LabDimension.Verification,classification.Evidence.ToString());
        }
        foreach(var component in item.Hardware) TechnicalTag(LabDimension.Component,component.Type);
        foreach(var action in item.Interventions.Where(x=>!string.IsNullOrWhiteSpace(x.Description)))
            Tag(LabDimension.Intervention,InterventionKind(action.Description));
        foreach(var hypothesis in item.Hypotheses) Tag(LabDimension.Verification,hypothesis.Verification.ToString());
        foreach(var memory in item.Memory.Where(x=>x.State is MemoryState.Applied or MemoryState.NeedsReview or MemoryState.Conflict))
            Tag(LabDimension.Verification,memory.State.ToString());
        if (verified is not null) Tag(LabDimension.Verification,EvidenceKind.VerifiedOutcome.ToString());

        var diagnostic = item.Messages.Where(x=>x.ContentType==MessageContentType.DiagnosticResult &&
            x.Completion==MessageCompletion.Complete && x.Role!=ChatRole.Assistant).ToArray();
        foreach(var message in diagnostic)
        {
            if (ReadCapability(message) is { } capability) Tag(LabDimension.Capability,capability);
            Tag(LabDimension.Verification,message.Evidence.ToString());
        }
        Execute(db,tx,"DELETE FROM LabTags WHERE CaseId=$id",("$id",key));
        foreach(var group in tags.GroupBy(x=>(x.Dimension,x.Key)))
            Execute(db,tx,"INSERT INTO LabTags VALUES($id,$dimension,$key,$label,$count)",("$id",key),
                ("$dimension",(int)group.Key.Dimension),("$key",group.Key.Key),("$label",group.First().Label),("$count",group.Count()));

        var knowledge=ProjectKnowledge(db,tx,item,verified,verifiedInterventions,diagnostic);
        var technical=new[]{item.Reference,item.Title,item.Manufacturer,item.Model,item.OperatingSystem,item.ReportedIssue,
            item.ObservedSymptoms,item.ConfirmedFindings,item.ConfirmedDiagnosis}
            .Concat(item.Tests.SelectMany(x=>new[]{x.Name,x.ObservedResult}))
            .Concat(item.Interventions.SelectMany(x=>new[]{x.Description,x.Result}))
            .Concat(item.Hypotheses.Where(x=>x.Verification==VerificationStatus.Confirmed).Select(x=>x.Description))
            .Concat(item.Memory.Where(x=>x.State==MemoryState.Applied).Select(x=>x.Value))
            .Concat(item.Messages.Where(x=>x.Kind==MessageKind.ImportedMessage&&x.Role==ChatRole.Technician)
                .TakeLast(100).Select(x=>x.Content[..Math.Min(2000,x.Content.Length)]))
            .Concat(diagnostic.TakeLast(500).Select(DiagnosticSearchText)).Concat(tags.Select(x=>x.Label));
        token.ThrowIfCancellationRequested();
        using var row=Command(db,tx,"SELECT rowid FROM Cases WHERE Id=$id",("$id",key));
        var rowId=row.ExecuteScalar();
        Execute(db,tx,"DELETE FROM LabSearch WHERE rowid=$row",("$row",rowId));
        Execute(db,tx,"INSERT INTO LabSearch(rowid,Technical,Symptoms,Knowledge) VALUES($row,$text,$symptoms,$knowledge)",
            ("$row",rowId),("$text",string.Join('\n',technical)),("$symptoms",item.ReportedIssue),
            ("$knowledge",knowledge is { Rejected:false } ? knowledge.Title+"\n"+knowledge.Summary : ""));
    }

    private static string? ReadCapability(ChatMessage message)
    {
        if (message.Role!=ChatRole.System || !message.Source.StartsWith("Workbench:",StringComparison.Ordinal)) return null;
        try
        {
            using var data=JsonDocument.Parse(message.Content);
            if(data.RootElement.TryGetProperty("operation",out var operation) && operation.TryGetProperty("id",out var id) &&
                id.ValueKind==JsonValueKind.String && DiagnosticRegistry.Available.Any(x=>x.Id==id.GetString()))
                return id.GetString();
        }
        catch(JsonException) { }
        catch(InvalidOperationException) { }
        return null;
    }

    private static readonly HashSet<string> SearchableDiagnosticFields=new(StringComparer.OrdinalIgnoreCase)
    {
        "EventCode","BuildNumber","Version","DriverVersion","ConfigManagerErrorCode","MediaTypeLabel",
        "WindowsHealthLabel","FileSystem","BatteryStatus","Availability"
    };

    private static string DiagnosticSearchText(ChatMessage message)
    {
        if (ReadCapability(message) is not { } capability)
            return message.Role==ChatRole.Technician?message.Content[..Math.Min(message.Content.Length,2048)]:"";
        using var document=JsonDocument.Parse(message.Content);
        if (!document.RootElement.TryGetProperty("output",out var output)||output.ValueKind!=JsonValueKind.Object)
            return capability;
        var values=new List<string>{capability};
        foreach(var table in output.EnumerateObject().Where(x=>x.Value.ValueKind==JsonValueKind.Array))
            foreach(var row in table.Value.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.Object))
                foreach(var field in row.EnumerateObject().Where(x=>SearchableDiagnosticFields.Contains(x.Name)&&x.Value.ValueKind==JsonValueKind.String))
                    values.Add(field.Value.GetString()!);
        return string.Join(' ',values);
    }

    private static string TechnicalLabel(string value,string serial)
    {
        var label=value.Trim();
        if (label.Length>64 || label.Any(char.IsControl) || label.Contains('@') ||
            (!string.IsNullOrWhiteSpace(serial) && label.Contains(serial,StringComparison.OrdinalIgnoreCase)) ||
            Regex.IsMatch(label,@"\d{7,}|https?://|\b(?:password|token|secret)\s*[:=]",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(50)))
            return "";
        return label;
    }

    private static string InterventionKind(string description)
    {
        var first=description.Trim().Split([' ',':','-'],2)[0].ToUpperInvariant();
        return first switch
        {
            "SOSTITUZIONE" or "REPLACEMENT" or "REPLACE" => "Sostituzione",
            "PULIZIA" or "CLEANING" or "CLEAN" => "Pulizia",
            "AGGIORNAMENTO" or "UPDATE" => "Aggiornamento",
            "REINSTALLAZIONE" or "REINSTALL" => "Reinstallazione",
            "RIPRISTINO" or "RESTORE" => "Ripristino",
            "CONFIGURAZIONE" or "CONFIGURATION" => "Configurazione",
            _ => "Intervento non classificato"
        };
    }
}
