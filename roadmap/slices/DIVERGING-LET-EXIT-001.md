# DIVERGING-LET-EXIT-001: no exit checks after a `let` whose initializer diverges

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | helpers that bind a diverging value (`let x: i32 = Spin();`) beside Take or MustDrop owners |
| Decisions | DG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Code after a `let` whose initializer diverges is unreachable, so the binder's
exit checks (MustDrop and Take disposition at a `return`) do not run on it. A
diagnostic about an unreachable `return` is a false positive.

## Why now

Found by the DIVERGING-CATCH-001 bundle review (surface b, round 2, F5). It
reproduces on main without any Never conversion:

```buk
@must_drop struct Res { V: i32; @cleanup func Close(take self) { return; } }
func Eat(take r: Res): i32 { let v = r.V; r.Close(); return v; }
func F(flag: bool, take r: Res): i32
{
    if flag { let x: i32 = trap; return x; }
    return Eat(take r);
}
// SEM170 "parameter 'r' is not consumed" at `return x`, which cannot be reached
```

The same happens with a `Never` call or a zero-arm match as the initializer once
[NEVER-COERCE-001](NEVER-COERCE-001.md) converts them. The statement forms
(`Spin();`, `let x: Never = …;`) are fine: the binder's `return` path skips its
exit checks only when the returned value itself diverges, not when an earlier
statement of the block did.

## Scope

- The binder's divergence facts for a block: a `let` (and an assignment) whose
  initializer diverges ends the block's reachable part, as a diverging
  expression statement does. Fix the owner in the binder's statement sequence;
  do not special-case `return`.
- HIR and MIR already treat such a path as leaving (NEVER-STATEMENT-001 ends the
  MIR block after a Never `let`); keep the phases in agreement.

## Acceptance

- The repro builds and runs (42 when not taken, the trap's exit when taken), as
  a corpus `run` pair; the same with a `panic` initializer and, after
  NEVER-COERCE-001, a `Never` call initializer.
- A reachable `return` after a non-diverging `let` still gets SEM170 (corpus
  `fail`).
