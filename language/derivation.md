# Derivation

Derives are ordinary compile-time functions receiving an authorized `Decl` and
returning declaration-category `Code`. The [Meta contract](metaprogramming.md)
owns evaluation, staging, visibility, hygiene and generation order. This document
owns derive target/output and semantic requirement laws.

## Invocation and output

`@derive(Eq)` selects the interface's single `@Meta.DerivedBy` default generator.
`@derive(MyEq(options))` names a generator whose `@Meta.Derives(Eq)` metadata
declares its conformance head. Typed options use ordinary constant defaults.
A generator without that metadata produces companions and reserves no head.
No package-wide search picks a generator. A selector names an interface
declaration/family, or an exact application. `@derive(From)` reserves a finite
producer for the target and From family, not `Target: From[S]` for arbitrary S.
The producer runs once and emits the finite exact heads for eligible payload
sources. Queries wait for those heads and their checked requirements before
answering; ordinary coherence detects aliases/substitutions that collide. Exact
selectors restrict every emitted head to their arguments. See
[attached generators](metaprogramming.md#attached-generators).
Module attachment uses the finite
snapshot and local-before-module rules in [attached generators](metaprogramming.md#attached-generators).

A target handle delegates that target's access and output role, not ambient
package/unsafe authority. Output is additive: conformances, private helpers and
companion types beside the target. It cannot replace fields, representation,
visibility, ownership/resource category or existing methods; reopen other types;
or publish into another package. Computed members belong to explicit splices in
the authored type. Ordinary binding, coherence, ownership, relations, failure,
execution and projection check every generated item. A reserved head is not a
proved conformance, even for recursive derives.

```rust
@Meta.Derives(Eq)
export func DeriveEq(target: Decl): Code
{
    let head = target.Head();
    return Derive.Conformance(target, Eq, quote {
        func Equals(self, other: $(head)): bool
        {
            const for field in Meta.Fields($(head))
            {
                if self.$(field) != other.$(field) { return false; }
            }
            return true;
        }
    });
}
```

This is a design example; [the complete portfolio](meta-examples.md) and the
implementation slices specify the actual library signatures and obligations.
`Derive.Conformance` is an ordinary library helper over public Code/reflection,
not a privileged solver or alternate binder.

## Generic requirements and contracts

Infer requirements from semantic operations actually emitted under symbolic
target binders, not from a blanket constraint on every field/type parameter.
Skipped serialization fields do not require serialization merely by existing.
Normalize duplicates and statically declared subsumption only: do not minimize
an API using currently visible incidental conformances or conversion paths.
Preserve higher-kinded constructor identity and applications without eager
monomorphization. A recursive requirement needs the ordinary finite symbolic
proof; successful concrete examples do not prove a universal conformance.

The generated function's failure/effects/execution, storage, resource cleanup,
relations/backing and crossing facts come from ordinary inference and checks.
Reflection exposes stable public facts, not loan IDs, solver partitions or proof
certificates. Generated code cannot manufacture those certificates. Public
contracts of staged bodies are fixed under their declared prerequisites.

Eq/Hash/Ord derive structural semantics under their normal contracts. Domain
identity uses explicit conformances; these derives do not acquire arbitrary
field-exclusion switches. Debug and serializer derives follow their library's
typed metadata policy. Clone retains explicit storage and backing; From retains
one direct consuming conversion edge.

## Recursive targets

[Recursive](types.md#recursive-types) and mutually recursive targets derive
`Eq`, `Hash` and `Ord` as ordinary structural code. Requirement synthesis is
the least fixed point of the requirements the generated operations emit, the
ordinary finite symbolic proof above:
`union Chain[T] { Nil, Cons(T, Box[Chain[T]]) }` derives `requires T: Eq`, and
`struct Node { Children: List[Node]; }` derives no requirement. The recursive
step is the conditional conformance of the storage owner on the path, such as
`Box[T]: Eq` or `List[T]: Ord`. A recursive target needs no `Option` leaf: an
empty collection of children or a union case without payload ends the
recursion as well as `Option[Box[...]]` does. Derived methods only observe
their operands, so the recursive-storage positions of a template with a
MustDrop-permitted parameter ([generics](generics-interfaces.md)) never apply
to them.

Derived comparison and hashing recurse once per level of the compared
structure, so the native stack grows with that depth, at one or two frames per
level, and each frame holds copies of both operands. They are guaranteed to a
depth of 150 levels for nodes of up to 128 bytes, mutually recursive types
included, on a 1 MiB main-thread stack under the default build profile
([memory](memory-allocation.md#recursive-storage-and-the-native-stack)); an
implementation may support more. Deeper structures are compared, hashed or
ordered by explicit code rather than a derived conformance. Generated items stay
ordinary checked code: no compiler-owned or tail-call-dependent comparison
replaces them.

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

A From derive with no eligible unary payload case is rejected as vacuous, with
a located canonical fix removing only From from a mixed derive list
([D-2026-10-07-13](../development/decision-log.md#2026-10-07-worker-c-derive-and-propagation-gates-d-2026-10-07-13)).
An eligible generic producer is not vacuous merely because an instantiation
does not satisfy its requirements. Intrinsic enum Eq/Hash replacement conflicts
under [finite scalar enums](types.md#finite-scalar-enums); represented-enum Ord
derivation uses numeric discriminants.

The generated source parameter is Take and case construction transfers the
entire payload unchanged. Owned non-Copy and resource payloads are supported
when ordinary construction, backing and disposition proofs succeed; their
obligations survive wrapping. No Copy constraint, cloning, allocation or longer
backing is invented to make a case eligible. Invalid construction diagnoses at
the case and source type. Duplicate-source checking uses normalized identities,
including aliases and generic substitution. This payload-preservation guarantee
belongs to the generated wrapper, not every handwritten From implementation.
The compiler-known From derive requires only ordinary generated admission; it
does not depend on user generation, quoted providers or module generation
([decision D4](../development/decision-log.md#language-decisions)).

The derive does not alter Buk's failure-conversion law: only one visible direct
`From[Source]` edge may participate in implicit typed-failure propagation. No
conversion chaining, argument/assignment conversion, or Iterator error magic is
added.


## Source-free derivation

Generator bodies use the same lazy authenticated verified-body companions as
ordinary compile-time functions. Private helper closure is executable without
making it public reflection data. Metadata, generic obligations, Code binder
identities, origins and delegated access survive projection; malformed/forged
data rejects before execution. Source-deleted consumers must reproduce the same
output, diagnostics, cleanup and authority as source-present consumers.

## Delivery boundary

### Early useful derive delivery

[DERIVE-001](../roadmap/slices/DERIVE-001.md) remains a useful Era 1 slice; it
does not wait for general Meta. Its compiler-known derives have the same
observable semantics and ordinary admission as user derives. In Era 2,
[META-DERIVE-001](../roadmap/slices/META-DERIVE-001.md) replaces their generator
implementation with ordinary Buk and deletes the old generator after equivalence
of contracts, runtime behavior, failure cleanup, source-free use and diagnostics.
No permanent privileged derive route remains. Clone only joins this migration
when its separate backing prerequisite and full acceptance below are satisfied.
