# D02 Hardware Inspector

The standalone Italian WPF application offers Panoramica and Hardware. D03 also implements a separate [Storage Inspector](STORAGE_INSPECTOR.md); Benchmark remains unavailable. There is no HWiNFO parity claim, stress load, fan control, repair operation, cloud, provider or database integration.

## Routine use

Startup is idle with Standard selected. Choose Panoramica Raccogli for Windows inventory plus a snapshot, Hardware Inventario Windows for inventory alone, or Snapshot for sensors only. Neither selecting a profile nor browsing availability opens hardware. Standard reads OS counters; Sensori avanzati requires a concrete local confirmation before its snapshot and a separate confirmation for each bounded monitor. Professional is labelled blocked and cannot execute.

Panoramica displays actual collected CPU/GPU identity, memory/storage observations and available temperatures/load, with unavailable fields preserved. Inventory values remain Windows/firmware reports. The top strip shows requested/result profile and effective process privilege; standard operation never launches elevated. An optional availability/requirements expander explains unsupported groups and prerequisites without requiring routine users to understand backend internals.

Hardware provides a hierarchy combining Windows inventory and separate sensor topology. Sensor nodes can filter a device and its descendants; Tutto l'hardware clears that selection. Inventory nodes are not falsely merged with sensor identities. The sensor table groups by hardware and sensor type, supports search/category/type filtering, and shows current/min/max/average, units, valid/missing counts, availability explanation, source and sample time. Rows and hierarchy are retained when identities/topology are unchanged so progress does not continually reset selection.

Checked Grafico sensors remain selected across searches/filters and form the next monitoring selection; up to 32 can be selected and eight graphed. With no checked sensors, monitoring covers all sensors in the displayed hardware/category/type scope. The local confirmation states profile, selected hardware, sensor count, interval, duration, max samples and JSON budget. Running parameters are immutable even if a display filter changes. Profile selection is disabled while execution is active.

Start/Stop are explicit. Monitoring is bounded, in memory and generates no load. Closing cancels and waits for release. Reset clears displayed statistics while preserving original exportable results. Export opens an explicit JSON save dialog for the last execution. No result file is written automatically. Charts use native WPF, separate scales, real sample timestamps and gaps for unavailable readings.

## Hardware coverage

See [BACKEND_CAPABILITY_MATRIX.md](BACKEND_CAPABILITY_MATRIX.md) for exact interfaces, prerequisites and unavailable reasons. Standard supplies CPU timing-delta utilization, reported logical frequencies and physical memory. The Windows provider may supply storage temperatures without direct SMART implementation. Advanced adds documented NVIDIA GPU query coverage only when an already installed signed compatible NVML library passes its gate. CPU thermal/power/voltage, board sensors/fans, AMD/Intel GPU telemetry and hotspot are currently unavailable; no inferred substitute is shown.

The existing WMI inventory selects named fields, not SELECT *, and remains limited to 32 records per class with a three-second enumeration timeout. It reads Win32_Processor, Win32_ComputerSystem, Win32_OperatingSystem, Win32_PhysicalMemory, Win32_BaseBoard, Win32_BIOS, Win32_VideoController, Win32_DiskDrive and MSFT_PhysicalDisk, plus read-only Windows SecureBoot state. Serial/CPU/PnP IDs, machine names and device paths are excluded. GPU AdapterRAM is deliberately not treated as reliable dedicated/shared memory; chipset is unavailable. Two storage providers may describe the same drive, so no deduplicated counts are claimed.

NVML memory accounting is driver/WDDM dependent. Intended fan RPM is not a physical rotation sensor. PCIe generation/width is a report of current link state, not measured bandwidth. Only supported explicit clock limitation flags are reported; high temperature alone does not establish throttling or a faulty device. All observations still require repair context and independent confirmation for significant conclusions.

## D01 correction

The original “LHM OS-memory-only” description was wrong: MemoryGroup 0.9.6 also attempts RAMSPDToolkit driver loading and SPD access. D02 blocks that class before constructing Computer and uses Windows APIs. The retained LHM dependency and attribution do not mean its hardware groups are enabled. See [D01_REVIEW.md](D01_REVIEW.md).

## Primary inventory references

- [Win32_Processor](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-processor)
- [Win32_PhysicalMemory](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-physicalmemory), [Win32_ComputerSystem](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-computersystem), [Win32_OperatingSystem](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-operatingsystem)
- [Win32_BaseBoard](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-baseboard), [Win32_BIOS](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-bios)
- [Win32_VideoController](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-videocontroller), [Win32_DiskDrive](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-diskdrive), [MSFT_PhysicalDisk](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-physicaldisk)
- [Microsoft HLK SecureBoot state](https://learn.microsoft.com/en-us/windows-hardware/test/hlk/testref/b0ea1e01-f036-4a87-9b8d-bae338e56086)

No live collector acceptance has been performed. Follow the separately authorized stages in [ACCEPTANCE.md](ACCEPTANCE.md).
