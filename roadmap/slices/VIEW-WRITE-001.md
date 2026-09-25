# VIEW-WRITE-001: writing a scalar through `MutView` and `MutableSpan` elements

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics) |
| Depends on | none across lanes; relates to DECL-VIEWS-001 (lane G), which declares the view methods in Std.Kernel |
| Unblocks | span algorithms that write (copy, fill, reverse, sort); byte buffers and cursors (BYTES-001); compaction in `Std.IO.Buffered` |
| Decisions | none |
| Profile | stdlib-core |
| Status | queued |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 10); lands only as part of it.

## Goal

Safe Buk can store a value into an element of a `MutableSpan[T]` and through a
`MutView[T]` whose payload is a scalar. [Arrays](../../language/arrays.md)
tells algorithms to accept `Span[T]`/`MutableSpan[T]` so fixed arrays,
SmallList, OwnedArray and List share one implementation, but today only a
fixed array (`buffer[i] = x`), `OwnedArray.Set` and `SmallList.Set` can write an
element. `MutView[T]` writes work only through a field projection
(`view.Value = 20`).

## Why now

Found by STDIN-001: `LineReader` compacts its buffer with `OwnedArray.Set`,
because no MutableSpan route can write a byte, and a test Reader that copies
bytes into the destination span needs an `unsafe` pointer write.

## Problem and regression

```buk
module Main;

func Store(slot: MutView[u8], value: u8) { slot = value; }  // SEM024 cannot assign immutable binding 'slot'

func Fill(change bytes: MutableSpan[u8], value: u8)
{
    var index: usize = 0;
    while index < bytes.Count()
    {
        match bytes.GetMutChecked(index) { .None => panic, .Some(slot) => Store(slot, value), };
        index += 1;
    }
}

export func Main(): i32
{
    var bytes: [u8; 3] = [0; 3];
    var span = bytes.AsMutableSpan();
    Fill(change span, 14);
    return i32.From(bytes[0]) + i32.From(bytes[1]) + i32.From(bytes[2]);
}
```

The program must exit 42.

## Scope

- Choose and specify the write spelling in the owner documents (for example a
  place write through a MutView binding, and checked `span[index] = value` on a
  MutableSpan, matching fixed arrays), then implement it. Record the choice in
  the decision log; it is public syntax.
- Bounds are checked like fixed-array indexing (compile-time when constant,
  otherwise a Panic).
- Shared `Span[T]` and `View[T]` stay read-only.

## Acceptance

- The program above exits 42 (corpus `run`).
- Writing through a `Span[u8]` or `View[u8]` is rejected (corpus `fail`).
- An out-of-range constant index is a compile-time diagnostic; a runtime one
  Panics.
- `Std.IO.Buffered` may replace its `OwnedArray.Set` compaction with a
  MutableSpan write (optional cleanup).

## Flagship use

None directly.
