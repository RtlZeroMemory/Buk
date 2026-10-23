# BORROW-CLOSEOUT-002: integration record

Record of [BORROW-CLOSEOUT-002-INTEGRATION-001](../../slices/BORROW-CLOSEOUT-002-INTEGRATION-001.md),
the one integration branch of [BORROW-CLOSEOUT-002](../../slices/BORROW-CLOSEOUT-002.md)
(`slice/borrow-closeout-002-integration-001`, base origin/main `3cf422e1c`). It records what was
executed on this branch only; the dated qualification record stays
[BORROW-QUALIFY-001](../borrow-qualify-001/README.md) (T5.6).

## Merges

Each member head merged with `git merge --no-ff`, in dependency order. Tests are the
`test -Affected` selection after the merge, under `BUK_VERIFY=shadow-assert`, counted from the TRX.

| # | Member | Member head | Merge commit | Conflicts and resolutions | Tests (TRX, passed/total) | Census script |
| --- | --- | --- | --- | --- | --- | --- |

## Census moves

Every census change is a committed script in this directory, run from the worktree root on the
committed LF bytes; the ledger tests run after each.

| Script | Rows | Move | Evidence |
| --- | --- | --- | --- |
| [c11-census.py](c11-census.py) | the four C11 internal-error rows (`internal-error/binder-parallel-replay-duplicate-type`, `internal-error/closure-env-associated-constraint-HIR023`, `internal-error/opaque-mutview-take-store-MIR056`, `internal-error/gi02-match-move-out-of-look-MIR032`) | `unassigned` to `programme-owned`, owner BORROW-CLOSEOUT-002 C11 (CLOSEOUT-NEXT3); status open until C11's executed anchors close them | `BorrowBaselineLedgerTests` under shadow-assert on `6bcbe6e6c`: 93/93 passed (`.buk/test-results/514b00d6ebdf4c8cbcfce10d3fdd02e9/k3nig_NULLPTRXDE_2026-10-23_09_23_53_net10.0.trx`) |

## Exit-gate evidence (T5.6)

The gap list of the dated record's gates 1-3 (every open soundness, internal-error and
programme-owned false-rejection row, grouped by what closes it) is `gates/gap-list.md` with its
JSON twin. Gate 4 (accepted-program regressions against the Sprint-1 baseline) and the
pre-check evidence are recorded here as they execute.

## End-of-merges work

| Item | Commit | Evidence |
| --- | --- | --- |
| Pure-move split of the oversized checker files (cut lines decided by the coordinator) | | |
| `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` updated; census re-pinned by script | | |
| Single golden re-capture (BP-R150 classifier, every move attributed) | | |
| Decision-log rows owed by members | | |
| format, `check`, ledger tests in a clean checkout | | |
| Dated record filled from executed evidence | | |

## Pre-check

Recorded when it runs: full suite under `BUK_VERIFY=shadow-assert` (counted TRX), full
borrow-matrix snapshot against main with every move attributed, T5.5 soak, BP-R156 parity,
census re-triage and `harness-test`.

## Designs

[designs/](designs/) holds verbatim copies of the programme's close-out design notes (the sprint
spec's `closeout/designs/*.md`), copied at the sprint's start. Member designs written in this
sprint are added beside them by their members.

## Rulings index

The sprint's coordinator rulings (CO-R1 to CO-R8 at the start) are kept in the coordination
journal; the ones that change a contract or a gate are restated here when they apply:

| Ruling | Subject |
| --- | --- |
| CO-R3 | writer rotation at 500k context |
| CO-R4 | one pure-move split of the oversized checker files after the last merge, on this branch |
| CO-R5 | validation cuts and what is never cut |
| CO-R7 | time boxes and the code freeze (2026-10-24 21:00 GST); OR5 ejection |
| CO-R8 | C11 fixes HIR023 first; this branch merges it at once |
