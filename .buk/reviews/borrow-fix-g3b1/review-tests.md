# Review: BORROW-FIX-G3B1 — (c) tests/evidence
Reviewer: claude-opus-5-5/buk-reviewer
Candidate: base=e64da0ab6940e4638b369d2c27b94beb8f6aaa98 (+2 uncommitted, behavior-neutral edits) digest=f991e2fe632e42aa3469a5cd5786b84f93b0d8c30cf580f91d1e3a119417b6f6 tree=597bf84dd6c3e9cdff6ddf553c8ac66757139fb2
Scope checked: tests/borrow-matrix/g3b1/*, g1c/mir046-*, the 26 corpus twins; 18 probes (F:\Buk-worktrees\borrow-fix-g3b1-scratch\review-tests-1\cases) run with tools/borrow-matrix.ps1 against the candidate bukc (built 19:36, after the last source edit) and the base bukc 53fbc018 (run2-cand, run2-base).
Verdict: blocked

## Findings
### F1 [blocker] Shared Get/Retain/Downgrade on a temporary is still an internal error, and no case covers it
Location: src/Buk.Mir/MirLowering.fs (HirUnary Shared arm, materializeOwnedTemporary); src/Buk.Semantics/Binding/BodyBinding.fs (mustDropTemporaryProblem arms)
Expected (ownership.md:234 "Shared[T] and Weak[T] are explicit MoveOnly MustDrop"; :86 "plain scope exit" discharges nothing; the slice's SEM166 rule): SEM166 at the temporary. Actual: candidate `MkS(flag).Get().Hits.Load(..)`, `use t = MkS(flag).Retain();` and `use w = MkS(flag).Downgrade();` give internal MIR055 "MustDrop owner escapes return" (pr01-pr03; base gave MIR061/MIR046). Shared[MustDrop Handle] `MkH(flag).Get().Value` gives MIR055 at the panic edge (pr04). Because Shared is always MustDrop, the hidden local the new Shared arm creates can never be valid; HANDOFF item 2 claims this path without evidence.
Owner to fix: the binder's SEM166 rule must also cover the Shared/Weak intrinsic receivers (Get/Retain/Downgrade/Upgrade); then the Shared arm of MirLowering cannot be reached and should be removed (cross-surface note for the code reviewers).
Missing regression: four reject-SEM166 cases (the shapes of pr01-pr04) plus corpus twins.
### F2 [major, non-blocking] Uncovered MirLowering arms and exit paths that pass on the candidate
These are internal errors on the base and accept 42 on the candidate, but no case covers them: pr05 `MakeL().IsEmpty()` / `MakeL().Capacity()` (base MIR046; SmallList Count/Capacity also untested); pr06 the typed-failure exit through a hidden local, `return 1 + Peek(Box2 { V: Mk() }, n);` with Peek failing, run 20 times in a loop (base MIR046); pr07 an early `return` from a `while true` body after `Len(Mk())` (base MIR046); pr14 `await EatLater(runtime, take Plain())` with a MustDrop take temporary (base MIR052); pr15 an awaited take of an aggregate temporary in a loop (base MIR052). Add them as cases.
### F3 [minor] a02/a02b exercise only the happy path
The rollback place is proven only through the verifier (MIR052 is gone). The cancellation edge never runs: Std.Runtime has no WithDeadline or Shield, and KeepLater never suspends under a cancel request. State this in the case headers. When cancellation becomes reachable, add a case where a Scope sibling fails (ParentFailed) while a child is suspended in `await KeepLater(runtime, MkBox())`.
### F4 [minor] The verifier's fail-closed snapshot path has no test
`retiringSnapshot` sends an unclaimable snapshot to MIR015, and no MirVerifierTests negative covers it. I found no evidence of which cases fail when only the guard, or only the MirTerminator.values switch, is reverted. md01, ie37 and g1c fail on the base, but only for the combined change.
### F5 [minor] Headers and hygiene
- obs-temp-field-read-closes-once and obs-look-arg-temp-closes-once (and their twins) are named and commented "closes exactly once", yet they expect SEM166. The flag arithmetic never runs.
- The s07 header claims "a method with Look self", but the case uses only Count.
- a02/a02b keep the unused Later, Count and Oops. p01/p02/s03/s06 keep an unused Holder and an unused Std.Runtime dependency.
- No fail twin pins `@ line:col`, so SEM166's "at the temporary" location is unchecked. The probes show correct columns, for example pr17 at 5:30.
### F6 [minor] Additional SEM166 arms that are correct but unrecorded
These reject SEM166 correctly but are not recorded as cases: pr09 (generic Look `Peek[T](Plain())`), pr10 (aggregate with a MustDrop field passed by Look), pr11 (`(Plain(), 42).1`), pr16 (`MkP().C.Value`), pr19 (a struct holding a Shared, field read). pr17 (`Plain().Ok == false`) is a wrong-code accept of 42 on the base, like md09; pr09, pr10, pr11, pr16 and pr19 are internal errors on the base.

## Checked with no finding
- Every matrix case has a twin with an identical body and a matching expectation. The three without twins (2 g11c, md11) are known failures with their reason stated.
- Close counts are observed: obs-inline-take gives 30+10+2*1 and obs-use-bound gives 20+20+2*1, so each closes exactly once. md09 moves from a wrong-code accept of 42 to SEM166. The s09 loop, Look in a `while` and a branch, passes.
- My catch-result probe (pr08) accepts 42 on both compilers. md03/md04 cover catch and match MustDrop field reads, md05 Look self, md08 `is`, and md06/md10/obs-use-bound the consumed neighbours.

## Limitations
No corpus or suite run. Cleanup of non-MustDrop List temporaries is unobservable (Std has no leak-tracking allocator), so p01 through s09 prove only that the programs build and exit, not that the backing is reclaimed exactly once. I did no revert builds.
