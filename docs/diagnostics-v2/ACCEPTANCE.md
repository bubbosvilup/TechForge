# D02 build and staged acceptance

## D04 staged acceptance

The current build cannot run native benchmarks, even with a copied DiskSpd binary. See [STORAGE_BENCHMARK.md](STORAGE_BENCHMARK.md) and [BENCHMARK_SAFETY.md](BENCHMARK_SAFETY.md). Do not treat successful fixture tests as owner acceptance or enable the shipping gate just to test the page.

1. Idle UI only: open Benchmark, verify empty results and explicit backend-unavailable reason, Tab order, resizing to 880×640 and physical DPI scales. Change profile/workload/direction: nothing starts. No collector/benchmark is authorized by this stage.
2. Separately authorize D03 metadata enumeration on the owner's personal machine, then refresh the cached Benchmark volume selector. Check only unambiguous supported candidates appear, model/Windows health remain reported observations, metadata-only Plan creates no files/processes, and re-enumeration expires IDs.
3. Before any live benchmark, finish binary EULA/deployment eligibility and implement/validate native identity leases, cancellation containment and abandoned-file recovery. There is no runtime switch around these gates.
4. With separate owner permission naming a disposable target and exact limits, perform one Rapido read with preparation consent, then separately approved write. Inspect free-space reserve, new-file-only behavior, actual XML units/provenance, process exit and exact-identity cleanup. Never use customer media for initial acceptance.
5. On safe disposable media validate cancellation/close, removal, identity replacement, reparse ancestors, partial preparation, changed capacity and critical/unknown health denial. Verify process fully exits before cleanup/UI idle. Never manually induce damage or bypass preservation findings.
6. Only after those stages evaluate compatible before/after results. No parity, data-integrity or repair-success conclusion follows from throughput alone.

## D03 additional storage acceptance — separate authorization required

The same build/launch commands below apply. Repository inspection, builds and synthetic tests do not authorize any actual disk inventory, handle or protocol request. The idle Storage UI may be inspected without pressing Enumera/Ispezione/SMART. Hardware Professional remains blocked; do not enable it for this procedure.

1. **Standard storage enumeration:** obtain explicit owner authorization for the named machine and metadata-only storage.enumerate. In Storage, press Enumera dischi. Confirm that labels, serials, UniqueId hashes and paths are absent from JSON. Check physical-vs-Windows logical disk limits, sizes/sectors/media provenance, partitions/global volumes and ambiguous/spanned associations. This calls WMI only; providers may still wake devices. No customer files are opened. Re-enumeration expires old GUIDs.
2. **Standard inspection:** separately authorize storage.inspect for a selected opaque disk ID. Check OS-reported health and reliability, explicit unsupported/denied fields and Unknown overall health when protocol coverage is absent. Windows counters are not a complete SMART table. Cached analysis must preserve the original source execution/time and cause no additional reads.
3. **Native NVMe:** separately authorize storage.smart.read for exactly one eligible native NVMe disk. Review controller-global log 02h/NSID FFFFFFFFh/512-byte scope and possible wake-up. The local confirmation must default to No. Only a generated physical class-device handle, desired access 0 and IOCTL_STORAGE_QUERY_PROPERTY are eligible. No admin opcode passthrough/Identify/format/sanitize/self-test or fallback is available. If Windows/controller denies the query, report unavailable, do not switch access modes/transports. Compare units/128-bit strings with independently authorized reference tools; do not equate Percentage Used with exact remaining life.
4. **Native SATA ATA:** separately authorize the fixed IDENTIFY ECh and SMART READ DATA/THRESHOLDS B0h/D0h/D1h sequence on one SATA disk. Windows requires read/write handle rights for the data-in pass-through, commonly denied without elevation. Do not elevate automatically; a manual elevated launch requires a further explicit owner decision. No DATA_OUT, SMART enable/disable, self-test, RETURN STATUS, erase, firmware or disk write is implemented. Unsupported/disabled SMART stops without enabling it. Check checksums/threshold separation and unknown vendor interpretation. Such reads can spin up disks.
5. **Unsupported/removal/cancellation/export:** USB bridges, RAID/Spaces members, virtual and legacy PATA direct access must remain unsupported; do not probe arbitrary commands or install drivers. Stop/close, verify release, preserve valid Windows partial evidence but discard protocol data after identity/removal changes. Export only through an explicit user-approved temporary path. A repeated direct operation needs a new exact grant. Record native-call blocking/hotplug/identity limitations rather than claiming hard cancellation or adversarial swap immunity.

No live acceptance has been performed during development. Do not run stress, benchmark, CHKDSK, self-test, repair, cloning or backup as part of this procedure. Findings may recommend prioritizing data preservation, but never start it automatically. Physical DPI/minimum-size and populated live UI checks remain manual.

## Retained D02 hardware acceptance and build commands

Build only the independent solution from repository root:

```powershell
dotnet restore docs/diagnostics-v2/TechForge.Diagnostics.slnx --locked-mode
dotnet build docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-restore
dotnet test docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-build
dotnet run --project src/TechForge.Diagnostics.Center --no-build
```

The existing root solution and application projects remain unchanged. No commit, push or merge is performed. D01 baseline verification is recorded in [D01_REVIEW.md](D01_REVIEW.md); final D02 results are in [VERIFICATION.md](VERIFICATION.md).

## This checkout's portable SDK

The system dotnet host had no SDK during D01. The existing ignored portable SDK 10.0.404 under tests/TechForge.Diagnostics.Tests/obj/sdk is reused, without changing global.json or installing system software. The original official SDK ZIP was verified against Microsoft's published SHA-512. No driver installer ran. Source: [Microsoft .NET 10 metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json).

```powershell
$env:DOTNET_ROOT = Join-Path (Get-Location) 'tests/TechForge.Diagnostics.Tests/obj/sdk'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& "$env:DOTNET_ROOT/dotnet.exe" restore docs/diagnostics-v2/TechForge.Diagnostics.slnx --locked-mode
& "$env:DOTNET_ROOT/dotnet.exe" build docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-restore
& "$env:DOTNET_ROOT/dotnet.exe" test docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-build
& "$env:DOTNET_ROOT/dotnet.exe" run --project src/TechForge.Diagnostics.Center --no-build
```

Tests inject synthetic Windows/storage APIs, native NVML export delegates, sensor backends and local confirmation stubs. They do not run the real collectors, verify a real DLL, initialize NVML, activate LHM, load a kernel driver or monitor the workstation. ABI/unit/status tests establish implementation behavior only, not hardware accuracy or vendor eligibility.

## UI-only checks

Launching the idle shell is permitted. Do not press collection/snapshot/start controls during development on the owner's personal machine. Inspect Standard default, idle message, Italian scope/requirements, Hardware navigation, keyboard focus, hierarchy/table controls, scrolling and resizing. Physical DPI sessions at 100%, 150% and 200% must be checked where available; do not change global display/security settings automatically. Close the idle application afterward. Mocked tests do not establish physical display acceptance.

## Stage 1 — Standard inventory, separate owner authorization

Authorize the named machine and **Windows hardware inventory** operation explicitly. Collect using Standard. Access: named read-only WMI properties plus Windows SecureBoot registry state; no extra kernel driver, elevation or installer. Possible effects: Windows provider/firmware access, brief CPU/IO work and provider timeouts/denials. No personal files or serials are requested. Compare with independently available OS/firmware information; unavailable chipset/GPU capacities stay unavailable. Do not interpret archiving/completion or a sensor absence as repair success/failure.

For inventory-only authorization, use **Hardware > Inventario Windows**, which invokes only hardware.inventory. The combined Panoramica Raccogli button also requests a sensor snapshot; do not treat permission for inventory as blanket permission for later stages.

## Stage 2 — Standard sensor observations, separate authorization

Authorize **Standard snapshot**, and separately any exact bounded monitor (duration, interval, selections and budget). Access: fixed Windows timing/memory/power-information read level 11 and Windows storage-temperature provider. No power-policy setter, direct SMART/device handle or additional driver. Storage provider calls may communicate with an installed storage stack; CPU utilization requires a 150 ms timing delta. Native calls are cooperative and may be slow. Unavailable/denied counters must remain null; no elevation/fallback is allowed.

Compare reported frequencies and memory with OS data without asserting effective core clock precision. Review processor-group and storage identity/provider limitations. Verify cancellation, completed partial evidence, min/max/mean/counts, selected charts and reset. Do not create synthetic load.

## Stage 3 — Supported advanced GPU group, separate authorization

Authorize **Advanced Sensors** on the named machine for a concrete snapshot/monitor. First review the [matrix](BACKEND_CAPABILITY_MATRIX.md): only NVIDIA NVML is supported. Prerequisites: existing supported x64 NVIDIA DCH driver and System32/nvml.dll; trusted Windows Authenticode chain/revocation information already cached locally; verified NVIDIA publisher; compatible documented query exports. No download/install, internet certificate retrieval, signature bypass, arbitrary DLL path, security-setting change or automatic elevation is permitted. Missing trust, DLL or compatibility must produce unavailability.

Loading an existing vendor DLL executes its initialization and communicates with its installed GPU driver. Queries may wake the GPU, affect its observed idle clocks/power and block in vendor code. The DLL gate is not an independent certification of the kernel driver or physical sensors. No fan/setter/overclock API is bound. Inspect the displayed exact scope and locally approve once. A declined/reused/mismatched grant must not read any backend.

Compare only available fields with independently authorized vendor tools. Check API-specific error reasons, WDDM framebuffer limits, first fan's intended RPM and unsupported hotspot/voltage. Explicit thermal/power flags are reports, not a defective-device diagnosis. Do not install a missing driver or switch vendors to make this stage pass.

## Stage 4 — Professional access

**Unavailable in D02.** Selecting Professional must remain blocked before collection, including in an elevated process. Do not activate PawnIO, RAMSPDToolkit, SuperIO, SMBus, MSR/SMN/SMU, direct storage or combined LHM GPU paths. No currently installed component is sufficient to bypass this block. Future acceptance requires a separately reviewed machine/component/version/trust policy, exact low-level operation authorization and implementation; this document does not authorize it.

## Export and completion

For any authorized stage, explicitly export only to a user-approved temporary location, inspect valid JSON/profile/privilege/provenance/reasons and honor truncation. No automatic persistence or actual customer fixtures. Stop/close, confirm resource release and no continued monitoring. Every repeat requires a new explicit action and grant where applicable. No stress, repair, SMART, benchmark or remote operation is authorized by this procedure. No live hardware acceptance is claimed until separately authorized and actually performed.

## UX owner review

Use [ACCEPTANCE_FINDINGS.md](ACCEPTANCE_FINDINGS.md) for the recorded real observations, synthetic/native verification boundary and staged owner review. New inventory is identification only. Further real queries and elevated operations require owner authorization. No additional device acceptance has been inferred from the passing isolated tests. UI hierarchy/integration contracts: [UX_DESIGN.md](UX_DESIGN.md). SMART coverage/source rules: [SMART_INTERPRETATION.md](SMART_INTERPRETATION.md).

## Iteration 2 visual review

Iteration 1 was explicitly rejected after real owner inspection. Review the replacement motherboard schematic, adaptive columns, RAM grouping and state preservation using [UX_ITERATION_2.md](UX_ITERATION_2.md), including its four exact-size synthetic renders. Baseline tests passing do not imply owner acceptance. Current checks total 387; no real collection or elevated action is part of this iteration's verification.

## D06.1 checkpoint

D06.1 acceptance uses mocked target providers and approved loopback HTTP. Physical acceptance remains pending. On an authorized test computer, enumerate disks, select one disk and review its separate Windows and SMART operations. Verify that changing selection or refreshing inventory makes old grants unusable, and that unsupported transports retain only Windows observations. Check cancellation, permission denial, case history and that provider proposals cannot change the selected disk.

## D06.2

For the D06.2 synthetic previews and the physical operator checklist, see [Diagram First](DIAGRAM_FIRST.md).


## D06.3 Thermal Mode

Use the [physical acceptance procedure](THERMAL_MODE.md#physical-acceptance) only on an authorized lab target. Synthetic WPF previews, mocked storage identity tests, and permit tests do not establish physical acceptance.


D06.4 physical acceptance remains pending. Exercise exact component consent, retained findings, pause boundaries and target disconnection on an authorized lab target. [Sequence acceptance](DIAGNOSTIC_SEQUENCE_ENGINE.md#physical-acceptance)


M09 physical acceptance remains pending. Use the separate authorized repair target procedure in [Command Execution Engine](../COMMAND_EXECUTION_ENGINE.md#physical-acceptance).


M09.1 physical acceptance remains pending. Exercise restart recovery, target and case binding and resume on a separate authorized target. [Workflow acceptance](../WORKFLOW_ENGINE.md#acceptance)


M09.2 native update, software installation and reboot acceptance remains pending. [Physical acceptance checklist](../NEW_PC_PREPARATION.md#acceptance-checklist-on-an-authorized-lab-target)

## M09.3 notebook optimization

M09.3 synthetic states and desktop layouts are in [notebook-previews](notebook-previews/). Physical and final visual acceptance require the lab gates in the [Alpha acceptance plan](../ALPHA_ACCEPTANCE_PLAN.md).
