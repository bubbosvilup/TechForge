# D06.3 Thermal Mode

Diagnostic Center and Workbench share the existing schematic, thermal projection, contextual details, and WPF history chart. Switching to **Monitoraggio temperature** opens the thermal view. **Monitora temperature** requests approval and starts sampling. Selection leaves the operation and component identity intact. **Interrompi**, **Panoramica**, navigation away, and unloading request cancellation. Inventory or target changes invalidate the displayed association. Cancelled or expired operations release the backend cooperatively. Historical readings remain dated and are no longer live.

## Sources and attribution

| Source | Scope | Diagram presentation |
| --- | --- | --- |
| Windows storage reliability temperature | Standard in both hosts. Up to 16 counters per cycle. | SATA and NVMe tiles can show a counter when the current snapshot has a unique provider identity and Windows reports an unambiguous counter association. Other counters remain separate in the graph. |
| NVIDIA core temperature through the existing verified NVML library | Diagnostic Center with the Advanced Sensors profile and exact local authorization. Existing driver and verified library required. | Individual provider series are shown in the graph. The current native adapter identifies adapters by NVML enumeration within its own namespace. GPU tiles stay at N/D when no authoritative inventory link exists. |
| CPU package, GPU hotspot, AMD/Intel GPU, motherboard, RAM, battery and PSU temperatures | Unavailable in this mode. | N/D. |

Storage uses the existing disk identity fingerprint and the documented Windows disk-to-counter association. The relationship and fingerprint are checked on both sides of the counter read. The current opaque inventory handle is attached only when both checks agree and the snapshot is still active. Storage identities, WMI paths and counter keys remain local to the provider. Ambiguous identities, missing identifiers, multiple counter associations, inventory refresh and replacement all prevent live attribution to the old tile. The component ID and sensor ID serve different purposes. Two sensors on a component retain separate histories.

The NVML and Windows provider series without an inventory association are provider observations. They may lack continuity if Windows or the driver reuses an identifier. No cross-session series continuity is inferred. GPU model names, capability labels and enumeration positions provide no attribution. Standard privileges, NVML verification, and the LibreHardwareMonitor and Professional blocks still apply.

[Microsoft MSFT_DiskToStorageReliabilityCounter documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-disktostoragereliabilitycounter)

## Collection and graph

- Diagnostic Center accepts 1, 2 or 5 seconds between completed cycles, with a five-minute acquisition limit. Native reads take additional time. No cycles overlap.
- Workbench uses the existing Standard repair-session operation, limited to five seconds and five samples at a one-second interval. The local operator accepts the exact operation and the Hub must issue and validate the case/session-bound permit. The runner honors permit and session expiration and the connection cancellation path. Live samples remain on the repair target and only the existing bounded summary goes to Hub as unverified Workbench evidence.
- The presentation keeps up to 300 points per series within five minutes and uses the existing diagnostic result budget. Graph controls toggle individual sensor series. The chart shares time and Celsius axes, draws gaps for missing samples and presents rolling minimum, maximum and average from valid values only. A value ages out of the live display after two configured intervals. The sensor details retain the last successful timestamp, provider and statistics while evidence is retained.
- Tile temperatures use neutral colors. Existing diagnostic health labels and findings remain independent. Unavailable readings display N/D. No temperature threshold or hardware-failure inference is applied.
- The existing AI proposal and permit contracts remain the route for AI-requested monitoring. Future diagnostic sequences can consume a bounded operation result and update the same workspace after the same approvals.

## Physical acceptance

On a separately authorized lab machine, inventory two SATA/NVMe disks and confirm that reported counters belong to the correct tile. Repeat with identical models, missing identities, an inventory refresh, and safe device replacement. Verify that ambiguous and replaced devices never inherit the previous tile temperature. Compare available readings with an independently authorized tool. Validate Advanced NVIDIA core telemetry only when the installed library passes the existing gate. Confirm absent CPU and hotspot telemetry render N/D.

On a separate authorized Workbench target, validate case binding, local consent, disconnect, revocation and expiry during a sampling cycle. Inspect the Hub evidence for bounded summaries and verify that the chart remains target-local. Check keyboard navigation and Windows scaling at 100%, 125% and 150% and verify the graph is reachable at 1280 × 720, 1920 × 1080, 2560 × 1440 and 3440 × 1440. Synthetic rendering covers presentation only.


D06.4 uses an independently approved Standard temperature step limited to five seconds and five samples. The sequence and interactive Thermal Mode do not start concurrently. Its Workbench step preserves the existing permit and transmission limits. [Diagnostic Sequence Engine](DIAGNOSTIC_SEQUENCE_ENGINE.md)
