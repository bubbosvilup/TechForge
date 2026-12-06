using System.Net;
using TechForge.Mobile;
using Xunit;

namespace TechForge.Core.Tests;

public sealed partial class HubNetworkingTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    public void ExplicitLocalHttpsAllowsOnlyLoopbackAndStillRequiresCertificate(string host)
    {
        var options = new HubNetworkOptions { EnableLoopbackHttps = true, HostName = host };
        Assert.Equal(IPAddress.Loopback, options.ValidateAddress());
        Assert.Throws<ArgumentException>(() => options.LoadCertificate());
    }

    [Theory]
    [InlineData("0.0.0.0", "localhost", false)]
    [InlineData("192.168.1.5", "localhost", false)]
    [InlineData("127.0.0.1", "example.invalid", false)]
    [InlineData("127.0.0.1", "localhost", true)]
    public void LocalHttpsNeverWidensBindingOrFallsBackToLan(string address, string host, bool lan) =>
        Assert.Throws<ArgumentException>(() => new HubNetworkOptions
            { EnableLoopbackHttps = true, EnableLan = lan, BindAddress = address, HostName = host }.ValidateAddress());

    [Fact]
    public async Task MissingLocalHttpsCertificateFailsBeforeListenerAndDefaultHttpStillWorks()
    {
        await using var secure = new HubServer(repository, attachments, engine, sessions, events);
        await Assert.ThrowsAsync<ArgumentException>(() => secure.StartAsync(new()
            { EnableLoopbackHttps = true, HostName = "localhost", Port = FreePort() }));
        Assert.False(secure.Running);
        Assert.Equal("", secure.Endpoint);
        using var original = await anonymous.GetAsync("/");
        original.EnsureSuccessStatusCode();
        Assert.Equal("127.0.0.1", new HubNetworkOptions().HostName);
        Assert.False(new HubNetworkOptions().EnableLoopbackHttps);
    }
}
