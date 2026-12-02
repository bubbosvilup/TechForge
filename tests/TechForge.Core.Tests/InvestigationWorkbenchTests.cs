using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using TechForge.AI;
using TechForge.Core;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class InvestigationWorkbenchTests
{
    [Fact]
    public void OperationPolicyLimitsAndRejectsUnchangedRepeat()
    {
        var op = new DiagnosticSelection("system", 1, JsonSerializer.SerializeToElement(new { }));
        var now = DateTimeOffset.UtcNow;
        var state = new DiagnosticInvestigation
        {
            Mode = InvestigationMode.Bounded, Scope = [op], Stage = InvestigationStage.AwaitingOperations,
            ExpiresAtUtc = now.AddMinutes(2), Limits = new(3, 2, 2, 2048, 400)
        };
        InvestigationPolicy.RequireOperations(state, [op], false, now);
        Assert.Throws<InvalidOperationException>(() => InvestigationPolicy.RequireOperations(state, [op with { Id = "storage" }], false, now));
        state.Executed.Add(op.Id);
        Assert.Throws<InvalidOperationException>(() => InvestigationPolicy.RequireOperations(state, [op], true, now));
        InvestigationPolicy.RequireOperations(state, [op], true, now, "Synthetic fixture changed");
        Assert.Throws<InvalidOperationException>(() => InvestigationPolicy.RequireOperations(state, [op], false, now, "Synthetic fixture changed"));
        state.ReportedTokens = 400;
        Assert.False(InvestigationPolicy.CanContinue(state, now));
        Assert.False(InvestigationPolicy.CanContinue(state, now.AddMinutes(3)));
    }

    [Fact]
    public void MockCaptureRequiresConfirmationAndPreservesSelectedNegativeMonitorCoordinates()
    {
        var selected = new DisplayArea(new(-1280, -180, 1280, 900), false);
        var source = new FakeScreen(selected);
        Assert.Throws<InvalidOperationException>(() => ScreenshotSelection.Capture(source, selected, false));
        Assert.Null(source.Captured);
        Assert.Throws<InvalidOperationException>(() => ScreenshotSelection.Capture(source, selected with { Primary = true }, true));
        Assert.Null(source.Captured);
        Assert.Equal(FakeScreen.SyntheticPng, ScreenshotSelection.Capture(source, selected, true));
        Assert.Equal(selected.Bounds, source.Captured);
    }

    [Fact]
    public void ScreenshotRegionClampsToPixelBoundsWhenDraggingBackwards()
    {
        Assert.Equal(new ScreenArea(0, 25, 100, 175),
            ScreenshotSelection.Region(50, 201, -20, 12.5, 100, 100, 200, 200));
        Assert.False(ScreenshotSelection.Region(double.NaN, 0, 1, 1, 100, 100, 200, 200).Supported);
    }

    [Fact]
    public void ProvisionedPinRequiresMatchingAuthoritySanValidityAndStandardTls()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=synthetic.invalid", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("synthetic.invalid");
        request.CertificateExtensions.Add(san.Build());
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        var authority = new Uri("https://synthetic.invalid:8443");
        var profile = HubConnectionProfile.Parse(JsonSerializer.SerializeToUtf8Bytes(new
        {
            protocolVersion = 1, authority = authority.AbsoluteUri, displayName = "Synthetic Hub",
            certificateSha256 = cert.GetCertHashString(HashAlgorithmName.SHA256)
        }));
        Assert.True(profile.Matches(authority, cert, SslPolicyErrors.None, now));
        Assert.False(profile.Matches(authority, cert, SslPolicyErrors.RemoteCertificateChainErrors, now));
        Assert.False(profile.Matches(authority, cert, SslPolicyErrors.None, now.AddDays(2)));
        Assert.False(profile.Matches(new Uri("https://synthetic.invalid"), cert, SslPolicyErrors.None, now));
        Assert.False((profile with { CertificateSha256 = new string('0', 64) }).Matches(authority, cert, SslPolicyErrors.None, now));
        Assert.Throws<JsonException>(() => HubConnectionProfile.Parse(Encoding.UTF8.GetBytes("""{"protocolVersion":1,"token":"synthetic"}""")));
    }

    private sealed class FakeScreen(DisplayArea display) : IScreenCapture
    {
        public static byte[] SyntheticPng { get; } = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        public ScreenArea? Captured { get; private set; }
        public IReadOnlyList<DisplayArea> Displays() => [display];
        public byte[] Capture(ScreenArea area) { Captured = area; return SyntheticPng; }
    }
}
