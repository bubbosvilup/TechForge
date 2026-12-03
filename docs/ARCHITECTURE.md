# Architecture — conversational Hub and AI engine

TechForge.Workbench joins the existing projects as a portable WPF client. It depends only on Core and its own UI dependencies. App is the WPF/MVVM composition root; Core is provider/framework independent; Infrastructure implements local storage and DPAPI; AI implements context/provider/orchestration/memory policy; Mobile implements embedded Hub networking and the shared browser client. App depends on these boundaries; Infrastructure and AI depend on Core, and Mobile depends on Core and AI to delegate Hub inference. No WPF or provider SDK types enter Core.

App registers one SqliteRepairRepository instance as both IRepairRepository and IAiRunStore, one ingestion service, a protected configuration store, AI configuration, fixed-endpoint provider adapters, CaseContextService and AiEngine. The host owns the HttpClient and disables redirects; request cancellation/timeouts are explicit. The initial local workflow is fully usable without an AI account. No mocked provider is registered in production.

## SQLite migrations

Schema v1 from milestone 02 is preserved. Initialization runs explicit ordered migrations transactionally using `PRAGMA user_version` and SchemaMigrations. Schema v2 adds:

| Table | Purpose |
| --- | --- |
| TechnicalMemory | GUID, case FK, review/application state and typed JSON provenance/value |
| AiRuns | GUID, case FK, trigger message ID, purpose/status and run JSON with checkpointed partial response/source attachments |
| AiUsage | Request FK and token/provider/model/purpose/time/status metadata, separate from customer conversation text |

An active-run unique partial index enforces one running request per case; source/purpose/status are indexed. Existing Cases, Records, Attachments, Events, taxonomy and case-classification tables retain their meaning. Cases JSON excludes memory/child collections. TechnicalMemory is saved with the case and audit events in the same aggregate transaction; run checkpoints/usage are separate short transactions. Final-message/request reconciliation handles a crash between those commits without repeating inference.

Connections retain foreign keys, WAL, parameterized SQL, short lock timeout, worker-thread I/O, cancellation checks and revision conflict detection. No destructive recreation or fallback root exists. Unknown future schema versions are rejected. v1→v2 migration preserves case references and original messages; tests simulate the actual previous schema and verify that upgrade. Add new migrations for future changes rather than editing deployed versions.

## Evidence and lifecycle

Original messages remain immutable, with stable GUIDs, local ordering and UTC timestamps. Assistant messages additionally carry provider/model/request identity, selected image references, actual URL citations and explicit complete/cancelled/interrupted/failed/incomplete states. Core technical memory separates reported, machine, hypothesis, confirmed, action and outcome categories, with provenance and review/supersession. The current model cannot invent trusted machine provenance.

Outcome remains independent of status. Completion/archive do not infer repair success. Archiving retains all historical data and current completion timestamp; reopening clears the current completion stamp but preserves completion/reopening events and outcome. No permanent case deletion exists. Metadata, tests, hypotheses, hardware/interventions/classifications and full history remain optional advanced tools. The conversation is never gated on these forms.

## Attachment lifecycle and local root

The existing reusable stream ingestion service is unchanged in responsibility: explicit existing case, PNG/JPEG extension/MIME/signature checks, 25 MiB/40-megapixel limits, generated case-relative GUID filenames, exclusive staging, SHA-256, original bytes and safe path/reparse-point checks. Images are not stored in SQLite. Metadata/events commit only after file validation/promotion; failures clean newly created files. Startup conserves interrupted/orphan files in Imports/Recovered rather than inventing metadata or silently deleting them. Missing/corrupt originals are explicit errors. Referenced evidence cannot be removed while source links are retained.

Default root is Data beside the executable, overridable through LocalData__DirectoryPath. Initialization probes writability; Settings shows/opens the effective path. Reports and Backups remain reserved directories, created only when needed. DPAPI settings are in Settings/ai-hub.dpapi and ignored by source control. Case data/images are unencrypted at rest; copying protected credentials to another Windows identity does not establish access. A desktop named mutex prevents another Hub using the same canonical root during reconciliation.

## Hub, Capture and Workbench

Hub is authoritative for local SQLite/attachments/conversations, AI credentials/context/memory, authorization and future retrieval/analytics. It may run on an authorized lab computer, not necessarily a personal PC. Capture and browser Workbench share the universal browser workspace. Portable Windows Workbench adds read-only diagnostics and explicit screenshot capture. Neither client receives Hub provider credentials or requires personal ChatGPT login on the repaired computer.

Clients share one Hub protocol with explicit short-lived pairing, case-scoped authorization on every read/write/upload/subscription/download, revocation, stable message ordering/idempotency and reconnection. Customer-device clients cannot enumerate unrelated cases and must be able to disconnect completely. Reuse the existing stream ingestion and AI engine; do not build separate mobile/workstation backends or concurrent unsynchronized database/file stores.

Hub defaults to loopback-only binding. Operators can select a lab interface with explicit port, trust and firewall configuration. No wildcard/public exposure or automatic port forwarding. HTTPS needs valid hostname/IP SANs, trusted certificate chain, renewal/revocation and a deliberate lab CA/enrollment or legitimately trusted DNS/certificate deployment. A development certificate trusted by Hub is not automatically trusted by phones/customer PCs. QR codes/fingerprints do not bypass TLS verification; never silently modify customer trust stores or bypass browser interstitials. Tokens remain short-lived, revocable and protected.

## Restricted capabilities

Capability definitions carry stable ID/version, description, platform, input/output schemas, privilege, side effects, availability, execution bounds and approval requirements. Current safe evidence reconstruction is local application logic; no callable shell or fake machine results exist. Workbench implements system, storage, performance, battery, event, network and driver readers. Screenshots follow a separate local preview and attachment path. Outputs preserve exact execution provenance and remain untrusted data. Any future side-effecting operation requires explicit local approval of the exact operation and least privilege; never automatically run destructive commands or install persistent agents/services/startup entries/remote access on customer machines.

AI-specific request/memory/privacy details are in [AI_ENGINE.md](AI_ENGINE.md); authentication research is in [AUTHENTICATION.md](AUTHENTICATION.md). Deterministic SQL remains the basis for analytics. Future knowledge entries derive from verified interventions/outcomes with case/source links, distinguishing causation from unverified correlation and requiring no routine manual knowledge-authoring workflow.

## Provider strategy correction

OpenRouter is the default; the OpenAI API adapter requires explicit activation. Optional IModelCatalogProvider is implemented by OpenRouter alongside IAiProvider. Its provider facade owns fresh model/capability/price checks and selects a single advertised transport before inference; WPF only presents metadata and collects deliberate choices. Conversation and memory share the same free/paid/privacy policy with distinct model IDs. See [PROVIDERS.md](PROVIDERS.md).

Future Gemini needs its own API/auth adapter; Ollama needs explicit local endpoint/capability policy; other compatible endpoints need owner-selected address/TLS/credential scope and verified transport support. Extend the existing contracts when implemented. No generic endpoint forwarding, speculative backend or additional listener was introduced. SIWC requires a distinct OAuth/account lifecycle and subscription request policy, not token substitution into the API-key adapter.

## Milestone 04 implementation

TechForge.Mobile additionally depends on TechForge.AI to delegate network preparation/approval/cancellation to the existing AiEngine. It references the ASP.NET Core shared framework; Core and Infrastructure remain hosting/WPF-independent. No new networking project or persistence layer was introduced. App injects one ObservableRepository around its existing SQLite singleton, its existing attachment singleton and engine into HubServer. Kestrel owns only the HTTP runtime container, not duplicate domain services.

Two-stage DeviceSessions are ephemeral Hub state with hashed session tokens and scoped approvals. HubEvents publishes durable changes after saves and transient case-scoped AI snapshots. Browser SSE authorizes subscription and each delivery and is cancelled on expiry/revocation/stop; HTTP commands use exact Origin and CSRF. WPF coalesces durable refresh on its dispatcher and preserves drafts; optimistic revisions protect open advanced editors. Attachment submission GUIDs extend the existing ingestion contract; no schema migration or second database is required.

The universal static client is embedded as a fixed resource whitelist. There is no customer filesystem hosting, CORS/proxy endpoint, external provider call from a browser or browser repair database. See [hosting, security, limits and deployment](HUB_NETWORKING.md). Milestone 05 adds diagnostic protocol routes to that boundary.

## Milestone 05 implementation

Workbench authenticates through a repair grant and the existing cookie and CSRF contract over HTTPS. The Core registry contains versioned diagnostic contracts. TechForge.Mobile authorizes capability advertisements, run proposals, local approval permits and results. Device assertions are saved as unverified, structured diagnostic messages in the same case aggregate and audit transaction. No schema migration was required.

The Workbench collector interface isolates Windows WMI and screenshot code from automated tests. The AI adapter parses native OpenRouter Chat Completions proposals. Hub binds proposals to the originating repair session and Workbench requires local approval before execution. Provider keys, spend policy, outgoing approval and model choice stay on Hub. [Workbench architecture and acceptance](WORKBENCH.md), [capability contracts](DIAGNOSTIC_CAPABILITIES.md).

## Milestone 06 intelligence

Transactionally maintained SQLite v3 projections support metrics, local full-text search and revisioned knowledge while preserving the original case records. The intelligence service is composed for the desktop Hub only. [Analytics](ANALYTICS.md) and [knowledge](KNOWLEDGE_ENGINE.md) describe their evidence and query boundaries.

## D06.1 checkpoint

D06.1 reuses the Diagnostics engine in Diagnostic Center and Workbench. Hub continues to persist unverified case-scoped evidence via the existing schema. See [unified diagnostic architecture](diagnostics-v2/UNIFIED_ARCHITECTURE.md).
