# M09.1 Workflow catalogue

## Verifica preliminare Windows · windows-preflight v1

| Order | Step | Boundary |
| --- | --- | --- |
| 1 | Confirm the intended Windows installation | Technician confirmation, recorded separately from verified evidence |
| 2 | Target inventory | Existing Workbench system operation |
| 3 | Storage inventory and reported status | Existing Workbench storage operation. Current critical evidence stops Windows command dispatch. |
| 4 | DISM CheckHealth | Existing fixed M09 registered operation, elevated and individually approved |
| 5 | DISM ScanHealth | Optional, same M09 authorization and duration limits |
| 6 | SFC VerifyOnly | Optional, same M09 authorization and duration limits |

The procedure produces a scoped summary of completed, skipped, failed or unknown operations. It does not perform repair. Workbench can omit an optional step without substituting evidence. Blocked commands and custom commands remain unavailable.

## Preparation and planned definitions

**Preparazione PC nuovo** is available in M09.2 with existing authorized diagnostics and manual checkpoints. Automatic updates, installations, browser changes and reboot remain gated. See [New PC preparation](NEW_PC_PREPARATION.md).

**Velocizzazione notebook** will need a baseline, storage protection, typed repair prerequisites, reversible configuration choices, explicit cleanup scope, media-appropriate storage operations and before/after verification. It must preserve security protections and accessibility. No M09 repair operation is enabled by this catalogue.

## M09.3 notebook optimization

`notebook-optimization` v1 registers Velocizzazione notebook. Options generate the same plan on resume, including mandatory disk review and an optional paired baseline. See [Notebook optimization](NOTEBOOK_OPTIMIZATION.md).
