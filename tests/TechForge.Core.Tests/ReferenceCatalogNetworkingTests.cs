using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TechForge.Core;
using TechForge.Infrastructure;
using TechForge.Mobile;
using Xunit;

namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests
{
    [Fact]
    public async Task ReferenceSearchRequiresAnActiveSessionAndDoesNotMutateTheCase()
    {
        using var rejected = await anonymous.GetAsync("/api/device-catalog/search?text=T14");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        await ReferenceFixture.WriteAsync(Path.Combine(root, "catalog-sources"));
        var (phone, session) = await Pair(DeviceProfile.ChatPhoto);
        var revision = (await repository.GetAsync(first.Id))!.Revision;
        var result = await phone.GetFromJsonAsync<DeviceReferenceResult>("/api/device-catalog/search?text=T14");
        Assert.Equal(2, result!.Items.Count);
        var detail = await phone.GetFromJsonAsync<DeviceReferenceDetail>("/api/device-catalog/devices/" + result.Items[0].Id);
        Assert.Single(detail!.Sources);
        Assert.Equal("Unavailable", detail.Record.Coverage.InteriorLayout);
        Assert.Equal(revision, (await repository.GetAsync(first.Id))!.Revision);
        sessions.Revoke(session);
        using var revoked = await phone.GetAsync("/api/device-catalog/status");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }
}
