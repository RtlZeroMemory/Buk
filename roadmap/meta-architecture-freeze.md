# Semantic Metaprogramming Architecture Freeze

This document is the Phase-8 implementation handoff for Buk metaprogramming.
Normative user semantics live in `language/metaprogramming.md` and
`language/derivation.md`; compiler ownership lives in
`compiler/meta-evaluation.md`. This file records the frozen cross-cutting
architecture and dependency order. It is a design freeze, not an implementation
receipt.

## North star

Buk metaprogramming is a primary language differentiator:

> **Metaprogram against meaning, not syntax.**

Normal users should mostly see ordinary Buk, `const`, and `@derive`. Expert
users may consume stable semantic facts such as ownership/resource category,
typed failure, execution, public relations, crossing, HKT constructor identity,
and authenticated FFI treaty facts, then emit ordinary Buk that is rechecked by
the normal compiler. No generator receives a semantic backdoor.

The usability target is:

- Zig/D-style ordinary-function compile-time evaluation for ordinary values;
- Rust-like derive attachment ergonomics;
- typed semantic generation stronger than token/proc-macro systems;
- Jai-like practical compile-time power without ambient compiler/build
  authority;
- provider expressions for intentionally staged DSL code instead of arbitrary
  function-body/HIR rewriting;
- exact incremental dependencies and source-free package behavior.

## One evaluator, four authority profiles, one admission boundary

There is one compiler-owned typed evaluator and four user-visible invocation
profiles. These are not separate macro languages.

1. **Ordinary const evaluation** — ordinary Buk functions execute at compile
   time when a compile-time-required invocation's actually executed operations
   fit the deterministic const authority ceiling.
2. **Derivation** — `@derive` invokes a restricted target-local semantic view and
   may emit only additive declarations.
3. **Provider expressions** — `expr |...| ...` deliberately reifies one typed
   expression under a provider-defined semantic domain.
4. **Explicit expansion** — `expand` runs a `meta func` with explicit package,
   target, and declared-input authority and may emit declarations and logical
   artifacts into the invoking package.

All four use the same evaluator value model, query engine, budgets, provenance,
origin mapping, deterministic policy, and typed generated-input admission.

## Minimal public concept surface

The essential syntax remains:

```text
const
@derive
meta func
quote
expr
expand
```

Supporting typed library values include `DeriveInput`, `TypeView`,
`FunctionView`, `TypeRef`, `Name`, `Requirement`, `Declarations`, `PackageSet`,
indexed semantic queries, `Artifacts`, `MetaInput`, and explicit `Target` facts.
They are library-shaped semantic values, not additional macro syntaxes.

The following planned public concepts are deleted/replaced before implementation:

```text
DELETE public MetaValue[T]
DELETE root DeriveView
DELETE broad ProgramView / ProgramView.Declarations()
DELETE DeclSet name; use Declarations
DELETE ArtifactSet name/path-writing model; use logical Artifacts
DELETE complete public declaration/conformance/statement builder AST
DELETE arbitrary body/HIR/MIR reflection and rewrite passes
```

`ContractView` is not a separate root universe; stable contract information is a
nested value/view returned by types/functions. Small semantic fragments such as
`Requirement`, `Name`, `TypeRef`, `Metadata`, and `SourceAnchor` remain legal
where they model a concept not naturally expressed by a quote. The prohibition
is against a mirrored compiler AST builder hierarchy, not against useful small
typed constructors.

## Ordinary compile-time evaluation

There is no `const func` and no compile-time-stage pseudo-variable. A function
has one semantic meaning. A particular invocation is compile-time evaluable when
its executed path fits the compile-time authority ceiling.

```buk
func BuildTable(): [u32; 256]
{
    ...
}

const Table = BuildTable();
```

A runtime-only operation in an untaken branch does not poison the invocation.
There is no `IsCompileTime()`/`__ctfe` road for choosing a different algorithm.

Default const authority permits deterministic Direct computation, ordinary
locals, bounded loops/recursion, typed failure/catch, stage-stable text/bytes,
products/sums/arrays, and bounded evaluator scratch. It rejects executed runtime
IO, ambient filesystem/environment/network/process, clocks/randomness, FFI,
suspension/runtime scheduling, native addresses/raw pointer identity, and
runtime capabilities.

Evaluator scratch is compiler-owned, bounded, and is **not** an implicit source
`Allocator`. A function requiring `in: Allocator storage` is not magically
satisfied by compiler scratch. Const-friendly algorithms use value/inline
containers or compile-time library builders whose semantics are evaluator-owned;
expert meta may receive an explicit compile-time scratch capability. No runtime
allocator identity, pointer, live loan, retained backing, or MustDrop obligation
may cross into a frozen result.

Uncaught typed failure is a compile-time diagnostic with the ordinary failure
value/call trace. Panic during evaluation is a diagnostic. Trap cannot produce a
value.

### Source-free ordinary CTFE

Source-present and source-free packages must not have different compile-time
semantics. Package publication therefore reserves a lazily loaded,
content-addressed **CompileTimeExecutable** companion for exported body-bearing
functions. It is derived from autonomous typed HIR and closes over the private
compile-time dependency bodies required to execute the function, analogous to a
generic capsule. Ordinary binding/LSP does not load it.

A source-free const call loads only the selected function's executable companion
and its closed private dependencies. The companion exposes no source text or
private declaration API. Schema/cohort/content authentication and local semantic
verification precede execution. If an executed operation exceeds const authority,
the invocation diagnoses exactly as it would with source present.

This companion model also backs exported `meta func` executables; meta functions
add an explicit authority-profile contract rather than inventing a second
executable format.

## Stable semantic reflection boundary

Expose stable language semantics, never compiler implementation structure.

Stable generation input includes, under the applicable authority:

- declaration/package/module identity and visibility;
- generic parameters, HKT constructor identity/arity/holes, normalized public
  constraints and associated items;
- product fields/sum variants and resolved semantic types;
- typed metadata;
- nominal interface/conformance identity;
- function signatures and receiver/parameter dispositions;
- typed failure and public fallible-Take outcome summaries;
- Direct/Selectable/Suspending execution contracts;
- effects, allocation/storage contracts;
- Copy/MoveOnly/MustDrop/StorageReclaim/Discharge categories;
- finite public boundary relations;
- Send/Share/Sync/ThreadLocal/NoSend/NoSuspend;
- authenticated FFI raw/treaty/cleanup/retention/error facts;
- target-independent representation category;
- target layout/ABI only under explicit target authority;
- generated producer/provenance identity.

Do not expose as generation input:

- arbitrary normal function bodies;
- syntax/compiler AST;
- HIR/MIR nodes or phases;
- CFG block identity;
- LoanId/RegionId/OriginId/PointId;
- internal query keys or dense snapshot-local IDs;
- inferred vectorization/backend plans or physical registers.

Semantic specialization needs one refinement: the **selected nominal
conformance/specialization identity** is stable semantic truth and may be
observed through ordinary conformance queries. Backend monomorphization,
devirtualization, machine-body selection, or optimizer specialization decisions
are not meta input.

Generators should inspect coarse stable contract facts to choose API/code shape,
then emit ordinary Buk and let normal admission infer/check exact local loans,
moves, partial initialization, cleanup edges, fallible-Take disposition,
NoSuspend liveness, and field-sensitive conflicts.

## Derive profile

A user derive has the shape:

```text
(DeriveInput, typed options) -> Declarations
```

`DeriveInput` owns invocation authority and provides the target `TypeView`,
application/option source anchors, structured diagnostics, and hygienic private
name creation. It does not enumerate packages or see sibling derive outputs in
the same round.

Derives are deterministic, target-local, add-only, role-bounded, budgeted, and
source-free-capable. They may emit conformances, helper functions, companion
types/constants, private hygienic implementation declarations, and metadata on
their own output. They may not mutate existing fields, representation, layout,
visibility, ownership/resource category, existing bodies, or hidden runtime
state, and may not emit into another package.

Compiler-known derives and user derives share the same observable view, output
roles, generated admission, projection, and provenance contract. Built-ins may
execute faster internally but must be user-imitable. `@derive(From)` remains the
frozen direct-unary-case rule and adds no conversion chaining.

Generated generic requirements are semantic requirements. Normalization may
remove duplicates and requirements subsumed by stable declared constraint
relationships. It must not minimize against accidental currently-visible global
conformances or search the environment for a weaker public API.

## Typed quotation and hygiene

`quote` is the primary general code-construction mechanism. It produces typed,
well-scoped fragments such as type/name/requirement/pattern/expression/statement/
declaration/conformance categories inferred from context where possible.
Splices are semantic identities/values, never arbitrary source strings.

Quotation hygiene law:

1. declarations introduced lexically inside a quote are hygienic by default;
2. generator-definition names resolve at definition site;
3. spliced types/declarations refer by semantic identity, not textual lookup;
4. spliced `Name` intentionally chooses an identifier;
5. call-site lookup requires an explicit semantic lookup capability;
6. fresh names are private and cannot define public API identity;
7. public generated names require deterministic logical names.

Ordinary collections compose dynamic repeated fragments. Small typed fragments
are allowed when they represent semantic concepts; there is no second complete
builder language. Canonical generated Buk rendering exists for diagnostics,
`buk expand`, docs, and later IDE virtual documents, but the compiler does not
reparse that rendering to establish semantics.

## Provider expressions

Provider expressions are a first-class differentiator and the only general
user-facing code-reification road:

```buk
let adults = db.Users()
    .Filter(expr |user| user.Active and user.Age >= minimumAge);
```

Conceptually the bound value is `Expr[Domain,T]`: `Domain` names a provider's
stable admitted semantic vocabulary and `T` is the expression's typed callable
shape/result. Target typing should usually hide the explicit type.

The compiler binds the expression normally, then admits a provider expression
only if every operation/capture fits the provider contract. Providers receive a
stable provider schema with resolved field/function/operator/type identities,
captures, and origins—not Buk HIR.

Provider domains may power SQL, validation, packet filters, shaders, portable
compute/SIMD kernels, and similar intentionally staged DSLs. General normal body
reflection/rewrite remains forbidden. Compiler-owned optimization and tracing
remain compiler responsibilities rather than user rewrite hooks.

## Explicit expansion and package queries

There is no broad `ProgramView` and no implicit whole-world view. Package-level
meta receives an explicit `PackageSet` and uses indexed semantic queries:

```buk
let messages = packages.Types()
    .WithMetadata[Protocol.Message]()
    .PublicOnly()
    .OrderByIdentity()
    .Collect();
```

The package set, query predicate/index identity, ordered result identities, and
subsequent exact semantic-property reads are independently fingerprinted. An
unrelated declaration that cannot match the index does not invalidate the
request.

A package-local expansion may inspect public projected semantics of packages in
its explicit set and, only under explicit local-private authority, its own
private declarations. It cannot inspect dependency private source/bodies,
undeclared packages, or host workspace files. An expansion emits declarations
only into the invoking package or a compiler-created private generated module
owned by it. Downstream meta never mutates upstream semantics.

## Immutable declaration-elaboration rounds

Meta ordering is deterministic and cannot depend on source/import/worker order.
Buk uses dependency-driven immutable **declaration-elaboration rounds**, not a
rigid phase sequence that would forbid useful generated declarations in later
source signatures.

- Round 0 collects source declaration seeds, metadata/derive/expand requests,
  imports, and unresolved signature references without requiring every generated
  name to exist yet.
- The compiler binds the subset of declaration shape/contracts needed to make a
  request executable. A derive target itself must be semantically bound before
  its derive runs; a derive therefore cannot generate a declaration required to
  bind its own target.
- Every request in round N reads one frozen semantic snapshot admitted through
  round N-1.
- Sibling outputs from round N are invisible to each other.
- Outputs are category/authority/conflict checked, canonically ordered, and
  admitted atomically.
- Newly generated derive/expand requests become candidates in round N+1.
- Source declarations whose signatures reference generated names may finish
  binding after those names are admitted, provided the dependency graph is
  acyclic.
- A request that depends directly or indirectly on semantic facts produced by
  itself is a generation cycle and diagnoses the request/declaration ancestry.
- After declaration-elaboration closure, ordinary final body checking/HIR/MIR
  proceeds over the closed declaration universe.

Hard round/output/fuel budgets bound cascades. This preserves useful generation
without making scheduling order semantic.

## Logical artifacts and build integration

Code declarations and artifacts are distinct output channels. `Artifacts`
contains logical name, media/schema identity, and deterministic content; meta
never chooses arbitrary filesystem paths. The manifest/build graph maps declared
logical output slots to destinations.

`MetaInput` supplies declared content by logical identity with bytes/text,
media/schema information, and provenance. Ordinary meta has no arbitrary path,
directory, environment, network, process, clock, random, or FFI authority.
External tools such as Clang or shader compilers are separate declared hermetic
`ToolAction`s with toolchain identity, explicit inputs/outputs, target, sandbox,
and receipt; verified outputs may become later `MetaInput`s.

Artifact identity includes producer executable, invocation, exact reads/inputs,
target where applicable, logical output name, media/schema identity, and content
hash. A physical destination change with identical content does not rerun meta.

## Exact reads, receipts, and incrementality

Every semantic view is immutable, lazy, schema-versioned, query-integrated, and
identity-bearing without holding compiler object pointers. A property read is a
fine-grained query dependency. For example,
`field.Type().Contract().MustDrop()` depends on the stable MustDrop contract
fingerprint, not every property or body of the type.

Each compile-time request records:

- executable/invocation/profile identity;
- explicit values, package set, target, declared inputs, policy/budget;
- exact semantic/index reads;
- generated declarations/logical artifacts;
- structured diagnostics;
- origin/provenance DAG;
- semantic/public/artifact fingerprints;
- budget consumption.

Output cutoff is layered: equal evaluator output may stop before admission;
changed private generated implementation with equal public contract may stop
public-dependent invalidation; tooling/origin-only changes do not force code
rebuilds.

No-meta packages must execute no evaluator/generator work except negligible
structural discovery. Warm unchanged requests perform no evaluator or generated
admission work. Performance tests for exact invalidation begin with the first
meta slice; the architecture must not wait for future persistent/parallel query
caches to become fine-grained.

## Budgets and authority

Every request is cancellation-safe and hard-budgeted for evaluator fuel,
recursion/iterations, scratch/live objects, semantic reads, query-result count,
generated declarations/semantic nodes, public API growth, artifact bytes,
rounds, nested requests, and generic requirement complexity. Explicitly larger
budgets may be configured, but budget values become request inputs and never
grant additional semantic authority.

Default meta cannot read ambient filesystem/environment/network/process/time or
randomness, invoke arbitrary FFI, suspend, or start runtime threads. Imported
compile-time executable companions are hostile bytes until bounded decoding,
content/authentication/schema/cohort verification, local semantic validation,
and authority/budget checks succeed.

## Diagnostics and origin

Every generated node retains an origin DAG:

```text
generated node
  -> quote / typed fragment / splice
  -> generator frame
  -> derive or expand invocation
  -> semantic input(s)
  -> original source/projected declaration
```

Generators emit structured issues with category, anchors, semantic identities,
expected/actual contract facts, domain message, and optional safe fix schema.
Final rendering belongs to the compiler. A generated admission failure must be
explainable from the original derive/expand/provider expression without forcing
users to debug virtual generated source.

The design reserves later tools such as `buk expand`, `buk explain derive`,
`buk explain meta`, `buk explain generated`, `buk explain rebuild`, and
`buk emit meta-receipt`; product tooling remains a later phase.

## Source-free package law

Generated public declarations, typed metadata, semantic views promised across
package boundaries, compile-time/meta executable companions, exact required
view/evaluator schemas, producer/provenance identity, package-query contracts,
and target-sensitive public output participate in authenticated `.bki`
projection. Ordinary consumers do not load executable companions unless they
actually execute compile-time code.

A source-free package cannot gain or lose semantic generation power relative to
source-present compilation. Hostile `.bki`/companions cannot mint Copy,
Send/Share/Sync, retained backing, cleanup, no_panic/no_trap, FFI safety,
execution, ownership disposition, or meta authority.

## Implementation order

Phase-8 implementation follows vertical evidence, not empty framework breadth:

```text
META-000  doctrine/API reconciliation (this freeze)
META-001  ordinary dual-use const evaluator + source-free executable companion
META-002  request/receipt/origin/budget + immutable declaration rounds
META-003  typed metadata + compiler-known Eq/Hash/From derives
META-004  restricted user derive + TypeView V1 + quote + Declarations
META-005  generated admission diagnostics/projection/explain substrate
META-006  real BinaryCodec + @derive(From) dogfood closure
META-007  provider expression V1 + one real provider dogfood
META-008  explicit expand + PackageSet + indexed semantic queries
META-009  logical Artifacts + MetaInput/build mapping
META-010  Smart FFI generation over Phase-7 treaties
META-011  exported/cross-package meta executables and registry closure
```

HKT identity should be consumed where already implemented by the Phase-8 order;
meta must not eagerly enumerate HKT instantiations. Type lambdas retain their
existing dogfood admission gate.

## Explicit non-goals

Buk does not add token streams as the primary meta API, arbitrary source-string
insertion, public mutable AST/HIR/MIR, normal-function body reflection, user
compiler optimization passes, generated mutation of existing declarations,
hidden field/layout/state injection, runtime reflection required by derives,
source-required dependency meta, implicit whole-workspace scans, downstream
emission upstream, import/registration-order semantics, ambient build scripts,
`__ctfe`-style phase introspection, public `MetaValue[T]`, a separate macro
language, generator-authored safety facts, unbounded compile-time execution,
Future/Task wrapper generation, stringly FFI safety inference, or eager generic/
HKT instance enumeration.

## Freeze status

The architecture above is design-cemented for Phase 8. Implementation status
must remain truthful: `general-meta` stays designed/unimplemented until
executable evidence advances its capability ledger. If implementation reveals a
true semantic contradiction, stop and reopen the smallest owning doctrine;
normal engineering difficulty is not a design blocker.

## Early useful derive delivery

The 17 September 2026 reconciliation confirms the existing order: From/Eq/Hash
delivery must not wait for provider expressions or package-wide expansion.
At the first eligible Meta vertical, deliver one real error-domain
`@derive(From)` consumer with the minimal settled evaluator, immutable semantic
view, generated admission, diagnostic/origin and source-free requirements.
Compiler-known code uses ordinary nominal conformance admission; no privileged
conversion bypass or second evaluator is allowed. Demonstrate user-imitability
through the restricted derive surface before claiming that contract complete.

Acceptance includes distinct unary payloads, normalized duplicate-source refusal
(aliases/substitution), MoveOnly/MustDrop payload preservation and cleanup,
generic/source-free use and unchanged identity/Never/one-direct-From propagation.
Publish an end-to-end consumer, not only a list of recognized derive names.
Intrinsic finite-enum Eq/Hash stays in CORE-ENUM-001 and needs no general derive
completion. Clone keeps CORE-CLONE-BACKING-001's reconstruction prerequisites.
The current language queue stays authoritative; this milestone sharpens staged
Meta delivery without pulling all Meta ahead of S14 or its immediate successors.
