using System.Diagnostics;

namespace TechForge.Diagnostics;

internal sealed class TrustedDiskSpd : IDisposable
{
    private readonly FileStream _imageLease;
    private TrustedDiskSpd(string path, FileStream lease) { Path = path; _imageLease = lease; }
    internal string Path { get; }
    internal static string ExpectedPath => System.IO.Path.Combine(AppContext.BaseDirectory, "Backends", "DiskSpd", "2.3", "amd64", "diskspd.exe");
    internal static TrustedDiskSpd Resolve()
    {
        // Deliberate shipping gate. No executable access on startup, catalog export, or plan.
        if (!DiskSpdIdentity.ProductionEnabled) throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
        string path = ExpectedPath;
        for (var parent = new DirectoryInfo(System.IO.Path.GetDirectoryName(path)!); parent is not null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Executable directory reparse points are prohibited.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Executable reparse point prohibited.");
        var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (lease.Length is < 128 or > 16777216) throw new InvalidDataException("Invalid executable size.");
            var bytes = new byte[(int)lease.Length]; lease.ReadExactly(bytes);
            if (!DiskSpdIdentity.VerifyImage(bytes, DiskSpdIdentity.Amd64Sha256)) throw new InvalidDataException("Executable identity or architecture mismatch.");
            return new(path, lease);
        }
        catch { lease.Dispose(); throw; }
    }
    public void Dispose() => _imageLease.Dispose();
}

// Not registered: requires a validated Windows file/volume identity lease before activation.
internal sealed class DiskSpdProcessFactory(TrustedDiskSpd executable) : IBenchmarkProcessFactory
{
    public Task<IBenchmarkProcess> StartAsync(IReadOnlyList<string> typedArguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!DiskSpdIdentity.ProductionEnabled) throw new SensorBackendUnavailableException(DiskSpdIdentity.UnavailableReason);
        var info = new ProcessStartInfo(executable.Path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = System.IO.Path.GetDirectoryName(executable.Path)!
        };
        foreach (var argument in typedArguments) info.ArgumentList.Add(argument);
        var process = new Process { StartInfo = info };
        try { if (!process.Start()) throw new IOException("DiskSpd startup failed."); return Task.FromResult<IBenchmarkProcess>(new OwnedProcess(process)); }
        catch { process.Dispose(); throw; }
    }
    private sealed class OwnedProcess(Process process) : IBenchmarkProcess
    {
        public TextReader StandardOutput => process.StandardOutput;
        public TextReader StandardError => process.StandardError;
        public async Task<int> WaitForExitAsync() { await process.WaitForExitAsync().ConfigureAwait(false); return process.ExitCode; }
        public async Task TerminateTreeAndWaitAsync()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        public async ValueTask DisposeAsync()
        {
            try { if (!process.HasExited) await TerminateTreeAndWaitAsync().ConfigureAwait(false); }
            finally { process.Dispose(); }
        }
    }
}
