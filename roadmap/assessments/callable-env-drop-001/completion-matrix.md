# CALLABLE-ENV-DROP-001 completion matrix

Status of 8 October 2026, at the first writer's rotation. The work is in progress
(Phase A). "Before" means the base: integration `19ad0512` merged into the slice
(`384a0288`). Nothing here is a landing claim.

## Phase A items (spec "Two phases", amendments s2-N1 and ced-final F1)

| Item | State | Where |
| --- | --- | --- |
| `must_drop` prefix in `callable_signature` and declaration-shaped callbacks; contextual keyword | done | `Syntax.fs` (`CallableTypeSyntax.MustDrop: TextRange option`, `callableStart`, `declarationCallableStart`) |
| Annotated `use name: Type = expr;` (CE6) | done | `Syntax.fs` (`UseStatement` gains `TypeSyntax option`), `BodyBinding.fs` (`UseStatement` arm: expected type, SEM022 mismatch like `let`) |
| SEM419 on `func`/`func change` | done | `TypeSyntaxBinding.finishCallableType` |
| `CallableContract.MustDrop`, `satisfies` widening, root helpers | done | `SemanticModel.fs` (`moveOnlyRoot`, `mustDropRoot`) |
| Catalog roots in every layer and their verifiers | done | `SemanticTypeCatalog.requestCallable`, `HirTypes`, `MirMaterialization`, `MirAsync`, `HirTypes`/`MirContracts` definition checks |
| Structural identity includes the flag | done | `StableIdentity.callableTypeIdentity`, `ProjectionIndexVerify.callableTypeIdentity` (+ `.fsi`), all callers |
| MIR `symbolicCallable` widening; shape matches include the flag | done | `MirValueVerification`, `MirFacts`, `HirTypes`, `TypeNormalization` |
| Type display prints `must_drop` after the scope | done | `TypeDisplay.fs` |
| Projection: `CallableTypeContract` is a record (`CallableShapeContract`) with the eighth flag; cohort `projection-20` | done | `ProjectionContracts.fs` and every reader (14 files) |
| Root-bit rule (`ProjectedCallableRoots`), import derives roots | done | `ProjectionContracts.fs`, `ProjectionIndexVerify`, `ImportedTypeCatalog` |
| Environment classifier (CE4), used only by SEM418 | done | `OwnershipObligations.environmentCaptureObligation`, `unboundedParameterShape`; binder adapter `captureObligation` in `BodyBinding.fs` |
| SEM418 conversion owner + "no canonical cleanup" variant | done | `BodyBinding.closureEnvironmentProblem` at the expected-type closure path, `admitClosedWork` (Thread.Spawn, structured spawn), `admitRuntimeWork` (Runtime Scope.Spawn); witnesses recorded in `BodyState.ClosureTakeCaptures` |
| Std header marking (CE7) incl. Runtime `Scope.Spawn` `requires W: MustDrop` | done | `lib/Std.Thread/src/thread.buk`, `lib/Std.Runtime/src/runtime.buk` |
| Trusted-header rule (SEM306) | done | `DeclarationContracts.trustedContract` (`mustDropWork`, `mustDropPermittedWork`) |
| Default witness disposal of a `must_drop` payload (CE5 D2) | done (untested) | `ConformanceBinding.defaultNoopImplementation`, `Binding.fs` caller |
| HIR ownership visits the structured-scope primitive's operands | done (needed by the marked Std.Thread.Scope) | `HirOwnershipVerification.fs` |
| Shared MIR storage-owner predicate (no callable root) | done | `MirModel.fs` `MirStorageOwners`; used by `MirTransforms` (`storageOwnerTypes`), `LayoutPlan`, MIR042 (`MirTypeFacts.StorageOwnerTypes`) |
| `locks -Apply`, `grants` | done | locks were already stale on the integration base (C19 edited dogfood); grants compliant |
| Numeric policy before/after | before recorded (`.buk/impl-evidence/numeric-policy-before.json`: mirWork 14654, importedBytes 366078); after pending |
| HIR tripwire (SEM418 twin) | pending | `HirExpressionVerification` closure verification |
| MIR055 / MIR042 forged tests | pending | `MirVerifierTests` |
| SEM019/SEM025 permission note | pending | the coercion mismatch sites |
| Message tests (SemanticClosureTests) | pending | |
| Projection tests (format round trip, hostile root bits, source-free execution) | pending | |
| Corpus cells | pending (design in `.buk/impl-cells/README.md`, ignored) | |
| Docs and ledgers | pending | |

## Migration rows

| Row | Phase | State |
| --- | --- | --- |
| Std-returned work helpers (`Discard`, `Consume`, `Invoke`, `InvokeWork`) and `Discharge[scoped must_drop func take(change ThreadScope[i32]) ...]` providers: 172 corpus/borrow-matrix files | A | done mechanically; fail-cell positions unverified (no corpus run yet); grep-to-zero check pending |
| The same in the 11 F# files, `Dispatch` helpers in ThreadSpawnNativeTests/ThreadCrossingTests | A | done |
| FfiTests `Trusted.Thread` mirror; AsyncExecutionTests and ProjectionConcurrencyTests `RuntimeHost` mirrors | A | done |
| ProjectionConcurrencyTests body callable expects `MustDrop = true` | A | done |
| CheckedArithmeticNativeTests "erased constants preserve closure use registration" | A | done (renamed, all rows run) |
| MirVerifierTests "must_drop closure locals require use on every terminal path" (+ `use` twin) | A | done |
| MirVerifierTests "interface dispatcher composes block capture disposition" | A | `must_drop` marked; still C19 SEM416 |
| MirAsyncTests "repeatable retained closure generations ..." owned row SEM166 | A | done; storage twin is Phase B |
| MirBorrowTests "Take capture disarms caller cleanup only at construction" | A | done (`use action: scoped must_drop ...`, pick `HirUse`) |
| MirBorrowTests "CodegenReady authenticates closure environment cleanup plans" | A | done; storage variant is Phase B |
| NativeCallableTests "independent packages ..." and "transferred callable captures ..." | A | done |
| ClosureContextTests "principal Take capture transfers a custom cleanup owner whole" | A | done |
| SemanticExplanationTests (two tests) | A | `Invoke` marked; explain-text expectations unverified |
| BlockClosureTests (two tests), NativeExecutionTests "whole call inference ..." | A | marked `must_drop` (catch-all rows) |
| panic-edge and g12 corpus cells and the g12 borrow-matrix mirrors | A | pending |
| SemanticFoundation(Native)Tests, ProjectionExecutionTests default-noop rows | B (CE5) | pending |
| MirAsyncTests "Take nested closures across await ..." | B | pending |
| A20 cells: `a20-struct-field` becomes SEM418 in Phase A (it must move now); the six Box cells and the run cell move in Phase B | A/B | pending |
| SEM321 next-statement carve-out cell | B | pending |
| Catch-all (SEM418/SEM419/SEM019 newly failing tests) | A | partial: the categories above were run; the remaining categories (`SemanticCore`, `Projection`, `HIR`, `MIR`, `BorrowCore`, ...) were running at rotation |

Known base debt: the C19 SEM416 failures (and their SEM170/SEM174 cascades, confirmed for
RuntimeConfigTests, RuntimeCancellationTests and the ThreadMixedCaptureCase rows by adding
`try`) are the integration writer's.

## Acceptance cells

All acceptance cells are pending. The Phase A cell list and its expected diagnostics are in
`.buk/impl-cells/README.md`; Phase B cells stay out of `tests/corpus` until Phase B.
