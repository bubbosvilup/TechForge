# D04 benchmark safety boundary

Production execution is fail-closed. A separate binary EULA review and native file/volume identity implementation are outstanding. Nothing here authorizes running DiskSpd, collecting actual hardware or preparing large files during development.

## Shared execution and grants

Five tools live in the existing registry. Plan/compare are passive. Sequential/random/run are resource intensive, accepted by `DiagnosticEngine` only for the sealed built-in `BenchmarkTool` class. Other intensive/custom tools remain denied. Every benchmark consumes an engine-local, exact-tool/parameter-bound, two-minute, single-use grant. JSON cannot grant approval. Direction, target UUID, workload set, profile, size, repetitions, duration, preparation and unknown-health flags are covered by the binding. The same nonqueuing engine semaphore prevents competing diagnostic executions. No remote endpoint or AI provider was added.

Read workloads still need explicit preparation-write permission; that permission is separate from selecting read. Allowing unknown/incomplete health cannot override a critical/preservation finding. The proposed scope is visible before local confirmation. Failed/startup/partial sessions are never silently retried or transported through another backend.

## Native file activation requirements

The current `BenchmarkFileOwnership` implements generated-name/identity bookkeeping over an injected file-access contract. Its tests use in-memory fixtures only. **It does not itself enforce Windows CREATE_NEW, ACLs, volume pinning or reparse race resistance. No concrete production file-access implementation is registered.**

Before enabling one, require all of:

- Resolve only an opaque D03 catalog volume with an unambiguous current physical association. Revalidate immutable Windows volume identity and physical topology, not a drive letter, on every boundary. Deny network, virtual/unsupported/spanned/ambiguous targets.
- Generate a new session directory and `techforge-benchmark-<GUID>.dat` internally. Pin volume and parent identities; deny reparse ancestors, traversal, junctions and unexpected substitutions before and across process access. Existing customer paths/raw devices never enter this contract.
- Use exclusive creation (`CREATE_NEW`), bounded cancellable full preparation and stable native file identity handles, rather than a path check followed by a racy reopen. Check enough free space and preserve 2 GiB reserve. A simple managed `CreateNew` plus later `File.Delete(path)` is insufficient.
- Prove process-open and cleanup cannot follow a substituted/reparse target. Cleanup must delete the exact owned native identity, never an arbitrary path or recursive directory. If identity cannot be proved, retain and report the abandoned file for deliberate recovery.
- On cancellation/preparation failure retain ownership evidence for genuinely created files, await every owned process before closing its lease, then attempt only identity-proved cleanup. Unknown/unidentified files and directories are never removed.

The inactive direct process adapter requests whole-tree termination through .NET Windows APIs; it is not a validated Windows job-object containment solution. Descendant races, hostile filesystem mutation, executable parent replacement and native removal behavior must be assessed before activation. The resolver's hash/PE/share checks are additional defense, not proof of race-free deployment.

## Preflight, monitoring and stopping

Injected hosts must provide fresh (at most 30 seconds old) identity, free bytes, NTFS/ReFS/local topology, health/degradation evidence and source-tagged timestamped temperature observations. The orchestration validates before preparation and before/after each repetition, and polls compatible host observations every second during an outstanding workload. It never opens blocked LHM/driver backends or implicitly approves direct SMART/sensor access. A future host must reuse authorized D03/D02 adapters within the same operation scope, without a second engine execution or silent access expansion.

No device-specific temperature limit is supplied in production. A host-supplied limit is considered only when explicitly validated for the identical device and accompanied by its source; reaching it cancels locally. There is no universal thermal fault threshold and a hot sample does not imply throttling. Identity loss, insufficient reserve or new preservation findings also stop deterministically. Missing telemetry is a limitation, never a zero value. No system resource counters are implemented in this adapter; results say so.

## Process/XML limits

No shell, arbitrary arguments, PATH search, arbitrary executable or XML input. Each generated command runs one workload on one owned file. XML stdout is bounded at 1,048,576 characters and stderr at 16,384; strict XML has DTD prohibited, null resolver and bounded expansion. Process exits with nonzero code or stderr diagnostics are rejected conservatively. Supervision observes reader failures, cancels and waits for termination; cancellation has no instantaneous-I/O guarantee. Full native process containment is pending owner acceptance. Session deadline remains 300 seconds and UI close awaits active operation disposal.

## Development evidence and exclusions

Only managed fixtures, synthetic XML, mock file identities and mock processes were exercised. Tests did not execute downloaded DiskSpd or create benchmark-sized files. Binary bytes were read from a downloaded archive for hashing only. No raw writes, self-tests, secure erase, formatting, partitions, firmware, repair, driver/service installation, privilege escalation, cloud transmission or external inference is present. Original D01–D03 evidence and data boundaries remain intact.
