# Precise declaration/body recursion prescription

This supplements the prior frontend map for current published b53f2ebc. It is a requested target design, not a claim that the proposed types/files exist.

## Final file order and call graph

Add **DeclarationCompletion.fs immediately after ConcurrencyBinding.fs and before BodyBinding.fs** in the final Semantics compile order. BindingModel contains the shared initializer request/result data. Keep FunctionSummaries, ExecutionBinding and the Binding facade after BodyBinding as already planned. All declaration/body semantic family helpers are earlier than DeclarationCompletion.

```text
BindingModel + SemanticTypeCatalog/TypeNormalization
  -> declaration and body-family preparation/completion helpers
  -> DeclarationCompletion
  -> BodyBinding
  -> FunctionSummaries / ExecutionBinding
  -> Binding
```

DeclarationCompletion owns the actual recursive declaration-demand driver from the current group at Binding.fs:12945–18826. It exposes concrete typed operations such as resolveType, findDefinition, findFunctionHeader, resolveConstant, completeInterface and requestApplication. These operations call earlier owners' prepare/finish functions with typed facts; they do not contain the extracted field/type/closure/member/cleanup algorithms. Lower family helpers must never call DeclarationCompletion or BodyBinding. If an algorithm needs another unfinished declaration, split its preparation from completion and let the driver obtain that dependency.

**Exactly one narrowly scoped callback closes the unavoidable reverse edge:** ordinary constant-initializer binding. DeclarationCompletion accepts a typed `bindInitializer` function argument where needed. It never names/imports BodyBinding. This callback requests the existing ordinary expression binder for one prepared initializer; it is not a generic request bus, service object, function dictionary, or second evaluator. No extra interface/virtual service hierarchy is introduced.

BodyBinding calls the concrete DeclarationCompletion operations directly and passes the same `bindInitializer` function plus owner state. The Binding facade closes this one local recursion:

```fsharp
// Target call shape; names are requested contracts, not existing symbols.
let rec bindInitializer request =
    let run =
        BodyBinding.prepareInitializer declarationState bindInitializer request
    run ()

let bindFunction header =
    let run =
        BodyBinding.prepareFunction declarationState bindInitializer header
    run ()
```

The prepare function constructs the body state and returns before the runner evaluates the initializer/body. DeclarationCompletion's constant owner calls bindInitializer after preparing lexical scope and registering active constant evaluation, then Meta evaluates the resulting ordinary bound scalar. Constant dependencies and a body type extent can therefore re-enter the same declaration driver and ordinary binder. There is one expression binder and one scalar evaluator.

A callback argument solely for genuine initializer reentry is permitted even though BodyBindingServices is forbidden in the final architecture. Do not interpret the vtable deletion rule as forbidding this irreducible function parameter, and do not turn it into a wider collection of unrelated body services.

## Exact state and request ownership

- **DeclarationIndex** owns identity/name/source-declaration registration. Registration does not claim representation completion.
- **TypeDefinitions, InterfaceBinding, FunctionSignatures, DeclarationContracts, ConformanceDeclarations** own their respective pending/active/cached-success/cached-diagnostic tables. Their typed begin/finish operations enforce cache publication and active-set cleanup. DeclarationCompletion sequences those operations; it does not mutate every table through exposed Dictionary fields.
- **ConstantBinding** owns named/owned constant keys, active/failed/completed results and existing evaluation budget. Its prepared initializer includes expression, expected type, lexical type substitution, lexical constant map including runtime-name masks, generic parameters, constraints, origin and existing semantic identity/header facts needed by the ordinary binder. The actual request should contain only existing required inputs; no future meta job fields.
- **SemanticTypeCatalog / SemanticContext** remain the sole type interning and semantic-ID authorities respectively. Declarations and bodies share the existing context lifetime. A completion request can allocate even when its caller is a shape/ownership query.
- **BodyState** owns local availability/retirement/cleanup/inherited constants and its current body context. Before entering a completion operation, merge its context into the declaration owner; merge the returned/latest declaration context back in finally on success or failure. This is a concrete helper around the small demand boundary, not wrappers around a 70-field callback record. Preserve final fork/merge ordering too.
- **DeclarationCompletion** owns demand sequencing and one shared data reference per current owner, not copied tables. **Binding** owns outer phase order and drains the actual growing application/body closure before freezing summary inputs.
- The initializer result carries the ordinary bound expression and resulting semantic context, with the existing diagnostic classification. Retained generated callable bodies are still rejected through the existing constant admission rule before a scalar is published. Synthetic initializer function/body identities are allocated once by SemanticContext and are not emitted.

The same conceptual initializer callback remains visible only along DeclarationCompletion ↔ ordinary initializer flow. ArgumentBinding, ClosureBinding, NumericBinding, StorageBinding and other semantic helpers receive prepared facts and return completion facts; they do not acquire arbitrary declaration/body callbacks.

## Buildable R01/R02 execution order

### R01a: shared semantic kernel

Extract semantic catalogs and normalization with the existing source/import callers as already specified. Preserve current completion/state behavior while adapters still live in Binding/Service. Delete each displaced shared algorithm when callers switch. Do not expose source syntax in the shared kernel. No new initializer runner yet.

### R01b: declaration states and preparation facts

Extract BindingModel and DeclarationIndex, then type/interface/signature/conformance declaration owner state plus prepare/finish algorithms in dependency order. Extract the existing source-independent BoundFlow application collectors before FunctionApplications in R01b; they have no BodyState or later-family dependency. R02 adds the remaining body-flow helpers to that same owner. Keep the existing single Binding recursive glue temporarily. This is a normal partial extraction checkpoint, not an alternate binder. Each moved algorithm is removed from its old location immediately. Keep existing body services until their genuine consumers are ready in R02.

### R01c: concrete declaration completion owner

Create DeclarationCompletion with the actual recursive completion glue and existing algorithms not yet extracted by R02 (not duplicate copies). Replace the current declaration-local direct reference to prepareDefinitionBinding with the one typed initializer callback. Binding builds that callback using its existing prepareDefinitionBinding/prepareBodyBinding runner; its existing BodyBindingServices now delegates concrete queries to DeclarationCompletion. This preserves one route and is buildable before the body-family split.

At this checkpoint the compile item is after all currently created declaration/semantic helper modules and before Binding; no empty future family files are created. Later R02 family files are inserted before DeclarationCompletion when their implementation actually moves. The final order above is achieved progressively.

Accept R01 only when registered identities/completion result tables are owned, source/import kernel duplicates removed, demand completion has one explicit owner, preparation returns before recursive execution, and all old callers use that owner. The existing BodyBindingServices record may still exist solely as the unreplaced body adapter scheduled for R02. Do not claim it already deleted.

### R02a: extract body and remaining demand algorithms

Move BodyState, remaining BoundFlow helpers and actual semantic family algorithms into their assigned files. The BoundFlow application collectors required by R01b already have their sole owner. Existing DeclarationCompletion calls their typed preparation/finish functions; it retains only demand recursion/cache transitions. In particular move collection-cleanup semantics to StorageBinding while keeping declaration/body demand on one idempotent owner. Body syntax recursion stays in the current ordinary binder during these buildable checkpoints.

### R02b: finish body driver and remove the old services

Create BodyBinding with the remaining syntax/evaluation recursion and prepared function/initializer runners. Replace BodyBindingServices calls with direct calls to the concrete DeclarationCompletion API or appropriate semantic family owner. Use prepared facts where a family needs another completion; the driver performs that demand. Move the initializer runner knot to Binding as shown above, delete the displaced local ordinary-binder implementation and the entire services record/wrappers. Preserve context pre/post synchronization with the explicit completion-entry helper.

There is no intermediate old/new binder or facade fallback. A retained Binding facade is actual orchestration over the one new owner. R02 closes only after declaration driver and body driver contain sequencing rather than relocated semantic mega-closures, all source-level facts have one named owner, and current failure/evaluation order is preserved.

## Mandatory small preservation set during these structural transitions

Reuse the existing tests for constant 128/129 and source-type 256/257 boundaries; constant lexical/runtime masking and generic own extents; cached declaration failures; body-only generic field/storage summaries; late generated cleanup; imported collection ownership; and bounded shared-suffix/crossing queries. Run these when the corresponding runner/state representation changes, not after every file move. Do not alter source admission depth or process stack size to make the new structure pass. Exactly one terminal root gate remains per settled publication, according to current harness rules.

## Maintainer comments specifically required here

The DeclarationCompletion header explains the declaration/body knot, one initializer callback and concrete demand APIs. The BodyBinding header explains ordinary syntax recursion and preparation versus execution. The Binding runner comment explains that construction frames must return before recursive constants execute. The context-entry helper explains why shape/inference/ownership queries may allocate. Cached-result comments distinguish unknown, active, failed and complete declarations. These explanations record reasoning a maintainer would otherwise have to rediscover.
