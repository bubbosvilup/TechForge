namespace TechForge.Core;

public sealed record ManufacturerDocumentRequest(Guid DeviceId, Guid DocumentId, string Query);
public sealed record ManufacturerDocumentPassage(int PdfPage, string Text, int MatchedTerms);
public sealed record ManufacturerDocumentResult(string SourceUri, string Sha256, DateTimeOffset RetrievedAtUtc,
    string ModelName, IReadOnlyList<ManufacturerDocumentPassage> Passages, string Notice);

public interface IManufacturerDocumentation
{
    Task<ManufacturerDocumentResult> ReadAsync(ManufacturerDocumentRequest request, CancellationToken token = default);
}
