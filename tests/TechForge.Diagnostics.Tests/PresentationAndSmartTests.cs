using System.Buffers.Binary;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class PresentationAndSmartTests
{
    [Theory]
    [InlineData(8589934592d, true, "8 GiB")]
    [InlineData(34185392128d, true, "31,84 GiB")]
    [InlineData(1000204886016d, false, "1 TB")]
    [InlineData(1024d, true, "1 KiB")]
    [InlineData(1024d, false, "1,02 kB")]
    [InlineData(0d, false, "0 B")]
    [InlineData(-1d, false, "—")]
    public void CapacityUsesExplicitUnitSemantics(double bytes, bool binary, string expected) => Assert.Equal(expected, HardwareDisplay.Capacity(bytes, binary));
    [Theory][InlineData(26,"DDR4")][InlineData(24,"DDR3")][InlineData(34,"DDR5")][InlineData(65535,"Tipo non riconosciuto (65535)")]
    public void MemoryTypeDoesNotGuess(int code, string expected) => Assert.Equal(expected, HardwareDisplay.MemoryType(code));
    [Fact] public void MissingValuesHaveNoInventedUnitsOrZeros()
    { Assert.Equal("—", HardwareDisplay.Capacity(null)); Assert.Equal("—", HardwareDisplay.Measurement(null, "°C")); Assert.Equal("—", HardwareDisplay.Measurement(double.NaN, "%")); }
    [Fact] public void CpuFrequencyAggregatesOnlyValidReportedClocks()
    {
        var readings = new[] { Reading("Cpu","Clock", 2000, "MHz"), Reading("Cpu","Clock", 4000, "MHz"), Reading("Cpu","Clock",null,"MHz"), Reading("Gpu","Clock",9000,"MHz") };
        Assert.Contains("3000 MHz", HardwareDisplay.CpuFrequency(readings)); Assert.Contains("2000–4000 MHz", HardwareDisplay.CpuFrequency(readings));
        Assert.Contains("non disponibile", HardwareDisplay.CpuFrequency([]));
    }
    [Fact] public async Task PresentationRetainsMultipleDevicesAndExactEvidenceWithoutClassNames()
    {
        var inventory = new RichInventory(); var engine = new DiagnosticEngine(new([new InventoryTool(inventory)]), new TestEnvironment());
        var raw = await engine.ExecuteAsync("hardware.inventory", Fixture.Json());
        var cards = ComponentProjector.Create(raw, null);
        Assert.Equal(4, cards.Count(c=>c.Category=="Memory")); Assert.Equal(2, cards.Count(c=>c.Category=="Gpu")); Assert.Equal(2, cards.Count(c=>c.Category=="Storage"));
        Assert.All(cards, c=> { Assert.Equal(ComponentHealth.Unverified,c.Health); Assert.DoesNotContain("Win32_",c.Model); Assert.All(c.Evidence, o=>Assert.Contains(o,raw.Observations)); });
        Assert.Contains(cards,c=>c.Model=="8 GiB · DDR4"); Assert.Empty(ComponentProjector.Create(null,null));
    }
    [Theory][InlineData(ComponentHealth.Critical,"Criticità")][InlineData(ComponentHealth.Attention,"Attenzione")][InlineData(ComponentHealth.Unverified,"Non verificato")]
    public void RunningAndStaleDoNotEraseHealth(ComponentHealth health,string label)
    {
        var card = new ComponentPresentation { Id="test", Category="Cpu", Model="Synthetic", Essentials=[], Evidence=[], ObservedAt=DateTimeOffset.UtcNow.AddMinutes(-6), Health=health };
        card.IsRunning=true; card.RefreshFreshness(DateTimeOffset.UtcNow); Assert.True(card.IsStale); Assert.Contains(label,card.HealthText); Assert.Contains("in corso",card.ExecutionText);
        card.IsRunning=false; Assert.Contains("precedenti",card.ExecutionText); Assert.Contains(label,card.HealthText);
    }
    [Fact] public async Task InventoryActionDoesNotReadSensorsAndSelectionSurvivesNavigation()
    {
        var backend=new FixtureBackend(); var vm=new DiagnosticCenterViewModel(Fixture.Engine(backend),new FixtureInteraction());
        await vm.InventoryCommand.ExecuteAsync(null); Assert.Equal(0,backend.Opens); Assert.Single(vm.Components); var selected=vm.SelectedComponent;
        vm.NavigateCommand.Execute("Hardware"); Assert.Same(selected,vm.SelectedComponent); Assert.True(vm.IsHardware);
        vm.NavigateCommand.Execute("Panoramica"); Assert.Same(selected,vm.SelectedComponent); Assert.True(vm.IsOverview);
    }
    [Fact] public void LogicalVolumeUsageDoesNotInventMissingSpace()
    {
        var volume=new VolumePresentation(new("test","C:","NTFS",1000,250,750)); Assert.Equal(75,volume.UsedPercent); Assert.True(volume.UsageKnown);
        volume=new(new("test",null,null,1000,null,null)); Assert.False(volume.UsageKnown); Assert.Contains("—",volume.Usage);
    }
    [Fact]
    public async Task DiagramAnalysisIsExplicitAndSelectionDoesNotInspectStorage()
    {
        var (storageEngine, _, discovery, _, protocol) = StorageFixture.Create();
        var interaction = new FixtureInteraction();
        var storage = new StorageInspectorViewModel(storageEngine, interaction, new TestEnvironment());
        var inventory = new FixtureInventory();
        var hardware = new DiagnosticEngine(new([new InventoryTool(inventory)]), new TestEnvironment());
        var model = new DiagnosticCenterViewModel(hardware, interaction, storage);
        Assert.False(model.HasComponents);
        Assert.Equal(0, inventory.Calls);
        Assert.Equal(0, discovery.Enumerations);
        await model.AnalyzeComputerCommand.ExecuteAsync(null);
        Assert.Equal(1, inventory.Calls);
        Assert.Equal(1, discovery.Enumerations);
        var disk = Assert.Single(model.Components, component => component.IsStorage);
        model.SelectComponentCommand.Execute(disk);
        Assert.Equal(disk.Id, storage.SelectedDisk?.Id);
        Assert.Equal(0, discovery.Revalidations);
        Assert.Equal(0, protocol.Reads);
    }
    [Fact] public void ReliabilityAssociationRequiresUniqueBidirectionalProviderRelationship()
    {
        Assert.Equal("r1",StorageReliabilityAssociation.UniqueCounter("diskA",[("diskA","r1"),("diskB","r2")]));
        Assert.Null(StorageReliabilityAssociation.UniqueCounter("diskA",[("diskA","r1"),("diskA","r2")]));
        Assert.Null(StorageReliabilityAssociation.UniqueCounter("diskA",[("diskA","r1"),("diskB","r1")]));
        Assert.Null(StorageReliabilityAssociation.UniqueCounter(null,[("diskA","r1")]));
        Assert.Null(StorageReliabilityAssociation.UniqueCounter("same model, other disk",[("diskA","r1")]));
    }
    [Fact] public void HgstTemperatureKeepsTheOriginalWireBytesAndDoesNotInventMinMax()
    {
        var raw=Attributes((0xC2,"150008002C00"),(0xC1,"6F850A000000"),(0xC4,"000000000000"),(0xC5,"000000000000"),(0xC6,"000000000000"),(0xC7,"000000000000"));
        var fields=AtaModelInterpreter.Interpret(Identity(),raw);
        Assert.Equal("21",fields.Single(f=>f.Id=="ata.temperature").Value);
        Assert.Equal("150008002C00",raw.Single(a=>a.Id==0xC2).RawHex);
        Assert.DoesNotContain(fields,f=>f.Id.Contains("minimum") || f.Id.Contains("maximum") || f.Id.Contains("load") || f.Id.Contains("crc"));
        Assert.Equal(StorageHealth.Unknown,StorageHealthAnalyzer.Analyze(Inspection(raw,fields)).OverallHealth);
    }
    [Theory][InlineData("Other model","JB0OA3J0")][InlineData("HGST HTS721010A9E630","OTHER")]
    public void UnknownModelOrFirmwarePreservesUnknownMeaning(string model,string firmware) => Assert.Empty(AtaModelInterpreter.Interpret(Identity() with {Model=model,Firmware=firmware},Attributes((0xC2,"150008002C00"))));
    [Theory][InlineData("000008002C00")][InlineData("FF0008002C00")][InlineData("640008002C00")]
    public void ImplausibleTemperatureIsUnavailable(string hex)
    { var field=AtaModelInterpreter.Interpret(Identity(),Attributes((0xC2,hex))).Single(); Assert.Null(field.Value); Assert.Null(field.Unit); Assert.Equal(MeasurementAvailability.Invalid,field.Availability); }
    [Fact] public void HistoricalCountersAreNarrowAndNotHealthPercentages()
    {
        var fields=AtaModelInterpreter.Interpret(Identity(),Attributes((0x09,"D20400000000"),(0x0C,"110000000000")));
        Assert.Equal("1234",fields.Single(f=>f.Id=="ata.powerOnHours").Value); Assert.Equal("17",fields.Single(f=>f.Id=="ata.powerCycles").Value);
        Assert.Empty(AtaModelInterpreter.Interpret(Identity() with {MediaType="Solid state"},Attributes((0x09,"010000000000"))));
        Assert.Null(AtaModelInterpreter.Interpret(Identity(),Attributes((0x09,"010000000100"))).Single().Value);
    }
    [Theory][InlineData(0x05)][InlineData(0xC5)][InlineData(0xC6)]
    public void ValidatedMediaIndicatorsProtectDataWithoutClaimingCriticalFailure(int id)
    {
        var raw=Attributes(((byte)id,"010000000000")); var report=StorageHealthAnalyzer.Analyze(Inspection(raw,AtaModelInterpreter.Interpret(Identity(),raw)));
        Assert.Equal(StorageHealth.Attention,report.OverallHealth); Assert.Contains(report.Findings,f=>f.PrioritizeDataPreservation && f.EvidenceReferences.Count>0);
    }
    [Fact] public void CompleteLimitedCoverageCanBeClearDespiteUnrelatedUnknownAttribute()
    {
        var raw=Attributes((0x05,"000000000000"),(0xC5,"000000000000"),(0xC6,"000000000000"),(0xFE,"010203040506"));
        var report=StorageHealthAnalyzer.Analyze(Inspection(raw,AtaModelInterpreter.Interpret(Identity(),raw)));
        Assert.Equal(StorageHealth.Good,report.OverallHealth);
        report=StorageHealthAnalyzer.Analyze(report with {AtaAttributes=raw.Select(a=>a.Id==5?a with {Status="ReportedThresholdExceeded",Current=1,Threshold=5,Flags=1}:a).ToArray()});
        Assert.Equal(StorageHealth.Critical,report.OverallHealth);
    }
    [Fact] public async Task StorageWorkflowRequiresOneApprovalAndOneProtocolRead()
    {
        var f=StorageFixture.Create(); var interaction=new FixtureInteraction(); var vm=new StorageInspectorViewModel(f.Engine,interaction);
        await vm.EnumerateCommand.ExecuteAsync(null); Assert.Single(vm.DiskCards); Assert.False(vm.HasAta); Assert.False(vm.HasNvme); Assert.Equal("—",vm.PowerOnHours);
        await vm.AnalyzeDiskCommand.ExecuteAsync(null); Assert.Equal(0,f.Protocol.Reads); Assert.Equal(1,interaction.Confirmations);
        interaction.Approve=true; await vm.AnalyzeDiskCommand.ExecuteAsync(null); Assert.Equal(1,f.Protocol.Reads); Assert.Equal(2,interaction.Confirmations); Assert.True(vm.HasNvme); Assert.False(vm.HasAta); Assert.NotEqual("—",vm.Temperature);
    }
    [Fact] public async Task PreviousCriticalFindingSurvivesAnotherReadAndDiskSelection()
    {
        var f=StorageFixture.Create(); var interaction=new FixtureInteraction {Approve=true}; var vm=new StorageInspectorViewModel(f.Engine,interaction);
        await vm.EnumerateCommand.ExecuteAsync(null); var bad=StorageFixture.Nvme(); bad[0]=1; f.Protocol.OverrideData=bad;
        await vm.ReadSmartCommand.ExecuteAsync(null); Assert.Contains("Criticità",vm.HealthText);
        f.Protocol.OverrideData=StorageFixture.Nvme(); await vm.ReadSmartCommand.ExecuteAsync(null); Assert.Contains("Criticità",vm.HealthText);
        var selected=vm.SelectedDisk; vm.SelectedDisk=null; vm.SelectedDisk=selected; Assert.Contains("Criticità",vm.HealthText); Assert.NotEmpty(vm.Findings);
    }
    [Fact] public void ErrorsGiveActionablePrivilegeGuidance() => Assert.Contains("privilegi amministrativi",OperatorMessage.For(new UnauthorizedAccessException()));
    [Fact] public async Task StandardAtaWorkflowExplainsPrivilegesBeforeAnyDirectQuery()
    {
        var f = StorageFixture.Create(StorageProtocol.Ata); var interaction = new FixtureInteraction { Approve = true };
        var vm = new StorageInspectorViewModel(f.Engine, interaction, new TestEnvironment());
        await vm.EnumerateCommand.ExecuteAsync(null); await vm.AnalyzeDiskCommand.ExecuteAsync(null);
        Assert.Equal(0, f.Protocol.Reads); Assert.Equal(0, interaction.Confirmations); Assert.Equal(1, f.Reliability.Reads);
        Assert.Contains("amministratore", vm.Status); Assert.Contains("Processo utente", vm.PrivilegeGuidance); Assert.Contains("Non verificato", vm.HealthText);
    }
    [Fact] public async Task CancelledCoordinatedAnalysisDoesNotRetryAndKeepsPartialEvidence()
    {
        var f = StorageFixture.Create(); var interaction = new FixtureInteraction { Approve = true };
        var vm = new StorageInspectorViewModel(f.Engine, interaction, new TestEnvironment()); await vm.EnumerateCommand.ExecuteAsync(null); f.Protocol.Block = true;
        var pending = vm.AnalyzeDiskCommand.ExecuteAsync(null); await f.Protocol.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.AnalyzeDiskCommand.CanExecute(null)); await vm.StopAndWaitAsync(); await pending;
        Assert.Equal(1, f.Protocol.Reads); Assert.NotEmpty(vm.Fields); Assert.Contains("Annullato", vm.Status); Assert.DoesNotContain("Nessuna criticità", vm.HealthText);
    }
    [Fact] public async Task MultipleDisksKeepTheirOwnReportsAndLogicalVolumeUsage()
    {
        var workspace = new StorageWorkspace(new DesignStorageDiscovery(), new FixtureReliability(), new FixtureProtocol(StorageProtocol.Nvme));
        var engine = new DiagnosticEngine(new(StorageTool.Create(workspace)), new TestEnvironment());
        var vm = new StorageInspectorViewModel(engine, new FixtureInteraction { Approve = true }, new TestEnvironment());
        await vm.EnumerateCommand.ExecuteAsync(null); Assert.Equal(2, vm.DiskCards.Count); Assert.Equal(75, vm.VolumeCards.Single().UsedPercent);
        var first = vm.SelectedCard; await vm.AnalyzeDiskCommand.ExecuteAsync(null); Assert.True(vm.HasNvme);
        vm.SelectedCard = vm.DiskCards[1]; Assert.False(vm.HasNvme); Assert.Equal("—", vm.Temperature); Assert.False(vm.VolumeCards.Single().UsageKnown);
        vm.SelectedCard = first; Assert.True(vm.HasNvme); Assert.NotEqual("—", vm.Temperature);
    }
    [Fact] public async Task CachedEngineFindingsRemainDataPreservingAfterNewSuccessfulReadAndReanalysis()
    {
        var f = StorageFixture.Create(); string id = await StorageFixture.Enumerate(f.Engine); var input = DiagnosticJson.Element(new { diskId = id });
        var bad = StorageFixture.Nvme(); bad[0] = 1; f.Protocol.OverrideData = bad;
        await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        f.Protocol.OverrideData = StorageFixture.Nvme(); await f.Engine.ExecuteAsync("storage.smart.read", input, f.Engine.ApproveOperation("storage.smart.read", input));
        var result = await f.Engine.ExecuteAsync("storage.health.analyze", input);
        Assert.Equal(StorageHealth.Critical, result.Storage!.Inspection!.OverallHealth); Assert.Contains(result.Storage.Inspection.Findings, finding => finding.PrioritizeDataPreservation);
    }
    [Fact] public void NvmeTemperatureAloneCannotEstablishHealthCoverage()
    {
        var report = Inspection([], [new("nvme.temperature", "Temperatura", "30", "°C", ValueOrigin.Reported, MeasurementAvailability.Available, "Synthetic fixture")]) with { Protocol = StorageProtocol.Nvme };
        Assert.Equal(StorageHealth.Unknown, StorageHealthAnalyzer.Analyze(report).OverallHealth);
    }
    internal static SensorReading Reading(string category,string type,double? value,string unit)=>new(Guid.NewGuid().ToString(),"synthetic",category,type,"Synthetic",unit,value,value is null?MeasurementAvailability.Missing:MeasurementAvailability.Available,DateTimeOffset.UtcNow,"Synthetic fixture");
    internal static AtaDeviceIdentity Identity()=>new("HGST HTS721010A9E630","JB0OA3J0",true,"Rotating media (ATA IDENTIFY word 217)");
    internal static IReadOnlyList<AtaSmartAttribute> Attributes(params (byte Id,string Raw)[] records)
    {
        var data=new byte[512]; var thresholds=new byte[512]; data[0]=thresholds[0]=1;
        for(int i=0;i<records.Length;i++) { int offset=2+i*12; data[offset]=thresholds[offset]=records[i].Id; data[offset+3]=data[offset+4]=100; Convert.FromHexString(records[i].Raw).CopyTo(data,offset+5); }
        StorageFixture.Checksum(data); StorageFixture.Checksum(thresholds); return StorageBinaryParser.AtaSmart(data,thresholds);
    }
    internal static StorageInspection Inspection(IReadOnlyList<AtaSmartAttribute> attributes,IReadOnlyList<StorageField> fields)=>new(StorageFixture.Disk("synthetic",StorageProtocol.Ata),StorageProtocol.Ata,"Synthetic fixture only",DateTimeOffset.UtcNow,Guid.NewGuid(),fields,attributes,null,MeasurementAvailability.Available,"Synthetic fixture",StorageHealth.Unknown,[],[]);
}
internal sealed class RichInventory : IHardwareInventory
{
    public Task CollectAsync(Action<HardwareNode> hardware,Action<Observation> observation,Action<string> limitation,CancellationToken token)
    {
        Add("Cpu",("Model","Processore sintetico 6 core"),("Physical cores",6),("Logical processors",12));
        Add("Motherboard",("Model","Scheda sintetica"),("Manufacturer","Produttore di esempio"));
        for(int i=0;i<4;i++) Add("Memory",("Module capacity",8589934592d),("Memory type (SMBIOS enumeration)",26),("Module manufacturer","Esempio"),("Reported slot",$"DIMM {i}"),("Configured memory speed (firmware reported)",2133));
        for(int i=0;i<2;i++) Add("Gpu",("GPU model",$"Grafica sintetica {i+1}"));
        for(int i=0;i<2;i++) Add("Storage",("Drive model",$"Disco sintetico {i+1}"),("Reported drive capacity",1000204886016d));
        return Task.CompletedTask;
        void Add(string category,params (string Label,object Value)[] values)
        {
            token.ThrowIfCancellationRequested(); string id=Guid.NewGuid().ToString(); hardware(new(id,null,category,"Win32_TEST"));
            foreach(var value in values) observation(new(Guid.NewGuid().ToString(),id,category,value.Label,DiagnosticJson.Element(value.Value),null,ValueOrigin.Reported,MeasurementAvailability.Available,EvidenceQuality.ProviderReported,"SYNTHETIC DESIGN FIXTURE",DateTimeOffset.UtcNow));
        }
    }
}
internal sealed class DesignStorageDiscovery(bool multiVolume = false) : IStorageDiscovery
{
    private readonly StorageAccessTarget[] _targets = [new(0, new string('A',64), StorageProtocol.Nvme,true),new(1,new string('B',64),StorageProtocol.Nvme,true)];
    private readonly StorageVolume[] _volumes = [new("synthetic-volume-a","C:","NTFS",1000000000000,250000000000,750000000000),new("synthetic-volume-b","D:","NTFS",1000000000000,null,null)];
    private readonly StorageVolume _extra = new("synthetic-volume-extra", "F:", "NTFS", 200000000000, 150000000000, 50000000000);
    private DiscoveredStorageDisk Disk(int i)
    {
        var first = i == 0 && multiVolume;
        StorageVolume[] volumes = first
            ? [_volumes[0] with { DriveLetter = "E:", TotalBytes = 800000000000, UsedBytes = 550000000000 }, _extra]
            : [_volumes[i]];
        return new(StorageFixture.Disk(protocol: StorageProtocol.Nvme) with
        {
            Model = $"Unità sintetica {i + 1}", CapacityBytes = 1000000000000, NativeQueryStatus = "RequiresLocalApproval",
            Interface = first ? "NVMe" : "Nvme", MediaType = first ? "SSD (Windows reported)" : "Unknown",
            Partitions = volumes.Select((volume, n) => new StoragePartition($"synthetic-p{i}-{n}", (uint)(n + 1), null,
                volume.TotalBytes, [volume], "WindowsReported (synthetic fixture)")).ToArray()
        }, _targets[i]);
    }
    public Task<StorageDiscoverySnapshot> EnumerateAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var disks = new[] { Disk(0), Disk(1) };
        return Task.FromResult(new StorageDiscoverySnapshot(disks,
            disks.SelectMany(d => d.Disk.Partitions).SelectMany(p => p.Volumes).ToArray(), []));
    }
    public Task<DiscoveredStorageDisk?> RevalidateAsync(StorageAccessTarget target,CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult<DiscoveredStorageDisk?>(_targets.Contains(target)?Disk((int)target.DiskNumber):null); }
}
