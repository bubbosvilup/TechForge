using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TechForge.Core;
using TechForge.Mobile;
using Xunit;

namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests
{
    [Fact]
    public async Task ConfiguredMemoryPlanRequiresExactAdvertisementLocalApprovalAndSingleUseClaim()
    {
        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, first.Id);
        var operation = new DiagnosticSelection("memory.verify", 1, new MemoryVerificationPlan(16, 1, 60, "Virtual", "Standard").Json());
        var route = $"/api/cases/{first.Id}/diagnostics";
        using var unadvertised = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
        Assert.Equal(HttpStatusCode.Conflict, unadvertised.StatusCode);
        using var advertised = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation });
        advertised.EnsureSuccessStatusCode();
        using var automatic = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], false));
        Assert.Equal(HttpStatusCode.BadRequest, automatic.StatusCode);
        var larger = operation with { Parameters = new MemoryVerificationPlan(32, 1, 60, "Virtual", "Standard").Json() };
        using var escalation = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([larger], true));
        Assert.Equal(HttpStatusCode.Conflict, escalation.StatusCode);
        using var grouped = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation, new("system", 1, JsonSerializer.SerializeToElement(new { }))], true));
        Assert.Equal(HttpStatusCode.Forbidden, grouped.StatusCode);
        async Task<DiagnosticPermit> Approve()
        {
            using var approval = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
            approval.EnsureSuccessStatusCode(); return Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        }
        var stale = await Approve();
        using var changed = await client.PostAsJsonAsync(route + "/capabilities", new[] { larger }); changed.EnsureSuccessStatusCode();
        using var staleClaim = await client.PostAsJsonAsync($"{route}/permits/{stale.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, staleClaim.StatusCode);
        using var restored = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation }); restored.EnsureSuccessStatusCode();
        var permit = await Approve();
        using var foreign = await other.PostAsJsonAsync($"{route}/permits/{permit.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        using var claim = await client.PostAsJsonAsync($"{route}/permits/{permit.Id}/claim", new { }); claim.EnsureSuccessStatusCode();
        using var replay = await client.PostAsJsonAsync($"{route}/permits/{permit.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData("ComparedBytes", "0")]
    [InlineData("AllocatedBytes", "8")]
    [InlineData("CompletedOperations", "1")]
    [InlineData("NonPaged", "true")]
    [InlineData("Cleanup", "Pending")]
    [InlineData("RequestId", "00000000-0000-0000-0000-000000000000")]
    public async Task HubRejectsForgedCompletedCoverageThenAcceptsPartialUnverifiedEvidence(string field, string replacement)
    {
        var (client, session) = await Pair(DeviceProfile.Repair, first.Id);
        var operation = new DiagnosticSelection("memory.verify", 1, new MemoryVerificationPlan(16, 1, 60, "Virtual", "Standard").Json());
        var route = $"/api/cases/{first.Id}/diagnostics";
        using var advertised = await client.PostAsJsonAsync(route + "/capabilities", new[] { operation }); advertised.EnsureSuccessStatusCode();
        using var approval = await client.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true)); approval.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        using var claim = await client.PostAsJsonAsync($"{route}/permits/{permit.Id}/claim", new { }); claim.EnsureSuccessStatusCode();
        var id = Guid.NewGuid(); var now = clock.GetUtcNow();
        var row = SyntheticVerificationRow(id);
        row[field] = replacement;
        JsonElement Output(Dictionary<string, string> value) => JsonSerializer.SerializeToElement(new
        { Acquisition = new[] { new { ExecutionId = id.ToString("D"), Source = "SYNTHETIC ISOLATED TEST" } }, Verification = new[] { value } });
        using var forged = await client.PostAsJsonAsync(route + "/result", new DiagnosticSubmission(permit.Id, now, now,
            DiagnosticExecutionState.Completed, Output(row), DiagnosticPrivilege.StandardUser));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        row = SyntheticVerificationRow(id);
        row["State"] = "Cancelled"; row["CompletedOperations"] = "1"; row["CompletedPasses"] = "0"; row["ComparedBytes"] = (16L * 1048576).ToString(CultureInfo.InvariantCulture);
        var submission = new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Cancelled, Output(row), DiagnosticPrivilege.StandardUser);
        using var partial = await client.PostAsJsonAsync(route + "/result", submission); partial.EnsureSuccessStatusCode();
        using var retry = await client.PostAsJsonAsync(route + "/result", submission); retry.EnsureSuccessStatusCode();
        var saved = await repository.GetAsync(first.Id);
        var message = Assert.Single(saved!.Messages, message => message.Id == permit.Id);
        Assert.Equal($"Workbench:{session}", message.Source);
        Assert.Contains("Unverified machine observation", message.Content, StringComparison.Ordinal);
        var parsed = DiagnosticCaseEvidence.Parse(message.Content);
        Assert.NotNull(parsed);
        Assert.Equal("Cancelled", parsed.State);
        Assert.True(parsed.Incomplete);
        Assert.Contains("differenze 0", Assert.Single(parsed.Findings), StringComparison.Ordinal);
        Assert.Equal(0, provider.Calls);
    }

    private static Dictionary<string, string> SyntheticVerificationRow(Guid id) => new()
    {
        ["RequestId"] = id.ToString("D"), ["State"] = "Completed", ["Backend"] = "Virtual", ["RequestedBytes"] = "16777216", ["AllocatedBytes"] = "16777216",
        ["ComparedBytes"] = "301989888", ["CompletedPasses"] = "1", ["CompletedOperations"] = "18", ["Mismatches"] = "0", ["FirstMismatchByteOffset"] = "",
        ["NonPaged"] = "false", ["Phase"] = "PlannedPatternsCompleted", ["Cleanup"] = "ProcessExit", ["UnavailableReason"] = ""
    };
}
