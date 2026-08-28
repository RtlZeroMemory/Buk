# Buk Borrowing and Provenance

This document owns loans, exclusive views, non-lexical liveness, two-phase
Change, place sensitivity, backing/provenance, invalidation, and suspension.

Buk has no reference-type constructor or public lifetime glyphs. Loans arise from
Look, Change, views, captures, iterators, returned backing, and pending
operations. Long-lived borrowing is represented by explicit view types.

For ordinary sized `T`, compiler-known `View[T]` is a non-owning shared place
capability and `MutView[T]` is its non-owning exclusive counterpart. Each has
one machine-address InternalAbi field hidden from safe source. Neither owns,
retains, allocates, or stores a runtime lifetime, generation, borrow flag, or
owner. Safe views are non-null semantic values and safe source cannot fabricate
their hidden address from integers, bytes, raw addresses, or struct literals.
Only compiler/trusted-Std place operations may construct them from authenticated
place, authority, backing, and invalidator facts.

`View[T]` is trivially duplicable and grants Look, not Take. Duplication copies
the capability and its semantic relation, not the owner. Reading Copy `T` may
produce an ordinary copy; non-Copy observation remains a loan/place operation.
`MutView[T]` is MoveOnly and grants Change, not ownership or Take of the viewed
`T`; moving it transfers only the exclusive capability. Field projection keeps
the corresponding shared or exclusive place authority.

Compatible shared loans may coexist; one exclusive loan conflicts with
overlapping reads, writes, moves, and invalidations. Places are field-sensitive
and projection-aware.

Loans end at their last reachable use rather than block end:

    let view = values.AsSpan();
    Use(view);
    values.Add(item);

Branch and loop liveness follows the CFG. Backedges preserve loans needed by a
later iteration.

Change arguments reserve before later argument evaluation and activate at
successful call entry. Compatible shared reads are allowed during reservation;
moves, writes, invalidation, overlapping reservations, active exclusives, and
escaping borrowed views are rejected. Failure/cancellation before entry never
activates.

Reservation activates at the callee-entry terminator. Invocation completion
kills the active reborrow unless projected return backing carries it onward.

MutableSpan[T] and similar values are MoveOnly write tokens. Passing them
creates an exclusive reborrow; assignment moves them. Look access to a stored
exclusive view yields at most a shared downgrade. APIs may return multiple
exclusive views only with authenticated disjointness facts.

Backing asks which storage must remain valid. It is distinct from ownership,
allocation, and effects. The local solver may use detailed origins, loans, and
CFG points, but exported/bodyless/interface/foreign boundaries normalize into
one small closed algebra over receiver, parameters, result, fields, sum payloads,
and associated paths:

- `Owned(place)`;
- `SharedBorrow(place, finite sources)`;
- `ExclusiveBorrow(place, source)`;
- `BackedBy(place, finite sources)`;
- `InvalidatedBy(place, boundary event)`;
- `RetainedUntil(place, owner or operation)`;
- `GenerationBound(place, binder or owner)`;
- `NoSuspendWhileLive(place)`;
- `CrossingRequirement(place, fact)`.

Finite source sets are canonical and stable-sorted; there is no arbitrary user
theorem language or public outlives syntax. Body-bearing declarations infer a
reducible public summary unless source pins it. Bodyless/interface/foreign
declarations must provide sufficient facts. An exported relationship that
cannot reduce must return ownership, redesign the API, or use an authenticated
unsafe/trusted boundary; private arbitrary provenance never enters `.bki`.

Associated `relation Name = ...;` descriptors are compile-time-only normalized
values over this algebra. They project through `.bki` and let interfaces such as
Iterator express lending generically without runtime data or lifetime variables.

Containers of borrowed values carry both their storage and element/key/value
backing. Growth, reset, rewind, release, owner movement, pool generation reuse,
or pending-operation state may invalidate dependent values.

Backing whose allocation address is independent of movement of its small owner
handle is address-stable until its declared invalidator; examples include Arena,
System, Box, fixed external storage, and any owner whose contract proves that
property. Inline backing embedded in a movable owner is owner-relative: a live
view blocks owner relocation when relocation would change the addressed place.
Stability is derived from layout/backing/invalidators; Buk adds no public
StableAddress annotation and no Pin.

`Iter` produces shared loans, `Mut` one exclusive loan advanced by each
`Next`, and `IntoIter` ownership. Adapters preserve source provenance;
`Collect` creates backing only through explicit target storage.

When an escaping view has a canonical `ToOwned` relation, diagnostics may
suggest `view.ToOwned(in: ...)` and name the new owning type. They do not
blindly suggest Clone or Shared. A `Shared.Get()` view crosses await only while
a strong claim remains live and backing/Share requirements hold. Send is
required only for an actual relocation or cross-context edge.

Clone and ToOwned remove source backing but introduce destination backing. If
that destination is too short for an escape, diagnostics name it and require a
longer-lived explicit destination.

A pending operation retains loans until terminal completion or cancellation
drain. It blocks conflicting access, movement, cleanup, reset, and rewind.
A value crosses await only if frame backing, exclusive-loan, operation,
resource, crossing, ThreadLocal, and NoSuspend facts prove validity. Scratch
never crosses await. NoSuspend is checked by CFG last-use: a guard released
before await is accepted even if declared earlier.

The compiler's [relation solver](../compiler/borrow-solver.md) produces these
decisions and source-linked witnesses.

Foreign retention creates the same typed loan/backing relations. A registration
or operation owner bounds the loan and blocks invalidating transfer, mutation,
cleanup, reset, or rewind. Borrowed foreign returns project their owner and
typed next-call/mutation/generation/release invalidators. Callback contexts and
pending foreign buffers remain live until honest unregister or terminal drain.

StringView, Grapheme, text iterator items, and builder AsView carry source
backing. Builder mutation/growth/Build/cleanup and reset/rewind invalidate.
A live builder view prevents Build. Formatting expressions carry capture loans
and cannot escape or cross await without independently owned captures.

Scoped native children use the same relations. A child capture remains live
until authenticated join/scope drain, not spawn return. Backing must outlive the
child; parent invalidation/transfer/conflicting access remains blocked. Immutable
arena views may cross by Share plus scoped proof, and split mutable views may
cross only with authenticated disjointness. Guard-derived views are backed by
their guard and all end at consuming Release.

## Design-cemented normal relation presentations

The exact atom algebra above remains the only semantic truth. The post-Phase-5
source migration adds a small presentation layer for common rare bodyless/public
boundaries; local and body-bearing borrowing remains inferred.

Final normal source may state:

```buk
func View(self): StringView
    [relation result = .SharedFrom(self)];
```

The initial presentations are:

```text
.SharedFrom(source)
.ExclusiveFrom(source)
.SharedUntilChange(source)
.ExclusiveUntilChange(source)
.RetainedBy(owner)
```

They normalize to shared/exclusive borrow + backing, optional next-conflicting-
Change invalidation, or RetainedUntil respectively. They are compiler-known,
not user-extensible, and do not form a source algebra with `+`, `-`, quantifiers,
or composition operators.

A boundary may use one presentation plus exact additional atoms when the common
loan shape needs another independent fact:

```buk
func GenerationView(self): Span[u8]
    [
        relation result = .SharedFrom(self),
        generation_bound(result, self),
    ];
```

This avoids a combinatorial preset family such as SharedGenerationUntilChange.
When no presentation fits, the existing exact finite atom list remains the power
road. Associated `relation Name = ...;` continues to own generic lending and may
be applied symbolically; concrete presentation presets do not replace it.

Body-bearing source normally writes no relation clause. `buk explain borrow`
should render both a canonical source-ready presentation when one exists and the
normalized exact atoms/witness. `.bki` equality, hashing, trust, and API diff are
based on normalized facts; changing only equivalent presentation spelling is
not a semantic API change.

These presentations are implemented by the mandatory Phase-5R gate. Until that
migration lands, the current compiler's exact fact spelling remains executable
evidence; Phase 6+ must use the final presentation model after the gate.
