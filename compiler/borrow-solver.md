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
PriorBackedBy(place, Change input or directly held Look write token)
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

`PriorBackedBy(result, slot)` (FN2) is inferred by
`MirRelationInference.payloadObservation` only for a `MirViewReplace` payload
with proven entry lineage (`PriorPayloadOrigin`); any mix or derivation reads
as the token's exclusive borrow. A caller applies only the prior payload's
loans (`RelationDescriptor.priorPayloads`, BorrowCalls) and issues no loan of
the token place; the `.bki` carries it as its own atom kind (cohort
relation-3) and the importer verifies its signature like every atom.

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

### Retention into Change inputs (BA8)

Retention is `BackedBy` whose target is a Change input
([borrowing](../language/borrowing.md#retention-into-change-inputs)). It is
interpreted once, beside BA1's transfer definition, in `BoundaryRelations`:
`BoundarySignature.isRetentionTarget` and `isRetentionSource` (whole Change
target; whole Take or non-token Look source), `RelationDescriptor.retentions`
(the pairs), `isRetention`, validation (any other `BackedBy` form with a
non-result target is `BoundaryAuthorityMismatch`; the binder reports it as
SEM201 in `SignatureBinding`), `lending` (drops retention: it lends nothing),
`refines` (a stated retention is an upper bound) and `satisfies` (an
unspecified slot or callable contract reads no retention).
`BoundarySignature.conservativeRetentions` is the reading of foreign and
runtime-link imports: every Change input retains every Take and Look input.

- **Publisher (BA6, implemented).** `MirSummaryScheduler` completes body-derived
  relations through `MirRelationInference`, including retention into a Change
  input's reachable storage through retained locals and retaining calls, and
  each parameter invalidation event its calls cause (`InvalidatedBy(p, e(p))`,
  DG2, read through the one call-event reading `BorrowExports` authenticates,
  BORROW-PRECISION-001 T4.5). A Change input that is not a write token is a
  retention source for its allocation backing only (decision CRS1): the callee
  admits a stored value carrying that backing (`BorrowForwarding.retainedBacking`)
  and the caller retains `RetainedDependencies.AllocationBacking` of the
  argument, never its storage, views or captures.
  `HirRelations.inferRetentions` is not a production publisher. A stated
  relation is a ceiling checked against the completed MIR body; callers consume
  the admitted contract, including source-unavailable imported contracts.
- **Callee check.** `BorrowForwarding.rejectUnretainedStore` (run by `forwardLoans` for each entry) checks every store into a
  Change parameter's storage (through views, indexed places, write-token
  referents and retained locals): a stored loan whose source is not a stated or
  inferred retention source is SEM351. A view of the callee's own storage is
  never a retention source. Whether a store survives to an exit is one reaching
  walk from every exit (`MirStoreRecovery.survivesExits`): a walk that reaches
  the store, or one with no preserving mutation, decides it; otherwise the
  per-exit `originReaches` walks decide it (PERF-IDENTITY-001 T4.11(d)).
- **Caller.** `BorrowIssue.callRetentions` resolves each retention to the
  argument places (`viewedPlace`: an array element is its array;
  `MirFacts.mutatorRetention` for the intrinsic mutators), and
  `issueStoredLoans` (`RetainedInto`) puts the retained value's loans on the
  container, where they live until the container's last use. `forwardLoans`
  forwards retained loans to mutable targets, so a container moved or returned
  through a Take call keeps them.
- **Payloads.** `MirFacts.heldPayloads` is the one list of held payloads
  (tuples, views, List, SmallList and its iterator, OwnedArray, Box, Shared,
  Weak, Atomic); HIR relation types follow the same list. `Box.Create` and
  `Shared.Create` are a compiler-owned transfer (`BorrowCalls.ownerCreation`,
  `backed_by(result, payload)`); `List.Create` owns fresh storage. Raw-pointer
  loans travel only through fields, fixed arrays and owned arrays
  (`BorrowCollectedLoans.RawPointerLoans`).
- **Refinement.** A conformance that retains more than its slot states is
  SEM356; a function or closure coerced to a callable type that states less is
  SEM359. A closure's retention between its own captures stays inside its
  environment (`closureParametersAsEnvironment`) and is not part of the
  callable contract.

## Module map of the MIR borrow checker

The MIR side of the solver is split into one-responsibility modules
(BORROW-SPLIT-001, the audit's D3; `src/Buk.Mir/`, in compile order). The
stages pass the typed records of `BorrowModel` to each other.

| Module | Responsibility |
| --- | --- |
| `BorrowModel` | the fact records, the bounded recovery problem, `BoundaryLoanProgram` (built once per verification) |
| `BorrowPlaces` | value-to-place extraction, projections, carrier paths |
| `BorrowCalls` | what a call or a compiler-known view borrows and accesses |
| `BorrowAffine` | affine index facts and the changed-roots walk |
| `BorrowRecovery` | indexing, points, store graphs, reaching stores, stable owners, loan-origin recovery |
| `BorrowIssue` | loan issue per source form, capture dependencies, call retentions |
| `BorrowArguments` | the argument-authority facts of one call and its SEM125 (MIR066); the rule itself is `ArgumentAuthority` in `Buk.Base` |
| `BorrowForwarding` | forwarding along reaching stores and closure environments |
| `BorrowExports` | boundary export verification (relation re-inference, returned loans, events) |
| `BorrowAccesses` | access generation, kills, reservations and demands |
| `BorrowSolve` | the `Relations` input and solve of the generated accesses, and shared claims |
| `BorrowDiagnostics` | explanations, source origins, located rejections |
| `MirBorrow` | the facade: `verifyBoundaryLoans` and `boundaryConflicts` |

The fine split (story 2, BORROW-SPLIT-002) keeps every top-level function of
these modules at or under BA3's 150 lines. `FactProducerGateTests` (BORROW-OWNERS-007,
`Category=ArchitectureGate`, run by `check`) enforces it: no function of a `Borrow*`
module or `MirBorrow` over 150 lines (60 when nested), and exact ratchet allowlists
for the other fact producers' oversized functions and for every remaining catch-all
arm over an IR form (`FactProducerGateAllowlist.fs`). Producers classify calls and
passing forms through `BorrowForms` and select instructions through the total
selectors and traversals of `MirInstruction` and `MirTerminator` (`MirModel.fs`). Each large stage reads one per-function
context record (`AccessPass`, `LoanIssueContext`, `ForwardingContext`,
`ExportContext`, `BorrowValueRecovery`, `SourceExpansion`) and runs one function
per access family, source form or check, in the original order. `BorrowAccesses`
compiles before `BorrowSolve`, as D3 orders them: `BorrowSolve.solveAccesses`
runs `BorrowAccesses.generateAccesses`, then builds the relation input from its
accesses and demands and solves. One order still differs from D3: `compilerKnownLoan` sits in
`BorrowCalls` because recovery reads it. Other placements not named by D3:
`freshenAffineIndices` in `BorrowAffine`, `values` and `valuePlaces` in
`BorrowPlaces`, `captureAuthority` and `carriesImportedLoan` in `BorrowIssue`.
Deferred: the size-ceiling architecture test, and `MirRelationInference` and
`MirFlowVerification` using `BorrowPlaces` instead of their own place walks
(which needs `BorrowPlaces` moved above `MirRelationInference` in the fsproj).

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
loan containment; overlap plus live active/reserved loans derives conflicts.
The region, generation, mark and rewind relations above are design: the solver
does not implement them (see "Implemented solver input"). Obligation transfer removes the source carrier
and adds the target at that point. Invocation completion kills a reborrow unless
returned backing carries it.

**Coincident points (COINCIDENT-USE-LIVENESS-001).** One point is one
instruction. At a point, the loans issued there come first, then the loans'
uses, then the point's kill, then the point's own accesses. The rule is the
same in liveness, in the access and loan checks and in the witness search:

- A loan issued at a point is live at that point, so the point's own accesses
  meet it. Production issues an instruction's result loans at the following
  point, the next instruction's own point. A loan issued and killed at one point
  is live nowhere.

- A loan used at its own kill point is live on every point from its issue up to
  that point: the backward walk from its uses passes through the point. An
  access between the issue and the point that conflicts with the loan is
  reported, and the use at the kill point can be the conflict's witness.
- The kill ends the loan at its point, before the point's own accesses. A store
  that overwrites the carrier of a loan it uses, such as `cur = t` after
  `let (h, t) = cur.SplitAtMut(1)`, therefore does not conflict with that loan.
  Arguments of one call that conflict with each other are SEM125's, not the
  solver's.
- A use reachable only past the kill is a `DeadLoanUse`.
- The uses at a kill point are the instruction's value operands, through any
  carrier that holds the loan there: the stored local's old value
  (`s = Pass(s)`), a field's old value (`h.S = F(h.S)`), a method's receiver
  (`h.S = h.Pick(..)`) or a copy (`s = F(v)` after `let v = s`). Every kind of kill
  counts: a store's, a loop store's repeated issue (StoredInto), a scope end's.
  The instruction's implicit use, the local a field store writes through or a
  reclaim's backing, is its own effect and follows the kill
  (`BorrowAccesses.loanUses`, `usesBeforeKill`).
- Change reservations are the decided exception (C07): a reservation used at its
  own kill point is a `DeadLoanUse`, because a reservation must be active, not
  ending, to be used.

**Disjoint sibling authority.** A write through a carrier (`WriteThroughAccess`)
does not conflict with a live exclusive loan when that carrier holds another
exclusive authority, live at the write (a Change reservation only while active,
never while merely reserved) and containing the written place, that a
`DisjointLoans` fact proves disjoint from the live loan. The facts come only from
authenticated producers, the same ones the loan-against-loan check already
trusts (FN7): the item and the unvisited remainder of a partition cursor's
`Next`, split and `GetDisjointMut` halves, and boundary `disjoint` results that
`BorrowExports` authenticated. The write lands in the authority's part, which
the live loan does not cover. The rule matters because the coincident-point rule
keeps a cursor's remainder live up to the next `Next` that reads it, so a write
through an earlier item meets the remainder. An unknown loan in a fact is
`ContradictoryDisjointLoan` and discharges nothing; without a fact, with a dead
authority or through another carrier the write still conflicts.

The rule closes a production use-after-free. In `s = Pass(s)`, the call uses
the view and the store kills the loan the view's old value held. When the kill
came first, the loan was never live, so reallocating writes to the borrowed
list between the borrow and that statement were accepted.

Change reservation conflicts with transfer, write, invalidation, active
exclusive, and overlapping reservation; compatible shared reads may occur until
activation. Successful call entry activates. Failed argument evaluation does
not.

**Implemented solver input (BORROW-CORE-001 T2.5, decision FN4).**
`Relations.solve` reads points, edges, loans, uses, kills, Change reservations,
accesses, affine facts, disjoint loan pairs, same-authority pairs, shared strong
claims with their backings and releases, loan carriers, crossing evidence and
demands, suspension demands and the synthetic points. The region backing,
generation invalidation, arena mark, rewind and raw place-disjointness inputs
had no production producer and were deleted with their validation and error
cases, as was the loan origin wrapper, which always equalled the loan. Kept: the
boundary atoms `GenerationBound` and `InvalidatedBy`, the `GenerationBoundLoan`
kind and the `ResetAccess` and `RewindAccess` kinds, which the boundary-event
route of `BorrowCalls` can produce. `GenerationBoundLoan`'s one dedicated
conflict is with `ResetAccess`, which no current producer mints. A reset or
rewind at the boundary conflicts with live shared, exclusive and backing loans
and with its own invalidation and retention kinds; arena-generation reasoning
beyond that is design, not implemented.

**Write-through authority (BORROW-CORE-001 T2.2, C05).** A write through a
carrier (`WriteThroughAccess`) is authorized by the carrier's exclusive
authority, the written loan itself or an established alias of it
(`SameAuthorityLoans`), only while that authority holds at the write: a Change
reservation only while active, never while merely reserved or at its own kill
(C07); an ordinary loan while live there, or when it is used at the write's own
point, whose uses precede its kill (C06). A dead alias authorizes nothing.

**Budgets and metering (T2.6, T2.7; C08 to C11).** `Relations.solve` admits at
most 32,768 points, 131,072 edges, 2,097,152 input facts and 2,097,152 retained
facts (points times loans, reservations and shared claims), and 8,388,608 units
of worklist work; a value equal to its limit is admitted. A crossing is a typed
refusal, `RelationCapacity` (limit, maximum, observed), never an exception.
`BorrowSolve` raises it once as the request's capacity outcome
(`QueryCapacity` with key `borrow-relations` and a `CapacityLocation`: the
function's stable key and its source offset), which every route reports as
exit 4 (`CompilationCapacity`). The solve's `Work`, its worklist operations plus
the 64-bit words of its dense point-set operations, is charged to the function's
mir-work through the verifier's work check, one unit per `RelationWorkUnit`.

**Identities (T2.1, C04).** A loan id that occurs twice, in `Loans`,
`ChangeReservations` or across both, is a `DuplicateLoan`; such an id has no
kind or live set and takes part in no conflict. No input identity makes the
solver throw.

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
- **Copied descriptors.** A call whose result shares or is backed by a span or view argument
  of the result's own type (`let v = Pass(s)`) copies that descriptor. The result's carrier
  is issued again every loan the argument place carries at the call's read, that is every
  loan (not a carrier guard) whose carrier overlaps the place and whose store reaches the
  read (`carrierReaches`), at the call's store and ended where that store executes again
  (`BorrowIssue.copyReachingLoans`). The rule is applied where the call is collected and
  again, to a fixpoint, after collection (`issueCopiedDescriptorLoans`). A loop-carried value
  the backedge stores (`s = list.AsSpan()`) reaches the next trip's call, so `v` keeps `list`
  borrowed (LOOP-CALL-RESULT-ORIGINS-001). An earlier value of the place that a store
  overwrote before the call, or a store after the call that no path brings back, is not
  copied.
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
  sequencing temporaries and further borrowing calls. Closure captures contribute
  created and carried facts under BA2, whatever mode passes the closure. A
  transient borrow consumed by a nested non-borrowing call ends there; the
  current flow-insensitive carried-value scan can still conservatively reject
  an enclosing call (the f09/FR-08 precision limit).
- **Partitions.** `SplitAtMut`, `GetDisjointMut` and `Next` split each
  exclusive or backing loan of their source into disjoint children where they
  are evaluated and keep the parent: a child is one authority with its parent
  and ancestors, so a live child keeps the source borrowed. `SplitAtMut` and
  `GetDisjointMut` children also reborrow the partitioned span until a whole
  store of the span or its scope end. A store that recovers a partition result
  through an alias carries its children again.
  An exclusive subslice `(change s)[a..b]` reborrows `s` like any view of a
  view and keeps `s`'s origin. When the operand is itself a view evaluated in
  the same expression (the span of `(change array)[a..b]`), that view's loan is
  the one borrow of its source; the subslice lends nothing beside it.
- **Affine indices.** A local changed other than by its own stores (a `change`
  argument or capture) names no affine index. A loan whose affine index names
  a local that a store can change between the loan's creation and a use
  covers the whole indexed place.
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
  the old one. Negated, `or`, guard and value-expression pattern bindings end
  at their actual lexical boundary, authenticated by MirFacts' settled possible
  storage activations. Lowering omits only ends with no reaching activation;
  partially active joins do not move an end before a later use. Independent
  admission rejects an unauthenticated end or a fresh overwrite on any path.
  A pattern binding's exact name range survives into MIR local origins. A
  shared non-Copy binding aliases its payload place (BA10), so its storage end
  does not destroy the observed owner. Loan kills require all carrier roots,
  including derived carriers, to have ended; a surviving outer carrier keeps
  the loan live across a loop's next declaration.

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

## Summary production on MIR: the phase schedule (design, BA6)

Status: **implemented: relations (S1a) and access summaries (S1b).**
This section is part 0 of
[BORROW-OWNERS-001](../roadmap/slices/BORROW-OWNERS-001.md) and the phase
schedule that decision BA6 waits on. The slice landed in two parts. S1a made
MIR the sole producer of relation contracts (P2, P3, P3b, P3c, P6 for
relations, P8); S1b moved access summaries (P5, P6 for access with SEM201) and
deleted `FunctionSummaries.prepareAccess`. MIR is now the one producer of both
body-derived summaries. "Today" below describes the code before S1a; "As
implemented (S1a)" and "As implemented (S1b)" record where the code differs
from the design. Line numbers below are on `469f14ee`; the
audit's are on `076f5c1b`.

"Summary" means the two body-derived facts of a function: its result-relation
summary (`RelationDescriptor`) and its access summary (`AccessSummary`).
"Contract" means the summary a consumer reads, whatever produced it.

### Historical pre-S1a snapshot: producers and earlier consumers

The following table and empty-summary discussion preserve the pre-S1a audit.
They are not current producer or consumer descriptions. Current production is
the MIR schedule below, with the callable access reading corrected in S1b.

Producers (audit section 4.1, fact rows 1 and 4):

| Summary | Producer | Phase |
| --- | --- | --- |
| Result relation of a body or template | `HirRelations.normalizeProgram` (`HirRelations.fs:80`), through `inferRelations` (:196) and a whole-program fixed point (:1466-1486), called from `HirVerification.verifyCore` (`HirVerification.fs:84-96`) | HIR admission |
| Result relation of a specialization whose template relations are empty | `MirRelationInference.inferMaterializedRelationsWithWork` (`MirRelationInference.fs:1206`; "pinned" means non-empty relations, :1216-1223), called from `MirTransforms.instantiateWithWork` (`MirTransforms.fs:936`), `MirVerification.verifyUncheckedWithWork` (`MirVerification.fs:237`) and `MirAdmission.boundaryConflicts` (`MirAdmission.fs:171`) | MIR instantiation and verification |
| Result relation, re-inferred as a check | `MirRelationInference.inferWithCatalog` (the program's hoisted catalog), called by `BorrowExports.verifyBoundaryExports`; compared one way and skipped when the declared relations are empty | MIR verification |
| Access summary | `FunctionSummaries.prepareAccess` and its `inferAccessSummary` (`FunctionSummaries.fs:836`, :855), run by the binder after effect finalization (`Binding.fs:1367-1376`). It reads parameter modes at passes and callable contracts (`FunctionSummaries.fs:953-971`), no other callee summary, so it needs no fixed point. A stated ceiling replaces the inferred summary (:1099-1105) | end of binding |

Consumers that run before MIR verification, or that decide code shape:

| Consumer | What it reads | Where |
| --- | --- | --- |
| Argument passing in lowering | callee relations of direct, application and interface-slot calls | `MirLowering.lower`: `functionPassing` (`MirLowering.fs:3877-3930`) and `interfacePassing` (:165-181), applied by `lowerExpressionsWithLending`. A lent Look argument keeps its place unless a later argument names its root in a way that may write it (`mayWriteRoot`; a Change or Take pass of any projection of the root counts), a lent non-addressable Copy value gets a temporary, any other Copy argument is sequenced by snapshot. An argument that still names a place (a Change pass, a kept lent place, a non-Copy place, or the source place of a non-Copy compiler-known view formed at the consumer, such as `a.AsMutableSpan()`) opens an argument window (`MirReserveArgument` … `MirReleaseArgument`) when later arguments run code; `BorrowAccesses.addArgumentWindows` holds the place shared over it (BR-60 with FR-08) |
| ABI planning | each function's own relations | `AbiPlan.plan` (`AbiPlan.fs:51`; uses at :278, :537, :540) through `MirParameterPassing.ofFunction`, `ofImported` and `ofSignature` (`MirParameterPassing.fs:111-150`). Callable values and erased slots use `dynamicBoundary` (:159-170) and read no relation |
| Callable adoption (RE6, EL1a) | nothing body-derived | `BodyBinding.fs:877-882` (`adoptsKnownBody`): an adopted local is loaned conservatively. MIR reads a callable type through `CallableContract.callerRelations` (`MirFacts.fs:337-343`) |
| Callable refinement, SEM359 | the target body's inferred relations and access summary | `HirExpressionVerification.verifyExpressionWithFacts`, `callableBoundarySatisfies` (`HirExpressionVerification.fs:1112-1133`), reported at :1278-1286 |
| Conformance refinement, SEM356 | a member body's relations and access summary against its slot | `HirCallContracts.analyzeCalls` (`HirCallContracts.fs:3326-3349`) |
| Stated relation coverage, SEM358 | a pinned body's returns against its stated relations | `HirRelations.normalizeProgram` (`HirRelations.fs:1397-1435`) |
| Stated access ceiling, SEM201 | a stated ceiling against the inferred summary | `FunctionSummaries.inferAccessSummary` (`FunctionSummaries.fs:1088-1098`) |
| Header agreement | a body's relations and access summary equal its header's | `HirAuthority.extendPrimitiveAuthority` (`HirAuthority.fs:671-674`) |
| Projection | HIR body relations; bound access summaries | `Projection.projectModuleWithClosureAndSymbols` (`Projection.fs:71-88`). `PackageCompilation.projectPackageInterface` (`PackageCompilation.fs:46-51`) and `CompilerSession.PublicProjection` (`CompilerSession.fs:417-440`) project from HIR alone, without MIR |
| Borrow solving | callee relations and access summaries | `BorrowCalls.callable`: a local summary only when non-empty, an ordinary import's even when empty (H-07); `BorrowCalls.effectiveInterfaceRelations` |

Three readings of "empty" coexist: an empty local access summary means "use the
modes", an empty imported one means "no access" (`BorrowCalls.callable`, above);
empty template relations mean "infer again" at materialization
(`inferMaterializedRelationsWithWork`, above); empty declared relations skip
the MIR comparison (`verifyBoundaryExports`, above). `RelationDescriptor` has
an unspecified case only for bodyless callable contracts
(`BoundaryRelations.fs:253-262`), and `AccessSummary.independent` means both
"not stated" and "no access" (`FunctionSummaries.fs:1089`, :1102).

One more disagreement, read and not run: lowering decides the passing of a call
to a function application from the template's relations
(`MirLowering.fs:3897-3915`), while `AbiPlan.plan` reads the materialized
function's own relations, which `inferMaterializedRelationsWithWork`
re-infers when the template's are empty. When the template reads as
independent and the specialization infers a borrow (the H-10 family), the call
site was lowered as unlent and the callee is planned by address.

### As implemented (S1a)

Application snapshots use the scheduler's existing exact application-object memo.
In a catalog that may normalize constants, the first computation and snapshot
publication run in original application order. A row can then leave the always-visit
set only while that memo matches its current template relations: the corresponding
old call would return before substitution or normalization enters its owner. A
template's bottom, iterate, final or ceiling update schedules its rows again. Every
normalization-entering row retains all original ordered visits, including failed,
exhausted and zero-charge attempts. Constant-free catalogs preserve their existing
changed-member order; colliding identities retain the complete overwrite fold.
These scratch indexes live within one summary production and certify no MIR phase.
`summary-application-calls` includes memo hits and final contract publication;
`summary-application-elisions` counts omitted snapshot visits, not request work.

MIR admission shares complete Copy and cleanup root classifications within the
current verification invocation. The queries close over the actual immutable
effective type and fixed-array catalogs; cleanup retains its application and
constructor template fallback. Body-bound and concrete Copy answers remain
distinct. Each miss uses the existing ownership walk with fresh cycle tables and
the original per-root node and edge limits. Internal results from a cyclic walk
are never published, and a cached suffix cannot reduce another root's work bound.
The query handles are current-pass facts; retained Flow and borrow environments
keep their complete immutable meaning guards and contain no classification cache.

- **Producer.** `MirSummaryScheduler.produce`, called only by
  `MirAdmission.lower`, runs P3 per strongly connected component (callees
  first) from the bottom state (an owned result when the result needs a
  contract, else no facts), within a pass budget of places x places + 1, where
  places counts every member's input and result roots with each borrowed field
  path of their types and its prefixes (a bound of the lattice height: a fact
  pairs a result place with an input place, or a Change input with a retained
  input; RR-13); an exhausted component
  takes its conservative ceiling as Explicit. Each member's inference records
  the facts it read: every callee row it probed through its own boundary facts
  (found or absent, by object identity, with a call-reading memo of its own),
  the slot contracts and the conformances. A pass re-infers only the members
  whose recorded reads changed since their latest inference; the others would
  repeat it exactly, and a row is replaced only when its contract changes, so
  an equal contract cuts off its readers. Every pass therefore yields the
  iterates of a pass over every member, and a pass with nothing to infer still
  counts against the budget: the fixed point, the exhaustion outcome and the
  Verified/Unavailable classification are those of the full pass schedule,
  while a non-recursive member is inferred once (PERF-IDENTITY-001 T4.11(a)).
  The recorded reads are the dependencies of the MIR query family
  `Contracts(scc)`. It derives forwarded associated
  relations (P3b) once a conformance's members are final (a caller through that
  interface depends on those members) and writes every application's contract
  from its template's at its substitution (P3c). The P3c completion reads a
  Change input whose template type is a `requires T: Copy` parameter, and whose
  substituted type is a shared Copy descriptor or view struct with known,
  exclusively read-only carried paths, as a shared source of a read-only result.
  Copy duplicates its descriptor and preserves the backing dependence; exclusive
  access to the source slot does not strengthen its shared payload authority.
  Body inference uses the same classification and expands the precise carried
  field sources (RR-14, RR-15a). Writable or unresolved payload paths do not
  qualify for this completion and keep the exclusive reading.
  `HirRelations` keeps only type normalization and interface-constraint
  expansion; HIR holds no inferred relation.
- **Slot adoption.** A conformance member, or an interface default body, whose
  relations its source does not state takes its interface method's result
  facts when they cover its inferred ones (the export check's coverage rule,
  `BorrowExports.statedCovers`), so it refines its slot and is passed as the
  slot is; its retention stays its own (the former HIR rule, moved).
- **Contract states.** A side table `EventEffectAuthority.ContractStates`
  (captured in `MirAdmission.lower`) holds one state per body-bearing function
  and template, with exact coverage checked fail-closed at SemanticGeneric.
  Stated means non-empty relations for a local body and the published contract
  for a capsule template.
- **P2 without P4 (coordinator decision 1).** A call to a local body or
  template whose relations are not stated, and every application call, lowers
  its arguments with `MirParameterPassing.undetermined`, the generic-call-site
  form: a lend-capable Look argument keeps its place when no later argument
  names its root in a way that may write it (`mayWriteRoot`, a syntactic
  choice of the snapshot only), and a non-addressable Copy value is passed from
  a snapshot temporary (`MirSnapshotLocal`), so the argument rules (MIR066)
  read the value evaluated there. A kept place is sound because of the argument
  window, not because of `mayWriteRoot`: from its evaluation until the later
  sequenced arguments are evaluated the solver holds the place shared, so a
  write through any alias, a move, or a live exclusive loan of it there is a
  conflict (SEM202), and the callee reads the value the argument had when it
  was evaluated (G11, RR-06/RR-07). Passing is therefore final at lowering and
  P4 does not exist; `AbiPlan` reads the final contract.
- **P6.** At SemanticGeneric, every verification policy checks contract-state
  coverage, rejects an Unavailable access contract and requires an imported
  capsule template's published access contract to cover its body
  (`MirSummaryScheduler.verifyContractStatesWithWork`). Under Paranoid and
  Shadow, `verifyRederivationWithWork` also re-derives every Verified contract
  this compile produced (MIR062 when it differs; a member whose slot relation
  P3b derived after the member was final may equal either derivation;
  decision VC1-R: Production trusts the summary scheduler's own output), and
  `refinementViolations` reports SEM356 at a conformance member or default
  body that does not refine its interface method, and SEM359 at a function
  coercion's MIR point (the statement or argument that holds it) or at the
  closure a coercion creates; each dominates the verifier's invariant for the
  same refinement. `BorrowExports.verifyBoundaryExports` never skips an empty
  contract, rejects an Unavailable one (MIR062) and reports SEM358 at the first
  return that reaches a source outside a stated contract. The access part of
  SEM359 moved to P6 in S1b (below).
- **P8.** `MirAdmission.contracts` gives the `ContractTable` (every
  body-bearing function's relation contract and state, every conformance's
  associated relations); projection publishes it instead of HIR body relations.
  It must cover exactly the verified bodies and templates, hold no Unavailable
  entry, publish a stated contract as stated and cover every local conformance
  (BKI225 otherwise). Every host passes it; an interface-only projection lowers
  to MIR for it (decision 5). A host reads the table only from an admitted body:
  compilation reads it after instantiation verified SemanticGeneric;
  `PackageCompilation.projectPackageInterface` (interface publication without
  compilation) takes `MirAdmission.verifiedContracts`, the full SemanticGeneric
  admission under the request's verification policy; the session's public view
  (`CompilerSession.PublicProjection`, read by explanation and API comparison of
  modules whose bodies may still hold loan errors) takes
  `MirAdmission.checkedContracts`, P6's contract checks alone (state coverage,
  re-derivation under Paranoid, SEM356/SEM359), and publishes nothing.
- **Local values in inference (G2a).** `MirRelationInference.inferFrom` reads
  every local through one per-local join (RE1, an upper bound over every path):
  the origins and facts of all its whole stores (a parameter written in the
  body starts from its entry value), joined with what the body writes into it
  in place: field and element stores, retention calls, closure and deferred
  Change captures, and, for a place passed or captured by Change, any value that
  place held (`changeWriteFlows`, WC-15). In-place values may land in any part of
  the local, so they join it unprojected; whole stores project to the read path.
  A local one of whose values has no origin falls back to its facts. Element
  stores resolve nested element addresses to the array's root local. A closure
  literal carries what each capture carries (RR-10), and capture flows join only
  between captures whose types can carry. A callable-only parameter (a type that
  can hold a callable but no view or backing) is independent on entry: a
  supplied callable's environment is not read as a result source (stating that
  transfer is BA11's), and a callable-only result that carries nothing states no
  fact, so a slot that states none still covers it.
- **P5 deviation (S1b).** P5 ports the binder's mode-based access rule to
  MIR, with no fixed point, rather than D1's reading of callee access
  summaries; transitive access-summary narrowing is a precision proposal, not
  part of BM1.

### As implemented (S1b)

- **P5 deviates from D1's text (coordinator decision 3).** D1 describes P5 as
  `BorrowAccesses`' access generation iterated to a fixed point over callee
  access summaries, with loan recovery for local views. The implementation
  instead moves the binder's mode-based rule to MIR
  (`MirSummaryScheduler.witnessedAccesses`), which reads parameter modes at
  passes and callable contracts at callable calls and no callee summary, so it
  needs no fixed point and no component order. It covers: parameter-rooted
  places of loads (a field path, an element as its whole array, a view read as
  the view); passes by mode (a Look pass of a write token, or of a type that
  may be one, is a Change, OD2b); field, element and whole stores; defer
  captures by the same pass rule (a Look-captured write token is a Change: the
  second soundness correction, since the binder recorded it as a Look and a live
  shared view observed the deferred write); the accesses of a callable call's contract on the
  arguments it passes; mutating operators and exclusive borrows
  (`MirOperation.unaryChangesReceiver` / `binaryReceiverChange`, the binder's
  classification of MIR operators); retirement as a Take; a Take parameter's
  own root; paths cut at opaque storage; and each kind capped by its
  parameter's mode. Transitive access-summary narrowing through callee
  summaries is a precision proposal, not part of BM1.
- **Places through locals.** A compiler temporary stored once stands for the
  value lowering stored in it, so a snapshot argument or an element address is
  the place the binder saw. A source local (`let` or `var`) that may hold a
  write token stands for every place stored in it: a copied token writes its
  referent. This is the port's one intended difference from the binder, a
  soundness fix: the binder rooted accesses at parameters only, so
  `let y = x; g(y)` with a generic or token `x` recorded no Change of `x`
  (corpus `fail/memory-safety/write-token-forward-generic-let-alias.buk`). A
  copy of any other value carries no authority over its source; its read is
  recorded where it is copied.
- **States.** `MirContractStates.AccessState`: Explicit for a stated ceiling
  (a non-empty summary, since no source spelling states an empty one) and for
  a capsule's published template; Verified for every other body, template and
  closure thunk. An application's summary is its template's, instantiated
  (`AccessSummary.instantiate`). `AdmittedContract` carries the access summary
  and its state, and projection publishes it; BKI225 also rejects an
  Unavailable access state and a stated ceiling published as anything else.
  HIR bodies carry only stated summaries.
- **P6 for access.** In every policy a capsule's published summary must cover
  the consumer's derivation (MIR062: an invalid imported fact); under Paranoid
  and Shadow every Verified summary is also re-derived (MIR062 when it
  differs). At SemanticGeneric admission the order is: authority, refinement
  (the SEM rules below; a source contract error dominates verifier invariants
  by design), the structural verifier, the contract-state checks, then
  re-derivation, since inference presumes a well-formed body. Inside the
  structural verifier the order is: the header checks (MIR015 deferred-snapshot
  shape, MIR007 phase, MIR008 module name), SemanticGeneric materialization of
  the reachable applications, then the shape pre-pass (MIR021, PERF-VERIFY-001
  T3.11, `MirValueVerification.verifyShapes`) over every effective function,
  before program metadata is checked and before every flow, borrow,
  relation-inference and provenance producer of verification. Program-metadata
  facts (transfer placement, closure captures, type and call facts) are
  computed before it and zip no payload with its case's fields. So a forged
  malformed sum reports MIR021 unless an earlier check (authority, refinement,
  a header check) rejects it first; refinement walks such a body without
  zipping payloads and ends in a structured outcome (a test pins it). An
  accepted body passes all of them, so the order only decides which invariant
  a forged body reports first. Moving the shape pre-pass ahead of refinement is
  a PERF-IDENTITY-001 item (ruling R56).
  `refinementViolations` reports SEM201 at the first access outside a stated
  ceiling (`AccessOutsideStatedSummary`, located at its MIR point), SEM356
  when a conformance member's summary exceeds its interface method's stated
  one, and SEM359 when a coerced function's or closure's summary exceeds the
  callable type's stated one (formerly HIR's `callableBoundarySatisfies`).
  With no source-level rejection left, HIR admission's `HirRejection` folded
  into its invariant string and `HirSourceDiagnostics` was removed, and so was
  HIR conformance metadata's access clause (it gave HIR022 for a member whose
  stated ceiling exceeds its slot's; P6 reports SEM356).
- **Stated ceilings use the one admission table.** The binder admits a stated
  access clause by `AccessSummary.admits`, the table MIR and both `.bki`
  verifiers read: a Look parameter that is a write token, or whose type may
  become one (a type parameter, or an application of a constructor parameter or
  an associated type), may state a Change, so every ceiling MIR can need is
  writable; a Look parameter of plain data still may not.
- **Callable access consumers.** `BorrowCalls.appliedAccessSummary` reads a
  completed body-bearing local or ordinary imported function's summary even
  when it is empty: empty means no access. Foreign, runtime-link and concurrency
  boundaries, and bodyless callable contracts, fall back to parameter modes
  only when no stated summary is available. Missing body-derived facts are not
  independence.

### Contract states

Each summary of each function is in exactly one state:

| State | Meaning | Who can see it | How a reader uses it |
| --- | --- | --- | --- |
| Unavailable | No contract exists: a boundary without one (the access summary of a foreign, runtime-link or concurrency-primitive import; a callable type without facts), or a body-bearing function before its summaries are produced | any phase | Relations: the EL1 reading (`BodylessReading` through `BorrowClassifier`); for a path without a reading, every exclusive-capable source exclusively, as MIR loans a substituted generic path today ("Public boundary truth" above). Access: the parameter modes. Never independence |
| Provisional | An iterate inside one strongly connected component's fixed point | only the inference transfer functions of that component (P3, P5 below) | the lattice bottom; it cannot be stored in a function record, published or read by any other phase |
| Verified | Inference over the final body converged. **Verified-empty** is Verified with no facts | every phase after the producing one | exactly the facts; verified-empty proves independence (relations) or no access |
| Explicit | Stated in source (relation atoms, access ceiling), completed from a bodyless declaration's reading, or published by an imported producer | every phase | exactly the facts. A body is still inferred, and the inferred summary must refine the stated one (BA6: declared contracts are assertions) |

Representation: Unavailable, Verified and Explicit are one type in `Buk.Base`
beside `RelationDescriptor` and `AccessSummary`; the unspecified relation case
becomes Unavailable. Provisional is private to the MIR inference owner, so it
cannot escape by construction. A body-bearing export is published Verified or
Explicit, never Unavailable or Provisional (a projection invariant). Consumers
treat Verified and Explicit alike, so `.bki` needs no tag between them, and a
contract the change does not correct keeps its projection identity. How `.bki`
encodes Unavailable for access summaries is CALL-ACCESS-001's (slice M2)
decision; this schedule needs only that the reader keeps it distinct from
verified-empty.

### The phases

One package compilation (hosted by `PackageCompilation.compileLeafLibrary`,
`SourceFreeCompilation` and `CompilerSession`) runs these phases in order.
Phases P2 to P6 run inside `MirAdmission.lower` and the SemanticGeneric
verification that `MirAdmission.instantiateWithWork` starts with, so only the
admission owner constructs Verified contracts (BA4).

**Verification policy (decision VC1, amending WB3).** Every `MirAdmission`
transition takes the request's `VerificationPolicy` (`BUK_VERIFY`, read only by
`BuildRequest`) as an explicit parameter, passed by `CompilationDriver`.
Production verifies each function once, at SemanticGeneric (authority,
refinement, structure, borrow, flow, cleanup, P6 contract states), and trusts
the admitted transforms after it. One class is also verified at Specialized in
every policy: functions Selectable at SemanticGeneric that specialization
resolves Suspending, whose suspension facts first exist there
(`MirAdmission.verifyRewritten` over `resolvedSuspending`, rulings R63, R68,
R70). Instantiated and devirtualized bodies are covered by VC1-T and by
CONFREF1's refinement at admission (P6, BKI202). Paranoid also runs, fresh and
without reuse facts or certificates, the Instantiated, Specialized, Primitive
and CodegenReady verifiers, P6 re-derivation and per-pass LLVM verification. Shadow
runs Production's route plus those MIR checks and records their rejections
(`buk.ps1 test -VerifyShadow`); `shadow-assert`, which the S3 `tests` step uses
(decision CORPUS1), fails the request on one. A verifier exception inside a
skipped check is a finding under Shadow (recorded, or failing under assert);
cancellation and work capacity propagate. A Shadow compilation that wrote
records is neither memoized nor stored, so a later Shadow request writes them
again. Shadow covers the compilation driver's transitions; three entry points
run no Shadow re-derivation and record nothing: `MirAdmission.verifiedContracts`
(interface-only projection) and `MirAdmission.checkedContracts` (the session's
public view for explanation and API comparison) re-derive under Paranoid only,
and `MirAdmission.suspensionConflictsWithWork` (`bukc explain execution`)
reports suspension conflicts and drops the instantiation's recorded
rejections. S3's shadow-assert therefore guards compiled programs, not those
inspection routes. The checks Production skips charge
their own counter `verify-work` (capped at `MaxMirWork`), so mir-work and
capacity outcomes are identical across policies. The async planner's
suspension conflicts at Specialized are transform output and are reported in
every policy. Only SemanticGeneric admission reuses the previous candidate's
borrow and flow certificates (never under Paranoid); the `.bki` import is always
fully verified. Forged-input entries (`tryAdmit<Phase>Unchecked`) verify every
phase fresh in every policy.

| Phase | Work | Summaries it reads |
| --- | --- | --- |
| P0 Binding | Binding checks that need contracts read Explicit and Unavailable ones only: stated relations and ceilings, EL1 readings of callable types and bodyless slots (SEM355, SEM357), adoption. `FunctionSummaries.prepareAccess` is deleted; headers carry Explicit or Unavailable summaries | Explicit, Unavailable |
| P1 HIR admission | Well-formed explicit contracts and header agreement (`HirAuthority`, state and facts). `HirRelations.inferRelations`, its fixed point and its coverage check are deleted; SEM356, SEM358 and SEM359 leave HIR for P6. HIR027's argument check runs only on imported executable-capsule HIR, through the shared rule (next section); source HIR is left to MIR | Explicit, Unavailable |
| P2 Symbolic lowering | `MirLowering.lower` runs unchanged except for one thing. At a call whose callee contract is not final yet (a local body-bearing callee without an Explicit relation contract), a Look argument whose type can back a view (`lendCapable`, `MirLowering.fs:3865-3868`, over `MirParameterPassing.borrowCapable`, :38-48) is **pending**: P2 emits today's unlent lowering for it at its evaluation point (the snapshot or sequencing temporary, or nothing for the last argument) and marks that emission elidable, with the argument's source place and parameter index. Every other argument is final in P2 as today, including handle types (views, spans, pointers, heap owners, callables), which are never passed by address, and contract-independent sequencing such as non-Copy calls becoming invoke terminators (`MirLowering.fs:790-823`). Every other call is lowered as today: imports and Explicit callees are final, foreign imports are independent (`MirParameterPassing.ofImported`), callable values and erased slots are dynamic. The pending mark is a MIR form with an explicit classification at the canonical child traversal and in the verifier (BA3); SemanticGeneric verification never sees it, because P4 removes every mark first | Explicit, imported Verified |
| P3 Relation contracts | Strongly connected components of the local call graph (bodies, templates, conformance members, closure thunks; edges for direct calls and exactly resolved interface calls), in reverse topological order; per component, `MirRelationInference` iterated to a fixed point (below). A pending argument reads as what P4 would produce if the callee lends it: its place when addressable, otherwise a call-local temporary | final contracts outside the component; Provisional inside |
| P4 Passing finalization | Every pending argument is finalized from its callee's final relation contract with `MirParameterPassing.ofSignature`. When the contract names its parameter (by address), P4 elides the marked snapshot and passes the place itself if the argument is addressable; for a non-addressable Copy value the marked temporary stays, and for a last argument P4 adds the temporary at the call, which is its evaluation point. When the contract does not name it, P4 only removes the mark. The passing-dependent part of `lowerExpressionsWithLending` (`MirLowering.fs:834-883`) moves into this pass (moved, not copied); it runs inside `MirAdmission.lower`, before `MirAuthority.captureEventEffectAuthority` snapshots relations, access summaries and source points. The contract used here is the value `MirFunction.Relations` carries to `AbiPlan`, so a direct call site and its callee's ABI read one contract (an interface call reads its slot's contract, which the member refines) | Verified, Explicit |
| P5 Access contracts | The same components and order; per component, `BorrowAccesses`' access generation (without the solve) iterated to a fixed point over the finalized bodies, projected on parameter roots (below) | final relations; final access contracts outside the component, Provisional inside |
| P6 Verification | The borrow verification as today, on finalized bodies with final contracts, plus the checks moved from the binder and HIR, each located (below): SEM358, SEM201, SEM356, SEM359. Agreement: relations and accesses are re-derived from the admitted body and must equal its Verified contract (not one way, not skipped when empty), or be refined by its Explicit contract | final |
| P7 Materialization | Instantiation and specialization (below) | final |
| P8 Projection, ABI, tooling | Projection publishes the admitted contracts; `AbiPlan` and `bukc explain`/`facts` read them | final |

Why P3 reads pending arguments that way. A callee's contract names the
parameters its result can borrow. Only a pending argument (a lend-capable Look
argument) can be passed by address. If the contract names its parameter *i*,
P4 passes the addressable place, or keeps the marked temporary of a
non-addressable value, which is exactly what P3 read. If it does not name *i*,
the argument contributes no source whether it is snapshotted or not. So P3's
result does not depend on P4's decision, and P4 does not change any relation;
P6's equality check re-derives this on the finalized body.

Values keep their evaluation order. P2 already emits the unlent form at the
evaluation point, so an unlent argument is read before later arguments run,
as today. Eliding the snapshot of a lent place is value-equivalent only
because of the argument window (P2 without P4 above): rule 1 of the next
section sees the facts of one call, flow-insensitively, and misses a write
through an alias (a closure, a token, a `match` arm), so the solver holds the
kept place shared from its evaluation until the later arguments are
evaluated, and such a write is SEM202 there. A handle argument is final in P2 and is snapshotted
at its evaluation point whatever the callee's contract says, as today.

P4 only elides snapshots of places and adds a temporary for a last
non-addressable argument, so the reads of parameter places are unchanged,
and P5 may equally run before or after P4; it runs after so that the summary
is derived from the body P6 verifies.

Two predicates must not be confused. "Lend-capable" (`borrowCapable` and
`lendCapable`) says whether a Look argument's own storage can back a view, so
it decides by-address passing. "Lends" (`BorrowClassifier.Lends`,
`SemanticModel.fs:937`) says whether a value can carry a borrow at all, so it
decides relation sources: a view or span argument lends what it points to
without being lend-capable.

Relation inference reads no access summary (`MirRelationInference.fs` and
`HirRelations.fs` have no `AccessSummary` reference), and access projection
needs final relations for loan recovery, so the strata P3 then P5 are
well-founded.

P8 needs P2 to P6: the HIR-only projection paths
(`PackageCompilation.projectPackageInterface`, `CompilerSession.PublicProjection`)
lower to MIR first. The host passes the admitted contracts to projection as a
table of `Buk.Base` values keyed by function; `Projection.projectModuleWithClosureAndSymbols`
uses it in place of the HIR body relations (`Projection.fs:71-88`) and checks,
as BKI221 checks the HIR, that the table covers exactly the body-bearing
functions of the verified HIR and that each Explicit entry equals the declared
facts.

### No consumer observes a summary before MIR produces it

| Consumer | Phase | States it can see |
| --- | --- | --- |
| binder checks, adoption, SEM355, SEM357 | P0 | Explicit, Unavailable (no inferred summary exists yet) |
| HIR checks, HIR027 | P1 | Explicit, Unavailable |
| lowering of calls to final callees | P2 | Explicit, imported Verified, dynamic |
| lowering of calls to local inferred callees | deferred to P4 | Verified |
| relation inference | P3 | Provisional only inside its own component |
| access inference | P5 | Provisional only inside its own component |
| borrow solve, SEM125, SEM201, SEM356, SEM358, SEM359 | P6 | final |
| specialization contracts | P7 | final |
| projection, ABI, API diff, tooling | P8 | final |

The three non-monotone readings of "empty" listed under "Today" are replaced
by the states, and none of them can see a Provisional contract.

### Recursion and convergence

- Both lattices are finite. Relation facts range over result paths and
  parameter paths bounded by their types (cut at opaque storage and at
  borrowed leaves) and a finite set of atoms; access facts over parameter paths
  and five kinds, with the same normalization (element accesses name the whole
  array, as `FunctionSummaries.fs:880-885` does today).
- The transfer functions must be monotone in callee contracts: more callee
  facts never remove a caller fact. This is a stated requirement on
  `MirRelationInference` and on access generation, tested by the P6 agreement
  check and by a focused test that feeds a component its own fixed point.
- Iteration starts every member at Provisional, meaning no facts. A fixed point
  reached from the bottom by monotone steps is the least one, and it contains
  the facts of every terminating path; a path that only recurses returns
  nothing. Provisional emptiness is therefore never read as purity: nothing
  outside the component's transfer functions reads it, and the component is
  final before any other phase runs.
- The iteration has a budget, as the HIR fixed point has today
  (`HirRelations.fs:1466-1486`: members times sources plus one passes; failure
  is an invariant). Proposed: on exhaustion every member of the component gets
  its conservative ceiling (relations: the EL1 reading of its signature, which
  BA1 extends to transfer sources, with the RE1 exclusive list where EL1 rule 3
  would require an annotation; access: the parameter modes), and the body is
  then checked against it as against an Explicit contract. This is owner
  decision 2 below.

### Generic templates, specializations and capsules

- **Template contracts.** A template's contract is inferred in P3 and P5 on
  its symbolic MIR. Type parameters are classified by the MIR catalog's
  `isParameter`, so a value of parameter type keeps symbolic dependencies
  (BA1: Copy alone does not establish independence). Today
  `MirParameterPassing.borrowClassifier` passes `fun _ -> false`
  (`MirParameterPassing.fs:83-95`), the H-10 drift that GENERIC-CALLABLE-RESULT-001
  (slice B3) owns. P2 decides which arguments are pending with lowering's
  `lendCapable`, under which type and interface parameters are lend-capable
  (`MirLowering.fs:3865-3868`).
  The published generic contract is a function of the template body, its
  bounds and its callees' contracts, never of which applications this package
  materialized.
- **Specialization contracts.** An application's contract is the template's
  contract with the type arguments substituted: a pure function that the
  substitution-aware classifier evaluates (BA1: a source whose substituted type
  cannot carry a borrow, by `BorrowClassifier.Lends`, drops out; a view or span
  source never drops out). Every consumer computes the same value, and it is
  the one contract for passing, ABI and caller loans of that application
  (owner decision 3). P7 still infers each materialized body (the
  reverse-dependent worklist of `inferMaterializedRelationsWithWork`) and
  requires the inferred summary to refine the substituted one; a broader
  result is an invariant failure (MIR062), because the template contract was
  unsound. The rule "infer only when the template's relations are empty" is
  deleted. This removes the lowering/ABI disagreement described under "Today".
  Until then (GENERIC-CALLABLE-RESULT-001) an application's contract is the
  template's relations completed by the EL1 reading of the substituted
  signature for the result paths they leave undescribed. The completion runs
  only when the template has no relations or its result's borrowed paths
  depend on its type arguments; otherwise the template's relations (inferred,
  or pinned and checked against inference, over the same paths) are the
  contract, and a path they only back (a copied raw pointer) holds no borrow.
  The EL1 completion of a template that returns a product literal of its
  result type on every return is narrowed per top-level part
  (TEMPLATE-PART1): `MirTemplateResultFlow.partFlows` runs a conservative,
  flow-insensitive value-flow pass over the template body (unmodeled
  operations join one pool that every lent local reads), and
  `applicationRelations` drops each part atom's parameter source outside that
  part's flow, bounded by `BodylessReading.partBound` (the whole-result
  widening applied within each part, so each part's atoms sit on its part
  root and cover the places body inference names inside the part).
  `BorrowExports.verifyResultContract` checks each materialized
  application against the narrowed contract (MIR062).
- **Capsules.** An executable capsule's template reaches the consumer as HIR
  (`ImportedGenericHir`), is admitted and lowered, and its published contract
  is Explicit there. P3 and P5 infer on the consumer's lowering and P6 requires
  the inferred summary to refine the published one; a violation is an invalid
  imported fact that fails closed, not a located user diagnostic, since the
  source is the producer's. The published value, not the local inference, is
  what passing, ABI and loans read, so a consumer's contracts do not depend on
  its own re-inference. Native-only imports keep the producer-trust boundary of
  [projection interface](projection-interface.md): their published contracts
  are read as they are.

### Accesses mapped back to public sources

P5 generates accesses on MIR places rooted at locals and projects them on
parameter roots:
- a parameter's own place maps to its root (the receiver first, as
  `MirParameterPassing.ofSignature` numbers roots);
- a local view, alias or carrier maps to the sources of the loans it carries,
  found by loan recovery (`BorrowRecovery.recoverBorrowValues` and
  `expandLoanSources`), with the view's
  projection appended where the loan is a place borrow; an access through a
  write token lent by Look is a Change of its referent (OD2b);
- in a closure thunk, an access to an environment field maps to
  `EnvironmentRoot`; the enclosing function applies the thunk's summary at the
  callable call (`AccessSummary.environmentAsFirstParameter`, and
  CALL-ACCESS-001 for callable calls, H-08) and maps the captured places as
  above;
- a caller's access through a returned borrow is the caller's own; the
  callee's contract carries it as a relation, not an access;
- a Take parameter records Take of its root, as the binder does today
  (`FunctionSummaries.fs:915-931`); Invalidate and Retain come from the
  corresponding events, which nothing infers today;
- paths stop at opaque storage, as `FunctionSummaries.prepareAccess`'s
  `normalize` does today (:891-913); that normalization moves to P5;
- an access whose place cannot be mapped widens to the whole root with its
  kind; it is never dropped (BA3). It replaces the drop of an unprojectable summary path in
  `BorrowAccesses.addArgumentAccesses` (audit section 4.3, lines 4492 and 4562 on
  `076f5c1b`).

### Source origins

Every Verified fact keeps witness origins, the MIR source points of the
returns and accesses that produced it, in a table owned by the admitted MIR.
The table never projects (see "Meta boundary"). The moved checks are located
through `SourcePoints` and `BorrowDiagnostics.locate` and reported by
`MirSourceDiagnostics`, which takes over the SEM356, SEM358 and SEM359 mapping
of `HirSourceDiagnostics.fs:24-46`:
- SEM358 at the return outside the stated relation;
- SEM201 at the access outside the stated ceiling;
- SEM356 at the conformance member;
- SEM359 at the coercion (the function address or closed thunk).

Materialization must keep a template's source points, so a P7 agreement
failure names the template's return. Explanations read the witness table.

### Validation that stays

BA6 deletes competing production algorithms only. These stay: HIR admission
of well-formed inputs and authority; header agreement; the input verification
of "Verification firewall"; P6's agreement and refinement checks; capsule
re-verification; the MIR verifications after each transformation
(Instantiated, Specialized, Primitive, CodegenReady), which re-check that no
transformation widened a body beyond its contract.

### What BORROW-OWNERS-001 deletes and moves

- deleted: `HirRelations.inferRelations`, its fixed point and coverage check
  (`normalizeProgram` keeps its non-inference normalization);
  `FunctionSummaries.prepareAccess`; the "empty means infer" rule of
  `inferMaterializedRelationsWithWork`; the one-way, skipped-when-empty
  comparison in `BorrowExports.verifyBoundaryExports`;
- moved: the passing-dependent argument lowering of `MirLowering` into P4;
  SEM201 from the binder and SEM356, SEM358 and SEM359 from HIR into P6;
- new: the contract-state type, the component scheduler (one owner, called
  only by `MirAdmission.lower`, compiled after `BorrowAccesses`), the witness
  table and the projection input table.

## Argument authority below HIR and MIR (BORROW-OWNERS-002 placement)

Status: **implemented** by [BORROW-OWNERS-002](../roadmap/slices/BORROW-OWNERS-002.md)
(`src/Buk.Base/ArgumentAuthority.fs`); "Today" below is the state it replaced, and
"As implemented" records where the implementation settles details the design left open.

### Today

Four implementations (audit sections 4.1 and 9.2):
- the binder: `ArgumentBinding.conflictAt` (`ArgumentBinding.fs:357-368`) over
  source names and field paths, called by `bindAll` (`BodyBinding.fs:3509-3566`),
  which alone maps a Look write token to Change (:3521-3522);
- HIR027 in `HirOwnershipVerification.ownershipExpressionWithFacts`
  (`HirOwnershipVerification.fs:498-554`), the same rule over `LocalId` and
  field or index projections;
- MIR033 in `MirFlowVerification.callAuthority` (`MirFlowVerification.fs:382-475`),
  a one-point `Relations.solve`;
- MIR066 in `BorrowArguments.checker`: `rejectLentChange` and
  `rejectArgumentBorrows`, the only
  check that sees borrows created during argument evaluation; and the imported
  carried-loan check `rejectCarriedArgumentLoans` (formerly
  `conflictingArgumentAuthority` in `forwardLoans`).

`Buk.Mir` depends on `Buk.Semantics` (`Buk.Mir.fsproj`), so HIR cannot call a
MIR module, and `Relations` and MIR's `Place` live in `Buk.Mir`
(`Relations.fs:73-81`).

### Placement

The rule is one module, `ArgumentAuthority`, in `Buk.Base`, compiled after
`BoundaryRelations.fs`. It is generic over the layer's place type and takes
the layer's overlap predicate as an argument. `Buk.Base` is the lowest layer
that has its inputs (audit section 9.8), and this is the pattern that
`BodylessReading` already follows: a generic algorithm in `Buk.Base`
(`BoundaryRelations.fs:990`), fed per layer through `BorrowClassifier`
(`SemanticModel.fs:884`). The write-token fact comes from each layer's
`BorrowClassifier` (`writeToken`, `SemanticModel.fs:956-957`); the Copy fact
from the layer's Copy adapter, which BORROW-OWNERS-005 consolidates.

### Facts and the rule

Each argument contributes facts, in evaluation order:

| Fact | Authority |
| --- | --- |
| a lent place: Change | Exclusive (reserved until call entry) |
| a lent place: Look of a write token | Exclusive (OD2b) |
| a lent place: Look of a non-Copy value, or of a Copy value the callee lends (kept place) | Shared |
| a lent place: Look of a Copy value the callee does not lend, or a non-retiring Take of a Copy value | SharedCopyRead (snapshotted) |
| a lent place: retiring Take | Moved |
| a created borrow: a compiler-known view, a borrowing call's result (by its callee contract's atoms), a closure capture (BA2: Look shared, Change exclusive, retiring Take moved) | Shared, Exclusive or Moved, marked created |
| a closure's `[copy x]` capture (a non-retiring Take of a Copy value): no created borrow; its read is the capture's nested pass (last row), and the copy still carries its value's loans (next row) | none created |
| a carried loan: a loan an argument value already carries | its loan kind, marked created (BA2 treats it uniformly) |
| a nested pass inside the argument's evaluation, or of a compiler-known view formed there (`W(a.AsMutableSpan())`) | its authority (the view's borrow of its source), marked transient |

Two facts over overlapping places conflict when, for an earlier fact *e* and a
later fact *l*:
1. *e* is Exclusive and *l* is not SharedCopyRead; or *e* is Moved; or *l* is
   Exclusive or Moved and *e* is not SharedCopyRead (the reservation rule the
   binder, HIR027 and MIR033 implement today, with the write token added); or
2. either is created and either is Exclusive or Moved (the rule MIR066
   implements today, BA2).

A transient fact is checked against earlier non-transient facts only and is
not kept for later arguments (the binder's `nestedPassedPlaces` check,
`BodyBinding.fs:3536-3556`). Rule 1 applies to a transient *l* only when *l*
is Exclusive or Moved, or *e* is Moved: a nested shared read during an
earlier Change reservation stays legal (two-phase reservation,
[borrowing](../language/borrowing.md)), so `x.Grow(Len(x))` is admitted as
today. A transient created borrow still conflicts through rule 2. The rule returns the conflicting pair; the caller
locates SEM125 at the later fact. `f(w, w)` with a write token `w` is rule 1
(Exclusive, then Exclusive).

### Callers

- **MIR, `BorrowArguments`** (module 7 of the D3 split): the one producer of
  the user diagnostic SEM125. Facts come from P4-finalized arguments (a kept
  place is lent), created borrows from loan issue and recovery with final
  contracts, capture loans (BA2) and carried loans. Overlap is
  the affine overlap `Relations.placeOverlapsWith`
  (`Relations.fs:259`, private today; the public `placeOverlaps`, :346, passes
  no facts), exposed for this caller. It replaces `rejectLentChange`,
  `rejectArgumentBorrows` and `rejectCarriedArgumentLoans`.
- **MIR033**, after every transformation: lent facts only, an invariant; it
  replaces the one-point solve in `MirFlowVerification.callAuthority`.
- **HIR027**, on imported executable-capsule HIR only: lent facts from
  `rootPlace`, write tokens from the HIR classifier
  (`HirTypeDefinition.borrowClassifier`), closure-literal captures and
  compiler-known views; created borrows of calls only from Explicit or
  imported contracts, since after BA6 HIR has no inferred ones; a Copy Look
  argument is SharedCopyRead, since HIR does not know whether the callee
  lends it. It is a partial firewall: a conflict it finds is an invalid
  imported fact that fails closed, and MIR repeats the check with every fact
  after lowering. It does not run on source HIR: today a HIR027 rejection
  becomes an internal failure (`HirOwnershipVerification.fs:552`,
  `HirSourceDiagnostics.fs:21-53`), and without the binder's check it would
  pre-empt MIR's located SEM125.
- **The binder: no caller.** `ArgumentBinding.conflictAt` and its SEM125 are
  deleted, as BORROW-OWNERS-002's scope says; argument binding keeps only the
  state that implicit-argument selection needs (`implicitCandidates`,
  `ArgumentBinding.fs:386-395`). The wording of audit sections 5.6 and 9.8
  ("the binder, HIR027 and MIR call it") is settled in favour of the spec's scope: the binder
  cannot see created borrows of inferred callees, and a second user-facing
  producer is what BA4 removes.

Per-layer adapters (place extraction and overlap) are explicit and tested for
agreement (BA4) on identical inputs: one focused test gives the HIR027 and MIR
adapters the same capsule bodies whose conflicts need only lent facts and
Explicit contracts, and requires the same facts and verdicts. Conflicts that
need inferred contracts are MIR's alone. A second test shows that a SEM125
corpus program, with the binder check removed, reports MIR's located SEM125
and no HIR027.

MIR locates SEM125 at the call's source point, as MIR066 does today
(`BorrowArguments.checker`). Binder-located cases whose diagnostic sat on an
argument token move to the call; BORROW-OWNERS-002's acceptance lists them
(owner decision 7).

### As implemented

- **Rule.** `ArgumentAuthority.firstConflict` takes the facts in evaluation order
  and the layer's overlap predicate and returns the first conflicting pair; the
  rule table above is `ArgumentAuthority.conflicts`, total over the four
  authorities.
- **MIR facts** (`BorrowArguments`): per argument, the transient facts of the
  passes nested in its evaluation (through children, sequencing and argument
  temporaries, and invoke predecessors), its created facts (compiler-known views,
  borrowing-call results by their lending relations, closure captures with BA2's
  modes whatever mode passes the closure), its carried facts, then its lent fact.
  A transient walk rooted at a local's load gives the same facts for every load
  of that local, so it is computed once per function (`memoizedWalk`); a reused
  walk repeats its cyclic-temporary report (PERF-IDENTITY-001 T4.11(d)).
  A Look argument is Shared when its value is non-Copy or the callee receives it by
  address (`MirParameterPassing.ofSignature`), otherwise a Copy read. Places are
  `BorrowAffine.argumentPlace` (fields and fixed-array elements, which the binder's
  check also distinguished); overlap is `Relations.placeOverlaps`, without affine
  facts, as strict as the deleted binder check. A view consumed by a nested call
  that returns no borrow has ended and gives no transient created fact. This
  does not promise flow-sensitive elimination of carried facts; f09 retains
  the explicit FR-08 conservative limitation.
- **Carried facts** (D-1) are every loan whose carrier the argument's value names,
  carrier guards included, raw-pointer loans excluded, so a loan held in a local or
  captured by a let-bound closure meets the rule and is SEM125 at the call, as a
  closure literal's capture is. A closure literal also carries the loans of the
  places it captures, whatever mode passes it (BA2, R2), so a view captured beside
  a Change capture of its source is SEM125. Like the rule they replace, they are
  flow-insensitive.
- **Refinements of the rule table** (`ArgumentAuthority.conflicts`): rule 2 does not
  apply when the earlier fact is a Copy read (its copy was taken before the later
  borrow existed; lowering snapshots a Copy argument unless it keeps a lent place,
  and a kept place is held shared by its argument window until the later arguments
  are evaluated); one argument's lent place never meets the borrows its own value
  creates or carries (two borrows it creates still meet); two carried facts never
  meet, since the solver already admitted them live together. An erased-interface
  pack lends the packed place, and a read through a checked element view (a
  dynamically indexed `change v[i]`) lends that element. This argument adapter
  supplies no affine facts: unproved dynamic indices overlap (SEM125), while
  distinct constants can be disjoint. Affine `i`/`i + 1` precision is deferred
  here even where other solver operations can prove it.
- **MIR033** reads the same lent authority (`ArgumentAuthority.lent`) over
  its own place walk without passing facts, so a Copy Look is a Copy read there;
  MIR066 runs first in each function's verification and its located SEM125 wins.
- **HIR027** checks lent facts only, on imported capsule bodies
  (`importedGenericBodyWithFacts`); created facts are left to MIR, which repeats
  the rule with every fact.
- **Take accesses** (D-2, `BorrowAccesses.takeAccess`): a retiring Take of a named
  place moves it, a non-retiring one reads it, and a Take of a computed value
  transfers the value and what it carries (BA1) with the authority
  `BorrowClassifier.authority` gives it, never a move of the place a view of it
  names; a value whose borrow shape substitution decides still moves the place.
- **Materialized generics** (D-5): an application's body is checked like any other
  function, so a token passed twice in `Forward[MutableSpan[u8]]` is SEM125 located
  at the conflicting call inside the template in the same package; for an imported
  executable capsule it is the consumer's own diagnostic (the capsule is valid; the
  conflict comes from the consumer's type argument).

## Write-token reach: the shared downgrade (BORROW-OWNERS-003)

OD2b: a directly held `MutView` or `MutableSpan` passed by Look lends exclusive
referent authority; a token reached through shared access to a containing value
(a Look parameter or capture that is not itself a token, an immutable `let` or
`use` local that is not a token, a field, element or referent read through a
`View` or `Span`) is a shared downgrade. It has no write authority and regains
none through aliases, generics, callables or `.bki`.

### As implemented (S3)

- **One definition.** `TokenReach` (`src/Buk.Base/TokenReach.fs`) closes a
  body's downgraded locals over its stores and answers any value's reach
  (`Direct` or `Shared` of a `SharedTokenSource`) through a layer's step view
  (`Local`, `Through`, `RetiringTransfer`, `Join`, `SharedViewRead`, `Fresh`)
  and holder view (`LookHolder`, `ImmutableHolder`, `UniqueHolder`). Field and
  element stores, non-Copy aggregate-constructor components, and lowering
  temporaries (including a MutView field-store carrier and a match result) carry
  the reach they read. Contextual Copy stores are omitted because the copied
  descriptor has independent storage; reads through a shared View or Span still
  downgrade through the shared-view step. A store moves only with retirement
  evidence: MIR's transfer marker, emitted for projected patterns only by
  authenticated aggregate retirement or explicit `take`, and HIR's explicit
  whole-local transfer or existing authenticated tuple-binding retirement.
  Binding a pattern alone or retiring its owner later elsewhere in the body is
  not move evidence. An immutable non-token pattern binding is an immutable
  holder, as a `let` is (D-5).
- **MIR is the producer of the user diagnostic.** `BorrowTokenReach` adapts a
  `MirFunction` (instance types, so a `T := MutableSpan` parameter is a direct
  token and a `Holder[T]` Look parameter a shared holder) and
  `MirBorrow.verifyBoundaryLoans` asks it for the first write-authority use of a
  Shared token before the conflict solve: any pass or capture (Look lends it
  exclusively; Change and Take give its write authority), `SplitAtMut`,
  `GetMutChecked`, `GetDisjointMut`, an exclusive subslice, mutable iteration,
  a field or payload store through a MutView, `Set`, `Replace`, and a mutable
  span element store. It is SEM202 (`SharedTokenWrite`),
  located at the use, and the message names the shared source. Holders come
  from the source's `let` and `use` locals and pattern bindings
  (`BoundaryLoanProgram.DeclaredLocals` and `PatternLocals`, the latter from the
  authority-bound `MirBody.SourcePatternLocals`; a generic application's are its
  template's, mapped through the authority-bound `MirBody.ApplicationLocals` at
  every phase, decision APPFACTS1), so a lowering temporary is never an
  immutable holder. Reads stay open: a
  downgraded token is read through its shared form (`AsSpan()`, `GetChecked`,
  `Count`).
- **The binder decides nothing.** `sharedDowngrade`, `sharedContainer`,
  `markReachedAuthority` and `LocalBinding.SharedDowngrade` are deleted, and
  with them M8's `sharedParameters`/`sharedRoots` in `BorrowAccesses`;
  `addLentTokenWrite` only adds the lent token's write access. The binder's
  descriptor mutability rule stays: replacing a token requires Change and
  consuming it requires Take. Directly held `let` and Look tokens can split,
  index and update their referents under OD2b. `GetDisjointMut` outside Std.Kernel (the Std function taking `change span`)
  needs a mutable receiver place: SEM202 instead of the infrastructure HIR026
  an immutable receiver used to reach.
- **D-2.** A Look pass or capture of a Shared token is SEM202 whatever the
  callee's summary says: a downgrade has nothing exclusive to lend. Generic
  instances now agree with concrete code.
- **D-3.** A retiring transfer (`let n = m`, a struct, tuple or case field, an
  assignment, a return) is a move access of its place, so a live loan of the
  moved token meets the move. An owned array is exempt: its heap elements stay
  put, and the loans of its backing follow it to its new owner, so a write
  through the new owner under a live view still conflicts
  (`owned-array-move-live-view-write`) while reads beside the view are fine.
  `Channel.Create` relies on the exemption (its ring's raw pointer loan stays
  live across `Storage: take slots`).
- **D-4.** A `let` of a borrowed root is a borrowed alias in MIR lowering too
  (non-retiring). A Look parameter of a type parameter is borrowed like a
  non-Copy value (`HirBorrowedFacts`, `MirCleanupVerification.borrowedLocals`)
  unless a `requires T: Copy` bound proves it Copy: a binding of a Copy value is
  a copy. A `let` alias of a write-token local is an exclusive reborrow of it
  (`MirFacts.lendsHeldWriteToken`, as a token read out of a held field is), so
  the alias and its root never write while the other's views are live, and two
  lent arguments naming one token through an alias meet the argument rule
  (SEM125).
- **D-5.** The immutable-holder rule applies in generic instances too.
- **D-6.** A raw pointer made by `AsPointer` of a downgraded token is the unsafe
  block's obligation (for BORROW-RE-REVIEW-001).
- **Lowering.** A field store through a MutView held in any holder materializes
  the MutView as the store's root carrier, so the store is a use of the token.
- **Capsules.** `HirOwnershipVerification.verifySharedDowngrade` runs
  `HirTokenReach.firstSharedWrite` on imported executable-capsule bodies
  (`importedGenericBodyWithFacts`, S2's gate): HIR086 fails closed
  (`SharedDowngradeTests` checks HIR086 and MIR agree on the same bodies). Each leaf
  of a written value that reads a local stored whole more than once is left to MIR by
  name (`TokenReach.reachOmitting`, decision TOKEN-REACH-DEFER1): only MIR has the
  reaching definitions it is read through. The value's other leaves are still decided
  by HIR, and `SharedDowngradeTests` pins the split.

## Owner decisions for BA6 and story 2

| # | Decision | Recommended default |
| --- | --- | --- |
| 1 | Ratify BA6 with this schedule (P0 to P8, the four states, strata P3 then P5) | ratify |
| 2 | When a component's fixed point exhausts its budget | the conservative ceiling (EL1 reading with the RE1 list; parameter modes), checked like an Explicit contract, instead of today's invariant failure |
| 3 | Which contract an application's call sites, ABI and caller loans read | the substituted template contract; inference of the materialized body is an agreement check only. Using refined contracts for caller loans later would need P4 to run after materialization |
| 4 | SEM125 only from MIR | accept: the binder check is deleted; a program with an earlier binder error no longer also reports SEM125 |
| 5 | Projection needs MIR admission | accept: interface-only paths lower to MIR first; measure with `pwsh ./tools/buk.ps1 scale` in BORROW-OWNERS-001 |
| 6 | `.bki` and the states | Verified and Explicit are published alike, so uncorrected contracts keep their identity; a body-bearing export is never Unavailable; the Unavailable encoding for access summaries follows CALL-ACCESS-001 |
| 7 | SEM125 locations once MIR is the only producer | the call's source point; binder cases located on an argument token move and are listed. A per-argument origin mechanism can follow if the moved locations read badly |
| 8 | Differences from today's four checks under the one rule | accept, each with a corpus case: a nested non-retiring Take of a Copy place after a Change (the binder rejects today), a lent Look beside a non-retiring Copy Take (MIR066 rejects today), and an earlier nested Change followed by a later lent Look, `f(g(change x), x)` (MIR066 rejects today, ignoring order); all three are sound under the two rules |
| 9 | A capsule whose body does not refine its published contract | fail closed as an invalid imported fact, not a located user diagnostic, since the source is the producer's (relations: BKI253 from P6's capsule check before the borrow verifier, BP-R170) |
| 10 | Dependence on BA1 | template contracts, the budget ceiling and specialization substitution rely on BA1's symbolic transfer dependencies; ratify BA1 before BORROW-OWNERS-001 starts |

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
a child loan; authenticated join/scope drain does. A structured child's captures
are loaned once, by its child reservation: the capture walk that carries closure
loans through values (BA2) stops at the child start, so the Work a
`NotStarted`/`Capacity` result hands back, a scoped value of the scope body,
carries no second loan of the same capture. The reservation holds both the
captured place and the loan the captured value carries (a span's array), so a
later write or reassignment of either meets it. Both kinds of reservation last
until Scope joins the child, after the scope body returns: an exclusive one has
no completion, and a shared one is used by every later access, loan or
reservation of an overlapping place in the body, not only by later uses of the
captured place. A Take-captured value hands the child the loans it carries,
which the child holds the same way. Because Scope joins after the scope body
returns, the child outlives the function that starts it: every place the child
borrows (a Look or Change capture's place, the loans a capture carries, a
Take-captured parameter value's incoming borrow) must be a Look or Change capture
(or the incoming borrow of any capture) of a Std.Thread scope body that starts the
child on its own scope parameter (the fact `MirFacts.structuredScopeBodies`, which
follows a closure literal only through locals stored once and read once; the rule
`BorrowAccesses.rejectEscapingChildBorrows`). A body-local, a Take or copy capture of
the body (a value in the body's frame), or a helper's local or by-value parameter
escapes (SEM351, G1b). Fail-closed, also SEM351: a helper that receives the scope and
starts a child borrowing any of its parameters (no boundary relation yet says that a
scope retains a helper's parameter), and a closure that starts a child on a scope it
did not receive as a Scope body (an inner body on the outer scope, a closure run
through a wrapper), even when the borrowed place outlives the join. Runtime Scope children (`MirScopeSpawn`) are not covered: their
direct work completes inside Spawn. A closure stored into a carrier holds its
Look and Change captures through capture loans issued at the store. Every other
closure literal accesses its captures where it is evaluated (BA2), whatever
then holds the closure (an argument, a wrapper call or a Runtime Scope child,
`MirScopeSpawn`, whose direct work completes inside Spawn): a Look capture
reads its place there, a Change capture writes it and a retiring Take capture
moves it,
so a loan of the place that is live across that point conflicts, including one
issued before the call. Captures are per variable: a closure that writes `p.B`
captures `p` and meets a live view of `p.A`. Guard release kills every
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

## Pinned assumptions of the exits (BORROW-CORE-001 T2.8–T2.11)

These are sound today by an argument, not by a derived fact. Each is pinned by an
executed test, so the assumption cannot change silently.

### Resume policy (C21)

`BorrowSolve.productionResumePolicy` is the one production suspension-resume
policy, `SameExecutionContextSameNativeThread`: every resume stays on the
suspending native thread, so `NoSendRequired` and `ThreadLocalRequired` demands
hold without further proof. This is a dormant assumption about the runtime, not a
fact the compiler reads: it is valid only while `Std.Runtime` admits one worker
(`MaximumSupportedWorkers = 1`, enforced by `RuntimeConfig.Create`). The tripwire
test in `BorrowRelationTests` parses `lib/Std.Runtime/src/runtime.buk` with the
compiler's parser and fails when the bound changes or the guard disappears.
Deriving the policy from runtime facts belongs to the async sprint that
introduces multi-worker execution; a compiler↔Std.Runtime fact contract ahead of
it and of the Std rewrite is rejected.

### Shared claims per local (C19)

`BorrowSolve.collectSharedClaims` keys claim identity by local: a later
`Shared`/`Box`/`List`/`OwnedArray` store into the same local replaces the
local's claim (`addSharedClaim`, last store wins), so the claim is not per
reaching definition, and a view could name the backing of a later definition.
That is sound today because no backing-only view exists: a view of a stable
backing (`Get`, `AsSpan`, `MirSharedGet`) issues a loan of the owning local
together with the backing loan, and that loan conflicts with the store,
release or move of the local that a wrong-allocation reading needs. The
two-allocation pins hold this: `tests/corpus/fail/borrow-core-exits/c19-reassigned-box-old-view.buk`
and its OwnedArray twin are SEM202 at the reassignment, and their valid
neighbours (`run/borrow-core-exits/c19-reassigned-*-fresh-*.buk`, a view taken
from the reaching definition) run. The Sprint 1 census has no claim-loss false
rejection, so the identity is not repaired; a backing-only view form, or such a
census row, needs claims per reaching definition first.

### Cancellation place cleanups (C20)

Cancellation adds no borrow points: the place cleanups a suspending invoke's
cancellation runs (`MirStaticPlaceCleanup`, `MirIntrinsicPlaceCleanup`,
`MirCallablePlaceCleanup`) are not planned points, and their registrations add
no access summary (`MirSummaryScheduler.witnessedAccesses`). They need none,
because they cannot target a place another loan or a caller can observe:

- They have one producer, the canonical rollback origins of the invoke
  (`MirTransforms`): the place a retiring Take pass of that same invoke moves (a
  `take` argument or a taken callable). That move is a `MoveAccess` in the body
  and an `AccessTake` in the summary, so every loan of the place, a live
  structured child's reservation included, already conflicts at the invoke.
- What the cleanup does through views the moved value carries is authorized by
  the loans that value carries, which conflict with any other loan of the
  referent while the value is live, exactly as when the callee consumes it.
- A Look parameter place cannot be moved, and a Change parameter moved out at a
  suspension is rejected (GC4, SEM207), so no place cleanup is rooted in a Look
  or Change parameter.
- No structured child is live at a cancel edge. Cancel edges exist only at
  suspensions, and a structured child lives only inside a `Std.Thread` Scope
  body, which is a non-suspending callable (the `Scope` signature), joined
  before Scope returns.

`BorrowBaselineProductionTests` pins this over every await plan of the accepted
cases (each place cleanup is rooted in a local or a Take parameter, equals a place
its invoke moves, and the summary takes that root), with corpus negatives under
`tests/corpus/fail/borrow-core-exits/c20-*` (a live view across the pending take is
SEM202 at the move) and the positive
`check/borrow-core-exits/c20-take-field-pending-take.buk`. A new producer of place
cleanups must keep this, or grafting cancellation executions as planned points
(`BorrowAccesses.withPlannedPoints`) becomes necessary.

### Field-carrier reassignment

A local that carries views in its fields (a `Holder { S: Span[u8] }`, a view
struct over a `MutView`) gets no path-keyed carrier kill. The reaching-definition
argument holds without one: a loan's carriers are the places it was stored into
(`LoanCarriers`), and `BorrowAccesses.loanUses` counts a use only at points the
issue reaches through a carrier whose stored value still reaches the use
(`carrierReaches`). A whole-local store (`MirStoreLocal`) of the carrier kills
a loan all of whose carriers are rooted in that local (`storeKills`), so after
`h = Holder { S: b }` the loan of `a` ends; a loan that another carrier also holds,
such as a copied `old = h.S`, gets no kill and stays live wherever that carrier
reaches a use.
A reassignment on one branch, or later in a loop than a read, leaves the old
definition reaching the read on some path, so the old loan stays live there. A
local field store (`h.S = ...`) of a view is rejected (SEM351, FIELD-STORE-LOAN-001)
and so needs no kill either. The pins under `tests/corpus/*/borrow-core-exits/field-carrier-*`
cover a copied old view, branch-only and loop reassignment and a `MutView` field,
each with a valid twin.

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
downgrade) has one definition, `TokenReach` (BORROW-OWNERS-003). MIR
(`BorrowTokenReach`) reports the user's SEM202 on every body, generic instances
included; the binder no longer decides it. HIR re-derives the same fact
(`HirTokenReach`) on imported executable-capsule HIR only, which the consumer's
binder never saw: a capsule body with a write-authority use of a downgraded
token is HIR086, an invalid imported fact that fails closed (owner decision 9).
Source HIR is left to MIR, since HIR verification runs first and would turn the
located SEM202 into an infrastructure failure. One class is deferred to MIR on
capsules too (decision TOKEN-REACH-DEFER1): a write through a local stored whole
more than once is read through the definitions that reach it
(BORROW-PRECISION-SURVIVORS-001), and HIR has no flow facts. HIR leaves each leaf of
the written value that reads such a local out by name, never deciding it Direct, and
decides the value's other leaves (a downgraded sibling arm stays HIR086); MIR checks
every materialized instance of the capsule template at the consumer and rejects a
downgraded definition with SEM202 (`SharedDowngradeTests`, the reassigned-local rows
and the consumer capsule test).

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

The current MIR borrow implementation derives one immutable graph shape per
function analysis. Recovery, affine scope and access analysis consume its
ordered points, entries, edges, local types and store counts. Affine and
environment facts remain lazy and are demanded at their existing verification
positions, preserving rejection order. Pure completed direct-call and
terminator-call readings are memoized by immutable call-site value/terminator
references within one root analysis; caller point/recovery facts stay outside
that memo. Every positive or absent local-function probe passes the same
`BorrowModel.functionLookup` owner. Each root has fresh call readings so a
shared call node cannot hide another root's callee dependency.

Computed borrowed arguments recover the complete finite lending source set
through the canonical boundary reading. A closure borrowed by Look/Change
names its borrowed capture places rather than its temporary environment slot.
`BorrowCalls.boundaryPlaces` supplies result-loan issue and argument forwarding;
the single-place accessor remains for physical access/event targets. An empty
capture set is known empty; missing backing and owned/Copy capture storage are
unavailable and cannot extend a temporary's lifetime. `BorrowExports` follows
the same borrowed captures when checking a helper return. Transfer recovery
and the prohibition on borrowing a destroyed Take environment remain unchanged.

Each nonterminal admitted phase stages only successful results with no borrow, suspension or rule
witnesses and no calls to the shared crossing owner. Complete phase admission
publishes the immutable environment and exact-input function/read certificates.
Later phases and fresh candidate sessions validate those inputs before reusing the empty result; misses
run the same derivation. Physical terminal verification does not collect replacement
certificates; retained candidates collect current same-phase terminal proofs.
Crossing invocations, failures, capacity and cancellation never
establish proof. Existing phase checks and work charges stay active. Phase
counters report boundary attempts, hits, successful captures and roots which
invoked the crossing owner through the existing measurement envelope.

Portable success additionally requires full root/callee row equality and one
two-way value-reference bijection across all observed rows. Mixed unchanged and
rebuilt rows still register the unchanged rows' descendants; otherwise sharing
across caller and callee could change undetected. Every hit stages current rows.
Fresh sessions retain a bounded per-phase collection obtained only from completed
query backing; old contexts, mutable catalogs, recovery graphs and executors
never enter it. Allocator counters do not establish identity: actual catalogs
must compare equal, and edits which shift dense identities fall back to derivation.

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

The generated borrow matrix ([BORROW-MATRIX-001](../roadmap/slices/BORROW-MATRIX-001.md))
checks the solver against a verdict model over creation, carrier, access,
context, use and boundary. Its S3 sample (the pairwise set, 100 programs chosen
by the base commit and every stored known-hole program) runs in every full
suite and fails on an internal error or wrong code; the broad runs are on
demand ([tests/borrow-matrix](../tests/borrow-matrix/README.md)).
