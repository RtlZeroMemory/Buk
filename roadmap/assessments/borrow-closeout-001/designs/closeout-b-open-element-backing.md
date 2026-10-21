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
Open row soundness/template-open-field-beside-allocation (pinned: fail/borrow-closeout/open-element-pair-field-
scratch-escape fails until repaired). Direction (BP-R226 step 3): keep `openTemplateType`; give the gate
its own predicate (bare open = a type parameter or associated projection; applications decomposed through
their generic definitions) and enforce, where an application's contract is assembled, that a published
result contract covers every open-typed path or defers to EL1.

## Handoff (CLOSEOUT-B-W3, 2026-10-21)
- Probes: `.buk/cb/probes/w` (pair-field, tuple-box, enum-both, wrappers), `r1` (reviewer), `sp` (Span
  payload s0..s5, i-/u- twins), `el` (BP-R224). Runner `.buk/cb/run.sh` / `probe.sh` (fresh LABEL per
  build: the per-label cache hides inference debug output).
- BP-R226 step 2 asks: (a) `struct Wrap[T] { Item: T; }` without allocation, same template: verdict?
  (b) do Std.Kernel Map/Filter/MapError publish own result facts? Answer before any gate change.
- Span s1 (`from.AddReserved(spare)` before the Replace) is still MIR062: recovery returns a DefinedAt
  origin with a range selection that `projectionNames` cannot name; truncating the selection at the
  first indexed projection (as the EntryOrigin fix does) was tried unverified and reverted.
- MIR025 and MIR037 are census rows routed elsewhere (probes under `probes/`).

## Evidence
fail/borrow-closeout/open-element-template-scratch-escape (SEM351, located; accepted as wrong code with
the rule off) and collect-scratch-claims-escape; run twins open-element-template-storage and
collect-storage-claims (42 natively and in oracle builds, both modes); the 7 BP-R191 cases run.
