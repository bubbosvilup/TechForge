# Diagram First roadmap

Start with **Analizza** and short inventory collection. Use the resulting logical schematic as the diagnostic workspace. Select a component to open its contextual panel, and switch to local temperature labels and history without leaving the schematic.

Render only relationships supported by inventory. Hardware topology and data connections are logical associations. Use grey for unknown coverage, blue for active work, and use green, orange or red for scoped verified results. Preserve prior alerts during active work. A separate indicator can show execution without masking a warning.

Workbench selected-disk commands use repair-session inventory references and explicit local approval. D06.2 can reuse those references, the existing storage safety gates and case evidence summaries. Physical acceptance, provider-specific non-storage reconciliation and richer diagram presentation remain separate work.

## D06.2

D06.2 makes the shared schematic the primary selection surface in Diagnostic Center and Workbench. Next steps can attach temperature labels, sequence progress and procedure status to the existing component context. See [Diagram First](DIAGRAM_FIRST.md).



## D06.3

The shared diagram retains component positions, identity, selection, and diagnostic findings while displaying temperatures and local history. Workbench uses the existing bounded temperature capability and exposes progress locally. See the [implementation and current source limits](THERMAL_MODE.md).

Future sequences can project bounded-operation progress on the existing component context through the same validated engine and authorization.


D06.4 adds an explicit inventory-first plan, per-component progress, and a bounded evidence log to the shared schematic. [Diagnostic Sequence Engine](DIAGNOSTIC_SEQUENCE_ENGINE.md)


The Workbench diagram exposes Procedure for the durable preliminary Windows workflow. [Workflow catalogue](../WORKFLOW_CATALOGUE.md)
