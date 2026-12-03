using TechForge.Core;
namespace TechForge.App;

public enum ComposerMode { Text, Note, Command, DiagnosticResult }
public sealed class FinishCaseEdit
{
    public RepairOutcome Outcome { get; set; }
}
public sealed record MessageView(ChatMessage Message, IReadOnlyList<AttachmentItem> Images, string? DiagnosticSummary = null)
{
    public string Author => Message.Kind == MessageKind.ImportedMessage ? Message.Role switch
    {
        ChatRole.Assistant=>"ASSISTENTE IMPORTATO",ChatRole.Technician=>"UTENTE IMPORTATO",_=>"DOCUMENTO IMPORTATO"
    } : Message.Role switch
    {
        ChatRole.Assistant => "ASSISTENTE · "+Message.Provider,
        ChatRole.System => Message.ContentType == MessageContentType.DiagnosticResult ? "OSSERVAZIONE DEL DISPOSITIVO" : "EVENTO DI SISTEMA",
        _ => Message.Kind == MessageKind.TechnicalNote ? "TECNICO · NOTA LOCALE" : "TECNICO"
    };
    public string Detail => Message.Imported is { } source
        ? $"Sorgente: {source.SourceAtUtc?.ToString("u")??"data ignota"} · importato {source.ImportedAtUtc:u}"
        : $"{Message.CreatedAtUtc:dd MMM yyyy · HH:mm} UTC · {Message.Source} {Message.Model}";
    public string CompletionNotice => Message.Completion switch{MessageCompletion.Cancelled=>"ANNULLATA · risposta parziale",MessageCompletion.Interrupted=>"INTERROTTA · ripristinata dopo chiusura",MessageCompletion.Failed=>"RICHIESTA FALLITA · nessuna risposta completa",MessageCompletion.Incomplete=>"INCOMPLETA · non trattare come risposta finale",_=>""};
    public IReadOnlyList<ConversationSegment> Segments => ConversationContent.Parse(Message.Content, Message.ContentType);
    public bool IsDiagnostic => Message.ContentType == MessageContentType.DiagnosticResult;
    public string ContentLabel => Message.ContentType switch
    {
        MessageContentType.Command => "Comando / codice · sola consultazione",
        MessageContentType.ToolRequest => "Richiesta strumento · esecuzione non disponibile",
        MessageContentType.DiagnosticResult => DiagnosticSummary ?? "Risultato diagnostico · espandi per leggere",
        MessageContentType.FileAttachment => "Riferimento a un file",
        MessageContentType.Image => "Immagine",
        _ => ""
    };

}
public sealed record DiagnosticCard(DiagnosticTest Test);
public sealed record ConversationEvent(CaseEvent Event);
