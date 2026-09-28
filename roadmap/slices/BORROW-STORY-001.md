# BORROW-STORY-001: the borrow story (fixes, coarse split, definitions, test matrix)

| Field | Value |
| --- | --- |
| Lane | C (with H for the test matrix) |
| Minimum review tier | three reviewers per slice, one round (decision BA5) |
| Depends on | [BORROW-AUDIT-001](BORROW-AUDIT-001.md), which lands first under BA5; BA2 ratified before slice M3, BA1 before slice M4 |
| Unblocks | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md), story 2 ([BORROW-OWNERS-001](BORROW-OWNERS-001.md), [BORROW-OWNERS-002](BORROW-OWNERS-002.md), [BORROW-OWNERS-003](BORROW-OWNERS-003.md), [BORROW-OWNERS-007](BORROW-OWNERS-007.md)), then MEMORY-SAFETY-003, CALLABLE-IDENTITY-EL1-001 and RELATION-ANY-SOURCE-002 |
| Decisions | BM1, BA1-BA5 (BA5 ratified by the owner), P1, greenfield one-owner rule |
| Profile | none (BA5): per slice the build, its corpus cases and the corpus run; the full test suite once after the last slice |
| Status | done (story 1 at `9d2d934c`; story 2 complete at `66aab7b5`) |

## Goal

Close the audit's P1 and P2 holes, split `MirBorrow.fs` coarsely, consolidate
the ownership definitions and build the test matrix in about one day of
wall-clock time, landing each slice on main as soon as it clears review. The
[audit](../assessments/borrow-audit-2026-09.md) (sections 7, 8, 10 and 12) is the source of every item.

## Process (decision BA5)

For each slice, in its lane:
1. The coordinator starts a **new writer agent** on the slice, with the specs
   it names and the audit's programs for its holes as acceptance cases.
2. The writer implements. Done means: the compiler builds; each hole program of
   the slice (and the respellings its spec lists) gives its expected outcome
   and is added as a corpus case under `tests/corpus/`; no new internal error
   in those programs; the corpus run
   (`pwsh ./tools/buk.ps1 test -Filter "Category=Corpus"`) and the focused
   tests the writer chooses pass.
3. **Three reviewers** in parallel, one round, on distinct surfaces: (a) the
   rules: soundness against the D1 rows and the language owners; (b) the code:
   one owner, no shim, no new fail-open arm, greenfield; (c) the tests:
   positive, negative and boundary cases and the respellings.
4. The same writer fixes the **blocking** findings: wrong code, an internal
   error, a broken build or test. Everything else goes to the backlog of
   BORROW-RE-REVIEW-001 (a file `.buk/reviews/borrow-story-001/backlog.md` on
   the coordinator's machine, copied into that spec's report). There is no
   second review round.
5. The coordinator rebases the slice on `origin/main`, lands it by a direct
   fast-forward push, and starts the lane's next slice with a new agent.

Suspended until the story and its review are done (BA5): the harness gates
(`check`, `truth`, `format -Check`, architecture, locks), `validate`, S3 and
the S3 slot, receipts, review JSON, the tier floor, `land`, the two-round cap
and the W4 split, the twelve-hour rule, per-slice spec bookkeeping, and OD10's
harness-only publication. Kept: the definition of done above and the
greenfield rules. Agents may still use
`pwsh ./tools/buk.ps1 build` and `test -Filter` as tools. Writers and reviewers
run on Opus 5.5 at medium effort (W5).

## Lanes and slices

Lanes run in parallel; slices inside a lane are strictly sequential. A lane
owns its files; where a slice must touch another lane's file, the rule under
the tables says when.

**Lane M, the MIR borrow core** (`MirBorrow.fs`, `Relations.fs`,
`MirDisjointness.fs`, `MirRelationInference.fs`, `HirRelations.fs`,
`BoundaryRelations.fs`, the access-summary walk of `FunctionSummaries.fs`,
relation projection). This is the critical path. The cross-check asked that
changes to these interacting mechanisms be serialized, not merged from
parallel writers.

| Slice | Specs | Holes | Estimate |
| --- | --- | --- | --- |
| M1 | [SPLIT-SOURCE-WRITE-001](SPLIT-SOURCE-WRITE-001.md) (with its additions), [DECLARATION-KILL-001](DECLARATION-KILL-001.md), [AFFINE-INDEX-FACT-001](AFFINE-INDEX-FACT-001.md) | H-01, H-02, H-11, H-03, H-09 | 4-5 h |
| M2 | [CALL-ACCESS-001](CALL-ACCESS-001.md) | H-06, H-07, H-08, H-25 | 3-4 h |
| M3 | [ARGUMENT-CLOSURE-LOAN-001](ARGUMENT-CLOSURE-LOAN-001.md) under BA2 | H-05; closures in structs, `Option`s, blocks and call results | 3 h |
| M4 | [TAKE-VIEW-RETURN-LOAN-001](TAKE-VIEW-RETURN-LOAN-001.md) under BA1 | H-04, H-14, H-26 | 4-5 h |
| M5 | [BORROW-SPLIT-001](BORROW-SPLIT-001.md), coarse | the exhaustive canonical child traversal; the compile-time rank-1 fix as a separate commit | 3-4 h |

**Lane B, binder, declarations and ownership definitions** (`Binding/` except
the access-summary walk, `DeclarationCompletion.fs`, `TypeDefinitions.fs`,
`OwnershipObligations.fs`, `ClosureBinding.fs`, `HirTypes.fs`,
`HirExpressionVerification.fs`, `HirModel.fs`, `MirParameterPassing.fs`).

| Slice | Specs | Holes | Estimate |
| --- | --- | --- | --- |
| B1 | [LOOK-TRANSFER-WITH-001](LOOK-TRANSFER-WITH-001.md); targeted fixes | H-12, H-13, H-17, H-19, H-24 | 3 h |
| B2 | [BORROW-OWNERS-004](BORROW-OWNERS-004.md) | H-15, H-16 | 3 h |
| B3 | [GENERIC-CALLABLE-RESULT-001](GENERIC-CALLABLE-RESULT-001.md), [COPY-BOUND-VIEW-READ-001](COPY-BOUND-VIEW-READ-001.md), the H-18 item of [RELATION-INFER-REASSIGN-001](RELATION-INFER-REASSIGN-001.md) | H-10, H-20, H-21, H-18 | 3-4 h |
| B4 | [BORROW-OWNERS-005](BORROW-OWNERS-005.md), [BORROW-OWNERS-006](BORROW-OWNERS-006.md) | the D7 ranks 2 and 4 | 4-5 h |

**Lane T, tests:** T1, [BORROW-MATRIX-001](BORROW-MATRIX-001.md) part 1 with
the cross-check's changes (about 8 h). It is a tool during the story, not a
gate; T1 also stages the audit's programs for the slices that have not started.

**Lane D, design:** D1, part 0 of [BORROW-OWNERS-001](BORROW-OWNERS-001.md)
(the phase schedule for MIR as the sole summary producer, decision BA6) and the
lower-layer placement of the argument-authority rule for BORROW-OWNERS-002
(design text in `compiler/borrow-solver.md`, about 4 h, three reviewers). It is
input for story 2's ratification, not implemented here.

Cross-lane rule: B3 edits `HirRelations.fs` (the relation-type set) and
`MirRelationInference.fs` (H-18), so it merges before M4 starts; B4 edits the
may-panic and cleanup lists of `FunctionSummaries.fs`, so it starts after M2
has merged. The coordinator enforces both waits.

## Timeline and cut rule

Lane M is the critical path: about 20 hours of slices plus five review-and-fix
cycles of about an hour, so about 24 hours. Lane B takes about 16 hours, T about
8 and D about 4. At hour 24, slices not yet started move to story 2; M5 is the
first to move, then M4 if BA1 is not ratified.

## After the last slice

The full test suite runs once on `origin/main`; failures are fixed as slices.
One docs commit sets the statuses of the specs the story closed.
BORROW-RE-REVIEW-001 starts next.

## Story 2

After BORROW-RE-REVIEW-001: BORROW-OWNERS-001 (after its phase schedule and
BA6 are ratified), BORROW-OWNERS-002, BORROW-OWNERS-003, BORROW-OWNERS-007, the
fine split of the functions M5 moved whole, and BORROW-MATRIX-001 part 2 (the
S3 sample; the gates return with it). Then MEMORY-SAFETY-003,
CALLABLE-IDENTITY-EL1-001, RELATION-ANY-SOURCE-002 and VERIFY-CONSOLIDATE-001.

## Acceptance

- Every hole of the slices that ran is a corpus case with its expected outcome.
- Main builds and the corpus run passes after every landing; after the last
  slice, the full test suite passes.
- T1's runner shows no internal error across the audit's 518 programs on the
  landed branch.
- The review backlog is handed to BORROW-RE-REVIEW-001.

## Closed by

Story 1: slices M1 to M8, B1 to B4, T1, T2, D1 and R1 (complete at `9d2d934c`). Story 2: S1a `3ebacc43`, S1b `ad9d8df5`, S2 `bc64d331`, S3 `4c585e24`, S4 `f6db3b2d`, S5 `66aab7b5` (BORROW-OWNERS-007), S5a `1b855497`, plus the parallel fix slices R2 `596cb0a0`, R5 `e12d1d92`, R5b `a3a3d593`, R6 `0928f2f7` and R8 `1ff059e9`. Deferred to the fix round: R3 (`slice/relation-ice-001`) and R2b (`slice/scope-spawn-capture-002`). The public-semantics rulings are decision BA9; the open work is the [borrow backlog](../assessments/borrow-backlog-2026-09.md) and [BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md).
