# D04 storage benchmark — implementation and activation status

## Shipping status (2026-12-01)

The independent center exposes the Benchmark page and five shared tools. Typed planning, resource policy, one-use authorization, synthetic XML measurement parsing, aggregation, cached comparison, injected execution supervision and file-ownership policy are implemented. **Live native benchmarking is unavailable.** No binary is shipped or executed. `BenchmarkWorkspace` composes `UnavailableBenchmarkHost`; copying a binary does not enable execution.

Two activation gates remain: the official binary archive has a separate Microsoft EULA whose redistribution/use eligibility has not been established for TechForge, and a production Windows volume/file identity lease has not been implemented/validated. The managed file-ownership policy is tested against isolated abstractions, not presented as a race-resistant native implementation. Process supervision has mocked coverage; the direct `Process` adapter is inactive. D04 is consequently a gated implementation, not accepted live functionality. No fallback engine exists.

## Upstream review

DiskSpd stable [v2.3](https://github.com/microsoft/diskspd/releases/tag/v2.3), source commit `5e7025bfc9d1364f185d4c30963d7ac79195435e`, reviewed 2026-12-01. The [release API](https://api.github.com/repos/microsoft/diskspd/releases/tags/v2.3) publishes archive asset `DiskSpd.ZIP`, 3,606,329 bytes, SHA256 `18609981E8B04B4F645F1FD182AD0541615FE71722DE36A9A933C54F747218A3`. Downloaded archive bytes matched that digest without executing/extracting a binary into the application. SHA256 of the archive's `amd64/diskspd.exe` stream (525,704 bytes): `DD4E57E1E8CCAF5D6437938F8AAB7F17E9A1E6D8FBA8A093006B7CADF16FAEA2`. Hash provenance is GitHub release metadata plus independently computed bytes, not a separately authenticated reproducible-build attestation.

Reviewed [CmdLineParser.cpp](https://github.com/microsoft/diskspd/blob/v2.3/CmdLineParser/CmdLineParser.cpp), [XmlResultParser.cpp](https://github.com/microsoft/diskspd/blob/v2.3/XmlResultParser/XmlResultParser.cpp), [XML profile schema](https://github.com/microsoft/diskspd/blob/v2.3/XmlProfileParser/diskspd.xsd), README and source license. XML profiles support arbitrary target/workload composition; TechForge intentionally accepts neither XML profiles nor arbitrary arguments. It generates one bounded command for each repetition and consumes XML results. No `-c` option is passed: creation/preparation belongs to the owned-file lease, never DiskSpd.

CrystalDiskMark stable [9.0.3](https://crystalmark.info/en/software/crystaldiskmark/), reviewed source commit `0ceaa7aee343d039438104fc18b7a7304531cd3d` (`DiskMark.rc` version 9,0,3,0). [DiskBench.cpp](https://github.com/hiyohiyo/CrystalDiskMark/blob/0ceaa7aee343d039438104fc18b7a7304531cd3d/DiskBench.cpp) maps configured block size/queues/threads to `-b…K -o… -t…`, uses `-r` for random, `-w0` for read, `-w100` for write and `-W0 -S`; it uses its own bundled engine and scoring/repetition behavior. TechForge uses official DiskSpd 2.3, explicit warmup/cooldown and arithmetic summaries; numerical equivalence is not claimed. No CrystalDiskMark code, GUI or artwork was copied. Its source header identifies MIT licensing; proprietary character/artwork rights are outside that source license.

Source MIT license and release EULA are preserved separately in `upstream/DiskSpd-LICENSE.txt` and `upstream/DiskSpd-v2.3-EULA.txt`. MIT source licensing must not be used to assert the downloaded binary's redistribution rights. No legal eligibility determination is made here.

## Workloads and profiles

All workloads use one target and one thread. Queue depth means outstanding requests **per target per thread**, so Q8T1 has up to eight outstanding requests. Direction is exclusively read (`-w0`) or write (`-w100`), with separately bound local approval.

| Workload | Block bytes | Queue | Access |
| --- | ---: | ---: | --- |
| Sequential1MiBQ8T1 | 1048576 | 8 | Sequential |
| Sequential1MiBQ1T1 | 1048576 | 1 | Sequential |
| Random4KiBQ32T1 | 4096 | 32 | Random `-r` |
| Random4KiBQ1T1 | 4096 | 1 | Random `-r` |

Commands use `-Rxml -L -W1 -C1 -dN -bBYTES -oQ -t1 -Sh -w0/100`, optional `-r`, then a generated lease path. `-Sh` means unbuffered I/O plus write-through requested; hardware honoring of that request is not independently verified. Cache policy is fixed and recorded. No memory-mapped, raw device, mixed-direction, remote, arbitrary random distribution or user XML options are accepted.

| Italian profile | Maximum file MiB | Maximum repetitions | Maximum measured seconds/test |
| --- | ---: | ---: | ---: |
| Rapido | 64 | 1 | 3 |
| Standard | 256 | 2 | 5 |
| Approfondito | 1024 | 3 | 10 |
| Personalizzato | 1024 | 3 | 15 |

Only 64/256/1024 MiB files, one to four distinct workloads, one to three repetitions, one to fifteen measured seconds are legal within profile ceilings. At most twelve repetitions; total generated load including one-second warmup/cooldown per repetition must stay at or below 240 seconds (current largest allowed combination is 204). Engine session deadline is 300 seconds including preparation. At least the file size plus 2 GiB free is required. Actual transferred/written bytes depend on device speed and are reported after measurement; duration is not a guaranteed write-byte ceiling.

## Evidence and comparisons

Plan reads the D03 in-memory catalog only. Candidate volumes need an explicit unambiguous D03 disk association, native-capable local topology, drive letter and NTFS/ReFS metadata; those are candidates, never a successful live preflight. Re-enumeration expires selections. Fresh host preflight must recheck volume identity/topology, free space and D03 health before preparation, each workload, during execution and after I/O. Critical or preservation findings block even when uncertainty is accepted.

Results contain the enclosing tool/execution IDs, plan, backend/version, volume session ID, cache/file limits, per-repetition bytes/count/time/MBps/MiBps/IOPS/mean latency/available percentiles, aggregate arithmetic mean/min/max/population deviation, timestamps/source-tagged temperatures and explicit limitations. Raw process paths and XML are not exported. The XML parser requires exactly one measured span, one thread/target, matching file size and unmixed counters; incomplete durations are rejected, earlier repetitions remain partial. XML DTD/entities/resolvers and oversized documents are rejected.

Eight complete results at most are retained in memory; partial sessions are exportable but not eligible for comparison. Compare checks volume session, engine version, file size, direction, duration, repetitions, workload set and cache policy, then calculates absolute/percentage throughput deltas and variability; missing temperature differences stay null. Re-enumerated volumes are deliberately incompatible. There is no import path or persistent result store. Low performance never establishes defect, repair outcome or data integrity. Uncontrolled system/interface conditions limit interpretation.

## Provisioning procedure — no activation shortcut

1. Review the official release EULA and establish permissible TechForge deployment/use; preserve all applicable notices. Do not silently substitute source-license assumptions.
2. Obtain exactly the official v2.3 asset URL above using a separate deliberate acquisition step. Verify the archive digest; reject changed bytes.
3. Inspect the archive and independently verify the amd64 executable digest and PE AMD64/PE32+ format. Provision only to `Backends/DiskSpd/2.3/amd64/diskspd.exe` beside the center executable. Never search PATH, accept a user-selected binary, use a shell, download at startup or elevate.
4. Implement and review the Windows volume/file lease specified in BENCHMARK_SAFETY.md; connect a production host only after its race/replacement/cleanup acceptance. The resolver currently denies before opening any executable, independently of copied files.
5. After these gates, validate executable directory ownership/reparse protection and read/share lease, direct process invocation, complete process-tree termination, device-removal and real NTFS/ReFS behavior on an owner-approved disposable target. Hash checks alone do not satisfy these gates.

The current build cannot be activated by settings, environment variables, registry entries or an AI request. Changing the shipping gate requires a reviewed implementation change and acceptance evidence.

## Build and launch

Use the isolated `docs/diagnostics-v2/TechForge.Diagnostics.slnx`, never the root solution for this milestone. Exact portable-SDK commands from repository root:

```powershell
$env:DOTNET_ROOT = "$PWD/tests/TechForge.Diagnostics.Tests/obj/sdk"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& "$env:DOTNET_ROOT/dotnet.exe" restore docs/diagnostics-v2/TechForge.Diagnostics.slnx --locked-mode
& "$env:DOTNET_ROOT/dotnet.exe" build docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-restore
& "$env:DOTNET_ROOT/dotnet.exe" test docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-build
& "$env:DOTNET_ROOT/dotnet.exe" run --project src/TechForge.Diagnostics.Center --no-build
```

SDK remains 10.0.404, no new NuGet dependency or changed lock. See VERIFICATION.md for actual evidence and ACCEPTANCE.md for staged owner testing.
