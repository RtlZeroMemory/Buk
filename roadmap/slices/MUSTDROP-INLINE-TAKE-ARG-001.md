# MUSTDROP-INLINE-TAKE-ARG-001: a may-panic call's MustDrop result passed inline by `take`

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR lowering, ownership) |
| Depends on | MEMORY-SAFETY-001 (its argument-sequencing and temporaries items touch the same lowering) |
| Unblocks | `Consume(take Make())` for fallible or panicking `Make` |
| Decisions | DG1, MP1 |
| Profile | stdlib-core |
| Status | closed as not reproducible at ffe430cce, with executed regressions on the TOTAL-MIR member branch of [BORROW-CORE-001](BORROW-CORE-001.md); lands with that sprint ([member matrix](../assessments/borrow-core-001/members/total-mir.md)) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

Passing the MustDrop result of a call that may panic directly as a `take`
argument (`Eat(take Make(false))`) either builds and runs, or is a located user
diagnostic; never the internal `MIR046 owned invoke result lacks an immediate
disposition` (exit 5).

## Why now

Found while writing the NEVER-COERCE-001 tests in the MATCH-LITERAL-JOIN-001
bundle; it reproduces with a plain `panic` in `Make`. Binding the result first
(`use made = Make(false); Eat(take made)`) builds.

## Problem and regression

```buk
@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }
func Make(flag: bool): Cell { if flag { panic; } return Cell { Value: 10 }; }
func Eat(take cell: Cell): i32 { let value = cell.Value; cell.Close(); return value; }
export func Main(): i32 { return Eat(take Make(false)) + 32; }
```

## Scope

- Find the owner of the invoke-result disposition when the result feeds another
  invoke's `take` argument, and dispose it immediately in the success block.
- Re-check the repro after MEMORY-SAFETY-001 lands (SEQUENCED-LEND-001,
  LENT-TEMPORARY-001 change argument sequencing and temporaries).

## Acceptance

- The program above exits 42 (corpus `run`), and a panicking variant exits 101
  with the cleanup of nothing live.

## Related shape (found in the DIVERGING-CATCH-001 review)

Reading a field of a MustDrop temporary that no binding owns is also an internal
error, with or without a diverging catch:
`(Make(false) catch { _ => Cell { Value: 1 }, }).Value` and
`match flag { true => Plain(), false => panic, }.Value` are MIR055, and
`Plain().Value` is MIR046. The same MIR disposition of MustDrop temporaries
owns it: the program either builds (the temporary's cleanup runs after the
read) or gets a located diagnostic asking for a `use` binding. Add the three
shapes to the corpus with this slice.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and `f6db3b2d`: the repro and `Plain().Value` are MIR046 (probes md01, md02; backlog IE-13). The storage shape `Keep(MakeL()) + 22` and the aggregate temporaries of backlog IE-37 belong here too (fix round G3). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
