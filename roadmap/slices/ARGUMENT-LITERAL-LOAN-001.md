# ARGUMENT-LITERAL-LOAN-001: exclusive borrows created inside call arguments meet live loans

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | sound aggregates of write tokens built in call arguments |
| Decisions | P1, DG1, OD2b |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-002](MEMORY-SAFETY-002.md); lands only as part of it.

## Goal

An exclusive borrow created while an argument is evaluated conflicts with every
live overlapping loan, exactly as the same borrow does in a statement.

## Why now

Found by the MEMORY-SAFETY-001 integration repairs; it reproduces before and
after that slice and is outside its eleven items. Two live exclusive spans of
one array are admitted when the second is created inside a struct literal passed
as an argument:

```buk
struct Spans { Left: MutableSpan[Cell]; Right: MutableSpan[Cell]; }
func Touch(take s: Spans) { return; }
// in a body with var holder: Holder { Values: [Cell; 3] }
let left = holder.Values.AsMutableSpan();
Touch(take Spans { Left: left, Right: holder.Values.AsMutableSpan() });
```

It builds and runs. The same two borrows in one statement outside a call are
rejected with SEM202. Two aliasing exclusive views of one array are a
soundness hole (P1).

## Acceptance

- The repro is SEM202 at the second `AsMutableSpan()`, naming `holder` and
  `left`; the same shape with a Look argument and through a generic callee too.
- Building the aggregate after `left`'s last use still runs (exit 42).
- No `internal compiler error` text.
