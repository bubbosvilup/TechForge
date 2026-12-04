# Diagram First

The diagnostic workspace opens with **Analizza**. In Diagnostic Center it reads the hardware inventory and enumerates storage. Workbench sends the two existing inventory selections through the active repair session. Both hosts keep additional operations behind explicit actions. The workspace explains the scope of inventory before the operator runs it.

## Shared presentation

`ComponentTopology`, `ComponentIllustration`, `ComponentPresentation` and `AdaptiveOverviewPanel` are linked into both WPF hosts from a single source. `IDiagramContext` supplies the component collection and current selection. Diagnostic Center projects the engine's local evidence. Workbench builds the same presentation from bounded case evidence in the active Workbench session and clears it on disconnect. Core and AI have no WPF dependency.

On a wide layout the schematic receives 68 percent of the workspace. On narrow layouts details follow the schematic vertically. Component buttons support keyboard focus and the standard WPF activation keys. CPU, graphics, motherboard, physical RAM, storage, and available system or power evidence appear in the same logical schematic. RAM modules have individual controls. An OS memory counter remains part of the aggregate. Desktop power may appear as an unidentified position when the system reports desktop form factor. Graphics uses an adapter illustration without implying a physical expansion slot.

## Storage and authorization

Each enumerated disk uses its existing opaque handle. The diagram displays the reported capacity and associated letters. Usage bars require reported total and used values and omit volume capacity shared by multiple disks. Selecting a disk updates the panel and may advertise the existing scoped capability. Collection still requires an action. Diagnostic Center uses the local storage inspector commands. Workbench uses the existing Hub permit and local execution checks with the exact disk and inventory execution IDs.

Inventory leaves health unverified. Local scoped findings and unverified remote observations retain their provenance. The native identity checks, protocol allowlists and approval gates are unchanged. Case evidence from earlier snapshots remains accessible in its original case. Workbench has bounded table summaries and the full local native evidence remains in Diagnostic Center. Initial selection and progress never start SMART.

Inventory adapters cannot map every reported GPU to a sensor device. Unmatched readings remain available through the existing sensor tools and do not become values on a named GPU. Storage usage may require vertical scrolling at a short viewport. The synthetic window renders the Diagnostic Center host and the shared control. Native Workbench window and physical display acceptance remain pending.

## Later modes

The sequence view can project operation progress independently of finding severity, and a future procedure can supply step status and actions without replacing the schematic or bypassing the engine.

## Synthetic previews

The fixture instantiates a generic WPF application and uses injected evidence. The following preview copies are included for checkpoint review and depict synthetic data only.

- [1280 × 720](previews/overview-1280x720.png)
- [1920 × 1080](previews/overview-1920x1080.png)
- [2560 × 1440](previews/overview-2560x1440.png)
- [3440 × 1440](previews/overview-3440x1440.png)
- [Selected disk](previews/disk-context-1920x1080.png)
- [Initial state](previews/empty.png)

Set `TECHFORGE_SYNTHETIC_PREVIEWS` to an isolated output directory and run the visual acceptance fixture to regenerate the previews. The fixture also exercises 100, 125 and 150 percent layout transforms. WPF window limits in the render host can affect the viewport.

## Owner acceptance

The [home acceptance checklist](HOME_ACCEPTANCE.md) includes branch retrieval, Release build and test commands, launch commands, and privilege guidance.

On an authorized test computer, open Diagnostic Center and verify it starts idle. Run **Analizza**, navigate the schematic by keyboard, and select each physical RAM module and each disk. Compare volume associations and usage with the Windows inventory. Review a disk action and cancel it before approval, then perform an explicitly authorized test. Confirm the panel distinguishes reported health, incomplete evidence and previous findings. Pair Workbench on the repair computer, repeat the selection checks, and verify that disconnect and inventory refresh invalidate the previous execution selection. Check the sizes and scaling settings used on the actual displays. Physical monitor, real device and provider acceptance remain pending.


D06.3 adds thermal labels, source-qualified contextual readings, and history directly below the schematic, as described in [Thermal Mode](THERMAL_MODE.md).
