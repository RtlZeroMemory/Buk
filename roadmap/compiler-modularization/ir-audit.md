# HIR, MIR and analysis: independent refactor design input

**Active handoff: CORE-ARCH-001 at `b53f2ebc`.** The [reconciliation](reconciliation.md) owns current source/state, declaration-completion changes and partial-feature scope; [source anchors](source-anchor-map.json) translate this component's historical observed-source ranges. The component's earlier audit statements are historical, not a requirement to finish the old five feature groups or new publication evidence. The [plan](plan.md) and [saved goal](../autonomous-product-execution-goal.md) own execution.

Status: future refactor proposal, not implementation or publication evidence. No repository writes, builds, tests, Git operations or executor messages were performed for this report. The deferred five feature groups keep their relative order after CORE-ARCH-001. This report does not change a capability ledger or claim a current capability complete.

Anchors below identify the observed source captured in `compiler-architecture-plan/observed-source/src/`, relative to `F:/Buk`. The parent inventory owns content hashes. `bc232367` was the named publication baseline; the observed working tree is not represented as a clean export of that commit. Ranges are inclusive, with function identifiers as the durable relocation key. Re-resolve anchors against the eventual implementation base before editing.

Read: AGENTS.md; project-state/compiler-architecture and relevant language-capability rows; roadmap; workflow/validation; both Buk source standards and F# standard; compiler/hir.md and compiler/mir.md; CORE-QUERY-001; actual HIR/MIR models, verification, materialization, borrow, provenance, async, transforms and query callers. Applied Ponytail: existing domain algorithms stay; no new assembly, dependency, optimizer, visitor framework or generic graph framework.

## 1. The intended end state

Keep the eight existing production assemblies: Buk.Base, Buk.SourceSyntax, Buk.Project, Buk.Semantics, Buk.Mir, Buk.Codegen, Buk.Backend.Llvm, Buk.Compiler. HIR stays in Buk.Semantics; relation solving and all MIR states stay in Buk.Mir. No new IR package or assembly. Keep one source/HIR/MIR/backend route.

Replace `Hir.verifyCore`'s approximately 10,800-line captured environment with finite type, relation, call-contract, expression, ownership and execution analyses, orchestrated by one HIR admission owner. Replace `MirCore.verifyUncheckedWithWork`'s approximately 8,900-line captured environment with contract, cleanup, value and CFG invariant families, orchestrated by one MIR verifier. The extraction unit is a semantic invariant and its state, not an arbitrary line count. Neither original mega-closure is an acceptable final destination under a new filename.

Raw transformation workers operate on the existing `HirProgram`/`UncheckedMir` schema. Only the admission owner creates an opaque phase wrapper. Each wrapper retains its exact current proof strength: SemanticGeneric is initially a trusted-lowering witness; final VerifiedCodegenReady is checked output. MIR's five phase markers remain states of that one schema. Ordinary `Pipeline` and `Hir` entry points remain thin deliberate public facades; no `Legacy`, `V2`, old/new parallel implementations, forwarding compatibility modules or second verifier survives settlement.

### Existing dependencies that matter

- `Mir.fs:10826-10860`: SemanticGeneric verification invokes `materializeApplicationsWithWork`, `materializeFunctionsWithWork`, and `inferMaterializedRelationsWithWork`.
- `MirTransforms.fs:652-1318`: instantiation invokes the verifier on both sides and performs materialization between them.
- `MirBorrow.fs:8-81`: borrow diagnostics duplicate effective-body materialization and invoke `verifyBoundaryLoans`; the file opens `MirCore`.
- `MirBorrow.fs:216-227`: suspension diagnostics instantiate and prepare specialization through `MirTransforms`.
- `Mir.fs:1210`, `16216`: authority/phase verification invokes `MirAsync.cleanupAuthority`/`frameValid`.
- `MirModel.fs:704-705`: accepted wrappers are declared in the schema file, but constructors are used in Mir.fs and MirTransforms.fs. Moving records while merely widening those constructors to `internal` would not establish a sole owner.
- `Mir.fs:22698`: `lower` currently constructs SemanticGeneric directly after VerifiedHir lowering. It does **not** run `verifyUncheckedWithWork`; full source validation occurs when instantiation begins. A design must not describe the present generic wrapper as independently MIR-verified.
- `Hir.fs:4089-4111`, `4474-4492`: current HIR verification normalizes inferred relations, callable move-only classification and conformance associated relations; verification is not currently a pure predicate over its input.

## 2. Concrete HIR owner map

All proposed paths below are under `src/Buk.Semantics/`. Records describe facts, not a bag of callback functions. Names of proposed entry functions are prescriptions; existing identifiers are listed separately.

| Current Hir.fs range / exact anchors | Final owner | Responsibility and boundary |
|---|---|---|
| 1-551: HirUnaryOperator through HirProgram; HirExpression.children 196-229; HirPrimitiveAuthority 470-527 | HirModel.fs | Existing schema and finite expression-child enumeration. No syntax/binder storage and no VerifiedHir constructor. Keep exact public type identities. Authority-construction access must not be widened by the move. |
| 556-646: closureEnvironmentTypes, expressionStops, conditionCanReturn; 1743-1812 bodyLocals; 12679-12819 bodyTypes/bodyClosureFields/bodyCallTargets/bodyInterfaceCalls | HirFacts.fs | Read-only IR inventories and control-exit facts. Reuse HirExpression.children; no universal visitor/rewriter. Collectors must include closure/callable/atomic/await children where their contracts require them. |
| 647-1040: capturePrimitiveAuthority, sealPrimitiveAuthority, extendPrimitiveAuthority | HirAuthority.fs | Trusted primitive/runtime-link/C-export/identity/import-header capture and authenticated extension. Extension checks the old seal; it must never become a generic reseal of caller supplied HIR. |
| 1041-1742: lowerConversion, lowerCallFailure, lowerPattern, lowerExpression, lowerStatement, lowerTypeDefinition, lower, createUnchecked | HirLowering.fs | Bound-to-HIR construction and test raw construction. Retain left-to-right semantics, origins and semantic IDs. Raw output, not authority to make VerifiedHir. Existing capture call is routed only through the trusted lowering/extension owner. |
| 2115-2888: application indexes, selectExactConformanceIn, substitute, materializedApplications, structuralChildren, moveOnlyTypes, relationTypes | HirTypes.fs | `prepareTypes`: bounded canonical type/application interpretation and structural predicates. Reuse Specialization and SemanticTypeGraph. It computes immutable preliminary HirTypeFacts from raw declarations without depending on inferred body summaries. |
| 2899-4493: inferRelations, inferProgram, relation convergence, incompleteExclusiveSummary, normalizeAssociatedRelations, final normalized program | HirRelations.fs | `normalizeProgram`: source relation/access inference, exact associated-descriptor normalization, rejection of nonconvergence. Consumes preliminary type facts, returns normalized HirProgram + relation errors; no VerifiedHir. Pinned summaries remain assertions; body behavior is independently checked below. |
| 4494-5355: identity counts, validBoundaryPath/Descriptor, disposition classifications, validType, opaque/erased/hidden-type checks, emptyCaseUpdateType | HirTypes.fs | `indexNormalized` and type/identity/shape checks over normalized HIR. Call the earlier type owner again after normalization; no back-edge from HirTypes into HirRelations. Explicitly distinguish preliminary and normalized facts in local variable names/types. |
| 5356-6101: effectiveBody, importedCleanup, summaryCalls/dependencies/dependents, cleanupBodySafe, bodyExitSafe, bodyNonBlocking, bodyEffectFacts, effectBodySafe, solveBooleanSummary | HirCallContracts.fs | One HIR call graph and finite cleanup/Panic/Trap/noalloc/pure/nonblocking summaries. Each invocation owns its mutable worklists/caches and freezes results. Imported declarations are authenticated inputs, not assumed local bodies. |
| 6102-6413: analyzeDisposition, invocationDependencies, verifiedDispositionSummaries, invalidTakeFailureDispositions | HirCallContracts.fs | Derive per-parameter fallible-Take outcome facts using existing OwnershipObligations.resolveTakeFailureDispositions. Preserve direct calls, interface targets, invoked captures and per-exit differences. |
| 6414-7041: callSignatures/roles/relations/access/dispositions, callExecutions, unsafe/runtime-host facts, invalidEffectMetadata, invalidInterfaceMetadata | HirCallContracts.fs | Canonical call-contract facts and their assertions. Type substitution comes from HirTypes; normalized relations come from HirRelations. No expression-verifier dependency. |
| 7042-7662: validOrigin, definitions/cleanup inventories, validFunctionApplicationMetadata, validImportedFunctions, exactCleanupOwners | HirTypes.fs for signature/application checks; HirFacts.fs for inventories; HirVerification.fs for duplicate/cross-domain admission decisions | Preserve malformed-list cardinality checks before indexing and deterministic first-error order. These are explicitly split by named helper, not copied to all consumers. |
| 7663-7932: completeOwnerPattern, consumesCompleteOwner, validTransferExpression/Statement, invalidTransferPlacement | HirOwnershipVerification.fs | Whole-owner transfer and exact cleanup ownership placement. Consumes type and call facts; no mutable state supplied by HIR lowerer. |
| 7933-8138: verifyPattern, validConversion, capturedFailures, crossingFactTable, validUnsafeEvidence/Call | HirExpressionVerification.fs | Typed pattern/conversion/evidence admission. Current verifyingBody and usedUnsafeCalls become an explicit body-local check context, never a program-global cursor reset between bodies. |
| 8139-10079: mutually recursive verifyExpression / verifyCondition | HirExpressionVerification.fs | Preserve this real recursive semantic pair in one file. Type/call/value checks and contextual condition bindings. No split-by-AST-case plugin registry. |
| 10080-10515: expressionRoot, retiresLocal, verifyStatements, verifyFailureExpression/Statements | HirExpressionVerification.fs | Statement/control typing and typed failure barriers, using that same expression/condition checker. |
| 10516-10642: verifyEmptyCaseUpdates | HirOwnershipVerification.fs | Empty-case reconstruction and destination survival proofs, invalidated by intervening changes. |
| 10643-11853: ownershipExpression/Core, ownershipStops, captureOwnership, verifyCleanupExpression/Core, verifyCleanupStatements, verifyOwnershipStatements, verifyDeferredLiveness | HirOwnershipVerification.fs | Distinct explicit body-local ownership and cleanup states. Keep failure-capture stack semantics, continuing-edge joins, Change restoration and deferred lifetime checks. Returned summaries are immutable. |
| 11854-12033: valueCycles, boxReachableTypes, closureEnvironmentOwners, scopedCarrier, invalidScopedCallableEscape, invalidTypeDefinition | HirTypes.fs | Structural cycles, storage and scoped-carrier legality; consume the actual closure inventory from HirFacts, not spelling or copied imported classification. |
| 12034-12360: executionCallsExpression/Statement, callableExecutionExpression/Statement, inferredExecutions, runtimeHostEntries, invalidExecutionMetadata/NestedRuntimeHost/AwaitSemantics | HirCallContracts.fs | Execution equations and runtime-host summary closure via existing Execution owner. Expression/statement enumeration builds equations without calling verification. |
| 1813-2114 authority checks; 12361-12674 first-error chain and per-body admission; type VerifiedHir at 552 | HirVerification.fsi + HirVerification.fs | Sole admission. Sequence prepareTypes → normalizeProgram → indexNormalized → call summaries → domain checks → each body expression/ownership checks → opaque VerifiedHir. Keep executable/library policy flag exact. |
| 12820-13041 exitFacts; 13042-end fingerprint/dump; verify/value/accessor public names | HirFacts.fs receives raw-program exit-fact analysis; Hir.fs remains public facade and rendering | Hir.exitFacts unwraps admitted HIR and calls raw fact analysis. No raw helper may create an accepted wrapper. Fingerprinting retains output semantics until separately measured/stable-key work is authorized. |

Declare the shared immutable fact record types in HirFacts.fs, before the owners that construct/check them. `HirTypeFacts` contains maps/sets for types, templates, applications, arrays, fields, cases and structural classes. `HirCallableFacts` contains exact signatures, contracts and solved summaries. `HirBodyCheckState` is instead declared privately at its checking owner and contains only the current body, unsafe-call consumption and local ownership/cleanup scopes. Do not carry the original closure as one giant record: type facts do not retain mutable inference caches; call facts do not retain the entire previous HirProgram or binder context; body state never survives admission.

The normalization dependency is deliberately acyclic: HirTypes has `prepareTypes` and `indexNormalized`, both independent of relation inference; HirRelations calls the first owner's functions; HirVerification calls HirRelations and then HirTypes again. A second verifier or normalization callback injected upward is unnecessary.

## 3. Concrete MIR owner map

All proposed paths are under `src/Buk.Mir/`. Keep MirDisjointness.fs, Relations.fs, MirModel.fs, Provenance.fs and MirAsync.fs as real existing owners. Rename/delete Mir.fs after every live section has moved. Keep MirTransforms.fs as the raw transformations owner and Pipeline.fs as the external phase API facade.

| Current source range / anchors | Final owner | Responsibility / explicit dependencies |
|---|---|---|
| Mir.fs 25-485: isDispositionCopyType, borrowReachableTypes, ExactConformanceSelection, selectExactConformance*, valueHasCheckedIndex, blockHasCheckedIndex, crossingFactsForType, nativeThreadTemplateAuthority, conformanceApplicationRecipes | MirFacts.fs | Canonical MIR structural/type/conformance facts. Uses Semantics domain helpers and MirModel only. The conformance matching work bound remains explicit. Authority captures may consume these facts, never vice versa. |
| Mir.fs 1326-1390 mapWithWork/instructionsWithWork/snapshotSources/snapshotSource/initializationDescriptor; 2454-2567 instructionValues/terminatorValues/closureCaptureParameters; 6579-6626 selectInterfaceMethod/interfaceCallSubstitution | MirFacts.fs | Finite MIR inventories, snapshot and closure-capture indexing, interface signature lookup. Reuse MirValue.children. `mapWithWork` stays a small MIR-local operation, not a new generic library. |
| Mir.fs 486-1325 captureEventEffectAuthority, refreshUnsafeEvidence, verifyEventEffectAuthority | MirAuthority.fs | Source/authenticated identities, effects, cleanup and unsafe authority preservation. Depends on MirFacts and MirAsync.cleanupAuthority. No dependency on transforms or full verifier. Capture at the trusted initial lowering boundary, validate subsequent changes; never blindly recapture transformed authority. |
| Mir.fs 1391-2453 inferWithWork/infer | MirRelationInference.fs | Infer source/result/store boundary relations with explicit caller call-resolution facts. Its origins, joined facts and poison-state worklists are per-function and not solver-global. |
| Mir.fs 9896-10174 inferMaterializedRelationsWithWork / inferMaterializedRelations | MirRelationInference.fs | Interprocedural materialized-body relation closure. It receives already materialized functions and does not call materialization. Keeps maxNodes=16384, maxEdges=65536, maxDequeues=1048576, maxValueVisits=1048576 until separately justified policy migration. |
| Mir.fs 8368-8938 substituteStructuralType, structuralTypeSubstitutionWithWork, resolveAppliedConformanceTarget, materializeApplications* | MirMaterialization.fs | Raw application/type substitution over exact existing IDs and recipe mappings. Uses MirFacts and Semantics; no verifier or phase wrapper. |
| Mir.fs 8939-9895 materializeFunctions* | MirMaterialization.fs | Raw function recipes, local/field/case remapping, snapshot specialization, concrete Copy obligations and relation-inference calls. Depends on MirRelationInference, not vice versa. |
| Mir.fs 12-21 BorrowStoreGraph; 2568-6578 verifyBoundaryLoans, including graphFor/recoverBorrowValues/originalSources | MirBorrow.fs | One MIR-to-RelationInput owner plus borrow diagnostics. Keep the real borrow graph/loan pipeline together; no unrelated raw-pointer proof merger with Provenance. Rename internal analyzeFunction only when all callers change together. See finite substeps below. |
| Existing MirBorrow.fs 8-81 boundaryConflicts | MirBorrow.fs | Its orchestration obtains an effective-body snapshot through the one raw MirMaterialization + MirRelationInference route, then passes it to loan analysis. Preserve current invocation counts; do not coalesce verifier and diagnostic executions or add an effective-body cache. No dependency on MirVerification or MirTransforms. |
| Existing MirBorrow.fs 88-215,229-end relation explanations/sourceOrigins/borrowConflictOrigins | MirBorrow.fs | Diagnostic projection from immutable facts and authenticated source origins. Presentation cannot select a different borrow rule. |
| Existing MirBorrow.fs 83-87 public wrapper;216-227 suspensionConflictsWithWork | MirAdmission.fs / Pipeline.fs | Typed unwrapping and staged suspension diagnostic orchestration move above raw transformations. This removes the MirBorrow → MirTransforms edge. |
| Mir.fs 6627-8367 verifyValue | MirValueVerification.fs | One MIR expression-shape/type/authority checker. Takes typed immutable type/call/CFG facts and per-program-point state; it does not construct CFG facts or mutate the verifier's work queue. |
| Mir.fs 10183-10205,10778-10817 snapshots;11405-12277 invalidGenericMetadata;12278-13072 indexes/boundary/access/source metadata | MirContracts.fs | MIR application/type/interface/signature/identity/source shape admission and facts. Materialization supplied by coordinator; no mutation of body while checking it. Source proof comparison remains an independent authority check. |
| Mir.fs 14701-15900 interface/opaque/erased/hidden metadata, type cycles, storage/scoped carrier checks | MirContracts.fs | Remaining type and dispatch contract invariants. `invalidConcreteInterfaceTarget` is a fact/check exported to MirValueVerification, not a callback from the flow checker. |
| Mir.fs 13073-13694 functionRelations, exactConformance, analyzeTakeDisposition, verifiedTakeDispositions | MirCallContracts.fs | Concrete per-parameter fallible-Take outcome analysis. Reuses OwnershipObligations resolution algebra, independently reconstructs outcomes from MIR operations. |
| Mir.fs 13695-14650 summaryCalls, cleanup/drain/exit/effect/nonblocking caches, solveBooleanSummary, callableTargetSafe, panicFunctions/panicSlots | MirCallContracts.fs | One MIR call graph with finite behavioral summaries and panic signatures. No shared HIR precomputed truth accepted as proof. |
| Mir.fs 10206-10777 verifyCleanupFlow;10861-11404 transfer/retirement placement;14651-14700 cleanup/local owner roles | MirCleanupVerification.fs | Static cleanup stack and exact owner/disposition verification. Returns protected-at-exit and discharged-at-instruction facts consumed by flow verification. These facts come from the MIR being admitted, not Primitive's producer plan. |
| Mir.fs 15900-16116 program-level rejection chain, effective function construction and cleanup result collection;10175-10182 verifier signature;19110-19111 unchecked convenience entry | MirVerification.fs | The single coordinator `verifyWithWork`; preserve phase-first legality and deterministic diagnostic precedence. No raw transform execution besides effective generic materialization. No accepted wrapper constructor. |
| Mir.fs 16117-16396 per-function async/provenance gates;16397-16832 local/CFG/dominance/invoke-result indexes | MirFlowVerification.fs | Build/check immutable MirFunctionFacts for a function, then run value/flow checks. Calls MirAsync.frameValid, Provenance.verifyFunction and MirBorrow.analyzeFunction; it does not trust their producer caches. |
| Mir.fs 16833-17497 assignment/ownership/case-fact joins, verifyForm, invoke arguments, callAuthority, ownership/initialization/storage helpers | MirFlowVerification.fs; verifyForm/value-shape helpers in MirValueVerification.fs | The flow owner computes incoming state and delegates exact value checks. `MirFunctionFacts` is declared in MirFacts, so value verification does not import the flow module. Call authority uses the existing Relations solver. |
| Mir.fs 17498-19053 simulate instruction/terminator semantics;19054-19109 worklist, exit and unreachable-block checks | MirFlowVerification.fs | Split the closure into named `checkInstruction`, `checkTerminator`, `mergeIncoming`, `verifyControlledExit`, and `verifyFunction` functions with explicit MirFlowState. Retain source-order transfer, fresh invoke-owner claim accounting, definite assignment, case refinements, all success/failure/Panic/Trap edges and unreachable shape checks. No global state machine framework. |
| Mir.fs 7-11 BlockDraft;19113-21785 lowerFunction;21786-22697 lower program/maps/source authentication | MirLowering.fs | HIR → raw SemanticGeneric MIR and source-origin correspondence, using VerifiedHir public access. Keep the mutually recursive lowerExpressions/lowerPlaceOperands/lowerExpression/lowerCondition/lowerExpressionRaw chain within this owner, split only independent plan/CFG helpers. Block drafts and temporary allocators are local to lowering. |
| Mir.fs 22698 direct wrapper construction;22702-end tryAdmit* | MirAdmission.fs | Sole accepted-wrapper construction and hostile mutation-test routes; see construction detail below. |
| MirTransforms.fs 10-651 resolveInterfaceCalls; raw transformation bodies in652-1318,1331-1476,1495-3140 | MirTransforms.fs | Raw instantiate/prepare-specialization/primitive/codegen rewrites. Inputs are builtins + immutable authority/facts + raw MIR; outputs are raw candidate plus narrowly specified authority updates/conflicts. No MirBody pattern match, no verifier call, no VerifiedCodegenReady constructor. |
| MirTransforms.fs verify/authority/constructor shells at652,1309-1330,1331-1344,1477-1510,3072-3081,3085-3100,3131-3153;3237-3252 | MirAdmission.fs | Preserve source/output phase admission around the raw workers; fingerprint and accepted-value accessors live with the opaque wrappers. Mutation tests preserve original sealed authority and return rejection/success evidence, never a forged accepted wrapper. |
| MirTransforms.fs 3154-3236 unsafeLocations;3253-end dump | MirAuthority.fs for unsafe location checks; Pipeline.fs for rendering/facade | No general unsealing/resealing operation. Dump only admitted output through ordinary accessors. |
| MirAsync.fs 1-203 finite value/invoke/cleanup helpers;203-1320 closure flow, plan, frameValid;1321-end rewriting/prepareSpecialization/primitive | MirAsync.fs | Keep one stackless frame-plan semantic owner. Producer functions and consumer `frameValid` remain separate functions with separate state. Reuse common finite MIR child/terminator enumeration where already equivalent; no move of async semantics to backend. |

### The borrow extractor remains one owner, with explicit internal stages

Do not replace `verifyBoundaryLoans` with a 4,000-line closure whose state is now hidden in an object. `MirBorrow.fs` has these concrete internal stages (source Mir.fs anchors):

1. `indexFunction` (2583-2688): local/store facts, canonical instruction points and CFG edges. Every PointId belongs to this function analysis.
2. `inferAffineFacts` (2689-2922): branch conditions and authority-change invalidation, bounded disjointness input. Reads CFG; returns facts by point.
3. `indexBoundaryCalls` (2923-3322): place paths, snapshot origins, exact call/associated relations and entry values.
4. `collectLoans` (3323-3669): fresh loan/reservation/backing/claim IDs, compiler loans, stored-view paths.
5. `recoverStoredOrigins` (3671-4482): BorrowStoreGraph, reaching stores, stable allocation origins, exact returned/stored callback values. Recovery graph cache is per analysis, indexed by current FunctionId and never crosses a query generation.
6. `forwardLoans` (4483-5440): loans through carriers, originalSources cache, releases, unknown provenance and authority conflicts. Cache keys include the exact current loan and carrier place; bounded forwarding work remains checked.
7. `verifyBoundaryExports` (5441-5911): caller-relative event rebasing, returned loans, exclusive/disjoint summaries and carrier lifetime validation. A returned summary cannot hide a store.
8. `solveAccesses` (5912-6578): uses/accesses/crossing/suspension/Shared releases → one RelationInput → Relations.solve → conflicts. `RelationInput` is an immutable analysis result, never a reusable mutable solver object.

Initially these can be functions in MirBorrow.fs; a second borrow file is justified only if a concrete typed dependency remains too large. There is no separate solver per primitive, crossing mode or diagnostic.

## 4. The compile order, including actual cycle resolution

Buk.Semantics's existing prefix through EntryPoint.fs remains in exactly its current order:

```text
Diagnostics, Query, Builtins, SemanticContext, Effects, Ffi, Execution,
AtomicSemantics, SemanticModel, Meta, SemanticTypeGraph, OwnershipObligations,
FfiTreaty, ScopedRuntimeDomain, Concurrency, Ownership, Hkt, Specialization,
FfiBinding, FfiHeader, SignatureBinding, Binding, EntryPoint
```

Replace the current single `Hir.fs` compile item with this nonempty sequence, then preserve the projection suffix:

```text
HirModel.fs
HirFacts.fs
HirAuthority.fs
HirLowering.fs
HirTypes.fs
HirRelations.fs
HirCallContracts.fs
HirExpressionVerification.fs
HirOwnershipVerification.fs
HirVerification.fsi
HirVerification.fs
Hir.fs
ProjectionContracts.fs
ProjectionApiDiff.fs
ProjectionEncoding.fs
Projection.fs
```

`HirFacts.exitFacts` accepts raw HirProgram; only the public facade requires VerifiedHir. This avoids a facts → admission → facts cycle. HirOwnershipVerification directly uses the earlier HirExpressionVerification.verifyCondition with the explicit per-body expression-check context. Existing ownership checks call that condition binder for owning bindings through negation, conjunction/disjunction, match, if and while (observed Hir.fs10942,10962,10978,11073,11084,11622,11670). Preserve those repeated checks, diagnostic order and body-state timing. HirExpressionVerification never imports HirOwnershipVerification. Move a shared *read-only fact extraction* such as capturedFailures or expressionRoot to HirFacts only if both actually use it; do not duplicate condition semantics or export a callback merely to remove this legitimate one-way dependency.

Buk.Mir final explicit compile list:

```text
MirDisjointness.fs
Relations.fs
MirModel.fs
MirFacts.fs
Provenance.fs
MirAsync.fs
MirAuthority.fs
MirRelationInference.fs
MirMaterialization.fs
MirBorrow.fs
MirContracts.fs
MirCallContracts.fs
MirCleanupVerification.fs
MirValueVerification.fs
MirFlowVerification.fs
MirVerification.fs
MirLowering.fs
MirTransforms.fs
MirAdmission.fsi
MirAdmission.fs
Pipeline.fs
```

Declare `MirTypeFacts`, `MirCallFacts`, `MirFunctionFacts`, and the immutable cleanup-analysis result in MirFacts.fs. Their fields are existing IDs/maps/sets/records; mutable MirFlowState and work queues remain private to their owner. `MirBorrow` accepts the already materialized effective body/facts and never calls MirTransforms. MirMaterialization is independent of verification and wrappers. MirVerification may call MirMaterialization to interpret SemanticGeneric recipes; MirTransforms may call that same raw materializer. MirAdmission calls both verifier and raw transformer. `MirContracts` declares checks consuming immutable MirCallFacts, but does not call MirCallContracts. Its dependent interface checks run only after MirCallContracts has solved those facts: current `invalidConformanceTarget` at 15170-15217 uses disposition/effect/exit summaries, so it cannot be eagerly run during initial type indexing. The same two-step index-then-check discipline applies to HIR checks using solved call facts. This is the concrete cycle solution:

```text
MirRelationInference → MirMaterialization
MirMaterialization + MirBorrow + domain checks → MirVerification
MirMaterialization + MirAsync → MirTransforms
MirVerification + MirLowering + MirTransforms + MirBorrow → MirAdmission
MirAdmission → Pipeline
```

Arrows mean “compiled earlier and used by.” No dependency inversion interface, function registry, late-bound verifier callback, module rec, or second verification entry implementation is required.

## 5. Enforceable wrapper and authority construction

### VerifiedHir

Move `VerifiedHir` from HirModel into `HirVerification.fs` with its sole union-case construction. `HirVerification.fsi` declares `type VerifiedHir` abstract and exports only verification functions plus value/entry-policy access. The `.fsi` hides representation from later compilation units, including test friends. Earlier raw modules cannot mention it because it has not yet been declared. Hir.fs provides the retained public names by direct forwarding. Do not expose `createVerified`, an internal unchecked constructor or an abstract `unit -> VerifiedHir` callback.

### MirBody and VerifiedCodegenReady

Move the two types out of MirModel to MirAdmission.fs. MirAdmission.fsi exposes abstract `MirBody<'phase>` and `VerifiedCodegenReady`, exact typed phase transitions and read-only accessors. MirTransforms/MirBorrow/MirVerification compile earlier and operate on raw data; they cannot construct or destructure these wrappers. MirAdmission owns the trusted VerifiedHir-to-SemanticGeneric construction and all checked phase transitions. Pipeline compiles after the signature and cannot access representation.

Preserve generic lowering's signature and admission timing: `lower` consumes VerifiedHir, performs trusted lowering and captures source authority, then creates MirBody<SemanticGenericState>. The first full SemanticGeneric MIR check stays at the beginning of instantiateWithWork, before materialization; checked output follows. Do not introduce lower-to-Result, an extra full verification pass or silent verification elision as part of this refactor. A future evidence-backed change to this contract is a separate repair/performance decision.

| Boundary / wrapper | Exact proof carried | Sole construction/check route after move |
|---|---|---|
| HirProgram | Raw semantic representation; may be forged by tests or assembled for verification | HirLowering/raw constructors; no accepted claim |
| VerifiedHir | Normalized HIR passed existing executable/library verification | HirVerification.verify/verifyLibrary |
| MirBody<SemanticGenericState> immediately after lower | Produced by trusted lowering from VerifiedHir, with captured source/primitive/effect authority; not yet full independently checked MIR | MirAdmission.lower invokes raw MirLowering using VerifiedHir, captures authority, constructs the wrapper |
| Instantiation input | Generic source authority and full SemanticGeneric MIR checks succeed before raw materialization | MirAdmission.instantiateWithWork calls MirAuthority and the one MirVerification |
| MirBody<InstantiatedState>, <SpecializedState>, <PrimitiveState> | Existing source/target phase and authority checks succeed around the existing raw transform | Corresponding MirAdmission phase function, unchanged check timing |
| VerifiedCodegenReady | Primitive input and CodegenReady output plus retained authority satisfy existing checks | MirAdmission.codegenReadyWithWork only |
| Forged unchecked/test candidate | No accepted authority regardless of its Phase field | Mutation route retains original authority and returns unit/error; authority-free CodegenReady success remains refused |

`tryAdmitSemanticGenericUnchecked`, `tryAdmitInstantiatedUnchecked`, `tryAdmitCodegenReadyUnchecked` are test mutation routes: unwrap a real accepted value inside MirAdmission, forge raw candidate, retain the original sealed authority, invoke the one verifier, return unit/error. Raw `tryAdmitUnchecked` must continue refusing successful authority-free CodegenReady admission (`MIR064`). These routes never return forged accepted IR.

### Other seals

`HirPrimitiveAuthority`, `SourceMapProof`, and EventEffectAuthority are not interchangeable with the accepted wrappers. Preserve their original producer/extension checks. In particular HirAuthority.extend cannot reseal source identities, MirAuthority cannot rebuild authority from a forged candidate, and Primitive's legitimate cleanup-plan update must be compared with source-derived obligation facts and independently verified output.

The existing HirPrimitiveAuthority/SourceMapProof declaration placement has a separate representation issue: they occur inside raw schema dependencies. Do not claim that moving them to a plain namespace file makes their constructors module-private. If the root program tightens those seals at the language-access level too, their model/signature/producer must be co-located with the relevant construction code, or their raw program wrapper must move with the seal. Do not solve this by widening an unsafe constructor or generating a second trusted DTO. The phase wrapper layout above is immediately enforceable without that additional model reshaping.

## 6. Shared facts versus independently checked behavior

Share `HirExpression.children` / `MirValue.children` and narrowly typed instruction/terminator enumeration. Share SemanticTypeGraph, OwnershipObligations' algebra and Copy classifier, Execution's lattice/fixed point, Specialization's exact prerequisite/selection rules, Concurrency's crossing-shape solver, AtomicSemantics' authenticated memory-order rules and MirDisjointness' bounded affine domain. Keep stage-specific adapters for HirTypeDefinition and MirTypeDefinition. These are the same semantics over different representations; no third generic “IR node” family is needed.

Keep these consumer checks independent of producers:

| Producer result | Consumer invariant / mutation that must fail |
|---|---|
| HIR inferred relation/access summary | MIR reconstructs parameter stores, retained callback exits and result paths. Narrowing the summary must not hide an outgoing store or broaden exclusive permissions. |
| HIR Take/disposition and cleanup facts | MIR reconstructs every controlled exit; a cleanup on one path cannot excuse a different uncleaned exit, including after primitive expansion. |
| Generic application materializer | MIR independently checks recipe identity, cardinalities, exact substituted field/case/local/body identity, signature equality and phase elimination. Calling the materializer again and comparing its own output is not the whole verifier. |
| Primitive cleanup elaboration | MirCleanupVerification checks LIFO stack, disarm/retirement, incoming payload rejection disposition, final reclaim, and no Trap cleanup. |
| MirAsync.plan / prepareSpecialization | frameValid independently validates liveness coverage, cancellation snapshots and plans, closure placement/generation, frame-backed captured storage and rollback ownership sites. |
| Lowering/source provenance | SourceMapProof comparisons reject missing/extra/rebound source points, identity and unsafe evidence. Origin maps do not become authority just because the lowerer emitted them. |
| Raw pointer reconstruction | Provenance.verifyFunction proves lineage/backing/initialization/alignment, independent of source evidence labels and safe view construction syntax. |
| Call contract/Panic selection | MIR value/control checks require correct invoke/failure/Panic edges and exact result-block dominance; raw nested checked operations cannot bypass those edges. |
| Verified MIR output | Codegen/ABI/RuntimePlan/backend still validate their own physical-boundary obligations. This refactor does not weaken their consumers. |

Do not unify HirCallContracts and MirCallContracts into one IR-agnostic visitor/analysis class. Shared finite algebra is appropriate; the two source/consumer analyses intentionally reconstruct facts independently. Likewise provenance and borrowing use different state even where they refer to the same Place.

## 7. State lifetime, IDs and work accounting

SemanticContext remains owner of semantic TypeId, FunctionId, BodyId, LocalId, FieldId, CaseId, CleanupId, InterfaceId and ConformanceId allocation (SemanticContext.fs:195-264). MIR materialization consumes exact source application mappings; it must not invent new numeric meanings. MirLowering's current localContext/reserveLocalsThrough/addLocal flow (Mir.fs:22102-22119) stays the only compiler-created local allocation path in that operation. Its BlockDraft allocator (19207-19215) owns BlockId within one function; do not promote block numbers into persistent identity.

Point/Loan/Origin/Backing/Region/Generation/Mark/SharedClaim IDs (Relations.fs:6-47) describe one relation input/solution and belong to its input builder. ProvenanceId (Provenance.fs:7-44) is function-analysis-local. The refactor must not make these cross-query cache keys. Public constructors currently exist for several raw solver IDs because hostile/unit input is supported; ownership means validated domain/lifetime, not a guessed integer range. Raw numeric identity never authorizes a semantic entity.

Allowed lifetimes:

- Immutable HirTypeFacts/HirCallableFacts and effective MIR program facts: preserve the existing invocation/query generation and its result lifetime. Share within a current invocation only; do not add cache entries or cross-invocation retention as part of this refactor.
- HIR relation/summary dictionaries and MIR inference worklists: one solve. Freeze the result and discard queues, visitors, dependency bookkeeping and poison states.
- MirFunctionFacts: one function in one candidate phase; recompute after CFG/local/terminator mutation. Parent facts never retain a mutable child worklist.
- MirFlowState, cleanup stack maps, fresh-invoke materialization sets: one function verification, with distinct immutable/block input states and mutable queue bookkeeping.
- MirBorrow recovery graphs/originalSourceCache/repeatedAllocations: one analysis of the current effective function set. MirAsync closure-flow caches: one plan/check invocation. Provenance identities: one function check.
- Accepted wrappers retain only current immutable MIR/HIR, authority and builtin identity; no reference to previous phase wrappers, Binder, syntax/token storage, CompilationSession or cancellation token.

Keep QueryExecutor as the one cache/accounting owner. CompilerSession currently routes `checkMirWork` through WithWork phase calls (CompilerSession.fs:308-353); `HirBody:Main` and VerifyHir remain whole-program keyed there (297-306), so do not claim current autonomous body queries merely by splitting Hir.fs. Preserve those keys, callback ownership, request/session lifetimes and cache routes. Body-keyed queries or additional analysis caching are separate features, not required refactor work.

Observed incomplete coverage must remain explicit: Hir.verify has no checkWork input; verifyBoundaryLoans and Provenance.verifyFunction lack the request callback; Relations.solve has local budget guards but reports them through invalidOp; MirAsync has local graph limits but does not currently receive checkMirWork at all its loops. The refactor cannot report bounded cancellation just because a caller checks once at entry.

For this refactor, pass the existing `checkWork: unit -> unit` explicitly where a moved function already receives or captures it. Preserve charged units, local limits and checkpoint timing; extracting one loop must neither charge twice nor quietly stop charging. QueryExecutor keeps cancellation/capacity classification and sticky failure. No low-stage module catches its private work exception and converts it to an IR diagnostic; do not change invalidOp-based local capacity classification as an incidental move.

Preserve current WithWork/ignore-work callers and their exact routing during relocation; do not add an unaccounted alternate path. Retain current no-partial-publication behavior at request boundaries and do not store a cancellation callback in a newly retained immutable fact record.

Concrete follow-on reliability work remains: qualify actual HIR recursive/summary work, MIR CFG dominance and simulation, borrow recovery/forwarding, Provenance and MirAsync loops with targeted callback placement and exact-bound/one-less plus midpoint-cancellation evidence; then deliberately address local capacity taxonomy and request-route gaps. Each such change requires its own changed-counter/timing and caller-facing evidence. It is not mandatory implementation in this refactor and is not a claim of bounded cancellation today.

## 8. Ordered implementation steps that can build between each

This component implements R03–R05 of the active refactor program after R01/R02. The main plan owns workstream order; this list supplies dependency-safe substeps. The b53f2ebc snapshot and current anchors are already reconciled. Inspect affected current callers before moving them; do not wait for or implement the deferred five product groups. Complete HIR R03 before the MIR R04/R05 work; the thematic list below does not override that order.

1. **Record behavior/owners before moving.** Freeze source hashes, current compile DAG and named verifier/caller routes, diagnostic/golden fingerprints and query work/retention measurements with existing tools. Capture actual wrapper constructor references and the mutation matrix. No new framework or dependency.
2. **Extract schema and leaf facts.** Replace the model portion of Hir.fs with HirModel.fs; keep VerifiedHir temporarily beside its existing verifier in Hir.fs. Add HirFacts and MirFacts only when they contain moved live functions. Rewire all callers in the same edit. Build; run existing directly affected collection/type/checked-operation tests. No duplicate exported old helper.
3. **Extract raw HIR lowering/authority and type preparation.** Preserve the current verifier in Hir.fs as the only coordinator while it delegates moved operations. Extract HirRelations normalization, then re-index normalized types; move call/execution summary analyses. Each substep returns data to the old coordinator and is acyclic. Do not move verification into HirLowering.
4. **Break MIR's actual materialization cycle first.** Move MirRelationInference, then MirMaterialization. Both MirCore's remaining verifier and MirTransforms immediately call the new raw owner. The existing MirCore declarations are deleted in that same edit. Build and run recipe/materialization/retention tests before later verification extraction.
5. **Move borrow and authority owners.** Existing MirBorrow absorbs verifyBoundaryLoans and its graph state, takes effective facts as input, and exposes raw diagnostics. Move suspension diagnostic staging above it. Extract MirAuthority. Now remaining MirCore verification depends on MirBorrow, not the reverse. Build and run returned/store, Shared backing, disjointness, raw-proof and source-map mutation cases.
6. **Decompose HIR verification by families.** Move expression/condition/statements together, and separate ownership/cleanup state. Move type/scope/execution gates to their named owners. Keep the old coordinator temporarily, with the same ordered final decisions. Then introduce HirVerification.fsi/.fs and move VerifiedHir plus sole construction there; Hir.fs becomes the public facade/rendering. Compile-check representation hiding from a later compile unit and test assembly; run HIR malformed-metadata and source-free checks.
7. **Decompose MIR verification by families.** Extract contracts, call summaries, cleanup facts, value checking, then CFG/flow. In each edit the sole remaining coordinator invokes the moved code; remove its old declaration immediately. Explicitly form MirFunctionFacts before value checking, so MirValueVerification does not depend on MirFlowVerification. Split simulate into instruction/terminator/exit functions with explicit state before calling this step complete. Rename the small final coordinator MirVerification and delete the emptied MirCore/Mir.fs.
8. **Separate raw transforms from phase admission and seal wrappers.** In one compilable edit, strip typed shells out of MirTransforms, relocate MirBody/VerifiedCodegenReady to MirAdmission.fsi/.fs, move mutation/accessor/phase shell functions there and update Pipeline/MirBorrow consumers. Earlier files cannot mention accepted wrappers. Preserve trusted generic lowering and its existing signature, the first full SemanticGeneric check at instantiation, source/output phase checks and failure classification. Build and run five-phase and wrapper-hostile cases.
9. **Preserve work accounting and state lifetimes.** Make already captured callbacks and invocation-local mutable state explicit in the moved function signatures. Preserve current charged units, limits, checkpoint timing, query keys and request/session lifetimes. Run existing accounting/cancellation/publication/release checks for affected routes; compare the same measured units before and after. Record missing-loop coverage in the follow-on reliability inventory, without adding new queries, caches or comprehensive cancellation coverage in this refactor.
10. **Settle the one final route.** Use the existing architecture owner/guardrails to reject old MirCore references, constructor escape, later-stage dependencies, unaccounted accepted routes and duplicate checkers. Preserve the eight assemblies and explicit .fs/.fsi order. Reconcile docs/architecture truth only after code/evidence agree. Obtain the required independent read-only reviews and one settled S3, then publish through the existing harness. Review/mutation evidence belongs to each affected invariant; a file move alone does not clear it.

Steps 2-7 may contain temporary delegating coordinators during the edit sequence, but each live invariant has one implementation at every buildable checkpoint. Final facades forward entry points, not alternate implementations. No `.fs` is created empty to reserve the future sequence.

## 9. Existing evidence that must survive

No tests were run for this design. The following are inspected test anchors, not new passing claims. Preserve the test behavior and adversarial mutation coverage even if helper imports change.

`tests/Buk.Tests/MirVerifierTests.fs`:

- 11,152,424: callback return/stored parameter origins; narrow result/access summaries cannot hide stores or callback retention.
- 293,349: unused generic recipe origin; exact instantiated recipe dispatch.
- 495,614,949,993: outgoing failure/return ownership, unrelated and armed cleanup, consuming defer on every exit, lowered fallible-use cleanup.
- 1082,1171,1251,1320,1408: real closure environment owner, sealed interface/application metadata, protocol/source type rebinding and suspension-primitive authority.
- 1632-1718: callable effect and unsafe authority.
- 1922,2072,2207,2329,2452,2624,2700: Copy snapshots/captures, closed-thunk modes, surviving replacement destination, borrowed parameter authority, capture-time cleanup transfer and CodegenReady closure cleanup plans.
- 2953-3389: await children, backing/frame liveness, move aliases, iterative bounded closure dependencies, atomic operands, bounded reverse-dependent materialized relation inference.
- 3495-4300: span backing, frame placement, distinct closure environments/generations, per-terminal cleanup, cancellation/reclaim, precommit rollback owner identity/field-qualified places.
- 4362-4726: forged passing/retirement/mutable authority, exact whole product/sum retirement and overlapping projections.
- 4892-5287: case evidence, typed failure/success values, Result edges, Panic continuations, assignment joins and all five phases.
- 5293-5965: LIFO cleanup, Fail/Panic versus Trap, final Box reclaim, forged storage aliases/nonretiring metadata, phase/CFG/result errors.

Retain relevant QueryTests, MemoryBorrowTests, BooleanTests, AsyncExecutionTests, FfiTests and ProjectionTests, plus existing source/LLVM/native fixtures selected by the current profile and changed invariants. Source-free consumers are necessary where application/authority/relation facts cross projection; a source-only test cannot establish preservation there. The previous test counts in ledgers are historical evidence, not a target count that may be met by replacing meaningful cases with new trivial tests.

New evidence should be the smallest missing architectural boundary check: an inaccessible wrapper constructor in a downstream compilation unit, deliberate source/target phase mutation reaching the same rejection path, unchanged existing charged units/checkpoint behavior, and unchanged request/result retention. Midpoint cancellation for currently uncovered loops belongs to the separate reliability follow-on. Reuse existing xUnit/harness routes. No alternate test runner, snapshot framework, success receipt or golden blessing tool.

Future repository validation commands remain only `pwsh ./tools/buk.ps1 ...`, using build/test/check/validate and the chosen profile as supported by the live harness. This report deliberately does not invent an unsupported stage or claim execution. The root plan owns exact filter/profile selection after the final affected files settle.

## 10. Acceptance questions for the future independent review

1. Does any file other than HirVerification/MirAdmission construct an accepted wrapper, or can a later compile unit access a union case through a widened constructor/signature?
2. Is there still a verifier → transforms → verifier dependency, including indirect calls through borrow or suspension diagnostics?
3. Can a producer's returned relation, cleanup plan, generic recipe, unsafe origin or async frame certify itself without an independent check of the represented operations?
4. Does every continuing control edge retain required ownership/cleanup and definite-assignment state; do Panic/Fail/Trap remain distinct?
5. Can stale body/function/point IDs, query generations or mutated CFG facts be mixed between analyses?
6. Do moved operations preserve current charged units, limits, callback timing and publication/retention behavior, with uncovered work still explicitly recorded rather than newly claimed bounded?
7. Has the 10,000-line closure genuinely become typed domain functions, or merely moved into a context object with hundreds of captured callbacks?

Those checks measure the architectural result. File count alone does not.

## R03 integrated ownership resolution — 9 September 2026

The HIR replacement now uses the twelve `Hir/` compile items in the module map.
The displaced root `Hir.fs` is removed. The retained `Hir/Hir.fs` facade forwards
lowering/admission/access and owns rendering; it cannot construct VerifiedHir.

Two helper placements refine the range table above without changing phase order.
`HirTypes.consumesCompleteOwnerWithFacts` and the transfer-placement predicates
are shared structural checks over completed type/field/cleanup facts. The early
transfer scan and later ownership flow use that one implementation. Full
control-flow ownership remains in HirOwnershipVerification and calls the earlier
expression/condition checker; no reverse dependency or callback verifier is added.
`HirCallContracts.checkApplications` owns applied-function and imported-header
checks alongside the call interpretation they consume. HirTypes still owns type
application preparation and normalized type indexing.

HirVerification preserves authority checks, preliminary type preparation,
relation normalization, normalized indexing, contract summaries, structural
checks and final body admission in order. Its final List.map still checks every
body before choosing the first error. Each body receives its identity and unsafe
use set explicitly, with fresh ownership/cleanup capture state. Nested capture
save/restore and repeated condition checks preserve the existing success/failure
and diagnostic order. The primitive-authority model/API retains its prior access;
this extraction does not claim a separate strengthening of that seal.

The xUnit HIR admission representation test compiles positive access controls
and rejected constructor probes with the repository-selected F# SDK. It uses the
real Buk.Tests friend identity and, separately, compiles the actual admission
signature/implementation before a later probe unit. Both cases require the
constructor-line accessibility/type-name diagnostic after the control succeeds.
This is executable boundary evidence rather than a source-pattern assertion.

The integrated candidate builds in Release. The initial 82 selected HIR/inventory
cases and both compile-boundary cases passed with no skips; these are focused
checks, not the terminal HIR lane or Batch A clearance. Whole-Batch-A independent
reviews, findings/fixes and exactly one terminal S3 remain required before
publication and before Batch B integration.

## Batch A receiver repair evidence

Independent review A-BIND-1 exposed repeated binding of a general method receiver,
including nested Take retirement. Selected ordinary/inferred/interface calls now
reuse the already-bound receiver while retaining parameter authority, adaptation,
overlap, failure-order and retirement checks. General retained-finish calls use
the existing authenticated Join declaration body, whose Take parameter performs
the primitive retirement; no HIR/MIR primitive admission was weakened.

The native control-flow receivers exposed a related lowering defect. Match,
Catch and Attempt place fresh results in designated MIR locals; TryResult yields
a payload in its designated Result container. The shared HirPass lowering now
retires precisely those non-Copy owners for Take, matching the original result
slot and, for TryResult, container type/case/field. It does not promote source
locals, borrowed values, Copy, Look/Change or cleanup-bearing passing forms.
The corresponding delta is preserved in the ignored Batch B lowering candidate;
this bounded repair is not Batch B integration.

Focused root evidence includes twelve passing receiver/Result/hostile-Take cases,
then three passing native Thread receiver cases with a newly compiled source-free
consumer linked solely against published package objects. Tests cover ordinary,
generic and interface receivers, retired-after-call rejection, preserved later
failure/Panic ordering, Thread call/Match/Catch receivers, and MustDrop Result
payload success/failure. The source-free API receives package bundles and consumer
bytes, with no producer source resolver; the isolated input directory contains
only published contracts and objects. These focused checks do not replace the
pending independent rereviews, terminal S3 or harness publication.

Targeted rereview A-BIND-2 additionally restored the existing proven-Copy View
conversion for prebound receivers. One expected-value adapter is shared with
bindExpected and is applied only in its original expected-type branches; erased
and inference/no-expected binding retain their prior adaptation. The resulting
sixteen-case focused run passes, including Copy/non-Copy Take and Look View
neighbors and the source-free native Join check. Independent final-delta review
and whole-Batch-A terminal qualification remain required.
