# Diagnostic subsystem file manifest — D04

> Historical checkpoint inventories follow. Branch names, file counts and isolation statements describe their original checkpoints, not the current repository. Diagnostics and their tests now also belong to the root `TechForge.slnx`; use `git ls-files` for the current inventory. See [repository consolidation](../REPOSITORY_MAINTENANCE.md).

All files were new additions during D01–D04 implementation. At the owner's explicit request, this checkpoint is committed/pushed to feature/diagnostics-v2 and development is paused. Changes stay inside the four diagnostic directories; root solution, Hub, AI, Mobile, Workbench and existing App are untouched. No merge is performed. Original locks and attribution materials are retained.

D04 added: BenchmarkContracts.cs, BenchmarkTools.cs, DiskSpdAdapter.cs, BenchmarkProcess.cs, TrustedDiskSpd.cs; Center BenchmarkViewModel.cs and BenchmarkView.xaml/.cs; BenchmarkTests.cs; STORAGE_BENCHMARK.md, BENCHMARK_SAFETY.md; upstream DiskSpd source license and official release EULA.

D04 updated: library Contracts.cs, ToolRegistry.cs, DiagnosticEngine.cs, StorageTools.cs; Center App.xaml.cs, DiagnosticCenterViewModel.cs, MainWindow.xaml; ARCHITECTURE, TOOL_CONTRACTS, THIRD_PARTY, ACCEPTANCE, VERIFICATION and this manifest.

D04 production benchmark remains explicitly unavailable; native volume/file identity lease and binary distribution eligibility are outstanding. Plan/parser/comparison and injected execution safety are testable. See STORAGE_BENCHMARK.md for actual support and gates.

Generated bin/obj, portable SDK, downloaded review archive and isolated final verification outputs are ignored prerequisites, not source deliverables. The complete file list follows.

Files: 99

- docs/diagnostics-v2/ACCEPTANCE.md
- docs/diagnostics-v2/ACCEPTANCE_FINDINGS.md
- docs/diagnostics-v2/ARCHITECTURE.md
- docs/diagnostics-v2/BACKEND_CAPABILITY_MATRIX.md
- docs/diagnostics-v2/BENCHMARK_SAFETY.md
- docs/diagnostics-v2/D01_REVIEW.md
- docs/diagnostics-v2/DEPENDENCIES.json
- docs/diagnostics-v2/FILES.md
- docs/diagnostics-v2/HARDWARE_INSPECTOR.md
- docs/diagnostics-v2/LHM-0.9.6-LICENSE
- docs/diagnostics-v2/LHM-0.9.6-THIRD-PARTY-NOTICES.txt
- docs/diagnostics-v2/SMART_INTERPRETATION.md
- docs/diagnostics-v2/STORAGE_BACKEND_MATRIX.md
- docs/diagnostics-v2/STORAGE_BENCHMARK.md
- docs/diagnostics-v2/STORAGE_INSPECTOR.md
- docs/diagnostics-v2/THIRD_PARTY.md
- docs/diagnostics-v2/TOOL_CONTRACTS.md
- docs/diagnostics-v2/TechForge.Diagnostics.slnx
- docs/diagnostics-v2/UX_DESIGN.md
- docs/diagnostics-v2/UX_ITERATION_2.md
- docs/diagnostics-v2/VERIFICATION.md
- docs/diagnostics-v2/dependency_inventory.py
- docs/diagnostics-v2/synthetic-previews/benchmark-unavailable.png
- docs/diagnostics-v2/synthetic-previews/empty.png
- docs/diagnostics-v2/synthetic-previews/memory.png
- docs/diagnostics-v2/synthetic-previews/monitoring-details.png
- docs/diagnostics-v2/synthetic-previews/overview-1280x720.png
- docs/diagnostics-v2/synthetic-previews/overview-1920x1080.png
- docs/diagnostics-v2/synthetic-previews/overview-2560x1440.png
- docs/diagnostics-v2/synthetic-previews/overview-3440x1440.png
- docs/diagnostics-v2/synthetic-previews/overview.png
- docs/diagnostics-v2/synthetic-previews/storage.png
- docs/diagnostics-v2/upstream/CrystalDiskInfo-LICENSE.txt
- docs/diagnostics-v2/upstream/DiskSpd-LICENSE.txt
- docs/diagnostics-v2/upstream/DiskSpd-v2.3-EULA.txt
- src/TechForge.Diagnostics.Center/AdaptiveOverviewPanel.cs
- src/TechForge.Diagnostics.Center/App.xaml
- src/TechForge.Diagnostics.Center/App.xaml.cs
- src/TechForge.Diagnostics.Center/BenchmarkView.xaml
- src/TechForge.Diagnostics.Center/BenchmarkView.xaml.cs
- src/TechForge.Diagnostics.Center/BenchmarkViewModel.cs
- src/TechForge.Diagnostics.Center/ComponentIllustration.cs
- src/TechForge.Diagnostics.Center/ComponentPresentation.cs
- src/TechForge.Diagnostics.Center/ComponentTopology.xaml
- src/TechForge.Diagnostics.Center/ComponentTopology.xaml.cs
- src/TechForge.Diagnostics.Center/DiagnosticCenterViewModel.cs
- src/TechForge.Diagnostics.Center/InverseBooleanToVisibilityConverter.cs
- src/TechForge.Diagnostics.Center/LocalInteraction.cs
- src/TechForge.Diagnostics.Center/MainWindow.xaml
- src/TechForge.Diagnostics.Center/MainWindow.xaml.cs
- src/TechForge.Diagnostics.Center/MonitoringSettingsWindow.xaml
- src/TechForge.Diagnostics.Center/MonitoringSettingsWindow.xaml.cs
- src/TechForge.Diagnostics.Center/SensorChart.cs
- src/TechForge.Diagnostics.Center/SensorMetric.cs
- src/TechForge.Diagnostics.Center/SensorPresentationState.cs
- src/TechForge.Diagnostics.Center/StorageInspectorView.xaml
- src/TechForge.Diagnostics.Center/StorageInspectorView.xaml.cs
- src/TechForge.Diagnostics.Center/StorageInspectorViewModel.cs
- src/TechForge.Diagnostics.Center/TechForge.Diagnostics.Center.csproj
- src/TechForge.Diagnostics.Center/packages.lock.json
- src/TechForge.Diagnostics/AssemblyInfo.cs
- src/TechForge.Diagnostics/AtaModelInterpreter.cs
- src/TechForge.Diagnostics/BenchmarkContracts.cs
- src/TechForge.Diagnostics/BenchmarkProcess.cs
- src/TechForge.Diagnostics/BenchmarkTools.cs
- src/TechForge.Diagnostics/BuiltInTools.cs
- src/TechForge.Diagnostics/Contracts.cs
- src/TechForge.Diagnostics/DiagnosticEngine.cs
- src/TechForge.Diagnostics/DiskSpdAdapter.cs
- src/TechForge.Diagnostics/LibreHardwareMonitorBackend.cs
- src/TechForge.Diagnostics/NvidiaSensorBackend.cs
- src/TechForge.Diagnostics/NvmlNativeApi.cs
- src/TechForge.Diagnostics/SensorBackendRouter.cs
- src/TechForge.Diagnostics/StorageContracts.cs
- src/TechForge.Diagnostics/StorageParsing.cs
- src/TechForge.Diagnostics/StorageProtocolQueries.cs
- src/TechForge.Diagnostics/StorageTools.cs
- src/TechForge.Diagnostics/TechForge.Diagnostics.csproj
- src/TechForge.Diagnostics/ToolRegistry.cs
- src/TechForge.Diagnostics/TrustedDiskSpd.cs
- src/TechForge.Diagnostics/TrustedNvmlLibrary.cs
- src/TechForge.Diagnostics/WindowsHardwareInventory.cs
- src/TechForge.Diagnostics/WindowsStorageDiscovery.cs
- src/TechForge.Diagnostics/WindowsStorageTemperatureBackend.cs
- src/TechForge.Diagnostics/WindowsSystemSensorBackend.cs
- src/TechForge.Diagnostics/packages.lock.json
- tests/TechForge.Diagnostics.Tests/AdvancedBackendTests.cs
- tests/TechForge.Diagnostics.Tests/AdvancedFixtures.cs
- tests/TechForge.Diagnostics.Tests/BenchmarkTests.cs
- tests/TechForge.Diagnostics.Tests/EngineTests.cs
- tests/TechForge.Diagnostics.Tests/Fixtures.cs
- tests/TechForge.Diagnostics.Tests/Iteration2Tests.cs
- tests/TechForge.Diagnostics.Tests/PresentationAndSmartTests.cs
- tests/TechForge.Diagnostics.Tests/StorageFixtures.cs
- tests/TechForge.Diagnostics.Tests/StorageTests.cs
- tests/TechForge.Diagnostics.Tests/TechForge.Diagnostics.Tests.csproj
- tests/TechForge.Diagnostics.Tests/ViewModelTests.cs
- tests/TechForge.Diagnostics.Tests/VisualAcceptanceTests.cs
- tests/TechForge.Diagnostics.Tests/packages.lock.json

## UX and diagnostic-quality checkpoint files

New:

- `src/TechForge.Diagnostics/AtaModelInterpreter.cs`: explicit vendor/model/firmware interpretation metadata and derived fields.
- `src/TechForge.Diagnostics.Center/ComponentPresentation.cs`: normalization, typed component/disk/volume models and source-preserving projection.
- `src/TechForge.Diagnostics.Center/SensorMetric.cs`: monitoring summaries and operator error messages.
- `src/TechForge.Diagnostics.Center/ComponentTopology.xaml` and `.xaml.cs`: original selectable vector map.
- `src/TechForge.Diagnostics.Center/MonitoringSettingsWindow.xaml` and `.xaml.cs`: compact bounded-monitoring configuration dialog.
- `tests/TechForge.Diagnostics.Tests/PresentationAndSmartTests.cs`: synthetic formatting, topology, selection, state, HGST, health, identity, privileges, cancellation and storage workflow regression cases.
- `tests/TechForge.Diagnostics.Tests/VisualAcceptanceTests.cs`: isolated STA WPF rendering/layout checks and labelled temporary preview PNGs.
- `docs/diagnostics-v2/UX_DESIGN.md`, `ACCEPTANCE_FINDINGS.md`, `SMART_INTERPRETATION.md`: design, staged acceptance and source/rule coverage.
- `docs/diagnostics-v2/synthetic-previews/*.png`: labelled synthetic initial, overview, hardware, storage and unavailable-benchmark previews; never real evidence.

Updated:

- Center: `App.xaml`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `DiagnosticCenterViewModel.cs`, `StorageInspectorViewModel.cs`, `StorageInspectorView.xaml`, `BenchmarkView.xaml`, `BenchmarkViewModel.cs`.
- Engine: `StorageTools.cs`, `WindowsHardwareInventory.cs`, `WindowsStorageDiscovery.cs`.
- Documentation: `ARCHITECTURE.md`, `VERIFICATION.md`, `ACCEPTANCE.md`, `THIRD_PARTY.md`, this file.

No dependency/project/lock changes, public tool/input contract changes, Hub/Workbench/main-app changes, commit or push.

## UX iteration 2 additions and revised surfaces

- `AdaptiveOverviewPanel.cs`: bounded 60/40 arrangement and narrow stacking.
- `ComponentIllustration.cs`: original WPF CPU, RAM, GPU, board, storage and battery vectors.
- `InverseBooleanToVisibilityConverter.cs`: secondary/empty-state visibility.
- `SensorPresentationState.cs`: retained provider observations and execution references.
- `Iteration2Tests.cs`: placeholder, CPU, grouping, partial evidence and retained-state regressions.
- `UX_ITERATION_2.md` and four exact-size `overview-<width>x<height>.png` previews plus RAM detail.

Revised Center surfaces: `MainWindow.xaml`, `ComponentTopology.xaml`/`.xaml.cs`, `ComponentPresentation.cs`, `DiagnosticCenterViewModel.cs`, `SensorMetric.cs`, `StorageInspectorViewModel.cs`, `StorageInspectorView.xaml`. The existing WPF render test is extended for grouping, actual schematic-button selection, adaptive ratios, dimensions and isolated preview roots. Documentation reflects the owner's rejection of iteration 1 and the current pending visual review. No further engine/native transport/SMART/auth/benchmark-gate change is part of iteration 2.

## D06.1 checkpoint

D06.1 adds WindowsDiagnosticComposition.cs, ComponentIdentity.cs, ComponentDiagnosticState.cs, SharedDiagnosticCollector.cs, WorkbenchBridgeTests.cs and five architecture notes. The primary solution, existing Workbench runner, Core wire contract and Hub diagnostic approval also changed. The independent solution and dependency locks remain compatible.

DiagnosticTheme.xaml contains the shared WPF resources extracted from App.xaml. The visual test loads these resources with a synthetic application and injected providers so the dispatcher cannot open the production application.

The completion changes extend Core Diagnostics.cs and add DiagnosticCaseEvidence.cs. HubDiagnostics.cs and HubInvestigations.cs bind selected-component grants and AI proposals. StorageContracts.cs, StorageTools.cs and WindowsStorageDiscovery.cs implement private disk reconciliation. Workbench MainWindow, SharedDiagnosticCollector and WorkbenchViewModel present selected operations and case summaries. The desktop conversation view consumes the same summaries. Regressions are covered in HubNetworkingTests.cs, WorkbenchTests.cs and WorkbenchBridgeTests.cs using synthetic data.

## D06.2

D06.2 updates ComponentTopology, ComponentIllustration, ComponentPresentation, AdaptiveOverviewPanel, DiagnosticCenterViewModel, StorageInspectorViewModel and both WPF windows. DiagramContext.cs is the shared selection contract. ConnectedDiagram.cs projects Workbench case evidence. Workbench links the shared control sources. VisualAcceptanceTests.cs and PresentationAndSmartTests.cs cover synthetic verification.


## D06.3 additions

- `src/TechForge.Diagnostics.Center/ThermalMode.cs` contains the shared monitoring presentation, stop and invalidation lifecycle, source attribution and rolling statistics.
- `src/TechForge.Diagnostics.Center/ThermalChart.cs` draws toggleable Celsius series with a time axis and missing-data gaps. The Workbench project links both shared files.
- `docs/diagnostics-v2/THERMAL_MODE.md` records supported providers and physical acceptance.
- `tests/TechForge.Diagnostics.Tests/VisualAcceptanceTests.cs` and `WorkbenchBridgeTests.cs` cover synthetic previews, attribution and permit cancellation.

- docs/diagnostics-v2/thermal-previews/ contains the labelled synthetic WPF captures for this milestone.


## D06.4 additions

- `src/TechForge.Diagnostics/DiagnosticSequence.cs` contains the typed plan and in-process lifecycle.
- `src/TechForge.Diagnostics.Center/SequenceIntegration.cs` and `src/TechForge.Workbench/SequenceIntegration.cs` route steps through each host's existing execution and approval boundaries.
- `tests/TechForge.Diagnostics.Tests/DiagnosticSequenceTests.cs`, `WorkbenchBridgeTests.cs` and `VisualAcceptanceTests.cs` cover synthetic sequencing, Workbench permits and diagram rendering.
- [Diagnostic Sequence Engine](DIAGNOSTIC_SEQUENCE_ENGINE.md) describes the scope and acceptance procedure.

- [Sequence previews](sequence-previews) contains the twelve labelled D06.4 synthetic WPF captures.


M09 adds WindowsCommandExecution.cs, CommandIntegration.cs and CommandOutputWindow.cs to Workbench, WindowsCommandTests.cs to the diagnostics tests, and an isolated Hub authorization test. See [Command Execution Engine](../COMMAND_EXECUTION_ENGINE.md) and [registered commands](../REGISTERED_WINDOWS_COMMANDS.md).


M09.1 adds DurableWorkflow.cs in Core, FileWorkflowCheckpointStore.cs, WorkflowTargetIdentity.cs, WorkflowWindow.cs and WorkflowIntegration.cs in Workbench, DurableWorkflowTests.cs, a loopback Hub summary test and synthetic workflow previews. [Workflow documentation](../WORKFLOW_ENGINE.md)


M09.2 adds NewPcPreparation.cs and PreparationProviderContracts.cs in Core, NewPcPreparationTests.cs, catalogue integration in the durable workflow and Workbench, and [the preparation documentation](../NEW_PC_PREPARATION.md).

## M09.3 notebook optimization

M09.3 adds `NotebookOptimization.cs`, `NotebookOptimizationSafety.cs` and `NotebookPerformance.cs` in Core, `NotebookOptimizationTests.cs` in Core tests and 16 PNGs under `notebook-previews/`. Existing Workbench window, integration, Windows diagnostic source, durable engine, diagnostic registry and visual fixture are extended.
