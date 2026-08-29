# Compile-Time Evaluation and Generation

This document owns the compiler implementation architecture for Buk's one typed
compile-time evaluator, compile-time executable companions, semantic-view/query
reads, declaration-elaboration closure, generated-input admission, request/
receipt identity, provenance, budgets, package queries, provider expressions and
artifacts. User semantics are owned by
[metaprogramming](../language/metaprogramming.md); the Phase-8 freeze is
[meta architecture](../roadmap/meta-architecture-freeze.md).

## One executable model

Accepted runtime and compile-time bodies share autonomous typed HIR. A body that
may execute in the evaluator normalizes to a versioned
`CompileTimeExecutable`. Runtime execution still proceeds through ordinary MIR;
compile-time execution interprets/executes the verified compile-time form.

`CompileTimeExecutable` is used for both:

- ordinary body-bearing functions invoked from const-required contexts;
- `meta func` bodies with explicit semantic/generation authority.

`meta func` is not a second bytecode/interpreter format. Its executable carries
an authority profile and semantic-view schema requirements in addition to the
ordinary executable identity.

Const results enter runtime HIR/MIR only as canonical stage-stable constants.
Unresolved meta values, semantic views, quotes/splices, evaluator handles,
scratch addresses and generation capabilities are illegal in runtime HIR/MIR.

## Four authority profiles

The evaluator accepts one request shape with four profiles:

```text
Const
Derive
ProviderExpression
Expansion
```

Conceptually:

```text
CompileTimeRequest =
    executable identity
  + invocation/site identity
  + authority profile
  + explicit value inputs
  + semantic query scope
  + declared package/target/input authority
  + evaluator/view schema identities
  + deterministic budget/policy
```

The receipt records:

```text
CompileTimeReceipt =
    exact semantic/index reads
  + declared input/target identities
  + stage-stable result values
  + generated declarations
  + logical artifacts
  + structured diagnostics
  + origin/provenance DAG
  + semantic/public/artifact fingerprints
  + budget counters
```

A cancellation, partial output, schema/cohort mismatch, authority failure,
budget failure or host resource failure never publishes a successful receipt.

## Ordinary const evaluation

`EvaluateConst` executes the actual selected control path under deterministic
const authority. The compiler does not require the entire syntactic function to
be globally pure/const-safe; an untaken branch may contain a runtime operation.
Every operation actually executed must be admitted.

There is no compile-time pseudo-variable and no alternate compile-time meaning
for a function. Existing typed failure/Panic/Trap semantics are preserved:
uncaught typed failure and Panic become compile-time diagnostics; Trap has no
value-producing continuation.

### Scratch

Evaluator scratch is a compiler resource, not a captured/inferred Buk
`Allocator`. Scratch operations are represented by evaluator-owned primitives or
const/meta library abstractions. A source `StorageDestination` requirement is not
satisfied by evaluator scratch. Frozen output verification rejects runtime
allocator/provider identity, raw addresses, live loans/backing, runtime
capabilities and MustDrop/resource obligations.

## Source-free compile-time executable companions

Source-free compilation must preserve ordinary dual-use CTFE. The projection
manifest therefore reserves a separately addressed
`CompileTimeExecutableHash`/companion for exported body-bearing functions. The
companion is lazy: ordinary import/binding/LSP does not load it.

The executable closes over private compile-time body dependencies needed by the
selected function, analogous to generic capsule closure, without publishing
those declarations as public semantic API. Content/schema/cohort authentication
and local executable verification precede use.

A source-free const call loads the selected executable and only its closed
execution dependencies. Executing an IO/FFI/runtime operation still fails the
caller's const authority; source absence does not broaden or narrow semantics.

Exported `meta func` uses the same executable companion format with projected:

- meta signature;
- authority profile/ceiling;
- required semantic-view schemas;
- executable content identity;
- target dependence where applicable;
- declared budget ceiling/policy identity.

Executable companions are hostile bytes until bounded decode, authentication,
schema/cohort compatibility and local semantic verification succeed.

## Semantic views and exact reads

A semantic view is a schema-versioned immutable handle to stable language truth.
It contains stable identities rather than compiler object references. Each view
property/collection call is its own query-backed read.

Examples:

```text
SemanticTypeIdentity
TypeShape
FieldList
TypedMetadataValue(A)
SelectedConformance(I)
OwnershipContract
MustDropContract
FailureContract
ExecutionContract
CrossingContract
BoundaryRelationContract
FfiTreatyFact(symbol, fact)
TargetLayoutFact(target, type)
```

A call equivalent to:

```text
field.Type().Contract().MustDrop()
```

must depend on the MustDrop/resource-contract fingerprint, not on the entire type
record or private bodies. This granularity is part of the architecture, not a
future caching optimization.

Views never expose HIR/MIR/CFG nodes, solver IDs, physical table indices,
internal query objects, local dense IDs or backend plans. Provider-expression
schemas are independently stable public/domain schemas, not HIR wrappers.

Selected **semantic** conformance/specialization identity is a legitimate stable
read. Codegen specialization, monomorphization/devirtualization choice and
optimizer plan are not semantic-view inputs.

## Indexed package queries

There is no `ProgramView` query family. Expansion receives an explicit
`PackageSetIdentity` and composes deterministic indexed queries such as:

```text
TypesWithMetadata(PackageSetIdentity, MetadataTypeIdentity, VisibilityFilter)
FunctionsWithMetadata(...)
InterfacesWithMetadata(...)
ConformancesFor(...)
```

Query result identities are canonical ordered stable declaration identities.
The query depends on the matching index, not every declaration in the package
set. A subsequent semantic view read on one result creates a separate exact
edge.

Package authority verification rejects undeclared packages, dependency-private
source/body reads, and foreign-package emission. Optional local-private queries
require an explicit local-private authority bit and remain confined to the
invoking package.

## Dependency-driven declaration-elaboration closure

The compiler must not hard-code a staging order that prevents a generated type
from being referenced by a later source signature. It also must never expose a
partially mutated declaration universe.

Use immutable dependency-driven declaration-elaboration rounds:

```text
Round 0:
    source declaration seeds
    imports
    metadata/derive/expand request seeds
    unresolved signature references

Round N:
    bind the minimum declaration shapes/contracts needed by executable requests
    evaluate every ready request against snapshot admitted through N-1
    validate/conflict-check/canonicalize outputs
    atomically admit outputs
    discover newly admitted requests for N+1

Closure:
    resolve all remaining declaration signatures against the closed universe
    ordinary body binding -> HIR -> MIR/runtime pipeline
```

Important rules:

- every request in one round sees exactly the same pre-round snapshot;
- sibling outputs are invisible to one another;
- a derive target must bind before its derive executes and cannot depend on its
  own output;
- a source signature may remain deferred until a referenced generated
  declaration appears;
- request/declaration dependency cycles diagnose full ancestry;
- generation rounds, generated nodes and nested requests are hard-budgeted;
- atomic admission order is canonical and independent of worker/source/import
  order.

Internally, `StageEnvironmentIdentity`/equivalent keys the frozen semantic
snapshot visible to an executable request. The exact name is compiler-private;
its invariant is not.

## Generated declaration representation

Generated output uses one typed declaration-input schema. It represents Buk
source semantics, not compiler AST/HIR layout. It is normally constructed by
typed `quote` plus small semantic fragments/collections; there is no public
mirrored declaration/expression/statement builder hierarchy.

Each generated declaration has:

- one owning receipt/invocation;
- deterministic logical output key;
- hygienic identities/names;
- typed construction representation;
- origin DAG;
- semantic fingerprint;
- separately comparable public contract fingerprint.

Generated declaration identity combines producer/invocation identity, logical
output key, canonical generated semantics and source/provenance anchor. Private
fresh names must not perturb public API identity.

## Generated admission

All generated declarations enter the same semantic boundary as source after
category/schema/hygiene/authority validation:

```text
generated declaration input
  -> visibility/name resolution
  -> generic/conformance/coherence
  -> ownership/relations/failure/effects/execution
  -> autonomous HIR + verifier
  -> MIR/runtime lowering where applicable
  -> projection/API diff
```

No generator can mark output "already checked". Generated body-bearing functions
receive ordinary execution/failure/ownership inference. A generated bodyless
contract may publish only the same source-visible ceilings/relations as a
handwritten declaration.

The schema can create complete new nominal types, conformances, helpers and
companions, but no category can reopen an existing type to inject hidden fields,
representation, state or replacement bodies.

## Derive implementation profile

A derive request receives one `DeriveInput` capability and one stable target
`TypeView`. The root public `DeriveView` concept is absent. Compiler-owned derive
implementations and user meta derives consume the same observable semantic
inputs and produce the same typed declaration roles.

Generic requirement normalization is stable/declaration-based. It may eliminate
duplicates and statically declared subsumption; it may not search currently
visible global conformances/conversions to minimize the generated public API.

Compiler-known Eq/Hash/Ord/Clone/From etc. may use optimized implementation code,
but their generated observable semantics, projection and origin shape remain
user-imitable. `@derive(From)` keeps the direct unary-case rule.

## Typed quotation and hygiene

Quotation has typed categories, e.g. type/name/requirement/pattern/expression/
statement/declaration/conformance, inferred where possible. A splice accepts a
value of the required semantic category; arbitrary text never becomes semantic
code.

Name resolution rules:

- quote-local declarations are hygienic;
- generator-definition references resolve at definition site;
- spliced semantic declarations/types reference stable identity;
- spliced `Name` intentionally chooses an identifier;
- call-site lookup requires explicit semantic lookup authority;
- fresh names are private;
- public generated names require stable logical names.

Canonical generated source is a rendering of typed generated semantics for tools
and diagnostics. It is not reparsed to establish meaning.

## Provider-expression pipeline

`expr` is a deliberate source boundary for reified code. The parser/binder first
produces normal typed expression semantics, then the selected provider validates
operations/captures against a versioned domain schema and constructs a stable
provider-expression representation.

Conceptually:

```text
ProviderExpressionKey =
    domain schema identity
  + normalized typed expression semantics
  + stable referenced declaration/type identities
  + capture schema
  + target/domain inputs
```

The provider representation exposes only the domain's admitted operations,
field/function/operator/type identities, captures and origins. It does not embed
normal HIR/CFG identities. Translation output may be a provider-owned runtime
plan, generated declaration or logical artifact as that provider contract allows.

Provider expression normalization/cache keys must not depend on source formatting
or compiler-local IDs.

## Logical artifacts and MetaInput

Declarations and artifacts are separate request outputs. A logical artifact is:

```text
Artifact =
    logical output name
  + media/schema identity
  + deterministic bytes/content
```

The generator never writes a host path. The build graph validates declared
output slots and maps logical names to destinations atomically.

`MetaInput` contains declared logical identity, content, media/schema information
and provenance. It has no arbitrary path traversal/directory access. Embedded
content remains ordinary const data.

External executable tools are modeled outside ordinary meta as hermetic build
actions containing exact toolchain/executable identity, explicit inputs/outputs,
target/platform and sandbox policy. Verified output can feed a later
`MetaInput`. Meta itself does not spawn arbitrary processes.

## Query families

Exact internal names may evolve, but logical query ownership must remain split
rather than one monolithic "run all meta" query. Required families include the
equivalent of:

```text
CompileTimeSignature
CompileTimeExecutable
CompileTimeExecutableCompanion
StageStability
SemanticIndexQuery
SemanticViewRead
DiscoverCompileTimeRequests
ResolveCompileTimeInvocation
EvaluateConst
EvaluateMeta
ValidateCompileTimeResult
GeneratedDeclarationSet
GeneratedAdmission
GeneratedPublicContract
MergeGeneratedDeclarations
DeclarationExpansionClosure
ProviderExpression
ArtifactContent
OriginCompanion
MetaExplain
```

Each query has typed result identity. Dynamic reads during evaluation become
normal query edges and are also serialized in the receipt for explanation/cache
validation.

## Cutoff layers

Do not treat meta output as one blob.

1. Executable/input changed but generated semantic output equal: stop before
   generated admission.
2. Generated implementation changed but public generated contract equal: stop
   public-dependent semantic invalidation.
3. Origin/source-map/tooling companion changed but generated semantics equal:
   tooling-only invalidation.
4. Artifact destination changed but logical artifact content equal: no evaluator
   rerun.
5. Canonical rendered generated source changed while semantic representation is
   equal: rendering/tooling invalidation only.

## FFI semantic views

Phase-7 FFI declarations/treaties/ABI plans are stable authorized meta schemas.
Exact raw symbol, target ABI, treaty fact, evidence and native-dependency reads
become request dependencies. Smart wrapper output is ordinary generated
`Declarations` with no ownership/relation/unsafe/projection bypass.

Missing or contradictory treaty facts block safe generation. The meta evaluator
cannot manufacture ownership/nullability/backing/cleanup/callback quiescence from
pointer shape or naming conventions.

## HKT and specialization

HKT constructor identities, partial constructors, constructor interfaces and
associated constructor families remain stable semantic/query values. Meta should
generate one generic declaration where possible and never enumerate all concrete
applications/eager monomorphizations by default.

The selected nominal conformance/specialization identity can participate in
semantic queries because it is API/query truth. Concrete machine specialization
and optimizer plan remain backend/compiler-owned.

Type lambdas keep their separate dogfood admission test.

## Request budgets

Every request is hard-budgeted for at least:

- evaluator fuel/instruction count;
- recursion and loop/iteration count;
- scratch bytes/live evaluator objects;
- semantic-view read count;
- indexed query result count;
- generated declaration/semantic-node count;
- generated public API growth;
- logical artifact bytes;
- declaration-elaboration rounds;
- nested generator requests;
- generic requirement complexity.

Increasing a budget changes the request policy identity but grants no additional
semantic authority. Wall-clock timeout only cancels; it must not be semantic.
Cancellation never publishes partial success.

## Determinism and security

Compiler hash-table iteration, native pointer identity, host paths, timestamps,
ambient environment, scheduling and last-writer-wins are never observable
semantics. Collection/query ordering is canonical. Output collisions diagnose
all producers.

Default meta cannot access ambient filesystem/environment/network/process/time/
randomness, arbitrary FFI or runtime scheduling. Imported executable companions,
receipts and semantic-view companions are treated as hostile and bounded before
allocation/decoding. A well-formed package cannot self-mint semantic/meta
execution authority.

## Provenance and structured diagnostics

Every generated semantic node keeps an origin DAG:

```text
generated node
  -> quote / fragment / splice
  -> generator frame
  -> derive / expand / provider invocation
  -> semantic read(s)
  -> source/projected input declaration(s)
```

Structured meta issues carry category, anchors, semantic identities,
expected/actual contract facts, generator/domain information and optional safe
fix schema. The compiler owns final rendering. Rebuild explanations consume the
same receipt/read graph rather than reconstructing dependency meaning afterward.

## Performance gates

Meta architecture must not recreate a coarse compile-time bottleneck.

From the first slice:

- a package without const/meta requests executes no evaluator/generation work
  beyond negligible request discovery;
- an unchanged warm request performs zero evaluator work and zero generated
  admission work;
- editing an unobserved private declaration does not rerun an indexed package
  generator;
- editing a generator with semantically equal output cuts off before dependent
  rebuilding;
- ordinary binding/hover does not load compile-time executable companions;
- no semantic-view operation silently materializes a whole package/workspace;
- budget failure occurs before unbounded growth;
- clean/warm generated semantics are deterministic;
- query/receipt traces can explain every rebuild edge.

The current serial/in-memory query executor is sufficient for an initial narrow
vertical slice; it is not permission to design coarse global meta queries.
Parallel/persistent evaluator caching is a later optimization.

## Delivery order

Implementation follows the frozen vertical order:

```text
META-000 doctrine/API reconciliation
META-001 ordinary const evaluation + source-free CompileTimeExecutable companion
META-002 request/receipt/origin/budget + immutable declaration rounds
META-003 typed metadata + compiler-known Eq/Hash/From derives
META-004 restricted user derive + TypeView V1 + quote + Declarations
META-005 generated admission/projection/structured diagnostic evidence
META-006 BinaryCodec + @derive(From) dogfood closure
META-007 provider expression V1 + real provider dogfood
META-008 expand + PackageSet + indexed semantic queries
META-009 logical Artifacts + MetaInput/build mapping
META-010 Smart FFI generation
META-011 exported/cross-package meta closure
```

Implement owners only when their vertical slice becomes real; do not land empty
framework façades. `general-meta` remains designed/unimplemented in capability
truth until executable evidence advances it.
