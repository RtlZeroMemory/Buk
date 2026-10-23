# Failure relation atom (RESIDUALS, BP-R167/R173; rows FR-03, IE-40, g2b3 fr03 x2, g1c ie40)

## Problem
A typed failure payload has no relation slot. `BorrowExports.authenticateFailure` rejects every
failure value that holds a borrow of an argument (SEM351), and a caller issues no argument loans
into an invoke's failure value (`BorrowForms.call` maps `MirInvokeFailure` to `NotACall`). So
`func Fl(take s: MutableSpan[u8]): i32 fails MutableSpan[u8] { fail s; }` is unusable although
its exact twin with a result (`: MutableSpan[u8] { return s; }`) is accepted.

## Semantics
The failure payload is a second exit value. One new atom wraps a result-shaped relation:
`FailureRelation of BoundaryRelation`, where the inner relation's target is rooted at
`ResultRoot` and means "the failure payload's path" (SharedBorrow, ExclusiveBorrow, BackedBy and
Owned only; events, crossings, Disjoint and PriorBackedBy are refused inside it). Sources are the
same boundary sources as for results: parameters (Take tokens as transfers, BA1), the callable
environment (`EnvironmentRoot`) and storage destinations.
- Callee: the failure exits (`MirFail v`) are read by the same inference as returns
  (MirRelationInference over the fail values instead of the return values) and produce the
  inner relations; `authenticateFailure` becomes the return check over the fail exits against the
  stated or inferred `FailureRelation` set (a stated contract must state them; MIR061 otherwise,
  SEM351 at source as today). The G10B scratch-backing and G12 frame-environment checks stay.
- Caller: `MirInvokeFailure p` resolves through `invokedCall p` like `MirInvokeSuccess p`, with the
  call's relations replaced by the unwrapped failure relations (`RelationDescriptor.failure`).
  `issueCallResultLoans` then issues the argument loans into the catch binding exactly as into a
  result; nothing else changes on the caller side.
- Source syntax for stated contracts: the target name `failure` beside `result`
  (`[borrows(failure, s)]`, `[backed_by(failure, storage)]`), decided under the delegation with a
  decision-log row (FR1). Inferred contracts need no syntax.
- Default: a function with no FailureRelation atom has an owned failure payload (today's meaning);
  so every existing contract keeps its meaning.

## IE-40 (callable failure)
The closure `|scope| { fail a.AsSpan(); }` fails with a view of its captured environment:
inference gives `FailureRelation(SharedBorrow(result, [environment]))` on the closure's callable
contract. `Std.Thread.Scope` (trusted structured-callback-scope) states
`[borrows(result, body)]`: the outcome keeps the body callable's borrows, so the caller's capture
loan of `a` lives until the outcome's events are drained. The IE-40 control then runs; its unsafe
twin (write `a` while the outcome is live) is SEM202, the specified diagnostic for the escape cell
(today SEM351 at the closure).

## Encoding and import verification
- `.bki`: one new relation tag `failure(<relation>)` in the relation cohort. RELATIONS's FN2 moved
  the cohort to relation-3; the failure tag joins the same cohort step and FINAL-INT performs the
  one format step for both (no version bump on this branch).
- Import: the importer admits a `FailureRelation` only on a function whose signature has a failure
  type that can carry the fact; the inner target path must resolve in that failure type, the inner
  relation must be one of the four admitted kinds, and its sources obey the result rules (BKI223
  family; a Change source as in CRS1). Forged forms (failure atom on a non-failing function, path
  not in the failure type, nested failure, event inside) are refused with located BKI errors and a
  ProjectionHostileTests case each.

## Evidence plan
- fr03 cells and FR-03 backlog: run 42 natively and in an oracle build; unsafe twins: catch binding
  kept past a write of the source array (SEM202), failure payload returned past the token's owner
  scope (SEM351).
- ie40 read-after control runs; write-while-outcome-live twin SEM202.
- Source-free pairs (both library modes): a library `Fl` with an inferred failure relation, caller
  valid/unsafe; a stated `[borrows(failure, s)]` contract; a forged `.bki` failure atom.
- Census rows closed by the RESIDUALS census script; full matrix snapshot compare.

## Risks and KILL
- Code that matches relations by constructor ignores `FailureRelation` (no fact for results): safe,
  since result readers must not see failure facts.
- If the Scope statement cannot be authenticated (trusted callback scope), IE-40 stays rejected
  (sound) and gets a written argument; FR-03 lands independently.
