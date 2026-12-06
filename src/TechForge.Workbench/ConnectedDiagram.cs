using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using TechForge.Core;
using TechForge.Diagnostics;
using TechForge.Diagnostics.Center;

namespace TechForge.Workbench;

internal sealed partial class ConnectedDiagram : ObservableObject, IDiagramContext
{
    public DiagnosticSequence Sequence { get; } = new();
    public Func<Task>? StartSequence { get; set; }
    public Task StartSequenceAsync() => StartSequence?.Invoke() ?? Task.CompletedTask;
    public HashSet<string> AmbiguousDisks { get; } = [];
    public Dictionary<string, string> DiskTransports { get; } = [];
    public ThermalMode Thermal { get; } = new() { CanChangeInterval = false, IsRemoteEvidence = true };
    private (Guid? Session, Guid? Inventory, Guid? Storage) _identity;
    public ObservableCollection<ComponentPresentation> Components { get; } = [];
    [ObservableProperty] private ComponentPresentation? selectedComponent;
    public bool HasComponents => Components.Count != 0;
    public string ProductModel { get; private set; } = "";
    public DeviceProductIdentity? ProductIdentity { get; private set; }
    public Guid? StorageSnapshot { get; private set; }

    public void Load(IEnumerable<ChatMessage> messages, Guid? session)
    {
        var records = messages.Where(m => m.Source == $"Workbench:{session}" && m.ContentType == MessageContentType.DiagnosticResult)
            .OrderBy(m => m.Sequence).Select(m => (Message: m, Evidence: DiagnosticCaseEvidence.Parse(m.Content)))
            .Where(item => item.Evidence?.SessionId == session && item.Evidence is not null).ToArray();
        var inventory = records.LastOrDefault(x => x.Evidence!.Operation == "system" && x.Evidence.ExecutionId is not null);
        var storage = records.LastOrDefault(x => x.Evidence!.Operation == "storage");
        var contextIdentity = (session, inventory.Evidence?.ExecutionId, storage.Evidence?.ExecutionId);
        if (_identity != contextIdentity)
        {
            Thermal.Invalidate();
            _identity = contextIdentity;
        }
        var selected = SelectedComponent?.Id;
        StorageSnapshot = storage.Evidence?.ExecutionId;
        DiskTransports.Clear();
        AmbiguousDisks.Clear();
        Components.Clear();
        ProductModel = "";
        ProductIdentity = null;
        if (inventory.Evidence?.ExecutionId is { } inventoryId)
        {
            using var json = JsonDocument.Parse(inventory.Message.Content);
            var nodes = new List<HardwareNode>();
            var observations = new List<Observation>();
            foreach (var row in Rows(json.RootElement.GetProperty("output"), "Components"))
            {
                if (HardwareDisplay.IsUsefulName(Field(row, "Computer model"))) ProductModel = Field(row, "Computer model");
                if (HardwareDisplay.IsUsefulName(Field(row, "Computer manufacturer")) && HardwareDisplay.IsUsefulName(Field(row, "Computer model")))
                    ProductIdentity = new(Field(row, "Computer manufacturer"), Field(row, "Computer model"));
                var id = Field(row, "ComponentId");
                if (!Guid.TryParse(id, out _) || !Enum.TryParse<ComponentKind>(Field(row, "Category"), out var kind)) continue;
                var category = kind switch
                {
                    ComponentKind.MemoryModule or ComponentKind.System or ComponentKind.WindowsInstallation => "Memory",
                    ComponentKind.Gpu or ComponentKind.IntegratedGpu or ComponentKind.DedicatedGpu => "Gpu",
                    _ => kind.ToString()
                };
                nodes.Add(new(id, null, category, Field(row, "Label"), kind));
                foreach (var field in row.EnumerateObject().Where(field => field.Name is not ("ComponentId" or "Category" or "Label")))
                {
                    var value = field.Value.GetString();
                    var missing = value is null || Enum.TryParse<MeasurementAvailability>(value, out var availability) && availability != MeasurementAvailability.Available;
                    var normalized = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) && double.IsFinite(numeric)
                        ? DiagnosticJson.Element(numeric) : field.Value.Clone();
                    observations.Add(new(field.Name, id, category, field.Name, missing ? null : normalized, null,
                        ValueOrigin.Reported, missing ? MeasurementAvailability.Missing : MeasurementAvailability.Available,
                        EvidenceQuality.ProviderReported, "Inventario Workbench", inventory.Message.CreatedAtUtc));
                }
            }
            var result = new TechForge.Diagnostics.DiagnosticResult("hardware.inventory", 1, inventoryId,
                DiagnosticRunner.Empty, inventory.Message.CreatedAtUtc, inventory.Message.CreatedAtUtc,
                CompletionState.Completed, PrivilegeCategory.StandardUser, [], nodes, observations, [], [], [], [], [], []);
            foreach (var component in ComponentProjector.CreateOverview(result, null)) Components.Add(component);
        }
        if (StorageSnapshot is { } snapshot && session is { } sessionId)
        {
            using var json = JsonDocument.Parse(storage.Message.Content);
            var output = json.RootElement.GetProperty("output");
            var partitions = Rows(output, "Partitions").Select(row => (Disk: Field(row, "DiskId"),
                Volumes: Field(row, "VolumeIds").Split(", ", StringSplitOptions.RemoveEmptyEntries))).ToArray();
            var volumes = Rows(output, "Volumes").GroupBy(row => Field(row, "Id")).Where(group => group.Count() == 1)
                .Select(group => group.Single()).ToDictionary(row => Field(row, "Id"), row =>
                new StorageVolume(Field(row, "Id"), NullIfEmpty(Field(row, "DriveLetter")), NullIfEmpty(Field(row, "FileSystem")),
                    Capacity(row, "CapacityBytes"), Capacity(row, "FreeBytes"), Capacity(row, "UsedBytes")));
            var ownership = partitions.SelectMany(p => p.Volumes.Select(volume => (volume, p.Disk))).Distinct().ToLookup(x => x.volume);
            var lineage = new Dictionary<DiagnosticComponentReference, Guid>();
            foreach (var previous in records.Where(x => x.Evidence!.Operation == "storage" && x.Evidence.ExecutionId is not null))
            {
                using var previousJson = JsonDocument.Parse(previous.Message.Content);
                var previousRows = Rows(previousJson.RootElement.GetProperty("output"), "PhysicalDisks")
                    .GroupBy(row => Field(row, "ContinuityId")).Where(group => group.Count() == 1);
                foreach (var group in previousRows)
                    if (Guid.TryParse(group.Key, out var identity) &&
                        Guid.TryParse(Field(group.Single(), "Id"), out var handle))
                        lineage.TryAdd(new(previous.Evidence!.ExecutionId!.Value, handle), identity);
            }
            foreach (var row in Rows(output, "PhysicalDisks"))
            {
                var id = Field(row, "Id");
                if (!Guid.TryParse(id, out var diskId)) continue;
                var associated = partitions.Where(p => p.Disk == id).SelectMany(p => p.Volumes).Distinct()
                    .Where(volumes.ContainsKey).Select(v => volumes[v]).ToArray();
                var component = new DiagnosticComponentReference(snapshot, diskId);
                var reports = records.Where(x => x.Evidence!.Component == component).ToArray();
                var hasContinuity = Field(row, "IdentityStatus") == "Matched" && lineage.TryGetValue(component, out _);
                var evidence = records.Where(x => x.Evidence!.Component is { } source &&
                    (source == component || hasContinuity && lineage.TryGetValue(source, out var prior) && prior == lineage[component]));
                var history = evidence.Select(x => new ComponentDiagnosticObservation(new(sessionId, sessionId, snapshot, id),
                    x.Evidence!.ExecutionId ?? x.Message.Id, x.Message.CreatedAtUtc,
                    x.Evidence.Component != component ? ComponentCoverage.Stale :
                        x.Evidence.Incomplete ? ComponentCoverage.Partial : ComponentCoverage.WithinDeclaredScope,
                    x.Evidence.Findings.Select(f => new StorageFinding("case", f.StartsWith("Critical ·") ? StorageHealth.Critical :
                        f.StartsWith("Attention ·") ? StorageHealth.Attention : StorageHealth.Unknown, [], null, "Workbench",
                        x.Evidence.Component == component ? f : "Riscontro precedente: " + f, false)).ToArray()));
                var state = ComponentDiagnosticState.Project(new(sessionId, sessionId, snapshot, id), ComponentExecutionState.Idle, history);
                if (Field(row, "IdentityStatus") == "Ambiguous") AmbiguousDisks.Add(id);
                DiskTransports[id] = Field(row, "NativeQueryStatus") == "Unsupported" ? "" : Field(row, "Interface");
                var disk = Field(row, "Model");
                var latest = reports.LastOrDefault();
                var measurements = new List<KeyMeasurement> { new("Firmware", Field(row, "Firmware")), new("Interfaccia", Field(row, "Interface")) };
                if (latest.Message is not null)
                {
                    using var detail = JsonDocument.Parse(latest.Message.Content);
                    measurements.AddRange(Rows(detail.RootElement.GetProperty("output"), "StorageObservations")
                        .Where(field => Field(field, "Availability") == "Available").Take(10)
                        .Select(field => new KeyMeasurement(Field(field, "Label"), (Field(field, "Value") + " " + Field(field, "Unit")).Trim())));
                    if (latest.Evidence?.ProtocolAvailability is { } availability)
                        measurements.Add(new("SMART/NVMe", availability));
                }
                Components.Add(new()
                {
                    Id = id, Category = "Storage", Model = HardwareDisplay.DiskName(disk), Evidence = [], Essentials = [],
                    OriginalIdentifier = disk, CapacityText = HardwareDisplay.Capacity(Capacity(row, "CapacityBytes")),
                    VolumeLetters = string.Join(" ", associated.Select(v => v.DriveLetter).OfType<string>()),
                    Volumes = associated.Where(v => ownership[v.Id].Count() == 1).Select(v => new VolumePresentation(v)).ToArray(),
                    ObservedAt = latest.Message?.CreatedAtUtc ?? storage.Message.CreatedAtUtc,
                    DiagramIllustration = StorageIllustration(Field(row, "MediaType"), Field(row, "Interface")),
                    MediaLabel = Field(row, "MediaType"),
                    Measurements = measurements,
                    Scope = "Osservazioni Workbench non verificate. I volumi condivisi non concorrono allo spazio del disco.",
                    Findings = state.History.SelectMany(x => x.Findings).Select(x => x.Explanation).Distinct().TakeLast(12).ToArray(),
                    Health = state.Finding switch { ComponentFindingState.Critical => ComponentHealth.Critical,
                        ComponentFindingState.Attention => ComponentHealth.Attention, _ => ComponentHealth.Unverified }
                });
            }
        }
        SelectedComponent = Components.FirstOrDefault(x => x.Id == selected) ?? Components.FirstOrDefault(x => !x.IsStorage);
        OnPropertyChanged(nameof(HasComponents));
    }

    private static IEnumerable<JsonElement> Rows(JsonElement output, string name) =>
        output.TryGetProperty(name, out var rows) && rows.ValueKind == JsonValueKind.Array ? rows.EnumerateArray().ToArray() : [];
    private static string Field(JsonElement row, string name) => row.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
    private static ulong? Capacity(JsonElement row, string field) => ulong.TryParse(Field(row, field), out var value) ? value : null;
    private static string StorageIllustration(string media, string transport) => media.StartsWith("HDD") ? "Hdd" :
        transport == "NVMe" ? "Nvme" : transport == "SATA" && media.StartsWith("SSD") ? "SataSsd" : "Storage";
}
