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
| 1 | C11 (HIR023, CLOSURE-ENV-CONSTRAINTS-001) | `4f5e3af08` | `3fd849952` | none | `test -Affected` shadow-assert: 12271/12271 passed (`.buk/test-results/28bab46c3f444aabb87b94b547c0b6f1/k3nig_NULLPTRXDE_2026-10-23_09_54_23_net10.0.trx`), but the harness issued no evidence because records were committed during the run (roadmap-only commits `1aaf00252`, `160127ce6`, `f4344de2b`); after the census step `BorrowBaselineLedgerTests` + `DisplayName~closeout-c11` 101/101 (`.buk/test-results/ad75bad3e2144c80b0fb13f508044762/`) | [merge-census.py](merge-census.py) `c11-hir023` |
| 2 | C1 F1 (soundness F1: initialized OwnedArray backed by its initializer) | `ae5bf5fe5` | `5f0624e1e` | none | wave run (CO-R24) with row 3 on `8d425791c`: `test -Affected` shadow-assert 12506/12507 (`.buk/test-results/24cc3023ac2e441d8b07894038056e1c/k3nig_NULLPTRXDE_2026-10-23_11_14_06_net10.0.trx`); the one failure is attributed to C1 F1: `BorrowRelationTests.initialized OwnedArray keeps destination backing beside initializer payload` (BorrowRelationTests.fs:5716) pins `BackedBy(result, [p1])` and now gets `BackedBy(result, [p1; p3])`, the F1 contract (the initializer callable joins the backing); owed by C1 as a FIXED commit | [merge-census.py](merge-census.py) `c1-f1` (row `soundness/owned-array-initializer-element-backing`) |
| 3 | C10 (harness guards T1-T6/T8, partial T7) | `1a34f459a` | `b6afae537` | census.json auto-merged; resolved by keeping the integration census (`git show HEAD^1:...`) and rerunning C10's migration (`census-anchor-repin.py --apply`, `borrow-core-001/integration-census-repin.py 3cf422e1c --apply`) | same wave run; Ledger + Replay tests in Production 102/102 (`.buk/test-results/c6f0be37e36c415cba857799c976f7b9/k3nig_NULLPTRXDE_2026-10-23_12_18_38_net10.0.trx`); `harness-test` PASS (architecture, 71 rejection cases, harness self-test) | C10 migration (`8d425791c`) |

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

### Executor rules for the gate rows (CO-R20)

The re-triage executor (BP-R90; the sprint's copy of
`borrow-final-integration-001/retriage-census.py`) alone writes `adjudicated`. Coordinator ruling CO-R20 adds:

- (a) A historical probe that no longer reaches the borrow check (front-end drift) or now reports a different
  located diagnostic is not edited: it moves to the row's `historicalPins` (present, hash-bound, never executed
  evidence) and a committed headed copy "reconstructed from" it becomes the executing reference, beside its valid
  neighbour (the same program without the unsafe step, 42 natively and in an oracle build). A rejection closes a
  soundness row only when it is a located borrow or ownership diagnostic at the unsafe step; a copy that cannot
  reach the check leaves the row open with that reason. Each legitimate ID drift is one C9 diagnostic note (no
  verdict change). Script: [gates/drift-census.py](gates/drift-census.py).
- (b) The existing unsafe fail pins of a soundness row whose references were valid controls only become its case
  references (same script).
- (c) A soundness row whose defect was a miscompile of a VALID program closes when every valid reference meets its
  header natively and in an oracle build, for the explicit row list WC-05, WC-12, WC-17 and WC-18 (and rows added by
  name later), and only when each reference is a discriminating witness: a recorded run on the miscompiling code
  failed its header (exit 103, a double-reclaim or crash). A reference without such a recorded failing run keeps
  the row open until one is reconstructed.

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
