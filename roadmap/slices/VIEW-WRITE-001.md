# VIEW-WRITE-001: writing a scalar through `MutView` and `MutableSpan` elements

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics) |
| Depends on | none across lanes. The MutView methods belong to the permanent `MutView[T]` identity (its declaration block in `std/foundation-api.md`); DECL-VIEWS-001 (lane G) later moves the `MutableSpan[T]` declaration into Std.Kernel and carries the span index write with it |
| Unblocks | span algorithms that write (copy, fill, reverse, sort); byte buffers and cursors (BYTES-001); compaction in `Std.IO.Buffered` |
| Decisions | OD2 (owner ruling, 2026-09-25, amendment 2: the write spelling and its ownership and bounds rules), OD2a (proposed: receiver mode of `Set`/`Replace`; gates implementation until the owner ratifies it), OG1, P1 |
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
`Store` becomes `slot.Set(value)`, with `slot` held in the mode the receiver
gate below decides (a Look parameter under option (B), a `change` parameter
under option (A)), and `Fill` may write `bytes[index] = value` directly; both
versions of the program must exit 42. `slot = value` stays a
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
- **MutView methods.** They are members of the permanent `MutView[T]`
  identity (`status/compiler-primitives.json` lists View and MutView as
  permanent substrate), declared in its block of `std/foundation-api.md`.
  - `Get(): T` exists only when `T` is Copy. It returns a copy of the payload
    and never copies a non-Copy payload; a non-Copy payload is observed through
    field projection or a `View`.
  - `Set(take value: T)` is admitted only when the old payload carries no
    semantic obligation: the old value is retired and its storage is reclaimed
    (StorageReclaim) at the write.
  - `Replace(take value: T): T` stores `value` and returns the old owner to the
    caller, for any `T`. It is the route for obligation-bearing payloads.
  A write needs the token's exclusive authority; a shared downgrade of the
  token has no `Set` or `Replace`.
- **Design gate: the receiver mode of `Set` and `Replace` (decision OD2a,
  proposed).** The owner's ruling fixes what the methods do, not how the
  token is held. The canonical documents disagree today: `borrowing.md` says
  passing a write token "creates an exclusive reborrow", `types.md` says
  "Look access gives at most a shared downgrade", and the implemented field
  write through a Look MutView parameter
  (`func Write(item: MutView[Cell]) { item.Value = 20; }`) relies on the first
  reading. Options:
  - **(A) `change self`.** Matches `types.md`, `MutableSpan.GetMutChecked(change
    self)` and the span write's Change requirement. The field write through a
    Look MutView parameter becomes a defect this slice closes, and its tests
    migrate to a `change` parameter (SB7); the slice states whether a pattern
    binding of the token can be passed as `change`.
  - **(B) Look receiver (`self`), recommended.** Passing a `MutView` or
    `MutableSpan` token by Look, receiver included, is an exclusive reborrow
    for the call; only a token reached through Look access to a containing
    value is a shared downgrade. `types.md` and `borrowing.md` are reconciled
    to that one rule, on which the admitted field write already follows. The
    span index write keeps its Change requirement, because it writes into the
    span's element region like a fixed-array place, whose owner must be
    mutable, while the MutView methods write the one payload the token
    addresses, as its field write does.
  Either option fixes public semantics, so OD2a waits for the owner's
  ratification before this item is implemented; the conflict rows below hold
  under both.
  The methods reuse the existing authenticated place write that field writes
  through a MutView already use; they add no new compiler primitive. If the
  implementation finds that a primitive is irreducible, it needs an entry in
  `status/compiler-primitives.json` with its semantic reason and verification
  evidence before it lands (AGENTS.md), never a special-case intrinsic (OG1).
- **Bounds diagnostics.** A constant out-of-range index is a compile-time
  diagnostic only where the relevant extent is fixed by the type (a fixed
  array's `N`). A `MutableSpan`'s count is a runtime value, so an out-of-range
  index into a span, constant or not, Panics at run time. Acceptance never
  depends on what an optimizer proves.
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
| `TakeSpan(change buffer)[0] += 1` where `TakeSpan` counts its calls | `TakeSpan` runs once; the element changes once |
| `slot.Get()` on `MutView[u8]` | returns the payload |
| `Get()` on a `MutView` of a non-Copy payload | rejected (no such member), user diagnostic |
| `Set` on a `MutView` of an obligation-free non-Copy payload (for example an owned buffer) | old value's storage reclaimed once; no leak, no double reclamation (native run with an observable count) |
| `Set` on a `MutView` of a `@must_drop` payload | rejected, and the diagnostic names `Replace` |
| `Set` or `Replace` on a MutView reached only through Look access to a containing value (a `MutView` field of a Look parameter) | rejected: a shared downgrade cannot write |
| `Set` or `Replace` while a view derived from the same MutView's payload is live (`let items = slot.Items.AsSpan(); slot.Set(fresh); Use(items);`) | SEM202 |
| One call passes the same token twice (`Both(slot, slot)`, in the modes OD2a decides, and a Look/Change pair) where the callee writes through one and reads a payload view of the other | rejected (SEM125 or SEM202) |
| `Set` after the last use of every view of the old payload, with an owned payload that counts reclamations | native run: exactly one reclamation, never while a view is live |
| `Set` on `MutView[T]` in a generic body whose `T` is not proven obligation-free | rejected at the call, naming the obligation requirement |
| `Get` on `MutView[T]` in a generic body without `T: Copy` proven | rejected |
| A generic function writing through `MutableSpan[T]` and `MutView[T]` (with the bounds above) exported by a library and instantiated by a source-free consumer | same results as from source, native execution |
| `Replace` on a `MutView` of a `@must_drop` payload | returns the old owner; the caller must dispose it (ignoring it is the ordinary unhandled-obligation diagnostic); native run shows exactly one cleanup of each value |
| `span[index] = value` on a `MutableSpan` of a `@must_drop` element type | rejected with the replacement diagnostic |
| Write through `Span[u8]`, `View[u8]`, or `Set`/`Replace` on a `View` | rejected (corpus `fail`) |
| Constant out-of-range index into a fixed array (`bytes[3] = 1` on `[u8; 3]`) | compile-time diagnostic |
| Constant index into a `MutableSpan`, out of range at run time (even where an optimizer could know the count) | builds; Panics at run time |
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
methods), `std/foundation-api.md` (the MutView declaration block: `Get`, `Set`,
`Replace`), `language/types.md` and `language/borrowing.md` (the receiver rule
OD2a settles), `status/compiler-primitives.json` only if a primitive proves
irreducible, `status/language-capabilities.json` with executed evidence.

## Flagship use

None directly.
