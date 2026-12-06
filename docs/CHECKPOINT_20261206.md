# Development delivery — 6 December 2026

This report records the earlier workspace/catalogue delivery. The subsequent owner-authorized diagnostic consolidation is documented in [the hardware checkpoint](HARDWARE_CHECKPOINT_20261206.md); branch and test figures below refer to that earlier state.

## Delivery status

This is an intermediate development checkpoint, not final diagnostic acceptance. The requested four-hour handoff was missed; the later status message incorrectly described the 18:17 Rome deadline as still future. Packaging and final verification were completed after the owner returned. Do not describe this as four uninterrupted hours of successful crawling or a complete worldwide model database.

The local delivery is `artifacts/checkpoint-20261206`: self-contained Windows x64 Hub and Workbench-USB folders, merged public JSONL, a standalone SQLite catalogue, coverage counts, instructions and SHA-256 manifest. Copy the entire Workbench-USB folder to a USB drive. The running Hub delivery preview uses an explicitly isolated temporary data root, not the laboratory's existing data. The test preview server used for browser verification was stopped.

## Implemented

- Persistent case/device/chat workspace with modular panels, splitters and zoom.
- Continuous monitoring until explicit Stop, disconnect, session expiry or shutdown; bounded rolling history and chat concurrency.
- Same-Hub phone chat/photo presentation with explicit pairing/operator approval, original-byte image ingestion, replay protection, revocation and reviewed AI consent.
- Hub public catalogue search and explicit manufacturer-PDF text retrieval with URL restrictions, bounds, source hash/page citations and rejection of changed fetched documents.
- Original simplified ASUS B560-A board and Lenovo ThinkPad T14 Gen 5 Intel 21ML/21MM notebook profiles. Ambiguous variants retain a logical fallback; acquired modules/drives are not assigned to physical slots automatically.
- Manual-only 64 MiB process-memory read/write check, two passes/eight patterns, exact one-use approval, cancellation/cleanup and limited-scope output. No automatic healthy-RAM classification.

## Build and tests

Release solution verification passed **484/484** tests: 222 Core, 261 Diagnostics and one Workbench WPF integration test; zero skipped. Release build output contains no warnings or errors. Five offline Python catalogue-tool checks passed. Both self-contained publishes completed. A temporary concurrent-publish file lock was resolved by publishing sequentially.

The actual published Workbench started disconnected, kept acquisition disabled, selected Checks via Alt+V and closed without collecting hardware. The published Hub started successfully with an isolated empty temporary archive. Synthetic WPF tests exercise viewport sizes from 960×640 through 3440×1440, draft/selection retention, diagram profiles, zoom, focusable splitters and binding errors; layout transforms are not physical mixed-DPI acceptance.

Phone acceptance used a real isolated loopback Hub with synthetic cases: browser pairing/operator approval, message persistence, synthetic PNG upload, unchecked AI-image inclusion and a 390px presentation. HTTP tests cover original-image replay, revocation and denied diagnostic execution. No physical phone/TLS acceptance or paid/live inference is claimed. A separate public Lenovo PDF download/extraction matched the reviewed document SHA-256; document-reader security tests use mocked HTTP.

## Catalogue

**7,135 reference records; 3,389 source snapshots; 3,458 references with document links; eight manufacturer labels.** Identity coverage: 4,159 source-listed, 206 page-verified and 2,770 document-verified. There are exactly two reviewed simplified geometry profiles. Records include variants and joint-document families and are not counts of unique machines or verified layouts. SQLite `quick_check` returned `ok`; the merged JSONL was revalidated through the production importer. See [format, provenance and retrieval](DEVICE_REFERENCE_CATALOG.md).

## Repository checks

Work remains uncommitted on `codex/workbench-workspace-layout`; no commit, push or merge was performed for this iteration. `git diff --check` passes. Source-path inventory found no credential/certificate/database candidates. Public source metadata, tests, documentation and labelled synthetic previews are retained; runtime binaries, derived databases, original research PDFs/HTML and temporary SDK/dependencies remain ignored outside source control. No actual customer records, hardware exports or browser/session credentials were used.

## Remaining limitations

The catalogue is incomplete and many entries are source-listed slugs. Most interior layouts are unavailable. PDF ranking is basic, scanned documents may require visual review, and extraction never establishes geometry or installed components. Full/offline RAM testing, VRAM and CPU/GPU stability workflows remain incomplete. Real repair-PC monitoring, long-duration/thermal behavior, physical mobile camera/background behavior and intended LAN certificate trust still require lab acceptance. No firewall/trust changes, default Internet exposure, customer-device service or arbitrary remote command execution were added.
