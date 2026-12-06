using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed class DeviceReferenceCatalogOptions
{
    public string DirectoryPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "ReferenceCatalog");
}

/// <summary>Derived public-reference search index. Never opens, migrates or replaces the case database.</summary>
public sealed partial class DeviceReferenceCatalog(DeviceReferenceCatalogOptions options, LocalDataOptions data) : IDeviceReferenceCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 24 };
    private readonly SemaphoreSlim initialize = new(1, 1);
    private string? indexPath;
    private const int Schema = 3;
    private const int ApplicationId = 0x54464341; // TFCA: derived TechForge catalogue, never the case store.
    private static readonly HashSet<string> Kinds = ["Notebook", "Desktop", "AllInOne", "Workstation", "Motherboard", "UnknownComputer"];

    public async Task<DeviceReferenceResult> SearchAsync(DeviceReferenceQuery query, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Text is null || query.Text.Length > 256 || query.Limit is < 1 or > 50 ||
            query.Kind is not null && !Kinds.Contains(query.Kind)) throw new ArgumentException("Ricerca catalogo non valida.");
        await EnsureAsync(token);
        var terms = Words().Matches(Normalize(query.Text)).Select(match => match.Value).Distinct().Take(12).ToArray();
        if (Normalize(query.Text).Length < 2) return new([], "Inserisci almeno due caratteri del modello. Il catalogo descrive modelli, non il computer rilevato.");
        var manufacturer = Manufacturer(query.Manufacturer);
        await using var connection = await OpenAsync(token);
        var hits = new List<DeviceReferenceHit>();
        async Task Query(string match, string label)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT d.Id,d.Manufacturer,d.ModelName,d.Kind,d.IdentityCoverage,d.SpecCoverage,d.LayoutCoverage,d.DocumentCount,d.SourceUri,d.NormalizedName
                FROM DeviceSearch JOIN Devices d ON d.Id=DeviceSearch.Id
                WHERE DeviceSearch MATCH $match AND ($manufacturer='' OR d.Manufacturer=$manufacturer)
                    AND ($kind='' OR d.Kind=$kind)
                ORDER BY CASE WHEN d.NormalizedName=$exact THEN 0 ELSE 1 END,bm25(DeviceSearch),d.ModelName,d.Id LIMIT $limit
                """;
            command.Parameters.AddWithValue("$match", match);
            command.Parameters.AddWithValue("$manufacturer", manufacturer);
            command.Parameters.AddWithValue("$kind", query.Kind ?? "");
            command.Parameters.AddWithValue("$exact", Normalize(query.Text));
            command.Parameters.AddWithValue("$limit", query.Limit);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
                hits.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(9) == Normalize(query.Text) ? "ExactModelName" : label,
                    new(reader.GetString(4), reader.GetString(5), reader.GetString(6)), reader.GetInt32(7), reader.GetString(8)));
        }
        string Quote(string term) => '"' + term + '"';
        bool ExactIdentifier(string term) => term.Any(char.IsDigit) || term.Length == 1 || term is "intel" or "amd" or "snapdragon" or "arm";
        await Query(string.Join(" AND ", terms.Select(Quote)), "AllSearchTerms");
        if (hits.Count == 0)
            await Query(string.Join(" AND ", terms.Select(term => Quote(term) + (ExactIdentifier(term) ? "" : "*"))), "PrefixSearchTerms");
        if (hits.Count == 0 && terms.Length > 1)
        {
            var required = terms.Where(ExactIdentifier).ToArray();
            var optional = terms.Where(term => !ExactIdentifier(term)).ToArray();
            if (optional.Length > 0)
                await Query(string.Join(" AND ", required.Select(Quote).Append("(" + string.Join(" OR ", optional.Select(Quote)) + ")")), "PartialSearchTerms");
        }
        return new(hits, "Riferimenti pubblici del produttore; massimo " + query.Limit + " risultati. Generazioni e sigle numeriche non vengono sostituite. Varianti e posizioni fisiche richiedono riscontro; la ricerca non identifica automaticamente la macchina.");
    }

    public async Task<DeviceReferenceRecord?> GetAsync(Guid id, CancellationToken token = default)
    {
        if (id == Guid.Empty) throw new ArgumentException("Identità catalogo non valida.");
        await EnsureAsync(token);
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RecordJson FROM Devices WHERE Id=$id";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        return await command.ExecuteScalarAsync(token) is string json ? JsonSerializer.Deserialize<DeviceReferenceRecord>(json, Json) : null;
    }

    public async Task<DeviceReferenceStatus> StatusAsync(CancellationToken token = default)
    {
        try { await EnsureAsync(token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or SqliteException)
        { return new(false, 0, 0, 0, new Dictionary<string, int>(), null, "Catalogo pubblico non disponibile o non valido sul Hub. I dati delle lavorazioni sono separati."); }
        await using var connection = await OpenAsync(token);
        var manufacturers = new Dictionary<string, int>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Manufacturer,COUNT(*) FROM Devices GROUP BY Manufacturer ORDER BY Manufacturer";
        await using (var reader = await command.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) manufacturers.Add(reader.GetString(0), reader.GetInt32(1));
        command.CommandText = "SELECT COUNT(*) FROM Sources";
        int sources = Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
        command.CommandText = "SELECT COUNT(*) FROM Devices WHERE DocumentCount>0";
        int documented = Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
        command.CommandText = "SELECT MAX(RetrievedAtUtc) FROM Sources";
        var latest = await command.ExecuteScalarAsync(token) as string;
        return new(true, manufacturers.Values.Sum(), sources, documented, manufacturers,
            latest is null ? null : DateTimeOffset.Parse(latest, CultureInfo.InvariantCulture),
            "Catalogo di riferimento pubblico; copertura e fonti sono indicate per ciascun modello. Nessuna attestazione dell’hardware installato.");
    }

    public async Task<IReadOnlyList<DeviceReferenceSource>> SourcesAsync(Guid id, CancellationToken token = default)
    {
        var device = await GetAsync(id, token);
        if (device is null) return [];
        await using var connection = await OpenAsync(token);
        var results = new List<DeviceReferenceSource>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RecordJson FROM Sources WHERE Id IN (" +
            string.Join(',', device.SourceIds.Select((_, index) => "$source" + index)) + ") ORDER BY RetrievedAtUtc";
        for (int i = 0; i < device.SourceIds.Length; i++) command.Parameters.AddWithValue("$source" + i, device.SourceIds[i].ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) results.Add(JsonSerializer.Deserialize<DeviceReferenceSource>(reader.GetString(0), Json)!);
        return results;
    }

    private async Task EnsureAsync(CancellationToken token)
    {
        if (indexPath is not null) return;
        await initialize.WaitAsync(token);
        try
        {
            if (indexPath is not null) return;
            var sourceRoot = Path.GetFullPath(options.DirectoryPath);
            if (!Directory.Exists(sourceRoot)) throw new DirectoryNotFoundException("Configured public catalogue source is missing.");
            var sources = Directory.GetFiles(sourceRoot, "sources.jsonl", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
            var devices = Directory.GetFiles(sourceRoot, "devices.jsonl", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
            if (sources.Length == 0 || devices.Length == 0) throw new InvalidDataException("Public catalogue has no sources or devices.");
            var files = sources.Concat(devices).ToArray();
            if (files.Length > 128 || files.Sum(path => new FileInfo(path).Length) > 512L * 1024 * 1024)
                throw new InvalidDataException("Public catalogue exceeds import limits.");
            var digest = await FingerprintAsync(files, sourceRoot, token);
            var cache = Path.Combine(Path.GetFullPath(data.DirectoryPath), "ReferenceCatalog");
            Directory.CreateDirectory(cache);
            var target = Path.Combine(cache, "device-reference-index.sqlite");
            if (File.Exists(target) && await MatchesAsync(target, digest, token)) { indexPath = target; return; }
            if (File.Exists(target) && !await OwnedIndexAsync(target, token))
                throw new InvalidDataException("Existing catalogue path is not a recognizable derived index. File preserved; no automatic recreation.");
            var staging = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".sqlite");
            await BuildAsync(staging, sources, devices, digest, token);
            if (digest != await FingerprintAsync(files, sourceRoot, token))
                throw new InvalidDataException("Public catalogue changed during import. Prior index preserved; retry the local import explicitly.");
            // Only our completed derived cache is replaced; the case database and source files are never mutated.
            File.Move(staging, target, true);
            indexPath = target;
        }
        finally { initialize.Release(); }
    }

    private static async Task<string> FingerprintAsync(string[] files, string root, CancellationToken token)
    {
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        fingerprint.AppendData(Encoding.UTF8.GetBytes("TechForge.PublicDeviceCatalog/" + Schema));
        foreach (var file in files)
        {
            fingerprint.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file)));
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            fingerprint.AppendData(await SHA256.HashDataAsync(stream, token));
        }
        return Convert.ToHexString(fingerprint.GetHashAndReset());
    }

    private static async Task<bool> OwnedIndexAsync(string path, CancellationToken token)
    {
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA application_id";
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) == ApplicationId) return true;
            // Recognize only our earlier explicit derived-cache schema, never an arbitrary SQLite database.
            command.CommandText = "SELECT COUNT(*) FROM CatalogMetadata WHERE SchemaVersion IN (1,2) AND length(Fingerprint)=64";
            return Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) == 1;
        }
        catch (SqliteException) { return false; }
    }

    private static async Task<bool> MatchesAsync(string path, string digest, CancellationToken token)
    {
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path,
                Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT Fingerprint FROM CatalogMetadata WHERE SchemaVersion=$schema";
            command.Parameters.AddWithValue("$schema", Schema);
            return await command.ExecuteScalarAsync(token) as string == digest;
        }
        catch (SqliteException) { return false; }
    }

    private static async Task BuildAsync(string path, string[] sourceFiles, string[] deviceFiles, string digest, CancellationToken token)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path,
            Pooling = false, ForeignKeys = true }.ToString());
        await connection.OpenAsync(token);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            PRAGMA application_id=1413890881;
            CREATE TABLE CatalogMetadata(SchemaVersion INTEGER PRIMARY KEY,Fingerprint TEXT NOT NULL);
            CREATE TABLE Sources(Id TEXT PRIMARY KEY,RetrievedAtUtc TEXT NOT NULL,RecordJson TEXT NOT NULL);
            CREATE TABLE Devices(Id TEXT PRIMARY KEY,Manufacturer TEXT NOT NULL,ModelName TEXT NOT NULL,Kind TEXT NOT NULL,
                NormalizedName TEXT NOT NULL,IdentityCoverage TEXT NOT NULL,SpecCoverage TEXT NOT NULL,LayoutCoverage TEXT NOT NULL,
                DocumentCount INTEGER NOT NULL,SourceUri TEXT NOT NULL,RecordJson TEXT NOT NULL);
            CREATE VIRTUAL TABLE DeviceSearch USING fts5(Id UNINDEXED,Manufacturer,ModelName,Aliases,tokenize='unicode61 remove_diacritics 2');
            """;
        await command.ExecuteNonQueryAsync(token);
        var sourceIds = new HashSet<Guid>();
        foreach (var file in sourceFiles)
            await foreach (var json in Lines(file, token))
            {
                var source = JsonSerializer.Deserialize<DeviceReferenceSource>(json, Json) ?? throw new InvalidDataException("Invalid source.");
                if (source.SchemaVersion != 1 || source.Id == Guid.Empty || !Https(source.Uri) || source.Sha256 is not { Length: 64 } ||
                    !source.Sha256.All(Uri.IsHexDigit) || source.RetrievedAtUtc.Offset != TimeSpan.Zero || source.ByteLength < 0 ||
                    source.HttpStatus is < 200 or > 299 || source.Role is not { Length: > 0 and <= 128 } ||
                    source.Rights is not { Length: > 0 and <= 1024 } || source.RetrievalRange is { Length: > 128 })
                    throw new InvalidDataException("Invalid source provenance.");
                if (!sourceIds.Add(source.Id)) continue;
                command.CommandText = "INSERT INTO Sources VALUES($id,$at,$json)";
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", source.Id.ToString("D"));
                command.Parameters.AddWithValue("$at", source.RetrievedAtUtc.ToString("O")); command.Parameters.AddWithValue("$json", json);
                await command.ExecuteNonQueryAsync(token);
            }
        var deviceIds = new HashSet<Guid>();
        foreach (var file in deviceFiles)
            await foreach (var json in Lines(file, token))
            {
                var item = JsonSerializer.Deserialize<DeviceReferenceRecord>(json, Json) ?? throw new InvalidDataException("Invalid device.");
                Validate(item, sourceIds);
                if (!deviceIds.Add(item.Id)) throw new InvalidDataException("Duplicate device identity across catalogue fragments.");
                command.CommandText = "INSERT INTO Devices VALUES($id,$manufacturer,$name,$kind,$normalized,$identity,$spec,$layout,$documents,$uri,$json)";
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$id", item.Id.ToString("D")); command.Parameters.AddWithValue("$manufacturer", item.Manufacturer);
                command.Parameters.AddWithValue("$name", item.ModelName); command.Parameters.AddWithValue("$kind", item.Kind);
                command.Parameters.AddWithValue("$normalized", Normalize(item.ModelName)); command.Parameters.AddWithValue("$identity", item.Coverage.Identity);
                command.Parameters.AddWithValue("$spec", item.Coverage.Specifications); command.Parameters.AddWithValue("$layout", item.Coverage.InteriorLayout);
                command.Parameters.AddWithValue("$documents", item.Documentation.Length); command.Parameters.AddWithValue("$uri", item.SourceUri);
                command.Parameters.AddWithValue("$json", json); await command.ExecuteNonQueryAsync(token);
                command.CommandText = "INSERT INTO DeviceSearch VALUES($id,$manufacturer,$name,$aliases)";
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", item.Id.ToString("D"));
                command.Parameters.AddWithValue("$manufacturer", Normalize(item.Manufacturer)); command.Parameters.AddWithValue("$name", Normalize(item.ModelName));
                command.Parameters.AddWithValue("$aliases", Normalize(string.Join(' ', item.Aliases))); await command.ExecuteNonQueryAsync(token);
            }
        command.CommandText = "INSERT INTO CatalogMetadata VALUES($schema,$fingerprint)";
        command.Parameters.Clear(); command.Parameters.AddWithValue("$schema", Schema); command.Parameters.AddWithValue("$fingerprint", digest);
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    private static void Validate(DeviceReferenceRecord item, HashSet<Guid> sources)
    {
        if (item.SchemaVersion != 1 || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Manufacturer) || item.Manufacturer.Length > 80 ||
            string.IsNullOrWhiteSpace(item.ModelName) || item.ModelName.Length > 240 || !Kinds.Contains(item.Kind) || !Https(item.SourceUri) ||
            item.Coverage is null || item.Coverage.Identity is not ("SourceListed" or "PageVerified" or "DocumentVerified") ||
            item.Coverage.Specifications is not ("NotExtracted" or "DocumentLinked") ||
            item.Coverage.InteriorLayout is not ("Unavailable" or "ReviewedSimplifiedProfile") ||
            item.VendorProductKey is not { Length: > 0 and <= 512 } || item.ModelNameOrigin is not { Length: > 0 and <= 128 } ||
            item.SourceIds is not { Length: > 0 and <= 512 } || item.SourceIds.Any(id => !sources.Contains(id)) ||
            item.SourceIds.Distinct().Count() != item.SourceIds.Length ||
            item.Documentation is not { Length: <= 64 } || item.Aliases is not { Length: <= 64 } || item.Facts is not { Length: <= 128 } ||
            item.Aliases.Any(alias => alias is null || alias.Length > 240) || item.UpdatedAtUtc.Offset != TimeSpan.Zero || item.FirstSeenAtUtc.Offset != TimeSpan.Zero ||
            item.UpdatedAtUtc < item.FirstSeenAtUtc)
            throw new InvalidDataException("Invalid public device reference.");
        foreach (var document in item.Documentation)
            if (document is null || document.Id == Guid.Empty || !Https(document.Uri) || !sources.Contains(document.SourceId) || document.Title is not { Length: <= 240 } ||
                document.Verification is not ("Fetched" or "LinkedNotFetched") || document.Kind is not { Length: > 0 and <= 128 } ||
                document.FirstPdfPage is < 1 || document.LastPdfPage is < 1 || document.LastPdfPage < document.FirstPdfPage)
                throw new InvalidDataException("Invalid document provenance.");
        foreach (var fact in item.Facts)
            if (fact is null || !sources.Contains(fact.SourceId) || fact.Key is not { Length: > 0 and <= 100 } || fact.Value is not { Length: > 0 and <= 512 } || fact.PdfPage is < 1 ||
                fact.Verification is not ("SourceReported" or "ManuallyReviewed") || fact.Scope != "DocumentedModelCapability")
                throw new InvalidDataException("Invalid model capability reference.");
    }

    private static async IAsyncEnumerable<string> Lines(string path, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, true);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        int count = 0;
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (++count > 250000 || line.Length > 131072) throw new InvalidDataException("Catalogue record limit exceeded.");
            if (line.Length > 0) yield return line;
        }
    }
    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = indexPath!, Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, ForeignKeys = true }.ToString());
        await connection.OpenAsync(token);
        return connection;
    }
    private static bool Https(string? text) => DeviceReferenceLinks.IsManufacturerHttps(text);
    private static string Manufacturer(string? text) => Normalize(text ?? "") switch
    { "asustek computer inc" or "asus" => "ASUS", "hewlett packard" or "hp" => "HP", "dell inc" or "dell" => "Dell", "lenovo" => "Lenovo", _ => text?.Trim() ?? "" };
    private static string Normalize(string text) => string.Join(' ', Words().Matches(new string(text.Normalize(NormalizationForm.FormKD)
        .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant())
        .Select(match => match.Value));
    [GeneratedRegex("[\\p{L}\\p{Nd}]+", RegexOptions.CultureInvariant)] private static partial Regex Words();
}
