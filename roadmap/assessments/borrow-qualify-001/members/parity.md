# BORROW-QUALIFY-001 member PARITY: completion matrix

Member of [BORROW-QUALIFY-001](../../../slices/BORROW-QUALIFY-001.md), task T5.1 (exit gate 5).
Branch `slice/borrow-qualify-parity-001`, base origin/main `6383be76b` (Sprint 1 and the soundness
bundle). Writer PARITY-W1. Design: [parity-design.md](parity-design.md).
Rulings: BP-R77, BP-R80, BP-R93, BP-R94, BP-R101, BP-R114, BP-R116.
Every row is `open` until it has executed evidence (TRX path and counted classes, or a run directory).

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| P1 | Named subset defined in one owner and its count published | the runner's parity subset is the only definition; the spec and record state it and its count | runner selftest; `BorrowParityTests` subset test | open |
| P2 | Oracle reuses the matrix source-free route (no second pipeline) | both modes are planned by `borrow-matrix.ps1`, built by `BorrowMatrixEngine`, published side through `BorrowMatrixArtifact` | code review; engine test | open |
| P3 | Verdict and diagnostic-ID comparison, fail closed | a missing side, a tool error, an internal error, a published side that is not source-free, or any verdict/ID difference fails the run | runner selftest (synthetic outcomes) | open |
| P4 | Negative control: a deliberately introduced source-only fact | the fixture's divergence is reported by name and fails the run | `BorrowParityTests` negative control | open |
| P5 | Sampled S3 form and cost ceiling fixed in the spec at assignment | spec T5.1 states the sample and the ceiling with the reason | spec diff; sample test asserts the ceiling | open |
| P6 | Sampled form runs in the full suite | `Category=BorrowParitySample` passes in Production and under `BUK_VERIFY=shadow-assert` | TRX (both modes) | open |
| P7 | Full oracle run on today's tree | the full subset runs; every disagreement is a finding with its program (BLOCKED if one side accepts) | run directory, report | open |
| P8 | Test-affinity rule, architecture, check | new test file has a narrowing rule; `Slice=architecture` and `check` pass | TRX; check log | open |
| P9 | Later-sprint facts are data, not a rewrite | one matrix row per later fact, `pending later sprint` | rows L1–L5 below | open |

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

## Findings

None yet.
