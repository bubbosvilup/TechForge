# Hub networking - milestone 04

Same-PC native Workbench setup: [local HTTPS quick start](LOCAL_QUICKSTART.md). Explicit local HTTPS uses only 127.0.0.1 and a validated trusted localhost certificate, with Secure cookies and no automatic trust/firewall/listener changes. LAN mode remains separate and mutually exclusive.

## Hosting and service ownership

TechForge.App remains the composition root and the Windows/WPF application. TechForge.Mobile now implements the shared embedded ASP.NET Core 10 Kestrel server, device sessions, case event distribution and embedded buildless HTML/CSS/JavaScript client. Mobile depends on Core and AI; it does not depend on Infrastructure or WPF. App supplies its existing IRepairRepository, IAttachmentService, AiEngine and run-store instances. Kestrel has HTTP infrastructure services but creates no second repository, provider engine, SQLite process or attachment root.

ObservableRepository wraps the existing singleton repository and publishes notifications only after durable saves. Both desktop and browser operations go through it. Desktop refreshes are coalesced on its dispatcher and preserve the current message draft and selected image IDs. Advanced editors still use optimistic revisions: a concurrent write rejects a stale editor save rather than overwriting evidence. Browser append operations reload and retry local writes only; inference is never repeated by a storage retry. The existing additive schema v2 remains unchanged. Optional caller-supplied attachment submission GUIDs are stored as ordinary attachment IDs, not in a second database.

No listener starts automatically. **Hub / dispositivi** provides start/stop, effective URL, address copy, network settings, pairing codes/QR, pending/approved devices and revocation. Settings are retained only for the current desktop process; startup remains stopped and loopback by default. The operator must explicitly activate LAN each application launch.

Notification-area support uses Windows Shell_NotifyIcon. Minimizing with Hub active hides the main window when the tray is available. Double-click restores it; the context menu can show the app or controls and request exit. Closing an active Hub offers continue in tray, stop and exit, or cancel. Active AI is cancelled and partial persistence must finish before exit. Explicit Stop revokes every browser session and pairing grant, cancels web-originated AI, waits for checkpoint/final persistence, closes event streams and stops Kestrel. Desktop-originated AI can continue when only the web server is stopped. A stopped/restarted server never restores old browser grants.

## Connection modes and TLS

Default is `http://127.0.0.1:8787`, bound to IPv4 loopback only. HTTP is for integration/development on the same Hub, never a phone or repaired PC. It does not prove LAN TLS. No wildcard, environment-supplied alternate endpoint, public-address bind, UPnP, router forwarding, automatic firewall rule, proxy or cloud endpoint is enabled.

LAN requires explicit activation, one assigned private interface address, port 1-65535, a DNS name or IPv4 address resolving to that interface, and a certificate selected by thumbprint from Personal/My in CurrentUser or LocalMachine. LAN exposes HTTPS only; it has no HTTP endpoint carrying credentials or customer data. Requests from public remote addresses are rejected. Network administrators must still restrict the host firewall to the intended private subnet and account for VPN/proxy topology.

Startup checks certificate private-key presence, validity dates, SAN hostname/IP matching without Common Name fallback, and a trusted server-auth chain with online revocation checks on Hub. Failure blocks startup, including unavailable trust/revocation prerequisites. Kestrel requires TLS 1.2/1.3. The Windows identity running Hub must have access to the private key; verify an actual handshake after deployment. No certificate passwords or private keys are supplied to browsers. [Kestrel endpoint configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/endpoints?view=aspnetcore-10.0), [SAN matching API](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509certificate2.matcheshostname?view=net-10.0).

Practical deployment options:

1. **Trusted DNS and publicly trusted certificate:** use a legitimate FQDN with laboratory DNS resolving it to the private Hub address. Obtain and renew an appropriate server certificate through the laboratory's certificate management process, then install it with its key in the selected Hub store. A public certificate does not require making this application publicly reachable. Public CAs normally do not issue certificates for RFC1918 addresses; use the validated DNS name rather than inventing a public-IP requirement.
2. **Laboratory-managed CA:** use an internal server certificate with correct SANs, chain and reachable revocation infrastructure. Distribute CA trust through an approved device-management process to authorized laboratory devices. Customer machines need their owner's explicit trust decision; TechForge never installs roots or modifies their trust stores. Prefer a publicly trusted DNS deployment when temporary customer-device access should not require trust changes.
3. **Loopback development:** use the explicitly labelled local HTTP mode for synthetic tests only. A development certificate trusted by Hub is not automatically trusted by a smartphone or another PC. Self-signed/untrusted, expired or name-mismatched LAN certificates are blockers, not warnings to bypass.

Confirm DNS, certificate renewal/expiry, private-key permissions, revocation reachability, browser trust and the firewall on every actual device. Do not ignore browser certificate warnings or disable validation. This milestone did not provision certificates or modify trust/firewall/network settings. Trusted LAN prerequisites were not supplied, so LAN/physical-device acceptance remains outstanding.

## Pairing and session model

Pairing has two stages. The operator selects **Associa dispositivo tecnico** or **Associa PC alla lavorazione corrente**, creating a grant bound to the profile and, for repair devices, one existing case. Codes have 80 random bits, are human-readable/grouped and copyable, expire after two minutes and can be redeemed once. A QR contains the endpoint plus that one-time code in a URL fragment, not a session token. Fragments are not sent in HTTP requests; the client removes it with history.replaceState immediately after reading it. Redeeming still requires an explicit browser action and device name.

Redemption consumes the grant and creates an unauthorized pending device. The operator separately approves its displayed name and remote address after identifying the intended device. Pending sessions expire after two minutes. Approved technician sessions last four hours. Repair sessions default to four hours and allow a 30–480-minute operator choice at grant creation. Sessions expire without automatic renewal. Desktop is the operator entry point for approval and revocation.

Session credentials are 256-bit random tokens in host-only HttpOnly SameSite=Strict browser session cookies. LAN cookies are Secure. The loopback HTTP test mode necessarily omits Secure and is prohibited off loopback. Only token hashes are held on Hub; grants and session state are process memory and disappear at Stop/restart. CSRF tokens stay in browser memory, never localStorage/sessionStorage. Every state-changing authenticated operation requires the session-bound CSRF header plus exact Origin. Pairing POST requires exact Origin and is rate-limited (five attempts per minute per address); global requests are also bounded. [ASP.NET CSRF guidance](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0).

A technician device can list active repairs, create provisional cases, select cases, read history, submit messages/photos and request/cancel AI within those cases. A repair device opens directly into its one assigned case and cannot list/create cases, change scope, access another case/attachment, browse knowledge, configure Hub/providers or receive credentials. Server-side checks apply to every operation and event subscription/delivery, not just controls hidden in HTML.

Revocation/expiry cancels the device's active event stream and web AI, invalidates unconsumed reviews for further use, and rejects subsequent reads/writes. Pending request cancellation tokens include session lifetime. **Disconnetti dispositivo** revokes and clears the browser cookie; client UI clears displayed repair/history/review state. Merely closing a tab does not revoke the session: browser session restoration can retain cookies. Always disconnect/revoke before returning a repaired PC. Revocation cannot erase data a user already photographed, copied, downloaded or retained outside this application; no remote wipe is claimed.

## Shared protocol and synchronization

Static hosting serves only three embedded resources: `/`, `/app.css`, `/app.js`. There is no filesystem/static-root browsing. Important endpoints:

| Endpoint | Rule |
| --- | --- |
| POST `/api/pair` | One-time code; creates pending device; Origin + pairing rate limit |
| GET `/api/session` | Current pending/approved device and in-memory CSRF value |
| POST `/api/disconnect` | Revoke this session, clear cookie |
| GET/POST `/api/cases` | Approved technician only; create uses client submission GUID |
| GET `/api/cases/{caseId}` | Server-checked case scope; authoritative sequences, revisions, metadata, history and retry trigger |
| POST `.../messages` | Scoped, CSRF protected; durable client GUID; same-ID/different-content rejected |
| POST `.../attachments` | Scoped raw PNG/JPEG body, bounded upload; submission GUID and encoded original-name headers |
| GET `.../attachments/{id}` | Same-case verified read only; no path parameters or arbitrary files |
| POST `.../ai/prepare` | Existing engine; scoped trigger/selected images; creates session/case-bound expiring review |
| POST `.../ai/approve` | CSRF; consume one review; approve exact reviewed text and fixed selected images |
| POST `.../ai/cancel` | Cancel shared Hub generation for the authorized case |
| GET `/api/events?caseId=...` | Approved session and case authorization at subscription AND every delivery |

Server-Sent Events are used instead of SignalR because the only real-time direction required is Hub-to-browser; commands use authenticated HTTP POST. This avoids a browser library dependency and token-bearing connection query strings. The session cookie authenticates events; the query contains only the case GUID. Heartbeats keep connections observable. Streams carry case changes, full current streaming-text snapshots, AI status, ready/revoked events. Each subscriber has a bounded queue. Dropped transient notifications are not durable history: ready/reconnect refetches authoritative case data, and overlapping refresh requests are coalesced/refetched. Desktop changes use the same event source. No global repair-device event subscription exists.

Original chat sequence IDs remain authoritative. Browser message and case submission IDs are durable GUIDs; repeated messages return the same record, and changed content with the same ID conflicts. Upload retries verify the original name/type/SHA-256 and return the same attachment. The browser retains uncertain submission IDs only in memory and never automatically reissues inference. Reloading fetches history rather than replaying pending submissions. Browser retry targets the actual failed run's stored trigger, not whichever technician message happens to precede a late assistant record.

## AI privacy and spending boundary

Browsers never call a provider. Prepare uses the existing Hub AiEngine and configuration, including consent, redaction, selected-image validation and case-only reconstruction. Browsers always receive a review, even if ordinary desktop text review is disabled. Instructions are read-only; evidence/current text can be edited. The review ID is bound to the requesting session, exact prepared case/trigger/settings/images and expires after five minutes. Another device/case cannot consume it. Images require explicit confirmation; prepared images are not replaced from a client-supplied list at approval. Selection is cleared after accepted submission.

Approval is consumed once and launch is guarded; the existing shared per-case engine and database run checks prevent duplicate inference across browsers and desktop. There is no network/provider/transport retry. Session revocation cancels associated web work; mere transient connection loss leaves the approved Hub task running so reconnection can recover durable output. Stop cancels web work and waits. Partial, failed, interrupted and usage persistence and automatic grounded memory remain owned by the original engine. Read-only browser memory shows evidence/review state and sources; significant confirmation/correction remains in WPF.

OpenRouter free-only and unit-price ceilings are enforced again before inference, including memory; browser input cannot replace settings or provider credentials. Prepared requests keep their captured configuration; changing settings later does not rewrite an approved request. Catalog prices are refreshed by the provider adapter at inference. The optional OpenAI API integration is explicitly labelled separately billed, not falsely described as free-only. See [provider policy](PROVIDERS.md). No ChatGPT OAuth or external registration was added.

## Upload/decoding threat model

Network photos are untrusted evidence. The server reuses the existing AttachmentService for names/extensions, MIME/signature, PNG/JPEG container/dimension checks (25 MiB, 40 megapixels, dimension cap), generated paths, traversal/reparse rejection, SHA-256, staging and original-byte preservation. The network layer sends streams, not arbitrary disk paths; two concurrent uploads, two downloads and two preparations are admitted, with time/body/connection limits. Import itself is serialized by the existing service. Cancellation/revocation/timeout propagates to ingestion and cleans uncommitted staging files. Unsupported HEIC/WebP/SVG/HTML and mismatched or invalid uploads fail explicitly. Nothing is automatically sent to AI.

Container checks are not a full codec-security certification or malware scan. Original bytes and EXIF metadata are preserved, not re-encoded/sanitized. Hub thumbnails still use the existing bounded WPF decode and can reject a file the container validator accepted; browsers use their own image decoders. Use maintained Windows/browser runtimes and treat images as potentially malformed. Full isolated codec decoding/scanning is future hardening, not silently claimed here. Browser replies have fixed image MIME, nosniff, no-store and no filesystem access; scripts/HTML/commands in chat/logs are rendered as text, never executed.

Security headers include restrictive self-only CSP, frame denial, no-referrer, nosniff and no-store for API/static/error/image responses. No CORS, provider-key endpoint, arbitrary hosted content, request/token logging, telemetry, browser data store, service worker or offline repair cache is added. Code copying is an explicit user action; clipboard/screenshot retention is outside the app's cache controls. Rate/connection/body limits reduce abuse but do not make an untrusted LAN a substitute for pairing and firewall restriction.

## Using a smartphone and customer PC

On a correctly deployed trusted LAN, open the exact HTTPS URL from **Copia indirizzo**, or scan the QR with the intended smartphone. Use its recognizable device name, submit, then approve that physical device on Hub. A technician can select an existing case or create a provisional title for an order photograph. **Scatta una foto** uses native camera selection; **Foto / screenshot** selects an existing image. Native facilities vary by browser; HEIC must be explicitly exported as supported PNG/JPEG first. Hub confirmation precedes optional image selection and AI review.

For a repaired PC, select its case on WPF, generate the repair-device code, open the trusted HTTPS URL, enter the temporary code/name, and approve the pending PC on Hub. It opens that case directly. No personal login, install, startup entry, service, remote shell or permanent agent is required. Revoke/disconnect when finished and verify access denial.

## Troubleshooting

- **Port occupied:** Stop another owned test listener or select an explicitly available port. Hub does not pick another interface/port silently.
- **Cannot connect from phone:** 127.0.0.1 belongs to the phone itself, not Hub. Activate a valid LAN configuration, use the displayed DNS URL and verify common authorized LAN/VPN routing; guest Wi-Fi client isolation may block it.
- **Name/trust/expiry error:** fix DNS/SAN/chain/renewal/private-key permissions and client trust through the approved lab process. Do not bypass the warning.
- **Firewall:** manually authorize the chosen application/port only for the required private subnet/profile, following lab policy. Do not turn the firewall off or enable public inbound access. TechForge does not change it.
- **Unauthorized/pending:** approve the exact device on Hub or generate a fresh code after expiry. Codes cannot be redeemed twice. A repair profile cannot change its case from the browser.
- **Upload rejected:** check original PNG/JPEG name, bytes, MIME, size and dimensions. Preserve uncertain submission IDs for explicit retry; do not blindly create new copies.
- **AI unavailable:** local chat/photos still work. Configure the provider on Hub only; inspect existing free quotas/privacy/price policy. A rate/price error never activates a paid fallback.

## Verification performed and exact acceptance steps

Automated tests use real Kestrel sockets on isolated loopback ports, temporary SQLite/attachment roots, synthetic content and mocked AI only. The original 81 tests remain. Networking tests cover lifecycle/default binding, one-time/expiring/pending pairing, unauthorized requests, origin/host/CSRF checks, case and attachment isolation, revocation including active SSE, idempotent/concurrent submissions, verified uploads, reconnect history, shared AI/approval binding/duplicate prevention/cancellation, stop invalidation, privacy/image approval, OpenRouter price blocking, certificate rejection, port conflict and safe client rendering patterns. They are not a physical-device or trusted-LAN certification.

Manual WPF verification launched copied Release binaries with an empty isolated temporary root, opened Hub controls and started the expected loopback endpoint. Browser automation could not continue: the browser connector was unavailable and native Firefox access was blocked by unsupported browser URL-policy enforcement. No browser visual, phone camera, QR scanning, tray restore, broad DPI, trusted LAN TLS or authenticated live inference acceptance is claimed. The owned preview process was stopped, its port confirmed closed, and no customer data or provider credentials were used.

Complete these steps on the intended lab deployment:

1. Supply/validate trusted TLS/DNS/private-key/firewall prerequisites; start Hub on the selected interface. Verify both the displayed effective endpoint and a valid browser certificate on every test device.
2. Create two synthetic cases on desktop. Pair/approve a technician phone/browser; verify the same case list and history. Attempt a pending code without approval and confirm no case access.
3. Create a provisional case from the browser, type a synthetic message and save. Observe it on desktop without losing an existing desktop draft; send a desktop message back and observe it in the browser.
4. Capture/select a supported synthetic photograph. Confirm receipt, original bytes and inline display on both clients. Reject HEIC/invalid/oversize input. Cancel/retry an upload and verify only one attachment.
5. With a deliberately configured legitimate provider and synthetic content only, review/redact text and explicitly approve selected images. Verify streaming, cancel/retry, actual stored usage and grounded memory; exercise free-only/price/rate-limit failures without paid fallback.
6. Disconnect network/reconnect during ordinary messaging and AI. Confirm authoritative sequences/history and no duplicated submissions or inference. Test simultaneous desktop/browser sends.
7. Pair the second browser as repair-device for case A. Confirm direct entry to A; attempt list/create/other-case attachment/API/event access to B and confirm rejection.
8. Revoke it during a stream/request. Confirm stream closure, rejected subsequent reads/writes, cancelled associated work and no access after refresh. Test expiry and one-time code replay.
9. Minimize/restore via notification area; exercise close choices. Explicitly Stop and confirm listener closure, session/grant invalidation and saved partial AI state. Restart and confirm old browsers cannot resume without new pairing.

Known limits: trusted-LAN/physical-browser acceptance above remains outstanding; full history/list reads are not paginated yet; technical memory review remains on desktop; sessions and networking settings are not persisted; portable Workbench uses the same Hub API over trusted HTTPS. There is no native mobile app, remote shell, cloud sync, report export or backup encryption. Browser no-store/session revocation cannot erase information already copied outside TechForge.

Final verification: full Release solution build succeeded with zero warnings/errors; all 110 automated tests passed (81 existing plus 29 networking cases). JavaScript passed `node --check`. No owned preview listener remained on port 8787 after teardown. No commit, push, publication, license change, external registration, live paid inference or customer data was used.

## Portable Workbench

Workbench uses the same case-bound repair session, verified image service and event stream. It accepts a repair-device code only and adds read-only diagnostic advertisement, approval and result routes scoped to the paired case. Use the separate physical Windows device, trusted HTTPS and local cleanup checks in [WORKBENCH.md](WORKBENCH.md). Browser and physical-device acceptance remain separate from loopback service tests.

## Milestone 05.1 Workbench session and profile

The Hub operator configures a repair-device lifetime of 30–480 minutes before issuing a repair grant. The default is 240 minutes and the timer runs from operator approval. Existing code redemption, pending approval, per-request case checks, immediate revocation and memory-only client session remain in force. Workbench supports provisioned certificate profiles with a verified authority and an additional leaf SHA-256 check over standard TLS validation. Profile rotation and revocation remain explicit lab operations. [Workbench trust and acceptance](WORKBENCH.md).

Investigation routes remain inside the repair-case prefix and share the cookie, CSRF, Origin and authorization middleware. A Workbench disconnect pauses its investigation and clears outstanding scope. Explicit resumption from a newly approved session is subject to the same case boundary, original expiry and remaining limits.


## Chat/photo phone profile and public references (December checkpoint)

The ChatPhoto profile is explicitly paired and operator-approved. It permits the laboratory conversation list, provisional case creation, messages, verified image upload/read and the same reviewed AI flow. It cannot advertise, approve or execute Workbench diagnostics or investigations. The /capture/ presentation hides technical administration and supports file/camera selection through the existing ingestion path. A phone talks directly to Hub while the repaired PC is off; Hub must remain running. No provider settings or credentials are sent to the phone.

Authenticated catalogue routes expose only public manufacturer metadata. Explicit PDF retrieval is POST/Origin/CSRF/session protected, rechecks authorization after work and links cancellation to the session. Source URLs come from the local validated catalogue, not arbitrary client URLs. The reader blocks redirects, bounds bytes/pages/text/time, serializes acquisition and rejects a fetched source hash mismatch. No case context or inference is sent externally by document retrieval.

Acceptance completed: isolated loopback HTTP tests for ChatPhoto messages, original-byte image replay, revocation, denied diagnostics; browser pairing/operator approval, shared synthetic conversation, message persistence, synthetic PNG upload and unchecked AI-image inclusion, responsive 390px presentation. This is not physical-phone camera, mobile background-resume or LAN TLS acceptance. Those remain pending on intended lab devices and explicitly trusted HTTPS networking.


## Configured hardware verification

Portable Workbench RAM/CPU suites use strict exact typed plans and one-case repair-session permits. They require manual single-operation approval, exact advertised plan matching and single-use claim; they are excluded from AI proposals and investigations. Phone chat/photo scope remains unable to approve or execute diagnostics. Partial typed evidence remains explicitly cancelled, timed out, unavailable or failed and never certifies hardware health. One approved continuous sensor stream may coexist with a separately approved resource suite. See [operation and acceptance details](HARDWARE_VERIFICATION.md).
