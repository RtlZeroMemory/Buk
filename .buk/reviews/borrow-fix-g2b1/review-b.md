# Review (b) code: BORROW-FIX-G2B1

Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate b090441b on base 6dc0cfae. Probes: F:\Buk-worktrees\borrow-fix-g2b1-scratch\review-code-1\.
Verdict: blocked (F1).

- F1 [blocker] The EL1 extension with the `lendingInput` guard rejects a valid program the base accepted: a change-self default returning `Wrapper[Self]` where `Wrapper[W] requires W: Walk` gives SEM325 (cyclic type completion); the guard only dodges Std's take-only shape. The bodyless form already fails on base (older defect: EL1 demands the result type mid-completion). (Writer fix: the guard is replaced by a deterministic rule, a default-body slot whose result type is built over Self keeps its stated facts and is not read; cases default-adapter-over-self-requires / -no-requires added.)
- F2 [minor] the template-under-application record exists three times (bindingMember, verifyVerified's functions fold, produceWithBudget's functionsNow); one helper should serve them. (Writer: `applicationMember` now serves all three.)
- F3 [minor] dead `states` lookup on an application id in bindingMember. (Writer: removed.)
- F4 [minor] redundant applicationTemplates clause in the members leg. (Writer: removed with the map.)
- F5 [minor] FactProducerGateAllowlist reason text "top 172 lines" for refinementViolations is stale. (Writer: updated.)

Checked with no finding: no new `| _ ->` arm; no weakened verifier (MIR027 compares application.Relations, which bindingMember checks); one SEM356 at the template for two instantiations; deterministic underived pick; take-only defaults unchanged from base.
