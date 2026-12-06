using System.Text.Json;
using TechForge.Core;

namespace TechForge.Workbench;

internal interface IDiagnosticCollector
{
    DiagnosticPrivilege GetExecutionPrivilege();
    Task<JsonElement> CollectAsync(string capability, CancellationToken token);
}
internal interface IPermitDiagnosticCollector
{
    Task<JsonElement> CollectAsync(DiagnosticPermit permit, CancellationToken token);
}

internal sealed class DiagnosticRunner(IDiagnosticCollector collector, TimeSpan? testTimeout = null)
{
    internal static JsonElement Empty { get; } = JsonSerializer.SerializeToElement(new Dictionary<string, string>());
    private readonly Dictionary<Guid, DateTimeOffset> usedPermits = [];

    public async Task<DiagnosticSubmission> RunAsync(DiagnosticPermit permit, Guid caseId, Guid sessionId,
        bool approved, CancellationToken cancellation, Func<DiagnosticPermit, CancellationToken, Task<JsonElement>>? boundedCollection = null, bool awaitBoundRelease = false,
        Func<DiagnosticCapability, CancellationToken, Task<(DiagnosticExecutionState State, JsonElement Output)>>? command = null)
    {
        var capability = DiagnosticRegistry.Require(permit.Operation);
        var started = DateTimeOffset.UtcNow;
        if (!approved || permit.CaseId != caseId || permit.SessionId != sessionId || permit.ExpiresAtUtc <= started)
            throw new InvalidOperationException("Approvazione locale mancante o operazione non associata.");
        lock (usedPermits)
        {
            foreach (var expired in usedPermits.Where(entry => entry.Value <= started).Select(entry => entry.Key).ToArray())
                usedPermits.Remove(expired);
            if (usedPermits.Count >= 512 || !usedPermits.TryAdd(permit.Id, permit.ExpiresAtUtc))
                throw new InvalidOperationException("Operazione già acquisita o limite delle autorizzazioni raggiunto.");
        }
        using var limit = new CancellationTokenSource(testTimeout ?? TimeSpan.FromSeconds(capability.TimeoutSeconds));
        using var permitExpiry = new CancellationTokenSource(permit.ExpiresAtUtc - started);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellation, permitExpiry.Token);
        var state = DiagnosticExecutionState.Completed;
        var output = Empty;
        var privilege = DiagnosticPrivilege.Unknown;
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            privilege = collector.GetExecutionPrivilege();
            if (capability.Command is not null)
            {
                if (privilege != DiagnosticPrivilege.Elevated || command is null)
                    return new(permit.Id, started, DateTimeOffset.UtcNow, DiagnosticExecutionState.Unavailable, Empty, privilege);
                var remaining = permit.ExpiresAtUtc - DateTimeOffset.UtcNow;
                if (remaining <= TimeSpan.Zero) throw new OperationCanceledException();
                using var expiry = new CancellationTokenSource(remaining);
                using var boundToken = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, expiry.Token);
                (state, output) = await command(capability, boundToken.Token);
                DiagnosticRegistry.ValidateResult(permit, new(permit.Id, started, DateTimeOffset.UtcNow, state, output, privilege));
                return new(permit.Id, started, DateTimeOffset.UtcNow, state, output, privilege);
            }
            if (boundedCollection is not null && (capability.SideEffects is "BoundedMonitoring" or "ContinuousMonitoring" or "ResourceIntensive" || awaitBoundRelease))
            {
                var remaining = permit.ExpiresAtUtc - DateTimeOffset.UtcNow;
                if (remaining <= TimeSpan.Zero) throw new OperationCanceledException();
                using var expiry = new CancellationTokenSource(remaining);
                using var boundToken = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, expiry.Token);
                output = await boundedCollection(permit, boundToken.Token);
                if (!capability.PreservesPartialEvidence) boundToken.Token.ThrowIfCancellationRequested();
                else if (boundToken.IsCancellationRequested)
                    state = cancellation.IsCancellationRequested ? DiagnosticExecutionState.Cancelled : DiagnosticExecutionState.TimedOut;
            }
            else
            {
                var collection = collector is IPermitDiagnosticCollector bound
                    ? bound.CollectAsync(permit, linked.Token)
                    : capability.RequiresComponent ? throw new InvalidOperationException("Componente non risolvibile.")
                    : collector.CollectAsync(capability.Id, linked.Token);
                // This sealed resource operation owns a private allocation; await its cancellation cleanup.
                output = capability.SideEffects == "ResourceIntensive" ? await collection : await collection.WaitAsync(linked.Token);
            }
            if (!capability.PreservesPartialEvidence) linked.Token.ThrowIfCancellationRequested();
            if (capability.IsConfiguredVerification && output.TryGetProperty("Verification", out var rows) && rows.GetArrayLength() == 1)
            {
                var terminal = rows[0].GetProperty("State").GetString();
                state = linked.IsCancellationRequested ? cancellation.IsCancellationRequested ? DiagnosticExecutionState.Cancelled : DiagnosticExecutionState.TimedOut :
                    Enum.TryParse<DiagnosticExecutionState>(terminal, out var mapped) ? mapped : DiagnosticExecutionState.Failed;
            }
            if (!output.EnumerateObject().Any())
                state = linked.IsCancellationRequested
                    ? cancellation.IsCancellationRequested ? DiagnosticExecutionState.Cancelled : DiagnosticExecutionState.TimedOut
                    : DiagnosticExecutionState.Unavailable;
            DiagnosticRegistry.ValidateResult(permit, new(permit.Id, started, DateTimeOffset.UtcNow, state, output, privilege));
        }
        catch (OperationCanceledException)
        {
            state = cancellation.IsCancellationRequested ? DiagnosticExecutionState.Cancelled : DiagnosticExecutionState.TimedOut;
            output = Empty;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state = DiagnosticExecutionState.Failed;
            output = Empty;
        }
        return new(permit.Id, started, DateTimeOffset.UtcNow, state, output, privilege);
    }
}
