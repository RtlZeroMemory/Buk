# PERF-IDENTITY-001 member PATH: completion matrix

Member PATH (generation 1) of [PERF-IDENTITY-001](../../../slices/PERF-IDENTITY-001.md):
T4.11(d) (chained-statement pathology remainder) and T4.11(c) (binder `TypeNormalization`
remainder of HIR verification). Branch `slice/perf-identity-001-path`, base `68061041`
(phase 1, R1). Tier C. Review surface: borrow analysis algorithms (first problem, witnesses,
diagnostic equivalence) and binder normalization. Binding texts: the spec's T4.11 rows, plan
§10.1 and §10.5, journal rulings R0-R17 (R11 work replay, R13 measurement, R15 order).

## Design note

### T4.11(d)-1: reaching stores shared across exits (`survivesBoundary`)

Owner: `BorrowForwarding.rejectEscapingStores` → `survivesBoundary target point`, which runs
`MirStoreRecovery.originReaches` once per `graph.Exits` element; each run walks the target's
reaching stores backward from its exit (`BorrowRecovery.storesReachingWithEntries`, memo key
includes the exit point, so nothing is shared): exits × body length per escaping store.

Facts the change rests on (read at `68061041`):
- `MirStoreRecovery.reachingCore` walks edges `(at, next)` backward; what it records at an
  edge depends only on that edge (instruction at `at`, `changedAt at`, `replacedAt at next`),
  and its `visited` set dedups edges. A walk started from several points therefore visits
  exactly the union of the edges the single-start walks visit, and its stores and mutations
  are the union of theirs.
- `originReaches` reads only the stores and mutations (not `unknown`/`exact`). For one exit
  it is `base(exit)` (a store or mutation at `point`) or, for some preserving mutation `m`
  in that walk, the recursion `reaches m []`, which is true only through `point`, a cycle,
  the depth limit (256) or the work limit.

New algorithm (exact by case split, no order dependence):
1. One multi-start walk from all exits (`reachingCore` generalized from one start point to a
   start list; a single start is today's walk unchanged).
2. If its union contains a store or mutation at `point`: true. The old `List.exists` is true
   too: the exit whose walk reaches `point` returns true before any recursion.
3. Else, if its union has no preserving mutation: false. Every old per-exit walk has neither
   a base hit nor a recursion.
4. Else: the old per-exit loop, unchanged (exact by definition; keeps the depth/work-limit
   ceilings, whose outcome depends on discovery order, out of the argument).
In the chained-generic shape the one escaping store (`a[1] = v`) is reached from the return
exit, so case 2 answers with one O(body) walk instead of 2,400.

Types and functions: `MirStoreRecovery.reachingFrom` (start list; `reaching` becomes its
one-start case, no second walker) and `MirStoreRecovery.survivesExits` (the case split; a
small top-level helper for the FactProducerGate ceilings); `BorrowRecovery` gains one
internal entry next to `storesReachingWithEntries` that runs the multi-start walk with the
same `supplemental`, `changedAt` and `callbackReplaces` (uncached: one call per escaping
store). No dense ID, key or work charge changes; `originReaches` charges nothing to mirWork.
`MirRelationInference.survives` (SCC's file) has the same per-exit pattern over a different
reaching function; recorded as an observation, not changed (see Contracts).

### T4.11(d)-2: per-function memo of transient facts

Owner: `BorrowArguments.transientFacts` (per argument of every call `checkCallBoundaries`
checks, and per MutView write): `preorderOnce` over `transientChildren`, which follows
`Snapshots`/`ArgumentTemporaries` through `MirLoadLocal`. Every copy of a cleanup call on
the exit paths (`Note(v250)`, `Close`) re-walks the same temporary chain.

Memo: `ArgumentFactContext` (built once per function per checker) gains a
`Dictionary<LocalId, (Place * ArgumentAuthority) list * bool>`, used only when the walked
root is `MirLoadLocal local`. Exactness:
- For any two `MirLoadLocal t` instances the walks visit the same non-`LoadLocal t` nodes in
  the same pre-order: a `LoadLocal t` node yields no fact (`transientPass` matches only
  `MirPass`) and its one child is the shared map value of `t`, already visited when another
  `LoadLocal t` instance appears inside the chain. So facts, order and duplicates are a
  function of `t` alone, not of the instance (no structural key, no reference identity).
- The only problem write inside the walk is `temporaryValue`'s
  `RecoveryProblem.set (Some "MIR061 cyclic argument sequencing temporary")` (BorrowPlaces,
  BorrowCalls and BorrowAffine write none). The walk records whether it made that write; a
  memo hit replays one `RecoveryProblem.set` with the same message at the same call. n
  writes of one value with no write between them equal one write, so the cell's
  last-writer state (and `set`'s no-op under a recorded `Rule`) is the unmemoized walk's.
  The cyclic-chain report goes through a reporter the memoized walk observes; other
  `lentPlace` callers keep the direct write.
- `index` is applied after the memo (`fact index false true`), so one entry serves every
  argument position.
- Under DS1 (R42: DIAG makes `RecoveryProblem.setRule` the minimum by explicit point key
  and adds `RecoveryProblem.create`): the walk writes only through `RecoveryProblem.set`
  (an invariant problem: no rule, no point); it never calls `setRule`. A hit replays that
  same `set` call with the same message, so whatever ordering DS1 gives `setRule`, the cell
  sees the candidate it would have seen. If DIAG's merge gives `set` a point or rule
  identity, the walk records the identity it wrote and the hit replays that identity, not
  only the message. INT reruns the memo equivalence test after DIAG merges (R42).
If pricing shows other root kinds dominate, the fallback is a reference-keyed memo (exact
by construction: same instance, same walk); no structural key.

INVARIANTS (both parts): first problem, witnesses, diagnostic IDs, positions and order
identical; no work counter changes (neither walk charges work; mirWork must stay
5,925,947); no program changes acceptance; the BND001 relation-budget threshold
(chained-generic 4,000, RELATION-BUDGET-CAPACITY-001) is not moved (relation inputs are
untouched; checked by a run).

### T4.11(c): rule index by interface in `TypeNormalization`

Owner (R3 exception): the rule lookup in `src/Buk.Semantics/Types/TypeNormalization.fs`.
Three scans walk every rule and filter by interface before `matchHead`: `provesIn.candidates`
(declared then imported; the 50k owner under `HirTypes.prerequisitesSatisfied`),
`normalizeAssociatedIn` and the associated-constant `resolve` (imported then declared).
Lever: `State` gains `ImportedByInterface`/`DeclaredByInterface:
Dictionary<InterfaceId, ResizeArray<ConformanceId>>`, appended in `registerRule` when an
id is first registered (the same moment and order as `ImportedRules`/`DeclaredRules`), so
each bucket is the origin list filtered by interface in the same order. A re-registration
that changes a rule's interface (no caller does it today) rebuilds the buckets from the
ordered lists. The scans then visit the same candidates in the same order, so `matchHead`,
`MatchWork`, `provesIn` and `Specialization.provesPrerequisites` work and budget charges are
identical (the skipped rules never reached `matchHead`). A head index (by `rule.Target`'s
head) is a second step only if pricing shows same-interface scans dominate; it would lower
`MatchWork` only where `matchHead` is skipped and needs a proof that a head mismatch never
matches (`SemanticTypeGraph.tryMatchPairs` over `matchShape`); not planned.

### Contracts with other members

Rulings received at GO and after: R26 (`BorrowRecovery.fs`: one new internal function beside
`storesReachingWithEntries` is PATH's), R27 (no new FactProducerGate allowlist entry: the
`MirLoadLocal` dispatch is a total helper), R28 (`survivesExits` is information for SCC; INT
deduplicates), R33 (DIAG owns the one return-choice selection line in `BorrowExports.fs`;
PATH keeps its diff away from it; the memo lives in `BorrowArguments.fs`), R42 (memo replay
under DS1, above).

- None required. FRONT owns the binder; this change stays inside `TypeNormalization.fs`'s
  rule storage and three scan sites (R3 exception "an index helper of its own").
- `BorrowRecovery.fs` is not in the region table: PATH adds one internal function beside
  `storesReachingWithEntries` (no numbering change; MIRID's point/loan numbering is not
  touched). Raised as a QUESTION at Step 0.
- Offered to SCC: `MirStoreRecovery.survivesExits` fits `MirRelationInference.survives`
  (per-exit `originReaches` over `storesAt`) if its reaching function gains a start-list
  form; SCC's call (or integration) whether it is a cost owner.

### Tests

- New `tests/Buk.Tests/PathologyAnalysisTests.fs` (`Slice=mir`, `Category=PathologyAnalysis`,
  affinity rule):
  - multi-start reaching walk = union of single-start walks (stores and mutations as sets),
    300 seeded random graphs plus pinned loop/cycle shapes;
  - `survivesExits` = the per-exit `List.exists originReaches` on the same seeded graphs,
    including preserving-mutation cycles and a depth-limit chain (case 4);
  - transient memo: forged chains (shared children, a repeated `LoadLocal t` inside its own
    chain, a cyclic temporary) give the unmemoized walk's facts in order, and a memo hit
    after an interleaved `RecoveryProblem.set None` / `setRule` leaves the cell as the
    unmemoized walk leaves it (last-writer case).
  - rule index: buckets equal the filtered origin lists after interleaved registrations
    (including a re-registration). The design note's "the three scans' candidates are
    unchanged" was not a test until review r1 F1: the skip is now pinned per target shape
    and under a reconstruction (row C-SKIP); the candidates' equality is the proof in C-IDX
    plus the corpus and full-diagnostics evidence, not a dedicated test.
- Parity golden `tests/fixtures/perf-parity/t4-11d.json`, captured at `68061041`: per case the
  instantiated admission result (diagnostics) and SemanticGeneric borrow conflicts with
  charged work, over the pathology shapes at small counts (chained, chained-generic,
  multi-exit stores of borrow-capable values) and the corpus cases that reach
  `rejectEscapingStores` and SEM125 transient facts.
- Old-versus-new (uncommitted, never committed): both computations side by side with
  `failwith` on any difference over `Category=Corpus` + Borrow/Recovery/Forwarding suites +
  `Category=BorrowMatrixSample`.

### Pricing plan

- Baseline compiler snapshot: the worktree's verified build at `68061041` copied under
  `.buk/perf/base-68061041/` (ignored) before the first `src` edit.
- (d): `scale -Workloads pathology -PathologyGrowth -Repeat 5 -BaselineCompiler <snapshot>`
  one-shot (`BUK_HOST=0`), interleaved, indicative; plus a trace of chained-generic 2,400
  and chained 8,000 at parent and head (owners after the change). Records whether
  chained-generic 4,000 is still refused by BND001.
- (c): first an uncommitted counter of scanned versus same-interface rules at 50k; then
  `scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler
  <snapshot>`, `sf-hir-verify` allocation column (target ≤ 809 MB from 940).
- mirWork: `numeric-policy -Strict` at parent and head (expect 5,925,947 both).

### Risks

- Chained 8,000 ≤ 3 s is out of this member's reach: at `4fdb6740` its owners were binding
  21%, flow verification 21% (VC1) and `MirTransforms.addReclaims` 9%; expect
  `measured-short` with those owners named.
- (c) gains only if the 50k program's rules spread over many interfaces; if most rules share
  one interface the index removes little and the remainder is `matchHead` itself
  (`measured-short`, owner FRONT/INT re-pricing after T4.7 per R15).
- FactProducerGate: new branches in `Borrow*` files must not add catch-all arms or exceed
  the size ceilings; logic goes into small top-level helpers.

## Rows

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| D-PRICE | Price (d) at the parent | done | Thread-time trace (dotnet-trace `dotnet-sampled-thread-time`, one cold one-shot `bukc-host build`, private caches) of chained-generic 2,400 at `68061041`: 23.0 s busy on the command thread; `deriveBoundaryLoans` 78.4% inclusive, `rejectEscapingStores` → `survivesBoundary` 27.4% (of which `reachingCore` 27.3%), `BorrowArguments.transientFacts` 40.2% (via `checkCallBoundaries` 41.6%), `Relations.solve` 1.5% | Both named owners confirmed; the transient share is larger than Sprint 3's 22% |
| D-RCH | Reaching stores computed once and shared across exits | done | Commit `d71c5f05`: `MirStoreRecovery.reachingCore` takes a start list (`reaching`/`reachingThroughMoves` are its one-start case, `reachingFrom` the multi-start one); `MirStoreRecovery.survivesExits` (union walk reaches the store: true; union has no preserving mutation: false; otherwise the per-exit `originReaches` loop unchanged); `BorrowRecovery.storesReachingAnyWithEntries` (R26; the shared `isParameterOf`, `reachingChangedAt` and `entriesSupplemental` are extracted from `reachingVariant`/`storesReachingWithEntries`, not duplicated); `BorrowForwarding.rejectEscapingStores.survivesBoundary` calls it. Head trace of chained-generic 2,400: `survivesBoundary` 1.1% | Corpus run with an uncommitted counter: case "reached" 10,613, "unreached" 136, per-exit fallback 0 |
| D-TRN | Per-function transient-fact memo keeping `RecoveryProblem.set`'s last-writer effect | done | Commit `d71c5f05`: `BorrowArguments.memoizedWalk` (generic, internal), keyed by `loadedLocal` (an exhaustive match over `MirValueKind`, R27: no catch-all, no allowlist entry), `ArgumentFactContext.Transients`/`CyclicReports`, one `reportCyclicTemporary` writer. Head trace: `transientFacts` 0.9% | Corpus run with an uncommitted counter: 8,075 memo hits, 0 cyclic hits |
| D-INV | First problem, witnesses, diagnostic IDs, positions, order identical | done | (1) Old-versus-new, uncommitted: beside each new answer the old one computed and `failwith` on any difference (`survivesBoundary`: the per-exit loop; memo hit: a fresh walk and its report count) over `Category=Corpus|FullyQualifiedName~Borrow|~Recovery|~Forwarding|~MirVerifier|Category=DenseAnalysis|Category=PerfParity` (includes the four borrow-matrix sample shards): 5,924/5,924 passed, no hit (TRX `.buk/test-results/07936b0d7b69405294a57f593a704d84/`). (2) `PathologyParityTests` golden `t4-11d.json` (126 cases: 40 SEM125 and 40 SEM351 fail cases, 40 borrow run cases, chained-generic 300/600, chained 600, three forged generic snapshots incl. the cyclic one; captured at the parent sources) passes at head. (3) Full-diagnostics comparison EV-DIAG | |
| D-WORK | Work counters only drop where work is removed | done | Neither walk charges work. `numeric-policy -Strict` at head `d71c5f05`: mirWork 5,925,947 = base (`.buk/perf/np-head-d71c5f05.json`); `t4-11d` hashes include the SemanticGeneric borrow work and the admission result | No count changes |
| D-ACC | No program changes acceptance | done | Corpus and matrix sample in D-INV and EV-FOCUS; EV-DIAG | |
| D-CYC | Memo equals the unmemoized walk on cyclic cases | done | `PathologyAnalysisTests."a memoized transient walk returns the walk's facts and leaves the problem cell as the walk does"` (300 seeded models: shared temporaries, reused and fresh load instances, loads inside their own chain, cyclic passes, interleaved `set None`, `set Some`, `setRule`); mutant "a hit does not repeat the report" fails it (problem cell `null` vs the cyclic message), applied locally and reverted. `forged/snapshot-0` (cyclic snapshot) in `t4-11d` | R42: the walk writes only `RecoveryProblem.set` (no rule, no point); INT reruns this test after DIAG's DS1 merge |
| D-SPLIT | `survivesExits` equals the per-exit loop in every case | done | `PathologyAnalysisTests."survivesExits answers as the per-exit originReaches loop in each of its cases"` (3,000 seeded graphs with loops, cuts, field stores, preserving and replacing mutations; asserts that "reached", "unreached", and the fallback with both answers each occur), `"... keeps the depth ceiling of a long chain of preserving mutations"`, `"a reaching walk from several points records the union of the one-point walks"` (400 graphs, two selections); mutant "fallback answers true" fails the first | |
| D-TGT | Chained 8,000 ≤ 3 s; chained-generic exponent ≤ 1.2 | measured-short (chained); done (chained-generic, indicative) | `scale -Workloads pathology -PathologyGrowth -Repeat 5 -BaselineCompiler <parent R2R client>` through heavy.ps1, one-shot, loaded shared machine, indicative (`.buk/perf/path-ab2/`): chained-generic 1,000 3.59 → 2.76 s, 2,000 12.84 → 5.06 s, wall exponent 1.84 → 0.88 (sf-mir-instantiate 10.4 → 2.4 s at 2,000); chained 1,000/2,000/4,000/8,000 1.67/2.35/3.88/8.95 → 1.64/2.37/3.70/8.43 s (exponent 0.80 → 0.77); independent unchanged (8,000: 3.07 → 2.98); repeat-4096 1.16 → 1.06 | Chained 8,000 at head, phases (median exclusive): sf-mir-instantiate 2.40 s, sf-mir-primitive 1.65, llvm-emit 1.25, sf-mir-lower 1.04, sf-bind 0.85. Head thread-time trace (13.2 s busy, traced): binding 14.1%, `MirFlowVerification` 21.0% (of which `deriveBoundaryLoans` 12.7%), `MirTransforms.addReclaims` 14.2%, `MirLowering` 6.0%. Owners of the remainder: flow verification (VC1 / MIRQ's per-function families), `addReclaims` (PLANS owner, Sprint 3 T3.x remainder), binding (FRONT/FRONT2), llvm-emit (PERF-PARALLEL-001 T5.4/T5.5). An earlier A/B with a plain (non-R2R) parent build is discarded: its ~1 s JIT start biased every row |
| D-BND | Whether the BND001 threshold moves | done | chained-generic 4,000 and 8,000 still refused with BND001 at head (CMP001 `Relations.solve` input/fact budget, 5/5 each side), reached sooner (4,000: 14.22 → 4.54 s; 8,000: 64.13 → 13.34 s) | Unmoved: relation inputs are unchanged; RELATION-BUDGET-CAPACITY-001 owns it |
| D-KILL | Any fact or diagnostic difference | done | None found; no KILL fired | |
| C-PRICE | Price (c) at 50k | done | Uncommitted counters at the parent sources (`scale -Workloads scale -Sizes 50000 -Repeat 1`): per compile 1,266 prerequisite proofs scan 1,700,238 rules, 531,720 of the proof's interface; `sf-hir-verify` 944 MB (edit) | The interface filter alone removes iteration, not allocation: the allocation is `matchHead` on same-interface rules whose target cannot match |
| C-IDX | Rule index by interface, same candidates in the same order | done | Commit `06c7c1b9`: `TypeNormalization.State.RulesByInterface` (per origin and interface, registration order; rebuilt when a re-registration moves a rule), `interfaceRules`, `interfaceCandidates` at the three scans; `plainShape` + `targetExcludes` (no reconstruction only): a target that is no rule parameter and has a plain shape matches only itself, because source matching pops the target pair first (`matchHead` reverses the pairs; `SemanticTypeGraph.tryMatchPairs` fails a pair with no children and unequal types). `PathologyAnalysisTests."interface buckets list each origin's rules of one interface in registration order"` (100 seeded registration sequences with re-registrations) | |
| C-WORK | `MatchWork` and budget charges identical | done | `MatchWork` is charged only under a reconstruction, where `targetExcludes` is off; `Specialization.provesPrerequisites` charges `List.length matches` (matched rules only), unchanged | |
| C-TGT | `sf-hir-verify` ≤ 809 MB at 50k | measured-short | `scale -Workloads scale -Sizes 50000 -Repeat 5 -SkipRust -SkipBsum -BaselineCompiler <parent R2R client>` (`.buk/perf/c-50k-ab/`): `sf-hir-verify` allocation edit 943.2 (942.6–945.0) → 813.4 MB (812.4–817.6), −13.8%; cold 986.5 → 857.8 MB; against T3.10's 1,349: −39.7%; whole compile 19.1 → 18.7 GB (edit); time unchanged within noise (edit `sf-hir-verify` 984 → 1,001 ms median, ranges overlap) | 4.4 MB short of 809. Remainder owners per Sprint 3's attribution: ownership `verifyBody`, `checkExecution`, `matchConformance`'s per-candidate parameter set; re-priced by INT after FRONT2 (R15) |
| EV-FOCUS | Whole corpus, borrow-matrix sample, borrow/recovery/forwarding/MIR-verifier suites, parity, gates, architecture, binder suites touching normalization | done | At `d71c5f05`'s sources (then uncommitted): `Category=Corpus|FullyQualifiedName~Borrow|~Recovery|~Forwarding|~MirVerifier|Category=DenseAnalysis|Category=PerfParity|Category=PathologyAnalysis|FullyQualifiedName~FactProducerGate|Slice=architecture|FullyQualifiedName~Conformance|~Associated|~Specialization`: 6,372/6,372 passed (TRX `.buk/test-results/a0d95d3f0d8644059377a8d56119bbb2/`) | Includes the four `BorrowMatrixSample` shards, `PathologyParityTests` (t4-11d) and every existing perf-parity golden |
| EV-DIAG | Full-diagnostics comparison against the parent (R59) | done | INT tool of Sprint 3 (`perf-s3/evidence`: `diag-dump.patch`, `run-dump.ps1`, `compare.py`), uncommitted, in a detached worktree at `68061041` (removed after) and in this worktree at `828b5aad`'s sources: corpus 4,784/4,784 and matrix sample 4/4 passed on both sides; corpus 4,756 cases in both, 0 changed, 0 only before, 0 only after; matrix 3,005 in both, 0 changed (report `.buk/diag/compare-base-vs-head.md`, ignored) | Covers T4.11(c) too: binder normalization feeds every case |
| EV-NP | mirWork at parent and head | done | Base 5,925,947 (Sprint 3 gate, brief); head `d71c5f05` 5,925,947 (`numeric-policy -Strict`, compliant, `.buk/perf/np-head-d71c5f05.json`) | |
| EV-ARCH | `Slice=architecture`, FactProducerGate, `PerfParity` | done | In EV-FOCUS | No allowlist entry added (R27) |
| EV-CHECK | `pwsh ./tools/buk.ps1 check` | done | PASS at the READY commit's tree (truth, format -Check, build, architecture gate tests, lock-check, scalars, diff-check) | |
| DOC | `compiler/borrow-solver.md`: the shared exit walk (callee check) and the transient memo (MIR facts) | done | This commit | |
| ORDER | Commit order | done | `06c7c1b9` (T4.11(c)) precedes `d71c5f05` (T4.11(d)) because `PathologyAnalysisTests` (committed with (d)) also pins the (c) buckets | The packet's work order ((d) first) was kept |
| C-SKIP | Review r1 F1: the plain-target skip pinned by tests that fail under its mutants | done | `PathologyAnalysisTests."a rule with a shaped or parameter target still proves a different subject"` (rules targeting a tuple, a callable, a fixed array, a one-member failure set, a rule parameter and a plain type; `provesPrerequisites` and `matchConformance` agree on each, and `plainShape` classifies each) and `"a reconstruction charges the match work of every same-interface rule"` (three plain-target rules, a non-matching subject under `beginReconstruction`: `matchWork` = 3, through the new internal accessor `TypeNormalization.matchWork`). Mutants applied locally and reverted: dropping `plainShape`'s `tryTuple` clause fails the first ("tuple: plain shape"); dropping `targetExcludes`' `Reconstruction.IsNone` guard fails the second. `matchShape` carries a cross-reference: `plainShape` must change with its arms. Selection `Category=PathologyAnalysis|FullyQualifiedName~PathologyParityTests|FullyQualifiedName~FactProducerGate`: 36/36 passed (TRX `.buk/test-results/edfb7c417d9f43269e5dbb38cb698629/`) | |
| C-API | Review r1 F2: no new public surface | done | `TypeNormalization.interfaceRules`, `plainShape` and the new `matchWork` are `internal` (Buk.Semantics exposes internals to Buk.Tests) | |
