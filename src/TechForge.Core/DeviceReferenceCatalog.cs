namespace TechForge.Core;

// Public manufacturer reference data. These records are never observations about a repaired machine.
public sealed record DeviceReferenceCoverage(string Identity, string Specifications, string InteriorLayout);
public sealed record DeviceReferenceDocument(Guid Id, string Uri, string Title, string Kind, Guid SourceId,
    string Verification, int? FirstPdfPage = null, int? LastPdfPage = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPdf => System.Uri.TryCreate(Uri, UriKind.Absolute, out var uri) &&
        uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
}
public sealed record DeviceReferenceFact(string Key, string Value, Guid SourceId, int? PdfPage = null,
    string Scope = "DocumentedModelCapability", string Verification = "SourceReported");
public sealed record DeviceReferenceRecord(int SchemaVersion, Guid Id, string Manufacturer, string VendorProductKey,
    string ModelName, string ModelNameOrigin, string Kind, string[] Aliases, string SourceUri, Guid[] SourceIds,
    DeviceReferenceDocument[] Documentation, DeviceReferenceFact[] Facts, DeviceReferenceCoverage Coverage,
    DateTimeOffset FirstSeenAtUtc, DateTimeOffset UpdatedAtUtc);
public sealed record DeviceReferenceSource(int SchemaVersion, Guid Id, string Uri, DateTimeOffset RetrievedAtUtc,
    string Sha256, int HttpStatus, long ByteLength, string Role, string Rights, string? RetrievalRange = null);
public sealed record DeviceReferenceQuery(string Text, string? Manufacturer = null, string? Kind = null, int Limit = 20);
public sealed record DeviceReferenceHit(Guid Id, string Manufacturer, string ModelName, string Kind, string Match,
    DeviceReferenceCoverage Coverage, int DocumentCount, string SourceUri);
public sealed record DeviceReferenceResult(IReadOnlyList<DeviceReferenceHit> Items, string Notice);
public sealed record DeviceReferenceStatus(bool Available, int Devices, int Sources, int WithDocuments,
    IReadOnlyDictionary<string, int> Manufacturers, DateTimeOffset? LatestSourceUtc, string Notice);
public sealed record DeviceReferenceDetail(DeviceReferenceRecord Record, DeviceReferenceSource[] Sources);

public static class DeviceReferenceLinks
{
    public static bool IsManufacturerHttps(string? text) => Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo) &&
        new[] { "asus.com", "dell.com", "hp.com", "lenovo.com", "apple.com", "acer.com", "msi.com", "frameworkcomputer.com",
            "samsung.com", "lg.com", "panasonic.com", "panasonic.net", "fujitsu.com", "dynabook.com", "gigabyte.com", "razer.com", "microsoft.com", "frame.work" }
        .Any(domain => uri.IdnHost.Equals(domain, StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith('.' + domain, StringComparison.OrdinalIgnoreCase));
}

public interface IDeviceReferenceCatalog
{
    Task<DeviceReferenceResult> SearchAsync(DeviceReferenceQuery query, CancellationToken token = default);
    Task<DeviceReferenceRecord?> GetAsync(Guid id, CancellationToken token = default);
    Task<IReadOnlyList<DeviceReferenceSource>> SourcesAsync(Guid id, CancellationToken token = default);
    Task<DeviceReferenceStatus> StatusAsync(CancellationToken token = default);
}
