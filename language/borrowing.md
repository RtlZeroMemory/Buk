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

Assigning to a `MutView[T]` binding moves the token; it never writes through
it. Writes through a `MutView[T]` use its methods and need the token's
exclusive authority; a shared downgrade of the token has no write. `Get()`
exists only for a Copy `T` and returns a copy, so it never copies a non-Copy
payload.
`Set(take value)` retires the old payload, whose storage StorageReclaim
reclaims, and is admitted only when that payload carries no semantic
obligation. `Replace(take value): T` stores the new value and returns the old
owner, and is the route for a payload that may carry an obligation. `View[T]`
has no write.

Compatible shared loans may coexist; one exclusive loan conflicts with
overlapping reads, writes, moves, and invalidations. Places are field-sensitive,
projection-aware, and may carry compiler-proven finite disjointness facts.

Loans end at their last reachable use rather than block end:

```buk
let view = values.AsSpan();
Use(view);
values.Add(item);
```

Branch and loop liveness is edge-sensitive point may-liveness: loan facts
propagate over reachable CFG edges until their kills, and backedges preserve
loans needed by a later iteration. Incoming facts at joins are conservative;
the solver does not generally correlate branch predicates or loan presence
across paths. A loan whose last reachable use ends before a later operation
need not stay live merely until block end. The named conditional-reborrow and
get-or-insert fixtures establish their own shapes, rather than general path
correlation. The [executed scope](../roadmap/assessments/borrow-baseline-integration-001/truth-reconciliation.md#point-liveness-and-c28)
retains their outcomes and the loop-carried probe's earlier SEM123 limitation.

Change arguments reserve before later argument evaluation and activate at
successful call entry. Compatible shared reads are allowed during reservation;
moves, writes, invalidation, overlapping reservations, active exclusives, and
escaping borrowed views are rejected. Failure/cancellation before entry never
activates.

Reservation activates at the callee-entry terminator. Invocation completion
kills the active reborrow unless projected return backing carries it onward.

MutableSpan[T] and similar values are MoveOnly write tokens. Passing a directly
held token by Look lends exclusive referent authority, while Change can also
replace its descriptor; assignment moves the token. Assigning a whole token
local a value that does not read it retires the borrows that views read out of
its old value took of the local (decision BA16b): such a view keeps its old
referent restricted for as long as it lives, and the local's new value is free
of it. The view must be held by values that cannot hold a view of the token
itself (not by a closure, a type parameter, an opaque or erased value), and it
must not be copied or derived from after the assignment: no new view of it (a
prefix, a helper's result) and no iteration over it; a copy or derivation made
later keeps the assignment rejected. A write through the local before the assignment still
conflicts with the view, and so does every borrow of the local's own storage (a
closure or `defer` capture, a parameter's caller). The view still cannot leave
the function: returning it or storing it into a Change parameter is rejected as
before. Look access through a
containing value yields a shared downgrade that cannot write, even after
forwarding. A write through a reassigned local reads the values that reach the write: a
directly held token stored there keeps its authority for the uses it reaches, and a path that
may hold the downgrade keeps the write rejected. A value that stores such a downgrade, or a copy of a token stored
out of a Change parameter, cannot leave the function as a
result, a failure value or a Take or Change argument. Overlapping backing determines conflicts across aliases; proven
disjoint subviews may write independently. A returned subview keeps the loan of
its source live, including across suspension. APIs may return multiple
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
- `ExclusiveBorrow(place, finite sources)`;
- `BackedBy(place, finite sources)`;
- `PriorBackedBy(place, write-token input)`, spelled `prior_backed_by(result, slot)`,
  where `slot` is a Change input or a directly held Look write token (decision FN2);
- `InvalidatedBy(place, boundary event)`;
- `RetainedUntil(place, owner or operation)`;
- `GenerationBound(place, binder or owner)`;
- `NoSuspendWhileLive(place)`;
- `CrossingRequirement(place, fact)`;
- `Disjoint(place, place)`;
- `FailureRelation(relation)` (decision FR1): one `Owned`, `SharedBorrow`,
  `ExclusiveBorrow` or `BackedBy` fact of the typed failure payload, the function's
  second exit value. Its place is rooted at the payload; a stated contract spells the
  whole payload `failure` beside `result` (`[borrows(failure, s)]`,
  `[backed_by(failure, storage)]`). A body-bearing function's failure facts are inferred
  at its fail exits as its result facts are at its returns, and stated failure facts are a
  ceiling over every fail exit (a `fail` or a propagating `try`), as stated result facts are
  over every return, an empty stated failure set being the owned-payload ceiling (decision FAIL-EXIT1): a payload reaching a source or backing they do not list is SEM358 at
  that exit, so a borrowed payload states its backing too
  (`[borrows(failure, s), backed_by(failure, s)]`). Whatever the contract states, a payload
  that points into the function's own frame or temporary regions is also rejected at every
  fail exit, as a result is at every return (decision FAIL-EXIT1). A body with no return exit (every path
  fails, traps or diverges) publishes the conservative signature reading of its result
  (the ceiling), which holds vacuously: an empty contract would read as an undescribed
  result that a caller would have to trust from a `.bki`, while the ceiling is the most
  conservative contract, so a forged copy weakens nothing (decision NORETURN-CEIL1). A generic application completes
  its failure facts as its result facts, by the conservative reading of the substituted
  payload type for every path its template leaves undescribed. A boundary without failure facts
  has an owned payload, so every earlier contract keeps its meaning; a caller reads the
  facts only for an invoke's failure value, which then carries the argument loans they
  state. Only a function or interface method that fails states one; a callable type states
  none (a closure failing with a borrow stays rejected, IE-40).

An explicit allocator destination is also a backing source: a returned owned
descriptor may depend on that allocator's storage even though the descriptor
itself is moved. Moving a descriptor transfers its existing backing and carried
loans; it neither copies the referent nor erases a dependency. Nested product/sum
paths inside an opaque collection normalize at its valid public prefix while
preserving every distinct backing origin. Internal initializer field names do
not become public collection members.

`PriorBackedBy(result, slot)` (decision FN2) says the result is the payload the
input `slot` held at entry, where `slot` is a Change input or a directly held Look
write token (a Look write token lends exclusive authority over its referent,
[ownership](ownership.md)): the result
carries what that payload carried and borrows nothing of the token place, so a
caller may write through the token while the result lives. It is inferred only
for the moved-out payload of a `Replace` whose token provably still names its
entry referent, with no store, `Replace` or write through it on any path before;
a rebinding, alias, second `Replace`, loop or unknown lineage refuses it and the
result reads as the token's exclusive borrow, its sound upper bound. EL1 never
reads it by default, it refines only an identical atom, and through a further
call it reads as the token's exclusive borrow.

A generic function's result contract is decided by where its generic-typed
values come from (decision TEMPLATE-RESULT1). When a result with borrow facts
of its own holds a value of an open type anywhere inside it (an `Option`
payload, a field, a tuple item, an enum case, a nested container), the compiler
infers the source of each such value, through pattern bindings to the place
they destructure (decision TEMPLATE-PATTERN1). If it cannot name a source, for
example an iterator step whose relation is fixed only by the conformance or a
call through a function value that states no relation, the template's result
is decided at each application instead (deferred): the caller reads that
application with the caller default, so an allocation-backed result stays
backed by every argument that can back it, the `in` destination included
(decision TEMPLATE-DEFER1). A callable-only result (an iterator adapter holding
its transform) is deferred only when one of its facts runs through an
open-typed value. An application drops a template relation only on a result
path whose substituted type cannot hold a borrow at all (decision
TEMPLATE-DROP1). A template whose result states no fact is completed at each
application by the EL1 reading; when every return of its body returns a product
literal of its result type (a tuple or struct literal, directly or through one
local defined once), each top-level part's reading keeps only the inputs whose
values the body can carry into that part (decision TEMPLATE-PART1). The body is
read conservatively: a call, a write through a place, a cleanup or an await
joins every value it touches, and a sum result is never split. Deferring
publishes less, so callers reject more, never less; a precompiled consumer of
a deferred template is rejected until a mixed contract form exists.

`Disjoint` means the two named public places cannot overlap under the published
contract. It exists so independently returned exclusive views remain usable
through interfaces and source-free `.bki`. It is not a general proposition or
user theorem language.

Finite source sets are canonical and stable-sorted; there is no arbitrary user
outlives syntax, proof term, quantifier, or relation theorem language. Every
finite source set is an upper bound: the value is backed by one of the listed
sources. Callers loan every listed source with the atom's authority until the
value's last use; a body's return paths may use different sources, but each
stays within the set (decision RE1). `SharedBorrow` and `BackedBy` sets already
meant this; `ExclusiveBorrow` takes the same kind of set, so "exclusive from
`left` or `right`" is one atom. Two separate `ExclusiveBorrow` facts on one
place stay a conjunctive claim and conflict; only one set states alternatives.

Body-bearing declarations infer a reducible public summary unless source pins
it. Shared and exclusive origins on one public path reduce to the
mixed-authority pair (decision FN3 stage 2, classes B and B0): one
`SharedBorrow(p, S)` and one `ExclusiveBorrow(p, X)` on the same place, with
`S` and `X` non-empty and no place of `S` on, above or under a place of `X`.
Callers loan `S` shared and `X` exclusive for the value's life; the two atoms
are a conjunctive claim about distinct sources, not alternatives. A shared
source place on or under an exclusive source place is subsumed by the exclusive
borrow and dropped (B0); with no shared source left, the summary is the single
`ExclusiveBorrow`. A shared source place above an exclusive source place is not
subsumed (an exclusive loan of `s.Y` does not cover a shared read of `s.X`); the
exclusive half widens to it instead when an exclusive borrow of that ancestor is
authorised (B0-above), which over-approximates the pair: callers loan the whole
ancestor exclusively. An unauthorised ancestor stays irreducible (located
Unsupported SEM410 at the producer's return); it is a defensive guard that no
source program reaches today, since a token reached through a Look holder cannot
be returned (SEM207). The pair may be stated (`[borrows(result, a), borrows(result, s)]`) and
projects through `.bki` with the existing atoms. Separate public paths, owned
results and authenticated trusted boundaries remain distinct contracts. Missing
or malformed summaries still fail independent verification.
Interface methods and callable types read their missing facts by one default
reading (decision EL1), applied to each borrowed path of the result (the result,
each field, each sum payload). An interface method with a default body is a slot
like a bodyless one: it reads the same way, and its default body must refine the
completed slot. The one exception is a default body whose result type is built
over `Self` (an adapter such as `MapIterator[Self, …]`): its slot keeps the facts
it states, so a default body that borrows into such a result needs them stated.
The reading:

- the sources are the parameters that can lend, plus a callable's environment
  by invocation mode (shared for Look, exclusive for Change, none for `take`),
  plus every Take input whose type can carry a borrow (a `take self` receiver
  included), which is a transfer source (decision BA11): it lends nothing of
  its own storage, and the result keeps what the supplied value carries
  (`backed_by(result, input)`, BA1); `change` parameters, directly held write
  tokens passed by Look, a Change invocation's environment and a Take input
  that can carry a writable borrow are exclusive-capable;
- a writable path with exactly one exclusive-capable source is exclusive from
  it, and read-only sources don't count for that path; when that source is a
  transfer, the path is only backed by it;
- a read-only path is shared from every source, `change` sources included
  (EL1a);
- a writable path with two or more exclusive-capable sources, or a path with no
  source that could back it, has no reading. That is rule 3, a deliberate
  policy: "exclusive from any of them" would be sound, but implying it would
  silently lock several mutable inputs through a public contract.

Stated facts keep their paths; only undescribed paths are read, and missing
facts are never read as independence. An interface slot stores its reading in
its descriptor, so an implied slot and its equivalent annotation are one
contract. A slot whose types are not known at its declaration (one over `Self`
or an interface parameter, such as `From[T]`'s `From(take value: T): Self`)
describes nothing there; at each conformance, where the member's types are
concrete, its transfer paths read as BA11 states (a path backed by Take inputs
alone), and conformance admission and every call through the slot read that
one completion. Its other paths stay undescribed: a member that borrows into
them does not refine the slot. Callable-type identity carries the completed EL1 reading
([CALLABLE-IDENTITY-EL1-001](../roadmap/slices/CALLABLE-IDENTITY-EL1-001.md)):
an implied reading and its equivalent annotation have one type and `.bki` key,
including invariant positions, declaration-order cycles and generic
substitution. Narrower stated facts remain distinct. A missing reading under
rule 3 retains spelling-based identity; identity completion invents no public
borrow source. The [executed identity evidence](../roadmap/assessments/borrow-baseline-integration-001/truth-reconciliation.md#completed-el1-callable-identity)
records the completed-reading scope and its limits.
A slot path without a reading is rejected at the declaration (SEM355), and a
call through a callable value without one at the call, or at its coercion to a
callable type with stated facts (SEM357). Both
diagnostics list the fixing annotations as hints, but the compiler never
chooses a public borrow source and never inserts one. An immutable or mutable
callable local initialized from a named function or a closure literal is
adopted: calling it needs no stated facts, and the call loans every
exclusive-capable source of a path without a reading. A mutable local carries that adopted contract as its
type; reassignment with the same contract preserves adoption, while another
contract is a type mismatch (SEM025, decision RE6 as amended by EL1). Foreign
declarations keep their treaty facts, and associated relation descriptors keep
their own rules. A conformance member must refine its slot's contract (see below). An exported
relationship that cannot reduce must return ownership, redesign the API, or
use an authenticated unsafe/trusted boundary; private arbitrary provenance
never enters `.bki`.

Associated `relation Name = ...;` descriptors are compile-time-only normalized
values over this algebra. They project through `.bki` and let interfaces such as
Iterator express lending generically without runtime data or lifetime variables.

### Refinement and joins

A supplied implementation contract refines a required contract only when it
satisfies every required guarantee and stays within the permitted access and
dependency ceilings. Compare each relation constructor by its meaning; there
is no universal direction for public-place prefix matching. Exact matching is
conservative where a stronger implication has not been established.

A conformance member refines its interface slot only when the slot's contract,
instantiated with the conformance's associated relations, covers every relation
the member has, allocation backing included (decision CONFREF1). A member whose
result lives in an input's allocation (`backed_by(result, input)`: a retained
`Shared` claim, a value allocated in an `in storage` destination) needs a slot
that states that backing: on the slot itself (`Iterator.Collect` states
`backed_by(result, storage)`), or through an associated relation the slot
applies, which a conformance may leave `.Forwarded` so that it normalizes to the
member's exact backing, field paths included
(`relation ClaimRelation = .Independent;` with
`func Claim(self): Shared[Counter] [applies(Self.ClaimRelation, result, self)];`).
Otherwise SEM356 names the member, the backed result path and the input. A
whole-input `backed_by(result, self)` is coarser than a member's
`backed_by(result, self.State)`: callers then keep the whole receiver live. A call through the slot
and the same call resolved to the member then make the same loans. Only a
transfer from a Take input whose type holds no view is not compared: it carries
no loan, only its own allocation. A callable type still admits allocation
backing implicitly. That is sound only because every caller of a callable type
or an interface slot assumes it: an allocation-backed result of a call through
such a contract is backed by every argument that can hold allocation backing
(an allocation-backed value or a callable, the callable's environment included),
whether the contract describes the result or not. A described result fact
(`.SharedFrom(a)`, an owned result) never makes that backing exact. A
declaration's stated contract that states a result fact other than an owned
result is read as exact by its direct callers, so it must state every Take
transfer and backing of an allocation-backed result (SEM358). A contract that
states no such result fact leaves the result to the caller default, like a
missing one.

A slot that states no result fact refines the same way (CONFREF1 as amended by
CONFREF1-U): it has no result-targeted atom among its direct relations and no
associated-relation application — a retention alone states none — so a member's
allocation backing of a result path is covered when every source is a
caller-default source, because every caller through the slot already follows
the result into those sources. Only backing is covered this way; borrows and
transfers still compare exactly. A slot stating any result relation, a
stated-empty and `.Independent` included, is exact: the member's backing must
be stated, on the slot or through a forwarded associated relation. The same
reading serves conformance admission (SEM356), the MIR verifier's conformance
invariant and the imported check (BKI202).

A callable type's contract is an upper bound (FN3 stage 2, class A): a value
coerced to a callable type may borrow on fewer result paths, or on narrower
paths from fewer sources, than the type's reading, because callers through the
type loan by the type's contract, never by the value's. Every relation the value
has must lie within one of the type's: a borrow or backing within a covering
borrow or backing, an owned result path within any borrow or backing of a
covering path (a shared requirement of a writable path only through its
exclusive partner), and a `NoSuspendWhileLive` on or under a required one. The
type's guarantees, every `Disjoint`, every owned path and every prior payload (`prior_backed_by`) it states, must be met
exactly, and a supplied `Disjoint` the type does not state, or an owned path no relation of the type
covers, is refused. A direct call stays
path-precise. Conformance refinement is unchanged: a member keeps its slot's
fact count (CONFREF1).

In particular, `Disjoint(A.Inner, B.Inner)` does not imply `Disjoint(A, B)`.
Disjoint whole regions do imply disjoint contained regions when containment is
established under the same region interpretation. Endpoint order is immaterial.
Equal fact counts or syntactic prefix compatibility cannot substitute for this
implication. Access permissions and possible backing sources describe what may
occur; a positive guarantee describes what must hold.

At a control-flow join, potential accesses and backing dependencies account for
all relevant incoming paths. An unconditional guarantee must hold on every
relevant path; unknown information cannot create a Disjoint guarantee. Alternative
exclusive sources require an admitted finite normal form: two conjunctive
`ExclusiveBorrow` facts must not be silently interpreted as alternatives.
Refinement matches a mixed-authority pair kind for kind: a required shared
borrow of a writable place (the pair's shared half, and every place on or under
it) is never met by a supplied exclusive borrow, since its callers would keep
reading a source the value writes (FN3 stage 2).
`Owned` does not erase a value's external backing, generation or invalidator
dependencies. The [boundary reconciliation](../roadmap/history/bki-contract-reconciliation-2026-09-23.md)
records current implementation gaps and their qualification gates.

### Retention into Change inputs

A call can leave a borrow-carrying input inside one of its `change` inputs:
`list.AddReserved(a.AsSpan())`, `holder.Save(take bytes)`. That is retention,
spelled with the same atom as a transfer, `backed_by(self, value)`: `BackedBy`
whose target is a Change input (decision BA8). After the call the Change input
carries the retained value's dependencies (its loans, captures and transferred
dependencies, BA1), so the caller keeps them live for as long as the container
lives, and a conflicting write or move in that time is SEM202.

- **Form.** A retention names whole inputs. Its target is a Change input
  (the receiver or a parameter); its sources are Take inputs and Look inputs
  that are not write tokens, and other Change inputs that are not write tokens
  for their allocation backing only (decision CRS1). A write-token source, the
  target itself as its source, a Look or Take target and a path target are
  rejected at the declaration (SEM201) and at import (BKI223). Allocation
  backing is a dependency: a value that carries a Change input's allocation
  backing (a `Shared` claim retained from it, although it lends nothing of it,
  or an owner moved out of it) is derived from that input, so storing it into
  another Change input is a retention of that input, inferred for a
  body-bearing contract and stated as `backed_by(target, source)`; the caller's
  container then carries the backing loans the source argument carries (a
  scratch region's included, so a container that leaves the region is SEM351
  there). A Change input's storage, views and captures are never retained: a
  loan of them moved into another Change input stays an escape in the callee
  (SEM351; C33, SCRATCH-CLAIM-CONTAINER-ESCAPE-001), even where a CRS1 retention names
  that input (decision STORE-ESCAPE1). Plain data, a stored value that can hold no
  view, write token, callable or allocation backing (a `u8`, a fixed array of
  scalars), is never a retention of its source, and a
  view of loan-free elements adds no loan to a result that holds no view (a
  `List[i32]` collected from a span iterator keeps no loan of the array)
  (decision PLAIN-RETENTION1).
- **It lends nothing.** Retention does not describe a borrowed result path, so
  it never creates a loan by itself; it moves the retained input's existing
  dependencies onto the container.
- **Body-bearing functions** retain an input only when the body stores it, or
  a value derived from it, into the Change input's reachable storage (fields,
  elements, payloads, a local that is then stored). The published contract is
  inferred from the body unless the function states its relations; then every
  store must be within the stated retention (SEM351 at the store otherwise).
  A store of a view of the callee's own storage (a Look array parameter, the
  referent of a Look write token) is an escape, not retention (SEM351).
- **Bodyless slots and callable types** read no retention unless they state
  it. An implementation or a callable value that retains more does not refine
  them: SEM356 for a conformance, SEM359 for a callable conversion. A stated
  retention is an upper bound: an implementation may retain fewer inputs.
- **Unverifiable boundaries** (foreign and runtime-link imports) are
  conservative: every Change input retains every Take and Look input.
  Unknown is not independence (BA1). A source-free import reads its published
  relations like stated ones (the producer-trust boundary).
- **Compiler-owned mutators** (`List.AddReserved` and `Add`, `SmallList.Add`
  and `Set`, `OwnedArray.Set`) carry the same fact as their contract, and a
  `Box` or `Shared` created from a value carries it as a transfer
  (`backed_by(result, value)`), so inference through a body that calls them
  composes.
- **Raw pointers** carry their loans only through fields, fixed arrays and
  owned arrays. Collections, owners and claims do not carry a raw pointer's
  loan: its provenance is the unsafe code's obligation.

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

A published `Disjoint` conclusion is producer-trusted (FN7). The producer must
prove it when the library is built: a declared `disjoint(result.Left,
result.Right)` that is not produced by distinct exclusive loans is MIR061
(`BorrowExports.disjointAuthenticated`), pinned by `DisjointTrustBoundaryTests`
"Disjoint negative: an overlapping-result producer is refused when the library
is built". A source-free consumer then relies on the published fact without the
library's source: "Disjoint positive: a source-deleted SplitBoth library is
accepted source-free and runs" (42 natively and in a
`poison-quarantine-v1` build, and the consumer that reads the holder while the
split views live stays SEM202). A well-formed change of a published conclusion
of a native-only body under the trusted signer is not detectable by the
consumer; that is the producer-trust boundary, not a consumer check: a party
holding the producer signing key can ship arbitrary native code, and borrow
contracts are as trusted as that code. The consumer still refuses a `Disjoint`
place that is not one of the function's own exclusive result paths (BKI255), and
a generic template's published contract weaker than the facts its shipped
executable capsule produces (BKI253); `TrustBoundaryTests` pins both under the
trusted signer.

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
distinct. Every admitted struct, view product, sum, container and opaque
representation retains transitive external sources, invalidators, generations,
retention and crossing requirements. An owning container of borrowed values
still borrows those values' backing. A non-owning view struct cannot silently
acquire owned fields merely to fit a proposed example.

Clone duplicates owned fields through the selected destination. Copying an
external shared view preserves its full relation; the resulting object can
depend on both original sources and destination. Exclusive write tokens cannot
be copied to create a second exclusive authority. ToOwned must establish the
declared Owned result's detachment; its name alone is not proof.

For authenticated internal backing, duplication must redirect dependent views
to the new backing before publishing the result. A raw fieldwise pointer copy
would keep the old owner live or dangle and cannot establish independent owned
duplication. [Derived Clone](derivation.md#clone-backing-acceptance) admits only
mechanically proved reconstruction; unsupported shapes reject derivation.
Stable-backing law remains the six lifecycle conditions above, not a new
contiguous-sibling-only definition. Failure resolves the partially duplicated
owner and leaves the original intact. Diagnostics name the surviving source or
unreconstructible field rather than propose invisible Clone/Retain.

## Suspension, operations, FFI, and concurrency

A pending operation retains loans until terminal completion or cancellation
drain. It blocks conflicting access, movement, cleanup, reset, and rewind. A
value crosses await only if frame backing, exclusive-loan, operation, resource,
crossing, ThreadLocal, and NoSuspend facts prove validity. Scratch never crosses
await. NoSuspend is checked by CFG last-use: a guard released before await is
accepted even if declared earlier.

Foreign retention creates the same typed loan/backing relations. A registration
or operation owner bounds the loan and blocks invalidating transfer, mutation,
cleanup, reset, or rewind. Borrowed foreign returns project their owner and
typed next-call/mutation/generation/release invalidators. Callback contexts and
pending foreign buffers remain live until honest unregister or terminal drain.

StringView, Grapheme, text iterator items, and builder AsView carry source
backing. Builder mutation/growth/Build/cleanup and reset/rewind invalidate. A
live builder view prevents Build. Formatting expressions carry capture loans
and cannot escape or cross await without independently owned captures.

Scoped native children use the same relations. A child capture remains live
until authenticated join/scope drain, not spawn return. Backing must outlive the
child; parent invalidation/transfer/conflicting access remains blocked. Immutable
arena views may cross by Share plus scoped proof, and split mutable views may
cross only with authenticated disjointness. Guard-derived views are backed by
their guard and all end at consuming Release.

## Static provenance continuity

Safe/raw transitions retain a compiler-internal provenance lineage when the
operation preserves one. A safe view reconstructed from a raw value requires all
ordinary proof classes:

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
.SharedFrom(source, ...)
.ExclusiveFrom(source, ...)
.SharedUntilChange(source, ...)
.ExclusiveUntilChange(source, ...)
.RetainedBy(owner)
```

They normalize to shared/exclusive borrow + backing, optional next-conflicting-
Change invalidation, or RetainedUntil respectively. An exclusive source is a
Change parameter or a directly held write token passed by Look, which lends
exclusive referent authority. The four borrow
presentations take a source list meaning "backed by one of these" (decision
RE1), the one bounded list form: every listed source keeps the presentation's
authority and, for the until-change forms, its own next-change invalidation.
Order and duplicates normalize away, and a one-element list is the
single-source presentation, with the same normalized identity. A listed source
must be able to lend: a `take` parameter or a Copy scalar passed by value is
rejected. `.RetainedBy` names exactly one owner.

```buk
interface Picker
{
    func Pick(change self, change other: Buffer): MutableSpan[u8]
        [relation result = .ExclusiveFrom(self, other)];
}
```

A contract naming fewer sources, or weaker authority for the same result,
refines one naming more or stronger: `.SharedFrom(left)` refines
`.ExclusiveFrom(left, right)` for a read-only result, and the reverse is
rejected. An exclusive contract also refines a shared requirement for the same
sources, which is sound because a shared contract never describes a writable
result path: no value refines a callable type that states one (decision RE5). The presentations are compiler-known, not user-extensible, and
beyond the source list they do not form a source algebra with operators,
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

An implementation body is not itself the public contract: edits preserving the
normalized published facts preserve that contract. For example, adding a write
to `self.LastBumped` does not by itself overlap a loan of `self.Config`; it can
conflict with a live loan of `self.LastBumped` and may change other effects.
A ceiling admitting only `change self.Counter` rejects the additional write.
Publishing a broader ceiling deliberately reserves implementation freedom at
the corresponding cost to caller precision; it never permits exceeding the
published ceiling. Keep this choice visible in baseline-linked API diff.
