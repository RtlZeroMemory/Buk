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

## BP-R236 / BP-R236a (in progress, WIP)
Gate: exit type in RelationTypes or AllocationBackedTypes, holds an open type, not itself open; a
callable-only open-holding exit is undescribed (MapIterator, Filter, MapError). Part 2: an open-typed
call value with no template-level relations makes that exit undescribed. Fact: fallible calls (`NextOf`,
`make()` in a fallible body, `I.Next`) reach inference as `MirInvokeSuccess` of an invoke terminator.

## Handoff (CLOSEOUT-B-W3)
Probes `.buk/cb/probes/{w,r1,sp,el}`, runner `.buk/cb/probe.sh` (fresh LABEL per build). Span s1 is
still MIR062 (a DefinedAt range selection `projectionNames` cannot name). MIR025/MIR037 rows routed out.

## Evidence
Corpus `borrow-closeout/open-element-*`, `stored-only-backing-*`, `map-collect-*`; census via closeout-b-census.py.
