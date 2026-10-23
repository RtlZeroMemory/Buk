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
| [gates/group-b-census.py](gates/group-b-census.py) | nine gate-2 rows of the gap list (the three JOINS T4.4 rows, TEMPLATE-SUSPENSION-FACTS-001, SPAN-INDEX-VIEW-COPY-001, GENERIC-PANIC-EDGE-001, VERIFIER-CONFORMANCE-EMPTY-SLOT-001, closure-await HIR079, RELATION-ANY-SOURCE-002) | case references and required-variant cases added; the gaps they answer closed with citations, leaving `current-execution` for the re-triage executor; six new headed corpus cases `tests/corpus/{run,fail}/borrow-core/gates-joins-*.buk` reconstructed from `roadmap/assessments/borrow-precision-001/probes/` (no internal error: run 42 in Production, shadow-assert and a poison-quarantine oracle build, or the located SEM202); the ledger affinity covers the newly pinned paths | `test -Filter Category=Corpus&DisplayName~gates-joins` 6/6; `BorrowBaselineLedgerTests` shadow-assert 93/93 |
| [c11-census.py](c11-census.py) | the four C11 internal-error rows (`internal-error/binder-parallel-replay-duplicate-type`, `internal-error/closure-env-associated-constraint-HIR023`, `internal-error/opaque-mutview-take-store-MIR056`, `internal-error/gi02-match-move-out-of-look-MIR032`) | `unassigned` to `programme-owned`, owner BORROW-CLOSEOUT-002 C11 (CLOSEOUT-NEXT3); status open until C11's executed anchors close them | `BorrowBaselineLedgerTests` under shadow-assert on `6bcbe6e6c`: 93/93 passed (`.buk/test-results/514b00d6ebdf4c8cbcfce10d3fdd02e9/k3nig_NULLPTRXDE_2026-10-23_09_23_53_net10.0.trx`) |

## Exit-gate evidence (T5.6)

The gap list of the dated record's gates 1-3 (every open soundness, internal-error and
programme-owned false-rejection row, grouped by what closes it) is `gates/gap-list.md` with its
JSON twin. Gate 4 (accepted-program regressions against the Sprint-1 baseline) and the
pre-check evidence are recorded here as they execute.

### Gate 4 reference: base snapshot

The full `tests/borrow-matrix` snapshot of the base (compiler and matrix as origin/main `3cf422e1c`) ran on
`c4e019280` under `BUK_VERIFY=shadow-assert` with oracle builds (in-process engine, 8.5 min, heavy):
3299 cases, 3235 ok, 56 unsupported, 5 wrong-diagnostic (the audit b5/b6 `aw*` await cases report SEM416
where their headers expect SEM202/SEM349/SEM351), 2 known-failure (IE-40, C5), 1 internal error
(`audit/b6/gi02-generic-match-move-out-of-look`, MIR032, C11's row). Evidence:
[evidence/base-snapshot-3cf422e1c/](evidence/base-snapshot-3cf422e1c/manifest.json) (snapshot and manifest; the
plan and inputs are hash-pinned there, not committed). The final tree is compared with it (ruling CO-R13 (a)).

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
