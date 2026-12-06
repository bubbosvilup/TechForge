using System.ComponentModel;
using System.Text.Json;
using TechForge.Core;
using TechForge.Diagnostics;

if (args is not ["--verification-worker-v1"]) return 64;
VerificationWorkerRequest request;
try
{
    string? input = await ReadInput(2048);
    if (input is null) return 65;
    using var document = JsonDocument.Parse(input, new() { MaxDepth = 8 });
    request = VerificationWorkerRequest.Read(document.RootElement);
}
catch (Exception error) when (error is JsonException or ArgumentException or IOException) { return 65; }
using var stop = new CancellationTokenSource();
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(request.Memory?.MaxSeconds ?? request.Cpu!.MaxSeconds));
using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, deadline.Token);
_ = Task.Run(async () =>
{
    try { _ = await ReadInput(16); stop.Cancel(); }
    catch (IOException) { stop.Cancel(); }
});
var outputGate = new object();
var latest = new VerificationSnapshot(request.RequestId, "Running", request.Memory?.Backend ?? "Compute",
    request.Memory?.Bytes ?? 0, 0, 0, 0, 0, 0, null, false, "Starting", "Pending");
void Publish(VerificationSnapshot value)
{
    lock (outputGate) { latest = value; Console.Out.WriteLine(JsonSerializer.Serialize(value, VerificationJson.Options)); Console.Out.Flush(); }
}
try
{
    if (request.Memory is { } plan)
    {
        using (var region = WindowsVerificationMemory.Allocate(plan))
        {
            latest = VerificationAlgorithms.Memory(request.RequestId, plan, region, snapshot =>
            {
                Publish(snapshot with { State = "Running" });
                if (WindowsVerificationMemory.Available().AvailableBytes < 256L * 1048576)
                    throw new InsufficientMemoryException("Operating-system reserve exhausted.");
            }, lifetime.Token);
        }
        latest = latest with { State = latest.State == "Cancelled" && deadline.IsCancellationRequested && !stop.IsCancellationRequested ? "TimedOut" : latest.State, Cleanup = "Confirmed" };
    }
    else
    {
        long iterations = 0, mismatches = 0;
        var cpuPlan = request.Cpu!;
        var workers = Enumerable.Range(0, cpuPlan.Workers).Select(_ => Task.Factory.StartNew(() =>
        {
            while (!lifetime.IsCancellationRequested)
            {
                if (!VerificationAlgorithms.CpuKnownVectors()) { Interlocked.CompareExchange(ref mismatches, 1, 0); stop.Cancel(); break; }
                Interlocked.Increment(ref iterations);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        var all = Task.WhenAll(workers);
        while (!all.IsCompleted)
        {
            await Task.WhenAny(all, Task.Delay(1000));
            Publish(latest with { CompletedOperations = Interlocked.Read(ref iterations), Mismatches = Interlocked.Read(ref mismatches), Phase = "KnownVectors" });
        }
        await all;
        latest = latest with { CompletedOperations = iterations, Mismatches = mismatches, Cleanup = "Confirmed",
            State = mismatches > 0 || deadline.IsCancellationRequested && !stop.IsCancellationRequested ? "Completed" : "Cancelled",
            Phase = mismatches > 0 ? "MismatchObserved" : "KnownVectorsStopped" };
    }
}
catch (Win32Exception error)
{ latest = latest with { State = "Unavailable", Cleanup = "ProcessExit", UnavailableReason = error.NativeErrorCode == 1300 || error.NativeErrorCode == 1314 ? "LockMemoryPrivilegeUnavailable" : "NativeAllocationUnavailable" }; }
catch (Exception error) when (error is InsufficientMemoryException or OutOfMemoryException)
{ latest = latest with { State = "Unavailable", Cleanup = "ProcessExit", UnavailableReason = "InsufficientMemory" }; }
catch (Exception)
{ latest = latest with { State = "Failed", Cleanup = "ProcessExit", UnavailableReason = "WorkerFailure" }; }
Publish(latest);
return latest.State is "Failed" ? 1 : 0;

static async Task<string?> ReadInput(int maximum)
{
    var line = new System.Text.StringBuilder(); char[] one = new char[1];
    while (await Console.In.ReadAsync(one) != 0)
    {
        if (one[0] == '\n') return line.ToString().TrimEnd('\r');
        if (line.Length == maximum) throw new IOException("Input frame limit.");
        line.Append(one[0]);
    }
    return null;
}
