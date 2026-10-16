# DEFAULT-WITNESS-IDENTITY-001: default witnesses owned by the interface's package

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; none across lanes; follows DECL-VIEWS-001 in lane G (IMPORTED-STATIC-MEMBER-001 landed in lane L1 by MEMBER-RESOLUTION-001) |
| Unblocks | IFACE-GENERIC-DEFAULT-001; STD-CORE-001 M4 (Kernel-owned default members of TextWriter, the forwarding interfaces and Iterator) |
| Decisions | none new (projection identity owner, greenfield rules) |
| Profile | stdlib-core |
| Status | queued |

## Goal

Adding a default method to a widely conformed interface no longer breaks
programs that depend on several conforming packages. The default body's
projected identity belongs to the interface's package, not to each conforming
package.

## Why now

Found by the IFACE-GENERIC-001 reviewers; it reproduces on 51a7c14. Adding any
default method to a widely conformed Kernel interface (repro: a default on
`TextWriter`) makes every application that depends on both Std.Memory and
Std.Platform fail with BKI217 "dependencies disagree on a shared semantic
identity". Std cannot add convenience defaults to shared interfaces until this
is fixed.

## Scope

- Projection identity of default witnesses: when a conformance uses an
  interface default, the witness identity is the interface package's default
  body (applied to the conforming type), so two dependencies that both conform
  a type through the same default agree on it.
- Source-free consumers and generic capsules use the same identity.
- This enforces the existing rule in `compiler/projection-interface.md`
  ("Resolved conformance identity includes each slot's explicit/inherent/default
  fulfillment kind and selected declaration"): a default fulfillment selects
  the interface's declaration.
- Repair the owner in projection identity, not the BKI217 check in
  `src/Buk.Compiler/SourceFreeDependencies.fs`; the check stays strict.

## Out of scope

- Overrides of generic defaults (IFACE-GENERIC-DEFAULT-001).
- New Std default methods (their own Std slices once this lands). The first
  of them: TEXT-001's free `WriteRune[W](change writer: W, rune: Rune)` (and
  any later free convenience writer over `TextWriter`) becomes a `TextWriter`
  default when this lands, and the free function is deleted.

## Design notes and known code sites

- BKI217 is raised in `src/Buk.Compiler/SourceFreeDependencies.fs` when two
  dependencies project different identities for one shared semantic identity.
- The repro is a default method on `TextWriter` with an application depending
  on Std.Memory and Std.Platform.

## Acceptance

- The `TextWriter` repro builds and runs natively, from source and source-free.
- A conformance that overrides the default still projects the override's own
  identity; two packages that disagree on a real override still get BKI217.
- A default added to an interface does not change the projected identity of
  conformances that override it, or of their other slots.

## Tests

Corpus and projection/source-free tests with a three-package graph (interface
package, two conforming packages, one application).

## Documents and ledgers to update

`compiler/projection-interface.md` if the default-fulfillment wording needs
sharpening,
`status/language-capabilities.json` (projection row evidence),
`status/compiler-architecture.json` for new files.

## Flagship use

None required (infrastructure); the first Std default on a shared interface
that the flagship calls is the use.
