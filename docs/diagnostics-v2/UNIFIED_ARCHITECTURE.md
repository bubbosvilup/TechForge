# Unified diagnostic architecture

## Decision

Use the existing `DiagnosticToolRegistry` and `DiagnosticEngine` for Windows target acquisition. The registry owns executable tool IDs, validation, native requirements and execution bounds. The engine owns local grants, scheduling, cancellation and result production. Both Windows shells use `WindowsDiagnosticComposition`. Creating this composition does not probe hardware. Diagnostic Center and Workbench have separate local engine instances.

Core owns the portable Hub and Workbench wire contracts. Its capability list is a compatibility surface for the operations exposed to a repair session. Mobile owns pairing, data scope, device grants and durable evidence submission. AI receives only supported operations advertised by the authorized Workbench session through the existing proposal mechanism. App owns the desktop Hub composition and Infrastructure owns SQLite. Hub and AI have no dependency on the diagnostic Windows assembly or its drivers.

| Wire ID | Windows acquisition |
| --- | --- |
| `system` | `hardware.inventory` |
| `storage` | `storage.enumerate` |
| `temperature` | `hardware.sensors.monitor` with the Standard profile, temperature filter and at most five samples over five seconds |
| `performance`, `battery`, `events`, `network`, `drivers` | Existing Workbench supplementary read-only adapters |

These aliases use fixed inputs. Workbench converts results to bounded evidence tables, and monitoring sends a summary without sample histories. Windows-reported storage health stays distinct from direct SMART. Diagnostic Center and Workbench also expose the targeted storage commands with their existing local engine grants.

## Routing and evidence

A manual selection or reviewed AI proposal goes through Workbench's permit flow and reaches the collector only after checking case, session, expiry and local approval. Monitoring additionally requires explicit review in autonomous investigations and a one-use engine grant for its fixed profile. Workbench tracks consumed permit IDs within its process. Transport retries send the pending submission without collecting again.

Hub accepts results only for the same case and device session as the grant. It records immutable observations in the existing case store, with the permit ID as the evidence key, a Workbench source marker and unverified evidence classification. The bridge records the engine execution ID and acquisition status when there is exportable evidence. No migration is required. Existing review and provider policy govern external processing.

The device session is the current remote target authority. It is an opaque pairing identity and does not attest physical machine identity. Workbench claims each permit immediately before execution. Manual claims check case, active session, expiry, archive status and replay. Investigation claims additionally enforce investigation state. Legacy submissions for earlier operation IDs remain compatible. Deploy the new Workbench with the matching Hub to use the claim endpoint.

## Selected storage

After storage enumeration has been saved in the case, select a disk in Workbench. Workbench advertises the exact selection against the latest inventory submitted by that repair session. The provider receives only operation names and descriptions. Hub resolves any AI proposal against the selection captured in the reviewed turn and checks that the advertised selection still matches. Every selected operation requires explicit local approval, including inside an autonomous investigation.

Hub checks the case, repair session, inventory execution and opaque disk handle at approval and claim. Workbench compares the returned permit with the reviewed operation and checks its own corresponding inventory before invoking the engine. A refresh renews the execution handle even when a private provider identity establishes historical continuity. Native storage paths and direct-protocol arguments never come from the provider or the wire.

`storage.inspect` collects Windows evidence, `storage.smart.read` obtains an exact one-use native engine grant, and `storage.health.analyze` interprets cached evidence. Unsupported transport and insufficient ATA privileges fall back to passive Windows inspection in Workbench with an explicit availability explanation. Existing native authorization, supported protocols and identity revalidation still apply. The result sends bounded disk, partition, volume, observation and finding rows to the same case evidence store. Case views summarize reported findings and coverage next to the expandable source result.

Revocation rejects a new claim and subsequent submission. Once a local read has been claimed, a server cannot guarantee instant interruption across a disconnected link. Local cancellation and the engine's time limits apply, and a result from a revoked session cannot be attached to a different case.

## Extension points

New transport operations need validation on both sides. A future sequence can compose registered operations using their bounds, target and explicit prerequisites. See [component identity](COMPONENT_IDENTITY.md) and [workflow architecture](WORKFLOW_ARCHITECTURE.md).

## D06.2

D06.2 shares the WPF component topology and presentation across the standalone and connected hosts. The selected storage command still crosses the D06.1 permit and native identity boundaries. See [Diagram First](DIAGRAM_FIRST.md).


D06.4 composes existing registry operations and repair permits in a shared deterministic coordinator. See [Diagnostic Sequence Engine](DIAGNOSTIC_SEQUENCE_ENGINE.md).


M09 adds three versioned Windows diagnostic commands to the existing repair registry and permit path. Native dispatch is Workbench-only. [Command Execution Engine](../COMMAND_EXECUTION_ENGINE.md)


M09.1 adds a Core durable workflow coordinator and an atomic local journal in Workbench. Existing Hub repair permits and evidence persistence remain authoritative. [Workflow Engine](../WORKFLOW_ENGINE.md)


The M09.2 preparation catalogue composes registered diagnostics and durable manual checkpoints without a second execution registry or installer runner. [New PC preparation](../NEW_PC_PREPARATION.md)

## M09.3 notebook optimization

Workbench shares the durable notebook plan, receipt model and aggregate diagnostic contract. Windows collection reuses the bounded WMI source. See [Notebook optimization](../NOTEBOOK_OPTIMIZATION.md).
