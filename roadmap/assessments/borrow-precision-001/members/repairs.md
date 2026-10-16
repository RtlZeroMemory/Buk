# BORROW-PRECISION-REPAIRS-001 (REPAIRS) completion matrix

Member of Sprint 4 (BORROW-PRECISION-001), spec task T4.2 (REPAIR rows), ruling BP-R133.
Branch `slice/borrow-precision-repairs-001`, base `6383be76b` (holds the soundness bundle `ffe430cce`).
Writer: REPAIRS-W1. Every row starts `open`.

## Rows

| # | Row | Kind | Evidence required | State |
| --- | --- | --- | --- | --- |
| R1 | `g2b2/rr15b-generic-iterator-pull` accepted (SEM202 false rejection) | REPAIR | accept 42 native + poison-quarantine-v1, source-free both modes; known-failure mark removed | open |
| R1a | `g2b2/rr15d-generic-iterator-first-item` accepted (SEM202 false rejection) | REPAIR | as R1 | open |
| R1t | `g2b2/rr15b-pull-item-kept-across-write` stays rejected (unsafe twin) | twin | reject SEM202 in Production, shadow-assert, source-free | open |
| R1n | neighbours `rr15a-*`, `a6-iter-07b`, `a6-iter-10` keep their verdicts | neighbour | matrix sample, no unexplained move | open |
| R1u | new unsafe twin of rr15d: FirstItem item read after the array write | twin | reject SEM202 all modes | open |
| R2 | `g10b2/g10b2-overwritten-in-block-valid` accepted (SEM351 false rejection) | REPAIR | accept 42 native + oracle, source-free both modes; known-failure mark removed | open |
| R2t | `g10b2/g10b2-overwritten-after-block-escapes` stays rejected | twin | reject all modes | open |
| R2b | new twin: overwrite on only one branch inside the block | twin | reject all modes | open |
| R2l | new twin: overwrite inside a loop inside the block (state its verdict by hand derivation) | twin | verdict as derived, all modes | open |
| R2r | new twin: read of the stored value before the overwrite inside the block | twin (valid) | accept + run native/oracle | open |
| R3 | BP-R22 plus-chain `bp-r22-plus-chain-view-recursion` accepted (SEM351 false rejection) | REPAIR | accept 42 native + oracle, source-free both modes | open |
| R3t | new unsafe twins: a view temporary of the chain is stored / returned past its source | twin | reject all modes | open |
| C1 | census rows closed with a recorded script; hashes of edited census-pinned files re-pinned (BP-R77); `BorrowBaselineLedgerTests` | census | TRX | open |
| E1 | focused selections, Production and `BUK_VERIFY=shadow-assert` | evidence | counted TRX | open |
| E2 | corpus slices of the touched owners (heavy) | evidence | counted TRX | open |
| E3 | borrow-matrix sample, every verdict move against `ffe430cce` reported (BP-R38) | evidence | move table | open |
| E4 | job-count parity (BUK_JOBS 1/2/8) where width can matter | evidence | diff | open |
| E5 | `Slice=architecture`, `check` | evidence | TRX, PASS | open |

## Design note

- R1 owner: `MirRelationInference.inferMaterializedRelationsWithWork` (specialized result relation of
  generic Pull/FirstItem over a Change iterator). The materialized item relation must come from the
  conformance's associated ItemRelation (rr15b: `.StableShared` = shared borrow of the iterator's
  authenticated source; rr15d: Next's inferred contract, item = copy of `self.Items`, borrowing `a`),
  not from reading the Change parameter's field as an exclusive source. Trace first; repair in place.
- R2 owner: `storesLocalAllocation` (BorrowForwarding / MirStoreRecovery store survival). A later
  whole overwrite of the stored target on every path to the region exit kills the scratch-backed
  store. Must-kill (all paths), never may-kill: the one-branch twin stays rejected.
- R3 owner: temporary liveness inside one expression (non-let operand carrier of a view result). If
  the fix lands in BorrowSolve (Sprint 2 SOLVER owner), QUESTION before editing.
- Contracts needed: none from other members; no `.bki` atom or published contract changes expected
  (if one is needed, T4.3/FN3 stage 2 or a decision row, via QUESTION).
- KILL (plan §8): two failed approaches to one row stop that row; report data as a QUESTION.
- Evidence plan: probe each case with base and candidate hosts (native + oracle), focused tests in
  both modes, corpus + matrix sample through `machine.ps1 -Class heavy`, census re-pin script.
