# CONST-HEAD-DISPATCH-001: interface dispatch on a conformance with a constant-parameter head

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B (MIR materialization and verification) |
| Depends on | MEMBER-RESOLUTION-002 (landed) |
| Unblocks | member, interface-qualified and bound calls on applications such as `Arr[0]` whose conformance head binds a constant parameter |
| Decisions | MR3, MR8; P1, DG1 |
| Profile | stdlib-core |
| Status | queued (found by MEMBER-RESOLUTION-002; pre-existing on origin/main 1479a428) |

## Goal

A conformance whose head binds a constant parameter
(`conform[const N: usize] Arr[N] to Grow`) is dispatched like any generic-head
conformance: the method form, the interface-qualified form and a call through
a bound on `Arr[0]` run.

## Reproduction

```
module Main;
interface Grow { func Up(self, n: i32): i32; }
struct Arr[const N: usize] { V: i32; }
conform[const N: usize] Arr[N] to Grow { func Up(self, n: i32): i32 { return self.V; } }
func Via[S](value: S): i32 requires S: Grow { return value.Up(2); }
export func Main(): i32 { return Via(Arr[0] { V: 42 }); }
```

All three forms (`Arr[0] { V: 42 }.Up(2)`, `Grow.Up(Arr[0] { V: 42 }, 2)` and
`Via(...)`) fail with "internal compiler error: MIR031 interface dispatch
implementation does not satisfy its exact contract"
(`MirFlowVerification.fs`), before and after MEMBER-RESOLUTION-002. The member
of a constant-parameter head is not a type-generic template (its header has no
type parameters), so member selection routes it through the interface
(MEMBER-RESOLUTION-002, `memberCandidates`), where MIR materializes the
dispatch without substituting the constant argument.

## Scope

1. Fix the dispatch instantiation of constant-parameter conformance heads at
   its owner (MIR materialization of conformance applications and the exact
   contract check), not by a special case in member selection.
2. The three forms above run (exit 42), from source and source-free, and a
   growing constant argument keeps its located SEM385
   (`CapsuleDispatchTests`, "growing instantiation through a library generic").

## Tests

Corpus run cases for the three forms; a source-free F# case.
