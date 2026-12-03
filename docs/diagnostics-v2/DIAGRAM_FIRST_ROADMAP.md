# Diagram First roadmap

Start with **Analizza** and short inventory collection. Use the resulting logical schematic as the diagnostic workspace. Select a component to open its contextual panel, and switch to local temperature labels and history without leaving the schematic.

Render only relationships supported by inventory. Hardware topology and data connections are logical associations. Use grey for unknown coverage, blue for active work, and use green, orange or red for scoped verified results. Preserve prior alerts during active work. A separate indicator can show execution without masking a warning.

Workbench selected-disk commands use repair-session inventory references and explicit local approval. D06.2 can reuse those references, the existing storage safety gates and case evidence summaries. Physical acceptance, provider-specific non-storage reconciliation and richer diagram presentation remain separate work.

## D06.2

D06.2 makes the shared schematic the primary selection surface in Diagnostic Center and Workbench. Next steps can attach temperature labels, sequence progress and procedure status to the existing component context. See [Diagram First](DIAGRAM_FIRST.md).

## D06.3 implementation points

`ComponentTopology.AddNode` currently creates a `TextBlock` whose text is copied from `ComponentPresentation.Model`. Introduce a label binding there that can switch between the ordinary model label and a temperature projection. Keep the existing button, component ID, and Canvas bounds. `Rebuild` should remain limited to collection or width changes. Update thermal values on presentation objects instead of replacing the component collection for each sample. Keep `HealthText`, `StateColor` and `ExecutionNotice` independent.

Diagnostic Center already runs `hardware.sensors.monitor` through `DiagnosticCenterViewModel.StartMonitoringAsync` and applies bounded progress through `OrderedProgress`. Reuse `SensorPresentationState` for current and retained readings, `SensorMetric` for availability and display formatting, and `SensorChart.Series` with `SensorStatistics.Points` for history. Workbench currently receives a bounded summary through its existing repair-session permit. It will need an authorized local sampling projection for live updates. Correlate readings through recorded identity relationships and show unavailable or stale states explicitly. Category summaries must stay separate from per-device or per-module measurements.
