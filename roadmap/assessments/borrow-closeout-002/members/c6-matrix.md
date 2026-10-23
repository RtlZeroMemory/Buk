# C6 completion matrix (BORROW-CLOSEOUT-002-C6-001)

Census rows are reported here; CO-INT applies census changes by script (CO-R4..CO-R8). State: Phase A.

| Item | Census row | Invariant (c6-design.md) | Regression (fails before) | Unsafe twins | Executed result | State |
| --- | --- | --- | --- | --- | --- | --- |
| A | `false-rejection/BB2/partial-move-reclaim` | A | run cell: both spellings, nested `o.B.C`, early return, break/continue, failure edge, panic; reclaim counters | A list (8 fail pins) | open | open |
| B1 | `false-rejection/BB1/fallible-take-sound-false-rejections` | B1 | the ten shapes move to `run/` (42 native + oracle) | B list; `fail/control/fallible-take-*` unchanged | open | open |
| B2 | (same row; ChangeLocalConsume, ThunkIntoResultCallee) | B2 | TakeConsumption summary pins; source-free in both modes | forged `.bki` Consumed refused | open | open |
| B3 | `false-rejection/keep3-aggregate-token-retention-sem174` | B3 | Keep3 run 42 + oracle | `scratch-claim-container-token-aggregate-scratch` SEM329; BP-R61 pin per Q1 | open | open |
| C1 | `false-rejection/generic-use-policy-discharged-list-SEM164` | C | probe as run cell 42 + oracle | concrete twins unchanged; unconsumed generic Take List SEM170 | open | open |
| C2 | `diagnostic/generic-return-take-list-without-visible-take-SEM120` | C | probe as fail cell SEM120 | valid `return take a;` 42 + oracle | open | open |
| C3 | (rev-final-s2 r2 N3, SEM170 suspension advice) | C | diagnostic text pin | - | open | open |
| D | `false-rejection/free-function-generic-cleanup-lend-SEM095` | D | `fi12-cleanup-lend-{field,nest}-sv` run 42 + oracle | `fi12-cleanup-lend-{field,nest}-temp` stay rejected | open | open |
| E1 | - | - | focused selection once under `BUK_VERIFY=shadow-assert` | - | open | open |
| E2 | - | - | BP-R233 rerun: OWNERSHIP, BF-G3, FALLIBLE-TAKE probe sets + axes cross product | - | open | open |
| E3 | - | - | borrow-matrix sample (heavy) once before READY | - | open | open |
| E4 | - | - | `pwsh ./tools/buk.ps1 check` | - | open | open |

Language/record deliverables (with C2 and A): `language/ownership.md` (partial move; visible take of a generic
MustDrop-scope List), RS A21, rationale under `roadmap/assessments/borrow-closeout-002/designs/`, a decision-log
row, the `lang.recursive-storage` limitation row removed, `PARTIAL-MOVE-RECLAIM-001` status.
