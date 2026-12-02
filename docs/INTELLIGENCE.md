# TechForge Intelligence

Intelligence is a separate desktop-only Hub conversation workspace. **Cerca localmente** runs deterministic retrieval without a configured model. **Chiedi all'AI** first saves the user's question and local results, then offers an outgoing review when a provider and consent are available. The archive is neither exposed as an HTTP service nor associated with arbitrary repair cases.

Local results and external interpretations appear as different message types. Source buttons open specific cases or reproduce the exact analytics scope. The model sees scoped aliases while Hub retains original source identifiers. Thread history remains on Hub. The current implementation lists at most 100 threads and reads the newest 200 messages of a thread.

## Tool contract

Compatible, explicitly selected OpenRouter Chat Completions models can request one versioned `laboratory_read_v1` function. Hub validates exactly one call and its named operation, bounded text query, optional UTC date range and optional request-local historical alias. Source lookup only resolves eligible aliases included in that request. Unknown fields, raw database identifiers, broken dates and arbitrary SQL are rejected. The adapter uses the provider tool-call ID for an eligible continuation, and uses an ordinary follow-up when reasoning replay or privacy redaction prevents native continuation. Both require a second review. The maximum is two provider rounds, with no tool execution after the follow-up and no automatic inference retry. [OpenRouter Chat Completions](https://openrouter.ai/docs/api/api-reference/chat/create-a-chat-completion).

| Operation | Local result |
| --- | --- |
| SearchHistoricalRepairs | Bounded case references, lifecycle and explicitly recorded outcomes. |
| SearchKnowledge | Up to six ranked, sanitized knowledge excerpts. |
| RetrieveKnowledgeEntry | One visible exact revision from a supplied alias, with its source case. |
| GetRepairStatistics | Deterministic metrics, definitions, coverage, date semantics, numerator and denominator references and selected top distributions. |
| FindSimilarSymptoms | Lexical symptom-column search combined with applicable filters. |
| RetrieveRelevantSourceEvidence | Bounded technical excerpt and supporting evidence categories for a supplied alias. |
| GetRecurringPatterns | Up to eight verified-outcome groups with their analytics predicates. |

Statistics refer to cases received by this laboratory. A closed case is not evidence of success. Chart facts and historical counts are supplied by validated SQLite queries. The local scope preserves the actual filter and source predicates. Externally shared text includes only privacy-safe filter descriptions and source aliases. Manufacturer bucket identities are shown on Hub and withheld from the provider. Percentages use the declared denominator. An empty denominator is displayed as unavailable. [Metric definitions](ANALYTICS.md).

Models without native tool support receive reviewed deterministic retrieval. The local parser recognizes a small Italian statistics and recurrence vocabulary, an explicit ISO interval or year, and otherwise performs lexical knowledge lookup. It does not infer a comprehensive structured query from arbitrary language. Follow-up interpretation depends on the reviewed data supplied. Model outputs remain unverified.

## Storage and privacy

Schema v4 transactionally adds `IntelligenceThreads` and `IntelligenceMessages`. Their foreign keys bind messages to threads. Repair cases, v3 indexes and knowledge revisions remain authoritative and unchanged. Thread rows never count as repair cases. Local results store bounded summaries and references; external responses record provider/model, completion and reported token counts alongside provenance. This workspace has no additional memory inference call. Existing free-only pricing, unit ceilings, catalog validation and provider selection rules apply.

The store and tools are composed for the desktop Hub operator. The ordinary repair workflow can use only its separate sanitized historical context. No global capability is advertised in repair or technician browser sessions. No customer scripts, external embeddings or arbitrary query execution participate.

## Authorized-device acceptance

- [ ] Open a synthetic Intelligence thread without an API key. Verify local search, statistics, empty results and source links into Analytics and case conversations.
- [ ] Start two threads and confirm history separation, reopen behavior and repair case totals.
- [ ] On an explicitly authorized fixture with permitted inference, check an unsupported model and a capable explicit OpenRouter model. Inspect both outgoing approval steps, usage, cancellation and repeated tool refusal.
- [ ] Compare known numerator/denominator and date results with Analytics. Check keyboard access, DPI, resizing and navigation.
- [ ] Apply an isolated schema v3 migration fixture. Verify original case, outcome, FTS and knowledge revision identifiers after migration.

No interactive application launch or live inference was performed on the restricted workstation. The existing DPAPI CurrentUser failure remains pending in a normal authorized Windows user context with the project's .NET 10 runtime.

Release built with zero warnings and zero errors. All ten Milestone 07 tests passed with synthetic fixtures and mocked providers. The complete suite passed 154 of 155 tests using process-local .NET 11 runtime roll-forward. The only failure was the existing DPAPI CurrentUser test. Historical retrieval was also exercised against the 1,000-case synthetic archive fixture.
