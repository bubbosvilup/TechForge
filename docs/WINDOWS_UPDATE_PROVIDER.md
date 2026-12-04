# Windows Update provider contract

M09.2 defines typed readiness, discovery, exact selection, download, installation, verification and pending-reboot stages. Production Workbench provides manual guidance only. The injected Windows Update interface has fake test implementations. It is not wired to COM or advertised to Hub as executable.

A future Windows Update Agent adapter should use the machine's configured service selection and respect WSUS, deferrals and managed policies. It should use the documented search, download and install interfaces, map each result and obtain independently observed update identity/revision and reboot state. Discovery must distinguish ordinary security and quality updates from optional preview, feature, driver and firmware items. Unknown classifications and duplicate identities are ineligible. License acceptance is separate from selecting an update. This contract accepts already accepted agreements only.

The typed policy requires a reviewed storage context, sufficient observed bytes, administrative context, available network, permitted policy and no pending reboot. It validates the exact selected update IDs and revisions against current eligible candidates. A future adapter must bind the set to the current case-bound permit before download or installation. A successful and independently verified cycle without pending reboot can be followed by a separately approved cycle, up to three in the fixture policy. Partial, failed, cancelled and unknown outcomes never authorize an automatic repeat. The manual Workbench plan records the cycle budget as a review option, without claiming to control actions taken separately in Windows Settings.

Production acceptance requires testing the configured update service, direct and managed configurations, classification, license policy, exact selection revalidation, independent readback, insufficient space, cancellation, partial download/installation and reboot verification. No unsupported update executable, policy reset or update cache reset is provided.

- [Windows Update Agent interfaces](https://learn.microsoft.com/en-us/windows/win32/wua_sdk/interfaces)
- [IUpdateSearcher search and BrowseOnly](https://learn.microsoft.com/windows/win32/api/wuapi/nf-wuapi-iupdatesearcher-search)
- [IUpdate properties, including EulaAccepted](https://learn.microsoft.com/en-us/windows/win32/wua_sdk/iupdate-properties)
- [Windows Update client policies](https://learn.microsoft.com/windows/update/waas-configure-wufb)
