# M09 registered Windows commands

| Operation / v1 | Fixed command | Limit | Availability |
| --- | --- | --- | --- |
| windows.dism.check | dism.exe /Online /Cleanup-Image /CheckHealth | 45 s | Elevated x64 Workbench, exact consent |
| windows.dism.scan | dism.exe /Online /Cleanup-Image /ScanHealth | 240 s | Elevated x64 Workbench, exact consent |
| windows.sfc.verify | sfc.exe /verifyonly | 240 s | Elevated x64 Workbench, exact consent |
| windows.dism.restore | dism.exe /Online /Cleanup-Image /RestoreHealth | Metadata only | Blocked |
| windows.sfc.repair | sfc.exe /scannow | Metadata only | Blocked |

The enabled commands inspect the currently running Windows installation. They can create or update Windows servicing logs and cause CPU and disk activity. CheckHealth checks recorded corruption status, ScanHealth scans the component store, and VerifyOnly checks protected system files without repairing them. Repair definitions can change Windows state and require separately reviewed privilege, repair and follow-up verification contracts before enablement. RestoreHealth can use repair sources. No repair source, installation path, argument, script or volume is accepted from a caller in M09.

- [Microsoft DISM package servicing reference](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/dism-operating-system-package-servicing-command-line-options?view=windows-11)
- [Microsoft Repair a Windows Image](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image?view=windows-11)
- [Microsoft SFC reference](https://learn.microsoft.com/windows-server/administration/windows-commands/sfc)


M09.2 does not register update, installer or reboot targets in the executable diagnostic catalogue. [Preparation catalogue](NEW_PC_PREPARATION.md)

## M09.3 notebook optimization

Notebook optimization reuses Windows DISM CheckHealth and optionally ScanHealth and SFC VerifyOnly. Its aggregate performance snapshot is a read-only diagnostic ID. Native repair, CHKDSK and volume optimization remain blocked in the notebook workflow. See [support matrix](NOTEBOOK_OPTIMIZATION.md).
