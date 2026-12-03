using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class WorkbenchTests
{
    [Fact]
    public void CaseProjectionPreservesAWarningWithinItsOwnSnapshot()
    {
        var target = new DiagnosticComponentReference(Guid.NewGuid(), Guid.NewGuid());
        var permit = Permit(new("storage.smart.read", 1, DiagnosticRunner.Empty, target));
        ChatMessage Message(DiagnosticPermit grant, int sequence, DiagnosticExecutionState state, JsonElement output)
        {
            var now = DateTimeOffset.UtcNow;
            return new()
            {
                Id = grant.Id, Sequence = sequence, Source = $"Workbench:{grant.SessionId}",
                ContentType = MessageContentType.DiagnosticResult,
                Content = DiagnosticRegistry.Evidence(grant, new(grant.Id, now, now, state, output, DiagnosticPrivilege.StandardUser))
            };
        }
        var original = Message(permit, 1, DiagnosticExecutionState.Completed, JsonSerializer.SerializeToElement(new
        {
            PhysicalDisks = new[] { new { Id = target.ComponentId.ToString(), Model = "Synthetic disk" } },
            Findings = new[] { new { Severity = "Critical", Explanation = "Synthetic finding" } }
        }));
        var cancelled = Message(permit with { Id = Guid.NewGuid() }, 2, DiagnosticExecutionState.Cancelled, DiagnosticRunner.Empty);
        var replacement = Message(permit with { Id = Guid.NewGuid(), Operation = permit.Operation with
        {
            Component = new(Guid.NewGuid(), Guid.NewGuid())
        } }, 3, DiagnosticExecutionState.Unavailable, DiagnosticRunner.Empty);
        var summaries = DiagnosticCaseEvidence.Summaries([original, cancelled, replacement]);
        Assert.Contains("Riscontro precedente: Critical", summaries[cancelled.Id]);
        Assert.DoesNotContain("Synthetic finding", summaries[replacement.Id]);
        Assert.Contains("non verificato", summaries[original.Id]);
    }

    private static DiagnosticSelection Select(string id = "system", int version = 1, string input = "{}")
    {
        using var json = JsonDocument.Parse(input);
        return new(id, version, json.RootElement.Clone());
    }

    private static DiagnosticPermit Permit(DiagnosticSelection? selection = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), selection ?? Select(),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1));

    [Theory]
    [InlineData("unknown", 1, "{}")]
    [InlineData("system", 2, "{}")]
    [InlineData("system", 1, """{"command":"synthetic"}""")]
    [InlineData("system", 1, "[]")]
    public void RegistryRejectsUnsupportedOperations(string id, int version, string input) =>
        Assert.Throws<ArgumentException>(() => DiagnosticRegistry.Require(Select(id, version, input)));

    [Fact]
    public async Task RunnerRequiresLocalApprovalAndChecksCaseAndSessionBeforeCallingCollector()
    {
        var permit = Permit();
        var collector = new Collector(_ => Task.FromResult(DiagnosticRunner.Empty));
        var runner = new DiagnosticRunner(collector);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, permit.SessionId, false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, Guid.NewGuid(), permit.SessionId, true, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(permit, permit.CaseId, Guid.NewGuid(), true, default));
        Assert.Equal(0, collector.Count);
    }

    [Theory]
    [InlineData(false, DiagnosticExecutionState.TimedOut)]
    [InlineData(true, DiagnosticExecutionState.Cancelled)]
    public async Task RunnerTimesOutAndCancelsSyntheticOperations(bool cancel, DiagnosticExecutionState expected)
    {
        var permit = Permit();
        using var user = new CancellationTokenSource();
        var collector = new Collector(async token =>
        {
            if (cancel)
                user.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return DiagnosticRunner.Empty;
        });
        var result = await new DiagnosticRunner(collector, TimeSpan.FromMilliseconds(100))
            .RunAsync(permit, permit.CaseId, permit.SessionId, true, user.Token);
        Assert.Equal(expected, result.State);
        Assert.Equal(1, collector.Count);
        DiagnosticRegistry.ValidateResult(permit, result);
    }

    [Fact]
    public async Task ResultRoundTripsWithBoundedStructuredEvidence()
    {
        var permit = Permit();
        var output = JsonSerializer.SerializeToElement(new { Windows = new[] { new { Caption = "Synthetic Windows" } } });
        var collector = new Collector(_ => Task.FromResult(output));
        var result = await new DiagnosticRunner(collector).RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        var restored = JsonSerializer.Deserialize<DiagnosticSubmission>(JsonSerializer.Serialize(result))!;
        DiagnosticRegistry.ValidateResult(permit, restored);
        Assert.Equal(DiagnosticExecutionState.Completed, restored.State);
        using var evidence = JsonDocument.Parse(DiagnosticRegistry.Evidence(permit, restored));
        Assert.Equal(permit.Id, evidence.RootElement.GetProperty("sourceMessageId").GetGuid());
        Assert.Equal(permit.SessionId, evidence.RootElement.GetProperty("sessionId").GetGuid());
        Assert.True(evidence.RootElement.GetProperty("localApproval").GetBoolean());
        Assert.Equal("StandardUser", evidence.RootElement.GetProperty("executionPrivilege").GetString());
        Assert.Contains("Synthetic Windows", evidence.RootElement.GetProperty("output").GetRawText());

        var tooLarge = JsonSerializer.SerializeToElement(new
        {
            Windows = Enumerable.Range(0, 24).Select(_ => new { Caption = new string('x', 256), BuildNumber = new string('y', 256),
                Version = new string('z', 256), Availability = new string('a', 256) }).ToArray()
        });
        Assert.Throws<ArgumentException>(() => DiagnosticRegistry.ValidateResult(permit, restored with { Output = tooLarge }));
    }

    [Fact]
    public async Task RunnerCannotReplayAConsumedPermit()
    {
        var permit = Permit();
        var collector = new Collector(_ => Task.FromResult(DiagnosticRunner.Empty));
        var runner = new DiagnosticRunner(collector);
        await runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(permit, permit.CaseId, permit.SessionId, true, default));
        Assert.Equal(1, collector.Count);
    }

    [Fact]
    public async Task DriverCollectorRemovesLocalJoinKeyAndUsesExactEscapedIdentifier()
    {
        var source = new WindowsSource(query => query.Table == "DeviceErrors"
            ? [new() { ["PNPDeviceID"] = @"PCI\TEST&SIMULATED", ["Name"] = "Synthetic device" }]
            : [new() { ["DriverVersion"] = "1.2.3" }]);
        var output = await new WindowsDiagnostics(source).CollectAsync("drivers", default);
        var row = output.GetProperty("DeviceErrors")[0];
        Assert.Equal("1.2.3", row.GetProperty("DriverVersion").GetString());
        Assert.False(row.TryGetProperty("PNPDeviceID", out _));
        Assert.Equal(@"DeviceID='PCI\\TEST&SIMULATED'", source.Queries[1].Filter);
    }

    [Fact]
    public async Task EventCollectorRequestsOnlyBoundedSystemErrorMetadata()
    {
        var source = new WindowsSource(_ => []);
        var output = await new WindowsDiagnostics(source).CollectAsync("events", default);
        var query = Assert.Single(source.Queries);
        Assert.Equal("EventCode,SourceName,TimeGenerated", query.Fields);
        Assert.Contains("LogFile='System' AND EventType=1 AND TimeGenerated >=", query.Filter);
        Assert.Empty(output.GetProperty("SystemErrors").EnumerateArray());
    }

    [Fact]
    public async Task HttpsClientBindsCaseCarriesCsrfAndClearsSessionOnFailedDisconnect()
    {
        Assert.Throws<ArgumentException>(() => new HubClient("http://127.0.0.1"));
        Assert.Throws<ArgumentException>(() => new HubClient("https://example.test/unexpected"));
        var caseId = Guid.NewGuid();
        var session = new SessionInfo(Guid.NewGuid(), 1, caseId, DateTimeOffset.UtcNow.AddHours(1), true, "synthetic-csrf");
        var handler = new Transport(async request =>
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("https://hub.example.test:8443", request.Headers.GetValues("Origin").Single());
            switch (request.RequestUri.AbsolutePath)
            {
                case "/api/pair":
                    using (var input = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()))
                        Assert.True(input.RootElement.GetProperty("repairOnly").GetBoolean());
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(session) };
                case "/api/disconnect":
                    Assert.Equal(session.Csrf, request.Headers.GetValues("X-TechForge-CSRF").Single());
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                default:
                    Assert.Equal($"/api/cases/{caseId}", request.RequestUri.AbsolutePath);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new CaseInfo(caseId, "Synthetic", "TF-1", 1, false, [], [], false, null))
                    };
            }
        });
        using var hub = new HubClient("https://hub.example.test:8443", handler);
        Assert.Equal(session, await hub.PairAsync("synthetic", "Test", default));
        Assert.Equal(caseId, (await hub.CaseAsync(default)).Id);
        await Assert.ThrowsAsync<HubClientException>(() => hub.DisconnectAsync(default));
        Assert.True(handler.Disposed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.CaseAsync(default));
    }

    private sealed class WindowsSource(Func<WindowsDiagnosticQuery, List<Dictionary<string, string>>> read)
        : IWindowsDiagnosticSource
    {
        public List<WindowsDiagnosticQuery> Queries { get; } = [];
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public List<Dictionary<string, string>> Read(WindowsDiagnosticQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Queries.Add(query);
            return read(query);
        }
    }

    private sealed class Collector(Func<CancellationToken, Task<JsonElement>> collect) : IDiagnosticCollector
    {
        public int Count { get; private set; }
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public Task<JsonElement> CollectAsync(string capability, CancellationToken token)
        {
            Count++;
            return collect(token);
        }
    }

    private sealed class Transport(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public bool Disposed { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
