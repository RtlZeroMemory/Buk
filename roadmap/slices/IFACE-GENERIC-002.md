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
can consume. A conformance member's capsule no longer copies the bundle's other
public conformances of the same interface, so bundle size stays linear in the
number of public conformances.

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
- **Closure.** A capsule's private-closure walk admits, for an interface it
  reaches, only conformances that a consumer cannot resolve through a public
  conformance table: the package's private conformances, plus imported ones,
  because consumers still resolve dispatch through their own import scope (see
  CAPSULE-PRIVATE-DISPATCH-001). A public conformance of the bundle is no longer
  copied into every capsule that mentions its interface, so capsule content no
  longer grows with the number of public conformances. This also shrinks the
  pre-existing Iterator-adapter clique: on main, Kernel.bki goes from 1.27 MB to
  0.76 MB. Private conformances are still admitted whenever their interface is
  reached (a generic body bounded by a private interface may be instantiated with
  any of its conformances), so N public members with K private conformances of
  one interface still cost N·K; CAPSULE-PRIVATE-DISPATCH-001 owns that residual.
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
  depends on Memory and Runtime displays a String and exits 42. Kernel.bki is
  1.39 MB there (4.8 MB before this fix; before the fix the numeric-policy
  session also exceeded the 134.2 MB imported-bytes limit). Measured on TEXT-001
  bff6dd8 and cf70673 with this fix: the Std numeric-policy session imports
  128.4 MB without String Display in Memory and 132.0 MB with it (main with this
  fix: 78.4 MB). The growth is TEXT-001's own, since each Display member capsule
  carried its generic formatting helper; TEXT-001 restructures its formatters
  into a non-generic core with a thin generic shell (69.8% of the limit,
  baseline 46.6%).
- Until CAPSULE-PRIVATE-DISPATCH-001, a capsule that reaches an interface still
  carries the imported conformances of it (as private copies) so consumers can
  dispatch; for example Memory's String Display capsule carries Kernel's
  DisplayFormat member capsules.

## Acceptance

- The three-package repro (A with `Show` and `conform Tag`/`conform i32`, B
  importing `Show`, an app depending on A and B) builds and exits 42.
- A Kernel-shaped case: an interface with five conformances (two on builtins)
  and a public generic that dispatches through the slot, imported through an
  intermediate library that adds its own conformance and generics. It builds,
  runs, and also runs source-free with every source deleted.
- The intermediate bundle publishes no producer conformance, and none of its public
  declarations names a producer capsule.
- Capsule content: with 16 nominal conformances plus `conform i32`, each of the 17
  member capsules holds exactly its own definition, the public generic's capsule
  holds only itself, and the total is 18 definitions (linear in the conformance
  count).
- Hostile: a bundle that republishes the producer's builtin-target conformance
  and capsule under another package is refused with BKI242 before it is signed;
  a correctly signed bundle whose conformance section names another package's
  conformance is refused on load. Unit boundaries: a sibling package name, the
  dotted legacy form, a bare package key and a foreign package are refused.

## Tests

`NativeGenericTests`:
- ``intermediate libraries do not republish imported generic method conformances``
- ``generic slot member capsules stay linear in the number of conformances``

`ProjectionHostileTests`:
- ``conformances are published only by their declaring package`` (5 cases)
- ``a signed bundle that republishes a foreign conformance is refused on load``

## Documents and ledgers to update

- `compiler/projection-interface.md` (conformance publication and capsule closure)
- `development/decision-log.md` (IG6, CP1, CP2)
- `status/language-capabilities.json` (evidence)
- `roadmap/roadmap.md`, `roadmap/slices/README.md`, `roadmap/slices/TEXT-001.md`,
  `roadmap/slices/INTERP-001.md`
- New spec CAPSULE-PRIVATE-DISPATCH-001.

## Flagship use

Compiler-only; Std adoption lands with TEXT-001.
