# Buk Metaprogramming

This document owns Buk compile-time evaluation, `meta func`, semantic views,
derivation, quotation, provider expressions, explicit expansion, authority,
staging, hygiene, package queries, and generated artifacts.

The governing product goal is:

> **Metaprogram against meaning, not syntax.**

Buk should make ordinary compile-time programming feel like ordinary Buk while
letting expert generators consume stable semantic facts that token/AST macro
systems normally cannot see: ownership/resource category, typed failure,
execution, public relations, crossing, HKT constructor identity, and
authenticated FFI treaty facts. Generated output remains ordinary Buk and gains
no semantic privilege.

The final architecture is frozen as **one typed evaluator, four authority
profiles, and one generated-input admission boundary**. The cross-cutting Phase-8
handoff is recorded in `../roadmap/meta-architecture-freeze.md`.

Current implementation: module `const Name [: Type] = expression;` and exported
module constants admit ordinary integer, bool and Rune values, checked integer
arithmetic, Rune comparisons, Boolean operations and named constant dependencies. Binding uses isolated module
scope; Meta evaluates the typed expression with a shared 65,536-step budget and
128-level evaluation/dependency limits. Failed dependencies are cached as well as
successful values. Cycles, overflow and unsupported operations reject compilation.
Projected constants contain their normalized type/value, so importing one requires
neither its initializer source nor a runtime callable. Local scalar constants use
the same parser, scalar
domain and evaluator, with a shared 65,536-step budget per function binding and the
same 128-level expression limit. Local visibility is sequential and lexical; active
runtime/local-constant names cannot be redeclared, while module constants can be
shadowed. Blocks and closure bodies restore outer constant scope. Closure parameters
retain runtime-name precedence. Values normalize without runtime locals, captures,
cleanup or callable wrappers, including in generic bodies and explicit empty-capture
closures. An erased constant neither discharges nor interrupts a pending immediate
runtime ownership obligation.

Evaluated runtime reads/calls remain unsupported. Short-circuit evaluation can skip
runtime reads/calls without emitting them, but ordinary source typing and ownership
join checks still apply; the existing SEM169 resource-join refusal is retained.
Inherent constants share module scalar evaluation and dependency caching;
their semantic owner/name pair remains distinct from module names. Qualified
references and type aliases select the same owner. The existing authenticated
owner/member key transports normalized exported values without initializer source.
Generic owners retain one typed scalar recipe in their declaration's lexical
parameter context. Each owner application substitutes its exact arguments before
evaluation; no first concrete application chooses later values. Parameters shadow
module aliases and nominal names. Const parameters and arguments have exact
`usize` kind; they are not runtime types.
Interface scalar defaults and explicitly supplied conformance values now use the
same ordinary isolated binder and Meta evaluator, including named module/inherent
dependencies, exact substituted required-slot types and checked scalar expressions.
Pending defaults complete before ordinary bodies and final conformances; an invalid
default rejects even when overridden. Projection and source-deleted import retain
the scalar recipes and substituted types. Qualified associated selection uses the
exact conformance head; constrained `T.Value` uses the owning declaration's
prerequisites. Dependent defaults are checked after substitution before an override
is accepted. HIR, MIR and projection independently require the same signature and
prerequisite evidence, including values used only in a signature.
Fixed-array repeat counts use ordinary lexical expression binding with expected
`usize`, then the same evaluator and per-body work budget as local constants.
Named module/inherent and earlier local dependencies normalize into the existing
array type and repeat node. Other integer widths do not implicitly become `usize`.
The element remains one runtime expression, evaluated once even for zero count;
Copy is required for every repeat. Named fixed-array type extents and SmallList
capacities now use the published declaration-completion and ordinary const path,
including source-deleted consumers. Fixed-array extents/repeats and SmallList
capacities retain typed dependent extents until exact substitution supplies their
layout. C packing operands use the same evaluator followed by the existing packing
restrictions. The [S01 inventory](../roadmap/history/s01-const-index-acceptance.md) names the
admitted positions and evidence qualifications. Ordinary function execution and
the remaining general Meta profiles below are not implemented by this admission.

The accepted [local inference amendment](inference.md#delayed-integer-defaulting--separate-semantic-amendment)
resolves numeric operand widths before required-const evaluation. The same Meta
owner checks every intermediate at that bound width; it cannot compute wider
and cast, reinterpret an already typed const, or use a separate literal evaluator.
This is scheduled CORE-INFERENCE-002 behavior, not additional admission claimed
by the current implementation summary above.

## One evaluator, four profiles

The profiles are not four macro languages. They share evaluator semantics,
query/provenance machinery, budgets, deterministic policy, and admission.

1. **Ordinary const evaluation** — an ordinary Buk function executes at compile
   time when a compile-time-required invocation's actually executed operations
   fit deterministic const authority.
2. **Derivation** — `@derive` invokes one restricted target-local semantic input
   and emits additive `Declarations`.
3. **Provider expressions** — `expr |...| ...` deliberately reifies one typed
   expression under a provider-defined semantic vocabulary.
4. **Explicit expansion** — `expand` invokes compile-time generation with
   explicit package/target/input authority and may emit declarations and logical
   artifacts into the invoking package.

The essential syntax is deliberately small:

```text
const
@derive
meta func
quote
expr
expand
```

Supporting names such as `DeriveInput`, `TypeView`, `Requirement`,
`Declarations`, `PackageSet`, `Artifacts`, and `MetaInput` are typed library
values, not separate macro syntaxes.

Buk does **not** expose public `MetaValue[T]`, a root `DeriveView`, a broad
`ProgramView`, `DeclSet`, path-writing `ArtifactSet`, a complete public builder
AST, arbitrary body/HIR/MIR reflection, or user rewrite passes.

## Ordinary compile-time evaluation

There is no `const func`. An ordinary function has one semantic meaning and may
execute at runtime or compile time.

```buk
func BuildAsciiClassTable(): [u8; 256]
{
    var table = [0; 256];

    for value in 0..256
    {
        table[value] =
            if IsAsciiLetter(value)
            {
                1
            }
            else if IsAsciiDigit(value)
            {
                2
            }
            else
            {
                0
            };
    }

    return table;
}

const AsciiClass = BuildAsciiClassTable();
```

Const evaluability is invocation-sensitive. A forbidden runtime operation in an
untaken branch does not poison a compile-time invocation:

```buk
func LoadPolicy(
    embedded: bool,
    embeddedText: StringView,
): Policy fails PolicyError
{
    if embedded
    {
        return ParsePolicy(embeddedText);
    }

    return ReadRuntimePolicy();
}

const DefaultPolicy =
    LoadPolicy(
        embedded: true,
        embeddedText: DefaultPolicyText,
    );
```

Buk deliberately has no `IsCompileTime()`/`__ctfe` pseudo-variable. Source code
cannot choose a different algorithm merely because the evaluator is executing
it. The only distinction is whether the selected invocation can complete under
compile-time authority.

Compile-time-required contexts include public/local const initialization, const
generic values and native array extents, typed metadata payloads/defaults,
derive/expand options, and other compiler-owned static requirements.

### Deterministic const authority

Allowed by default:

- Direct deterministic ordinary computation;
- ordinary immutable and local mutable values;
- bounded loops and recursion;
- products, sums, arrays, stage-stable text/bytes and const-friendly builders;
- typed failure and `catch`;
- deterministic compiler scratch;
- calls to other functions along admitted executed paths.

Rejected when executed:

- runtime IO;
- arbitrary filesystem/environment/network/process access;
- wall/monotonic clocks or nondeterministic randomness;
- FFI;
- runtime thread/scheduler operations or suspension;
- native address/raw-pointer identity;
- runtime-only capability instances.

Typed failure retains ordinary semantics. An uncaught typed failure becomes a
compile-time diagnostic preserving the failure value and evaluator call trace.
A proven Panic is a compile-time diagnostic. Trap cannot produce a value.

### Scratch and storage

Evaluator scratch is compiler-owned, bounded, and is **not** an implicit
source-level `Allocator`. A source function declaring `in storage: Allocator`
is not automatically satisfiable merely because the evaluator can allocate.
Compile-time algorithms should use stage-stable values, inline containers, or
const/meta library builders whose scratch semantics are explicitly evaluator-
owned. Expert meta may receive an explicit compile-time scratch capability when
needed.

No runtime allocator identity, raw pointer, live loan, retained runtime backing,
runtime resource owner, or MustDrop obligation may cross into a frozen const
result. Scratch is reclaimed when the evaluation request ends.

### Source-free const execution

Source-present and source-free packages have the same compile-time semantics.
An exported body-bearing function therefore has a lazily addressed
`CompileTimeExecutable` companion in published package metadata. It is derived
from typed autonomous HIR and closes over private body dependencies needed to
execute the selected function, like a generic capsule. Consumers load it only
when a source-free const/meta invocation executes that function; ordinary
binding/hover does not load it.

The companion exposes no dependency source or private declarations. It is
content-addressed, schema/cohort checked, authenticated, locally verified, and
executed under the caller's authority/budget. An operation forbidden by const
authority diagnoses identically with or without dependency source.

`meta func` uses the same executable format plus an explicit semantic-authority
profile; there is no second interpreter/runtime.

## `meta func`

A `meta func` is compile-time-only because it consumes semantic/generation
authority or because its result is a generated semantic value. It may use
ordinary Buk computation, generics/HKT, iteration, patterns, closures, typed
failure, and bounded compiler scratch. Meta execution is Direct and cannot
suspend.

Default meta has no ambient filesystem, environment, network, process, clock,
randomness, FFI, or runtime thread authority. Target facts, declared package
sets, declared inputs, and logical artifact outputs are explicit authorities and
become request dependencies.

## Stable semantic views

Views are immutable, lazy, schema-versioned, query-integrated, deterministic,
identity-bearing semantic handles. They are unavailable at runtime and never
expose compiler object pointers or dense local IDs.

Stable reflection may expose, under the applicable profile:

- declaration/package/module identity and visibility;
- generic parameters, normalized public requirements and associated items;
- HKT constructor identity, arity, holes and associated constructor families;
- declared product fields and sum variants in semantic order;
- resolved field/variant types and typed metadata;
- nominal interfaces/conformance identities;
- function signatures and receiver/parameter dispositions;
- typed failure and public fallible-Take outcome summaries;
- Direct/Selectable/Suspending execution contracts;
- effects, allocation and storage contracts;
- Copy/MoveOnly/MustDrop/StorageReclaim/Discharge categories;
- finite public boundary relations;
- Send/Share/Sync/ThreadLocal/NoSend/NoSuspend;
- authenticated FFI raw declaration/treaty/cleanup/retention/error facts;
- generated producer/provenance identity;
- target-independent representation category;
- target layout/ABI facts only under explicit target authority.

General generation cannot inspect arbitrary normal function bodies, source AST,
binder internals, HIR/MIR, CFG block identity, solver IDs, internal query nodes,
dense snapshot IDs, vectorization/optimizer plans, or backend instructions.

The stable **selected nominal conformance/specialization identity** is semantic
truth and may be observed by ordinary conformance queries. Backend
monomorphization, devirtualization, machine-body choice, and optimizer
specialization are not generation inputs.

Generators should normally inspect coarse public contract facts to choose an API
or code shape, emit ordinary Buk, and let normal semantic admission infer/check
local moves, loans, partial initialization, cleanup edges, fallible-Take
disposition, NoSuspend liveness, and branch-sensitive ownership.

Example:

```buk
let contract = field.Type().Contract();

match contract.Ownership()
{
    .Copy => GenerateCopyPath(field),
    .MoveOnly => GenerateMovePath(field),
    .MustDrop => GenerateResourcePath(field),
}
```

A generator never receives `LoanId` or reconstructs the borrow solver.

## Typed metadata

`@attribute` declares an ordinary compile-time metadata type:

```buk
@attribute(targets: [.Field])
export struct Field
{
    Rename: Option[StringView] = .None;
    Ignore: bool = false;
}

export struct User
{
    @Json.Field(Rename: .Some("user_name"))
    Name: String;
}
```

The nonempty `targets` value uses the compiler-known declaration-target cases.
A metadata type is a non-generic struct whose fields and ordinary const defaults
define its typed payload. The fully defaulted value must be stage-stable.
Unknown, duplicate, missing, wrong-typed, unstable, or wrong-target arguments
diagnose at the application.

One exact metadata type occurs at most once on a target; a list-valued payload
models real multiplicity. Attaching metadata stores no runtime bytes, starts no
expansion, and emits no runtime reflection table. Compiler structural attributes
such as `@repr`, `@derive`, `@cleanup`, `@must_drop`, and `@link` remain closed
semantic cases that user metadata cannot redefine.

`HasMetadata[A]()`/`Metadata[A]()` (or the final equivalent library spelling)
resolve exact semantic metadata identity and return ordinary stage-stable values;
users never parse token text. Every presence/value read is a fine-grained query
dependency.

## Derivation

Derivation details are owned by `derivation.md`. The final user-derive shape is:

```text
(DeriveInput, typed options) -> Declarations
```

Example:

```buk
export meta func BinaryCodec(
    input: DeriveInput,
    options: CodecOptions = .Default,
): Declarations
{
    let target = input.Target();

    let requirements =
        target.Fields()
            .Where(|field| not field.HasMetadata[Wire.Skip]())
            .Map(|field|
                requirement field.Type(): BinaryCodec
                    because field
            )
            .Minimal();

    return Declarations.Of(
        quote
        {
            conform $(target.Type()) to BinaryCodec
                requires $(requirements...)
            {
                ...
            }
        },
    );
}
```

`DeriveInput` owns invocation-local authority: target, derive application/option
anchors, structured errors/warnings, and hygienic private-name creation. It has
no package enumeration authority and cannot observe sibling derive output from
the same generation round.

Requirements may be normalized by the ordinary stable constraint model to
remove duplicates and declared subsumption. They must **not** be minimized by
searching accidental currently-visible global conformances or conversions.

Compiler-known derives are required to be observably user-imitable through the
same input facts, allowed output roles, projection and admission contract.

## Typed quotation

`quote` is the primary general generated-code construction road. Context assigns
or verifies typed categories such as type/name/requirement/pattern/expression/
statement/declaration/conformance. Splices accept semantic identities and
stage-stable values, never arbitrary source text.

```buk
let temporary = input.FreshName("decoded");

let body =
    quote
    {
        let $(temporary) =
            $(field.Type()).Decode(change input);

        return take $(temporary);
    };
```

Hygiene law:

1. names declared lexically in a quote are hygienic by default;
2. generator-definition names resolve at definition site;
3. spliced types/declarations resolve by identity, not textual lookup;
4. a spliced `Name` intentionally chooses an identifier;
5. call-site name lookup requires explicit semantic lookup authority;
6. private fresh names cannot define public API identity;
7. public generated names use deterministic logical names.

Ordinary collections compose repeated fragments. Small typed fragments such as
`Requirement`, `Name`, `TypeRef`, `Metadata`, and `SourceAnchor` may exist where
they model semantic concepts. Buk rejects a mirrored declaration/expression/
statement AST-builder hierarchy competing with quotation.

Generated source can be canonically rendered for `buk expand`, diagnostics,
docs, tests and later IDE virtual documents. The compiler never reparses that
rendering to establish semantics.

## Generated admission

Every generated declaration enters one typed generated-input boundary and then
the ordinary compiler:

```text
category/schema/hygiene/authority validation
  -> ordinary name resolution and visibility
  -> generics/conformance/coherence
  -> ownership/relations/failure/effects/execution
  -> autonomous HIR + verifier
  -> MIR where runtime code exists
  -> projection/API diff
  -> deterministic receipt/publication
```

A generator cannot assert that its output is already valid and cannot mint
Copy, Send/Share/Sync, retained backing, cleanup, no_panic/no_trap, ownership
disposition, FFI safety, or execution facts except by referencing authenticated
existing contracts or emitting ordinary code from which the compiler proves the
fact.

## Provider expressions

Provider expressions are the only general user-facing code-reification road and
a first-class language differentiator:

```buk
let activeAdults =
    db.Users()
        .Filter(
            expr |user|
                user.Age >= minimumAge
                    and user.Active
        );
```

Conceptually the bound value is `Expr[Domain,T]`. `Domain` identifies the
provider's stable admitted semantic vocabulary and `T` is the typed expression
shape. Target typing should normally hide the explicit type.

The compiler binds the expression as Buk source, then produces a stable provider
expression only when every operation/type/capture is admitted by that provider's
contract. A provider sees resolved semantic operator/field/function/type
identities, captures, and source origins in its own stable expression schema; it
does **not** see Buk HIR or arbitrary other function bodies.

Provider contracts define admitted operations/types, capture/ownership rules,
failure/null semantics, supported calls, translation target and result backing/
ownership contract. Typical providers include SQL, validation, packet filters,
shaders, portable compute/SIMD kernels, and similar explicitly staged domains.

General AST/HIR rewrite hooks remain forbidden. Compiler-owned optimization,
coverage, tracing, vectorization and profiling remain compiler facilities.

### Provider vocabulary evolution

A provider vocabulary extension needs a real domain operation/consumer, explicit
supported and refused forms, and a versioned semantic contract. Define the
operation's types, evaluation/translation meaning, Boolean/null and arithmetic
behavior where relevant, captured backing/ownership, failure and target rules.
Do not silently reinterpret ordinary Buk operations as different target-domain
semantics. A translation with different semantics must expose that difference
through the provider's explicit domain contract and vocabulary.

Changing admitted meaning, capture rules or target requirements changes the
appropriate domain schema/API/cache identity; equivalent formatting does not.
Older consumers either retain their declared contract or diagnose an explicit
incompatibility. Test accepted expressions against an independent domain oracle,
nearest unsupported operations/captures, and stale or incompatible schema input.
Extension does not grant arbitrary HIR/body reflection or additional authority.
No fixed operator-count limit or second provider-specific borrow checker is added.

## Explicit expansion and package queries

There is no broad `ProgramView` and no implicit whole-program enumeration.
Package-level generation receives an explicit `PackageSet` and uses lazy indexed
semantic queries:

```buk
const ProtocolPackages =
    PackageSet.Of(
        Core.Protocol,
        App.Messages,
        Plugins.Messages,
    );

expand GenerateProtocol(
    packages: ProtocolPackages,
);
```

Generator:

```buk
export meta func GenerateProtocol(
    packages: PackageSet,
): Declarations
{
    let messages =
        packages.Types()
            .WithMetadata[Protocol.Message]()
            .PublicOnly()
            .OrderByIdentity()
            .Collect();

    ...
}
```

The explicit package set, query/index identity, filter parameters and ordered
matching result identities become request dependencies. Reading a field or
contract of one result adds that exact semantic read. Adding a declaration that
cannot match the index does not rerun the generator.

A package-local expansion may inspect public projected semantics in its declared
package set and, only under explicit local-private authority, its own private
semantics. It cannot inspect dependency private source/bodies, undeclared
packages, or arbitrary workspace files.

Expansion emits declarations only into the invoking package or a compiler-
created private generated module owned by it. Downstream meta never modifies
upstream semantics. There is no implicit "all packages in the build" set.

## Immutable declaration-elaboration rounds

Generation ordering is semantic and deterministic, never source/import/worker
order. Buk uses dependency-driven immutable declaration-elaboration rounds.

- Round 0 collects source declaration seeds, imports, metadata/derive/expand
  requests and unresolved signature references without requiring every generated
  name to exist yet.
- The compiler binds the subset of declaration shapes/contracts needed to make a
  request executable. A derive target itself must bind before its derive runs;
  it cannot generate something required to bind its own target.
- Every request in round N reads one frozen semantic snapshot admitted through
  round N-1.
- Sibling outputs in the same round are invisible to one another.
- Outputs are authority/category/conflict checked, canonically ordered, and
  admitted atomically.
- Generated derive/expand requests become candidates only in the next round.
- A source declaration may finish binding a signature that references a
  generated declaration after that generated name is admitted, provided the
  dependency graph is acyclic.
- Self/dependent generation cycles diagnose request/declaration ancestry.
- After declaration-elaboration closure, ordinary full body/HIR/MIR checking
  runs over the closed declaration universe.

This preserves useful generated types in later source signatures without making
partially mutated compiler state observable.

## Artifacts and declared build inputs

Code declarations and artifacts are distinct output channels. `Artifacts` is a
logical deterministic name/content map, not filesystem authority:

```buk
return Artifacts.Of(
    Artifact.Text(
        name: "schema",
        mediaType: "application/json",
        content: schema.ToCanonicalJson(),
    ),
);
```

The package/build graph maps declared logical output slots to physical
destinations. Changing a destination with identical content does not rerun the
generator.

`MetaInput` is a declared logical input value containing identity, content,
media/schema information, and provenance. It exposes no arbitrary path traversal
or directory enumeration. Embedded values use ordinary const data.

External tools such as Clang or a shader compiler are not smuggled into
`meta func`. They are separate hermetic build actions with exact executable/
toolchain identity, declared inputs/outputs, target/platform, sandbox policy and
receipt. Verified output can become a later `MetaInput`.

## Exact read tracking and incrementality

Every semantic view collection/property is lazy and query-backed. Reading:

```buk
field.Type().Contract().MustDrop()
```

records a dependency on the stable resource/MustDrop contract fingerprint, not
every fact or body of that type.

Each request records executable/invocation/profile identity, explicit values,
package/target/input authority, exact semantic/index reads, generated outputs,
structured diagnostics, origin DAG, semantic/public/artifact fingerprints and
budget consumption.

Cutoff is layered:

- generator executable changed but semantic generated output is equal: stop
  before generated admission/dependent work;
- private generated implementation changed but public generated contract is
  equal: stop dependent API invalidation;
- origin/tooling change with equal semantics: tooling-only invalidation;
- artifact destination change with equal logical content: no evaluator rerun.

A package with no meta performs no evaluator/generator work beyond negligible
request discovery. An unchanged warm request performs zero evaluator and zero
generated admission work. Fine-grained invalidation is required from the first
meta vertical slice; future persistent/parallel caches are optimizations, not a
reason to design coarse queries now.

## Budgets, cancellation and determinism

Every compile-time request is hard-budgeted and cancellation-safe. Budgets cover
fuel/instructions, recursion and iterations, scratch/live objects, semantic
reads, indexed result count, generated declarations/semantic nodes, public API
growth, artifact bytes, declaration rounds, nested requests, and requirement
complexity. Larger configured budgets become explicit request inputs and grant
no extra semantic authority.

Iteration order is canonical. Compiler hash-map order, host paths/timestamps,
pointer identity, import scheduling and last-writer-wins behavior are never
semantic. Output conflicts fail and name all producers.

## Diagnostics and provenance

Every generated node keeps an origin DAG:

```text
generated node
  -> quote / fragment / splice
  -> generator frame
  -> derive / expand / provider invocation
  -> reflected semantic inputs
  -> original source or projected declarations
```

Generators issue structured diagnostics rather than only strings. An issue may
carry category, primary/related anchors, semantic identities, expected/actual
contract facts, a domain-specific message, and an optional safe-fix schema. The
compiler owns final rendering.

A generated-code failure should normally lead users back to the derive/expand or
provider expression and the semantic fact that caused generation, not force them
to debug an opaque virtual file. The design supports future `buk expand`,
`buk explain derive`, `buk explain meta`, `buk explain generated`,
`buk explain rebuild`, and `buk emit meta-receipt` without making full tooling a
Phase-8 blocker.

## FFI, HKT, ownership and async composition

### Ownership

Meta may inspect stable resource categories and public relation summaries, then
emit normal Look/Change/Take/use/Discharge code. It never performs local borrow
checking itself. This is a primary differentiator: generated serializers,
resource owners, state machines and adapters can choose different source shapes
for Copy, MoveOnly and MustDrop values while ordinary Buk proves every local
move/failure/cleanup path.

### HKT

Meta sees stable constructor identity/arity/holes and selected nominal
constructor-interface conformances. It may construct generic requirements and
associated constructor selections without converting constructors to text. It
must generate one generic declaration where possible and may not enumerate all
possible HKT instantiations or force eager monomorphization.

### Async

Generated callables preserve Buk's normal Direct/Selectable/Suspending model and
never create Task/Future wrappers. Callable reflection may expose public
execution/failure/crossing/result-relation contracts. Generated code still uses
ordinary explicit `await` where the selected call may suspend; normal admission
checks retained backing and NoSuspend liveness.

### FFI

Phase-7 Raw C declarations, ABI plans and authenticated treaties are stable meta
inputs. Smart FFI generation follows:

```text
authenticated raw declaration + ABI + treaty
  -> semantic FFI views
  -> meta generator
  -> ordinary safe owner/view/callback API
  -> normal ownership/relation/failure verification
```

Missing ownership/nullability/cleanup/retention/error/callback evidence blocks a
safe generated wrapper and leaves Raw available. Meta cannot infer safety from
symbol names or pointer shape.

## Source-free and security law

Public generated semantics, typed metadata, semantic view schemas, compile-time
executable companions, exported meta executable/profile identities, package
query contracts, producer/provenance and target-sensitive public output
participate in authenticated `.bki` projection. Executable companions are lazy
and hostile until bounded decode, content/authentication/schema/cohort checks and
local semantic verification succeed.

Source-free compilation must have the same semantic generation power as source-
present compilation. A hostile package cannot mint Copy, Send/Share/Sync,
backing/retention, cleanup, no_panic/no_trap, ownership disposition, execution,
FFI evidence or meta authority.

## Explicit non-goals

Buk rejects token streams as the primary meta model, arbitrary source-string
insertion, public mutable AST/HIR/MIR, normal-body reflection, user-defined
compiler passes, generated mutation of existing declarations, hidden field/
layout/state injection, runtime reflection required for derives, implicit
whole-workspace scanning, downstream emission upstream, import/registration
order semantics, ambient build scripts, compile-time stage introspection,
public `MetaValue[T]`, a separate macro language, generator-authored safety
facts, unbounded meta, automatic Future/Task wrappers, stringly FFI safety, and
eager generic/HKT instantiation enumeration.

## Delivery

The compiler-known derives (`From`, `Eq`, `Hash`, `Ord`, later `Clone` and
`Format`) do not depend on the meta chain below. They are ordinary generated
declarations under the same derivation law and precede it
([decision D4](../development/decision-log.md#language-decisions)). User meta
later re-expresses the same derives, and the compiler-owned generator is then
removed.

The general meta chain proceeds vertically:

```text
ordinary dual-use const evaluation
  -> request/receipt/origin/budget + immutable rounds
  -> typed metadata
  -> restricted user derive + TypeView V1 + quote + Declarations
  -> generated admission/projection/structured diagnostics
  -> serious BinaryCodec/@derive(From) dogfood
  -> user-meta re-expression of the compiler-known derives (compiler generator removed)
  -> provider expression V1
  -> expand + PackageSet + indexed queries
  -> logical Artifacts + MetaInput
  -> Smart FFI generation
  -> exported/cross-package meta closure
```

Type lambdas keep their independent dogfood admission gate. Product tooling,
persistent/parallel meta caches, remote artifact caching, rich IDE generated
views, GPU provider breadth, and other advanced providers may land later without
changing this architecture.

## Range example status

Range expressions such as `for value in 0..256` are admitted source. Examples in
this document that use value-producing `if` follow the ratified
[conditional-expression rules](control-patterns.md#conditional-expressions-and-value-blocks)
and are designed source until the language capability ledger records them as
implemented.
General const/meta capability remains separate from the bounded scalar/extent
evaluator and range implementation; neither is evidence for the other.
