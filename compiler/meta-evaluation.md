# Compile-Time Evaluation and Generation

This document owns the compiler's one typed evaluator, meta queries, staging
closure, request/receipt identity, generated-input admission, and cross-package
executables. User semantics are in
[metaprogramming](../language/metaprogramming.md).

Accepted compile-time and runtime bodies share autonomous HIR. A verified
compile-time body normalizes to a versioned `MetaExecutable`; only runtime
bodies enter MIR. The evaluator implements ordinary typed Buk semantics plus
stable semantic-view and typed-output primitives.

Delivery is staged and these paragraphs define the reserved architecture, not
present implementation: first const evaluation; then compiler-known derives;
typed metadata; restricted single-TypeView user derive without ProgramView,
artifacts, target-sensitive exported shape, or cross-package executable; then
typed quote/expand and general meta. ProgramView, ArtifactSet, target-sensitive
advanced generation, and cross-package MetaExecutable companions come later.
Resource-bearing generated structures require verified partial-construction
rollback or remain rejected. Provider `expr` is also deferred until Expr/typed
quote plus real provider dogfood can test whether it is redundant.

```text
parse and bind signatures
  -> verified compile-time HIR / MetaExecutable
  -> immutable expansion rounds
  -> EvaluateMeta
  -> validate category, stage stability, authority, hygiene, budgets
  -> typed generated declaration/expression input with origin DAG
  -> ordinary semantic, HIR, MIR, projection, ABI, backend owners
```

Const results enter runtime HIR/MIR only as canonical constants. Unresolved
meta execution, quotations, splices, evaluator handles, and scratch addresses
are illegal in runtime HIR and every MIR phase.

The pre-execution `MetaRequestKey` contains site/category, generator signature
and executable identity, normalized arguments, declared inputs, authority,
target/build authority roots, imported artifacts, schema identities, and
deterministic policy. Exact semantic-view, ModeledTargetFact, and
ModeledBuildFact reads are nested queries discovered during execution and
recorded as query edges and in the post-execution `MetaResultReceipt` with
output hashes, public-fact delta, source maps, diagnostics, and counters.
Cached reuse validates the prior receipt's dependency set before reuse.

FFI semantic views are stable authorized schemas over imported models and
treaties. Exact reads, header/model/tool/target/treaty identities, and evidence
anchors enter the request/receipt. Wrapper results are ordinary DeclSet inputs
with normal admission, provenance, authority, and cutoff; no plugin or
pre-checked IR path exists.

Unicode/globalization table requests bind declared input hashes, generator
schema/executable, target-independent table policy, and exact result identity.
Receipts prove deterministic offline generation and source mapping; unchanged
results cut off while unrelated queries never observe the data.

Required query families include `MetaSignature`, `MetaExecutable`,
`StageStability`, `SemanticViewFact`, `DiscoverMetaRequests`,
`ResolveMetaInvocation`, `EvaluateMeta`, `ValidateMetaResult`,
`MergeGeneratedDeclarations`, `ExpansionClosure`, `EvaluateConst`,
`ExpandExpression`, `MetaExecutableArtifact`, and `MetaExplain`.

```text
DeclarationShape(PackageId, Round, AdmittedDeclarationSetIdentity)
DiscoverMetaRequests(PackageId, Round, DeclarationShapeIdentity)
MergeGeneratedDeclarations(PackageId, Round, ordered MetaResultIdentity[])
ExpansionClosure(PackageId, SeedDeclarationSetIdentity, MetaPolicyIdentity)
```

Compile-time HIR/executables key `StageEnvironmentIdentity`, excluding their own
and future-round output. The derive facet of TypeView is the resolved target
shape before any derive output participates in final conformance collection.

Generated declarations have one owning receipt, hygienic identity, typed
construction tree, and origin DAG. They enter the same declaration-input
boundary as source without string rendering/reparsing and have no coherence or
visibility exception. Same-result cutoff separates generated semantics,
public-fact delta, provenance, artifacts, and diagnostics.

The generated declaration schema represents final source semantics including
`Func`, `Export`, `Change`, `Take`, square generic parameters and applications,
`Requires`, `Erased`, type-owned inherent functions, and `Conformance`.
Generated builders use typed fields rather than keyword strings. No schema
category can reopen a declared type. A generator may create a complete new
type with its functions, or add conformances, companion declarations, helpers,
and metadata; it cannot inject inherent functions into an existing type.
Generated body-bearing functions normally omit execution clauses and always
infer actual Direct, Selectable, or Suspending behavior through ordinary
semantics. They may deliberately publish the same `suspends` Selectable or
`suspends always` Suspending-only ceiling available to source declarations.
Generated bodyless declarations and callable types use those same clauses;
`Requires` never represents execution.

When its later stage is implemented, an exported meta function projects its signature, authority ceiling, required
view/evaluator schemas, executable identity, and a verified content-addressed
companion artifact. Layout-sensitive public output binds `.bki` identity to the
modeled target. Cancellation, partial output, schema mismatch, and host resource
failure never publish successful cache entries.

The `.bki` manifest reserves a separately addressed, compiler-cohort-local
MetaExecutableHash companion. Reservation is not an implementation claim and
ordinary binding/LSP never loads it. HKT constructor parameters, partial
constructors, constructor families/interfaces, type lambdas, and specialization
likewise retain semantic/query/projection identities but are implemented after
ordinary generics, associated items, nominal conformance, relation
polymorphism, and generic capsules. Type lambdas face a later dogfood deletion
test; specialization waits for profiling evidence.
