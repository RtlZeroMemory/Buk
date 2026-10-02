# Review: BORROW-FIX-G3B1 — (a) rules: SEM166, hidden temporaries, verifier claims
Reviewer: claude-opus-5-5/buk-reviewer
Candidate: base=53fbc018 (worktree on e64da0ab) digest=f991e2fe632e42aa3469a5cd5786b84f93b0d8c30cf580f91d1e3a119417b6f6 tree=597bf84dd6c3e9cdff6ddf553c8ac66757139fb2
Scope checked: diff of MirFlowVerification.fs, MirLowering.fs, BodyBinding.fs, FactProducerGateAllowlist.fs; ownership.md 54-55/84-89/113-118, control-patterns.md 133-139/258-262; MirTransforms.fs canonicalRollbackOrigins; MirTerminator.values. I ran 47 probes with tools/borrow-matrix.ps1 on a frozen copy of the candidate bukc and on the base bukc 53fbc018. Probes: F:\Buk-worktrees\borrow-fix-g3b1-scratch\review-rules-1\probes*, runs run*-cand / run*-base.
Verdict: blocked

## Findings
### F1 [blocking: spec-alignment, unratified public-semantics relaxation] A hidden scoped local lifts SEM354 for storage-owning Look arguments
Location: src/Buk.Mir/MirLowering.fs materializeOwnedTemporary (declareInScope), used from lowerOperands Look arm and HirField
Expected (ownership.md:54-55: "A computed non-Copy argument may lend within its call statement; to keep its view longer, bind the argument to a local first") vs actual: `let s = View(Mk()); s.Count()` and `let s = ViewB(Box2 { V: Mk(), N: 1 })` were SEM354 on base (probes3/v02, v03) and are accepted (exit 42) on the candidate. `let s = Mk2().V.AsSpan()` (probes2/q01) is also accepted. The temporary now lives to the end of the enclosing scope, not the end of the statement. The verdict also depends on the type now: the Copy-backed twins (corpus lent-temporary-computed-field, lent-temporary-move-receiver) still give SEM354. In a loop the user sees SEM202 "the borrowed place goes out of scope" about a place they cannot see (q02b), where base gave SEM354. These programs are memory safe (the hidden local outlives the view), but this is an unrecorded public-semantics change that contradicts the canonical owner.
Owner to fix: MirLowering. Either reclaim the hidden local at the end of the statement, so SEM354 still fires, or add a decision-log entry and update ownership.md.
Missing regression: a fail case with a storage-owning (List) computed Look argument whose borrowed result is kept past the statement (SEM354), and its field-read twin.

### F2 [non-blocking; pre-existing internal error, class changed] SEM166 misses the Shared/Weak intrinsic receivers
Location: BodyBinding.fs (SEM166 covers only the field-read, direct-call Look-argument and `is` arms); MirLowering.fs HirUnary Shared arm
Expected: by the SEM166 rule (Shared and Weak are MustDrop, ownership.md:234), `MkS(..).Get().Value`, `MkS(..).Retain()` and `MkS(..).Downgrade()` should be SEM166. Actual: all three reach MIR055 "MustDrop owner escapes return" on the candidate (probes r22, r24, r25). On base they were MIR046. The hidden local this arm creates is always MustDrop, so this arm can only produce MIR055. It does stop MirCheckedRefCount, now in MirTerminator.values, from claiming the temporary as a disposition, so the failure stays closed. Also pre-existing: `Arr()[0].Value` on a MustDrop fixed-array temporary is MIR055 on both compilers (r15).
Owner to fix: the binder's SEM166 at the Shared/Weak intrinsic receiver arms (route to G3b-2 with md11). Missing regression: r22/r24 as known-failure cases.

### F3 [non-blocking; newly rejected, not listed] `is` with a payload-taking binding on a MustDrop temporary
`if MkU() is .Has(c) { ...c.Close(); }` (probes4/u01) was accepted on base (exit 42) and is SEM166 now. control-patterns.md:258-261 ("do not infer that a failed pattern owns nothing") supports rejecting it. Add u01 to the newly-rejected list in the commit message.

### F4 [non-blocking; test-adequacy] Base wrong code fixed without a regression
`if MkU() is .Nothing { return 0; } return 42;` (u02: a union temporary whose `.Has(Cell)` value was dropped without Close) ran on base (exit 42) and is SEM166 on the candidate. md08 covers only a struct pattern, which was MIR055 on base. Also untested but correct now: generic, interface-self, generic-interface and callable Look arguments (r02, r03, r04, r14 SEM166), the catch result as a Look argument (r16; MIR055 on base), and tuple-element reads (r05 SEM166, z05 accepted 42).

### F5 [minor; maintainability] Double evaluation and Option.get at three call sites
BodyBinding.fs (the `is` arms, `elif` and `when`, and the field-read arm) call `mustDropTemporaryProblem x` twice and then `Option.get`. One `match` on the option (or a single `Result.bind`) is the house style.

## Checked with no finding
- md09: base accepts it (exit 42) with Close never running (run-base-final). Candidate gives SEM166. Correct by ownership.md:84-87.
- Consuming uses stay accepted: md06/md10/obs-inline-take/obs-use-bound (implementer's run), u03 (match .Has(c) => Fin(take c)), u05 (use-bound captured in a closure), r10/r11 (Look self and Look parameter forwarding), r20/r21 (`s.Get().Value` and PeekH(s.Get()) on a use-bound Shared[MustDrop]: exit 22, Close ran once), r26.
- Hidden locals at runtime, 1000-3000 iterations, no crash and correct values: catch in a loop (q04 42), panic in a Look callee (q06 101), break/continue (q07 42), early return with a hidden local in an argument (q08 42). On base q06-q08 were false SEM351 rejections. The failure path of a hidden local is reclaimed once.
- retireTemporaries: the temporary is moved by a retiring Take. On cancellation canonicalRollbackOrigins runs the type's static cleanup on the hidden local, as for a named `use` owner. An await of a MustDrop temporary passed by Take (t01) is accepted with 42; on base it was MIR052. Its named twin t02 gives 42 too.
- retiringSnapshot: the guard short-circuits on retirementCopy. A partial claim that fails falls through to MIR015, so it fails closed.
- MirTerminator.values adds MirCheckedBinary and MirCheckedRefCount. Checked operands are Copy, so only nested Take passes are claimed. A CheckedRefCount operand that is a temporary is materialized first (see F2), so no observing terminator claims an owner. The allowlist entry was removed together with the duplicate.

## Lenses
spec-alignment: SEM166 matches ownership.md MustDrop/use. F1 departs from ownership.md:54-55. F3 is backed by control-patterns.md:258-261.
strategic-maintainability: the duplicate terminatorValues is removed in favour of the canonical one. F2 is an MIR arm whose only possible outcome is MIR055. F5.
test-adequacy: md09 and the obs cases fail on a revert. Missing cells: F1 (SEM354, storage-owning), F4 (union `is`, generic/callable/interface Look arguments), F2 (known failures).

## Limitations
I did not run the corpus or the full suite; the lander runs them. Panic and cancellation paths were checked by exit code and by reading the MIR transforms; no leak instrumentation was used. Cancellation was not exercised at runtime.
