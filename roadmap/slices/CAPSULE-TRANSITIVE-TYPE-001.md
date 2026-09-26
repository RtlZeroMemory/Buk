# CAPSULE-TRANSITIVE-TYPE-001: a capsule local of a transitive package's iterator type

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (capsule closure, MIR type definitions) |
| Depends on | MEMBER-RESOLUTION-002 (landed) |
| Unblocks | generic bodies that iterate a transitive dependency's iterator (for loops in capsules over another package's types) |
| Decisions | CP1, CP4, CP5; P1, DG1 |
| Profile | stdlib-core |
| Status | queued (found by the MEMBER-RESOLUTION-002 reviews; pre-existing on origin/main 1479a428) |

## Goal

A capsule whose body holds a local of a type from a package the consumer
depends on only transitively compiles and runs, as it does within one package.

## Reproduction

Mid depends on Base, Lib and Std.Kernel and exports
`func Run[T](value: T): i32 { var counter = MakeCounter(); return 21; }`, where
Lib's `Counter` has `func Next(change self): Option[i32]` and
`conform Counter to Iterator`. An app that depends only on Mid and calls
`Run(1)` fails with "internal compiler error: MIR019 invalid type definitions",
on origin/main 1479a428 and after MEMBER-RESOLUTION-002. The same with a plain
struct of Lib runs. After MEMBER-RESOLUTION-002 more programs reach it: a capsule
with `for item in take MakeBag()` or `n.IntoIter()` on i32, whose conformances
Mid can now reach without importing their interfaces.

## Scope

1. Close the capsule's type definitions over the types its body reaches through
   a transitive dependency (the CP5 reach, or MIR type-definition
   materialization for capsule locals), at the owner; no shim in the consumer.
2. The reproduction and the capsule-hosted `for` form run, from source and
   source-free.

## Tests

F# multi-package cases (the MIR019 reproduction and a capsule-hosted `for`),
from source and source-free.
