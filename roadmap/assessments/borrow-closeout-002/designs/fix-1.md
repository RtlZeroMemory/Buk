# FIX-1 design: a holder's parts keep their loans through calls (BORROW-CLOSEOUT-002-FIX-001)

Rulings: CO-R23 (Initializers), CO-R27 (WC-15 at the caller). Finding: rev-gates-1 F1. No public
semantics change: both repairs make the checker meet what `language/borrowing.md` already states
(a write while a loan is live is rejected; a Change input may hold any value it held, decision BA8,
WC-15). Neither rule is a shape list; each is one provenance invariant.

## 1. Initializers are values only for immutable locals (commit 317206d51)

Invariant: a local's one whole definition stands for its value only when that definition is its
only write. A mutable local can be written in part after it (a field store, a `change` pass, a
write through a view or token of it), so it has no initializer.

- Owner: `MirBorrow` builds `BorrowOriginFacts.Initializers` from the MIR single-definition map;
  it now drops every mutable local (`mutableLocals`: `var` locals and Change parameters).
- The defect: `BorrowCalls.valueBoundaryAt` resolved a call argument's view-struct path through
  the local's initializer, so `v.A = a.AsSpan(); GetA(v)` borrowed the initializer's source `c`,
  not `a` (accepted, exit 7; with a reallocating List, a read of freed memory, oracle 221). The
  same stale value made writing the old source `c` a false SEM202 (now accepted, pinned).
- Every consumer of Initializers now reads a mutable local's reaching stores instead. One consumer
  needed the stored values themselves: `BorrowExports.scanLocalBacking` (the local-backing escape
  scan) reads a once-defined local's definition and every field store into it, so a returned
  holder whose part was stored or rearranged still finds its local source (SEM351).

## 2. WC-15 at the caller (commit 108739455 and its successor)

Invariant: after a call that receives a root with Change authority, every loan a part of the root
carried before the call is carried by every part of it that can hold that loan; no published
contract states a finer per-field result for a Change input.

- Change authority (`BorrowIssue.changeAuthorityRoots`): a call's Change argument or receiver, a
  mutator terminator, a closure environment's Change capture passed to a call
  (`BorrowRecovery.opaqueChangedRootsAt`), and a write token passed to a call (the roots of the
  places it views, never the holder the token is read from). A directly invoked closure literal
  is followed store by store (`callbackReplaces`, `callbackStoredCaptures`) only when no point of
  its body, through nested closures, changes any root opaquely (a capture or a body local that may
  be stored back), it registers no deferred action with a Change capture
  (`BorrowAffine.deferredChangedRoots`) and it passes no write token
  (`BorrowRecovery.bodyChangesCaptures`); otherwise its Change captures widen like a passed
  environment's (review r1 P1; recheck r1 F1, F2). `callbackReplaces` never claims a replacement
  for a body that defers a change (`defersChange`): the deferred write follows its exits' stores.
- One rule (`BorrowIssue.widenChangedRoots`), applied in collection (before the copied-descriptor
  fixpoint) and in the forwarding fixpoint (`BorrowForwarding.propagateCarriers`). Each widened
  carrier is entered at the change point, so reaching questions after the call see it.
- Parts (`BorrowPlaces.storedViewPaths` with the fixed arrays, its one owner) are the root type's
  loan-capable fields, every element of a fixed array or
  span as the all-elements range, and a view's referent parts: a part that can hold no loan (an
  integer field) receives none, and no whole-array carrier is made (one made a later element
  store's exclusive loan inherit shared upstream loans: MIR061, review r1 P2).
- Copied descriptors (a Look helper or identity result) are re-applied inside the forwarding
  fixpoint (`collectLoans` returns `recopyDescriptors`), so they read the carriers forwarding adds
  too; before, a closure's capture store into a field was invisible to a later helper copy.

## 3. An element field store borrows its slot (pre-existing MIR061, CO-R52)

Invariant: an exclusive loan of a place whose value carries only shared authority borrows that
slot; it reborrows nothing, so the shared loans its parts carry stay with the slot. A store
`hs[0].Left = s` into an array of view structs issues an exclusive loan of `hs[0]`; base gave a
view struct no slot rule (only Span, View and StringView had it), so the loan "reborrowed" the
shared loans of `hs[0].Right` and raised MIR061 on valid programs, with or without a prior Change
call. `BorrowForwarding.borrowsSlot` now names a view struct that holds no write token
(`holdsWriteToken`); a view struct holding a MutView or MutableSpan keeps the reborrow path.

## 4. A view of an owner's storage escapes by return (defect #14, CO-R92)

Invariant: a by-reference access to an owner's storage borrows that storage, not only what the
owner holds; at the return and failure exits the storage itself is checked. The local-backing
scan (`BorrowExports.scanLocalBacking`) followed a compiler-known view (`arr.AsSpan()`) or a
borrowing call's source (`View2(arr)`) into what a borrow-capable owner holds and never asked
whose storage the view points into, so a frame-local `[Span[i32]; 2]`, a struct holding one or
a List escaped (native 0xC0000005). Now a source that does not lend from a borrow leaf
(`BorrowCalls.lendsFromBorrowLeaf`: a span or view at, or on, the source path; shared with C5's
store arm, CO-R102) whose place is frame storage (no step through a view) backs the result.
`FirstOf(arr)` stays a fail-closed limit (CENV2).

## 5. A forwarded call result drops its parameter-storage origin (defect #15, CO-R133)

Invariant: a forwarded call result's stated origins are every parameter storage reachable along
the argument's source path, at any projection depth, on both exits; `Owned` only when none
exists. Exit inference read a lending call's argument through store recovery, which selects only
relation-carrying entry fields; projecting that read onto a callee path into storage (`p0.A`, an
inline array beside a span field) yielded nothing, so `Arr2(v) { return Arr(v); }` stated `Owned`
and every consumer (return, store, capture) read the result as independent. Pre-existing on
`origin/main 3cf422e1c`. The stated-vs-body check (`verifyResultContract`) repeats the same
inference, so no verifier fired under shadow-assert; a fail-closed guard (undescribed exit) landed
first, then the producer fix: `MirRelationInference.entryStorageOrigins` names the argument's
entry place extended by the callee path (Take entries excluded, BA1).

## Limits and notes

- `take` of a field (C6's partial moves) is not a write of the remaining parts; CO-INT re-checks
  the Initializers rule against C6 when it merges (a moved-out field must not resurrect an
  initializer).
- Census-pinned docs (`language/borrowing.md`, `compiler/borrow-solver.md`) are not edited here;
  CO-INT may add the caller-side WC-15 sentence beside the solver's inference paragraph.
