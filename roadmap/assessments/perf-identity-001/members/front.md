# PERF-IDENTITY-001 member FRONT: completion matrix

Member FRONT (generation 1) of the Sprint 4 integration wave: T4.7 phase 1, which
covers (a) the cross-body fact inventory and explicit nodes and (b) the overlay
interner (plan §10.5 T4.7 split; rulings R3, R14, R23, R25, R34).
- Branch `slice/perf-identity-001-front`, base `68061041`.
- Tier C. Review surface: binder query families and replay exactness (R4, after M3).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Rulings received

- GO with design accepted. R43 (Q1): Closure{TypeId} names → SYNTAX (ID1); Take-disposition and derived-constraint order → SYNTAX under ID1b; on this branch listed as owner-SYNTAX differences. R44 (Q2): global round loop kept as one HeaderBodyScc node. R45 (Q3): discard speculative overlays; enumerate every output change (corpus, Std, dogfood); STOP and QUESTION on any acceptance or single-error diagnostic change. R46 (Q4, Q5) accepted. R47 (Q6): local stand-in with SYMBOLS' FunctionKeys spelling; INT swaps it. R48 (Q7) accepted. R49: ImportLayer contract.

- R67: dense IDs in canonical commit order. Bodies commit in canonical order (file path, then offset). Each product records its full ordered touch sequence. Structural shapes are key references, not dependencies. Tests: an ID-shifted re-commit oracle and a fresh-versus-replay case. Sprint 5 binds isolated bodies with provisional IDs through the same commit. R43–R50, R55–R57, R60 and R63 are recorded in the journal.

## Matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| F-a1 | Inventory every cross-body function fact: producer, consumers, today's order | done (reading) | §Design 2 (code reading at `68061041`) | The fact edit scripts (F-a3) give it executed evidence |
| F-a2 | Explicit nodes: Headers, HeaderBodyScc, DeclarationLayer, Body, DefaultWitnesses, Conformances, plus the fact nodes, behind unchanged entry points (R14) | implemented-unverified (F1) | Run on the F1 tree: `Slice=semantics or Category=BinderNodes` 1339/1341, 2 skipped (R63). `Slice=architecture or Category=BinderNodes or Category=PerfParity` 619/621. `Category=Corpus` 4784/4796; all 12 failures are infrastructure, CMP001 1455 paging file or LLVM out of memory on the shared machine; 4 reruns passed and the others are still to rerun. `CompileHostTests` 15/18 with OutOfMemoryException and broken pipe; still to rerun | `Binding/BinderNodes.fs`: HeaderBodyScc (`headerFailures`), Body and its commit, ordinaryBodies, DefaultWitnesses, Conformances, ApplicationClosure plus applicationLocals, RecursiveStorage, and the function-fact nodes in one `functionFacts`. Headers and DeclarationConformances stay as the `bindModuleCore` prefix and Publish as its suffix (R46) |
| F-a3 | One edit script per fact, written now as a test of today's behavior | done (partial) | `Category=Corpus&DisplayName~binder-facts` 12/12 | Pairs `tests/corpus/check/binder-facts/*` (before) and `fail/binder-facts/*` (after): execution (SEM230 in the caller and the caller's caller), panic exits and effects (SEM309), bare-fails (SEM127 at the caller), a constant value (SEM391), an instance (SEM415). Still open: Take (SEM174), entry failure, default-noop, conformance added; import shadowing is AUDIT's script |
| F-a4 | Delete the replaced sequencing inside `bindModuleCore` | implemented-unverified (F1) | | The sequencing is moved, not duplicated: the rounds loop, body loop, witnesses, drains, RS2 walk and fact solvers left `Binding.fs` |
| F-b1 | Stable key for every shared entry a body creates; allocation without a key fails closed | open | | Stage F2 |
| F-b2 | Layered stores: a frozen layer plus a body overlay; body binding writes only its overlay | implemented-unverified (F3a: frames, journaled stores) | 7035/7035 broad run (see F-b5) | `Types/LayerTable.fs`: `LayerScope` frames plus `LayerMap`/`LayerSet`/`LayerList`, with an undo journal while a speculative frame is open. Layered: every `SemanticTypeCatalog` store; the `TypeNormalization` rules (R48: PATH's bucket index must join the journal at INT); function-application drafts, headers, interfaces and growth; type-application index and template index; application definitions and templates; conformance declarations (drafts, results, defaults, bindings); boundary contracts; constants (values, failed, prepared, conformance values, associated results); the type-syntax alias cache; signature and extern results; and the DC.State origins, growth set, generative origins, cleanup lists, finite-scalar functions and synthetic types. Unjournaled stores are keyed by identities that are never reused, because a discarded frame does not rewind the cursor. Body frames that record touches come in F3b |
| F-b3 | Merge: dense IDs in sorted stable-key order; products translated; additions registered | open | | Stage F3 |
| F-b4 | Body-local ordinals for locals and cleanups | open | | Stage F3 |
| F-b5 | Speculative bare-`fails` binds run in a discarded overlay, so no orphans remain | done (F3a) | `Category=Corpus|Slice=architecture|Category=PerfParity|Slice=semantics|Slice=projection|Category=BinderNodes` 7035/7035 through heavy.ps1 (TRX `.buk/test-results/ae98e067…`). The existing PerfParity goldens pass unchanged, so no parity-pinned `.bki` or object changes. Still owed for R45: a full-diagnostics and `.bki` comparison over Std and dogfood. Focused run 2699/2699, covering `Category=BinderNodes`, `FailureSet`, `TryMarker` and every `fail/` corpus case; both regressions (§6.1, §6.2) now pass | `BinderNodes.headerFailures` runs each inference bind in `Layers.Speculate`. The cursor is not rewound, so identity numbering stays as today; only the published orphans disappear (R45, R63) |
| F-b6 | Function-application draft order preserved (R34) | open | | Commit order equals today's request order (Q3) |
| F-i1 | Identical outputs, except the renumbering classes owned by SYMBOLS, DIAG, FP1 and ID1 | open | | Needs a full-diagnostics comparison against the parent and a classified `PerfParity` delta |
| F-i2 | Meta re-entrancy stays expressible: a node demands another while binding | open | | Constants and associated constants use nested overlays |
| F-i3 | mirWork unchanged at the parent and at the head (R11) | open | | `numeric-policy -Strict` |
| F-t1 | Body-order independence: binding bodies in reverse order gives an identical BoundModule fingerprint | open | | The strongest oracle of overlay isolation |
| F-t2 | Regressions for the pre-existing leaks (§Design 6), failing at the parent | done (red at base) | `BinderNodeTests` at `68061041`: the generic bare-fails template test fails with SEM129 (control passes); the closure-environment test finds 3 environments for 1 closure. The dangling TypeApplications probe passes, so the hypothesis is not reproduced | Both carry Skip until F3 (R63). Stub GENERIC-FAILS-HEADER-ORDER-001 |
| F-p1 | Pricing: overlay additions per body, merge and rewrite cost, `sf-bind` A/B | open | | §Design 8 |
| F-k1 | KILL watch: a binder state that cannot be keyed, or a replay that is not exact after two approaches | open | | Fallback: the module as compute unit |
| F-d1 | Phase-2 design note (product, dependencies, rebase, replay, unsupported shapes, query interface) | done (draft) | §Design 9 | Refined at READY |
| F-e1 | READY evidence: whole corpus, projection/`.bki`, binder suites, `Slice=architecture`, PerfParity (classified), mirWork, `check` | open | | |

## Design note

### 1. Where the binder stands at `68061041`

`Binding.bindModuleCore` (Binding.fs 39-2255) binds one package tree in a single
2,200-line imperative function. It uses one `SemanticContext` cursor (`currentContext`,
then `declarationState.Context`) and about 20 shared mutable stores in
`DeclarationCompletion.State`, `SemanticTypeCatalog`, `TypeNormalization`,
`FunctionApplications`, `DeclarationIndex` and `TypeDefinitions`. Body binding:
- forks the cursor into `BodyState` for locals and cleanups;
- allocates everything else on the shared cursor through `synchronize` (BB 410), which merges by high-water mark;
- writes to the shared stores through the `DeclarationCompletion` demands.

Helper inventories, from code reading (both forwarded to the coordinator):
- §1–§5: the shared stores, the ID allocation sites, fork/merge and the rewriters;
- Tasks A–D: the facts, body-to-body reads, ID-ordered outputs and orphans.

No pass rewrites every ID in a `BoundFunction`. `rewriteCapturedLocals` rewrites only
locals and cleanups, and full rewriting exists only in MIR materialization.
`SemanticIdentity` maps declaration records, and `ProjectionRehydration` is the closest
model for translating from stable keys to dense IDs.

### 2. Fact inventory (F-a1)

Each fact becomes one node with its own inputs, product and cutoff. In phase 1 every node
is computed on every request, in today's order.

| Fact | Producer (today) | Consumers | Solver today | Node |
| --- | --- | --- | --- | --- |
| Bare-`fails` failure set (header) | `BodyBinding.inferFailureMembers`, rounds at Binding 1413-1478 | every later body, completion, summaries; SEM413 | global round-robin over all inferred bodies, ≤ 64 rounds, header order | `HeaderBodyScc` (Q2) |
| Module constant values | `resolveConstant` → `bindInitializer` (Binding 1323), cached in `ConstantBinding.Values` | bodies, types (array lengths), projection | demand-driven scheduler (DC 193-243) | `Constant(key)`, demanded re-entrantly, all resolved before freeze |
| Associated constants | resolved lazily from bodies, `AssociatedResults` (CB 373; error range of the first requester) | bodies | first-wins cache | overlay entry keyed (conformance key, type key, name); first-wins by commit order |
| Panic/trap exits, Infallible | `FunctionSummaries.solveExits` FS 778 | pattern calls FS 1759, SEM309, slot ceilings, published NoPanic/NoTrap/Infallible | optimistic worklist over reverse dependents (`dependencies` FS 139) | `Exits(package)`, per-function product |
| Effects, Pure, NoAlloc, Blocking | `solveEffects` FS 794 | `validateEffects` (SEM137, SEM310, SEM191, SEM168, SEM227), `validateNoAllocCeilings` (SEM309), published contract | queue plus boolean worklists | `Effects(package)` |
| Cleanup safety | `createCleanup` FS 214 | `validateEffects` FS 1127-1147 | derived from Infallible | part of `Effects` |
| Take-failure dispositions | `analyzeTake` FS 1402 → `OwnershipObligations.resolveTakeFailureDispositions` | `finalizeFunction` (SEM174, published), `finalizeInterfaces`, generative dispositions | worklist over (callee, index) | `Take(package)` |
| Generative dispositions | `validateGenerativeDispositions` FS 1783 | SEM309 | reads Take | part of `Take` |
| Pattern call checks | BB 4082, 3511 → `validatePatternCalls` | caller diagnostic when the target may panic | after Exits | part of `Exits` |
| Execution / RuntimeHost | `ExecutionBinding.finalize` → `Execution.inferSummaries` (SCC condensation) | SEM229/319/310/233/230 in callers, CAN fixes, SEM231; published execution | SCC worklist, run twice | `Execution(package)` |
| Generic body dependencies | `completeFunctionApplicationDependencies` (DC 7334) over `BoundFlow.executionDependencies` | growth and constraint errors, SEM415 at the template | growing queue (Binding 1651-1675), canonical request order (R34) | `ApplicationClosure(package)` |
| Interface call dependencies | `completeInterfaceCallDependencies` (DC 7298) | ExecutionCalls for Execution | once per concrete function | part of `ApplicationClosure` |
| Entry failure | `EntryFailureBinding.prepare` (Binding 1607) | generated functions; HIR, MIR, Codegen | after the second fulfill | `EntryFailure(package)` |
| RS1-RS3 after bodies | Binding 1704-1763 (Box constructions, await holds, suspension holds) | SEM150; filters SEM170 cancellation edges | one walk | `RecursiveStorage(package)` |
| Opaque implementer | body → `selectOpaqueImplementer` (DeclarationContracts 158) | SEM186, published OpaqueInterfaces | owner body only | Body product field |
| Interface method contracts | `finalizeInterfaces` FS 1340 | SEM233/SEM319, published interface | after Take | part of `Take` |
| Lock order | `Concurrency.analyze` (Binding 2235) | SEM305 in the caller | worklist | `LockOrder(package)` |
| Per-body facts (CAN fixes, closure authority, inference facts, unsafe operations) | BB per body | published only (explanations) | append in body order | Body product fields |

Diagnostics of a fact node are attributed to that node, never to the `Body` product.
In phase 2, `Body(g)` is reused while `Execution` recomputes and reports `g`'s SEM230.

### 3. Node graph (phase 1: serial, inside the binder; F-a2)

Each node is a top-level function with a typed input record and an immutable product, in
a new `Binding/BinderNodes.fs` (fsproj and architecture JSON in the same commit). The
size ceilings of FactProducerGate are respected through small helpers.
`bindModuleCore` becomes the demand of `Publish`, which demands the rest:

0. `ImportLayer`: DRIVER's frozen import environment (R23). Its input is `BindingImports` plus the frontier `SemanticContext`. FRONT reads it and never mutates it (contract §7).
1. `Headers(package)`: registration through EL1 reconciliation, interfaces and signatures (Binding 93-668). The product is partitioned per member module, with a fingerprint per module. Phase 2 splits it into true per-module nodes (Q5): registration is package-wide over one tree today.
2. `DeclarationConformances(package)`: completion of conformance and derive equations, associated types, interface and conformance constants, and the first `fulfillConformances` (Binding 716-1402).
3. `HeaderBodyScc`: bare-`fails` inference. Every speculative bind runs in an overlay that is discarded (F-b5). The product is the final failure set of each function plus the header rewrite.
4. `DeclarationLayer(package)`: freezes the layered stores (§4) and records the frontier of each ID domain.
5. `Body(declaration key)`: binds one ordinary body against the layer plus its overlay, and returns a `BodyProduct` (§9.1). In phase 1 it covers binding only (Q4): HIR lowering and verification stay whole-program behind `lowerHir` (R14).
6. `Merge(package)`: commits the products in canonical body order (header order = source order) and assigns dense IDs.
7. `DefaultWitnesses(package)`: keyed by (conformance key, method). IDs are assigned after the merge in key order.
8. `Conformances(package)`: the second `fulfillConformances` plus `checkConformanceContracts`.
9. `EntryFailure`, `ApplicationClosure`, `RecursiveStorage`, `Exits`, `Effects`, `Take`, `Execution`, `LockOrder` (§2).
10. `Publish(package)`: assembles the BoundModule.

`ConsumerBinding.bind`/`lowerHir` and the source-free entry keep their signatures and
results (R14).

### 4. Overlay interner (F-b1–F-b4)

- **Keys (F-b1).** Each entry a body can create gets an `OverlayKey`: a structured value
  with a total order, never a counter or offset.
  - Structural types: the existing `stableTypeKey`.
  - Function application: template function key plus argument type keys.
  - Interface application: interface key, method and arguments.
  - Closure, defer thunk and environment type: the ID1 key (SYNTAX) plus a role (`/thunk`, `/env`, `/env/param/<name>`).
  - Generative domain: body key, `domain.<n>`.
  - Collection cleanup: target type key, `cleanup`.
  - Default-noop conformance: `conformanceKey` (exists, but is not registered today).
  - Finite-scalar member: owner type key plus member.
  - Opaque/erased boundary draft: function key plus role and ordinal.
  - Constant initializer without a cache key: body key plus site ordinal.
  - Locals and cleanups: body key plus ordinal.

  Allocation inside an overlay without a key fails closed (`invalidOp "BND..."`).
- **Layering (F-b2).** One generic `LayerTable<'K,'V>` (new `Types/LayerTable.fs`) has a
  frozen base, an optional overlay, reads that fall through, and writes that go to the
  current overlay. The stores of the helper's §1 table become layer tables:
  - catalog applications, callables, tuples, failure sets, arrays, constant arguments, constructors, foreign types, parameters and borrow types;
  - DeclarationIndex applications and templates; `TypeDefinitions` application state;
  - function-application drafts, headers and interfaces;
  - extern completions; boundary contracts; default conformances; finite-scalar and collection-cleanup lists; synthetic types and templates; generative origins;
  - first-wins origins; growth ledger; associated constants.

  `TypeNormalization` rules are layered with PATH's index (§7). `DeclarationCompletion.State`
  gets `mutable Overlay: BodyOverlay option`. A nested demand (constant initializer, Meta)
  pushes a child overlay that folds into its parent on success and is discarded on failure.
- **Provisional IDs.** Overlay allocations come from a provisional cursor in a reserved
  range (for example ≥ 2^30). The cursor is distinct per domain, so a provisional ID is
  never mistaken for a committed one. The shared cursor is not advanced while a body
  binds, which removes `synchronize`'s high-water merge for bodies.
- **Merge (F-b3).** The merge proceeds in three steps:
  1. Collect the keyed additions of all products and deduplicate them by key.
  2. Within each ID domain, assign dense IDs from the layer frontier in sorted key order (plan §4.3).
  3. Translate every product and every overlay entry (provisional → dense), then insert the entries into the base.

  Worklist order is separate from ID order: function-application drafts and requested
  type applications are appended in commit order (bodies in header order, demand order
  within a body), which is today's canonical request order (R34, F-b6). First-wins
  diagnostics and origins go to the first body in commit order, as today.
- **Translator.** A new `Binding/BoundRewrite.fs` holds one total ID rewriter over
  `BoundFunction` and the bound expression and statement trees (47 expression cases),
  plus the catalog value types, reusing the `SemanticIdentity` record maps. Replay
  (phase 2) uses the same translator: one route.

### 5. Outputs on this branch (R8; F-i1)

Renumbering moves the dense IDs that bodies add. Where each difference comes from, and
who owns it:
- private symbols: SYMBOLS;
- first failing function and the `Relations` sort: DIAG;
- MIR dumps and fingerprints: FP1, re-captured by INT;
- `Closure{TypeId}` environment names (ClosureBinding 100), which reach `.bki` keys through ProjectionSourceIndex 613/624: ID1, which needs SYNTAX (Q1).

Two new leaks reach `.bki` bytes and have no owner yet (Q1):
- Take-failure dispositions are ordered by `Set.toList` over IDs (FS 1297, 1338 → ProjectionEncoding 792);
- derived conformance constraints are ordered by `Seq.sort` with TypeId first (CompilerDerivation 658 → ProjectionEncoding 1928).

Everything else must stay identical. Evidence: a full-diagnostics comparison against the
parent and a `PerfParity` delta classified by kind.

### 6. Pre-existing defects found (F-t2; confirm with tests before fixing)

1. Bare-`fails` rounds leak orphan state: environment types, applications of a dropped closure template, drafts, generative origins and failure sets.
   - Orphan failure sets reach `BoundModule.Types` and `StableTypeKeys`, not the `.bki`.
   - Environment types reach keys through C.1.
   - Overlays remove the orphans by construction (Q3).
2. A stale applied header for a generic bare-`fails` template: `appliedHeader` takes the template's failure type at its first request (DC 4427, 5115).
3. Normalization diagnostics first raised inside a speculative round may be swallowed. This is unverified.

### 7. Contracts with other members

- **DRIVER (R23, R25).** The binder takes an immutable `ImportLayer = { Imports: BindingImports; Frontier: SemanticContext }` and continues allocation from `Frontier` deterministically.
  - The import catalogs (`SemanticTypeCatalog.create importedTypes…`, imported rules) are built per bind today. Phase 1 keeps that.
  - `LayerTable` is N-level (import → declaration → body), so DRIVER can supply them prebuilt and frozen later without a schema change.
  - Phase-2 nodes are typed `QueryKey`s on a caller-supplied `QueryExecutor` (§9.6).
- **SYNTAX.** One accessor yields the ID1 key of a closure or defer during binding; the overlay keys use it. The environment type name at ClosureBinding 100 must derive from it (Q1). On this branch, until INT merges SYNTAX, the overlay key uses a body key plus ordinal of its own; it is reconciled at integration, not kept as a second scheme.
- **SYMBOLS.** Every function a body creates gets an overlay key (§4). Proposal: one spelling in `StableIdentity`, which the `MirFunction` stable key reads (Q6).
- **PATH.** `TypeNormalization.registerRule` gets PATH's per-interface index; FRONT layers the same table. Proposal: FRONT layers it through the index API after PATH's helper exists, and INT reconciles (Q7).
- **DIAG (R16, R34).** FRONT leaves the SEM080/SEM385 lines alone and preserves draft order (F-b6).
- **AUDIT.** FRONT2 converts the edit scripts into comparator scripts. FRONT's scripts are compile-and-compare tests over its own fixtures.

### 8. Tests and pricing plan

- **`tests/Buk.Tests/BinderFactTests.fs`** (Slice=semantics, Category=BinderFacts; affinity rule). One today's-behavior script per fact, each a pair of before and after programs compiled clean:
  1. private `f` gains `await`: `g()` gets SEM230 or becomes async;
  2. `f` gains a panic: the caller's NoPanic changes and its pattern call reports;
  3. `f` allocates: the noalloc caller gets SEM309;
  4. bare-`fails` `f` gains a member: the caller's conversion or catch diagnostic changes;
  5. a constant value changes: the array length or type changes;
  6. a generic body change consumed by an instance: SEM415 or a growth diagnostic;
  7. a Take disposition changes: SEM174;
  8. an entry failure type changes;
  9. a declaration shadows an import;
  10. a default-noop witness is added or removed;
  11. a conformance is added: interface selection changes.
- **`tests/Buk.Tests/BinderOverlayTests.fs`** (Slice=semantics, Category=BinderOverlay):
  - body-order independence (F-t1), through an internal test permutation of the `Body` demand order; this permutes scheduling and is not an alternate route;
  - fail-closed on a keyless allocation;
  - no orphans after bare-`fails` inference;
  - the regressions for §6.
- **Suites.** Whole corpus, projection/`.bki`, binder and semantic suites, `Slice=architecture`, PerfParity, borrow-matrix sample (none expected; run if MIR inputs move).
- **Pricing.** After GO, uncommitted instrumentation is reverted before any commit:
  - overlay additions per body and the dedup ratio at bsum and 50k;
  - rewriter and merge time as a share of `sf-bind` at 50k (budget ≤ 5%);
  - `sf-bind` A/B on the one-shot CLI, N ≥ 5, interleaved, indicative;
  - the allocation column of `scale`;
  - mirWork from `numeric-policy -Strict` at the parent and at the head (F-i3).

### 9. Phase-2 design (FRONT2; R14, R25)

1. **`BodyProduct`** = `{ Key; ContentKey; Function; Thunks; Additions; Requests; Facts; Diagnostics; Observed; Work; Replayable }`:
   - `ContentKey` = declaration key, body text hash and parser identity.
   - `Function` and `Thunks` are in layer IDs plus provisional IDs.
   - `Additions` are keyed overlay entries.
   - `Requests` are the ordered requests for type and function applications (R34).
   - `Facts` are the module-state slices, pattern checks, suspension holds and cancellation edges.
   - `Diagnostics` are body-relative.
   - `Work` is the captured trace (R11).
2. **Dependency recording.** The layer read API records each read the body makes:
   - name lookups, positive (resolved declaration key) and negative (scope, name, absent);
   - member lookups (type key, name → result key);
   - imports;
   - conformance lookups (interface key, target key → conformance key or none) and candidate-bucket membership (fingerprint of the interface's rule bucket);
   - constants (key → value hash);
   - callee headers (function key → header fingerprint, including the failure type);
   - selected generic bodies (template key → body fingerprint).

   Execution, effects, exits and Take are fact nodes and are never body dependencies.
3. **Ranges.** Products store ranges relative to the declaration's start (file plus offset). Retrieval rebases them through SYNTAX's T4.2 rebase function, so a product survives an edit to another body of the same file.
4. **Replay.** Replay is exactly the merge of §4:
   - register the additions in sorted key order, deduplicating against the snapshot;
   - translate provisional IDs to snapshot IDs; rebase ranges;
   - replay the work trace (`QueryExecutor.ReplayWork`);
   - append requests, facts and diagnostics in commit order.

   A fresh product and a reused product go through the same commit.
5. **Unsupported shapes.** `Replayable = false` covers a body that made a re-entrant Meta demand, an allocation of a kind that cannot be keyed, or a growth-ledger crossing. Such a body recomputes through the same `Body` node and increments `bodies-bound` (R10, one counter).
6. **Query interface (R25).** The typed keys on the driver's executor are:
   - `Headers:<pkg>/<module>`, `HeaderBodyScc:<pkg>`, `DeclarationLayer:<pkg>`, `Body:<pkg>/<decl key>`;
   - `Facts:<pkg>/<fact>`, `Bound:<pkg>`, whose product equals today's `BoundModule`.

   Fingerprints use `StructuralFingerprint` over keyed (dense-free) product views. The module is the retained cache unit (its bodies' products together); the body is the compute and dependency unit.

### 10. Risks and KILL watch

- **Size.** About 20 stores are layered and the translator covers the full bound tree. This is the critical path. The work is staged so that each stage lands green:
  - F1 nodes: identical outputs;
  - F2 keys: identical outputs plus the fail-closed check;
  - F3 overlays and the merge: renumbering, classified;
  - F4 the order-independence oracle.
- **KILL candidates** (report at once if confirmed):
  - `TypeSyntax.Resolved` (a TextRange-keyed alias cache);
  - `ExpressionInferenceFacts` read during binding (BB 4830 scans the module-wide list; it must become body-local);
  - lazy `completeNominal` or `publishFiniteScalarMembers` from bodies (a declaration-layer write after freeze, which must move before freeze or become keyed);
  - `TypeNormalization` rules added from bodies (`ensureDefaultNoopConformance`).
- **Soundness.** Per-SCC bare-`fails` rounds could accept a program that SEM413 rejects today (a chain of more than 64 inferred functions declared callee-last). Phase 1 therefore keeps today's global round loop as one node (Q2).
