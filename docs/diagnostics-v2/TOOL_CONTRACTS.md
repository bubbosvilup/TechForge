# Diagnostic contracts v1 — additive D02 refinements

## D04 additive benchmark tools

Current production composition has **12 tools**: three hardware, four storage and `storage.benchmark.plan`, `.sequential`, `.random`, `.run`, `.compare`. Benchmark discovery performs no collection or binary access. Live execution remains unavailable; see [STORAGE_BENCHMARK.md](STORAGE_BENCHMARK.md).

Plan/run/sequential/random require all explicit keys: `volumeId` canonical session UUID, `profile` Rapido/Standard/Approfondito/Personalizzato, `fileMiB` 64/256/1024, `repetitions` 1–3, `durationSeconds` 1–15, distinct `workloads` from the four supported enum names, `direction` Read/Write, `allowPreparation` boolean, `allowUnknownHealth` boolean. Profile and whole-session ceilings are enforced after schema validation. Sequential/random additionally reject the other access pattern. Compare accepts only `beforeId`/`afterId` UUIDs of retained complete results. Unknown/duplicate keys, commands, paths, XML, executable selection and approval keys are denied.

Plan uses only cached D03 explicitly associated volume candidates. Compare uses retained data only. Execution requires exact one-use local approval and preparation permission even for reads; the intensive-operation allowance is restricted to the sealed built-in BenchmarkTool. Other intensive tools remain rejected. Timeout 300 seconds, output 1 MiB, input 4096 characters; an oversized Benchmark payload is omitted whole and the envelope marked partial. Additive Benchmark output contains Plan, Report or Comparison. Cancelled/timed-out envelopes propagate state into partial benchmark evidence. No remote execution or provider integration.

## D03 additive storage tools (historical seven-tool catalog)

The production catalog now has seven tools. Sensor contracts retain their D02 behavior. Storage operations use the same DiagnosticEngine, cancellation, single-execution gate, result envelope and output limiter:

| Tool | Strict input | Acquisition / approval |
| --- | --- | --- |
| storage.enumerate | {} | Explicit Standard Windows metadata collection; returns new opaque disk GUIDs and invalidates previous catalog IDs |
| storage.inspect | diskId UUID; optional directProtocol boolean=false | Standard reported metadata/reliability by default. directProtocol=true requires an exact local grant |
| storage.smart.read | diskId UUID | Always requires an exact disk/tool/request grant before even standard reliability collection for this action |
| storage.health.analyze | diskId UUID | Analysis of the last same-session cached inspection only; no acquisition or protocol access |

Unknown/duplicate keys, raw paths, commands, approval booleans and noncanonical selections are rejected. Storage inputs are limited to 1024 characters; result limit is 1 MiB and timeout is 30 seconds cooperative. ATA has a three-second port request timeout, but blocked native calls cannot be forcibly terminated. `ApproveOperation` extends the existing opaque one-use engine-local two-minute grant; `ApproveSensorAccess` and `ApproveMonitoring` remain compatible. The binding includes diskId and DirectProtocol; cross-tool/disk/parameter replay fails. Storage direct access does not enable Professional sensor access.

DiagnosticResult adds optional `storage`: typed StorageReport, enumerated disks/global volumes or one StorageInspection. Inspection retains disk ID, backend/protocol, observed UTC timestamp, original source execution GUID, fields, ATA table, separate NVMe health raw bytes, protocol availability/reason, derived findings and limits. health.analyze preserves the original sample timestamp/source execution ID rather than pretending to measure again. Windows and direct-protocol partial data remain distinguishable on cancellation. Storage payload over budget is omitted with Partial and an explicit warning; JSON is never cut in the middle.

ATA fields retain ID/current/worst/threshold/raw wire-order hex/raw unsigned decimal and unknown vendor interpretation separately. NVMe values have their own fields/units: 128-bit counters are decimal **strings**, never doubles; rounded Data Units are not exact byte totals. Overall health is Unknown/Good/Attention/Critical with protocol/coverage limits, no arbitrary percent healthy. Findings cite the source execution/disk/field or ATA ID; derived judgments are separate from reported values. Native paths, serials, private ID fingerprints, WMI paths and volume labels are excluded from this public envelope. See [STORAGE_INSPECTOR.md](STORAGE_INSPECTOR.md) and [STORAGE_BACKEND_MATRIX.md](STORAGE_BACKEND_MATRIX.md).

## Retained D01/D02 sensor contracts

The three identifiers and existing result/engine contracts are retained. New fields have defaults so existing Standard requests and callers remain valid. No provider SDK, AI transport or missing Workbench contract is introduced.

| Tool | Parameters | Approval | Cooperative timeout |
| --- | --- | --- | --- |
| `hardware.inventory` | Empty JSON object | Explicit collect action | 30 s |
| `hardware.sensors.snapshot` | Optional accessProfile/category/type/hardware IDs/sensor IDs | Explicit action; nonstandard profile needs exact local grant | 15 s |
| `hardware.sensors.monitor` | Snapshot selections plus interval/duration/max samples/output budget | Exact local grant for every profile | 310 s |

`Registry.Export()` emits provider-independent descriptors with strict input schemas, output contract name, platform/privilege requirements, availability, side effects, approval, timeout/cancellation, bounds and `backendCapabilities`. Catalog export performs no hardware or DLL/trust probe. The public C# records in `Contracts.cs` define `DiagnosticResult/v1`; JSON uses camel-case properties, named enums and depth 32.

## Input and authorization

Inputs are objects, at most 8192 UTF-16 characters. Unknown/duplicate properties, nulls, invalid enums, fractional/string numeric parameters and malformed IDs are rejected. `accessProfile` defaults to `Standard`; `AdvancedSensors` needs local authorization; `Professional` is represented but rejected with a precise blocked reason before collection. Inventory remains profile-independent and rejects sensor parameters.

Category/type/hardware/sensor selections intersect. Each ID array accepts at most 32 GUIDs, canonicalized to lower-case D format. Empty selection means all within the other filters. A hardware node selects its descendants, with traversal depth bounded to eight. Production routing uses previously collected local identities to avoid opening unrelated optional groups; unknown/expired IDs fail without probing all hardware. There is no automatic persistent machine identity or inventory-to-sensor-node merge.

Monitoring limits remain: interval 500–10000 ms (default 1000), duration 1–300 s (default 10), iterations 1–600 (default 30), output budget 16384–2097152 bytes (default 1048576). Duration and iteration count are independent upper bounds. The Windows CPU snapshot needs a cancellable 150 ms priming delta. Intervals are minimum delays between completed composite reads, not precision scheduling. No artificial load is generated.

`ApproveMonitoring` and `ApproveSensorAccess` are trusted-host APIs, never AI tools. The same opaque grant record binds engine instance, tool, canonical validated request and profile, expires after two minutes and can be consumed only once. An approval for Standard, another selection, another duration or another tool cannot authorize Advanced. JSON properties such as approved/driverPath/command remain invalid.

## Results and capabilities

Results preserve all D01 fields: tool/version, execution GUID, canonical parameters, UTC start/end, completion state, effective process privilege, source list, hardware, observations, sensor readings, statistics, findings, limitations, errors/warnings and separate nullable rawOutput. D02 adds `accessProfile` and optional `backendCapabilities`; readings add optional `availabilityReason`. Raw provider dumps, serials, GPU UUIDs, process lists and device paths are not collected/exported.

Each backend capability declares ID/name, minimum profile, feature list, privilege/driver requirements, availability enum, reason and source. Initial catalog states are NotProbed, DisabledByProfile or Blocked. Runtime Available/PartiallyAvailable means readings were received, not hardware correctness verification. Optional backend failures are reported independently; the tool may complete an availability survey with unavailable fields. Failed native sessions are not retried. Known static capability/selection rejection reasons are bounded; arbitrary provider exception messages remain hidden.

States remain Completed, Partial, Cancelled, TimedOut, Rejected, Failed. Cancellation is explicit even with partial data. Already emitted observations survive collector failure. Router cancellation preserves completed component readings where available. Resource release is awaited before returning. Native calls cannot be forcibly interrupted; the timeout is cooperative, not a guarantee of process termination.

Observation origin remains Measured, Reported, Derived or Unavailable, separately from availability and evidence quality. OS timing utilization and memory arithmetic are Derived; OS MHz/storage temperature/capacity and NVIDIA intended fan RPM/event flags are Reported. Missing, denied, unsupported, nonfinite or invalid values stay null, never fabricated zero. Legitimate provider zero is retained. A Windows storage temperature zero remains reported evidence, not proof of a freezing drive.

Units include °C, V, A, W, MHz, Hz, RPM, B/s, mWh, GiB, MiB and percent. New sensor types are Indicator (reported 0/1), PcieGeneration (ordinal, no fabricated transfer rate), PcieWidth (lanes) and Level (percent). GPU power converts documented milliwatts to W; bytes convert to GiB. Unsupported hotspot/voltage is explicit. No synthetic thermal or power reading is derived from another sensor.

Monitoring includes latest current, min/max/mean, valid/missing counts, UTC first/last timestamps and bounded points. Indicator mean, if displayed, is only a mean of sampled 0/1 reports, not a diagnostic probability. Nonfinite values, invalid load percentages, invalid binary indicators and negative nonnegative-domain quantities are rejected. No universal temperature limit is applied. Explicit supported NVIDIA thermal/power event flags are informational findings with sensor references and a binary threshold, not a declaration of hardware damage. Unsupported event bits remain unavailable rather than false.

## Bounds

At most 128 hardware nodes, 128 sensors/series, 600 points/series, 2048 inventory observations and 16 capability entries are retained. Labels/reasons are control-free and limited to 256 characters; feature lists are bounded. Source identities stay session-local. NVML has its own four-device bound and Windows clocks/storage have 32/16-entry bounds.

On count/byte overflow, acquisition stops, marks Partial and emits valid JSON with an explicit truncation warning. Oldest points are omitted first, then records/metadata as necessary. Statistics may summarize points no longer included. Consumers must honor truncation, missing values and association limits. `DiagnosticJson.Serialize` independently refuses an insufficient budget and never slices invalid JSON bytes. Active/intensive/system-modifying operations remain reserved and blocked.

## D06.1 checkpoint

D06.1 Workbench aliases map system, storage and temperature to fixed shared registry inputs. Targeted requests use `storage.inspect`, `storage.smart.read` and `storage.health.analyze` with an empty wire parameter object and a separate inventory execution ID and disk handle. Workbench alone resolves the handle into the engine's `diskId` parameter. A completed result must identify the exact disk from the grant. See [the execution and authorization flow](UNIFIED_ARCHITECTURE.md).


M09 uses the existing propose_workbench_diagnostics schema. A Windows command proposal contains one advertised ID and no caller arguments. Workbench applies the same exact local review as for a manual command. The only persisted output is a reviewed typed summary. [Registered commands](../REGISTERED_WINDOWS_COMMANDS.md)
