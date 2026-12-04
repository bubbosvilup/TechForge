using System.IO;
using System.Security.Cryptography;

namespace TechForge.Workbench;

// DPAPI binds the marker to the local Windows profile. The marker is not a Hub credential.
internal static class WorkflowTargetIdentity
{
    public static async Task<Guid> LoadAsync(string directory, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "target.bin");
        using var identityLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path))
        {
            if (new FileInfo(path).Length is < 16 or > 4096) throw new InvalidDataException("Identità procedura non valida.");
            var stored = await File.ReadAllBytesAsync(path, token);
            var wrapped = ProtectedData.Unprotect(stored, null, DataProtectionScope.CurrentUser);
            return new Guid(ProtectedData.Unprotect(wrapped, null, DataProtectionScope.LocalMachine));
        }

        var id = Guid.NewGuid();
        var machineBound = ProtectedData.Protect(id.ToByteArray(), null, DataProtectionScope.LocalMachine);
        var data = ProtectedData.Protect(machineBound, null, DataProtectionScope.CurrentUser);
        var draft = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = new FileStream(draft, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await file.WriteAsync(data, token);
                file.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(draft, path);
        }
        finally { if (File.Exists(draft)) File.Delete(draft); }
        return id;
    }
}
