using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.IO;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class StorageTests
{
    [Fact] public void StorageOutputBudgetNeverEmitsOversizedOrBrokenJson()
    {
        var tool = StorageFixture.Create().Engine.Registry.Get("storage.enumerate");
        var context = new ToolExecutionContext(tool.Descriptor, tool.Validate(Fixture.Json()), Guid.NewGuid(), DateTimeOffset.UtcNow, PrivilegeCategory.StandardUser, null);
        context.SetStorage(new([StorageFixture.Disk() with { Model = new string('x', 1100000) }], null, []));
        var result = context.Result(CompletionState.Completed);
        Assert.Equal(CompletionState.Partial, result.State); Assert.Null(result.Storage); Assert.NotEmpty(result.Warnings);
        using var parsed = JsonDocument.Parse(DiagnosticJson.Serialize(result, 1048576));
        Assert.Equal("storage.enumerate", parsed.RootElement.GetProperty("toolId").GetString());
    }
    [Fact] public async Task ShutdownCancelsStorageThroughTheSharedDesktopLifetime()
    {
        var f = StorageFixture.Create(); var interaction = new FixtureInteraction { Approve = true };
        var storage = new StorageInspectorViewModel(f.Engine, interaction); var root = new DiagnosticCenterViewModel(f.Engine, interaction, storage);
        await storage.EnumerateCommand.ExecuteAsync(null); f.Protocol.Block = true;
        var running = storage.ReadSmartCommand.ExecuteAsync(null); await f.Protocol.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(root.AnyBusy); Assert.False(root.CollectCommand.CanExecute(null));
        await root.StopAndWaitAsync(); await running;
        Assert.False(root.AnyBusy); Assert.Equal(1, f.Protocol.Reads); Assert.Contains("Annullato", storage.Status);
        Assert.NotEmpty(storage.Fields);
    }
    [Fact] public async Task MalformedPayloadIsUnavailableRatherThanAHealthyDrive()
    {
        var f = StorageFixture.Create(); f.Protocol.OverrideData = new byte[511]; string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        var result = await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        Assert.Equal(MeasurementAvailability.Invalid, result.Storage!.Inspection!.ProtocolAvailability);
        Assert.Equal(StorageHealth.Unknown, result.Storage.Inspection.OverallHealth); Assert.Null(result.Storage.Inspection.NvmeHealthRawHex);
    }
    [Fact] public void CatalogAndUiDoNotCollectAndExposeExactlyFourStrictStorageTools()
    {
        var f = StorageFixture.Create(); var vm = new StorageInspectorViewModel(f.Engine, new FixtureInteraction());
        Assert.Equal(4, f.Engine.Registry.Descriptors.Count); Assert.Empty(vm.Disks);
        Assert.Equal(0, f.Discovery.Enumerations); Assert.Equal(0, f.Reliability.Reads); Assert.Equal(0, f.Protocol.Reads);
        foreach (var descriptor in f.Engine.Registry.Descriptors) Assert.False(descriptor.InputSchema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(JsonValueKind.Array, f.Engine.Registry.Export().ValueKind);
    }
    [Theory]
    [InlineData("storage.enumerate", "{\"path\":\"C:\\\\\"}")]
    [InlineData("storage.inspect", "{}")][InlineData("storage.inspect", "{\"diskId\":\"PhysicalDrive0\"}")]
    [InlineData("storage.inspect", "{\"diskId\":null}")][InlineData("storage.inspect", "{\"approved\":true}")]
    [InlineData("storage.smart.read", "{\"command\":\"erase\"}")][InlineData("storage.enumerate", "[]")]
    public async Task InvalidStorageRequestsNeverCollect(string tool, string json)
    {
        var f = StorageFixture.Create(); var result = await f.Engine.ExecuteAsync(tool, Fixture.Json(json));
        Assert.Equal(CompletionState.Rejected, result.State); Assert.Equal(0, f.Discovery.Enumerations); Assert.Equal(0, f.Protocol.Reads);
    }
    [Fact] public async Task StandardInspectionAndAnalysisDoNotOpenProtocolAndPreserveUnknownHealth()
    {
        var f = StorageFixture.Create(); string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        var result = await f.Engine.ExecuteAsync("storage.inspect", input);
        Assert.Equal(CompletionState.Completed, result.State); Assert.Equal(0, f.Protocol.Reads);
        Assert.Equal(StorageHealth.Unknown, result.Storage!.Inspection!.OverallHealth);
        Assert.Contains(result.Storage.Inspection.Fields, field => field.Id == "windows.Temperature");
        var analyzed = await f.Engine.ExecuteAsync("storage.health.analyze", input);
        Assert.Equal(result.ExecutionId, analyzed.Storage!.Inspection!.SourceExecutionId); Assert.Equal(1, f.Reliability.Reads);
        Assert.Equal(result.Storage.Inspection.ObservedAt, analyzed.Storage.Inspection.ObservedAt);
    }
    [Fact] public async Task DirectProtocolRequiresExactDiskAndToolBoundOneUseApproval()
    {
        var f = StorageFixture.Create(); string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        Assert.Equal(CompletionState.Rejected, (await f.Engine.ExecuteAsync("storage.smart.read", input)).State); Assert.Equal(0, f.Reliability.Reads);
        var grant = f.Engine.ApproveOperation("storage.smart.read", input);
        var result = await f.Engine.ExecuteAsync("storage.smart.read", input, grant);
        Assert.Equal(1, f.Protocol.Reads); Assert.Equal(StorageHealth.Good, result.Storage!.Inspection!.OverallHealth);
        Assert.Equal(CompletionState.Rejected, (await f.Engine.ExecuteAsync("storage.smart.read", input, grant)).State);
        var other = f.Engine.ApproveOperation("storage.smart.read", input);
        Assert.Equal(CompletionState.Rejected, (await f.Engine.ExecuteAsync("storage.inspect", DiagnosticJson.Element(new { diskId = id, directProtocol = true }), other)).State);
    }
    [Fact] public async Task RemovedDiskAndExpiredEnumerationDoNotReadAnotherDevice()
    {
        var f = StorageFixture.Create(); string old = await StorageFixture.Enumerate(f.Engine); await StorageFixture.Enumerate(f.Engine);
        Assert.Equal(CompletionState.Failed, (await f.Engine.ExecuteAsync("storage.inspect", DiagnosticJson.Element(new { diskId = old }))).State);
        string id = await StorageFixture.Enumerate(f.Engine); f.Discovery.Removed = true;
        var input = DiagnosticJson.Element(new { diskId = id }); var result = await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        Assert.Equal(CompletionState.Failed, result.State); Assert.Equal(0, f.Protocol.Reads);
    }
    [Fact] public async Task RemovalDuringProtocolDiscardsUnattributableEvidence()
    {
        var f = StorageFixture.Create(); string id = await StorageFixture.Enumerate(f.Engine); f.Discovery.RemoveOnRevalidation = 2;
        var input = DiagnosticJson.Element(new { diskId = id }); var result = await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        Assert.Equal(CompletionState.Partial, result.State); Assert.NotNull(result.Storage);
        Assert.DoesNotContain(result.Storage.Inspection!.Fields, field => field.Id.StartsWith("nvme."));
    }
    [Fact] public void NvmeCountersPreserveAll128BitsAndUnitsWithoutDoubleRounding()
    {
        var data = StorageFixture.Nvme(); data.AsSpan(32, 16).Fill(255);
        var fields = StorageBinaryParser.NvmeHealth(data); var maximum = BigInteger.Pow(2, 128) - 1;
        Assert.Equal(maximum.ToString(), fields.Single(f => f.Id == "nvme.dataUnitsRead").Value);
        Assert.Equal((maximum * 512000).ToString(), fields.Single(f => f.Id == "nvme.dataUnitsRead.representedBytes").Value);
        Assert.Equal("26.85", fields.Single(f => f.Id == "nvme.temperature").Value);
        Assert.Equal("hours", fields.Single(f => f.Id == "nvme.powerOnHours").Unit);
        Assert.Null(fields.Single(f => f.Id == "nvme.temperatureSensor8").Value);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(fields, DiagnosticJson.Options));
        Assert.Equal(JsonValueKind.String, json.RootElement[5].GetProperty("value").ValueKind);
    }
    [Theory][InlineData(0)][InlineData(511)][InlineData(513)] public void WrongNvmeLogLengthIsRejected(int length) => Assert.Throws<InvalidDataException>(() => StorageBinaryParser.NvmeHealth(new byte[length]));
    [Fact] public void NvmeSentinelsAndInvalidSpareAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => StorageBinaryParser.NvmeHealth(new byte[512]));
        Assert.Throws<InvalidDataException>(() => StorageBinaryParser.NvmeHealth(Enumerable.Repeat((byte)255, 512).ToArray()));
        var data = StorageFixture.Nvme(); data[3] = 101; Assert.Throws<InvalidDataException>(() => StorageBinaryParser.NvmeHealth(data));
    }
    [Fact] public void AtaAttributesKeepCurrentWorstThresholdAndRawSeparateAndUnknownVendorsUninterpreted()
    {
        var data = StorageFixture.Ata(); var parsed = StorageBinaryParser.AtaSmart(data, StorageFixture.Ata(true)); var attr = Assert.Single(parsed);
        Assert.Equal(100, attr.Current); Assert.Equal(95, attr.Worst); Assert.Equal((byte?)36, attr.Threshold); Assert.Equal("020000000000", attr.RawHex); Assert.Equal("2", attr.RawUnsignedDecimal);
        Assert.Contains("No validated vendor/model", attr.Interpretation);
        data[2] = 233; StorageFixture.Checksum(data); attr = Assert.Single(StorageBinaryParser.AtaSmart(data, null));
        Assert.Equal("Vendor-specific / unknown", attr.Name); Assert.Null(attr.Threshold); Assert.Equal("Unknown", attr.Status);
    }
    [Fact] public void AtaChecksumAndDuplicateIdentifiersAreRejected()
    {
        var data = StorageFixture.Ata(); data[100] = 1; Assert.Throws<InvalidDataException>(() => StorageBinaryParser.AtaSmart(data, null));
        data = StorageFixture.Ata(); Array.Copy(data, 2, data, 14, 12); StorageFixture.Checksum(data);
        Assert.Throws<InvalidDataException>(() => StorageBinaryParser.AtaSmart(data, null));
    }
    [Fact] public async Task AtaIdentifySerialNeverReachesExportAndNoRawVendorHealthPercentageIsInvented()
    {
        var f = StorageFixture.Create(StorageProtocol.Ata); string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        var result = await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        string json = Encoding.UTF8.GetString(DiagnosticJson.Serialize(result, 1048576));
        Assert.DoesNotContain("SECRET-SERIAL", json); Assert.DoesNotContain(new string('A', 64), json); Assert.DoesNotContain("PhysicalDrive", json);
        Assert.Single(result.Storage!.Inspection!.AtaAttributes); Assert.Equal(StorageHealth.Unknown, result.Storage.Inspection.OverallHealth);
    }
    [Fact] public async Task ThresholdExceededAndNvmeDegradationProduceGroundedPreservationFindings()
    {
        var f = StorageFixture.Create(StorageProtocol.Ata); var data = StorageFixture.Ata(); data[5] = 20; StorageFixture.Checksum(data); f.Protocol.OverrideData = data;
        string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        var result = await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        Assert.Equal(StorageHealth.Critical, result.Storage!.Inspection!.OverallHealth);
        Assert.Contains(result.Storage.Inspection.Findings, finding => finding.PrioritizeDataPreservation && finding.Id == "ata.threshold");
        var nvme = StorageFixture.Create(); var health = StorageFixture.Nvme(); health[5] = 150; health[160] = 1; nvme.Protocol.OverrideData = health;
        id = await StorageFixture.Enumerate(nvme.Engine); input = DiagnosticJson.Element(new { diskId = id });
        result = await nvme.Engine.ExecuteAsync("storage.smart.read", input, nvme.Engine.ApproveOperation("storage.smart.read", input));
        Assert.Equal(StorageHealth.Attention, result.Storage!.Inspection!.OverallHealth); Assert.Contains(result.Storage.Inspection.Findings, f => f.Id == "nvme.endurance");
    }
    [Theory][InlineData(StorageProtocol.Usb)][InlineData(StorageProtocol.Unsupported)] public async Task UnsupportedTransportsNeverOpenPhysicalHandles(StorageProtocol protocol)
    {
        var discovery = new FixtureDiscovery(protocol); var handles = new FixtureStorageHandles(); var reader = new WindowsStorageProtocolReader(discovery, handles);
        var result = await reader.ReadAsync(discovery.Target, CancellationToken.None);
        Assert.Equal(MeasurementAvailability.Unsupported, result.Availability); Assert.Equal(0, handles.Opens);
    }
    [Fact] public async Task FixedAtaReadAllowlistNeverEnablesSmartAndAlwaysDisposesHandles()
    {
        var discovery = new FixtureDiscovery(StorageProtocol.Ata); var handles = new FixtureStorageHandles(); var reader = new WindowsStorageProtocolReader(discovery, handles);
        var result = await reader.ReadAsync(discovery.Target, CancellationToken.None);
        Assert.Equal(MeasurementAvailability.Available, result.Availability);
        Assert.Equal(new[] { StorageReadQuery.AtaIdentify, StorageReadQuery.AtaSmartData, StorageReadQuery.AtaSmartThresholds }, handles.Queries); Assert.Equal(1, handles.Disposals);
        handles.SmartEnabled = false; handles.Queries.Clear();
        result = await reader.ReadAsync(discovery.Target, CancellationToken.None); Assert.Equal(MeasurementAvailability.Unsupported, result.Availability); Assert.Single(handles.Queries);
    }
    [Fact] public void NativeRequestBuildersContainOnlyReviewedQueriesAndValidatedOffsets()
    {
        var ata = StorageReadPolicy.Build(StorageReadQuery.AtaSmartData);
        Assert.Equal(StorageReadPolicy.AtaPassThrough, ata.Ioctl); Assert.Equal(48, ata.InputLength); Assert.Equal(0xb0, ata.Buffer[46]); Assert.Equal(0xd0, ata.Buffer[40]);
        var thresholds = StorageReadPolicy.Build(StorageReadQuery.AtaSmartThresholds); Assert.Equal(0xd1, thresholds.Buffer[40]);
        Assert.Throws<ArgumentOutOfRangeException>(() => StorageReadPolicy.Build((StorageReadQuery)999));
        var nvme = StorageReadPolicy.Build(StorageReadQuery.NvmeHealth); Assert.Equal(49u, BinaryPrimitives.ReadUInt32LittleEndian(nvme.Buffer));
        var response = nvme.Buffer; BinaryPrimitives.WriteUInt32LittleEndian(response, 48); BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(4), 48);
        StorageFixture.Nvme().CopyTo(response, 48); Assert.Equal(512, StorageReadPolicy.Payload(StorageReadQuery.NvmeHealth, response, 560).Length);
        BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(24), uint.MaxValue); Assert.Throws<InvalidDataException>(() => StorageReadPolicy.Payload(StorageReadQuery.NvmeHealth, response, 560));
    }
    [Fact] public void AtaStatusErrorsShortDataAndInvalidOffsetsAreRejected()
    {
        var bytes = StorageReadPolicy.Build(StorageReadQuery.AtaSmartData).Buffer; bytes[46] = 0x40;
        Assert.Equal(512, StorageReadPolicy.Payload(StorageReadQuery.AtaSmartData, bytes, 560).Length);
        bytes[46] = 0x41; Assert.Throws<InvalidDataException>(() => StorageReadPolicy.Payload(StorageReadQuery.AtaSmartData, bytes, 560));
        bytes[46] = 0x40; BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), ulong.MaxValue);
        Assert.Throws<InvalidDataException>(() => StorageReadPolicy.Payload(StorageReadQuery.AtaSmartData, bytes, 560));
    }
    [Fact] public void TopologyAssociationsDoNotGuessByDriveLetterOrInventPhysicalBacking()
    {
        var volume = new StorageVolume(Guid.NewGuid().ToString(), "C:", "NTFS", 100, 25, 75);
        var volumes = new Dictionary<string, StorageVolume> { ["vol0"] = volume };
        (uint, string, uint, ulong?)[] partitions = [(0, "p0", 1, 100), (1, "p1", 1, 100), (2, "unmatched", 1, 100)];
        (string, string)[] links = [("p0", "vol0"), ("p1", "vol0")];
        var first = StorageTopologyMapper.Map(0, partitions, links, volumes); var second = StorageTopologyMapper.Map(1, partitions, links, volumes);
        Assert.Same(first[0].Volumes[0], second[0].Volumes[0]); Assert.Contains("physical backing unknown", first[0].AssociationStatus);
        Assert.Empty(StorageTopologyMapper.Map(2, partitions, links, volumes)[0].Volumes);
    }
    [Fact] public async Task CancellationPreservesEngineAvailabilityAndDoesNotRetryProtocol()
    {
        var f = StorageFixture.Create(); string id = await StorageFixture.Enumerate(f.Engine); f.Protocol.Block = true;
        var input = DiagnosticJson.Element(new { diskId = id }); using var cts = new CancellationTokenSource();
        var running = f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input), cancellationToken: cts.Token);
        await f.Protocol.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cts.Cancel();
        Assert.Equal(CompletionState.Cancelled, (await running).State); Assert.Equal(1, f.Protocol.Reads);
        Assert.Equal(CompletionState.Completed, (await f.Engine.ExecuteAsync("storage.enumerate", Fixture.Json())).State);
    }
    [Fact] public async Task StorageUiIsExplicitAndRejectsDeclinedProtocolConsent()
    {
        var f = StorageFixture.Create(); var interaction = new FixtureInteraction(); var vm = new StorageInspectorViewModel(f.Engine, interaction);
        Assert.Equal(0, f.Discovery.Enumerations); await vm.EnumerateCommand.ExecuteAsync(null);
        Assert.NotNull(vm.SelectedDisk); Assert.Equal(0, f.Protocol.Reads); Assert.Equal(0, f.Reliability.Reads);
        await vm.ReadSmartCommand.ExecuteAsync(null); Assert.Equal(0, f.Protocol.Reads); Assert.Equal(1, interaction.Confirmations);
        interaction.Approve = true; await vm.ReadSmartCommand.ExecuteAsync(null); Assert.NotEmpty(vm.Fields);
        vm.Search = "not a field"; Assert.Empty(vm.Fields); vm.Search = ""; Assert.NotEmpty(vm.Fields);
        await vm.ExportCommand.ExecuteAsync(null); Assert.NotNull(interaction.Export);
    }
}
