# M09.3 Notebook optimization

Workbench registers **Velocizzazione notebook** in the shared durable catalogue. A saved option set produces a versioned, deterministic plan. The default enables the baseline pair, integrity checks, and startup and power review. Before optional work the technician confirms the target and symptom, runs inventory and storage diagnostics, and reviews the Windows-volume association, free space and available health evidence. Critical storage stops the workflow. Missing SMART or NVMe coverage requires operator review and conveys no healthy classification.

| Capability | Available path | Blocker or operator action |
| --- | --- | --- |
| System and storage inventory | Existing read-only Windows diagnostics | Coverage depends on target and Windows provider. Review health evidence and free space. |
| Performance snapshots | Aggregate read-only Windows counters via `performance.snapshot` | Physical collection and repeatability remain pending lab acceptance. |
| Windows integrity | Existing registered DISM CheckHealth and optional DISM ScanHealth and SFC VerifyOnly | Each dispatch uses the existing local authorization and privilege rules. Review repairable or uncertain results. |
| DISM RestoreHealth and SFC Scannow | Manual repair review with typed evidence | Native repair remains blocked pending acceptance and validation of source, privilege, backup and recovery. |
| NTFS online scan | Typed target and safety policy with manual review | No native workflow adapter. Review exact healthy local NTFS volume, capability, free space and privilege. |
| Temporary cleanup | Typed preview and accounting policy exercised with synthetic inputs | No enumeration or deletion adapter. Preview is limited to tracked tool-owned files. |
| Media-aware storage optimization | Typed volume and media policy exercised with synthetic inputs | No native adapter. Review exact local volume, health, media type, TRIM support or rotational status and privilege. |
| Startup apps, visual effects and power mode | Manual Windows review | No enumeration or setting changes. Exclude protected, unknown and policy-managed startup items. Bind a settings review to the current profile and record the prior value. |
| Reboot and recovery | Manual review and existing synthetic recovery | Pending or unverified reboot pauses the workflow. Production reboot and automatic resume remain unavailable. |

Cleanup policies reject ambiguous paths, traversal, reserved file names, duplicate identities, locked files and reparse points. Identity must still match at the point of an approved operation. Preview bytes and confirmed reclaimed bytes are tracked separately. The policy does not provide an executor. Never infer SSD support from a volume label or optimize unknown or unhealthy media.

The shared journal records plan, approval, dispatch intent, evidence, receipts and interruption state under the existing case, Hub and local target scope. Snapshots advance atomically with receipts. Manual reports remain operator evidence. A lost receipt leaves an unknown outcome and requires review. The final state reflects blocked or unresolved steps and missing, limited or noncomparable checkpoints.

[Performance methodology](PERFORMANCE_BASELINE.md) · [Alpha acceptance plan](ALPHA_ACCEPTANCE_PLAN.md) · [Synthetic WPF previews](diagnostics-v2/notebook-previews/)

Windows behavior references

- [DISM image repair](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image)
- [CHKDSK](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk)
- [Optimize-Volume](https://learn.microsoft.com/en-us/powershell/module/storage/optimize-volume)
- [Startup apps](https://support.microsoft.com/en-us/windows/experience/startup-boot/configure-startup-applications-in-windows)
- [Windows performance and visual effects](https://support.microsoft.com/en-us/windows/experience/performance-optimization/tips-to-improve-pc-performance-in-windows)
- [Windows power mode](https://support.microsoft.com/en-us/windows/experience/change-the-power-mode-for-your-windows-pc)
