using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using TechForge.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace TechForge.Infrastructure;

/// <summary>Explicit, public manufacturer PDF retrieval on Hub. No case context or provider credentials leave Hub.</summary>
public sealed partial class ManufacturerDocumentation(IDeviceReferenceCatalog catalog, LocalDataOptions data,
    HttpClient? transport = null) : IManufacturerDocumentation, IDisposable
{
    private readonly HttpClient http = transport ?? new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false, Credentials = null })
        { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim reading = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int MaximumBytes = 128 * 1024 * 1024;

    public async Task<ManufacturerDocumentResult> ReadAsync(ManufacturerDocumentRequest request, CancellationToken token = default)
    {
        if (request.Query is null || request.Query.Length is < 2 or > 200)
            throw new ArgumentException("Indicare cosa cercare nel manuale (2–200 caratteri).");
        var model = await catalog.GetAsync(request.DeviceId, token) ?? throw new InvalidDataException("Modello non presente nel catalogo.");
        var document = model.Documentation.SingleOrDefault(item => item.Id == request.DocumentId)
            ?? throw new InvalidDataException("Documento non associato al modello selezionato.");
        if (!DeviceReferenceLinks.IsManufacturerHttps(document.Uri) ||
            !new Uri(document.Uri).AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Questo riferimento è una pagina web. Aprila nel browser per consultare i documenti del produttore.");
        var sourceReference = (await catalog.SourcesAsync(model.Id, token)).SingleOrDefault(source => source.Id == document.SourceId);
        string? expectedHash = document.Verification == "Fetched" && sourceReference?.Uri == document.Uri ? sourceReference.Sha256 : null;
        void CheckVersion(string digest)
        {
            if (expectedHash is not null && !string.Equals(expectedHash, digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Il PDF non coincide con la versione catalogata. Pagine e associazione al modello richiedono una nuova verifica; consultare la fonte nel browser.");
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(120));
        await reading.WaitAsync(lifetime.Token);
        try
        {
            string directory = Path.Combine(Path.GetFullPath(data.DirectoryPath), "ReferenceDocuments");
            Directory.CreateDirectory(directory);
            string key = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(document.Uri)));
            string metadata = Path.Combine(directory, key + ".json");
            CachedDocument cached;
            if (File.Exists(metadata))
            {
                if (new FileInfo(metadata).Length > 20 * 1024 * 1024) throw new InvalidDataException("Cache del manuale oltre il limite.");
                cached = JsonSerializer.Deserialize<CachedDocument>(await File.ReadAllTextAsync(metadata, lifetime.Token), Json)
                    ?? throw new InvalidDataException("Cache del manuale non valida; nessuna ricreazione automatica.");
                if (cached.Uri != document.Uri || cached.Sha256 is not { Length: 64 } || !cached.Sha256.All(char.IsAsciiHexDigit) ||
                    cached.Pages is not { Length: > 0 and <= 1000 } || cached.Pages.Any(page => page is null || page.Length > 24000))
                    throw new InvalidDataException("Provenienza della cache del manuale non valida.");
            }
            else
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, document.Uri);
                message.Headers.UserAgent.ParseAdd("TechForgeDocumentation/0.1");
                using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, lifetime.Token);
                if (response.StatusCode is >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest)
                    throw new InvalidDataException("Il produttore ha reindirizzato il documento. Verificare il nuovo riferimento nel browser.");
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaximumBytes)
                    throw new InvalidDataException("Manuale oltre il limite di 128 MB: consultarlo nel browser.");
                await using var source = await response.Content.ReadAsStreamAsync(lifetime.Token);
                using var buffer = new MemoryStream();
                byte[] block = new byte[65536];
                while (await source.ReadAsync(block, lifetime.Token) is var count && count != 0)
                {
                    if (buffer.Length + count > MaximumBytes) throw new InvalidDataException("Manuale oltre il limite di 128 MB.");
                    buffer.Write(block, 0, count);
                }
                byte[] bytes = buffer.ToArray();
                if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) throw new InvalidDataException("Il produttore non ha restituito un PDF.");
                CheckVersion(Convert.ToHexString(SHA256.HashData(bytes)));
                cached = await Task.Run(() => Extract(document.Uri, bytes, lifetime.Token), lifetime.Token);
                string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".partial");
                await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(cached, Json), lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                File.Move(temporary, metadata, false);
            }
            CheckVersion(cached.Sha256);
            if (document.FirstPdfPage > cached.Pages.Length || document.LastPdfPage > cached.Pages.Length)
                throw new InvalidDataException("L’intervallo di pagine catalogato non è presente in questo PDF. Riferimento da verificare nella fonte originale.");
            var terms = Words().Matches(request.Query.ToLowerInvariant()).Select(match => match.Value).Distinct().Take(24).ToArray();
            int first = Math.Max(1, document.FirstPdfPage ?? 1), last = Math.Min(cached.Pages.Length, document.LastPdfPage ?? cached.Pages.Length);
            var passages = Enumerable.Range(0, cached.Pages.Length).Where(index => index + 1 >= first && index + 1 <= last)
                .Select(index => Passage(index + 1, cached.Pages[index], terms)).Where(passage => passage.MatchedTerms > 0)
                .OrderByDescending(passage => passage.MatchedTerms).ThenBy(passage => passage.PdfPage).Take(8).ToArray();
            return new(document.Uri, cached.Sha256, cached.RetrievedAtUtc, model.ModelName, passages,
                passages.Length == 0 ? "Nessun passaggio testuale trovato. Il PDF può richiedere consultazione visiva; nessuna geometria ricostruita automaticamente." :
                "Estratti del manuale del modello, non osservazioni del PC. Numeri di pagina PDF; verificare varianti e figure nella fonte originale. Nessun invio all’AI.");
        }
        finally { reading.Release(); }
    }

    private static CachedDocument Extract(string uri, byte[] bytes, CancellationToken token)
    {
        using var document = PdfDocument.Open(bytes);
        if (document.NumberOfPages is < 1 or > 1000) throw new InvalidDataException("Numero di pagine non supportato.");
        var pages = new List<string>();
        int total = 0;
        foreach (var page in document.GetPages())
        {
            token.ThrowIfCancellationRequested();
            string text = ContentOrderTextExtractor.GetText(page);
            if (text.Length > 24000) text = text[..24000];
            total += text.Length;
            if (total > 8 * 1024 * 1024) throw new InvalidDataException("Testo del manuale oltre il limite.");
            pages.Add(text);
        }
        return new(uri, Convert.ToHexString(SHA256.HashData(bytes)), DateTimeOffset.UtcNow, pages.ToArray());
    }

    private static ManufacturerDocumentPassage Passage(int page, string text, string[] terms)
    {
        string normalized = text.ToLowerInvariant();
        var matches = terms.Where(term => Words().Matches(normalized).Any(word => word.Value == term)).ToArray();
        int position = matches.Length == 0 ? 0 : matches.Min(term => normalized.IndexOf(term, StringComparison.Ordinal));
        int start = Math.Max(0, position - 180), length = Math.Min(1600, text.Length - start);
        return new(page, (start > 0 ? "…" : "") + text.Substring(start, length) + (start + length < text.Length ? "…" : ""), matches.Length);
    }
    [GeneratedRegex("[\\p{L}\\p{Nd}]+", RegexOptions.CultureInvariant)] private static partial Regex Words();
    private sealed record CachedDocument(string Uri, string Sha256, DateTimeOffset RetrievedAtUtc, string[] Pages);
    public void Dispose() { if (transport is null) http.Dispose(); reading.Dispose(); }
}
