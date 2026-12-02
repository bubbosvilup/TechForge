# Dependencies, upstream research and attribution

## D04 benchmark review

Reviewed official DiskSpd stable v2.3 source commit `5e7025bfc9d1364f185d4c30963d7ac79195435e`, official release archive and XML/profile/CLI implementation. Source MIT notice is retained at [upstream/DiskSpd-LICENSE.txt](upstream/DiskSpd-LICENSE.txt); the **different binary EULA** is preserved at [upstream/DiskSpd-v2.3-EULA.txt](upstream/DiskSpd-v2.3-EULA.txt). No downloaded binary was executed or redistributed. Binary deployment/use eligibility remains unestablished and production is disabled. Official archive digest matched; exact archive/executable hashes, URLs and acquisition are in [STORAGE_BENCHMARK.md](STORAGE_BENCHMARK.md). No new NuGet dependency or changed lock.

CrystalDiskMark stable 9.0.3 source commit `0ceaa7aee343d039438104fc18b7a7304531cd3d` was reviewed for block/queue/thread/direction, preparation and scoring semantics. Its DiskBench.cpp identifies MIT licensing; no implementation, bundled modified engine, artwork or UI was copied. Workload names describe similar configurations, not numerical parity. TechForge's official DiskSpd version, cache, warmup/cooldown and arithmetic aggregation differ.

## D03 storage review

CrystalDiskInfo was reviewed at commit cabe686f0b09a8d0a777a24b410c0041630010ad (master snapshot; no GitHub release was returned by the latest-release endpoint). AtaSmart.cpp/AtaSmart.h cover Windows disk/Identify/SMART/NVMe/USB/vendor dispatch and health/raw interpretation. Its MIT copyright/license is retained unchanged at [upstream/CrystalDiskInfo-LICENSE.txt](upstream/CrystalDiskInfo-LICENSE.txt). D03 contains independent narrow interoperable code, no copied CDI implementation, assets, binary or bundled vendor transport DLL. No vendor health heuristics or broad retry strategy is translated. Exact source paths/transport decisions and specification references are recorded in [STORAGE_BACKEND_MATRIX.md](STORAGE_BACKEND_MATRIX.md).

DiskInfoToolkit 1.1.2 remains an **inactive transitive dependency** at repository commit 25319eae5781e75bcf141e844ceab2afe94d40ea (MPL-2.0), preserving the existing locks and 43-package inventory. StorageManager/Storage and relevant Identify/SMART/query structure sources were reviewed. Automatic manager threads, identification heuristics and multiple transport families are not activated by this milestone. No new NuGet dependency or upstream implementation source modification is introduced. Existing LHM/MPL/embedded component obligations remain unchanged despite the inactive backend. No project relicensing, publication or shipping approval is implied.

Research date: 2026-12-01. Upstream latest stable release and NuGet are **0.9.6**, pinned in the diagnostic project; no nightly/prerelease or upstream source implementation is copied. Do not infer the shipped targets from the moving master README: the v0.9.6 project targets net472, netstandard2.0, net8.0, net9.0, net10.0. The NuGet gallery exposes compatible assets. This application uses .NET 10 Windows x64.

Primary sources:

- [Official release v0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6) and [official NuGet package](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6)
- [Tagged project and dependencies](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj)
- [Computer lifecycle](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Computer.cs), [sensor types/API](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/ISensor.cs), [hardware API](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/IHardware.cs)
- [PawnIO access implementation](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/PawnIo/PawnIo.cs), [embedded module origins](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Resources/PawnIo/README)
- [Tagged MPL license](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LICENSE), [tagged third-party notices](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/THIRD-PARTY-NOTICES.txt), [Mozilla MPL FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/)

The public library supplies hardware groups for CPUs, GPUs, motherboard/SuperIO, memory, storage, network, batteries and controllers/power devices, depending on platform and hardware. `Computer.Open()` initializes SMBIOS, mutexes and low-level opcode support and creates enabled groups. `IHardware.Update()` refreshes readings; `SubHardware` is recursively updated; nullable `ISensor.Value` is not a guarantee of coverage. `Computer.Close()` releases groups/opcode/mutex resources. D01 enabled MemoryGroup under an incorrect OS-only assumption. D02 review found RAMSPDToolkit driver loading and SPD/bus access in that group; the compatibility adapter now fails before Computer construction. No LHM group or control is activated in D02. See [D01_REVIEW.md](D01_REVIEW.md) and [the capability matrix](BACKEND_CAPABILITY_MATRIX.md).

Upstream says some sensors require administrator privileges. In v0.9.6 PawnIO reads installation-version registry metadata, opens the existing `PawnIO` device with read/write access, and loads embedded modules via DeviceIoControl. This is kernel access even when the intent is observation; it is not equivalent to a passive OS query. The upstream desktop repository contains a separate PawnIO installer. TechForge does not copy, launch or install it. D02 blocks all LHM hardware activation, including the memory path that D01 had mistakenly considered OS-only; there is no WinRing0 or legacy-driver fallback. No assertion is made that every upstream/native/vendor dependency is free of vulnerabilities or write side effects. Keep dependency/security review and separately authorized hardware acceptance before expanding any low-level profile.

At the research date, the [upstream security overview](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/security) showed no SECURITY.md policy and no published advisories. This is an absence of published upstream advisories, not a vulnerability assessment or a safety guarantee. The inspected read/write kernel-device and module-loading paths remain material boundaries regardless of advisory status.

## Direct dependency inventory

| Package | Version | Purpose | License |
| --- | --- | --- | --- |
| LibreHardwareMonitorLib | 0.9.6 | Retained blocked compatibility boundary and unit/category mappings | MPL-2.0; embedded components have separate notices |
| System.Management | 10.0.2 | Read-only WMI inventory | MIT |
| CommunityToolkit.Mvvm | 8.4.0 | WPF view models/commands | MIT |
| Microsoft.Extensions.DependencyInjection | 10.0.0 | Composition root | MIT |
| Microsoft.NET.Test.Sdk | 17.14.1 | Test host, development only | MIT |
| xunit | 2.9.3 | Tests, development only | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.1 | Test adapter, development only | Apache-2.0 |

Each project retains `packages.lock.json`. The generated [DEPENDENCIES.json](DEPENDENCIES.json) inventories resolved transitive packages, their local NuGet license expressions/URLs and project membership. Native/embedded components are additional to the NuGet dependency graph. The exact upstream license and notices are retained as `LHM-0.9.6-LICENSE` and `LHM-0.9.6-THIRD-PARTY-NOTICES.txt`; these are attribution documents, not copied implementation.

Resolved notable transitive packages: BlackSharp.Core 1.0.7, DiskInfoToolkit 1.1.2 and RAMSPDToolkit-NDD 1.4.2 declare MPL-2.0; HidSharp 2.6.4 includes an Apache-2.0 LICENSE.txt. Legacy Mono.Posix.NETStandard 1.0.0 and xunit.abstractions 2.0.3 carry license URLs instead of SPDX expressions; the inventory deliberately leaves their expression null. Mono's redirect points to the [Mono repository license](https://github.com/mono/mono/blob/main/LICENSE); xunit.abstractions points to the upstream xUnit license. Preserve and resolve those exact-version licensing materials before shipping rather than assigning a guessed expression. Regenerate metadata using `python docs/diagnostics-v2/dependency_inventory.py` after restore.

## Distribution obligations

MPL operates at file scope: distributing LHM binaries requires making corresponding MPL source available and informing recipients where to obtain it, preserving notices and the license. Modified MPL-covered files must remain available under MPL; separate application files do not automatically become MPL. No LHM source files were modified here. Retain the exact source tag/version reference and licenses with binary distribution. These points follow the [Mozilla FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/); the license text governs.

Upstream notices include Aga.Controls (BSD, desktop-only component) and PawnIO.Modules (LGPL-2.1 text; embedded modules require a separate distribution review even though D02 does not activate them). Inspect embedded notices/origins, transitive packages and included runtime/native binaries before distribution; retain required MIT/BSD/Apache/LGPL notices and provide corresponding source/relinking rights where applicable. DiskInfoToolkit, HidSharp, RAMSPDToolkit-NDD and Mono.Posix are upstream dependency families; their exact resolved licenses are recorded from package metadata in DEPENDENCIES.json rather than assuming all LHM contents are MPL. A shipping package must include the resolved dependencies' license texts and any applicable notices/source materials. This checkout is a development deliverable, not an approved redistribution package; no publication, project relicensing, commit or release was performed.

D02 adds no NuGet dependency and preserves all three dependency lock files, the resolved 43-package inventory, and upstream license/notice materials. Windows APIs are supplied by Windows. NVIDIA NVML is an optional proprietary runtime supplied by an already installed driver, not a bundled DLL or copied implementation. Only interoperability declarations for documented queries are implemented; no NVIDIA header/source, CUDA toolkit, vendor installer or native binary is redistributed. Driver/runtime licensing and support remain those of the installed NVIDIA component. Sources: [official NVML reference](https://docs.nvidia.com/deploy/nvml-api/latest/nvml-api-reference.html), [documented queries](https://docs.nvidia.com/deploy/nvml-api/latest/api/group__nvmlDeviceQueries.html), [NVIDIA public interoperability header reference](https://github.com/NVIDIA/go-nvml/blob/main/pkg/nvml/nvml.h). A future bundled distribution would need a separate license decision and owner approval; D02 does not imply redistribution rights.

No proprietary HWiNFO/CrystalDiskInfo/CrystalDiskMark code, assets or implementation was copied. Their mention only defines product inspiration.

## UX/SMART research addition, 2026-12-02

The pinned CDI revision was re-reviewed for temperature, power-on units, HDD media indicators and SSD/vendor exceptions; independent narrow rules and exact attribution are documented in [SMART_INTERPRETATION.md](SMART_INTERPRETATION.md). The existing MIT notice remains unchanged. smartmontools revision `9f83095a631ff71df44f8065c7a4a00134d3d404` database and decoding source identify GPL-2.0-or-later; no GPL source/database content was incorporated. No new dependency, lock change, relicensing or distribution approval. Earlier statements that no vendor heuristics were translated describe D03; this checkpoint adds the explicitly limited independent CDI-referenced profile, without copying its source implementation.

## Iteration 2 original vectors

`ComponentIllustration` and the motherboard composition are original native WPF geometry. No downloaded icons, photographs, external artwork, new package, license change or additional upstream interpretation is incorporated in this presentation iteration.
