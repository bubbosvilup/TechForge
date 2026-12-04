using System.IO;
using System.Text.Json;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class WindowsCommandTests
{
    private static DiagnosticSelection Select(string id = "windows.dism.check") => new(id, 1, DiagnosticRunner.Empty);

    [Fact]
    public void RegistryRejectsAdditionalArgumentsAndBlockedRepairs()
    {
        var selection = Select();
        var operation = DiagnosticRegistry.Require(selection);
        Assert.Equal("dism.exe /Online /Cleanup-Image /CheckHealth", operation.Command!.ExactCommand);
        var tampered = selection with { Parameters = JsonSerializer.SerializeToElement(new { arguments = "/RestoreHealth" }) };
        Assert.False(selection.Matches(tampered));
        Assert.Throws<ArgumentException>(() => DiagnosticRegistry.Require(tampered));
        Assert.All(DiagnosticRegistry.BlockedRepairs, repair =>
            Assert.Throws<ArgumentException>(() => DiagnosticRegistry.Require(Select(repair.Id))));
        Assert.Equal(@"C:\Windows\System32\dism.exe",
            NativeWindowsCommandProcessFactory.Resolve(@"C:\Windows\System32", "dism.exe"));
        Assert.Throws<InvalidOperationException>(() => NativeWindowsCommandProcessFactory.Resolve(@"C:\Windows\System32", "cmd.exe"));
        Assert.Throws<InvalidOperationException>(() => NativeWindowsCommandProcessFactory.Resolve("System32", "sfc.exe"));
    }

    [Theory]
    [InlineData("No component store corruption detected.", WindowsCommandInterpretation.NoComponentStoreCorruption)]
    [InlineData("Nessun danneggiamento dell'archivio componenti rilevato.", WindowsCommandInterpretation.NoComponentStoreCorruption)]
    [InlineData("Localized output that is not recognized", WindowsCommandInterpretation.Unknown)]
    public async Task InterpretExactLinesAndPreserveUnrecognizedOutput(string text, WindowsCommandInterpretation expected)
    {
        var process = new FakeProcess(text, "", Task.FromResult(0));
        var capture = await new WindowsCommandExecution(new Factory(process)).ExecuteAsync(DiagnosticRegistry.Require(Select()), null, default);
        Assert.Equal(text, capture.Output);
        Assert.Equal(expected, capture.Interpretation);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task BoundedStreamsPreserveFailureAndStderr()
    {
        var process = new FakeProcess(new string('x', 5000), "fixture error", Task.FromResult(5));
        var updates = new List<(bool Error, string Value)>();
        var capture = await new WindowsCommandExecution(new Factory(process)).ExecuteAsync(
            DiagnosticRegistry.Require(Select()), new ImmediateProgress(updates), default);
        Assert.Equal(DiagnosticExecutionState.Failed, capture.State);
        Assert.Equal(5, capture.ExitCode);
        Assert.Equal(4096, capture.Output.Length);
        Assert.Equal("fixture error", capture.Error);
        Assert.True(capture.Truncated);
        Assert.Contains(updates, update => update.Error && update.Value == "fixture error");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task CancelsOrTimesOutAndRecordsWhetherExitWasConfirmed(bool cancel, bool confirmed)
    {
        var exit = new TaskCompletionSource<int>();
        var process = new FakeProcess("partial", "", exit.Task, confirmed);
        using var cts = new CancellationTokenSource();
        var executor = new WindowsCommandExecution(new Factory(process), cancel ? TimeSpan.FromSeconds(4) : TimeSpan.FromMilliseconds(30));
        var task = executor.ExecuteAsync(DiagnosticRegistry.Require(Select()), null, cts.Token);
        if (cancel) cts.Cancel();
        var capture = await task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(cancel ? DiagnosticExecutionState.Cancelled : DiagnosticExecutionState.TimedOut, capture.State);
        Assert.Equal(confirmed, capture.TerminationConfirmed);
        Assert.Equal("partial", capture.Output);
        Assert.True(process.Disposed);
        exit.TrySetResult(1);
    }

    [Fact]
    public async Task ExistingRunnerEnforcesCaseSessionPrivilegeExpiryAndReplay()
    {
        var now = DateTimeOffset.UtcNow;
        var permit = new DiagnosticPermit(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Select(), now, now.AddMinutes(2));
        int calls = 0;
        Task<(DiagnosticExecutionState, JsonElement)> Run(DiagnosticCapability capability, CancellationToken token)
        {
            calls++;
            Assert.Equal(RegisteredWindowsCommand.DismCheckHealth, capability.Command!.Kind);
            return Task.FromResult((DiagnosticExecutionState.Completed, Summary()));
        }
        var runner = new DiagnosticRunner(new PrivilegeCollector(DiagnosticPrivilege.Elevated));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, Guid.NewGuid(), permit.SessionId, true, default, command: Run));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, Guid.NewGuid(), true, default, command: Run));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit with { ExpiresAtUtc = now.AddSeconds(-1) },
            permit.CaseId, permit.SessionId, true, default, command: Run));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, permit.SessionId, false, default, command: Run));
        var standard = new DiagnosticRunner(new PrivilegeCollector(DiagnosticPrivilege.StandardUser));
        Assert.Equal(DiagnosticExecutionState.Unavailable, (await standard.RunAsync(permit, permit.CaseId,
            permit.SessionId, true, default, command: Run)).State);
        Assert.Equal(0, calls);
        var completed = await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default, command: Run);
        Assert.Equal(DiagnosticExecutionState.Completed, completed.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default, command: Run));
        Assert.Equal(1, calls);
        Assert.Throws<ArgumentException>(() => DiagnosticRegistry.ValidateResult(permit, completed with
        { Output = JsonSerializer.SerializeToElement(new { Stdout = new[] { new { Text = "unreviewed data" } } }) }));
    }

    [Fact]
    public async Task SequenceComposesOnlyOptionalIntegrityCheck()
    {
        var sequence = new DiagnosticSequence();
        await sequence.RunAsync(new(Guid.NewGuid(), null, null), () => true, _ => false, () => [],
            (_, _) => Task.FromResult(new SequenceOutcome(SequenceState.Completed)), includeWindowsIntegrity: true);
        Assert.Equal(SequenceOperation.WindowsIntegrity, sequence.Entries[^1].Step.Operation);
        Assert.Equal(4, sequence.Total);
    }

    private static JsonElement Summary() => JsonSerializer.SerializeToElement(new
    {
        CommandSummary = new[] { new { ExitCode = "0", Interpretation = "Unknown", Truncated = "false", Termination = "NotRequested" } }
    });

    private sealed class PrivilegeCollector(DiagnosticPrivilege privilege) : IDiagnosticCollector
    {
        public DiagnosticPrivilege GetExecutionPrivilege() => privilege;
        public Task<JsonElement> CollectAsync(string capability, CancellationToken token) => throw new InvalidOperationException();
    }

    private sealed class ImmediateProgress(List<(bool, string)> updates) : IProgress<(bool, string)>
    {
        public void Report((bool, string) value) => updates.Add(value);
    }

    private sealed class Factory(FakeProcess process) : ICommandProcessFactory
    {
        public ICommandProcess Start(WindowsCommandDefinition definition) => process;
    }

    private sealed class FakeProcess(string output, string error, Task<int> exit, bool confirmed = true) : ICommandProcess
    {
        public TextReader Output { get; } = new StringReader(output);
        public TextReader Error { get; } = new StringReader(error);
        public bool Disposed { get; private set; }
        public Task<int> ExitAsync() => exit;
        public Task<bool> TerminateAsync() => Task.FromResult(confirmed);
        public void Dispose() => Disposed = true;
    }
}
