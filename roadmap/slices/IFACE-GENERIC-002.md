# IFACE-GENERIC-002: generic-slot conformances through intermediate libraries

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (projection ownership, capsule closure, bundle verification) |
| Depends on | IFACE-GENERIC-001 |
| Unblocks | TEXT-001 (Std.Memory importing `DisplayFormat`; Kernel capsule size) |
| Decisions | IG6 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A library that imports an interface with a generic method, and so sees the
producer's conformances of it, publishes a bundle that every downstream package
can consume. Each conformance member's capsule closes over what its own body
reaches, so bundle size stays linear in the number of conformances.

## Why now

TEXT-001 found two defects in the generic-slot support that IFACE-GENERIC-001
landed:

1. **Republication.** Library B imports `Show` from library A. B's
   `boundModule.Conformances` then contains A's imported `conform i32 to Show`,
   with a DeclarationKey owned by A. ProjectionClosure's public-conformance
   filter admitted every conformance with a builtin target. So B republished
   A's conformance, its member declaration pointed at A's capsule, and
   `requiredGenericCapsules` copied A's capsule into B's bundle without A's
   private closure. Every consumer of B then failed with
   `BKI229 generic capsule has invalid executable definitions … (parameter-type)`.
   In Std terms: once Std.Memory imports `DisplayFormat`, every program that
   depends on Memory fails.
2. **Over-inclusion.** In the private-closure walk, `finiteConformancesByInterface`
   maps an interface key to all of its conformances. Any capsule that references
   the interface (a member of it, or a public generic that dispatches through the
   slot) called `includeConformance` on every one of them. That referenced each
   member binding target, and since IFACE-GENERIC-001 those targets are generic
   definitions, so every member's body was copied into every capsule. With
   TEXT-001's 15 `DisplayFormat` conformances, each member capsule held 18
   Display definitions; Kernel.bki grew from 1.27 MB to 4.8 MB, and Std.Runtime's
   imported bytes exceeded the 128 MB limit.

## Scope

- **Ownership (IG6).** A package publishes only the conformances it declares.
  ProjectionClosure excludes imported conformances, identified by their recorded
  DeclarationKey, from the public conformances. Bundle verification rejects a
  public conformance whose key is not owned by the bundle's package (BKI242), so a
  republishing bundle is refused where it is loaded.
- **Closure.** A conformance reached through the closure contributes its contract.
  A member whose own capsule the bundle emits (a public generic root) enters
  another capsule only when that capsule's own definitions reach it. A member
  without an emitted capsule, such as a member of a conformance to an interface
  the package does not export, stays in the closure as before.
- The projection test fixtures now use real package/module keys
  (`model/core/…`, not `model.core/…`), because the ownership rule applies to
  every bundle.

## Out of scope

- A consumer that instantiates an intermediate library's generic whose body
  dispatches on a type the consumer did not import currently fails with MIR031.
  This is pre-existing and not specific to generic methods; CAPSULE-PRIVATE-DISPATCH-001
  owns it. The tests here import that type as a workaround.
- `conform String to DisplayFormat` in Std.Memory lands with TEXT-001. The same
  shape was built and run against TEXT-001's tree with this fix: an app that
  depends on Memory and Runtime displays a String and exits 42, with
  Kernel.bki at 1.29 MB.

## Acceptance

- The three-package repro (A with `Show` and `conform Tag`/`conform i32`, B
  importing `Show`, an app depending on A and B) builds and exits 42.
- A Kernel-shaped case: an interface with five conformances (two on builtins)
  and a public generic that dispatches through the slot, imported through an
  intermediate library that adds its own conformance and generics. It builds,
  runs, and also runs source-free with every source deleted.
- The intermediate bundle carries no producer conformance and no producer capsule.
- Capsule content: each member capsule holds exactly its own definition. With 16
  conformances, total capsule definitions are N + 2 (linear in N), and the public
  generic's capsule holds only itself.
- Hostile: a bundle that republishes the producer's builtin-target conformance
  and capsule under another package is rejected by the consumer with BKI242.

## Tests

`NativeGenericTests`:
- ``intermediate libraries do not republish imported generic method conformances``
- ``generic slot member capsules stay linear in the number of conformances``

## Documents and ledgers to update

- `development/decision-log.md` (IG6, CP1)
- `status/language-capabilities.json` (evidence)
- `roadmap/roadmap.md`, `roadmap/slices/README.md`, `roadmap/slices/TEXT-001.md`
- New spec CAPSULE-PRIVATE-DISPATCH-001.

## Flagship use

Compiler-only; Std adoption lands with TEXT-001.
