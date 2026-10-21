# CLOSEOUT-B: open-element template backing (BP-R196 (b), BP-R191)

## Problem
A template whose result is an allocation-backed owner of an open type (`List[I.Item]`,
`Std.Kernel.CollectIntoList`) is described by its own inference (`describesResult`), not by its
applications (P3c). Its items are values of `I.Item`, which the template catalog cannot see into, so
the inference dropped every source an item reaches: the template published `backed_by(result, storage)`
only. Production checks callers at SemanticGeneric against that contract, so a user template of that
shape over a scratch-backed iterator was accepted (`p17y`: native 42, oracle build 125). Std's
instances, checked against the same contract under T2.12b, were false SEM358 rejections (BP-R191).

## Mechanism
1. `MirFacts.ownsOpenTemplateType` (structural, uncharged): the result type holds, at any depth (type
   application arguments, struct, view-struct, tuple and union fields, enum case payloads, inline-array
   elements, containers), a container (Box, List, Shared, Weak, OwnedArray, SmallList) whose payload holds
   an open type (`MirFacts.openTemplateType`); a result that is itself open is excluded (P3c).
2. `MirRelationInference.inferFrom`: when the inferred body's result owns an open type, a value of an
   open type may carry relations (`openSource` in `mayCarryRelation`). An item stored into the result
   then names its sources, so `CollectIntoList` states `backed_by(result, iterator, storage)`, which
   every instance's inference refines. The gate costs no extra inference: such a result was already
   described and inferred (BP-R201 holds).
3. CRS1 in inference: a call retention whose source is a Change input keeps that input's allocation
   backing only (`BoundarySignature.isBackingOnlyRetentionSource`, the loan check's
   `BorrowIssue.retentionKeeps`). Inference read it as an access origin, so `CollectIntoList[Resources]`
   inferred `ExclusiveBorrow(result, iterator)`, which no contract stated. A backing-only retention flow
   now joins its origins and facts as `BackingOrigin` (`retainedAs`).

## Not covered here
An open result type itself (`T`, `I.Item`) stays with its applications (P3c) except for TEMPLATE's
Replace rule. An open value held directly beside an unrelated container is OPEN (below).

## BP-R219 / BP-R226 (rev-closeout-b-r1 P1-1)
The first gate read only the outer type's container payload: `Option[List[I.Item]]` built inline was
accepted wrong code (native 42, oracle build 125). The container-path gate above closes the Option
(inline, Gather-call), Result, user-union and struct wrappers (corpus `open-element-<shape>-*`, source-free
`tests/borrow-matrix/closeout-b/sf-open-element-option-*`). Two wider criteria were refuted:
- "an open type at any depth": `Iterator.Map`, `Filter`, `MapError` fail their interface refinement (SEM356);
- "allocation-backed and holds an open type": `Pair[T] { Item: T; Buf: List[u8] }`, `(I.Item, List[u8])` and
  a union case carrying both stay accepted wrong code (oracle 125): the gate is not what loses them.
Cause (BP-R227): those templates take the item from `I.Next`, whose relation applies an associated
relation no conformance selects; the call has no relations in the template, so inference read the item
as independent, and an allocation-backed result published its own facts without it. A result without
own facts (`Wrap[T] { Item: T }`) was already left to its applications and rejected. The one mechanism:
`MirRelationInference.inferFrom` leaves a template's result undescribed (P3c, each application's
contract completed) when the result holds an open type at any depth (`MirFacts.holdsOpenTemplateType`)
and the body calls such a slot (`BorrowCalls.callsUnselectedAssociatedRelation`, the rule
BorrowExports already applies to forwarded lending). Pair, tuple and union-both are the located SEM351;
Wrap, the container-path cases, Map/Filter/MapError (no SEM356) and Collect are unchanged.

## storesOnlyBacking (BorrowForwarding.incomingDependencies)
A stored value that can hold no view and no callable keeps, of a callable it was computed through, only
that environment's allocation backing: no capture or loan of it can be stored there. The Change input's
retention covers that backing (CRS1, retainedBacking) as for a directly stored owner; a stored view,
loan or callable stays the view and capture rules' escape, and scratch backing still escapes through the
result relation (fail/borrow-closeout/map-collect-scratch-claim-escape).

## Span-payload Replace and R5 (BP-R231)
`pointRead` reads an entry element selection as its container's entry (an upper bound). r5-replace-spare-used-
before is then accepted: the moved-out value is `from`'s entry element, spare only enters at the Replace.
Its re-pin waits for located fail twins of spare reaching `from` first (AddReserved, a `Put` call, a token write).

## BP-R236, BP-R236a/b/e and BP-R251a
- Gate: exit type in RelationTypes or AllocationBackedTypes, holds an open type, not itself open.
  Part 2: an open-typed call value (an awaited call reads as its invoke success; a checked primitive
  is no call) whose origin no template-level reading names leaves the exit Deferred, decided after
  every return's facts are read.
- BP-R236b: `MirRelationInference.ExitInference` (Described, Deferred, Undescribed) is the one outcome
  the scheduler, `verifyResultContract` and `authenticateReturn` read; a Deferred template body is
  checked by its applications. An application of an undescribed allocation-backed result is read by
  the caller default (G10B), which now also follows the `in` allocator; `callerDefaultBacks`
  (callerDefaultCovers' owner) authenticates the same backing in the application body.
- BP-R236e: a callable-only open-holding exit is Deferred only when a fact's source or target is an
  open-typed value (MapIterator's Self); Spawn's `work` stays described.
- Applications drop a template borrow on a result path whose substituted type cannot hold one
  (catalog containment walk; unknown, opaque, view, callable and type-parameter types keep it).
- BP-R231 follow-up: a self re-read omitted by recovery is an upper bound; a return with a precise
  reading uses it (g10b2b-readline).
- BP-R251a (CRS1 enforcement): a stored value that carries a Shared/Exclusive loan of a Change input
  is not admitted as that input's backing (`BorrowForwarding.lendsStorage`): lending items collected
  into a Change list are SEM351 at the instance store, as on main.
- BP-R236f (pattern-bound origins): with the gate on, a value whose type holds an open type at any
  depth carries what an application substitutes there (`openSource` = gate and `holdsOpen`), so a
  `Holder[T]` or `Option[T]` parameter's field or payload keeps the parameter's place path. The store
  recovery follows only catalog-carrying types and omitted the open part of a stored aggregate (the
  point reading of `Pair[T] { Item: inner, Buf: buf }` named only `Buf`): a stored value's open-typed
  parts are read from the historical reading (`Item <- h.Inner`, `Item <- o.Some`, Take), and an
  unreadable one leaves the exit Deferred. Main accepted these escapes (oracle 125).
- Part 2 scope (W5): a result that every return reads only as a Look or Change borrow of an input place
  (nonempty facts) stays Described even when an unnamed open value was read: that value lives in the
  input's storage, which the caller holds, and the input's own relations state its backing
  (Once.GetOrInit's View[T] of self; a storage init ran 42 on main and was a false SEM351 on the branch).
- An exit whose reading depends on an interface slot applying an associated relation no exact
  conformance selects (a default body returning `self.Get()` through `Self.R`) is Deferred at the same
  owner (`BorrowCalls.callsUnselectedAssociatedRelation`, FORWARDED-LENDING-DEFAULT-ICE-001), so
  verifyResultContract excuses it through `resultDeferred` and each application checks it.
- Not expressible today (recorded): a closure-capture route (SEM418), a capturing callable result
  (SEM357 / SEM418), a ThreadScope handle outliving a scratch region (SEM299 / SEM165 / SEM227).

## Evidence
Corpus `borrow-closeout/open-element-*`, `stored-only-backing-*`, `map-collect-*`; census via closeout-b-census.py.
