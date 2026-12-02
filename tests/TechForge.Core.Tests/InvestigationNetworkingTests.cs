using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TechForge.AI;
using TechForge.Core;
using TechForge.Mobile;
using Xunit;

namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests
{
    private static DiagnosticSelection Operation(string id = "system") =>
        new(id, 1, JsonSerializer.SerializeToElement(new { }));

    private async Task<DiagnosticInvestigation> StartInvestigation(HttpClient client, string path,
        InvestigationMode mode = InvestigationMode.Assisted, InvestigationLimits? limits = null)
    {
        var objective = await Message(client, "Synthetic investigation objective");
        using var request = await client.PostAsJsonAsync(path, new InvestigationStart(objective.Id, mode, limits ?? new(),
            mode == InvestigationMode.Bounded ? [Operation()] : []));
        request.EnsureSuccessStatusCode();
        return (await request.Content.ReadFromJsonAsync<DiagnosticInvestigation>())!;
    }

    private async Task<DiagnosticInvestigation> WaitForStage(HttpClient client, string path, InvestigationStage stage)
    {
        DiagnosticInvestigation? state = null;
        await Wait(async () =>
        {
            state = await client.GetFromJsonAsync<DiagnosticInvestigation>(path);
            return state?.Stage == stage;
        });
        return state!;
    }

    private async Task<OutgoingReview> InvestigationReview(HttpClient client, string root, DiagnosticInvestigation state)
    {
        using var prepared = await client.PostAsJsonAsync(root + "/ai/prepare",
            new PrepareRequest(state.PendingTrigger!.Value, [], InvestigationId: state.Id));
        prepared.EnsureSuccessStatusCode();
        return (await prepared.Content.ReadFromJsonAsync<OutgoingReview>())!;
    }

    [Fact]
    public async Task InvestigationContinuesNativeToolAfterReviewedBatchAndRespectsScope()
    {
        await server.StopAsync();
        var outgoing = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var http = new HttpClient(new RouterHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(OpenRouterTests.Catalog.Replace("\"reasoning\"]", "\"reasoning\",\"tools\"]"),
                        Encoding.UTF8, "application/json")
                };
            outgoing.Enqueue(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var response = outgoing.Count == 1
                ? """
                    {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_investigation_1","type":"function","function":{"name":"propose_workbench_diagnostics","arguments":"{\"capabilities\":[\"system\"]}"}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":12,"completion_tokens":8}}
                    """
                : """
                    {"choices":[{"delta":{"content":"Synthetic next action"},"finish_reason":"stop"}],"usage":{"prompt_tokens":29,"completion_tokens":11}}
                    """;
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($"data: {response}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream")
            };
        }));
        await configuration.SaveCredentialAsync("OpenRouter", "synthetic-router-key");
        await configuration.SaveAsync(new() { Model = "vendor/model", AutomaticMemory = false, ExternalConsent = true,
            RedactionTerms = "synthetic-private-value" });
        engine = new(repository, database, configuration, [new OpenRouterProvider(http)], new(repository, attachments));
        server = new(repository, attachments, engine, sessions, events, clock);
        await server.StartAsync(options);
        var (client, id) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, _) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}";
        var diagnostics = route + "/diagnostics";
        var path = diagnostics + "/investigation";
        using var advertised = await client.PostAsJsonAsync(diagnostics + "/capabilities", new[] { Operation(), Operation("storage") });
        advertised.EnsureSuccessStatusCode();
        var state = await StartInvestigation(client, path, InvestigationMode.Bounded);
        using var otherRead = await other.GetAsync(path);
        Assert.Equal(HttpStatusCode.NoContent, otherRead.StatusCode);
        using var otherCase = await client.GetAsync($"/api/cases/{second.Id}/diagnostics/investigation");
        Assert.Equal(HttpStatusCode.Forbidden, otherCase.StatusCode);
        var review = await InvestigationReview(client, route, state);
        Assert.Empty(outgoing);
        using var approve = await client.PostAsJsonAsync(route + "/ai/approve", Approve(review));
        approve.EnsureSuccessStatusCode();
        state = await WaitForStage(client, path, InvestigationStage.AwaitingOperations);
        Assert.Equal(id, state.SessionId);
        Assert.Equal(20, state.ReportedTokens);
        Assert.Equal("call_investigation_1", state.Correlation!.CallId);
        using var outOfScope = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation("storage")], false, state.ProposalRunId, state.Id));
        Assert.False(outOfScope.IsSuccessStatusCode);
        using var authorized = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation()], false, state.ProposalRunId, state.Id));
        authorized.EnsureSuccessStatusCode();
        var permit = Assert.Single((await authorized.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        using var verify = await client.PostAsJsonAsync(path + $"/permits/{permit.Id}/verify", new { });
        verify.EnsureSuccessStatusCode();
        using var duplicateClaim = await client.PostAsJsonAsync(path + $"/permits/{permit.Id}/verify", new { });
        Assert.Equal(HttpStatusCode.Forbidden, duplicateClaim.StatusCode);
        var now = clock.GetUtcNow();
        var evidence = JsonSerializer.SerializeToElement(new { Windows = new[] { new { Caption = "synthetic-private-value" } } });
        using var saved = await client.PostAsJsonAsync(diagnostics + "/result",
            new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Completed, evidence, DiagnosticPrivilege.StandardUser));
        saved.EnsureSuccessStatusCode();
        state = await WaitForStage(client, path, InvestigationStage.AwaitingReview);
        Assert.Single(outgoing);
        var continuation = await InvestigationReview(client, route, state);
        Assert.Single(outgoing);
        Assert.Contains(permit.Id.ToString(), continuation.EvidenceText);
        Assert.DoesNotContain("synthetic-private-value", continuation.EvidenceText);
        using var approved = await client.PostAsJsonAsync(route + "/ai/approve", Approve(continuation));
        approved.EnsureSuccessStatusCode();
        state = await WaitForStage(client, path, InvestigationStage.Ended);
        Assert.Equal(2, outgoing.Count);
        Assert.Equal(60, state.ReportedTokens);
        Assert.Equal(permit.Id, Assert.Single(state.ResultIds));
        using var request = JsonDocument.Parse(outgoing.Last());
        var messages = request.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal("call_investigation_1", messages[^2].GetProperty("tool_calls")[0].GetProperty("id").GetString());
        Assert.Equal("call_investigation_1", messages[^1].GetProperty("tool_call_id").GetString());
        Assert.Contains(permit.Id.ToString(), messages[^1].GetProperty("content").GetString()!);
        Assert.DoesNotContain("synthetic-private-value", outgoing.Last());
        Assert.Equal(0, request.RootElement.GetProperty("provider").GetProperty("max_price").GetProperty("prompt").GetDecimal());
        Assert.False(request.RootElement.GetProperty("provider").GetProperty("allow_fallbacks").GetBoolean());
    }

    [Fact]
    public async Task UnsupportedModelCanInterpretManualResultsAfterRecoveryAndFreshReview()
    {
        var (client, previous) = await Pair(DeviceProfile.Repair, first.Id);
        var (other, replacement) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}";
        var diagnostics = route + "/diagnostics";
        var path = diagnostics + "/investigation";
        var state = await StartInvestigation(client, path);
        using var invalidResume = await other.PostAsJsonAsync(path + "/resume", new { });
        Assert.Equal(HttpStatusCode.Forbidden, invalidResume.StatusCode);
        using var noLocalApproval = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation()], false, InvestigationId: state.Id));
        Assert.False(noLocalApproval.IsSuccessStatusCode);
        using var approved = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation()], true, InvestigationId: state.Id));
        approved.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approved.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        using var claimed = await client.PostAsJsonAsync(path + $"/permits/{permit.Id}/verify", new { });
        claimed.EnsureSuccessStatusCode();
        var now = clock.GetUtcNow();
        using var saved = await client.PostAsJsonAsync(diagnostics + "/result",
            new DiagnosticSubmission(permit.Id, now, now, DiagnosticExecutionState.Unavailable,
                JsonSerializer.SerializeToElement(new { }), DiagnosticPrivilege.StandardUser));
        saved.EnsureSuccessStatusCode();
        sessions.Revoke(previous);
        using var revoked = await client.PostAsJsonAsync(path + $"/permits/{permit.Id}/verify", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var restarted = await other.PostAsJsonAsync(path + "/resume", new { });
        restarted.EnsureSuccessStatusCode();
        state = (await restarted.Content.ReadFromJsonAsync<DiagnosticInvestigation>())!;
        Assert.Equal(replacement, state.SessionId);
        Assert.True(state.ScopeRevoked);
        Assert.Equal(permit.Id, Assert.Single(state.ResultIds));
        Assert.Equal(InvestigationStage.AwaitingReview, state.Stage);
        var review = await InvestigationReview(other, route, state);
        Assert.Equal(0, provider.Calls);
        Assert.Contains(permit.Id.ToString(), review.EvidenceText);
        using var start = await other.PostAsJsonAsync(route + "/ai/approve", Approve(review));
        start.EnsureSuccessStatusCode();
        await WaitForStage(other, path, InvestigationStage.Ended);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task InvestigationWaitsForTechnicianAnswerAndUsesItAsTheNextSource()
    {
        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}";
        var path = route + "/diagnostics/investigation";
        provider.Reply = "DOMANDA_TECNICO: Synthetic follow-up question";
        var state = await StartInvestigation(client, path);
        var firstReview = await InvestigationReview(client, route, state);
        using var started = await client.PostAsJsonAsync(route + "/ai/approve", Approve(firstReview));
        started.EnsureSuccessStatusCode();
        state = await WaitForStage(client, path, InvestigationStage.AwaitingTechnician);
        Assert.NotNull(state.OutstandingQuestionMessageId);
        using var unrelated = await client.PostAsJsonAsync(path + "/answer", new InvestigationAnswer(state.ObjectiveId));
        Assert.Equal(HttpStatusCode.Conflict, unrelated.StatusCode);
        var answer = await Message(client, "Synthetic technician answer");
        using var accepted = await client.PostAsJsonAsync(path + "/answer", new InvestigationAnswer(answer.Id));
        accepted.EnsureSuccessStatusCode();
        state = (await accepted.Content.ReadFromJsonAsync<DiagnosticInvestigation>())!;
        Assert.Equal(answer.Id, Assert.Single(state.AnswerIds));
        var next = await InvestigationReview(client, route, state);
        Assert.Contains("Synthetic technician answer", next.UserText);
        Assert.Contains("Synthetic investigation objective", next.EvidenceText);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task RepairSessionUsesTheOperatorSelectedDuration()
    {
        var client = Client();
        var grant = sessions.CreateGrant(DeviceProfile.Repair, first.Id, 45);
        using var redemption = await client.PostAsJsonAsync("/api/pair", new PairRequest(grant.Code, "Synthetic duration", true));
        redemption.EnsureSuccessStatusCode();
        var device = Assert.Single(sessions.List());
        sessions.Approve(device.Id);
        Assert.Equal(clock.GetUtcNow().AddMinutes(45), device.ExpiresAt);
        clock.Advance(TimeSpan.FromMinutes(46));
        using var expired = await client.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task PausingInvestigationRevokesOutstandingPermitsAndPreservesExecutionBudget()
    {
        var (client, _) = await Pair(DeviceProfile.Repair, first.Id);
        var diagnostics = $"/api/cases/{first.Id}/diagnostics";
        var path = diagnostics + "/investigation";
        var state = await StartInvestigation(client, path, InvestigationMode.Manual, new(3, 1, 5, 2048, 2000));
        using var batch = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation(), Operation("storage")], true, InvestigationId: state.Id));
        Assert.False(batch.IsSuccessStatusCode);
        using var approved = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation()], true, InvestigationId: state.Id));
        approved.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approved.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        Assert.Equal(2048, permit.OutputLimit);
        using var pause = await client.PostAsJsonAsync(path + "/pause", new { });
        pause.EnsureSuccessStatusCode();
        using var revoked = await client.PostAsJsonAsync(path + $"/permits/{permit.Id}/verify", new { });
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        using var resume = await client.PostAsJsonAsync(path + "/resume", new { });
        resume.EnsureSuccessStatusCode();
        using var exhausted = await client.PostAsJsonAsync(diagnostics + "/approve",
            new DiagnosticApproval([Operation()], true, InvestigationId: state.Id));
        Assert.False(exhausted.IsSuccessStatusCode);
        clock.Advance(TimeSpan.FromMinutes(6));
        state = await WaitForStage(client, path, InvestigationStage.Ended);
        Assert.Equal(1, state.Executions);
    }
}
