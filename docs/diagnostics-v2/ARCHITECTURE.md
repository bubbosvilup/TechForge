# D02 architecture

## D04 benchmark extension

BenchmarkContracts owns typed workloads/plans/results, fixed resource policy, aggregation and compatible comparison. BenchmarkTools routes five tools through DiagnosticEngine's exact one-use grants, semaphore, cancellation/deadline and bounded result envelope. BenchmarkWorkspace consumes cached D03 volume candidates for planning and retains at most eight complete results in memory. BenchmarkViewModel/View use those same tools; construction, navigation and settings changes do not collect data.

DiskSpdAdapter constructs reviewed fixed arguments and parses bounded untrusted XML. BenchmarkProcess implements independently testable bounded stream supervision and ownership policy seams. TrustedDiskSpd defines a fixed application-local v2.3 path, pinned SHA256/AMD64 PE checks and an inactive direct Process adapter. **Composition uses UnavailableBenchmarkHost**, with no concrete native file-access/volume lease. MIT source and binary EULA are distinct; distribution eligibility, race-resistant Windows leases and native containment remain activation gates. Mock workflow success does not establish a working live integration. Temperature polling/operational stops exist for injected hosts; no D02/D03 access permission is broadened. Details: [STORAGE_BENCHMARK.md](STORAGE_BENCHMARK.md), [BENCHMARK_SAFETY.md](BENCHMARK_SAFETY.md).

## D03 storage extension

The independent Center now composes StorageWorkspace and four StorageTool registrations into the **same** registry/engine. No Hub/App/root solution change or new dependency is introduced. StorageContracts.cs keeps the public evidence separate from acquisition-only StorageAccessTarget; WindowsStorageDiscovery handles bounded WMI metadata/associations, StorageProtocolQueries contains only fixed native query policies, StorageParsing normalizes bounded binary data, StorageHealthAnalyzer interprets that evidence, and StorageInspectorViewModel/View provide explicit technician actions. No constructor/navigation/selection executes a collector.

StorageWorkspace owns at most 32 opaque session disks and one latest inspection per disk. Enumeration renews IDs. Standard reports and protocol reads revalidate acquisition identity; direct paths require a separate exact-operation grant through the existing authorization boundary. Unknown/expired IDs never become arbitrary paths or broad discovery. Source execution/time and partial Windows evidence survive interruptions; current protocol data is discarded when a disk changes. Native timeouts remain cooperative. The desktop close path now also cancels/awaits storage, with one shared engine preventing simultaneous hardware/storage acquisition.

The Storage page is implemented; Benchmark remains unavailable. Professional hardware sensor access stays blocked. Native storage policy is separate: only Windows NVMe global health query and SATA ATA Identify/SMART data/threshold reads are eligible, never generic DeviceIoControl execution. USB, RAID, Spaces, virtual and legacy PATA direct transports remain blocked. See the [storage matrix](STORAGE_BACKEND_MATRIX.md), [storage architecture/workflow](STORAGE_INSPECTOR.md) and updated tool contracts. The following D02 design remains applicable to hardware sensors.

Development stays on `feature/diagnostics-v2` in the four diagnostic directories. The existing solution, Core, Hub, AI, Mobile, database and App remain untouched. Milestones 05–08 are not reconstructed. See [D01_REVIEW.md](D01_REVIEW.md) for the actual baseline and defects found before expansion.

`TechForge.Diagnostics` contains provider-neutral records, registry, strict validation, the single-execution boundary, one-use local grants, Windows inventory, independent sensor backends and deterministic analysis. It targets .NET 10 Windows x64; contracts have no WPF, Hub, provider SDK or repair database dependency. There is no AI integration, remote listener, shell or general native-export execution tool.

`TechForge.Diagnostics.Center` is the standalone WPF composition root. CommunityToolkit.Mvvm view models invoke the shared `DiagnosticEngine.ExecuteAsync` for all collection. DI constructs lightweight backend objects only: startup, profile selection and catalog export do not probe hardware, inspect trust, open native libraries or start monitoring. Native WPF charts are bounded and require no chart dependency.

## Profiles and execution

Standard is the default: fixed documented OS queries. Advanced Sensors includes Standard plus explicitly approved NVIDIA NVML queries through an existing verified DLL/driver. Professional is exposed as blocked because no low-level backend currently satisfies a validated installed-component/read-only policy. It is rejected before collection, including from the graphical Collect action. An elevated process cannot unblock it.

`ToolParameters.AccessProfile` is part of the canonical request binding. Monitoring always requires a local opaque grant. A nonstandard snapshot also requires a grant issued by `ApproveSensorAccess` after a concrete local review. `ApproveMonitoring` remains compatible. Grants are engine-local, exact-tool/request/profile bound, expire after two minutes and are consumed atomically once. Approval is not a JSON boolean or exported AI tool. A future host must keep both approval methods behind trusted local authorization.

The engine only executes PassiveObservation and BoundedMonitoring. Reserved active/intensive/modifying enum values remain blocked. Registry extensions supply a descriptor, strict validator and executor together; metadata alone never permits execution. Parent hardware selection includes bounded descendants. Unknown/expired selection identities do not trigger broad hardware discovery.

## Independent sensor routing

`IProfiledHardwareSensorBackend` adds profile-aware opening and metadata-only capability descriptions without breaking `IHardwareSensorBackend`. `SensorBackendRouter` opens eligible independent sessions. Categories and previously collected IDs restrict which optional backends are opened. Backend open/read failure is retained as a precise capability state and does not invalidate unrelated evidence. Failed sessions are disposed and never reopened automatically during the same execution. There is no fallback to another vendor, driver or invasive group.

The production backends are:

- `WindowsSystemSensorBackend`, with injected `IWindowsSystemSensorApi`: CPU timing deltas, reported frequencies and physical memory.
- `WindowsStorageTemperatureBackend`, with injected `IStorageTemperatureApi`: only the Windows storage provider's temperature.
- `NvidiaSensorBackend`, with injected `INvidiaTelemetryFactory`: fixed documented NVML query allowlist, opt-in only.

The original `LibreHardwareMonitorBackend` remains a blocked compatibility boundary and unit/category mapping helper. D02 never constructs or opens LHM Computer. This corrects the D01 OS-memory safety assumption: the tagged memory group can load an SPD driver and access SMBus.

NVML loading is restricted to System32, with a pinned read-only file handle, rejection of a reparse-point DLL, offline/cached Windows Authenticode validation, NVIDIA signer verification from the **verified** WinTrust signer, constrained dependency search and required ABI exports. No driver installer or PATH/current-directory DLL search is present. This does not independently certify the vendor's kernel driver or physical readings; it establishes only the documented DLL trust/compatibility gate. Missing local trust/revocation data fails closed. Native initialization/query/shutdown is covered with managed test export delegates, not by opening a real GPU library.

## Lifetime and evidence

A non-queuing engine semaphore prevents concurrent execution. Router and concrete backends also serialize sessions, reads and disposal. Shutdown cancels and waits. WMI/NVML calls are cooperative: no hard termination of a blocked native call is claimed. A process-isolated collector would be needed for hard native deadlines. Explicit progress is delivered in order before final completion; view-model selections survive filtering and rows/topology are reused where unchanged.

Results retain execution GUIDs, canonical parameters, UTC times, effective privilege, requested profile, source, topology, sensor-specific availability reasons, per-backend status, statistics and limitations. Missing/error values remain null. Windows reported MHz and intended fan RPM are not relabelled as independently measured physical values. Explicit supported NVIDIA event flags produce informational reported findings; no fault, universal thermal threshold or diagnostic probability is inferred.

All monitoring remains bounded/in-memory. JSON export explicitly writes the last execution result, not a merged diagnostic session. Display-statistics reset preserves original exportable evidence. Mapping to future Workbench must preserve these as machine observations with provenance, not verified diagnoses/outcomes. No missing Workbench types are invented.

See [TOOL_CONTRACTS.md](TOOL_CONTRACTS.md), [BACKEND_CAPABILITY_MATRIX.md](BACKEND_CAPABILITY_MATRIX.md), [THIRD_PARTY.md](THIRD_PARTY.md) and [ACCEPTANCE.md](ACCEPTANCE.md).

## Diagnostic quality and UX checkpoint (2026-12-02)

Presentation is now isolated in Center (`ComponentPresentation`, `ComponentProjector`, `HardwareDisplay`, `SensorMetric`, disk/volume presentations); original result records stay intact. `AtaModelInterpreter` adds model/firmware-gated derived storage fields, without changing tool IDs/input schemas or raw attributes. Workspace analysis retains historical warning/critical references through later reads and cancellation. Windows counter correlation requires a unique bidirectional documented association, not model/index inference. See [UX_DESIGN.md](UX_DESIGN.md) and [SMART_INTERPRETATION.md](SMART_INTERPRETATION.md). D06.1 and main/Hub/Workbench surfaces are untouched.

## UX iteration 2 (2026-12-02)

The first iteration was not accepted after the owner's actual inspection. The current composition replaces its strip with a Canvas/Viewbox motherboard schematic and native vector package illustrations. A centered adaptive 60/40 layout pairs it with useful selected details; external device cards follow below. One memory presentation groups modules and OS statistics without merging source hardware IDs. `SensorPresentationState` retains provider readings/execution IDs across scopes; inventory refresh/profile/navigation no longer clear existing observations. Native transport, SMART interpretation and authorization contracts are unchanged in this iteration. See [UX_DESIGN.md](UX_DESIGN.md) and [UX_ITERATION_2.md](UX_ITERATION_2.md).

## D06.1 shared target execution

The primary solution includes the diagnostic projects. Diagnostic Center and Workbench share the engine composition for inventory, storage enumeration and bounded temperature monitoring. Hub and AI retain the portable wire contracts and route requests to the repair session. See [the decision record](UNIFIED_ARCHITECTURE.md).


## D06.3 shared thermal presentation

Both native hosts reuse the schematic, thermal state, and chart. The existing diagnostic engine remains the acquisition boundary. Windows storage attribution uses the existing inventory identity and explicit Windows counter relationship. Workbench keeps progress local to its target and submits a bounded summary through the repair permit. See [Thermal Mode](THERMAL_MODE.md).
