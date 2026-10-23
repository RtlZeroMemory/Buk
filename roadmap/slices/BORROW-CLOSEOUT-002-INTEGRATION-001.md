# BORROW-CLOSEOUT-002-INTEGRATION-001: one integration branch for the borrow close-out sprint

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, diagnostics, projection, publication evidence) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed (`819d2461c`, PR #85); base origin/main `3cf422e1c` |
| Delivers | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) (members C1-C11) |
| Unblocks | the Std rewrite, [STD-REWRITE-OWNERS-001](STD-REWRITE-OWNERS-001.md) first (CLOSEOUT-NEXT2) |
| Decisions | CLOSEOUT-NEXT1, CLOSEOUT-NEXT2, CLOSEOUT-NEXT3; the sprint's coordinator rulings |
| Profile | stdlib-core |
| Status | in progress (branch `slice/borrow-closeout-002-integration-001`) |

## Goal

Land BORROW-CLOSEOUT-002 as one candidate (the orchestration default for interdependent
members): one integration branch, one pre-check, one final Tier C review, one S3 and one
landing. The sprint spec owns the members' rows, designs and acceptance; this slice owns only
their integration, the census bookkeeping and the dated qualification record (T5.6).

## Members

Each member works on `slice/borrow-closeout-002-<member>-<n>` from the base and is merged here
with `git merge --no-ff` when its writer reports READY (and again for later FIXED heads), in
dependency order, so every member head is an ancestor of the landing:

| Member | Owner area | Stub |
| --- | --- | --- |
| C11 | lane C, G, L2 internal errors | [BINDER-PARALLEL-REPLAY-001](BINDER-PARALLEL-REPLAY-001.md), [CLOSURE-ENV-CONSTRAINTS-001](CLOSURE-ENV-CONSTRAINTS-001.md), [OPAQUE-VIEW-TAKE-STORE-001](OPAQUE-VIEW-TAKE-STORE-001.md), [MATCH-BORROWED-MOVE-OUT-001](MATCH-BORROWED-MOVE-OUT-001.md) |
| C1 | element backing EB(C) | [BORROW-ELEMENT-BACKING-001](BORROW-ELEMENT-BACKING-001.md) |
| C2 | mixed template contracts | [BORROW-TEMPLATE-DEFERRED-PATHS-001](BORROW-TEMPLATE-DEFERRED-PATHS-001.md) |
| C3 | template part flow | [BORROW-TEMPLATE-PART-FLOW-001](BORROW-TEMPLATE-PART-FLOW-001.md) |
| C4, C4b | token overwrite; flow-sensitive element writes | [BORROW-TOKEN-OVERWRITE-001](BORROW-TOKEN-OVERWRITE-001.md) |
| C5 | callable retention and transfer facts | [BORROW-CALLABLE-RETENTION-001](BORROW-CALLABLE-RETENTION-001.md) |
| C6 | ownership precision | sprint spec C6 |
| C7, C8 | joins class D; nested-token referent retention | [BORROW-TOKEN-REFERENT-RETENTION-001](BORROW-TOKEN-REFERENT-RETENTION-001.md) |
| C9 | explain and diagnostics quality | [BORROW-DIAG-REPORT-SPANS-001](BORROW-DIAG-REPORT-SPANS-001.md) |
| C10 | harness and evidence design | [BORROW-REPLAY-VERSIONED-001](BORROW-REPLAY-VERSIONED-001.md) |

C11 merges first (its HIR023 fix unblocks C2's closure-capture route). A member not converged
at the sprint freeze is ejected under OR5; its rows stay open and owned.

## What the integration does

- Merges each member and resolves conflicts at their owners, keeping each member's semantics;
  builds and runs `test -Affected` under `BUK_VERIFY=shadow-assert` after each merge.
- Applies every census change by committed script under
  [the sprint assessment](../assessments/borrow-closeout-002/README.md): the C11 row assignment
  (CLOSEOUT-NEXT3) and each member's reported dispositions. Members never edit the census.
- Closes the exit-gate evidence gaps of the [dated record](../assessments/borrow-qualify-001/README.md)
  (T5.6) between merges: a gap list grouped by what closes each row, then committed cases and
  executed anchors.
- After the last merge: one pure-move split of the oversized checker files (cut lines decided
  by the coordinator), the two census-pinned documents updated and re-pinned by script, the
  single golden re-capture, format, `check`, the ledger tests in a clean checkout, and the
  dated record filled from executed evidence only.

## Acceptance

- The sprint's acceptance holds on the combined tree.
- No undocumented verdict move against main (full borrow-matrix snapshot); the census ledger
  tests pass on the re-pinned census.
- One authorized full pre-check (`test -FullSuite` under `BUK_VERIFY=shadow-assert`), the T5.5
  soak, BP-R156 parity and `check` pass; then one final Tier C review (at least three distinct
  surfaces, as the sprint spec's review plan names), one S3 and one landing.

## Record

The [integration record](../assessments/borrow-closeout-002/README.md) owns the merge table,
census moves, evidence and the rulings index. The member designs are copied under
[designs/](../assessments/borrow-closeout-002/designs/).
