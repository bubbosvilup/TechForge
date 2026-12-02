using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private sealed record Metric(string Key,string Label,string Definition,string Predicate);
    private static readonly Metric[] LabMetrics =
    [
        new("received","Ricevute","Lavorazioni con data di ricezione nota, nell'intervallo UTC selezionato.","l.Received<>''"),
        new("open","Aperte","Stati diversi da conclusa, non riparabile o archiviata.","l.Finished=0"),
        new("finished","Concluse o archiviate","Stato amministrativo corrente, indipendente dall'esito.","l.Finished=1"),
        new("repaired","Riparate","Concluse con esito esplicito Riparato.","l.Finished=1 AND c.Outcome=1"),
        new("partial","Risolte in parte","Concluse con esito esplicito Parzialmente risolto.","l.Finished=1 AND c.Outcome=2"),
        new("failed","Non riparate","Concluse con esito esplicito Non riparato.","l.Finished=1 AND c.Outcome=3"),
        new("unknown","Esito sconosciuto","Concluse senza esito registrato.","l.Finished=1 AND c.Outcome=0"),
        new("known","Esito noto","Concluse con qualsiasi esito esplicito.","l.Finished=1 AND c.Outcome<>0"),
        new("attempts","Esiti nel denominatore","Concluse con esito riparato, parziale o non riparato.","l.Finished=1 AND c.Outcome IN (1,2,3)"),
        new("verified","Esito verificato","Concluse con memoria d'esito verificata, revisionata e con fonte.","l.Finished=1 AND l.VerifiedOutcome=1"),
        new("duration","Durata media di calendario","Dalla ricezione all'ultima conclusione valida. Esclude riaperte e record privi di data di conclusione.","l.DurationDays IS NOT NULL"),
        new("identified","Dispositivi identificati","Produttore e modello presenti.","l.DeviceKnown=1"),
        new("confirmed","Con classificazione confermata","Almeno una classificazione confermata per caso.",$"EXISTS (SELECT 1 FROM LabTags t WHERE t.CaseId=c.Id AND t.Dimension={(int)LabDimension.ConfirmedFault})"),
        new("verified-action","Con intervento verificato","Memoria di intervento confermata, revisionata e con fonte.","l.VerifiedIntervention=1"),
        new("knowledge","Con scheda documentata","Scheda di conoscenza visibile per il caso.","EXISTS (SELECT 1 FROM LabKnowledgeCurrent k WHERE k.CaseId=c.Id AND k.Visible=1)")
    ];

    private const string LabJoin=" FROM LabCases l JOIN Cases c ON c.Id=l.CaseId ";

    public Task<LabAnalytics> AnalyzeAsync(LabQuery query,CancellationToken token=default)=>Work(db=>
    {
        using var tx=db.BeginTransaction(deferred:true);
        var scope=BuildLabScope(query);
        var select=string.Join(",",LabMetrics.Select(x=>$"COUNT(CASE WHEN {x.Predicate} THEN 1 END)"));
        var metrics=new List<LabMetric>();
        using(var command=Command(db,tx,$"SELECT {select},AVG(l.DurationDays) {LabJoin} WHERE {scope.Where}",scope.Parameters))
        using(var reader=command.ExecuteReader())
        {
            reader.Read();
            for(var i=0;i<LabMetrics.Length;i++)
            {
                var m=LabMetrics[i];
                metrics.Add(new(m.Key,m.Label,m.Definition,reader.GetInt64(i),
                    CalendarDays:m.Key=="duration"&&!reader.IsDBNull(LabMetrics.Length)?reader.GetDouble(LabMetrics.Length):null));
            }
        }
        using var count=Command(db,tx,$"SELECT COUNT(*) {LabJoin} WHERE {scope.Where}",scope.Parameters);
        var total=Convert.ToInt64(count.ExecuteScalar());
        metrics.Add(new("repaired","Tasso di riparazione","Riparate / (riparate + parziali + non riparate). Esclude altri esiti e sconosciuti.",
            metrics.Single(x=>x.Key=="repaired").Count,metrics.Single(x=>x.Key=="attempts").Count,DenominatorKey:"attempts"));
        token.ThrowIfCancellationRequested();

        var buckets=new List<LabBucket>();
        using(var command=Command(db,tx,$"""
            WITH grouped AS (
                SELECT t.Dimension,t.Key,MIN(t.Label) Label,COUNT(*) Cases,SUM(t.Occurrences) Occurrences
                {LabJoin} JOIN LabTags t ON t.CaseId=c.Id WHERE {scope.Where}
                GROUP BY t.Dimension,t.Key
            ), ranked AS (
                SELECT *,ROW_NUMBER() OVER(PARTITION BY Dimension ORDER BY
                    CASE WHEN Dimension=0 THEN Key END DESC,Cases DESC,Key) Position FROM grouped
            )
            SELECT Dimension,Key,Label,Cases,Occurrences FROM ranked WHERE Position<=36
            ORDER BY Dimension,CASE WHEN Dimension IN ({(int)LabDimension.Month},{(int)LabDimension.Duration}) THEN Key END,Position
            """,scope.Parameters))
        using(var reader=command.ExecuteReader())
            while(reader.Read())
            {
                token.ThrowIfCancellationRequested();
                buckets.Add(new((LabDimension)reader.GetInt32(0),reader.GetString(1),reader.GetString(2),reader.GetInt64(3),reader.GetInt64(4)));
            }
        var cases=new List<LabCase>();
        using(var command=Command(db,tx,$"""
            SELECT c.Id,c.Reference,c.Title,c.Status,c.Outcome {LabJoin}
            WHERE {scope.Where} ORDER BY {scope.Order} l.Received DESC,c.Id LIMIT 30 OFFSET $offset
            """,[..scope.Parameters,("$offset",query.Page*30)]))
        using(var reader=command.ExecuteReader())
            while(reader.Read())
                cases.Add(new(Guid.Parse(reader.GetString(0)),reader.GetString(1),reader.GetString(2),
                    (RepairStatus)reader.GetInt32(3),(RepairOutcome)reader.GetInt32(4)));
        return new LabAnalytics(metrics,buckets,new(total,cases));
    },token);

    public Task<LabPage<LabKnowledge>> SearchKnowledgeAsync(LabQuery query,CancellationToken token=default)=>Work(db=>
    {
        using var tx=db.BeginTransaction(deferred:true);
        var scope=BuildLabScope(query);
        var from=$"{LabJoin} JOIN LabKnowledgeCurrent cur ON cur.CaseId=c.Id AND cur.Visible=1 JOIN LabKnowledge k ON k.CaseId=cur.CaseId AND k.Revision=cur.Revision WHERE {scope.Where}";
        using var count=Command(db,tx,"SELECT COUNT(*) "+from,scope.Parameters);
        var total=Convert.ToInt64(count.ExecuteScalar());
        using var select=Command(db,tx,$"SELECT k.Payload {from} ORDER BY {scope.Order} l.Received DESC,c.Id LIMIT 30 OFFSET $offset",
            [..scope.Parameters,("$offset",query.Page*30)]);
        using var reader=select.ExecuteReader();
        var result=new List<LabKnowledge>();
        while(reader.Read())
        {
            token.ThrowIfCancellationRequested();
            result.Add(JsonSerializer.Deserialize<LabKnowledge>(reader.GetString(0))!);
        }
        return new LabPage<LabKnowledge>(total,result);
    },token);

    public Task<IReadOnlyList<LabPattern>> SearchPatternsAsync(LabQuery query,CancellationToken token=default)=>Work<IReadOnlyList<LabPattern>>(db=>
    {
        var scope=BuildLabScope(query);
        using var command=Command(db,null,$"""
            SELECT a.Key,m.Key,f.Key,i.Key,c.Outcome,MIN(a.Label),MIN(m.Label),MIN(f.Label),MIN(i.Label),COUNT(*)
            {LabJoin} JOIN LabKnowledgeCurrent k ON k.CaseId=c.Id AND k.Visible=1
            JOIN LabTags a ON a.CaseId=c.Id AND a.Dimension={(int)LabDimension.Manufacturer}
            JOIN LabTags m ON m.CaseId=c.Id AND m.Dimension={(int)LabDimension.Model}
            JOIN LabTags f ON f.CaseId=c.Id AND f.Dimension={(int)LabDimension.ConfirmedFault}
            JOIN LabTags i ON i.CaseId=c.Id AND i.Dimension={(int)LabDimension.Intervention}
            WHERE l.Finished=1 AND l.VerifiedOutcome=1 AND {scope.Where}
            GROUP BY a.Key,m.Key,f.Key,i.Key,c.Outcome HAVING COUNT(*)>=2
            ORDER BY COUNT(*) DESC,a.Key,m.Key,f.Key,i.Key,c.Outcome LIMIT 20
            """,scope.Parameters);
        using var reader=command.ExecuteReader();
        var patterns=new List<LabPattern>();
        while(reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var outcome=(RepairOutcome)reader.GetInt32(4);
            patterns.Add(new(string.Join(" · ",reader.GetString(5),reader.GetString(6),reader.GetString(7),reader.GetString(8)),outcome,
                reader.GetInt64(9),[new(LabDimension.Manufacturer,reader.GetString(0)),new(LabDimension.Model,reader.GetString(1)),
                    new(LabDimension.ConfirmedFault,reader.GetString(2)),new(LabDimension.Intervention,reader.GetString(3)),
                    new(LabDimension.Outcome,outcome.ToString()),new(LabDimension.Metric,"verified"),new(LabDimension.Metric,"knowledge")]));
        }
        return patterns;
    },token);

    private sealed record LabScope(string Where,string Order,(string Key,object? Value)[] Parameters);
    private static LabScope BuildLabScope(LabQuery query)
    {
        var filters=query.Filters??[];
        if(query.Page is <0 or >1000000 || query.From>query.Through || filters.Count>24)
            throw new ArgumentException("Intervallo, pagina o numero di filtri non valido.");
        var clauses=new List<string>{"1"};
        var parameters=new List<(string,object?)>();
        string Add(object value)
        {
            var parameter="$p"+parameters.Count;
            parameters.Add((parameter,value));
            return parameter;
        }
        if(query.From.HasValue||query.Through.HasValue)clauses.Add("l.Received<>''");
        if(query.From is { } from) clauses.Add("l.Received >= "+Add(from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)));
        if(query.Through is { } through) clauses.Add("l.Received <= "+Add(through.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)));
        var search=SearchTerms(query.Search);
        var symptom=SearchTerms(query.Symptom);
        if(symptom.Length>0) clauses.Add("c.rowid IN (SELECT rowid FROM LabSearch WHERE LabSearch MATCH "+Add("Symptoms : ("+symptom+")")+")");
        var order="";
        if(search.Length>0)
        {
            var param=Add(search);
            clauses.Add($"c.rowid IN (SELECT rowid FROM LabSearch WHERE LabSearch MATCH {param})");
            order=$"(SELECT bm25(LabSearch,1.0,2.0,2.0) FROM LabSearch WHERE LabSearch MATCH {param} AND rowid=c.rowid),";
        }
        foreach(var filter in filters.Distinct())
        {
            if(!Enum.IsDefined(filter.Dimension)||string.IsNullOrWhiteSpace(filter.Key)||filter.Key.Length>128)
                throw new ArgumentException("Filtro non valido.");
            if(filter.Dimension==LabDimension.Metric)
            {
                var metric=LabMetrics.SingleOrDefault(x=>x.Key==filter.Key)??throw new ArgumentException("Metrica sconosciuta.");
                clauses.Add("("+metric.Predicate+")");
            }
            else clauses.Add($"EXISTS (SELECT 1 FROM LabTags t WHERE t.CaseId=c.Id AND t.Dimension={Add((int)filter.Dimension)} AND t.Key={Add(filter.Key)})");
        }
        return new(string.Join(" AND ",clauses),order,parameters.ToArray());
    }

    private static string SearchTerms(string input)
    {
        if(input.Length>256) throw new ArgumentException("La ricerca può contenere al massimo 256 caratteri.");
        var words=Regex.Matches(input,@"[\p{L}\p{M}\p{N}]+",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50))
            .Select(x=>x.Value).Take(20).ToArray();
        if(input.Trim().Length>0&&words.Length==0) throw new ArgumentException("Inserire almeno un termine ricercabile.");
        return string.Join(" AND ",words.Select(word=>word.ToUpperInvariant() switch
        {
            "BOOT" or "AVVIO" => "(\"boot\"* OR \"avvio\"*)",
            "BATTERY" or "BATTERIA" => "(\"battery\"* OR \"batteria\"*)",
            "DISPLAY" or "SCHERMO" => "(\"display\"* OR \"schermo\"*)",
            "MOTHERBOARD" => "(\"motherboard\"* OR (\"scheda\"* AND \"madre\"*))",
            _ => $"\"{word}\"*"
        }));
    }
}
