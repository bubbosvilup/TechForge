# D06.4 Diagnostic Sequence Engine

**Analizza componenti** previews the default plan from the shared schematic in Diagnostic Center and Workbench. Accepting the preview begins a local, deterministic run. The same planner and coordinator run in both hosts. AI connectivity is unnecessary.

## Planning and execution

Planning is an in-memory operation. It grants no permissions and calls no collectors. The first stage uses a fresh hardware and storage inventory so the run owns the current inventory handles. Once storage enumeration returns, the coordinator expands the plan deterministically, in model-label and opaque-handle order, for up to 32 disks. The progress denominator changes once when the disk steps are known.

| Step | Diagnostic Center | Workbench |
| --- | --- | --- |
| Identify machine | `hardware.inventory` | `system` |
| Enumerate disks | `storage.enumerate` | `storage` |
| Windows counters per disk | `storage.inspect` | `storage.inspect` |
| Direct protocol per eligible disk | `storage.smart.read` | `storage.smart.read` |
| Interpret cached per-disk evidence | `storage.health.analyze` | `storage.health.analyze` |
| Temperatures | `hardware.sensors.monitor`, Standard, at most five samples in five seconds | `temperature`, existing Standard permit and identical limits |

The sequence reuses existing Windows inspection. It does not add other supplementary Workbench inspection tasks to the default plan. No benchmark, load generator, repair, shell, elevation or new collector is registered. RAM or VRAM integrity, CPU/GPU stability, unsupported motherboard or PSU telemetry, and expanded battery diagnostics remain outside coverage.

## State, safety and authorization

The coordinator owns an execution ID, definition version, immutable target/case/session binding, step ordering, limits and a timestamped log. Hosts translate typed sequence operations into existing registry operations and fixed parameters. Planning never obtains a grant. SMART and thermal monitoring in Center require separate local confirmation. Workbench confirms each exact operation, advertises a fresh bound handle for targeted steps, and uses the existing approval, claim, execution and evidence mechanism. An active AI investigation and a Workbench sequence cannot share that mechanism concurrently. AI proposals continue through their existing path.

Before a targeted step, the host rechecks the inventory snapshot and opaque handle. Ambiguous or stale handles are skipped. The native storage collector additionally revalidates the target according to its existing contract. Inspection is a prerequisite for direct reads and cached interpretation. A current or retained critical storage finding stops direct acquisition on that disk. Independent passive operations may continue. Unsupported transports or missing privilege stay unavailable or partial under the adapter's existing rules. The default sequence does not apply device temperature thresholds.

The run executes serially, with a ten-minute local limit and a shorter Workbench deadline when dictated by the repair session. Pausing waits for the current operation to return and prevents the next step from starting. Resume checks context and identity before continuing. Cancellation signals cooperative providers and prevents further dispatch. Workbench also stops on disconnect, expiry or uncertain evidence synchronization. A previously claimed native operation can take until its cooperative boundary to stop. The Hub cannot guarantee immediate interruption across a disconnected link. A stopped sequence is never restarted automatically.

## Diagram and evidence

The schematic keeps its selection. A separate blue execution annotation identifies an active targeted step and does not change the health dimension. The workspace shows the current operation, recorded versus planned count, and an expandable log with observations, timestamps, outcomes, and references. The default run is reported as incomplete coverage even if each applicable acquisition finishes, because the plan is not a full integrity test.

Center keeps the run and its execution references in memory. Workbench persists bounded operation evidence through the existing Hub submission path, keyed by permit ID and classified as unverified. A technician can review and save a bounded sequence summary in the same case using the execution ID as the existing message submission key. The summary references the operation evidence IDs. It has no raw acquisition payload and cannot be saved from an unrelated case/session. No schema migration was added.

## Physical acceptance

On a separately authorized target, preview and start the sequence, select another component during a read, pause between operations and resume with the same inventory. Check that replacement or ambiguous disks do not acquire a valid targeted step. Confirm the existing SMART transport and privilege gates and verify that critical disk findings remain visible while an independent step runs. Verify cancellation, remote revocation, session expiry, reconnect behavior, repeated summary delivery, and the five-second temperature limit. Test keyboard navigation and real Windows DPI. Synthetic fixtures establish presentation and routing behavior only.

## Future integration

A later Command Execution Engine can supply a typed, registered operation with declared risk, bounds, exact approval, and verification. Workflow definitions can add preconditions and postconditions, typed branching, idempotency, operator decisions, durable checkpoints and reboot eligibility as their execution contracts mature. New-PC preparation and notebook optimization should use explicit before/after verification. This checkpoint provides only an in-process read-oriented sequence and does not implement M09 or reboot recovery.

See [synthetic previews](sequence-previews) and the [D06.4 verification record](VERIFICATION.md#d064-diagnostic-sequence-engine).


M09 adds an optional, individually reviewed Workbench CheckHealth step. It uses the same repair permit as manual and AI-proposed dispatch. No repair operation enters the plan. [Command Execution Engine](../COMMAND_EXECUTION_ENGINE.md)
