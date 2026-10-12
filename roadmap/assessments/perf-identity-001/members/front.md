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

- R83 (review r1): F1 read touches at the read APIs and fail-closed claims (BND003) with a corpus-wide oracle; F2 approved as a defect fix with listing (R34 amended: speculative rounds contribute nothing to the canonical request order); F3 one rollback mechanism; F4 total rewriter; F5 ledger group and wording; F6 seams and KILL-candidate dispositions.

- R67: dense IDs in canonical commit order. Bodies commit in canonical order (file path, then offset). Each product records its full ordered touch sequence. Structural shapes are key references, not dependencies. Tests: an ID-shifted re-commit oracle and a fresh-versus-replay case. Sprint 5 binds isolated bodies with provisional IDs through the same commit. R43–R50, R55–R57, R60 and R63 are recorded in the journal.

## Matrix

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| F-a1 | Inventory every cross-body function fact: producer, consumers, today's order | done (reading) | §Design 2 (code reading at `68061041`) | The fact edit scripts (F-a3) give it executed evidence |
| F-a2 | Explicit nodes: Headers, HeaderBodyScc, DeclarationLayer, Body, DefaultWitnesses, Conformances, plus the fact nodes, behind unchanged entry points (R14) | done | At `b381a2b8`: `Category=Corpus|Slice=architecture|Category=PerfParity|Slice=semantics|Slice=projection|Category=BinderNodes` 7045/7045 through heavy.ps1 (TRX `.buk/test-results/b208b36b…`); `CompileHostTests` 18/18 (TRX `a03da856…`; the F1 OutOfMemory failures were infrastructure) | `Binding/BinderNodes.fs`; `DeclarationLayer` is the frontier freeze in `ordinaryBodies` after `HeaderBodyScc`. Headers and DeclarationConformances stay the `bindModuleCore` prefix, Publish its suffix (R46). Entry points unchanged (R14); the internal `bindPackageModuleObserving` is the test seam of the commit oracle |
| F-a3 | One edit script per fact, written now as a test of today's behavior | done | `Category=Corpus&DisplayName~binder-facts` 20/20 at `688552fb` | Ten pairs, `check/` or `run/` before and `fail/` after: execution (SEM230 in the caller and in the caller's caller), panic exits and effects (SEM309), bare-fails (SEM127 at the caller), a constant value (SEM391), an instance (SEM415), Take dispositions (a bare-`fails` callee gains a failure: SEM174 at the unchanged generic caller), entry failure (the failure type loses its cleanup: SEM138 at Main; before runs, exit 1), default-noop witnesses (the slot payload becomes `must_drop`: SEM144), conformance added (SEM095 before, admitted after). Import shadowing is AUDIT's script |
| F-a4 | Delete the replaced sequencing inside `bindModuleCore` | done | 7045/7045 above | The sequencing moved into the nodes, not duplicated: the rounds loop, body loop, witnesses, drains, RS2 walk and fact solvers left `Binding.fs` |
| F-b1 | Stable key for every shared entry a body creates; allocation without a key fails closed | done (F2) | Fail-closed check active over `Category=Corpus|Slice=projection|Category=PerfParity|Slice=architecture` 5695/5695 at the F2 tree (no BND002); `Slice=semantics` 1341/1341 | `OverlayKey`: `ShapeKey` (content, `stableTypeKey`), `DerivedKey(role, subjects)`, `OwnedKey role` (ordinal within the body). `LayerScope.EndBody` throws BND002 for any identity the frame allocated (locals and cleanups excepted) that no created entry claims. The first discovery run found two unkeyed sites (body constant initializers, default-noop admission); both keyed |
| F-b2 | Layered stores: a frozen layer plus a body overlay; body binding writes only its overlay | done (body frames); carried (import bottom layer) | 7035/7035 broad run (see F-b5) **Final combined disposition:** Layered body writes, rollback, translation and replay pass the final BodyReplay/BodyReuse and fact-script oracles. The separate whole-closure import bottom layer is not implemented; DRIVER C4/FRONT2 I1 carry it under R114 ([integration record](../integration-record.md#17-final-integration-only-dispositions)). | `Types/LayerTable.fs`: `LayerScope` frames plus `LayerMap`/`LayerSet`/`LayerList`, with an undo journal while a speculative frame is open. Layered: every `SemanticTypeCatalog` store; the `TypeNormalization` rules (R48: PATH's bucket index must join the journal at INT); function-application drafts, headers, interfaces and growth; type-application index and template index; application definitions and templates; conformance declarations (drafts, results, defaults, bindings); boundary contracts; constants (values, failed, prepared, conformance values, associated results); the type-syntax alias cache; signature and extern results; and the DC.State origins, growth set, generative origins, cleanup lists, finite-scalar functions and synthetic types. Unjournaled stores are keyed by identities that are never reused, because a discarded frame does not rewind the cursor. Body frames that record touches come in F3b |
| F-b3 | Merge: dense IDs in canonical commit order (R67, replacing sorted stable-key order); products translated; additions registered | done (F3c) | `BinderNodeTests`: shifted re-commit 1/1 (every identity maps by exactly the shift), fresh-versus-replay 1/1 | `BinderNodes.replayCommit` with `spellEntries`; `BoundRewrite.function'` translates. Fresh binds allocate serially from the frontier, which equals the commit, so outputs are unchanged. Store registration of replayed entries is FRONT2's replay (T4.7 d) |
| F-b4 | Body-local ordinals for locals and cleanups | done (F3c) | fresh-versus-replay test maps B's locals exactly | Locals and cleanups are body ordinals: `replayCommit` allocates the body's own and those of its new entries last, in product order. Known limit for FRONT2: a shared entry first created by an earlier body that claims locals (collection cleanup) is ordered before the body's own locals on replay; exact interleaving needs the local cursor per touch |
| F-b5 | Speculative bare-`fails` binds run in a discarded overlay, so no orphans remain | done | F3a evidence; R81 regression: `BinderNodeTests` "inference rounds publish one synthetic environment for a capturing closure" fails at base `68061041` (3 environment types, temporary probe in the removed experiment worktree) and passes at head; corpus `run/binder-overlay/inference-round-closure-environment.buk` runs 42 | Synthetic types (`DeclarationCompletion.State.SyntheticTypes`) are a journaled `LayerList`, so the discard removes the round copies SYNTAX found colliding under ID1 names (HIR011, R81) |
| F-b6 | Function-application draft order: R34 as amended by R83 | done (corrected r1) | Within the final binding the fresh route keeps today's request order (serial allocation); the corpus diagnostics comparison (F-i1) is byte-identical. Differences from `68061041` come only from the discarded speculative rounds (R83 F2 listing below) | Correction of the r1 claim "commit order equals today's request order": at `68061041` the bare-`fails` rounds requested first; their requests are discarded now, so the canonical request order is the final binding's declaration-phase order (free functions, methods, conformances), then syntax order, BFS, one report per cycle (R34 amended by R83; INT updates DIAG's R34 pin if it encodes rounds-first) |
| F-i1 | Identical outputs, except the renumbering classes owned by SYMBOLS, DIAG, FP1 and ID1, and the R83 F2 listing | done (corrected r1) | r1 fix round (`e79bc23d`): whole corpus at base `68061041` 4784/4784 (TRX `2aa34cb4…`) and at head 7057/7057 broad (TRX `dd0e1d82…`); all 4756 common cases byte-identical; 25 head-only cases are the new fact scripts and binder-overlay cases. Earlier: full-diagnostics comparison (R59; Sprint 3 INT `diag-dump.patch`, uncommitted, reverted): whole corpus at base `68061041` 4784/4784 and at head `688552fb` 4804/4804; all 4756 common cases byte-identical (complete outcome: `ok` or the full failure document with related spans); the 20 head-only cases are the new fact scripts. `.bki` payloads, objects and executables of Std, corpus and dogfood: `PerfParity` goldens (NativeOutputParity among them) pass unchanged at the F2 tree | Corrected (R83 F2): the corpus has no bare-`fails` requester whose rounds request differently, so the comparison is identical, but the discard does change outputs outside the corpus. Listed defect fix (R83, beside R63): (p3) a single-error SEM385 message now equals the one an explicit failure set reports; (p1) two SEM415 reports at one arm swap order (ordinary requester first); (p4) renumbering class: HIR `func#`, LLVM `buk_type_`/`buk_fn_` numbers move where a bare-`fails` body and an ordinary body instantiate the same application (the rounds consumed identities the bodies now allocate; SYMBOLS replaces the symbol numbers, FP1 covers dumps). Regressions: `BinderNodeTests` p1/p3 (fail at `68061041`: both messages lists differ, `.buk/front-logs/base-probe.log`) and corpus pairs `fail/binder-overlay/requester-{bare,explicit}-{polymorphic-recursion,duplicate-arms}.buk` (bare and explicit dumps report identical diagnostics). The F3a orphan removal changes no output (R45, R63). Dumps under `.buk/front-logs/dump-{base,head}` |
| F-i2 | Meta re-entrancy stays expressible: a node demands another while binding | done | Corpus 5695/5695: no nested body frame (BND002 "opened inside another") | Constant initializers and re-entrant demands bind inside the demanding body's frame; their allocations are keyed entries of that body (`OwnedKey "initializer"`) |
| F-i3 | mirWork unchanged at the parent and at the head (R11) | done | r1 fixes `e79bc23d`: mirWork 5,925,947 = base (`.buk/perf/np-front-fix1.json`, 39 sources, 0 violations). Earlier: `numeric-policy -Strict` at `688552fb` through heavy.ps1: mirWork 5,925,947 = base 5,925,947 (`.buk/perf/np-front-head.json`), 39 sources, 0 violations | The binder change reaches no MIR input |
| F-t1 | Body-order independence oracle | skipped-ruling(R67) | | R67 replaces it with the ID-shifted re-commit oracle and the fresh-versus-replay case (F-b3) |
| F-t2 | Regressions for the pre-existing leaks (§Design 6), failing at the parent | done (red at base) | `BinderNodeTests` at `68061041`: the generic bare-fails template test fails with SEM129 (control passes); the closure-environment test finds 3 environments for 1 closure. The dangling TypeApplications probe passes, so the hypothesis is not reproduced | Both carry Skip until F3 (R63). Stub GENERIC-FAILS-HEADER-ORDER-001 |
| F-p1 | Pricing: `sf-bind` A/B, allocation, mirWork | measured (indicative) | 50k `scale` A/B, one-shot CLI (`BUK_HOST=0`), N = 5 interleaved, base `68061041` against head. Run 1 (head `688552fb`): sf-bind cold 4.13 s [3.74–4.64] → 4.33 [3.86–4.68]; edit 4.57 [4.08–5.53] → 4.90 [4.66–5.10]. Run 2 (head `b381a2b8`, declaration-layer reads skip the lookup): cold 4.27 [3.94–4.68] → 4.39 [4.10–4.85]; edit 4.56 [4.13–5.19] → 5.19 [4.35–5.54]. sf-bind allocation 3.748 → 3.751 GB (cold), 3.674 → 3.677 GB (edit), +0.1 %. Objects and executables identical in all 15 rounds of both runs. Run 3 (r1 fixes `e79bc23d`: read touches plus the fail-closed claim walk): cold 4.24 [3.89–4.82] → 3.89 [3.82–4.24]; edit 4.17 [3.87–4.73] → 4.25 [3.99–5.22]; sf-bind allocation 3.748 → 3.792 GB (cold), 3.674 → 3.717 GB (edit), +1.2 %; objects (100/100) and executables (10/10) identical; `.bki` bytes differ between runs of the same compiler too (nondeterministic header bytes; payload parity is PerfParity's) | Indicative cost of +3 % (cold) to +7–14 % (edit) of sf-bind, ranges overlapping; wall clock within noise. Owners: the `LayerMap` wrappers (F3a, one indirection and a frame check per store write) and touch recording (one entry per body-created keyed entry). Not attributed between the two (another A/B pair per variant would be needed). Since r1 the fresh path walks every body product once (`requireClaimed`, through `BoundRewrite`, which rebuilds the tree): about +44 MB allocation on 50k, time within noise. Candidate reductions for FRONT2: an enumerating (non-rebuilding) walk; record entries lazily (only when a product is retained) |
| F-k1 | KILL watch: a binder state that cannot be keyed, or a replay that is not exact after two approaches | done (no KILL) | 5695/5695 with fail-closed keys; R67 iii tests pass | Every body allocation over the corpus is keyed. Not keyed by identity: unjournaled caches keyed by never-reused IDs (F-b2) |
| F-d1 | Phase-2 design note (product, dependencies, rebase, replay, unsupported shapes, query interface) | done | §Design 4, 9, 11 | Refreshed to R67 and R73 (optimization readiness) |
| F-e1 | READY evidence | done | 7045/7045 (whole corpus, `Slice=architecture`, PerfParity, semantics, projection, BinderNodes); CompileHostTests 18/18; fact scripts 20/20; full-diagnostics comparison (F-i1); mirWork (F-i3); `check` PASS at `b381a2b8` | |

## Review r1 (BLOCKED, R83): fix round (generation 3)

| # | Finding | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R1-F1 | Touch sequence misses catalog/definition read-API reads; 3/460 corpus programs fail claim completeness | done | `BinderNodeTests` "a shifted re-commit is exact and complete over every bindable corpus program" (every `check/` and `run/` file without `import` that binds Kernel-renamed; asserts > 400 bound) and "a replayed body reproduces fresh identities after an earlier body stops creating an application it reads": both fail at `682793bc` (unclaimed identities in `run/generics/move-into-literal`, `move-return-from-loop`, `recursion-bounded-argument`; `unmapped overlay identity type 66`; `.buk/front-logs/parent-bindernodes.log`) and pass at `e79bc23d` (BinderNodes 13/13); production fail-closed check active over the broad run 7057/7057 (no BND002/BND003) | Read touches at the read sites, first-touch order: `SemanticTypeCatalog` `tryFailureSet`, `tryCallable`, `tryTuple`, `tryFixedArray`, `tryApplication` (shape; covers the TN representation read), `tryApplicationById`, `tryRepresentation`, `tryCallableByShape`, `tryFixedArrayByShape`, `tryConstructor`, `tryConstantArgument`, `tryFailureSetByShape`; `TypeDefinitions.hasApplication`/`tryApplication` read the shape, then `materialization`. Fail closed: `BinderNodes.body` → `requireClaimed` enumerates function and thunks through `BoundRewrite` and throws BND003 on an overlay identity outside the touch closure (own locals/cleanups excepted). Not recorded (read but not named by products): `growthComponents` (GR1 measure), `stableTypeKey` (commit-time spelling) |
| R1-F2 | Speculative discard changes draft order (SEM385 message p3, SEM415 order p1, renumbering p4) | done (approved defect fix, R83) | F-i1, F-b6 corrected; p1/p3 F# tests fail at `68061041`, pass at head; corpus pairs pass (binder-overlay 5/5) | R34 amendment recorded in F-b6 |
| R1-F3 | Two rollback mechanisms (`truncate` beside the journal) | done | `BinderNodeTests` "a speculative frame leaves no module-state list entry" (journal only) and "inference rounds publish one closure environment template for a generic capture" | `BodyBinding.ModuleState` lists (fixes, authority and inference facts, unsafe operations, pattern call checks, synthetic type templates, suspension holds, cancellation edges) are `LayerList`s of the package scope; `inferFailureMembers` no longer truncates; the speculative frame discards them. The template test passes at the parent too (truncate did the same), so it guards the journal route, not a base defect |
| R1-F4 | BoundRewrite `unary`/`binary` wildcard | done | build (compiler-enforced totality) | 69 unary and 47 binary cases enumerated; FunctionId payloads mapped, others carry no dense identity (`IntegerConversionMode`, `UnsafeReconstructionEvidence`) |
| R1-F5 | Ledger group of LayerTable; enumeration-order wording | done | `check` | `Types/LayerTable.fs` is in `semantic-core` with its text; `compiler/semantic-context.md` and the LayerTable header narrowed: an add-only frame keeps enumeration order; undoing a `Remove` keeps contents, not necessarily order |
| R1-F6 | Seams unnamed; KILL candidates without disposition; binder-overlay run case passes at base | done | ledger text | Seams named in the ledger: `SemanticContext.shifted`, `Binding.bindPackageModuleObserving` (test seams, no production caller). KILL candidates (§10), all harmless in phase 1 (no reuse), FRONT2 inputs: (a) `TypeSyntax.Resolved` keyed by `TextRange` (offsets): must be keyed by the body's declaration key plus a body-relative position before a product is reused across edits; (b) the module-wide `ExpressionInferenceFacts` scan (BodyBinding SEM019 default lookup): must become body-local (facts per body product); (c) lazy declaration-layer writes after the freeze (`completeNominal`, `publishFiniteScalarMembers`, `ensureDefaultNoopConformance` rules): must move before the freeze or become keyed entries of the demanding body. `run/binder-overlay/inference-round-closure-environment.buk` runs 42 at base on this branch too (the HIR011 collision needs SYNTAX's ID1 names); only its F# test fails before the fix (F-b5) |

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

  `TypeNormalization` rules are layered with PATH's index (§7). As built (F3a), one
  `LayerScope` per package binding (`DeclarationCompletion.State.Layers`) owns every layered
  store; a nested demand (constant initializer, Meta) binds inside the demanding body's frame,
  and its allocations are keyed entries of that body.
- **Body frames and touch sequences (as built, R67).** Each ordinary body binds in a
  commit-only body frame (`LayerScope.BeginBody`/`EndBody`; no journal). The frame records the
  body's ordered touch sequence: every keyed entry it creates (`Created`) and every entry an
  earlier body created that it reads (`Referenced`, first touch only). An entry records its
  claims and the entries its creation created or read, in order, so a hit re-emits the whole
  entry. Keys as built: `ShapeKey` (every `SemanticTypeCatalog` shape request, hit and miss);
  `DerivedKey` roles `application` and `interface-application` (template and arguments),
  `materialization` and `representation` (the application), `cleanup` (owner type),
  `default-noop` (interface and payload), `erased` (interface and arguments); `OwnedKey` roles
  `function` (closure and thunk function and body), `environment`, `domain`, `initializer`,
  `opaque`.
- **Commit (F-b3, R67 replaces the sorted-key merge).** Dense IDs are assigned in canonical
  commit order: bodies in header (source) order, each contributing its touch sequence and
  skipping entries already assigned. A fresh bind allocates serially from the frozen frontier,
  which equals that commit, so no output changes and the fresh path pays no rewrite.
  `BinderNodes.replayCommit` is the commit for a product bound elsewhere: entries the target
  holds (by `spellEntries` key) map onto their identities there; every other entry gets fresh
  identities at its touch; locals and cleanups are body ordinals, allocated last. Tests:
  shifted re-commit (exact shift) and fresh-versus-replay (R67 iii).
- **Sprint 5 (R67 iv).** Parallel binding binds bodies isolated against the frozen layer with
  provisional identities and merges each product through `replayCommit` in canonical order.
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

1. **`BodyProduct`** (phase 1 has `Header; Function; Thunks; Context; Touches; Before; After`; FRONT2 adds the rest) = `{ Key; ContentKey; Function; Thunks; Touches; Requests; Facts; Diagnostics; Observed; Work; Replayable }`:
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
4. **Replay.** Replay is exactly the commit of §4 (`replayCommit`), extended by FRONT2 to register the entries in the stores:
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

### 11. Optimization readiness (R73)

A per-body front-end or HIR optimization pass is one more query kind after `Body`, with no
binder or driver rewrite:
- **Key and product.** `Pass<name>:<pkg>/<decl key>`. Its product is the transformed body
  (bound or HIR) in body-relative ordinals, plus the pass's own facts and diagnostics. It never
  edits the `Body` product; `Body` stays the binder's product.
- **Dependencies.** The fingerprint of the `Body(key)` product it reads, plus each other
  product it consults (a callee's fact-node result, a declaration-layer lookup), recorded
  through the same read API as the binder's (§9.2). A pass that reads only its body depends
  only on `Body(key)`.
- **Cutoff.** The `StructuralFingerprint` of its keyed (dense-free) product: an unchanged
  output stops propagation to later passes and to whole-program consumers.
- **Replay.** Its product is translated into the snapshot through the same commit map
  (`replayCommit`) and `BoundRewrite` (HIR through its own total rewriter). A pass that needs a
  new shared semantic identity runs in its own body frame and creates keyed entries with the
  same `LayerScope.Open/Claim/Close` API; `EndBody` then fails closed on any unkeyed allocation,
  exactly as for binding.

Checked for phase-specific assumptions:
- Node structure: nodes are top-level functions demanded in order; a new kind is a new node
  between `Body` and the whole-program consumers. Nothing enumerates a fixed phase list.
- `BodyProduct`: binder-only fields; passes get their own products, so the shape needs no change.
- Touch sequence and replay: keyed by `OverlayKey` (content, role and subjects, owned role),
  independent of which phase allocates; frames are not tied to binding.
- One constraint, stated rather than assumed: a pass must not allocate semantic identities
  outside a frame (today only body frames record). The rule is enforceable by the same check.
