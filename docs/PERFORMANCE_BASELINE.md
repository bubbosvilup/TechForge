# Notebook performance snapshots

Each checkpoint makes one bounded aggregate collection. It records total CPU utilization, available memory in MiB, committed memory percentage and aggregate disk bytes per second. It carries UTC time, approved session and target scope, evidence identity and a versioned counter definition. Missing or invalid counters remain unknown. The collector does not enumerate processes or start a workload. A single snapshot captures the conditions at that time and cannot establish sustained speed or attribute a change to an intervention.

The technician confirms the Windows session, workload, recent reboot, update activity, thermal state and AC or battery context at each checkpoint. Collect again under equivalent conditions if the result is limited. Comparison requires distinct evidence in the same scope and approved session, the same counter definition and known equivalent conditions. Limited or noncomparable pairs suppress deltas. Comparable pairs show absolute change, and relative change is omitted when the initial value is zero. Throughput and resource utilization changes alone do not identify a performance improvement.

Review the pair and unresolved work before reporting the outcome. Keep operator observations and machine measurements separately attributable. See [Notebook optimization](NOTEBOOK_OPTIMIZATION.md).
