# NEVER-STATEMENT-001: a call statement returning `Never` ends its block in MIR

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | helper functions that never return (`Stop(): Never`) used as statements after moves and at the end of functions |
| Decisions | P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

A call statement whose callee returns `Never` ends its block in MIR, as it
already does for the binder and HIR. Code after it is unreachable, a move
before it does not reach the rest of the function, and a function may end
with it.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 reviewers (added scope, surface A).
The binder and HIR treat a path that ends in a `Never` call as leaving, and
MIR keeps the block reachable, so a valid program ends in an internal compiler
error. GENERIC-MOVE-CHECK-001's loop rule made the loop form visible: it was a
false SEM123 before and is now MIR032. The same cause gives MIR014 for a
function that ends with a `Never` call.

## Problem and regression

Only Std.Kernel is needed (the prelude supplies `Never`). The program must
exit 42; today each function is an internal compiler error.

```buk
module Main;

@move_only struct Token { V: i32; }

func Spend(take token: Token): i32 { return token.V; }

func Stop(): Never { panic; }

// Outside a loop: MIR032 use of retired local.
func Once(take token: Token, n: i32): i32
{
    if n == 200 { Spend(take token); Stop(); }
    return Spend(take token);
}

// Inside a loop: MIR032 (a false SEM123 before GENERIC-MOVE-CHECK-001).
func Loop(take token: Token, n: i32): i32
{
    var count = 0;
    while count < n { count += 1; if count == 200 { Spend(take token); Stop(); } }
    return Spend(take token);
}

// A function that ends with the call: MIR014.
func End(): i32 { Stop(); }

export func Main(): i32 { return Once(Token { V: 20 }, 1) + Loop(Token { V: 22 }, 3); }
```

## Scope

- Lower a call statement (and an expression statement) whose result type is
  `Never` to the call followed by an unreachable terminator, so MIR flow
  verification (retired locals, storage availability, missing returns) sees
  the path as leaving, as the binder and HIR do. Fix the owner in HIR→MIR
  lowering; do not narrow the binder's divergence rule.
- A statement `match` whose arms are all `Never` calls ends its block the
  same way.

## Acceptance

- The program above exits 42 (corpus `run` case): `Once` and `Loop` build,
  and `End` is admitted as a function that never returns normally.
- A statement `match` whose every arm is a `Never` call ends its block.
- A use after the `Never` call is unreachable and is not reported; a use on
  another path still gets its ordinary diagnostic (SEM117 after a real move).

## Flagship use

Compiler-only.

## Carried from the MATCH-LITERAL-JOIN-001 bundle

The bundle's final round implemented this as a MIR rule (a statement or `let`
whose type is the authenticated `Never` ends its block with an unreachable
terminator), and its Never reviewer found the MIR014 and MIR032 forms above
resolved, including the loop form, where the general SEM123 loop-retirement
rule applies. It was dropped together with NEVER-VALUE-001 and
NEVER-COERCE-001 because the Never reviewer blocked on those two, so nothing
of it is on main. The same rule can land alone here; NEVER-COERCE-001 builds
on it.

## Landed

Landed in the [DIVERGING-CATCH-001](DIVERGING-CATCH-001.md) bundle.

- MIR lowering ends a block after an expression statement or a `let` whose type
  is the authenticated `Never`, with an unreachable terminator. The regression
  program above builds and exits 42 (`Once`, `Loop` and `End`).
- The loop form had a second cause in the binder and HIR ownership
  verification: a `while` body that always leaves the function (a `Never` call,
  `panic` or `return` after a move) still intersected its end state into the
  availability after the loop, so `while flag { Spend(take t); Stop(); }
  return Spend(take t);` was SEM117 (and HIR027 behind it). Both now take the
  loop's exit availability from its condition when the body leaves the function
  and stays in no loop (no `break` or `continue`), the rule the retirement
  count already used.
- **Corpus:** `run/never/never-call-leaves-move-only-owner.buk` (the program
  above, verbatim), `run/never/never-statement-ends-block.buk`,
  `run/never/never-statement-diverges.buk`,
  `run/never/loop-body-that-leaves-keeps-owner.buk` (42),
  `run/never/loop-body-leaves-when-taken.buk` (101) and
  `fail/never/loop-body-that-continues-retires.buk` (a `break`, a `continue`,
  or a `Never` call on only one path, still SEM123).
- **Source-free:** the native test named in DIVERGING-CATCH-001 also runs a
  capsule that ends with a `Never` call and one whose `while` body leaves
  through a `Never` call after a move.
