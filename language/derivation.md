# Buk Derivation

This document owns `@derive`, derive resolution, user-defined generators,
add-only generation, generic constraints, and derive diagnostics.

```buk
export meta func Json(
    TypeView target,
    JsonOptions options = JsonOptions {},
): DeclSet
{
    ...
}

@derive(Eq, Hash, Json(options: JsonOptions { Rename: .SnakeCase }))
export struct User
{
    UserId Id;
    String Name;
}
```

A derive entry resolves through ordinary paths and visibility to either a
compiler-provided derive or a visible `meta func`. A compatible function accepts
one `TypeView`, then typed stage-stable options with ordinary defaults, and
returns `DeclSet`. Signature resolution is the registration mechanism.

A compiler-provided derive may not inspect a fact or generate a declaration
shape unavailable through the public typed meta APIs. Built-ins may execute
faster, but Eq, Hash, Ord, Clone, Debug, and serializer derives are structurally
imitable by user code.

Derivation is add-only. It may add conformances, helpers, permitted companion
types, or metadata on declarations it generates. It cannot attach metadata to
the input declaration/fields/variants or inject inherent functions, mutate fields, layout, visibility,
ownership, or hidden runtime state. Generated output is ordinary Buk: it obeys
visibility, orphan/coherence, semantic checking, HIR/MIR, projection, API diff,
formatting, diagnostics, and testing. A derive cannot reopen its target; callable
behavior belongs in a generated conformance or companion helper.

All derives on a target observe one immutable pre-output view. Their results
merge and check together; source order affects display only. Conflicts diagnose
both producers. A generic derive emits ordinary conditional conformances:

The mandated `TypeView` parameter exposes a `DeriveView` facet during derive
invocation. That facet is identity, ordered generics, fields/variants, visibility,
resolved typed metadata, and resolved field types before derive output enters conformance
collection. It exposes normalized constraint builders, interface satisfaction,
structural Copy, selected Clone/storage/failure contracts, and typed conformance
quotation. Broader conformance inspection belongs to a later general expansion pass.

```buk
@derive(Eq)
export struct Pair[T] { T Left; T Right; }
```

```buk
@derive(Eq, Hash, Ord)
export struct Version
{
    u32 Major;
    u32 Minor;
    u32 Patch;
}
```

This generates `conform[T] Pair[T] to Eq requires T: Eq`. A user generator can
construct the same result:

```buk
export meta func EqLike(TypeView target): DeclSet
{
    var output = DeclSet.Create();
    var conformance = target.Derive().Conformance(Type[Eq]());
    for field in target.Fields()
    {
        conformance.Constraints().Require(field.Type(), Type[Eq]());
    }
    conformance.Add(quote { func Equals(self, Self other): bool { ... } });
    output.Add(conformance.Build());
    return output;
}
```

Derived Eq compares every
semantic field. Hash uses the same sequence; Ord compares it lexicographically.
Unions compare tag then active payload in declaration order. Fields cannot be
excluded from Eq/Hash/Ord derives; domain-specific identity uses explicit conformances.
Derived Clone copies Copy fields and clones owned fields through one
destination, generating exact constraints and allocation failure. An explicit
opaque-type derive may emit an ordinary conformance or companion declaration;
it never injects an inherent forwarding function.

Options are typed named arguments, not token bags. Unknown, duplicate,
wrong-typed, or unstable options diagnose at the attribute. Layout access is
explicit, target-bound, dependency-tracked, and never permits changing layout.
Tooling exposes expanded code, generated provenance, dependencies, and exact
field/variant blockers.

Compiler derives are prelude-visible typed identities. Import ambiguity requires
qualification; compiler candidates receive no priority.

Compiler and user derives read the same `HasAttribute[A]()` /
`Attribute[A]()` semantic-view API. A JSON derive may read `Json.Field` while an
unrelated schema derive independently reads `Db.Column`; neither sees tokens or
a compiler-private metadata channel. An emitted conformance may use declaration-only
nominal conformance when exact inherent functions already fulfill the interface.

```buk
export meta func DbSchema(TypeView target): DeclSet
{
    for field in target.Fields()
    {
        let column = field.Attribute[Db.Column]();
        // Build typed declarations from the independent Db metadata when present.
    }
    ...
}
```

| Built-in need | Public user-derive facility |
| --- | --- |
| fields, variants, order, typed metadata | TypeView derive-facet lists |
| Copy/Eq/Hash/Ord/Clone satisfaction | TypeView semantic facts |
| conditional generic bounds | normalized constraint builders |
| conformances, helpers, companions | typed quotation plus DeclSet |
| storage, failure, effects | ContractView |
| names and diagnostics | FreshName and SourceAnchor |
