# BORROW-SPLIT-002: fine split of the borrow checker's oversized functions, identical verdicts

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow checker) |
| Depends on | [BORROW-SPLIT-001](BORROW-SPLIT-001.md) (the coarse split, story 1 slice M5); the story-2 ownership slices S1a, S1b, S2 and S3 |
| Unblocks | [BORROW-OWNERS-007](BORROW-OWNERS-007.md) (S5 restructures the same producer functions) |
| Decisions | BA3 (function size), BA7, D3 (the module order) |
| Profile | stdlib-core |
| Status | done (story 2 slice S4, `f6db3b2d`); this spec was written afterwards by BORROW-CLOSEOUT-001 |

## Goal

Every top-level function of the MIR borrow modules (`Borrow*.fs`,
`MirBorrow.fs`) fits BA3's 150 lines, and every nested function 60 lines,
with no change to a verdict, a diagnostic, the loan order or a wildcard arm.
It finishes what BORROW-SPLIT-001 left: the functions M5 moved whole
(`solveAccesses`, `collectLoans`, `forwardLoans`, `verifyBoundaryExports`,
`recoverBorrowValues`, `expandLoanSources`, `verifyBoundaryLoans`; backlog
CS-02).

## Scope (as built)

- `BorrowAccesses`: `generateAccesses` over one `AccessPass` record, one
  function per access family.
- `BorrowSolve` compiles after `BorrowAccesses` (D3's order) and solves.
- `BorrowIssue.collectLoans` dispatches each stored or retained value to one
  function per source form.
- `BorrowForwarding.forwardLoans`, `BorrowExports.verifyBoundaryExports` and
  `BorrowRecovery` (`BorrowValueRecovery`, `SourceExpansion`) split into
  named step functions; `MirBorrow.verifyBoundaryLoans` and
  `BorrowCalls.valueBoundaryAt` likewise.
- `compiler/borrow-solver.md`: the module map, the exceptions paragraph (no
  size exceptions remain) and stale function references.

## Acceptance (met)

- An identity proof by borrow-matrix snapshot (with explain; audit, m6, m7,
  m8, t1 and the corpus memory-safety cases): 1,315 cases identical on
  `a3a3d593` and 1,411 cases identical on `4c585e24` after the rebase over S3,
  apart from the run-directory path in the pre-existing LNK006 case.
- Corpus 1,422/1,422; the smoke set and focused tests 1,030/1,030; matrix
  460 ok, 58 unsupported, 0 internal errors, 0 wrong code.
- Reviews (BA5, one round): rules clear, code one stale doc reference fixed,
  tests clear.

## Closed by

Story 2 slice S4 (`f6db3b2d`). Its non-blocking findings (`canCarryBorrow`
and `needsCarrierGuard` copies, the facade boundary of access generation, the
nominal explain comparison, snapshot scope and path normalization) are in the
[borrow backlog](../assessments/borrow-backlog-2026-09.md) (CS-15, CS-16,
TG-24, OOS-10).
