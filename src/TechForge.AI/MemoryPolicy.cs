using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TechForge.Core;
namespace TechForge.AI;

public sealed class MemoryProposal
{
    public MemoryKind Kind { get; set; }
    public string Value { get; set; }="";
    public MemoryEvidence Evidence { get; set; }
    public string Quote { get; set; }="";
    public List<Guid> SourceMessageIds { get; set; }=[];
    public List<Guid> SourceAttachmentIds { get; set; }=[];
    public EvidenceConfidence Confidence { get; set; }
}
public static class MemorySchema
{
    public const string Version="memory-1";
    public static JsonObject Create()
    {
        JsonObject String()=>new(){{"type","string"}};
        JsonObject Enum<T>() where T:System.Enum=>new(){{"type","string"},{"enum",new JsonArray(System.Enum.GetNames(typeof(T)).Select(s=>(JsonNode?)JsonValue.Create(s)).ToArray())}};
        var properties=new JsonObject{{"kind",Enum<MemoryKind>()},{"value",String()},{"evidence",Enum<MemoryEvidence>()},{"quote",String()},
            {"sourceMessageIds",new JsonObject{{"type","array"},{"items",String()}}},{"sourceAttachmentIds",new JsonObject{{"type","array"},{"items",String()}}},{"confidence",Enum<EvidenceConfidence>()}};
        var item=new JsonObject{{"type","object"},{"additionalProperties",false},{"properties",properties},{"required",new JsonArray(properties.Select(p=>(JsonNode?)JsonValue.Create(p.Key)).ToArray())}};
        return new(){{"type","object"},{"additionalProperties",false},{"properties",new JsonObject{{"items",new JsonObject{{"type","array"},{"items",item}}}}},{"required",new JsonArray("items")}};
    }
    public static IReadOnlyList<MemoryProposal> Parse(string json)
    {
        using(var document=JsonDocument.Parse(json))
        {
            var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=1||!root.TryGetProperty("items",out var items)||items.ValueKind!=JsonValueKind.Array)throw new ProviderException("memory_schema","Schema memoria incompleto.");
            string[] required=["kind","value","evidence","quote","sourceMessageIds","sourceAttachmentIds","confidence"];
            foreach(var item in items.EnumerateArray())if(item.ValueKind!=JsonValueKind.Object||item.EnumerateObject().Count()!=required.Length||required.Any(k=>!item.TryGetProperty(k,out _)))throw new ProviderException("memory_schema","Proposta memoria incompleta.");
        }
        var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues:false));
        var batch=JsonSerializer.Deserialize<Batch>(json,options)??throw new ProviderException("memory_schema","Memoria strutturata non valida.");
        if(batch.Items.Count>30)throw new ProviderException("memory_schema","Troppe proposte di memoria.");return batch.Items;
    }
    private sealed class Batch { public List<MemoryProposal> Items { get; set; }=[]; }
}
public static class MemoryPolicy
{
    public static IReadOnlyList<TechnicalMemory> ApplyProposals(RepairCase item,PreparedTurn turn,IReadOnlyList<MemoryProposal> proposals,IReadOnlyList<Classification> taxonomy)
    {
        if(item.Id!=turn.CaseId)throw new ArgumentException("Memoria associata alla lavorazione errata.");
        var result=new List<TechnicalMemory>();
        foreach(var p in proposals)
        {
            if(string.IsNullOrWhiteSpace(p.Value)||p.Value.Length>2000||string.IsNullOrWhiteSpace(p.Quote)||p.Quote.Length>1000||!Enum.IsDefined(p.Kind)||!Enum.IsDefined(p.Evidence)||!Enum.IsDefined(p.Confidence))throw new ProviderException("memory_schema","Proposta di memoria non valida.");
            if(p.SourceMessageIds.Count+p.SourceAttachmentIds.Count==0 || p.SourceMessageIds.Any(id=>!turn.SourceMessages.ContainsKey(id)||item.Messages.All(m=>m.Id!=id)||(id!=turn.TriggerMessageId&&!turn.EvidenceText.Contains(id.ToString(),StringComparison.OrdinalIgnoreCase))) || p.SourceAttachmentIds.Any(id=>turn.Images.All(i=>i.AttachmentId!=id)||item.Attachments.All(a=>a.Id!=id)))
                throw new ProviderException("memory_source","Il modello ha indicato fonti mancanti, non inviate o di un'altra lavorazione. Nessuna proposta applicata.");
            if(p.Kind==MemoryKind.FaultClassification && taxonomy.All(c=>c.Id!=p.Value))throw new ProviderException("memory_classification","Classificazione inesistente: proposta rifiutata.");
            if(p.Kind==MemoryKind.RepairOutcome && !Enum.TryParse<RepairOutcome>(p.Value,out _))throw new ProviderException("memory_outcome","Esito di riparazione non valido.");
            var machineSource=p.SourceMessageIds.Any(id=>item.Messages.Any(m=>m.Id==id&&m.Role==ChatRole.System
                &&m.ContentType==MessageContentType.DiagnosticResult&&m.Source.StartsWith("Workbench:",StringComparison.Ordinal)
                &&Normalize(turn.SourceMessages[id]).Contains(Normalize(p.Quote),StringComparison.Ordinal)));
            var texts=p.SourceMessageIds.Select(id=>turn.SourceMessages[id]).ToList();
            var quoteGrounded=texts.Any(t=>Normalize(t).Contains(Normalize(p.Quote),StringComparison.Ordinal));
            var valueGrounded=texts.Any(t=>Normalize(t).Contains(Normalize(p.Value),StringComparison.Ordinal));
            var quoteWasSent=Normalize(turn.UserText).Contains(Normalize(p.Quote),StringComparison.Ordinal)||Normalize(turn.EvidenceText).Contains(Normalize(p.Quote),StringComparison.Ordinal);
            // Text-based auto-application is grounded in the reviewed outgoing content, never assistant prose.
            var auto=quoteGrounded&&quoteWasSent&&p.Confidence is EvidenceConfidence.Medium or EvidenceConfidence.High;
            if(machineSource || p.Evidence is MemoryEvidence.MachineCollected or MemoryEvidence.ConfirmedFinding or MemoryEvidence.VerifiedOutcome || p.Kind is MemoryKind.ConfirmedFinding or MemoryKind.RepairOutcome)auto=false;
            if(p.Kind==MemoryKind.Hypothesis)auto&=p.Evidence==MemoryEvidence.Hypothesis;
            else if(p.Kind==MemoryKind.NextAction)auto&=p.Evidence==MemoryEvidence.ProposedAction;
            else if(p.Kind==MemoryKind.FaultClassification)auto&=p.Evidence==MemoryEvidence.Hypothesis;
            else auto&=valueGrounded&&Normalize(turn.UserText+turn.EvidenceText).Contains(Normalize(p.Value),StringComparison.Ordinal)&&p.Evidence is MemoryEvidence.CustomerReported or MemoryEvidence.TechnicianReported;
            if(item.Memory.Any(m=>m.Kind==p.Kind && m.Value==p.Value && m.State is MemoryState.Applied or MemoryState.NeedsReview or MemoryState.Conflict))continue;
            var previous=CurrentValue(item,p.Kind);
            var conflict=previous.Length>0 && !Normalize(previous).Contains(Normalize(p.Value),StringComparison.Ordinal) && p.Kind is MemoryKind.Manufacturer or MemoryKind.DeviceModel or MemoryKind.OperatingSystem or MemoryKind.ConfirmedFinding or MemoryKind.RepairOutcome;
            if(p.Kind==MemoryKind.CaseTitle && !item.IsTitleProvisional)conflict=true;
            var memory=new TechnicalMemory{RepairCaseId=item.Id,Kind=p.Kind,Value=p.Value,Evidence=machineSource&&quoteWasSent?MemoryEvidence.MachineCollected:p.Evidence==MemoryEvidence.MachineCollected?MemoryEvidence.TechnicianReported:p.Evidence,Quote=p.Quote,SourceMessageIds=p.SourceMessageIds,SourceAttachmentIds=p.SourceAttachmentIds,
                Provider=turn.Settings.Provider,Model=turn.ResolvedMemoryModel??turn.Settings.EffectiveMemoryModel,Confidence=p.Confidence,PreviousValue=previous,State=conflict?MemoryState.Conflict:auto?MemoryState.Applied:MemoryState.NeedsReview};
            item.Memory.Add(memory);result.Add(memory);
            if(memory.State==MemoryState.Applied)Project(item,memory,taxonomy,false);
        }
        return result;
    }
    private static string Normalize(string s)=>string.Concat(s.Where(c=>!char.IsWhiteSpace(c))).ToUpperInvariant();
    public static string CurrentValue(RepairCase c,MemoryKind kind)=>kind switch
    {
        MemoryKind.Manufacturer=>c.Manufacturer,MemoryKind.DeviceModel=>c.Model,MemoryKind.OperatingSystem=>c.OperatingSystem,
        MemoryKind.ConfirmedFinding=>c.ConfirmedFindings,MemoryKind.RepairOutcome=>c.Outcome==RepairOutcome.Unknown?"":c.Outcome.ToString(),MemoryKind.CaseTitle=>c.Title,_=>""
    };
    public static void Project(RepairCase c,TechnicalMemory m,IReadOnlyList<Classification> taxonomy,bool reviewed)
    {
        if(!reviewed && m.State!=MemoryState.Applied)return;
        switch(m.Kind)
        {
            case MemoryKind.Manufacturer:c.Manufacturer=m.Value;break;
            case MemoryKind.DeviceModel:c.Model=m.Value;break;
            case MemoryKind.OperatingSystem:c.OperatingSystem=m.Value;break;
            case MemoryKind.CustomerSymptom:if(!c.ReportedIssue.Contains(m.Value,StringComparison.OrdinalIgnoreCase))c.ReportedIssue=(c.ReportedIssue+"\n"+m.Value).Trim();break;
            case MemoryKind.TechnicianObservation:if(!c.ObservedSymptoms.Contains(m.Value,StringComparison.OrdinalIgnoreCase))c.ObservedSymptoms=(c.ObservedSymptoms+"\n"+m.Value).Trim();break;
            case MemoryKind.NextAction:c.NextAction=m.Value;break;
            case MemoryKind.CaseTitle:if(reviewed||c.IsTitleProvisional)c.Title=m.Value.Length<=200?m.Value:m.Value[..200];break;
            case MemoryKind.ConfirmedFinding:if(reviewed)c.ConfirmedFindings=m.Value;break;
            case MemoryKind.RepairOutcome:if(reviewed&&Enum.TryParse<RepairOutcome>(m.Value,out var outcome))c.Outcome=outcome;break;
            case MemoryKind.FaultClassification:
                if(taxonomy.Any(t=>t.Id==m.Value)&&c.Classifications.All(a=>a.ClassificationId!=m.Value))c.Classifications.Add(new(){ClassificationId=m.Value,Evidence=EvidenceKind.SuspectedDiagnosis,Provenance=$"Memoria {m.Id}"});break;
        }
    }
}
