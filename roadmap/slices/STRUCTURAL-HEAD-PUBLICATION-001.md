# STRUCTURAL-HEAD-PUBLICATION-001: publishing conformances on structural heads

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (projection contract) |
| Depends on | MEMBER-RESOLUTION-002 (landed); COHERENCE-OWNERSHIP-001 (the load-time ownership check) |
| Unblocks | a dependency's conformance of a tuple, fixed-array or function type reaching its consumers |
| Decisions | MR5, MR6; generics-interfaces.md (package ownership: only the interface owner may supply a structural head's conformance) |
| Profile | stdlib-core |
| Status | queued (found by the MEMBER-RESOLUTION-002 reviews; pre-existing on origin/main 1479a428) |

## Goal

A conformance that the interface's package declares on a structural head
(`conform (i32, i32) to Summing`) is published in that package's bundle,
keyed in its `conformance-index` by the structural head, and reachable by the
method, interface-qualified and bound forms, from source and source-free.

## Reproduction

Lib declares `export interface Summing { func Sum(self): i32; }` and
`conform (i32, i32) to Summing { ... }`. Within Lib the call runs; from an app
that imports `Summing`, `Summing.Sum(a)` on `a: (i32, i32)` reports "SEM394
'(i32, i32)' has no conformance to 'Summing'". `ProjectionClosure`'s public
conformance selection keeps only heads that are the package's exported types,
another package's public types or builtins, so the conformance is silently not
projected.

## Scope

1. Publish structural-head conformances that the package may declare (it owns
   the interface), with their structural head keys in the index (decide the
   head identity of a structural key: the structural key itself or its shape
   constructor), and verify ownership on load with the check
   COHERENCE-OWNERSHIP-001 adds.
2. Consumer selection reaches them: a structural head counts as reached when
   the consumer reaches its component types.

## Tests

F# multi-package cases for tuples and fixed arrays, from source and
source-free; a hostile test for a structural-head conformance declared by a
package that does not own the interface.
