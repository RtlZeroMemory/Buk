# Frontend and binding audit for the later compiler refactor

**Active handoff: CORE-ARCH-001 at `b53f2ebc`.** The [reconciliation](reconciliation.md) owns current source/state, declaration-completion changes and partial-feature scope; [source anchors](source-anchor-map.json) translate this component's historical observed-source ranges. The component's earlier audit statements are historical, not a requirement to finish the old five feature groups or new publication evidence. The [plan](plan.md) and [saved goal](../autonomous-product-execution-goal.md) own execution.

This is design input for the root plan, not an implementation change, publication receipt, or claim that the current executor has completed its work. The old five-group executor stopped after the published named-extents constituent. Refactor now precedes the remaining constants/indexing and later feature groups. Preserve the exact landed subset; the current reconciliation supplies its anchors.

## Evidence identity and boundaries

- Published reference supplied for planning: `bc232367f1913e444bf0479aa98087fe0fd70e1a`.
- Source anchors below refer to the root's **observed working-tree snapshot**, `observed-source/src/Buk.Semantics/Binding.fs`, captured at `2026-09-08T09:47:25.409658+00:00`. This is not a clean export of that commit. Binding has **23,421 physical lines**, SHA256 `699E6E47ECB9490C7B9E4461662B89791296B37BEE6E17E5DFF696C4B8FE875D`.
- In particular, `AssociatedConstantDefault`, `SemanticInterface<'Constant>`, initializer lexical substitution, and interface default completion include live associated-constant-scope work. They identify where that code belongs; they are not publication evidence. A later successful executor publication supersedes these details.
- Read-only inspection only: no repository writes, Git, build, tests, harness, or executor calls were made for this audit. The only written artifact is outside the repository.
- Standards read/applied: `development/fsharp-code-standards.md` SHA256 `70E543D3CD9E25C29F9038A62EE0198B203B972F43BF2D390841575A2082A17A`; `development/buk-code-standards.md` SHA256 `7B39BC69E2A509A93539A0D8F531A795973E9E17584B33CEAC9F3EF85E15976A`; `development/buk-stdlib-code-standards.md` SHA256 `A698A675BB2D3A55123A33A959AED6385B3E63C8F37A86180FC15F4477097585`. These acknowledgements describe a planning inspection, not harness settlement.
- Canonical constraints: current project state/capability ledger/roadmap, workflow and validation policy, review-language policy, F# standards, `language/inference.md`, and principal-closure-authority freeze. Ponytail applies: reuse the existing Hkt, Specialization, Meta, SemanticTypeGraph, OwnershipObligations, Effects, Execution, Ffi, Ownership and Concurrency owners; do not introduce a framework, new assembly, alternate parser, general callback service object, `module rec`, or speculative future files.

## What the code actually couples

`Binding.bindModuleCore` takes fifteen imported-semantic groups plus authority/context/source arguments at 11169. Its four public entry points remain `bindModule` (23326), `bindFfiModule` (23329), `bindPackageModule` (23353), and `bindModuleWithImports` (23377). Production callers include `CompilerSession.fs:229`, `Service.fs:3573` and `Service.fs:6203`; ordinary tests predominantly enter these same functions through `TestHelpers.fs`.

The file has two large local scopes, not merely many unrelated top-level helpers:

1. `bindBody`, 602–11044. It captures a mutable `BodyBindingState` (157–184) and `BodyBindingServices` (187–270). The latter already aggregates real dependencies; its construction at 18845–19766 contains member lookup, inference, erasure and synthetic type implementation. Moving this record and the 10,000-line closure unchanged would not repair the ownership structure.
2. `bindModuleCore`, 11169–23324. Local declaration, application, alias, conformance, constant, generated-function and summary tables share `currentContext`, mutable error/evidence collections and phase order. Materialization and function applications add work while their queues are drained. Whole-program summaries begin only after this closure is complete.

The actual body recursion island is `bindRepeatedCallback` (1683), `bindSmallListDrain` (2915), `bindCondition` (2935), `bindExpression` (3049), `bindBinary` (3103), `bindExpressionCore` (3311), `bindTransfer` (9173), `bindOrdinaryTransfer` (9190), statement-flow predicates/completion (9361–9451), and `bindStatements`/nested/scoped/pattern statements/`bindStatement` (9452–10933). Closure expressions call the body binder; block closures contain statements; statements contain expressions; ordinary calls provide contextual closures. This recursion is real. It should retain one small syntactic driver in one file, while semantic algorithms leave that group.

Two more real cycles must be treated explicitly:

- Type/alias resolution 12184–13038 calls `requestApplicationCore` at 12747. That calls the mutable `normalizeAssociated` function at 12785. The function is first a no-op at 12181 and is installed at 16447. Its implementation uses conformance matching/prerequisites and calls `substituteType` (14500), which interns applications again. Moving these functions into separately mutually dependent modules is invalid F# architecture.
- `bindDefinition` (18416) and `resolveConstant` (19785) call each other through `bindConstantInitializer` (18333) and `BodyBindingServices.ResolveConstant`. Constants are bound with the ordinary expression binder and then evaluated by `Meta.evaluateConstant`; the synthetic header is explicitly not emitted. Replacing this with a second constant-expression binder would create a second semantic route.

There is deliberate allocation ordering. Bodies use a forked semantic context and return it; the module merges with `SemanticContext.merge` at 18400 and 19925. Generated default-Noop functions are allocated after that merge, with an explicit collision warning at 19929. Do not replace these contexts with independently allocated counters or a global mutable ID table during extraction. Allocation remains implemented only by `SemanticContext`; preserve fork/merge and publication order until parity checks justify a separate simplification.

## Target owners, concrete data boundaries, and file order

All following owners remain in `Buk.Semantics`. Paths below are relative to `src/Buk.Semantics/`. A directory may be chosen by the root plan, but changing a folder does not change semantic ownership. A proposed file is created only with its actual moved implementation.

Keep the existing early order through `SemanticModel.fs`, `Meta.fs`, `SemanticTypeGraph.fs`, `OwnershipObligations.fs`, FFI/domain owners, `Hkt.fs`, `Specialization.fs`, `FfiBinding.fs`, `FfiHeader.fs`, and `SignatureBinding.fs`. Add the following in this dependency order before `EntryPoint.fs` and `Hir.fs`. The shared semantic type kernel can be placed earlier than source binding wherever the existing dependency list permits it.

| Order | Target file/module | Actual responsibility and dependencies |
|---|---|---|
| 1 | `SemanticTypeCatalog.fs` / `SemanticTypeCatalog` | One semantic catalogue for definitions, templates, applications, constructors, tuples, callables and fixed arrays. Depends on SemanticModel/Hkt/Context, never syntax or Projection. Raw interning does not select a conformance. |
| 2 | `TypeNormalization.fs` / `TypeNormalization` | Structural substitution, constructor application, associated-type normalization and the genuinely recursive prerequisite proof needed by normalization. Uses catalogue plus nominal conformance facts and existing Specialization. Returns semantic errors, not source diagnostics. |
| 3 | `BindingModel.fs` | Assembly-internal source declaration/header/draft facts, source origin helpers, evidence collections and body-independent constant/static-value work keys. `BindingImports` is an accessible semantic DTO for the existing cross-assembly Compiler -> Binding call, containing no private source headers or state. No implementation service record. |
| 4 | `DeclarationIndex.fs` / `DeclarationIndex` | Admit module/local declaration names and allocate owner IDs; index imports, types, aliases, interfaces, functions and constant declaration keys. Does not bind function bodies or select Main. |
| 5 | `TypeSyntaxBinding.fs` / `TypeSyntaxBinding` | Existing recursive token/type/alias resolution and alias application, parameter kinds, callable/tuple/fixed-array syntax admission. Reads declaration index; calls semantic catalogue/normalization; owns alias cycle/depth diagnostics. |
| 6 | `TypeDefinitions.fs` / `TypeDefinitions` | Declared fields/cases/representation, boundary paths, materialized applications, propagated stored-type properties and structural type validation. Uses TypeSyntaxBinding and TypeNormalization; stored facts remain separate from source syntax. |
| 7 | `InterfaceBinding.fs` / `InterfaceBinding` | Interface signatures, associated slots, exact relation defaults, authenticated protocol identity. Produces typed drafts; completed constant values are supplied later by the driver. |
| 8 | `DeclarationContracts.fs` / `DeclarationContracts` | Authenticated primitive/capability/runtime/FFI declaration shape checks, cleanup declaration indexes and opaque/erased contract admission. Calls existing Ffi/ScopedRuntimeDomain/Concurrency/Ownership owners. No package-name authorization invented in a new binder helper. Specializing cleanup targets belongs later to MemberBinding. |
| 9 | `FunctionSignatures.fs` / `FunctionSignatures` | `bindHeader`, lexical generic/Self/capability-witness scope, inferred/explicit signature relations and function declaration headers; imported header adaptation. Uses SignatureBinding, DeclarationContracts and the preceding type/interface owners. |
| 10a | `ConformanceDeclarations.fs` / `ConformanceDeclarations` | Admit conformance source declarations, parent/overlap checks and default-Noop witness declarations. Own the draft state and its explicit mutations; uses function signature facts, shared normalization and OwnershipObligations. Does not apply functions or finalize method dispatch. |
| 10b | `FunctionApplications.fs` / `FunctionApplications` | Applied headers, application interning, direct/interface generic requests, selected nested application closure, and local-ID mappings. Uses semantic type normalization, signature facts and ConformanceDeclarations for default-Noop admission. Its bound-tree collectors are in the earlier BoundFlow owner. |
| 11 | `ConformanceBinding.fs` / `ConformanceBinding` | Associated binding completion, exact method/default fulfillment and sealed Iterator inference. Calls FunctionApplications for selected generic implementations, shared normalization and Specialization; consumes bound bodies as data and does not invoke BodyBinding. |
| 12 | `MemberBinding.fs` / `MemberBinding` | Selected ordinary/inherent/interface member and function expression resolution, partial explicit arguments, cleanup selection, failure conversion and opaque/erased packing checks. Reads completed signature/conformance/catalogue facts; uses FunctionApplications. |
| 13 | `ConstantBinding.fs` / `ConstantBinding` | Constant lookup keys, lexical owner scope, pending/evaluating/completed/failed states, finite dependency budget, initializer work preparation and Meta finalization. No expression evaluator and no dependency on BodyBinding. |
| 14 | `BodyState.fs` / `BodyState` | Actual local state and snapshots/joins, declaration of locals, expected context, availability/retirement/cleanup facts, nested body save/restore. Depends on BindingModel and semantic facts only. |
| 15 | `BoundFlow.fs` / `BoundFlow` | Domain-specific bound-tree facts: locals, divergence, transfers, pre-storage exits, captured failures, owner environment classification and remapping primitives used by more than one real consumer. Preserve selective handling of catch/attempt/match; do not invent a visitor framework or merge non-equivalent walks. |
| 16 | `PatternBinding.fs` / `PatternBinding` | Pattern syntax binding, complete owner-pattern checks and pattern-owned exit constraints. Uses BodyState, TypeDefinitions, MemberBinding and BoundFlow; never recursively binds an expression or statement. |
| 17 | `ExpressionInference.fs` / `ExpressionInference` | Existing partial contextual type/argument/field/result inference, current literal commitments and witness/request behavior. Whole-call equations, ready-callback completion and delayed integer defaulting remain deferred CORE-INFERENCE work. Extract the actual current algorithms without adding absent solver state. Uses semantic types and selected contracts, never the body driver. |
| 18 | `ArgumentBinding.fs` / `ArgumentBinding` | Label/position/role mapping, selected argument contracts, overlap checks and authority/ownership transitions for already selected argument slots. Context solving uses ExpressionInference; the driver owns the one ordered expression evaluation. |
| 19 | `NumericBinding.fs` / `NumericBinding` | Typed literals/string decoding, primitive operators, numeric conversions and nominal Eq/Ord admission. Uses exact solved types and selected protocols, not its own inference/default policy. |
| 20 | `PlaceBinding.fs` / `PlaceBinding` | Typed local/field/index place classification, mutability, view/shared restrictions and checked access construction. Incorporates both current name-receiver and general-receiver paths plus the currently implemented CORE-INDEX owner. No separate MIR place representation or alternate source parser. |
| 21 | `ConstructionBinding.fs` / `ConstructionBinding` | Known nominal product/sum, tuple, fixed-array and repeat construction shapes and already-bound payload checks. Shared inference selects omitted parameters; Meta evaluates required repeat/extents. |
| 22 | `StorageBinding.fs` / `StorageBinding` | Box, span, List, SmallList, OwnedArray, Shared/Weak and iterator intrinsic contracts, resource/storage transfer and generated collection cleanup. Uses Place/Argument/Construction and existing Ownership/OwnershipObligations. Dedicated storage roles stay explicit; Scratch joins this owner after its later feature goal is implemented. |
| 23 | `ForeignExpressionBinding.fs` / `ForeignExpressionBinding` | Raw pointer, out/uninit, unsafe reconstruction and native numeric-operation source admission. Uses FfiBinding/Ffi/Place/Argument; owns recorded reason/proof-site facts, not authority acquisition. |
| 24 | `AtomicBinding.fs` / `AtomicBinding` | Existing `bindAtomicMethod` source adapter and order-value validation; calls AtomicSemantics for the normalized plan. |
| 25 | `FailureBinding.fs` / `FailureBinding` | Failure compatibility/conversion, captured edge facts, catch/attempt/try construction and branch result checks. Body recursion and state sequencing remain in the driver. |
| 26 | `ClosureBinding.fs` / `ClosureBinding` | Contextual/pinned parameters, explicit captures, one principal capture-demand walk, nested demand, validation, normalized remapping, failure transport and generated environment/thunk completion. Depends on all required lower semantic helpers and state, but never calls BodyBinding. |
| 27 | `ConcurrencyBinding.fs` / `ConcurrencyBinding` | Authenticated retained/structured callback/scope, Join, crossing/outcome and primitive source contracts. Produces concrete callback requirements; ClosureBinding handles closure semantics. |
| 27b | `DeclarationCompletion.fs` / `DeclarationCompletion` | Recursive declaration demand over preceding family prepare/finish owners, cached transitions and actual application closure. One typed ordinary-initializer callback; see declaration-completion.md. No upward import of BodyBinding. |
| 28 | `BodyBinding.fs` / `BodyBinding` | One private recursion kernel for expression, call argument evaluation, condition, closure-body entry, transfer, statement and nested scope. Prepares ordinary initializer runners; Binding wires their one reentry callback through DeclarationCompletion. Calls concrete preceding owners using data arguments. No `BodyBindingServices`, callback vtable, module recursion or one giant expression-dispatch record. |
| 29 | `FunctionSummaries.fs` / `FunctionSummaries` | Call-dependency collection; recursive cleanup/exit/effect, Take-failure disposition and access summaries; uses existing Effects/OwnershipObligations and a domain-specific worklist. Input is completed bound functions/imports/application identities. |
| 30 | `ExecutionBinding.fs` / `ExecutionBinding` | Build ExecutionEquation facts, call existing Execution solver, publish ceilings/host facts and verify await/await-for sites and interface contracts. No second execution solver. |
| 31 | `Binding.fs` / `Binding` | Public façade plus explicit module phase orchestration, diagnostic/evidence assembly and BoundModule freeze. Calls EntryPoint nowhere. Runs final Concurrency analysis as today. |

The table groups responsibilities; the exact replacement compile order below moves BoundFlow before its application-closure consumers. It is an acyclic source dependency proposal, not a demand to create a fixed quota of files on day one. Every row contains code that exists today; a pair may stay together during a bounded extraction when its responsibilities still share a real algorithm. The final acceptance is semantic ownership and removal of displaced code, not a quota of files or lines. In particular, BodyBinding is allowed a compact syntax recursion kernel; it is not allowed to retain the semantic implementations listed in the other rows.

The exact proposed replacement for the current `Binding.fs` compile item is the following sequence; retain existing items through `SignatureBinding.fs` before it, and `EntryPoint.fs`, `Hir.fs`, and the existing projection items after it. Root's imported adapters compile after Projection. All new type/API/module names in this sequence are **requested target contracts**, not claims that these files already exist. Existing identifiers in the move map are verbatim source anchors.

```text
SemanticTypeCatalog.fs
TypeNormalization.fs
BindingModel.fs
DeclarationIndex.fs
TypeSyntaxBinding.fs
TypeDefinitions.fs
BoundFlow.fs
InterfaceBinding.fs
DeclarationContracts.fs
FunctionSignatures.fs
ConformanceDeclarations.fs
FunctionApplications.fs
ConformanceBinding.fs
MemberBinding.fs
ConstantBinding.fs
BodyState.fs
PatternBinding.fs
ExpressionInference.fs
ArgumentBinding.fs
NumericBinding.fs
PlaceBinding.fs
ConstructionBinding.fs
StorageBinding.fs
ForeignExpressionBinding.fs
AtomicBinding.fs
FailureBinding.fs
ClosureBinding.fs
ConcurrencyBinding.fs
DeclarationCompletion.fs
BodyBinding.fs
FunctionSummaries.fs
ExecutionBinding.fs
Binding.fs
```

`BoundFlow` contains source-independent bound expression/statement collectors and predicates; it receives type facts as semantic data and must not reference BodyState, MemberBinding or any later source module. The driver combines these results with local/armed-state facts. DeclarationContracts validates/indexes cleanup templates before FunctionSignatures; actual generic cleanup target selection remains in MemberBinding after FunctionApplications.

The separate ConformanceDeclarations/ConformanceBinding phase boundary is necessary: application admission creates default-Noop witnesses at 15289, while final conformance fulfillment calls `requestFunctionApplicationWithConstraints` at 20731. ConformanceDeclarations owns the declaration/witness table before FunctionApplications; ConformanceBinding consumes that table and requests selected applications afterwards. This removes the otherwise cyclic ConformanceBinding ↔ FunctionApplications dependency without a callback or duplicate conformance matcher.

### Shared semantic kernel for source-free compilation

The root identified matching normalization/rehydration logic in `Service.compileSourceFreeModules`. The kernel above must be reusable by later `ImportedTypeCatalog`, `ImportedDeclarations`, and `ImportedGenericHir` modules **after Projection** in the same assembly. `Binding` itself must never depend on Projection or wire keys.

`TypeApplicationTemplate.DeclaredTemplate of TypeHeader` (120–145) currently embeds syntax. Replace that internal link with the semantic template TypeId; obtain name/range/source parameters from DeclarationIndex when producing source diagnostics. This is the key boundary that lets normalizing source and imported generic types use one algorithm. Raw stable wire keys are interpreted by the imported/projection adapter and mapped to context-owned IDs before this kernel is called.

Concrete fact shapes (names provisional only where the executor may already have introduced their equivalent):

```fsharp
// SemanticModel or SemanticTypeCatalog, before source binding.
type AssociatedTypeSlot =
    { InterfaceId: InterfaceId
      Name: string
      SelfTypeId: TypeId
      Parameters: SemanticGenericParameter list }

type ConformanceRule =
    { ConformanceId: ConformanceId
      Parent: ConformanceId option
      Parameters: SemanticGenericParameter list
      Target: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list
      Prerequisites: SemanticConstraint list
      AssociatedTypes: (string * TypeId) list option }

// Source-only. This is a declaration's lexical context, not representation.
type internal LexicalTypeScope =
    { Names: Map<string, TypeId>
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      SelfType: TypeId option }

type internal ConstantKey =
    { Owner: TypeId option
      Name: string }

type internal ConstantWork =
    { Key: ConstantKey
      Scope: LexicalTypeScope
      DeclaredType: TypeId option
      Initializer: ExpressionSyntax
      Origin: TextRange }
```

`ConformanceRule` is the normalization subset of real draft/completed conformances, not a second identity or dispatch table. `AssociatedTypes = None` means not completed; it is different from a completed empty list. Update this fact when the current phase completes associated bindings. Full callable/effect/method contracts remain in SemanticInterface/SemanticConformance. `SemanticTypeCatalog` contains the existing keyed dictionaries and explicit methods for interning/looking up each actual shape; no generic graph abstraction, service locator or public mutable dictionaries.

Cross-assembly visibility is explicit: BindingImports and the semantic catalog/normalization data and operations actually required by Buk.Compiler's R01 import adapters are accessible across assemblies. This includes the semantic ConformanceRule/AssociatedTypeSlot inputs, semantic failures, and create/intern/normalize/lookup operations needed by existing Service consumers. The catalog representation and mutable tables remain hidden behind concrete operations; lexical scopes, source headers, body state and pending source work stay assembly-internal. A public raw fact carries no verified authority. Do not expose an unchecked accepted-product constructor. When those adapters move into Semantics in R07, narrow any no-longer-needed host access in the same caller update; no parallel public/internal implementation remains.

`BindingImports` should contain the existing imported fields by name: Types, TypeTemplates, TypeApplications, TypeConstructors, TypeAliases, Constants, FixedArrays, Functions, FunctionTemplates, FunctionApplications, Interfaces, Conformances, AuthenticatedTypes, AuthenticatedProtocols, ClosureEnvironmentTemplates. It is the semantic input value that the imported adapter produces. Keep the four existing public entry points callable until their production callers are migrated in the same slice; delete the displaced argument plumbing then. Do not preserve two independently implemented bind pipelines.

Function/header draft records move as `internal`, not public. Catalogue and normalization members shared by source/import modules are assembly-internal unless a real higher-assembly caller needs one result-returning API. BoundModule and the verified HIR/projection contracts keep their current cross-assembly visibility. Keep private implementation helpers private in their new module. There is no reason to publicize BodyState, ConstantWork, FunctionHeader, inference variables, application caches or capture draft environments.

The body entry can still capture one **data** value to avoid reintroducing the earlier lifted-argument stack pressure: a requested `BodyBindingInput` record with Source, Header, LexicalScope, DeclarationIndex, TypeCatalog, ConformanceDeclarations, FunctionApplications, Constants and Evidence fields. Each field is a concrete fact/store handle; there are **zero function-valued fields**. Only the recursive driver takes this aggregate. Extracted leaves receive their relevant typed store/facts, not the entire input. This replaces the existing BodyBindingServices vtable without forcing dozens of curried service arguments onto every recursive expression edge.

Retain BodyBindingState's current categories as body-local facts: Context; ambient result/failure and inferred returns; expected/inference/generative context; locals/local constants; availability/retirements/Noop/environment ownership; deferred/armed uses; pattern owners/represented subjects; loop outer-local frames and owner depth; captured failure states; unsafe reason; body parameters/Look parameters; diagnostics, generated thunks and nested targets. Extract named snapshots for **actual** transitions: branch ownership snapshot is the existing availability/retirement/armed-use/pattern-owner facts; closure frame snapshot is the fields explicitly saved at 1898–1913 plus outer local bindings/uses. Restore on every ordinary error exit just as on success, preserving irreversible diagnostic/allocation evidence at its current owner. Do not introduce one generic snapshot/transaction facility or let a leaf retain a whole mutable body frame invisibly.

Module catalogue/application/constant state is request-local and survives nested body binding. Body local state does not. Catalogue/normalization APIs thread the owning SemanticContext explicitly and return its updated value even where an error consumed identity allocation; the orchestration keeps its existing body fork/merge boundary. Do not let a `Result.Error` accidentally discard an advanced context while retaining interned entries in its catalogue. Imported reconstruction uses its own owning context and the same semantic operations; it does not import the source BodyBindingInput.

## How to dissolve the large recursion without a callback framework

### Expressions, statements and closures

Do not attempt `ExpressionBinding -> StatementBinding -> ClosureBinding -> ExpressionBinding` file references. The retained BodyBinding kernel owns these actual recursion edges. Each extracted domain owner implements concrete **prepare/check/finish** operations over semantic data, not a record of recursive binder callbacks.

- A selected call yields `ArgumentLayout`: target contract, mapped parameter index/source ordinal for every supplied argument, implicit roles and the selected expected types. `ArgumentBinding` detects duplicate labels, wrong roles, overlap/authority constraints and type conflicts. The driver invokes the ordinary expression binder for each required value, once, in the language's runtime/ownership order. The completed ordered values go to `MemberBinding.finishCall` or a concrete intrinsic finish function.
- A closure yields a prepared parameter/capture context plus a saved outer state. The driver enters the nested body and recursively binds the expression or block. `ClosureBinding.complete` receives its result/statements, outer bindings, expected contract and selected explicit capture pin. It performs the existing single demand walk, computes normalized parameters/captures, validates mutability/invocation/escape/crossing, rewrites local IDs, computes cleanup obligations and returns a thunk/environment plus **explicit construction-time retirement facts**. The driver applies those facts at the closure's original source position.
- An if/loop/catch/match retains its sequencing in the driver: snapshot, bind condition/branch, collect exit facts, restore, bind sibling, then join. `BodyState` and `PatternBinding` contain the actual state operations and checks. An extracted leaf must not close over `bodyState` and perform an undocumented second binding pass.
- An index or method receiver is bound once. `PlaceBinding` classifies the resulting value/place and selects checked read/write/mutable-view semantics; the driver then binds index/arguments in the required order and calls finish. Preserve both currently admitted receiver forms under shared PlaceBinding and ordered-driver helpers. Do not broaden admission or require full CORE-INDEX completion; its remaining expression/place matrix follows this refactor.

BoundFlow predicates and ClosureBinding's demand/remap/failure walks are not moved into the driver merely because they traverse BoundExpression. They consume completed semantic data and are acyclic leaf operations. No callback needs to be passed from BodyBinding to those modules. A small local recursive syntax group remains; semantic cases dispatch to direct module functions.

### Declaration completion and ordinary initializer recursion

The b53f2ebc demand graph supersedes the earlier BodyBinding-only constant knot
and after-signature static worklist. Follow [the exact declaration plan](declaration-completion.md).
DeclarationCompletion compiles after real semantic family helpers and before
BodyBinding. Lower helpers return prepared facts and consume completed facts;
the concrete driver sequences demands and cached transitions. One typed
ordinary-initializer callback, wired by Binding, closes the genuine reverse edge.
No driver imports BodyBinding upward and no general body-services record replaces
the current one. Preparation returns before recursive execution; contexts merge
before and after demand, including failures. Preserve the published 128/129 and
256/257 boundaries, lexical scopes, actual-demand closure and late cleanup.

R01a/b/c extracts the kernel, declaration states/preparation, then the demand
driver using the existing initializer runner/body adapter. R02a/b extracts
remaining semantic algorithms and the ordinary driver, then deletes the adapter.
The linked contract owns exact requests/results, owner lifetimes and acceptance.
The historical range table below is an algorithm-disposition aid; declaration
recursion now has this explicitly named owner rather than living in Binding or
being moved wholesale into BodyBinding.

### Type normalization/conformance cycle

Make raw type interning in SemanticTypeCatalog independent of conformance selection. Put `substitute`, `normalizeAssociated`, and the prerequisite/associated-normalization calls that recursively require each other in **one** TypeNormalization module, with the narrow local recursive group visible in that file. `Specialization.provesPrerequisites`, `selectMostSpecific` and `expandPrerequisites` remain their existing owners; TypeNormalization builds their nominal facts and supplies the recursive semantic normalization they require.

The module receives catalogue plus ConformanceRule/AssociatedTypeSlot facts and returns typed failures (recursive associated selection, conflicting/missing normalization as applicable). Its error has IDs/name information, not SyntaxTree or FileId. Source binding maps that failure to the current SEM diagnostic and source range; malformed imported contracts are classified at the import boundary. Never convert an invariant defect to an ordinary source error.

Before associated rules are complete, unresolved associated applications retain their existing symbolic identity. As facts complete, the same normalizer resolves them. The phase is data availability, not a mutable function changing implementation. Every current semantic consumer of `requestApplicationCore`/`substituteType` must call the normalized API where it does today; raw interning is only an internal bottom operation. Do not silently delay canonical identity or add a second equality relation. The extraction must preserve allocation/cache and normalization timing, tested against source-present and source-free contracts before deletion of both old algorithms.

## Complete Binding.fs disposition map

All physical source belongs to the following ranges. Starts name the actual inspected source anchor. A multi-owner row denotes syntactic scaffolding retained in BodyBinding plus the explicitly named semantic leaves; it does not authorize moving the whole range unchanged. The following detailed intrinsic/service rows resolve those multi-owner areas. Blank lines, namespace/open directives and comments travel with the owner of the adjacent item.

| Source lines | Anchor | Target disposition |
|---|---|---|
| 1–146 | FunctionHeader through BuiltinTypeTemplate | BindingModel source records; catalogue template shape becomes TypeId-based semantic data. |
| 147–186 | LocalBinding, BodyBindingState | BodyState. Preserve local availability, retirements, Noop evidence and callable environment obligation. |
| 187–272 | BodyBindingServices | Delete after direct module/data dependencies replace every field; service field map below. |
| 273–329 | Binding, withInterfaceConstants, capability witness/name/diagnostic helpers | BindingModel source helpers; withInterfaceConstants to InterfaceBinding. |
| 330–360 | expressionRange | SourceSyntax.Syntax range helper if shared with Parser; otherwise private BindingModel helper. No semantic policy. |
| 361–601 | bindHeader | FunctionSignatures; primitive structural contract check calls DeclarationContracts. |
| 602–637 | bindBody, bodyState creation | BodyBinding driver + BodyState.create. |
| 638–694 | bindUnsafeOperation, bindUnsafeReconstruction | ForeignExpressionBinding. |
| 695–720 | resolveOwned, tryDefinition | MemberBinding and SemanticTypeCatalog/TypeDefinitions lookups. |
| 721–762 | thread outcome, allocator type predicates | ConcurrencyBinding; allocator identity/classification to StorageBinding. |
| 763–816 | bindCaptured, isCopy | BodyState capture-edge scope; existing OwnershipObligations via TypeDefinitions facts. |
| 817–876 | bindExpected, bindWithoutExpected, callable compatibility | Driver expected-context enter/exit; ExpressionInference and ClosureBinding contract checks. |
| 877–980 | requiresOwnedDisposition, view/local/armed/box facts | BoundFlow and existing OwnershipObligations; body-state query only for armed locals. |
| 981–1144 | addLocal through validateMustDropExit | BodyState + PatternBinding owner-exit validation. |
| 1145–1444 | bindPattern, completeOwnerPattern | PatternBinding. |
| 1445–1651 | resultShape, capturedFailures, transfers, divergence, readCopyView | FailureBinding/BoundFlow; readCopyView to PlaceBinding. |
| 1652–1682 | mapCallbackStatements | ClosureBinding's local rewrite helper. |
| 1683–1951 | bindRepeatedCallback parameter/capture prep and nested state entry | ClosureBinding.prepare and BodyState closure snapshot. |
| 1952–2057 | bindExpressionBody, bind block, restore outer state | BodyBinding's thin recursive body entry; BodyState enter/restore. |
| 2058–2497 | inferCaptures, demand visit, validation, rewrite | ClosureBinding, one normalized demand algorithm. |
| 2498–2799 | failure discovery and propagateReturnedFailure | ClosureBinding completion using FailureBinding facts. |
| 2800–2914 | result/thunk/environment creation and named callback alternative | ClosureBinding completion, MemberBinding selected target; driver only routes source body. |
| 2915–2934 | bindSmallListDrain | StorageBinding callback requirement/finish; driver binds required callback. |
| 2935–3048 | bindCondition | BodyBinding recursive sequencing + PatternBinding/BodyState branch facts. |
| 3049–3102 | bindExpression dispatcher and captured-failure recording | BodyBinding thin driver + FailureBinding/BodyState edge recording. |
| 3103–3310 | bindBinary | NumericBinding operator/type/protocol checks; driver binds left/right once. |
| 3311–3404 | bindExpressionCore, mutableSyntax, bindSumCase/bindEmptyCase | BodyBinding dispatch; PlaceBinding and ConstructionBinding. |
| 3405–4054 | bindArgumentsWithConstraints, bindArguments | ArgumentBinding mapping/checking; ExpressionInference solving; driver one ordered bind pass. |
| 4055–4219 | bindAtomicMethod | AtomicBinding. |
| 4220–4294 | bindCallValues, bindCall | MemberBinding/ArgumentBinding completion; driver binds values. |
| 4295–4484 | resolveInferredFunction, bindInferredCall | ExpressionInference + FunctionApplications; driver executes selected plan. |
| 4485–4590 | bindInterfaceCall, bindInterfaceReceiverCall | MemberBinding protocol/member selection and call construction. |
| 4591–4823 | storage create, discharge provider, list/array constructors | StorageBinding; ClosureBinding for provider callback requirements. |
| 4824–4887 | decodeString, unshadowedName, constantName/ownedConstant | NumericBinding decode; DeclarationIndex lexical lookup; ConstantBinding key resolution. |
| 4888–4949 | integer/string/Boolean expressions | NumericBinding using solved type. |
| 4950–4999 | closure/await/empty case expressions | Driver → ClosureBinding/ConstructionBinding; BodyBinding constructs the existing BoundAwait marker. Shared read-only marker facts may live in earlier BoundFlow; never call later ExecutionBinding here. |
| 5000–5127 | NameExpression value/function/callable lookup | BodyState + MemberBinding + ConstantBinding driver. |
| 5128–5173 | unsafe/passing/labels/Panic/Trap | Driver scopes; ForeignExpressionBinding; ArgumentBinding; FailureBinding stopping facts. |
| 5174–5568 | Fail/Catch/Attempt/Try | Driver child/branch order; FailureBinding semantic construction/state checks. |
| 5569–5603 | unary negation/logical routing | NumericBinding + BodyBinding condition dispatch. |
| 5604–5757 | explicit pointer/native/reconstruction calls | ForeignExpressionBinding (typed operands bound by driver). |
| 5758–5845 | builtin exact numeric conversion calls | NumericBinding/FfiBinding exact conversion identities. |
| 5846–6399 | zero-argument local receiver member dispatch | Intrinsic table below: ForeignExpression/Place/Storage/Member/Concurrency owners. |
| 6400–6990 | local receiver methods with arguments | Intrinsic table below; same owners, ArgumentBinding and AtomicBinding. |
| 6991–7278 | known named/applied type member/case/static callback calls | MemberBinding/ConstructionBinding; ConcurrencyBinding callback plans. |
| 7279–7376 | explicit generic owner/interface calls | MemberBinding/FunctionApplications. |
| 7377–7465 | named/applied function calls | MemberBinding + ExpressionInference + ArgumentBinding; driver evaluation. |
| 7466–8262 | general receiver methods and unsupported call target | Same intrinsic owners as name receiver; BodyBinding binds receiver once. |
| 8263–8402 | fixed array/repeat | ConstructionBinding + ExpressionInference + ConstantBinding/Meta required length. |
| 8403–8447 | tuple | ConstructionBinding + ExpressionInference. |
| 8448–8579 | nominal product | ConstructionBinding + ExpressionInference. |
| 8580–8741 | name/general brackets, case/member value projections | PlaceBinding + ConstructionBinding; driver child evaluation. |
| 8742–9172 | Is/Match/invalid expression | PatternBinding, ConstructionBinding result shape and ExpressionInference arm anchors; driver branch scope. |
| 9173–9360 | bindTransfer, bindOrdinaryTransfer | ArgumentBinding/BodyState ownership transition; driver recursively binds operand. |
| 9361–9388 | break/statement/sequence divergence | BoundFlow. |
| 9389–9451 | completeBodyStatements, obligation definition, owningClosureEnvironment | BodyBinding final result insertion; BoundFlow/OwnershipObligations predicates. |
| 9452–9550 | statements, nested/scoped/pattern blocks | BodyBinding recursive sequencing + BodyState/PatternBinding scopes. |
| 9551–9616 | retainsOwnerLocal, unsafe statement helpers | BoundFlow + ForeignExpressionBinding; driver dispatch. |
| 9617–9709 | UnsafeStatement, UseStatement | BodyBinding scope/initializer order; ForeignExpressionBinding/StorageBinding/BodyState. |
| 9710–9780 | TupleBindingStatement | ConstructionBinding + BodyState. |
| 9781–9826 | ConstantStatement | ConstantBinding completion using ordinary BodyBinding expression route and Meta. |
| 9827–9921 | BindingStatement | Driver context/bind sequencing; ExpressionInference/BodyState/StorageBinding. |
| 9922–10098 | Assignment/FieldAssignment | PlaceBinding/ArgumentBinding/BodyState; driver target then value order. |
| 10099–10181 | ExpressionStatement and Return | Driver dispatch; FailureBinding/ArgumentBinding/BodyState disposition. |
| 10182–10254 | IfStatement | Driver branches and BodyState joins. |
| 10255–10412 | AwaitFor/For lowering | StorageBinding one Iterator protocol plan; BodyBinding executes synthesized control and constructs await markers. The later ExecutionBinding only collects equations/finalizes/validates completed bound program facts. |
| 10413–10521 | While/Loop/Break/Continue | Driver recursion + BodyState retirement/owner checks + BoundFlow. |
| 10522–10933 | Defer and Block | ClosureBinding demand/remapping/environment; BodyState pending cleanup; driver binds nested actions. |
| 10934–11044 | initializer or function-body completion | BodyBinding/ConstantBinding final boundary; no synthesized const function output. |
| 11045–11168 | bindPrimitiveBody | ConcurrencyBinding/DeclarationContracts concrete primitive body construction. |
| 11169–11259 | bindModuleCore inputs/state/context | Binding orchestration, BindingImports and owner-state creation. |
| 11260–11694 | declaration/import collection and name/identity maps | DeclarationIndex + ConstantBinding declaration store. |
| 11695–12071 | type application/constructor/callable/tuple/fixed-array interning | SemanticTypeCatalog; source template/header adapter to DeclarationIndex. |
| 12072–12183 | type argument splitting, alias argument assignment, depth and normalization callback | TypeSyntaxBinding; delete callback in favor of TypeNormalization + fact availability. |
| 12184–12746 | recursive token/name/alias/type application resolution | TypeSyntaxBinding. |
| 12747–12824 | requestApplicationCore, collectResults | SemanticTypeCatalog raw intern + TypeNormalization normalizing request; preserve diagnostic admission in TypeSyntaxBinding. |
| 12825–13038 | resolveType | TypeSyntaxBinding. |
| 13039–13326 | localAliases, definitionFor, boundary validation, ordinary/templates | TypeDefinitions (alias publication from TypeSyntaxBinding). |
| 13327–13442 | resolveInterfaceType, resolveConstraints | InterfaceBinding source signatures using TypeSyntaxBinding. |
| 13443–13981 | interface drafts/associated slots/nominal consuming method/protocol maps | InterfaceBinding; slot facts to shared normalization kernel. |
| 13982–14015 | withAssociatedTypes, opaque/erased/pending function stores | TypeNormalization source-scope adapter; DeclarationContracts/FunctionApplications state. |
| 14016–14391 | functionDeclarations generic/capability/result/parameter/header binding | FunctionSignatures. |
| 14392–14499 | discoverExpression/discoverStatement | TypeSyntaxBinding discovery invoked by Binding before completion; no runtime binding side effects. |
| 14500–14594 | substituteType | Shared TypeNormalization. |
| 14595–14755 | emptySyntax/imported headers/function-name table | FunctionSignatures import adaptation + DeclarationIndex lookup. |
| 14756–14816 | conformance/application/Noop state and structural lookups | ConformanceDeclarations, FunctionApplications, shared catalogue. |
| 14817–15166 | conformancePatternMatcher/matches/prerequisites/overlap | Shared TypeNormalization semantic matcher/proof; source diagnostic selection remains ConformanceBinding. |
| 15167–15375 | obligation definition/Noop evidence/default witnesses | TypeDefinitions + ConformanceDeclarations using existing OwnershipObligations. |
| 15376–15414 | allocator/scoped carrier/callable facts | DeclarationContracts/StorageBinding domain facts. |
| 15415–15798 | inferOwnerArguments/appliedHeader/function/interface application requests | FunctionApplications; inference owner handles principal type equations. |
| 15799–15954 | full/partial function expression and explicit argument resolution | MemberBinding. |
| 15955–16285 | conformance headers, constraints, overlap/parent selection | ConformanceDeclarations; shared Specialization. |
| 16286–16444 | resolveAssociatedTypes and completed associated table | ConformanceBinding, consumes typed signatures/method facts. |
| 16445–16544 | activeAssociatedNormalizations and normalizer installation | Shared TypeNormalization; delete installed-function mechanism. |
| 16545–16614 | pendingFunctionApplications, Rejected/iterator/weak application completion | FunctionApplications + SemanticTypeCatalog/StorageBinding concrete completion requests. |
| 16615–16965 | materializeApplication, propagation, final type graphs | TypeDefinitions using shared catalogue/normalization/SemanticTypeGraph. |
| 16966–17090 | generative/scoped/copy/cleanup shape checks | DeclarationContracts/TypeDefinitions with existing OwnershipObligations. |
| 17091–17259 | generated collection cleanup functions | StorageBinding. |
| 17260–17530 | attributes/trusted/generative/primitive contracts | DeclarationContracts, existing FFI/domain owners. |
| 17531–17661 | cleanup groups, instantiated/imported cleanup maps | DeclarationContracts indexes + MemberBinding lookup. |
| 17662–17675 | resolveTypeExpression | TypeSyntaxBinding source adapter. |
| 17676–17890 | duplicate/value-cycle/storage/generic-concreteness checks | DeclarationIndex for duplicate-function names; TypeDefinitions/SemanticTypeCatalog for value-cycle, storage and generic-concreteness structural facts. |
| 17891–18193 | module link, finalized FFI/callable shape, extern functions | DeclarationContracts + existing FfiBinding; host authorization remains input. |
| 18194–18265 | crossingFacts and admission gate | TypeDefinitions existing Concurrency/Ownership facts; Binding stage stop. |
| 18266–18332 | body outputs, synthetic stores, constant/member-name collision checks | Binding output ownership + ConstantBinding/DeclarationIndex. |
| 18333–18415 | bindConstantInitializer | ConstantBinding prepare/finalize + BodyBinding same expression entry. |
| 18416–18844 | bindDefinition scope, interface method, failure conversion, cleanup lookup | BodyBinding small driver; MemberBinding/FunctionSignatures lexical context. |
| 18845–19767 | BodyBindingServices construction | Delete after field implementations move to owners listed below. |
| 19768–19784 | primitive versus ordinary body dispatch | BodyBinding → primitive owner. |
| 19785–19850 | resolveConstant and top-level completion loop | ConstantBinding lifecycle + DeclarationCompletion demand driver + ordinary initializer callback + Binding loop; current declaration-completion.md overrides this historical range. |
| 19851–19887 | associated constant default completion | Binding invokes BodyBinding initializer and supplies completed values to InterfaceBinding. Live-snapshot scope work, not baseline publication. |
| 19888–19994 | ordinary body collection, context merge, synthetic Noop functions | Binding phase order; ConformanceBinding Noop synthesis after ID merge. |
| 19995–20247 | bound expression/statement calls, callable/interface/defer/drain facts | FunctionApplications/FunctionSummaries domain collectors. |
| 20248–20907 | final conformances, Iterator associated inference, method exactness/constraints | ConformanceBinding.finalize; consumes completed bodies and shared normalization. |
| 20908–21138 | function application closure and specialization local IDs | FunctionApplications; preserve queue-draining and local-ID owner. |
| 21139–21287 | canonical functions, summary dependency graph/import summaries | FunctionSummaries. |
| 21288–22023 | cleanup/exit/effect worklists and contract validation | FunctionSummaries, existing Effects and concrete worklist. |
| 22024–22441 | Take failure disposition analysis/finalization | FunctionSummaries using OwnershipObligations.resolveTakeFailureDispositions. |
| 22442–22662 | inferAccessSummary and publication | FunctionSummaries; preserve boundary normalization and declared ceiling checks. |
| 22663–23127 | execution/host equations, finalization, await validation | ExecutionBinding calling existing Execution. |
| 23128–23215 | interface disposition finalization, unresolved opaque rejection | ConformanceBinding/DeclarationContracts, driven after summaries. |
| 23216–23325 | BoundModule freeze and definite lock recursion diagnostic | Binding; collection results come from owners, existing Concurrency analysis unchanged. |
| 23326–23421 | four public bind entry points | Binding façade; migrate to BindingImports input once callers settle. |

### Receiver intrinsic submap

The name-receiver and general-receiver branches currently intermingle intrinsic and ordinary member selection. During this refactor, move their existing selection into the mapped semantic owners without broadening admitted receiver/index behavior; remaining CORE-INDEX acceptance stays deferred. Selection is not a new method registry.

| Existing source anchor | Final owner |
|---|---|
| RawPointer Read/Take/AssumeNonNull/Out.Take/AssumeInit 5856–5903; Offset/Write 6441–6458; matching general receiver arms in 7466–8260 | ForeignExpressionBinding. |
| Fixed array Count/AsSpan/Iter/Mut/IntoIter 5904–5973; checked reads 6459–6486; bracket source 8580–8673 | StorageBinding traversal/storage contract and PlaceBinding checked access. |
| StringView ByteLength/AsBytes 5974–5985; GetByteChecked 6487–6495 | StorageBinding view facts and PlaceBinding checked access. |
| Shared/Weak selection 5986–6039 | StorageBinding calls existing Ownership.trySharedMember; no duplicated shared/weak semantics. |
| Box/Span/MutableSpan 6040–6141; checked/prefix/split 6496–6537 | StorageBinding + PlaceBinding; split consumes the selected mutable span once. |
| List/OwnedArray 6142–6266; checked accesses 6538–6579; Set/Add/Reserve 6657–6846 | StorageBinding; ArgumentBinding owns incoming-value authority/retirement and failure recovery. |
| SmallList/iterator 6267–6376; checked access/remove/drain/add 6580–6755 | StorageBinding, callback body driver only for Drain. No spill/default allocator/hidden recursive resource destruction. |
| Fallback selected ordinary/interface member 6377–6399 and 6962–6990 | MemberBinding + ExpressionInference/ArgumentBinding; no intrinsic catch-all. |
| Atomic 6424–6440 | AtomicBinding (AtomicSemantics remains the plan owner). |
| Join/Spawn 6847–6961; Thread.Spawn/Thread.Scope 6991–7278; corresponding general receiver paths | ConcurrencyBinding selects required callback contracts; ClosureBinding normalizes authority. |

### Existing service field implementation map

This lists the large implementations currently hidden in the record constructor. The record is deleted only after all these callers use concrete owners.

| Construction source | Fields/anchor | Target |
|---|---|---|
| 18848–18860 | RecordCanonicalFix, RecordClosureAuthority, RecordUnsafeOperation, RecordPatternCall, UnsafeCategory | Direct evidence buffers in binding request plus source adapter for imported FFI facts. |
| 18861–18907 | KnownTypes/AuthenticatedTypes/TypeDefinitions/IsLocalType/ResolveDeclaredApplication/tuple/callable lookups | DeclarationIndex + semantic catalogue/TypeDefinitions; lexical Names separate from nominal representation classification. |
| 18908–18949 | Headers/constants/Methods/StaticMethods | DeclarationIndex, ConstantBinding, MemberBinding indexes. |
| 18950–19070 | ResolveOwnedFunction/GenericApplication/partial owned function | MemberBinding/FunctionApplications. |
| 19071–19097 | SpecializeFunction/PartialFunction/SubstituteInferredType | FunctionApplications/TypeNormalization. |
| 19098–19136 | DischargeCandidates/DirectlyConforms/default Noop evidence | ConformanceDeclarations/MemberBinding; evidence an explicit per-selected-call value, not ambient mutable policy. |
| 19137–19362 | InferFunctionArguments | ExpressionInference using semantic type shapes and Hkt; no duplicated nominal candidate search. |
| 19363–19410 | ContainsInferenceType/ContainsTypeIdentity | ExpressionInference + SemanticTypeCatalog/SemanticTypeGraph. |
| 19411–19441 | IsResultApplication/interface method/failure conversion/opaque flag | DeclarationContracts + MemberBinding + FailureBinding. |
| 19442–19523 | BindOpaqueReturn/BindErasedArgument | DeclarationContracts/MemberBinding selected pack checks. |
| 19524–19637 | builtin/named/authenticated/generic/rejected requests and shape lookup | SemanticTypeCatalog + ConstructionBinding/StorageBinding semantic request adapters. |
| 19638–19666 | fixed arrays/iterator/generative/function allocation | Catalogue/StorageBinding; IDs through SemanticContext, current fork/merge order preserved. |
| 19667–19767 | AllocateClosureEnvironment | ClosureBinding environment shape + catalogue/application/field interning. |

## Placement of deferred product groups

These are destinations for existing and later code. Extract only the implemented subset; do not complete absent inference/defaulting/Scratch or other feature work during this refactor.

| Current work | Durable owner and invariant |
|---|---|
| CORE-CONST-001 | ConstantBinding lexical/dependency/completion state; TypeSyntaxBinding static-position admission; TypeNormalization dependent type identities; existing Meta typed evaluation; NumericPolicy remains compiler source-policy service, not a second parser. Associated initializer Self/parameter scope is lexical data, never guessed from represented nominal type. |
| CORE-INDEX-001 | PlaceBinding and StorageBinding typed index/read/write facts; BodyBinding one evaluation order; ConstructionBinding fixed arrays; downstream verified MIR provenance remains the one Relations/Provenance route. |
| CORE-INFERENCE-001 A | ExpressionInference selected region equations and ready-callback scheduling; ArgumentBinding source-to-parameter mapping; ClosureBinding completed callback results; BodyBinding commits runtime/ownership effects once in source order. |
| CORE-INFERENCE-001 B | Same ExpressionInference owner; ConstructionBinding known nominal payload/field evidence and match arm anchors. No global case search, collection choice, error-policy invention or additional constructor solver. |
| CORE-IO-002/003 | Mostly Std consumers; any compiler repairs belong to failure/disposition/member/application owners by invariant. Do not create IO-specific binder paths. |
| CORE-CONFORMANCE-001 | ConformanceBinding explicit > exact inherent > default fulfillment and completed producer slot identities; shared TypeNormalization prerequisite proof. Default bodies still use the ordinary BodyBinding entry. |
| CORE-NUMERIC-001 A/B | MemberBinding/FailureBinding consuming From and exact implicit eligibility; NumericBinding finite conversions/operators. Meta and downstream numeric semantics remain their owners. |
| CORE-INFERENCE-002 | ExpressionInference exact anchors, canonical literal classes and simultaneous i32 default batches; NumericBinding applies selected widths; Meta checks const-required intermediate arithmetic. Fixed typed locals/constants do not become literals again. |
| CORE-CLOSURE-002 | FunctionSignatures/ClosureBinding for direct callable contracts, DeclarationIndex for true module ownership, same inference owner; ConcurrencyBinding only authenticated boundary checks. No new general callable-family owner. |
| CORE-STORAGE-001/CORE-SCRATCH-001 | StorageBinding semantics and declaration roles; BodyState scope entry/exit; semantic footprint/layout remains downstream codegen owner. No hidden allocator/suspension/escape/fallback. |
| STD-MODERN-001 | Compiler refactor must preserve final ordinary Buk spelling, all source-free contract identities and current numeric-policy mode/debt; zero debt is the later STD-MODERN-001 acceptance, not this refactor’s baseline. The refactor is not a reason to reintroduce aliases, adapters, explicit capture modes, forwarding catches or static numeric literals outside named constants. |

For future implementation of the inference amendment, ExpressionInference's activation cache must contain the typed callback/normalization result and its construction-time capture actions separately. Type evidence may be gathered before runtime evaluation, but it must not prematurely retire a parent owner, duplicate thunk allocation, commit a branch-local refinement, or reset a nested request budget. Keep the executor's actual bounded algorithm; do not implement a second speculative discovery solver merely to make file splitting easier. Successful/deterministic semantic facts may be cached with the real snapshot/type-context identity; cancellation/capacity are not no-solution cache entries.

## Safe extraction order and review obligations

The main plan owns R00–R11 order; the declaration plan owns buildable R01a/b/c
and R02a/b substeps. Start from the adopted partial b53f2ebc feature checkpoint.
Extract shared source/import normalization first, then declaration state and
concrete demand completion. Move body families and summaries in R02, updating
post-body application/disposition snapshots rather than restoring historical
early snapshots. Remove displaced algorithms in each coherent publication.
Binding ends as orchestration over the one owner of every semantic rule. No
new architecture exploration or completion of the five deferred groups is required.

Each settled implementation slice needs the applicable independent reports, exact source-standard acknowledgements, existing root/triggered gates and one S3 before publication. A pure move still needs semantic parity at its actual touched boundaries. No successful receipt or test result is claimed by this planning audit.

Concrete review/check matrix for the root plan:

- Same source diagnostics and ranges for duplicate names, alias cycles/depth, associated recursion and lexical Self shadowing; same malformed input classification at imported boundaries.
- Same normalized Bound/HIR/MIR and source-free generic application IDs/contracts; no output from failed/cancelled normalization and no hidden stable-key dependency in source binding.
- Explicit/inferred closure Look/Change/Take parity, explicit empty capture pins, explicit Copy snapshot, nested demand, immutable Change rejection, repeatable Take rejection and no escape-driven escalation.
- Capture construction-time owner retirement/cleanup transfer, outer rollback/scope restoration, defer consuming exits, pre-entry failure/Panic and nested callable environment obligations.
- Both name/general receiver indexing paths: receiver/index/value evaluated once and ordered, checked failure/Panic, mutable place admission, shared/view restrictions and temporary ownership cleanup.
- Constant forward/cycle/depth/failed-cache cases, local scope/shadowing, inherent generic owner, associated Self/parameter lexical scope, repeat/extents, no generated constant function leakage, source-free named constant parity.
- Preserve currently implemented inference behavior; the following broader acceptance remains deferred to CORE-INFERENCE. Inference field/argument/arm order independence while runtime effects keep source order; exact anchors, one callback activation, default batches, committed typed constants, checked intermediate widths, shared cancellation/work limits.
- Conformance explicit/inherent/default precedence, exact parameter authority and effect/failure/execution contracts, associated constructor/type completion and scoped prerequisite proof; no constraint candidate search added.
- Summary recursive callers, defaults, imported functions, closed thunks, deferred/drain targets, access paths, Take-failure dispositions, runtime host entry, explicit await and await-for ceilings.
- ID ownership: reserve imported identities, retain module/body fork-and-merge, allocate generated Noop/closure/collection functions in the established order, no numeric convention in source binding.

## Frontend seams outside Binding

**KEEP** `Buk.SourceSyntax`'s existing `Text.fs`, `Syntax.fs` compile list. Text owns strict UTF-8 admission/hash/line positions. Syntax.fs already orders token/trivia/diagnostic models (7–118), syntax models (119–417), Lexer (419–670), and Parser (671–2972). No binder dependency or cycle requires more files here. Keep ExpressionSyntax/StatementSyntax/ClosureBodySyntax/ConstantSyntax's real recursive DUs together. Share the expression-range helper only if the parser and binder need exactly the same range; do not use this refactor to create another parser for type/const policy.

**KEEP** `Buk.Project.Project.fs`'s existing model → Target → Loader module structure. Its inspected seams are models (13–162), Target (163–214), bounded path/input policy (215–412), manifest parser (413–1112), native resolution (1113–1257), bounded source inventory (1258–1438), load graph (1439–1753), native-resource verification (1754–1783), and lock serialization/verification (1784–1956). No frontend cycle forces a split. Binding consumes resolved authorities/import facts and does not acquire host path/manifest/lock behavior. Preserve QueryLimits/cancellation and malformed/infrastructure result distinctions.
