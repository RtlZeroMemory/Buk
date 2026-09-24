# Buk Derivation

This document owns `@derive`, derive resolution, `DeriveInput`, add-only output,
generic requirement synthesis, compiler/user derive equivalence, and derive
diagnostics. General compile-time semantics are owned by
[metaprogramming](metaprogramming.md).

## Final derive shape

A user derive is:

```text
(DeriveInput, typed options) -> Declarations
```

Example:

```buk
export meta func Json(
    input: DeriveInput,
    options: JsonOptions = .Default,
): Declarations
{
    let target = input.Target();
    ...
}

@derive(Eq, Hash, Json(options: .Default))
export struct User
{
    Id: UserId;
    Name: String;
}
```

A derive entry resolves through ordinary paths and visibility to either a
compiler-provided derive or a visible compatible `meta func`. Signature
resolution is the registration mechanism. There is no separate macro registry,
string name lookup, or plugin registration order.

`DeriveInput` is the invocation capability, not another reflection universe. It
provides conceptually:

```buk
interface DeriveInput
{
    func Target(self): TypeView;
    func Application(self): SourceAnchor;
    func OptionOrigin(self, option: Name): SourceAnchor;
    func FreshName(self, hint: StringView): Name;
    func Error(self, source: SourceAnchor, issue: MetaIssue);
    func Warning(self, source: SourceAnchor, issue: MetaIssue);
}
```

Exact library signatures may refine, but the semantic split is frozen:
`TypeView` describes what the type means; `DeriveInput` describes what this
invocation is allowed to observe/do. A derive has no package-enumeration,
artifact, arbitrary target-layout, foreign-package-output, or sibling-round
observation authority unless a different explicit meta profile owns that
capability.

There is no root public `DeriveView`.

## Immutable target view

Every derive in one declaration-elaboration round observes the same immutable
pre-round target semantics. It may see:

- target stable identity and visibility;
- ordered generic parameters and normalized declared constraints;
- product fields or sum variants and resolved semantic types;
- typed metadata;
- visible nominal interface/conformance facts;
- stable ownership/resource summaries such as Copy/MoveOnly/MustDrop;
- public failure, execution, storage, crossing and boundary-relation contracts.

It does not see sibling derive outputs from the same round. Source order affects
display only. Outputs conflict-check and admit atomically; generated derive
requests become candidates in a later round.

A derive target must already be semantically bindable before the derive runs. A
derive cannot generate a declaration required to bind its own target.

## Add-only role law

Derivation is additive and role-bounded.

Allowed output includes:

- conformances for the target;
- helper functions;
- companion types/constants;
- private hygienic implementation declarations;
- metadata attached to declarations emitted by the same invocation.

Forbidden output includes:

- new stored fields on an existing target;
- target representation/layout changes;
- target visibility changes;
- changing ownership/resource category;
- replacing an existing method/body;
- injecting hidden runtime state;
- reopening a type to add arbitrary inherent functions;
- mutating another type;
- emitting into another package.

Callable behavior belongs in a generated conformance or explicit generated
companion/helper. A generator may create a complete new nominal type as its own
output, but cannot secretly mutate an existing type.

Generated output is ordinary Buk. It passes visibility, coherence, ownership,
relations, typed failure, effects/execution, HIR/MIR verification, projection,
API diff, testing, and the Normal-Buk doctrine with no exception.

## Quotation is the construction road

Derives use typed `quote` plus ordinary collections and small semantic fragments;
there is no complete `ConformanceBuilder`/declaration-builder AST competing with
quotation.

Example:

```buk
export meta func EqLike(
    input: DeriveInput,
): Declarations
{
    let target = input.Target();

    let requirements =
        target.Fields()
            .Map(|field|
                requirement field.Type(): Eq
                    because field
            )
            .Minimal();

    let comparisons =
        target.Fields()
            .Map(|field|
                quote
                {
                    if self.$(field.Name()) != other.$(field.Name())
                    {
                        return false;
                    }
                }
            );

    return Declarations.Of(
        quote
        {
            conform $(target.Type()) to Eq
                requires $(requirements...)
            {
                func Equals(self, other: Self): bool
                {
                    $(comparisons...)
                    return true;
                }
            }
        },
    );
}
```

`Requirement`, `Name`, `TypeRef`, source anchors and similar small fragments are
valid semantic values because they represent concepts rather than mirroring the
compiler AST.

## Generic requirement synthesis

A generic derive emits ordinary conditional conformances. It should express the
semantic uses introduced by generated code and let the ordinary normalized
constraint model produce the stable visible requirement set.

```buk
let requirements =
    target.Fields()
        .Where(|field| not field.HasMetadata[Wire.Skip]())
        .Map(|field|
            requirement field.Type(): BinaryCodec
                because field
        )
        .Minimal();
```

`Minimal()` (or the final equivalent API) may:

- normalize equivalent requirement expressions;
- remove exact duplicates;
- remove requirements subsumed by stable **declared** interface/constraint
  relationships.

It may **not** search currently visible global conformances/conversions and make
public requirements weaker merely because today's environment happens to
satisfy them. Requirement minimality is principal and declaration-stable, not
environment-minimized.

A derive never performs open-ended solver search to invent generic abstractions.
Ordinary coherence and conformance checking validates the generated result.

## Compiler-provided derives

Compiler-known derives and user derives share the same observable contract:

- same semantic target facts;
- same allowed output roles;
- same ordinary generated admission;
- same projection/API-diff behavior;
- same origin/diagnostic shape.

A compiler-provided implementation may run through a faster compiler-internal
path, but it may not inspect a fact or create a public declaration shape that a
user derive could not express through the stable meta API. Canonical generated
Buk rendered by `buk expand` must be semantically equivalent.

Initial/frozen derive breadth includes Eq, Hash, Ord, Clone, Debug, From and
serializer/domain derives admitted by their owning libraries. Domain-specific
identity uses explicit conformances; Eq/Hash/Ord do not grow field-exclusion
magic simply to imitate another ecosystem.

Derived Clone copies independent Copy fields, preserves external shared-view
relations, and clones owned fields through the one normal StorageDestination.
Internal views require proved rebasing, not fieldwise copying. Exact constraints
and allocation failure remain visible; no hidden storage, duplicated exclusive
authority or implicit Shared is introduced.

## Clone backing acceptance

CORE-CLONE-BACKING-001 is a prerequisite of Clone derivation. Preserve the
[actual product/backing law](borrowing.md#duplication-and-surviving-backing);
adding `view` is not a repair for an owned-field or escape problem.

The initial reconstructible internal shape is a view into a cloned contiguous
owned sibling with authenticated origin, stable offset, extent and compatible
element layout. Clone the backing first, reconstruct the dependent view through
ordinary checked/authenticated operations, then publish the complete owner.
Offset arithmetic must be bounded and correct for empty and zero-sized cases;
no raw subtraction of unrelated pointers or address-equality proof is admitted.

Unproven pool references, relocation-sensitive inline self-reference, dependency
cycles and unsupported reconstruction chains reject with the field and missing
proof. A hand-written Clone remains subject to the same relation and ownership
checks. Partial allocation failure must release/resolve only newly created
state, preserving the original and every surviving external dependency.

Generated code and stable metadata must make the proof expressible by ordinary
user derives. There is no privileged generated OffsetOf or inaccessible
provenance oracle. Implement the minimal stable query/ordinary reconstruction
at the Meta/derive gate or refuse that derivation shape. Test copied external
views, exclusive-token refusal, new-owner rebasing, old-owner release,
short-lived destinations, allocation failure and source-free generated code.

## Direct `From` derive

Real Rift dogfood established the wrapper boilerplate. Under the accepted
consuming [From contract](failure.md), its final form is:

```buk
conform RiftError to From[FileError]
{
    func From(take value: FileError): RiftError
    {
        return .File(take value);
    }
}
```

The canonical derive form is:

```buk
@derive(From)
union RiftError
{
    File(FileError),
    Console(ConsoleError),
    Allocation(AllocError),
}
```

`@derive(From)` generates one ordinary nominal `From[S]` conformance for every
eligible case with exactly one semantic payload whose source type `S` is unique
among eligible cases. The generated function is direct case construction and is
pure/noalloc/infallible/Direct/no_panic/no_trap when ordinary case construction
proves those facts.

If two eligible cases would generate the same `From[S]`, derivation rejects and
names both cases. It never ranks or guesses a preferred case. Tag-only and
multi-payload cases do not invent conversions. Generic cases generate only when
ordinary normalized constraints make the direct conformance coherent and
projectable.

The generated source parameter is Take and case construction transfers the
entire payload unchanged. Owned non-Copy and resource payloads are supported
when ordinary construction, backing and disposition proofs succeed; their
obligations survive wrapping. No Copy constraint, cloning, allocation or longer
backing is invented to make a case eligible. Invalid construction diagnoses at
the case and source type. Duplicate-source checking uses normalized identities,
including aliases and generic substitution. This payload-preservation guarantee
belongs to the generated wrapper, not every handwritten From implementation.
The compiler-known From derive requires only ordinary generated admission; it
does not depend on user meta, provider expressions or package-wide expansion
([decision D4](../development/decision-log.md#language-decisions)).

The derive does not alter Buk's failure-conversion law: only one visible direct
`From[Source]` edge may participate in implicit typed-failure propagation. No
conversion chaining, argument/assignment conversion, or Iterator error magic is
added.

## Typed metadata consumption

Derives consume typed metadata through exact semantic identity, never token
text. A JSON derive may read `Json.Field`; a DB derive may independently read
`Db.Column`; neither sees a universal string attribute channel.

```buk
export meta func DbSchema(
    input: DeriveInput,
): Declarations
{
    for field in input.Target().Fields()
    {
        let column = field.Metadata[Db.Column]();
        ...
    }

    ...
}
```

Unknown/duplicate/wrong-typed/wrong-target/unstable metadata options diagnose at
the metadata/derive application. A derive may read target layout only through a
separate explicit target-bound authority profile; ordinary derivation does not
silently become target-dependent.

## Ownership/resource reflection boundary

Derivation may inspect stable facts needed to select an API/code shape:

```buk
let contract = field.Type().Contract();

contract.IsCopy();
contract.IsMoveOnly();
contract.MustDrop();
contract.SupportsDischarge();
contract.Storage();
contract.Crossing();
contract.PublicRelations();
```

It does not receive local loan graphs, cleanup edges or solver IDs. The generated
ordinary Buk expresses `take`, `use`, failure handling, storage and relation
contracts; normal semantic admission proves exact local movement, cleanup,
fallible-Take disposition and borrow validity.

A derive cannot mint Copy, Send/Share/Sync, safe retained backing, cleanup,
no_panic/no_trap, execution or ownership-disposition facts. It can reference an
authenticated existing fact or emit code from which the compiler derives one.

## HKT-aware derivation

When HKT is implemented, stable constructor identities remain first-class meta
values rather than text:

```text
constructor.Arity()
constructor.Apply(...)
constructor.Satisfies(Functor)
type.OuterConstructor()
associated constructor identity
```

A derive can therefore generate one generic conformance over `F[_]` and minimal
constructor requirements. It may not enumerate all concrete HKT applications or
force eager monomorphization. Specialization stays the normal semantic/compiler
selection mechanism.

## Diagnostics and provenance

Derives emit structured issues, not only strings. A good failure connects:

```text
@derive application
  -> exact reflected field/type
  -> generator rule/requirement
  -> generated quote/fragment if admission reached it
  -> ordinary semantic blocker
```

For example, a codec derive should identify the exact field whose type lacks the
required conformance and present that fact as the derive's domain requirement,
not expose an opaque page of generated source.

Every generated node preserves the derive invocation, generator executable,
quote/splice/fragment and semantic input origins. This enables future
`buk expand`, `buk explain derive`, generated declaration navigation and
machine-readable fixes without making those product tools an implementation
prerequisite.

## Source-free law

An exported user derive projects its signature, typed option types, required
semantic-view schema, authority profile and content-addressed compile-time
executable companion. A source-free consumer receives equivalent public
`TypeView` facts from authenticated `.bki`, loads the generator executable only
when invoking it, and admits generated declarations identically to a source-
present build.

Generated public conformance identity, generic requirements, metadata and
producer identity project exactly like handwritten declarations. Hostile
projection/executable bytes cannot create derive authority or safety facts.

## Built-in capability mapping

| Built-in need | Public user-derive facility |
| --- | --- |
| invocation/diagnostic/fresh-name authority | `DeriveInput` |
| fields, variants, order, typed metadata | `TypeView` and nested views |
| Copy/resource/failure/execution/crossing/relation summaries | nested stable contracts |
| Eq/Hash/Ord/Clone/From/interface satisfaction | nominal semantic queries |
| generic/constructor requirements | `Requirement` + stable normalization |
| conformances/helpers/companions | typed `quote` + `Declarations` |
| HKT constructor identity | stable constructor views |
| local ownership/borrow proof | ordinary generated-code admission, not derive API |

The final derive surface deliberately does not contain public `DeriveView`,
`DeclSet`, a full conformance builder graph, `MetaValue[T]`, package-wide
`ProgramView`, or arbitrary body reflection.

## Delivery boundary

The [early useful derive milestone](../roadmap/meta-architecture-freeze.md#early-useful-derive-delivery)
requires actual From consumer evidence before broad provider/expand work. It
removes repetitive conversion declarations, not a supposed requirement to write
a forwarding catch at each call: ordinary eligible direct From propagation
already needs no such syntax. Ambiguous source-to-case selection or added
context remains an explicit operation. Neither derive nor tooling broadens the
one-direct-edge conversion law.
