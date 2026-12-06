using System.Reflection;
using System.IO;
using System.Text.Json;

namespace TechForge.Diagnostics.Center;

public sealed record DeviceLayoutPart(string Id, string Label, double X, double Y, double Width, double Height);
public sealed record DeviceProductIdentity(string Manufacturer, string Model);
public sealed record DeviceLayoutProfile(string Id, string Model, string[] Manufacturers, string SourceUrl,
    string SourceRevision, int PdfPage, string Orientation, DeviceLayoutPart[] Parts)
{
    public string IdentityScope { get; init; } = "Motherboard";
    public string[] MachineTypes { get; init; } = [];
    public double AspectRatio { get; init; } = 0.8;
    public string? SourceSha256 { get; init; }
    public string? VariantNotice { get; init; }
    public static DeviceLayoutProfile Parse(string json)
    {
        var profile = JsonSerializer.Deserialize<DeviceLayoutProfile>(json, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
            ?? throw new InvalidDataException("Missing layout.");
        if (string.IsNullOrWhiteSpace(profile.Id) || profile.Id.Length > 80 ||
            string.IsNullOrWhiteSpace(profile.Model) || profile.Model.Length > 120 ||
            profile.Manufacturers is not { Length: > 0 and <= 16 } || profile.Manufacturers.Any(string.IsNullOrWhiteSpace) ||
            !Uri.TryCreate(profile.SourceUrl, UriKind.Absolute, out var source) || source.Scheme != "https" ||
            string.IsNullOrWhiteSpace(profile.SourceRevision) || profile.PdfPage < 1 ||
            string.IsNullOrWhiteSpace(profile.Orientation) || profile.Parts is not { Length: > 0 and <= 128 } ||
            profile.IdentityScope is not ("Motherboard" or "Notebook") || !double.IsFinite(profile.AspectRatio) ||
            profile.AspectRatio is < 0.4 or > 3 || profile.MachineTypes is null ||
            profile.IdentityScope == "Notebook" && (profile.MachineTypes.Length == 0 ||
                profile.MachineTypes.Any(key => key.Length != 4 || !key.All(char.IsAsciiLetterOrDigit)) ||
                profile.SourceSha256 is not { Length: 64 } || !profile.SourceSha256.All(char.IsAsciiHexDigit) ||
                string.IsNullOrWhiteSpace(profile.VariantNotice)))
            throw new InvalidDataException("Invalid layout metadata.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in profile.Parts)
            if (part is null || string.IsNullOrWhiteSpace(part.Id) || !ids.Add(part.Id) ||
                string.IsNullOrWhiteSpace(part.Label) || part.Label.Length > 80 ||
                !double.IsFinite(part.X + part.Y + part.Width + part.Height) ||
                part.X < 0 || part.Y < 0 || part.Width <= 0 || part.Height <= 0 ||
                part.X + part.Width > 1 || part.Y + part.Height > 1)
                throw new InvalidDataException("Invalid layout part.");
        return profile;
    }
}

public static class DeviceLayoutCatalog
{
    private static readonly Lazy<IReadOnlyList<DeviceLayoutProfile>> Profiles = new(() =>
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames().Where(name => name.StartsWith("TechForge.DeviceLayouts.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                return DeviceLayoutProfile.Parse(reader.ReadToEnd());
            }).ToArray();
    });

    // Exact board and manufacturer identity only. A notebook product/variant needs its own interior profile.
    public static DeviceLayoutProfile? FindBoard(string? manufacturer, string? model)
    {
        var matches = Profiles.Value.Where(profile => profile.IdentityScope == "Motherboard" && Normalize(profile.Model) == Normalize(model) &&
            profile.Manufacturers.Any(known => Normalize(known) == Normalize(manufacturer))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static DeviceLayoutProfile? FindNotebook(DeviceProductIdentity? identity)
    {
        if (identity is null) return null;
        string model = Normalize(identity.Model);
        // Lenovo SMBIOS Model contains the public machine type + configuration, never a serial lookup.
        // An ambiguous marketing name alone does not distinguish Intel/AMD or chassis generations.
        if (model.Length is < 4 or > 10 || !model.All(char.IsAsciiLetterOrDigit)) return null;
        var matches = Profiles.Value.Where(profile => profile.IdentityScope == "Notebook" &&
            profile.Manufacturers.Any(known => Normalize(known) == Normalize(identity.Manufacturer)) &&
            profile.MachineTypes.Contains(model[..4], StringComparer.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string Normalize(string? value) => string.Join(' ', (value ?? "")
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
