# Knowledge engine and local retrieval

Hub projects reusable technical evidence from the existing case aggregate. Candidates are created as the repair is documented, with no extra inference or mandatory authoring step. A performed intervention, recorded diagnostic test with an observed result, confirmed finding or suitably reviewed and sourced technical memory can qualify a case. Administrative completion alone and raw AI prose do not qualify. A qualifying case may include supporting Workbench diagnostic messages.

## Evidence and revision model

Each experience has a stable entry identifier, source case ID, revision, creation and revision timestamps, extraction provenance, technical summary, strength and typed source IDs. Device applicability, classifications and recorded outcomes are inherited from the case projection. The summary describes recorded actions, failed tests and presence of confirmed or verified evidence. Original symptoms, procedures, results and attachments are available through the source case. Generic candidate titles avoid copying user-entered work order titles or personal identifiers.

A documented experience is one case. A confirmed finding comes from explicit confirmed fields, verification or qualifying reviewed evidence. Verified outcome requires matching, applied, reviewed memory with a source reference. A manually corrected summary stays documented pending separate evidence review. It does not acquire verified strength from the prior text. Rejection hides the entry, and routine case updates preserve that rejection. Removed supporting evidence withdraws the derived entry while retaining earlier revisions. Corrections and rejections append revisions with an optimistic revision check. The original conversation, source evidence and case outcome remain intact.

The separate recurrence view groups distinct visible source cases that share manufacturer, model, confirmed fault, recorded intervention category and verified outcome. It requires two cases and lists at most 20 groups. Each group links to its contributing cases. Distinct case IDs do not establish independent validation or prove that the intervention caused the outcome. The engine does not prescribe an intervention based on co-occurrence.

## SQLite and FTS

Schema v3 transactionally adds `LabCases`, `LabTags`, `LabSearch`, `LabKnowledge` and `LabKnowledgeCurrent`. Migration backfills from authoritative v1/v2 data in bounded case batches within the migration transaction. A normal case save refreshes its analytics projection, index and candidate in the same transaction. Knowledge revisions and search-index corrections also commit together. Existing case and evidence tables remain authoritative and unchanged. Migration failure rolls back SQLite changes and leaves the configured root in place.

SQLite FTS5 uses Unicode tokenization and accent folding. Search indexes case titles, technical device fields, reported symptoms, observations, confirmed findings, tests, selected diagnostic result fields, interventions and active knowledge summaries. Workbench machine output is indexed through a technical field allowlist, including error codes and version fields. Full conversation, raw network addresses, and original image binaries are outside the search index. Terms are extracted and bounded, then built into quoted prefixes and passed as a parameter. A small Italian/English alias list supports common terms such as *avvio* and *boot*. Results rank with BM25 and use the same structured filters as analytics. Technical free-text fields may still contain sensitive information entered by an operator and are stored locally under the same protections as the case. [SQLite FTS5](https://sqlite.org/fts5.html).

## Authorization and future retrieval

The typed laboratory reader is consumed by the trusted desktop operator composition root. The embedded server, browser, Workbench and provider callable registry have no global analytics or historical lookup endpoint. Read contracts use typed filters and bounded pages, and the optional enrichment contract has no production adapter. A future adapter must bind an operator-authorized scope, sanitize evidence and obtain explicit outgoing approval. No historical content is automatically sent to a provider. Similar-symptom lookup can use the typed symptom query; semantic ranking may later augment local retrieval while retaining stable case and message references.

## Authorized-device acceptance

- [ ] Browse derived entries from a synthetic archive. Compare a performed intervention, a failed approach, an administrative-only closure and a verified outcome.
- [ ] Open a source conversation, diagnostic result, test and attachment from a knowledge entry. Confirm that each opens only its cited case evidence.
- [ ] Create two matching synthetic verified cases and a third with a different outcome. Check recurrence membership and source drill-down.
- [ ] Correct a knowledge summary, search for the new text and confirm old text is absent from the active knowledge index. Reject the entry and confirm that the original conversation and old revisions remain.
- [ ] Validate an isolated copy of a synthetic v2 archive and confirm that migration preserves source IDs and backfills search.

The pre-existing DPAPI CurrentUser failure and .NET 11 runtime roll-forward remain separate from knowledge verification. A normal authorized Windows user profile with the project's .NET 10 runtime is still needed for DPAPI acceptance. See [Workbench verification](WORKBENCH.md).

Milestone 07 consumes this projection through [historical retrieval](HISTORICAL_RAG.md) and the [desktop Intelligence workspace](INTELLIGENCE.md). Browser and repair-device access remain case-scoped.
