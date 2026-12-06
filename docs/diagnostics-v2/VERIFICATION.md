# D02 verification record

## Owner-authorized checkpoint and pause

Development of this diagnostic subsystem is paused at the owner's request. The owner authorized committing and pushing the D01–D04 work to `feature/diagnostics-v2`; no merge to/from main is part of this checkpoint. Integration will be reviewed separately. Latest verified isolated build has zero warnings/errors and 167 passing tests. D04 native execution remains disabled pending the documented binary eligibility and Windows file/volume identity gates. Earlier no-commit statements below describe the implementation-stage state before this explicit authorization.

## D04 verification — 2026-12-01

| Check | Actual evidence |
| --- | --- |
| Baseline | 116 passed, 0 failed/skipped. First invocation aborted after 98 due test-host communication; subsequent complete baseline passed 116. |
| D04 build | Isolated solution succeeded, 0 warnings, 0 errors |
| Automated suite | **167 passed, 0 failed, 0 skipped**; 51 new benchmark cases, existing 116 retained |
| Locked restore | Succeeded; no package/lock changes |
| Production catalog | 12 registrations: three hardware, four storage, five benchmark |
| Binary acquisition | Official v2.3 ZIP downloaded to ignored test obj; published SHA256 matched; amd64 entry hashed from archive stream. No binary executed. |
| Active benchmark integration | Unavailable by explicit composition and resolver gate; native file/volume identity implementation and binary licensing review outstanding |
| Real benchmark/file preparation/load | Not performed; no benchmark-sized file created |
| Process/file safety verification | Mock processes and memory file identities only; native filesystem race resistance/job containment not established |
| WPF | Original shell manually in use with hardware monitoring was left alone after the UI user-input guard intervened. A separate isolated-output instance was inspected idle: D04 header, Benchmark navigation, volume/profile/file/repetition/duration controls, separate consents, empty results and unavailable reason; Tab reached duration input. No collection/benchmark initiated. Verification instance closed, user's original instance left open. Contrast issue found in checkboxes and corrected; physical DPI/minimum-size and populated live results remain pending. |
| Repository | feature/diagnostics-v2; changes only in four diagnostic directories; no tracked root/Hub/AI/Mobile/App/Workbench changes, no commit/push/merge |

New cases cover profile/session limits, exact documented argument generation, read/preparation separation, one-use exact grants, raw/network/path denial, safe XML/DTD/oversize/mixed/partial rejection, MBps/MiBps/IOPS/latencies, aggregation/comparison, critical/degradation/unknown health, fresh identity/free-space/filesystem/topology checks, file ownership/replacement/reparse/cleanup/interrupted preparation, PE architecture/digest checks, mocked startup/exit/output-overflow/timeout/cancellation and awaited termination, metadata-only plan, unavailable production resolver, injected complete/partial/cancelled workflow and fixture UI idle behavior. Thermal policy is fixture-tested with an explicitly validated device-specific limit; no universal threshold or production temperature source is claimed.

No live compatibility, successful native execution, native cleanup race resistance, full process containment, storage reliability, data integrity, customer outcome or CrystalDiskMark numerical parity has been established. Pending stages are explicit in ACCEPTANCE.md and BENCHMARK_SAFETY.md.

The original default-output build was blocked by the user-open Center holding its DLL (MSB3021/MSB3027). Final verification used a separate ignored artifacts root without closing that window:

```powershell
$env:DOTNET_ROOT = "$PWD/tests/TechForge.Diagnostics.Tests/obj/sdk"
& "$env:DOTNET_ROOT/dotnet.exe" restore docs/diagnostics-v2/TechForge.Diagnostics.slnx --locked-mode --artifacts-path tests/TechForge.Diagnostics.Tests/obj/d04-verification
& "$env:DOTNET_ROOT/dotnet.exe" build docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-restore --artifacts-path tests/TechForge.Diagnostics.Tests/obj/d04-verification
& "$env:DOTNET_ROOT/dotnet.exe" test docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-build --artifacts-path tests/TechForge.Diagnostics.Tests/obj/d04-verification
```

## D03 verification — 2026-12-01

| Check | Actual result |
| --- | --- |
| Pre-implementation D02 baseline | Build clean; 84 passed, 0 failed/skipped |
| Final locked restore | Succeeded, all existing dependency locks retained, no new package |
| Final D03 x64 Debug build | Succeeded, **0 warnings, 0 errors** |
| Final isolated automated suite | **116 passed, 0 failed, 0 skipped**, approximately 3 seconds |
| Existing Hub/AI/Mobile/App/Workbench/root solution | No tracked changes; all source/doc changes confined to diagnostic directories |
| Commit/push/merge | None |
| Actual disk/volume enumeration, WMI storage collectors | Not executed |
| Physical disk handles / live ATA or NVMe requests | Not opened/issued |
| Kernel drivers / Professional sensor activation | Not activated |
| Hardware/bridge/controller compatibility acceptance | Not performed; synthetic verification is not live acceptance |

New tests cover the four storage schemas, opaque session IDs/renewal, wrong/unknown requests, Standard/approved direct separation, one-use exact tool/disk authorization, cached analysis with original execution/time, removal before/during reads, privacy of private fingerprints/Identify serial words, ATA checksums/thresholds/raw values/unknown vendor attributes, NVMe 128-bit units/sentinel/malformed logs, unknown/attention/critical findings, no protocol fallback/SMART enable, query allowlists/offset/status validation, explicit multi-disk/spanned/unmatched volume association, cancellation/desktop shutdown, bounded JSON and Storage view-model consent/search/export. Existing tests remain, with the old “Storage is upcoming” navigation assertion updated to Benchmark because Storage is now implemented.

The production-composed WPF shell was launched idle. Observed: D03 heading, preserved home/Hardware navigation, Storage page opens with no collection, empty disk selector, disabled Windows/SMART/analysis/export actions before enumeration, separate NVMe/Windows and ATA tables, explicit scope/availability text, dark styling, scrollable content and keyboard Tab reaching search. No Enumera/Inspect/SMART/Start action or advanced profile was activated. The window was closed. Minimum-size/multiple physical DPI and populated live device UI remain manual acceptance; no display/security settings were changed.

Known limitations: cooperative native deadlines; Windows logical disk objects may represent virtual/RAID devices; no physical-member inference; private OS identity revalidation cannot guarantee immunity to adversarial identity reuse/hotplug races; only native SATA and Windows native NVMe paths are eligible; no USB/RAID/Spaces/legacy PATA passthrough, vendor SSD raw profile or complete NVMe Identify path. ATA normalized/raw tables do not establish universal units or Good health. New source is independently implemented; CDI MIT notice and existing MPL/other attribution materials remain. No CrystalDiskInfo parity or live acceptance is claimed.

## Historical D02 verification

Date: 2026-12-01. Branch: `feature/diagnostics-v2`.

| Check | Actual result |
| --- | --- |
| D01 independent solution baseline | Build succeeded, 0 warnings/errors; 59 tests passed |
| D02 locked restore | Succeeded; existing lock graph retained, no new packages |
| Final D02 Debug x64 build | Succeeded, 0 warnings, 0 errors |
| Final isolated tests | **84 passed, 0 failed, 0 skipped**, approximately 3 seconds |
| Existing tracked application/root solution changes | None (`git diff --name-only` empty; diagnostic files remain uncommitted additions relative to base) |
| File scope | Only src/TechForge.Diagnostics, src/TechForge.Diagnostics.Center, tests/TechForge.Diagnostics.Tests, docs/diagnostics-v2 |
| Commit/push/merge | None |
| Real Windows inventory/system/storage collectors | Not executed |
| Actual NVML DLL/trust/vendor queries | Not executed; ABI/query behavior tested with managed synthetic exports |
| LHM Computer/kernel/driver access | Not activated |
| Live sensor monitoring | Not performed |
| Physical accuracy/vendor compatibility/driver trust acceptance | Not established by mocked tests |

Build/test commands reused the previously prepared ignored SDK 10.0.404 with DOTNET_ROOT and DOTNET_CLI_TELEMETRY_OPTOUT=1. The root global.json and solution were not modified. Exact commands are in [ACCEPTANCE.md](ACCEPTANCE.md).

Coverage retains the 59 D01 tests and adds profile/default/no-probe policy, blocked LHM/Professional access, nonstandard snapshot grants, profile-bound monitoring grants, independent backend availability/failure/no-retry, selection-based access minimization, descendant selection and GUID normalization, OS counter arithmetic/reset/missing values, storage identity privacy, NVML ABI/units/missing/error/denied/supported event flags, no control/serial/process export binding, initialization/shutdown cleanup, concrete backend concurrency/cancellation, partial-router cancellation, graph selection/row retention, inventory-only UI behavior, reported-event information findings and repeated maximum-topology regression.

The D02 WPF shell was launched idle with production composition but no collectors invoked. Observed: Standard default, “Nessuna raccolta eseguita”, Italian access scope, disabled export before results, dark theme, profile selector/status, requirements expander, Hardware navigation, empty hierarchy/table, monitoring/search/filter/chart controls, and Tab reaching the duration field. No collection/snapshot/start control or advanced profile activation was invoked. The window was closed afterward. D01 had also checked maximization; D02 minimum-size/multiple physical DPI sessions and populated live UI remain manual acceptance. No global display/security setting was changed.

Known limitations: cooperative rather than hard native deadlines; optional System32 NVML only, with cached trust requirements and field-specific consumer/WDDM support; first GPU fan intended RPM only; no hotspot/GPU voltage, CPU thermal/power/voltage, motherboard sensors/fans or AMD/Intel GPU telemetry; no validated Professional implementation; no persistent device identity or automatic inventory/sensor merge; bounded/truncated output must not be interpreted as complete coverage. No HWiNFO parity, successful repair, live sensor validation or shipping-license clearance is claimed.

## UX and interpretation verification, 2026-12-02

Both solutions built with .NET SDK 10.0.404, zero warnings/errors. Main: 166/166 passed. Diagnostics: 207/207 passed, including 40 new cases; total 373/373. No hardware query or elevated operation was used. WPF synthetic layout/render tests cover three window sizes and 100/125/150 percent layout transforms; actual Windows DPI/device acceptance remains separate. Idle native launches of both apps were observed, with an isolated temporary main-app data root. Details, staged procedure, failed intermediate checks and residual limitations: [ACCEPTANCE_FINDINGS.md](ACCEPTANCE_FINDINGS.md).

Commands from repository root (use the temporary SDK executable if system `dotnet` has no SDK):

```powershell
dotnet build TechForge.slnx --no-restore
dotnet test TechForge.slnx --no-build
dotnet build docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-restore
dotnet test docs/diagnostics-v2/TechForge.Diagnostics.slnx --no-build
dotnet run --no-build --project src/TechForge.Diagnostics.Center
dotnet run --no-build --project src/TechForge.App
```

For an isolated main-app idle session, set `LocalData__DirectoryPath` to a new explicit temporary directory before launch. The Center does not create case records or collect hardware on startup. A temporary SDK was prepared at `%TEMP%\techforge-dotnet-sdk`; invoke `& "$env:TEMP\techforge-dotnet-sdk\dotnet.exe"` in place of `dotnet` on this environment and set `DOTNET_ROOT` to that directory for apphost launches.

## UX iteration 2 verification (2026-12-02)

Main build: zero warnings/errors, 166/166 tests. Diagnostics build: zero warnings/errors, 221/221 tests. Total 387/387, including 14 new regression cases above the 373-test baseline. The existing synthetic WPF test was extended for grouped RAM, schematic selection, exact 1280x720/1920x1080/2560x1440/3440x1440 renders, centered maximum width, 60/40 composition and narrow stacking. Images were inspected directly; the initially over-tall wide composition was revised. Unique temporary preview roots isolate each run. Physical DPI and real-device acceptance are separate. See [UX_ITERATION_2.md](UX_ITERATION_2.md) for all previews and the acceptance boundary. No native transport, interpretation, authorization or benchmark gate was changed in this iteration.
## D06.1 development checkpoint

The starting working tree was clean at `d4a2f5f` on `feature/unified-diagnostic-architecture`. Both final Release builds completed with zero warnings and zero errors. The test target remained .NET 10 with session-scoped major roll-forward to the authorized runtime. There were 392 unique tests across 166 application tests and 226 diagnostic tests.

| Test group | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- |
| Final main solution, application suite | 165/166 | 165/166 | 164/166 |
| Final main solution, diagnostics suite | 226/226 | 226/226 | 226/226 |
| Final independent diagnostics solution | 226/226 | 226/226 | 226/226 |
| Earlier main solution, after fixing service composition | 164/166 | 163/166 | 163/166 |
| Earlier main diagnostics, after fixing service composition | 226/226 | 226/226 | 226/226 |
| Earlier independent diagnostics, after fixing service composition | 226/226 | 226/226 | 226/226 |
| First application runs | 165/166 | 165/166 | 165/166 |
| First diagnostics runs in both solutions | 225/226 | 225 passed before host abort | 225/226 |
| Archived baseline application, `d4a2f5f` | 162/166 | 164/166 | 165/166 |

Every application run above reproduced the DPAPI user-profile failure. Final application run 3 also saw a pairing transport error in `RealtimeSubscriptionAndDeliveryAreCaseScopedAndRevocable`. Earlier pairing errors by test name and their investigation are in [Hub lifecycle review](HUB_LIFECYCLE_REVIEW.md). In the archived baseline, run 1 additionally failed `WebAiUsesExistingEngineAndApprovalCannotBeReplayedOrStolen`, `InvalidUploadsAreRejectedAndOriginalImageUploadIsIdempotent` and `RepairSessionUsesTheOperatorSelectedDuration`. Run 2 also failed the upload test. The pairing I/O failure therefore predates this development checkpoint, and its root cause remains open.

The initial diagnostics runs exposed a missing BenchmarkWorkspace service registration and visual fixture timeouts. The dependency now resolves from the same composition as the engine. A focused archived baseline visual run passed. Investigation showed that the inherited visual test instantiated the production WPF App, which can run startup and open an idle Center through the dispatcher. The final fixture uses a generic WPF application and the same theme with synthetic view models. No physical collection, live AI, benchmark, or external network listener was exercised.

The [decision record](UNIFIED_ARCHITECTURE.md) and [file manifest](FILES.md) describe the scope of the initial local checkpoint.

## D06.1 completion verification

Both Release solutions built with zero warnings and errors. The test target remained .NET 10 using session-scoped runtime roll-forward. The completion checkpoint contains 396 unique tests.

| Test group | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- |
| Hardening checkpoint application | 166/167 | 166/167 | 166/167 |
| Hardening checkpoint diagnostics in the main solution | 228/228 | 228/228 | 228/228 |
| Completion checkpoint application | 167/168 | 167/168 | 167/168 |
| Completion checkpoint diagnostics in the main solution | 228/228 | 228/228 | 228/228 |

The independent diagnostics suite passed 228/228 at both checkpoints. Each application run failed only the known DPAPI profile-context test. The pairing I/O error did not reproduce in these runs and remains unresolved. The new tests cover the selected-disk SMART and cached interpretation path with injected providers, stale and cross-session Hub grants, safe refresh and duplicate identity handling, and historical warning isolation in case summaries.

No production window, real device operation, benchmark or live AI ran during completion verification. Physical acceptance remains pending.

## D06.2 Diagram First review checkpoint

The branch was created from `b8a740404d0a19712ae4659b07d0f2c4f0fef35a`. Both final Release builds succeeded with zero warnings and errors. The test target remained .NET 10 with session-scoped major runtime roll-forward.

| Test group | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- |
| Final application | 167/168 | 167/168 | 167/168 |
| Final diagnostics in the main solution | 229/229 | 229/229 | 229/229 |
| Earlier application | 166/168 | 167/168 | 167/168 |
| Earlier diagnostics in the main solution | 229/229 | 229/229 | 229/229 |

The independent diagnostics suite passed 229/229 in both full executions. The focused synthetic WPF run also passed. There are 397 unique tests. Every application run reproduced the known DPAPI profile-context failure. The first earlier run additionally failed cleanup of `SchemaFourPreservesKnowledgeAndOriginalCaseFromVersionThree` while deleting the synthetic SQLite database. The fixture now uses an unpooled connection, and the final runs passed its migration assertions and cleanup. The Hub pairing error did not reproduce. An initial build flagged an xUnit analyzer rule for an assertion, which was corrected before the successful Release builds.

The rendered previews cover the four specified output sizes, the idle workspace and the selected disk. The fixture checks 100, 125 and 150 percent layout transforms, individual module selection, disk selection, and primary horizontal overflow. The selected-disk preview shows separate E: and F: usage. The 1280 × 720 layout can require vertical scrolling. Larger synthetic canvases retain the viewport constraints of the render host. No production application or real device diagnostics ran. Physical display, connected Workbench and hardware acceptance remain pending. See [previews and owner acceptance](DIAGRAM_FIRST.md).
## D06.2.1 development checkpoint

Both Release builds passed with zero warnings and errors. The application suite passed 167/168 and diagnostics passed 229/229 in both solutions, for 397 unique tests. The earlier polish run had the same counts. The only test failure was the known DPAPI profile-context test. The intermittent Hub pairing error did not reproduce. The existing synthetic tests covered explicit inventory, selection without acquisition, case and session authorization, finding retention, and unknown usage.

The refreshed synthetic previews show stronger selection, more readable RAM labels, and contrasting volume usage bars. No production application or actual diagnostic was run. See [home acceptance](HOME_ACCEPTANCE.md).


## D06.3 Thermal Mode verification

Starting checkpoint was a1936e9757d26c74d074a2507bb03eefef2e0015. The local and origin-tracking references agreed. The worktree was clean on inspection, including KNOWLEDGE_ENGINE.md. The D06.2.1 baseline comprised 397 unique tests.

| Check | Result |
| --- | --- |
| Main solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution tests | 231 passed of 231 |
| Main solution tests | 231 of 231 diagnostics and 167 of 168 application tests passed |
| Unique total | 398 passed of 399, one known failure |

Both test commands used session-scoped DOTNET_ROLL_FORWARD=Major. The existing DpapiProtectsConfigurationBytesOnWindows failure reproduced because the Windows user profile was unavailable to DPAPI in this context. The intermittent Hub pairing I/O failure did not reproduce. An intermediate build caught an invalid elapsed-time format escape, an inventory-local name collision, and an incompatible dependency from source-linked Workbench code. Each was corrected before the final clean builds. The synthetic review also uncovered clipped memory labels, which were corrected.

The diagnostic suite includes two new cases for exact storage association and Workbench local progress, cancellation and session cleanup. The existing synthetic WPF fixture now checks explicit start, duplicate start suppression, unchanged component controls, missing values, stale readings, statistics, bounds, and stop. Labelled Center captures cover all four requested dimensions and include the selected GPU, selected storage, unavailable CPU, stale and stopped states, and a two-series chart. See [previews](thermal-previews) and [physical acceptance](THERMAL_MODE.md#physical-acceptance). Workbench acquisition was exercised through the test bridge with an injected backend. No production application launch, real hardware acquisition, or live inference was part of this verification.


## D06.4 Diagnostic Sequence Engine

The starting worktree was clean on feature/thermal-mode. HEAD and the live origin ref both resolved to 2bd274aaa4813374a7df607eb27a300bc2b4cd4a. D06.4 changes are left uncommitted on feature/diagnostic-sequence-engine.

| Check | Result |
| --- | --- |
| Main solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics test solution | 238 passed of 238 |
| Main test solution | 238 diagnostics passed and 167 of 168 application tests passed |
| Unique total | 405 passed of 406, one known failure |

Both test commands used session-scoped DOTNET_ROLL_FORWARD=Major. The existing DpapiProtectsConfigurationBytesOnWindows failure reproduced due to the Windows profile context. The intermittent Hub pairing I/O failure did not reproduce. An intermediate build caught a possible null session dereference in the summary-save path. The path now requires a currently approved session before submission.

Seven new focused tests cover deterministic expansion, stale identity, pause, cancellation, duplicate prevention, session interruption, unavailable and denied operations, critical findings, Center execution and exact Workbench permit routing. The existing synthetic WPF test also renders plan, running inventory, waiting consent, SMART, retained critical findings, pause, cancellation, unsupported coverage and the final log. [Twelve labelled previews](sequence-previews) include summaries at all four requested resolutions. The synthetic window can leave unused space at dimensions beyond the host display. Scrollable regions were checked for horizontal overflow.

Verification used mocked providers and the existing synthetic application fixture. Workbench permit dispatch was tested through the shared collector and runner bridge. Real hardware, native process execution, production graphical launch, external AI, and physical Workbench acceptance were outside verification. [Physical acceptance procedure](DIAGNOSTIC_SEQUENCE_ENGINE.md#physical-acceptance)


## M09 Controlled Command Execution Engine

The starting worktree was clean. HEAD and the live origin ref for feature/diagnostic-sequence-engine resolved to 04f2eaa83fbdb6f5714a782553216de700a44b2f. M09 work is uncommitted on feature/command-execution-engine.

| Check | Result |
| --- | --- |
| Main solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution, Release | Build succeeded, zero warnings and errors |
| Independent diagnostics tests | 247 of 247 passed |
| Main solution tests | 247 of 247 diagnostics and 168 of 169 application tests passed |
| Unique total | 415 of 416 passed |

Both test runs used session-scoped DOTNET_ROLL_FORWARD=Major. The existing DpapiProtectsConfigurationBytesOnWindows failure reproduced due to the Windows profile context. The intermittent Hub pairing I/O failure did not reproduce. The new tests exercise a fake process, typed argument rejection, privilege, case/session binding, claim and replay, bounded stdout and stderr, interpretation, timeout, cancellation, optional sequence composition, reviewed summary validation, and deduplicated persistence over isolated loopback. Existing simulated AI and outgoing-review tests remain in the full suite. Production process startup was not invoked.

The [eight synthetic previews](command-previews) show a registry-derived catalogue and approval/evidence examples at the four requested sizes, and the actual command-result controls using synthetic streaming, success, failure and cancellation states. They do not establish native execution, whole-Workbench visual acceptance or behavior on physical Windows targets. See the [physical acceptance procedure](../COMMAND_EXECUTION_ENGINE.md#physical-acceptance).


## M09.1 Persistent Workflow Engine

Starting worktree was clean. HEAD and the live origin ref for feature/command-execution-engine both resolved to 025bafe9491a0871ccfef30a2e59f502b4d8094f. M09.1 changes remain uncommitted on feature/workflow-engine.

| Check | Result |
| --- | --- |
| Main solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution, Release | Build succeeded, zero warnings and errors |
| Independent diagnostics tests | 247 of 247 passed |
| Main solution tests | 247 of 247 diagnostics and 180 of 181 application tests passed |
| Unique total | 427 of 428 passed |

Tests used session-scoped DOTNET_ROLL_FORWARD=Major. The existing DpapiProtectsConfigurationBytesOnWindows failure reproduced due to profile context. The intermittent Hub pairing I/O failure did not reproduce. An initial restore rejected a redundant ProtectedData package reference, which was removed because the target framework already supplies it. With the NuGet vulnerability feed unreachable, cached dependencies were restored using NuGetAudit=false for that invocation only. No package or project audit setting was changed. Release builds then used --no-restore.

Twelve new tests cover deterministic planning, durable reopen, unknown intent, fresh and expired authorization, case and target isolation, stale revisions and definitions, critical storage, leftover checkpoint drafts, fake reboot recovery/expiry and case-scoped reviewed Hub summaries. Fifteen synthetic WPF previews cover the requested states and four layout sizes. The previews use the actual WorkflowWindow controls with synthetic state and do not render a live Workbench repair session. No production application, native diagnostic command, actual reboot, scheduled task or live AI was used. The production DPAPI target marker and physical restart are part of the pending [acceptance procedure](../WORKFLOW_ENGINE.md#acceptance).


## M09.2 New PC preparation

Starting worktree was clean. HEAD and the live origin ref for feature/workflow-engine both resolved to 65d1fb17a095d36cda2f2cea28006a1d46059af8. M09.2 changes are uncommitted on feature/new-pc-preparation.

| Check | Result |
| --- | --- |
| Main solution, Release | Build succeeded, zero warnings and errors |
| Diagnostics solution, Release | Build succeeded, zero warnings and errors |
| Independent diagnostics tests | 247 of 247 passed |
| Main solution tests | 247 of 247 diagnostics and 192 of 193 application tests passed |
| Unique total | 439 of 440 passed |

Tests used session-scoped DOTNET_ROLL_FORWARD=Major. The existing DpapiProtectsConfigurationBytesOnWindows failure reproduced due to the Windows profile context. The intermittent Hub pairing I/O failure did not reproduce. Normal NuGet audit restore was attempted and failed with NU1900 because the NuGet service index was unavailable in this environment. Cached packages were restored once with NuGetAudit=false and subsequent Release builds used --no-restore. No audit or package setting was changed in the repository.

Twelve new cases exercise deterministic options and exclusive Office selection, production gates, prepared-case recovery, reboot hold and manual resume, insufficient storage, lease/archival compatibility, distinct failed state, readiness rejection, approved update identity and revision, partial/reboot-needed results, cycle limits, exact software identity and independent installation verification using fake providers. Existing M09.1 reboot and repair-session tests also ran. The [fifteen labelled previews](new-pc-previews) show synthetic procedure controls and simulated operation states, including configuration at the four requested resolutions. No production application, real storage or hardware acquisition, native diagnostic command, Windows Update action, installation, reboot, registration or live AI was used. [Physical acceptance checklist](../NEW_PC_PREPARATION.md#acceptance-checklist-on-an-authorized-lab-target)

## M09.3 notebook optimization

M09.3 Release builds passed for both solutions with zero errors and warnings after restore. The normal NuGet audit attempt returned NU1900 because the advisory endpoint was unreachable. One restore used `-p:NuGetAudit=false`; repository auditing configuration is unchanged. Diagnostics passed 247/247 both standalone and in the main solution. Core passed 201/202, including all nine notebook tests. The known DPAPI user profile-context failure was the sole failure. Unique total 448/449 passed. Tests used a session-scoped `DOTNET_ROLL_FORWARD=Major`. Previews are synthetic. Intermittent pairing, native execution acceptance, and physical and final visual acceptance remain open.


## Persistent portable workspace and documented device profiles - 2026-12-06

Root solution Debug build: zero warnings and errors. Normal restore with NuGet auditing enabled succeeded. Root solution tests: 202 Core, 252 Diagnostics, one Workbench UI integration test; **455/455 unique tests passed, zero skipped**. No live inference, native commands or hardware acquisition ran.

The new UI suite instantiates the actual Workbench window with a generic WPF Application, synthetic presentation state and collector delegates that must remain uncalled. It covers retained case/chat/draft/selection during tab changes, five viewport sizes, 100/125/150 percent layout transforms, individual module selection in the documented profile, source caption bounds, zoom scrolling, focusable dividers and binding errors. Profile tests require exact manufacturer/model and reject invalid geometry, duplicate part IDs and missing source provenance. The source ASUS page was visually inspected; original vectors and bounded JSON are packaged, not upstream document assets. Runtime internet lookup and notebook profiles remain unimplemented.

An unpaired production Workbench was launched and inspected through Computer Use. Keyboard Alt+M selected Monitoring while case and chat panels remained visible. No connection/pairing was attempted, and the owned window was closed. This is not physical multi-device, mixed-DPI or live-provider acceptance. Synthetic review images: [workspace overview](workspace-previews/workspace-1280x720.png), [documented board](workspace-previews/documented-board-1920x1080.png), [documented board zoom](workspace-previews/documented-board-zoom-1920x1080.png).

Implementation and limitations: [workspace](../WORKSPACE_LAYOUT.md), [device research](../DEVICE_DIAGRAM_RESEARCH.md).


## Configurable hardware suites and final consolidation - 2026-12-06

The later complete Release verification passed **533/533 unique tests**: 247 Core, 285 Diagnostics and one actual Workbench WPF integration suite, zero skipped. Both solutions build without warnings/errors; Core and the disposable worker are explicit projects in the focused diagnostic solution so Release does not select a Debug worker. Five offline Python catalogue-tool checks passed separately. Strict protocol/grants, first fault, incomplete/cancelled evidence, cleanup and monitoring/load UI gates are covered. Tiny real worker probes are limited to 16 MiB virtual RAM, one CPU worker for one second and cancellation. The published worker completed the RAM/CPU probes without DOTNET_ROOT; actual AWE reported missing assigned privilege and never fell back. No full-memory or prolonged stress, real repair command or live inference is claimed.

Current capabilities, packaging and remaining acceptance: [hardware checkpoint](../HARDWARE_CHECKPOINT_20261206.md), [operation guide](../HARDWARE_VERIFICATION.md). Earlier counts and branch statements above remain historical.
