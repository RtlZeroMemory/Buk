# VIEW-WRITE-001: writing a scalar through `MutView` and `MutableSpan` elements, and reading `Span` elements

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics) |
| Depends on | none across lanes. The MutView methods belong to the permanent `MutView[T]` identity (its declaration block in `std/foundation-api.md`); DECL-VIEWS-001 (lane G) later moves the `MutableSpan[T]` declaration into Std.Kernel and carries the span index write with it |
| Unblocks | span algorithms that write (copy, fill, reverse, sort) over concrete element types (generic ones wait for GENERIC-PANIC-EDGE-001, MS-VW1); byte buffers and cursors (BYTES-001); compaction in `Std.IO.Buffered` |
| Decisions | OD2 (owner ruling, 2026-09-25, amendment 2: the write spelling and its ownership and bounds rules), OD2a ratified as (B) with OD2b (exclusive referent authority of directly held write tokens; span element writes need no Change; mutable-subview methods reconciled), MS-VW1 (generic write narrowing, 2026-09-26), SX1 (owner ruling, 2026-09-26: read indexing of `Span[T]`), OG1, P1 |
| Profile | stdlib-core |
| Status | landed (code on origin/main via PR66; it has no authentic S3 receipt of its own, which BORROW-BASELINE-001 T1.9 records against the later receipts whose trees contained it) |

Umbrella: [MEMORY-SAFETY-003](MEMORY-SAFETY-003.md) (member 1); lands only as part of it.

Dropped from [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) after its second review round
(decision MS3): the implementation was removed from that landing, and this spec
is queued again in lane C. The findings below were open when it was dropped;
the next implementation must close them and pass the acceptance table.

## Open findings from MEMORY-SAFETY-001 round 2

- **P1, wrong code (loans r2 F1b).** Writes through a local exclusive view of
  a parameter place were missing from the callee's access summary, so a
  caller's live loan survived the call (exit 30 where the loan should reject):
  `let alias = buffer.Bytes.AsMutableSpan(); alias[0] = 30;`, the temporary
  form `buffer.Bytes.AsMutableSpan()[0] = 30;`, `GetMutChecked(0)` then
  `Set`, and the `change self` variants. Creating an exclusive view from a
  parameter place must be summarized as `AccessChange` (the complete
  access-summary repair is MEMORY-SAFETY-002 scope) before these routes open.
- **P2, internal error (ownership r2 N1).** A token held in a tuple of an
  owned `var` (`var pair = (slot, 7); pair.0.Set(42);`, and the span-write
  form) reached MIR056; `MirFacts.lendsHeldWriteToken` accepts only struct
  owners.
- **P2, internal error (ownership r2 N2).** Copy-bound generic `Get`, `Set` and
  span writes (`requires T: Copy`) reached HIR054 or MIR057: the binder reads
  GC4 bounds, HIR054 and MIR `retirable` did not.
- **P3 (ownership r2 N3).** `Set`/`Replace` used the syntactic mutable-root rule
  while index writes accepted a token-typed receiver, so
  `holder.Slot.Set(42)` through `MutView[Holder]` was rejected while
  `holder.Span[0] = 42` ran. One authority rule for both.
- **P3 (ownership r2 N5).** Missing runs: a write token in a union case
  payload, an `Option[MutView]` field, a nested view struct, a positive
  source-free field write, and a forged-MIR test for the MIR057 retire rule.
- **P2, internal error (loans r2 F3).** With element writes available, a use
  after a moved `MutableSpan` reaches MIR032 instead of a binder diagnostic
  (the pre-existing binder half is VIEW-TOKEN-EDGE-001, MEMORY-SAFETY-003).

What stayed on main from the dropped work: OD2b Look lending of directly held
write tokens with Look receivers for `GetMutChecked` and `SplitAtMut` (items 7
and 11), the shared-downgrade rule, the `ExclusiveBorrow` Look-token
validation, and the backend's declared-type rule for token-typed fields
(`LlvmValues.lendsField`).

Current reconciliation: [7 October 2026 member manifest](../assessments/memory-safety-003/manifest.md). Historical tables below retain their dated results; the manifest records the executed candidate outcomes and exact scope.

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

func Fill(bytes: MutableSpan[u8], value: u8)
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
    Fill(span, 14);
    return i32.From(bytes[0]) + i32.From(bytes[1]) + i32.From(bytes[2]);
}
```

Today no spelling can write the element. Under the decided design below,
`Store` becomes `slot.Set(value)` with `slot` a Look parameter (OD2a (B)), and
`Fill` may write `bytes[index] = value` directly through its Look-held token
(OD2b); both versions of the program must exit 42. `Fill` takes the token by
Look: writing elements does not modify the span descriptor. `slot = value` stays a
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
  Panics. The write needs only a directly held span token, passed or bound by
  Look (OD2b): modifying an element does not modify the span descriptor, so no
  `var` binding or `change` parameter is required for the write itself. A
  token reached only through shared access to a containing value cannot write.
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
- **Unproven generic payloads (MS-VW1, decided under the owner's delegation on
  26 September 2026).** Concrete types keep the full obligation rule: `Set`
  and `span[index] = value` retire the old value only when its type is proven
  free of required cleanup, including `u8` and plain structs. In a generic
  body with an unproven `T`, both writes are rejected at the write with a
  located user diagnostic: the old value's cleanup cannot be proven for `T`,
  and the diagnostic suggests `Replace(take value)`. `Replace` returns the old
  `T` for the caller to dispose. This rejection is the decided sound behavior.
  The generic cleanup model and any possible restriction for discarding `T`
  belong to `GENERIC-PANIC-EDGE-001`, which also owns generic `Set` and span
  index writes as acceptance items. This slice adds no safe-to-retire bound.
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
- **Receiver and authority rule (OD2a ratified as (B), amended by OD2b).**
  - A directly held `MutView[T]` or `MutableSpan[T]` token passed by Look,
    receiver included, lends exclusive authority over its referent for the
    call. `Set`, `Replace` and span element writes take the token by Look.
  - Look passing never permits replacing or consuming the caller's token:
    replacing the token is assignment/Change of the token, consuming it is Take.
  - A token reached through shared access to a containing value is a shared
    downgrade. It cannot regain write authority through forwarding, aliases,
    generic instantiation, callables or a `.bki` boundary.
  - Conflicts are tracked by overlapping backing, never by variable spelling:
    two spellings of one backing conflict, and disjoint exclusive views (for
    example the two halves of `SplitAtMut`, or elements obtained through
    `GetDisjointMut`) remain usable together.
  - The reborrow's lifetime is preserved through returned views and through
    suspension: a view derived through a Look-lent token keeps the exclusive
    loan live while it is used, including across `await`.
  - Mutable-subview methods follow the same distinction: `GetMutChecked`,
    `SplitAtMut` and sub-span methods on a `MutableSpan` address the referent,
    so they take the token by Look and return exclusive subviews of its
    backing; operations that replace or consume the descriptor keep Change or
    Take.
  - `language/types.md` ("Look access gives at most a shared downgrade") and
    `language/borrowing.md` are reconciled to this one rule, on which the
    admitted field write through a Look MutView parameter already relies.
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
- **Span element reads (SX1, owner ruling of 26 September 2026).**
  `span[index]` on a `Span[T]` is the same checked element place with
  read-only authority: a Copy element is copied out, and a non-Copy element is
  observed in place (member access, Look passing) and cannot be moved out. The
  index is checked against the span's count, and an out-of-range index Panics.
  The same read works on a `MutableSpan[T]`. Today both reads are SEM079
  ("bracket suffix is neither a generic application nor an index"). Reads use
  the one element-place projection that fixed arrays and span writes use; this
  item adds no second index route.
- **Read-only views stay read-only.** `Span[T]` and `View[T]` admit no element
  or payload write, no `Set` and no `Replace`. A write to `span[index]` on a
  `Span[T]` is rejected at the write with a located diagnostic naming
  `MutableSpan[T]`.

## Scope

- Specify the rules above in every semantic owner (`language/types.md`,
  `language/borrowing.md`, `language/ownership.md`, `language/arrays.md`,
  `language/callables.md`, `std/foundation-api.md`) and implement them in the
  shared compiler mechanisms: the argument-passing owner (Look passing of a
  directly held write token lends exclusive referent authority), the borrow
  solver (conflicts by overlapping backing; reborrow lifetime through returned
  views and suspension; disjoint exclusive views), place checking of index
  assignment on `MutableSpan`, the MutView methods, single evaluation of
  compound destinations, and the projected view contracts so a source-free
  consumer gets identical authority. This is implementation, not only a
  documentation change (OD2b).
- Bounds follow fixed-array indexing, qualified by the static-extent rule.
- Changing `GetMutChecked`, `SplitAtMut` and sub-span receivers to Look changes
  the relation contracts that earlier items rely on (SPLIT-RELATION-001, item 7,
  lands first; SEQUENCED-LEND-001 and CALLABLE-BORROW-CONTRACT-001 use
  `change self` span shapes). Those shapes stay legal; this item migrates
  first-party `lib/`, `dogfood/` and `tests/` uses and the earlier items'
  contract tests to the reconciled receivers in the same candidate (SB7).

## Acceptance

| Case | Expected |
| --- | --- |
| The regression with `slot.Set(value)` | exits 42 (corpus `run`, native) |
| `Fill` written with `bytes[index] = value`, `bytes` a Look parameter | exits 42 |
| `span[index] = value` where `span` is a `let` binding of a directly held token | exits 42 (no `var`/`change` needed) |
| Replacing or consuming the caller's token inside a callee that received it by Look (`slot = other;`, passing it as `take`) | rejected |
| Write through a token reached via a Look parameter's field (`holder.Slot.Set(v)` with `holder` Look), directly, through an alias, a generic `T` instantiated with the holder, a callable, and a library consumed through `.bki` | rejected on every route |
| Forwarding a shared-downgraded token: `holder.Slot` (or `holder.Span`) of a Look `holder` passed by Look to a helper that calls `Set` or writes `span[i]` | rejected at the helper call; the downgrade is not upgraded by forwarding |
| A library function taking a Look `MutView[u8]` (calls `Set`) and a Look `MutableSpan[u8]` (writes `span[i]`), called by a source-free consumer | exits 42; the projected contract carries the lend exactly (native execution) |
| A mutable-subview or descriptor operation that replaces or consumes the token (reassigning a `MutableSpan` binding to a subspan of itself, passing it as `take`) through a Look-held token | rejected: Look lends referent authority only; descriptor replacement keeps Change, consumption keeps Take |
| Two spellings of one backing (two bindings of one span, or two overlapping subviews) used for a write and a read in one region | SEM202 (conflict by backing, not by name) |
| Both halves of `SplitAtMut` (and elements from `GetDisjointMut`) written in the same region | admitted; exits 42 |
| A view returned from a method called through a Look-lent token, used after later statements, and across `await` in a suspending function | the loan stays live; a conflicting write while it is live is SEM202 |
| `GetMutChecked`/`SplitAtMut` called on a Look-held `MutableSpan` | admitted; returns exclusive subviews |
| `span[index] += 2` on a `MutableSpan[u8]` | writes the element; exits 42 |
| `span[Next()] += 1` where `Next` counts its calls | `Next` runs once; the element changes once |
| `TakeSpan(change buffer)[0] += 1` where `TakeSpan` counts its calls | `TakeSpan` runs once; the element changes once |
| `slot.Get()` on `MutView[u8]` | returns the payload |
| `Get()` on a `MutView` of a non-Copy payload | rejected (no such member), user diagnostic |
| `Set` on a `MutView` of an obligation-free non-Copy payload (for example an owned buffer) | old value's storage reclaimed once; no leak, no double reclamation (native run with an observable count) |
| `Set` on a `MutView` of a `@must_drop` payload | rejected, and the diagnostic names `Replace` |
| `Set` or `Replace` on a MutView reached only through Look access to a containing value (a `MutView` field of a Look parameter) | rejected: a shared downgrade cannot write |
| `Set` or `Replace` while a view derived from the same MutView's payload is live (`let items = slot.Items.AsSpan(); slot.Set(fresh); Use(items);`) | SEM202 |
| One call passes the same token twice (`Both(slot, slot)` by Look, and a Look/Change pair) where the callee writes through one and reads a payload view of the other | rejected (SEM125 or SEM202) |
| `Set` after the last use of every view of the old payload, with an owned payload that counts reclamations | native run: exactly one reclamation, never while a view is live |
| `Set` on `MutView[T]` or `span[index] = value` on `MutableSpan[T]` in a generic body whose `T` is unproven | rejected at the write with a located user diagnostic saying old-value cleanup cannot be proven for `T` and suggesting `Replace(take value)` |
| `Get` on `MutView[T]` in a generic body without `T: Copy` proven | rejected |
| A generic function using `Replace` through a `MutView[T]` (including one obtained from `MutableSpan[T]`), exported by a library and instantiated by a source-free consumer | the old `T` is returned and disposed of exactly once; same results from source and source-free with native execution |
| `Replace` on a `MutView` of a `@must_drop` payload | returns the old owner; the caller must dispose it (ignoring it is the ordinary unhandled-obligation diagnostic); native run shows exactly one cleanup of each value |
| `span[index] = value` on a `MutableSpan` of a `@must_drop` element type | rejected with the replacement diagnostic |
| `values[index]` read on a `Span[i64]` parameter, in a loop that finds the largest element | exits 42 |
| `values[index]` read on a `Span[T]` in a generic body with `requires T: Copy` | exits 42 (needs COPY-BOUND-VIEW-READ-001's proven-Copy fact if that slice has not landed first) |
| A member read and a Look pass of `values[index]` on a `Span` of a non-Copy struct | exits 42 |
| `take values[index]` on a `Span` of a non-Copy element | rejected: the element cannot be moved out (the fixed-array rule) |
| `values[index]` read on a `MutableSpan[u8]` | exits 42 |
| Out-of-range read on a `Span`, with a runtime or a constant index | Panics at run time |
| `values[0] = 1`, `values[0] += 1` and `change values[0]` where `values: Span[u8]` | rejected at the write with a diagnostic naming `MutableSpan[u8]` (corpus `fail`) |
| A library function reading `values[index]` from a `Span` parameter, called by a source-free consumer | same result as from source (native execution) |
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

`language/arrays.md` (span element writes, no Change requirement, the
static-extent rule, and the read-only `span[index]` place on `Span[T]`, SX1), `language/borrowing.md` and `language/types.md` (the OD2b
authority rule, replacing "Look access gives at most a shared downgrade" with
the directly-held/containing-value distinction), `language/ownership.md`
(Look passing of a write token never replaces or consumes it),
`language/callables.md` (callables cannot restore write authority to a shared
downgrade), `std/foundation-api.md` (the MutView declaration block: `Get`,
`Set`, `Replace`; the MutableSpan subview receivers),
`status/compiler-primitives.json` only if a primitive proves irreducible,
`status/language-capabilities.json` with executed evidence.

## Flagship use

None directly.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): `slot.Set(v)` is SEM039, `span[i] = v` through a Look or `let` token is SEM202 "indexed mutation requires mutable backing", `values[i]` on a `Span` is SEM079 and `slot.Get()` is SEM105 (probes vw01 to vw05); a field write through a Look `MutView` runs (vw06). Backlog FR-17 and DOC-10. See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
