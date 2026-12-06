using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using TechForge.Core;

namespace TechForge.Diagnostics;

public static class VerificationWorkerHost
{
    private static readonly SemaphoreSlim Execution = new(1, 1);
    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "DiagnosticWorker", "TechForge.Diagnostics.Worker.exe");
    public static async Task<VerificationSnapshot> RunAsync(VerificationWorkerRequest request,
        IProgress<VerificationSnapshot>? progress, CancellationToken token)
    {
        if (request.RequestId == Guid.Empty || (request.Memory is null) == (request.Cpu is null)) throw new ArgumentException("Invalid verification request.");
        if (request.Memory is { } memory) _ = MemoryVerificationPlan.Read(memory.Json());
        if (request.Cpu is { } cpu) _ = CpuVerificationPlan.Read(cpu.Json());
        if (!await Execution.WaitAsync(0, token)) throw new InvalidOperationException("Another verification worker is still owned by this process.");
        var latest = new VerificationSnapshot(request.RequestId, "Unavailable", request.Memory?.Backend ?? "Compute",
            request.Memory?.Bytes ?? 0, 0, 0, 0, 0, 0, null, false, "NotStarted", "NotStarted", "WorkerUnavailable");
        try
        {
            string executable = WorkerPath;
            if (!File.Exists(executable) || (File.GetAttributes(executable) & FileAttributes.ReparsePoint) != 0) return latest;
            using var executableLease = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable)!, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--verification-worker-v1");
            using var process = new Process { StartInfo = start };
            using var job = VerificationJob.Create();
            if (!process.Start()) return latest;
            bool terminal = false, rejected = false;
            using var protocolFailure = new CancellationTokenSource();
            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds((request.Memory?.MaxSeconds ?? request.Cpu!.MaxSeconds) + 15));
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token, watchdog.Token, protocolFailure.Token);
            try
            {
                job.Assign(process); // Worker is blocked on stdin until ownership is established.
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request, VerificationJson.Options));
                await process.StandardInput.FlushAsync();
                long characters = 0;
                var reader = Task.Run(async () =>
                {
                    try
                    {
                        while (await ReadLineBounded(process.StandardOutput, 4096) is { } line)
                        {
                            characters += line.Length;
                            if (characters > 64L * 1024 * 1024) throw new InvalidDataException("Verification output limit.");
                            using var document = JsonDocument.Parse(line, new() { MaxDepth = 8 });
                            var value = VerificationSnapshot.Read(document.RootElement);
                            Validate(request, value, latest.Phase == "NotStarted" ? null : latest);
                            if (terminal) throw new InvalidDataException("Output after terminal frame.");
                            latest = value;
                            terminal = value.State != "Running";
                            progress?.Report(value);
                        }
                    }
                    catch { rejected = true; protocolFailure.Cancel(); throw; }
                });
                var errors = Task.Run(async () =>
                {
                    int count = 0; char[] block = new char[1024];
                    while (await process.StandardError.ReadAsync(block) is var read && read != 0)
                        if ((count += read) > 16384) { rejected = true; protocolFailure.Cancel(); break; }
                    return count;
                });
                var exited = process.WaitForExitAsync();
                try { await exited.WaitAsync(cancel.Token); }
                catch (OperationCanceledException)
                {
                    try { await process.StandardInput.WriteLineAsync("cancel"); await process.StandardInput.FlushAsync(); } catch (IOException) { }
                    try { await exited.WaitAsync(TimeSpan.FromSeconds(10)); }
                    catch (TimeoutException) { await TerminateAndWait(process, job); }
                }
                process.StandardInput.Close();
                try { await reader; } catch { rejected = true; }
                int stderr = await errors;
                if (rejected || stderr != 0 || !terminal || process.ExitCode != 0)
                    latest = latest with { State = token.IsCancellationRequested ? "Cancelled" : watchdog.IsCancellationRequested ? "TimedOut" : "Failed",
                        Phase = "Incomplete", UnavailableReason = rejected ? "ProtocolRejected" : "WorkerExitedWithoutAcceptedResult" };
                // OS has reclaimed every private/AWE allocation after confirmed process exit, including crash/forced termination.
                return latest with { Cleanup = "ProcessExit" };
            }
            finally
            {
                if (!process.HasExited)
                {
                    await TerminateAndWait(process, job);
                }
            }
        }
        finally { Execution.Release(); }
    }

    private static async Task TerminateAndWait(Process process, VerificationJob job)
    {
        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            catch (Win32Exception) when (process.HasExited) { }
            catch (Win32Exception)
            {
                // Closing stdin also releases a child still waiting for its initial request after an assignment failure.
                try { process.StandardInput.Close(); } catch (IOException) { }
                job.Dispose(); // Last owned job handle: terminate an assigned child even if the direct kill failed.
            }
        }
        await process.WaitForExitAsync(); // Never release execution ownership based solely on a sent kill request.
    }

    public static void Validate(VerificationWorkerRequest request, VerificationSnapshot value, VerificationSnapshot? previous = null)
    {
        long bytes = request.Memory?.Bytes ?? 0;
        if (value.RequestId != request.RequestId || value.State is not ("Running" or "Completed" or "Cancelled" or "TimedOut" or "Unavailable" or "Failed") ||
            value.Backend != (request.Memory?.Backend ?? "Compute") || value.RequestedBytes != bytes ||
            value.AllocatedBytes < 0 || value.AllocatedBytes > bytes || value.ComparedBytes < 0 || value.CompletedOperations < 0 ||
            value.CompletedPasses < 0 || value.Mismatches is < 0 or > 1 ||
            value.FirstMismatchByteOffset is { } offset && (offset < 0 || offset >= value.AllocatedBytes || offset % 8 != 0) ||
            value.Mismatches == 0 && value.FirstMismatchByteOffset is not null ||
            request.Memory is not null && value.Mismatches > 0 && value.FirstMismatchByteOffset is null ||
            value.Phase is not { Length: > 0 and <= 80 } || value.Cleanup is not ("NotStarted" or "Pending" or "Confirmed" or "ProcessExit") ||
            value.UnavailableReason is { Length: > 80 }) throw new InvalidDataException("Invalid verification frame.");
        if (value.Cleanup == "NotStarted" && (value.AllocatedBytes != 0 || value.ComparedBytes != 0 || value.CompletedOperations != 0 || value.CompletedPasses != 0 || value.Mismatches != 0) ||
            value.State != "Running" && value.Cleanup == "Pending") throw new InvalidDataException("Unconfirmed verification cleanup.");
        if (request.Memory is { } plan)
        {
            long operations = plan.Passes * VerificationAlgorithms.MemoryOperations(plan.PatternSet) + (plan.RetentionSeconds > 0 ? 1 : 0);
            if (value.CompletedPasses > plan.Passes || value.CompletedOperations > operations || value.ComparedBytes > bytes * operations ||
                value.AllocatedBytes > 0 && value.NonPaged != (plan.Backend == "PhysicalPages") ||
                value.State == "Completed" && (value.AllocatedBytes != bytes || value.Mismatches == 0 &&
                    (value.CompletedPasses != plan.Passes || value.CompletedOperations != operations || value.ComparedBytes != bytes * operations)))
                throw new InvalidDataException("Verification coverage does not match the approved memory plan.");
        }
        else if (value.AllocatedBytes != 0 || value.ComparedBytes != 0 || value.NonPaged || value.CompletedPasses != 0 || value.FirstMismatchByteOffset is not null ||
            value.State == "Completed" && value.CompletedOperations == 0 && value.Mismatches == 0) throw new InvalidDataException("Invalid CPU coverage.");
        if (previous is not null && (value.ComparedBytes < previous.ComparedBytes || value.CompletedOperations < previous.CompletedOperations || value.Mismatches < previous.Mismatches ||
            value.CompletedPasses < previous.CompletedPasses || value.AllocatedBytes < previous.AllocatedBytes))
            throw new InvalidDataException("Regressing verification coverage.");
    }
    private static async Task<string?> ReadLineBounded(TextReader reader, int maximum)
    {
        var text = new System.Text.StringBuilder(); char[] one = new char[1];
        while (await reader.ReadAsync(one) != 0)
        {
            if (one[0] == '\n') return text.ToString().TrimEnd('\r');
            if (text.Length == maximum) throw new InvalidDataException("Verification frame too long.");
            text.Append(one[0]);
        }
        return text.Length == 0 ? null : throw new InvalidDataException("Truncated verification frame.");
    }
}

internal sealed class VerificationJob : SafeHandleZeroOrMinusOneIsInvalid
{
    private VerificationJob() : base(true) { }
    internal static VerificationJob Create()
    {
        var job = CreateJobObject(0, null);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits = new ExtendedLimit { Basic = new BasicLimit { Flags = 0x2000 } }; // KILL_ON_JOB_CLOSE
        if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimit>()))
        { int error = Marshal.GetLastWin32Error(); job.Dispose(); throw new Win32Exception(error); }
        return job;
    }
    internal void Assign(Process process) { if (!AssignProcessToJobObject(this, process.Handle)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    protected override bool ReleaseHandle() => CloseHandle(handle);
    [StructLayout(LayoutKind.Sequential)] private struct BasicLimit
    { public long ProcessTime, JobTime; public uint Flags; public nuint MinimumWorkingSet, MaximumWorkingSet; public uint ActiveProcesses; public nuint Affinity; public uint Priority, Scheduling; }
    [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)] private struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern VerificationJob CreateJobObject(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetInformationJobObject(VerificationJob job, int information, ref ExtendedLimit limits, uint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AssignProcessToJobObject(VerificationJob job, nint process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
}
