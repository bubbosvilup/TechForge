# Laboratory workflow architecture

Compose registered operations with explicit target and component boundaries. Each step needs prerequisites, availability, cancellation, a result reference, and conditions for advancing or stopping. Keep unsupported, skipped, failed, cancelled and completed distinct. Inventory does not authorize an active test. Diagnostic scopes can run without an AI provider.

Future configuration and repair operations should add typed inputs, declared side effects and verification conditions. Install, repair and reboot steps will need additional lifecycle contracts covering exact consent, privilege, durable checkpoints, reversibility where applicable and safe resume. Never retry a step with an uncertain side effect automatically.

For preparation of a sold computer, plan readiness checks, Windows and driver updates, authorized reboot and resume, browser and PDF reader installation, approved office-suite selection and final verification. For notebook optimization, plan health checks, a bounded baseline, Windows and filesystem integrity checks, reviewed cleanup and startup changes, supported storage optimization and before/after verification.

Future command-backed operations should register the executable, validated arguments, timeout, side effects and verification. Dynamically produced commands require separate exact-operation review. This milestone adds no command runner or workflow engine.


The D06.4 coordinator is the in-process starting point for the read-oriented diagnostic portion of a future procedure. Durable checkpoints, rebound authorization, reboot recovery and idempotent mutation require separate contracts. [Diagnostic Sequence Engine](DIAGNOSTIC_SEQUENCE_ENGINE.md#future-integration)


M09 supplies fixed registered Windows diagnostics and exact local review. Durable workflow recovery, mutation verification and reboot semantics remain separate. [Command Execution Engine](../COMMAND_EXECUTION_ENGINE.md)


M09.1 implements the first persisted Workbench workflow and a test-only reboot boundary. Native update, installation, repair and reboot activation remain separate milestones. [Workflow Engine](../WORKFLOW_ENGINE.md)

## M09.3 notebook optimization

M09.3 adds deterministic notebook options, manual reviews and typed before/after receipts to the shared workflow. See [Performance snapshots](../PERFORMANCE_BASELINE.md).
