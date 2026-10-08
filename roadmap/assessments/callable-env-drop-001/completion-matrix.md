# CALLABLE-ENV-DROP-001 completion matrix

Status of 8 October 2026, fifth writer, at READY. "Base" means the ERA1 integration tip that
the branch last merged (`6f4e3550`, worktree `ced-base-6f4e`), built, granted and run with the
same selection as the branch, unless a row names the earlier bases: `ced-base-384a` (the
original slice base, integration `19ad0512` merged into the slice at `384a0288`) and
`ced-base-3e1d` (Phase A plus the first integration merge, the "before Phase B" state).

## Summary

Phase A and Phase B are implemented (spec "Two phases", amendments 1–4, K43a, K44, K58). An
unmarked `func take` value is a storage owner whose obligation-free environment is reclaimed
exactly once through the descriptor's cleanup word on every end of ownership other than a
Take invocation (CE1); `must_drop func take` is the obligation permission, a MustDrop root
under the existing law (CE2, CE3, CE9); environment classes come from the captured types
(CE4); `@default_noop` admits an unmarked callable payload by type (CE5); `use` takes an
annotation (CE6); the Std one-shot callbacks are `must_drop` (CE7, Runtime `Scope.Spawn`
excepted by K44); SEM418/SEM419 are new and SEM321 is retired (CE8). Every acceptance item
has a row below with its before and after result and a disposition. O22 was added by the
integration writer at the ERA1 merge (A35 landed at `f682e6b1`; rows below). Deferrals: O24 and the runtime Scope cells moved to
ASYNC-SCOPES-001 (K44, NEW); `erased-interface-owner` and B9 are N/A (no owned erased
callable or interface value exists today).

Merges of `origin/slice/era1-integration-001` (merge commits, never rebases): `3e1dedb6`
(at `8ce6c44e`: A23/A24 placement, A25, A27), `cc644aa1` (at `a709a625`: A12-A14,
A28-A33), `2eccbb82` (at `6f4e3550`: A26, A28, the A33 size-ceiling repair `a27c374a`).

## Acceptance matrix

Cells live in `tests/corpus/{run,fail}/callable-env-drop/`. "Before" is the cell on the
Phase A state (`ced-base-3e1d`, run `ebdc4e91`, per-cell records in
`.buk/impl-evidence/phase-b-cells-before.txt`) or, for the Phase A cells, on the original
base (`.buk/impl-evidence/phase-a-cells-before.txt`; a cell that spells `must_drop` or an
annotated `use` does not parse there). "After" is the final branch run (all pass). 103 is the
process exit's storage-leak report.

### Storage reclaim (run, exit 42)

| Cell | Before | After / disposition |
| --- | --- | --- |
| `param-drop` (P1) | 103 | 42 |
| `param-drop-nested` | 103 | 42 |
| `param-invoke` | 42 | 42 |
| `param-conditional-true` / `-false` | 42 / 103 | 42 / 42 |
| `holder-field` (P12) | 103 | 42 |
| `holder-field-literal` | SEM321 @ 21:25 | 42 |
| `a20-box-payload`, `a20-let-control`, `a20-let-into-field`, `a20-list-element`, `a20-tuple-element`, `a20-union-payload` | SEM321 each (moved from `fail/closure-obligation/`) | 42 each |
| `a20-field-without-obligation` | 42 | 42 (moved, comment updated) |
| `union-tuple-array` | SEM321 ×4 | 42 |
| `box-list-elements` | SEM321 ×3 | 42 |
| `local-let` | SEM321 @ 20:5 | 42 |
| `call-result-unused` (P20) | 103 | 42 |
| `discard-explicit-work`, `-holder`, `-ident` (K58: `_ = Pass(...)`, `_ = Keep(...)` returning a `Holder`, `_ = Ident[Work](...)`, each capture-free and storage-capturing) | — (new at READY) | 42 each |
| `discard` | 103 | 42 |
| `var-overwrite` (P21) | 103 | 42 |
| `field-overwrite` (`h.W = ...` through `change`, `MutView.Set`) | SEM203, SEM321 ×2 | 42 |
| `pattern-binding` (match arm, tuple destructure) | SEM321 ×2 | 42 |
| `invoke-field-sibling` | SEM321 @ 23:25 | the located partial-move rejection the spec allows: fail cell, SEM124 (moving `h.W` out of a Holder with a storage sibling, BF-G4A); `h.W()` is not call syntax (SEM105) |
| `generic-drop` (P19) | 103 | 42 |
| `generic-container` | 103 | 42 |
| `return-early-break` | SEM321 ×2 | 42 |
| `failure-edge-use` | internal MIR057 | 42 (MIR057 fixed in the feature, `MirCallContracts` reads the expanded `MirCallableDischarge`) |
| `failure-before-entry` | 42 | 42 |
| `copy-borrow-captures` | 42 | 42 |
| `capture-free` | 42 | 42 |
| `move-only-capture` (N3) | 42 | 42 |
| `erased-interface-owner` | — | N/A: `Box[erased I]` is unimplemented (only borrowed `erased I` parameters exist), so no owned erased interface value can hold a callable |

### Async placement (run, exit 42, or the located rejection A24 chose)

| Cell | Before | After |
| --- | --- | --- |
| `async-field-copy` / `-storage` | 42 / SEM321 | 42 / 42 |
| `async-union-copy` / `-storage` | 42 / SEM321 | 42 / 42 |
| `async-list-copy` / `-storage` | 42 / SEM321 | 42 / 42 |
| `async-call-result-copy` / `-storage` | 42 / 42 | 42 / 42 |
| `async-loop-copy` / `-storage` (fail cells) | SEM349 / SEM321 @ 31:24 | SEM349 @ 22:9 / @ 32:9, A24's located placement rejection (A-6) |

### Obligation-carrying environments (run, exit 42)

| Cell | Before | After |
| --- | --- | --- |
| `must-drop-use-param`, `must-drop-invoke-first`, `must-drop-forward`, `must-drop-use-local`, `must-drop-generic`, `must-drop-widening`, `obligation-carrier-capture`, `type-parameter-permitted` | did not parse on 384a (`must_drop`); 42 on the Phase A state | 42 |
| `must-drop-aggregate` | SEM321 @ 16:29 | 42 |
| `must-drop-counted-cleanup` (cleanup counted once through a Shared/Atomic counter) | 42 | 42 |
| `must-drop-use-across-panic` (s2 F1, A33) | internal MIR015 before A33 | 42 |
| `thread-spawn-resource` | 42 | 42 |
| `thread-spawn-not-started` | — | covered by ThreadNativeFixtureTests "Thread rejected Work cleans captured resource without invoking body" (both InlineData: platform and allocation start failures, cleanup once, body never run); a corpus run cannot force a start failure |
| `thread-scope-child-resource` | 42 | 42 |
| `runtime-scope-child`, `runtime-scope-capacity` | — | moved to ASYNC-SCOPES-001 (K44, NEW) |
| `discharge-default` | SEM144 @ ? | 42 |
| `runtime-host-policy` | 42 | 42 |

### Rejections (fail; every header pins `@ line:col`)

| Cell | After (pinned) | Before |
| --- | --- | --- |
| `param-obligation` | SEM418 @ 21:18 | compiled on 384a |
| `param-resource-explicit`, `callkeep-obligation`, `let-immediate-invoke`, `inferred-capture`, `spawn-like-unmarked` (B6), `template-permitted-capture`, `type-parameter-unbounded` | SEM418 | compiled on 384a |
| `payload-element-obligation-{union,tuple,box,list}`, `let-obligation` | SEM418 | SEM321 on 384a |
| `use-annotation-obligation` | SEM418 | SYN078 on 384a |
| `nested-must-drop-capture` | SEM418 "through callable 'job'" | did not parse |
| `shared-capture` | SEM418 | internal HIR046 on 384a |
| `no-canonical-cleanup` | SEM418 "no canonical cleanup" | did not parse |
| `a20-struct-field` | SEM418 at `take items` | SEM321 @ 22:25 (23:25 in the original file) |
| `cleanup-order-bare-first`, `cleanup-order-resource-first`, `cleanup-order-thread-spawn` (s1 F1: every capture checked for a canonical cleanup first, both orders and the Thread.Spawn site) | SEM418 @ 13:60 / 13:68 / 15:33 | Phase A state: SEM418 / internal MIR079 / compiled (a capture without canonical cleanup was admitted into Thread work) |
| `type-parameter-literal` | SEM299 @ 10:17 | same |
| `runtime-scope-resource-child` (K44) | SEM095 at `Spawn` | same |
| `narrowing-coercion` / `narrowing-assignment` | SEM019 / SEM025 with the permission note | did not parse |
| `change-slot-invariance`, `invariant-list` | SEM019 | did not parse |
| `let-must-drop` | SEM166 @ 11:5 | did not parse |
| `must-drop-falls-through` | SEM170 @ 7:56, the `return` exit (spec row corrected: "at the exit") | did not parse |
| `must-drop-panic-edge` | SEM170 at `x + 1` | did not parse |
| `must-drop-overwrite-local` / `-field` | SEM149 @ 8:5 / SEM203 @ 10:5 | did not parse |
| `discard-statement-work` / `-holder` / `-ident` (K58: the bare statements, capture-free and storage-capturing) | SEM149 @ 20:5 and 22:5 / @ 21:5 and 23:5 / @ 20:5 and 22:5 | the internal MIR046 on the Phase B candidate `aca25047` (READY review s1 N1); built and leaked (exit 103) on base `6f4e3550` |
| `must-drop-unbounded-generic` | SEM095 @ 11:16 | did not parse |
| `must-drop-fallible` | SEM174 @ 11:21 | did not parse |
| `discharge-must-drop-slot` | SEM144 @ 12:1 | SEM144 on the Phase A state |
| `conformance-drops-permission` | SEM100 | did not parse |
| `repeatable-must-drop-{look,change}` | SEM419 | did not parse |
| `extern-must-drop` | SYN106 @ 11:29 (+ the parser's recovery cascade SYN107-SYN109, SYN009, all pinned) | same parse |
| `prefix-order-noalloc` / `-repeated` | SYN179 @ 8:18 / 8:20 (+ SYN180, SYN181 pinned) | same parse |
| `use-annotation-mismatch` / `-scalar` | SEM022 @ 9:5 / SEM164 @ 8:5 | SYN078 |
| `escape-change-field`, `escape-mutview-set`, `escape-returned-{box,option,union}`, `escape-returned-wrap` | SEM351 (BF-G12) at the escaping store or return, each pinned | SEM321 (SEM203 for the MutView one) |
| `precedence-repeatable` / `-escaping` / `-environment` / `-frame-escape` | SEM227 @ 13:18 / SEM299 @ 13:17 / SEM418 / SEM351 @ 13:5 | first two same, third compiled |
| `trusted-header-unmarked` | FfiTests theory (below), SEM306 for each of the four kinds | — |
| `var-widening` | not a separate cell: an unannotated closure-literal `var` is SEM299, an annotated one is `narrowing-assignment`, and a `must_drop` `var` is SEM166 first | — |

### Boundaries and grammar

| Item | Evidence | State |
| --- | --- | --- |
| B1 null cleanup word folds | BackendTests "a capture-free closure reclaim folds to no cleanup call" (O2 build: the raw IR has the guarded indirect call, the optimized IR none; runs 42) | done |
| B2 callable capture with a capture-free value is storage-only | `run/.../callable-capture-storage-only` | done (42; 42 before) |
| B3 unbounded generic Take capture | `generic-take-capture-list` (103 before) and `-scalar` | done |
| B4 zero-iteration loop and `break` | `loop-zero-and-break` (SEM321 ×2 before) | done |
| B5 `escaping` unaffected | `precedence-escaping` (SEM299) | done |
| B6 user Spawn-like unmarked | `spawn-like-unmarked` (SEM418) | done |
| B7 `must_drop` as an identifier | `must-drop-identifier`: a local, a parameter (also of callable type, `must_drop: func(): i32`), a field and a function named `must_drop` (s1 F3) | done |
| B8 printing | check output: SemanticClosureTests pins `'scoped must_drop func take(): i32 [noalloc nopanic notrap]'` (the display prints restrictions as a suffix for every callable type); hover: ProjectionFormatTests pins that source-free hover names the projected callable type by its structural key, which carries the flag (marked and unmarked keys differ); explain names types by their catalog name (no separate printer) | done; display form recorded |
| B9 `Box[erased must_drop func take(): i32]` | erased callable types do not parse (`erased` takes only interfaces: SYN009/SYN007 probes `b9`, `b9b`) | N/A |

### Exactly-once native oracles (RuntimeCancellationTests)

| Rows | Test (theory) | State |
| --- | --- | --- |
| O1-O10, O15-O18 (24 InlineData: param drop/invoke, conditional true/false, var overwrite, struct field, union payload, Box, reserved List, nested drop/invoke, generic drop, failure-edge `use`, failure before entry, callee Panic, break, continue ×3, body fails, body panics, caller Panic, `MutView.Replace` then drop, field overwrite, match arm, tuple destructure) | "callable environments reclaim their storage exactly once on every exit" | pass: each tag released once, no duplicate, no allocation error (the environments' own blocks included), cleanup_count 0; Panic rows exit through a must-drop guard that checks the counts on the panic edge |
| O19 | — | not a run: the located SEM124 rejection `invoke-field-sibling` |
| O11-O14 | "must_drop callable environments clean up exactly once" (Resource + List captures; `use` in callee, invoked, forwarded twice, `use` across a controlled Panic) | pass: cleanup_count exactly 1, List released once |
| O20 | "thread scope default discharge releases a rejected body's storage once" (capacity 1000000: backing refused, body never runs; capacity 1: body runs) | pass |
| O21 | "callable environments held across await release once on completion and cancellation" (field, union, List, call result, unmarked local over an OwnedArray, `must_drop` local by `use`; FRAME_SLOTS 8 completes, 3 cancels while suspended: 12 rows) | pass; the loop shape is the located SEM349 (A-6) |
| O22 | cancellation inside an awaited `w()` of a suspending Take callable | **done** at the ERA1 merge (ruling K57 addendum; A35 at `f682e6b1` made it buildable). RuntimeCancellationTests "callable environments held across await release once on completion and cancellation" rows `O22-awaited-invocation` (FRAME_SLOTS 8: completes, after 1; FRAME_SLOTS 4: the runtime cancels the suspension inside the body, after 0) and `O22-rollback-before-entry` (FRAME_SLOTS 3: the invocation's own frame is refused, the caller's rollback owns the taken callable): `a`'s OwnedArray released exactly once each, no cleanup. The ruling named FRAME_SLOTS 3 for the in-body cancellation; in this oracle the invocation's frame is the fourth, so 3 slots refuse it before entry (the third row) and 4 cancel inside the body. Integration runs `4a7b446f` and `5ac995f3`. Bound to `CALLABLEENVDROP001.exactly-once-exits-windows` (the theory is already in its plan). Before: blocked(A35), the internal MIR052 on `384a`, `3e1d` and this branch. |
| O23 | "thread spawn work releases its environment exactly once" (storage, resource) | pass |
| O24 | — | moved to ASYNC-SCOPES-001 (K44, NEW) |

### Verifier tripwires

| Item | Test | State |
| --- | --- | --- |
| MIR042, unmarked callable owner | MirVerifierTests "unreclaimed callable storage owners are rejected at a controlled exit" (callable-local) | done |
| MIR042, Holder with a callable field (reaching set) | same theory (holder-field); plus "an aggregate reaching a storage owner must be reclaimed on every exit" | done |
| MIR055, dropped `must_drop` owner | MirVerifierTests "must_drop callable owners stay MustDrop to MIR verification" (marked row: MIR025/MIR055; unmarked twin admissible) | done |
| MIR079, static `@cleanup` action in an unmarked plan | MirVerifierTests "an unmarked closure plan cannot run a static cleanup action" (the permission and root forged off a Resource-owning closure's type) | done |
| MIR079, storage-only plan | MirBorrowTests "CodegenReady authenticates storage-only closure environment plans" (one `Reclaims` entry, no action; omitted and foreign reclaims rejected) | done |
| HIR tripwire | MirVerifierTests "HIR rejects an unmarked closure type over an obligation capture" (HIR079) | done |
| Storage-owner root rule, binder and MIR (K58) | OwnershipAgreementTests "the storage-owner root rule agrees between the binder and MIR" (`OwnershipObligations.storageOwnerRoot` against `MirStorageOwners.isRoot` for every kind, and by contract for the three callable kinds) | done |
| Classification rows in every layer | OwnershipAgreementTests "callable environment classes agree in every layer" (unmarked Take StorageReclaim, `must_drop` Cleanup, repeatable none, in binder `classifyType`, HIR MustDrop/Copy/retire facts and MIR `MustDropRoot`/`MirStorageOwners`; unbounded `T` capture storage-class and MustDrop-permitted `T` obligation-class through the shared classifier, the binder admitting the first and SEM418 at the second) and "callable roots agree with the obligation permission in every layer" | done; the instances of the unbounded template run in `generic-take-capture-list`/`-scalar` (a MIR-layer template row through the test pipeline is integration item A36, below) |

### Projection and source-free

| Item | Test | State |
| --- | --- | --- |
| Flag round trip and type key | ProjectionFormatTests "callable must_drop permission round-trips and keys the callable type" | done |
| Root bits both ways, flipped flag | ProjectionHostileTests "callable must_drop permission and root bits cannot be forged in a projected type" | done |
| CE9 at admission (s2 F4) | ProjectionHostileTests "a repeatable callable type cannot carry the must_drop permission in a projection" (a consistent identity key and root bits on a repeatable type are rejected; the same rewrite of a Take type is admitted) | done |
| `param-drop`, `G[T]`, `param-obligation`, `must-drop-use-param` source free | ProjectionExecutionTests "callable must_drop permission is equal source free" (producer exports `Drop`, `G[T]`, `Hold`, `Keep[T]`; with and without the producer source: 42, 42, SEM418 at the same consumer span) | done |
| CE5 by type through the projection | ProjectionExecutionTests "default noop capability is authenticated and equal source free" (an unmarked library callable type admits a storage-owning closure by type, 42 without leak) | done |

### Message texts

SemanticClosureTests: "SEM418 names the capture, its obligation path and the must_drop fix",
"SEM418 relates the annotation, parameter or field that declares the expected type" (s1 F2,
s2 F6: the related span is the `let` annotation, the callee's parameter for an argument, the
struct field for a field initializer), "must_drop texts name the repeatable kind and the
narrowing coercion" (SEM419, the SEM019 note, B8; one `note:` prefix only).

## Early review folds (impl-early-s1/s2/s3, Phase A at `dda44971`)

| Finding | Disposition |
| --- | --- |
| s1 F1 every capture checked | done: canonical cleanup checked for every obligation capture first, then the permission; cells `cleanup-order-*` (both orders, Thread.Spawn site) |
| s1 F2 / s2 F6 note origins | done: argument (`headerParameterOrigins`) and struct-field (`fieldOrigin`) origins, no doubled prefix; SemanticClosureTests related-span test; alias and type-parameter origins are not emitted (structural identities): spec section 8 amended, decision log CE8 status, `compiler/diagnostics.md` |
| s1 F3 `must_drop` identifier | done: `callableStart` lookahead; cell extended (parameter, callable-typed parameter, field, function) |
| s1 F4 / s3 F2 trusted-header theory | done: FfiTests "trusted callback start headers must carry the must_drop permission" over retained-callback-start, structured-callback-scope, structured-child-start and runtime-host-entry (marked binds, unmarked SEM306), and runtime-scope-spawn keeps its base shape (K44) |
| escaping-precedence pin | done (SEM299 @ 13:17) |
| s2 F1 MIR015 across panic | A33 landed; cell `must-drop-use-across-panic` 42; O14 pass |
| s2 F4 CE9 at admission | done (code and hostile test) |
| s2 F5.1-F5.6 | done (projected roots from the contract; one reaching closure for LayoutPlan; MirStorageOwners in MirFacts; witness comment; missing capture record fails closed; `CallableIdentityFlags`) |
| s3 F1 Std cells, O11-O14, O20, O23, B3 List, classification rows, MIR055 tripwire, counted cell | done (rows above) |
| s3 F1 B9 | N/A (erased callable types do not parse) |
| s3 F3 matrix prose | done: gate run `651a34bf`, slice tests `463f4ae4`; base non-corpus 3570 raw / 3500 dedup, branch 3577 raw; corpus 2016/2073 cases; the one branch-only failure of `67cc64e9` ("must_drop callable owners stay MustDrop to MIR flow verification") was rewritten as "... to MIR verification" and passes; base numeric JSON `.buk/impl-evidence/numeric-policy-base-384a.json`; `must-drop-falls-through` pins SEM170 at the exit |
| s3 F4 pin positions | done: every fail cell's header pins `@ line:col` (15 cells pinned this generation, each verified at the intended token) |
| s3 F5 rows | done: RuntimeCancellationTests "Change replacement ..." is verify-only and stays masked by C19 SEM416 on base and branch alike; the MirVerifierTests comment row (below); evidence IDs (Evidence) |
| s3 F6 B8 | done (B8 row) |

## READY review folds (impl-ready-s1/s2/s3 at `aca25047`)

| Finding | Disposition |
| --- | --- |
| s1 N1 (major) a bare statement discard of an owned callable result was the internal MIR046 | fixed under coordinator-approved amendment K58: the binder's statement-discard rule asks the shared storage-owner root rule (`OwnershipObligations.storageOwnerRoot`, the twin of `MirStorageOwners.isRoot`), and its own Box/List/OwnedArray root list is retired for that rule; the statement form is SEM149 (cells `discard-statement-*`), `_ =` reclaims (cells `discard-explicit-*`); spec section 2 and amendment K58, migration and acceptance rows, decision log CE1, callables and ownership texts |
| s1 Q3 CE8 rule text | aligned: CE8's rule text names the four origins (annotation, declared result, callee parameter, struct field) and the structural-identity reason |
| s1 O2 (HIR046 for an unconsumed take-captured MustDrop) | integration A34, fixed there (coordinator) |
| s2 I1, I2 (RS × CED interplay) | integration must-fixes for the RS × CED merge; they do not exist in this branch alone |
| s3 N1 (major) the READY selection skipped the Phase A-migrated surfaces | one broad selection on both sides (Evidence below); its two branch-only failures were re-oracled (migration rows) |
| s3 N2 ledger A35 blocker and spec status | done: blocker on `lang.callable-environment-disposal`; spec, roadmap and slices README say "ready ... lands with the ERA1 wave" |
| s3 N3 evidenceClaims shard names | unchanged by ruling: regenerated from the S3 TRX |
| A35 landed on the integration branch (`f682e6b1`) | done at the ERA1 merge: O22 added (row above); before, not merged here (227 files including the RECURSIVE-STORAGE-001 merge, with conflicts in LlvmCleanup, MirTransforms, MirFlowVerification and RuntimeCancellationTests): the integration writer adds O22 after merging this branch (coordinator's option) |

## Migration rows

Grep-to-zero for the Std-returned work and body Discharge providers (spec migration table):
every `Name(take x.Work` call with `,` or `)` after it resolves to a local `func Name`
whose parameter list spells `must_drop`, and no `Discharge[scoped func take(change
ThreadScope` remains. At Phase A: 173 `.buk` files with 362 calls and 11 F# files with 60
calls, 0 unmarked receivers, 0 unmarked providers; rerun on the final branch (`grep0.py`): 188 files under `tests/` with 427 calls (corpus, borrow-matrix mirrors and F#) and none under `lib/`, 0 unmarked receivers, 0 unmarked providers. (The restored constructor-capture MIR test names its struct field `Action`, so the pattern does not take it for Std-returned work.)

| Row | Phase | State |
| --- | --- | --- |
| Std-returned work helpers and `Discharge[scoped must_drop func take(change ThreadScope[...]) ...]` providers in corpus, borrow-matrix mirrors and F# files | A | done (grep-to-zero above; one receiver the first pattern missed, `InvokeAfter(take failure.Work, ...)` in `fail/memory-safety/structured-child-returned-work-beside-capture.buk`, was migrated) |
| FfiTests `Trusted.Thread` mirror; AsyncExecutionTests and ProjectionConcurrencyTests `RuntimeHost` mirrors | A | done |
| ProjectionConcurrencyTests body callable expects `MustDrop = true` | A | done |
| CheckedArithmeticNativeTests "erased constants preserve immediate closure discharge" → "erased constants preserve closure use registration" | A | done; three rows 42 (base: the old name, one 42 and two SEM321 rows) |
| MirVerifierTests "ownership-bearing closure environments require use on every terminal path" → "must_drop closure locals require use on every terminal path" (+ `use` twin) | A | done |
| MirVerifierTests "constructor storage transfer must follow call operands" | B | done: back to its pre-A20 closure form and name, "constructor capture transfer must follow call operands" (a storage-capturing closure in a field is admitted again; the forged MIR places a call after the closure's Take capture: MIR056) |
| MirVerifierTests "interface dispatcher composes block capture disposition" | A | `must_drop` marked; fails on base and branch alike (C19 SEM416) |
| MirAsyncTests "repeatable retained closure generations reject before aliasing cleanup or frame reuse" | A/B | owned row SEM166 (A); storage twin (B): a per-iteration storage closure kept across the `await` reaches CodegenReady (A23/A24's generation rule) |
| MirAsyncTests "Take nested closures across await retain every environment" | B | done: the outer plan has no action and one `Reclaims` entry of the inner unmarked `Work` (the base test had no plan assertion; added) |
| MirBorrowTests "Take capture disarms caller cleanup only at construction" | A | done |
| MirBorrowTests "CodegenReady authenticates closure environment cleanup plans" | A/B | marked (A); storage variant (B) as the separate test "CodegenReady authenticates storage-only closure environment plans" |
| NativeCallableTests "independent packages ..." and "transferred callable captures preserve backing and cleanup once" | A | done |
| ClosureContextTests "principal Take capture transfers a custom cleanup owner whole" | A | done |
| SemanticExplanationTests (two tests) | A | done (explain over `must_drop` sources) |
| BlockClosureTests (two tests), NativeExecutionTests "whole call inference ..." | A | marked; fail on base and branch alike (C19 SEM416) |
| ResidualCaptureNativeTests `captures` group (K43a) | A | done; stops at the base's C19 SEM416, as on base |
| SemanticFoundationNativeTests "default noop callable evidence is exact owned environment evidence" (K43a) | A | done |
| SemanticFoundationTests "generic lexical conformance matches nested callable contracts exactly" (K43a; invocation-mode row in B) | A/B | done |
| SemanticFoundationTests "default noop rejects storage and reference-count obligations" | — | unchanged (non-callable payloads), passes |
| ProjectionExecutionTests "default noop capability is authenticated and equal source free" (K43a; by-type row in B) | A/B | done |
| RuntimeCancellationTests "Change replacement has one final caller owner on completion and cancellation" | — | verify only: masked by C19 SEM416 on base and branch alike; its `RejectedBodyDischarge` pattern runs in `runtime-host-policy` and in the O21 oracle (passing) |
| panic-edge cells | A | done (`implicit-take-capture-consumed-first` 42; `implicit-take-capture-across-call` SEM170 moved 22:59 → 22:69, the same `PanicBefore(flag)` token) |
| g12 cells and their three borrow-matrix mirrors | A | done (mirrors byte-identical apart from headers; the two run cells stop at the base's C19 SEM416 as on base) |
| `fail/closure-obligation/a20-struct-field.buk` → `fail/callable-env-drop/` | A | done (SEM418) |
| The six A20 Box cells and the A20 run cell → `run/callable-env-drop/` | B | done (42; `closure-obligation/` deleted) |
| The SEM321 carve-out → `let-immediate-invoke` | A | done (SEM418) |
| `fail/memory-safety/view-write-callable-obligation-set.buk` (READY broad selection) | B | the base's SEM203 needed an unmarked `scoped func take` old payload that could hide an obligation; unmarked, it is now reclaimed (CE1) and only the scoped escape SEM351 remained. Intent kept by marking `type Action = scoped must_drop func take(): i32;`: SEM203 @ 12:5 and the cascade SEM170 @ 10:35 |
| `fail/memory-safety/g1b-rv-body-take-list-child-look.buk` and its `tests/borrow-matrix/g1b/` mirror (READY broad selection) | B | the base's SEM144 (no default discharge for the storage-capturing Thread `Scope` body) is gone by CE5's value proof; SEM206 @ 22:5 stays and the C19 debt SEM416 @ 23:18 that SEM144 masked is pinned; the mirror's verdict is `reject SEM206\|SEM416` (mirror byte-identical apart from its header) |
| Catch-all (s3-N2): A33's `run/closure-environment/use-callable-panic-edge-taken.buk` and `-taken-capture.buk`, which arrived with the integration merge `cc644aa1` | B | SEM418 after the merge; their `Run(take j: ...)` parameter now spells `must_drop` (the closure takes a `@must_drop` Resource); 101 and 42 as their headers state |

## Evidence

- **Broad READY selection** (review s3 N1; one run per side, no full suite). Scope: the corpus
  dirs callable-env-drop, closure-environment, panic-edge, borrow-fix-g12, store-reclaim,
  memory-safety-003, memory-safety, borrow-fix-g1c* (g1c and g1c2) and borrow-fix-g5b; the
  F# classes of the focused selection (MirAsync, MirBorrow, MirVerifier, SemanticClosure,
  NativeCallable, ClosureContext, SemanticFoundation*, CheckedArithmeticNative,
  ResidualCaptureNative, Projection*, OwnershipAgreement, BlockClosure, Backend,
  FactProducerGate, SourceSyntax, RuntimeCancellation, Ffi, ThreadNativeFixture,
  CallableIdentity, MustDropUse, SemanticExplanation) and the Phase A-migrated classes
  ThreadSpawnNative, ThreadCaptureCleanupNative, ThreadScopeNative,
  ThreadScopeCaptureNative, ThreadCrossing, ThreadBoundary, ThreadResultNative,
  RuntimeScope* (RuntimeScopeTests, RuntimeScopeNativeTests, RuntimeScopeDirectNativeTests)
  and NativeExecution; the base adds `closure-obligation/`.
  - Branch `9a605132` (built and granted): run `fb4a4e24`, 4272 results, 3873 passed, 399
    failed. Base `ced-base-6f4e` (integration `6f4e3550`): run `57fbbf78`, 4092 results,
    3693 passed, 399 failed.
  - Keyed exactly (a failed corpus case by the full path in its message, so xUnit's
    50-character truncation cannot merge two cases; an F# result by its full name): every
    one of the branch's 399 failures fails on the base with the same diagnostic IDs at the
    same positions; **0 branch-only failures**, and no base failure passes on the branch.
    They are 395 C19 SEM416 failures (memory-safety corpus 164, the F# Thread and Runtime
    native classes, FfiTests 41, NativeCallableTests 25, SemanticFoundationTests 20, ...)
    and four other base failures (OwnershipAgreementTests "the copy scalar set is the scalar
    identities of the table"; SemanticFoundationGenericTests "using selection has no local
    fallback or ambiguity", three rows). Classifier scratchpad `g5classify2.py`;
    record `.buk/impl-evidence/base-comparison-broad-6f4e.tsv` (ignored).
  - The first branch run of this selection (`8c1d65e4`, at `c484e6c8`) had two branch-only
    failures, both re-oracled (migration rows): `view-write-callable-obligation-set` and
    `g1b-rv-body-take-list-child-look` (with its borrow-matrix mirror).
  - Borrow-matrix mirrors (`tools/borrow-matrix.ps1 run -Path` over g1a, g1b, g1c, g1c2,
    g2c2, g5b, evidence and g12; 219 cases a side): base `.buk/borrow-matrix/ced-g5-base`
    (in `ced-base-6f4e`) and branch `.buk/borrow-matrix/ced-g5-branch`, both ok 115,
    false-rejection 51, wrong-diagnostic 50, unsupported 1, stale-known-failure 2. Every
    case has the same class, outcome and exit on both sides; one case differs in its
    diagnostics, `g1b/rv-body-take-list-child-look` (SEM206 + SEM144 on base, SEM206 +
    SEM416 on the branch, `ok` on both under its re-oracled verdict).
  - evidenceClaims regenerated from `fb4a4e24` (`.buk/impl-evidence/evidence-claims.json`;
    `evidence_claims.py` exit 0, every named test passed): storage-reclaim-corpus 46,
    must-drop-corpus 17, rejections-corpus 67, exactly-once-exits-windows 40,
    must-drop-cleanup-windows 4, verifier-tripwires 12, source-free-permission-windows 5;
    std.advanced-concurrency 5, std.async-core 1; state 86.
- **Focused READY run** (before the READY review; tree of `2c36e71d`): branch run
  `ac15cf99`, 2045 results, 156 failed, against base run `e3e7900c`, 1872 results, 156
  failed: 0 branch-only failures (the broad selection above supersedes it).
- **Earlier comparisons.** Phase B core `4fa675f0` against `ced-base-3e1d`: 0 branch-only
  failures (compare.py, compare_corpus.py). After the A33 merge (run `db368346`): one
  branch-only failure, FactProducerGateTests "borrow functions stay within the size
  ceiling", which A33's growth of `validExpandedCleanupInstruction` caused on the
  integration tip itself (fixed upstream at `a27c374a`, merged in `2eccbb82`), and the two
  A33 cells now migrated.
- **evidenceClaims**: generator `.buk/impl-probes/evidence_claims.py <trx> [out.json]`
  (ignored; modeled on RECURSIVE-STORAGE-001's). It maps the seven
  `CALLABLEENVDROP001.*` IDs, the two std rows and the `state:implemented` claim
  (storage-reclaim corpus + exactly-once oracles) to exact TRX names and fails on a missing
  or non-passing test. Draft from the focused run:
  `.buk/impl-evidence/evidence-claims-draft.json` (43, 17, 64, 40, 4, 11, 5; std 5 and 1;
  state 83 tests). The S3 run's TRX must regenerate it (corpus shard class names follow
  the case list).
- **Ledgers**: `status/language-capabilities.json` row `lang.callable-environment-disposal`
  (implemented; depends on `lang.mustdrop-use-static-cleanup` and `lang.ownership-modes`;
  blockers ASYNC-SCOPES-001 (K44) and CallableBox (the A35 blocker was removed at the ERA1
  merge, when O22 was added); seven
  evidence IDs);
  `status/stdlib-capabilities.json` `std.advanced-concurrency` and `std.async-core` gain
  `CALLABLEENVDROP001.must-drop-corpus` (states unchanged). The ledger schema has no notes
  field, so `lang.mustdrop-use-static-cleanup` is named by the new row's dependency only.
  `compiler-architecture.json` and `compiler-primitives.json`: no change (no file added).
- **Evidence bindings** (spec "Evidence bindings"): the panic-edge cells keep their paths,
  so `MUSTDROPPANICEDGE001.take-parameter-panic-edge-corpus` names are unchanged; the
  renamed F# tests (CheckedArithmeticNativeTests "... closure use registration",
  MirVerifierTests "must_drop closure locals require use ...", "constructor capture transfer
  ...") are not named by the CORECLOSURE001 IDs in the repository; their historical
  receipts are not re-certified (validation policy).

## Performance

- Numeric policy: Phase A measured (base 384a mirWork 9757663, importedBytes 13500167;
  branch 9757663 / 13500327, +160 for the projected `must_drop` flags). Final, after Phase B
  and the last merge (`pwsh ./tools/buk.ps1 numeric-policy -Strict -Output <json>`, both
  granted, 39 sources, 0 violations, compliant): base `6f4e3550` mirWork 9441660,
  importedBytes 13500167; branch `2c36e71d` mirWork 9441660 (unchanged), importedBytes
  13500327 (+160, the same projected flags). Limits unchanged (MaxMirWork 10000000).
  Records `.buk/impl-evidence/numeric-policy-base-6f4e.json` and
  `numeric-policy-phase-b.json` (ignored).
- bsum native size (`measure -Mode native -Manifest dogfood/bsum/buk.toml -BuildOut <dir>`):
  `Buk.Bsum.exe` 237,568 bytes on base `6f4e3550` and on the branch `2c36e71d`, as on the
  Phase A state (`3e1d`) and the Phase B core (`4fa675f0`): unchanged, as expected (bsum has
  no closures). The single wall-clock samples on the shared machine are not a claim.

## Flagship use (P3)

Checked on the merged base: the ten `.buk` sources of `dogfood/bsum`, `dogfood/Rift` and
`dogfood/Weave` contain no closure literal, no `func take` and no callable type (grep for
`||`, `func take`, `func(`: zero matches). No natural one-shot callback exists, so the
waiver "no natural use in flagship/dogfood" stands; the Std concurrency migration (CE7) is
the first real use.

## Found during implementation

- Fixed in the feature: MIR057 for a `use`-bound Take callable on a failure edge
  (`failure-edge-use`).
- Reported, not fixed here (integration):
  - A35: awaiting any suspending Take callable value was the internal MIR052; fixed on the
    integration branch (`f682e6b1`), O22 added at the ERA1 merge (row above).
  - A36: `Helpers.codegenReadySource`/`tryAdmitSemanticGenericUnchecked` reject a template
    closure with a Take capture of `T` (`func Hold[T](take t: T): i32 { return Drop([take
    t] || 1); }`) as "MIR079 invalid callable closure" at SemanticGeneric verification,
    while `bukc build` compiles and runs the same program (base `384a` identical). No cell
    depends on it; the OwnershipAgreementTests classification row keeps its MIR layer on
    non-generic types for that reason.
  - HIR048 for `job(x + 1)` on a `func take` parameter; MIR079 for a closure taking an
    imported `@must_drop` type with exported `@cleanup` across packages; stale locks (A32);
    the effect-walker gate (A31). A `Thread.Scope` body taking a `use`-bound resource is
    SEM174 for the capture (no verified disposition on Scope's failure edge).
- SEM173: a `must_drop` closure argument must follow an argument that can exit (the
  existing MustDrop transfer law; O14 binds `Big()` first). An unmarked storage closure is
  not an owned-disposition transfer there (`ownedDispositionShape` counts builtin storage
  owners), and the caller reclaims it when a later argument exits (O8, O9 pass).

## Open for the owner (final report)

CE2 and CE6 (flagged at design), CE7's AT4 amendment (decision log AT4 note).

## Phase A record

### Phase A items (spec "Two phases", amendments s2-N1, ced-final F1, K43a, K44)

| Item | State | Where |
| --- | --- | --- |
| `must_drop` prefix in `callable_signature` and declaration-shaped callbacks; contextual keyword | done | `Syntax.fs` (`CallableTypeSyntax.MustDrop`, `callableStart`, `declarationCallableStart`) |
| Annotated `use name: Type = expr;` (CE6) | done; a mismatch is SEM022, the `let` code (the spec's SEM025 was a slip; corrected in section 4) | `Syntax.fs`, `BodyBinding.fs` (`UseStatement` arm) |
| A `use` binding records its initializer as a `let` does (default-noop value proof and callable adoption follow a `must_drop` callable through `use`) | done (found by K43a: the default-noop alias row) | `BodyBinding.fs` (`UseStatement` arm) |
| SEM419 on `func`/`func change` | done | `TypeSyntaxBinding.finishCallableType` |
| `CallableContract.MustDrop`, `satisfies` widening, root helpers | done | `SemanticModel.fs` (`moveOnlyRoot`, `mustDropRoot`) |
| Catalog roots in every layer and their verifiers | done | `SemanticTypeCatalog.requestCallable`, `HirTypes`, `MirMaterialization`, `MirAsync`, `HirTypes`/`MirContracts` definition checks |
| Structural identity includes the flag | done | `StableIdentity.callableTypeIdentity`, `ProjectionIndexVerify.callableTypeIdentity` (+ `.fsi`), all callers |
| MIR `symbolicCallable` widening; shape matches include the flag | done | `MirValueVerification`, `MirFacts`, `HirTypes`, `TypeNormalization` |
| Type display prints `must_drop` after the scope | done | `TypeDisplay.fs` |
| Projection: `CallableShapeContract` record with the eighth flag; cohort `projection-20` | done | `ProjectionContracts.fs` and every reader |
| Root-bit rule (`ProjectedCallableRoots`), import derives roots | done | `ProjectionContracts.fs`, `ProjectionIndexVerify`, `ImportedTypeCatalog` |
| Environment classifier (CE4), used only by SEM418 | done | `OwnershipObligations.environmentCaptureObligation`; binder adapter `captureObligation` |
| SEM418 conversion owner and the "no canonical cleanup" variant | done; the help example is the expected type with `must_drop` when its display is source text, else the plain example | `BodyBinding.closureEnvironmentProblem`, `admitClosedWork` |
| SEM149 covers a live `must_drop` callable local (the unmarked-callable exemption no longer applies to it) | done (found by the `must-drop-overwrite-local` cell: the binder admitted the overwrite and HIR044 caught it) | `BodyBinding.fs` assignment arm |
| SEM019/SEM025 permission note | done | `BodyBinding.callablePermissionNotes` at the argument, store and assignment mismatches |
| Std header marking (CE7): Std.Thread and RuntimeHost | done | `lib/Std.Thread/src/thread.buk`, `lib/Std.Runtime/src/runtime.buk` |
| Runtime `Scope.Spawn` `requires W: MustDrop` | **reverted (K44)**: W binds the closure's environment type, so `Capacity(work)` could not be disposed of (SEM031/SEM170/SEM165, probes `k1`..`k3`); the base's SEM095 at the call stays, pinned by `runtime-scope-resource-child` | `runtime.buk`, `DeclarationContracts.trustedContract`, `BodyBinding` (`admitRuntimeWork` deleted) |
| Trusted-header rule (SEM306) for retained-callback-start, structured-callback-scope, structured-child-start, runtime-host-entry | done (runtime-scope-spawn half reverted, K44) | `DeclarationContracts.trustedContract` |
| Default witness disposal of a `must_drop` payload (CE5 D2) | done | `ConformanceBinding.defaultNoopImplementation` |
| HIR ownership visits the structured-scope primitive's operands | done | `HirOwnershipVerification.fs` |
| HIR tripwire (SEM418 twin) | done | `HirExpressionVerification` (`obligationClassTakeCapture`, `HIR079 unmarked callable closure takes an obligation-carrying capture`) |
| Shared MIR storage-owner predicate (no callable root in Phase A) | done; Phase B moved it to `MirFacts.fs` and added the callable root | `MirStorageOwners`; `MirTransforms`, `LayoutPlan`, MIR042, `MirFacts.storageReachableTypes` |
| `locks -Apply`, `grants` | done after every Std edit | |
| Docs | done for Phase A: callables (spelling row, the obligation permission, the erased contract, the CE7 sentence), grammar, syntax, generics, ownership (MustDrop roots, the `must_drop` value proof and witness disposal), memory-storage, native-threading, runtime-async, synchronization, foundation API (section 7 signatures and its Runtime sentence), compiler diagnostics (Callable environments table), HIR, MIR, projection-interface; decision log CE2/CE7/CE8 (K44) and the AT4 note; ASYNC-SCOPES-001 (K44 deferral) | Phase B added: callables (environment lifetime, storage reclaim), ownership (CE5 by type, callable storage owners), MIR, LLVM backend, diagnostics (SEM418 origins, SEM321 retired), decision log CE1-CE10 statuses, the ledgers, the spec status |
| Numeric policy before/after | base (`ced-base-384a`, granted): mirWork 9757663, importedBytes 13500167, compliant; branch: mirWork 9757663 (unchanged), importedBytes 13500327 (+160, the `must_drop` flag in the projected Std.Thread and RuntimeHost callable types), compliant. Limits unchanged (MaxMirWork 10000000, MaxImportedBytes 128 MiB). The earlier "before" file (mirWork 14654) was a non-compliant run before grants (37 unqualified sources) and is not a measurement | `.buk/impl-evidence/numeric-policy-after.json` |

### F# tests added in Phase A

| Test | Covers |
| --- | --- |
| SemanticClosureTests "SEM418 names the capture, its obligation path and the must_drop fix" | primary text, note label, help (source example and its fallback), field and callable paths, the "no canonical cleanup" variant |
| SemanticClosureTests "must_drop texts name the repeatable kind and the narrowing coercion" | SEM419 on both kinds, the SEM019 note, B8 canonical printing |
| MirVerifierTests "must_drop callable owners stay MustDrop to MIR verification" (marked and unmarked rows) | MIR treats a `must_drop` callable local as a MustDrop owner (provenance); the unmarked twin stays admissible |
| MirVerifierTests "an aggregate reaching a storage owner must be reclaimed on every exit" | MIR042 over the reaching set |
| MirVerifierTests "HIR rejects an unmarked closure type over an obligation capture" | the HIR tripwire |
| OwnershipAgreementTests "callable roots agree with the obligation permission in every layer" | MoveOnly/MustDrop roots in binder, HIR and MIR |
| ProjectionFormatTests "callable must_drop permission round-trips and keys the callable type" | flag round trip, distinct keys, roots |
| ProjectionHostileTests "callable must_drop permission and root bits cannot be forged in a projected type" | root bits both ways, flipped flag (BKI201) |
| ProjectionExecutionTests "callable must_drop permission is equal source free" | `must-drop-use-param` and `param-obligation` with and without the producer source |
| FfiTests "trusted callback start headers must carry the must_drop permission" | SEM306 for a forged unmarked header (`trusted-header-unmarked`) |

### Phase A evidence (K43b)

- Non-corpus selection (`(SemanticCore|Projection|HIR|MIR|BorrowCore|Query|StdCore|SourceSyntax|Semantics|Callable|AdvancedConcurrency|Async|Cleanup|MemorySafety|SharedWeak|FFI|HirVerifier|MirVerifier|Inference|Specialization|HKT|LLVM)&!Corpus`):
  base 3500 results, 442 failed; branch 3577 results, 443 failed. Keyed by test name:
  **0 tests fail on the branch only**; 439 fail on both with the same diagnostic IDs (C19
  SEM416 debt and its cascades, and the base failures below); 1 passes only on the branch
  (a MustDropUseTests row). StructuralFingerprintTests' sealed-phase goldens fail on both
  with byte-identical output, so they are base debt and were not recaptured. The other
  previously unclassified failures (lookalike support types, using selection, SEM149
  storage-owner rows, bind-only array conflicts, copy scalar set, effect walkers,
  CapsuleDispatch, FiniteScalarNative, Std.Kernel module lists, prelude imports, Linux
  link) fail on base identically.
- Corpus selection (`memory-safety/`, `borrow-fix-g1c*`, `borrow-fix-g5b/`, `panic-edge/`,
  `borrow-fix-g12/`, `closure-obligation/`, `callable-env-drop/`): base 2016 cases, branch
  2073. Keyed by case path, every failing migrated case reports the same diagnostics at
  the same positions as on base (all C19 SEM416), except the four fixed in this
  checkpoint (the `InvokeAfter` receiver, the two g12 `Pass` returns, the panic-edge
  position); the 56 new cells pass. Migrated fail cells whose first error on both is C19
  SEM416 cannot show their own diagnostic until that debt is repaired.
- Borrow-matrix mirrors (`tools/borrow-matrix.ps1 run` over g1a, g1b, g1c, g1c2, g2c2,
  g5b, evidence and g12; 219 cases): base and branch give the same class, outcome, exit
  and diagnostics for every case (ok 115, false-rejection 51, wrong-diagnostic 50,
  stale-known-failure 2, unsupported 1; 103 of the non-ok cases are C19 SEM416). Run
  directories `.buk/borrow-matrix/ced-g2-branch` and, in the base worktree,
  `ced-g2-base`. The g12 mirror edits came after this run.

#### Phase A green re-run (third writer)

- Focused re-run of the five post-run fixes and the slice's cells (filter: callable-env-drop/,
  panic-edge/, borrow-fix-g12/, structured-child-returned, SEM418/must_drop F# tests): 90
  tests, 85 pass; the 5 failures (`fail/borrow-fix-g12/return-mustdrop-ownedarray-capture`,
  `run/borrow-fix-g12/generic-{list,ownedarray}-closure-dropped`,
  `run/memory-safety/structured-child-returned-work`,
  `fail/memory-safety/structured-child-returned-work-beside-capture`) report exactly the
  base's positioned diagnostics (all C19 SEM416), confirmed by the same selection on the
  base (`ced-base-384a` run `b48f182c`; branch run `3f41e6bc`).
- g12 borrow-matrix mirrors (`.buk/borrow-matrix/ced-g3-g12`): ok 20, false-rejection 2,
  wrong-diagnostic 1; the three non-ok cases are the same C19 SEM416 as the corpus cells.
- `check` found one new catch-all over bound expression forms in `closureEnvironmentProblem`
  (FactProducerGateTests). Fixed at the owner: the SEM418 check now takes the closure's
  function id from its callers, which already match `BoundClosedThunk`, so no default arm
  remains; the Scope.Spawn closed-work extraction (an existing `rejects` site) was renamed
  in the allowlist. Gates and the slice's tests pass after the fix (run `463f4ae4`, apart
  from the base's effect-walker gate).
