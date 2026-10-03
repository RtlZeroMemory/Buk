# Review BORROW-FIX-G3B4 (a) rules and soundness
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate head 01ad1a95, base 8f05349f. Probes: F:\Buk-worktrees\borrow-fix-g3b4-scratch\rev-a-1\src.
Verdict: clear.

- F1 [major, non-blocking, IE-12 class]: generic rebuild with a may-panic non-Copy replacement, T = MustDrop Handle: MIR055 (base SEM118). Base reaches MIR055 without a with-update (p3e). Owner BF-G3. Add a marked known-failure case.
- F2 [minor]: types.md rule narrower than the implementation (replacing a non-Copy field of an exact-cleanup owner that keeps a Copy field is SEM118 too, as on base). State the carrier condition exactly.
- F3 [minor]: p12 (MustDrop Tok without cleanup, all fields replaced) is newly accepted (base HIR046), sound; add and list. Missing regressions: failure after destructure (p6), rebuild in loop/branch (p5), tuple/case payload/var assignment consumers (p7), generic two-MustDrop move (p2), indirect source reads via closure/span (p8, p9: SEM202). Evaluation order (Copy replacements first) is unstated; record it.
- Checked: canImplicitlyRetire equals the field-assignment predicate minus the empty-case exemption (stricter); arm-end retirement balanced at runtime (exit 102 check), including nested/loop scopes; failure edges after destructure reclaim bindings; MustDrop source across fallible/panicking replacement is SEM170; w03 SEM118 by consumesCompleteOwner; newly accepted fr27-two-moves-local, two-moves-take-param, copy-replacement-reads-source, may-panic-replacement, moved-mustdrop-closes-once are sound.
