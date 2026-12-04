# M09.2 New PC preparation

Workbench **Procedure → Preparazione PC nuovo** plans preparation of an existing Windows installation. The existing preliminary Windows procedure remains in the catalogue. The preparation plan is versioned, deterministic and works independently of AI. It uses typed options for Windows Update, driver review, a separately reviewed manual reboot, Chrome, Acrobat Reader, Chrome defaults and an exclusive office-suite choice.

The workflow dispatches the existing registered inventory, storage, DISM CheckHealth and optional driver diagnostic operations through repair-session permits. The technician confirms the Windows installation and AC power where applicable. Critical storage evidence stops the procedure. After the storage step, the technician must review the observations and the free space on the actual Windows volume, or close the run with incomplete coverage. This checkpoint does not identify the Windows volume by guessing a drive letter or certify its free-space margin automatically. Already elevated Workbench and fresh local consent remain prerequisites for DISM. Driver observations are existing Windows PnP errors and do not certify manufacturer driver suitability.

## Availability and delivery status

Update, package installation, reboot and association changes are explicit manual steps in production. Their typed operation IDs are catalogue metadata and are never advertised as executable Hub operations. The UI can record a technician declaration or leave an action pending. The journal never promotes a declaration to an independently verified installation, Office activation or default-browser observation. A pending or unverified reboot pauses the procedure for manual review. Installed applications are followed by a separate reboot-status review. The M09.1 reboot and registration contracts remain synthetic.

The summary includes a Windows version when the existing inventory reports it, the bounded count of device errors if supplied by Workbench, scope and state, step reasons, pending work, and existing evidence IDs. It uses the existing reviewed case-message route. The default preparation path reports manual verification remaining or incomplete coverage as appropriate. It does not declare delivery readiness based on a manual check mark.

## Journals and recovery

M09.1 journals without preparation options still deserialize and their definitions retain the same shape. A different procedure cannot replace active, paused or uncertain work. An explicitly selected new procedure after a resolved terminal run atomically archives the old journal in the same directory before replacing the current journal. The retained archive is keyed by execution ID. Only the current journal is shown in Workbench. After a crash between the archive and replacement, the old journal remains authoritative and repeating the explicit replacement checks that the archive contents match. No permit can be reused after reopening.

## Acceptance checklist on an authorized lab target

1. Pair the correct Workbench to Hub. Preview the selected options and test a different case, session or target rejection. Confirm AC, Windows identity, storage observations and free space on the actual system volume.
2. Run the existing approved diagnostic stage. Exercise critical and unknown storage evidence and confirm a critical finding prevents maintenance dispatch. Validate driver observations against Device Manager.
3. Before implementing or enabling automatic updates, validate WUA with the policy, catalogue and reboot checks in [Windows Update Provider](WINDOWS_UPDATE_PROVIDER.md). Exercise no updates, denied policy, insufficient space, partial results and restart pending.
4. Before implementing or enabling software automation, review sources, versions, publisher, integrity, exact consent and independent registration on the authorized target. Check Office product and licensing separately. Verify browser association under the intended Windows account. [Software Installation Provider](SOFTWARE_INSTALLATION_PROVIDER.md)
5. Close and reopen after a confirmed step and after an uncertain result. Verify the journal retains the exact plan, case and evidence references. Confirm an explicit new run archives a resolved checkpoint and an uncertain run remains protected.
6. Reboot only under a separately authorized acceptance procedure. Validate the boot boundary and fresh repair authorization. No production reboot request or scheduled task is provided by M09.2.
7. Save a reviewed delivery summary. Compare its reported and verified observations to the reference evidence and confirm required actions are visible. Check keyboard navigation and Windows DPI on the target.

Native command, Windows Update, software installation and reboot acceptance remain pending. Synthetic tests do not activate any native provider.

See [synthetic previews](diagnostics-v2/new-pc-previews) and [verification](diagnostics-v2/VERIFICATION.md#m092-new-pc-preparation).
