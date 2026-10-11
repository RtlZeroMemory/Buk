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
    (including a re-registration), and the three scans' candidates are unchanged.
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
| D-PRICE | Price (d) at the parent: pathology growth, traces of chained-generic 2,400 and chained 8,000 | open | | Phase A done; runs after GO |
| D-RCH | Reaching stores computed once and shared across exits | open | | Design above |
| D-TRN | Per-function transient-fact memo keeping `RecoveryProblem.set`'s last-writer effect | open | | Design above |
| D-INV | First problem, witnesses, diagnostic IDs, positions, order identical | open | | t4-11d golden, old-vs-new, full-diagnostics comparison |
| D-WORK | Work counters only drop where work is removed (state new counts) | open | | Neither walk charges work; expect mirWork 5,925,947 |
| D-ACC | No program changes acceptance | open | | Corpus, matrix sample, full-diagnostics comparison |
| D-CYC | Memo equals the unmemoized walk on cyclic cases | open | | PathologyAnalysisTests |
| D-TGT | Chained 8,000 ≤ 3 s; chained-generic exponent ≤ 1.2 (indicative, one-shot, Repeat 5, interleaved) | open | | |
| D-BND | Whether the BND001 refusal threshold (chained-generic 4,000) moves | open | | RELATION-BUDGET-CAPACITY-001 owns the refusal |
| D-KILL | Any fact or diagnostic difference: stop, keep the safe part, report | open | | |
| C-PRICE | Price (c) at 50k: scanned versus same-interface rules, allocation | open | | |
| C-IDX | Rule index by interface, same candidates in the same order | open | | |
| C-WORK | `MatchWork` and budget charges identical (or lower only where work is removed) | open | | Interface index: identical by construction |
| C-TGT | `sf-hir-verify` ≤ 809 MB at 50k, or `measured-short` | open | | |
| EV-CORPUS | Whole corpus | open | | |
| EV-MATRIX | Borrow-matrix sample | open | | |
| EV-SUITES | Borrow, MIR verifier, recovery, forwarding suites | open | | |
| EV-DIAG | Full-diagnostics comparison against the parent (R59) | open | | INT tool of Sprint 3 (`perf-s3/evidence`) |
| EV-NP | mirWork at parent and head | open | | |
| EV-ARCH | `Slice=architecture`, FactProducerGate, `PerfParity` | open | | |
| EV-CHECK | `pwsh ./tools/buk.ps1 check` | open | | |
| DOC | `compiler/borrow-solver.md` (forwarding, argument facts) sentences for the shared walk and the memo | open | | |
