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
1. `MirFacts.ownsOpenTemplateType` (structural, uncharged): the type is a container
   (Box, List, Shared, Weak, OwnedArray, SmallList) whose payload is open
   (`MirFacts.openTemplateType`) or holds one through type arguments.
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
Replace rule; an application struct holding an open type (`MapIterator[Self, ...]`) is not a container,
so its transfer reading is unchanged (widening it changed `Iterator.Map`'s refinement, SEM356).

## Evidence
fail/borrow-closeout/open-element-template-scratch-escape (SEM351, located; accepted as wrong code with
the rule off) and collect-scratch-claims-escape; run twins open-element-template-storage and
collect-storage-claims (42 natively and in oracle builds, both modes); the 7 BP-R191 cases run.
