# NEVER-STATEMENT-001: a call statement returning `Never` ends its block in MIR

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | helper functions that never return (`Stop(): Never`) used as statements after moves and at the end of functions |
| Decisions | P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1); the MATCH-LITERAL-JOIN-001 bundle implements it as its final-round item (5) and marks it landed if that item clears |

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
