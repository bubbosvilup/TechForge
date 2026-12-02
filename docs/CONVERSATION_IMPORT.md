# Conversation import and knowledge migration

Open **Importa conversazioni** in the desktop app and choose a file. TechForge parses the selected file locally and stages it under the configured data root. Filter the preview by keyword or date and select the conversations you want to review. Technical suggestions are heuristics. Review the text and source roles before choosing a destination.

Queue message ranges to create independent repair cases, append to an existing writable case, or save a technical reference outside the repair archive. Multiple ranges from one conversation can go to different cases. Review the queued associations before committing. Pending image transfers can be retried from staging. Stages survive restarts. Re-enter any uncommitted range and destination choices after restarting.

## Supported sources

| Source | Behavior |
| --- | --- |
| ChatGPT conversation JSON or ZIP | Reads supported conversation mappings from standalone JSON or `conversations.json` and numbered conversation JSON files in an export. |
| HTML | Extracts passive text, including from legacy `chat.html`. The modern export viewer requires scripts, so select its ZIP or conversation JSON. Generic HTML has no inferred message roles or dates. |
| Markdown and plain text | Reads UTF-8 text. Generic documents have no inferred conversation structure or authorship. |
| PDF | Extracts embedded text with PdfPig 0.1.16 (Apache-2.0), up to 250 pages. Scanned pages require a separately prepared text source. Reading order can vary with PDF layout. |

ChatGPT imports follow the selected active node back through its parents. If the active node is absent, a unique leaf can identify the branch. Cycles, broken links and ambiguous branches are reported. Alternate branches are unavailable in the preview. Source message and node IDs, parent IDs, author roles, timestamps and attachment references are kept where present. Missing data stays unknown.

Supported ZIP images are local PNG or JPEG entries resolved by unambiguous archive references. The attachment service validates and preserves original image bytes. Missing or unsupported references remain visible as provenance. Standalone JSON never triggers a search of adjacent folders. Whole selected generic documents can retain their original bytes. Committing only a range retains the selected content.

The file limit is 48 MiB. ZIPs are capped at 4,000 entries, 24 MiB per entry and 160 MiB total declared expansion. Suspicious compression ratios, unsafe paths and duplicate entry names are rejected. Parsing also bounds extracted text and completed stages.

## Persistence and historical evidence

Additive SQLite schema v5 preserves existing cases and their history. The selected ranges, case associations, duplicate fingerprints and audit entries commit together. Image ingestion has durable retry records. Replaying a committed selection reuses the recorded association. An explicit merge deduplicates messages within the destination case. Conflicting source content preserves the existing record and requires review.

Imported roles are shown separately in case history. Import time, source message time and confirmed receipt time are independent. Imported cases without confirmed receipt are excluded from received-period counts. Imported cases are excluded from repair duration statistics. Imported conversations and analysis proposals do not establish verified diagnoses, interventions or outcomes. A technician can select an imported user statement for reviewed, source-linked reported evidence. Qualifying evidence can then participate in existing knowledge and historical retrieval. Technical references can be found locally and do not enter repair counts.

## Acceptance on an authorized test computer

1. Use a disposable TechForge data root, a synthetic ChatGPT export with two devices in one conversation and an unrelated personal conversation, and a small set of synthetic supported files.
2. Stage the ZIP. Inspect the active branch, source roles, timestamps and an image. Verify that unrelated conversations have no case or reference association. Exercise keyboard navigation, resizing and display scaling in the preview.
3. Split the repair history into two message ranges, create two cases, and merge another conversation into an existing case. Confirm that each case contains only its selected messages and that provenance opens the expected source.
4. Repeat the import. Check for duplicate counts, unchanged message counts and preserved source dates. Verify that a missing image is explained and that the supported image is associated with its source message.
5. Save a technical reference and find it locally from Intelligence. Compare received-period and duration counts before and after import, then confirm a receipt date and verify the corresponding received-period count.
6. Review an imported user excerpt and verify that a new case can retrieve the qualifying historical evidence with the correct source. Confirm that imported assistant text does not create verified findings.
7. With separate authorization for a live provider, review the exact outgoing selection and continue an imported case. Exercise the optional analysis once and verify the selection and proposal provenance. Confirm the unrelated conversation and unselected images are absent from outgoing content.
8. Reopen TechForge and verify persisted cases, stages and any pending image transfers. Remove the test stage and check that committed evidence remains available.

Manual desktop and live provider acceptance remain pending. See [ChatGPT export guidance](https://help.openai.com/en/articles/7260999-exporting-your-chatgpt-history-and-data), [PdfPig package](https://www.nuget.org/packages/PdfPig/0.1.16) and [import privacy](IMPORT_PRIVACY.md).
