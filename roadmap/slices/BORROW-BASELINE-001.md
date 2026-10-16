# BORROW-BASELINE-001: Sprint 1, censuses, gate table, oracles and truth

| Field | Value |
| --- | --- |
| Lane | C (with lane-H tooling tasks inside the sprint) |
| Sprint | 1 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (borrow semantics adjacency, gate code, language-doc truth) |
| Depends on | PERF-PARALLEL-001 landed |
| Unblocks | [BORROW-CORE-001](BORROW-CORE-001.md) |
| Decisions | FN1 (ratified); prepares the Sprint-4 owner decisions (T1.10) |
| Profile | stdlib-core |
| Status | landed (Sprint 1 of the accepted [Final Borrow Checker plan](../borrow-final-plan.md); [gate table](../assessments/borrow-baseline-001/gate-table.md), [integration record](../assessments/borrow-baseline-integration-001/integration-record.md)) |

Line numbers are those of `2d5e2a3b`; re-anchor by function name after
PERF-PARALLEL-001.

## Goal

Freeze, on the post-performance tree, the machine-readable measurements every
later sprint is judged against, and give the test oracles the eyes they lack.
Change no compiler verdict.

Owner BR8 permits provisional implementation before the performance prerequisite
lands. The [integration specification](BORROW-BASELINE-INTEGRATION-001.md) and
its [all-item matrix](../assessments/borrow-baseline-integration-001/completion-matrix.md)
preserve that authorization and the post-performance final qualification gate.

## Milestones

- **M1 (ledger and gates):** T1.1–T1.3.
- **M2 (oracles):** T1.4–T1.5.
- **M3 (measurements and probes):** T1.6–T1.8.
- **M4 (truth and decisions):** T1.9–T1.10.

## Tasks

Provisional T1.2/T1.6 implementation and the measurement-method contract live in
the linked [MEASUREMENTS member](BORROW-BASELINE-MEASUREMENTS-001.md). Its draft
contains pending numbers; final gate freeze remains the combined integration's
post-performance obligation.

### T1.1 One all-row census ledger

- **WHERE.** A checked JSON ledger under
  `roadmap/assessments/borrow-baseline-001/`, a ledger test in
  `tests/Buk.Tests` (with a test-affinity rule), and `tests/borrow-matrix/`
  marks.
- **WHAT.** Three censuses, each re-derived on this tree and not copied:
  - **Soundness:**
    - C04 and C05 as raw-contract rows;
    - the SCRATCH-CLAIM probes c1/c3 (C33), a contract-unsound acceptance whose
      runtime evidence is measured by T1.4;
    - the C05 pipeline experiment's outcome (T1.8);
    - FALLIBLE-TAKE-RECLAIM-001's Join completeness row (a), a historical
      report of inexact `Committed(Eat)` publication on mixed failure paths.
      Replay or reconstruct the probes and retain the row as suspected until
      adjudicated; missing historical `.buk` files are not clearance. A
      confirmed existing-contract violation pre-empts the programme under
      plan §8 and is repaired independently of the new `Reclaimed` schema's
      owner decision, with sibling and source-free disposition regressions.
  - **Internal-error:** every C34 stub plus MIR061 (DIAG-003 item 13), pinned
    as a reproduction command and its current internal-error ID, plus any
    internal error a probe in this
    sprint finds.
  - **False-rejection:** the plan's §5 sources, each row with:
    - its pinned case;
    - its current diagnostic;
    - a safety argument tied to `language/*.md`;
    - an unsafe twin;
    - its partition:
      - programme-owned (the owning sprint task or member), or
      - residual (REPAIR-versus-NEW verdict, owner, trigger, Std impact);
    - and shrinkage, if review removes the row.
  Every baseline source row enters the ledger. A row still missing its safety
  argument or unsafe twin is an **open** row, counted in the totals, until
  review moves it to a partition with a reason.
- **DONE WHEN.** The ledger test is green, and it fails when a live
  known-failure mark, a pin or a stub and the ledger disagree. The partition
  counts (programme-owned, residual, shrinkage) are published.

### T1.2 The gate table

- **WHERE.** `roadmap/assessments/borrow-baseline-001/gate-table.md`.
- **WHAT.** One reviewed table. Each benchmark workload (loan count, chained
  generics, large functions, summary SCCs, plus `bsum` and Rift as regression
  subjects) and each fuzz target (T2.14) gets one row:
  - input sizes;
  - the exact command and tree;
  - the measurement method (median of N, spread);
  - a numeric **time ceiling**;
  - a numeric **memory ceiling**;
  - the soak **case budget** and **time budget**;
  - the negative-control **detection budget**.

  The memory-error oracle's suite-time ceiling (T1.4) is one more row.
- **DONE WHEN.** Every cell is numeric, or carries a reviewed reason why the
  dimension does not apply. The table is complete before BORROW-CORE-001
  starts, and a later change to any number needs a decision-log row (FN1).

### T1.3 Tooling enforces the qualification policy

- **WHERE.** `tools/borrow-matrix.ps1` (`$MarkableClasses`, ~148-150) and
  `BorrowMatrixToolTests`.
- **WHAT.** Refuse `wrong-code` and `internal-error` known-failure marks. This
  deletes entries; it is not a new mechanism.
- **DONE WHEN.** The negative tool tests are green: each refused mark is
  rejected.

### T1.4 Memory-error execution oracle

- **WHERE.** The native allocation owner the runtime routes storage through
  (the sprint record names it and the architecture ledger lists it). The
  storage-balance trap (`LlvmStartup.fs`, `storage_leaked`) stays.
- **WHAT.** A test-runtime **poison-and-quarantine** allocation mode:
  - freed blocks are overwritten with a poison pattern and quarantined, not
    reused, for the life of the process;
  - quarantine canaries are verified at exit;
  - observable poison-dependent output or damaged canaries are caught by the
    verdict oracles. This does not instrument reads: an unobserved stale read,
    a read compared only with itself, or an optimizer-elided load may escape;
  - **scratch and arena regions are covered too:** their reservations are
    poisoned when the region ends (scratch at its lexical exit), although they
    do not go through the heap owner (`LlvmStorage.fs` scratch allocator);
  - **every resize moves:** in oracle mode a growth never succeeds in place, so
    the old block is poisoned and quarantined like a free.

  It is on for every executed corpus and matrix program. A clean run proves
  only non-detection under these controls. Closing a suspected soundness row
  requires a contract/reachability argument or targeted instrumentation that
  distinguishes its unsafe behavior; non-detection alone cannot refute it.
- **Alternative considered.** Clang AddressSanitizer for LLVM output on Windows
  was rejected as the default because it couples toolchain, link and runtime
  libraries. It may later become a sampled lane with its own spec.
- **DONE WHEN.**
  - **Negative controls are caught.** Production now rejects the H-08 program
    (`fail/memory-safety/call-access-callable-local.buk`, SEM202 since
    CALL-ACCESS-001), so the controls are built explicitly:
    - (i) the same program compiled by a test-only build with the CALL-ACCESS
      callable-access application removed, which exits 42 without the oracle;
    - (ii) a raw/unsafe free-then-read twin;
    - (iii) a scratch-escape twin of SCRATCH-CLAIM probe c1 that reads through
      the escaped claim.

    Each pins its exit without the oracle and the oracle-caught outcome. If any
    control is not caught, the sprint fails.
  - SCRATCH-CLAIM probes c1 and c3 are run under the oracle and the result is
    recorded. C33 is a soundness row whatever the oracle shows (T2.12).
  - Added suite wall time is within the T1.2 ceiling.

### T1.5 DenseParity covers every live solver field

- **WHERE.** `tests/Buk.Tests/DenseParityTests.fs` (~148-172).
- **WHAT.** The seeded inputs populate every *live* field:
  - affine facts, disjoint loans, same-authority loans and carriers;
  - crossing and suspension demands;
  - every access kind, including WriteThrough, Invalidate and Move;
  - `SyntheticPoints`.

  The production-dead fields are left alone; Sprint 2 deletes them (FN4).
  Goldens are re-captured under a recorded delta.
- **DONE WHEN.** A permanent sensitivity test solves each seeded input with one
  field emptied, and the golden must change. A field that cannot change a
  golden is reported in the sprint record.

### T1.6 Benchmarks and the 92-second claim

- **WHERE.** `tools/buk.ps1 scale` / `measure` (no new harness).
- **WHAT.** Run every T1.2 workload, and attribute the ~92 s chained-generic
  refusal (C11) to a phase, or refute it on this tree.
- **DONE WHEN.** The report names command, tree, median and spread per
  workload. If the 92 s can be neither attributed nor refuted, this task is
  recorded as incomplete and T2.6's time-to-refusal half waits. The rest of
  Sprint 2 may proceed.

### T1.7 Diagnostic snapshot corpus

- **WHERE.** `roadmap/assessments/borrow-baseline-001/` plus corpus cases.
- **WHAT.** Rendered text, CLI JSON and the service DTO for the
  SEM202/349/351/354/356/410 families, as the before-image for Sprint 3. Also
  authored get-or-insert and conditional-reborrow probes (C28), classified
  accept or reject.
- **DONE WHEN.** The snapshots are pinned and re-generated deterministically.

### T1.8 Promote the probes; run the experiments

- **WHERE.** `tests/Buk.Tests/BorrowRelationTests.fs` (beside ~4333), corpus.
- **WHAT.**
  - The `probes.md` script cases C04, C05, C06, C07 and C09 become raw tests
    that assert today's behaviour; C04's throw is asserted as a throw. Sprint 2
    flips C04 and C05.
  - Run the C05 pipeline experiment: the kill-at-write-point and
    divergent-kill twins through production lowering. Classify it as
    (a) producible in production, (b) unproducible, or (c) unresolved.
  - Run the C20 place-cleanup summary probe and classify it the same way.
- **DONE WHEN.** Each experiment ends in one pre-stated classification; any other
  outcome is recorded as a failed experiment.

### T1.9 Truth repairs with executed evidence

- **WHAT.**
  - **BA13 (C18):** state the rule in `language/arrays.md`: a compile-time
    constant index below a fixed array's length is panic-free in the effect
    table, and runtime indices stay SEM168. Cite the
    `constant-index-defer` corpus case.
  - **EDGE-RECLAIM (C30):** repair the stale aggregate-leak row in
    `status/language-capabilities.json` with the executed evidence IDs.
  - **MEMORY-SAFETY-003 (C29):** record that the code landed through PR66 with
    no receipt of its own, and name the later authentic S3 receipts whose trees
    contained it. Confirm it and its three members landed (BORROW-FINAL-PLAN-001 set the statuses). Move lane C's head, the
    CONTEXT lane table and `status/project-state.json` `nextGoal` to
    BORROW-CORE-001.
  - **`language/borrowing.md` (C28):** correct the callable-identity text to
    the completed EL1 reading. Restate the finished-solver paragraph as
    edge-sensitive point liveness, not path correlation.
- **DONE WHEN.** `truth` passes, and each repaired claim names the executed test
  behind it.

### T1.10 Prepare the Sprint-4 owner decisions

- **WHAT.** Write each of these as a `proposed` decision-log row with a
  recommended default:
  - FALLIBLE-TAKE-RECLAIM-001's `Reclaimed` schema disposition;
  - PARTIAL-MOVE-RECLAIM-001's remainder-reclaim rule;
  - GENERIC-PANIC-EDGE-001's design gate.

  Present them to the owner when this sprint lands. Each row changes published
  or public semantics, so it waits for explicit ratification and never
  auto-ratifies.
- **DONE WHEN.** The three rows exist, each linked from its member spec.

## Out of scope

Any verdict change (Sprint 2 onward), fuzz generators (T2.14) and Std changes.

## Invariants

- Zero verdict changes. Corpus and matrix verdicts are identical; only
  DenseParity goldens move, under T1.5's recorded delta.
- Deterministic regeneration.
- No census row without a pinned case.

## Acceptance

- The census ledger test fails on a deliberately stale row (negative test).
- A `known-failure: wrong-code` or `internal-error` mark is refused (negative
  tests).
- The DenseParity sensitivity test is green, and goes red if a seeded field is
  unseeded.
- The three T1.4 negative controls are caught.
- The gate table is complete and reviewed.
- The C05 and C20 experiments are classified.
- Every truth repair cites an executed test.
- The corpus, matrix sample and dogfood verdicts are unchanged.

## Tests

`BorrowMatrixToolTests`, `DenseParityTests`, the ledger test,
`BorrowRelationTests` (promoted probes), and corpus run/fail cases per the
corpus README. Commands:
- `test -Filter "FullyQualifiedName~BorrowMatrixToolTests"`;
- `test -Filter "FullyQualifiedName~DenseParityTests"`;
- `test -Affected`;
- `scale -Workloads pathology` at the recorded sizes;
- S3 stdlib-core.

## Metrics gates

- Census counts per partition are published.
- Gate-table numbers are frozen.
- Added suite wall time from T1.4 is within its ceiling.
- Accepted-program regressions are 0 by construction.

## Review plan

Final Tier-C review on three surfaces:
1. census soundness arguments and partition honesty;
2. gate and tooling integrity (the oracle, the mark ban, DenseParity);
3. benchmark methodology and truth repairs.

Each reviewer re-derives one census row's safety argument and re-runs one
benchmark command personally.

## Failure / split criteria

- **A row fails review.** If a row's safety argument fails review, the row
  moves to shrinkage. It does not stay in the census as a false rejection.
- **The oracle misses a control.** If the oracle cannot catch a T1.4 control, the
  sprint does not land; no later sprint starts without its oracle.
- **A member is ejected.** A member ejected under OR5 leaves the rest of the
  sprint landable, except T1.1–T1.4, which are the sprint.

## Std use

None. `bsum` and Rift are benchmark subjects, unchanged.

## Adoption list

None.

## Flagship use

None.

## Documents and ledgers to update

- `roadmap/assessments/borrow-baseline-001/` (new);
- `tests/borrow-matrix/README.md`;
- `language/arrays.md` and `language/borrowing.md` (T1.9);
- `status/language-capabilities.json`, `status/project-state.json`,
  `CONTEXT.md` and `roadmap/roadmap.md` (T1.9);
- `development/decision-log.md` (T1.10).
