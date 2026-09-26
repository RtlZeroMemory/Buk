# SPLIT-RELATION-001: returning a half of `SplitAtMut` from a function

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, projection) |
| Depends on | none |
| Unblocks | helpers that hand out a suffix or prefix of a caller's `MutableSpan`; buffered readers in `Std.IO.Buffered` |
| Decisions | P1 (correctness bugs first), DG1 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 7); lands only as part of it.

Landed residual (MS3): MIR032 on a conditionally moved `SplitAtMut` half
(loans r2 F3) is forwarded to MEMORY-SAFETY-003 (VIEW-TOKEN-EDGE-001).

## Goal

A function may return one half of a `MutableSpan.SplitAtMut` result. The
result borrows exclusively from the parameter the span came from, and the
function boundary records that relation. Today the build fails with an
infrastructure error instead of either succeeding or giving a user diagnostic.

## Why now

Found by STDIN-001 while writing `Std.IO.Buffered.LineReader`: the helper that
returns the unfilled suffix of the reader's buffer could not be written, so the
read now happens inside the helper instead (`ReadSpace` in
`lib/Std.IO.Buffered/src/buffered.buk`).

## Problem and regression

Dependencies: `Std.Kernel`, `Std.Memory` (for the list). The program must exit
42; today `bukc build` reports

```text
infrastructure: ConsumerVerification
  "HIR022 invalid function boundary relation on function#… : [ExclusiveBorrow ({ Root = ResultRoot
   Path = [] }, { Root = ParameterRoot 0 Path = ["1"] }); BackedBy (…)]"
```

with no source location.

```buk
module Main;

func Spare(change bytes: OwnedArray[u8], start: usize): MutableSpan[u8]
{
    var all = bytes.AsMutableSpan();
    let (prefix, rest) = all.SplitAtMut(start);
    return rest;
}

export func Main(in storage: Allocator): i32
{
    var list = List[u8].Create(4) catch { _ => panic, };
    list.AddReserved(0); list.AddReserved(0); list.AddReserved(0); list.AddReserved(0);
    var bytes = OwnedArray[u8].FromList(take list);
    let spare = Spare(change bytes, 1);
    if spare.Count() == 3 { return 42; }
    return 1;
}
```

The relation path `["1"]` names the tuple element, but the boundary relation
must name the parameter place the span borrows (the whole `bytes` parameter, or
the precise backing place), not a tuple field of a local.

## Scope

- The boundary relation of a returned tuple-element view normalizes to the
  parameter place it borrows, as a returned `AsMutableSpan()` result does.
- The same for `Span` halves and for `SplitAt` on shared spans.
- Anything the relation system cannot express is a user diagnostic that names
  the return, never an infrastructure failure (DG1).

## Acceptance

- The program above exits 42 (corpus `run`), from source and source-free.
- Using `bytes` while `spare` is live is SEM202 (corpus `fail`).
- A function returning a half of a split of a *local* array is rejected with a
  user diagnostic about the escaping borrow.
- `Std.IO.Buffered` may then return the spare suffix from a helper (optional
  cleanup; LineReader behavior is unchanged).

## Flagship use

None directly; bsum reads through `Reader` and needs no split helper.
