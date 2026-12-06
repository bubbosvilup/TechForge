# Non-destructive hardware verification

This checkpoint adds actual configurable RAM and CPU operations to the portable Workbench, not only automated application tests. All results remain unverified machine observations attached to the original case/session. Zero mismatches is a limited-scope result, never a healthy-hardware or successful-repair classification.

## Available operations

| Operation | Actual scope | Important exclusions |
| --- | --- | --- |
| Quick process memory | 64 MiB, two passes, eight patterns | Not all physical RAM or DIMM localization |
| Configured memory suite | 16 MiB–1 TiB requested; 1–32 passes; 1–28,800 second deadline; current availability and OS reserve checked again before allocation | No kernel, firmware-reserved or other-process memory; no silent budget reduction |
| Virtual backend | Windows grants a private committed buffer; separate full-region fill/readback sweeps | Windows may page it; allocated bytes are not unique physical-RAM coverage |
| PhysicalPages backend | AWE pages allocated by Windows and held nonpaged for this worker | Requires already assigned SeLockMemoryPrivilege; no driver, policy change, elevation or virtual fallback |
| CPU suite | 1–256 configured workers, known SHA-256, integer, FP64 matrix and SIMD results until the approved duration | Not exhaustive instruction, GPU, VRAM, PSU or cooling validation |
| Memory/WHEA metadata | Up to 24 sampled Windows event records from the preceding 60 days; event/source/time/record/type only | Not full event bodies, a total count, a new offline test or automatic diagnosis |

The OS reserve is the larger of 512 MiB and ten percent of total physical memory; AWE page-number metadata must also fit. The button for all available test memory still retains that reserve. If availability changes, allocation fails explicitly rather than quietly testing less memory. The worker also stops if its periodic checks observe available physical memory below 256 MiB. This is not a guarantee against pressure or instability elsewhere in the system.

Standard memory mode performs 18 complete readback operations per pass: eight solid/checkerboard patterns, address/inverse, deterministic pseudo-random/inverse, then a six-operation March sequence (initial zero sweep, ascending read-zero/write-one, ascending read-one/write-zero, descending read-zero/write-one, descending read-one/write-zero, final zero read). Extended adds 64 walking-one and 64 walking-zero operations, for 146 per pass. The implementation uses bounded windows and 64-bit relative offsets, including regions larger than 2 GiB.

Optional final retention waits 1–600 seconds, then compares the last pattern over the entire approved region again. Retention must be shorter than the total deadline. It is not a calibrated DRAM refresh, temperature or row-hammer test. The first mismatch stops the suite and reports a relative buffer offset; neither that offset nor firmware DIMM numbering identifies a faulty physical module. CPU-cache bypass, individual DRAM-cell/row, ECC-injection and complete memory-controller coverage are not established. Compared bytes count repeated comparisons and must not be interpreted as distinct physical memory capacity.

## Approval, execution and evidence

The configuration dialog shows the budget, passes, backend, pattern family and deadlines. Confirmation is followed by the exact-plan local review and Hub authorization. A technician draft is saved before the approved resource run. Parameters are strict typed JSON: unknown, missing, duplicate and coerced fields are rejected. A permit/grant cannot be reused with another budget/backend; claims are single-use, case/session bound and checked against the advertised plan. These resource suites are excluded from AI proposals and investigations. Phone chat/photo sessions cannot execute diagnostics.

The worker compiles the shared verified algorithms with Core and has no sensor/driver SDK dependency. Only the app-local `DiagnosticWorker/TechForge.Diagnostics.Worker.exe` and its fixed protocol argument are launched. The process waits for input until the host assigns its unnamed Windows job. The job terminates its workers when the parent closes. This is ownership of trusted application code, not a sandbox for downloaded executables. No arbitrary path/command, remote shell, installed service, persistent agent or startup entry is introduced.

The worker receives one bounded request and returns bounded typed progress with a per-execution GUID. Host validation checks nonce, fields, monotonic counters, limits and complete-plan coverage. Cancellation requests cooperative stop, then terminates a stuck owned process after a grace period. Execution ownership is retained until process exit; Windows then reclaims private/AWE pages even after a crash. AWE privileges are enabled only inside the worker and restored before further work. Partial allocation is rejected and cleanup is attempted before exit.

Continuous monitoring can coexist with one configured RAM/CPU suite using independent collectors and approvals. Chat remains usable. Other local procedures and diagnostic acquisition are blocked during the load. Stop verification affects the suite; Stop monitoring affects collection; the case-wide cancellation control stops both. Monitoring has no automatic overtemperature shutdown: sensors may be unavailable, stale or incomplete. Hardware protections and technician supervision remain necessary on unstable machines.

Terminal evidence includes requested/allocated/compared bytes, completed passes/operations, mismatch count, optional relative mismatch offset, backend/nonpaged flag, availability reason and confirmed worker exit. No memory contents, PFNs, customer files or process address ranges are sent to Hub. Cancellation, deadline, unavailable and failed states stay distinct. Case summaries preserve scope and incomplete coverage. Disconnect/close requests stop locally, but unsent results are not a durable offline queue; verify Hub persistence before disconnecting. A machine power loss cannot produce a final worker result.

## Verification and lab acceptance

Automated checks use isolated roots, synthetic memory/fault models and mocked inference. Tiny integration probes run a real owned worker with 16 MiB of virtual memory, a one-second single-worker CPU test and cancellation. They establish execution/cleanup behavior on this development host, not full RAM, AWE or faulted-hardware acceptance. Synthetic tests cover address aliasing, March directions, walking bits, first mismatch, retention/decay, strict transport, exact approval, partial evidence and actual loopback Hub rejection/persistence. WPF tests open the real configuration dialogs, preserve invalid input, exercise keyboard focus and compact resizing, and verify monitoring/load/chat action gates without a live device.

Before relying on a repaired PC: use a disposable authorized lab case; start with a small virtual budget and one CPU worker; check live progress, independent monitoring and stop controls; confirm persisted evidence on Hub. Then check larger budgets and cancellation, deadline, worker crash/parent exit, session expiry/revocation and case archival. On a lab account with an already assigned memory-lock privilege, verify AWE allocation/nonpaged reporting and return of resources. Also verify the explicit unavailable result on an account without it. Do not assign privileges automatically or treat a mocked backend as that acceptance.

Full Windows-owned RAM coverage requires a separately approved offline/boot test. Automated reboot/scheduling, destructive patterns against physical disks, full storage-surface scans, GPU/VRAM stress and automatic fault localization are not implemented here. Existing SMART, storage inspection, battery, sensors, drivers and allowlisted Windows diagnostic commands retain their existing scope; RAM/CPU checks do not expand those permissions.

Build the complete solution and run its tests once; diagnostic tests are a subset of it. `tools/Publish-Checkpoint.ps1` produces sequential self-contained Windows x64 Hub/USB publications, checks for the packaged worker, exports the public catalogue and creates a SHA-256 manifest. It requires a new or empty output directory and never starts the apps/listener. Copy the entire USB folder, including its worker and licensing notices.

## Native API references

- [Address Windowing Extensions](https://learn.microsoft.com/en-us/windows/win32/memory/address-windowing-extensions)
- [AllocateUserPhysicalPages: privilege, returned count and PFN ownership](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-allocateuserphysicalpages)
- [MapUserPhysicalPages](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-mapuserphysicalpages)
- [FreeUserPhysicalPages: partial release and separate reservation](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-freeuserphysicalpages)
- [AdjustTokenPrivileges: existing rights, previous state and ERROR_NOT_ALL_ASSIGNED](https://learn.microsoft.com/en-us/windows/win32/api/securitybaseapi/nf-securitybaseapi-adjusttokenprivileges)
- [Windows job objects and process lifetime](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)
