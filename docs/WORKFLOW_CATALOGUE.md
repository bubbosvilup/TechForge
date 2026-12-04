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

## Planned definitions

**Preparazione PC nuovo** will need reviewed update and installation operations, explicit bounded reboot cycles, supported default-browser settings, approved Chrome and Acrobat Reader installation, legitimately licensed Office or Word or LibreOffice, and verification of installed applications. None of those operations is enabled here.

**Velocizzazione notebook** will need a baseline, storage protection, typed repair prerequisites, reversible configuration choices, explicit cleanup scope, media-appropriate storage operations and before/after verification. It must preserve security protections and accessibility. No M09 repair operation is enabled by this catalogue.
