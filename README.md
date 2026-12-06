# TechForge

Local-first, chat-first computer repair assistant for Windows x64, built with C#/.NET 10 LTS/WPF/MVVM. The conversation remains primary; technical forms and detailed records are optional. Hub owns SQLite, original images, provider credentials and context. The universal browser client and the portable Windows Workbench share the embedded Hub and its authorization layer. The listener starts only on operator request.

## Build and launch

To try Hub and native Workbench on the same PC, use the [local HTTPS quick start](docs/LOCAL_QUICKSTART.md). The default HTTP development listener is for the local browser; native Workbench requires HTTPS.

`TechForge.slnx` is the complete solution, including application, diagnostic and Workbench UI tests. The smaller [diagnostic solution](docs/diagnostics-v2/TechForge.Diagnostics.slnx) remains available for focused diagnostic work; its tests are already included in the complete solution and must not be counted twice.

The portable client's [workspace layout](docs/WORKSPACE_LAYOUT.md) keeps the case, device and chat visible together. It now includes continuous monitoring, configurable isolated RAM/CPU suites with exact approval and concurrent monitoring, public [model/manual retrieval](docs/DEVICE_REFERENCE_CATALOG.md), a dedicated phone chat/photo presentation and two original [documented model profiles](docs/DEVICE_DIAGRAM_RESEARCH.md). Physical-device/TLS and full diagnostic acceptance remain separate from automated tests. Current diagnostic verification, packaging and limitations are recorded in [the hardware checkpoint](docs/HARDWARE_CHECKPOINT_20261206.md) and [the operation guide](docs/HARDWARE_VERIFICATION.md). The [earlier delivery report](docs/CHECKPOINT_20261206.md) remains historical. The consolidation figures below describe the earlier checkpoint.

The December 2026 consolidation includes development through notebook optimization. The complete Debug build passed with zero warnings/errors and **449/449 automated tests passed** (202 application, 247 diagnostic). This is development verification, not physical-device acceptance or a production release. See [repository consolidation](docs/REPOSITORY_MAINTENANCE.md) and the [pending Alpha acceptance plan](docs/ALPHA_ACCEPTANCE_PLAN.md). Earlier verification figures below are historical milestone records.

From the repository, using the existing local SDK:

```powershell
& "$env:LOCALAPPDATA\TechForge\dotnet\dotnet.exe" build TechForge.slnx -c Release
& "$env:LOCALAPPDATA\TechForge\dotnet\dotnet.exe" test TechForge.slnx -c Release --no-build
& "$env:LOCALAPPDATA\TechForge\dotnet\dotnet.exe" run --project src/TechForge.App -c Release
```

With a .NET 10 SDK on PATH, equivalent commands use `dotnet`. Windows Desktop Runtime alone cannot build. Close the running Release instance before rebuilding its binaries.

Default data is `Data` alongside the executable. Select a different writable root before launch:

```powershell
$env:LocalData__DirectoryPath = 'C:\TechForgeData'
& "$env:LOCALAPPDATA\TechForge\dotnet\dotnet.exe" run --project src/TechForge.App -c Release
```

No fallback directory or destructive database recreation occurs. Settings shows the effective root and opens Explorer. Close Hub before manually copying the entire root, including attachments and SQLite sidecars. Credentials are Windows-user protected and are not portable simply by copying the file to another account/computer.

## Configure a provider

1. Open **AI / provider**, keep OpenRouter selected, and refresh the dynamic catalog. No OpenAI key is required. Free-only is enabled by default for both conversation and memory.
2. Filter free/paid models, text/vision and structured-output capabilities. Explicitly select conversation and memory models; inspect current catalog prices and UTC retrieval time. `openrouter/free` is optional and can use a different underlying model on every request.
3. Enter an OpenRouter key, configure outgoing consent/review/redaction, and save. Memory is an optional second structured request using its own selected model and the same spending policy. Text-only memory receives no image pixels.
4. Unit-price ceilings are enforced locally against a fresh catalog before each inference and sent as provider.max_price; paid models never replace free models silently. Configure a dedicated OpenRouter key limit for aggregate spending; unit ceilings and max tokens are not a total-dollar budget.
5. The authentication/model test verifies `/key`, reports key limits when returned, and checks models without inference. Actual capacity and inference quality require synthetic live acceptance. Auto transport prefers Chat Completions, selecting Responses only when appropriate from endpoint metadata. Neither failures nor rate limits trigger inference retries.

OpenAI API remains an optional, explicitly activated integration, with separate billing. Existing settings/keys are retained but inactive until activated. Official ChatGPT Plus/Pro plan integration is the primary future path, pending legitimate eligibility, owner-authorized registration and secure OAuth implementation. Official docs specify no named license or public-repository checklist; this checkout has no LICENSE and private-client eligibility has not been demonstrated. No license/publication/registration was changed. See [exact SIWC requirements](docs/AUTHENTICATION.md) and [provider operation, spending and privacy](docs/PROVIDERS.md).

## Use another device

Open **Hub / dispositivi** in WPF. Start/stop is explicit; default `http://127.0.0.1:8787` is same-PC development only. Smartphone/customer-PC access requires deliberate private-interface LAN activation and an appropriate trusted HTTPS certificate selected from the Windows certificate store. No firewall, router or client trust changes are automatic.

Generate a technician-device code or a repair-device code bound to the current case. The one-time code/QR expires in two minutes; redemption creates a pending device that must be separately approved on Hub. Technician sessions can select/create cases; repair sessions are restricted to one case. Session cookies stay HttpOnly, SameSite Strict and Secure on LAN. Revoke/disconnect after use; Stop invalidates every session/code and cancels web AI.

The shared Italian responsive client provides history, messages, existing-photo/native camera upload, inline images, safe copyable code, streaming, explicit outgoing review/image approval, cancellation/retry and disconnect. It calls the same Hub engine/storage services and never receives provider keys. WPF remains the desktop client and can stay active in the notification area. See [network deployment, security and exact acceptance steps](docs/HUB_NETWORKING.md).

## Conversational workflow

Create a case with only a provisional title. Type observations, diagnostic output or code. **Salva locale** remains available without AI. **Chiedi all'AI** saves technician input first, reconstructs the current case, then opens the outgoing review according to your policy. Ctrl+Enter saves locally; Ctrl+Shift+Enter asks AI. Images have an explicit **Includi nella prossima richiesta AI** checkbox; historical photographs are not resent automatically. A selected image with no new text creates a clear analysis question.

The outgoing review shows editable redacted evidence/history and the current message, trusted instructions and selected original images. Image approval is required every time. The text filter does not remove personal information embedded in pixels; select relevant images/content or prepare a redacted/cropped image externally before importing it. Automatic text filtering is not a complete anonymizer. You may disable routine text review after configuring consent; per-request **Rivedi invio** remains available.

Responses stream visibly and save locally with provider/model, completion state and any provider-supplied web citations. Basic headings, lists, emphasis, inline code and fenced code render safely; code can be copied but never executed. Cancelled, failed, incomplete and interrupted responses are explicitly marked. **Riprova AI** starts a new, potentially billable attempt without duplicating technician input. There are no automatic inference retries or fake replies. Different cases can generate independently, and responses remain bound to the initiating case when you switch.

## Technical memory

After a successful response, an enabled compatible model can return strict `memory-1` proposals for device/title information, symptoms, observations, hardware, important results, hypotheses, next actions, classifications, interventions and outcomes. Every item records actual same-case source IDs, quote, evidence category, confidence, extraction UTC time, provider/model and schema version.

Grounded, non-conflicting text-derived metadata/observations apply automatically without a modal approval. Hypotheses remain hypotheses; proposed tests do not become completed tests. Image-only recognition, unsupported assertions, confirmed findings/outcomes and conflicts require review. Existing verified fields are preserved. Workbench diagnostic messages can support machine-collected provenance when the outgoing evidence contains the real source and quote. Machine-supported memory requires review. Memory failure leaves the normal response intact.

The optional context panel includes memory cards with **Fonti**, **Conferma / correggi** and **Scarta**. Corrections append a technician note and a replacement memory item, retaining original messages, sources, old value and supersession. A title may be enriched while provisional; an explicitly renamed title is protected. Outcomes stay independent of case closure.

## Storage and privacy

Schema v2 transactionally migrates v1, adding TechnicalMemory, AiRuns and AiUsage without deleting old data. Runs checkpoint partial output, recover interrupted work at next startup, prevent duplicate active requests and record returned token usage separately from case text. No monetary prices are invented. Settings and API keys are encrypted with DPAPI CurrentUser in `Settings/ai-hub.dpapi`, ignored by Git. Customer case data and images remain unencrypted at rest; encrypted backups are not implemented.

Responses adapters use `stream:true`, `store:false`; OpenRouter Chat Completions uses stateless messages and streaming. All reconstruct local context and use no provider-hosted conversation IDs. **store:false is not a promise of zero provider retention**; abuse-monitoring, temporary retention and upstream model/provider terms may still apply. OpenRouter routing is explicit with required parameters and fallbacks disabled. Review [provider contracts and sources](docs/AI_ENGINE.md).

## Previous verification and limitations

Release solution build: **0 warnings, 0 errors**. **110 automated tests pass**, retaining all 30 earlier tests with schema-version assertions advanced to v2. New coverage includes mocked HTTP/SSE/multimodal requests, provider errors, cancellation, duplicate prevention, cross-case concurrency, assistant/usage persistence, crash recovery, context budgets/redaction, memory validation/conflicts/correction, v1 migration and real Windows DPAPI protection. Test providers exist only in tests; no paid live calls are part of the suite.

Manual WPF verification used an isolated temporary root: existing case notes/images and local chat displayed; provider settings opened; an AI request without a key preserved the newly saved technician question and showed the expected configuration error without generating a reply. After a normal close/relaunch, that question was recovered and the UI correctly reported local operation without AI configuration. **Live OpenAI/OpenRouter inference, image understanding, model compatibility, web search and extraction quality have not been tested with real credentials.** No legitimate key or eligible OAuth grant was supplied.

Remaining limits: OpenRouter capabilities/prices are catalog metadata and upstream availability can vary; positive additional fee categories outside configured ceilings currently block a model; optional OpenAI API capabilities remain explicit declarations; only PNG/JPEG ingestion; basic Markdown rather than a full HTML renderer; no image-pixel redaction; context uses a character budget rather than exact tokenizer counts; image-only memory recognition requires review; partial streams may lose their final sub-second checkpoint on a crash. Broad DPI and authenticated live-inference acceptance still need testing. Public catalog discovery was verified without a key or customer content; isolated WPF settings and live catalog refresh were inspected.

The shared Hub serves Capture, browser Workbench and portable Windows Workbench. Hub continues to own the database, attachments and AI engine.

See [specification](docs/PROJECT_SPEC.md), [architecture](docs/ARCHITECTURE.md), [AI design](docs/AI_ENGINE.md), [authentication](docs/AUTHENTICATION.md) [providers](docs/PROVIDERS.md) and [roadmap](docs/ROADMAP.md).

Milestone 04 verification: real loopback Kestrel integration/security tests passed with synthetic data and mocked providers. Manual WPF controls/start/default endpoint were checked in an isolated root. Browser verification was blocked by unavailable browser connector/unsupported native Firefox URL policy; visual browser, phone camera/QR, tray restore, broad DPI, trusted LAN TLS and authenticated live inference acceptance remain unperformed. The owned preview was stopped and its port closed. This is not a claim of end-to-end laboratory deployment.

## Portable Workbench verification

Milestone 05 adds repair-case HTTPS pairing, synchronized chat, local diagnostic approval and result provenance, screenshot preview and attachment, and structured OpenRouter proposals. See [publishing and the authorized-device acceptance checklist](docs/WORKBENCH.md) and [diagnostic contracts](docs/DIAGNOSTIC_CAPABILITIES.md). The development workstation was used for compile, packaging and synthetic automated testing. Workbench execution and physical/live acceptance remain pending.

## Laboratory intelligence

Analytics and Knowledge Base are local Hub desktop workspaces with source navigation, full-text search and an additive schema v3. See [metrics and manual acceptance](docs/ANALYTICS.md) and [knowledge and retrieval](docs/KNOWLEDGE_ENGINE.md).

## Historical reasoning

Hub can retrieve and review bounded historical evidence, and Intelligence adds a separate desktop conversation for local archive questions. See [historical retrieval](docs/HISTORICAL_RAG.md) and [Intelligence](docs/INTELLIGENCE.md).

The desktop import workspace stages ChatGPT exports and supported documents locally, then lets the operator associate selected ranges with repair cases or technical references. See [conversation import and manual acceptance](docs/CONVERSATION_IMPORT.md) and [import privacy](docs/IMPORT_PRIVACY.md).
