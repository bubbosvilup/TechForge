# Component identity and diagnostic state

A component reference is scoped by target, repair session, inventory execution and opaque local ID. Labels are display data. Inventories distinguish individual physical memory modules from system and Windows memory totals. Storage projects individually enumerated disks, their partitions and logical volumes. A volume associated with multiple partitions is shared by reference. Existing storage evidence retains capacity and drive letter data.

Provider-local IDs used during acquisition are separate. Storage uses a private fingerprint and revalidates the target at the native boundary. New enumerations issue new opaque disk handles. For supported native disks, a separate private provider key can match a unique current record to a unique previous record regardless of enumeration order. The key stays inside the provider. The exported continuity ID is random and scoped to the current workspace. Workbench creates a new workspace for a different repair session.

An unambiguous match preserves earlier attention and critical findings as historical. A new, duplicate, or missing provider identity cannot inherit another disk's findings. Removed devices lose their current handle and their case evidence remains available under its original snapshot. A missing fingerprint blocks targeted inspection. Workbench does not correlate identical RAM modules or GPUs across refreshes without reliable identifiers. Battery, power supply and cooling have representation categories with no additional native providers.

`ComponentDiagnosticState.Project` combines execution state, health, coverage and timestamped evidence for an exact component reference. Acquisition completion alone cannot show healthy scope. Prior attention and critical findings take precedence over a later unavailable or cancelled execution. Stale findings may remain available under their original inventory identity. The projection deliberately performs no inferred reconciliation across refreshes. The existing Center view models still own their active presentation and storage history.

## D06.2

The schematic selects existing component IDs. The RAM group is a presentation grouping, and individual buttons retain their module evidence. Workbench maps a selected disk to the active inventory execution and its opaque handle.
