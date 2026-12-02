# Portable Workbench

TechForge Workbench is a Windows x64 WPF client for one repair conversation. It connects to the same embedded Hub as the browser client. Hub retains authoritative cases, sequence/revisions, images, paired-device sessions, provider settings and inference. Workbench keeps the session cookie, CSRF token, draft, previews and outstanding submissions in process memory.

## Build and run

Use the repository-selected .NET SDK on the build computer. Workbench targets .NET 10 Windows Desktop and the artifact includes its runtime.

```powershell
dotnet restore TechForge.slnx
dotnet build TechForge.slnx -c Release --no-restore
dotnet test TechForge.slnx -c Release --no-build

dotnet publish src/TechForge.Workbench -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o artifacts/Workbench/win-x64
```

On an **explicitly authorized test computer** that meets the [.NET Windows support policy](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions), run the executable from its unpacked location. Prioritize a current Windows 11 x64 system for acceptance. Windows 10 x64 testing should use an edition and release still covered by the relevant OS and .NET support policies.

```powershell
& '.\artifacts\Workbench\win-x64\TechForge.Workbench.exe'
```

The single-file artifact extracts native .NET dependencies before application startup. On Windows the default cache is under `%TEMP%\.net`. To inspect cleanup, run from a shell whose process environment sets `DOTNET_BUNDLE_EXTRACT_BASE_DIR` to a new private directory dedicated to the acceptance run. After Workbench exits, the authorized operator can remove only that dedicated cache. The application stores no case data there. A self-contained folder publish keeps runtime binaries alongside the executable and avoids bundle extraction. [Microsoft single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).

```powershell
dotnet publish src/TechForge.Workbench -c Release -r win-x64 --self-contained true -p:DebugType=embedded -o artifacts/Workbench/win-x64-folder
& '.\artifacts\Workbench\win-x64-folder\TechForge.Workbench.exe'
```

## Connectivity and trust

1. Start the existing Hub using the explicit private-interface HTTPS procedure. Enter the exact HTTPS authority shown in Hub in Workbench. Workbench requires HTTPS, system certificate chain and endpoint-name validation. HTTP loopback remains the browser development option. [Hub networking](HUB_NETWORKING.md).
2. On Hub, select a case and generate a repair-device code. Enter it in Workbench and approve the pending device on Hub. Verify that the displayed case is correct. The code is single-use and the approved repair session defaults to four hours. The Hub operator can set a duration from 30 to 480 minutes before issuing a repair grant.
3. Save technician messages locally to Hub, ask or retry AI with a separate outgoing review, and select images individually for AI. The session recovers history on reconnect and follows case-scoped SSE updates. Use the same device session after brief network loss. An expired or revoked session requires a fresh pairing.
4. Disconnect to revoke the session and clear Workbench state. If Hub is unreachable, Workbench still clears its state and reports that Hub revocation needs verification. Revoke the device on Hub if it remains active.

### Provisioned connection profile

Manual HTTPS entry remains available. A lab operator can provision a version 1 JSON profile with four fields and deliver it through a trusted channel. Confirm the authority and SHA-256 leaf certificate fingerprint independently before importing the profile. Workbench shows the provisioned values before use and stores the loaded profile only for the process lifetime. The profile does not confer case access.

```json
{
  "protocolVersion": 1,
  "authority": "https://hub.example.test:8787",
  "displayName": "Laboratory Hub",
  "certificateSha256": "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF"
}
```

Profile mode requires the exact HTTPS authority, the Windows trust chain, revocation checking, a matching SAN and a valid certificate lifetime in addition to the leaf pin. A pin cannot compensate for an untrusted CA. Before certificate renewal, distribute the replacement profile with an independently verified new pin and arrange a cutover. For compromise, revoke the certificate, remove/discard the old profile, rotate the certificate and distribute the verified new profile. No trust store is modified. Manual HTTPS uses normal platform validation. Discovery is deferred and Workbench performs no broadcast or scan.

## Conversational investigations

Write the repair objective in the composer and choose **Indaga**. Assisted mode is selected initially. Choose Manual for one read per confirmation, or select specific capabilities and explicitly grant bounded autonomy. The latter is limited to that device session, case, exact capability versions, empty parameters and configured limits. Out-of-scope capabilities still need their own confirmation.

A completed batch opens the review for the next AI turn with the original objective and relevant evidence. Cancel the review to keep the result local. **Rivedi invio** can reopen the pending review. If the assistant asks for an answer, use **Rispondi e continua** from the composer. Pause, revocation and termination are available from the conversation. Workbench also clears its local grant on connection loss. Resumption can retain submitted evidence and consumed limits but requires fresh local approvals for future reads.

Screenshot acquisition starts only after the technician selects a monitor and confirms capture. Region mode takes a temporary local image of that monitor, allows dragging a crop selection, then displays the cropped image for separate upload confirmation. Only the image confirmed in the last preview is uploaded. PNG attachment intake and later external image review are unchanged.

## Manual acceptance on an authorized computer

Use isolated Hub data, a synthetic case, a second unrelated synthetic case, a separate authorized Windows x64 device and a deliberately configured private lab network. Perform these checks under a standard Windows user. Record build/hash, Windows edition/build, hardware coverage, dates and results for each check.

- [ ] **Portable launch.** Copy the single executable to the device and launch it where the .NET Desktop Runtime is absent. Repeat with the folder build if it will be used. Check Italian labels, tab order, focus, keyboard activation, resizing, scroll access and 100%, 150% and 200% display scaling.
- [ ] **LAN and identity.** Connect to the exact trusted HTTPS name, then test deliberately mismatched and untrusted endpoints using authorized fixtures. Confirm pairing fails before a code reaches those endpoints. Provision a valid profile, then verify pin mismatch, expiry, SAN mismatch, revoked certificate and replacement profile behavior. Check browser loopback and LAN behavior separately using the networking checklist.
- [ ] **Physical pairing and isolation.** Redeem a repair code, observe the pending state, approve it on Hub and confirm that only the associated case is available. Exercise expiration, code reuse and attempted pairing with a technician code.
- [ ] **Conversation.** Send synthetic text from Workbench and Hub desktop and verify order, stable IDs and synchronization. Open/copy a fenced code block. Interrupt the connection during a local send and retry the unchanged draft to verify one saved message. Reconnect and verify durable history.
- [ ] **Approval.** Select several read-only operations. Cancel the confirmation and verify zero diagnostic execution. Approve an exact selection and check that all submitted entries have the expected capability version, case/session, approval UTC, execution times, privilege and state. Cancel during a long diagnostic and inspect the state.
- [ ] **System and hardware.** Compare Windows build, CPU, module and computer/board/BIOS/GPU fields with known test-device values.
- [ ] **Storage.** Verify disks, partitions, fixed volumes and free space against known test volumes. Confirm unsupported health data is labelled and distinguishes Windows health from comprehensive SMART.
- [ ] **Performance.** Collect a snapshot under idle and known benign load. Check CPU, memory, disk and bounded process output, and verify restricted accounts do not trigger elevation.
- [ ] **Battery, network and drivers.** Try a battery-equipped device and a desktop without a battery. Compare local IP/DNS data, inspect a known Plug and Play fixture, and verify that credentials, saved wireless passwords and unrelated device IDs are absent.
- [ ] **Events.** Use a device with a known synthetic/system test event in the last 24 hours. Verify that only bounded System error metadata appears and that event text, user identities and complete logs are absent.
- [ ] **Screenshot.** Capture the primary display, a secondary display and a selected region with synthetic content. Test a negative-coordinate monitor, mixed DPI and display changes. Discard a preview and verify no attachment. Repeat and attach. Verify original PNG and same-case access on Hub/browser/Workbench. Check multiple monitors, protected content and high DPI behavior. Include the attachment in an outgoing review and verify that uploading to Hub did not send it to the provider.
- [ ] **Live AI.** On Hub, explicitly configure an authorized OpenRouter key, consent and a free model advertising tools on Chat Completions. Approve a synthetic outgoing request, check streaming and the exact proposal card, and confirm no collectors run until local approval. After results arrive, confirm that Workbench opens the outgoing review automatically. Cancel once, verify that usage did not change, then reopen and approve the review. Verify the correlated interpretation and follow-up question handling. Review actual provider usage and confirm the free-only and routing policy. Test unsupported-model chat, manual diagnostics, AI cancellation and explicit retry.
- [ ] **Scope, limits and recovery.** Exercise all three modes. Verify a bounded grant executes only the exact authorized subset, out-of-scope reads prompt locally, revocation blocks new reads, and disconnect/re-pair retains submitted results and removes the old grant. Try the duration, repeat, count and usage limits.
- [ ] **Revocation and cleanup.** Revoke from Hub while Workbench is connected and during a synthetic workflow. Verify the transcript, previews and drafts clear, and that further API access and tool submission fail. Test normal disconnect and an offline close. Reopen Workbench and verify no prior session or case appears. Inspect only the designated run directory and configured bundle cache for installation/runtime artifacts. Verify no service, task, startup entry, certificate change or listener was created by Workbench.

Real Workbench execution, physical pairing, trusted LAN, hardware and storage collection, performance, battery/network/driver inspection, event inspection, screenshot acquisition, live AI tool calling and portable runtime cleanup are pending this manual acceptance. Automated tests use synthetic case data, mocked inference and mocked diagnostic/transport interfaces. The Release artifact was built without launching it or collecting data from the development workstation.

## Milestone 05 baseline verification

The Release solution built with zero warnings and zero errors. The full automated run passed 126 of 127 tests, including all 17 Milestone 05 tests. The existing DPAPI CurrentUser test failed before and after the change because the restricted test process could not access the Windows user protection context. The workstation had the .NET 11 runtime, so the .NET 10-targeted test suite ran with process-local major-version roll-forward.

The local single-file win-x64 publish produced one 140,126,066-byte executable. Its SHA-256 is `CC9CC7F2C930E3D75D35D33116078F3DA4F6B054E203CF458911BCB83DEA5048`.

## Milestone 05.1 build variants

```powershell
dotnet publish src/TechForge.Workbench -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o artifacts/Workbench/05.1/self-contained
dotnet publish src/TechForge.Workbench -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=embedded -o artifacts/Workbench/05.1/compressed
dotnet publish src/TechForge.Workbench -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=embedded -o artifacts/Workbench/05.1/framework-dependent
```

Launch a selected variant only on an explicitly authorized test device.

```powershell
& '.\artifacts\Workbench\05.1\self-contained\TechForge.Workbench.exe'
```

The framework-dependent build requires the .NET 10 Windows Desktop Runtime x64. Both self-contained variants carry the runtime. Compression trades size for decompression at startup and potentially more private working memory. Keep the uncompressed self-contained build as the existing deployment choice until authorized startup, memory and cleanup measurements are available. No trimming or native AOT was enabled. [Microsoft single-file packaging](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).

| Variant | Executable size |
| --- | ---: |
| Self-contained | 140,187,506 bytes |
| Compressed self-contained | 65,064,588 bytes |
| Framework-dependent | 592,730 bytes |

The Release build reported zero warnings and zero errors. All nine Milestone 05.1 tests passed. The full suite passed 135 of 136 tests, with the pre-existing DPAPI failure below. Local packaging succeeded for all three variants. Startup speed, memory usage and runtime cleanup remain pending on an authorized device.

## DPAPI acceptance

The existing isolated Windows test remains enabled. It calls `ProtectedData.Protect` with `CurrentUser` and a synthetic input before TechForge creates the settings directory or writes encrypted bytes. The native call reported a user-protection-context error on this workstation both before and after the milestone changes. Repository inspection found no new credential storage path, fallback or change to the DPAPI scope. The tests targeted .NET 10 and ran through the installed .NET 11 runtime via process-local major roll-forward. This run cannot separate a restricted Windows user/profile condition from possible runtime differences. Repeat the test under a normal authorized Windows user profile with the project's .NET 10 runtime before accepting DPAPI, and compare with roll-forward only if the result differs.
