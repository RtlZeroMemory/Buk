# IS-LOOP-RETIRE-001: an `is` condition that moves an outer owner inside a loop

| Field | Value |
| --- | --- |
| Lane | L2 |
| Minimum review tier | C (ownership, pattern semantics) |
| Depends on | none |
| Unblocks | located diagnostics for `is` with `take` inside loops |
| Decisions | DG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

An `is` condition inside a loop body that moves a payload out of an outer owned
binding gets the rule a `match` already gets there, SEM123 "loop body cannot
retire an outer binding", never the internal `MIR032 use of retired local`.

## Why now

Found by the MATCH-LITERAL-JOIN-001 review (the pattern-exit surface). It
reproduces on main before that bundle:

```buk
union Holder { Full(List[u32]), Empty }
func Count(take values: List[u32]): i32 { … }
func Loop(take held: Holder): i32
{
    var n = 0;
    var t = 0;
    while n < 3 { n = n + 1; if held is .Full(take values) { t = Count(take values); } }
    return t;
}
// exit 5: MIR032 use of retired local (also with `continue` after the move)
```

The `match` form of the same loop is SEM123.

## Scope

- The loop-retirement check at the binder's `is` owner, the same check
  `BodyState` applies to a `match` subject moved in a loop body. This is a
  different check from IS-BORROWED-OWNER-001, whose subject is borrowed, not
  owned.

## Acceptance

- The repro, with and without `continue`, is one located SEM123 (corpus `fail`).
- An `is` with `take` outside a loop, and one inside a loop whose subject is
  declared in the loop body, keep building and running.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): the repro is MIR032 use of retired local (probe il01; backlog IE-14). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
