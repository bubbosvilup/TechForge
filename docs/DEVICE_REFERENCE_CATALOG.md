# Public device reference catalogue

## Scope and evidence

The December checkpoint contains **7,135 reference records**, **3,389 source snapshots**, eight manufacturer labels and 3,458 records with document links. These are models, configurations, historical variants and some joint-manual families, not 7,135 unique computers or verified interior layouts. Coverage is 4,159 source-listed identities, 206 page-verified identities and 2,770 document-verified identities. Exactly two original simplified geometry profiles have been visually reviewed; none attests an actual machine's revision or installed-slot mapping.

Manufacturer counts: ASUS 540, Apple 120, Dell 1,308, Framework 7, HP 2,368, historical IBM 158, Lenovo 2,611, Microsoft 23. Sources include official manufacturer sitemaps/product headings, Apple identification articles, current and withdrawn Lenovo PSREF books, Microsoft Surface guide listings and Framework guides. Missing manufacturers, old models and regional/SKU variants remain substantial. Service denial, rate limits and repeated timeouts are recorded as coverage limitations, not bypassed.

## Source format

UTF-8 `devices.jsonl` and `sources.jsonl` are the portable source of truth. Repository fragments live under `catalog/devices`; the delivery includes one merged pair and a standalone `TechForge-device-catalog.sqlite`. The [JSON schema](../catalog/device-reference.schema.json) describes each JSONL line. Runtime validation additionally checks manufacturer HTTPS hosts, source foreign keys, page ranges, UTC timestamps, coverage values and bounds.

Stable UUIDv5 identities use namespace `3cd5aa59-f2db-5fb7-81c3-417fd7596ee8`, a record type and a manufacturer/public product key. A source snapshot identity incorporates its URI and SHA-256. Source records retain retrieval UTC, HTTP status, byte length, role and redistribution scope. Dell bounded sitemap responses explicitly include `retrievalRange`; their hash attests that retrieved prefix, never an entire sitemap. Gzipped sitemap hashes cover the decoded response representation.

Device records preserve model-name origin, aliases, manufacturer key, kind, source references, document candidates, short source-reported capability fields and independent identity/specification/interior coverage. A document link does not mean its PDF was downloaded. PSREF slot/capacity facts describe possible model configurations, never installed hardware. Original PDFs, HTML, page images and research dependencies remain outside source control. No serial-number lookup or customer/hardware export corpus is used.

## Retrieval

Hub imports validated JSONL transactionally into a **derived SQLite FTS5 index**, separate from the case database. It records an input SHA-256 fingerprint and application ID `0x54464341`; an unknown database at the cache path is preserved. An interrupted or failed import preserves the prior index. Input hashes are rechecked before replacement. Sources are loaded once per instance; restart Hub or use a new CLI invocation after updating catalogue files.

Search normalizes case, accents and punctuation. It first requires all query tokens, then permits textual prefix/partial matching while retaining numeric generations, single-character model suffixes and platform terms such as Intel/AMD. It does not silently substitute another generation or assign a profile. Manufacturer/kind filters and a bounded result limit are available. Model selection and physical matching remain explicit.

Workbench's Catalogue tab searches this local Hub index. Explicit PDF retrieval accepts catalogue device/document GUIDs, not arbitrary client URLs. The Hub downloads only an approved manufacturer HTTPS PDF, blocks redirects, sends no case context/provider credentials, limits acquisition to 128 MiB/1,000 pages/8 MiB extracted text/120 seconds, and runs one acquisition at a time. Cached text stays under the configured data root. A fetched-document hash mismatch or stale page range is rejected. Returned passages carry source URI, SHA-256, retrieval UTC and PDF page. There is no OCR, automatic geometry extraction, automatic diagnosis or inference retry; scanned/complex PDFs may need visual consultation.

## Reproduction

```powershell
dotnet run --project tools/TechForge.Catalog.Cli -- validate --source catalog/devices --cache artifacts/catalog-check
dotnet run --project tools/TechForge.Catalog.Cli -- search --source catalog/devices --query "T14 Gen 5 Intel"
python -m unittest discover -s tools/device_catalog -p test_catalog_tools.py
```

The CLI also supports `document --device <guid> --document <guid> --query <terms>` for an explicitly selected PDF. An explicit source directory is mandatory. Automated provider and document-reader tests use mocks; a separate live public Lenovo PDF retrieval matched the reviewed source hash. That does not validate live inference or physical diagnostics.

Crawler/import tools are in `tools/device_catalog`. The sitemap crawler uses one worker per origin, robots groups and longest-match rules, minimum spacing, byte/time/deadline limits, resume journals and origin pauses for 403/429 or repeated failures. PDF outline research dependencies are pinned separately in `requirements-research.txt`; they are not application dependencies. Research inputs and journals live under ignored `artifacts/device-catalog-crawl`.

## Known limitations

This is a broad starting catalogue, not a complete worldwide database. Source-listed slugs can be rough; model variants and joint manuals can produce multiple references for one family. Most references lack service manuals, only two geometries have been reviewed, and no observed module/drive is automatically assigned to a physical slot. Manual text ranking is basic and may return contents/overview pages; citations and original figures must be checked. PDF parsing is cooperative and bounded, not a general document sandbox. Phone camera, LAN trust, real repair PCs, extended thermal monitoring and full/offline RAM testing still need acceptance on lab hardware.
