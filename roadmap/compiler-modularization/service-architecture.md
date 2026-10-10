# Compiler host and imported semantics: execution specification

**Active handoff: CORE-ARCH-001 at `b53f2ebc`.** The [reconciliation](reconciliation.md) owns current source/state, declaration-completion changes and partial-feature scope; [source anchors](source-anchor-map.json) translate this component's historical observed-source ranges. The component's earlier audit statements are historical, not a requirement to finish the old five feature groups or new publication evidence. The [plan](plan.md) and [saved goal](../autonomous-product-execution-goal.md) own execution.

This is a normative component of `plan.md`. It describes the target, not implemented architecture. Anchors refer to the saved observed source and `source-inventory.json`; they include in-progress executor edits and are not a clean export of the named publication ref. Symbol names, not stale line numbers, control relocation. No code was changed or executed to produce this specification.

## Decision

`Buk.Compiler` owns requests, sessions, package composition, trust configuration, files, tool processes and presentation. It must not implement type substitution, conformance selection, closure authority inference or imported generic HIR semantics. Those algorithms move to `Buk.Semantics` and use the same lower semantic owners as source binding. The host still chooses executable/library policy and invokes the one HIR/MIR/ABI/backend pipeline.

Keep `CompilerSession` and `QueryExecutor`. Splitting `Service.fs` does not introduce a second session, query cache, incremental compiler or source-free compilation route. Keep the existing source-only and imported request entry points with their current behavior, sharing the lower owners they already logically require.

## Imported semantic boundary

Compile these three files in `Buk.Semantics`, immediately after the final Projection facade, in this order:

1. **ImportedTypeCatalog.fs**: projected identity admission into the one SemanticContext, stable-key to semantic-ID tables, projected type applications/constructors/fixed arrays and semantic type catalog construction. Put `RehydratedDeclarationId` and the internal imported catalog data here. No file loading, target selection, CompilerFailure, CodegenUnit or LLVM reference.
2. **ImportedDeclarations.fs**: checked projected declaration/signature/interface/conformance/constant interpretation into the ordinary `BindingImports` data model. No second binder. Context and catalog updates are returned explicitly. Keep named exact-conformance rules and normalized semantic facts in the lower TypeNormalization owner; this file adapts checked BKI contracts into them.
3. **ImportedGenericHir.fs**: instantiate the imported generic HIR recipes, discover exact applications, remap fields/cases/locals/callables and extend authenticated HIR using the existing checked extension path. It consumes the existing Projection rehydrator and TypeNormalization. It returns raw candidate HIR plus the updated catalog/context; the caller still performs the normal HIR verification. No MIR phase execution or object emission here.

The ordering is intentionally source binder -> HIR -> Projection -> imported adapters. `BindingImports`, defined before the binder by the frontend component, is an accessible semantic DTO for the cross-assembly host call and contains semantic facts only: no VerifiedBundle, projection DTO, syntax storage or host context. Required semantic catalog/normalization operations are accessible to existing Service import adapters in R01, while mutable representation and source-only state stay hidden. The later adapter can call or feed the earlier binder without a reverse reference. Projection's generic-body rehydrator compiles after ProjectionBundle and before the facade/import owners; it consumes Bundle-owned SelectedGenericDefinition and must not call these later imported owners.

### Exact source relocation

All anchors in this table are in observed `src/Buk.Compiler/Service.fs` unless indicated.

| Existing section | Destination and execution contract |
|---|---|
| `rehydrateSourceFreeDependency`, 598-639; `RehydratedDeclarationId` in ServiceModel.fs | ImportedTypeCatalog: allocate declaration/function/body/interface/type identities through SemanticContext in the existing order. The host wraps the result with bundle/cohort. Do not allocate per dependency independently and concatenate colliding ID spaces. |
| `compileSourceFreeModules`, 1712-1834: context, localDeclarations, builtinTypes, types, ensureType, projectedTypeApplications, constructors/applications, resolveType | ImportedTypeCatalog: establish one combined context, stable-key tables and application interning. Preserve final shared context supplied to all direct dependencies. |
| 1835-2419: fields/cases/contracts, authenticated key maps, genericKind, importedTypeDefinitions, symbolic graph, substituteType, importedApplicationDefinitions, templates/aliases | ImportedTypeCatalog for representation tables and decoding; ImportedDeclarations for nominal definitions/templates/aliases. Move semantic substitution/normalization into shared TypeNormalization, with explicit catalog input. StableKey decoding stays in the adapter; TypeId rules stay below. |
| 2420-2598: concrete type work, importedTypeApplications/Constructors/FixedArrays | ImportedTypeCatalog: intern and return exact facts. Existing fixed-array cardinalities/IDs remain semantic data. No new allocation convention. |
| 2599-3536: importedRelations/Constants/Interfaces/GenericDefinitions/Conformances, exactMemberOwner, importedFunctionTemplates/Functions | ImportedDeclarations: build one BindingImports value with exact signature, prerequisites, relations, effects, execution and authority metadata. Malformed/ambiguous contracts retain current BKI failure classification. Do not use constraints as an open-ended candidate search. |
| 3544-3560: imported closure environment fields | ImportedGenericHir owns imported closure inventories; return their semantic field facts to the caller before source binding where currently needed. This preparation does not require a bound local body. |
| `Binding.bindModuleWithImports` through `Hir.lower`, approximately 3561-3641 | SourceFreeCompilation host orchestration: call ordinary Binding with semantic imports, apply EntryPoint only for executable requests, then call Hir lowering. Return named immutable locals instead of `compiledBound : option` with later `.Value`. Preserve when each failure is selected. |
| 3642-4792: imported HIR templates, applicationContext, type applications/callables/arrays, concreteTypes, normalizeAssociated/substituteType, function work queue, body remapping and application discovery | ImportedGenericHir. Replace duplicate associated-type rule implementation with the shared TypeNormalization owner; preserve recipe traversal, exact prerequisites, concrete upgrades, ID allocation order and work policy. Keep real recursive HIR remapping together; use existing child inventories where semantics match. |
| `Hir.extendPrimitiveAuthority` and verification, then Pipeline/Abi/backend and projection-bound assembly through 4867 | ImportedGenericHir ends at the existing checked extension operation. SourceFreeCompilation owns verification and later pipeline/emission orchestration. Reconstruct projection-bound data from named results; source/import semantics do not reference backend artifacts. |

The broad range 3642-4792 includes the end of imported assembly and beginning of host orchestration: use exact `Hir.extendPrimitiveAuthority`, `Hir.verify`, `Pipeline.lower` anchors to cut, not the numeric range. The table deliberately names the crossing calls so an executor cannot move the full closure into Semantics and bring LLVM with it.

The intended data flow is:

```text
checked bundles + selected declarations + SemanticContext
  -> ImportedTypeCatalog (catalog + updated context)
  -> ImportedDeclarations (BindingImports + updated context)
  -> ImportedGenericHir.prepare (closure fields / recipes)
  -> Binding.bindModuleWithImports
  -> EntryPoint policy, if executable
  -> Hir.lower
  -> ImportedGenericHir.complete (authenticated raw HIR candidate)
  -> Hir.verify or verifyLibrary
  -> Pipeline -> Abi -> Backend
```

`prepare` and `complete` are prescribed target operation names, not claims that these APIs currently exist. The prepared result contains immutable recipe/type facts, not callbacks into the binder or a captured mutable compiler session. It must not retain a second growing copy of the entire imported graph.

## Exact Buk.Compiler compile order

```text
ServiceModel.fs
FfiBindgen.fs
SemanticServices.fs
SemanticExplanations.fs
CompilerSession.fs
CanonicalFixes.fs
NumericPolicy.fs
CompilationHost.fs
SourceFreeDependencies.fs
SourceFreeCompilation.fs
PackageCompilation.fs
NumericPolicyService.fs
NativeBuild.fs
SemanticOperations.fs
Service.fs
Program.fs
```

The original seven-file prefix remains. No early module may call Service, NativeBuild or a later adapter. Service remains the deliberate public entry facade; it forwards operations and chooses no semantic rule. Do not retain a second implementation under old private names. Program continues to parse command arguments and render outcomes.

### Service.fs section map

| Existing anchors / ranges | Final owner |
|---|---|
| CompilationWork, compilationWork, checkMirWork 20-34 | CompilationHost. Preserve fresh QueryExecutor creation and `BoundAggregateWork` policy exactly. This is request work state, not a universal compiler context. |
| projectionSigner/projectionTrust, projectionCohort 36-39 | CompilationHost: one process-scoped paired ephemeral signer/trust value, created once on first demand (PERF-PRODUCTS-001 T2.2). Never create a new pair on each library or load; no persistence feature is implied. |
| sourceFreeFailure/consumerFailure 41-54; projectDiagnostic/projectFailure 469-516 | CompilationHost: one boundary classification, preserving IDs/messages and cancellation/capacity categories. Imported semantic modules return their existing domain failures; the host maps once. |
| nestedIdentityKey, closeStableKeys, identity key/claim functions, sourceFreeIdentityAdmission, combineSourceFreeCompilations 55-468 | SourceFreeDependencies: deterministic cross-bundle identity admission and combination. These operate on checked contracts and do not normalize language types. Preserve collision rejection before Map construction; no last-writer wins. |
| findLinker/toolchainIdentity 517-541; dependencyTarget 4948-4958; createSessionWithPolicy/createSession 4959-4972 | CompilationHost: target/toolchain/request setup. Existing Loader remains the source of package observations and snapshots. |
| grantResolvedAuthorityForTarget/grantResolvedAuthority 542-560 | SemanticOperations: thin public FFI authority operations using CompilationHost and existing FfiBindgen. Do not move their filesystem policy into Semantics. |
| projectPackageInterface/emitPackageInterface 561-571 | SemanticOperations: public request adapters over CompilerSession and Projection. |
| ffiNativeCompanionWithContracts/ffiNativeCompanion 572-597 | PackageCompilation: translate already checked semantic FFI requirements into package projection input. No scalar ABI policy here. |
| loadSourceFreeDependencyWithContext/loadSourceFreeDependency/loadLibraryDependency 641-669 | SourceFreeDependencies: bundle I/O, trust/cohort checks, charge imported bytes at current boundary, invoke ImportedTypeCatalog. |
| compileSourceFree 670-1495 | SourceFreeDependencies: one required declaration/relation/generic closure selection and lazy section loading route. Keep its per-operation query limits, lazy-load behavior and stable-key ordering. |
| dependencyHover/Definition/LoadedSections 1496-1541 | SourceFreeDependencies: exact checked dependency view access; no local compiler session construction. |
| compileSourceFreeModules 1542-4867 after semantic relocations above | SourceFreeCompilation: overlay admission, imported/source sequencing, one HIR/MIR/ABI/backend route. Split orchestration into named overlay, bind, admit and emit operations; no 3,000-line closure retained under a new file. |
| dependencyOverlay/combined overlay 1561-1711 | SourceFreeCompilation: target overlay coverage/agreement checks. Keep checks before semantic compilation. Physical layout production stays in Codegen; this checks consistency of projected target claims. |
| querySourceFree and public single/published source-free adapters 4868-4947 | SourceFreeCompilation: existing query/error/request lifecycle. No new cache. |
| entryTypecheckRequest/Latest, codegenUnitRequest 4973-4997 | SemanticOperations: session-based request adapters. |
| semanticExplanationInSession, explainSourceFreeRequest/public, renderer, semanticApiDifference 4998-5191 | SemanticOperations: preserve checked source-free explanation and API-diff routing; reuse SemanticExplanations and ProjectionApiDiff. |
| semanticFacts/report/rendering 5192-5507 | SemanticOperations: extracted finite fact collectors by operation, report coordinator and formatting. Reuse the existing 28-line SemanticServices DTO constructors; do not copy them. |
| applySemanticFixes/applySemanticFix 5508-5549 | CanonicalFixes.fs: byte/range/fingerprint checked application alongside existing candidate construction. The functions use ServiceModel DTOs, not CompilationHost; keep that dependency downward. |
| applySemanticRepairInSession through document APIs 5550-5697 | SemanticOperations: exact snapshot/version/proven-candidate/public-contract checks and recheck. Keep document lock/CAS in CompilerSession; no long-running compile under the edit lock. |
| emitHirSingle, unsafeMap, FFI generation/verification/emission/explanation, borrow explanation, queryTrace/queryBaseline 5698-5879 | SemanticOperations: thin operations reuse session, FfiBindgen and domain result renderers. |
| projectionTarget 5880-6192 | PackageCompilation: assemble a TargetOverlay from Codegen-produced physical facts and semantic identity maps. Do not recompute scalar layout or calling convention. |
| compileLeafLibrary 6193-6288; importedDeclarations/sourceFreeImports 6289-6408; compileDependentLibrary/libraryCompiler 6461-6638 | PackageCompilation: dependency DAG compilation, module import selection/authentication, staging and per-build compiled dictionary. Uses SourceFreeDependencies/SourceFreeCompilation; neither may call it back. |
| resolveNativePlan 6409-6460 | PackageCompilation: manifest/native inputs to the existing LinkPlan input data, no process launch. |
| numericPolicyFailure through numericPolicy public, report JSON read/write/validation 6639-7285 | NumericPolicyService: qualification and report generation/admission. Keep NumericPolicy.fs as the small source numeric rule owner, reuse Loader source inventory and native qualification through PackageCompilation. Keep atomic report publication and strictness monotonicity. |
| buildWithSession/build 7286-7431 | NativeBuild: staging, dependency objects, output files, verified LinkPlan and child process. Use `buildWithSession` as the one actual build implementation for all callers. |
| semanticReport 7432-7456; emitResolved/emitHir/Mir/Llvm 7457-7480 | SemanticOperations, compiled after NativeBuild: current dependency-bearing concurrency/emit operations invoke NativeBuild with temporary output and cleanup. This is a real existing edge; do not split them before NativeBuild and invent an upward callback. |
| resolvePackages/buildLocked/package 7481-end | NativeBuild: Loader lock operations, existing build and deterministic archive adapter. Preserve output names, archive timestamps/modes, copy ordering and temporary cleanup behavior. |
| Public names after all moves | Service.fs: explicitly forward public operations to these owners; private algorithms vanish from Service. Preserve the existing supported host API names rather than duplicate implementations. |

SourceFreeConsumerCompilation and SourceFreeConsumerFailure remain host results in ServiceModel: they contain backend/phase results. SourceFreeDependency remains a host view of a verified bundle/cohort plus semantic catalog. Its semantic ID declarations move down to ImportedTypeCatalog. Do not move ServiceModel wholesale into Semantics.

## State, failure and cost preservation

- SemanticContext is immutable state threaded through allocations. A catalog can intern `(templateTypeId, arguments)` but cannot mint a second counter. Do not use numeric IDs as persistent public keys.
- The package compiled dictionary belongs to one `libraryCompiler` invocation, keyed exactly as now. It is not a daemon cache. The callable return values `load` and `compile` may remain narrowly scoped closures over that actual build state; this is not a generic service registry.
- QueryExecutor owns sticky failure, capacity classification, keys and retention. Moving code cannot silently charge the same materialization twice, reset the request budget for each package, retain previous phases, or turn a cancellation into a user semantic diagnostic. Preserve existing limits and accounting units; coverage improvements require the separate reliability work noted in the IR component.
- Source-free compilation currently has distinct bounded and cancellation-only policies. Keep the distinction visible and preserve it; do not report complete aggregate accounting based on this refactor.
- Report, archive and build output side effects stay in their current host routes. This refactor does not fix unrelated process, package or atomicity bugs by incidental rearrangement. Confirmed behavior defects get a separately identified repair with a failing regression and review.

## Implementation sequence and exit evidence

1. Land the shared frontend TypeNormalization and BindingImports boundary first. During R01, switch the current Service normalization callers to that kernel and delete their displaced rule implementations; the host representation adapters move physically in R07. Do not keep a divergent source-free normalizer until the Service file split.
2. Land HIR and Projection decomposition, so imported adapters consume named raw/admitted contracts.
3. Move the imported semantic sections and their host call sites atomically. First use named return records to replace captured variables, then move those functions; do not expose the host closure as a callback record.
4. Extract CompilationHost, SourceFreeDependencies and SourceFreeCompilation; preserve current public Service entry points by forwarding only. Extract PackageCompilation, then NumericPolicyService and NativeBuild, then SemanticOperations. Move exact canonical byte application to CanonicalFixes in the same step as caller updates.
5. Delete each moved private declaration immediately. Update explicit compile order and declared ownership with every settled change; there is never an alternate source-free path to remove later.

Required focused evidence: existing ProjectionTests and the package/dependency cases in NativeTests for source/import equivalence and wrong cohort/target/collision cases; QueryTests request cancellation/capacity/retention and fresh versus retained behavior; SemanticTests and repair tests for stale versions and exact public hash preservation; NumericPolicyTests membership/hash/target/strict report validation; native dependency build and package fixtures on supported qualification platforms. The primary plan selects actual filters/profiles and final review/publication rules. Preserve the same test declarations and do not replace broad cases with a count-equivalent set of trivial tests.

The exact acceptance condition is that no language type normalization, conformance or imported HIR materialization algorithm remains in Buk.Compiler; no host/backend dependency moves into Buk.Semantics; and every public Service operation resolves to one live owner.
