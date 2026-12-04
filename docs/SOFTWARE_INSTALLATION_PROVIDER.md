# Software installation provider contract

The reviewed package definitions below are metadata only. Workbench exposes them as manual preparation steps. There is no installer transport in production and no AI-exposed install command. M09.2 does not fetch manifests, binaries or install software.

| Stable operation | WinGet manifest identity | Publisher reviewed | Scope under consideration |
| --- | --- | --- | --- |
| prep.install.chrome v1 | Google.Chrome | Google LLC | machine |
| prep.install.reader v1 | Adobe.Acrobat.Reader.64-bit | Adobe | machine |
| prep.install.libreoffice v1 | TheDocumentFoundation.LibreOffice | The Document Foundation | machine |

A future adapter must resolve a specific package version and installer from the approved WinGet source, retain manifest hash verification, validate expected publisher and signature against the actual artifact, and permit only the reviewed scope and options. Microsoft documents exact case-sensitive identity, source, version and scope selection. This milestone does not construct an executable WinGet argument list. Installer agreements and optional bundle behavior need explicit review. Installer success is insufficient without separate registration verification. The fixture policy rejects cancellation, unknown outcomes and reboot-pending results as confirmed installation. Production timeouts, launch paths, process termination and reboot behavior must be validated per approved installer before enabling it.

The separate licensed Office option requires operator confirmation that a legitimate licence and approved deployment configuration are available. Office remains manual even with confirmation. Product choice, installation and activation are distinct. No deployment XML, account credentials or keys are stored in the workflow. Chrome defaults use the supported Windows Settings navigation under the intended user account. Workbench does not write UserChoice settings or infer the default from the installation.

- [WinGet exact selection, source, version and scope](https://learn.microsoft.com/windows/package-manager/winget/install)
- [Chrome manifests](https://github.com/microsoft/winget-pkgs/tree/master/manifests/g/Google/Chrome)
- [Acrobat Reader x64 installer manifest example](https://github.com/microsoft/winget-pkgs/blob/master/manifests/a/Adobe/Acrobat/Reader/64-bit/24.002.20736/Adobe.Acrobat.Reader.64-bit.installer.yaml)
- [LibreOffice manifests](https://github.com/microsoft/winget-pkgs/tree/master/manifests/t/TheDocumentFoundation/LibreOffice)
- [Office Deployment Tool overview](https://learn.microsoft.com/en-us/deployoffice/overview-office-deployment-tool)
- [Change default apps in Windows](https://support.microsoft.com/en-us/windows/apps/change-default-apps-in-windows)
