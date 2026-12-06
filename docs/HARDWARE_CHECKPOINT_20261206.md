# Hardware verification checkpoint — 6 December 2026

This is an intermediate development checkpoint. The owner authorized committing the accumulated workspace, public catalogue and diagnostic work to `main`, pushing it and retaining one branch. Earlier checkpoint branch/test statements remain historical. D06.1 is not recreated, and no integration branch or new implementation milestone is introduced.

## Delivered capabilities

- Configurable RAM suites with 18/146 operations per pass, up to 32 passes, explicit memory budget, virtual or nonpaged AWE backend and optional retention. OS availability/reserve, exact-plan approval and incomplete coverage remain explicit.
- Configurable parallel CPU checks against known SHA-256, integer, FP64 matrix and SIMD results.
- Disposable application-owned Windows worker, bounded strict progress protocol, cancellation/deadline handling and awaited process exit before ownership is released. The worker shares algorithm source and depends only on Core, without the sensor/driver SDK dependency graph.
- Continuous sensors alongside one RAM/CPU suite, independent stop controls and usable case chat; incompatible local procedures remain blocked.
- Sampled Windows MemoryDiagnostics/WHEA metadata and scoped case summaries that show counts, mismatches and incomplete/unverified status without asserting hardware health.
- Previously completed three-pane Workbench, same-Hub phone chat/photo presentation, public manufacturer/document retrieval, two reviewed simplified geometry profiles and 7,135 public reference records.

Detailed operation, native API sources and acceptance boundaries: [hardware verification](HARDWARE_VERIFICATION.md). Catalogue coverage and retrieval: [device catalogue](DEVICE_REFERENCE_CATALOG.md).

## Verification

| Check | Result |
| --- | --- |
| Normal restore, NuGet auditing enabled | Succeeded |
| Complete solution Release build | Zero warnings/errors |
| Focused diagnostics Release build | Zero warnings/errors; Core and Worker included explicitly |
| Core tests | 247/247 |
| Diagnostics tests | 285/285 |
| Actual Workbench WPF integration suite | 1/1 |
| Unique .NET total | **533/533, zero skipped** |
| Offline Python catalogue-tool checks | 5/5, separate from .NET total |

Tests cover strict plans/worker frames, duplicate and coerced fields, exact budget/backend grants, one-use claims, foreign session denial, changed advertisement, forged completion coverage, cancelled evidence persistence/idempotency and first CPU mismatch visibility. Synthetic regions exercise all pattern families, address aliasing, March directions, relative mismatch offsets, retention decay, successful retention and cancellation. The Workbench bridge awaits cleanup and retains partial evidence on permit expiry. WPF tests open the real configuration windows, preserve invalid entries, exercise focus/compact resizing and verify monitoring/load/chat action gates.

Tiny real owned-worker probes exercise 16 MiB virtual RAM, one CPU worker for one second and cancellation. The self-contained published worker also completed the virtual RAM and CPU probes with DOTNET_ROOT removed. AWE on this development account returned `Unavailable / LockMemoryPrivilegeUnavailable`, with no fallback; successful AWE allocation is not claimed. No all-RAM or prolonged CPU stress, native Windows repair command, real customer-data collection or paid/live inference was run.

The actual published Workbench also started disconnected, selected Checks using Alt+V and closed without pairing, acquisition or inference. Configuration-dialog contrast was visually reviewed against synthetic captures. This is supplementary UI verification, not physical lab acceptance.

## Distribution

The final local delivery is `artifacts/checkpoint-20261206-hardware`: self-contained Windows x64 Hub and Workbench-USB, its required DiagnosticWorker folder, public SQLite/JSONL catalogue, coverage JSON, documentation and SHA-256 manifest. Copy the entire Workbench-USB folder. `tools/Publish-Checkpoint.ps1` provides the repeatable sequential packaging path and rejects nonempty destinations.

The original manufacturer PDFs and research HTML, temporary SDK/dependencies, build outputs, runtime databases and case data remain outside source control. Public factual reference records, original vector profiles, source, tests, documentation and labelled synthetic previews are retained. The existing PdfPig dependency's pinned upstream LICENSE/NOTICES are preserved and packaged; no TechForge license or account registration is created.

## Repository review and remaining limitations

Source paths were checked for credentials, certificates, customer data, hardware exports, databases and generated binaries. No such files were selected. The targeted token scan found one pre-existing nonfunctional `sk-test-` redaction fixture; its value was suppressed during review. Whitespace checks pass. Local/remote hashes and clean single-branch status are verified after the commit rather than inferred from a successful build.

This does not implement every possible non-destructive test. Full Windows-owned RAM requires separately approved offline testing; GPU/VRAM, full storage-surface testing, ECC injection, cache bypass, automated reboot/scheduling and fault localization remain unavailable. Successful AWE allocation, worker crash/parent exit under load, long-duration/thermal behavior, real repaired-PC diagnostics, physical mixed-DPI/keyboard acceptance and phone/LAN TLS/camera behavior still require lab acceptance. There is no automatic thermal cutoff. Unsent results are not a durable offline queue; confirm Hub persistence before disconnecting. A machine power loss cannot supply a final result. The public model catalogue is incomplete and contains only two reviewed simplified layout profiles.
