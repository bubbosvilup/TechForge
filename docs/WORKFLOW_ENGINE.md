# M09.1 Persistent Workflow Engine

**Procedure** in the Workbench diagram opens the catalogue for the connected case. The first procedure, **Verifica preliminare Windows**, previews an operator confirmation, hardware inventory, Windows storage status and DISM CheckHealth. DISM ScanHealth and SFC VerifyOnly can be included as optional steps. Planning only reads a versioned definition and typed Boolean options. The operator can perform the procedure without AI.

## Integration and authorization

Core owns the platform-neutral definition, checkpoint and transition rules. Workbench dispatches the same registered diagnostic selections, honors the existing exact local review, and claims the existing Hub permit before recording a durable start intent. It starts the existing collector or M09 runner only after that write succeeds. Case, target, Hub authority, definition fingerprint, exact operation and current repair session are checked. No Hub cookie, CSRF value, password, command arguments or reusable grant is stored in the checkpoint.

The operator may reconnect with a newly approved session for the same case and Hub authority on the same local Windows target. New work requires new approval. Evidence from a previous session is retained as historical, unverified Workbench evidence. No component-specific operation ships in this workflow catalogue. The Windows storage stage uses the existing inventory and Windows-reported health. Current critical storage findings block Windows command dispatch. It does not interpret missing hardware evidence as good health.

Diagnostic Sequence Engine remains the short-lived diagram coordinator. DurableWorkflow is a separate, platform-neutral state machine that coordinates the same operation path and stores recovery state. Workbench guards serial operation dispatch and gives active procedures priority over conflicting UI actions. A local file lease prevents multiple procedure windows in separate Workbench instances from opening journals concurrently. Manual tools in a separate Workbench process and arbitrary Windows maintenance are outside that lease.

## Persistence and crash boundaries

Workbench stores journals in LocalAppData/TechForge/Workbench/Workflows. Its opaque target marker is protected by Windows DPAPI for the local machine and current user. This separates normal installs and user profiles, but is not physical attestation against privileged tampering or cloned Windows installations. Moving Windows profiles or losing DPAPI access can prevent recovery. A connected case must also match the stored Hub authority and case GUID. No local SQLite or existing Hub schema migration is necessary.

The checkpoint contains the run GUID, definition ID/version/fingerprint, validated options, target and case scope, optimistic revision, position, state, timestamped receipts and pending intent or reboot marker. One journal per local target, Hub authority and case is retained, including after terminal completion. M09.1 does not provide in-app journal deletion or multiple retained runs for the same case. Journals store opaque references and bounded descriptive states, without process output. Case evidence stays in Hub. The technician can review a bounded status/summary note for Hub. The note uses the existing case message route with a stable submission key for its workflow revision.

A checkpoint write takes an exclusive short lock, validates the previous revision, flushes a generated temporary file in the same directory, and atomically renames it over the previous checkpoint. A stale writer fails without rerunning anything. A leftover temporary draft is never treated as authoritative. This provides process-crash consistency within normal local filesystem semantics. Sudden power loss, filesystem corruption and disk failure remain outside the durability guarantee.

| Last durable boundary | Reopened behavior |
| --- | --- |
| Planned, waiting for operator or ready | Display the next eligible action without launching it. |
| Waiting for authorization, with no intent | Reopen paused and require an explicit resume and fresh approval. |
| Start intent recorded, result unconfirmed | Mark outcome unknown. No retry. Technician can review and close with incomplete coverage. |
| Result checkpoint written | Keep the old evidence and position. A repeated evidence ID does not advance twice. |
| Paused | Revalidate target, authority and case before resuming. |
| Terminal | Retain summary, receipts and limitations. |

Pause waits for the current permitted operation and takes effect at its checkpoint. Stop asks the current operation to cancel cooperatively. Losing the connection cannot produce offline authorization. A result persisted in Hub after a crash can still leave the local run marked unknown. This release intentionally does not auto-reconcile or replay that operation. Required unavailable or failed steps end with incomplete coverage. Optional steps may be explicitly skipped or marked unavailable. Commands with unknown semantics carry incomplete coverage. Trusted definitions contain no general-purpose expressions, and no dispatched operation is retried automatically.

## Acceptance

On an authorized target, pair an elevated Workbench to the matching Hub, review a plan and run the harmless registered diagnostic scope only. Close and reopen before a claim, after a durable result, and during a synthetic unknown result. Confirm that completed steps retain their references, ambiguous work needs review, and new work requires fresh approval. Repeat with a different case, Hub authority, profile and repair session. Verify reviewed summary delivery, duplicate delivery, cancellation and keyboard/DPI behavior. Observe the platform's native command behavior under the separate M09 acceptance procedure.

The development milestone uses fake reboot services, isolated journals, loopback Hub tests and synthetic WPF rendering. Production reboot and native execution acceptance remain pending.

See [synthetic workflow previews](diagnostics-v2/workflow-previews) and [verification](diagnostics-v2/VERIFICATION.md#m091-persistent-workflow-engine).


M09.2 retains one current journal per scope and archives explicitly replaced, resolved terminal journals. See [New PC preparation](NEW_PC_PREPARATION.md).

## M09.3 notebook optimization

M09.3 uses the same durable engine for notebook optimization. The journal stores scoped typed baseline receipts and manual evidence and retains unknown outcomes after interruption. See [Notebook optimization](NOTEBOOK_OPTIMIZATION.md).
