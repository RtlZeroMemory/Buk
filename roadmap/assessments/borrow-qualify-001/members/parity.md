# BORROW-QUALIFY-001 member PARITY: completion matrix

Member of [BORROW-QUALIFY-001](../../../slices/BORROW-QUALIFY-001.md), task T5.1 (exit gate 5).
Branch `slice/borrow-qualify-parity-001`, base origin/main `6383be76b` (Sprint 1 and the soundness
bundle). Writers PARITY-W1, PARITY-W2, PARITY-W3 (review r1 fix round). Design: [parity-design.md](parity-design.md).
Rulings: BP-R77, BP-R80, BP-R93, BP-R94, BP-R101, BP-R114, BP-R116, BP-R119, BP-R124, BP-R126.
Every row is `open` until it has executed evidence (TRX path and counted classes, or a run directory).

## Rows

| Row | Item | DONE WHEN | Test / acceptance | State |
| --- | --- | --- | --- | --- |
| P1 | Named subset defined in one owner and its count published | the runner's parity subset is the only definition; the spec and record state it and its count | runner selftest; `BorrowParityTests` subset test | done: `Get-ParitySubset` is the one definition; runner counts 81 / 385 / 3,762 (4,228) at `6383be76b` in spec T5.1; sample test asserts the stored and corpus counts independently (TRX P, S) |
| P2 | Oracle reuses the matrix source-free route (no second pipeline) | both modes are planned by `borrow-matrix.ps1`, built by `BorrowMatrixEngine`, published side through `BorrowMatrixArtifact` | code review; engine test | done: sides are `<id>@source` / `<id>@source-free` entries of one `parity-plan`, built by `BorrowMatrixEngine` (`Invoke-PlannedEngine`), published side through `BorrowMatrixArtifact`; `BorrowMatrixEngineRunTests`, `BorrowMatrixArtifactEngineTests` pass (TRX P, S) |
| P3 | Verdict, diagnostic-ID, stdout and position comparison, fail closed | a missing side, a tool error, an internal error or a run timeout on either side, a published side that never reached its consumer with the source removed, or any verdict, ID, stdout or position/message difference fails the run; a library rejected alike is counted as not compared, never as an agreement | runner selftest (synthetic outcomes) | done: `Compare-ParitySides` / `Invoke-ParityJudge`; selftest `Test-ParitySelf` covers missing side, internal error, oracle violation, timeout on both sides and on one side, a producer-stage published side (not compared when the library is rejected alike, a divergence otherwise), verdict, ID, order, stdout and position differences (`BorrowMatrixToolTests`, TRX P2, S2) |
| P4 | Negative control: a deliberately introduced source-only fact | the fixture's divergence is reported by name and fails the run | `BorrowParityTests` negative control | done: `BorrowParityControlTests` reports `source-free-accepts` for `tests/fixtures/borrow-parity/source-only-fact` and agreement for the genuine fixture (TRX P, S) |
| P5 | Sampled S3 form and cost ceiling fixed in the spec at assignment | spec T5.1 states the sample and the ceiling with the reason | spec diff; sample test asserts the ceiling | done: spec T5.1 fixes every stored pair + 16 library cells + 32 corpus cases, base-commit seed, ceiling 160 (BP-R119); sample plan 129 cases / 258 builds |
| P6 | Sampled form runs in the full suite | `Category=BorrowParitySample` passes in Production and under `BUK_VERIFY=shadow-assert` | TRX (both modes) | done: `BorrowParitySampleTests` passes in Production and under `BUK_VERIFY=shadow-assert` (TRX P, S); indicative wall 3 m 38 s on a loaded machine |
| P7 | Full oracle run on today's tree | the full subset runs; every disagreement is a finding with its program (BLOCKED if one side accepts) | run directory, report | done: full run 4,228 cases, 8,456 builds, 66.8 min heavy. Re-judged with the fixed judge (`parity-rejudge`, no rebuild): 4,218 compared and agreeing, 10 not compared (library rejected, all stored pairs), 0 divergences, 0 source-free acceptances. Both the run (old judge) and this re-judge are member-level development evidence only, superseded as qualifying evidence (BP-R156): their provenance was argued (F4), not checked, and the strict re-judge (review r2 F1) now refuses the run because the engine binary and the driver changed after it. FINAL-INT runs the qualifying full `parity` on the final integrated tree (T5.5/T5.6) ([re-judged report](parity-evidence/full-run-rejudged.md), [first report](parity-evidence/full-run-parity.md), [manifest](parity-evidence/full-run-manifest.txt)) |
| P8 | Test-affinity rule, architecture, check | new test file has a narrowing rule; `Slice=architecture` and `check` pass | TRX; check log | done: affinity rule for `BorrowParityTests`; `Slice=architecture` in TRX P, S; `check` passed at READY |
| P9 | Later-sprint facts are data, not a rewrite | one matrix row per later fact, `pending later sprint` | rows L1–L5 below | done: rows L1-L6 below; they arrive as data at MERGE-BASE |

## Later-sprint facts (pending later sprint)

Each arrives at `MERGE-BASE` as new stored pairs (or corpus cases) in the subset's existing
families; the oracle needs no code change, only a rerun and a recount.

| Row | Fact | Owner | State |
| --- | --- | --- | --- |
| L1 | `.bki` relation atom `PriorBackedBy` | Sprint 4 RELATIONS | on the integrated tree; stored pairs and the recount at the BP-R156 parity run |
| L2 | `.bki` relation atom `Reclaimed of TypeId` | Sprint 4 OWNERSHIP | on the integrated tree; stored pairs and the recount at the BP-R156 parity run |
| L3 | CRS1, a Change-source `backed_by` | Sprint 4 RESIDUALS (BP-R101) | on the integrated tree; stored pairs and the recount at the BP-R156 parity run |
| L4 | FN3 stage-2 joins A, B and B0 | Sprint 4 JOINS (BP-R114) | on the integrated tree; stored pairs and the recount at the BP-R156 parity run |
| L5 | Refinement/export backing rule (EXITS T2.12b, BP-R105, BP-R111) | Sprint 2 EXITS | landed on main with Sprint 2 (`6560eba58`); recount at the BP-R156 parity run |
| L6 | Relation metering unit (BP-R109) | Sprint 2 SOLVER | landed on main with Sprint 2 (`6560eba58`); verdict-neutral, parity reruns only |
| L7 | FR1 `.bki` relation row `failure:<atom>` | CLOSEOUT EXITS FR1 (BP-R220) | on the integrated tree; its stored pairs and corpus cases (`tests/corpus/*/relations/fr1-*`, `never-returns-*-failure-*`) are counted at the BP-R156 parity run; the `.bki` cohort step is done (`f6996d853`, `projection-20` to `projection-21`); the BP-R156 parity run on `66134dc96` passed |
| L8 | BKI253 capsule result-contract cross-check | CLOSEOUT-TRUST (BP-R170, BP-R244) | on the integrated tree; consumer-side admission check, verdict-neutral for genuine libraries (a genuine capsule always covers its own result facts); parity reruns only |
| L9 | BKI255 structural `Disjoint` places at import | CLOSEOUT-TRUST (BP-R170) | on the integrated tree; refuses only places no genuine producer publishes; parity reruns only |
| L10 | MIR063 parameter-role seal | CLOSEOUT-TRUST (BP-R130 (c), BP-R170) | on the integrated tree; seals roles lowering copies from verified HIR, the same on both sides; parity reruns only |

## Follow-ups

| Row | Item | Verdict | State |
| --- | --- | --- | --- |
| FU1 | A forged-relation `.bki` negative control (review r1 F5): mutate a relation in the published `.bki` and require a divergence or a refusal, so the control proves source-freeness and not only the judge | NEW (test fixture; coordinate with the FORGERY member, T5.2) | open, owned by BORROW-QUALIFY-001 T5.1/T5.2 |

## Evidence

- TRX P (Production): `.buk/test-results/223aeed6a96b4f80adad8e15a9ea092c/k3nig_NULLPTRXDE_2026-10-16_21_47_55_net10.0.trx`, 336/336, 19 classes (BorrowParitySampleTests, BorrowParityControlTests,
  BorrowMatrixToolTests, BorrowMatrixEngineRunTests, BorrowMatrixArtifactEngineTests,
  BorrowMatrixSnapshotEngineTests, BorrowBaselineLedgerTests, BorrowBaselineReplayTests,
  BorrowBaselineReplayConsumerTests, BorrowBaselineReplayPolicyTests and the `Slice=architecture` classes).
- TRX S (`BUK_VERIFY=shadow-assert`): `.buk/test-results/7d712e52cc8342e49e952ac4451165f5/k3nig_NULLPTRXDE_2026-10-16_22_05_28_net10.0.trx`, 336/336, the same 19 classes.
- Review r1 fix round (PARITY-W3), the same selection and 19 classes after the fixes:
  TRX P2 (Production) `.buk/test-results/b1e6b0a41d9945ecb5d672547bcef364/k3nig_NULLPTRXDE_2026-10-17_02_25_54_net10.0.trx`, 336/336;
  TRX S2 (`BUK_VERIFY=shadow-assert`) `.buk/test-results/986a89a390964f3ca7effd486ad16653/k3nig_NULLPTRXDE_2026-10-17_02_39_27_net10.0.trx`, 336/336.
  The sample test now asserts agreements + not compared = planned, zero divergences and the
  published stage of every row; the genuine fixture also runs `parity-rejudge`.
- Review r2 fix (PARITY-W3), the same selection: TRX P3 (Production)
  `.buk/test-results/0f09cf56bb7d4c33ab987b7595ea3f31/k3nig_NULLPTRXDE_2026-10-17_04_30_25_net10.0.trx`, 336/336;
  TRX S3 (`BUK_VERIFY=shadow-assert`) `.buk/test-results/4fd5c55b017b494382694ef0fcc7608f/k3nig_NULLPTRXDE_2026-10-17_04_43_41_net10.0.trx`,
  334/336: every parity, matrix and baseline test passed. Two wall-clock timeouts under machine load,
  in classes this member does not touch (`ScalarsGeneratorTests`: "generate-scalars.ps1 did not exit
  within two minutes"; `CompilerPrimitiveInventoryTests` Projection probe: "exceeded 30 seconds"),
  were rerun under `BUK_VERIFY=shadow-assert`:
  `.buk/test-results/c5328b2d45a64e3d890652f0e12c103c/k3nig_NULLPTRXDE_2026-10-17_05_02_21_net10.0.trx`, 20/20 (both classes, all of their tests).
- Full run directory `.buk/parity-full2` (ignored; hashes in the manifest). Source-side classes:
  stored pairs 32 accepted, 46 rejected, 3 unsupported; library cells 100 accepted, 285 rejected;
  corpus 1,802 accepted, 1,960 rejected (corpus cases carry no matrix verdict header).

## Run identity of the full run (review r1 F4)

- `.buk/parity-full2/execution-identity.json` names commit `91edbcf8d` (`sourceChanges=false`), the
  HEAD when the run started. Its runner revision `4004b4194c29711b…` is the runner of `86e0454c9`
  and of the r1 candidate `9495732be`, not of `91edbcf8d` (`46c5156e…`): the run used the fixed runner.
- Its driver hash `BorrowMatrixArtifact.fs` `8a67f043…` is the `86e0454c9` driver. The only later
  driver change (`9495732be`) is one Fantomas line join of the `producerInputSha256` assignment;
  `BorrowMatrixToolTests.fs` is unchanged. The run's evidence therefore holds for the candidate.
- The re-judge keeps that captured identity as the outcomes' provenance and names its own runner
  (`judgeRevision` `65cc239ac3ec9ea9…`, the FIXED candidate's runner).

## Review r1 (rev-parity-r1, blocked) dispositions

- R1-F1 [P2] fixed: a run timeout on either side is a fault (`Compare-ParitySides`); spec T5.1
  lists it as fail-closed; selftest rows for a timeout on both sides and on one side.
- R1-F2 [P2] fixed: an agreement needs the published side at `stage = consumer` with
  `sourceUnavailable`; a library rejected alike is the counted category "not compared (library
  rejected)", any other producer-stage side diverges. Spec T5.1, row P3 and the design note
  updated; selftest rows; the sample test asserts agreements + not compared = planned and the stage
  of every row. Recount: 4,218 agree + 10 not compared (the reviewer's figure).
- R1-F3 [P3] adopted: stdout is compared for pairs accepted on both sides, and line, column and the
  path-stripped message for diagnostics on both sides. The re-judge found no divergence (the one
  path-only message difference, f18-range-name-without-import, agrees once paths are stripped).
- R1-F4 [P3] recorded above.
- R1-F5 [P3] carried as FU1.

## Review r2 (rev-parity-r2, blocked) dispositions

- R2-F1 [P2] fixed: `parity-rejudge` now goes through `Read-ExecutionIdentity` in stored mode, which
  skips only `runnerRevision` (named as `judgeRevision`); compiler, engine binary, drivers, Std input,
  generator and instrumentation must be current, else it refuses with "rerun parity". Regression:
  selftest `Test-ParityProvenanceSelf` (another compiler, another driver, another engine binary are
  refused; a later runner is accepted in stored mode and still refused by an ordinary classify).
  Re-judging `.buk/parity-full2` on this tree is now refused (engineBinary: `Buk.Tests.dll` rebuilt
  with the test edits; driverSources: the `BorrowMatrixArtifact.fs` Fantomas join); compiler,
  Std input and generator match. Per BP-R156 there is no member-level rerun.

## Findings

- F1 (fixed, 86e0454c9): the full (non-path) parity plan read `Count` of a null path list under strict
  mode and failed before planning. The sample test failed on it first; it now passes.
- No divergence on today's base.
