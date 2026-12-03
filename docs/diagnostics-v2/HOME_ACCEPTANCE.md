# Diagram First home acceptance

Run these commands from the TechForge checkout on the authorized home computer. The launch commands open real applications.

```powershell
git fetch origin
git switch feature/diagram-first
git merge --ff-only origin/feature/diagram-first

$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet build TechForge.slnx -c Release
dotnet build docs/diagnostics-v2/TechForge.Diagnostics.slnx -c Release
dotnet test TechForge.slnx -c Release --no-build
dotnet test docs/diagnostics-v2/TechForge.Diagnostics.slnx -c Release --no-build

dotnet run --project src/TechForge.Diagnostics.Center/TechForge.Diagnostics.Center.csproj -c Release --no-build
# Start Workbench separately on the authorized repair computer.
dotnet run --project src/TechForge.Workbench/TechForge.Workbench.csproj -c Release --no-build
```

In a checkout without a local feature branch, use `git switch --track origin/feature/diagram-first` in place of the switch and merge above.

1. Start Diagnostic Center as a normal user. Confirm it opens idle. Choose **Analizza** and verify visible progress and that inventory alone leaves component health unverified.
2. Use Tab and Enter or Space to select the CPU, individual RAM modules, and each disk. Confirm selection changes the contextual panel without starting a reading. Check readability at 100%, 125%, and 150% display scaling and on narrow and wide windows.
3. Compare disk capacity, drive letters and used/free space with known test-device data. Check a multi-volume disk and a volume with unavailable usage. Confirm usage has no invented zero and shared volume capacity is not attributed to each disk.
4. Review the selected-disk analysis prompt. Decline once and confirm no protocol reading starts. Then perform an authorized read and verify scope, availability and findings. Select another component and return to check that findings are retained. The standalone **Analizza disco** action may use Windows-only inspection when direct acquisition is unavailable.
5. Connect Workbench to an authorized home Hub with a synthetic repair case. Approve pairing on Hub, then confirm **Analizza** and selected-disk actions prompt on Workbench and target the displayed case and disk. Revoke the session and confirm further actions require a new authorization.

Ordinary inventory and standalone startup use normal user rights. Direct SMART/NVMe and monitoring require a separate local confirmation for the requested operation. ATA SMART may need administrator rights to open the selected disk. If an ATA read is explicitly authorized, restart the relevant application as administrator on the authorized test computer and repeat the local operation approval. TechForge does not elevate itself. NVMe access still depends on the device and Windows policy. Unsupported transports and DiskSpd remain outside this acceptance procedure.

Record the existing DPAPI profile-context test failure or any recurrence of the intermittent Hub pairing I/O error. Unmatched sensors cannot supply a component temperature, and SMART observations cover only the reported scope. Synthetic previews remain separate from physical acceptance.
