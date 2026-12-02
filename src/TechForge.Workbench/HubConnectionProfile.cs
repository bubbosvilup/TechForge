using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TechForge.Workbench;

internal sealed record HubConnectionProfile(int ProtocolVersion, string Authority, string DisplayName, string CertificateSha256)
{
    public static HubConnectionProfile Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 2 or > 4096)
            throw new ArgumentException("Dimensione profilo Hub non valida.");
        var profile = JsonSerializer.Deserialize<HubConnectionProfile>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 3
        });
        if (profile is null || profile.ProtocolVersion != 1 || profile.DisplayName is not { Length: >= 1 and <= 80 } ||
            string.IsNullOrWhiteSpace(profile.DisplayName) || profile.DisplayName.Any(char.IsControl) ||
            profile.CertificateSha256 is not { Length: 64 } || !profile.CertificateSha256.All(char.IsAsciiHexDigit))
            throw new ArgumentException("Versione, nome o impronta del profilo Hub non valida.");
        return profile with { Authority = ParseAuthority(profile.Authority).GetLeftPart(UriPartial.Authority) };
    }

    public static Uri ParseAuthority(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Immettere l'indirizzo HTTPS del Hub, senza percorso.");
        return uri;
    }

    public bool Matches(Uri? endpoint, X509Certificate2? certificate, SslPolicyErrors errors, DateTimeOffset now)
    {
        if (endpoint is null || certificate is null || errors != SslPolicyErrors.None ||
            !string.Equals(endpoint.GetLeftPart(UriPartial.Authority), Authority, StringComparison.OrdinalIgnoreCase) ||
            !certificate.MatchesHostname(endpoint.IdnHost, allowCommonName: false) ||
            certificate.NotBefore.ToUniversalTime() > now.UtcDateTime || certificate.NotAfter.ToUniversalTime() <= now.UtcDateTime)
            return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(CertificateSha256),
            certificate.GetCertHash(HashAlgorithmName.SHA256));
    }
}
