using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class HardwarePresentationTests
{
    [Theory]
    [InlineData("System Product Name")][InlineData("DEFAULT STRING")][InlineData("To Be Filled By O.E.M.")][InlineData("to be filled by oem")][InlineData(" System Manufacturer ")]
    public void GenericFirmwareNamesAreUnavailable(string name) { Assert.False(HardwareDisplay.IsUsefulName(name)); Assert.Equal("Non disponibile",HardwareDisplay.Name(name)); }
    [Theory]
    [InlineData("11th Gen Intel(R) Core(TM) i5-11600K @ 3.90GHz", "Intel Core i5-11600K")]
    [InlineData("AMD Ryzen 7 5800X", "AMD Ryzen 7 5800X")]
    [InlineData("Intel® Core™ Ultra 7 155H", "Intel Core Ultra 7 155H")]
    public void CpuNamesKeepTheModelAndRemovePresentationNoise(string raw,string expected) => Assert.Equal(expected,HardwareDisplay.ProcessorName(raw));
    [Fact] public async Task MemoryGroupKeepsOsAndModuleIdentitiesWithoutAFifthPhysicalModule()
    {
        var engine = new DiagnosticEngine(new([new InventoryTool(new SyntheticPresentationInventory())]),new TestEnvironment());
        var raw = await engine.ExecuteAsync("hardware.inventory",Fixture.Json());
        var group = Assert.Single(ComponentProjector.CreateOverview(raw,null),c=>c.Category=="Memory");
        Assert.Equal(4,group.Modules.Count); Assert.Equal("32 GiB DDR4",group.Model); Assert.Equal("4 × 8 GiB",group.ModuleSummary);
        Assert.Equal(5,group.Evidence.Select(o=>o.HardwareId).Distinct().Count());
        Assert.Contains(group.Measurements,m=>m.Label=="Visibile al sistema" && m.Value=="31,84 GiB");
        Assert.All(group.Modules,m=>Assert.Single(m.Evidence.Select(o=>o.HardwareId).Distinct()));
        Assert.Equal("Scheda laboratorio Z590",HardwareDisplay.ComputerName(raw));
        Assert.Contains(raw.Observations,o=>o.Value?.ToString()=="System Product Name");
        Assert.Contains(raw.Observations,o=>o.Value?.ToString()=="11th Gen Intel(R) Core(TM) i5-11600K @ 3.90GHz");
    }
    [Fact] public async Task MixedAndMissingModuleCapacitiesAreNotReportedAsAnExactTotal()
    {
        var engine=new DiagnosticEngine(new([new InventoryTool(new RichInventory())]),new TestEnvironment()); var raw=await engine.ExecuteAsync("hardware.inventory",Fixture.Json());
        var capacity=raw.Observations.First(o=>o.Label=="Module capacity");
        raw=raw with {Observations=raw.Observations.Select(o=>o.Id==capacity.Id?o with {Value=null,Availability=MeasurementAvailability.Missing}:o).ToArray()};
        var memory=ComponentProjector.CreateOverview(raw,null).Single(c=>c.Category=="Memory");
        Assert.Equal("Memoria da identificare",memory.Model); Assert.Equal(4,memory.Modules.Count); Assert.Contains("incomplete",memory.ModuleSummary);
    }
    [Fact] public async Task UnsupportedMemoryQueryDoesNotInventInstalledModules()
    {
        var engine=new DiagnosticEngine(new([new InventoryTool(new SyntheticPresentationInventory())]),new TestEnvironment());var raw=await engine.ExecuteAsync("hardware.inventory",Fixture.Json());
        var ids=raw.Observations.Where(o=>o.Label=="Module capacity").Select(o=>o.HardwareId).ToHashSet();
        raw=raw with {Observations=raw.Observations.Select(o=>ids.Contains(o.HardwareId)?o with {Value=null,Availability=MeasurementAvailability.Unsupported}:o).ToArray()};
        var memory=ComponentProjector.CreateOverview(raw,null).Single(c=>c.Category=="Memory");
        Assert.Empty(memory.Modules);Assert.Contains("riportati dal sistema",memory.Model);Assert.Equal("Moduli fisici non riportati",memory.ModuleSummary);
    }
    [Fact] public async Task InventorySensorsStorageNavigationAndProfileChangesCoexist()
    {
        var f=StorageFixture.Create();var interaction=new FixtureInteraction {Approve=true};var inventory=new FixtureInventory();
        var engine=Fixture.Engine(inventory:inventory);var storage=new StorageInspectorViewModel(f.Engine,interaction,new TestEnvironment());
        var vm=new DiagnosticCenterViewModel(engine,interaction,storage);
        await storage.EnumerateCommand.ExecuteAsync(null); Assert.False(vm.HasInventory);Assert.Contains("Rileva",vm.NextStep);
        await vm.InventoryCommand.ExecuteAsync(null);var cpu=vm.Components.Single(c=>c.Category=="Cpu");
        await vm.SnapshotCommand.ExecuteAsync(null);await storage.AnalyzeDiskCommand.ExecuteAsync(null);
        vm.NavigateCommand.Execute("Storage");vm.NavigateCommand.Execute("Hardware");vm.AccessProfile=HardwareAccessProfile.AdvancedSensors;
        Assert.True(vm.HasInventory);Assert.Contains(vm.Components,c=>c.Id==cpu.Id);Assert.Contains(vm.Components,c=>c.Category=="Storage");Assert.NotEmpty(vm.Metrics);Assert.NotEmpty(vm.Sensors);
        inventory.ThrowAfterEvidence=true; await vm.InventoryCommand.ExecuteAsync(null);
        Assert.Contains(vm.Components,c=>c.Id==cpu.Id);Assert.Contains("precedente",vm.InventoryNotice);
    }
    [Fact] public async Task SensorSemanticsAndDeviceParentsStayDistinctForIdenticalGpuNames()
    {
        var backend=new SyntheticPresentationSensorBackend(); var engine=new DiagnosticEngine(new([new SensorsTool(backend,false)]),new TestEnvironment());
        var result=await engine.ExecuteAsync("hardware.sensors.snapshot",Fixture.Json()); var metrics=SensorMetric.Create(result);
        var gpu=metrics.Where(m=>m.Category=="Gpu").ToArray();Assert.Equal(2,gpu.Select(m=>m.DeviceId).Distinct().Count());
        Assert.Equal(2,gpu.Count(m=>m.Label=="VRAM")); Assert.Contains(gpu,m=>m.Label=="VRAM" && m.Value=="2 GiB / 8 GiB" && m.Detail=="Disponibile: 6 GiB");
        Assert.Contains(gpu,m=>m.Label=="Utilizzo GPU" && m.Value=="28 %");Assert.Contains(gpu,m=>m.Label=="Utilizzo controller memoria" && m.Value=="9 %" && !m.IsOverview);
        Assert.Contains(gpu,m=>m.Label=="Hotspot GPU" && m.Value=="—" && !m.IsOverview);
        Assert.All(gpu,m=>Assert.DoesNotContain("Sensori NVIDIA",m.DeviceLabel));
        Assert.Equal(3,gpu.First(m=>m.Label=="VRAM").Evidence.Count);
    }
    [Fact] public async Task FilteredSensorResultsRetainOtherObservedScopesAndSourceExecutions()
    {
        var engine=Fixture.Engine();var first=await engine.ExecuteAsync(Fixture.Snapshot,Fixture.Json());
        var state=new SensorPresentationState(); state.Observe(first);
        var other=first.Sensors[0] with {Id=Guid.NewGuid().ToString(),Category="Gpu",HardwareId=Guid.NewGuid().ToString()};
        var second=first with {ExecutionId=Guid.NewGuid(),Sensors=[other],Hardware=[new(other.HardwareId,null,"Gpu","Same name")]};state.Observe(second);
        Assert.Equal(2,state.Readings.Count);Assert.Equal(first.ExecutionId,state.SourceExecution(first.Sensors[0].Id));Assert.Equal(second.ExecutionId,state.SourceExecution(other.Id));
        state.Observe(second with {Sensors=[],State=CompletionState.Rejected});Assert.Equal(2,state.Readings.Count);
    }
}
internal sealed class SyntheticPresentationInventory : IHardwareInventory
{
    public async Task CollectAsync(Action<HardwareNode> hardware,Action<Observation> observation,Action<string> limitation,CancellationToken token)
    {
        await new RichInventory().CollectAsync(hardware, o=>observation(o.Category=="Cpu" && o.Label=="Model" ? o with {Value=DiagnosticJson.Element("11th Gen Intel(R) Core(TM) i5-11600K @ 3.90GHz")} : o.Category=="Motherboard" && o.Label=="Model" ? o with {Value=DiagnosticJson.Element("Scheda laboratorio Z590")} : o),limitation,token);
        string id=Guid.NewGuid().ToString();hardware(new(id,null,"Memory","Synthetic OS memory statistics"));
        Add("Computer model","System Product Name");Add("Installed physical memory (OS reported)",34359738368d);Add("OS visible physical memory",34185392128d);Add("Available physical memory",17179869184d);
        void Add(string label,object value)=>observation(new(Guid.NewGuid().ToString(),id,"Memory",label,DiagnosticJson.Element(value),null,ValueOrigin.Reported,MeasurementAvailability.Available,EvidenceQuality.ProviderReported,"SYNTHETIC DESIGN FIXTURE",DateTimeOffset.UtcNow));
    }
}
internal sealed class SyntheticPresentationSensorBackend : IHardwareSensorBackend
{
    public string Source=>"SYNTHETIC DESIGN FIXTURE";
    public Task<IHardwareSensorSession> OpenAsync(CancellationToken token)=>Task.FromResult<IHardwareSensorSession>(new Session());
    private sealed class Session : IHardwareSensorSession
    {
        public Task<SensorSnapshot> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();var hardware=new List<HardwareNode>();var readings=new List<SensorReading>();
            for(int i=0;i<2;i++)
            {
                string root=Id(100+i), group=Id(200+i);hardware.Add(new(root,null,"Gpu","NVIDIA GeForce RTX 5060 Ti"));hardware.Add(new(group,root,"Gpu","Sensori NVIDIA"));
                Add("temperature","Temperature",42+i,"°C");Add("load","Load",28+i,"%");Add("memory.activity","Load",9+i,"%");
                Add("memory.total","Data",8+i*8,"GiB");Add("memory.used","Data",2+i,"GiB");Add("memory.free","Data",6+i*7,"GiB");Add("hotspot","Temperature",null,"°C");
                void Add(string key,string type,double? value,string unit)=>readings.Add(new(Id(1000+i*100+readings.Count),group,"Gpu",type,key,unit,value,value is null?MeasurementAvailability.Unsupported:MeasurementAvailability.Available,DateTimeOffset.UtcNow,"NVIDIA NVML documented queries/D02/"+key,AvailabilityReason:value is null?"Non disponibile nel backend corrente":null));
            }
            hardware.Add(new(Id(1),null,"Cpu","Processore · Windows"));hardware.Add(new(Id(2),null,"Memory","Memoria · Windows"));
            readings.Add(new(Id(3),Id(1),"Cpu","Load","Utilizzo CPU","%",17,MeasurementAvailability.Available,DateTimeOffset.UtcNow,SourceName));
            readings.Add(new(Id(4),Id(2),"Memory","Load","Utilizzo memoria fisica","%",42,MeasurementAvailability.Available,DateTimeOffset.UtcNow,SourceName));
            return Task.FromResult(new SensorSnapshot(hardware,readings,["SYNTHETIC DESIGN FIXTURE"]));
        }
        private const string SourceName="SYNTHETIC SYSTEM SENSOR";
        private static string Id(int n)=>new Guid(n,0,0,new byte[8]).ToString();
        public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
    }
}
