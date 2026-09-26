# BORROW-SPLIT-001: split MirBorrow into one-responsibility modules, identical verdicts

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow checker) |
| Depends on | the wave-1 P1 bundles and EDGE-RECLAIM-001; BORROW-MATRIX-001 part 1 (the verdict snapshot) |
| Unblocks | BORROW-OWNERS-001…007, VERIFY-CONSOLIDATE-001, the performance slice ranks 3 and 8 |
| Decisions | BM1, BA3, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | queued |

## Goal

`src/Buk.Mir/MirBorrow.fs` (6,239 lines; four functions of 622-995 lines)
becomes thirteen modules with one responsibility each, no top-level function
over 150 lines, and the same verdicts, diagnostics and exit codes on every
program.

## Why now

Stage 3 of BM1. The wave-3 bugs and nine of the audit's thirteen P1 holes sit
in nested closures of `solveAccesses`, `verifyBoundaryExports`, `collectLoans`
and `forwardLoans`. The pipeline already passes typed fact records between its
stages, so the split can be a pure move ([audit](../assessments/borrow-audit-2026-09.md), section 5).

## Scope

The module table and steps S0-S11 of the audit's sections 5.2 and 5.4, landed
in three parts, in order and solo:
- **Part A** (S1-S6): `BorrowModel`, `BorrowPlaces`, `BorrowCalls`,
  `BorrowAffine`, `BorrowRecovery`, `BorrowDiagnostics`.
- **Part B** (S7-S8): `BorrowIssue` (one function per loan source form),
  `BorrowForwarding`, `BorrowArguments`.
- **Part C** (S9-S11): `BorrowExports`, `BorrowAccesses`, `BorrowSolve`, the
  `MirBorrow` facade, the rank-1 compile-time fix (build `fieldNames` and
  `caseDefinitions` once in `BoundaryLoanProgram`, and pass a precomputed
  catalog to `MirRelationInference.inferWithWork`), and the size-ceiling
  architecture test (BA3: 150 lines per top-level function in these modules,
  60 per nested function).
- `MirRelationInference` and `MirFlowVerification` call `BorrowPlaces` instead
  of their own value-to-place copies.

## Out of scope

Any change of logic, message or ordering; the exhaustive-match rule (BORROW-OWNERS-007);
the binder (BINDER-SPLIT-001).

## Acceptance

- After each part the BORROW-MATRIX-001 verdict snapshot is byte-identical:
  corpus diagnostics (IDs, positions, messages, related spans), the matrix
  selection, the native exit codes and `explain borrow` output.
- The full suite passes; `status/compiler-architecture.json` lists every new
  file in fsproj order with its responsibility.
- Part C: `pwsh ./tools/buk.ps1 scale` shows the rank-1 gain (interleaved base
  and candidate, scratch caches), and the ceiling test passes with no
  allowlist.

## Documents and ledgers to update

`compiler/borrow-solver.md` (module map), `status/compiler-architecture.json`,
`development/fsharp-code-standards.md` (the ceiling, once BA3 is ratified).
