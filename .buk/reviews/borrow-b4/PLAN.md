# BORROW-B4 plan (phase 1)

Slice B4 of BORROW-STORY-001: BORROW-OWNERS-005 (one definition of Copy,
MoveOnly, MustDrop and the builtin ownership tables) and BORROW-OWNERS-006 (one
may-panic and one cleanup-safety definition); the audit's D7 ranks 2 and 4
(sections 9.1, 9.4, 9.8, 9.9), under BA4 as revised in section 12. Plus the B2
carry-over: `@cleanup` gets the same single cleanup-action predicate as defers.

Base: origin/main bdc42a65 (B1, B2, T1 landed). Phase 2 starts after B3 and M2
land: `git fetch origin; git rebase origin/main`, then this order.

## Observed today (worktree build at bdc42a65)

| Case | Today | Expected |
| --- | --- | --- |
| `@cleanup` with `self.Items.AsSpan()[..2]` | MIR054 internal error | SEM168 |
| `@cleanup` calling a plain `scoped func()` callable | HIR051 infrastructure error | SEM168 |
| `@cleanup` with `self.Value + 1` | SEM168 (binder; HIR's list would accept) | SEM168 |
| `@cleanup` with a runtime `self.Items[self.Index]` | SEM168 (B2's list entry) | SEM168 |
| `@cleanup` calling a helper that may overflow | SEM168 | SEM168 |
| `@cleanup` with `~x`, `&`, `==`; calling a `x & 255` helper | runs, 42 | runs, 42 |
| `Dup(Atomic[i32])` under `requires T: Copy` | SEM095 | SEM095 |
| `Dup(SmallList[i32, 4])` (source and source-free) | runs, 42 | runs, 42 |
| `Dup(span)`, `Dup(MutableSpan)` source-free | 42 / SEM095 | same |
| Copy-bounded `values[1]` of `[T; 2]` | HIR058 infrastructure error | runs, 42 |
| Copy-bounded take, field read, match binding, closure capture, defer read, take-then-use, payload twice, field twice | runs, 42 | runs, 42 |
| `view struct V { Items: [Handle; 0]; }` | builds | builds (the empty-array rule) |
| `Dup` of `[Handle; 0]` | runs, 42 | runs, 42 |

Most of these pass today; they are the regression guard for the consolidation
(the answer must not move when the copies become callers). The two internal
errors and HIR058 are the behavioural consequences. B1 already landed the
acceptance programs of BORROW-OWNERS-005 (`copy-bound-mutable-span`,
`copy-bound-token-holder`, `view-struct-must-drop-array`,
`view-struct-must-drop-nested-array`) and H-24 (`panic-edge-bit-not`,
`panic-edge-negate`); they stay green.

Found while probing, outside B4 (reported, not fixed here):
- A template dropping `take x: T` (`func Drop[T](take x: T) { }`) instantiated
  with a MustDrop `Handle` is MIR055 (internal error). The binder reads an
  unsubstituted `T` as "no cleanup" (proven absence), so the obligation is lost
  until MIR re-checks the application. The fix is a language rule (either a
  template may not drop an unbounded `T`, or the instantiation is checked like
  SEM095); it needs the owner. B4 makes the "unknown" answer explicit at every
  caller (below) but keeps each caller's current policy.
- `Dup` of a view struct of spans (`view struct One { A: Span[u8]; }`) is
  MIR061 in source and source-free builds: the generic-callable-result family
  B3 owns (its `generic-callable-result-struct` case).

## Definitions and their single owners

### 005: ownership (all in `OwnershipObligations.fs`, Buk.Semantics)

| Definition | Owner | Replaces |
| --- | --- | --- |
| `BuiltinOwnership` class per builtin identity (CopyScalar, CopyView, WriteToken, MoveOnlyValue, StorageOwner, ErasedInterface, SharedClaim, InlineCollection, InlineIterator): exhaustive match over `BuiltinTypeIdentity`, no wildcard | `OwnershipObligations.builtinOwnership` | the 9 Copy-scalar lists, the 4 MoveOnly tables' literals, the MustDrop-root literals of the materialization tables, `builtinObligation`'s storage set |
| Copy scalar | `OwnershipObligations.isCopyScalar builtins typeId` and `isCopyScalarKey` (stable key) | `TypeDefinitions.dispositionCopyBuiltin`, `HirTypes.fs:1329`, `HirAuthority.fs:113`, `MirFacts.fs:190`, `MirFacts.fs:1040`, `MirMaterialization.fs:1867`, `MirLowering.fs:55`, `ProjectionTypeIndex.fs:694`, `ProjectionDeclarations.fs:129` |
| Ownership representation of a type kind: `OwnershipRepresentation = Builtin of identity * payloads | ErasedInterface | Opaque of representation | Declared` | one adapter per layer catalog (below), each an exhaustive match over that layer's kind union | the 9 kind-to-shape mappings |
| Copy shape and cleanup shape of a representation | `OwnershipObligations.copyShape`, `cleanupShape` | the per-adapter `DispositionAggregate`/`CleanupAggregate` assembly |
| The proven Copy bound | `CopyBounds` (private case; `CopyBounds.concrete` for a monomorphic context, `CopyBounds.proven` only from the owning admission: binder `GenericBounds`, HIR `CopyBoundTypes`, MIR `copyBoundTypes`, projection `copyBound`) | raw `Set<TypeId>` bounds and every `Set.empty` bound |
| Copy query | `OwnershipObligations.isDispositionCopy bounds isCopyScalar tryShape root` (bounds required, no `isBuiltin` callback) | unchanged traversal |
| MustDrop query | `OwnershipObligations.requiresCleanup unknown tryShape root`, where `tryShape` returns `CleanupShape | CleanupUnknown` and the caller names its unknown policy (`UnknownRequiresCleanup` or `UnknownHasNoCleanup`) | the silent `None -> ()` |
| Zero-length fixed array | stays the core rule, now stated in `copyShape`/`cleanupShape` and `tryStructuralObligation`: `[T; 0]` holds no element, so it is Copy, has no obligation and is not MustDrop whatever `T` is | the rule inherited implicitly |

MustDrop, StorageReclaim and cleanup eligibility stay distinct: `cleanupShape`
takes no storage flag; the HIR `includeStorage` variant becomes a separate
named StorageReclaim query (`requiresOwnedDisposition` keeps its one caller).

Per-layer adapters (explicit, tested for agreement):

| Layer catalog | Adapter | Its callers after B4 |
| --- | --- | --- |
| binder `SemanticTypeDefinition` | `TypeDefinitions.ownershipRepresentation` | `TypeDefinitions` (`builtinShape` flags, `applicationObligation`, `dispositionCopyDefinition`, `cleanupAggregate`), `DeclarationCompletion.isStructurallyCopy`/`isMustDrop`, `BodyBinding.isCopy`/MustDrop, `FunctionSummaries.dispositionCopyUnder`, `ProjectionDeclarations.opaqueAccessContract` |
| HIR `HirTypeDefinition` | `HirTypeDefinition.ownershipRepresentation` (HirModel.fs) | `HirTypes` (Copy, MustDrop, materialization flags), `HirAuthority`, `MirLowering` (it lowers HIR) |
| MIR `MirTypeDefinition` | `MirFacts.ownershipRepresentation` | `MirFacts` (Copy, cleanup, `summaryDispositionCopy`), `MirMaterialization` (Copy, materialization flags) |
| projection contracts | `ProjectionTypeIndex` shape from the template key's identity | `projectedDispositionCopyUnder` |

Decisions (recorded in the commit; public ones sent to the coordinator):
- **SmallList**: the value rule is the majority's: Copy iff its payload is Copy
  (inline storage, "exactly like a native array", arrays.md). `HirAuthority` and
  `ProjectionDeclarations` read it as non-Copy today and join the majority. The
  representation's `MoveOnlyRoot = true` stays (the `@cleanup` Take-self
  invocation check reads it); the Copy rule of `InlineCollection` ignores it.
- **View, Span and the raw pointers** are Copy at the projection trust boundary
  too (`ProjectionTypeIndex` had no shape for them).
- **Allocator / erased interfaces**: not Copy, no obligation (unchanged).
- **Unknown obligation**: explicit per caller, current policy kept (MirLowering
  requires cleanup; the others none). The generic-drop hole above goes to the
  coordinator.

### 006: effects

| Definition | Owner | Replaces |
| --- | --- | --- |
| `PrimitiveEffect` class (Total, CheckedArithmetic, CheckedIndex, CheckedCapacity, CheckedStep, ClaimCount, ScratchExhaustion, ProcessArgument) with `mayPanic`, `mayTrap`, `allocates` | `PrimitiveEffect` in `Effects.fs` | the answers of the 7 may-panic lists and 3 SEM168 lists |
| Operator to class, per IR | `BoundOperation` (BoundFlow.fs), `HirOperation` (HirModel.fs), `MirOperation` (MirModel.fs): exhaustive over each operator union, plus the effectful expression kinds (ListAdd on a List, ScratchAllocator) | the literal lists |
| Cleanup-action safety (`@cleanup` and defer, SEM168) | binder `FunctionSummaries.cleanupActionSafe = infallible && effectSafe noalloc && bodyExitSafe no_panic no_trap`; HIR and MIR the same conjunction over their own walkers | `cleanupSafeCore`'s partial panic/alloc list; HIR `cleanupBodySafeCore`'s list; MIR `cleanupFunctionSafeCore`'s list |

The cleanup walkers keep only transitive infallibility (no `fails`, no `fail`,
callees and interface slots infallible); panic, trap and allocation come from
the exit and effect walkers, which classify primitives through the table.

Answers where the lists disagree today (audit 9.4):
- BitNot: total (B1 fixed the binder; the table pins it).
- GetDisjointMut, SplitAt, prefix, suffix, slices, runtime fixed-array index:
  CheckedIndex, may panic in every layer (HIR046 and MIR's `no_panic` verifier
  missed some).
- Arithmetic `+ - * / % << >>` and negation: may panic in every layer (HIR's
  SEM168 list accepted `a + b`).
- ScratchAllocator: may panic (the binder's exit check said so; SEM170 and
  HIR046 missed it).
- ProcessArgument: may trap (HirFacts' answer; the binder's `no_trap` missed it).
- Shared.Retain/Downgrade, Weak.Upgrade: may panic (ClaimCount), unchanged.

## Adapters deleted or kept

| Adapter | Fate | Reason |
| --- | --- | --- |
| `HirTypes.dispositionCopyWithFacts`, `dispositionCopyCoreWithFacts` | delete | empty-bound wrappers (the 62 sites) |
| `MirFacts.isDispositionCopyType` | delete | empty-bound wrapper |
| `ProjectionTypeIndex.projectedDispositionCopy` | delete | empty-bound wrapper |
| `FunctionSummaries.dispositionCopy` (empty `available`) | delete | empty-bound wrapper (`[]`) |
| `TypeDefinitions.dispositionCopyBuiltin` | delete | a Copy-scalar list |
| `MirFacts.summaryDispositionCopy`, `MirMaterialization.dispositionCopyCore` | keep as callers of `MirFacts.ownershipRepresentation` | textual clones become one call each; their catalogs differ (`body.Types` vs concrete types) |
| `HirTypes.isMustDropWithFacts`, `MirFacts.requiresCleanup`, `DeclarationCompletion.isMustDrop`, `BodyBinding` MustDrop | keep as layer entry points | each reads its own catalog; the shape comes from the adapter and the core |
| `HirTypes.dispositionCopyUnderWithFacts`, `MirFacts.isDispositionCopyTypeUnder` | keep, take `CopyBounds` | the layer entry points of the Copy query |
| every `_visiting`/discarded first parameter of `isCopy`, `dispositionCopy`, `retirementCopy`, `isMustDrop` | delete | the 147 (154) `Set.empty` literals |
| `FunctionSummaries.cleanupSafeCore` list | reduce to infallibility | B2 backlog F1 |
| MIR panic seed `MirFacts.valueHasCheckedIndex` | keep, classify through `MirOperation` | it is a traversal |

## Edits in files outside lane B (call-only, BA4)

- `src/Buk.Mir/MirBorrow.fs:3197`: `isDispositionCopyType` becomes
  `isDispositionCopyTypeUnder … CopyBounds.concrete` (MIR borrow-checks
  monomorphic bodies). No other MirBorrow edit.
- MIR verifiers (not lane-M files): `MirValueVerification`, `MirFlowVerification`,
  `MirCleanupVerification`, `MirCallContracts`, `MirContracts`, `MirFacts`,
  `MirMaterialization`, `MirLowering`, `MirTransforms` (panic summary only if it
  lists operators): pass the body's `CopyBounds` / call the adapters.
- HIR verifiers (`HirOwnershipVerification`, `HirCallContracts`,
  `HirBorrowedFacts`, `HirFacts`, `HirAuthority`): pass `context.CopyBoundTypes`
  as `CopyBounds` and call the adapters.
- Projection (`ProjectionTypeIndex`, `ProjectionDeclarations`): call the catalog.
- Not touched: `Relations`, `MirDisjointness`, `MirRelationInference`,
  `HirRelations`, `BoundaryRelations`, relation projection, and the
  access-summary walk of `FunctionSummaries` (M2's).

## Order of edits (phase 2)

1. Rebase on origin/main (B3, M2). Rebuild; rerun the staged cases (B3 may turn
   HIR058 green).
2. 006 first (smaller, removes two internal errors):
   `Effects.fs` table; `BoundOperation`, `HirOperation`, `MirOperation`;
   callers `BodyBinding` (SEM170), `FunctionSummaries` (`bodyExitSafe`,
   `cleanupActionSafe` for `@cleanup` and defers, infallibility walk),
   `HirOwnershipVerification` (HIR046), `HirCallContracts` (exit, cleanup),
   `HirFacts.exitFacts`, `MirCallContracts` (exit, cleanup), `MirFacts`
   (panic seed). Build; 006 corpus cases.
3. 005 catalog: `OwnershipObligations` (classes, representation, shapes,
   `CopyBounds`, tri-state cleanup); the four layer adapters; replace the
   Copy/MoveOnly/MustDrop adapters and the three materialization tables.
   Build; corpus.
4. 005 bounds: delete the wrappers and the discarded parameters (compiler-guided,
   file by file); thread `CopyBounds` to every verifier site; MirBorrow's one
   call. Build; corpus.
5. Tests: move the draft `OwnershipAgreementTests.fs` into `tests/Buk.Tests/`
   (fsproj, test-affinity rule `Slice=semantics`); add the BA4 gate as an
   xUnit test (`OwnershipDefinitionGateTests`: denylist of Copy-scalar lists,
   operator panic lists and kind-to-ownership matches outside their owners;
   `CopyBounds.concrete` and `CopyBounds.proven` only at allowlisted call
   sites; the allowlist can only shrink). The harness architecture step is
   suspended under BA5 and the full suite runs at the story's end, so an
   xUnit test is the enforceable form now.
6. Focused tests: `OwnershipAgreementTests`, `OwnershipDefinitionGateTests`,
   `GenericCopyBoundTests`, `SemanticFoundationOwnershipTests`,
   `MustDropUseTests`, `SharedWeakTests`, `CheckedArithmeticSemanticTests`,
   `HirVerification*`, `MirVerification*`, `CapsuleDispatchTests`; corpus;
   `borrow-matrix run` (whole set) against main.
7. Review (three buk-reviewers, foreground) with the corpus in the background;
   fix blocking findings; land by fast-forward.

## Tests staged in phase 1 (committed)

Corpus:
- fail/memory-safety: `cleanup-runtime-index`, `cleanup-add`,
  `cleanup-span-prefix` (MIR054 today), `cleanup-callable-call` (HIR051 today),
  `cleanup-calls-panicking-function`
- run/memory-safety: `cleanup-total-operations`, `cleanup-calls-safe-function`
- fail/generics: `copy-bound-atomic`
- run/generics: `copy-bound-small-list`, `copy-bound-take-parameter`,
  `copy-bound-field-read`, `copy-bound-match-binding`,
  `copy-bound-take-then-use`, `copy-bound-case-payload-twice`,
  `copy-bound-struct-field-twice`, `copy-bound-array-element` (HIR058 today),
  `copy-bound-closure-capture`, `copy-bound-defer-read`,
  `copy-bound-empty-must-drop-array`
- check/memory-safety: `view-struct-empty-must-drop-array`

Source-free (matrix probes, phase 2 turns them into an F# test in
`GenericCopyBoundTests` on both paths): `Dup` of a Span (42), a MutableSpan
(SEM095), a SmallList (42); a Copy-bounded Take (42).

F# (draft, `.buk/reviews/borrow-b4/draft/OwnershipAgreementTests.fs`): the
catalog covers every identity with the audit's classes; the Copy-scalar set;
the binder, HIR and MIR kind adapters agree on every kind (reflection pairs the
isomorphic union cases, test-only); the three operator adapters agree on every
operator; the operators the audit found disagreeing have one answer.
