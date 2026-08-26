# Borrow Solver

This document owns the typed least-fixed-point solver for borrowing,
invalidation, resource obligations, and suspension crossing. Language rules
are in [borrowing](../language/borrowing.md) and
[ownership](../language/ownership.md).

The solver is a typed stratified least-fixed-point relation engine. It is
neither lexical approximation nor chronological event/name scanning.

Revision-owned typed IDs include Body, Block, Point, Edge, Place, Projection,
Origin, Loan, Resource, Obligation, Backing, Region, Generation, Mark,
SharedClaim, Cell, and PendingOperation.
Text ownership adds a typed Builder identity.
FFI adds typed Retention, Invalidator, OwnershipToken, and EndCause identities;
they participate in this same solver and cannot be mixed across snapshots.

Verified inputs include CFG edges; place prefix/overlap; origin liveness and
internal subset flow; loan issue/kill; Change reservation/activation; reads,
writes and moves; backing membership and invalidation; resource
required/transferred state; StorageReclaim ownership/transfer; cleanup
arm/disarm; fallible-Take failure-edge disposition; exit kind; pending operation
issue/drain; await; and crossing requirements.

The detailed graph is local implementation truth, not public API. Export,
bodyless/interface/foreign declarations, generic capsules, projection, API diff,
and ordinary LSP consume only one closed finite boundary algebra over receiver,
parameters, result, fields/case payloads, and associated paths: Owned,
SharedBorrow from a canonical stable-sorted finite source set, ExclusiveBorrow,
BackedBy, InvalidatedBy, RetainedUntil, GenerationBound, NoSuspendWhileLive,
and CrossingRequirement. Associated `relation` descriptors are compile-time
values closed over this algebra. Import expands verified descriptors into local
facts; export normalizes inferred/asserted facts back to it and rejects, owns,
or requires unsafe/trusted treatment for irreducible provenance. LoanId,
OriginId, RegionId, and PointId never cross that boundary.

Iterator descriptors have exactly five source presets. `.Independent` expands
to no item borrow/backing atoms. `.StableShared` expands to SharedBorrow and
BackedBy from the authenticated iterator source and backing closures,
respectively, without a next-Change invalidator. `.SharedLend` adds invalidation
by the next successfully activated conflicting Change. `.ExclusiveLend` expands
to ExclusiveBorrow from the source closure, BackedBy from the backing closure,
and the next conflicting Change invalidator, so NLL must kill the item before
later activation. `.Forwarded` must authenticate and normalize to the exact
existing finite descriptor before specialization/export. `.Borrowed`, opaque
forwarded tags, forged closures, and unnormalized descriptors reject.

Canonical inputs include:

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

Reachability propagates liveness over CFG edges until a kill; subset propagates
loan containment; overlap plus live active/reserved loans derives conflicts;
region-child/backing close transitively; ancestor/generation invalidation
conflicts with live dependents. Obligation transfer removes the source carrier
and adds the target at that point. Invocation completion kills a reborrow unless
returned backing carries it. Weak upgrade creates a strong claim only while the
object is live. Await validity checks every live backing/loan/resource/pending
operation, NoSuspend liveness, and the selected executor's relocation,
ThreadLocal, and Send requirements. Share/Sync are required only by an actual
concurrent observation/mutation relation; a nonmigrating local await does not
require Send.

Rewind invalidates exactly `backing_after_mark` and descendant backing; reset
advances generation and invalidates all prior marks, children, and descendants.
An operation's loans/backing remain live through cancel request and terminal
completion until `operation_drained_at`. Every strong/weak MustDrop claim reaches
exactly one transfer or discharge, and Shared-backed views require a live strong
claim. Runtime atomics decide Upgrade; the solver consumes only its success fact.

Foreign retention uses ordinary loans/backings/invalidation closure. A
retention deterministically issues its named Loan/Origin at its start. Its kill
is derived only from the matching registration release or operation drain;
there is no unauthenticated end input. Wrong-owner, early, cancel-request-only,
and still-registered ends are rejected by input verification. A registration
or operation bounds the loan; honest consumption/release ends it.
Borrowed returns project their source and typed next-call/mutation/generation/
release invalidators. Cancellation request does not end pending foreign loans;
terminal drain does. Reset, rewind, transfer, cleanup, and mutation conflict through
normal relations. Detach consumes the owner and disarms cleanup exactly once.
Every ExternalCompleter reaches exactly one completion or abandonment, and
abandonment requires the associated operation's terminal/drained facts.
Treaty-proved adoption creates exactly one Resource for an OwnershipToken.
Detach consumes that resource, disarms its cleanup, and discharges its one
obligation at the same point. Duplicate adoption/detach, later source use or
cleanup, and detach without retirement are malformed.

Stratified least-fixed-point relations derive origin/loan containment, loan
liveness, reserved/active Change, access conflicts, transfer/use state,
backing-generation closure, invalidated-live dependencies, obligations,
pending-operation liveness, await validity, and typed error relations.

Reservation conflicts with transfer, write, invalidation, active exclusive, and
overlapping reservation; compatible shared reads may occur until activation.
Successful call entry activates. Failed argument evaluation does not.

For lending Iterator invalidators, a reservation alone is not `next_change`.
Only successful activation after the yield supplies that event. Direct,
interface-constrained, specialized, imported, success, failure, and Panic CFG
forms apply the same normalized descriptor and preserve every backing,
generation, NoSuspend, crossing, and invalidator atom.

At a loop header the fixed point joins live origins, retains an item loan
through its last reachable use, kills it before an unused backedge, and rejects
overlapping structural mutation. Relation tests assert this CFG shape directly.

Input verification rejects malformed CFG/points, activation without
reservation, invalid projections, and generation mismatch before solving.
It also rejects retention without its canonical Loan/Origin, forged/end-owner
mismatch, duplicate ownership-token adoption, malformed detach/disarm, and
operation containment transfer that does not preserve every pending loan.
Builder mutation/Build conflicts with every live builder-view loan. Build is
valid only after those loans die and transfers the exact Backing to one result
Resource while consuming/disarming the builder once.
Every fallible Take resource has exactly one disposition on each failure edge:
Returned in failure data, Transferred into a surviving projected owner,
Discharged by an explicit verified `Discharge[T]`, or Committed before a proven
subsequent failure point. Missing, conflicting, or merely assumed disposition
rejects. StorageReclaim follows the final storage owner automatically and is
separate from MustDrop/use obligations and graceful finalization.
Relations are deterministic and sorted by typed identity. Local mutable tables
and worklists implement the algorithm without exposing mutation.

Diagnostics derive from typed error relations and shortest source-linked
witnesses. Output contains compact facts, diagnostics, explanations, and
bounded telemetry. Backend/optimizer consume verified results and cannot
reinterpret borrowing.

Tests cover loops, last use, fields, disjoint views, two-phase Change,
reset/rewind, resources, pending operations, cancellation drain, await, and
malformed/contradictory relation adversaries. Boundary tests cover one/either
source, per-field borrowing, next-change/generation invalidation, bodyless
relation requirements, relation import, and irreducible export rejection.
Iterator tests cover independent/shared/exclusive lending, per-iteration NLL,
ItemRelation forwarding, invalid movable-self-reference FlatMap rejection, and
stable-backing FlatMap acceptance.

Concurrency extends this same solver with typed ExecutionContext, Scope, Child,
Lock, Guard, LockPartition, SynchronizationCapability, ChannelTransfer, Permit,
and PendingSynchronization identities. Canonical relations cover child capture/
join, scoped backing/disjointness, synchronized shared/exclusive access,
acquire/release, guard-backed places, NoSuspend liveness, pending acquisition,
channel commit/return, permit release, arena invalidation while children run,
happens-before, and lock-order edges. Spawn return never kills a child loan;
authenticated join/scope drain does. Release kills every guard-backed projection.
Cancellation request resolves no ownership; terminal/drained state proves one
commit, return, release, or containment transfer followed by the authenticated
`Discharge[T]` policy. Per-body abstract lock
summaries distinguish self/proven/potential/unknown cycles and compose through
verified imports rather than whole-program text scanning. GenerativeDomain
identities are introduced at their call boundary; every domain-bearing value
is constrained within the callback scope, including result, failure, capture,
storage, and concurrent escape paths.

```text
child_in_scope(Child, Scope)
child_capture(Child, Loan, Place, Backing, AccessMode)
child_joined_at(Child, Point)
scope_spawn_accepted_at(Child, Scope, Point)
scope_spawn_rejected_at(Work, Scope, Point)
child_deferred_at(Child, Scope, Point)
scope_slot_type(Scope, Child, ResultType, FailureType)
scope_slot_success_discharge(Child, DischargePlan)
scope_outcome_owns(ScopeOutcome, ScopeEvent)
scope_outcome_observed_at(ScopeEvent, Point)
scope_outcome_discharged_at(ScopeEvent, DischargePlan, Point)
scope_drained_at(Scope, Point)
inferred_shared_capture_bounded_by(CallableOrAdapter, Value, Scope)
crossing_requirement(Resource, ExecutionContext, CrossingFact)
lock_acquired_at(Lock, Guard, AccessMode, Point)
guard_backs(Guard, Place, Backing)
guard_released_at(Guard, Point)
no_suspend_value(Resource)
pending_sync(PendingSynchronization, Resource, Point)
channel_transfer(ChannelTransfer, Resource, FromOwner, ToOwner, Point)
channel_discharged_at(ChannelTransfer, Resource, Point)
permit_owner(Permit, Resource, Point)
happens_before(Point, Point)
lock_order_edge(LockPartition, LockPartition, Body, Confidence)
generative_domain_in_scope(GenerativeDomain, Scope)
value_carries_domain(Resource, GenerativeDomain)
```

Input verification rejects join without the matching scope/child, forged guard
release, transfer with zero or duplicate owners, cancellation-as-drain,
NoSuspend live at Await, incompatible scoped access, and stale lock/partition
generations before fixed-point derivation. It also rejects a generative domain
carried beyond its introducing scope, a spawn accepted and rejected together,
missing returned work on rejection, a child with neither/excess Join or Defer,
and an unobserved outcome without its authenticated per-slot `Discharge[T]` or
`Discharge[ScopeEvent[E]]`. Inferred shared capture is accepted through lazy adapter storage
only when the entire carrier chain is proven nonescaping from the backing scope;
the first return/durable-store/spawn/erase/FFI-retention edge rejects it.
