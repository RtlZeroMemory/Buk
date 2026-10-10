# PERF-VERIFY-001 member DENSE: completion matrix

Member DENSE of [PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md): T3.7
(dense per-function state in flow, cleanup and relation analyses) and T3.12
(chained-statement pathology in `MirBorrow.deriveBoundaryLoans`). Branch
`slice/perf-verify-001-dense`, base `efbff990`. Tier C; review surface: dense
analyses, first-problem and witness equivalence. Binding: the spec's T3.7 and
T3.12, plan §10.1, §10.4, coordinator rulings R0-R18 (R3, R17 in particular).
mirWork base 6,983,797 (`numeric-policy -Strict`).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Design note (Phase A, before pricing)

### Facts read at `efbff990`

- `MirFlowVerification.verifyFunction` (~554-3623). State: `MirFlowState`
  (`Incoming: Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>`,
  `Outgoing: Dictionary<BlockId * BlockId, ...>`, `Queue<BlockId>`, `Reached`),
  per visit `MirBlockState` of persistent sets. `mergeIncoming` (~364-391)
  intersects the triple and compares it structurally; it enqueues on every change
  even when the block is already queued (FIFO with duplicates). Main loop
  ~3582-3586 (`simulate true false`), MIR055 edge scan over `outgoing` in
  insertion order ~3588-3597, the second pass `simulate false true` over reached
  blocks in `function'.Blocks` order ~3599-3603, unreached blocks with all locals
  assigned ~3607-3609. Problems: `setProblem` first-writer-wins unless a rule is
  set; the loop stops at the first problem.
- Work: a visit charges `checkWork` through `verifyValue`'s substitution
  (`MirMaterialization.substituteWithCatalog`, one charge per popped type and per
  resolved read) and `invalidConcreteInterfaceTarget`. So every visit, including a
  duplicate queue entry and the second pass, can charge work. The visit sequence
  therefore fixes both the first problem (R7) and the work counters (spec
  invariant "identical work counters").
- `MirValueVerification.verifyValue` reads the flow state only by
  `assigned.Contains` (~473) and `caseFacts.Contains` (~2503).
- `MirCleanupVerification` (~171-205, drain ~581): `incoming` keyed by BlockId,
  `knownStack <> stack` structural list comparison at every join, `Set.union` of
  cleaned locals, FIFO with duplicates; no work charges.
- `Relations.solve`: per-loan `Set<PointId>` live/reserved/active built from
  `reachable` (BFS charging 1 per dequeue, `HashSet` then `Set.ofSeq`),
  `Set.intersect`/`Set.difference`; charges `livePoints.Count` and
  `coexistence.Count`; `coexistence |> Set.iter` in ascending PointId order decides
  `placeOverlapsAt` order and error order. `orderedLoans` is already an array
  (Sprint 1).
- T3.12 owners (integration-record trace, chained 8,000): `BorrowRecovery.valueCompletions`
  (~525) scans every `graph.Exits` entry and its predecessor list for each point
  without flow successors: one scan per terminal point, so the panic exits of a
  chained checked-add body give O(N^2) (66.6% inclusive). `BorrowForwarding.propagateCarriers`
  (~616) is a round-robin while-changed loop over four full sweeps; carrier order
  (ResizeArray append) feeds LoanId allocation and diagnostics. `BorrowAffine.affineScope`
  `settle` (~320) runs `reachableAfter [storePoint]` (full forward DFS) for every
  single-store initializer with a local leaf, even when no store of the leaf can
  follow it: O(N^2) for a chain.

### Dense-state toolkit (one copy, reused by T3.7 and T3.12)

New file `src/Buk.Mir/DenseAnalysis.fs` (first in `Buk.Mir.fsproj`, before
`MirDisjointness.fs`; row in `status/compiler-architecture.json`), module
`DenseAnalysis`, no dependency beyond the BCL:
- `DenseIndex<'K>`: keys array plus `Dictionary<'K, int>`, built from a sequence
  in a caller-given order (ascending key order where the consumer iterated an F#
  `Set`, so ascending bit order equals the old iteration order).
- `DenseBits`: `uint64[]` bitset with `Contains`, `Add`, `Remove`, `IntersectWith`
  (returns changed), `UnionWith`, `SetEquals`, `Count`, ascending iteration, copy.
- `Interner<'T>`: per-analysis `Dictionary<'T, int>` plus values array
  (structural equality, hashed once per distinct value).
- `IntQueue`: ring buffer of ints; FIFO with duplicates (exact replay of today's
  `Queue<BlockId>` sequence), with an optional in-queue bitset used only where
  dedup is proven order-neutral or no-op (see W1).
- Publishing: results leave an analysis as today's immutable values (`Set`, `Map`,
  lists) built once at the end, never per step.
FactProducerGate: only small top-level helpers; the toolkit has no IR matches.

### T3.7 plan, in order (each step exact; old-vs-new comparison before commit)

1. Relations (`Relations.solve`): live/reserved/active as `DenseBits` over a
   `DenseIndex<PointId>` in ascending PointId order; `reachable` keeps its BFS and
   charges, returns bits; intersections/differences on bits; `Count` charges
   unchanged; iteration ascending (same `placeOverlapsAt` and error order).
   `pairs` publishes the same sorted lists.
2. Cleanup (`MirCleanupVerification`): blocks by dense position; cleanup stacks
   hash-consed (`Interner` of the stack list per function: equal stacks get one
   id, joins compare ints); cleaned locals as bits; skip a dequeued duplicate whose
   incoming did not change since its last visit (no work charges and no external
   effect in this analysis, so the skip is exact).
3. Flow (`MirFlowVerification`): blocks by dense position (array instead of
   `Map<BlockId, MirBlock>` and the two dictionaries); `Incoming` as arrays of
   (assigned bits, available bits, interned fact set); join = bit intersections
   with a changed flag (no tuple structural compare); MIR043's `storageOwner`
   filter becomes a precomputed owner mask (bit AND, compare); facts interned per
   function (`Interner<MirValue * CaseId>`), fact sets as `DenseBits`; iteration
   over facts that the old code did in `Set` order is done in the old structural
   order explicitly (sort the interned members by the old comparer on the rare
   iterating paths: `resolvedByCopyOnlyCase`, `validAggregateRetirement`).
   `verifyValue` receives `LocalId -> bool` and `MirValue * CaseId -> bool`
   (QUESTION Q3). The per-visit `MirBlockState` keeps persistent sets only where a
   priced allocation share does not justify the rewrite (decided by pricing).
   Outgoing keeps insertion order (MIR055 edge choice) in a dense list of
   (source, target) slots in first-insertion order.
4. Worklist W1: the visit sequence stays exactly today's FIFO with duplicates. A
   dequeued entry is skipped only when it is a provable no-op: the block's incoming
   version is unchanged since its last visit, that visit set no problem, charged no
   work and changed no shared counter (substitution, normalization, crossing).
   Then the repeat is a function of unchanged inputs with only warm caches, so it
   charges nothing and changes nothing. Real in-queue dedup (a different visit
   order) is not adopted: it changes which state a later duplicate sees, hence first
   problems and charges (QUESTION Q1). Priced first; dropped if the no-op share is
   small.
5. The second pass and the unreached-block pass stay (they charge work and decide
   problems); they reuse the dense state.

### T3.12 plan (after T3.7's toolkit; exact, identical facts and charges)

1. `valueCompletions`: precomputed per graph, once, an exits-by-predecessor index
   (for each exit in `graph.Exits` order, for each distinct predecessor, append the
   exit), so a terminal point reads its list by index: same list, same order,
   duplicates of `Exits` kept (QUESTION Q2 on where the index lives).
2. `affineScope.settle`: prune with a precomputed order. Tarjan SCCs of the point
   successor graph once per scope; a store point q can be reached from p only if
   `topo(scc q) >= topo(scc p)`; candidates outside that are dropped before any
   DFS, and the DFS runs only when a candidate remains (exact: pruning removes only
   unreachable candidates; the remaining DFS is unchanged). Same for the second
   `reachableAfter changes` call (skipped when `changes` is empty, as today).
3. Carrier propagation (`propagateCarriers`, `invokedCaptureStores`,
   `collectLoans`/`issueCallbackStoredViews`): first re-price after steps 1-2 (the
   trace shares overlap: `invokedCaptureStores` itself calls `valueCompletions`).
   A worklist with an in-queue bitset replaces the round-robin only if it keeps the
   exact carrier append order (LoanId allocation and diagnostics); otherwise the
   remaining cost is cut inside a sweep (hoisted round-invariant sources, a
   `HashSet` beside the carrier `ResizeArray` for `recordCarrier`'s `Contains`) and
   the order-changing worklist is recorded `killed` with its counterexample.
4. Generic chained shape: add `chained-generic` to the pathology generator of
   `tools/compile-scale.ps1` (`Get-StatementsProgram`/`New-PathologyPrograms`
   region only): generic `Run[T](s: T)` with `use r = Res {...}`, `var a: [i32; 4]`,
   N chained `let`s, every 100th calling a panicking interface method, a
   `defer { Note(v); }` every 250, a scoped closure at the end (final review
   ADV-1 F1's probe), with a self-test shape check like the other two.

### Tests

- Old-versus-new comparison (local experiment, never committed): both analyses
  side by side over every corpus function's MIR at every phase (flow results,
  first problems, rules, witnesses, per-function work count and shared counters;
  cleanup results; `Relations.solve` full result and telemetry;
  `deriveBoundaryLoans` program and charges). All equal before commit.
- Pinned: `DenseAnalysisTests` (new file, `Slice=mir`, `Category=Unit`; affinity
  rule) for the toolkit; a pinned comparison of 100 corpus functions (results,
  first problems, witnesses, work) as committed goldens
  `tests/fixtures/perf-parity/t3-7.json`, captured at the parent; regressions for
  each exactness edge: duplicate-queue visit with changed state (order), MIR055
  edge choice with two offending edges, facts iteration order, Relations error sort,
  `valueCompletions` with duplicate exits and shared predecessors, settle with a
  reachable later store through a loop (same SCC).
- Suites: `MirVerifierTests`, `BorrowRelationTests` (100,000-local affine chain and
  ring), `MirBorrowTests`, `BorrowStructureTests`, `BorrowDiagnosticTests`,
  `FactProducerGateTests`, `PerfParity`, `Slice=architecture`; the whole corpus;
  `Category=BorrowMatrixSample`; dogfood builds.

### Pricing plan (after GO)

- Build, grants. Uncommitted instrumentation, reverted before commits: per phase
  counts of flow visits, duplicate entries, no-op repeats, joins, second-pass
  visits; per-analysis time and allocation (`GC.GetAllocatedBytesForCurrentThread`
  deltas) for flow simulate vs joins, cleanup, Relations, deriveBoundaryLoans
  sub-analyses; on the corpus, bsum and the 50k scale program (one-shot,
  `BUK_HOST=0`).
- Deltas per task commit: mirWork (`numeric-policy -Strict`, must be 6,983,797);
  50k `scale -Workloads scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust`
  allocation and time A/B (indicative); pathology `-PathologyGrowth` 1,000-8,000
  for chained, independent, chained-generic.

### Risks

- K1 / R7: first-problem order. Mitigation: the visit sequence is never changed;
  every skipped visit is a proven no-op; explicit canonical iteration where a Set
  order was observable.
- Work invariant vs the spec's "in-queue bitset": resolved by W1 (Q1).
- After VC1 (POLICY) Production verifies only SemanticGeneric, so T3.7's
  Production share shrinks; its value stays in Paranoid/Shadow (tests, S3) and in
  the SemanticGeneric pass, which also runs `deriveBoundaryLoans` (T3.12's
  pathology is measured on this branch with all phases, and on the combined tree
  by the integration).
- Region edges: `verifyValue` parameters (POLICY's file), the graph index
  (`MirFacts.fs`/`BorrowModel.fs`, unlisted): QUESTIONs Q2, Q3.

## Tasks

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T3.7-PRICE | Price first (probe + allocation trace) | done | Uncommitted `DenseProbe` instrumentation (scratch `probe.py`) at `fa90dc7a`, 50k scale program (`generate-scale.ps1 -Lines 50000 -Seed 1`), cold one-shot `bukc-host build` (`BUK_HOST=0`, private cache), 79.5 s, 43.0 GB: flow verification all phases 21.6 GB / 18.2 s (SemanticGeneric 6.3 GB, Instantiated 5.5, Specialized 5.5, Primitive 2.8, CodegenReady 1.45), of which `deriveBoundaryLoans` 12.7 GB / 8.5 s, first pass 3.3 GB / 1.3 s, second pass 2.5 GB / 0.8 s, merges 0.46 GB / 0.06 s (523,115 merges); cleanup 0.94 GB / 0.28 s; `Relations.solve` 1.0 GB / 0.6 s; flow visits 530,091, repeat visits 54, provable no-op repeats 54. Allocation-tick trace (`dotnet-trace --clrevents gc+jit+loader --clreventlevel verbose`, scratch `allocanalyze`): `MirFacts.createGraph` 6.07 GB inclusive (14%; 3.40 GB under `MirRelationInference`, 2.72 GB under `deriveBoundaryLoans`; `Map.ofList` path copying 2.3 GB, `groupBy` 0.96 GB); flow first/second pass allocation is mostly verification work (`verifyValue`, `checkTerminator`), not state sets | QUESTION to the coordinator; ruling R46 |
| T3.7-TK | One dense-state toolkit, reused by T3.12 | done | `src/Buk.Mir/DenseAnalysis.fs`: `componentIndex` (T3.12 affine pruning), `DenseIndex`/`DenseSet` (Relations, `6eb1c505`), `DenseMap` (function graph point tables, `a8093a05`). `DenseAnalysisTests."dense sets answer as the F# sets they replace, in ascending order"` (200 random universes: members, counts, membership of every probe, intersect, except, except-keys, add) | No in-queue worklist: W1 not adopted (T3.7-WL) |
| T3.7-REL | `Relations.fs` live sets dense | done | `6eb1c505`: reachability, loan live/reserved/active, reachable-from and coexistence sets are `DenseSet` bitsets over the points in ascending order; same BFS and charges; counts by population; ascending iteration keeps `placeOverlapsAt`, claim fixpoint and `pairs` order. Old-vs-new: parent `solve` beside the new one on every call, comparing loan states, witnesses, errors, telemetry and the BND001 outcome (uncommitted), corpus + borrow suites + `NativeCollectionTests` + `Category=BorrowMatrixSample` 5,289/5,289, no difference (TRX `.buk/test-results/e43e71eef7ff4516a5d56c00cf387915/`) | |
| T3.7-GRAPH | (R46) `MirFunctionGraph`'s five point Maps as one PointId-indexed table | done | `a8093a05`: `Entries`, `Terminators`, `Predecessors`, `FlowSuccessors`, `FlowPredecessors` (and the derived `BorrowStoreGraph.Environments`) are `DenseMap`s built in one pass (`DenseMap.ofSeq`/`group PointId.value size`). Old-vs-new: the parent Maps built beside them in `createGraph`, compared by contents and order, by lookup at every position and through `map` (uncommitted), corpus + borrow suites + `Category=BorrowMatrixSample` + `DenseAnalysisTests` + relation-inference tests 5,219/5,219, no difference (TRX `.buk/test-results/42d60e01e836436fb85657d78e15ff2a/`). **Transformation rule (for INT, R46)**: on a value of these fields, `Map.tryFind`/`find`/`containsKey`/`toSeq`/`toList`/`keys`/`map` become `DenseMap.<same>`, the indexer stays, and a `Map<PointId, X>` annotation of such a value becomes `DenseMap<PointId, X>`; a builder of an extended graph (PLANS' `MirFacts.withPlannedPoints`) builds the tables with `DenseMap.ofSeq PointId.value size pairs` (last value of a key wins, as `Map.ofList`) or `DenseMap.group PointId.value size pairs` (per key, values in input order, as `List.groupBy >> Map.ofList >> Map.map (List.map snd)`), where `size` is the largest PointId value plus one; `DenseMap` has no equality | R46 |
| T3.7-DUP | (R46) Duplicate graph build per relation-inference body | done | `e0794e66`: the two `MirRelationInference` passes that walk a body's partial retention flows each built the graph twice (every `functionStructures ()` is a fresh cache); each now builds it once, where the first walk built it, and hands it to both walks. No `MirAdmission` change. `RelationInference|BorrowRelationTests|MirBorrowTests|Contract` 298/298 | Sharing one structures cache between relation inference and verification would need `MirAdmission` plumbing: not done |
| T3.7-CLN | Cleanup stacks hash-consed, joins compare ints, dense blocks | measured-short | Cleanup verification is 0.94 GB / 0.28 s at 50k (all five phases; about one fifth in Production after VC1); not rewritten (R46) | Owner of the remaining cost: none material |
| T3.7-FLOW | Flow: dense blocks, local bitsets, interned facts, dense joins | measured-short | Flow passes 5.8 GB / 2.1 s and merges 0.46 GB / 0.06 s at 50k, all phases; their allocation is mostly `verifyValue`/`checkTerminator` verification work, so state densification saves at most about 1.5 GB and 0.5 s (about one fifth in Production after VC1) for a rewrite of the 3,000-line `verifyFunction`; not done (R46). Q3 (`verifyValue` membership functions) therefore not needed | The flow share left belongs to VC1 (POLICY: later phases unverified in Production) |
| T3.7-WL | Worklist with in-queue bitset | measured-short | W1 (skip provable no-op repeat visits): 54 of 530,091 visits at 50k; not adopted (R46). Real in-queue dedup is excluded by R25 | |
| T3.7-2P | Second full pass on dense state | skipped-ruling | Flow state not densified (T3.7-FLOW, R46); the second pass is unchanged | |
| T3.7-INV | Identical results, first problems, witnesses, work counters, diagnostics | done | T3.7-REL and T3.7-GRAPH old-vs-new comparisons; T3.7-PIN; mirWork 6,983,797 at `e0794e66` (`.buk/perf/np-r46.json`) | |
| T3.7-R7 | Order-sensitive choices: queue/block order first problem, MIR055 edge choice, `Relations` error sort | done | Flow and its MIR055 edge scan unchanged; Relations iterates its dense sets in ascending point order (the old Set order) and sorts errors as before; covered by the full-solution comparison and the 100 seeded relation inputs of T3.7-PIN | |
| T3.7-CMP | Old-vs-new comparison over every corpus function's MIR (local experiment), all equal | done | T3.7-REL (5,289/5,289) and T3.7-GRAPH (5,219/5,219) | |
| T3.7-PIN | Pinned test of 100 functions (results, first problems, witnesses, work) | done | `6665d76d`: `DenseParityTests."pinned borrow cases decide and charge as at the parent commit"` (`Category=PerfParity`, golden `tests/fixtures/perf-parity/t3-7.json`, 200 entries): 100 borrow corpus cases (50 `fail/borrow*`, 50 `run/borrow*`; Instantiated result as diagnostics, SemanticGeneric borrow conflicts and their charged work) and 100 seeded relation inputs (whole solution incl. loan states and work telemetry). Captured with `fa90dc7a`'s sources; passes there twice and on `6665d76d`; the mutation "relation live charge + 1" fails it (`relations/2`). **Verified at the true parent** by the early reviewer (dense-r1 F2): `t3-7.json` passes unchanged at `efbff990` (test and golden copied into a base worktree), so it equals the parent. Fix round (F3): the test iterates the golden's own keys (paths pinned; adding a corpus case changes no pick), the capture selection takes only files with a `// corpus:` header, and the header states the integration re-capture rule (the hash covers charged work and diagnostic text, so another member's decided change may require INT to re-capture under a recorded delta) | |
| T3.7-MVT | `MirVerifierTests` | done | In EV-FOCUS (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| T3.7-GATE | FactProducerGate ceilings; ratchet in the same change | done | FactProducerGate in EV-FOCUS; allowlist entries renamed with R43 (`transientPass`, `transientChildren`, counts unchanged); `affineScope` back under the ceiling (`6793b888`) | |
| T3.7-ACC | 50k allocation <= 20 GB, 50k private edit (host) <= 25 s: indicative one-shot deltas reported | done (indicative) | Scratch `ab50k.ps1`, 50k scale program cold one-shot (`BUK_HOST=0`, private caches), base = `efbff990` build snapshot, candidate `e0794e66`, 3 interleaved rounds, loaded machine: allocation 41.89 / 41.90 / 41.90 GB -> 37.81 / 37.81 / 37.81 GB (-4.08 GB, -9.7%); time 80.0 / 76.1 / 76.7 s -> 67.4 / 69.0 / 71.6 s (median 76.7 -> 69.0 s) | Gate rows are measured on the combined tree after landing; the rest of the gap is VC1's (later phases) and `deriveBoundaryLoans`' (T3.12-ALLOC) |
| T3.7-WORK | mirWork unchanged | done | 6,983,797 at `9e2bc310` (`np-r43.json`) and `e0794e66` (`np-r46.json`) | |
| T3.7-KILL | First-problem difference without explicit canonical choice: keep old structure for that analysis | done | No first-problem difference in any comparison (T3.7-REL, T3.7-GRAPH, T3.7-PIN); no KILL fired | |
| T3.12-VC | `valueCompletions` computed once per point, indexed reads | done | Commit `4fdb6740`: `MirFunctionGraph.ExitsByPredecessor` (lazy, built once from `createGraph`'s exits and predecessors: for each exit occurrence in `Exits` order, every distinct predecessor gains that exit); `BorrowRecovery.valueCompletions` reads it for a point without flow successors. `DenseAnalysisTests."precomputed exits equal the exit scan of every point, duplicates included"` (a lowered loop/checked-arithmetic body and a forged duplicate panic block). Fix round (dense-r1 F4, `d06c32df`): `DenseAnalysisTests."value completions keep the exit scan order of a point without flow successors"` pins the order the use sites iterate (`MirFacts.exitsByPredecessor`, now internal, on a forged graph where two distinct exits share a terminator point, exits `[b; b; a]`: `valueCompletions` returns the scan order, duplicates included); it fails under the reviewer's surviving mutant M1 (`List.rev` on the exits at `BorrowRecovery.fs:533`), applied locally and reverted, never committed. In well-formed MIR a terminator point precedes only its own block's exit, so the order is observable only on such a forged shape | R25 Q2. Final suites: EV-FOCUS |
| T3.12-FWD | `propagateCarriers`/`invokedCaptureStores` worklist with in-queue bitset | measured-short | Re-priced after steps 1-2: chained 8,000 trace (1,517 samples) `deriveBoundaryLoans` 5.7% inclusive; 50k `propagateCarriers` 0.55 GB / 0.17 s (probe). Not changed: its carrier append order feeds LoanIds and diagnostics, and its share is no longer a pathology owner | |
| T3.12-RCH | (found by pricing) `storeChangedAt` computed once per graph point | done | Commit `0ed8a3d6` (ruling R36): `BorrowStoreGraph.PointChanges` keeps, per point, the unknown-captures flag and the changed-root set; `storeChangedAt` reads it. Pricing: trace of chained-generic 1200 at `4fdb6740` (3,842 busy samples): 53% inclusive in `deriveBoundaryLoans` -> `BorrowForwarding.rejectEscapingStores` -> `storesReachingWithEntries` -> `MirStoreRecovery.reachingCore` -> `storeChangedAt` -> `containsCallableCall` (the per-visit re-walk of the point's values). Old-versus-new: uncommitted recompute-and-compare on every memo hit over corpus + borrow suites + `DenseAnalysisTests` + `Category=BorrowMatrixSample`: 5,217/5,217 passed, no difference (TRX `.buk/test-results/08ce9565bf1e43d585ceeaa75fc896b2/`). No work is charged in `storeChangedAt`; mirWork 6,983,797 | |
| T3.12-AFF | `affineScope` (`settle`, `stale`, `reachableAfter`) by precomputed order | done | Commit `4fdb6740`: `settle` keeps only stores of the leaf whose component index (`DenseAnalysis.componentIndex`, Tarjan, completion order: an edge never raises the index) is at most the initializer store's, and walks only when one remains; the walk itself is unchanged. `DenseAnalysisTests."an affine initializer is dropped exactly when a later store of its leaf reaches a load"` (stale, earlier-store and loop shapes) passes with the parent `BorrowAffine.fs` and with this commit; the mutation `candidateIndex < pointIndex` (excluding the store's own component) fails it (loop shape). `"component order bounds reachability and equates exactly the mutually reachable nodes"` (300 random graphs vs brute force), `"component order of a 100,000-node chain and ring needs no recursion"` | `stale (issue) locals` (~528) is a different function, unchanged |
| T3.12-INV | Identical borrow facts, results, first problems, diagnostics, work counters | done | T3.12-CMP comparisons; `DenseParityTests` (T3.7-PIN: SemanticGeneric borrow conflicts and charged work of 100 borrow corpus cases); mirWork 6,983,797 at `0ed8a3d6`, `9e2bc310`, `e0794e66` | |
| T3.12-CMP | Old-vs-new `deriveBoundaryLoans` over every corpus function (local experiment) | done for steps 1-2 | Uncommitted assertions (old scan / old filter computed beside the new one, `failwith` on any difference) over `Category=Corpus` + `BorrowRelationTests` + `MirBorrowTests` + `MirVerifierTests` + `BorrowStructureTests` + `BorrowDiagnosticTests`: 5,209/5,209 passed, no assertion hit (TRX `.buk/test-results/44d774b7a731458da098fafe1100cdaf/`); `Category=BorrowMatrixSample` 4/4 passed, no hit (TRX `.buk/test-results/4b81d6778b334c62b21619acbeb95081/`) | Step 3 (forwarding) not implemented: `measured-short`, see T3.12-FWD |
| T3.12-SUITE | Borrow suites, borrow-matrix sample, 100,000-local affine regressions | done | In EV-FOCUS (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| T3.12-SHAPE | Chained generic shape (`use`, defers, panicking interface calls) added to the pathology generator | done | Commit `4fdb6740`: `Get-ChainedGenericProgram` (shape `chained-generic`, ADV-1 F1's probe: generic `Run[T](s: T) requires T: Step`, `use r = Res {...}`, `var a: [i32; 4]`, every 100th step `s.Next(...)` whose implementation can panic, `defer { Note(v); }` every 250th, a scoped closure at the end; exit 42), self-test shape check. 600 statements build and exit 42 | compile-scale self-test (harness-test) PASS after `c55ff95a`; pathology run T3.12-ACC |
| T3.12-ACC | Chained 8,000 <= 3 s, independent 8,000 <= 3 s, exponent <= 1.2 per phase in all three shapes (indicative, one-shot) | measured-short | `scale -Workloads pathology -PathologyGrowth -Repeat 1` at `6665d76d` (run `.buk/perf/pathology-t312/results.json`; one-shot client, loaded machine, indicative; the run ended "settled identity changed" because a docs commit landed during it, the samples are complete): repeat-4096 1.20 s; chained 1,000/2,000/4,000/8,000 2.12/3.10/5.43/12.35 s (wall exponent 0.84; phases: sf-mir-primitive 1.34 (2.9 s at 8,000), import-parse 1.35 (97 ms), sf-parse 1.25 (58 ms), llvm-emit 1.10, every other phase <= 1.03); independent 1.26/1.60/2.38/3.75 s (wall 0.53; phases <= 1.06 except import-parse 1.36 (58 ms)); chained-generic 1,000/2,000 5.04/18.69 s (wall exponent 1.89, **computed by hand from these two counts**, log(18693/5035)/log 2, because the tool's growth-fit loop then covered only chained and independent (review dense-r1 F1); the tool's fit over the same samples, recomputed with the fixed `Get-PathologyGrowthFits`: wall 1.89, sf-mir-primitive 2.56 (7.96 s), sf-mir-instantiate 1.94 (6.20 s), sf-mir-specialize 2.23 (2.03 s), sf-mir-codegen-ready 1.49, llvm-emit 1.18; the per-phase exponents first written here, 1.35 and 1.62, were wrong), 4,000 and 8,000 refused with BND001 "relation solving exceeds the admitted input/fact budget" (an admission ceiling of `Relations.solve`: points, edges, input facts or retained point-times-loan facts; reported as CMP001 exit 2), where the parent crashed with a stack overflow at 2,400 (R43). Chained-generic 2,400 trace at `9e2bc310` (2,669 samples): `deriveBoundaryLoans` 55% inclusive, of which `BorrowForwarding.rejectEscapingStores` -> `survivesBoundary` 28% (for every exit, `MirStoreRecovery.originReaches` walks the reaching stores of the target back from that exit: exits times body length; 2,400 checked-add panic exits) and `BorrowArguments.transientFacts` 22% via `BorrowExports.checkCallBoundaries` (every cleanup call that the exit paths repeat, `Note(v250)` and the like, re-walks its argument's temporary chain). Not changed here: each needs an algorithmic change (reaching stores shared across exits; a per-function memo of transient facts, which must also preserve `RecoveryProblem.set`'s last-writer effect for cyclic temporaries) beyond R43's grant and this sprint's scope. Chained 8,000 remaining owners (trace at `4fdb6740`): binding 21%, flow verification 21% (VC1, POLICY), `MirTransforms.addReclaims` 9% (PLANS) Fix-round rerun with the tool's fit (F1): `scale -Workloads pathology -PathologyGrowth -Repeat 1` at `d06c32df` (`BUK_HOST=0`, one-shot, shared machine, indicative; run `.buk/perf/pathology-t312-r2/results.json`, summary.txt): repeat-4096 1.38 s; chained 2.38/3.70/5.48/12.45 s (wall exponent 0.77; sf-parse 1.38 (73 ms), sf-mir-primitive 1.34 (2.74 s), import-parse 1.14); independent 1.38/1.83/2.89/4.09 s (wall 0.54; import-parse 1.37 (55 ms), every other phase <= 1.04); chained-generic 1,000/2,000 6.08/20.52 s, **tool fit** wall 1.75, sf-mir-primitive 2.57 (8.32 s), sf-mir-instantiate 1.79 (6.92 s), sf-mir-specialize 1.78 (2.08 s), sf-mir-codegen-ready 1.20, llvm-emit 1.14, others <= 0.70; 4,000 (90.6 s) and 8,000 (40.2 s) refused with BND001 again (recorded by the tool as outcome `crash`: `infrastructure: CMP001 ... BND001 relation solving exceeds the admitted input/fact budget`), so the fit covers the two ok counts only | Gate measured quiet after landing. F6 (carried, not DENSE's code): BND001 reaches the user as CMP001 exit 2 because no `src` owner maps `Relations.solve`'s budget refusal to a structured capacity diagnostic; the classification predates this sprint and is the capacity-diagnostic owner's; the case became reachable only because R43 removed the stack overflow at >= 2,400. INT writes the bug-slice stub |
| T3.12-KILL | Any fact or diagnostic difference: keep the old structure for that analysis | done | No difference in any comparison (T3.12-CMP, T3.7-GRAPH, R43); no KILL fired | |
| R43 | `BorrowArguments.transientFacts` (`nested@164`) on an explicit stack, identical results, order and work | done | Commit `9e2bc310`. Fix round (dense-r1 F4, `d06c32df`): the walk is `BorrowArguments.preorderOnce` (generic, internal); `DenseAnalysisTests."transient walk visits in the recursive pre-order"` compares it with a recursive reference on a pinned graph (shared, repeated children, back edge) and 300 seeded graphs; it fails under the reviewer's surviving mutant M4 (children pushed without `List.rev`), applied locally and reverted, never committed. Diagnosis: CLI `bukc-host emit mir` of a generic body with 3,000 chained `let`s and one `s.Next(v2999)` call exits 0xC0000005 (a stack overflow the antivirus hook `bdhkm64` turns into an access violation, so no managed message); a cdb dump at the first-chance overflow, read with `dotnet-dump clrstack` on the command thread: thousands of `BorrowArguments.nested@164` frames under `MirFlowVerification.verifyFunction` -> `verifyBoundaryLoansWithReuse`, from `MirAdmission.instantiateWithWork`. Threshold at the parent (CLI, `emit mir`): 1,500 passes, 1,800 and 2,200 overflow. Fix: pre-order walk on a `Stack` (children pushed reversed, visited marked on pop), so facts and order equal the recursive walk; no work is charged there. Old-vs-new: uncommitted assertion (recursive walk beside the new one, `failwith` on any difference) over `Category=Corpus` + BorrowRelation/MirBorrow/MirVerifier/BorrowStructure/BorrowDiagnostic tests + `Category=BorrowMatrixSample`: 5,213/5,213 passed, no hit (TRX `.buk/test-results/9254ed8e14b242949f58fc0a19054a08/`). Regression `DenseAnalysisTests."transient argument facts of a long temporary chain run on the command stack"` (3,000 statements, instantiation on a `Program.CommandStackBytes` thread): with the parent `BorrowArguments.fs` the test host crashes ("Test host process crashed" on this test); with the fix DenseAnalysisTests 5/5. CLI after the fix: generic 3,000 builds and exits 42 (9.9 s); chained-generic 2,400 builds and exits 42 (83.2 s, loaded machine). mirWork 6,983,797 at `9e2bc310` (`.buk/perf/np-r43.json`) | R43 |
| T3.12-GATE | FactProducerGate size ceiling for `BorrowAffine.affineScope` (exceeded since `4fdb6740`) | done | Commit `6793b888`: the walk and component test move to top-level `reachablePointsAfter` and `mayFollow` (component index still forced only when a candidate is filtered); `FactProducerGate|DenseAnalysisTests|BorrowRelationTests` 162/162 | found at R43 |

## Member evidence

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| EV-FOCUS | Focused suites (above) | done | One run at `5b8d254b` (tree identical in `src`/`tests` to the READY commit): `Category=Corpus`, `Category=BorrowMatrixSample`, `Slice=architecture`, `Category=PerfParity`, FactProducerGate, CompilerPrimitiveInventoryTests, MirVerifierTests, BorrowRelationTests (100,000-local affine regressions included), MirBorrowTests, BorrowStructureTests, BorrowDiagnosticTests, DenseAnalysisTests, NativeCollectionTests, relation-inference tests, HirVerifierTests: 5,662/5,662 passed (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| EV-ARCH | `Slice=architecture`, FactProducerGate, primitive inventory, `PerfParity` | done | In EV-FOCUS (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| EV-COR | Whole corpus (fact producers) | done | `Category=Corpus` in EV-FOCUS (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| EV-BMS | `Category=BorrowMatrixSample` | done | In EV-FOCUS (TRX `.buk/test-results/04a41edaa6014ea0ac0096a2b0a4f8c6/`) | |
| EV-DOG | Dogfood builds | done | `grants -Manifest dogfood/bsum/buk.toml`, `dogfood/Rift/buk.toml`, `dogfood/Weave/buk.toml` (each builds the program, `bukc build --locked`): PASS, at `5b8d254b` | |
| EV-NP | mirWork per task commit | done | 6,983,797 at `4fdb6740`, `0ed8a3d6`, `9e2bc310` (`np-r43.json`), `e0794e66` (`np-r46.json`) | |
| EV-FIX | Early-review fix round (dense-r1 F1-F6) | done | F1 `b6a5ae6b` (`Get-PathologyGrowthFits` fits every shape the cells carry; the self-test asserts one fit per generated shape and none over a refused count; the same assertion run against the old two-shape loop fails "pathology growth fits cover 'chained,independent', not every generated shape"); F2-F5 `d06c32df` (T3.7-PIN, R43, T3.12-VC, T3.12-CMP rows; `DenseMap.find` kept and commented as the R46 rule's target; `[<AllowNullLiteral>]` removed from `DenseIndex`, unused); F6 carried (T3.12-ACC). Focused run at `d06c32df`'s sources: `Category=DenseAnalysis|Category=PerfParity|BorrowRelationTests|MirBorrowTests|FactProducerGate|Slice=architecture` 540/540 (DenseAnalysisTests 8, DenseParityTests 1, BorrowRelationTests 129, MirBorrowTests 53, FactProducerGate 28; TRX `.buk/test-results/d2da9796ee7c4286b26921e9d4e51a74/`); mutants M1+M4 applied: `Category=DenseAnalysis|Category=PerfParity` 140/142, exactly the two new order tests failed; reverted: DenseAnalysis 8/8. `harness-test` PASS (includes the compile-scale self-test). The `src` change is a behavior-preserving extraction (`preorderOnce`) and a visibility change, so the corpus, borrow-matrix and mirWork evidence of EV-FOCUS/EV-NP stands | |
| EV-CHECK | `pwsh ./tools/buk.ps1 check` | done | PASS at the fix-round tree (`d06c32df` plus this matrix); PASS at the READY commit; `harness-test` PASS (compile-scale self-test after the fixture-list fix) | |

## Questions and rulings

| Id | Question | Recommendation | Ruling |
| --- | --- | --- | --- |
| Q1 | Spec "worklist with an in-queue bitset" vs "identical work counters/first problems": a flow visit charges work and duplicate entries see newer states | W1: keep the exact FIFO-with-duplicates sequence; skip only proven no-op repeats; true dedup not adopted for flow; exact skip in cleanup | approved, R25 |
| Q2 | Where the `valueCompletions` exits-by-predecessor index lives (`MirFacts.MirFunctionGraph` or `BorrowModel.BorrowStoreGraph`, both unlisted in the region table) | a lazy field on `MirFunctionGraph`, computed in `MirFacts.createGraph` beside `Predecessors` | approved, R25 |
| Q3 | `MirValueVerification.verifyValue` takes `assigned: Set<LocalId>` and `caseFacts: Set<MirValue * CaseId>` (only `.Contains`); POLICY's file | DENSE changes the two parameter types to membership functions and their two reads, nothing else | approved, R25 |
| Q4 | Order: T3.12 step 1 (`valueCompletions` index) needs no toolkit | do it first (largest pathology share, independent of T3.7) | approved, R25 |
