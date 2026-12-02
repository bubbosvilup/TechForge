using System.Text.Json.Serialization;
namespace TechForge.Core;

public enum RepairStatus { AwaitingDiagnosis, Diagnosing, AwaitingAuthorization, AwaitingParts, InRepair, Completed, Archived, Testing, Unrepairable }
public enum RepairPriority { Low, Normal, High, Urgent }
public enum DeviceCategory { Desktop, Laptop, Workstation, Other }
public enum EvidenceKind { ConfirmedFact, UnverifiedObservation, SuspectedDiagnosis, VerifiedOutcome }
public enum DiagnosticResult { NotRun, Passed, Failed, Inconclusive }
public enum ChatRole { Technician, Assistant, System }
public enum RepairOutcome { Unknown, Repaired, PartiallyResolved, NotRepaired, CustomerDeclined, NoFaultReproduced, InterventionCancelled }
public enum MessageKind { UserMessage, AssistantMessage, ImportedMessage, TechnicalNote }
// Text is zero so existing milestone-02 JSON remains readable without a schema migration.
public enum MessageContentType { Text, Image, FileAttachment, Command, ToolRequest, DiagnosticResult, SystemEvent, ImportedContent }
public enum VerificationStatus { Unverified, Supported, Rejected, Confirmed }
public enum EvidenceConfidence { Unknown, Low, Medium, High }
public enum CaseEventType { Created, MetadataUpdated, PriorityChanged, StatusChanged, NoteAdded, MessageAdded, TestRecorded, HypothesisUpdated, AttachmentAdded, AttachmentRemoved, Completed, Reopened, Archived, OutcomeChanged, ClassificationUpdated, HardwareUpdated, InterventionRecorded, MemoryUpdated }

public abstract class Entity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class RepairCase : Entity
{
    public string Title { get; set; } = "Nuova lavorazione";
    public string Reference { get; set; } = "";
    public bool IsTitleProvisional { get; set; }
    public bool CreatedByImport { get; init; }
    public DateTimeOffset? ConfirmedReceiptAtUtc { get; init; }
    public DateTimeOffset? ImportedRepairAtUtc { get; init; }
    public DateTimeOffset? ImportedOutcomeAtUtc { get; init; }
    public string OriginalWorkOrderReference { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string OperatingSystem { get; set; } = "";
    public string ReportedIssue { get; set; } = "";
    public string ObservedSymptoms { get; set; } = "";
    public string ConfirmedFindings { get; set; } = "";
    public string CurrentHypothesis { get; set; } = "";
    public string ConfirmedDiagnosis { get; set; } = "";
    public string NextAction { get; set; } = "";
    public string TechnicalNotes { get; set; } = "";
    public RepairOutcome Outcome { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public long Revision { get; set; }
    [JsonInclude] public RepairStatus PreviousStatus { get; private set; }
    public bool IsArchived => Status == RepairStatus.Archived;
    public DeviceCategory Category { get; set; }
    [JsonInclude] public RepairStatus Status { get; private set; } = RepairStatus.AwaitingDiagnosis;
    public RepairPriority Priority { get; set; } = RepairPriority.Normal;
    [JsonInclude] public DateTimeOffset? CompletedAtUtc { get; private set; }
    public DiagnosticInvestigation? Investigation { get; set; }
    public List<DiagnosticHypothesis> Hypotheses { get; set; } = [];
    public List<DiagnosticTest> Tests { get; set; } = [];
    public List<ChatMessage> Messages { get; set; } = [];
    public List<Attachment> Attachments { get; set; } = [];
    public List<HardwareComponent> Hardware { get; set; } = [];
    public List<CaseEvent> Events { get; set; } = [];
    public List<CaseClassification> Classifications { get; set; } = [];
    public List<RepairIntervention> Interventions { get; set; } = [];
    public List<TechnicalMemory> Memory { get; set; } = [];

    public void ChangeStatus(RepairStatus status)
    {
        if (Status == status) return;
        if (IsArchived && status != RepairStatus.Diagnosing)
            throw new InvalidOperationException("Riaprire la lavorazione prima di modificarne lo stato.");
        var now = DateTimeOffset.UtcNow;
        var old = Status;
        var type = status == RepairStatus.Archived ? CaseEventType.Archived :
            status is RepairStatus.Completed or RepairStatus.Unrepairable ? CaseEventType.Completed :
            old is RepairStatus.Completed or RepairStatus.Unrepairable or RepairStatus.Archived ? CaseEventType.Reopened : CaseEventType.StatusChanged;
        Events.Add(new CaseEvent { RepairCaseId = Id, Type = type, Description = "Cambio stato", OldValue = old.ToString(), NewValue = status.ToString(), CreatedAtUtc = now });
        PreviousStatus = old;
        Status = status;
        CompletedAtUtc = status is RepairStatus.Completed or RepairStatus.Unrepairable ? now : status is RepairStatus.Archived ? CompletedAtUtc : null;
        UpdatedAtUtc = now;
    }
    public void Reopen() => ChangeStatus(RepairStatus.Diagnosing);
    public ChatMessage AddTechnicianMessage(string content, MessageKind kind = MessageKind.UserMessage, MessageContentType contentType = MessageContentType.Text)
    {
        if (IsArchived) throw new InvalidOperationException("Riaprire la conversazione prima di aggiungere messaggi.");
        if (string.IsNullOrWhiteSpace(content)) throw new ArgumentException("Scrivere un messaggio prima di salvarlo.");
        if (kind is not MessageKind.UserMessage and not MessageKind.TechnicalNote)
            throw new ArgumentException("Questo comando salva soltanto contenuti del tecnico.");
        if (contentType is not MessageContentType.Text and not MessageContentType.Command and not MessageContentType.DiagnosticResult)
            throw new ArgumentException("Tipo di contenuto manuale non supportato.");
        var message = new ChatMessage { RepairCaseId = Id, Content = content.Trim(), Kind = kind, ContentType = contentType, Role = ChatRole.Technician };
        Messages.Add(message); return message;
    }
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Title)) throw new ArgumentException("Inserire un titolo per la lavorazione.");
        if (Title.Length > 200) throw new ArgumentException("Il titolo può contenere al massimo 200 caratteri.");
        if (!Enum.IsDefined(Status) || !Enum.IsDefined(Priority) || !Enum.IsDefined(Category) || !Enum.IsDefined(Outcome))
            throw new ArgumentException("Stato, priorità, categoria o esito non valido.");
    }
}

public sealed class DiagnosticTest : Entity
{
    public Guid RepairCaseId { get; init; }
    public string Name { get; set; } = "";
    public DiagnosticResult Result { get; set; }
    public string Notes { get; set; } = "";
    public string Procedure { get; set; } = "";
    public DateTimeOffset PerformedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ObservedResult { get; set; } = "";
    public string Interpretation { get; set; } = "";
    public Guid? AttachmentId { get; set; }
    public Guid? SourceMessageId { get; set; }
    public EvidenceConfidence Confidence { get; set; }
}
public sealed class DiagnosticHypothesis : Entity
{
    public Guid RepairCaseId { get; init; }
    public string Description { get; set; } = "";
    public EvidenceKind Evidence { get; set; } = EvidenceKind.SuspectedDiagnosis;
    public string SupportingEvidence { get; set; } = "";
    public string ContradictoryEvidence { get; set; } = "";
    public string SourceReferences { get; set; } = "";
    public VerificationStatus Verification { get; set; }
    public List<Guid> SourceMessageIds { get; set; } = [];
    public List<Guid> AttachmentIds { get; set; } = [];
}
public sealed class ChatMessage : Entity
{
    public ImportedProvenance? Imported { get; init; }
    public MessageCompletion Completion { get; init; }
    public Guid? AiRequestId { get; init; }
    public string Provider { get; init; } = "";
    public string Model { get; init; } = "";
    public List<WebCitation> Citations { get; init; } = [];
    public Guid RepairCaseId { get; init; }
    public ChatRole Role { get; init; }
    public string Content { get; init; } = "";
    public EvidenceKind Evidence { get; init; } = EvidenceKind.UnverifiedObservation;
    public MessageKind Kind { get; init; } = MessageKind.TechnicalNote;
    public MessageContentType ContentType { get; init; }
    public long Sequence { get; set; }
    public string Source { get; init; } = "Desktop";
    public List<Guid> AttachmentIds { get; set; } = [];
}
public sealed class Attachment : Entity
{
    public Guid RepairCaseId { get; init; }
    public string RelativePath { get; init; } = "";
    public string MediaType { get; init; } = "application/octet-stream";
    public string OriginalName { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long SizeBytes { get; init; }
    public string Source { get; init; } = "Desktop";
}
public sealed class HardwareComponent : Entity
{
    public Guid RepairCaseId { get; init; }
    public string Type { get; set; } = "";
    public string Description { get; set; } = "";
    public EvidenceKind Evidence { get; set; } = EvidenceKind.UnverifiedObservation;
}
public sealed class CaseEvent : Entity
{
    public Guid RepairCaseId { get; init; }
    public string Description { get; init; } = "";
    public CaseEventType Type { get; init; }
    public string OldValue { get; init; } = "";
    public string NewValue { get; init; } = "";
    public Guid? RelatedEntityId { get; init; }
}

public sealed class Classification
{
    public string Id { get; set; } = "";
    public string Group { get; set; } = "";
    public string Label { get; set; } = "";
}
public sealed class CaseClassification
{
    public string ClassificationId { get; set; } = "";
    public EvidenceKind Evidence { get; set; } = EvidenceKind.SuspectedDiagnosis;
    public string Provenance { get; set; } = "";
}
public sealed class RepairIntervention : Entity
{
    public Guid RepairCaseId { get; init; }
    public string Description { get; set; } = "";
    public string Result { get; set; } = "";
}
public sealed class KnowledgeEntry : Entity
{
    public Guid SourceRepairCaseId { get; init; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public EvidenceKind Evidence { get; set; } = EvidenceKind.VerifiedOutcome;
}
