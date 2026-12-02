# UX iteration 2 — review record

Date: 2026-12-02. Branch: `feature/diagnostics-ux-and-fixes`. The owner's actual iteration-1 review was **not accepted**. This iteration is ready for another visual review; no acceptance is inferred from compilation or synthetic tests.

## Findings and changes

| Owner finding | Current behavior |
| --- | --- |
| Icon-card strip instead of schematic | Abstract motherboard with native vector CPU package, a grouped module bank and graphics circuit illustrations; selectable outlines and keyboard buttons |
| Ultrawide unused/stretched content | Centered maximum width 1760 DIP; 60/40 schematic/detail composition, vertically stacked below 1080 DIP |
| Small text / wrapped CPU name | 32-DIP heading, 24–28-DIP model labels and 25–32-DIP key values; normalized one-line CPU name, original identifier retained |
| System Product Name | Explicit placeholder recognition; useful motherboard fallback or neutral computer label |
| Five RAM components | One memory group; four reported modules drawn inside it; OS counters kept separately from module identities |
| Tiny disk capacity | Separate disk nodes/cards with a 32-DIP capacity; independent disk state and available temperature |
| Wide sparse details | Dedicated right column with key measurements, selected-module inspection and provider-scoped telemetry |
| Ambiguous NVIDIA labels | Core temperature, hotspot, GPU/controller loads and grouped VRAM meanings distinguished; parent device names/IDs retained |
| Repeated disclaimers | One contextual availability section; measurement-specific explanations remain tooltips/technical data |
| Hardware temporarily showed disks only | Explicit inventory-not-collected state, preservation of earlier inventory after failed refresh and retained readings across scopes/profile/navigation |

The exact real sequence behind the last finding was not reproduced by performing hardware queries. Source inspection established the relevant state-loss/initial-empty paths; synthetic regression checks cover them. See [UX_DESIGN.md](UX_DESIGN.md).

## Synthetic rendered previews

Every image is explicitly labelled synthetic design data. Example model names and readings are fixtures, not a new scan of the owner's workstation. These are native WPF vector renders of the content at the exact requested pixel dimensions, with no native window chrome. They do not prove physical per-monitor DPI behavior.

- [1280 x 720](synthetic-previews/overview-1280x720.png)
- [1920 x 1080](synthetic-previews/overview-1920x1080.png)
- [2560 x 1440](synthetic-previews/overview-2560x1440.png)
- [3440 x 1440](synthetic-previews/overview-3440x1440.png)
- [RAM detail](synthetic-previews/memory.png)
- [Initial idle design state](synthetic-previews/empty.png)

The rendered images were inspected directly. An initially over-tall two-GPU composition was corrected to a landscape arrangement at wide widths. The 1280x720 view retains readable text and vertical scrolling; it does not attempt to fit all evidence above the fold. At ultrawide sizes the composition stays centered and bounded. The full motherboard symbol, selected details and independent disk capacities are visible in the larger previews. Additional sensor observations remain below the main composition or inside selected-component telemetry.

## Verification

- Main solution: build succeeded with zero warnings/errors; 166/166 tests passed.
- Diagnostics solution: build succeeded with zero warnings/errors; 221/221 tests passed.
- Total: **387/387**, preserving the 373-test baseline with **14 new regression cases**.
- Existing WPF acceptance test now also checks exact requested preview sizes, 60/40 arrangement, stacking, maximum width, primary horizontal overflow and schematic-button selection. Its old ten-flat-node expectation was intentionally updated to seven primary groups with four child RAM modules, matching the required grouping.
- Other focused cases cover placeholder variants, processor-name normalization, original identifier retention, mixed/missing RAM coverage, unsupported module queries, inventory/sensor/storage coexistence, failed inventory refresh, profile/navigation state, NVIDIA semantics/identical names and source execution retention.
- Automated rendering uses a unique isolated directory under `%TEMP%\TechForge-UX-synthetic-previews\<run-id>`. No production fixture registration or real hardware collection.
- Native Diagnostic Center is opened idle for review. Actual hardware, elevated operations and per-monitor DPI acceptance remain pending explicit owner authorization/review.

No new SMART interpretation, native transport, access policy, authorization, benchmark execution gate, public contract, Hub or Workbench change is made in this iteration. Existing safety restrictions remain. No commit, push or merge.

## Review procedure

Open the current idle Center. Check the initial composition and keyboard navigation. Review the labelled renders for populated state without requesting any real collection. Check the board/package/module illustrations, memory grouping and selected details, then inspect the four sizes and RAM detail. For real data, separately authorize inventory or sensor collection before pressing their actions. Confirm actual computer-name fallback, reported module count, storage capacity, NVIDIA meanings and retained observations across navigation/profile changes. Owner visual acceptance and actual Windows DPI testing remain outstanding.

Launch from repository root:

```powershell
& "$env:TEMP\techforge-dotnet-sdk\dotnet.exe" run --no-build --project src/TechForge.Diagnostics.Center
```

The temporary SDK is 10.0.404; the system dotnet host did not have a discoverable SDK in this session. No global installation or repository SDK change was made.
