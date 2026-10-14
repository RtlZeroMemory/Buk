# COINCIDENT-USE-LIVENESS-001 record

Slice [specification](../../slices/COINCIDENT-USE-LIVENESS-001.md). Pre-empts the Final Borrow
Checker programme per plan §8 (ruling BP-R32). Writer: SOLVER. Branch
`slice/coincident-use-liveness-001`, created at `ef13ad251`, with the Sprint 1 integration
branch merged at `5886b4a5c` (`origin/slice/borrow-baseline-integration-001` at `0dd24fc24`).
Builds use `NuGetAudit=false` per command (BP-R19 interim, disclosed); they are never final
evidence.

## Source finding

REV-BB-SOLVER round 1, F1 (P1, production use-after-free) and F2 (P1, census row
`claim/C05/T2b` mislabelled as a control). The probes are kept under
`F:/Buk/.buk/product-workers/borrow-baseline-001/reviewers/rev-bb-solver/` (`l4`, `l5`, `l6`,
`raw.fsx`, `c06.fsx`).

## Evidence

Each row records the commit, the command, the TRX path and the counted classes.

| Item | Before the fix | After the fix |
| --- | --- | --- |
| l4 build / native / oracle | pending | pending |
| l5, l6 twins | pending | pending |
| raw `use2-kill2` | pending | pending |
| C06 raw pin | pending | pending |
| C05 `killAtWrite` twin | pending | pending |
| corpus slices / matrix sample / grants / dogfood parity | pending | pending |

## Flip list

None recorded yet.
