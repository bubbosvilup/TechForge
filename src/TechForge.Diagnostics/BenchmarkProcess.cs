namespace TechForge.Diagnostics;

internal interface IBenchmarkProcess : IAsyncDisposable
{
    TextReader StandardOutput { get; }
    TextReader StandardError { get; }
    Task<int> WaitForExitAsync();
    Task TerminateTreeAndWaitAsync();
}
internal interface IBenchmarkProcessFactory
{
    // Must accept only a verified application-local executable lease; never PATH or shell.
    Task<IBenchmarkProcess> StartAsync(IReadOnlyList<string> typedArguments, CancellationToken token);
}
internal static class BenchmarkProcessSupervisor
{
    internal static async Task<string> ExecuteAsync(IBenchmarkProcessFactory factory, IReadOnlyList<string> typedArguments,
        TimeSpan deadline, CancellationToken token)
    {
        if (deadline <= TimeSpan.Zero || deadline > TimeSpan.FromSeconds(300)) throw new ArgumentOutOfRangeException(nameof(deadline));
        token.ThrowIfCancellationRequested();
        using var timer = new CancellationTokenSource(deadline);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timer.Token);
        await using var process = await factory.StartAsync(typedArguments, linked.Token).ConfigureAwait(false);
        async Task<string> BoundedRead(TextReader reader, int limit)
        {
            var result = new System.Text.StringBuilder(); char[] buffer = new char[2048];
            while (true)
            {
                int count = await reader.ReadAsync(buffer.AsMemory(), linked.Token).ConfigureAwait(false);
                if (count == 0) return result.ToString();
                if (count > limit - result.Length) throw new InvalidDataException("Process output exceeded bounded capture.");
                result.Append(buffer, 0, count);
            }
        }
        var stdout = BoundedRead(process.StandardOutput, DiskSpdXml.MaximumCharacters);
        var stderr = BoundedRead(process.StandardError, 16384);
        var exit = process.WaitForExitAsync();
        try
        {
            // Observe a failed reader immediately rather than wait for a pipe-blocked process.
            var all = Task.WhenAll(stdout, stderr, exit.ContinueWith(_ => "", CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
            foreach (var task in new Task[] { stdout, stderr })
                _ = task.ContinueWith(_ => linked.Cancel(), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            await all.WaitAsync(linked.Token).ConfigureAwait(false);
            if (await exit.ConfigureAwait(false) != 0) throw new InvalidDataException("DiskSpd returned a nonzero exit code; no complete measurement accepted.");
            if ((await stderr.ConfigureAwait(false)).Length != 0) throw new InvalidDataException("DiskSpd diagnostics require review; no complete measurement accepted.");
            return await stdout.ConfigureAwait(false);
        }
        catch
        {
            linked.Cancel();
            // No cancellation token here: never release the lease/UI execution gate while the tree runs.
            await process.TerminateTreeAndWaitAsync().ConfigureAwait(false);
            try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); } catch { /* bounded capture already rejected */ }
            try { await exit.ConfigureAwait(false); } catch { /* startup/exit failure remains rejected */ }
            if (stdout.IsFaulted) await stdout.ConfigureAwait(false);
            if (stderr.IsFaulted) await stderr.ConfigureAwait(false);
            if (timer.IsCancellationRequested && !token.IsCancellationRequested) throw new TimeoutException("Benchmark process deadline exceeded; termination awaited.");
            throw;
        }
    }
}

internal sealed record BenchmarkFileIdentity(string VolumeIdentity, string FileIdentity, bool IsReparsePoint, long Length);
internal interface IBenchmarkFileAccess
{
    // Implementations must pin parents/volume and use CREATE_NEW, no sharing of delete/write,
    // then pass a stable identity lease through process use. Pure mocks in D04.
    Task<BenchmarkFileIdentity> CreateNewAsync(string generatedName, long bytes, CancellationToken token);
    Task<BenchmarkFileIdentity?> InspectAsync(string generatedName, CancellationToken token);
    Task DeleteExactIdentityAsync(string generatedName, BenchmarkFileIdentity identity);
}
internal sealed class BenchmarkFileOwnership(IBenchmarkFileAccess files, string volumeIdentity)
{
    private readonly Dictionary<string, BenchmarkFileIdentity> _owned = [];
    public async Task<string> CreateAsync(long bytes, CancellationToken token)
    {
        if (bytes is < 67108864 or > 1073741824 || string.IsNullOrWhiteSpace(volumeIdentity)) throw new ArgumentException("Invalid file lease request.");
        string name = "techforge-benchmark-" + Guid.NewGuid().ToString("N") + ".dat";
        var identity = await files.CreateNewAsync(name, bytes, token).ConfigureAwait(false);
        if (identity.IsReparsePoint || identity.VolumeIdentity != volumeIdentity || identity.Length != bytes || string.IsNullOrWhiteSpace(identity.FileIdentity))
            throw new InvalidDataException("Untrusted prepared file; no automatic deletion of unidentified data.");
        _owned.Add(name, identity); return name;
    }
    public async Task VerifyAsync(string name, CancellationToken token)
    {
        if (!_owned.TryGetValue(name, out var owned) || await files.InspectAsync(name, token).ConfigureAwait(false) != owned)
            throw new InvalidDataException("Owned file replaced, removed or volume changed.");
    }
    public async Task<bool> CleanupAsync(string name)
    {
        if (!_owned.TryGetValue(name, out var owned) || await files.InspectAsync(name, CancellationToken.None).ConfigureAwait(false) != owned) return false;
        await files.DeleteExactIdentityAsync(name, owned).ConfigureAwait(false); _owned.Remove(name); return true;
    }
}
