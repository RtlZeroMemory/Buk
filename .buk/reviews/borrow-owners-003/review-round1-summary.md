# Review round 1 (HEAD 3a38d4ad, base bc64d331): all three BLOCKED
Reviewer agents (buk-reviewer, Opus 5.5): (a) soundness a32025992237d617f, probes rev-a-sound/;
(b) code a54a36a9947aa308c, probes rev-b-probes/ (+ scratch worktrees rev-b-wt, rev-b-base);
(c) tests a92c0137f194cbfa1, probes rev-c-tests/ (all under F:\Buk-worktrees\borrow-owners-003-scratch\).

## Blocking
1. (a F1, b F1) BorrowTokenReach.body `moves` (BorrowTokenReach.fs ~195) treats every store into a
   compiler temporary as a pattern move, so a let-holder read through the MutView field-store carrier
   temporary or a match-result temporary becomes Direct. Wrong code: `let k = HV { Slot: .. }; k.Slot.X = 7`
   exits 7 (base MIR057); `let h = Holder{..}; W(match 0 { 0 => h.Span, _ => trap, })` exits 7 (also base).
   HIR agrees with the rule (Join/storeTokens), so a library MIR accepts makes consumers fail with HIR086.
   Fix: only real pattern-binding stores move; carrier and match-join temporaries keep reach (Moves=false).
2. (a F2, c F2) writeUse in both adapters counts only Look passes: a `change` pass of a Shared token
   (`var v = h.Span; WC(change v)`, generic callable, source-free sf/d04) writes and exits 7 (pre-existing);
   REGRESSION: `var t = h.Span; t.GetDisjointMut(..)` (Std function taking `change`) was binder SEM202, now
   accepted and exits 7. Fix: a Change pass of a token/MutView with Shared reach is a write use (MIR+HIR).
   `let t = h.Span; t.GetDisjointMut(..)` now gives infrastructure HIR026 (was SEM202; HIR026 pre-exists for let receivers).
3. (b F2) Pattern bindings are UniqueHolder in both adapters (DeclaredLocals excludes them): base SEM202
   `if o is .Some(v) { W(v.Span); }` with `let o: Option[Holder]` now exits 7; unlisted verdict change vs D-5.
   Fix: an immutable non-token pattern binding is an ImmutableHolder (binder parity).
4. (a F3) D-4 generic alias with a cleanup-bearing T (`T := OwnedArray[i32]`, `let y = x; g(y)`) is
   internal MIR032 (pre-existing on base).
5. (c F1) owned-array-move-live-view-{change-call,write} pins were swapped: FIXED in the handoff commit.

## Non-blocking (to backlog)
- (a F4) owned array moved into an Option payload does not carry the view's loans (f02 exits 42; base same);
  the borrow-solver.md D-3 text overclaims "case field". (a F5 / IE-05) MIR032 on use after a token let-move.
- (b F3) downgraded token laundered via field store into a var holder (`c.Span = h.Span; W(c.Span)`, exit 7, base same);
  TokenReach stores ignore MirStoreField / HirFieldAssignment (BA3 fail-open filter). (b F5) `statementsOf` `| _ -> []`.
- (b F4, c F3) SharedDowngradeTests covers 4 of ~9 write forms: add rows for field store, Join, GetMutChecked,
  GetDisjointMut, subslice, Mut(), Span element, pattern, var alias, callable, let holder.
- (c F4) var-alias mutable iteration (`var t = h.Span; t.Mut()...`) fixed without a case; (c F5) -field-getmut
  still binder-rejected; (c F6) concrete-let-alias-write-under-root-view has a self-conflict cascade (3 SEM202);
  (c F7) o3 sf5 is not source-free in effect; add sf4's negative twin; (c F8) case hygiene.
- (a F6) origin/main moved to 1ff059e9 (R8 SCOPE-CAPTURE-CODEGEN-001, closure Look capture lowering): rebase
  and re-check the capture arm of writeUse, -closure-captures-downgraded-token, -look-holder-closure, sf4.
