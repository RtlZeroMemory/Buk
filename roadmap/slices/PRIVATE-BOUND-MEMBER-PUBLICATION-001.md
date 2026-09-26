# PRIVATE-BOUND-MEMBER-PUBLICATION-001: a private template member bound to a public generic-head conformance

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (projection closure, capsules) |
| Depends on | MEMBER-RESOLUTION-002 (landed) |
| Unblocks | the cross-package form of MEMBER-RESOLUTION-002's cell m11 |
| Decisions | MR2 (a conformance member's visibility follows its conformance), CP2, CP5; P1, DG1 |
| Profile | stdlib-core |
| Status | queued (found by the MEMBER-RESOLUTION-002 reviews; pre-existing on origin/main 1479a428) |

## Goal

A public generic-head conformance whose slot a private template member fulfils
is usable across packages: the member the conformance binds travels with the
conformance, from source and source-free.

## Reproduction

Library `lib`: `export struct Crate[T] { item: T; func Get(self): i32 { return 7; } }`
(the `Get` is private), `export interface G1 { func Get(self): i32; }` and
`conform[T] Crate[T] to G1;`. An app calling `Crate[bool] { item: true }.Get()`,
`G1.Get(Crate[bool] { item: true })` or the library's own
`export func Via[T](c: Crate[T]): i32 { return G1.Get(c); }` fails `bukc build`
with exit 2: `infrastructure: DependencyFailure (MissingSection
"declaration/buk.structural/type-application/.../member/Get/application/...")`.
The non-generic equivalent and an exported `Get` run. Within one package
(modules) the same program runs (corpus
`members-template-private-inherent-bound-slot`).

## Scope

1. Publish (or carry in the owner's capsule closure) the private template
   member a public conformance binds, at its owner, without making it a source
   name.
2. The three calls above run from source and source-free (exit 7), and an
   infrastructure failure of this shape becomes impossible for a verified
   bundle.

## Tests

F# multi-package cases (method, qualified and capsule forms; source and
source-free).
