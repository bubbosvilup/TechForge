using System.Text.Json;
using TechForge.AI;
using TechForge.Core;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class HardwareVerificationContractTests
{
    private static readonly MemoryVerificationPlan Plan = new(32, 2, 60, "Virtual", "Extended");
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"memoryMiB\":32,\"passes\":2,\"maxSeconds\":60,\"backend\":\"Virtual\",\"patternSet\":\"Extended\"}")]
    [InlineData("{\"memoryMiB\":32,\"passes\":2,\"maxSeconds\":60,\"backend\":\"Virtual\",\"patternSet\":\"Extended\",\"retentionSeconds\":0,\"command\":\"anything\"}")]
    [InlineData("{\"memoryMiB\":32,\"memoryMiB\":64,\"passes\":2,\"maxSeconds\":60,\"backend\":\"Virtual\",\"patternSet\":\"Extended\",\"retentionSeconds\":0}")]
    [InlineData("{\"memoryMiB\":\"32\",\"passes\":2,\"maxSeconds\":60,\"backend\":\"Virtual\",\"patternSet\":\"Extended\",\"retentionSeconds\":0}")]
    public void MissingUnknownDuplicateAndCoercedMemoryParametersAreRejected(string json)
    {
        using var document = JsonDocument.Parse(json);
        var error = Record.Exception(() => MemoryVerificationPlan.Read(document.RootElement));
        Assert.True(error is ArgumentException or JsonException);
    }
    [Fact]
    public void PlanBoundsRejectBackendAndRetentionEscalation()
    {
        foreach (var invalid in new[] { Plan with { MemoryMiB = 15 }, Plan with { MemoryMiB = 1048577 }, Plan with { Passes = 0 },
            Plan with { Passes = 33 }, Plan with { MaxSeconds = 28801 }, Plan with { MaxSeconds = 0 }, Plan with { RetentionSeconds = -1 },
            Plan with { RetentionSeconds = 601 }, Plan with { RetentionSeconds = 60 }, Plan with { Backend = "Kernel" }, Plan with { PatternSet = "Unknown" } })
            Assert.Throws<ArgumentException>(() => MemoryVerificationPlan.Read(invalid.Json()));
        Assert.Equal(Plan, MemoryVerificationPlan.Read(Plan.Json()));
        Assert.Equal(1048576L * 1048576, MemoryVerificationPlan.Read((Plan with { MemoryMiB = 1048576 }).Json()).Bytes);
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"workers\":1,\"maxSeconds\":1,\"path\":\"x\"}")]
    [InlineData("{\"workers\":1,\"maxSeconds\":1,\"workers\":2}")]
    [InlineData("{\"workers\":0,\"maxSeconds\":1}")]
    [InlineData("{\"workers\":257,\"maxSeconds\":1}")]
    [InlineData("{\"workers\":1,\"maxSeconds\":28801}")]
    public void CpuPlansHaveExactBoundedParameters(string json)
    {
        using var document = JsonDocument.Parse(json);
        var error = Record.Exception(() => CpuVerificationPlan.Read(document.RootElement));
        Assert.True(error is ArgumentException or JsonException);
    }
    [Fact]
    public void SelectionMatchesExactTypedPlanRegardlessOfPropertyOrder()
    {
        var original = new DiagnosticSelection("memory.verify", 1, Plan.Json());
        using var reordered = JsonDocument.Parse("{\"retentionSeconds\":0,\"patternSet\":\"Extended\",\"backend\":\"Virtual\",\"maxSeconds\":60,\"passes\":2,\"memoryMiB\":32}");
        Assert.True(original.Matches(original with { Parameters = reordered.RootElement }));
        Assert.False(original.Matches(original with { Parameters = (Plan with { MemoryMiB = 64 }).Json() }));
        Assert.False(original.Matches(original with { Parameters = (Plan with { Backend = "PhysicalPages" }).Json() }));
        Assert.False(original.Matches(original with { Parameters = (Plan with { RetentionSeconds = 1 }).Json() }));
    }
    [Fact]
    public void ConfigurableResourceSuitesAreNotDefaultEmptyCapabilitiesOrAiTools()
    {
        Assert.DoesNotContain(DiagnosticRegistry.Available, item => item.IsConfiguredVerification);
        var description = DiagnosticToolCall.Describe(DiagnosticRegistry.Available.Concat(DiagnosticRegistry.ConfiguredTests).ToArray()).ToJsonString();
        foreach (var id in new[] { "memory.verify", "cpu.verify" })
        {
            Assert.DoesNotContain(id, description, StringComparison.Ordinal);
            var selection = new DiagnosticSelection(id, 1, id == "memory.verify" ? Plan.Json() : new CpuVerificationPlan(1, 1).Json());
            Assert.True(DiagnosticRegistry.Require(selection).IsManualOnly);
            Assert.Throws<ArgumentException>(() => InvestigationPolicy.Validate(new(Guid.NewGuid(), InvestigationMode.Bounded, new(), [selection])));
        }
    }

    [Fact]
    public void WorkerTransportRejectsDuplicateNestedParametersAndMissingSnapshotFields()
    {
        var id = Guid.NewGuid();
        var request = new VerificationWorkerRequest(id, Plan, null);
        var json = JsonSerializer.Serialize(request, VerificationJson.Options);
        using var valid = JsonDocument.Parse(json);
        Assert.Equal(request, VerificationWorkerRequest.Read(valid.RootElement));
        foreach (var invalid in new[] { json.Replace("\"memoryMiB\":32", "\"memoryMiB\":32,\"memoryMiB\":64", StringComparison.Ordinal),
            json.Replace("\"cpu\":null", "\"cpu\":{\"workers\":1,\"maxSeconds\":1}", StringComparison.Ordinal),
            json.Replace("\"requestId\":", "\"command\":\"arbitrary\",\"requestId\":", StringComparison.Ordinal) })
        {
            using var document = JsonDocument.Parse(invalid);
            Assert.Throws<ArgumentException>(() => VerificationWorkerRequest.Read(document.RootElement));
        }
        using var missing = JsonDocument.Parse("{}");
        Assert.Throws<ArgumentException>(() => VerificationSnapshot.Read(missing.RootElement));
        var snapshot = new VerificationSnapshot(id, "Unavailable", Plan.Backend, Plan.Bytes, 0, 0, 0, 0, 0, null, false, "NotStarted", "NotStarted");
        json = JsonSerializer.Serialize(snapshot, VerificationJson.Options);
        using var duplicated = JsonDocument.Parse(json.Replace("\"mismatches\":0", "\"mismatches\":0,\"mismatches\":1", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => VerificationSnapshot.Read(duplicated.RootElement));
    }

    [Fact]
    public void FirstCpuFaultRemainsVisibleInCaseSummaryAndIncompleteCoverage()
    {
        var now = DateTimeOffset.UtcNow; var id = Guid.NewGuid();
        var permit = new DiagnosticPermit(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new("cpu.verify", 1, new CpuVerificationPlan(1, 1).Json()), now, now.AddMinutes(1));
        var output = JsonSerializer.SerializeToElement(new
        {
            Acquisition = new[] { new { ExecutionId = id.ToString("D"), State = "Completed" } },
            Verification = new[] { new { RequestId = id.ToString("D"), State = "Completed", Backend = "Compute", RequestedBytes = "0", AllocatedBytes = "0",
                ComparedBytes = "0", CompletedPasses = "0", CompletedOperations = "0", Mismatches = "1", FirstMismatchByteOffset = "", NonPaged = "false",
                Phase = "MismatchObserved", Cleanup = "ProcessExit", UnavailableReason = "" } }
        });
        var result = new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.StandardUser);
        DiagnosticRegistry.ValidateResult(permit, result);
        var parsed = DiagnosticCaseEvidence.Parse(DiagnosticRegistry.Evidence(permit, result));
        Assert.NotNull(parsed); Assert.True(parsed.Incomplete);
        Assert.Contains("differenze 1", Assert.Single(parsed.Findings), StringComparison.Ordinal);
        Assert.Contains("nessuna certificazione", parsed.Findings[0], StringComparison.Ordinal);
    }
}
