using TechForge.Core;

namespace TechForge.AI;

public sealed class HistoricalContext(IHistoricalReader reader)
{
    public const string Guidance="Confronta somiglianze e differenze rispetto ai precedenti. Cita solo alias mostrati. "+
        "I precedenti descrivono esperienze storiche, non osservazioni attuali. Considera ipotesi e test alternativi; "+
        "non inferire guasti, inventario, causalità o esito attuale. Motiva eventuali ripetizioni di approcci falliti.";

    public Task<IReadOnlyList<HistoricalEvidence>> FindAsync(RepairCase item,string question,HistoricalPolicy policy,CancellationToken token)
    {
        var signals=new List<LabFilter>();
        void Add(LabDimension dimension,string value)
        {
            value=value.Trim();
            if(value.Length is >0 and <=128)signals.Add(new(dimension,value.ToUpperInvariant()));
        }
        Add(LabDimension.Manufacturer,item.Manufacturer);
        Add(LabDimension.Model,item.Model);
        Add(LabDimension.OperatingSystem,item.OperatingSystem);
        signals.Add(new(LabDimension.Device,item.Category.ToString()));
        foreach(var x in item.Classifications.Take(8))
            signals.Add(new(x.Evidence==EvidenceKind.ConfirmedFact?LabDimension.ConfirmedFault:LabDimension.SuspectedFault,x.ClassificationId));
        foreach(var x in item.Hardware.Take(6))Add(LabDimension.Component,x.Type);
        var basis=string.Join(' ',question,item.ReportedIssue,item.ObservedSymptoms,item.ConfirmedFindings,
            string.Join(' ',item.Tests.TakeLast(3).Select(x=>x.ObservedResult)),
            string.Join(' ',item.Messages.Where(x=>x.ContentType==MessageContentType.DiagnosticResult && x.Role!=ChatRole.Assistant)
                .TakeLast(2).Select(x=>x.Content[..Math.Min(1200,x.Content.Length)])));
        return reader.RetrieveAsync(new(item.Id,basis[..Math.Min(4096,basis.Length)],signals,policy),token);
    }

    public async Task IncludeAsync(PreparedTurn turn,RepairCase item,IReadOnlyList<HistoricalReference> previous,CancellationToken token,bool manual=false)
    {
        if(item.Id!=turn.CaseId || (!manual && !turn.Settings.Historical.Automatic))return;
        var remaining=turn.Settings.ContextCharacters-turn.EvidenceText.Length-turn.UserText.Length-turn.Instructions.Length-Guidance.Length-96;
        if(remaining<200)return;
        var policy=turn.Settings.Historical with { Characters=Math.Min(remaining,turn.Settings.Historical.Characters) };
        IReadOnlyList<HistoricalEvidence> hits;
        try { hits=await FindAsync(item,turn.UserText,policy,token); }
        catch(StorageException)
        {
            turn.ProviderNotice+="\nArchivio storico non disponibile per questa richiesta.";
            return;
        }
        turn.HistoricalItems=hits.Where(x=>previous.All(p=>p.KnowledgeId!=x.Reference.KnowledgeId || p.Revision!=x.Reference.Revision)).ToArray();
        if(turn.HistoricalItems.Count==0)return;
        turn.HistoricalText=PrivacyRedactor.Redact(string.Join('\n',turn.HistoricalItems.Select(x=>$"[{x.Reference.Alias}] {x.TechnicalExcerpt}")),turn.Settings.RedactionTerms);
        if(turn.HistoricalText.Length>remaining){turn.HistoricalText="";turn.HistoricalItems=[];return;}
        turn.Instructions+="\n"+Guidance;
    }
}
