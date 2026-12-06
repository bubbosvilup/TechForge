# Portable TechForge workspace

## Implemented layout

The portable Windows Workbench now uses a persistent three-column shell: the authorized case on the left, the device and modular panels in the center, and the existing Hub-backed conversation on the right. The top tabs switch Details, Monitoring, Checks, Log and Catalogue below the diagram. Case, diagram, selection, message draft and conversation remain in place. Native keyboard-accessible splitters adjust both sidebars and the diagram/detail height; the window supports a compact column arrangement below 1200 DIPs and a minimum size of 960 × 600 DIPs. Diagram zoom supports an overview and scrollable enlargement.

This changes the existing client, not a demonstration chat or a second backend. Sending, inference review, cancellation, screenshots, investigations, selected-disk actions and procedures still invoke their original handlers and authorization contracts. Opening the window, changing a tab or selecting a component does not acquire hardware data. Unavailable tests remain explicitly unavailable. Temperature monitoring now uses one explicitly approved continuous session until Stop, disconnect, expiry or shutdown. Local history retains up to 300 points per sensor. Chat remains usable during this collection. One separately approved RAM/CPU suite may run alongside it; other local procedures require stopping the collection. Bounded collection remains an explicit standalone option.

## Product roles

- **Hub**: the existing App composition root and embedded Mobile server on the authorized office computer. It owns cases, original conversation, attachments, providers, credentials and authorization.
- **Portable TechForge**: the existing Windows Workbench on the repaired computer. Its left panel shows only the paired case. It cannot enumerate unrelated cases. Local acquisition/execution remains explicitly authorized.
- **Phone chat/photo client**: the existing responsive browser client connects to that same Hub. It does not depend on the repaired PC being powered on. The dedicated /capture/ chat/photo presentation uses the same Hub, pairing, consent, attachment ingestion and SSE history. No third backend or installed phone application was added.

The Hub desktop's existing full case list is retained. This iteration redesigns the portable workspace, not every Hub desktop page. Physical LAN, TLS, pairing, phone-camera and real diagnostic acceptance remain governed by [Hub networking](HUB_NETWORKING.md) and the [Alpha plan](ALPHA_ACCEPTANCE_PLAN.md).

## Verification

The complete solution contains three test suites. A test of the actual Workbench window uses synthetic case/message/component presentation with no Hub connection or hardware collector. It checks idle startup, tab changes, draft and selection retention, all four individual memory-module controls, documented-profile rendering, zoom, geometry at 960 × 640, 1280 × 720, 1920 × 1080, 2560 × 1440 and 3440 × 1440 DIPs, keyboard-focusable splitters, absence of unintended horizontal scrolling at overview scale, and binding errors. Layout transforms at 100%, 125% and 150% are supplementary checks, not physical mixed-DPI acceptance.

An idle production Workbench was launched without pairing. The native window and keyboard selection of Monitoring were inspected; no diagnostics, uploads or inference were invoked. The window was closed afterward. Full physical keyboard/focus, resize and mixed-DPI acceptance on lab devices remains pending.

Build and final test results belong in the accompanying verification record. Labelled synthetic review images are in [workspace previews](diagnostics-v2/workspace-previews). The owner authorized consolidation of this workspace and the subsequent hardware suites onto a single `main` branch. Current results are in [the hardware checkpoint](HARDWARE_CHECKPOINT_20261206.md).


## Reference catalogue and hardware checks

Catalogue searches run on Hub against public JSONL and a derived SQLite FTS5 index. Explicit PDF retrieval transmits the public manufacturer document URL, never case text or machine exports. Extracts carry source hash, acquisition UTC and PDF page; a changed fetched-document hash or invalid page range is rejected. See [catalogue format and retrieval](DEVICE_REFERENCE_CATALOG.md).

Checks now offers a locally approved 64 MiB process-memory read/write check: two passes, eight patterns, bounded cancellation and cleanup. This is not a full physical RAM test, DIMM localization, VRAM test or offline certification. Zero mismatches never marks the RAM healthy. It is manual-only and excluded from AI proposals and investigation scopes. The subsequent [configurable RAM/CPU suites](HARDWARE_VERIFICATION.md) add larger explicitly budgeted virtual or nonpaged AWE allocations, March/walking patterns, optional retention and a disposable worker; they retain those approval and evidence restrictions.

The first notebook schematic covers Lenovo ThinkPad T14 Gen 5 Intel machine types 21ML/21MM. Exact public SMBIOS manufacturer/model matching selects it. Marketing names, AMD types and T16 variants do not match. Documented slots remain separate from acquired modules.
