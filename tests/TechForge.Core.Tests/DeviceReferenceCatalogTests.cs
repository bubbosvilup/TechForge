using System.Text.Json;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class DeviceReferenceCatalogTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "TechForge.Reference.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SearchKeepsIntelAmdVariantsSeparateAndReturnsOriginalSourceProvenance()
    {
        var source = Path.Combine(root, "public-sources");
        var fixture = await ReferenceFixture.WriteAsync(source);
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = source }, new() { DirectoryPath = Path.Combine(root, "data") });
        var results = await catalog.SearchAsync(new("ThinkPad T14 Gen 5 (Intel)", "Lenovo"));
        var exact = Assert.Single(results.Items);
        Assert.Equal(fixture.Intel, exact.Id);
        Assert.Equal("ExactModelName", exact.Match);
        Assert.Equal("Unavailable", exact.Coverage.InteriorLayout);
        Assert.Equal(2, (await catalog.SearchAsync(new("ThinkPad T14 Gen 5"))).Items.Count);
        Assert.Empty((await catalog.SearchAsync(new("ThinkPad T14 Gen 6 Intel"))).Items);
        Assert.Empty((await catalog.SearchAsync(new("ThinkPad T14s Gen 5 Intel"))).Items);
        var record = await catalog.GetAsync(exact.Id);
        Assert.Equal("DocumentedModelCapability", Assert.Single(record!.Facts).Scope);
        Assert.Equal(fixture.Source, Assert.Single(await catalog.SourcesAsync(exact.Id)).Id);
        var status = await catalog.StatusAsync();
        Assert.True(status.Available);
        Assert.Equal(2, status.Devices);
        Assert.Equal(1, status.Sources);
        Assert.Equal(2, status.WithDocuments);
        Assert.Equal(2, status.Manufacturers["Lenovo"]);
        Assert.Empty((await catalog.SearchAsync(new("\" OR *; DROP TABLE Devices; --"))).Items);
        Assert.Equal(2, (await catalog.StatusAsync()).Devices);
    }

    [Fact]
    public async Task FailedPublicIndexImportPreservesCaseBytesAndPriorDerivedIndex()
    {
        var source = Path.Combine(root, "public-sources");
        await ReferenceFixture.WriteAsync(source);
        var data = new LocalDataOptions { DirectoryPath = Path.Combine(root, "data") };
        Directory.CreateDirectory(data.DirectoryPath);
        var caseFile = Path.Combine(data.DirectoryPath, "techforge.db");
        var sentinel = "SYNTHETIC CASE BYTES THAT THE REFERENCE INDEX MUST NEVER OPEN"u8.ToArray();
        await File.WriteAllBytesAsync(caseFile, sentinel);
        var valid = new DeviceReferenceCatalog(new() { DirectoryPath = source }, data);
        Assert.True((await valid.StatusAsync()).Available);
        var index = Path.Combine(data.DirectoryPath, "ReferenceCatalog", "device-reference-index.sqlite");
        var prior = await File.ReadAllBytesAsync(index);
        var recordPath = Path.Combine(source, "devices.jsonl");
        var lines = await File.ReadAllLinesAsync(recordPath);
        var record = JsonSerializer.Deserialize<DeviceReferenceRecord>(lines[0], ReferenceFixture.Json)!;
        lines[0] = JsonSerializer.Serialize(record with { SourceIds = [Guid.NewGuid()] }, ReferenceFixture.Json);
        await File.WriteAllLinesAsync(recordPath, lines);
        var invalid = new DeviceReferenceCatalog(new() { DirectoryPath = source }, data);
        Assert.False((await invalid.StatusAsync()).Available);
        Assert.Equal(sentinel, await File.ReadAllBytesAsync(caseFile));
        Assert.Equal(prior, await File.ReadAllBytesAsync(index));
    }

    [Fact]
    public async Task MissingExplicitSourceRootDoesNotRedirectOrCreateAReplacementDatabase()
    {
        var data = Path.Combine(root, "configured-data");
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = Path.Combine(root, "missing") }, new() { DirectoryPath = data });
        Assert.False((await catalog.StatusAsync()).Available);
        Assert.False(Directory.Exists(data));
    }

    [Fact]
    public async Task UnknownDatabaseAtDerivedCachePathIsPreservedInsteadOfRecreated()
    {
        var source = Path.Combine(root, "public-sources");
        await ReferenceFixture.WriteAsync(source);
        var data = new LocalDataOptions { DirectoryPath = Path.Combine(root, "data") };
        var cache = Path.Combine(data.DirectoryPath, "ReferenceCatalog");
        Directory.CreateDirectory(cache);
        var path = Path.Combine(cache, "device-reference-index.sqlite");
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path + ";Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE UnrelatedData(Value TEXT); INSERT INTO UnrelatedData VALUES('SYNTHETIC FOREIGN DATABASE')";
            await command.ExecuteNonQueryAsync();
        }
        var before = await File.ReadAllBytesAsync(path);
        var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = source }, data);
        Assert.False((await catalog.StatusAsync()).Available);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData("https://download.lenovo.com/reference/manual.pdf", true)]
    [InlineData("https://h10032.www1.hp.com/ctg/Manual/manual.pdf", true)]
    [InlineData("https://dlcdnets.asus.com/manual.pdf", true)]
    [InlineData("http://support.hp.com/manual.pdf", false)]
    [InlineData("https://support.hp.com.evil.invalid/manual.pdf", false)]
    [InlineData("https://user:password@support.hp.com/manual.pdf", false)]
    [InlineData("https://127.0.0.1/manual.pdf", false)]
    public void SourceLinksAreManufacturerHttpsOnly(string uri, bool accepted) => Assert.Equal(accepted, DeviceReferenceLinks.IsManufacturerHttps(uri));

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}

internal static class ReferenceFixture
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static async Task<(Guid Intel, Guid Amd, Guid Source)> WriteAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var sourceId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var source = new DeviceReferenceSource(1, sourceId, "https://psref.lenovo.com/synthetic-fixture.pdf", now,
            new string('a', 64), 200, 400, "SYNTHETIC TEST SOURCE", "Synthetic test fixture only.");
        await File.WriteAllTextAsync(Path.Combine(directory, "sources.jsonl"), JsonSerializer.Serialize(source, Json) + "\n");
        var records = new[] { "Intel", "AMD" }.Select(platform => new DeviceReferenceRecord(1, Guid.NewGuid(), "Lenovo",
            "synthetic:t14:" + platform, "ThinkPad T14 Gen 5 (" + platform + ")", "SYNTHETIC FIXTURE", "Notebook", [], source.Uri,
            [sourceId], [new(Guid.NewGuid(), source.Uri, "SYNTHETIC specification", "ManufacturerSpecifications", sourceId, "Fetched", 1, 2)],
            [new("Memory Slots", "Two synthetic slots; not a machine observation", sourceId, 1)],
            new("DocumentVerified", "DocumentLinked", "Unavailable"), now, now)).ToArray();
        await File.WriteAllLinesAsync(Path.Combine(directory, "devices.jsonl"), records.Select(record => JsonSerializer.Serialize(record, Json)));
        return (records[0].Id, records[1].Id, sourceId);
    }
}
