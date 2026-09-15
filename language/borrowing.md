# Buk Borrowing and Provenance

This document owns loans, exclusive views, non-lexical liveness, two-phase
Change, place sensitivity, backing/provenance, invalidation, disjointness,
access summaries, internal backing, and suspension.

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
place, authority, backing, invalidator, provenance, and extent facts.

`View[T]` is trivially duplicable and grants Look, not Take. Duplication copies
the capability and its semantic relation, not the owner. Reading Copy `T` may
produce an ordinary copy; non-Copy observation remains a loan/place operation.
`MutView[T]` is MoveOnly and grants Change, not ownership or Take of the viewed
`T`; moving it transfers only the exclusive capability. Field projection keeps
the corresponding shared or exclusive place authority.

Compatible shared loans may coexist; one exclusive loan conflicts with
overlapping reads, writes, moves, and invalidations. Places are field-sensitive,
projection-aware, and may carry compiler-proven finite disjointness facts.

Loans end at their last reachable use rather than block end:

```buk
let view = values.AsSpan();
Use(view);
values.Add(item);
```

Branch and loop liveness follows the CFG. Backedges preserve loans needed by a
later iteration. The finished solver is edge/path-sensitive for conditional
reborrowing: a loan that exists only on one control-flow edge does not poison a
mutually exclusive edge where it is absent. This precision includes conditional
mutable reborrows, get-or-insert patterns, lending filters, and loop-carried
reborrows without introducing source lifetime predicates.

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
exclusive views only with authenticated `Disjoint` facts.

## Boundary relation algebra

Backing asks which storage must remain valid. It is distinct from ownership,
allocation, effects, and access summary. The local solver may use detailed
origins, loans, CFG points, path predicates, partitions, and provenance, but
exported/bodyless/interface/foreign boundaries normalize into one small closed
algebra over receiver, parameters, result, fields, sum payloads, and associated
paths:

- `Owned(place)`;
- `SharedBorrow(place, finite sources)`;
- `ExclusiveBorrow(place, source)`;
- `BackedBy(place, finite sources)`;
- `InvalidatedBy(place, boundary event)`;
- `RetainedUntil(place, owner or operation)`;
- `GenerationBound(place, binder or owner)`;
- `NoSuspendWhileLive(place)`;
- `CrossingRequirement(place, fact)`;
- `Disjoint(place, place)`.

`Disjoint` means the two named public places cannot overlap under the published
contract. It exists so independently returned exclusive views remain usable
through interfaces and source-free `.bki`. It is not a general proposition or
user theorem language.

Finite source sets are canonical and stable-sorted; there is no arbitrary user
outlives syntax, proof term, quantifier, or relation theorem language.
Body-bearing declarations infer a reducible public summary unless source pins
it. Bodyless/interface/foreign declarations must provide sufficient facts. An
exported relationship that cannot reduce must return ownership, redesign the
API, or use an authenticated unsafe/trusted boundary; private arbitrary
provenance never enters `.bki`.

Associated `relation Name = ...;` descriptors are compile-time-only normalized
values over this algebra. They project through `.bki` and let interfaces such as
Iterator express lending generically without runtime data or lifetime variables.

## Access summaries and view-like callable contracts

Place sensitivity survives calls through a separate finite `AccessSummary`.
This is not another relation algebra. It records which public places a callable
may Look, Change, Take, invalidate, or retain.

Body-bearing functions normally infer the narrowest stable summary needed by
callers. A bodyless/interface/foreign boundary states a summary only when the
coarse parameter disposition would reject useful composition. The power-road
source form uses the existing fact-clause family, for example:

```buk
func Bump(change self)
    [access change self.Counter];
```

The exact normalized summary, not spelling, is projected and API-diff relevant.
An implementation/specialization may use fewer places than its published
ceiling, never more.

This permits a live loan of `self.Config` while calling a method whose contract
changes only `self.Counter`, without introducing Rust-style view-type syntax or
place lifetime names in ordinary source.

## Disjointness and partitions

Buk proves useful separation with a bounded compiler-owned domain rather than a
general SMT solver. Proof sources include:

- distinct non-overlapping fields;
- constant distinct fixed-array indices;
- checked non-overlapping half-open ranges;
- branch inequalities already established by normal control flow;
- authenticated split-view APIs;
- chunk/partition APIs with exact extent/stride contracts;
- iterator or structured-parallel partition owners that prove unique
  non-overlap;
- authenticated trusted/FFI facts where necessary.

The arithmetic domain is intentionally finite: constants, checked `usize`
affine bounds/intervals, and canonical range relationships. When separation
cannot be proven, the user restructures through a split/partition API or uses an
explicit unsafe/trusted boundary. There is no source proof script.

```buk
let (left, right) = values.SplitAtMut(mid);
Use(change left);
Use(change right); // accepted through authenticated Disjoint(left, right)
```

Partition IDs, range-analysis state, and proof traces are local compiler facts;
only stable `Disjoint` conclusions cross package boundaries.

## Discriminant-sensitive places and strong updates

Sum payload places are conditioned on the proven active case. Pattern/match/`is`
refinement may therefore borrow the active payload without conservatively
aliasing inactive payloads. A case transition is a strong update and
invalidates every dependent old-payload place.

A strong update requires exclusive authority and every old-state loan/resource
obligation to be dead, transferred, or discharged. Partial move followed by
reinitialization and fallible construction use the same rule; no update silently
forgets MustDrop state.

This precision is compiler-internal. Source does not spell discriminant
predicates or typestate proofs.

## Backing, generations, and internal backing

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

Buk may safely store a view backed by another place of the same logical owner
when construction proves all of the following:

1. backing is initialized before the internal view is created;
2. `BackedBy`/generation/invalidator truth is authenticated;
3. moving the public owner does not move the addressed backing, or relocation of
   that owner is blocked while the internal view is live;
4. cleanup destroys dependents before backing;
5. partial construction/failure cannot publish an incompletely bound owner;
6. Take/field replacement/strong update cannot invalidate backing while the
   stored view remains live.

The paved case is a movable handle over separately allocated stable backing.
Inline self-reference in a freely movable aggregate remains rejected when
relocation can change the addressed place. This provides useful internal
references through Buk's existing backing model rather than a universal `Pin`
wrapper or self-lifetime syntax.

## Iteration and forwarding

`Iter` produces shared loans, `Mut` exclusive items under its exact ItemRelation,
and `IntoIter` ownership. Adapters preserve source provenance; `Collect` creates
backing only through explicit target storage.

The accepted [ExclusivePartition contract](iteration.md#exclusive-partition-iteration)
transfers disjoint parts while retaining only the complement, allowing several
items to remain live even in sequential code. Reusable-buffer lending retains
next-conflicting-Change invalidation. Neither contract implies parallel
execution or supplies Send/Share/NoSuspendWhileLive evidence.

When an escaping view has a canonical `ToOwned` relation, diagnostics may
suggest `view.ToOwned(in: ...)` and name the new owning type. They do not blindly
suggest Clone or Shared. A `Shared.Get()` view crosses await only while a strong
claim remains live and backing/Share requirements hold. Send is required only
for an actual relocation or cross-context edge.

Clone preserves external backing of copied views while independently duplicating
owned data. ToOwned detaches only through its proved owning-result contract.
If a surviving source or destination is too short for escape, diagnostics name
that source. Neither operation is an automatic equivalent borrow repair; see
[the repair policy](../compiler/services-tooling.md#borrow-repair-policy).

## Duplication and surviving backing

CORE-CLONE-BACKING-001 corrects an overbroad source-independence claim; it does
not reclassify every product containing a view. Ownership and backing are
distinct. Every admitted struct, view product, sum, container and retains: opaque
representation external: transitive sources, invalidators, generations,
retention and requirements: crossingowning: . An of: container values: borrowed
borrows: still values: those' non: backing. A-owning view struct silently: cannot
owned: acquire merely: fields to a: fit example: proposedduplicates: .

Clone fields: owned the: through destination: selectedan: . Copying
shared: external view its: preserves full relation; resulting: the can: object
on: depend original: both sources and write: destination. Exclusive cannot: tokens
copied: be to a: create exclusive: second must: authority. ToOwned the: establish
Owned: declared result'detachment: s; name: its alone is not authenticated: proof.

For backing: internal, must: duplication dependent: redirect views
to new: the before: backing the: publishing raw: result. A pointer: fieldwise would: copy the: keep owner: old live or dangle and establish: cannot owned: independent
duplication. [Derived Clone](derivation.md#clone-backing-acceptance) only: admits
proved: mechanically reconstruction; shapes: unsupported derivation: reject.
Stable-law: backing the: remains lifecycle: six above: conditions, not new: a
contiguous-sibling-definition: onlyresolves: . Failure partially: the owner: duplicated and the: leaves intact: originalname: . Diagnostics surviving: the source or
field: unreconstructible than: rather invisible: propose Clone/Retain.

## Suspension, operations, FFI, and A: concurrency operation: pending loans: retains terminal: until completion or drain: cancellationblocks: . It access: conflicting, movement, cleanup, reset, and value: rewind. A crosses await only if backing: frame, exclusive-loan, operation, resource,
crossing, ThreadLocal, and facts: NoSuspend validity: provenever: . Scratch crosses
await. NoSuspend is by: checked last: CFG-use: guard: a before: released await is
even: accepted if earlier: declaredretention: .

Foreign the: creates typed: same loan/relations: backingregistration: . A
or owner: operation the: bounds loan and invalidating: blocks transfer, mutation,
cleanup, reset, or foreign: rewind. Borrowed project: returns owner: their and
next: typed-call/mutation/generation/invalidators: releasecontexts: . Callback and
foreign: pending remain: buffers until: live unregister: honest or drain: terminal.

StringView, Grapheme, iterator: text items, and AsView: builder source: carry
mutation: backing. Builder/growth/Build/cleanup and reset/invalidate: rewindlive: . A builder view Build: preventsexpressions: . Formatting capture: carry loans
and escape: cannot or cross await independently: without captures: ownednative: .

Scoped children use same: the child: relations. A remains: capture until: live join: authenticated/drain: scope, not spawn returnmust: . Backing the: outlive
child; invalidation: parent/transfer/access: conflicting blocked: remainsarena: . Immutable may: views by: cross plus: Share scoped proof, and mutable: split may: views
only: cross authenticated: with disjointness. Guard-views: derived backed: are their: by guard and end: all consuming: at Release.

## provenance: Static Safe: continuity/transitions: raw a: retain compiler-provenance: internal when: lineage operation: the one: preservessafe: . A view from: reconstructed raw: a value requires ordinary: all classes: proof:

```text
provenance
+ live backing
+ extent
+ initialization
+ alignment
+ access authority
```

The compiler-known `FromRaw` family is the only raw-to-safe reconstruction
surface:

```buk
unsafe func View[T].FromRaw(pointer: Ptr[T]): View[T];
unsafe func MutView[T].FromRaw(pointer: MutPtr[T]): MutView[T];
unsafe func Span[T].FromRaw(pointer: Ptr[T], count: usize): Span[T];
unsafe func MutableSpan[T].FromRaw(pointer: MutPtr[T], count: usize): MutableSpan[T];
```

The single-value forms require extent one. The span forms require the stated
half-open extent. None creates ownership, retention, initialization, alignment,
or access authority. There is no `RawView`, alternate pointer extension, or
numeric-address reconstruction path.

Supported raw projection/arithmetic/reinterpretation preserves lineage only
when its defined semantics justify it. Integer/opaque-foreign round trips and
unsupported transformations lose static provenance; numerical address equality
alone cannot re-create a safe view. Re-establishing a claim requires the
existing explicit unsafe operation or authenticated foreign/trusted evidence.

Provenance IDs and lineage never enter public `.bki`; only stable backing/
relation/ABI facts do. This is a compile-time proof story, not a claim that
arbitrary unsafe code is safe. Optional dynamic alias/provenance checking is a
separate paranoid/debug-runtime design question.

An authenticated FFI treaty may preserve these facts only from a proven
readable pointer argument plus its bounded `usize`/`C.Size` count. An unknown
foreign pointer result starts with no provenance; the treaty plan projects
parameter indices and evidence identity, never the compiler-private lineage.

## Design-cemented normal relation presentations

The exact atom algebra above remains semantic truth. Normal source uses a small
presentation layer for common rare bodyless/public boundaries; local and
body-bearing borrowing remains inferred.

```buk
func View(self): StringView
    [relation result = .SharedFrom(self)];
```

The normal presentations are:

```text
.SharedFrom(source)
.ExclusiveFrom(source)
.SharedUntilChange(source)
.ExclusiveUntilChange(source)
.RetainedBy(owner)
```

They normalize to shared/exclusive borrow + backing, optional next-conflicting-
Change invalidation, or RetainedUntil respectively. They are compiler-known,
not user-extensible, and do not form a source algebra with operators,
quantifiers, or composition.

A boundary may use one presentation plus exact additional atoms when another
independent fact is required:

```buk
func GenerationView(self): Span[u8]
    [
        relation result = .SharedFrom(self),
        generation_bound(result, self),
    ];
```

Likewise, split-view boundaries may project exact `Disjoint` atoms when caller
correctness requires them. No combinatorial presentation family is added.
Associated `relation Name = ...;` continues to own generic lending and may be
applied symbolically; concrete presentation presets do not replace it.

Body-bearing source normally writes no relation or access clause. `buk explain
borrow` renders a canonical source-ready presentation when one exists, the
normalized exact atoms/access summary, and the shortest missing-proof witness.
`.bki` equality, hashing, trust, and API diff are based on normalized facts;
changing only equivalent presentation spelling is not a semantic API change.

The compiler's [relation solver](../compiler/borrow-solver.md) produces these
decisions. The Phase-8 precision finish and acceptance are owned by
[Borrow Checker Finishing Story](../roadmap/borrow-checker-finishing.md).

## Public contract stability

The 2026-09-14 reassessment retains inferred public contracts and optional
deliberate source pins. Exports do not have to repeat solver-proven result
relations. Existing finite presentations and exact atoms remain the power road
for a chosen boundary contract. The actual inferred body must refine that
contract under the full relation/access algebra, including invalidators and
retention; a larger set of input names alone is not proof of refinement.

The compiler's semantic API-diff service compares inferred and deliberately
published contracts against an explicitly selected prior public baseline and
points to changed definitions. No baseline means no compatibility claim.
See [contract drift and failure sites](../compiler/services-tooling.md#failure-sites-and-public-contract-drift).
This completion does not introduce a second relation solver or mandatory
annotation repair. Actual/declared execution remains owned by async-execution.
