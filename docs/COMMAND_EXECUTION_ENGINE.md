# M09 Controlled Command Execution Engine

Workbench can run three fixed Windows diagnostic commands from **Diagnostica locale**. Select one operation, review the exact executable, arguments, working directory, target repair session, privilege, effects and timeout, then approve. The operator can perform this without an AI provider. AI proposals use the same local review and Hub permit path. The Hub cannot launch these processes.

## Execution and authorization

Core's existing DiagnosticRegistry owns capability IDs, version 1 and immutable executable/argument definitions. Parameters must be an empty JSON object. The Hub allows a single command per approval, checks the active repair case/session and advertised capability, and requires a one-use claim. Workbench rejects mismatched permits and enforces local expiry, cancellation and replay checks before dispatch. The device session identifies the authorized target context. It does not attest physical machine identity or authenticate evidence produced by a customer-controlled endpoint.

Workbench offers production execution only on x64 Windows with an already elevated Workbench process. It passes a fixed argument list directly to DISM or SFC in the operating system's native system directory. The working directory is that same directory. Shell interpretation, PATH fallback, caller-provided executable paths and automatic elevation are unavailable. The executable and system directory may not themselves be reparse points. Production relies on Windows protection of its system directory and binaries. An already compromised elevated target is not a trusted attestation environment.

Existing Workbench busy and sequence guards serialize diagnostics within the running Workbench. A command only starts after the existing exact-review permit is claimed. The optional Workbench sequence step is DISM CheckHealth and receives separate consent. Diagnostic Center and Hub do not host the command runner. No repair is appended to the sequence.

## Output and uncertainty

The injected process interface separates observation from native startup. The native implementation redirects both streams. Tests use synthetic process handles and never start the native runner. It captures the first 4,096 characters per stream and drains excess data without retaining it. Workbench shows bounded stream snapshots with indeterminate progress and elapsed duration. The final review shows the exit code, outcome, and clipping or interruption state. Parsing recognizes a small exact-line allowlist for English and Italian output. Unknown localization, decoding differences, nonzero exit, stderr content or truncation can leave semantic interpretation unknown. Zero exit does not establish system-wide integrity or verify a repair.

Cancellation or timeout attempts to terminate the process tree and waits briefly for the directly launched process. Confirmed exit does not prove that Windows servicing or every descendant stopped. Native cancellation is cooperative at the OS/process boundary. Workbench blocks further Windows commands for the remainder of the current application instance when termination was attempted. It never retries automatically. A revoked or disconnected session cannot authorize another start or a result submission. Workbench can only request local interruption when it observes disconnect or revocation.

## Evidence and privacy

Stdout and stderr are untrusted local text. Workbench previews both streams for the technician. After explicit result review it can save only a structured summary containing exit code, interpretation, clipping and termination state. The Hub rejects free-form output tables for these operations. The existing diagnostic envelope retains the operation ID/version, case, repair session, permit/execution reference, timestamps, reported privilege and terminal state. Hub stores it under the permit ID as unverified Workbench evidence. Retry sends the same reviewed summary, without rerunning the command. No storage migration or raw-output upload is required. Existing outgoing AI evidence review and redaction remain in effect. Review can be declined, which leaves no command summary in the case and can require the operator to resolve an investigation awaiting results.

## Limits and next milestone

Custom command review is a local draft screen. It has no executable routing, Hub payload, AI tool or workflow registration. Repair definitions are metadata only. M09 does not implement CHKDSK, PowerShell, CMD, battery reports, update readiness or reboot actions. Additional candidates need a documented command contract and appropriate target, privilege, report-file or volume safeguards. No changes were made to provider pricing or authentication.

M09.1 can reuse typed operations and actor consent boundaries. A future durable workflow needs declared checkpoint and postcondition behavior, idempotency, operator decisions, restart eligibility and before/after verification. This process runner does not provide durable resume or justify retrying an uncertain operation.

## Physical acceptance

On a separately authorized x64 Windows repair target, pair to the matching Hub and verify the prerequisite on a standard user launch. Verify visibility and review from an operator-approved elevated Workbench. Start with CheckHealth. Compare exact arguments, logs, output encoding, exit behavior and case evidence against an independently authorized procedure. Repeat for ScanHealth and VerifyOnly only under an appropriate lab maintenance window. Exercise declined, expired and revoked approvals, a second repair case and device session, cancellation and loss of connection. Verify unknown outcomes, no command replay, result review and subsequent outgoing AI review. Check keyboard operation and DPI on the actual target. No physical command acceptance was performed in development.

See [synthetic previews](diagnostics-v2/command-previews) and the [verification record](diagnostics-v2/VERIFICATION.md#m09-controlled-command-execution-engine).


M09.2 continues to reuse inventory and CheckHealth on the existing permit path. Update, application, browser and reboot actions have no production command transport. [New PC preparation](NEW_PC_PREPARATION.md)

## M09.3 notebook optimization

M09.3 reuses exact local approval and existing dispatch. Its typed manual stages have no process-launch adapter. See [Notebook support matrix](NOTEBOOK_OPTIMIZATION.md).
