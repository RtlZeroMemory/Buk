# Borrow Solver

This document owns the typed least-fixed-point solver for borrowing,
invalidation, disjointness, access summaries, provenance, resource obligations,
and suspension/concurrency crossing. Language rules are in
[borrowing](../language/borrowing.md) and [ownership](../language/ownership.md).
The Phase-8 precision closure is scheduled by
[Borrow Checker Finishing Story](../roadmap/borrow-checker-finishing.md).

The solver is one typed stratified least-fixed-point relation engine. It is
neither lexical approximation nor chronological event/name scanning, and the
Phase-8 finish does not introduce a second checker.

## Typed identities

Revision-owned typed IDs include Body, Block, Point, Edge, Place, Projection,
Origin, Loan, Resource, Obligation, Backing, Region, Generation, Mark,
SharedClaim, Cell, PendingOperation, Builder, Retention, Invalidator,
OwnershipToken, EndCause, ExecutionContext, Scope, Child, Lock, Guard,
LockPartition, SynchronizationCapability, ChannelTransfer, Permit,
PendingSynchronization, GenerativeDomain, Provenance, Partition, and
AccessSummary.

These are local implementation truth. Snapshot-local IDs never enter source or
`.bki`.

## Public boundary truth

Export, bodyless/interface/foreign declarations, generic capsules, projection,
API diff, stable meta views, and ordinary tooling consume one finite boundary
relation algebra over public places:

```text
Owned(place)
SharedBorrow(place, finite sources)
ExclusiveBorrow(place, finite sources)
BackedBy(place, finite sources)
InvalidatedBy(place, boundary event)
RetainedUntil(place, owner or operation)
GenerationBound(place, binder or owner)
NoSuspendWhileLive(place)
CrossingRequirement(place, fact)
Disjoint(place, place)
```

Every finite source set is an upper bound (decision RE1). At a call the solver
issues one loan per listed source with the atom's authority (an exclusive list
issues an exclusive loan on every source), and all of them live until the
result's last use. At a return, each loan the returned value carries must lie
within the listed set for its target, so different paths may return different
sources; a return outside the set of a pinned body is SEM358 at that return.
Body inference produces an exclusive list when return paths borrow different
Change sources. `Disjoint` between exclusive lists pairs every loan of one
target with every loan of the other.

Bodyless boundaries without stated facts use one reading owner,
`BodylessReading` (decision EL1), through `BorrowClassifier`: the binder, HIR
and MIR each describe their own type catalog to the same classifier, so a call
the binder admits is the call MIR loans. An interface slot stores its reading
in its descriptor. A callable contract is read at its use
(`CallableContract.callerRelations`), and coercions compare completed readings
(RE3). A path without a reading reaches MIR only through a substituted generic
contract; MIR then loans it conservatively (every exclusive-capable source
exclusively), never as independence.

`Disjoint` is the sole Phase-8 relation-algebra extension. It lets separately
returned exclusive views preserve non-overlap across source-free boundaries.
Internal path predicates, partition IDs, provenance IDs, loan ancestry, range
state, and proof traces never project.

Associated `relation` descriptors remain compile-time values closed over this
algebra. Import expands verified descriptors into local facts; export normalizes
inferred/asserted facts back to it and rejects, owns, redesigns, or requires an
authenticated unsafe/trusted treatment for irreducible provenance.

Callable access is deliberately separate from relation truth. `AccessSummary`
contains finite normalized public place sets for:

```text
Look
Change
Take
Invalidate
Retain
```

Body-bearing declarations infer summaries; bodyless/interface/foreign
boundaries state a sufficient ceiling only where coarse whole-parameter access
would be unnecessarily restrictive. Public summaries project and participate in
API diff. Implementations/specializations may be narrower, never broader.

## Canonical baseline inputs

Verified inputs include CFG edges; place prefix/overlap; origin liveness and
subset flow; loan issue/kill; Change reservation/activation; reads, writes and
moves; backing membership and invalidation; resources and obligations;
StorageReclaim ownership/transfer; cleanup arm/disarm; fallible-Take failure-edge
disposition; exit kind; pending operation issue/drain; await; crossing; FFI
retention; Shared/Weak claims; builder views; concurrency; and generative-domain
facts.

Representative canonical relations include:

```text
cfg_edge(Point, Point)
place_overlap(Place, Place)
origin_live_at(Origin, Point)
subset_at(Origin, Origin, Point)
loan_issued_at(Loan, Origin, Place, Point)
loan_killed_at(Loan, Point)
change_reserved_at(Loan, Place, Point)
change_activated_at(Loan, Point)
invocation_completed_at(Loan, Point)
backing_member(Backing, Region, Generation)
region_child(Region, Region)
mark_in_region(Mark, Region, Generation)
backing_after_mark(Backing, Mark)
rewind_at(Mark, Point)
invalidated_at(Region, Generation, Point)
obligation_in(Obligation, Resource, Point)
obligation_transfer_to(Obligation, Resource, Resource, Point)
operation_live_at(PendingOperation, Point)
operation_loan(PendingOperation, Loan)
operation_backing(PendingOperation, Backing)
operation_owner(PendingOperation, Resource)
operation_cancel_requested_at(PendingOperation, Point)
operation_terminal_at(PendingOperation, Point)
operation_drained_at(PendingOperation, Point)
external_completer_for(Resource, PendingOperation)
external_completer_completed_at(Resource, Point)
external_completer_abandoned_at(Resource, Point)
foreign_retention(Retention, Loan, Origin, Resource, Place, Backing)
retention_started_at(Retention, Point)
retention_registration_owner(Retention, Resource)
retention_operation_owner(Retention, PendingOperation)
registration_released_at(Resource, Point)
registration_owns_context(Resource, Resource)
foreign_borrow_return(Loan, Place, Place)
foreign_loan_invalidator(Loan, Invalidator)
foreign_invalidator_at(Invalidator, Point)
foreign_adopted_at(OwnershipToken, Resource, Point)
detach_at(OwnershipToken, Resource, Point)
resource_consumed_at(Resource, Point)
cleanup_disarmed_at(Resource, Point)
obligation_discharged_at(Obligation, Point)
operation_containment_transfer_at(PendingOperation, Resource, Point)
shared_strong_claim(SharedClaim, Resource, Point)
shared_weak_claim(SharedClaim, Resource, Point)
shared_claim_created_at(SharedClaim, Point)
shared_claim_transferred_at(SharedClaim, Point)
shared_claim_discharged_at(SharedClaim, Point)
shared_upgrade_succeeded_at(SharedClaim, SharedClaim, Resource, Point)
shared_claim_backing(SharedClaim, Backing)
shared_payload_backing(Resource, Backing)
resource_backed_by(Resource, Region, Generation)
cell_value_backing(Cell, Backing)
builder_view_loan(Builder, Loan, Backing)
builder_mutated_at(Builder, Point)
builder_build_transfer_at(Builder, Resource, Backing, Point)
storage_reclaim_owner(Resource, Backing, ReclaimPlan)
storage_reclaim_transfer(Resource, Resource, Backing, Point)
take_failure_disposition(Call, Resource, FailureEdge, Disposition)
iterator_item_relation(Iterator, RelationDescriptor)
```

## Iterator relation presets

Iterator descriptors retain the existing five presets.

- `.Independent` adds no item borrow/backing atoms.
- `.StableShared` adds SharedBorrow/BackedBy from authenticated source/backing
  closures without a next-Change invalidator.
- `.SharedLend` adds invalidation by the next successfully activated conflicting
  Change.
- `.ExclusiveLend` adds ExclusiveBorrow/BackedBy plus the next conflicting
  Change invalidator.
- `.Forwarded` must authenticate and normalize to the exact existing finite
  descriptor before specialization/export.

`.Borrowed`, opaque forwarded tags, forged closures, and unnormalized
descriptors reject.

The Phase-8 finish may attach an authenticated unique-partition conclusion to an
Iterator/partition owner where later parallel consumers require independent
mutable items. It does not introduce another iterator protocol.

## Baseline fixed-point semantics

Reachability propagates liveness over CFG edges until a kill; subset propagates
loan containment; overlap plus live active/reserved loans derives conflicts;
region-child/backing close transitively; ancestor/generation invalidation
conflicts with live dependents. Obligation transfer removes the source carrier
and adds the target at that point. Invocation completion kills a reborrow unless
returned backing carries it.

Change reservation conflicts with transfer, write, invalidation, active
exclusive, and overlapping reservation; compatible shared reads may occur until
activation. Successful call entry activates. Failed argument evaluation does
not.

Rewind invalidates exactly backing after the mark and descendant backing; reset
advances generation and invalidates prior marks, children, and descendants.

An operation's loans/backing remain live through cancel request and terminal
completion until `operation_drained_at`. Cancellation request never proves
ownership/loan release. Every ExternalCompleter reaches exactly one completion or
abandonment, and abandonment requires matching operation terminal/drained truth.

Every fallible Take resource has exactly one failure-edge disposition: Returned,
Transferred, Discharged, or Committed. Missing, conflicting, or assumed
disposition rejects. StorageReclaim follows the final storage owner
independently of MustDrop/use/graceful-finalization obligations.

## Phase-8 layer A: edge/path-sensitive conditional loans

The finishing solver preserves conditional origin/loan state on CFG edges rather
than always joining it at the nearest point. Logical relations may include:

```text
edge_reachable(Edge)
origin_live_on_edge(Origin, Edge)
subset_on_edge(Origin, Origin, Edge)
origin_contains_on_edge(Origin, Loan, Edge)
loan_live_on_edge(Loan, Edge)
loan_killed_on_edge(Loan, Edge)
```

The exact storage algorithm is implementation policy; these names describe
semantic obligations, not a required Datalog encoding.

A loan returned or propagated on branch A therefore does not become live on
mutually exclusive branch B. Loop backedges retain only loans actually needed by
the successor iteration. This layer must accept conditional get-or-insert,
branch-local mutable reborrows, linked traversal, lending filters, and equivalent
failure/Panic CFGs without weakening safety.

Loans are static: a loan issued in a loop body stands for every iteration and
is killed where its issuing store executes again. The implemented loop rules:

- **Store recovery.** A store recovers the borrows of its value once, through
  every borrow-capable local the value loads (aliases, moves, span narrowing
  and aggregate fields) back to the reaching definition. It issues each
  compiler-known view loan and each borrowing call's result loans again for
  its own carrier (at the field path the value was found under), killed only
  where this store executes again. The loaded local's loan is not forwarded
  into that carrier. So a view stored into an outer carrier stays borrowed
  across the backedge, and a later redeclaration or reborrow of its source
  conflicts with it. Stores are the only recovery point. A closure that writes
  the outer carrier through a `change` capture forwards the captured view's
  loan to that carrier; the view of a per-iteration local it carries is
  rejected at the scope end of that local (see **Scope ends**).
- **Forwarding follows reaching stores.** A store that loads a carrier local
  forwards a loan of that local only when a store that gave the local the loan
  (the one that issued it for the local, or one that forwarded it there)
  reaches the load. A carrier that was overwritten does not pass its old
  value's loans on.
- **Overwrite kill.** A whole store to a local kills every loan whose carriers,
  including the carriers of loans derived from it, are all that local: its old
  value's borrows end there, and uses of the local after the store belong to
  the new value. A loan that also reaches another carrier is kept.
- **One authority.** Two loans may coexist (`SameAuthorityLoans`) when they
  carry one evaluation of a borrow: the loan issued again at a store and the
  loan issued where its origin was evaluated; carriers that loaded the same
  borrow in one store; and loans issued again at different stores under one
  key (the defining point is part of the key, so distinct evaluations never
  pair). Each still conflicts with accesses and with every other loan. The
  pairing is sound because every creation of an exclusive borrow (every
  compiler-known view operator whose loans include an exclusive one) also
  emits a write access of its source, narrowed like its loan, where it is
  evaluated, whether a carrier stores it or it is built inside a call argument.
- **One call's arguments.** Borrows created while one call's arguments are
  evaluated, and the places the call lends (Change arguments, directly held
  write tokens, lent Look places), are all live at the call but never meet as
  loans. Two that overlap, where either is exclusive and at least one is a
  created borrow, are conflicting call authority (SEM125). A created borrow is
  a compiler-known view or the result of a call whose result relation borrows
  (a borrow of the places that relation names, exclusive for
  `ExclusiveBorrow`); it reaches the argument through aggregates, wrappers,
  sequencing temporaries and further borrowing calls. One consumed by a nested
  call that returns no borrow has ended.
- **Partitions.** `SplitAtMut`, `GetDisjointMut` and `Next` partition their
  source only where they are evaluated; an alias of their result is carried
  by forwarding.
- **Declaration kill.** A loan is also killed at a redeclaration that lies on
  a cycle through its issue point, but only when every carrier root of the
  loan (including carriers of loans derived from it) is redeclared on that
  cycle.
- **Joins.** A `catch`, `attempt` or value `match`/`if` join stored into a
  carrier issues its operands' loans at the join store, so an earlier
  iteration's loan ends where the join store executes again, whichever edge
  reached it. A value kept live past the next call is still a conflict.
- **Scope ends.** `MirStorageDead` ends a nested scope's local (compiler/mir.md).
  It is a scope-end access: every live loan of the local conflicts there, and
  the SEM202 says the local goes out of scope. A view of an `if`, block or loop
  body local, a match arm's binding, or a binding of an `is` test that guards
  an `if` or `while`, kept past that scope, through a `break` or `continue`, or
  across the backedge, is rejected at the scope end. The store that initializes
  the local's next declaration begins new storage and is not a second write of
  the old one. Limitations: the bindings of a negated or `or` test, of a match
  guard, and of an `is` test inside a value expression get no scope end yet
  (their frame slots stay function-lifetime), since no single scope end is
  definitely assigned on every path; a pattern binding has no source range, so
  its SEM202 says "the borrowed place" instead of its name; and a Look binding
  of a non-Copy payload is a copy of the payload in its own slot, so a view of
  it ends with the arm or branch even though the language lends the payload in
  place (`language/control-patterns.md`). The cyclic-redeclaration kill above predates
  scope ends and could be expressed through them (a follow-up in
  MEMORY-SAFETY-003).

Return and fail payloads are checked for local backing before they escape the
frame, through nested aggregates, borrowing calls and immutable local
initializers. A value the scan cannot classify counts as local backing.

When a callable result borrows its environment, the result carrier continues
the environment's capture loans through the result's last use. Invoking the
callable does not end the captured source's guard while such a result lives.

Cheap point-level analysis remains a valid fast path. Edge-sensitive solving is
demand-driven for bodies where coarse joining creates a potential conflict.

## Phase-8 layer B: access summaries

HIR produces public-place access facts from actual resolved places. Summary
inference closes nested calls only through their published summaries and
produces the narrowest stable callable ceiling.

Representative local inputs:

```text
access_look(Body, Place)
access_change(Body, Place)
access_take(Body, Place)
access_invalidate(Body, Place)
access_retain(Body, Place)
call_access_summary(Call, AccessSummary)
```

A call conflicts with a live loan only when the summary's relevant place set
overlaps it. Unknown/bodyless access without an explicit summary remains
conservative.

Summary minimization is structural and stable; it must not depend on accidental
private call topology or optimizer decisions. Public equal-summary cutoff avoids
dependent invalidation when an implementation changes without widening access.

## Phase-8 layer C: finite disjointness/partition solving

Disjointness is proved from a bounded fact domain. Internal relations may
include:

```text
places_disjoint(Place, Place, Witness)
partition_of(Partition, Place)
partition_member(Partition, Place)
range_of_place(Place, Start, End)
value_interval(Value, Min, Max)
value_not_equal(Value, Value, PointOrEdge)
```

Accepted witnesses are compiler-owned finite cases: distinct fields, constant
distinct indices, proven non-overlapping checked ranges, split APIs,
chunk/stride contracts, iterator unique partitions, structured parallel
partitions, or authenticated boundary facts.

The range engine handles only checked `usize` constants/affine bounds/intervals
and control-flow inequalities needed for overlap decisions. No general SMT,
nonlinear theorem prover, user proof terms, or arbitrary proposition engine is
admitted.

Disjointness is queried only after ordinary place overlap reports a conflict that
a partition proof may discharge.

A source-free `Disjoint` atom is treated as hostile safety-critical input and
must pass structural consistency/authentication before local admission.

## Phase-8 layer D: discriminant-sensitive places and strong updates

The solver tracks active-case refinement and initialization state:

```text
variant_active_at(Place, Case, Point)
variant_refined_on_edge(Place, Case, Edge)
strong_update_at(Place, OldCase, NewCase, Point)
place_initialized_at(Place, Point)
place_uninitialized_at(Place, Point)
```

Payload places from mutually exclusive cases do not coexist unless the control
flow actually merges values that preserve both dependencies. Case transition is
a strong update and kills old-payload place facts only after proving every
associated loan/resource obligation is dead, transferred, or discharged.

Partial move/reinitialization, fallible construction, cleanup, and generated
protocol/state-owner code use the same state facts. Strong update never erases a
MustDrop obligation.

## Phase-8 layer E: stable internal backing

No new public reference type is introduced. Existing BackedBy,
GenerationBound, invalidator, place-relocation, and cleanup facts are extended to
validate owners containing views into their own logical payload.

Construction admits internal backing only when:

```text
backing initialized before dependent view
+ authenticated BackedBy/generation/invalidator
+ addressed backing remains stable under allowed owner movement
+ dependent cleanup precedes backing cleanup
+ partial construction cannot publish an invalid owner
+ Take/update cannot invalidate backing while dependent remains live
```

A movable handle to separately allocated stable payload is the intended paved
case. Inline self-reference remains rejected when moving the aggregate would
change the addressed place. The solver does not create `Pin`, a pinned bit, or a
self-lifetime.

## Phase-8 layer F: static provenance continuity

Add internal provenance lineage for addresses/views derived from authenticated
places:

```text
place_provenance(Place, Provenance)
raw_pointer_provenance(RawValue, Provenance)
provenance_derived(Provenance, Provenance)
provenance_exposed(Provenance, Point)
provenance_lost(RawValue, Point)
```

Supported projection/arithmetic/reinterpretation preserves lineage only when its
specified semantics permit it. Integer/opaque-foreign/unsupported transforms lose
static provenance.

Safe `View`/`MutView` reconstruction from raw state requires an authenticated
combination of provenance, live backing, extent, initialization, alignment, and
access authority. Numeric-address equality is insufficient. Unsafe/trusted/FFI
boundaries may assert facts only under their existing explicit obligations and
remain outside the safe guarantee if the assertion is false.

Provenance IDs never project. Dynamic provenance/alias checking belongs to a
separate optional paranoid/debug-runtime design and is not part of this static
solver gate.

The production owner is `Buk.Mir.Provenance`. It assigns typed internal
`ProvenanceId` values demand-first only in functions that expose or reconstruct
raw addresses, intersects lineage at CFG joins, and delegates backing liveness
and access conflicts to the existing relation solver. Supported local storage,
field/case projection, zero or bounded constant pointer offset, and typed
reinterpretation preserve lineage. Opaque/erased packing and ordinary calls
lose it. `View.FromRaw`, `MutView.FromRaw`, `Span.FromRaw`, and
`MutableSpan.FromRaw` are the only reconstruction operations; their HIR/MIR
shape is reverified and their local provenance IDs are never encoded in `.bki`.

Authenticated FFI calls are the sole ordinary-call exception. A verified
`result-pointer-provenance(backing,length)` fact forwards the readable backing
argument's private identity and intersects its extent with the named count.
The projected plan contains parameter indices and treaty evidence identity,
never the private ID; without an incoming fact the call produces none.

An `unsafe func` is the caller-obligation boundary for proof classes that are
not locally derivable. This can assert raw provenance, initialized extent, and
alignment for the immediate reconstruction, but the resulting view still
passes ordinary relation solving: it cannot acquire ownership or retention and
cannot escape without an authenticated backing relation. A reasoned unsafe
block in an otherwise safe function does not by itself mint missing lineage.

## FFI, async, Shared, and concurrency

Foreign retention uses ordinary loans/backings/invalidation closure. A
retention issues its canonical Loan/Origin at start and ends only through
matching registration release or operation drain. Wrong-owner, early,
cancel-request-only, and still-registered ends reject. Treaty-proved adoption
creates exactly one Resource for an OwnershipToken; detach consumes it, disarms
cleanup, and discharges its obligation exactly once.

Weak upgrade creates a strong claim only while the object is live. Every
strong/weak MustDrop claim reaches exactly one transfer or discharge, and
Shared-backed views require a live strong claim.

Await validity checks every live backing/loan/resource/pending operation,
NoSuspend liveness, and selected executor relocation/ThreadLocal/Send facts.
Share/Sync are required only by actual concurrent observation/mutation; a
nonmigrating local await does not require Send.

Concurrency extends the same solver with scoped child capture/join, synchronized
shared/exclusive access, guard backing/release, pending acquisition, channels,
permits, happens-before, and abstract lock-order edges. Spawn return never kills
a child loan; authenticated join/scope drain does. Guard release kills every
guard-backed projection. Cancellation resolves no ownership until terminal
commit/return/release/drain truth exists.

Representative concurrency inputs include:

```text
child_in_scope(Child, Scope)
child_capture(Child, Loan, Place, Backing, AccessMode)
child_joined_at(Child, Point)
scope_drained_at(Scope, Point)
crossing_requirement(Resource, ExecutionContext, CrossingFact)
lock_acquired_at(Lock, Guard, AccessMode, Point)
guard_backs(Guard, Place, Backing)
guard_released_at(Guard, Point)
pending_sync(PendingSynchronization, Resource, Point)
channel_transfer(ChannelTransfer, Resource, FromOwner, ToOwner, Point)
channel_discharged_at(ChannelTransfer, Resource, Point)
permit_owner(Permit, Resource, Point)
happens_before(Point, Point)
lock_order_edge(LockPartition, LockPartition, Body, Confidence)
generative_domain_in_scope(GenerativeDomain, Scope)
value_carries_domain(Resource, GenerativeDomain)
```

The disjointness/partition layer is intentionally implemented before advanced
concurrency/parallelism so scoped children and later ParallelExecutor can reuse
one proof model instead of inventing a race-specific alias analysis.

## Verification firewall

Input verification rejects malformed CFG/points, activation without reservation,
invalid projections, generation mismatch, forged retention/end owner, duplicate
adoption/detach, malformed cleanup/disarm, operation containment that loses a
loan, forged guard release, cancellation-as-drain, NoSuspend live at Await,
generative-domain escape, contradictory variant state, impossible strong
updates, unauthenticated Disjoint, malformed partitions, invalid access
summaries, and safe-view reconstruction without complete provenance/backing
facts **before** fixed-point derivation.

Backend/optimizer consume verified conclusions and cannot reinterpret borrowing,
disjointness, provenance, or crossing. LLVM alias/noalias/alignment facts may be
emitted only from verified semantics whose validity spans the exact required
scope.

Write-token authority (a directly held `MutView` or `MutableSpan` lends
exclusive referent authority; one reached through shared access is a shared
downgrade) is decided by the binder. HIR verification does not yet re-derive the
downgrade: HIR admits exclusive subviews of any local token. Capsule bodies reach HIR
under their authenticated hash, so this relies on the producing binder; recording
the downgrade on HIR locals is the missing independent check.

## Meta boundary

Semantic meta sees stable public summaries only: ownership category,
MustDrop/Discharge support, finite public relations including Disjoint, public
AccessSummary, stable backing/address category, and crossing/NoSuspend contract.

Meta cannot inspect LoanId/OriginId/PointId, edge predicates, partition worklists,
internal Provenance IDs, arithmetic proof state, or fixed-point traces.
Generated code re-enters normal admission and this solver proves its local
borrowing.

## Diagnostics

Diagnostics derive from typed error relations and shortest source-linked
witnesses. The finish classifies the first missing proof:

```text
conditional loan remained live on this edge
access summary overlaps live place self.Config
cannot prove ranges/indices disjoint
case transition invalidates live payload loan
internal backing would move with owner
raw address has lost static provenance
```

Explanations may render public relation/access summaries and the bounded
human-readable witness. They never expose solver IDs as normal language
concepts.

## Performance discipline

Precision is demand-driven:

1. ordinary place/liveness/access checks first;
2. edge-sensitive fallback only for unresolved conditional conflicts;
3. range/partition proof only for an overlap that may be discharged;
4. summary inference cached by body/public-contract identity;
5. source-free imports reuse verified summaries;
6. equal public relation/access summaries cut off dependents.

Telemetry records relation count, fallback count, partition queries/proof depth,
worklist iterations, and time. Adversarial CFG/range inputs must demonstrate
bounded behavior. There is no default whole-body theorem prover.

Record deterministic stress families that grow CFG edges, live loans, partitions
and generic/import combinations separately. Compare fact/worklist counts,
allocated/retained memory and measured time against named baselines; cancellation
and configured limit outcomes remain explicit and can never establish proof.
Keep one semantic fact owner and independent HIR/MIR/import admission checks;
this law does not require one monolithic implementation module.

Stable-address acceptance includes inline owner relocation rejection, movement
of a handle whose backing remains fixed, replacement/removal/reset prevention,
partial construction, dependent-before-backing cleanup and pending-operation
drain before frame/storage reuse. A fixed-capacity pool or separate allocation
alone proves none of these lifecycle facts. Qualify actual Pool/Handle, foreign
buffer and suspending consumers when their owning lanes are implemented; this
adds no Pin wrapper or new requirement on an unrelated current feature.

## Test closure

Tests retain all existing coverage: loops/last use, fields, two-phase Change,
reset/rewind, resources, fallible Take, pending operations, cancellation drain,
await, lending Iterator, FFI retention/detach, builders, Shared/Weak, scoped
children, guards, channels, and malformed relation inputs.

The Phase-8 finish additionally covers conditional branch reborrowing,
linked/loop traversal, source-free AccessSummary, disjoint fields/ranges/splits,
forged Disjoint, discriminant-sensitive payloads, strong update and partial
reinitialization, stable internal backing, rejected movable inline
self-reference, provenance-preserving raw transforms, provenance loss, and
complete safe-view reconstruction requirements.

Relations and diagnostics remain deterministic and stable-sorted by typed
identity. Local mutable tables/worklists implement the algorithm without
exposing mutation or compiler-internal proof state.
