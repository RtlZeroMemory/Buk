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

> Landed at `2f25b663` on 11 October 2026 by `land -Rebase` (a fast-forward from `efbff990`, no
> pull request), with the S3 receipt `stdlib-core/efbff990…-8cbca51f….json` (10,789 tests under
> Shadow-assert, 12.0 min end to end). The sprint gate below was measured after landing (decision
> GT3).

- [Integration record](integration-record.md): every merge, conflict decision,
  interaction fix, post-merge selection and the once-only integration work.
- [Coordinator decisions](coordinator-decisions.md): every ruling with its rationale.
- Member completion matrices: [POLICY](members/policy.md), [PLANS](members/plans.md),
  [AWAIT](members/await.md), [DENSE](members/dense.md), [HIR](members/hir.md),
  [REPEAT](members/repeat.md), [MEAS](members/meas.md), [APPFACTS](members/appfacts.md),
  [CONFREF](members/confref.md). FIX (FINAL-FACTS F1, R68) has no matrix; its merge and
  evidence are in the [integration record](integration-record.md#8-confref-and-fix).
  Rows a member marked `dependency(...)` or `integration-only(...)` are closed by the
  integration work below.

## Sprint gate (plan §6)

Measured on the landed commit `2f25b663` on 11 October 2026 in a detached worktree, at N = 5
(M1 N = 3), as Sprints 1 and 2 were (GT1, GT2; decision GT3). Nothing was tuned or re-run. Sprint 2's
host rows 1a–1d were measured first, on Sprint 2's compiler with T3.16's route (ruling R2), and
are recorded in the [Sprint 2 record](../perf-products-001/README.md#sprint-gate-plan-6) (all met).
The machine was quiet: S3 slot free, CPU 0–5% before every step, no other compiler process, no
`DOTNET_*`, `BUK_VERIFY` or `BUK_HOST` variable, Windows Defender not running (Bitdefender
installed). Plan §6 asks for at least 16 GB of free commit. That was not met in 7 of the 12
snapshots across the R2 and Sprint 3 runs, which read 15.63–15.81 GB, while free physical memory stayed above 23 GB. Raw data and
the gate report are in the coordination directory `perf-s3/gate-s3/` (`gate.md`). Member and
integration numbers are indicative (shared machine).

| # | Gate | Baseline (`8c1767cb`) | Sprint 1 (GT1) | Sprint 2 (GT2) | Sprint 3 target | Sprint 3 result |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| 1 | Shadow list empty; mode parity zero differences | 21 later-phase-only programs | — | — | empty; zero | shadow list empty on the final tree (6,209 rows, R70); mode parity zero differences (COMPARE on `939ced87`); diagnostics on the code-final tree `77705cd5`: the same 58 listed changes against the base, none against `939ced87` (R71) |
| 2a | Host: 50k private edit | — | — | 33.27 s (R2, measured after Sprint 3) | ≤ 25 s | **met**: 18.97 s [18.95–19.34] (`-ViaHost`, M3) |
| 2b | Host: bsum private edit | — | — | 0.999 s (R2, measured after Sprint 3) | ≤ 0.8 s | **met by 11 ms**: 0.789 s [0.775–0.797]. Host `link-execute` is about 335 ms against 46 ms one-shot; about 290 ms of that is the linker's console start (T3.14 below; PERF-IDENTITY-001 T4.11(g)) |
| 2c | Std.Kernel private edit → bsum (T3.14, R13) | 9.94 s (CLI) | 7.89 s (CLI) | 3.391 s (CLI); host 1.541 s (R2) | CLI ≤ 4.0 s, host ≤ 3.0 s | **met**: CLI 2.709 s [2.681–2.718], host 1.152 s [1.133–1.257]. The edit recipe changed in T3.16 (R24 Q2): a distinct Kernel body each round, same kind and size. Attribution in T3.14 below |
| 3 | mirWork (Production) | 9,655,514 | 6,983,797 | 6,983,797 | ≤ 5.5M | **missed**: 5,925,947 in all three runs (−15.1%; +7.7% over the gate). Std.Kernel is 81.4% of the metric at 15 charges. Carried under plan §5.9 to PERF-IDENTITY-001 T4.11(a) (R75, GT3); no budget raised |
| 4 | 50k allocation | — | — | 41.6 GB (one-shot) | ≤ 20 GB | **met**: 19.0 GB (one-shot `edit`, M2 `gcAllocatedBytes`); host 18.3 GB |
| 5 | S3 end to end (tests step under Shadow-assert) | 31.5 min | — | 11.1 min | ≤ 19 min | **met**: 12.0 min (receipt `startedUtc` 08:36:27 → `completedUtc` 08:48:27 UTC); tests step 593 s wall, 6,763 test-seconds, 10,789 passed (M4) |
| 6 | Pathology (M5, informative; no regression against GT2) | — | 0.96 / 3.59 / 44.57 s | 0.99 / 3.57 / 41.62 s | must not regress | met: `[42; 4096]` 0.90 s [0.89–0.92], independent 8,000 2.58 s, chained 8,000 6.66 s (all improved). The new chained-generic 8,000 fixture (T3.12) fails in all five runs with `BND001` reported as `CMP001` exit 2. That is the known [RELATION-BUDGET-CAPACITY-001](../../slices/RELATION-BUDGET-CAPACITY-001.md) class, not a regression: the fixture has no earlier baseline, and its remainder is PERF-IDENTITY-001 T4.11(d) |
| 7 | CLI one-shot rows (M2, informative) | 0.85 / 3.78 / 67.4 s | 0.702 / 3.153 / 46.59 s | 0.707 / 3.140 / 36.35 s | — | bsum unchanged 0.599 s, bsum private edit 2.623 s, 50k private edit 26.22 s, 50k cold 29.36 s, bsum first build with prepared Std 2.614 s |

## Member results

| Task | Member | Disposition | Measured (indicative unless exact) |
| --- | --- | --- | --- |
| T3.1 Shadow tooling | POLICY | done | `BUK_VERIFY` (Production, Paranoid, Shadow, shadow-assert), JSONL records, `test -VerifyShadow`; parent list 47 programs, 119 records (21 corpus programs of §10.4, 6 SEM349 planner cases, 20 matrix-sample programs) |
| T3.2 Planned defer executions at SemanticGeneric | PLANS | done | mirWork +181,330 (+2.6%) before POLICY (R22) |
| T3.3 Planned reclaims at SemanticGeneric | PLANS | done | with T3.2 |
| T3.4 Await facts at SemanticGeneric | AWAIT | done | `MirFunction.AwaitPlan` at lowering, the await strip for the solver (R28), reachable materialization; the three await cases and the g2b2 mirrors rejected at SemanticGeneric; mirWork −57,761 on the branch |
| T3.5 Verify once (VC1) | POLICY, integration | done | Production verifies MIR once at SemanticGeneric plus one Specialized class (Selectable resolved Suspending, R63, R68, R70); the Instantiated seam deleted (R70); mirWork 5,925,947 (−15.1%; POLICY's branch alone 5,792,905) |
| T3.6 Mode parity | POLICY, integration | done | pinned 50-case `ModeParityTests` (with the s16 CGN004 pin); full entry zero differences over 4,783 corpus cases, bsum, Rift, Weave, 20 Std packages and the 50k program (COMPARE, `939ced87`) |
| T3.7 Dense analysis state | DENSE | done (re-scoped, R46); flow and cleanup densification `measured-short` | graph tables and relation live sets dense; 50k cold allocation 41.9 → 37.8 GB (−9.7%) |
| T3.8 Relation inference memo | REPEAT | `skipped-ruling(R34)` | ceiling < 0.2% of wall; carried to PERF-IDENTITY-001 T4.11(a) |
| T3.9 HIR call contracts from published claims | HIR | done | |
| T3.10 HIR verification allocation | HIR | `measured-short` | `sf-hir-verify` at 50k 1,349 → 940 MB (−30.3%, target −40%); remainder T4.11(c) |
| T3.11 Shape pre-pass | POLICY | done | `MirValueVerification.verifyShapes` (MIR021) before every fact producer in every policy; precedence R56; no source program changes; P6 ordering carried to T4.11(e) |
| T3.12 Borrow analyses on dense state, pathology | DENSE | `measured-short` | chained 8,000 12.4 s (target ≤ 3 s); chained-generic exponent 1.75; remainder T4.11(d) |
| T3.13 Incremental wire closure | REPEAT | `measured-short` | closure time 268.9 → 106.6 test-s (−162; target −200); corpus test-s medians 2,658 → 2,427 |
| T3.14 Kernel edit → bsum attribution | post-landing gate (R13, R71) | done | host 1,152 ms against 1,541 ms for Sprint 2's compiler on the same route. Sprint 3 removed 389 ms (−25%) from the row, mostly Kernel's later-phase verification (`leaf-mir-specialize` 108 → 0, `leaf-mir-primitive` 49 → 9, `leaf-mir-codegen-ready` 26 → 0) and part of instantiate (303 → 154); lower, HIR and the unattributed rest make up the remainder. What remains: Kernel's own recompile, about 480 ms of front end, MIR and projection (PERF-IDENTITY-001 T4.10 body-level reuse over T4.7/T4.8), plus `llvm-emit` 240 ms (PERF-PARALLEL-001 T5.4/T5.5); `link-execute` 334 ms, mostly the host's linker console start (T4.11(g)) |
| T3.15 Linux lane | MEAS | done (bounded, R48) | Linux store identity fixed at `CompilerBuildIdentity` |
| T3.16 `scale -ViaHost` edits and oracles; SGC1 outcome | MEAS | done | SGC1 re-check: one-shot server GC reverted (R19) |
| APPFACTS1 (R61, R62, R64) | APPFACTS | done | `MirApplicationLocals` keep each application's template source-local facts at every phase; `runtime-spawn-direct-change-parent-write` runs (exit 46) |
| CONFREF1 (R61, R65, R66) | CONFREF | done | conformance refinement compares allocation backing (P6 SEM356, BKI202); class-A migrations, class-B inferred, Std.Kernel `Iterator.Collect` states `backed_by(result, storage)` |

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
  (SEM349 @ 20:5 + 27:5 → 27:5 only, R35; its single-error split
  `generic-guard-across-await-instance` keeps SEM349 @ 26:5). AWAIT's review probes are
  pinned as corpus cases (R63 F7), both rejected at parent and head:
  `fail/memory-safety/await-result-across-second-await` (s13: SEM349 @ 18:5 → SEM202 @ 18:13;
  SemanticGeneric reports the write first) and `fail/memory-safety/await-nested-generic-span-parameter`
  (s15: SEM349 @ 11:58, the outer await → SEM349 @ 10:58, the inner application). APPFACTS
  and CONFREF changed no first error (their comparisons list only the rows below). Test program
  (not a corpus case): the generic program of `SemanticExplanationTests."generic suspension
  explanations retain distinct source locations and dead values do not conflict"` builds with
  SEM349 @ 1:281 only (SemanticGeneric rejects the caller `Cross` first, the R35 class); before
  T3.4 it reported 1:124, 1:152 and 1:281. Its `explain execution` report still lists all three
  crossings (R73).
- **Owner-ratified acceptance changes (R61)**:
  - APPFACTS1: `run/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write` (formerly a
    `fail/` case, SEM125 @ 22:34) and its matrix mirror `g1c2/runtime-spawn-direct-change-parent-write`
    are accepted and run (exit 46, output verified by execution); `generic-let-holder-token`
    stays rejected.
  - CONFREF1: violating conformances are migrated, not deleted (SB7). Class A (a plain slot
    states nothing while the member returns `self.State.Retain()`): the corpus and matrix files
    state a forwarded associated `ClaimRelation`. In the two migrated fail cases
    `g10-scratch-claim-direct-escape` and `g10b-interface-scratch-claim-escapes` (corpus and
    matrix) SEM351 is unchanged; only its lines move with the added declarations. Class B
    (`g10b-collect-shared-claim-valid`, `g3c-default-collect-fail-path-closes` and mirrors)
    needs no source change: the exact relation is inferred. Class C: Std.Kernel
    `Iterator.Collect` states `[backed_by(result, storage)]` (R66). New cases pin the rule
    (`fail/relations/confref-*`, `run/relations/confref-*`), including the exempt Take
    transfer (`confref-exempt-transfer-escape`, FINAL-CONFREF F1).

## Integration

The [integration record](integration-record.md) logs every merge and the once-only work:
- policy wiring: HIR's claim check mapped from the policy (R11, R30) and no policy branch in
  the incremental wire closure (R12) ([§6](integration-record.md#6-policy));
- AWAIT and APPFACTS composition: planned uses into the await plan (R23), the
  `deriveBoundaryLoans` composition (R32, R41), FP1's one re-capture (R9, R64)
  ([§7](integration-record.md#7-await-and-appfacts));
- CONFREF and FIX, with the interaction fix R69 ([§8](integration-record.md#8-confref-and-fix));
- the final-review fix batch ([§9](integration-record.md#9-final-review-fix-batch));
- the base-versus-candidate and same-source full-diagnostics comparisons and the full mode
  parity run ([§10](integration-record.md#10-base-versus-candidate-comparison-and-mode-parity-evidence-helper-compare)),
  re-run on the code-final tree ([§10a](integration-record.md#10a-compare-on-the-code-final-tree-r71));
- the R61 outcome: shadow run with an empty Instantiated scope, the seam deleted (R70); final
  shadow run 6,209/6,209 with 0 records; mirWork 5,925,947
  ([§11](integration-record.md#11-r61-outcome-the-instantiated-seam-deleted-r70));
- the Linux-path report (R14), recommending no rerun ([§12](integration-record.md#12-linux-path-report-r14));
- R72: the duplicated await detection in `MirFlowVerification` replaced by
  `MirAsync.containsAwait`, R23's one function ([§13](integration-record.md#13-records-and-r72)).

## Findings carried to later sprints

- [PERF-IDENTITY-001](../../slices/PERF-IDENTITY-001.md) T4.11: (a) contract inference
  by SCC with dependency recording (R34), which now also carries gate row 3, mirWork ≤ 5.5M
  (R75); (b) SemanticGeneric borrow certificates keyed
  by stable identities (R44); (c) the binder `TypeNormalization` remainder of HIR
  verification (R47); (d) the chained-statement pathology remainder (T3.12); (e) the
  shape pre-pass ahead of P6 refinement (R56); (f) the NR1 architecture gate beyond the
  reflection API (FINAL-POLICY F4); (g) host child processes start without a
  console, found by the post-landing gate (R76): host `link-execute` about 335 ms against
  46 ms one-shot (probe 305 → 26 ms with `CreateNoWindow`).
- [PERF-PARALLEL-001](../../slices/PERF-PARALLEL-001.md) T5.2: `HirCallSummaryOracle` is
  request-scoped and single-threaded (HIR review r1 F4).
- Bug stubs: [RELATION-BUDGET-CAPACITY-001](../../slices/RELATION-BUDGET-CAPACITY-001.md)
  (BND001 reported as CMP001, DENSE review r1 F6);
  [ASYNC-GENERIC-CLOSURE-FRAME-001](../../slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md)
  (MIR051 at Primitive for a closure type in `Box1[T]` across an await, AWAIT review
  probe s16, present at the base); [TEMPLATE-SUSPENSION-FACTS-001](../../slices/TEMPLATE-SUSPENSION-FACTS-001.md)
  (BA12 completeness for type-independent suspension facts, R57; also the long-term removal
  of the Specialized verification class, R70);
  [PLANNED-SITE-ORIGIN-001](../../slices/PLANNED-SITE-ORIGIN-001.md) (true source
  positions for planned sites, written by PLANS, R57 F3);
  [VERIFIER-CONFORMANCE-EMPTY-SLOT-001](../../slices/VERIFIER-CONFORMANCE-EMPTY-SLOT-001.md)
  (the MIR verifier's conformance invariant still skips empty slots, FINAL-CONFREF F3);
  and, present at the base, from FINAL-CONFREF r1:
  [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](../../slices/SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md) (X1),
  [MATCH-TAKE-TRANSFER-PLACEMENT-001](../../slices/MATCH-TAKE-TRANSFER-PLACEMENT-001.md) (X2,
  MIR056) and [SPAN-INDEX-VIEW-COPY-001](../../slices/SPAN-INDEX-VIEW-COPY-001.md) (X3, HIR054);
  from FINAL-CONFREF r2: [FORWARDED-LENDING-DEFAULT-ICE-001](../../slices/FORWARDED-LENDING-DEFAULT-ICE-001.md)
  (MIR062 internal error for a forwarded lending slot with a default body; fails closed).
- Owner items: the owner ratified APPFACTS1 and CONFREF1 on 11 October (R61); no owner item
  remains open.
- Process lesson (R59): a fact-producer member's READY includes a full-diagnostics
  comparison against its parent; corpus headers pin only the ID and primary position.
