# BORROW-FIX-G6B handoff (implementer stop at the token limit)

Base: origin/main 107c9e31 (main has since moved to b739891d with G10B2; G3b-1 lands next and
also touches BodyBinding.fs: rebase onto it before the ladder). Branch: slice/borrow-fix-g6b.
Base compiler copy: F:\Buk-worktrees\borrow-fix-g6b-scratch\base-bukc\bukc.exe. Coordinator base
snapshot: F:\Buk-worktrees\coord-20261002\snap-107c9e31\snapshot.json.

## Findings
- OOS-02 fixed: `Syntax.splitEffects` reads `access` as an effect head (after a result or failure type).
- FR-11 (f18) fixed: `take x[a..b]` passes the fresh slice view (ArgumentIndexedTake ->
  ArgumentBinding.indexedTake, RangeBinding.isSliceSyntax); `take x[i]` stays SEM124. The probe
  needed `import Std.Kernel.{Range}` (without it: SEM206 on base too).
- RR-27 fixed: an unmarked field of a local passed to a Take parameter is a copy when its type is
  Copy (ArgumentCopyField -> ArgumentBinding.copiedField after binding); non-Copy stays SEM124.
- FR-12 (f19a) fixed: `StorageBinding.iterableSource` ungroups `take (values)` (BindingModel.ungroupPlace).
- FR-13 (vt04) fixed: general receivers admit List/OwnedArray `AsMutableSpan`/`Mut`
  (StorageBinding.tryGeneralUnary); the general receiver is mutable only when its syntax roots in a
  mutable binding and no field step crosses a shared View (PlaceBinding.mutableReceiver, used for
  every general member). The probe's `OwnedArray.Create(42, 0)` was malformed (respelled `|i| 0`).
- RR-20 fixed: a `take self` interface slot has the receiver as a TransferSource(true) source
  (DeclarationCompletion slot sources), so `[backed_by(result, self)]` and the default reading work.
- NOT fixed, deferred (report to coordinator):
  - RR-31: any read of a MutableSpan field through a View is unsupported at the member surface
    (`x.Span.Count()` is SEM105 on base; a View[MutableSpan] read is HIR054); needs a HIR/MIR
    token-read form, not a binder alias.
  - backlog g11 (closure write through element view): MutableSpan element assignment
    (`s[i] = v`, `s[i].X = v`) is unimplemented in every spelling (SEM079/SEM202), closures or not
    (language/arrays.md describes it): a feature slice.
  - FR-25 (i13 `a[i].Z.AsSpan()`): needs HIR placeRoot + MIR place + borrow loan source through an
    element index (HIR058/MIR071/BorrowIssue); the binder SEM124 stays the fail-closed answer (G5).

## Cases (tests/borrow-matrix/g6b, 27; corpus mirrors run/borrow-fix-g6b 15, fail/borrow-fix-g6b 10)
All 27 give their expected outcome with the new compiler (scratch run c2-run2: 25 ok, 2 known-failure).
Known failures (internal MIR027, both): `rr20-take-param-own-storage` (same on base: a conformance
member returning a view of a Take PARAMETER's own storage hits MIR027 before SEM351) and
`rr20-take-self-own-storage` (the take-self spelling: SEM355 on base, now the same MIR027). The
latter is a transition rejected -> internal error on an invalid program, caused by RR-20 exposing the
pre-existing MIR027 class: needs the coordinator's call (fix the verifier order in MirAdmission /
MirContracts conformance relation check, or accept as known).

## Newly accepted programs (guardrail list, each with its rejected neighbour)
- `[access …]` after a result/failure type (oos02-*; neighbour understated -> SEM201).
- `take <slice>` arguments (f18-*; neighbours take-element -> SEM124, slice backing write -> SEM202).
- unmarked Copy field to a Take parameter, all consumers (rr27-*; noncopy -> SEM124, copied Span field
  backing write -> SEM202 with valid twin).
- `for … in take (x)` (f19a; grouped take still retires -> SEM117).
- `field.AsMutableSpan()/Mut()` on mutable general receivers (vt04-*; Look param -> SEM202, View item ->
  SEM105, span outlives consumed owner -> SEM202, two live spans -> SEM202).
- take self slots with or without `[backed_by(result, self)]`, writable result too (rr20-*).

## Not run yet (lander)
Ladder (build, corpus + smoke + gates, store, after snapshot, compare vs snap-107c9e31, format -Check),
the three reviews, backlog file. Backlog item already known: a Look access ceiling on any fallible
function with a Change parameter (`fails E [access look p]`) is SEM201 at the return (pre-existing
semantics, reachable now that the trailing contract parses).
