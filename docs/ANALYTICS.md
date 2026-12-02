# Laboratory analytics

Analytics is a desktop Hub workspace. It uses committed SQLite records through the existing repository. The WPF view calls parameterized queries asynchronously and uses standard buttons and progress bars for interactive horizontal charts. It adds no charting package.

## Metrics

| Display | Definition |
| --- | --- |
| Received cases | One per stable case ID, grouped by the UTC calendar month of original creation. Selected start and end days are inclusive. |
| Open and concluded | Current lifecycle state. Completed, unrepairable and archived cases are administratively concluded. Reopened cases are open. Archived cases may lack a conclusion timestamp. |
| Recorded repaired, partial and unsuccessful | Administratively concluded cases with explicit `Repaired`, `PartiallyResolved` or `NotRepaired` respectively. |
| Repair success rate | Recorded repaired divided by recorded repaired, partial and unsuccessful. Unknown, declined, cancelled and no-fault-reproduced cases are outside this denominator. Zero denominator shows a dash. Numerator and denominator each open their own contributing case set. |
| Unknown outcomes | Administratively concluded cases with `Unknown`. Open outcomes remain discoverable through the recorded-outcome facet. |
| Verified outcome | Concluded case with a current outcome matching an applied, reviewed outcome record carrying verified evidence and a source reference. |
| Elapsed calendar days | UTC elapsed time from creation to the current recorded conclusion, shown as a mean and as selectable duration bands. Reopened, missing-end and negative-duration records are excluded. Time includes waiting and inactive periods. |
| Archive coverage | Producer and model present, concluded case with a known outcome, at least one confirmed classification, confirmed reviewed intervention memory with a source, and visible derived knowledge coverage. |

Possible symptoms, technician and machine observations, suspected classifications, confirmed classifications, performed interventions and their recorded results remain distinct. An action result such as “improved” is evidence from the source record. A closure event supplies lifecycle, and a known outcome requires a separate explicit field. Missing categories remain absent from label distributions. The default `Desktop` category in older records may represent an untouched default, so identification coverage specifically checks manufacturer and model.

## Queries and drill-down

The projection stores a row per case and one row per case, dimension and facet key. Keys for classifications are the original stable taxonomy IDs. Tags retain occurrence totals for repeated interventions, components and registered Workbench capability submissions. A case contributes once per displayed bucket and once to overall case metrics. Across buckets the same case can occur in multiple labels. Bars show counts for both cases and occurrences. Intervention labels use a small deterministic action vocabulary, with unrecognized descriptions grouped separately. Capability counts use saved structured records and include executions with an unavailable, failed or cancelled result.

The date interval, technical search, reported-symptom search and selected facet chips combine using AND. Select metrics or chart rows to add their source filters, then open a repair conversation from the case results. Filters use the same validated SQL predicates for aggregation, paging and drill-down. There are 30 results per page sorted by full-text relevance when applicable, received day and stable case ID. The chart shows up to 36 labels per dimension, with the most recent months for the month chart. Search narrows the available labels.

The case-list titles and source views are available to the local operator. Charts use taxonomy labels, deterministic action categories and compact structured device fields. Explicit serial numbers, work-order references and full diagnostic output are not chart labels. Structured device labels go through basic personal-data and secret-pattern screening, and upstream fields should contain technical values.

## Authorized-device acceptance

Use an isolated Hub root and a synthetic archive on an explicitly authorized test computer.

- [ ] Open Analytics with an empty archive, and verify the empty state, zero denominators and missing durations.
- [ ] Create synthetic open, archived, completed and reopened cases across UTC boundary dates. Include explicit repaired, partial, unsuccessful, declined and unknown outcomes. Verify the denominator and use its drill-down.
- [ ] Combine manufacturer, model, suspected or confirmed classification, and outcome filters. Compare chart and source case counts with the known fixture. Confirm that duplicate intervention records do not multiply case counts.
- [ ] Test FTS, date changes, filter removal, paging and source navigation into both open and archived conversations.
- [ ] Check keyboard access, focus, resizing and display scaling. Confirm that browser and portable repair sessions have no Analytics or Knowledge Base routes.

Release built with zero warnings and zero errors. All nine Milestone 06 tests passed, including a 1,000-case synthetic indexing and paging fixture. The full suite passed 144 of 145 tests using process-local .NET 11 runtime roll-forward. The existing DPAPI CurrentUser test failed at the native protection call. Interactive WPF and authorized-device checks remain pending.
