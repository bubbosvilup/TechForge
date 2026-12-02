# Acceptance findings and staged review

## Evidence boundaries

The owner reported the 2026-12-01 integration baseline at `10ea5cb80a42542c57b1d5cf1a23bf6ae843ea25`: main 166/166, diagnostics 167/167, both applications launched, previous DPAPI failure not reproduced. These are owner acceptance observations, not live queries performed during this work.

Reported working: Windows inventory, CPU load/reported-frequency sampling, physical memory, NVIDIA RTX 5060 Ti identification and advanced backend recognition, ten valid monitoring samples, SATA enumeration, firmware, physical/logical sector sizes, volume association and elevated ATA SMART acquisition.

Reported failures/limitations: standard-process ATA UnauthorizedAccessException, unusable/unassociated Windows reliability counters, incomplete SMART decoding and unknown health despite acquisition. UX findings included raw WMI names, byte integers/SMBIOS 26, dense tables, mixed language, truncated sensors, horizontal scrolling, exposed internal limits, long backend paragraphs, no topology and fragmented storage actions.

## Addressed in this branch

- Overview-first dark Italian UI with original selectable vector component map, concise details, grouped memory summary and no initial collection.
- Human capacity units, DDR4 normalization, configured-speed wording, CPU clock aggregation and multiple-device presentation; unknown values remain unknown.
- Monitoring summaries, duration/interval dialog, secondary profiles, expandable searchable/type-filtered technical tables and graphs; no internal JSON budget in primary UI.
- Disk cards, coordinated analysis, readable capacity/temperature/hours/cycles/wear, logical used/free volume bars and populated protocol-specific technical sections.
- Standard-process ATA privilege guidance before direct access; explicit local consent still required for elevated/direct operations. No auto elevation or new privileged service.
- Narrow HGST/firmware interpretation, raw preservation, conservative health coverage and historical finding retention. See SMART_INTERPRETATION.md.
- More precise Windows counter failure messages and bidirectional relationship validation. The actual provider failure remains unconfirmed, not claimed fixed by mocks.
- Benchmark remains visibly unavailable. All existing production gates remain.

## Verification actually performed

SDK 10.0.404 was downloaded to `%TEMP%\techforge-dotnet-sdk` because the system dotnet host had no discoverable SDK. No global installation, registry edit or repository SDK change was made. Both solutions built with zero warnings/errors. Main tests: 166/166. Diagnostic tests: 207/207 (40 additional cases, total 373). No skipped tests. Original tests retained.

Synthetic WPF rendering exercises initial/populated overview, selection, CPU/RAM/GPU/motherboard details, multiple disk cards, SMART/NVMe display and benchmark unavailable. Layout checks use 780x580, 980x720 and 1220x850 with 100/125/150 percent layout transforms. The test generates labelled PNGs in `%TEMP%\TechForge-UX-synthetic-previews`, with no production fixture injection. Technical grids may scroll horizontally; primary scroll viewers must not. These checks are layout/rendering verification, not physical monitor DPI or real device acceptance.

Both real graphical executables were launched idle. Main app used a new isolated temporary data root and remained AI-unconfigured. Native UI inspection checked diagnostic initial state, Storage and the unavailable Benchmark page; Alt+B navigation worked. No inventory, sensor, direct-disk, elevated or paid-provider operation was executed. No customer data was used. The computer-use skill was used only for idle window inspection/navigation.

During implementation, synthetic rendering caught page DataContext/visibility and volume-bar binding defects, which were corrected. A build while the inspected diagnostic executable was open failed on a locked apphost; it was closed and the build repeated. Do not mistake stale no-build test output after a failed build for final validation.

## Owner acceptance stages (not yet executed on real hardware)

1. Start the Center normally. Confirm the empty state, no automatic scan, comfortable text and navigation by keyboard.
2. Explicitly approve a real hardware acceptance session before pressing Rileva computer. Confirm actual computer model, CPU, module count/type, all graphics adapters, motherboard and disks; every node must select its corresponding detail. Identification must remain grey/non verified. Verify no inferred empty slots or physical connections.
3. Hardware: inspect CPU aggregate load/reported frequency; expand logical frequencies. Inspect RAM modules, reported slots/configured MHz, GPU readings and unavailable values. Choose profile deliberately, configure duration/interval, authorize bounded monitoring, then stop. Confirm missing sensors remain dashes and backend failures are accessible.
4. Storage: explicitly detect disks, select each disk, inspect model/capacity/firmware/media/transport and logical volume bars. Confirm disks with identical models never share measurements by name. Unknown usage must hide the bar. Expand original evidence only as needed.
5. In a standard process, use Analizza disco on ATA. Confirm Windows-only data and actionable administrative guidance, with no silent UAC launch. Save/close; manually launch the Center with Run as administrator and normal Windows UAC only if authorized. Repeat explicit analysis with local disk-specific consent. Confirm expected wake-up/no-write scope.
6. Compare actual full HGST SMART evidence with raw export and the narrow interpretation profile. Confirm current C2 temperature, available 09/0C values and 05/C5/C6 coverage. Do not accept min/max, C1/C4/C7 counts or SSD wear without further validated rules. Zero selected counters alone must not qualify a partial table as healthy.
7. Use synthetic isolated previews/tests for warning/critical cases; do not manufacture a fault on real hardware. Confirm the prior finding and source survive another running/cancelled analysis. Check unavailable/invalid protocol cases and secondary errors.
8. Confirm benchmark unavailable explanation and disabled execution. No EULA/integrity/file-lease bypass, synthetic result or new stress domain.
9. Inspect normal/maximized/minimum window sizes and actual Windows 100/125/150 percent DPI, keyboard focus, dropdown keyboard selection, page scrolling and long model labels. Native multi-monitor DPI behavior remains pending owner review.

## Remaining limits

No additional real hardware acceptance or elevated acquisition was authorized/executed. Windows reliability provider failure may persist even with correct relationships. GPU/CPU temperatures depend on existing approved backends; blocked LHM/PawnIO/Professional paths stay blocked. Cross-provider identity remains explicit rather than guessed. The schematic is a logical vector map, not a physical motherboard drawing. ATA conversion is restricted to one exact model/firmware with rotational-media evidence. Other models/firmwares, SSD wear, min/max temperature and unvalidated historical counters remain unavailable/raw. Reports are session-scoped, not durable case integration. DiskSpd remains blocked. D06.1 is not recreated, merged or modified.

## Superseding owner review: iteration 2

The owner inspected iteration 1 and did not accept its visual architecture: the vector-icon strip still resembled cards, ultrawide space was poorly balanced, text/model sizing was insufficient, generic firmware names were visible, RAM aggregates/modules were duplicated, capacities and details lacked hierarchy, NVIDIA labels were ambiguous and state appeared to disappear. Those observations supersede any implication that iteration-1 synthetic previews established visual acceptance.

Iteration 2 replaces that architecture and adds presentation/state regressions. Its actual implementation, four exact-size previews, 387-test verification and remaining owner/DPI/hardware review are recorded in [UX_ITERATION_2.md](UX_ITERATION_2.md). Native transport, SMART interpretation and safety policies are unchanged in this iteration. Source inspection identified relevant state-loss paths, but the owner's exact live sequence was not reproduced through new hardware queries. Owner acceptance remains pending.
