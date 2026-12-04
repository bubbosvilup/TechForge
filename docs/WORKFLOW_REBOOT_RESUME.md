# M09.1 Workflow reboot and resume

The registered Windows preflight has no reboot step. Reboot recovery exists in a test-only definition and is driven by injected environment-marker and temporary-registration contracts. Production registers neither service.

An explicitly invoked synthetic reboot checkpoint records the previous environment marker, execution, target, case and one-hour expiry before asking the injected registrar to prepare an execution-only reference. A same-environment check leaves the run waiting. A changed environment, matching scope and unexpired checkpoint allow the registrar to remove its temporary entry and the engine to enter WaitingResume. An operator must then resume and obtain a fresh permit for the next registered operation. Expiry closes coverage incomplete and requests cleanup. Cancellation also removes the synthetic registration. The marker is not a permission grant.

Production activation would require a separately authorized reboot operation, a trustworthy Windows boot boundary provider, an explicitly approved registration restricted to the installed signed executable and one workflow execution ID, bounded expiration/retry behavior, cleanup after completion or cancellation, and a manual recovery path. It must not store passwords, modify login, bypass UAC, execute arbitrary payloads, or persist general-purpose startup behavior. It also needs physical testing on a separate authorized target across reboot, identity changes, expiry, cancellation and registration cleanup. M09.1 creates no scheduled task, does not initiate a reboot and does not automatically resume Windows.


M09.2 adds manual pending-reboot checkpoints to PC preparation. Unknown or pending reboot status pauses the procedure until the technician rechecks it. The M09.1 registrar and reboot boundary are still synthetic only. [New PC preparation](NEW_PC_PREPARATION.md)

## M09.3 notebook optimization

Notebook optimization pauses for pending or unverified reboot before final measurement. Recovery remains synthetic-only for reboot and automatic production resume is unavailable.
