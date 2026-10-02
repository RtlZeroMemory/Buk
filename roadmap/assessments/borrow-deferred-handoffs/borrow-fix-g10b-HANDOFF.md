# BORROW-FIX-G10B hand-off (2026-10-02, writer 1)

Branch `slice/borrow-fix-g10b`, worktree `F:\Buk-worktrees\borrow-fix-g10b`, base
origin/main `63ddeb94`. Stopped at the context budget at a buildable WIP commit. Scratch:
`F:\Buk-worktrees\borrow-fix-g10b-scratch\` (base compiler copy in `base-bukc\`, taken
before the first compiler edit; run directories `run-*`).

## State of each item

1. **RR-11 retention (`g10-rr11b-scratch-list-retained-outer`)**: FIXED (now SEM202);
   mark removed. Change: one gate `BorrowRecovery.canCarryLoan` = StringView or
   `BorrowTypes` or the new `BorrowRecoveryFacts.AllocationBackedTypes`
   (`RelationCatalog.AllocationBackedTypes`, set in `MirBorrow.fs`). Recovery
   (`canCarryBorrow` in BorrowRecovery), `changedCapturePlaces`, BorrowForwarding's
   `canCarryBorrow`, and `BorrowIssue.callRetentions.canHold` read it.
   `BorrowForwarding.callDropsProvenance` keeps the view-only predicate (local, commented):
   widening it made MIR061 "borrowed argument forwarding is not yet admitted" for
   `T.From(take list)` in generic code (g10b-sf-from-take-* cases); now gone.
   Precision of the widening is NOT yet measured (no corpus, smoke or snapshot run on it).
2. **Caller default for slot / callable / template application** (`g10b-interface-scratch-claim-escapes`,
   `g10b-local-callable-claim-escapes`, `g10b-callable-param-claim-escapes`,
   `g10b-generic-id-claim-escapes`, `g10b-sf-generic-id-claim-escapes`): still wrong code.
   Not started. Starting point: `MirRelationInference.undescribedIndependent` (about line 479)
   and the caller's recovery through `BorrowRecovery.transferredArguments` /
   `BorrowCalls.resultTransfers` (a call's result recovers into its transfer arguments).
   Do NOT model it as BackedBy of a Look argument (that would lend the owner's storage and
   falsely reject `g10b-interface-claim-outer-valid`); the default must carry only the
   arguments' allocation backing.
3. **Projected HoldsNoView (`g10r-sf-from-take-string`)**: FIXED (accept 42), mark removed.
   `BorrowTypeView` is now generic (`BorrowTypeView<'Type>`); the walk moved to
   `BorrowClassifier.mayHoldViewOver` (SemanticModel.fs), `create` uses it; new
   `ProjectionConformanceVerify.projectedHoldsNoView` reads stable keys under generic
   substitution (fail-closed for everything it cannot place) and feeds
   `RelationDescriptor.refines`. New sf cases `g10b-sf-from-take-list-u8`,
   `g10b-sf-from-take-generic-wrapper`. Missing: a focused F# test with projected
   negatives (List[Span], view struct, generic, callable) whose result changes if the
   predicate is replaced by constant false.
4. **G10R2 generic closure probes**: `g10b-generic-closure-scalar` (and sf twins) still
   internal MIR061 "scratch backing source is not resolved at this result" (also on base).
   `g10b-generic-closure-owner` is SEM150 on base and now (ok). Not analysed: decide
   allocation backing (`BorrowIssue.scratchAllocatorOwners`, the `in storage` of a generic
   `Box[T].Create(run())` with T a scalar) or mark for G5.
5. **SEM329 retirement**: not started. Note `g10b-option-store-inner-valid` is a NEW binder
   false rejection (SEM329 on an Option declared inside the scratch and assigned
   `.Some(take values)`); keep it unmarked-failing until retirement or mark it.

Still wrong code on the candidate (all also on base): `g10-rr11b-scratch-fail-escape`,
`g10b-fail-holder-escape` (failure payload), `g10-rr11b-scratch-helper-store-change-param`
and `g10b-sf-helper-store-change-param` (Take into a Change parameter: needs the inferred
"target retains storage" fact, then remove `BorrowForwarding.unretained`'s
`parameterAllocationBacking` exemption; see PLAN item 2 in
`F:\Buk-worktrees\coord-20261001\g10b-preparation\PLAN.md`).

## Cases added (tests/borrow-matrix/g10b/, none in tests/corpus yet)

Rejections: option/field/tuple/struct store outer, box-in-box-outer (OwnedArray into List),
helper-wrap-store-outer, struct-return, option-return, smalllist-add-outer,
ownedarray-set-outer, add-outer-loop, nested-scratch-add-outer, shared-create-outer-store,
fail-holder-escape, local-callable / callable-param / generic-id claim escapes,
capture-store-outer, sf-helper-store-change-param, sf-generic-id-claim-escapes,
sf-wrap-store-outer. Valid neighbours: option-store-inner, field-store-default,
helper-wrap-inner, struct-return-outer-alloc, add-outer-default, nested-scratch-add,
fail-inside, local-callable-claim-inside, generic-id-outer, interface-claim-outer,
sf-helper-store-inner, sf-from-take-list-u8, sf-from-take-generic-wrapper, generic-closure
scalar/owner and sf twins. Several were repaired after the first run (imports, SEM151,
SEM150, SEM166, SEM321); the last four edits (struct-return-outer-alloc, ownedarray-set,
box-in-box, capture-store) have not been rerun. Expected codes are `SEM351|SEM329|SEM202`
so they survive the binder retirement. No `known-failure` marks were added yet: before
landing, mark every still-failing new case.

## Runs so far

- Build green at the WIP commit.
- Base snapshot of the shared scope (tests/borrow-matrix + the three probe directories)
  with the base compiler copy was started in the background through the gate:
  output `F:\Buk-worktrees\borrow-fix-g10b-scratch\snap-base\snapshot.json` (it read the
  first, partly broken versions of the g10b cases; re-snapshot `tests/borrow-matrix/g10b`
  with `-Bukc ...\base-bukc\bukc.exe` as a base supplement).
- Last candidate run on 18 key cases: `run-g10b-4\report.md`.
- Not run: corpus, smoke set, ArchitectureGate, store run, after snapshot/compare, format,
  reviews.

## Found outside the slice (backlog)

- HIR004 infrastructure ("ConsumerVerification HIR004 malformed statement") on base and
  candidate for `use state = Shared[Counter].Create(Counter { Value: 41 + work.Get().Value }, in: storage)`
  inside a scratch block after `use work = Shared[...].Create(..., in: temp)`; copies in
  `F:\Buk-worktrees\borrow-fix-g10b-scratch\run-base-hir004\cases\`.
