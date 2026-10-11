# PERF-VERIFY-001: Sprint 3 record

This is Sprint 3 of the [compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-VERIFY-001.md)). It moves the defer, reclaim and await facts
to SemanticGeneric, makes Production verify MIR once there (VC1) with Paranoid and
Shadow modes for tests and S3 (CORPUS1), and puts the analyses on dense per-function
state. It ran on 10 and 11 October 2026 as one integration wave of members POLICY,
PLANS, AWAIT, DENSE, HIR, REPEAT and MEAS, joined after the owner's ruling of
11 October (R61) by APPFACTS and CONFREF. Each member worked on its own branch from
`efbff990` (CONFREF from the integration branch), and all were merged `--no-ff` into
`slice/perf-verify-001`.

> **Skeleton.** Written by the integration writer before the last merges; the
> sections marked *pending* are filled when POLICY, AWAIT, APPFACTS and CONFREF are
> merged and the once-only integration work has run. Landing commit: *pending*.

- [Integration record](integration-record.md): every merge, conflict decision,
  interaction fix, post-merge selection and the once-only integration work.
- [Coordinator decisions](coordinator-decisions.md): every ruling with its rationale.
- Member completion matrices: [PLANS](members/plans.md), [DENSE](members/dense.md),
  [HIR](members/hir.md), [REPEAT](members/repeat.md), [MEAS](members/meas.md)
  (POLICY, AWAIT, APPFACTS and CONFREF: *pending*, linked when merged).

## Sprint gate (plan §6)

Measured after landing on a quiet machine at the plan's N (≥ 5), as Sprints 1 and 2
were (GT1, GT2); the host rows 1a–1d of Sprint 2 are measured first, on Sprint 2's
compiler, with T3.16's route (ruling R2). Member and integration numbers are
indicative (shared machine).

| # | Gate | Baseline (`8c1767cb`) | Sprint 1 (GT1) | Sprint 2 (GT2) | Sprint 3 target | Sprint 3 result |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| 1 | Shadow list empty; mode parity zero differences | 21 later-phase-only programs | — | — | empty; zero | shadow list empty on the final tree (6,209 rows, R70); mode parity zero differences (COMPARE on `939ced87`; final-tree rerun pending) |
| 2a | Host: 50k private edit | — | — | not measured to protocol (T3.16) | ≤ 25 s | measured after landing |
| 2b | Host: bsum private edit | — | — | not measured to protocol (T3.16) | ≤ 0.8 s | measured after landing |
| 2c | Std.Kernel private edit → bsum (T3.14, R13) | 9.94 s (CLI) | 7.89 s (CLI) | 3.391 s (CLI) | CLI ≤ 4.0 s, host ≤ 3.0 s | measured after landing; integration attribution *pending* |
| 3 | mirWork (Production) | 9,655,514 | 6,983,797 | 6,983,797 | ≤ 5.5M | measured after landing; candidate 5,925,947 (−15.1%; 7,165,127 after PLANS, before POLICY, R22) |
| 4 | 50k allocation | — | — | 41.6 GB (one-shot) | ≤ 20 GB | measured after landing |
| 5 | S3 end to end (tests step under Shadow-assert) | 31.5 min | — | 11.1 min | ≤ 19 min | measured after landing |

## Member results

| Task | Member | Disposition | Measured (indicative unless exact) |
| --- | --- | --- | --- |
| T3.1 Shadow tooling | POLICY | *pending* | |
| T3.2 Planned defer executions at SemanticGeneric | PLANS | done | mirWork +181,330 (+2.6%) before POLICY (R22) |
| T3.3 Planned reclaims at SemanticGeneric | PLANS | done | with T3.2 |
| T3.4 Await facts at SemanticGeneric | AWAIT | *pending* | |
| T3.5 Verify once (VC1) | POLICY | *pending* | |
| T3.6 Mode parity | POLICY, integration | *pending* | |
| T3.7 Dense analysis state | DENSE | done (re-scoped, R46); flow and cleanup densification `measured-short` | graph tables and relation live sets dense; 50k cold allocation 41.9 → 37.8 GB (−9.7%) |
| T3.8 Relation inference memo | REPEAT | `skipped-ruling(R34)` | ceiling < 0.2% of wall; carried to PERF-IDENTITY-001 T4.11(a) |
| T3.9 HIR call contracts from published claims | HIR | done | |
| T3.10 HIR verification allocation | HIR | `measured-short` | `sf-hir-verify` at 50k 1,349 → 940 MB (−30.3%, target −40%); remainder T4.11(c) |
| T3.11 Shape pre-pass | POLICY | *pending* | |
| T3.12 Borrow analyses on dense state, pathology | DENSE | `measured-short` | chained 8,000 12.4 s (target ≤ 3 s); chained-generic exponent 1.75; remainder T4.11(d) |
| T3.13 Incremental wire closure | REPEAT | `measured-short` | closure time 268.9 → 106.6 test-s (−162; target −200); corpus test-s medians 2,658 → 2,427 |
| T3.14 Kernel edit → bsum attribution | integration (R13) | *pending* | |
| T3.15 Linux lane | MEAS | done (bounded, R48) | Linux store identity fixed at `CompilerBuildIdentity` |
| T3.16 `scale -ViaHost` edits and oracles; SGC1 outcome | MEAS | done | SGC1 re-check: one-shot server GC reverted (R19) |

## Decided diagnostic changes

VC1 promises unchanged diagnostics except the decided classes below. Every case was
found by a full-diagnostics comparison (complete diagnostics including related spans
and notes, every corpus case and the borrow-matrix sample) and is listed with its
ruling; outcomes (accepted or rejected) never changed except under VC1-T and the
owner-ratified rows below.

- **VC1-L, location corrections** (decision-log VC1-L; R33, R40, R58 A, R59.L): the
  base computed these positions from unrelocated Primitive indices or fell back to the
  whole line; SemanticGeneric reports the true access. `fail/borrow-aliases/write-before-pending-defer`
  (SEM202 10:7 → 10:74, R33); `fail/memory-safety/g10b-ownedarray-set-outer` (SEM329
  18:5 → 13:5, R40); `fail/borrow-fix-defer-alias/defer-alias-holder-read-while-pending`
  (SEM202 13:1 → 13:127, R58 A); R59.L, reproduced by a Primitive-only experiment:
  `defer-alias-{early-return,loop-body,nested-scope,write-after}-holder-write` and
  `defer-alias-read-after-holder-write` (13:1 → the true access),
  `g10-scratch-helper-owner-escape-store`, `g10b-helper-wrap-store-outer` and matrix
  `g10b-sf-wrap-store-outer` (SEM329 18:5 → 13:5, with their related spans; PLANS'
  matrix lists each). Cases added after the base, found by the same-source comparison
  (base compiler against the candidate compiler on the candidate's sources):
  `defer-alias-break-holder-write` (12:1-20:2 → 17:51), `defer-alias-continue-holder-write`
  (11:1 → 11:152), `defer-alias-panic-exit-holder-write` (12:1 → 12:80),
  `defer-alias-fail-exit-holder-write` (12:1 → 12:79; related "used later" 12:79 → 12:109),
  `use-break-view-cannot-outlive-owner` (9:1 → 9:175; related "used later" becomes "'owner'
  is borrowed here"), `defer-then-use-view-cannot-outlive-owner` (9:74 → 9:164; the related
  borrowed-here span moves to `owner.Values.AsSpan()`, "used later" is dropped).
- **R42 and R51, new true witnesses** (multi-error programs whose further witnesses
  the base hid because SemanticGeneric rejected first; reproduced by Primitive-only
  experiments): `fail/borrow-fix-g4a/rr24-copy-view-cannot-outlive-use-owner` (R42);
  the twelve R51 cases `box-element-access/{array-temporary-outlives, temporary-outlives-statement}`,
  `memory-safety/g3b1-v01..v03`, `memory-safety/g3b3-x02..x06`, `memory-safety/g4b-y13`,
  `memory-safety/g4b-y16` and their matrix mirrors (including `g3b2/st03`, `st04`); added
  after the base (same-source comparison): `two-uses-one-site-view-cannot-outlive-owner`
  gains SEM202 @ 10:123 (R42).
- **R57 F3**: `g4b-y13` and `g4b-y16` report their new witness at the function head (a
  fallback; [PLANNED-SITE-ORIGIN-001](../../slices/PLANNED-SITE-ORIGIN-001.md)).
- **VC1-T, templates checked at the template** (BA12; R57, R60): unapplied templates
  whose only error is a type-independent defer or reclaim fact are now rejected
  (`defer-alias-generic-unapplied-holder-write`, `g10b-generic-unapplied-ownedarray-set-outer`,
  `split-source-defer-read-generic-unapplied`); applied templates report at the
  template with the true ID (`defer-alias-generic-applied-holder-write`,
  `defer-alias-await-generic-holder-write`: SEM125 → SEM202); R60: the related span
  "this call instantiates the generic body" disappears in `await-call-result-loan-write`,
  `await-result-loan-write-later-statement` and `await-result-loan-write-next-statement`,
  and in `await-result-kept-by-defer` (added after the base; same-source comparison).
- **Multi-error first-error changes (R18)**: `fail/diagnostics/generic-guard-across-await`
  (SEM349 @ 20:5 + 27:5 → 27:5 only, R35); *pending* the AWAIT, APPFACTS and CONFREF
  merges.
- **Owner-ratified acceptance changes (R61)**: APPFACTS1 and CONFREF1; *pending*.

## Integration

*Pending*: policy wiring (R11, R12), the shadow run, mode parity (T3.6), FP1 (R9),
mirWork, T3.14 attribution (R13), the Linux-path report (R14), the base-versus-candidate
full-diagnostics comparison. See the [integration record](integration-record.md).

## Findings carried to later sprints

- [PERF-IDENTITY-001](../../slices/PERF-IDENTITY-001.md) T4.11: (a) contract inference
  by SCC with dependency recording (R34); (b) SemanticGeneric borrow certificates keyed
  by stable identities (R44); (c) the binder `TypeNormalization` remainder of HIR
  verification (R47); (d) the chained-statement pathology remainder (T3.12); (e) the
  shape pre-pass ahead of P6 refinement (R56).
- [PERF-PARALLEL-001](../../slices/PERF-PARALLEL-001.md) T5.2: `HirCallSummaryOracle` is
  request-scoped and single-threaded (HIR review r1 F4).
- Bug stubs: [RELATION-BUDGET-CAPACITY-001](../../slices/RELATION-BUDGET-CAPACITY-001.md)
  (BND001 reported as CMP001, DENSE review r1 F6);
  [ASYNC-GENERIC-CLOSURE-FRAME-001](../../slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md)
  (MIR051 at Primitive for a closure type in `Box1[T]` across an await, AWAIT review
  probe s16, present at the base); [TEMPLATE-SUSPENSION-FACTS-001](../../slices/TEMPLATE-SUSPENSION-FACTS-001.md)
  (BA12 completeness for type-independent suspension facts, R57);
  [PLANNED-SITE-ORIGIN-001](../../slices/PLANNED-SITE-ORIGIN-001.md) (true source
  positions for planned sites, written by PLANS, R57 F3).
- Process lesson (R59): a fact-producer member's READY includes a full-diagnostics
  comparison against its parent; corpus headers pin only the ID and primary position.
