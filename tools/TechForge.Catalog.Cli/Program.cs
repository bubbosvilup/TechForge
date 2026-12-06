using System.Text.Json;
using TechForge.Core;
using TechForge.Infrastructure;

if (args.Length == 0 || args[0] is not ("validate" or "search" or "document"))
{
    Console.Error.WriteLine("TechForge public reference catalogue: validate|search|document --source <directory> [--cache <directory>] [--query <model/terms>] [--device <id> --document <id>]");
    return 2;
}
string? Option(string name)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
var source = Option("--source");
if (string.IsNullOrWhiteSpace(source)) { Console.Error.WriteLine("An explicit public source directory is required."); return 2; }
var cache = Option("--cache") ?? Path.Combine(Path.GetTempPath(), "TechForge.PublicReference.Cli", Guid.NewGuid().ToString("N"));
var catalog = new DeviceReferenceCatalog(new() { DirectoryPath = source }, new() { DirectoryPath = cache });
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
try
{
    if (args[0] == "search")
    {
        var result = await catalog.SearchAsync(new(Option("--query") ?? "", Limit: 20));
        Console.WriteLine(JsonSerializer.Serialize(result, json));
    }
    else if (args[0] == "document")
    {
        if (!Guid.TryParse(Option("--device"), out var device) || !Guid.TryParse(Option("--document"), out var document))
            throw new ArgumentException("Document retrieval requires explicit device and document IDs from the catalogue.");
        using var documentation = new ManufacturerDocumentation(catalog, new() { DirectoryPath = cache });
        var result = await documentation.ReadAsync(new(device, document, Option("--query") ?? "memory"));
        Console.WriteLine(JsonSerializer.Serialize(result, json));
    }
    else
    {
        var status = await catalog.StatusAsync();
        Console.WriteLine(JsonSerializer.Serialize(status, json));
        return status.Available ? 0 : 1;
    }
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or JsonException or Microsoft.Data.Sqlite.SqliteException)
{
    Console.Error.WriteLine("Public catalogue operation failed: " + error.Message);
    return 1;
}
