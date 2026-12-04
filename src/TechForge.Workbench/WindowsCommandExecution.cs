using System.Diagnostics;
using System.IO;
using System.Text;
using TechForge.Core;

namespace TechForge.Workbench;

internal interface ICommandProcess : IDisposable
{
    TextReader Output { get; }
    TextReader Error { get; }
    Task<int> ExitAsync();
    Task<bool> TerminateAsync();
}

internal interface ICommandProcessFactory
{
    ICommandProcess Start(WindowsCommandDefinition definition);
}

internal sealed record CommandCapture(DiagnosticExecutionState State, int? ExitCode, string Output, string Error,
    bool Truncated, bool? TerminationConfirmed, WindowsCommandInterpretation Interpretation);

internal sealed class WindowsCommandExecution(ICommandProcessFactory factory, TimeSpan? testTimeout = null)
{
    internal const int StreamLimit = 4096;

    internal async Task<CommandCapture> ExecuteAsync(DiagnosticCapability capability,
        IProgress<(bool Error, string Value)>? progress, CancellationToken token)
    {
        if (capability.Command is not { Enabled: true } definition ||
            DiagnosticRegistry.Available.All(c => !ReferenceEquals(c, capability)))
            throw new InvalidOperationException("Operazione Windows non registrata.");

        using var timeout = new CancellationTokenSource(testTimeout ?? TimeSpan.FromSeconds(definition.TimeoutSeconds - 2));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        var ct = cancellation.Token;
        ct.ThrowIfCancellationRequested();
        using var process = factory.Start(definition);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        bool stdoutTruncated = false, stderrTruncated = false;
        async Task DrainAsync(TextReader reader, StringBuilder capture, bool error)
        {
            var buffer = new char[512];
            try
            {
                int read;
                while ((read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int kept = Math.Min(read, StreamLimit - capture.Length);
                    if (kept < read)
                    {
                        if (error) stderrTruncated = true; else stdoutTruncated = true;
                    }
                    if (kept == 0) continue;
                    capture.Append(buffer, 0, kept);
                    // Bound notifications independently of the size and cadence of the pipe writes.
                    if (capture.Length == kept || capture.Length / 256 != (capture.Length - kept) / 256)
                        progress?.Report((error, capture.ToString()));
                }
            }
            catch { cancellation.Cancel(); throw; }
        }

        var outputTask = DrainAsync(process.Output, stdout, false);
        var errorTask = DrainAsync(process.Error, stderr, true);
        var exitTask = process.ExitAsync();
        int? exit = null;
        bool? terminated = null;
        var state = DiagnosticExecutionState.Failed;
        try
        {
            exit = await exitTask.WaitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(outputTask, errorTask).WaitAsync(ct).ConfigureAwait(false);
            state = exit == 0 ? DiagnosticExecutionState.Completed : DiagnosticExecutionState.Failed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state = token.IsCancellationRequested ? DiagnosticExecutionState.Cancelled :
                timeout.IsCancellationRequested ? DiagnosticExecutionState.TimedOut : DiagnosticExecutionState.Failed;
            cancellation.Cancel();
            try { terminated = await process.TerminateAsync().ConfigureAwait(false); }
            catch (Exception stopError) when (stopError is not OutOfMemoryException) { terminated = false; }
            process.Output.Dispose();
            process.Error.Dispose();
            try { await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false); }
            catch (Exception readError) when (readError is not OutOfMemoryException) { }
            if (exitTask.IsCompletedSuccessfully) exit = exitTask.Result;
        }

        bool truncated = stdoutTruncated || stderrTruncated;
        var output = stdout.ToString();
        return new(state, exit, output, stderr.ToString(), truncated, terminated,
            state == DiagnosticExecutionState.Completed && !truncated && stderr.Length == 0
                ? Interpret(definition.Kind, output) : WindowsCommandInterpretation.Unknown);
    }

    private static WindowsCommandInterpretation Interpret(RegisteredWindowsCommand kind, string output)
    {
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim().TrimEnd('.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (kind == RegisteredWindowsCommand.SfcVerifyOnly)
        {
            if (lines.Contains("Windows Resource Protection did not find any integrity violations") ||
                lines.Contains("Protezione risorse di Windows: nessuna violazione di integrità trovata"))
                return WindowsCommandInterpretation.NoProtectedFileViolation;
        }
        else
        {
            if (lines.Contains("No component store corruption detected") ||
                lines.Contains("Nessun danneggiamento dell'archivio componenti rilevato"))
                return WindowsCommandInterpretation.NoComponentStoreCorruption;
            if (lines.Contains("The component store is repairable"))
                return WindowsCommandInterpretation.RepairableComponentStore;
        }
        return WindowsCommandInterpretation.Unknown;
    }
}

internal sealed class NativeWindowsCommandProcessFactory : ICommandProcessFactory
{
    internal static bool IsSupported => OperatingSystem.IsWindows() &&
        System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64 &&
        Environment.Is64BitProcess;

    internal static string Resolve(string systemDirectory, string executable)
    {
        if (executable is not ("dism.exe" or "sfc.exe") || !Path.IsPathFullyQualified(systemDirectory))
            throw new InvalidOperationException("Percorso eseguibile Windows non consentito.");
        return Path.Combine(systemDirectory, executable);
    }

    public ICommandProcess Start(WindowsCommandDefinition definition)
    {
        if (!OperatingSystem.IsWindows() || !IsSupported || !definition.Enabled ||
            DiagnosticRegistry.Available.All(c => !ReferenceEquals(c.Command, definition)))
            throw new InvalidOperationException("Operazione Windows non disponibile.");
        var directory = Environment.SystemDirectory;
        string path = Resolve(directory, definition.Executable);
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
            (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Percorso eseguibile non verificabile.");
        var startInfo = new ProcessStartInfo(path)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in definition.Arguments) startInfo.ArgumentList.Add(argument);
        return new NativeProcess(Process.Start(startInfo) ?? throw new InvalidOperationException("Avvio Windows non riuscito."));
    }

    private sealed class NativeProcess(Process process) : ICommandProcess
    {
        public TextReader Output => process.StandardOutput;
        public TextReader Error => process.StandardError;
        public async Task<int> ExitAsync()
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode;
        }

        public async Task<bool> TerminateAsync()
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }

        public void Dispose()
        {
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
            process.Dispose();
        }
    }
}
