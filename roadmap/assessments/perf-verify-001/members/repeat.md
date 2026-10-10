# PERF-VERIFY-001 member REPEAT: completion matrix

Member REPEAT of the Sprint 3 integration wave of
[PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md): T3.8 (relation inference
point reads) and T3.13 (incremental wire closure), on branch
`slice/perf-verify-001-repeat`, base `efbff990`. Rulings: plan §10.1 and §10.4
and the coordinator journal (R1, R12, R27, R34). R27 (Phase A answers): Q1 T3.8's
mirWork delta is exactly 0 by work replay, its gain is wall time; Q2 REPEAT owns
`ProjectionConformanceVerify.fs` and its three call lines (staged context, unstaged
entry deleted); Q3 the T3.8 key is a fact-state generation plus a reader tag,
amending §10.4 (the integration writer amends the plan text); Q4 bundle-invariant
facts are functions of the admitted bundle bytes only, every delta check is proven
by the per-round comparison over every corpus closure or keeps the full check,
materialization stays full. Numbers are task evidence on a shared
machine (seven writers on one host); sprint gates are measured by the
coordinator.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <spec>)`.

## Design note (Phase A, at `efbff990`)

### T3.8: memoized point reads in `MirRelationInference`

**Where the repeated work is.** `inferCore`'s fact readers (`factsAt`,
`sourceFactsAt`, `allocationFactsAt`) reach recovery-backed producers through
`pointRead entry read at target value` (~1992). Each call runs
`BorrowRecovery.recoverBoundaryValues` for `(at, value)` (a fresh walk; its own
`ref 0` work counter, not charged to `checkWork`) and then re-reads every recovered
producer through `read` (recursively `factsAt`/`sourceFactsAt`/`allocationFactsAt`,
which charge `checkWork`). Nothing is memoized; `reading` (`HashSet<PointId *
MirValue>`) is only a cycle guard that returns `None` on re-entry. The pass loops
(`sourceFactPasses`, `localFactPasses`, both bounded by `passLimit`, ~2455 and ~2501)
and the two poison loops re-read every whole store and in-place flow per pass.

**Facts that decide the design.**
1. The pass loops are Gauss-Seidel: `sourceFactsByLocal`, `retainedSourceFacts`,
   `localFacts`, `retainedFacts`, `retainedHiddenFacts` are replaced *inside* a pass,
   after each local, and later reads of the same pass see the new table; the poison
   loops replace `unresolvedSourceLocals`/`unresolvedFactLocals` between their
   iterations. A memo keyed by pass number alone (§10.4) would replay a read
   computed before a mid-pass update: not exact. **Key: a fact-state generation**
   bumped on every write of those seven tables (this subsumes "cleared at each pass
   start": a pass that writes nothing keeps the state, so its reads stay valid).
2. `pointRead` has three reader pairs: `(readEntry true, factsAt)`, `(readEntry
   false, sourceFactsAt)`, `(readAllocationEntry operation, allocationFactsAt
   operation)`. The key must name the reader: `PointReader = Facts | SourceFacts |
   Allocation of MirValue`. Key = (reader, point, value, target, generation).
3. `recovery.Problem` is shared mutable state: once `Some`, `pointRead` returns
   `None`, and recovery can still call `setRule`. Memo entries are stored only when
   the problem was `None` before and after the subtree; lookups only while it is
   `None` (otherwise recompute, today's path).
4. Cycle guard. An entry is stored only if no read in its subtree hit the guard
   (§10.4). That is not sufficient alone: a clean entry for A whose subtree read B
   is wrong when looked up while B is on the `reading` stack. Proof that this needs
   an earlier guard hit in the same top-level read: before any guard hit, a read
   runs exactly as its clean run, which never requests A from inside B. Rule: a
   flag set on any guard hit and reset when `reading` becomes empty; no lookups
   while it is set (stores of clean subtrees continue).
5. Work replay. `checkWork` is wrapped by a counting `charge`; a stored entry
   records the charges of its subtree (including replays of nested hits); a hit
   calls `checkWork` that many times, so mirWork, the work at which capacity trips
   and every pass count (and so `inferenceDiverged`) are identical. Consequence:
   T3.8's mirWork delta is exactly zero; its gain is wall time (QUESTION Q1).
6. Pure sub-step: `recoverBoundaryValues` for `(at, value)` is uncharged and
   depends only on the function's recovery graph and the problem state. If pricing
   shows the recovery walk dominates, the same entry rules cover it (it is inside
   the memoized subtree).

**New code.** One private `PointReadMemo` (a `Dictionary` keyed by the record
above, plus generation, guard-hit flag and charge counter) inside
`MirRelationInference`'s inference body, as small top-level helpers (FactProducerGate
size ceilings, plan K10). No new file, no new type outside the module, no flag, no
old route kept. Deleted: nothing (no prior memo).

**Tests.** Regressions that fail without the rules: (a) a body whose stores make a
mid-pass table update change a later read of the same pass (generation key); (b) a
loop-carried stored local whose point read re-enters itself (guard-hit flag:
contracts equal the unmemoized parent's); (c) exact work: the work count of a
pinned inference equals the parent's count (captured at `efbff990`). Plus
`SummaryProductionTests`, `BorrowRelationTests`, `BorrowRelationNativeTests`, the
whole corpus (fact producer), `Category=BorrowMatrixSample`, the dogfood builds,
and golden `t3-8.json` (Std `.bki` payloads and the admitted contract table hash
per Std package, captured at the parent).

**Pricing plan (after GO, uncommitted instrumentation in
`F:/Buk-worktrees/perf-s3-repeat-exp`).** Over numeric policy (Std) and the corpus
sample: point reads, distinct keys, hits under the generation rule, hits lost to
the guard-hit flag, time in `pointRead` and in `recoverBoundaryValues`, total
inference time. Exactness check in the experiment: every inference result and
work count with and without the memo, compared per call over Std and the corpus.
Proceed when exact and the hit share is material.

**Risks.** MirValue structural hashing cost on large keys (the guard already pays
it; fall back to reference-identity hashing of the value if pricing shows it,
still exact); memory of entries (cleared per inference run).

### T3.13: incremental wire closure

**Where the repeated work is.** `compileSourceFreeClosureCore.closeReach` calls
`selectSourceFree` for every dependency in every round with the cumulative
`reached`; each call reselects, re-verifies every selected conformance
(`invalidConformance`, `Projection.verifyConformanceSemanticsIndexed`), and runs the
identity/canonical tail and the materialization (type closure, canonical
applications, relations) over the whole selection.

**Monotonicity (the packet's first step): refuted for conformance verification.**
A read-only analysis of `ProjectionConformanceVerify` (helper report, Phase A)
shows a conformance's outcome depends on the whole context, both ways:
- Ok on S, Error on S' ⊇ S: the per-call scalar declaration budget over all of
  `byKey` (`ProjectionIdentity.scalarDeclarationBudget`, limit 65536);
  `associatedTypeSlots` over every selected interface; prerequisite proof against
  `conformances` (`Specialization.selectMostSpecific`: a chain A ⊃ B ⊃ C with only A
  selected proves; adding B and C with B failing leaves A and C both surviving);
  `normalizeScalarConstant`'s `graphWork` and whole-list validity (`graphValid`,
  `associatedValuesValid`); BND001 `invalidOp` counters.
- Error on S, Ok on S': every keyed miss that returns Error (interface, relation,
  member target, inherent owner), `obligationFree` on an unknown key, a parent
  conformance arriving later (`graphValid`), new proving candidates.
So "verify only newly selected conformances" can change a rejection or a first
problem: **KILL of the cross-round verification carry** (packet KILL: keep full
verification for that round kind), recorded with these counterexamples.

**Exact replacement proposed (QUESTION Q2).** Most of the per-conformance cost is
context work repeated per call, not per conformance: every call rebuilds, over all
of `byKey`, the scalar budget, `constantParameterTypes`, `constantTerms` and
`associatedTypeSlots`. Stage the verifier: one verification context per round
(computed once from the same inputs), then each selected conformance verified
against it. Same values, same order, same first problem by construction; every
conformance still verified every round (stronger than once per closure). It changes
`Buk.Semantics/Projection/ProjectionConformanceVerify.fs` (not in the region table)
and its three callers (`selectSourceFree`, `sourceFreeIdentityAdmission`,
`ProjectionGenericVerify`): one staged entry, the unstaged one deleted.

**Identity tail.** Many tail inputs are bundle-wide and identical in every round and
every closure: the symbolic-owner claims of all bundle declarations, the bundle part
of `aggregateOccupiedIdentities`, `availableDeclarationsByKey`,
`applicationsByType`/`publicApplications`, `fixedArraysByType`/`publicArrays`, the
bundle part of `genericTypeKeys` and `symbolicDependents`, the member-binding prefix
scan and `findDeclaration` scans. They move into the per-admission
`BundleSelectionIndex` (shared through the import-facts role), combined per round
with the selection's private part in today's order (first-wins and last-wins merges
reproduced exactly). The selection-dependent checks (canonical agreement, symbolic
owner conflicts, generative domains, BKI504 closures) are pairwise or set-based; if
pricing shows them material, they run over the round delta against carried maps,
with the first problem reproduced in today's order. The materialization
(`selectedDeclarations` insertion order through the type closure) stays a full
computation per round: its output order is part of the selection.

**Tests.** `ImportFactsTests`, `ImportAdmissionTests`, `Slice=projection` (with the
hostile suites), `t2-1` goldens, new `t3-13.json` (per pinned case: every closure's
compilation, i.e. contract keys in order, conformances, type applications, fixed
arrays, relations, capsules, plus diagnostics; captured at the parent), the corpus.
Local experiment: per round, the staged/hoisted result compared with the parent's
full computation over every corpus closure.

**Pricing plan.** Instrument (uncommitted) per region over the corpus: per-call
context build versus per-conformance work inside verification; each tail region.
Acceptance: corpus wire-closure time falls by at least 200 test-s against the T2.1b
attribution (`test -Filter "Category=Corpus"` + `trx-summary`, parent and task, same
window, `DOTNET_PROCESSOR_COUNT=2`).

## T3.8 rows

Priced with the memo implemented as designed (R27) plus uncommitted instrumentation
and a verify mode that recomputes every hit and compares facts and charges.
Not committed: ruling R34 (plan §5.2, ceiling below a useful minimum). The memo and
its instrumentation are kept as an untracked patch, `.buk/t38/memo-with-price.patch`
(file copy `.buk/t38/MirRelationInference.price.fs`), in this worktree.

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 8.P | Price: point reads, memo-eligible hits over Std; exact per-call comparison | done | Std (`numeric-policy -Strict`, at `ee9571b3` plus the patch): 1,361 inference runs, 858 ms inside inference of a 31.5 s wall; 1,908 point reads, top-level point-read frames 51 ms; 264 memo hits; verify mode 0 mismatches (facts and charges); mirWork 6,983,797 (= parent `.buk/perf/np-parent.json`). 50k scale cold/edit (`scale -Workloads scale -Sizes 50000 -Repeat 1 -OrdinaryBuilds`): 408 runs, 298 ms of a 44 s mir column; 547 point reads, 18 ms; 84 hits | ceiling under 0.2% of either wall |
| 8.1 | Memo keyed by (reader, point, value, target, generation) | skipped-ruling(R34) | 8.P | implemented and exact in the experiment; not committed |
| 8.2 | Replay only while no read of the subtree is in progress | skipped-ruling(R34) | 8.P | the experiment stored each entry's sorted read set (exact; the Phase A "flag" rule was insufficient across readers) |
| 8.3 | Work charges replayed exactly | skipped-ruling(R34) | 8.P (mirWork equal) | |
| 8.I | Identical contracts, divergence outcomes, work charges | done (nothing committed) | no source change on the branch | |
| 8.T1–8.T4 | Tests, golden `t3-8.json`, corpus, borrow matrix | skipped-ruling(R34) | | no change to test |
| 8.M | mirWork parent/head; indicative time | done | parent 6,983,797; head unchanged (no T3.8 commit) | |
| 8.A | Acceptance contribution mirWork ≤ 5.5M with T3.5 | skipped-ruling(R34) | | T3.8 contributes 0 mirWork by construction (R27 Q1) |
| 8.O | Owner of the spec's 12.3% | out-of-scope(charge volume of the summary scheduler's pass structure, PERF-IDENTITY-001) | 8.P | carried as a priced task: contract inference by SCC with dependency recording; INT writes the amendment (R34) |
| 8.K | KILL: any contract difference | done (not triggered) | verify mode 0 mismatches | |

## T3.13 rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 13.0 | Prove or refute: verification/admission outcome independent of later rounds | done (refuted for conformance verification) | Phase A code analysis, counterexamples in the design note | identity checks: pairwise/set-based, exact over delta |
| 13.K1 | KILL: cross-round carry of conformance verification | killed | design note counterexamples (budget, prerequisite chain, `graphValid`, keyed misses) | replacement Q2 |
| 13.P | Price per region over the corpus (verification context vs per-conformance work; tail regions) | open | | |
| 13.1 | Staged verification context per round (R27 Q2) | open | | REPEAT owns `ProjectionConformanceVerify.fs` and the three call lines |
| 13.2 | Bundle-invariant tail inputs in `BundleSelectionIndex` | open | | R27 Q4: functions of the admitted bundle bytes only |
| 13.3 | Delta checks for canonical/symbolic/domain/closure admissions (if priced material) | open | | R27 Q4: each proven by the per-round comparison over every corpus closure, else full check kept (KILL) |
| 13.I | Same selections, conformances, capsules in the same order; identical rejections, first problems, diagnostics; each conformance verified before use; `.bki` import fully verified | open | | |
| 13.T1 | `ImportFactsTests`, `ImportAdmissionTests`, `Slice=projection`, hostile suites | open | | |
| 13.T2 | Goldens `t2-1.json` and new `t3-13.json` | open | | |
| 13.T3 | Corpus; per-round comparison over every corpus closure (local) | open | | |
| 13.A | Corpus wire-closure time −200 test-s (trx-summary parent vs task) | open | | |
| 13.R12 | One route in every verification mode | open | | no policy parameter in the closure |

## Cross-member rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| X.1 | `Slice=architecture`, FactProducerGate, primitive inventory, `PerfParity` | open | | |
| X.2 | `pwsh ./tools/buk.ps1 check` | open | | |
| X.3 | Docs: `compiler/*.md` sections of the two mechanisms, `status/compiler-architecture.json` rows | open | | |
