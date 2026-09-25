# CAPSULE-PRIVATE-DISPATCH-001: dispatch inside imported generics resolves through the capsule's owner

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (source-free instantiation, projection closure, MIR dispatch) |
| Depends on | IFACE-GENERIC-002 |
| Unblocks | INTERP-001 (`String.Format` formats through a private StringBuilder); the Std slices that add generic code under the capacity rule (SB15: STRING-001, ITER-TERMINAL-001, PARSE-001, ITER-ADAPT-001, HASH-001, HASHMAP-001, QUEUE-001); Std generics built on private helpers (internal adapters behind opaque iterator results); removal of the workaround imports in IFACE-GENERIC-002's tests |
| Decisions | CP1, CP2, CP3 (split to BKI-ENCODING-001), CP4, CP5, CP6, SB15 |
| Profile | stdlib-core |
| Status | landed |

## Goal

Instantiating an imported generic never requires the consumer to import types that
appear only in the generic's private closure. Every interface dispatch in the
generic's body resolves to the conformance that the capsule carries or references
by owner. Capsules are shared by owner reference, never copied between bundles.

## Why now

A consumer that instantiates an intermediate library's generic, where the body
dispatches an interface on a type the consumer did not import, fails with
`internal compiler error: MIR031 interface dispatch implementation does not satisfy its exact contract`.
Adding the type to the consumer's import list makes the same program build and
run. The defect is pre-existing (it does not need generic interface methods) and
was found while fixing IFACE-GENERIC-002. Reviewers of that slice found more
failures of the same kind:

- **HIR022:** an app importing only `Shape.{One}` and `Mid.Render.{Render, Sum, Text}`,
  where Mid's members dispatch `7.Show`/`true.Show` from Shape, fails with
  `ConsumerVerification HIR022 invalid interface or conformance identity … matchingParameters application=False`.
  Importing `Show` gives MIR031, and importing `Show` and `Builder` exits 42.
- **MIR006:** a public generic calls a private helper `Helper[T: Show]` with a
  public type. A consumer that does not import that type or `Show` fails with
  `MIR006 symbolic instance prerequisites are not proven by every caller`.
- **Same package:** Lib exports `interface Local`, `struct Foo` and
  `conform Foo to Local`, plus a private `Call[U]` and `export func G[T]` that
  dispatches `Call(Foo{…})`. An app that imports only `Lib.{G}` fails with
  MIR031. The same program with `Foo` private exits 42.
- **Copied defaults naming producer types:** Mid's type inherits a producer
  default whose body names a producer-owned struct (`Tag{5}.Show(…)`,
  `let t = Tag{5}`, `Relay(Tag{5}, …)`). The bundle is refused with BKI229
  (`parameter-type` / `node-type … /type/Tag`), because the copied default
  capsule lacks the producer's declarations. The same default inherited directly
  by an app type exits 42.

Std depends on this. Std generics that use private helpers break every consumer
that does not happen to import those helpers: a Std.Memory generic that formats
through a StringBuilder via `TextWriter` (INTERP-001's `String.Format`), and
internal adapters behind opaque iterator results.

Copies also cost capacity. With TEXT-001 and IFACE-GENERIC-002, the Std
numeric-policy session imports 132.0 MB of the 134.2 MB limit when Std.Memory
declares `conform String to DisplayFormat`, because Memory carries private copies
of Kernel's Display member capsules (Memory.bki is 0.77 MB instead of 0.19 MB).
TEXT-001's formatter restructuring brings it to 69.8% (baseline 46.6%).

## Semantics (decisions CP1 and CP2)

- Instantiating an imported generic never requires the consumer to import types
  that appear only in the generic's private closure.
- The capsule carries, or references by owner, every conformance its body
  dispatches on.
- The consumer resolves dispatch targets through the capsule's closure, not
  through its own import scope.
- Visibility governs source names, not instantiation.
- Capsules are shared by owner reference and never republished or copied. The
  capsule's owner package remains its single source.

## Scope

- Trace the consumer-side selection of the dispatch target
  (`invalidConcreteInterfaceTarget`, `resolveAppliedConformanceTarget`, and the
  imported-generic instantiation in `ImportedGenericHir` / source-free
  compilation). It must find the conformance of a closure-only type in the
  capsule's private conformances, or in the owner bundle the capsule references,
  and request the member application there.
- Keep one resolution route for source and source-free consumers.
- **Capsule sharing by owner reference (CP2).**
  - A consumer bundle references a dependency's capsule by owner identity; it no
    longer copies the capsule verbatim. Today Platform carries a copy of Kernel's
    Collect default, and a library whose capsules reach an interface carries
    private copies of the imported member capsules.
  - The capsule's owner package remains the single source of that capsule.
  - This fits CP1: dispatch and closure both resolve through the owner.
- **Closure precision.**
  - Once dispatch resolves through the owner, stop admitting imported
    conformances into capsules that merely reach their interface.
  - Revisit the admission of private conformances. Today every private
    conformance of a reached interface is admitted, so N public members with K
    private conformances cost N·K.
- **Per-member type-applications.** A member capsule carries only its own
  type-applications. Today each generic conformance member capsule carries
  `TextWriter/associated/Error` applied to the `W` of every sibling Display
  conformance: about 5 KB of roughly 20 KB per member.
- **Encoding size.** Review the capsule encoding (the generic HIR body is base64
  inside the bundle, +33%). The encoding choice is an owner decision; record it.

## Out of scope

- Generic interfaces (SEM108) and overriding generic defaults
  (IFACE-GENERIC-DEFAULT-001).

## Acceptance

- **First regression (fails today with MIR031):**
  - A: `export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }`
  - B, depending on A: `import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }`
  - App: `import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }` exits 42 without importing `Builder`.
- The HIR022, MIR006, same-package and copied-default shapes above build and run
  without the workaround imports.
- Every case passes on the source path and the source-free path (sources deleted).
- The same with a generic interface method: the IFACE-GENERIC-002 Kernel-shaped
  case without importing `Builder`.
- Consumers of a library that conforms its own type to an imported
  generic-method interface build without importing that interface, on both
  the source and the source-free paths. Regression (found by TEXT-001; fails
  today with `HIR023 invalid generic type application metadata: associated
  constraint …`):
  - CfLib: `import Std.Kernel.Format.{DisplayFormat, TextWriter}; export struct Name { Value: i32; } conform Name to DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { W.Write(change writer, "name"); } }`
  - App: `import CfLib.{Name}; export func Main(): i32 { let n = Name { Value: 1 }; return 42; }`
    exits 42. Today it builds only with `import Std.Kernel.Format.{DisplayFormat};`;
    importing only `TextWriter` still fails.
- Hostile: a forged private conformance in a capsule (wrong target, or a member
  that does not satisfy the slot) is still rejected.
- Bundle size: a dependent's bundle does not grow with its dependencies' capsule
  bodies (regression test).
- Per-capsule size: for an interface with many conformances, including private
  ones, each member capsule's size is independent of the number of sibling
  conformances (regression test).
- Capacity headroom: the `bukc numeric-policy lib` session stays well below the
  imported-bytes limit. Record the numbers before and after.

## Tests

- Corpus or native cases for each shape above, on both the source and source-free paths.
- Projection hostile tests for forged private conformances.
- Size regressions for bundle growth and per-capsule growth.

## Adoption

- Remove the workaround `Builder` imports from IFACE-GENERIC-002's
  `NativeGenericTests` case
  ``intermediate libraries do not republish imported generic method conformances``.
- Std.Memory: land `conform String to DisplayFormat` (a thin shell,
  `W.Write(change writer, self.AsView())`, left out of TEXT-001), with a corpus
  case that prints a String through `Display`; update `std/formatting.md` and
  the `std.text-output` ledger row.
- Std: confirm that a consumer of a Std.Memory generic that formats through a
  private StringBuilder builds without importing StringBuilder.

## Documents and ledgers to update

- `language/generics-interfaces.md` (package ownership and coherence: CP1's
  normative sentence)
- `compiler/projection-interface.md` (capsule sharing by owner)
- `status/language-capabilities.json`

## Outcome

- **CP1 (consumer resolution).** Source-free selection is one route for source
  and source-free consumers. It closes over every identity that the selected
  contracts, conformances and capsules reach, across all dependencies, until a
  round reaches nothing new (CP5). Each dependency contributes the conformances
  whose interface and target are reached, or whose member is reached, and the
  capsules of the reached generics it owns.
- **CP2 (sharing by owner).**
  - A bundle carries only its own package's capsules. An application of
    another package's generic stays a row in the referencing capsule, and a
    republished declaration of another package names no capsule.
  - BKI243 refuses a foreign capsule claim at signing and at load (CP6).
  - An inherited default of another package is reconstructed from the
    conformance instead of being copied.
  - Consumers load their whole dependency closure; transitive dependencies
    serve no import path (CP4).
- **Closure precision.**
  - A capsule no longer admits imported conformances.
  - It carries a private conformance only when it reaches both the interface
    and the target, or when the interface is a sealed bound of its own
    signature.
  - Per-member type applications follow, because sibling conformances no
    longer enter the closure.
- **Encoding (CP3).** One canonical raw encoding with interned identities,
  decided and split to [BKI-ENCODING-001](BKI-ENCODING-001.md) (W4).
- **Source names (CP4).** A declaration owned by a package that is not a direct
  dependency never enters source name resolution, whether it comes from the
  transitive bundle or from a copy republished by a direct dependency. A direct
  dependency's declaration that no import names is still nameable; that
  predates this slice and MODULES-NAMESPACE-001 fixes it.
- **Found along the way and fixed here.**
  - A republished interface now carries the interfaces its method bounds name
    (BKI201 before).
  - A body-free package drops interface-slot applications together with its
    wiped templates (MIR030 before). This blocked a generic that formats
    through a StringBuilder its consumer never imports.
  - A builtin head counts as reached when conformances are selected.
- **Adoption.**
  - Std.Memory declares `conform String to DisplayFormat`.
  - IFACE-GENERIC-002's test no longer imports `Show` or `Builder`.
  - A generic that formats through a StringBuilder the consumer never
    imports, or through a writer private to its own package, is instantiated
    without importing either.
- **Measurements.**
  - `Buk.Std.Platform.bki` shrinks from 468,201 to 116,793 bytes (it no longer
    copies Kernel capsules).
  - Strict numeric-policy session imports, with String Display included after:
    - before IMPORT-ONCE-001 (base 5cb0635 and 2e66c93): 99,128,198 bytes
      (73.86% of the 134,217,728 limit) before, 98,534,089 bytes (73.41%) after;
    - after IMPORT-ONCE-001 charges each bundle once (base 260fe06):
      13,093,440 bytes (9.76%) before, 12,418,930 bytes (9.25%) after;
    - at the landing base fa35894 (after STDIN-001 added Std.IO.Buffered):
      13,328,433 bytes (9.93%) before, 12,653,923 bytes (9.43%) after.
  - MIR work is 6,449,255 before and 6,479,743 after at 260fe06 (import-once
    does not change it), and 6,810,856 before and 6,850,168 after at fa35894
    (+0.6%).
  - `Buk.Std.Memory.bki` grows from 185,501 to 199,654 bytes with String Display;
    before CP2 the same conformance carried private copies of Kernel's Display
    capsules (0.77 MB).

## Flagship use

Compiler-only; Std adoption is the consumer.
