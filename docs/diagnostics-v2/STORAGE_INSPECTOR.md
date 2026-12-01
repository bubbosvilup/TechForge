# D03 native Storage Inspector

D03 extends the independent diagnostic solution on feature/diagnostics-v2. It retains the shared execution engine, D01/D02 sensor/inventory functionality, dependency locks and attribution. It adds no benchmark, load generator, repair, service, provider integration or driver installation. No CrystalDiskInfo compatibility/parity claim is made.

## Architecture and actual coverage

Acquisition, transport, parsing, interpretation and presentation are separate:

- `WindowsStorageDiscovery` performs fixed named-property WMI queries for Windows disks, partitions, volumes and explicit reliability associations. A Windows disk object can represent a virtual/RAID logical device. No physical backing is guessed.
- `StorageTopologyMapper` maps only reported partition/volume relationships. Spanned/multiple-partition relationships retain their ambiguity. Unassociated volumes remain in the enumeration's global volume list.
- `WindowsStorageProtocolReader` opens only internally generated PhysicalDrive numbers after identity revalidation. Its private handle API accepts an enum of four reviewed reads, not IOCTLs, paths or arbitrary command bytes.
- `StorageBinaryParser` independently validates/decodes fixed protocol payloads. ATA data/threshold checksums, identifiers, lengths and register errors are checked. NVMe little-endian 128-bit counters use BigInteger and exact decimal strings.
- `StorageHealthAnalyzer` derives bounded deterministic findings, preserving reported Windows/protocol evidence, unknown coverage and source execution references.
- `StorageWorkspace` retains a bounded session catalog and the last inspection per disk. It is invoked through the existing single-execution engine. `storage.health.analyze` reads cached evidence only; it performs no hidden acquisition.
- `StorageInspectorViewModel` and WPF view call only registered tools. No collector runs on construction, navigation or disk selection.

Enumeration covers up to 32 MSFT_Disk objects, 128 partitions, 64 volumes and bounded association records. Public disk evidence includes model, manufacturer, firmware, capacity, interface, logical/physical sectors, partition style, operational code, reported health and reported partitions/volumes. Media type is used only when Windows disk/physical-disk identity, size and bus yield exactly one match, or when ATA IDENTIFY word 217 reports it. Missing manufacturer/media/offsets remain unavailable. Partition byte offsets are not queried. Volume total/available/used capacity and filesystem/drive letters are distinct from disk capacity. Customer-defined volume labels are never queried.

Private UniqueId values are used only to compute acquisition fingerprints, and WMI object paths only to join explicit associations. Neither fingerprints, hardware IDs, object paths, serials nor raw device paths are included in normalized tool output. ATA IDENTIFY is acquired only after direct-access approval; its serial words are not decoded/exported, and the original identify sector is not placed in the result. No complete NVMe Identify query is implemented; Windows supplies identification, and only the health log is queried natively.

Every enumeration issues new opaque disk GUIDs and invalidates the previous selection/evidence catalog. Before a read, Windows identity/number/bus/capacity is revalidated; direct transport also checks before/after opening and the workspace checks after reading. Removal/change discards unattributable protocol data. Already collected Windows evidence can remain as partial, timestamped history. This minimizes stale-device attribution but is not an absolute guarantee against adversarial hardware identity reuse or a native hotplug race; no destructive command is available even in those cases.

## Technician workflow

Open Storage without activating any collector. Press Enumera dischi for Standard Windows metadata. Select an opaque session disk, then Ispezione Windows for reported reliability counters, or SMART/NVMe for an explicitly reviewed direct read. The confirmation names the disk/model/capacity/interface/session and exact operation; declining does not even collect Windows reliability data for that action. ATA physical handles require Windows read/write rights, commonly denied without elevation, but TechForge never launches elevated and sends only data-in allowlisted commands.

The dark Italian UI has separate tables: ATA normalized current/worst/threshold/raw hex/raw unsigned representation, and Windows/NVMe field/value/unit/source/availability. Raw unsigned ATA display is **not** a vendor-specific count or time interpretation. Attribute search filters both tables. Summary, partitions/volumes, protocol availability, health findings and explicit JSON export are available. No fake live values are displayed. Topology and volume capacities refer to the last explicit enumeration; an inspection does not silently re-enumerate/rebind opaque IDs.

Analysis reports Good, Attention, Critical or Unknown with coverage limits. Good is possible only for a valid NVMe log without the implemented adverse conditions and with composite temperature available; it means no conditions detected within that limited protocol report, not a verified healthy drive or repair outcome. ATA above-threshold/unknown raw data alone remains Unknown. Reported normalized threshold crossings and Windows warning/unhealthy status retain their distinct sources. NVMe critical flags, media errors, spare shortage and endurance estimates can generate grounded attention/critical findings. Percentage Used is not converted into an exact remaining-life percentage. Unsafe shutdown/error-log counts do not automatically prove media degradation.

Where degradation evidence exists, findings advise prioritizing data preservation before intensive work. No cloning, backup, self-test, repair or benchmark is started. Unknown vendor SSD attributes, ambiguous raw encodings and unavailable fields stay unknown. Common ATA IDs 05, 09, 0C, C2, C5, C6 and C7 are labelled as common IDs only; no universal raw units or model-aware profile is invented.

NVMe health counters remain decimal strings even beyond 64 bits. Data Units use the protocol's rounded thousands of 512-byte units; the multiplied byte representation remains explicitly rounded-source data. Temperatures convert Kelvin to Celsius with 273.15; absent sensor zero/FFFF remains null. Temperature-time fields are minutes. Raw health log bytes are separate from normalized fields and contain no Identify serial/model block.

## Boundaries

Only native Windows NVMe health property queries and native SATA ATA read commands are implemented. USB bridges, RAID member access, Storage Spaces members, virtual disks, legacy parallel ATA and vendor transport fallbacks remain unsupported. No SMART enable/disable, RETURN STATUS command, self-test, firmware, sanitize, format, raw write, SCSI vendor probe or benchmark exists. Standard Windows counter coverage is not a full SMART table. Native calls are synchronous/cooperative; a timeout/cancellation does not forcibly kill blocked kernel/vendor code. See [STORAGE_BACKEND_MATRIX.md](STORAGE_BACKEND_MATRIX.md) and [ACCEPTANCE.md](ACCEPTANCE.md).

All code coverage and passing tests are synthetic verification. No real disk collector, handle or protocol request was executed during development. Separate explicit owner authorization is required for live acceptance.
