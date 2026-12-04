using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed class FileWorkflowCheckpointStore(string root) : IWorkflowCheckpointStore
{
    private const int MaximumBytes = 131072;

    public async Task<WorkflowCheckpoint?> LoadAsync(WorkflowScope scope, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var path = PathFor(scope);
        if (!File.Exists(path)) return null;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            4096, FileOptions.Asynchronous);
        if (file.Length is < 2 or > MaximumBytes) throw new InvalidDataException("Dimensione checkpoint non valida.");
        return await JsonSerializer.DeserializeAsync<WorkflowCheckpoint>(file, cancellationToken: token)
            ?? throw new InvalidDataException("Checkpoint procedura non valido.");
    }

    public async Task SaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var path = PathFor(checkpoint.Scope);
        await using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var previous = await LoadAsync(checkpoint.Scope, token);
        if (previous?.Revision != expectedRevision || previous is not null &&
            (previous.Id != checkpoint.Id || previous.Scope != checkpoint.Scope || previous.Options != checkpoint.Options ||
             previous.DefinitionId != checkpoint.DefinitionId || previous.DefinitionVersion != checkpoint.DefinitionVersion ||
             previous.DefinitionFingerprint != checkpoint.DefinitionFingerprint) ||
            checkpoint.Revision != (expectedRevision ?? -1) + 1)
            throw new InvalidOperationException("Checkpoint aggiornato da un’altra istanza. Riaprire la procedura.");

        var content = JsonSerializer.SerializeToUtf8Bytes(checkpoint);
        if (content.Length > MaximumBytes) throw new InvalidDataException("Checkpoint oltre il limite.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await file.WriteAsync(content, token);
                file.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private string PathFor(WorkflowScope scope)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{scope.Authority}|{scope.TargetId:D}|{scope.CaseId:D}")));
        return Path.Combine(root, key + ".json");
    }
}
