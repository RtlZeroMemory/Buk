# CAPSULE-PRIVATE-DISPATCH-001: dispatch inside imported generics resolves through the capsule's closure

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (source-free instantiation, projection closure, MIR dispatch) |
| Depends on | IFACE-GENERIC-002 |
| Unblocks | Std generics built on private helpers (StringBuilder behind TextWriter, internal adapters); removal of the workaround imports in IFACE-GENERIC-002's tests |
| Decisions | CP1, CP2 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Instantiating an imported generic never requires the consumer to import types that
appear only in the generic's private closure. Every interface dispatch in the
generic's body resolves to the conformance that the capsule carries or references
by owner.

## Why now

A consumer that instantiates an intermediate library's generic, where the body
dispatches an interface on a type the consumer did not import, fails with
`internal compiler error: MIR031 interface dispatch implementation does not satisfy its exact contract`.
Adding the type to the consumer's import list makes the same program build and
run. The defect is pre-existing (it does not need generic interface methods) and
was found while fixing IFACE-GENERIC-002.

Std depends on this. Std generics that use private helpers break every consumer
that does not happen to import those helpers: a Std.Memory generic that formats
through a StringBuilder via `TextWriter`, and internal adapters behind opaque
iterator results.

## Semantics (decision CP1)

- Instantiating an imported generic never requires the consumer to import types
  that appear only in the generic's private closure.
- The capsule carries, or references by owner, every conformance its body
  dispatches on.
- The consumer resolves dispatch targets through the capsule's closure, not
  through its own import scope.
- Visibility governs source names, not instantiation.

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
    private copies of the imported member capsules: Memory with String Display is
    0.77 MB instead of 0.19 MB.
  - The capsule's owner package remains the single source of that capsule.
  - This fits CP1: dispatch and closure both resolve through the owner.

## Acceptance

- **First regression (fails today with MIR031):**
  - A: `export interface Sink { func Put(change self, value: i32); } export func Poke[W](change sink: W) requires W: Sink { W.Put(change sink, 5); }`
  - B, depending on A: `import Kern.{Sink, Poke}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Render2[T](value: T): i32 { var b = Builder { Total: 0 }; Poke(change b); return b.Total; }`
  - App: `import Mem.{Render2}; export func Main(): i32 { return Render2(4) + 37; }` exits 42 without importing `Builder`.
- The same program passes on the source path and the source-free path (sources
  deleted).
- The same with a generic interface method: the IFACE-GENERIC-002 Kernel-shaped
  case without importing `Builder`.
- Hostile: a forged private conformance in a capsule (wrong target, or a member
  that does not satisfy the slot) is still rejected.
- Bundle size: a dependent's bundle does not grow with its dependencies' capsule
  bodies (regression test).
- Capacity headroom: the `bukc numeric-policy lib` session stays well below the
  imported-bytes limit. Record the numbers before and after; with TEXT-001 today
  it is 128.4 MB of 134.2 MB.

## Adoption

- Remove the workaround `Builder` imports from IFACE-GENERIC-002's
  `NativeGenericTests` case
  ``intermediate libraries do not republish imported generic method conformances``.
- Std: confirm that a consumer of a Std.Memory generic that formats through a
  private StringBuilder builds without importing StringBuilder.

## Documents and ledgers to update

`language/generics-interfaces.md` (package ownership and coherence: CP1's
normative sentence), `status/language-capabilities.json`.
