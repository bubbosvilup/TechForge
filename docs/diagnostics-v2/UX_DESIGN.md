# Diagnostic Center UX design — iteration 2

This document describes the current visual architecture and supersedes iteration 1's component-card strip. The first redesign was inspected by the owner and was not accepted. The second iteration is prepared for visual review; no owner acceptance is claimed.

## Composition

Panoramica and Hardware share one computer workspace, preserving selection and acquired state when navigating. A centered 1760-DIP maximum content width keeps an ultrawide window from stretching small elements across the display. The header shows a useful computer model or motherboard fallback, concise CPU/RAM summary, inventory freshness and the primary inventory-only action.

`AdaptiveOverviewPanel` arranges a 60/40 schematic/detail composition with a 24-DIP gap at content widths of at least 1080 DIP. Below that it stacks the same two views vertically. The right panel presents the selected model, health, freshness, key measurements, module inspection and contextual telemetry. Storage and batteries are separate selectable illustrated nodes below the motherboard schematic. Disk capacity is a 32-DIP primary value, distinct from model and reliably established media/interface information.

`ComponentTopology` is a native WPF Canvas/Viewbox schematic with a motherboard background, CPU package, RAM bank and graphics circuit illustrations. It is not a WrapPanel of component cards. CPU, memory, motherboard and every GPU have keyboard-focusable native buttons, automation names and selection outlines. `ComponentIllustration` draws original WPF vectors; there are no stock assets, fans, inferred cables, detected slot positions or inferred empty slots. The drawings are logical symbols, not physical measurements. Storage uses a generic enclosure symbol rather than implying an HDD platter for an SSD.

The schematic's internal layout also adapts: at 900 DIP of schematic width it uses a wider landscape board and pairs multiple GPUs on a row. At smaller widths GPU illustrations use separate rows. Additional reported CPU packages or GPUs extend the schematic rather than inventing physical slots. RAM graphics use the actual reported module count; an unsupported query does not create a module. Battery nodes exist only when supported inventory observations establish them. The schematic has a 600-DIP height ceiling and remains vector-scalable. Unknown/missing information stays unavailable.

Important models use approximately 24–28 DIP, headings 32 DIP and key values 25–32 DIP. Primary CPU names remain on one line in the schematic with an original-value tooltip/details. Narrow layouts scroll vertically. Optional technical grids may scroll horizontally; primary views may not. The native application still has the bounded monitor settings dialog and existing access-profile configuration. Backend explanations and general limitations are consolidated in one contextual availability expander. They are not repeated on every sensor card.

## Normalization and RAM grouping

`HardwareDisplay.IsUsefulName` recognizes case/punctuation variants of System Product Name, Default String and To Be Filled By O.E.M., among other explicit generic values. The header prefers a useful computer model, then a useful motherboard model, then a neutral computer label. Processor display normalization removes generation prefixes, trademark markers and the appended @ clock suffix while preserving the processor family/model. Exact original identifiers remain in evidence and selected-component technical details. Storage removes only recognized Windows display suffixes; neither capacity nor media type is inferred from a name.

`ComponentProjector.Create` remains a per-source technical projection. `CreateOverview` creates one primary memory section with child module presentations and the original distinct observations. It does not merge hardware IDs or manufacture a new physical module from an OS summary. For four reported 8-GiB DDR4 modules it shows 32 GiB DDR4 and 4 x 8 GiB. Memory uses explicit binary GiB; storage uses decimal GB/TB. Exact source bytes remain available.

Installed capacity from modules, OS-visible capacity, available memory and firmware-reported configured MHz are separate measurements. Missing module capacities do not produce an exact summed total. A total reported by the OS remains explicitly OS-reported when physical module coverage is incomplete. Mixed memory types/speeds remain distinguishable. Individual module inspection retains its original hardware/message-independent evidence identity, slot label, manufacturer, part number and other original properties. It does not imply actual frequency, transfer rate or an XMP conclusion.

## Sensor meanings and identities

`SensorMetric` follows actual sensor hardware-parent references to the provider's device root. GPU labels include a provider device ordinal and model, so two identically named GPUs remain distinct. No WMI/provider device join is performed by matching model names.

For the existing NVIDIA source keys, core temperature, hotspot, GPU utilization and memory-controller utilization have separate meanings. Framebuffer total/used/free observations form one VRAM summary with all three original readings retained. Unsupported hotspot remains unavailable; no new query is enabled. GPU telemetry groups in selected details stay explicitly provider-scoped and expandable, avoiding an implied association to the selected WMI GPU. CPU load and clock aggregation remain labelled system scope; different utilization readings are not averaged. CPU clocks retain the mean/range of available reported MHz readings and each logical reading in technical details. Useful supported observations appear in the overview; other readings remain in contextual details and the searchable/filterable technical table.

## Presentation state and investigation

The owner observed a Hardware view containing only disks until inventory was collected again. Inspection established several relevant code paths, not a proven reconstruction of the owner's exact sequence:

- Storage can legitimately be enumerated before general inventory; iteration 1 populated only disk nodes without an adequate explanation.
- Any inventory result, including an empty/failed result, previously replaced the stored inventory.
- Changing access profiles previously cleared the last sensor result.
- Each sensor snapshot replaced the previous presentation, losing other collected scopes in summaries.

The current header explicitly says when inventory has not been collected and offers the inventory action. A completed nonempty inventory can replace the prior inventory; a partial initial inventory is retained as partial, and a failed/incomplete refresh preserves the earlier inventory with an explicit notice. It does not correlate a partial rescan's newly generated IDs by model name.

`SensorPresentationState` retains readings by provider sensor ID, hardware parent relationships, original timestamps and source execution IDs. Other scopes survive a filtered snapshot, navigation, profile change or empty/rejected result. A new reading updates the same sensor only by its explicit ID and timestamp. Original engine results are not overwritten or synthesized into a fake merged DiagnosticResult. Export remains the last original execution, labelled accordingly. This is session state, not disk persistence or durable case integration. Provider identity/reordering limitations remain; nothing claims that an enumeration-based GPU identity is stable across hotplug.

Inventory, sensor state and the storage view model coexist. Storage remains an independent authoritative session catalog; once explicitly enumerated, its nodes replace only the WMI disk presentations without any name-based join. Previously acquired CPU/RAM/GPU/motherboard inventory stays. Existing storage findings, original references and freshness behavior are preserved. Observation age is visible and does not erase critical findings. Identification alone never produces a green health classification.

## Scope and future integration

Iteration 2 changes Center presentation, UI state, synthetic tests and documentation only. It adds no transport, driver, native ATA/NVMe command, SMART rule, authorization change, benchmark gate change, provider SDK or public tool contract. Workbench, Hub, main application, D06.1 and AI integrations are untouched in this iteration. Earlier engine changes on this uncommitted feature branch belong to iteration 1.

Future Workbench integration should consume provider-neutral results and preserve evidence/execution references. These Center classes are UI presentation models, not new Hub authorization or engine contracts. Potential merge surfaces remain Center views/view models and documentation. No commit, push or merge is performed before owner review.

## Visual verification

See [UX_ITERATION_2.md](UX_ITERATION_2.md) for exact renders and verification. Synthetic previews use an obvious banner and test-only fixtures. The native application is opened idle without collecting real hardware. Layout-transform checks approximate DPI behavior; actual physical monitor DPI and real hardware acceptance remain separate owner checks.
