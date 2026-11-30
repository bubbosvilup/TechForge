using System.Buffers.Binary;
using System.Security.Cryptography;
using TechForge.Core;

namespace TechForge.Infrastructure;

public static class AttachmentPaths
{
    public static void ValidateRelative(Guid caseId, string relativePath)
    {
        var parts = relativePath.Split('/');
        if (parts.Length != 3 || parts[0] != "Attachments" || parts[1] != caseId.ToString() ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(parts[2]), "N", out _) ||
            Path.GetExtension(parts[2]) is not ".png" and not ".jpg" || parts[2].Contains('\\'))
            throw new ArgumentException("Percorso allegato non valido o esterno alla lavorazione.");
    }
    public static string Resolve(string root, Guid caseId, string relativePath)
    {
        ValidateRelative(caseId, relativePath);
        var fullRoot = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        if (!full.StartsWith(fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Percorso esterno alla directory dati.");
        RejectLinks(fullRoot);
        for (var directory = Path.GetDirectoryName(full); directory is not null && directory.Length >= fullRoot.Length; directory = Path.GetDirectoryName(directory)) RejectLinks(directory);
        if (File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Collegamenti simbolici non ammessi per gli allegati.");
        return full;
    }
    internal static void RejectLinks(string directory)
    {
        // Check the entire ancestry too: a junction above the configured root is equally unsafe.
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("La directory allegati non può contenere collegamenti o junction.");
    }
}

public sealed class AttachmentService(IRepairRepository repository, LocalDataOptions options) : IAttachmentService
{
    public const long MaxFileBytes = 25 * 1024 * 1024;
    private readonly string root = Path.GetFullPath(options.DirectoryPath);
    private readonly SemaphoreSlim operations = new(1, 1);

    public async Task<Attachment> ImportAsync(Guid caseId, Stream stream, string originalName, string? declaredMediaType, string source, CancellationToken cancellationToken = default, Guid? submissionId = null)
    {
        if (string.IsNullOrWhiteSpace(originalName) || originalName.IndexOfAny(['/', '\\', ':', '\0']) >= 0 || originalName.Any(char.IsControl) || originalName.Length > 240)
            throw new ArgumentException("Nome originale dell'allegato non valido.");
        if (!stream.CanRead) throw new ArgumentException("Il flusso allegato non è leggibile.");
        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (extension is not ".png" and not ".jpg" and not ".jpeg") throw new ArgumentException("Formato non supportato. Sono ammesse solo immagini PNG e JPEG originali, massimo 25 MB.");
        await operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporary = null, final = null; var committed = false;
        try
        {
            var item = await repository.GetAsync(caseId, cancellationToken).ConfigureAwait(false) ?? throw new ArgumentException("Selezionare una lavorazione esistente come destinazione.");
            if (item.IsArchived) throw new ArgumentException("Riaprire la lavorazione prima di aggiungere allegati.");
            if(submissionId==Guid.Empty)throw new ArgumentException("Identificatore invio non valido.");
            if(submissionId is {} duplicate && item.Attachments.FirstOrDefault(a=>a.Id==duplicate) is {} previous)
            {
                using var retryHash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var retryBuffer=new byte[81920];long retrySize=0;int received;
                while((received=await stream.ReadAsync(retryBuffer,cancellationToken).ConfigureAwait(false))>0)
                {
                    retrySize+=received;if(retrySize>MaxFileBytes)throw new ArgumentException("Immagine troppo grande: limite 25 MB.");retryHash.AppendData(retryBuffer,0,received);
                }
                if(previous.OriginalName!=originalName||previous.MediaType!=declaredMediaType||previous.Sha256!=Convert.ToHexString(retryHash.GetHashAndReset()))throw new ArgumentException("Identificatore invio gia usato per un altro contenuto.");
                return previous;
            }
            var id = submissionId??Guid.NewGuid(); var canonicalExtension = extension == ".png" ? ".png" : ".jpg";
            var relative = $"Attachments/{caseId}/{id:N}{canonicalExtension}";
            final = AttachmentPaths.Resolve(root, caseId, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            temporary = final + ".pending";
            long size = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    size += read; if (size > MaxFileBytes) throw new ArgumentException("Immagine troppo grande: limite 25 MB.");
                    hash.AppendData(buffer, 0, read); await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            var bytes = await File.ReadAllBytesAsync(temporary, cancellationToken).ConfigureAwait(false);
            var mime = ValidateImage(bytes);
            if ((extension == ".png") != (mime == "image/png") || (declaredMediaType is not null && !string.Equals(mime, declaredMediaType, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Estensione, tipo MIME e firma dell'immagine non coincidono.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, final, overwrite: false); temporary = null;
            var attachment = new Attachment { Id = id, RepairCaseId = caseId, RelativePath = relative, OriginalName = originalName,
                MediaType = mime, SizeBytes = size, Sha256 = Convert.ToHexString(hash.GetHashAndReset()), Source = source };
            item.Attachments.Add(attachment);
            await repository.SaveAsync(item, cancellationToken).ConfigureAwait(false); committed = true;
            return attachment;
        }
        finally
        {
            try
            {
                if (temporary is not null && File.Exists(temporary)) File.Delete(temporary);
                if (!committed && final is not null && File.Exists(final)) File.Delete(final);
            }
            finally { operations.Release(); }
        }
    }
    internal static string ValidateImage(byte[] bytes)
    {
        if (bytes.Length < 32) throw new ArgumentException("Immagine vuota, troncata o non riconosciuta.");
        if (bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            if (!bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8) || !bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8)) throw new ArgumentException("Contenitore PNG non valido o troncato.");
            CheckDimensions(BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)));
            return "image/png";
        }
        if (bytes[0] == 255 && bytes[1] == 216 && bytes[^2] == 255 && bytes[^1] == 217)
        {
            var position = 2;
            while (position + 8 < bytes.Length)
            {
                if (bytes[position++] != 255) break;
                while (position < bytes.Length && bytes[position] == 255) position++;
                if (position + 2 >= bytes.Length) break;
                var marker = bytes[position++];
                if (marker == 218) break;
                var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position));
                if (length < 2 || position + length > bytes.Length) break;
                if (marker is 192 or 193 or 194)
                {
                    if (length < 8) break;
                    CheckDimensions(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position + 5)), BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position + 3)));
                    return "image/jpeg";
                }
                position += length;
            }
        }
        throw new ArgumentException("Firma immagine non valida. Sono supportati PNG e JPEG baseline/progressivi.");
    }
    private static void CheckDimensions(uint width, uint height)
    {
        if (width == 0 || height == 0 || width > 20000 || height > 20000 || (ulong)width * height > 40_000_000)
            throw new ArgumentException("Dimensioni immagine non supportate: massimo 40 megapixel e 20000 pixel per lato.");
    }
    public async Task<byte[]> ReadVerifiedAsync(Guid caseId, Guid attachmentId, CancellationToken cancellationToken = default)
    {
        var item = await repository.GetAsync(caseId, cancellationToken).ConfigureAwait(false) ?? throw new ArgumentException("Lavorazione non trovata.");
        var attachment = item.Attachments.SingleOrDefault(a => a.Id == attachmentId) ?? throw new ArgumentException("Allegato non presente nella lavorazione selezionata.");
        var full = AttachmentPaths.Resolve(root, caseId, attachment.RelativePath);
        if (!File.Exists(full)) throw new StorageException("File allegato mancante. Ripristinare il file originale o un backup.");
        if (new FileInfo(full).Length != attachment.SizeBytes || attachment.SizeBytes > MaxFileBytes) throw new StorageException("Allegato danneggiato: dimensione diversa dall'originale.");
        var bytes = await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), attachment.Sha256, StringComparison.Ordinal)) throw new StorageException("Allegato danneggiato: verifica SHA-256 non riuscita.");
        ValidateImage(bytes); return bytes;
    }
    public async Task RemoveAsync(Guid caseId, Guid attachmentId, CancellationToken cancellationToken = default)
    {
        await operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var item = await repository.GetAsync(caseId, cancellationToken).ConfigureAwait(false) ?? throw new ArgumentException("Lavorazione non trovata.");
            if (item.IsArchived) throw new ArgumentException("Riaprire la lavorazione prima di rimuovere allegati.");
            var attachment = item.Attachments.Single(a => a.Id == attachmentId);
            var full = AttachmentPaths.Resolve(root, caseId, attachment.RelativePath);
            item.Attachments.Remove(attachment);
            await repository.SaveAsync(item, cancellationToken).ConfigureAwait(false);
            // Metadata removal is durable first. A crash here leaves an orphan recoverable at startup.
            if (File.Exists(full)) File.Delete(full);
        }
        finally { operations.Release(); }
    }
    public async Task<IReadOnlyList<string>> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        await operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var messages = new List<string>(); var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cases = (await repository.SearchAsync(new(), cancellationToken).ConfigureAwait(false)).Concat(await repository.SearchAsync(new(Archived: true), cancellationToken).ConfigureAwait(false));
            foreach (var summary in cases)
            {
                var item = (await repository.GetAsync(summary.Id, cancellationToken).ConfigureAwait(false))!;
                foreach (var a in item.Attachments)
                {
                    var path = AttachmentPaths.Resolve(root, item.Id, a.RelativePath); referenced.Add(path);
                    if (!File.Exists(path)) messages.Add($"Allegato mancante: {item.Reference} / {a.Id}");
                }
            }
            var folder = Path.Combine(root, "Attachments");
            if (!Directory.Exists(folder)) return messages;
            AttachmentPaths.RejectLinks(folder);
            foreach (var directory in Directory.EnumerateDirectories(folder)) AttachmentPaths.RejectLinks(directory);
            var enumeration = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            foreach (var file in Directory.EnumerateFiles(folder, "*", enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (referenced.Contains(file)) continue;
                var recovery = Path.Combine(root, "Imports", "Recovered"); AttachmentPaths.RejectLinks(recovery); Directory.CreateDirectory(recovery);
                File.Move(file, Path.Combine(recovery, $"{Guid.NewGuid():N}-{Path.GetFileName(file)}"), false);
                messages.Add("Un file non associato o un'importazione interrotta è stato conservato in Imports/Recovered.");
            }
            return messages;
        }
        finally { operations.Release(); }
    }
}
