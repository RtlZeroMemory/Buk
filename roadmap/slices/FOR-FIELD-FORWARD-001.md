# FOR-FIELD-FORWARD-001: forwarding a loop item's field beside a reassigned local

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | ordinary accumulation loops (`total = Combine(total, row.Counts)`) in the flagship and in Std |
| Decisions | P1 (correctness bugs first) |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 6); lands only as part of it.

## Goal

`total = Combine(total, row.Counts);` inside `for row in rows` (a `Span` of a
Copy struct) builds. Today it is an internal compiler error.

## Why now

Found by FLAGSHIP-001 (bsum stage 0) while totalling per-file summaries. The
workaround (copy the field into a `let` first) is in
`dogfood/bsum/src/output.buk` and must be removed when this lands.

## Problem and regression

Only Std.Kernel is needed (for `Option`, which `for` over a `Span` uses). The program must exit 42; today `bukc build`
reports `internal compiler error: MIR061 borrowed argument forwarding is not
yet admitted in function #…` with two Look `MirPass` arguments of the same
struct type, the second being `MirField` of the loop item.

```buk
module Main;

struct Pair { Left: usize; Right: usize; }
struct Row { Id: usize; Counts: Pair; }

func Combine(total: Pair, next: Pair): Pair
{
    return Pair { Left: total.Left + next.Left, Right: total.Right + next.Right };
}

func Sum(rows: Span[Row]): usize
{
    var total = Pair { Left: 0, Right: 0 };
    for row in rows
    {
        total = Combine(total, row.Counts);
    }
    return total.Left + total.Right;
}

export func Main(): i32
{
    let rows = [Row { Id: 0, Counts: Pair { Left: 20, Right: 22 } }];
    if Sum(rows.AsSpan()) == 42 { return 42; }
    return 1;
}
```

Three near neighbours build and run today, which bounds the defect:
- swapping the arguments (`Combine(row.Counts, total)`);
- copying the field first (`let counts = row.Counts; total = Combine(total, counts);`);
- the same statement outside a loop with a local `row`.

## Scope

- Trace the MIR relation facts for the call: the assigned local `total` is
  passed as the first Look argument while the second argument is a field path
  of the borrowed loop item. Repair the owner that decides whether a Look
  argument can be forwarded (the borrowed-argument forwarding admission in MIR
  lowering or the relation solver), not the call site.
- A genuine conflict must still be rejected with a source diagnostic, never an
  internal compiler error: check a loop item that is a `MutableSpan` element
  changed in the same statement.

## Acceptance

- The program above exits 42 (corpus `run` case), with the argument order
  swapped too.
- Neighbours: a `List` instead of a `Span`, a nested field (`row.Counts.Left`
  into a scalar parameter), a `while` loop with `rows[index].Counts`.
- A negative case that must be rejected reports a source diagnostic with a
  location.
- The bsum workaround in `dogfood/bsum/src/output.buk` is removed.

## Flagship use

bsum totals its per-file rows in `WriteTable` (`dogfood/bsum/src/output.buk`).
