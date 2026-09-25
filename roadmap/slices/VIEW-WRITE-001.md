# VIEW-WRITE-001: writing a scalar through `MutView` and `MutableSpan` elements

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics) |
| Depends on | none across lanes; relates to DECL-VIEWS-001 (lane G), which declares the view methods in Std.Kernel |
| Unblocks | span algorithms that write (copy, fill, reverse, sort); byte buffers and cursors (BYTES-001); compaction in `Std.IO.Buffered` |
| Decisions | OD2 (owner ruling, 2026-09-25, amendment 2: the write spelling and its ownership and bounds rules), OG1, P1 |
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

Today no spelling can write the element. Under the decided spelling below,
`Store` becomes `slot.Set(value)` and `Fill` may write `bytes[index] = value`
directly; both versions of the program must exit 42. `slot = value` stays a
move of the MutView token (SEM024 here, because `slot` is immutable) and never
means a write through it.

## Decided design (OD2)

The owner chose option (a) of the design gate on 25 September 2026, with
amendment 2. It adds no grammar.

- **Span element writes.** `span[index] = value` and every compound assignment
  (`span[index] += value`, `-=`, and the other compound operators the language
  admits) on a `MutableSpan[T]` place use checked place semantics, exactly like
  a fixed-array index place ([arrays](../../language/arrays.md#indexing-mutation-and-ownership)):
  the index is checked against the span's count, and an out-of-range index
  Panics. The span expression needs Change authority over the span token
  (a `var` binding or a `change` parameter).
- **Single evaluation.** A compound assignment evaluates its destination once:
  the span place and the index expression each run exactly once, left to right,
  then the element is read, combined and written. `span[Next()] += 1` calls
  `Next` once.
- **Obligation rule for element assignment.** Assignment to an element retires
  the old value only when that value carries no semantic obligation; an
  element type that may carry one (MustDrop, a resource or an obligation
  carrier) is rejected at the assignment with a diagnostic that points to the
  replacement API. This is the rule arrays.md already states for fixed-array
  elements; the old value is never silently abandoned.
- **MutView methods, declared in Std.Kernel.**
  - `Get(self): T` exists only when `T` is Copy. It returns a copy of the
    payload and never copies a non-Copy payload; a non-Copy payload is observed
    through field projection or a `View`.
  - `Set(change self, take value: T)` is admitted only when the old payload
    carries no semantic obligation: the old value is retired and its storage is
    reclaimed (StorageReclaim) at the write.
  - `Replace(change self, take value: T): T` stores `value` and returns the old
    owner to the caller, for any `T`. It is the route for obligation-bearing
    payloads.
  These methods are Std declarations over the compiler's place authority
  (DECL-VIEWS-001 owns the Std declaration of the view types); no new
  compiler intrinsic spelling is added for them beyond the authenticated place
  write they need (OG1).
- **Bounds diagnostics.** A constant out-of-range index is a compile-time
  diagnostic only where the relevant extent is statically known (a fixed
  array's `N`). A `MutableSpan`'s count is a runtime value, so a constant index
  into a span is checked at run time (Panic when out of range), unless the
  compiler proves the count; it is never a compile-time error based on a guess.
- **Read-only views stay read-only.** `Span[T]` and `View[T]` admit no element
  or payload write, no `Set` and no `Replace`.

## Scope

- Specify the rules above in the owner documents and implement them at their
  owners: place checking of index assignment on `MutableSpan`, the MutView
  methods, and single evaluation of compound destinations.
- Bounds follow fixed-array indexing, qualified by the static-extent rule.

## Acceptance

| Case | Expected |
| --- | --- |
| The regression with `slot.Set(value)` | exits 42 (corpus `run`, native) |
| `Fill` written with `bytes[index] = value` | exits 42 |
| `span[index] += 2` on a `MutableSpan[u8]` | writes the element; exits 42 |
| `span[Next()] += 1` where `Next` counts its calls | `Next` runs once; the element changes once |
| `slot.Get()` on `MutView[u8]` | returns the payload |
| `Get()` on a `MutView` of a non-Copy payload | rejected (no such member), user diagnostic |
| `Set` on a `MutView` of an obligation-free non-Copy payload (for example an owned buffer) | old value's storage reclaimed once; no leak, no double reclamation (native run with an observable count) |
| `Set` on a `MutView` of a `@must_drop` payload | rejected, and the diagnostic names `Replace` |
| `Replace` on a `MutView` of a `@must_drop` payload | returns the old owner; the caller must dispose it (ignoring it is the ordinary unhandled-obligation diagnostic); native run shows exactly one cleanup of each value |
| `span[index] = value` on a `MutableSpan` of a `@must_drop` element type | rejected with the replacement diagnostic |
| Write through `Span[u8]`, `View[u8]`, or `Set`/`Replace` on a `View` | rejected (corpus `fail`) |
| Constant out-of-range index into a fixed array (`bytes[3] = 1` on `[u8; 3]`) | compile-time diagnostic |
| Constant index into a `MutableSpan` whose count is only known at run time, out of range at run time | builds; Panics at run time |
| Runtime index out of range | Panics |
| Span assignment while another loan of the span or its backing is live | SEM202 |
| The run cases through a source-free consumer of a library that exports a function writing through a `MutableSpan` parameter | same results (package test) |

- `Std.IO.Buffered` may replace its `OwnedArray.Set` compaction with a
  MutableSpan write (optional cleanup).
- None of these cases produces `internal compiler error` or `infrastructure:`
  text (DG1).

## Documents and ledgers to update

`language/arrays.md` (span element writes and the static-extent rule; stated as
accepted design by OWNER-RULINGS-001), `language/borrowing.md` (MutView
methods), `std/foundation-api.md` or the Std.Kernel view documentation owned by
DECL-VIEWS-001 (the MutView method signatures), `status/language-capabilities.json`
with executed evidence.

## Flagship use

None directly.
