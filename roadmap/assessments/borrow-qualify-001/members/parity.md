# BORROW-QUALIFY-001 member PARITY: completion matrix

Member of [BORROW-QUALIFY-001](../../../slices/BORROW-QUALIFY-001.md), task T5.1 (exit gate 5).
Branch `slice/borrow-qualify-parity-001`, base origin/main `6383be76b` (Sprint 1 and the soundness
bundle). Writers PARITY-W1, PARITY-W2. Design: [parity-design.md](parity-design.md).
Rulings: BP-R77, BP-R80, BP-R93, BP-R94, BP-R101, BP-R114, BP-R116, BP-R119, BP-R124, BP-R126.
Every row is `open` until it has executed evidence (TRX path and counted classes, or a run directory).

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| P1 | Named subset defined in one owner and its count published | the runner's parity subset is the only definition; the spec and record state it and its count | runner selftest; `BorrowParityTests` subset test | done: `Get-ParitySubset` is the one definition; runner counts 81 / 385 / 3,762 (4,228) at `6383be76b` in spec T5.1; sample test asserts the stored and corpus counts independently (TRX P, S) |
| P2 | Oracle reuses the matrix source-free route (no second pipeline) | both modes are planned by `borrow-matrix.ps1`, built by `BorrowMatrixEngine`, published side through `BorrowMatrixArtifact` | code review; engine test | done: sides are `<id>@source` / `<id>@source-free` entries of one `parity-plan`, built by `BorrowMatrixEngine` (`Invoke-PlannedEngine`), published side through `BorrowMatrixArtifact`; `BorrowMatrixEngineRunTests`, `BorrowMatrixArtifactEngineTests` pass (TRX P, S) |
| P3 | Verdict and diagnostic-ID comparison, fail closed | a missing side, a tool error, an internal error, a published side that is not source-free, or any verdict/ID difference fails the run | runner selftest (synthetic outcomes) | done: `Compare-ParitySides` / `Invoke-ParityJudge`; selftest `Test-ParitySelf` covers missing side, tool error, internal error, not-source-free and verdict/ID differences (`BorrowMatrixToolTests`, TRX P, S) |
| P4 | Negative control: a deliberately introduced source-only fact | the fixture's divergence is reported by name and fails the run | `BorrowParityTests` negative control | done: `BorrowParityControlTests` reports `source-free-accepts` for `tests/fixtures/borrow-parity/source-only-fact` and agreement for the genuine fixture (TRX P, S) |
| P5 | Sampled S3 form and cost ceiling fixed in the spec at assignment | spec T5.1 states the sample and the ceiling with the reason | spec diff; sample test asserts the ceiling | done: spec T5.1 fixes every stored pair + 16 library cells + 32 corpus cases, base-commit seed, ceiling 160 (BP-R119); sample plan 129 cases / 258 builds |
| P6 | Sampled form runs in the full suite | `Category=BorrowParitySample` passes in Production and under `BUK_VERIFY=shadow-assert` | TRX (both modes) | done: `BorrowParitySampleTests` passes in Production and under `BUK_VERIFY=shadow-assert` (TRX P, S); indicative wall 3 m 38 s on a loaded machine |
| P7 | Full oracle run on today's tree | the full subset runs; every disagreement is a finding with its program (BLOCKED if one side accepts) | run directory, report | done: full run 4,228 cases, 8,456 builds, 66.8 min heavy: 4,228 agreements, 0 divergences, 0 source-free acceptances ([report](parity-evidence/full-run-parity.md), [manifest](parity-evidence/full-run-manifest.txt)) |
| P8 | Test-affinity rule, architecture, check | new test file has a narrowing rule; `Slice=architecture` and `check` pass | TRX; check log | done: affinity rule for `BorrowParityTests`; `Slice=architecture` in TRX P, S; `check` passed at READY |
| P9 | Later-sprint facts are data, not a rewrite | one matrix row per later fact, `pending later sprint` | rows L1–L5 below | done: rows L1-L6 below; they arrive as data at MERGE-BASE |

## Later-sprint facts (pending later sprint)

Each arrives at `MERGE-BASE` as new stored pairs (or corpus cases) in the subset's existing
families; the oracle needs no code change, only a rerun and a recount.

| Row | Fact | Owner | State |
| --- | --- | --- | --- |
| L1 | `.bki` relation atom `PriorBackedBy` | Sprint 4 RELATIONS | pending later sprint |
| L2 | `.bki` relation atom `Reclaimed of TypeId` | Sprint 4 OWNERSHIP | pending later sprint |
| L3 | CRS1, a Change-source `backed_by` | Sprint 4 RESIDUALS (BP-R101) | pending later sprint |
| L4 | FN3 stage-2 joins A, B and B0 | Sprint 4 JOINS (BP-R114) | pending later sprint |
| L5 | Refinement/export backing rule (EXITS T2.12b, BP-R105, BP-R111) | Sprint 2 EXITS | pending later sprint |
| L6 | Relation metering unit (BP-R109) | Sprint 2 SOLVER | pending later sprint (verdict-neutral; parity reruns only) |

## Evidence

- TRX P (Production): `.buk/test-results/223aeed6a96b4f80adad8e15a9ea092c/k3nig_NULLPTRXDE_2026-10-16_21_47_55_net10.0.trx`, 336/336, 19 classes (BorrowParitySampleTests, BorrowParityControlTests,
  BorrowMatrixToolTests, BorrowMatrixEngineRunTests, BorrowMatrixArtifactEngineTests,
  BorrowMatrixSnapshotEngineTests, BorrowBaselineLedgerTests, BorrowBaselineReplayTests,
  BorrowBaselineReplayConsumerTests, BorrowBaselineReplayPolicyTests and the `Slice=architecture` classes).
- TRX S (`BUK_VERIFY=shadow-assert`): `.buk/test-results/7d712e52cc8342e49e952ac4451165f5/k3nig_NULLPTRXDE_2026-10-16_22_05_28_net10.0.trx`, 336/336, the same 19 classes.
- Full run directory `.buk/parity-full2` (ignored; hashes in the manifest). Source-side classes:
  stored pairs 32 accepted, 46 rejected, 3 unsupported; library cells 100 accepted, 285 rejected;
  corpus 1,802 accepted, 1,960 rejected (corpus cases carry no matrix verdict header).

## Findings

- F1 (fixed, 86e0454c9): the full (non-path) parity plan read `Count` of a null path list under strict
  mode and failed before planning. The sample test failed on it first; it now passes.
- No divergence on today's base.
