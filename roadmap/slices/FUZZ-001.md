# FUZZ-001: mutation and differential fuzzing

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B (general targets); C for the Final Borrow Checker borrow realization |
| Depends on | the file-based corpus (2026-09-24 reconciliation) as seeds; proposed programme: BORROW-BASELINE-001 oracles |
| Unblocks | earlier discovery of verifier holes, fewer review rounds |
| Decisions | W1 |
| Profile | foundation |
| Status | queued |

> **Programme (proposed, BORROW-FINAL-PLAN-001):** Proposed Final Borrow Checker Sprint 10 (borrow-first realization): oracles come from BORROW-BASELINE-001; borrow targets are relation-input mutation with an independent small-input oracle, structure-aware Buk program generation, `.bki`/descriptor mutation, and native differential execution (audit claim C27). Acceptance for the borrow part: recorded soak budgets complete with zero unresolved crashes; every minimized finding lands as a regression. The general parser/mir scope of this spec is unchanged.

## Goal

Find verifier and admission holes mechanically before review. S20's blocking
review findings were forged-fact and authority bypasses. `development/testing-strategy.md`
requires fuzzing of the lexer/parser, the `.bki` importer and the IR verifiers,
but none exists.

## Scope

- `buk.ps1 fuzz -Target parser|bki|mir -Minutes N`:
  - **parser:** random mutations of corpus sources. The oracle is no crash, no
    hang (budget) and deterministic diagnostics.
  - **bki:** byte mutations of a valid `.bki`. The oracle is rejection or
    identical admission, never a crash, and never admission of a changed
    semantic fact.
  - **mir:** structured mutations of admitted MIR via the existing test hooks.
    The oracle is verifier rejection or proven equivalence.
- Differential execution: run every corpus `run` case at baseline and O2 and
  compare exit code and stdout **under the memory-error oracle**
  (BORROW-BASELINE-001 item 4b): exit/stdout alone passes an early free at
  both levels (claim C27).
- Borrow targets (Final Borrow Checker Sprint 10):
  - **relation-input mutation** with an independent oracle: for small
    inputs, a naive reference checker in test code (separate exhaustive
    liveness/conflict enumeration, no shared code with `Relations.solve`)
    must agree on accept/reject; disagreement is a finding against either,
    triaged to an owner. Independence is argued in the slice record.
  - **structure-aware Buk program generation** over the borrow-matrix
    dimensions, including its declared `notCovered` cells as first-class
    generation space.
  - **`.bki`/descriptor mutation**: forged relations must fail closed;
    the genuine twin still admits and still rejects its violation.
- Crashes are minimized and written as corpus regression files.
- Runs nightly (NIGHTLY-001) with a fixed time budget; until NIGHTLY-001
  exists, soak runs are recorded manual runs under the same budgets.

## Acceptance

- A seeded known bug (a verifier check commented out in a test build) is found
  within the budget; for the borrow realization also a seeded *solver*
  unsoundness (the authority-liveness conjunct dropped in a test build) is
  found by the relation-input target within its budget.
- Recorded soak budgets complete with zero unresolved crashes; every
  minimized finding lands as a regression. ("Or crashes are filed" is not
  acceptance for the borrow part.)

## Documents and ledgers to update

`development/testing-strategy.md`.
