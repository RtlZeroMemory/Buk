# ARGUMENT-CLOSURE-LOAN-001: a closure literal argument is a created borrow

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice M3; BA2 ratified |
| Unblocks | the BM1 exit criteria |
| Decisions | BA2 (proposed), P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice M3) |

## Goal

A closure literal passed as an argument borrows each captured place with its capture authority for the call, so it conflicts (SEM125) with an exclusive or Change use of an overlapping place in the same call, as a view does.

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-05), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
func Run(change x: [u8; 4], f: scoped func(): u8): u8
{
    x[0] = 7;
    return f();
}
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let n = Run(change a, || match a.GetChecked(0) { .None => 9, .Some(v) => v, });
    return i32.From(n);
}
```

## Likely owner

`MirBorrow.rejectArgumentBorrows` 3448-3548 (MIR066, user SEM125) counts views and borrowing-call results as created borrows, not a `MirClosedThunk`'s Look and Change captures. The binder's `ArgumentBinding.conflictAt`, HIR027 and MIR033 miss it too; BORROW-OWNERS-002 later makes one owner, so this fix goes in MIR066 only.

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 7 today), and from a library | SEM125 at the call |
| `Run(a.AsMutableSpan(), \|\| …)` (accepted today) | SEM125 |
| `Run(\|\| …, a.AsMutableSpan())` and the `let`-bound closure (SEM202 today) | SEM125 or SEM202, the same verdict in all three spellings |
| a closure capturing a different place | builds |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- Under the revised BA2, the repair gives a closure value its capture
  dependencies, and they follow it through temporaries, bindings, aggregates
  and calls; it does not extend SEM125's list by syntax. SEM125 may still name
  the conflict. Take captures transfer the captured value and its
  dependencies.
- Tests: immediate literals and typed `let`-bound equivalents, closures in
  structs and `Option`s, nested carriers, captures consumed by inner calls,
  Take captures.

## Closed by

BORROW-STORY-001 slice M3 (`c963d9f4`, hole H-05) under BA2: a closure created in the arguments is SEM125 at the call; a carried closure is SEM202 until BORROW-OWNERS-002 folds carried loans into SEM125 (story 2). The acceptance row "the same verdict in all three spellings" reads as that diagnostic split.
