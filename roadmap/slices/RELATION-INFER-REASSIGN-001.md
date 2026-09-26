# RELATION-INFER-REASSIGN-001: relation inference over a view variable narrowed in place

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, boundary relations) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | in-place narrowing of view variables (`tail = tail[1..]`) in functions that return them |
| Decisions | DG1, P1, OG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A function that narrows a view variable in place and returns it builds, with the
result's relation inferred from the variable's parameter source.

## Why now

Found by the MEMORY-SAFETY-001 integration review; it reproduces on `origin/main`
before that slice, so it was not one of its items:

```buk
func Narrow(param: Span[u8]): Span[u8]
{
    var tail = param;
    tail = tail[1..];
    return tail;
}
```

The build fails with the internal `MIR062 invalid inferred relation summary ...:
inference failed` (`MirRelationInference.infer` returns no summary when a view
local's store reads the same local), not a result or a user diagnostic.

## Scope

- The inference owner (`src/Buk.Mir/MirRelationInference.fs`) resolves a store
  that reads its own target through the reaching definition, so the self-narrowing
  chain keeps the parameter as the source.
- The same shape through a loop (`while … { tail = tail[1..]; }`) and through a
  field of a view struct.
- Two more shapes that end in the same MIR062 on `origin/main`, found by the
  same review: `var chosen = left; if pick { chosen = right; } return chosen;`
  over two view parameters, and
  `func Direct(owner: Shared[Cell]): View[Cell] [relation result = .SharedFrom(owner)] { return owner.Get(); }`.

## Acceptance

- The repro above exits 42 from a run corpus case (`Narrow` of a four-byte span,
  plus 39 from its count); the loop form runs too.
- Narrowing a view of a local in place and returning it is SEM351, not MIR062.
- The two-parameter selection runs (exit 42) and `Direct` builds.
- No shape above produces `internal compiler error` text.

## Forwarded from MEMORY-SAFETY-001 (MS3)

Umbrella: [MEMORY-SAFETY-003](MEMORY-SAFETY-003.md) (member 3). Also: MIR062 on
a returned `var` carrier that a closure mutates (loans r2, pre-existing).
Relation inference joins origins only for immutable locals and single-store
compiler borrows today; the repair extends the join to mutable view locals
whose every write is a whole store, and keeps failing closed otherwise.

## Added by BORROW-AUDIT-001

H-18 of the [audit](../assessments/borrow-audit-2026-09.md): a function that counts with a scalar `var` and returns
an exclusive subslice of a `change` parameter,
`func Tail(change items: MutableSpan[u8]): MutableSpan[u8] { var i: usize = 0; while i < 2 { i = i + 1; } return (change items)[i..]; }`,
fails with MIR062 "inference failed" (valid; expected exit 43 with a four-byte
span). `MirRelationInference` 1047-1048 poisons every local stored twice, while
HIR counts only relation-carrying ones.

The H-18 item runs as [BORROW-STORY-001](BORROW-STORY-001.md) slice B3; the rest stays in MEMORY-SAFETY-003.
