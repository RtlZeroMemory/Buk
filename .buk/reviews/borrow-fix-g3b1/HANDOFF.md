# BORROW-FIX-G3B1 handoff (implementer -> lander)

Base: origin/main 53fbc018. Branch slice/borrow-fix-g3b1 (one WIP commit on the base). Worktree F:\Buk-worktrees\borrow-fix-g3b1, scratch F:\Buk-worktrees\borrow-fix-g3b1-scratch (base compiler: base-bukc\bukc.exe = 53fbc018). Coordinator base snapshot: F:\Buk-worktrees\coord-20261002\snap-53fbc018\snapshot.json.

## Root causes and fixes

1. IE-13 md01 / IE-37 ie37-keep / g1c MIR046 "lacks": the verifier did not count two real dispositions.
   - `MirFlowVerification.checkTerminator`: the local duplicate `terminatorValues` (allowlisted catch-all whose note said "replace by MirTerminator.values") is replaced by `MirTerminator.values`, which also covers `MirCheckedBinary` (`1 + Drain(take Events())`) and `MirCheckedRefCount`. Its catch-all allowlist entry is removed (FactProducerGateAllowlist.fs).
   - Copy snapshot arm: guard `retirementCopy value.Type && claimInvokeOwners true value` (a snapshot of `Eat(take Make())` disposes Make's result, as a store does); an unclaimable one now falls to MIR015 (fail closed). checkTerminator shrank ~20 lines; checkInstruction grew by the guard's wrap only (no comment added).
2. Non-generic IE-37 (p01, p02, s03, s06), g11c MIR046 "requires": an owned temporary (call/aggregate result needing cleanup) observed by a non-consuming use. `MirLowering.materializeOwnedTemporary` stores it in a hidden scoped local (the storage-reclaim pass reclaims it at scope end). Applied at: Look arguments (lowerOperands), field-read receivers (HirField), List/SmallList Count/Capacity/IsEmpty, Shared Get/Retain/Downgrade/WeakUpgrade operands (keeps CheckedRefCount operands from being claimed as dispositions).
3. a02 MIR052: an awaited (cancellable) call taking an owned temporary by Take needs a rollback place. HirAwait lowering (`retireTemporaries`) moves such a temporary from a hidden local with a retiring Take pass.
4. MustDrop temporaries observed without consumption (md02, md03, md04, Look args, method Look self, `is` subjects): binder SEM166 "MustDrop temporary must be bound with use or transferred before it is observed" (ownership.md: plain scope exit discharges no obligation). Coordinator agreed (2026-10-02). `BodyBinding.mustDropTemporaryProblem` (isMustDrop && BoundFlow.placeRoot = None; no catch-all) at the field-read arm, the direct-call Look-argument arm (checked on the raw value, before the View read conversion) and both `is` subject arms.

## SEM166 consumer list (newly rejected; was internal error unless noted)
field read md02/md03 (catch)/md04 (match)/obs-temp-field-read; comparison operand md09 (WAS ACCEPTED exit 42 on base: Close never ran, lost obligation); Look arg obs-look-arg; method Look self md05; `is` subject md08. Consumed neighbours accepted: md06 (`Plain().Close()`), md10 (take/return), obs-use-bound (use + field + Look, Close once), obs-inline-take (take in `+`, Close once). match subject: decomposing md07 = SEM170 (unchanged); wildcard md11 = MIR055 pre-existing, known-failure (binder match-subject rule not done; left for a follow-up).

## Cases (tests/borrow-matrix/g3b1, corpus twins tests/corpus/{run,fail}/memory-safety/g3b1-*)
Candidate: ok 26, known-failure 3 (run-new11). Base (run-base-final): 19 internal (MIR046/MIR052/MIR055), md09 accepted 42, g11c stale. g1c/mir046-add-of-call-taking-fallible-result: mark removed, now accept 42 (corpus twin g3b1-g1c-...).
Known failures kept: g11c-viewstruct-owned-nonlast-arg and g11c-viewstruct-list-field-bound-control: PRE-EXISTING wrong code on 53fbc018 (List field of a view struct that also holds a MutableSpan reads 103 instead of 40, bound or not); goes to G5 per coordinator. md11 as above.
s08: moving a field out of a temporary is SEM124 (binder, unchanged).

## Not run yet (lander)
- Corpus twins not yet run as corpus; the ladder: `pwsh -NoProfile -File C:\Users\k3nig\buk-wt\coord\borrow\ladder.ps1 -Worktree F:\Buk-worktrees\borrow-fix-g3b1 -Scratch F:\Buk-worktrees\borrow-fix-g3b1-scratch -Baseline F:\Buk-worktrees\coord-20261002\snap-53fbc018\snapshot.json`. Watch: FactProducerGate (allowlist entry removed), any corpus program that observed a MustDrop temporary (now SEM166: classify as newly rejected, justify by ownership.md), compare transitions MIR046/MIR052 -> ok.
- Reviews (three, one round), then squash, rebase, branch slice/borrow-fix-g3b1-land, report to coordinator (no push to main).
- Commit message must list: findings IE-13, IE-37 (non-generic), g1c MIR046, g11c MIR046, a02 MIR052; the SEM166 rule (public semantics, coordinator-agreed); md09 newly rejected; the pre-existing g11c wrong code.
- Update only G3b-1's row in roadmap/slices/BORROW-FIX-ROUND-001.md Execution status and the findings' group column in the consolidated table.
