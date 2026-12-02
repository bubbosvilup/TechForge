using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private static readonly HashSet<string> StopWords=new(["the","and","for","con","del","dei","che","come","per","quale","della","does","that","vorrei","caso","device","computer"],StringComparer.OrdinalIgnoreCase);
    private static readonly string[] TechnicalWords=["avvio","boot","ssd","nvme","batteria","battery","schermo","display",
        "memoria","ram","storage","driver","firmware","bios","uefi","crash","surriscaldamento","overheating","filesystem","wifi","ethernet"];
    private static readonly Regex ErrorCode=new(@"\b(?:0x[0-9a-f]{4,8}|[EP][0-9]{2,5}|BSOD)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));

    public Task<IReadOnlyList<HistoricalEvidence>> RetrieveAsync(HistoricalQuery query,CancellationToken token=default)=>
        Work<IReadOnlyList<HistoricalEvidence>>(db=>
    {
        if(query.Policy is not { Entries:>=1 and <=8,Characters:>=200 and <=10000,MinimumScore:>=1 and <=40 }||
            query.Question.Length>4096||query.Signals.Count>24) throw new ArgumentException("Limiti della ricerca storica non validi.");
        var filter=BuildLabScope(new(query.From,query.Through,Filters:query.ExactFilters));
        var words=Regex.Matches(query.Question,@"[\p{L}\p{M}\p{N}]+").Select(x=>x.Value)
            .Where(x=>x.Length is >=3 and <=24 && !StopWords.Contains(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
        var codes=ErrorCode.Matches(query.Question).Select(x=>x.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
        var parameters=new List<(string,object?)>{("$exclude",query.ExcludeCaseId?.ToString()),("$target",query.TargetCaseId?.ToString())};
        string Parameter(object value){var key="$r"+parameters.Count;parameters.Add((key,value));return key;}
        var scoreParts=new List<string>{"0"};
        var causes=new List<(string Label,string Check)>();
        void Score(string label,int weight,string condition)
        {
            scoreParts.Add($"CASE WHEN {condition} THEN {weight} ELSE 0 END");
            causes.Add((label,condition));
        }
        var actions=words.Select(InterventionKind).Where(x=>x!="Intervento non classificato").Distinct()
            .Select(x=>new LabFilter(LabDimension.Intervention,x));
        foreach(var signal in query.Signals.Concat(actions).Distinct())
        {
            var weight=signal.Dimension switch
            {
                LabDimension.Model=>12,LabDimension.Manufacturer=>3,LabDimension.Device=>1,LabDimension.OperatingSystem=>2,
                LabDimension.ConfirmedFault=>7,LabDimension.SuspectedFault=>3,LabDimension.Component=>5,
                LabDimension.Intervention=>4,_=>0
            };
            if(weight==0||signal.Key.Length is <1 or >128)continue;
            Score(signal.Dimension.ToString(),weight,
                $"EXISTS(SELECT 1 FROM LabTags t WHERE t.CaseId=c.Id AND t.Dimension={Parameter((int)signal.Dimension)} AND t.Key={Parameter(signal.Key)})");
        }
        var rank="0.0";
        if(words.Length>0)
        {
            var expression=string.Join(" OR ",words.Select(x=>$"\"{x}\"*"));
            var fts=Parameter(query.SymptomOnly?"Symptoms : ("+expression+")":expression);
            Score("Corrispondenza FTS",5,$"c.rowid IN (SELECT rowid FROM LabSearch WHERE LabSearch MATCH {fts})");
            rank=$"COALESCE((SELECT bm25(LabSearch,1.0,2.0,1.0) FROM LabSearch WHERE LabSearch MATCH {fts} AND rowid=c.rowid),0.0)";
        }
        if(codes.Length>0)
        {
            var code=Parameter(string.Join(" OR ",codes.Select(x=>$"\"{x}\"")));
            Score("Codice errore",14,$"c.rowid IN (SELECT rowid FROM LabSearch WHERE LabSearch MATCH {code})");
        }
        var score=string.Join("+",scoreParts);
        using var tx=db.BeginTransaction(deferred:true);
        using var cmd=Command(db,tx,$"""
            SELECT c.Id,k.Payload,c.Outcome,l.VerifiedOutcome,({score}) score,
                {rank} relevance{string.Concat(causes.Select(x=>",("+x.Check+")"))}
            {LabJoin} JOIN LabKnowledgeCurrent cur ON cur.CaseId=c.Id AND cur.Visible=1
            JOIN LabKnowledge k ON k.CaseId=cur.CaseId AND k.Revision=cur.Revision
            WHERE ({filter.Where}) AND ($exclude IS NULL OR c.Id<>$exclude) AND (($target IS NULL AND ({score}) >= $minimum) OR c.Id=$target)
            ORDER BY score DESC, {(query.Policy.PreferVerified?"l.VerifiedOutcome DESC,json_extract(k.Payload,'$.Strength') DESC,":"")} relevance,
                (c.Outcome<>0) DESC,c.Id
            LIMIT $limit
            """,[..parameters,..filter.Parameters,("$minimum",query.Policy.MinimumScore),("$limit",query.Policy.Entries)]);
        var rows=new List<(LabKnowledge Entry,RepairOutcome Outcome,bool Verified,int Score,string[] Reasons)>();
        using(var reader=cmd.ExecuteReader())
            while(reader.Read())
            {
                token.ThrowIfCancellationRequested();
                rows.Add((JsonSerializer.Deserialize<LabKnowledge>(reader.GetString(1))!, (RepairOutcome)reader.GetInt32(2),
                    reader.GetBoolean(3),reader.GetInt32(4),causes.Where((_,i)=>reader.GetBoolean(6+i)).Select(x=>x.Label).Distinct().ToArray()));
            }
        var result=new List<HistoricalEvidence>();
        var remaining=query.Policy.Characters;
        foreach(var row in rows)
        {
            var item=Load(db,tx,row.Entry.CaseId)!;
            var excerpt=SafeHistoricalExcerpt(item,row.Outcome,row.Verified);
            var alias=$"P{result.Count+1}";
            if(excerpt.Length+alias.Length+16>remaining)continue;
            remaining-=excerpt.Length+alias.Length+16;
            result.Add(new(new(row.Entry.Id,row.Entry.Revision,row.Entry.CaseId,alias),row.Entry.Title,row.Score,
                row.Reasons,row.Entry.Strength,excerpt,row.Entry.Sources));
        }
        return result;
    },token);

    private static string SafeHistoricalExcerpt(RepairCase item,RepairOutcome outcome,bool verified)
    {
        // Only controlled labels, evidence counters and tightly recognized technical tokens cross this boundary.
        var text=string.Join(' ',item.ReportedIssue,item.ObservedSymptoms,item.ConfirmedFindings,
            string.Join(' ',item.Tests.Select(x=>x.ObservedResult)),
            string.Join(' ',item.Memory.Where(x=>x.Provider=="Import operator"&&x.State==MemoryState.Applied&&
                x.ReviewedAtUtc.HasValue&&x.Evidence==MemoryEvidence.TechnicianReported).TakeLast(12).Select(x=>x.Value)));
        var words=TechnicalWords.Where(x=>Regex.IsMatch(text,@"\b"+x+@"\b",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(50)));
        var codes=ErrorCode.Matches(text).Select(x=>x.Value.ToUpperInvariant()).Distinct().Take(5);
        var faults=item.Classifications.Select(x=>(x.Evidence,SystemClassifications.All.FirstOrDefault(c=>c.Id==x.ClassificationId)?.Label))
            .Where(x=>x.Label is not null).Take(8).Select(x=>x.Label+(x.Evidence==EvidenceKind.ConfirmedFact?" (confermato)":" (sospetto)"));
        var actions=item.Interventions.Where(x=>x.Description.Length>0).Select(x=>InterventionKind(x.Description)).Distinct().Take(6);
        var tests=item.Tests.Where(x=>x.Result!=DiagnosticResult.NotRun).GroupBy(x=>x.Result)
            .Select(g=>$"{g.Key} {g.Count()}");
        return $"Categoria {item.Category}. Termini tecnici {string.Join(", ",words)}. Codici {string.Join(", ",codes)}. "+
            $"Riscontri {string.Join(", ",faults)}. Test registrati {string.Join(", ",tests)}. Interventi registrati {string.Join(", ",actions)}. "+
            $"Esito {(verified?"verificato":"registrato")} {outcome}. Esperienza singola, applicabilità e causalità da verificare.";
    }
}
