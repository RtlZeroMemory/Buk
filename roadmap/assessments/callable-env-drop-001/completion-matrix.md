# CALLABLE-ENV-DROP-001 completion matrix

Status of 8 October 2026, third writer, Phase B checkpoint at rotation. Nothing here is a landing
claim. "Base" means the slice's base: integration `19ad0512` merged into the slice
(`384a0288`), built in a separate worktree (`ced-base-384a`) and run with the same
selections as the branch.

**Checkpoint state (third writer).** Phase A is implemented and green against the base:
no test fails on the branch only (K43b selections below), and the five fixes made after
those runs were re-run (see "Phase A green re-run"). `format` is applied. `check` passes
every step except one architecture gate, OwnershipDefinitionGateTests "the effect walkers
classify operators only through the primitive effect table" (`BoundFlow.fs`, which this
slice does not touch), which fails on the base identically. `test -Affected` cannot
narrow (`Syntax.fs` and the integration base's Std.Kernel edits require the full suite).

## Phase B checkpoint (third writer, at rotation)

**Merges and Step 0.** The branch merged `origin/slice/era1-integration-001` twice (merge
commits): at `8ce6c44e` (A23/A24 placement, A25, A27; commit `3e1dedb6`) and at `a709a625`
(A12-A14, A28-A33, A33 included; commit `cc644aa1`). Step 0's prerequisite re-run on the
first merged base (probes `.buk/impl-probes/s0*.buk`, the appendix A shapes as written):
A-1 42, A-2 42, A-3 42, A-4 SEM349 @ 27:9 at the `await` (A24's located rejection), A-5 42,
P15 42, P16 42. Phase B is unblocked.

**Phase B implemented (commits `b6469340`, `694f5bbd`).**
- Step 2: `classifyType` makes an unmarked `func take` StorageReclaim and a repeatable callable
  none; `CallableEnvironmentObligation` is deleted. The CE5 value proof
  (`OwnershipObligations.expressionObligationFree`) uses the CE4 classifier (a type parameter
  fails closed in DeclarationCompletion, which has no MustDrop scope).
- Step 3: SEM321 deleted with its machinery (`requireDischarge`, `storedClosureProblem`,
  `storedClosureResult`, `owningClosureEnvironment`, `BoundFlow.owningClosureCandidates`/
  `movedLocal`/`storedComponents`, `LocalBinding.CallableEnvironmentObligation`, A31's
  `binaryStoresOperand` whose one consumer it was); `canImplicitlyRetire` admits unmarked
  callables in the binder, `HirTypes` and MIR (`retirable`); CE5 by type in
  `ensureDefaultNoopConformance` and in `ProjectionConformanceVerify`'s default-noop check.
- Step 4: `MirStorageOwners` (moved from MirModel into MirFacts.fs) gains the callable root
  (`CallableContract.storageRoot`); `MirFacts.storageReachableTypes` (the verifiers' set),
  MirTransforms, MIR042 and LayoutPlan's `StorageTypes` read it; closure plans reclaim an
  unmarked callable capture (`Reclaims`) and keep an action for a `must_drop` one; MIR079
  rejects a semantic action in an unmarked closure's plan and accepts an unmarked callable
  capture either reclaimed or disposed of by a moved `use` registration (one of the two).
  MirAsync cancellation reclaims follow `storageOwnerTypes`; T9 holds through
  `retiredByActions` (a rollback `MirCallableCleanup` retires the operand).
- Step 5: `LlvmCleanup.reclaimValueWith` reclaims a callable through
  `dischargeCallableEnvironment` (the one route; `emitClosureCleanup`'s inline copy deleted);
  LayoutPlan's cleanup children skip empty fixed arrays, as the shared closure does.
- Found and fixed in the feature: MIR057 internal error for a `use`-bound Take callable on a
  failure edge (`MirCallContracts` now reads the expanded `MirCallableDischarge`); before,
  `failure-edge-use` was MIR057 on the base and on Phase A.
- Partial moves: the binder rejects moving `h.W` out of a Holder with a storage sibling
  (SEM124, BF-G4A), pinned by the fail cell `invoke-field-sibling`; `h.W()` is not callable
  syntax (SEM105).

**Early review folds (impl-early-s1/s2/s3).** Done: SEM418 checks every capture for a
canonical cleanup first and fails closed on a missing capture record (s1 F1, s2 F5.5; cells
`cleanup-order-*`); parameter and struct-field origins for SEM418's note (s1 F2, s2 F6; tests
pending); no doubled note prefix; `callableStart` looks ahead for `func` (s1 F3; the
identifier cell extension is pending); CE9 at projection admission (s2 F4; forgery test
pending); projected callable roots from the contract (s2 F5.1); one reaching closure for
LayoutPlan (s2 F5.2); MirStorageOwners in MirFacts (s2 F5.3); the witness comment (s2
F5.4); `CallableIdentityFlags` replaces eight positional bools (s2 F5.6); the five Std run
cells (s3 F1: `thread-spawn-resource`, `thread-scope-child-resource`, `discharge-default`,
`runtime-host-policy`; `thread-spawn-not-started` is covered by ThreadNativeFixtureTests
"Thread rejected Work cleans captured resource without invoking body", which counts the
cleanup on platform and allocation start failures, since a corpus run cannot force a start
failure); a counted cleanup cell (`must-drop-counted-cleanup`, Shared/Atomic counter); B3's
List instance; the A33 cell `must-drop-use-across-panic`. Pending: see the handoff
(`.buk/rotation/handoff-g4.md`).

**Phase B cells.** 57 run and 56 fail cells under `callable-env-drop/` pass (run
`fa2fb7d6`, 113/113, before `must-drop-use-across-panic`, which ran 42 as a probe). "Before"
for every cell on the Phase A state (`ced-base-3e1d` = `3e1dedb6`, run `ebdc4e91`):
`.buk/impl-evidence/phase-b-cells-before.txt`. K39 shapes exited 103 there (`param-drop`,
`param-drop-nested`, `param-conditional-false`, `holder-field`, `call-result-unused`,
`discard`, `var-overwrite`, `generic-drop`, `generic-container`, `generic-take-capture-list`);
A20 shapes and the storage variants were SEM321; `failure-edge-use` MIR057 and
`cleanup-order-resource-first` MIR079 (internal errors); `cleanup-order-thread-spawn`
compiled (a capture without canonical cleanup was admitted into Thread work);
`discharge-default` SEM144. The Std cells, the async Copy cells and
`async-call-result-storage` already passed on the Phase A state. `erased-interface-owner` is
N/A: `Box[erased I]` is unimplemented (only borrowed `erased I` parameters exist), so no
owned erased interface value can hold a callable; B9 likewise N/A unless erased callable
types parse (unchecked).

**Last comparison.** Broad focused selection (callable/closure/MIR/projection/foundation
F# classes and the closure corpus dirs) on the Phase B core: branch `4fa675f0` against base
`08dda8ed` (`ced-base-3e1d`): 0 branch-only failures after the note-prefix test update
(compare.py and compare_corpus.py).

## Phase A items (spec "Two phases", amendments s2-N1, ced-final F1, K43a, K44)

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
| Shared MIR storage-owner predicate (no callable root) | done | `MirModel.fs` `MirStorageOwners`; `MirTransforms`, `LayoutPlan`, MIR042 |
| `locks -Apply`, `grants` | done after every Std edit | |
| Docs | done for Phase A: callables (spelling row, the obligation permission, the erased contract, the CE7 sentence), grammar, syntax, generics, ownership (MustDrop roots, the `must_drop` value proof and witness disposal), memory-storage, native-threading, runtime-async, synchronization, foundation API (section 7 signatures and its Runtime sentence), compiler diagnostics (Callable environments table), HIR, MIR, projection-interface; decision log CE2/CE7/CE8 (K44) and the AT4 note; ASYNC-SCOPES-001 (K44 deferral) | Phase B adds storage reclaim (sections 0 and 2), CE5's by-type default, SEM321's retirement and the ledgers |
| Numeric policy before/after | base (`ced-base-384a`, granted): mirWork 9757663, importedBytes 13500167, compliant; branch: mirWork 9757663 (unchanged), importedBytes 13500327 (+160, the `must_drop` flag in the projected Std.Thread and RuntimeHost callable types), compliant. Limits unchanged (MaxMirWork 10000000, MaxImportedBytes 128 MiB). The earlier "before" file (mirWork 14654) was a non-compliant run before grants (37 unqualified sources) and is not a measurement | `.buk/impl-evidence/numeric-policy-after.json` |

## Migration rows

| Row | Phase | State |
| --- | --- | --- |
| Std-returned work helpers and `Discharge[scoped must_drop func take(change ThreadScope[...]) ...]` providers: corpus and borrow-matrix files | A | done. Grep-to-zero (patterns: every `Name(take x.Work` call with `,` or `)` after it resolves to a local `func Name` whose parameter list spells `must_drop`; `Discharge\[scoped func take\(change ThreadScope`): 173 `.buk` files with 362 calls and 11 F# files with 60 calls, 0 unmarked receivers; 0 unmarked providers. One receiver the first pattern missed (`InvokeAfter(take failure.Work, change value)` in `fail/memory-safety/structured-child-returned-work-beside-capture.buk`) was migrated in this checkpoint |
| The same in the F# files, `Dispatch` helpers in ThreadSpawnNativeTests/ThreadCrossingTests | A | done |
| FfiTests `Trusted.Thread` mirror; AsyncExecutionTests and ProjectionConcurrencyTests `RuntimeHost` mirrors | A | done |
| ProjectionConcurrencyTests body callable expects `MustDrop = true` | A | done |
| CheckedArithmeticNativeTests "erased constants preserve closure use registration" | A | done; the three rows pass (base: the old name, one 42 and two SEM321 rows) |
| MirVerifierTests "must_drop closure locals require use on every terminal path" (+ `use` twin) | A | done; passes |
| MirVerifierTests "interface dispatcher composes block capture disposition" | A | `must_drop` marked; fails on base and branch alike (C19 SEM416) |
| MirAsyncTests "repeatable retained closure generations ..." owned row SEM166 | A | done, passes; the storage twin is Phase B |
| MirBorrowTests "Take capture disarms caller cleanup only at construction" | A | done, passes |
| MirBorrowTests "CodegenReady authenticates closure environment cleanup plans" | A | done, passes; the storage variant is Phase B |
| NativeCallableTests "independent packages ..." and "transferred callable captures ..." | A | done, pass |
| ClosureContextTests "principal Take capture transfers a custom cleanup owner whole" | A | done, passes |
| SemanticExplanationTests (two tests) | A | done, pass (explain over `must_drop` sources) |
| BlockClosureTests (two tests), NativeExecutionTests "whole call inference ..." | A | marked; fail on base and branch alike (C19 SEM416) |
| ResidualCaptureNativeTests `captures` group (moved to Phase A by K43a) | A | done: `use action: scoped must_drop func take(): i32 = ...`, nested `Invoke(must_drop func take action())`; the group now stops at the base's C19 SEM416 (`List[Resource].Create` without `try`), as on base |
| SemanticFoundationNativeTests "default noop callable evidence is exact owned environment evidence" (K43a) | A | done, passes |
| SemanticFoundationTests "generic lexical conformance matches nested callable contracts exactly" (K43a) | A | done, passes; the repeatable `LookWork` row stays unmarked (SEM419) |
| ProjectionExecutionTests "default noop capability is authenticated and equal source free" (K43a) | A | done, passes: library `Work` marked, `Resource`'s cleanup exported (an importer cannot see a private `@cleanup`, so the capture has no canonical cleanup there, as `use` is SEM165), the SEM299 row on a local unmarked type; the by-type row is Phase B |
| panic-edge cells | A | done: `run/panic-edge/implicit-take-capture-consumed-first.buk` 42; `fail/panic-edge/implicit-take-capture-across-call.buk` SEM170 moved from 22:59 to 22:69, the same `PanicBefore(flag)` token (the line gained `must_drop `) |
| g12 cells and their three borrow-matrix mirrors | A | done: `type Work = must_drop ...`; `Pass` forwards with `return take work;` (the MustDrop return law, SEM120 otherwise, as for a `@must_drop` struct on base); `return-mustdrop-ownedarray-capture` uses `use w: Work = ...`; the two run cells stop at the base's C19 SEM416 as on base; mirrors byte-identical apart from headers |
| `fail/closure-obligation/a20-struct-field.buk` | A | moved to `fail/callable-env-drop/a20-struct-field.buk`: SEM418 at the `take items` entry (base: SEM321 @ 23:25) |
| The six A20 Box cells and the A20 run cell | B | done: moved to `run/callable-env-drop/a20-*.buk` (exit 42; SEM321 before), `closure-obligation/` deleted |
| SemanticFoundationTests "generic lexical conformance ..." invocation-mode row | B | done: CE5 admits a repeatable payload by type, so the row now asks the provider question in the other direction (a repeatable provider does not serve a `must_drop` Take payload, SEM144); a by-type row binds |
| The `Reclaims` plan assertions (MirAsyncTests "Take nested closures across await ...", MirBorrowTests storage variant), MirAsyncTests repeatable storage twin, MirVerifierTests "constructor storage transfer ..." comment, CE5's by-type ProjectionExecutionTests row | B | pending (handoff g4) |

## Acceptance cells

Before = the base compiler (`ced-base-384a`), recorded per cell in
`.buk/impl-evidence/phase-a-cells-before.txt` (ignored). After = this checkpoint. A cell
whose program uses `must_drop` or an annotated `use` does not parse on the base (SYN, or
SYN078 for the annotated `use`). Before, for the cells that parse: `param-obligation`,
`param-resource-explicit`, `callkeep-obligation`, `inferred-capture`,
`let-immediate-invoke`, `precedence-environment`, `spawn-like-unmarked`,
`template-permitted-capture` and `type-parameter-unbounded` compiled (the obligation was
admitted into an unmarked type); `let-obligation` and the four `payload-element-obligation`
cells were SEM321; `a20-struct-field` was SEM321 @ 22:25; `shared-capture` was an internal
error (HIR046); `precedence-repeatable`, `precedence-escaping`, `type-parameter-literal`
and `runtime-scope-resource-child` already gave their diagnostics; the run cells
`capture-free`, `copy-borrow-captures`, `move-only-capture`, `must-drop-identifier` and
`generic-take-capture-scalar` already ran 42.

### Phase A fail cells (`tests/corpus/fail/callable-env-drop/`)

| Cell | After (header, all passing) | Before |
| --- | --- | --- |
| `param-obligation` | SEM418 @ 21:18 | see "Before results" |
| `param-resource-explicit` | SEM418 | |
| `callkeep-obligation` | SEM418 | |
| `payload-element-obligation-{union,tuple,box,list}` | SEM418 each | |
| `let-obligation`, `let-immediate-invoke`, `use-annotation-obligation` | SEM418 | |
| `inferred-capture` | SEM418 at the body's `take r` | |
| `nested-must-drop-capture` | SEM418 "through callable 'job'" | |
| `shared-capture` | SEM418 | |
| `no-canonical-cleanup` | SEM418, "no canonical cleanup" variant | |
| `type-parameter-unbounded` | SEM418 | |
| `type-parameter-literal` | SEM299 | |
| `spawn-like-unmarked` (B6) | SEM418 | |
| `template-permitted-capture` | SEM418 at the template | |
| `a20-struct-field` | SEM418 | |
| `precedence-repeatable` / `-escaping` / `-environment` / `-frame-escape` | SEM227 / SEM299 (the escaping rule) / SEM418 / SEM351 | |
| `narrowing-coercion` | SEM019 with the note | |
| `narrowing-assignment` | SEM025 with the note | |
| `change-slot-invariance` | SEM019 | |
| `invariant-list` | SEM019 | |
| `let-must-drop` | SEM166 | |
| `must-drop-falls-through` | SEM170 at the exit (the spec row said SEM166; corrected) | |
| `must-drop-panic-edge` | SEM170 at `x + 1` (the program binds `let y = x + 1;` before `job()`; `job(x + 1)` hits the base's HIR048, reported) | |
| `must-drop-overwrite-local` | SEM149 | |
| `must-drop-overwrite-field` | SEM203 | |
| `must-drop-unbounded-generic` | SEM095 | |
| `must-drop-fallible` | SEM174 | |
| `conformance-drops-permission` | SEM100 (the existing conformance-signature mismatch) | |
| `repeatable-must-drop-{look,change}` | SEM419 | |
| `extern-must-drop` | SYN106 with the parser's recovery cascade (SYN107, SYN108, SYN109, SYN009), the same cascade as `scoped` there | |
| `prefix-order-{noalloc,repeated}` | SYN179 with its recovery cascade (SYN180, SYN181) | |
| `use-annotation-mismatch` | SEM022 | |
| `use-annotation-scalar` | SEM164 | |
| `runtime-scope-resource-child` (K44) | SEM095 at the `Spawn` call | SEM095 at the same place |

`var-widening` is not a separate cell: an unannotated closure-literal `var` is SEM299,
an annotated one is the adopted form `narrowing-assignment` covers, and a `must_drop`
`var` is SEM166 first, so the widening direction cannot be written. The `escape-*`
cells (storage captures escaping) and `discharge-must-drop-slot` are Phase B.

### Phase A run cells (`tests/corpus/run/callable-env-drop/`), all exit 42

`must-drop-use-param`, `must-drop-invoke-first`, `must-drop-forward`,
`must-drop-use-local`, `must-drop-generic`, `must-drop-widening`,
`obligation-carrier-capture`, `type-parameter-permitted` (an unscoped `Job`: a scoped one
is SEM299 through `Hold`'s result, and the generic passes it on, since `use` of a bounded
`W` is SEM165), `capture-free`, `copy-borrow-captures`, `move-only-capture` (N3),
`must-drop-identifier` (B7), `generic-take-capture-scalar` (B3, `i32`).
`must-drop-aggregate` needs SEM321's retirement (Phase A still reports SEM321 for a
closure stored in a field) and moves to Phase B with the other storage and A20 cells.

### Moved by K44 to ASYNC-SCOPES-001 (deferral verdict NEW)

`runtime-scope-child`, `runtime-scope-capacity`, oracle O24.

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

## Evidence (K43b)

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

### Phase A green re-run (third writer)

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

## Base bugs found (reported to the coordinator; not fixed here)

- HIR048 "invalid storage transfer placement" (internal error) when a `func take`
  callable parameter is invoked with an argument that may panic (`job(x + 1)`); base and
  branch alike.
- MIR079 "invalid callable closure cleanup plan" (internal error) for a closure that takes
  an imported `@must_drop` type whose `@cleanup` is exported, across packages; base and
  branch alike.
- Locks stale on the integration base (C19 edited dogfood without relocking); regenerated
  here.
- OwnershipDefinitionGateTests "the effect walkers classify operators only through the
  primitive effect table" fails on the base (`BoundFlow.fs`: 1 site outside the owner), so
  `check` cannot pass on this base.

## Open for the owner (final report)

CE2 and CE6 (flagged at design), CE7's AT4 amendment (decision log AT4 note).
