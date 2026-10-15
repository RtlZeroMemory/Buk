# FUZZ-001: mutation and differential fuzzing

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | the file-based corpus (2026-09-24 reconciliation) as seeds; [BORROW-CORE-001](BORROW-CORE-001.md) (the `fuzz` command and the borrow targets) |
| Unblocks | earlier discovery of verifier holes, fewer review rounds |
| Decisions | W1 |
| Profile | foundation |
| Status | queued |

> **Final Borrow Checker plan (accepted 13 October 2026):** the borrow targets (relation-input mutation with an independent reference checker, structure-aware Buk program generation, `.bki`/descriptor mutation and native differential execution) and the `buk.ps1 fuzz` command itself are delivered by [BORROW-CORE-001](BORROW-CORE-001.md) T2.14, with the memory-error oracle of [BORROW-BASELINE-001](BORROW-BASELINE-001.md) T1.4. This spec keeps the general parser, `.bki` and MIR targets, which extend that command.

## Goal

Find verifier and admission holes mechanically before review. S20's blocking
review findings were forged-fact and authority bypasses. `development/testing-strategy.md`
requires fuzzing of the lexer/parser, the `.bki` importer and the IR verifiers,
but none exists.

## Scope

- `buk.ps1 fuzz -Target parser|bki|mir -Minutes N`, extending the command
  BORROW-CORE-001 creates:
  - **parser:** random mutations of corpus sources. The oracle is no crash, no
    hang (budget) and deterministic diagnostics.
  - **bki:** byte mutations of a valid `.bki`. The oracle is rejection or
    identical admission, never a crash, and never admission of a changed
    semantic fact.
  - **mir:** structured mutations of admitted MIR via the existing test hooks.
    The oracle is verifier rejection or proven equivalence.
- Differential execution: run every corpus `run` case at baseline and O2 and
  compare exit code and stdout under the memory-error oracle
  (BORROW-BASELINE-001 T1.4); exit/stdout alone passes an early free at both
  levels (claim C27).
- Crashes are minimized and written as corpus regression files.
- Soaks are recorded manual runs with a fixed budget (command, tree, budget).
  No gate depends on a schedule.

## Acceptance

- A seeded known bug (a verifier check commented out in a test build) is found
  within the budget by each general target.
- A recorded soak completes its budget with zero unresolved crashes, and every
  minimized finding lands as a regression.

## Documents and ledgers to update

`development/testing-strategy.md`.
