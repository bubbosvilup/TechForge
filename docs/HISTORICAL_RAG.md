# Historical retrieval and local RAG

Historical retrieval is a Hub desktop operation over the authoritative local case, knowledge and analytics projections. The retrieval service is provider-independent and uses parameterized SQL with SQLite FTS5. It adds no embedding service or vector database. The result is lexical and structured relevance. It does not measure neural similarity.

## Ranking and source contract

The repair query uses the technician question, current reported and observed symptoms, confirmed findings, bounded recent tests and diagnostic text, device metadata, hardware types and recorded classifications. The current case is excluded. Only visible knowledge revisions with qualifying evidence are eligible. Withdrawn or rejected revisions remain available through operator provenance inspection.

| Match | Points |
| --- | ---: |
| Recognized error code | 14 |
| Exact model key | 12 |
| Confirmed classification key | 7 |
| Component key | 5 |
| FTS technical or symptom match | 5 |
| Intervention category | 4 |
| Manufacturer or suspected classification | 3 each |
| Operating system | 2 |
| Device category | 1 |

The engine sorts by score. At equal scores the optional verified preference considers verified outcome and evidence strength. BM25, an explicit recorded outcome and a stable case identifier break remaining ties. The result lists matched signals and separate evidence strength. Failed and partial cases stay eligible. Terms use a bounded prefix expression and a small stop-word list. Keyword overlap can be noisy, and model, component and classification matching depend on what was recorded. No ranking signal establishes that two devices have the same fault.

Each hit carries a stable knowledge ID, revision, source case ID, supporting records and an operator-readable reason list. Confirmed and suspected classifications remain distinct. The derived context includes recognized terms and error codes, recorded tests and interventions, outcome and limitations. Full procedures and detailed observations remain on the linked source case. Each precedent is a single case. Recurring patterns are available through the separately counted Intelligence query.

## Repair context and privacy

Automatic historical retrieval starts disabled. The operator can turn it on in Hub AI settings or request it once from the repair workspace. The same workspace provides a local-only search and source links. Maximum entry count, character budget, score threshold and verified preference are configurable. Revisions included in the last three completed turns are suppressed on automatic lookup. Manual lookup can deliberately repeat them.

Critical current-case context receives the budget first. Precedents are appended only if room remains. They appear in their own editable section and require explicit outgoing approval. Each eligible excerpt is built from controlled labels, counters, recognizable technical terms and a narrow error-code pattern. The system also applies the configured redaction rules. History uses request aliases such as `P1` on the wire and retains stable IDs, revisions and supporting records on Hub. This design reduces exposure but cannot establish anonymity. No historical images, free-text transcripts, work-order references, email addresses, serial numbers, network addresses or personal paths are intentionally copied to the provider context.

Repair-device and technician browser routes do not execute archive lookup or receive the local provenance fields. Hub preserves aliases and references in its local AI run record. Historical content is excluded from automatic current-case memory context and cannot add source IDs to the current case evidence set. The assistant instructions separate precedents from current findings and ask for alternatives, uncertainty and exact supplied aliases.

A future local semantic adapter can propose candidate IDs through `ILocalSemanticCandidates`. Candidate visibility, case exclusion, provenance and output controls still apply before any candidate is usable.

## Authorized-device acceptance

- [ ] Seed an isolated synthetic archive with same-model successes, different-model matching errors and useful unsuccessful interventions.
- [ ] With automatic history disabled, use the inline local search and verify scoring, source navigation and revision inspection without a provider.
- [ ] Enable automatic lookup and ask about a similar new synthetic case. Review exact outgoing precedents and verify that critical current-case evidence remains available.
- [ ] Remove a precedent from review, or cancel the review, and verify provenance and usage respect the operator decision.
- [ ] Verify unknown outcomes, rejected and withdrawn entries, repeated-turn suppression and current-case exclusion.
- [ ] Check that browser and Workbench cannot enumerate unrelated cases or resolve operator-only historical references.

Physical WPF and live inference verification remain pending. [Intelligence workspace and tool contracts](INTELLIGENCE.md).
