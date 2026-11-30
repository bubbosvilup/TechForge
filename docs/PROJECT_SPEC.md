# TechForge - milestone 04 specification

TechForge is a local-first conversational repair assistant, not a CRM, inventory product or manual diagnostic form system. Technician observations, images/screenshots, command outputs and natural questions drive the workflow. Independent case history is authoritative; derived memory supports useful next actions without administrative work. The .NET 10/WPF/MVVM architecture and original industrial dark shell remain.

## Implemented

- Modular WPF-independent AI provider, configuration, capability, multimodal request, streaming/usage/error and cancellation contracts in TechForge.AI.
- OpenRouter default with dynamic model/pricing/capability discovery, free/paid/text/vision/schema filters, independent conversation/memory selection, free-only mode, server unit-price ceilings and Chat Completions/Responses transports. No silent paid or transport retry fallback. Optional OpenAI API is inactive until explicitly enabled.
- Italian configuration with DPAPI CurrentUser credential/settings protection, authentication/catalog testing, limits/reasoning/preferences/instructions, optional OpenAI web research, explicit external consent and review policy.
- Independent per-case requests, durable technician input before inference, streamed assistant output, explicit cancellation/failure/partial state, usage and citations, manual retry and restart recovery. Generation may continue independently across different cases.
- Case context reconstruction from metadata, findings, observations, unresolved hypotheses, important results, memory, recent conversation and current input. A visible character budget omits old history as needed but refuses to silently discard critical findings. Explicit images only; no unrelated cases or provider-hosted conversation memory.
- Strict structured memory proposals with valid same-case/sent source IDs, quotes, evidence status, confidence and extraction provenance. Safe text-grounded metadata/observations/hypotheses/actions can apply automatically. Diagnoses/outcomes/conflicts, unsupported claims and image-only recognition require review. Corrections append notes and superseding memory without rewriting evidence.
- Reviewable outgoing redacted text and selected image previews. No claim that text filters redact image pixels. Basic safe Markdown, fenced-code copying and compact diagnostic results; no code execution.
- Existing title-only case start, optional correctable/collapsible context, advanced records, attachment ingestion/integrity/recovery, archive/reopen, stable references and SQL dashboard counts remain.

## Storage and authentication

Transactional schema v2 adds technical memory, runs and usage without destructive changes to v1 case data. Settings/keys are DPAPI protected on Hub. Local cases/images remain unencrypted; encrypted backups are deferred. Sign in with ChatGPT was researched from current official references but not enabled: this private client's eligibility/issued grant has not been established or tested. API-key billing is explicit and separate; no cookies, Codex credentials, fabricated client IDs or private endpoints.

## Verification and outstanding acceptance

Release build passes with zero warnings/errors; 110 tests pass. Tests use isolated roots, real loopback Kestrel sockets for networking and mocked HTTP/deterministic providers for inference; no external inference or customer data. They cover context isolation/budgets/redaction, selected images, HTTP/SSE semantics, errors/cancellation/duplicates, cross-case concurrency, assistant/usage persistence, interrupted recovery, memory validation/conflicts/grounding/correction, DPAPI, migrations and all prior repair/attachment regressions.

WPF checks used a separate temporary root: existing conversations/images displayed, AI settings opened, and requesting AI without configuration retained the technician's saved question and showed a configuration error with no invented response. Normal restart recovered that question. Full live streaming, vision, structured extraction quality, web citations, provider/account model combinations and paid cancellation/usage behavior require a legitimately configured key and have not been claimed as tested. No key or eligible OAuth grant was supplied. Native image input methods and broad DPI checks remain manual acceptance work beyond service-level tests.

## Limits and exclusions

Capabilities are explicitly declared by model; the catalog test is not a complete feature/credit test. Character budgeting is not exact provider tokenization. Only PNG/JPEG ingestion, basic Markdown and text redaction are included; no built-in pixel redaction. Conservative image-only memory proposals require review, and rich diagnostic/intervention/hardware extraction can remain typed memory rather than automatically populating forms. Partial checkpoint recovery may omit the last sub-second of output.

Embedded Hub/pairing/shared Capture and browser Workbench are implemented through the existing Mobile boundary. No portable Workbench executable, remote shell/command execution, persistent customer-device agent, embeddings, complete analytics, PDF reports, encrypted backups, stopwatch or time tracking is implemented. Credentials remain only on Hub.

## Provider strategy correction

No separately billed OpenAI key is required. Official ChatGPT subscription integration is the primary future authorization path; [eligibility, license/publication findings and registration blockers](AUTHENTICATION.md) remain explicit. [Provider configuration and privacy](PROVIDERS.md) describes immediate OpenRouter operation. Gemini, Ollama and explicitly trusted compatible endpoints will extend existing provider/catalog contracts when required, not through premature implementations. No owner-authorized publication, relicensing or application registration has occurred.

## Milestone 04 networking

Explicit loopback/default or validated private-interface HTTPS Kestrel lifecycle; two-stage one-time QR/code pairing; expiring/revocable technician and case-bound repair sessions; host/origin/CSRF checks; bounded validated uploads; shared repository and engine; case-authorized SSE snapshots and durable history recovery; idempotent client submissions; exact session/case-bound outgoing review; notification-area controls. See [HUB_NETWORKING.md](HUB_NETWORKING.md).

LAN deployment requires supplied trusted certificate/DNS/client trust/firewall prerequisites. Manual WPF start/controls passed; browser automation was blocked by connector/URL-policy availability. Physical browser/phone/QR, tray restore, broad DPI and live authenticated inference remain explicit acceptance gates.
