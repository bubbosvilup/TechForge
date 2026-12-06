using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class ManufacturerDocumentationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "TechForge.Documentation.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExplicitPublicPdfReadPreservesPageHashAndCacheWithoutSendingCaseInformation()
    {
        string sources = Path.Combine(root, "sources");
        var fixture = await ReferenceFixture.WriteAsync(sources);
        byte[] pdf = Pdf("SYNTHETIC memory slots and battery connector");
        var sourcePath = Path.Combine(sources, "sources.jsonl");
        var provenance = JsonSerializer.Deserialize<DeviceReferenceSource>((await File.ReadAllTextAsync(sourcePath)).Trim(), ReferenceFixture.Json)!;
        await File.WriteAllTextAsync(sourcePath, JsonSerializer.Serialize(provenance with
            { Sha256 = Convert.ToHexString(SHA256.HashData(pdf)), ByteLength = pdf.Length }, ReferenceFixture.Json) + "\n");
        var records = (await File.ReadAllLinesAsync(Path.Combine(sources, "devices.jsonl"))).Select(line =>
            JsonSerializer.Deserialize<DeviceReferenceRecord>(line, ReferenceFixture.Json)!).ToArray();
        await File.WriteAllLinesAsync(Path.Combine(sources, "devices.jsonl"), records.Select(record =>
            JsonSerializer.Serialize(record with { Documentation = record.Documentation.Select(document => document with { LastPdfPage = 1 }).ToArray() }, ReferenceFixture.Json)));
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = sources }, new() { DirectoryPath = root });
        var model = (await catalog.GetAsync(fixture.Intel))!;
        var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) });
        using var http = new HttpClient(handler);
        using var service = new ManufacturerDocumentation(catalog, new() { DirectoryPath = root }, http);
        var query = new ManufacturerDocumentRequest(model.Id, model.Documentation[0].Id, "memory battery");
        var first = await service.ReadAsync(query);
        var passage = Assert.Single(first.Passages);
        Assert.Equal(1, passage.PdfPage);
        Assert.Equal(2, passage.MatchedTerms);
        Assert.Contains("SYNTHETIC", passage.Text);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(pdf)), first.Sha256);
        Assert.Equal(TimeSpan.Zero, first.RetrievedAtUtc.Offset);
        var second = await service.ReadAsync(query);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(model.Documentation[0].Uri, handler.LastUri);
        Assert.False(handler.HadSensitiveHeaders);
        Assert.Empty((await service.ReadAsync(query with { Query = "missingword" })).Passages);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync(query with { DocumentId = Guid.NewGuid() }));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ReplacedManufacturerPdfCannotReuseCataloguedPagesOrModelAssociation()
    {
        var source = Path.Combine(root, "sources");
        var fixture = await ReferenceFixture.WriteAsync(source); // Deliberately different expected hash.
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = source }, new() { DirectoryPath = root });
        var model = (await catalog.GetAsync(fixture.Intel))!;
        var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Pdf("SYNTHETIC changed manual")) });
        using var http = new HttpClient(handler);
        using var service = new ManufacturerDocumentation(catalog, new() { DirectoryPath = root }, http);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync(new(model.Id, model.Documentation[0].Id, "memory")));
        Assert.Contains("versione catalogata", error.Message);
        Assert.Equal(1, handler.Calls);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "ReferenceDocuments")));
    }

    [Theory]
    [InlineData("redirect")]
    [InlineData("html")]
    [InlineData("too-large")]
    public async Task RejectsRedirectDisguisedContentAndOversizedPublicDocumentsWithoutRetry(string invalid)
    {
        var sources = Path.Combine(root, "sources");
        var fixture = await ReferenceFixture.WriteAsync(sources);
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = sources }, new() { DirectoryPath = root });
        var model = (await catalog.GetAsync(fixture.Intel))!;
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage(invalid == "redirect" ? HttpStatusCode.Redirect : HttpStatusCode.OK)
                { Content = new ByteArrayContent("<html>not a PDF</html>"u8.ToArray()) };
            if (invalid == "redirect") response.Headers.Location = new("http://127.0.0.1/private");
            if (invalid == "too-large") response.Content.Headers.ContentLength = 129 * 1024 * 1024;
            return response;
        });
        using var http = new HttpClient(handler);
        using var service = new ManufacturerDocumentation(catalog, new() { DirectoryPath = root }, http);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync(new(model.Id, model.Documentation[0].Id, "memory")));
        Assert.Equal(1, handler.Calls);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "ReferenceDocuments")));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        internal int Calls;
        internal string? LastUri;
        internal bool HadSensitiveHeaders;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            LastUri = request.RequestUri!.AbsoluteUri;
            HadSensitiveHeaders |= request.Content is not null || request.Headers.Authorization is not null || request.Headers.Contains("Cookie");
            return Task.FromResult(response(request));
        }
    }

    private static byte[] Pdf(string text)
    {
        using var stream = new MemoryStream();
        void Line(string value) => stream.Write(Encoding.ASCII.GetBytes(value + "\n"));
        Line("%PDF-1.4");
        string commands = $"BT /F1 14 Tf 50 110 Td ({text}) Tj ET\n";
        string[] objects = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 200] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {commands.Length} >>\nstream\n{commands}endstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"];
        var offsets = new List<long>();
        foreach (var value in objects) { offsets.Add(stream.Position); Line($"{offsets.Count} 0 obj\n{value}\nendobj"); }
        var xref = stream.Position;
        Line("xref\n0 6\n0000000000 65535 f ");
        foreach (var offset in offsets) Line($"{offset:D10} 00000 n ");
        Line($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return stream.ToArray();
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
