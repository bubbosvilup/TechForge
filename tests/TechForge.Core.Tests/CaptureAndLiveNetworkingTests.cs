using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TechForge.Core;
using TechForge.Mobile;
using TechForge.AI;
using Xunit;

namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests
{
    [Fact]
    public async Task ProcessMemoryCheckIsManualOnlySingleUseAndNeverOfferedToAi()
    {
        Assert.DoesNotContain("memory.pattern", DiagnosticToolCall.Describe(DiagnosticRegistry.Available).ToJsonString(), StringComparison.Ordinal);
        var (workbench, _) = await Pair(DeviceProfile.Repair, first.Id);
        var operation = new DiagnosticSelection("memory.pattern", 1, JsonSerializer.SerializeToElement(new { }));
        Assert.Throws<ArgumentException>(() => InvestigationPolicy.Validate(new(Guid.NewGuid(), InvestigationMode.Bounded, new(), [operation])));
        var route = $"/api/cases/{first.Id}/diagnostics";
        using var advertised = await workbench.PostAsJsonAsync(route + "/capabilities", new[] { operation });
        advertised.EnsureSuccessStatusCode();
        using var automatic = await workbench.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], false));
        Assert.Equal(HttpStatusCode.BadRequest, automatic.StatusCode);
        using var approval = await workbench.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([operation], true));
        approval.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        using var claim = await workbench.PostAsJsonAsync(route + $"/permits/{permit.Id}/claim", new { });
        claim.EnsureSuccessStatusCode();
        using var replay = await workbench.PostAsJsonAsync(route + $"/permits/{permit.Id}/claim", new { });
        Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
        var timestamp = clock.GetUtcNow();
        var output = JsonSerializer.SerializeToElement(new { Components = new[] { new { Label = "SYNTHETIC process-owned memory", ComparedBytes = "4096", Scope = "Synthetic bounded fixture, not physical RAM certification" } } });
        using var result = await workbench.PostAsJsonAsync(route + "/result", new DiagnosticSubmission(permit.Id, timestamp, timestamp,
            DiagnosticExecutionState.Completed, output, DiagnosticPrivilege.StandardUser));
        result.EnsureSuccessStatusCode();
        Assert.Equal(0, provider.Calls);
    }
    [Fact]
    public async Task PhoneChatPhotoProfileUsesHubWithoutWorkbenchAndCannotRequestLocalExecution()
    {
        var (phone, session) = await Pair(DeviceProfile.ChatPhoto);
        using var list = await phone.GetAsync("/api/cases");
        list.EnsureSuccessStatusCode();
        using var message = await phone.PostAsJsonAsync($"/api/cases/{first.Id}/messages",
            new MessageRequest(Guid.NewGuid(), "Synthetic phone observation while repair PC is powered off."));
        message.EnsureSuccessStatusCode();
        var saved = await repository.GetAsync(first.Id);
        Assert.Contains(saved!.Messages, entry => entry.Source == $"Capture:{session}" && entry.Role == ChatRole.Technician);
        var imageId = Guid.NewGuid();
        async Task<HttpResponseMessage> Upload()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/cases/{first.Id}/attachments")
                { Content = new ByteArrayContent(Png) };
            request.Content.Headers.ContentType = new("image/png");
            request.Headers.Add("X-File-Name", "synthetic-phone.png");
            request.Headers.Add("X-Submission-Id", imageId.ToString());
            return await phone.SendAsync(request);
        }
        using var upload = await Upload(); upload.EnsureSuccessStatusCode();
        using var repeated = await Upload(); repeated.EnsureSuccessStatusCode();
        Assert.Single((await repository.GetAsync(first.Id))!.Attachments);
        Assert.Equal(Png, await attachments.ReadVerifiedAsync(first.Id, imageId));
        Assert.Equal(0, provider.Calls);
        var route = $"/api/cases/{first.Id}/diagnostics";
        using var denied = await phone.PostAsJsonAsync(route + "/approve", new DiagnosticApproval(
            [new("system", 1, JsonSerializer.SerializeToElement(new { }))], true));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var page = await anonymous.GetAsync("/capture/");
        page.EnsureSuccessStatusCode();
        Assert.Contains("capture.css", await page.Content.ReadAsStringAsync());
        sessions.Revoke(session);
        using var revoked = await phone.GetAsync($"/api/cases/{first.Id}");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var revokedImage = await phone.GetAsync($"/api/cases/{first.Id}/attachments/{imageId}");
        Assert.Equal(HttpStatusCode.Unauthorized, revokedImage.StatusCode);
    }

    [Fact]
    public async Task ContinuousMonitorRequiresAdvertisedSingleManualPermitAndPreservesCancelledEvidence()
    {
        var (workbench, session) = await Pair(DeviceProfile.Repair, first.Id);
        var route = $"/api/cases/{first.Id}/diagnostics";
        var live = new DiagnosticSelection("temperature.live", 1, JsonSerializer.SerializeToElement(new { }));
        using var advertise = await workbench.PostAsJsonAsync(route + "/capabilities", new[] { live });
        advertise.EnsureSuccessStatusCode();
        using var automatic = await workbench.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([live], false));
        Assert.Equal(HttpStatusCode.BadRequest, automatic.StatusCode);
        using var approval = await workbench.PostAsJsonAsync(route + "/approve", new DiagnosticApproval([live], true));
        approval.EnsureSuccessStatusCode();
        var permit = Assert.Single((await approval.Content.ReadFromJsonAsync<DiagnosticPermit[]>())!);
        Assert.Equal(sessions.List().Single(device => device.Id == session).ExpiresAt, permit.ExpiresAtUtc);
        using var claim = await workbench.PostAsJsonAsync(route + $"/permits/{permit.Id}/claim", new { });
        claim.EnsureSuccessStatusCode();
        var timestamp = clock.GetUtcNow();
        var result = new DiagnosticSubmission(permit.Id, timestamp, timestamp, DiagnosticExecutionState.Cancelled,
            JsonSerializer.SerializeToElement(new { TemperatureSummary = new[] { new { Label = "Synthetic temperature", ValidSamples = "24", Maximum = "52" } } }),
            DiagnosticPrivilege.StandardUser);
        using var response = await workbench.PostAsJsonAsync(route + "/result", result);
        response.EnsureSuccessStatusCode();
        Assert.Contains((await repository.GetAsync(first.Id))!.Messages, message => message.Id == permit.Id &&
            message.Content.Contains("Cancelled", StringComparison.OrdinalIgnoreCase));
    }
}
