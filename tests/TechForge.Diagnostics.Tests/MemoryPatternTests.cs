using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class MemoryPatternTests
{
    [Fact]
    public void SyntheticOwnedWordsCoverDeclaredPatternsAndNeverCertifyPhysicalRam()
    {
        ulong[] synthetic = new ulong[32];
        var result = MemoryPatternAlgorithm.Check(synthetic, 2, CancellationToken.None);
        Assert.Equal(256, result.BufferBytes);
        Assert.Equal(256 * 16, result.ComparedBytes);
        Assert.Equal(2, result.CompletedPasses);
        Assert.Equal(16, result.CompletedPatterns);
        Assert.Equal(0, result.ReadbackMismatches);
        Assert.Null(result.FirstMismatchByteOffset);
    }

    [Fact]
    public void SyntheticMismatchReportsRelativeOffsetAndStopsWithoutInferringADimm()
    {
        var result = MemoryPatternAlgorithm.Check(new ulong[32], 2, CancellationToken.None,
            (index, word) => index == 7 ? word ^ 1UL : word);
        Assert.Equal(1, result.ReadbackMismatches);
        Assert.Equal(56, result.FirstMismatchByteOffset);
        Assert.Equal(64, result.ComparedBytes);
        Assert.Equal(0, result.CompletedPatterns);
        Assert.Equal(0, result.CompletedPasses);
    }

    [Fact]
    public async Task ProductionToolRequiresSingleUseExactApprovalBeforeCallingAnyBackend()
    {
        int calls = 0;
        var tool = new MemoryPatternTool(_ =>
        {
            calls++;
            return Task.FromResult(new MemoryPatternCheck(256, 4096, 2, 16, 0, null));
        });
        var engine = new DiagnosticEngine(new([tool]), new TestEnvironment());
        var input = DiagnosticJson.Element(new { });
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(MemoryPatternTool.Id, input)).State);
        Assert.Equal(0, calls);
        Assert.Throws<ArgumentException>(() => tool.Validate(DiagnosticJson.Element(new { bytes = int.MaxValue })));
        var grant = engine.ApproveOperation(MemoryPatternTool.Id, input);
        var result = await engine.ExecuteAsync(MemoryPatternTool.Id, input, grant);
        Assert.Equal(CompletionState.Completed, result.State);
        Assert.Equal(1, calls);
        Assert.Contains(result.Limitations, limitation => limitation.Contains("Does not test all RAM", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Observations, observation => observation.Label.Contains("Healthy", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(CompletionState.Rejected, (await engine.ExecuteAsync(MemoryPatternTool.Id, input, grant)).State);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SyntheticCancellationDoesNotContinueWriting()
    {
        using var stop = new CancellationTokenSource(); stop.Cancel();
        ulong[] words = Enumerable.Repeat(42UL, 32).ToArray();
        Assert.ThrowsAny<OperationCanceledException>(() => MemoryPatternAlgorithm.Check(words, 2, stop.Token));
        Assert.All(words, word => Assert.Equal(42UL, word));
    }
}
