# Diagnostic capabilities

Every version 1 operation runs on the paired Windows x64 device with its current Windows token. The capability advertisement carries a stable ID and version. The shared registry supplies the platform, description, empty-object input schema, structured output schema, privilege, read-only classification, timeout, cancellation, limits and local-approval requirement. Availability of individual fields depends on Windows, hardware, driver/provider support and the current token.

| ID | Windows data | Limitations |
| --- | --- | --- |
| `system` | OS caption/version/build, CPU, computer, memory, board, BIOS and GPU | Usable physical memory and reported module capacities can differ. Serial numbers are excluded. |
| `storage` | Physical disks, partitions, fixed volumes and Windows Storage provider status/media type | Status and media type are provider reports. Comprehensive SMART and storage stress testing are unavailable. The physical-disk and Storage provider views are reported independently. |
| `performance` | One snapshot of Windows formatted counters for CPU, memory and disk, plus a bounded subset of non-idle processes over CPU or memory thresholds | A snapshot can miss bursts. Committed memory percentage and available physical megabytes describe different measures. Process paths, arguments, PIDs and owners are excluded. |
| `battery` | Reported charge/status plus design and full-charge capacity where the battery driver supplies them | Missing classes, empty tables and absent field values are meaningful. Different batteries in a multi-battery system cannot be correlated by the exported fields. |
| `events` | Up to 24 returned System errors from the previous 24 hours, with event code, source and timestamp | WMI enumeration order is provider-dependent. Event message bodies, computer names and user identities are excluded. |
| `network` | Current IP-enabled adapters and their configured IP, subnet, gateway and DNS servers | Reports local configuration without active probes, network scans or credential access. |
| `drivers` | Devices reporting Plug and Play errors and available signed-driver metadata | Metadata depends on provider coverage. The WMI join key remains in memory and is omitted from the result. |

Collectors use fixed, field-selected local WMI queries. The driver query joins matching local PnP IDs after character validation and WQL escaping. No shell is involved. WMI work is serialized. Each capability has a 15-second application deadline. Cancellation releases the UI promptly and stops enumeration at the next cancellation point. A Windows provider already blocked inside COM may take longer to release its worker, and Workbench prevents a second collector from overlapping that worker. [Microsoft SWbemServices.ExecQuery](https://learn.microsoft.com/en-us/windows/win32/wmisdk/swbemservices-execquery).

The storage view retains raw Windows media and health codes alongside display labels. [Microsoft MSFT_PhysicalDisk](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-physicaldisk).

The result has up to ten named tables, 24 rows per table, 16 fields per row and 256 characters per field, in at most 24,000 UTF-8 bytes. Rows are trimmed to fit the byte limit. Queries without rows return empty tables. Unavailable properties and query failures have explicit labels. The structured rows are the retained subset of raw provider fields. No separate unbounded log or raw disk dump is stored. The screenshot flow is independent of diagnostic capabilities. It captures a technician-selected monitor only after confirmation and holds the PNG in memory for preview. The region workflow crops the in-memory monitor capture and asks for separate approval of the cropped PNG. Confirmed uploads pass through Hub attachment ingestion, and AI requires separate image approval.

## Hub protocol and provenance

All routes share the existing session cookie, case, Origin and CSRF validation. They are scoped to a repair session and its single case.

| Route relative to `/api/cases/{caseId}/diagnostics` | Contract |
| --- | --- |
| `POST /capabilities` | Advertise registered ID/version pairs with empty parameter objects for the session. |
| `GET /proposal` | Fetch the current session's unexpired structured proposal or HTTP 204. |
| `POST /approve` | Submit one to seven exact operations after confirmation on the device. Hub validates versions/parameters and returns case- and session-bound permits for five minutes. A proposal run ID, when included, must match the pending proposal and operations. |
| `POST /result` | Submit one permit ID with UTC start/end, execution privilege, status and bounded output. Exact resubmission during the permit lifetime returns the persisted message. Conflicting resubmission or another case/session is rejected. |

A successful submission appends a diagnostic message and audit history through the existing optimistic SQLite case write. Its message ID is the permit ID. The message carries the capability/version, case/session, approved parameters, local approval, effective token category, start/end timestamps, status, result, and the proposing AI run ID when used. It is an unverified machine observation. The session authenticates the submitting device, while the result and local approval are device assertions that a compromised device can falsify. Workbench retains unsent results in memory for explicit retry within the permit window and clears local state at disconnect. Expired permits and vanished sessions require fresh approval. Persisted observations stay with the authoritative case.

Machine results enter AI as current-case evidence subject to the same budget, redaction and outgoing review. Desktop requires review whenever machine results enter outgoing context. Typed memory can preserve grounded machine provenance through an actual sent message ID and quote. Machine-supported memory requires review and never silently becomes a verified finding.

## OpenRouter structured proposals

After fresh catalog validation, a compatible explicit OpenRouter model on Chat Completions can receive one proposal function containing the repair session's advertised capabilities. Tool fragments are bounded and validated at the terminal SSE event. A proposal can group several registered operations. Manual invocation remains available with unsupported models and transports, including OpenRouter Responses and the virtual free router. The Hub preserves the selected model, explicit consent, privacy settings, unit-price gates and no-fallback policy. [OpenRouter Chat Completions](https://openrouter.ai/docs/api/api-reference/chat/send-chat-completion-request).

A native call ends the proposal turn. Hub validates the session and advertised definitions before exposing a short-lived proposal. When a batch finishes inside an investigation, Workbench opens the outgoing review automatically. Hub submits a correlated Chat Completions continuation after approval when the accepted batch matches the original call and the selected transport/model still supports it. Manual results, partial batches and calls that require reasoning replay use the ordinary reviewed follow-up. Neither flow automatically retries inference. [OpenRouter tool calling](https://openrouter.ai/blog/tutorials/tool-calling/).

## Investigation state and bounds

Hub saves the current investigation in the existing case aggregate and audit transaction. The state references the original objective message, evidence, outstanding question, technician answers, proposals, claimed permits, completed results and last assistant message. Result content remains in conversation evidence. Resumption retains counters and saved evidence, while an old device's authorization is discarded.

Assisted is the default and approves an exact batch. Manual confirms one operation at a time. Bounded mode additionally allows a proposed batch to run under a separately confirmed local scope, restricted to the same case, session, capability/version, empty parameters, expiry and limits. Each investigative permit is claimed once before execution. A device that loses its connection must pause and explicitly resume. Local cancellation stops further collection, subject to the existing COM cancellation limitation.

An investigation supports up to eight turns, fourteen read reservations, two hours, 192,000 result bytes and 100,000 provider-reported tokens, with lower configurable defaults. Limits reserve the full batch before execution and include failed or abandoned reservations. Per-permit output shares keep the total bounded. Provider usage is assessed between turns where the provider reports it, and the final measured call may cross the configured cumulative token threshold. A token threshold is neither a total-dollar limit nor an estimate for missing usage. Repeated reads require a locally entered reason, separate approval and remaining budget. Device revocation, tool errors, lack of useful reads or a needed technician decision can pause or end the investigation. Reviewed diagnostic turns keep existing model choice, redaction, pricing and privacy policy.

See [WORKBENCH.md](WORKBENCH.md) for portable publishing and the pending authorized-device checklist.
