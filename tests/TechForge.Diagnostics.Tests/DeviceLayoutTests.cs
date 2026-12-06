using System.Text.Json;
using System.IO;
using System.Text.Json.Nodes;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class DeviceLayoutTests
{
    private const string Model = "ROG STRIX B560-A GAMING WIFI";

    [Fact]
    public void NotebookLayoutRequiresExactManufacturerAndPublicMachineTypeInsteadOfMarketingName()
    {
        var profile = Assert.IsType<DeviceLayoutProfile>(DeviceLayoutCatalog.FindNotebook(new("LENOVO", "21ML00ABIX")));
        Assert.Equal("Notebook", profile.IdentityScope);
        Assert.Equal(63, profile.PdfPage);
        Assert.Equal(2, profile.Parts.Count(part => part.Id.StartsWith("sodimm-", StringComparison.Ordinal)));
        Assert.Same(profile, DeviceLayoutCatalog.FindNotebook(new("lenovo", "21MM")));
        Assert.Null(DeviceLayoutCatalog.FindNotebook(new("LENOVO", "ThinkPad T14 Gen 5")));
        Assert.Null(DeviceLayoutCatalog.FindNotebook(new("LENOVO", "21MC00ABIX"))); // AMD
        Assert.Null(DeviceLayoutCatalog.FindNotebook(new("LENOVO", "21MN00ABIX"))); // T16
        Assert.Null(DeviceLayoutCatalog.FindNotebook(new("Other", "21ML00ABIX")));
        Assert.Null(DeviceLayoutCatalog.FindNotebook(new("LENOVO", "21ML../path")));
        Assert.Null(DeviceLayoutCatalog.FindBoard("LENOVO", profile.Model));
    }

    [Fact]
    public void DocumentedBoardRequiresExactModelAndKnownManufacturer()
    {
        var profile = Assert.IsType<DeviceLayoutProfile>(DeviceLayoutCatalog.FindBoard("  asustek computer inc. ", Model.ToLowerInvariant()));
        Assert.Equal(14, profile.PdfPage);
        Assert.Equal(4, profile.Parts.Count(part => part.Id.StartsWith("dimm-", StringComparison.Ordinal)));
        Assert.Equal(2, profile.Parts.Count(part => part.Id.StartsWith("m2-", StringComparison.Ordinal)));
        Assert.Null(DeviceLayoutCatalog.FindBoard("Other manufacturer", Model));
        Assert.Null(DeviceLayoutCatalog.FindBoard(null, Model));
        Assert.Null(DeviceLayoutCatalog.FindBoard("ASUS", Model + " II"));
        Assert.Null(DeviceLayoutCatalog.FindBoard("ASUS", "ROG STRIX B560-A"));
        Assert.Null(DeviceLayoutCatalog.FindBoard("ASUS", "Notebook variant unknown"));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("outside")]
    [InlineData("negative")]
    [InlineData("source")]
    public void LayoutRejectsAmbiguousPartsInvalidGeometryAndMissingProvenance(string invalid)
    {
        var profile = DeviceLayoutCatalog.FindBoard("ASUS", Model)!;
        var json = JsonNode.Parse(JsonSerializer.Serialize(profile))!;
        switch (invalid)
        {
            case "duplicate": json["Parts"]![1]!["Id"] = json["Parts"]![0]!["Id"]!.GetValue<string>(); break;
            case "outside": json["Parts"]![0]!["Width"] = 2; break;
            case "negative": json["Parts"]![0]!["X"] = -0.1; break;
            case "source": json["SourceUrl"] = "file:///private-manual.pdf"; break;
        }
        Assert.Throws<InvalidDataException>(() => DeviceLayoutProfile.Parse(json.ToJsonString()));
    }
}
