# Review: BORROW-FIX-G3B1 — (b) code
Reviewer: claude-opus-5-5/buk-reviewer
Candidate: base=53fbc018 head=e64da0ab + uncommitted lander edits (lander-diff.patch sha256 d02c215f750e0392 = `git diff 53fbc018`); no treeIdentity (uncommitted)
Scope: MirLowering.fs, MirFlowVerification.fs, BodyBinding.fs, FactProducerGateAllowlist.fs; span script base vs candidate; 20 probes in borrow-fix-g3b1-scratch/review-code-1 (candidate bukc copied, plus base-bukc)
Verdict: blocked

## Findings
F1 [blocking: internal error in the new owner, not a regression] Hidden local declared in a scope it does not dominate.
  MirLowering.fs:597 `declareInScope local` adds the materialized local to the enclosing scope, but lowerCondition (:1147) lowers an `and`/`or` right operand in block `next` with no scope of its own; the scope end then gets StorageDead on paths that never declared it.
  Repro (review-code-1/l8, l1-l3): `if i > 0 { if Flag(i) and Size(Box2 { V: Mk() }) == 1 { … } }`, the same in a `while` body, `Flag(i) or Mk().Count() == 1`, and `let x = Flag(i) and Mk().IsEmpty();`. Candidate: ICE MIR013. Base: ICE MIR046. A top-level body works (r7s1-3 = 42), as do match arms, else-if and if-body (l5-l7 = 42).
  Fix: the owner is materialize/lowerCondition, so give the right operand a scope (push, then end its locals at both exits) or declare the hidden local in a scope it dominates. Missing regression: a short-circuit RHS temporary inside a nested block or loop.
F2 [non-blocking, latent verifier weakening, BA3] MirFlowVerification.fs:2680: `claimInvokeOwners true` now runs over MirCheckedRefCount's operand through MirTerminator.values. A Retain, Downgrade or Upgrade observes its operand; it does not consume it. An unmaterialized invoke result there would be counted as disposed (a lost Shared count) where base failed closed with MIR046. Lowering always materializes today, so this is not reachable. Claim CheckedRefCount operands with consumes=false.
F3 [non-blocking, duplicated classifier] The `produced` list in materializeOwnedTemporary (MirLowering.fs:582-591) is a second copy of "owned temporary forms", and it diverges from claimInvokeOwners (MirFlowVerification.fs:1789-1798), which also lists FixedArrayRepeat, OpaquePack, ErasedPack and ClosedThunk. It fails closed (an unlisted form stays MIR046), but it should have one owner (e.g. a MirValue helper in MirModel). Related: `Mk().AsSpan().Count()` (v2) is ICE MIR015 (base MIR046), outside the claimed shapes.
F4 [non-blocking, style] retireTemporaries uses `obj.ReferenceEquals(stored, passed)` (:1554). This is not reflection (NR1 does not apply) and has a precedent at :1077, but it depends on materialize returning the same instance. Prefer materialize returning an option or flag. The Shared operand match `| _ -> materialize` (:2459) is closed by the enclosing six-operator arm, but naming the four operators would be clearer.
F5 [non-blocking, style] BodyBinding `when (mustDropTemporaryProblem x).IsSome -> mustDropTemporaryProblem x |> Option.get |> Error` (2757, 8406, 8471) builds the diagnostic twice and uses Option.get. Use a match or an active pattern; the Look-argument arm (3588) already has the right shape.

## Checked with no finding
- One owner: materializeOwnedTemporary is the only "store an observed owned temporary" path (5 call sites). retireTemporaries reuses the existing MirPass `retires` flag (as HirPass does for match/catch/try results); it is not a parallel rollback. mustDropTemporaryProblem is a different predicate from letInitializerProblem (:1418): a temporary observed (placeRoot None) vs any `let`. They are siblings under SEM166, not duplicates; sharing a builder is optional.
- terminatorValues: MirTerminator.values (MirModel.fs:638) is exhaustive and a superset of the removed list. Removing the allowlist entry is correct (no catch-all is left there).
- Size: checkInstruction is unchanged (the guard was extracted to retiringSnapshot); checkTerminator 915→895; simulate 1816→1802. BodyBinding (+4/+8 lines in bindArgumentCore and bindExpressionCore) and MirLowering (lowerExpressionRaw +39, lowerOperands +10) are outside the size gate's file list: no ratchet violation.
- Comments: MIR046, MIR052, MIR015 and SEM166 match observed behavior (q2-q6 SEM166; v2 MIR015).
- Binder coverage: SEM166 for a method Look argument, a generic T argument, a callable argument, an aggregate holding a MustDrop, and a tuple temporary field (q2-q6).
- Await: a non-last Take call result runs and gives 42 (w3; base MIR052). Generic Look aggregate and call result give 42 (r4). Field and match subject give 42 (r8).

## Limitations
No FactProducerGate or unit-test run (no own build; the ladder was still queued). No corpus run. Source-free consumers were not probed.
