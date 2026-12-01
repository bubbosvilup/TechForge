# D01 baseline review before D02

Date: 2026-12-01. Branch verified as `feature/diagnostics-v2`. D01 files were present as untracked additions in the four authorized diagnostic directories; they were retained and extended, without staging or committing. No pre-existing main application files or root solution were changed.

Baseline commands used the previously prepared ignored portable .NET SDK 10.0.404 under `tests/TechForge.Diagnostics.Tests/obj/sdk`, selected by DOTNET_ROOT. The independent solution built with **0 warnings, 0 errors** and **59 tests passed**, with no failed or skipped tests.

D01 actually supplied a strict three-tool registry, shared single-execution engine, one-use bounded-monitor approval, evidence/result records, WMI inventory, monitoring statistics, bounded JSON and an idle-by-default WPF shell. Its findings only described missing evidence. The tests used synthetic collectors and established no live hardware coverage.

Defects/limitations identified before expansion:

1. **Unsafe memory-group assumption.** D01 enabled `Computer.IsMemoryEnabled` and described it as OS-only. Reviewing tagged [MemoryGroup.cs](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Memory/MemoryGroup.cs) shows a RAMSPDToolkitDriver assignment, `DriverManager.LoadDriver()`, SMBus detection, DIMM access, page selection and retry work. Thus “only memory enabled” does not guarantee no kernel-driver loading or bus access. D02 blocks this adapter before `Computer` construction and uses documented Windows memory APIs instead. D01 was never live-activated during development; no assertion is made that its old production path had been safe.
2. The single LHM backend exposed no usable CPU/GPU/board/storage sensor coverage under the declared profile, and one failure invalidated its entire session. D02 routes independent Windows, Windows storage-temperature and opt-in NVIDIA sessions, with per-backend status and field reasons.
3. Filtering/search rebuilt rows and forgot checked graph selections. Progress rebuilt hierarchy/focus even with unchanged topology. D02 retains selection independently, reuses rows and avoids rebuilding unchanged hierarchy.
4. Hardware selection previously matched only direct sensor association, excluding descendants. D02 expands selected parents through bounded topology and avoids opening unrelated optional backends for known selections.
5. A repeated snapshot at the 128-node boundary could falsely signal truncation because duplicate nodes were checked after the limit. D02 checks identity before capacity. GUID selections are canonicalized and sensor timestamps normalized to UTC.
6. Nonstandard snapshot access had no separate approval model because D01 had no such profile. D02 binds profile and all normalized parameters into the same opaque one-use authorization boundary; Professional is explicitly blocked, rather than a privileged fallback.

Native call cancellation remains cooperative; there is no hard process-isolated deadline. Actual machine inventory, DLL trust, vendor compatibility, physical sensor accuracy and multi-DPI live acceptance remain unverified without separate owner authorization. These limits are retained rather than concealed by passing mocked tests.
